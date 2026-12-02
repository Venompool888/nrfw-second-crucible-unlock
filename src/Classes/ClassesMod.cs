using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using MelonLoader;

[assembly: MelonInfo(typeof(Classes.ClassesMod), "NRFW Classes", Classes.ClassesPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace Classes
{
    // T-058: Standalone class & trait backend (20 official CharacterClass IDs, 3 trait slots / 60 traits).
    // Never calls dead ClassAPI/ClassSystem stubs, never writes original save files, and applies stats only in offline play.
    public sealed partial class ClassesMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static HarmonyLib.Harmony _harmony;
        private static bool _enabled;
        private static string _logPath = "";
        private static string _profilePath = "";

        // Simulation <-> main-thread shared state (lock-free atomic / volatile)
        private static long _heroRaw;
        private static int _heroLevel;
        private static int _offlineState; // 0 = unknown, 1 = offline, 2 = online
        private static int _statsRefreshRequested;
        private static int _levelPollTick;
        private static int _appliedStatsCount;
        private static int _errors;
        private static int _extractFirstHit;
        private static int _eofFirstHit;
        private static int _onlineSkipLogged;
        private static int _classScreenLogged;
        private static volatile string _detectedProfileKey = ClassesPolicy.DefaultProfileKey;
        private static volatile ActiveBuildSnapshot _activeSnapshot = ActiveBuildSnapshot.Empty;
        private static volatile int _screenPreviewClassId;

        // Main-thread owned profile store & active profile key
        private static ProfileStore _store = new();
        private static string _loadedProfileKey = "";

        public override void OnApplicationQuit()
        {
            Nrfw.ProcessLifetime.BeginQuit();
            _enabled = false;
            FlushLogs();
        }

        public override void OnInitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            string userData = MelonLoader.Utils.MelonEnvironment.UserDataDirectory;
            _logPath = Path.Combine(userData, "NRFWClasses.log");
            _profilePath = Path.Combine(userData, ClassesPolicy.ProfileFileName);

            string gitInfo = ReadBuildMetadata();
            Write("initializing " + ClassesPolicy.Version + " (" + gitInfo + ")");

            try
            {
                PublicBuildGate.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                _enabled = false;
                Write("DISABLED by build guard: " + e.Message);
                FlushLogs();
                return;
            }

            LoadProfileStore();

            _harmony = new HarmonyLib.Harmony("NRFW.Classes");
            try
            {
                Patch(_harmony, typeof(SystemSetup), "CreateSystems",
                    new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                    nameof(AfterCreateSystems),
                    typeof(Il2CppReferenceArray<SystemBase>));
                Patch(_harmony, typeof(EndOfFrameSystem), "Update",
                    new[] { typeof(Frame) },
                    nameof(AfterEndOfFrame));
                Patch(_harmony, typeof(StatsSystem), "ExtractStats",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(AttributeComponent).MakePointerType(), typeof(StatsComponent).MakePointerType() },
                    nameof(AfterExtractStats));
                Patch(_harmony, typeof(CharacterClassScreenMain), "Show",
                    Type.EmptyTypes,
                    nameof(AfterClassScreenShow));

                _enabled = true;
                SyncActiveProfile(forceRefresh: false);
                Write("installed " + ClassesPolicy.Version + "; hooks=4/4; classes=" + ClassesCatalog.All.Length + "; profile=" + ClassesPolicy.ProfileFileName);
            }
            catch (Exception e)
            {
                _harmony.UnpatchSelf();
                _enabled = false;
                Write("DISABLED hook install failed: " + e.GetType().Name + ": " + e.Message);
            }

            FlushLogs();
        }

        public override void OnDeinitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            RestoreCursorIfOpen();
            if (_harmony != null)
            {
                try { _harmony.UnpatchSelf(); } catch { }
                _harmony = null;
            }
            _enabled = false;
            _activeSnapshot = ActiveBuildSnapshot.Empty;
            Write("deinitialized");
            FlushLogs();
        }

        public override void OnUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled) return;

            CaptureLocalHero();

            string detectedKey = _detectedProfileKey;
            int level = Volatile.Read(ref _heroLevel);
            if (!string.Equals(_loadedProfileKey, detectedKey, StringComparison.Ordinal) ||
                _activeSnapshot.AvailablePoints != ClassesPolicy.AvailablePointsForLevel(level))
            {
                SyncActiveProfile(forceRefresh: true);
            }

            int preview = Interlocked.Exchange(ref _screenPreviewClassId, 0);
            if (preview > 0 && ClassesCatalog.TryGetClass(preview, out _))
            {
                _uiPreviewClassId = preview;
            }

            if (!ExcavationHubBridge.HubControlled)
                PollHotkey();
            FlushLogs();
        }

        public override void OnGUI()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || ExcavationHubBridge.HubControlled) return;
            DrawClassesGui();
        }

        private static string ReadBuildMetadata()
        {
            string branch = "unknown", commit = "unknown";
            try
            {
                foreach (var attr in typeof(ClassesMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                {
                    if (attr.Key == "GitBranch" && !string.IsNullOrEmpty(attr.Value)) branch = attr.Value;
                    else if (attr.Key == "GitCommit" && !string.IsNullOrEmpty(attr.Value)) commit = attr.Value;
                }
            }
            catch { }
            return branch + "@" + commit;
        }

        private static void Patch(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string postfix, Type returns = null)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            MethodInfo target = type.GetMethod(name, flags, null, args, null);
            if (target == null || target.ReturnType != (returns ?? typeof(void)))
                throw new MissingMethodException(type.FullName, name);

            MethodInfo hook = typeof(ClassesMod).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static);
            if (hook == null)
                throw new MissingMethodException(typeof(ClassesMod).FullName, postfix);

            harmony.Patch(target, postfix: new HarmonyMethod(hook));
        }

        // ---- simulation hooks -------------------------------------------------------------------

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __result == null) return;
            Interlocked.Exchange(ref _heroRaw, 0L);
            Interlocked.Exchange(ref _heroLevel, 0);
            Interlocked.Exchange(ref _offlineState, 0);
            Interlocked.Exchange(ref _statsRefreshRequested, 1);
            Interlocked.Exchange(ref _levelPollTick, 0);
            Interlocked.Exchange(ref _onlineSkipLogged, 0);
            _detectedProfileKey = ClassesPolicy.DefaultProfileKey;
            Write("new world simulation session; state reset");
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __0 == null || !__0.IsVerified) return;
            try
            {
                if (Interlocked.Exchange(ref _eofFirstHit, 1) == 0)
                    Write("hook FIRST HIT EndOfFrameSystem.Update");

                bool? offline = ResolveOfflineState(__0);
                if (!ClassesPolicy.ShouldApplySimulation(offline))
                {
                    if (offline == false && Interlocked.Exchange(ref _onlineSkipLogged, 1) == 0)
                        Write("online session detected; class stat modifiers paused (single-player safety lock)");
                    return;
                }

                EntityRef hero = ResolveHero(__0);
                if (!hero.IsValid) return;

                int tick = Interlocked.Increment(ref _levelPollTick);
                if (tick == 1 || (tick % 30) == 0)
                {
                    int level = LevelSystem.GetLevel(__0, hero);
                    if (level > 0)
                    {
                        int prevLevel = Interlocked.Exchange(ref _heroLevel, level);
                        if (prevLevel != level)
                        {
                            Write("hero level=" + level + " points=" + ClassesPolicy.AvailablePointsForLevel(level));
                            Interlocked.Exchange(ref _statsRefreshRequested, 1);
                        }
                    }

                    string key = ReadAnonymousProfileKey(__0, hero);
                    if (!string.Equals(_detectedProfileKey, key, StringComparison.Ordinal))
                    {
                        _detectedProfileKey = key;
                        Write("character slot bound=" + key);
                        Interlocked.Exchange(ref _statsRefreshRequested, 1);
                    }
                }

                if (Interlocked.Exchange(ref _statsRefreshRequested, 0) != 0)
                {
                    StatsSystem.RequestStatsUpdate(__0, hero);
                }
            }
            catch (Exception e)
            {
                RecordError("end-of-frame", e);
            }
        }

        private static unsafe void AfterExtractStats(Frame __0, EntityRef __1, AttributeComponent* __2, StatsComponent* __3)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __0 == null || __3 == null || !__1.IsValid) return;
            if (Volatile.Read(ref _offlineState) != 1) return;

            ulong localHero = unchecked((ulong)Interlocked.Read(ref _heroRaw));
            if (localHero == 0 || __1.Raw != localHero) return;

            ActiveBuildSnapshot snapshot = _activeSnapshot;
            if (snapshot == null || !snapshot.HasActiveEffects) return;

            try
            {
                var effects = snapshot.Effects;
                for (int i = 0; i < effects.Length; ++i)
                {
                    var eff = effects[i];
                    if (eff.FpRaw == 0) continue;
                    __3->Add(__0, (StatType)eff.StatType, (StatModificationType)eff.ModificationType, FP.FromRaw(eff.FpRaw));
                }

                Interlocked.Exchange(ref _appliedStatsCount, effects.Length);
                if (Interlocked.Exchange(ref _extractFirstHit, 1) == 0)
                    Write("hook FIRST HIT StatsSystem.ExtractStats class=" + snapshot.ClassNameEn + " effects=" + effects.Length);
            }
            catch (Exception e)
            {
                RecordError("extract-stats", e);
            }
        }

        // Optional read-only linkage with dormant vanilla CharacterClassScreenMain. Never calls ClassAPI.
        private static void AfterClassScreenShow(CharacterClassScreenMain __instance)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __instance == null) return;
            try
            {
                CharacterClass selected = __instance.m_lastSelectedClass;
                int id = (int)selected;
                if (ClassesCatalog.TryGetClass(id, out _))
                    Interlocked.Exchange(ref _screenPreviewClassId, id);
                if (Interlocked.Exchange(ref _classScreenLogged, 1) == 0)
                    Write("linked CharacterClassScreenMain.Show (read-only preview id=" + id + ")");
            }
            catch (Exception e)
            {
                RecordError("class-screen", e);
            }
        }

        // ---- simulation helpers -----------------------------------------------------------------

        private static bool? ResolveOfflineState(Frame f)
        {
            int cached = Volatile.Read(ref _offlineState);
            if (cached == 1) return true;
            if (cached == 2) return false;

            bool? offline = null;
            try
            {
                MoonQuantumGame game = f.Game;
                if (game != null) offline = game.IsOffline;
            }
            catch { }

            if (offline == null)
            {
                try { offline = f.IsAuthoritativeVerified; }
                catch { }
            }

            if (offline.HasValue)
            {
                int state = offline.Value ? 1 : 2;
                if (Interlocked.CompareExchange(ref _offlineState, state, 0) == 0)
                    Write("session offline=" + offline.Value + " players=" + SafePlayerCount(f));
            }
            return offline;
        }

        private static int SafePlayerCount(Frame f)
        {
            try { return f.PlayerCount; } catch { return -1; }
        }

        private static EntityRef ResolveHero(Frame f)
        {
            ulong raw = unchecked((ulong)Interlocked.Read(ref _heroRaw));
            if (raw != 0)
            {
                var captured = new EntityRef { Raw = raw };
                if (captured.IsValid) return captured;
            }

            try
            {
                if (f.PlayerCount > 0)
                {
                    EntityRef hero = f.GetPlayerHero(0);
                    if (hero.IsValid)
                    {
                        Interlocked.Exchange(ref _heroRaw, unchecked((long)hero.Raw));
                        return hero;
                    }
                }
            }
            catch { }

            return default;
        }

        private static string ReadAnonymousProfileKey(Frame f, EntityRef hero)
        {
            try
            {
                if (RuntimeCharacterDataAPI.TryGetCharacterRef(f, hero, out RuntimeCharacterReference character))
                {
                    string name = SavesAPIReferenceExtensions.GetName(character, f);
                    return ClassesPolicy.ComputeProfileKey(name);
                }
            }
            catch { }
            return ClassesPolicy.DefaultProfileKey;
        }

        // ---- main-thread helpers & persistence --------------------------------------------------

        private static void CaptureLocalHero()
        {
            try
            {
                ViewFrame view = ViewFrame.Active;
                ulong raw = 0;
                if (view != null && !view.IsDisposed)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid)
                        raw = hero.Raw;
                }
                long prev = Interlocked.Exchange(ref _heroRaw, unchecked((long)raw));
                if (unchecked((ulong)prev) != raw && raw != 0)
                {
                    Write("local hero bound=" + raw.ToString(CultureInfo.InvariantCulture));
                    Interlocked.Exchange(ref _levelPollTick, 0);
                    Interlocked.Exchange(ref _statsRefreshRequested, 1);
                }
            }
            catch (Exception e)
            {
                RecordError("capture-hero", e);
            }
        }

        private static void LoadProfileStore()
        {
            try
            {
                if (File.Exists(_profilePath))
                {
                    string json = File.ReadAllText(_profilePath);
                    _store = ClassesPolicy.DeserializeStore(json, out bool recovered);
                    if (recovered)
                        Write("profile JSON malformed; initialized fresh store");
                    else
                        Write("loaded profile store slots=" + _store.Profiles.Count);
                }
                else
                {
                    _store = new ProfileStore();
                    Write("profile store initialized (new file on first save)");
                }
            }
            catch (Exception e)
            {
                _store = new ProfileStore();
                Write("profile load fallback: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void SaveProfileStore()
        {
            try
            {
                string dir = Path.GetDirectoryName(_profilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string json = ClassesPolicy.SerializeStore(_store);
                string tempPath = _profilePath + ".tmp";
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, _profilePath, overwrite: true);
            }
            catch (Exception e)
            {
                Write("profile save FAILED: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static CharacterClassProfile CurrentProfile() =>
            ClassesPolicy.GetOrCreateProfile(_store, _detectedProfileKey);

        private static void SyncActiveProfile(bool forceRefresh)
        {
            string key = _detectedProfileKey;
            _loadedProfileKey = key;
            var profile = ClassesPolicy.GetOrCreateProfile(_store, key);
            int level = Volatile.Read(ref _heroLevel);
            var snapshot = ClassesPolicy.ResolveBuild(profile.SelectedClassId, profile.TraitRanks, level);
            _activeSnapshot = snapshot;

            if (_uiPreviewClassId == 0)
                _uiPreviewClassId = profile.SelectedClassId > 0 ? profile.SelectedClassId : ClassesCatalog.All[0].EnumId;

            if (forceRefresh)
                Interlocked.Exchange(ref _statsRefreshRequested, 1);
        }

        internal static void ApplyClassSelection(int classId)
        {
            var profile = CurrentProfile();
            int level = Volatile.Read(ref _heroLevel);
            ClassesPolicy.SwitchClass(profile, classId, level);
            SaveProfileStore();
            SyncActiveProfile(forceRefresh: true);
            _uiToast = classId > 0 && ClassesCatalog.TryGetClass(classId, out var def)
                ? "已切换职业：" + def.NameZh + " (" + def.NameEn + ")"
                : "已清除当前职业加成";
            Write("class switched slot=" + _loadedProfileKey + " classId=" + classId + " effects=" + _activeSnapshot.Effects.Length);
        }

        internal static void ApplyTraitAdjustment(int slotIndex, int delta)
        {
            var profile = CurrentProfile();
            if (profile.SelectedClassId <= 0)
            {
                _uiToast = "请先选择一个职业";
                return;
            }
            int available = ClassesPolicy.AvailablePointsForLevel(Volatile.Read(ref _heroLevel));
            if (!ClassesPolicy.TryAdjustTraitRank(profile.TraitRanks, slotIndex, delta, available, out var updated))
            {
                _uiToast = delta > 0 ? "职业点不足或已达该特质上限" : "该特质已为 0 级";
                return;
            }
            profile.TraitRanks = updated;
            profile.SavedBuilds[profile.SelectedClassId.ToString(CultureInfo.InvariantCulture)] = (int[])updated.Clone();
            SaveProfileStore();
            SyncActiveProfile(forceRefresh: true);
            _uiToast = "特质已更新并重新计算角色属性";
            Write("trait updated slot=" + _loadedProfileKey + " classId=" + profile.SelectedClassId +
                  " ranks=[" + string.Join(",", updated) + "]");
        }

        internal static void ApplyRespec()
        {
            var profile = CurrentProfile();
            profile.TraitRanks = ClassesPolicy.RespecRanks();
            if (profile.SelectedClassId > 0)
                profile.SavedBuilds[profile.SelectedClassId.ToString(CultureInfo.InvariantCulture)] = ClassesPolicy.RespecRanks();
            SaveProfileStore();
            SyncActiveProfile(forceRefresh: true);
            _uiToast = "已洗点：全部特质点已返还";
            Write("traits respec slot=" + _loadedProfileKey + " classId=" + profile.SelectedClassId);
        }

        private static void RecordError(string stage, Exception e)
        {
            if (Interlocked.Increment(ref _errors) <= 5)
                Write(stage + " ERROR " + e.GetType().Name + ": " + e.Message);
            if (_errors >= 5 && _enabled)
            {
                _enabled = false;
                _activeSnapshot = ActiveBuildSnapshot.Empty;
                Write("DISABLED after repeated errors; restart required");
            }
        }

        private static void Write(string message)
        {
            if (PendingLogs.Count < 256)
                PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + message);
        }

        private static void FlushLogs()
        {
            if (PendingLogs.IsEmpty) return;
            var batch = new List<string>(32);
            while (batch.Count < 32 && PendingLogs.TryDequeue(out string line))
            {
                batch.Add(line);
                MelonLogger.Msg("[classes] " + line);
            }
            try
            {
                if (!string.IsNullOrEmpty(_logPath))
                    File.AppendAllLines(_logPath, batch);
            }
            catch { }
        }
    }
}
