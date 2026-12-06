using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.TheLoop;
using EntityView = Il2CppMoon.Forsaken.EntityView;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using MelonLoader;
using Nrfw;

[assembly: MelonInfo(typeof(Necromancy.NecromancyMod), Necromancy.NecromancyMod.PluginName, NrfwPluginVersion.Value, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace Necromancy
{
    // Restores the shipped-but-unreleased raise-minion rune family.
    //  1. Makes sure CorpseMarkerSystem and RaisedMinionSystem exist in the simulation tree
    //     (appends them when SystemSetup filtered them out) and are enabled.
    //  2. Optionally awards raiseMinion / revive / healMinions and the Tome of Healing once to the local hero.
    //  3. Logs the first corpse/raise/heal calls so a play session can show which stage works.
    // Single-player only: every peer of a session would need identical systems.
    public sealed partial class NecromancyMod : MelonMod
    {
        internal const string PluginName = "NRFW Necromancy";
        private static readonly ConcurrentQueue<string> Pending = new();
        private static readonly List<string> FileLogBatch = new(); // main thread only
        private static NecromancyIntervalGate _fileLogGate;
        private static MelonPreferences_Entry<string> _grantedEntry;
        private static MelonPreferences_Entry<string> _targetEntry;
        private static string _targetCharacter = "";
        private static volatile bool _grantRequested, _grantDone;
        private static long _heroRaw;
        private static readonly List<SystemBase> Added = new();
        private static readonly Dictionary<string, SystemBase> Found = new();
        private static int _heroFrames, _enableChecks, _corpseTicks, _raisedTicks, _executes, _canRaise, _heals, _errors;
        private static volatile bool _enabled;
        private static int _mainThreadId;
        private bool _minionVisualInstallPending;
        private static string _logPath;

        public override void OnInitializeMelon()
        {
            _mainThreadId = Environment.CurrentManagedThreadId;
            NrfwBuildInfo.LogStartup(PluginName, message => LoggerInstance.Msg(message), message => LoggerInstance.Warning(message));
            var category = MelonPreferences.CreateCategory("NRFWNecromancy", "NRFW Necromancy");
            _targetEntry = category.CreateEntry("grant_character", NecromancyPolicy.DefaultTargetCharacter,
                description: "Character (case-insensitive) that gets a Gold Tome of Healing with raiseMinion/revive/healMinions written into its slots. Once per character.");
            _grantedEntry = category.CreateEntry("granted_characters", "",
                description: "Characters already given the necromancy tome (comma-separated). Remove a name to grant it again.");
            _followDiagnosticsEnabled = category.CreateEntry("minion_follow_diagnostics", false,
                description: "Log minion follow state and movement when away from the owner.").Value;
            _sinkCorrectionEnabled = category.CreateEntry("minion_sink_correction", true,
                description: "T-037: lift a raised minion back onto the floor when it has sunk into the ground (no floor under its feet, floor just above it). false = vanilla.").Value;
            _targetCharacter = (_targetEntry.Value ?? "").Trim();
            _grantRequested = NecromancyPolicy.ShouldGrantCharacter(_targetCharacter, _grantedEntry.Value);
            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWNecromancy.log");
            var harmony = new HarmonyLib.Harmony("NRFW.Necromancy");
            try
            {
                Patch(harmony, typeof(SystemSetup), "CreateSystems", new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                    postfix: nameof(AfterCreateSystems), returns: typeof(Il2CppReferenceArray<SystemBase>));
                Patch(harmony, typeof(EndOfFrameSystem), "Update", new[] { typeof(Frame) }, postfix: nameof(AfterEndOfFrame));
                Patch(harmony, typeof(CorpseMarkerSystem), "Update", new[] { typeof(Frame) }, postfix: nameof(AfterCorpseUpdate));
                Patch(harmony, typeof(RaisedMinionSystem), "Update", new[] { typeof(Frame) }, postfix: nameof(AfterRaisedUpdate));
                Patch(harmony, typeof(RaiseMinionActionData), "Execute", new[] { typeof(Frame), typeof(EntityRef) },
                    postfix: nameof(AfterRaiseExecute), returns: typeof(bool));
                Patch(harmony, typeof(RaiseMinionActionData), "CanRaiseNearby", new[] { typeof(Frame), typeof(EntityRef) },
                    postfix: nameof(AfterCanRaise), returns: typeof(bool));
                Patch(harmony, typeof(HealMinionsActionData), "Execute", new[] { typeof(Frame), typeof(EntityRef) },
                    postfix: nameof(AfterHealExecute), returns: typeof(bool));
                _enabled = true;
                Write("installed " + NrfwPluginVersion.Value + "; grant requested=" + _grantRequested + "; character=" + _targetCharacter);
            }
            catch (Exception e)
            {
                harmony.UnpatchSelf();
                DisableSimulation();
                Write("DISABLED install failed: " + e.GetType().Name + ": " + e.Message);
            }
            if (_enabled) InstallCoopSync(category);
            if (_enabled) InstallTomeRunes();
            if (_enabled) InstallMinionFriendlyFire();
            if (_enabled) InstallRaisedMinionDamageProtection();
            if (_enabled) InstallMinionLifecycle(category);
            if (_enabled) InstallSpawnedMinionAllies(category);
            if (_enabled) InstallRoarCommand(category);
            if (_enabled) InstallBossRunes(category);
            if (_enabled) InstallMinionGroundRise(category);
            if (_enabled)
            {
                LoadReactions(force: false);
                RegisterOnlineHotSlim();
            }
            Flush(force: true);
        }

        // MelonLoader dispatches late initialization before regular frame updates.
        // Crucible prepares its offering-view helpers during that late initialization.
        public override void OnLateInitializeMelon() => _minionVisualInstallPending = _enabled;

        public override void OnDeinitializeMelon()
        {
            OnlineSlimmingCoordinator.UnregisterMod(OnlineSlimmingPolicy.ModNecromancy, notifyRoom: false);
            DisableSimulation();
            _minionVisualInstallPending = false;
            try
            {
                ResetMinionGroundRiseSim();
                ResetMinionGroundRiseVisuals();
                StopRaisedMinionDamageProtection();
            }
            finally { Flush(force: true); }
        }

        public override void OnLateUpdate()
        {
            UpdateRaiseCastView();
            if (!_visualsDisabled)
                try { LateUpdateMinionGroundRise(); } catch (Exception e) { VisualError("rise late update", e); }
        }

        // Tome of Healing accepts the three necromancy runes. Each overload is patched on its own
        // so a failure here leaves the rest of the plugin running.
        private static void InstallTomeRunes()
        {
            var tomeHarmony = new HarmonyLib.Harmony("NRFW.Necromancy.TomeRunes");
            int ok = 0;
            foreach (var (args, postfix) in new[]
            {
                (new[] { typeof(Frame), typeof(EntityRef), typeof(RuneData) }, nameof(AfterCompatibleByEntity)),
                (new[] { typeof(Frame), typeof(WeaponComponent).MakePointerType(), typeof(HeroRuneData) }, nameof(AfterCompatibleByComponent)),
            })
            {
                try { Patch(tomeHarmony, typeof(RunesAPI.Weapon), "IsRuneCompatible", args, postfix, typeof(bool)); ++ok; }
                catch (Exception e) { Write("tome-runes hook " + postfix + " FAILED " + e.GetType().Name + ": " + e.Message); }
            }
            Write("tome-runes hooks installed=" + ok + "/2");
        }

        public override void OnUpdate()
        {
            if ((!_enabled || _visualsDisabled) && _riseVisualResetPending) ResetMinionGroundRiseVisuals();
            if (_minionVisualInstallPending)
            {
                _minionVisualInstallPending = false;
                LoggerInstance.Msg("[minion-visuals] first update after startup; installing view hooks");
                InstallMinionVisuals();
            }
            if (_enabled) CaptureHero();
            if (_enabled && _bossEnabled) TryInstallMenuHooks();
            if (_enabled && _bossEnabled) PumpBossViews();
            SaveBossGrants();
            try { RunPendingVisualRestore(); } catch (Exception e) { Write("visual restore ERROR " + e.GetType().Name + ": " + e.Message); }
            if (_enabled && !_visualsDisabled && _visualsOn && (++_visualTick % 20) == 0) EnsureMinionVisuals();
            if (_enabled && !_visualsDisabled)
                try { UpdateMinionGroundRiseVisuals(); } catch (Exception e) { VisualError("rise update", e); }
            if (_grantDone && _grantedEntry != null && _grantRequested)
            {
                _grantRequested = false;   // one save attempt per grant, even if it throws
                try
                {
                    _grantedEntry.Value = NecromancyPolicy.AddCharacter(_grantedEntry.Value, _grantedName);
                    MelonPreferences.Save();
                    Write("granted_characters = \"" + _grantedEntry.Value + "\" saved");
                }
                catch (Exception e) { Write("grant save ERROR " + e.GetType().Name + ": " + e.Message); }
            }
            Flush();
        }

        private static void Patch(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string postfix, Type returns = null)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, args, null);
            if (method == null || method.ReturnType != (returns ?? typeof(void))) throw new MissingMethodException(type.FullName, name);
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(NecromancyMod).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        // ---- simulation tree -------------------------------------------------------------

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (__result == null) return;
            ResetMinionGroundRiseSim();
            ResetSummonOverrides();
            ResetWorldBreakers();
            ResetCoopSession();
            // T-142: the old world's entities are gone whether or not the simulation is still enabled, so the session
            // tables are cleared before the enabled check. Only the system tree work below needs the plugin enabled.
            try
            {
                Found.Clear(); Added.Clear(); _enableChecks = 0; _heroFrames = 0;
                _bossSession = null;
                BossStorages.Clear();
                _bossReadWithoutSession = 0;
                _raisedMinionComponentIndex = -1;
                _visualFallbackScanGate = default;
                RaisedDamageOwners.Clear();
                FollowStartRestore.Clear();
                Minions.Clear();
                MinionBirth.Clear();
                Expired.Clear();
                TeamChecked.Clear();
                MinionProfiles.Clear();
                MinionLastDamage.Clear();
                TeleportMinions.Clear();
                MinionFollowSamples.Clear();
                BossFollowAnchors.Clear();
                BossNavIndex.Clear();
                BossTargetSuppressed.Clear();
                BossIdleAnchors.Clear();
                SpacingBase.Clear(); SpacingRings.Clear(); SpacingRoster.Clear();
                AssistLast.Clear(); AssistRetarget.Clear(); AssistCombat.Clear();
                _bossIdleLogs = 0;
                BossNavMissing.Clear();
                _bossNavLogs = 0;
                // Retry runtime failures in the new world, not missing hooks or the global cutoffs.
                _bossNavFailed = false;
                _spacingFailed = false;
                _assistFailed = false;
                _assistHealthOff = false;
                _heroComponentIndex = _healthComponentIndex = -1;
                _bossFollowTeleportFailed = false;
                _bossIdleFollowFailed = false;
                _stuckHoldOff = false;
                _minionLandingFailed = false;
                _sinkCorrectionFailed = false;
                _sinkFailed = false;
                _sinkLines = 0;
                _followDiagnosticLines = 0;
                _followDiagnosticsFailed = false;
                _rosterOff = false;
                _rosterErrors = 0;
                HeldStuck.Clear();
                HeldHeight.Clear();
                PendingMinionProfiles.Clear();
                _profileRetryTick = 0;
                _damageProtectionLogs = 0;
                LastReaction.Clear();
                ReactionCycle.Clear();
                ReactionActionMissing.Clear();
            }
            catch (Exception e) { Error("world-reset", e); }
            if (!_enabled) return;
            if (!OnlineSlimmingCoordinator.IsModAllowedForSystemSetup(OnlineSlimmingPolicy.ModNecromancy))
            {
                Write("[hot-slim] SKIPPED appending CorpseMarkerSystem/RaisedMinionSystem");
                return;
            }
            MarkWorldSimulationStarted();
            try
            {
                LoadReactions(force: false);
                var present = new HashSet<string>();
                foreach (var system in __result) Collect(system, present, 0);
                string[] missing = NecromancyPolicy.Missing(present);
                Write("systems: CorpseMarker=" + present.Contains(NecromancyPolicy.CorpseMarkerSystem) +
                      "; RaisedMinion=" + present.Contains(NecromancyPolicy.RaisedMinionSystem) + "; total=" + present.Count);
                if (missing.Length == 0) return;
                var grown = new Il2CppReferenceArray<SystemBase>(__result.Length + missing.Length);
                for (int i = 0; i < __result.Length; ++i) grown[i] = __result[i];
                for (int i = 0; i < missing.Length; ++i)
                {
                    SystemBase created = missing[i] == NecromancyPolicy.CorpseMarkerSystem ? new CorpseMarkerSystem() : new RaisedMinionSystem();
                    grown[__result.Length + i] = created;
                    Found[missing[i]] = created; Added.Add(created);
                }
                __result = grown;
                Write("APPENDED missing systems: " + string.Join(", ", missing));
            }
            catch (Exception e) { Error("create-systems", e); }
        }

        private static void Collect(SystemBase system, HashSet<string> present, int depth)
        {
            if (system == null || depth > 16) return;
            string name = system.GetIl2CppType().Name;
            present.Add(name);
            if (Array.IndexOf(NecromancyPolicy.RequiredSystems, name) >= 0 && !Found.ContainsKey(name)) Found[name] = system;
            var children = system._children;
            if (children != null) foreach (var child in children) Collect(child, present, depth + 1);
        }

        // ---- per-frame work (simulation thread) -------------------------------------------

        private static void AfterEndOfFrame(Frame __0)
        {
            if (__0 == null || !__0.IsVerified) return;
            if (!_enabled)
            {
                // T-142: simulation disabled — fall through to cutoff cleanup below.
            }
            else if (IsHotSlimmed(__0))
            {
                foreach (var sys in Added)
                {
                    try
                    {
                        if (sys != null && sys.IsEnabledInHierarchy(__0))
                        {
                            sys.Disable(__0);
                            if (!_hotSlimSystemsDisabledLogged)
                            {
                                _hotSlimSystemsDisabledLogged = true;
                                Write("[hot-slim] disabled appended Necromancy systems in online world");
                            }
                        }
                    }
                    catch (Exception e) { Write("[hot-slim] disable system ERROR " + e.GetType().Name + ": " + e.Message); }
                }
            }
            else
            {
                goto ActiveTick;
            }
            TickMinionGroundRiseSim(__0); // Restore outstanding offline flags; do not start new rises.
            // T-142: TickEntrances no longer runs, so undo Boss entrance guards (invincible, AI paused) here too.
            try { RestoreEntrancesAfterCutoff(__0); }
            catch (Exception e) { Write("entrance cutoff restore ERROR " + e.GetType().Name + ": " + e.Message); }
            return;

        ActiveTick:
            try
            {
                EnsureEnabled(__0);
                bool coopSafe = CoopSafe(__0);
                if (_grantRequested && !_grantDone &&
                    !CoopSkips(__0, CoopFeature.Grants, "one-time tome and rune grant (decided by the local character)")) TryGrant(__0);
                if (_bossEnabled)
                {
                    TickEntrances(__0);
                    TickBossRunes(__0);
                }
                TickMinionGroundRiseSim(__0);
                if (_lifetimeSeconds <= 0 ||
                    !CoopSkips(__0, CoopFeature.Lifetime, "minion_lifetime_seconds (spawn times are kept outside the frame); minions stay until killed"))
                    TickLifetime(__0);
                if (coopSafe) TickCoopDiagnostics(__0);
                if (_roarEnabled) try { TickRoarTraces(__0); } catch (Exception e) { RoarTraces.Clear(); Write("roar trace FAILED " + e.GetType().Name + ": " + e.Message); }
            }
            catch (Exception e) { Error("end-of-frame", e); return; }

            if (_rosterOff) return;
            try { LogRoster(__0); }
            catch (Exception e)
            {
                _rosterOff = true;
                if (Interlocked.Increment(ref _rosterErrors) <= 3)
                    Write("roster ERROR " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void EnsureEnabled(Frame f)
        {
            if (_enableChecks >= 3) return;   // first frames of a session only
            ++_enableChecks;
            foreach (var pair in Found)
            {
                bool on = pair.Value.IsEnabledInHierarchy(f);
                if (!on)
                {
                    pair.Value.Enable(f);
                    Write("ENABLED " + pair.Key + " (was off); now=" + pair.Value.IsEnabledInHierarchy(f));
                }
                else if (_enableChecks == 1) Write(pair.Key + " enabled");
            }
        }

        private static void TryGrant(Frame f)
        {
            var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref _heroRaw)) };
            if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(f, hero).IsValid) { _heroFrames = 0; return; }
            if (++_heroFrames < NecromancyPolicy.GrantSettleFrames) return;   // let the saved inventory finish loading
            string name = HeroName(f, hero);
            if (!NecromancyPolicy.IsTargetCharacter(_targetCharacter, name))
            {
                if (hero.Raw != _lastRejectedHero) { _lastRejectedHero = hero.Raw; Write("grant waiting: loaded character '" + name + "' is not '" + _targetCharacter + "'"); }
                return;
            }
            _grantedName = name;
            _grantDone = true;   // one attempt per character whatever happens below
            Write("grant target character '" + name + "' hero=" + hero.Raw);
            try { LogRuneTable(f); } catch (Exception e) { VisualError("rune-table", e); }
            try { ForceTomeRunes(f, hero); } catch (Exception e) { Error("force-tome", e); }
        }

        private static ulong _lastRejectedHero;
        private static volatile string _grantedName = "";

        private static string HeroName(Frame f, EntityRef hero)
        {
            try
            {
                if (RuntimeCharacterDataAPI.TryGetCharacterRef(f, hero, out RuntimeCharacterReference character))
                    return SavesAPIReferenceExtensions.GetName(character, f) ?? "";
            }
            catch (Exception e) { VisualError("hero-name", e); }
            return "";
        }

        private static T Asset<T>(Frame f, long guid) where T : AssetObject =>
            f.Context.ResourceManager.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();

        private static string RuneRefText(Frame f, long itemGuid)
        {
            RuneDataRef r = RunesAPI.GetRune(f, new AssetRefHeroItemData { Id = new AssetGuid { Value = itemGuid } });
            string data = "";
            if (!r.IsDefault) { var d = r.Get(f); data = d == null ? " data=null" : " data=" + d.Guid.Value + " utility=" + d.IsUtility; }
            return "index=" + r.m_index + " default=" + r.IsDefault + data;
        }

        // Which runes the runtime rune table knows, compared with the released Heal rune.
        private static void LogRuneTable(Frame f)
        {
            Write("rune-ref heal(released) " + RuneRefText(f, NecromancyPolicy.ReleasedHealRune));
            for (int i = 0; i < NecromancyPolicy.RunedTome.Length; ++i)
                Write("rune-ref " + NecromancyPolicy.RuneKeys[i] + " " + RuneRefText(f, NecromancyPolicy.RunedTome[i]));
            var all = f.ItemStatsSystem?.GetOrInitializeAllRunes(f);
            if (all == null) { Write("all-runes list unavailable"); return; }
            var found = new List<string>();
            for (int i = 0; i < all.Count; ++i)
            {
                var r = all[i];
                if (r == null) continue;
                long g = r.Guid.Value;
                if (NecromancyPolicy.IsNecromancyRune(g) || g == NecromancyPolicy.ReleasedHealRune) found.Add(g.ToString());
            }
            Write("all-runes count=" + all.Count + "; contains necro/heal: [" + string.Join(", ", found) + "]");
        }

        // Writes the three runes straight into the tome's WeaponComponent rune slots. The native layout
        // is checked against the interop struct first; any mismatch aborts before a single byte is written.
        private static unsafe void ForceTomeRunes(Frame f, EntityRef hero)
        {
            var tomeData = Asset<HeroItemData>(f, NecromancyPolicy.TomeOfHealing);
            EntityRef tome = tomeData == null ? default : InventoryAPI.GetFirstItemOfType(f, hero, tomeData);
            if (!tome.IsValid && tomeData != null)
            {
                tome = ItemsAPI.Create(f, tomeData, 1, ItemRarity.Gold, NewInventoryItemSource.Loot);
                bool added = tome.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, tome, NewInventoryItemSource.Loot, false);
                Write("force created gold Tome of Healing entity=" + tome.Raw + " added=" + added);
            }
            if (!tome.IsValid) { Write("force SKIP no Tome of Healing"); return; }
            var indices = new int[NecromancyPolicy.RunedTome.Length];
            for (int r = 0; r < indices.Length; ++r)
                indices[r] = RunesAPI.GetRune(f, new AssetRefHeroItemData { Id = new AssetGuid { Value = NecromancyPolicy.RunedTome[r] } }).m_index;
            WriteTomeRunes(f, hero, tome, NecromancyPolicy.RuneKeys, indices);
        }

        // Layout-checked direct write of rune table indices into free, non-static, non-unique tome slots,
        // then ArmamentReload. Returns how many runes ended up in the tome (written or already present).
        private static unsafe int WriteTomeRunes(Frame f, EntityRef hero, EntityRef tome, string[] keys, int[] indices)
        {
            if (!EntityRefExtensions.Has<WeaponComponent>(tome, f)) { Write("force SKIP tome has no WeaponComponent"); return 0; }
            var wc = EntityRefExtensions.Get<WeaponComponent>(tome, f);
            if (wc == null) { Write("force SKIP WeaponComponent pointer null"); return 0; }

            int slotSize = HeroRuneSlot.SIZE, wcSize = WeaponComponent.SIZE, count = Constants.MaxRuneSlots, unique = Constants.UniqueRuneSlotIndex;
            int offSlots = (int)Marshal.OffsetOf<WeaponComponent>("_RuneSlots_");
            int offStatic = (int)Marshal.OffsetOf<HeroRuneSlot>(nameof(HeroRuneSlot.IsStaticSlot));
            int offUnlocked = (int)Marshal.OffsetOf<HeroRuneSlot>(nameof(HeroRuneSlot.Unlocked));
            int offRune = (int)Marshal.OffsetOf<HeroRuneSlot>(nameof(HeroRuneSlot.Rune));
            string layout = "layout slotSize=" + slotSize + " managed=" + Marshal.SizeOf<HeroRuneSlot>() + " wcSize=" + wcSize +
                            " managedWc=" + Marshal.SizeOf<WeaponComponent>() + " offSlots=" + offSlots + " static/unlocked/rune=" +
                            offStatic + "/" + offUnlocked + "/" + offRune + " count=" + count + " unique=" + unique + " class=" + (int)wc->Class;
            Write("force " + layout);
            if (!NecromancyPolicy.SlotLayoutOk(slotSize, Marshal.SizeOf<HeroRuneSlot>(), wcSize, Marshal.SizeOf<WeaponComponent>(), offSlots, count,
                    offStatic, offUnlocked, offRune))
            { Write("force ABORT layout mismatch; nothing written"); return 0; }

            byte* slots = (byte*)wc + offSlots;
            int Read(int s, int off) => *(int*)(slots + s * slotSize + off);
            string State()
            {
                var parts = new List<string>();
                for (int s = 0; s < count; ++s) parts.Add(s + "{st=" + Read(s, offStatic) + ",un=" + Read(s, offUnlocked) + ",rune=" + Read(s, offRune) + "}");
                return string.Join(" ", parts);
            }
            Write("force before " + State());
            for (int s = 0; s < count; ++s)
                if ((uint)Read(s, offStatic) > 1 || (uint)Read(s, offUnlocked) > 1) { Write("force ABORT slot " + s + " bool fields not 0/1; nothing written"); return 0; }

            int empty = new RuneDataRef().m_index;
            var written = new List<string>();
            int placed = 0;
            for (int r = 0; r < indices.Length; ++r)
            {
                int index = indices[r];
                if (index == empty) { written.Add(keys[r] + "=no-rune-index"); continue; }
                bool present = false;
                for (int s = 0; s < count; ++s) if (Read(s, offRune) == index) present = true;
                if (present) { written.Add(keys[r] + "=already"); ++placed; continue; }
                int target = -1;
                for (int s = 0; s < count && target < 0; ++s)
                    if (s != unique && Read(s, offStatic) == 0 && Read(s, offRune) == empty) target = s;
                if (target < 0) { written.Add(keys[r] + "=no-free-slot"); continue; }
                *(int*)(slots + target * slotSize + offUnlocked) = 1;
                *(int*)(slots + target * slotSize + offRune) = index;
                ++placed;
                written.Add(keys[r] + "=slot" + target + "(index " + index + ", HasRune=" + RunesAPI.Weapon.HasRune(f, tome, target) + ")");
            }
            Write("FORCED tome entity=" + tome.Raw + ": " + string.Join(", ", written));
            Write("force after " + State());
            try
            {
                RunesAPI.Weapon.ApplyRuneModification(f, RuneModificationType.ArmamentReload, tome, 0, default, hero);
                Write("force ArmamentReload requested");
            }
            catch (Exception e) { Write("force ArmamentReload failed " + e.GetType().Name + ": " + e.Message); }
            return placed;
        }

        // ---- raised minion tint ------------------------------------------------------------
        // The shipped RaisedMinionVisualEffect (tint/overlay from RaisedMinionComponent) is never put on
        // enemy prefabs because the feature was not released. Track minions from the simulation and
        // attach the effect to their EntityView on the main thread.

        private static readonly ConcurrentDictionary<ulong, long> Minions = new();
        private sealed record VisualEffectBinding(Il2CppMoon.Forsaken.EntityView View, UnityEngine.Component Component, int ComponentId, bool Owned)
        {
            internal readonly int ViewId = View.GetInstanceID();
        }
        private static readonly Dictionary<ulong, VisualEffectBinding> AddedEffects = new();
        private static readonly Dictionary<int, UnityEngine.Component> OwnedEffects = new();
        private static readonly Dictionary<int, UnityEngine.Component> PendingEffectDestroy = new();
        private static readonly Dictionary<ulong, EntityView> RecentlyBoundLookViews = new();
        private static readonly Dictionary<ulong, EntityView> VisualViewScratch = new();
        private static readonly HashSet<ulong> VisualMissingScratch = new();
        private static readonly Dictionary<ulong, bool?> VisualVerificationScratch = new();
        private static readonly List<KeyValuePair<int, UnityEngine.Component>> VisualComponentScratch = new();
        private static readonly List<KeyValuePair<ulong, VisualEffectBinding>> VisualBindingScratch = new();
        private static readonly Dictionary<IntPtr, int> TintAttempts = new(), TintSuccesses = new();
        private static int _tintGiveUps;
        private static IntPtr _tintInFlight;
        private static bool _visualsOn;
        private static volatile bool _visualsDisabled;
        private static int _visualErrors;
        private static int _visualTick, _visualLogs, _effectLogs;
        private static NecromancyIntervalGate _visualFallbackScanGate;
        private static int _raisedMinionComponentIndex = -1;
        private static bool _navDiagnosticsEnabled;

        internal static bool HasRaisedMinionsInFrame(Frame f)
        {
            if (f == null) return false;
            int idx = _raisedMinionComponentIndex;
            if (idx <= 0)
            {
                idx = ComponentTypeId.GetComponentIndex("RaisedMinionComponent");
                if (idx <= 0) return true;
                _raisedMinionComponentIndex = idx;
            }
            return f.ComponentCount(idx, true) > 0;
        }

        private static void InstallMinionVisuals()
        {
            var visualHarmony = new HarmonyLib.Harmony("NRFW.Necromancy.MinionVisuals");
            try
            {
                Patch(visualHarmony, typeof(RaisedMinionSystem), "GetMinionFormationSlot", new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) },
                    nameof(AfterFormationSlot), typeof(int));
                Patch(visualHarmony, typeof(Il2CppMoon.Forsaken.RaisedMinionVisualEffect), "ApplyTintEffect", Type.EmptyTypes, nameof(AfterApplyTint));
                PatchPrefix(visualHarmony, typeof(Il2CppMoon.Forsaken.RaisedMinionVisualEffect), "ApplyTintEffect", Type.EmptyTypes, nameof(BeforeApplyTint), typeof(void));
                InstallMinionLook(visualHarmony);
                try
                {
                    Patch(visualHarmony, typeof(Il2CppMoon.Forsaken.CharacterViewEffects), "OnDamageResolved", new[] { typeof(EventDamageResolved) },
                        nameof(AfterCharacterDamageResolvedInstance));
                    Write("minion hit diagnostics installed");
                    Patch(visualHarmony, typeof(Il2CppMoon.Forsaken.HeroView), "OnDamageResolved", new[] { typeof(EventDamageResolved) },
                        nameof(AfterHeroDamageResolved));
                    Write("hero hit diagnostics installed");
                }
                catch (Exception e) { Write("minion hit diagnostics FAILED " + e.GetType().Name + ": " + e.Message); }
                _visualsOn = true;
                Write("minion-visuals hooks installed");
            }
            catch (Exception e) { visualHarmony.UnpatchSelf(); Write("minion-visuals hook FAILED " + e.GetType().Name + ": " + e.Message); }
        }

        private static void AfterFormationSlot(Frame __0, EntityRef __1, EntityRef __2, ref int __result)
        {
            if (__0 == null || !__2.IsValid || IsHotSlimmed(__0)) return;
            // T-013 spacing: a ringed minion always uses slot 0 (its own bearing, 1x radius); see NecromancyPolicy.AssignRings.
            if (SpacingRings.Count != 0 && SpacingRings.ContainsKey(__2.Raw)) __result = 0;
            Minions[__2.Raw] = Environment.TickCount64;
            if (__0.IsVerified) RememberRaisedDamageSource(__0, __2);
            if (__0.IsVerified && !MinionBirth.ContainsKey(__2.Raw) && !Expired.Contains(__2.Raw))
                MinionBirth[__2.Raw] = __0.TimeSinceStart.RawValue;
            if (__0.IsVerified && !TeamChecked.Contains(__2.Raw)) { TeamChecked.Add(__2.Raw); try { SetMinionTeam(__0, __1, __2); } catch (Exception e) { Error("minion-team", e); } }
        }

        // ---- minion team (T-006) ------------------------------------------------------------
        // Raised minions join the hero team (teamDataPlayers, HasFriendlyFire=true), so their hits on the
        // hero and the hero's on them go through friendly fire. teamDataPlayersNoFF is the shipped player
        // team without friendly fire. Only the minion's TeamComponent.Data is changed; damage code is untouched.

        private static readonly HashSet<ulong> TeamChecked = new();   // sim thread only
        private static string _teamMode = NecromancyPolicy.TeamModePlayersNoFF;

        private static unsafe long ReadTeam(Frame f, EntityRef e)
        {
            if (!e.IsValid || !EntityRefExtensions.Has<TeamComponent>(e, f)) return 0;
            var t = EntityRefExtensions.Get<TeamComponent>(e, f);
            return t == null ? 0 : t->Data.Id.Value;
        }

        private static unsafe void SetMinionTeam(Frame f, EntityRef owner, EntityRef minion)
        {
            long minionTeam = ReadTeam(f, minion), ownerTeam = ReadTeam(f, owner);
            long target = NecromancyPolicy.MinionTeamTarget(_teamMode, minionTeam);
            if (target == 0)
            {
                Write("minion-team keep entity=" + minion.Raw + " team=" + NecromancyPolicy.TeamName(minionTeam) + " owner=" + NecromancyPolicy.TeamName(ownerTeam) + " mode=" + _teamMode + " npc=" + MinionNpcText(f, minion));
                return;
            }
            var t = EntityRefExtensions.Get<TeamComponent>(minion, f);
            t->Data = new AssetRefTeamData { Id = new AssetGuid { Value = target } };
            Write("minion-team SET entity=" + minion.Raw + " " + NecromancyPolicy.TeamName(minionTeam) + " -> " + NecromancyPolicy.TeamName(ReadTeam(f, minion)) +
                  " (owner " + NecromancyPolicy.TeamName(ownerTeam) + ") npc=" + MinionNpcText(f, minion));
        }

        // ---- read-only damage diagnostics (T-006) ---------------------------------------------
        // CharacterViewEffects.OnDamageResolved receives the resolved event object; nothing here changes damage.

        private static int _hitLogs;

        private static void AfterCharacterDamageResolvedInstance(EventDamageResolved __0) => AfterCharacterDamageResolved(__0);

        // 0.12.0 playtest: the maintainer still lost health near minions but no hero/minion HIT was logged.
        // Log every hit on the local hero with all source proxies so the real attacker (minion, its projectile or
        // cascade, or an enemy) and the damage TargetGroup are visible. Read-only.
        private static int _heroHitLogs;

        private static void AfterHeroDamageResolved(EventDamageResolved __0)
        {
            if (__0 == null || !_enabled || _visualsDisabled) return;
            try
            {
                ulong hero = unchecked((ulong)Interlocked.Read(ref _heroRaw));
                if (hero == 0 || __0.HitEntity.Raw != hero) return;
                if (Interlocked.Increment(ref _heroHitLogs) > 400) return;
                var damage = __0.Damage;
                string sources = DescribeProxies(__0, hero, out bool anyMinion);
                Write("HERO HIT taken=" + (__0.Response.AmountTaken.RawValue / 65536.0).ToString("0.##") + " type=" + __0.Response.Type +
                      " group=" + damage.TargetGroup + " flags=" + damage.Flags + " school=" + damage.School +
                      (anyMinion ? " FROM-MINION" : "") + " " + sources);
            }
            catch (Exception ex) { VisualError("hero-hit-log", ex); }
        }

        // 0.13.0 playtest: proxy.Main / TryGetProxyOfType returned 0..4 instead of entity refs. The interop struct
        // models PayloadProxyGroup's fixed proxy buffer as one element, so the managed copy is truncated. Read the
        // proxy slots straight from the native event object instead (layout resolved from IL2CPP at runtime).
        private static int _proxyLayout;   // 0 = unresolved, 1 = ok, -1 = unusable
        private static int _offDamage, _offProxy, _offSlots, _offSlotIndex, _slotCount;

        private static bool ResolveProxyLayout()
        {
            if (_proxyLayout != 0) return _proxyLayout > 0;
            _proxyLayout = -1;
            uint align = 0;
            IntPtr evt = Il2CppInterop.Runtime.Il2CppClassPointerStore<EventDamageResolved>.NativeClassPtr;
            IntPtr dmg = Il2CppInterop.Runtime.Il2CppClassPointerStore<Damage>.NativeClassPtr;
            IntPtr ppg = Il2CppInterop.Runtime.Il2CppClassPointerStore<PayloadProxyGroup>.NativeClassPtr;
            if (evt == IntPtr.Zero || dmg == IntPtr.Zero || ppg == IntPtr.Zero) { Write("proxy layout: class missing"); return false; }
            IntPtr fDamage = Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_field_from_name(evt, "Damage");
            IntPtr fProxy = Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_field_from_name(dmg, "Proxy");
            IntPtr fSlots = Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_field_from_name(ppg, "_m_proxies_");
            IntPtr fIndex = Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_field_from_name(ppg, "m_availableProxySlotIndex");
            if (fDamage == IntPtr.Zero || fProxy == IntPtr.Zero || fSlots == IntPtr.Zero || fIndex == IntPtr.Zero) { Write("proxy layout: field missing"); return false; }
            int header = 2 * IntPtr.Size;   // value-type field offsets include the object header
            _offDamage = (int)Il2CppInterop.Runtime.IL2CPP.il2cpp_field_get_offset(fDamage);
            _offProxy = (int)Il2CppInterop.Runtime.IL2CPP.il2cpp_field_get_offset(fProxy) - header;
            _offSlots = (int)Il2CppInterop.Runtime.IL2CPP.il2cpp_field_get_offset(fSlots) - header;
            _offSlotIndex = (int)Il2CppInterop.Runtime.IL2CPP.il2cpp_field_get_offset(fIndex) - header;
            int ppgSize = Il2CppInterop.Runtime.IL2CPP.il2cpp_class_value_size(ppg, ref align);
            int damageSize = Il2CppInterop.Runtime.IL2CPP.il2cpp_class_value_size(dmg, ref align);
            _slotCount = (ppgSize - _offSlots) / 8;
            bool ok = NecromancyPolicy.ProxyLayoutOk(_offDamage, _offProxy, ppgSize, damageSize, _offSlots, _offSlotIndex, _slotCount);
            Write("proxy layout " + (ok ? "OK" : "REJECTED") + ": event.Damage@" + _offDamage + " Damage.Proxy@" + _offProxy + " size " + damageSize +
                  "; proxies@" + _offSlots + " slotIndex@" + _offSlotIndex + " group size " + ppgSize + " slots=" + _slotCount);
            _proxyLayout = ok ? 1 : -1;
            return ok;
        }

        private static string DescribeProxies(EventDamageResolved e, ulong hero, out bool anyMinion)
        {
            anyMinion = false;
            if (!ResolveProxyLayout()) return "sources=?";
            IntPtr group = IntPtr.Add(e.Pointer, _offDamage + _offProxy);
            int used = Marshal.ReadInt32(group, _offSlotIndex);
            var parts = new List<string>();
            for (int i = 0; i < _slotCount; i++)
            {
                ulong raw = unchecked((ulong)Marshal.ReadInt64(group, _offSlots + i * 8));
                if (raw == 0) continue;
                bool m = Minions.ContainsKey(raw);
                anyMinion |= m;
                parts.Add(i + ":" + raw + (m ? "(MINION)" : raw == hero ? "(HERO)" : ""));
            }
            return "used=" + used + " sources=[" + string.Join(" ", parts) + "]";
        }

        private static void AfterCharacterDamageResolved(EventDamageResolved e)
        {
            if (e == null || !_enabled || _visualsDisabled) return;
            try
            {
                ulong hit = e.HitEntity.Raw, hero = unchecked((ulong)Interlocked.Read(ref _heroRaw));
                bool hitMinion = Minions.ContainsKey(hit), hitHero = hit == hero;
                if (!hitMinion || hitHero) return;   // hero hits are logged by AfterHeroDamageResolved
                string sources = DescribeProxies(e, hero, out bool srcMinion);
                bool srcHero = sources.Contains("(HERO)");
                if (!(srcHero || srcMinion)) return;   // enemy vs minion is expected damage
                if (Interlocked.Increment(ref _hitLogs) > 40) return;
                Write("HIT minion=" + hit + " by " + (srcHero ? "hero" : "minion") + " taken=" + (e.Response.AmountTaken.RawValue / 65536.0).ToString("0.##") +
                      " type=" + e.Response.Type + " " + sources);
            }
            catch (Exception ex) { VisualError("hit-log", ex); }
        }

        // 0.12.0 playtest: on darakMutantView, CollectRenderers threw inside ApplyTintEffect every frame (~45/s,
        // 26k errors). The postfix only runs when the native call returns, so attempts without a success mean it is
        // throwing. After 3 failed attempts the component is disabled and never retried.
        private static bool BeforeApplyTint(Il2CppMoon.Forsaken.RaisedMinionVisualEffect __instance)
        {
            if (_visualsDisabled) return false;
            if (__instance == null) return false;
            IntPtr key = __instance.Pointer;
            TintAttempts.TryGetValue(key, out int attempts);
            TintSuccesses.TryGetValue(key, out int ok);
            if (!NecromancyPolicy.ShouldRetryTint(attempts, ok))
            {
                try
                {
                    __instance.enabled = false;
                    if (Interlocked.Increment(ref _tintGiveUps) <= 10)
                        Write("tint GAVE UP after " + attempts + " failed attempts on go=" + __instance.gameObject.name + "; component disabled");
                }
                catch { }
                return false;
            }
            TintAttempts[key] = attempts + 1;
            // Shipped CollectRenderers throws NRE when CharacterAvatarView != null and ModelGroup == null
            // (e.g. sirenSmallViewVariant / darakMutantView). Pre-filling m_renderers makes ApplyTintEffect
            // skip CollectRenderers safely.
            try
            {
                // A handoff can leave the old view with an empty filtered native cache. Recollect
                // on its next application, including the ModelGroup-null fallback below.
                if (__instance.m_renderers is { Length: 0 }) __instance.m_renderers = null;
                if (__instance.m_renderers == null)
                {
                    var avatar = __instance.m_entityView?.TryCast<Il2CppMoon.Forsaken.CharacterView>()?.CharacterAvatarView;
                    if (avatar != null && avatar.ModelGroup == null)
                    {
                        var found = __instance.gameObject.GetComponentsInChildren<UnityEngine.Renderer>(true);
                        if (found != null)
                        {
                            var filtered = new List<UnityEngine.Renderer>(found.Length);
                            foreach (var r in found)
                                if (r != null && r.TryCast<UnityEngine.ParticleSystemRenderer>() == null)
                                    filtered.Add(r);
                            var arr = new Il2CppReferenceArray<UnityEngine.Renderer>(filtered.Count);
                            for (int i = 0; i < filtered.Count; i++) arr[i] = filtered[i];
                            __instance.m_renderers = arr;
                            if (++_visualLogs <= 150)
                                Write("tint PREFILL m_renderers=" + arr.Length + " on go=" + __instance.gameObject.name + " (ModelGroup=null)");
                        }
                    }
                }
                FenceNativeApply(__instance);
            }
            catch (Exception e) { VisualError("tint-prefill", e); return false; }
            _tintInFlight = key;   // the postfix counts a success only for a call that really ran
            return true;
        }

        private static void RemoveAddedEffect(ulong minion, string reason, bool obsoleteView = false)
        {
            if (!AddedEffects.TryGetValue(minion, out var entry)) return;
            try
            {
                if (entry.Component != null)
                {
                    var effectView = entry.Component.TryCast<Il2CppMoon.Forsaken.RaisedMinionVisualEffect>()?.m_entityView;
                    var currentView = effectView != null ? effectView : entry.View;
                    ulong current = currentView != null ? currentView.EntityRef.Raw : 0;
                    bool stillSameView = currentView != null && entry.View != null &&
                                         currentView.GetInstanceID() == entry.View.GetInstanceID();
                    bool? currentRaised = current != 0 ? VerifiedRaisedLookEntity(current) : null;
                    RestoreMinionLook(entry.Component.Pointer, reason, minion, entry.ViewId);
                    if (current != minion && currentRaised == true)
                        Minions[current] = Environment.TickCount64;
                    // Keep watching an owned effect whose rebound owner is still unknown. Otherwise it could
                    // become an ordinary enemy with a plugin component that no longer has any cleanup handle.
                    if (entry.Owned && current != 0 && current != minion && currentRaised == null && currentView != null)
                        return;
                    AddedEffects.Remove(minion);
                    if (current == minion || currentRaised != true)
                    {
                        TintAttempts.Remove(entry.Component.Pointer);
                        TintSuccesses.Remove(entry.Component.Pointer);
                    }
                    if (entry.Owned && !PendingEffectDestroy.ContainsKey(entry.ComponentId))
                    {
                        bool destroy = currentView == null || current == 0 || obsoleteView && stillSameView && current == minion ||
                            MinionVisualLifetimePolicy.MayDestroyOwned(current == minion, currentRaised);
                        if (destroy)
                        {
                            PendingEffectDestroy[entry.ComponentId] = entry.Component;
                            OwnedEffects.Remove(entry.ComponentId);
                            // Destroy is deferred. Never choose this exact instance for a later pool rebind.
                            var behaviour = entry.Component.TryCast<UnityEngine.Behaviour>();
                            if (behaviour != null) behaviour.enabled = false;
                            UnityEngine.Object.Destroy(entry.Component);
                        }
                    }
                }
                else AddedEffects.Remove(minion);
                if (++_visualLogs <= 150)
                    Write("tint DETACHED entity=" + minion + " reason=" + reason + " owned=" + entry.Owned +
                          " componentId=" + entry.ComponentId);
            }
            catch (Exception e) { VisualError("tint-remove", e); }
        }

        private static void AfterApplyTint(Il2CppMoon.Forsaken.RaisedMinionVisualEffect __instance)
        {
            if (_visualsDisabled || __instance == null || __instance.Pointer != _tintInFlight) return;   // skipped by the prefix: not a success
            _tintInFlight = IntPtr.Zero;
            TintSuccesses.TryGetValue(__instance.Pointer, out int ok);
            TintSuccesses[__instance.Pointer] = ok + 1;
            // Stock effects can become visible without a formation-slot call (e.g. a stationary Boss).
            // Seed only this component's verified current entity; the periodic scan remains bounded.
            try
            {
                ulong raw = __instance.m_entityView?.EntityRef.Raw ?? 0;
                if (raw != 0 && VerifiedRaisedLookEntity(raw) == true)
                    Minions[raw] = Environment.TickCount64;
            }
            catch (Exception e) { VisualError("tint-seed", e); }
            ApplyLook(__instance);
            if (Interlocked.Increment(ref _effectLogs) > 20) return;
            try
            {
                var r = __instance.m_renderers;
                Write("tint ApplyTintEffect applied=" + __instance.m_effectApplied + " color=" + __instance.m_tintColor +
                      " renderers=" + (r == null ? -1 : r.Length) + " action=" + __instance.m_raiseActionGuid.Value);
            }
            catch (Exception e) { VisualError("tint-log", e); }
        }

        // The stock LateUpdate clears m_effectApplied once the view's entity has no RaisedMinionComponent; a pooled
        // (inactive) view stops updating, so it must also be active to count.
        private static bool MinionEffectLive(ulong minion, Il2CppMoon.Forsaken.EntityView currentView = null)
        {
            try
            {
                if (!AddedEffects.TryGetValue(minion, out var entry) || entry.View == null || entry.Component == null) return false;
                var effect = entry.Component.TryCast<Il2CppMoon.Forsaken.RaisedMinionVisualEffect>();
                return effect != null && effect.m_entityView != null &&
                       effect.m_entityView.GetInstanceID() == entry.View.GetInstanceID() &&
                       entry.View.EntityRef.Raw == minion && entry.View.gameObject.activeInHierarchy &&
                       (currentView == null || entry.View.GetInstanceID() == currentView.GetInstanceID()) &&
                       effect.isActiveAndEnabled && effect.m_effectApplied;
            }
            catch { return false; }
        }

        private static void ObserveBoundLookView(Il2CppMoon.Forsaken.EntityView view, ulong raw)
        {
            if (view == null || raw == 0 || (!Minions.ContainsKey(raw) && !AddedEffects.ContainsKey(raw))) return;
            RecentlyBoundLookViews[raw] = view;
            _visualTick = 19; // next OnUpdate repairs the new binding without waiting for the normal interval
        }

        private static bool IsActiveMinionView(EntityView view, ulong raw) =>
            view != null && view.EntityRef.Raw == raw && view.gameObject.activeInHierarchy;

        private static bool TryGetTrackedMinionView(ulong raw, out EntityView view) =>
            Il2CppMoon.Forsaken.EntityViewTracker.TryGetByEntityRef(new EntityRef { Raw = raw }, out view) &&
            view != null && view.IsBoundToEntity && view.EntityRef.Raw == raw && view.gameObject.activeInHierarchy;

        private static bool CollectKnownLookView(ulong raw)
        {
            if (VisualViewScratch.ContainsKey(raw)) return true;
            if (AddedEffects.TryGetValue(raw, out var binding) && IsActiveMinionView(binding.View, raw))
                VisualViewScratch[raw] = binding.View;
            else if (TryGetTrackedMinionView(raw, out var view))
                VisualViewScratch[raw] = view;
            else return false;
            return true;
        }

        private static void EnsureMinionVisuals()
        {
            try
            {
                long now = Environment.TickCount64;
                VisualComponentScratch.AddRange(OwnedEffects);
                foreach (var pair in VisualComponentScratch)
                    if (pair.Value == null) OwnedEffects.Remove(pair.Key);
                VisualComponentScratch.Clear();
                VisualComponentScratch.AddRange(PendingEffectDestroy);
                foreach (var pair in VisualComponentScratch)
                    if (pair.Value == null) PendingEffectDestroy.Remove(pair.Key);
                VisualComponentScratch.Clear();
                // A pooled view can change EntityRef without changing its component pointer. Detach its old
                // owner before any new owner's look is applied, so late cleanup cannot undo the new tint.
                VisualBindingScratch.AddRange(AddedEffects);
                foreach (var pair in VisualBindingScratch)
                {
                    var binding = pair.Value;
                    var effectView = binding.Component != null
                        ? binding.Component.TryCast<Il2CppMoon.Forsaken.RaisedMinionVisualEffect>()?.m_entityView : null;
                    if (binding.View == null || binding.Component == null || binding.View.EntityRef.Raw != pair.Key ||
                        effectView != null && (effectView.EntityRef.Raw != pair.Key || effectView.GetInstanceID() != binding.View.GetInstanceID()))
                        RemoveAddedEffect(pair.Key, "view-rebound");
                }
                PumpMinionLook(now);
                if (Minions.IsEmpty && AddedEffects.Count == 0)
                {
                    RecentlyBoundLookViews.Clear();
                    _visualFallbackScanGate = default;
                    return;
                }
                bool? Verified(ulong raw)
                {
                    if (!VisualVerificationScratch.TryGetValue(raw, out var result))
                        VisualVerificationScratch[raw] = result = VerifiedRaisedLookEntity(raw);
                    return result;
                }
                var currentViews = VisualViewScratch;
                // Keep a live tracked instance unless BindToEntity named a successor.
                foreach (var pair in RecentlyBoundLookViews)
                    if (IsActiveMinionView(pair.Value, pair.Key) && (Minions.ContainsKey(pair.Key) || AddedEffects.ContainsKey(pair.Key)))
                        currentViews[pair.Key] = pair.Value;
                RecentlyBoundLookViews.Clear();
                foreach (var pair in Minions)
                    if (!CollectKnownLookView(pair.Key)) VisualMissingScratch.Add(pair.Key);
                if (VisualMissingScratch.Count != 0 &&
                    _visualFallbackScanGate.TryTake(now, NecromancyPolicy.MissingViewFallbackScanIntervalMs))
                {
                    // Throttled fallback (1.5 s) if a relevant view escaped both binding and tracker.
                    var views = UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<EntityView>());
                    if (views != null)
                        foreach (var obj in views)
                        {
                            var view = obj?.TryCast<EntityView>();
                            if (view == null) continue;
                            ulong raw = view.EntityRef.Raw;
                            if (VisualMissingScratch.Contains(raw))
                                currentViews[raw] = view;
                        }
                }
                var effectType = Il2CppInterop.Runtime.Il2CppType.Of<Il2CppMoon.Forsaken.RaisedMinionVisualEffect>();
                foreach (var pair in currentViews)
                {
                    ulong raw = pair.Key;
                    var view = pair.Value;
                    bool? verified = Verified(raw);
                    if (!Minions.TryGetValue(raw, out long seen)) continue;
                    var retention = MinionVisualLifetimePolicy.Retention(verified, MinionEffectLive(raw, view), now - seen);
                    if (retention == MinionVisualRetention.OrdinaryEntity)
                    {
                        // A predicted spawn can appear before the confirmed frame. Preserve its recent hook
                        // timestamp, but never attach a ghost effect on evidence saying ordinary.
                        // Native removal and pool cleanup already cover an existing effect. Restoring
                        // here would strip a newly predicted summon before its first confirmation.
                        continue;
                    }
                    if (retention == MinionVisualRetention.Expired) continue;
                    if (AddedEffects.TryGetValue(raw, out var tracked))
                    {
                        if (tracked.View != null && tracked.Component != null &&
                            MinionVisualLifetimePolicy.SameBinding(raw, view.EntityRef.Raw,
                                tracked.View.GetInstanceID(), view.GetInstanceID(),
                                tracked.ComponentId, tracked.Component.GetInstanceID()))
                        {
                            if (verified == true)
                                RepairVerifiedLook(tracked.Component.TryCast<Il2CppMoon.Forsaken.RaisedMinionVisualEffect>());
                            continue;
                        }
                        RemoveAddedEffect(raw, "view-switched", obsoleteView: true);
                        if (AddedEffects.ContainsKey(raw)) continue; // previous owner still awaits a confirmed frame
                    }
                    var go = view.gameObject;
                    UnityEngine.Component existing = null;
                    foreach (var candidate in go.GetComponents(effectType))
                        if (candidate != null && !PendingEffectDestroy.ContainsKey(candidate.GetInstanceID()))
                        {
                            existing = candidate;
                            break;
                        }
                    if (existing == null)
                    {
                        existing = go.AddComponent(effectType);
                        int id = existing.GetInstanceID();
                        OwnedEffects[id] = existing;
                        AddedEffects[raw] = new VisualEffectBinding(view, existing, id, true);
                        if (++_visualLogs <= 150) Write("tint ATTACHED RaisedMinionVisualEffect to minion entity=" + raw + " go=" + go.name);
                    }
                    else
                    {
                        int id = existing.GetInstanceID();
                        bool owned = OwnedEffects.TryGetValue(id, out var ownedComponent) &&
                                     ownedComponent != null && ownedComponent.Pointer == existing.Pointer;
                        AddedEffects[raw] = new VisualEffectBinding(view, existing, id, owned);
                        if (++_visualLogs <= 150) Write("tint minion entity=" + raw + " already has RaisedMinionVisualEffect (enabled=" +
                                                       existing.TryCast<UnityEngine.Behaviour>()?.enabled + ")");
                    }
                    if (verified == true) RepairVerifiedLook(existing.TryCast<Il2CppMoon.Forsaken.RaisedMinionVisualEffect>());
                }
                foreach (var pair in Minions)
                {
                    bool? verified = Verified(pair.Key);
                    var retention = MinionVisualLifetimePolicy.Retention(verified, MinionEffectLive(pair.Key), now - pair.Value);
                    if (retention == MinionVisualRetention.Confirmed || retention == MinionVisualRetention.NativeEffect)
                    {
                        Minions[pair.Key] = now;
                        continue;
                    }
                    if (retention == MinionVisualRetention.Recent ||
                        retention == MinionVisualRetention.OrdinaryEntity && now - pair.Value <= 5000) continue;
                    // A hook on the simulation thread may have refreshed the entry since this snapshot.
                    if (Minions.TryRemove(new KeyValuePair<ulong, long>(pair.Key, pair.Value)))
                    {
                        RemoveAddedEffect(pair.Key, retention == MinionVisualRetention.OrdinaryEntity ? "confirmed-ordinary" : "stale-expired");
                    }
                }
            }
            catch (Exception e) { VisualError("minion-visuals", e); }
            finally
            {
                VisualComponentScratch.Clear();
                VisualBindingScratch.Clear();
                VisualViewScratch.Clear();
                VisualMissingScratch.Clear();
                VisualVerificationScratch.Clear();
            }
        }

        // ---- gesture reactions (T-014; T-012's Warrick roar is the default rule) --------------
        // The table in UserData/NRFWNecromancyReactions.json says which summon x which gesture -> which move. Execution is
        // T-012's playtested path: confirmed frames only, Owner read through the component pointer, NPC through
        // NpcAttachmentComponent, Has/Get<ActionComponent> (never TryGetPointer), move on ActionComponent.ActionLayer.

        private static readonly Dictionary<ulong, long> LastReaction = new();                 // sim thread only; FP raw
        private static readonly Dictionary<(ulong Minion, int Rule), int> ReactionCycle = new(); // sim thread only
        private static readonly HashSet<long> ReactionActionMissing = new();
        private static bool _roarEnabled;
        private static volatile ReactionTable _reactions;
        private static string _reactionsPath, _seedGesture, _seedAction;
        private static DateTime _reactionsStamp;
        private static int _gestureLogs;

        private static void InstallRoarCommand(MelonPreferences_Category category)
        {
            var h = new HarmonyLib.Harmony("NRFW.Necromancy.RoarAoe");
            try
            {
                _seedGesture = category.CreateEntry("roar_gesture", NecromancyPolicy.DefaultRoarGesture,
                    description: "Gesture GUID for the default Warrick rule; only used when NRFWNecromancyReactions.json does not exist yet.").Value;
                _seedAction = category.CreateEntry("roar_action", NecromancyPolicy.DefaultRoarAction,
                    description: "Action GUID for the default Warrick rule; only used when NRFWNecromancyReactions.json does not exist yet.").Value;
                if (!category.CreateEntry("roar_enabled", true,
                    description: "Gesture reactions (T-014): raised minions use moves from UserData/NRFWNecromancyReactions.json when you do a gesture.").Value) return;
                _reactionsPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, GestureReactions.FileName);
                LoadReactions(force: true);
                Patch(h, typeof(CommandProcessingSystem), "ExecutePerformGesturePlayerCommand",
                    new[] { typeof(Frame), typeof(int), typeof(PerformGesturePlayerCommand) }, nameof(AfterGestureCommand));
                _roarEnabled = true;
                Write("roar command hook installed (gesture reactions)");
            }
            catch (Exception e)
            {
                h.UnpatchSelf();
                Write("roar command hook FAILED " + e.GetType().Name + ": " + e.Message);
            }
        }

        // Writes the default table when the file is missing, then (re)loads it when it changed. A file that cannot be
        // used as a whole falls back to the built-in default rule so T-012's behaviour stays; bad rules are skipped.
        private static void LoadReactions(bool force)
        {
            if (_reactionsPath == null) return;
            long gesture = GestureReactions.SeedGuid(_seedGesture, NecromancyPolicy.DefaultRoarGesture);
            long action = GestureReactions.SeedGuid(_seedAction, NecromancyPolicy.DefaultRoarAction);
            try
            {
                if (!File.Exists(_reactionsPath))
                {
                    if (NecromancyPolicy.RoarAssetGuid(_seedGesture) == null || NecromancyPolicy.RoarAssetGuid(_seedAction) == null)
                        Write("reactions: roar_gesture/roar_action keywords are not supported (runtime asset paths are empty); seeding with GUIDs");
                    File.WriteAllText(_reactionsPath, GestureReactions.DefaultJson(gesture, action));
                    Write("reactions: wrote default table " + GestureReactions.FileName + " (gesture " + gesture + " -> action " + action + ")");
                }
                var stamp = File.GetLastWriteTimeUtc(_reactionsPath);
                if (!force && stamp == _reactionsStamp && _reactions != null) return;
                string text = File.ReadAllText(_reactionsPath);
                // Record the stamp only after a successful read, so a file locked by an editor is retried next session.
                _reactionsStamp = stamp;
                var table = GestureReactions.Parse(text, out string fileError);
                if (table == null)
                {
                    _reactions = GestureReactions.Default(gesture, action);
                    Write("reactions file INVALID (" + fileError + "); using the built-in Warrick rule");
                    return;
                }
                foreach (string err in table.Errors) Write("reactions rule REJECTED " + err);
                table = GestureReactions.WithMissingDefaults(table, GestureReactions.Default(gesture, action), out string[] supplemented);
                if (supplemented.Length > 0)
                    Write("reactions supplemented " + supplemented.Length + " missing default rule(s): " + string.Join(", ", supplemented));
                _reactions = table;
                var parts = new List<string>();
                foreach (var r in table.Rules)
                    parts.Add(r.Label + " who=" + r.Who + " gesture=" + r.Gesture + " actions=" + string.Join("/", r.Actions) +
                              " pick=" + r.Pick + " cooldown=" + r.CooldownSeconds);
                Write("reactions loaded " + table.Rules.Length + " rule(s), rejected " + table.Errors.Length + ": " + string.Join("; ", parts));
            }
            catch (Exception e)
            {
                bool had = _reactions != null;
                _reactions ??= GestureReactions.Default(gesture, action);
                Write("reactions load FAILED " + e.GetType().Name + ": " + e.Message + (had ? "; keeping the current table" : "; using the built-in Warrick rule"));
            }
        }

        // T-013: the profile chosen at spawn (boss / giant / elite / normal / default / npc:<guid>); "" until it is applied.
        private static string MinionProfileName(Frame f, EntityRef minion) => MinionProfileName(minion.Raw);

        private static unsafe void AfterGestureCommand(Frame __0, int __1, PerformGesturePlayerCommand __2)
        {
            // React only in the confirmed command stream, not during prediction/replay.
            if (!_enabled || !_roarEnabled || __0 == null || !__0.IsVerified || IsHotSlimmed(__0)) return;
            try
            {
                if (CoopSkips(__0, CoopFeature.GestureReaction, "forced gesture reactions depend on a local cooldown")) return;
                EntityRef hero = __0.GetPlayerHero(__1);
                if (!hero.IsValid || hero.Raw != unchecked((ulong)Interlocked.Read(ref _heroRaw))) return;
                var table = _reactions;
                long gestureGuid = __2.GestureData.Id.Value;
                string path = gestureGuid > 0 ? Asset<CollectableGestureData>(__0, gestureGuid)?.Path : null;
                bool match = table != null && table.HasGesture(gestureGuid);
                if (++_gestureLogs <= 60)
                    Write("gesture GUID=" + gestureGuid + " Path=" + (path ?? "<unresolved>") + " matched=" + (match ? "yes" : "no"));
                if (!match) return;

                long now = __0.TimeSinceStart.RawValue;
                int owned = 0, commanded = 0;
                var seen = new List<string>();
                var resolved = new Dictionary<long, ActionData>();
                // Candidates: the component iterator plus the minions this plugin recorded from GetMinionFormationSlot,
                // in case the interop iterator yields nothing.
                var candidates = new List<EntityRef>();
                var keys = new HashSet<ulong>();
                int fromIterator = 0;
                foreach (var pair in __0.GetComponentIterator<RaisedMinionComponent>())
                    if (keys.Add(pair.Entity.Raw)) { candidates.Add(pair.Entity); ++fromIterator; }
                foreach (var raw in Minions.Keys)
                    if (keys.Add(raw)) candidates.Add(new EntityRef { Raw = raw });
                seen.Add("iterator=" + fromIterator + " recorded=" + Minions.Count);
                var entrances = _bossSession?.Entrances.Count > 0 ? BossSessionFor(__0)?.Entrances : null;
                foreach (var minion in candidates)
                {
                    if (!EntityRefExtensions.Has<RaisedMinionComponent>(minion, __0)) { seen.Add("gone:" + minion.Raw); continue; }
                    // 0.15.4 playtest: the iterator's copied component never matched the hero (owned minions=0);
                    // read Owner through the component pointer like MinionDamage does.
                    var rc = EntityRefExtensions.Get<RaisedMinionComponent>(minion, __0);
                    ulong owner = rc == null ? 0 : rc->Owner.Raw;
                    if (owner != hero.Raw) { seen.Add("other-owner:" + owner); continue; }
                    ++owned;
                    if (entrances?.ContainsKey(minion.Raw) == true) { seen.Add(minion.Raw + "(entrance)"); continue; }
                    var npcData = MinionNpcData(__0, minion);
                    long npc = npcData?.Guid.Value ?? 0;
                    string tier = npcData == null ? "" : npcData.EnemyType.ToString();
                    string profile = MinionProfileName(__0, minion);
                    string who = NecromancyPolicy.NpcName(npc) + "/" + (tier.Length > 0 ? tier : "?");
                    var rule = GestureReactions.Match(table, gestureGuid, npc, profile, tier);
                    if (rule == null) { seen.Add(who + "(no rule)"); continue; }
                    if (LastReaction.TryGetValue(minion.Raw, out long last) && !GestureReactions.CooldownElapsed(last, now, rule.CooldownSeconds))
                    { seen.Add(who + "(cooldown " + rule.Label + ")"); continue; }
                    // 0.15.10 playtest: Frame.TryGetPointer(out T*) needs UIntPtr..ctor(IntPtr), missing at runtime
                    // (MissingMethodException). Has + Get return the pointer directly, as elsewhere in this plugin.
                    if (!EntityRefExtensions.Has<ActionComponent>(minion, __0)) { seen.Add(who + "(no-actions)"); continue; }
                    var actions = EntityRefExtensions.Get<ActionComponent>(minion, __0);
                    if (actions == null) { seen.Add(who + "(null-actions)"); continue; }

                    var cycleKey = (minion.Raw, rule.Index);
                    int cycle = ReactionCycle.TryGetValue(cycleKey, out int c) ? c : 0;
                    long actionGuid = rule.Actions[GestureReactions.PickIndex(rule.Pick, rule.Actions.Length, minion.Raw, now, cycle)];
                    // Advance before resolving: an unresolvable GUID in a cycle list is skipped next time instead of
                    // being picked forever.
                    ReactionCycle[cycleKey] = cycle + 1;
                    long effectiveActionGuid = actionGuid == GestureReactions.ExecutionerShieldDetachAction
                        ? GestureReactions.ResolveExecutionerShieldAction(actionGuid, IsExecutionerShieldDetached(__0, minion))
                        : actionGuid;
                    if (!resolved.TryGetValue(effectiveActionGuid, out var action)) resolved[effectiveActionGuid] = action = ResolveReactionAction(__0, effectiveActionGuid);
                    if (action == null) { seen.Add(who + "(action " + effectiveActionGuid + " unresolved)"); continue; }
                    ++commanded;
                    LastReaction[minion.Raw] = now;
                    try
                    {
                        int result = ForceExecute(__0, actions, action, out bool running, out int layer);
                        string note = effectiveActionGuid != actionGuid ? " (shield-toggle: attach)" : "";
                        Write("reaction minion entity=" + minion.Raw + " npc=" + who + " rule=" + rule.Label + " action GUID=" + action.Guid.Value +
                              note + " layer=" + layer + " -> " + result + " executingNow=" + running);
                        RoarTraces.Add((minion.Raw, action.Guid.Value, now, 0));
                    }
                    catch (Exception e) { Write("reaction Execute FAILED entity=" + minion.Raw + " " + e.GetType().Name + ": " + e.Message); }
                }
                if (commanded == 0)
                    Write("reaction gesture matched but no minion commanded: owned minions=" + owned + " [" + string.Join(", ", seen) + "]");
            }
            catch (Exception e)
            {
                _roarEnabled = false;
                Write("roar command DISABLED " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static unsafe int ForceExecute(Frame f, ActionComponent* actions, ActionData action, out bool running, out int layer, long startRaw = 0)
        {
            // Layer 0 is locomotion: a forced attack returned an id there but did not play in testing.
            layer = ActionComponent.ActionLayer;
            var startTime = new Il2CppPhoton.Deterministic.FP { RawValue = startRaw };
            int result = actions->Execute(f, action, null, false, startTime, layer, false, true, default);
            running = actions->IsExecutingAction(f, action);
            return result;
        }

        // Read-only follow-up: is the commanded move still executing 0.5 s and 1.5 s later? Verified end-of-frame only.
        private static readonly List<(ulong Minion, long Action, long Start, int Stage)> RoarTraces = new();

        private static unsafe void TickRoarTraces(Frame f)
        {
            if (RoarTraces.Count == 0) return;
            long now = f.TimeSinceStart.RawValue;
            for (int i = RoarTraces.Count - 1; i >= 0; --i)
            {
                var tr = RoarTraces[i];
                long due = tr.Stage == 0 ? (1L << 15) : (3L << 15);   // 0.5 s, then 1.5 s
                if (now - tr.Start < due) continue;
                var minion = new EntityRef { Raw = tr.Minion };
                string state = "gone";
                try
                {
                    if (EntityRefExtensions.Has<ActionComponent>(minion, f))
                    {
                        var ac = EntityRefExtensions.Get<ActionComponent>(minion, f);
                        var data = Asset<ActionData>(f, tr.Action);
                        state = ac == null || data == null ? "unreadable" :
                            "executing=" + ac->IsExecutingAction(f, data) + " actionLayerBusy=" + ac->IsExecuting(f, ActionComponent.ActionLayer) +
                            " baseLayerBusy=" + ac->IsExecuting(f, ActionComponent.BaseLayer);
                    }
                }
                catch (Exception e) { state = "?" + e.GetType().Name; }
                Write("reaction trace +" + (tr.Stage == 0 ? "0.5" : "1.5") + "s entity=" + tr.Minion + " action=" + tr.Action + " " + state);
                if (tr.Stage == 0) RoarTraces[i] = (tr.Minion, tr.Action, tr.Start, 1); else RoarTraces.RemoveAt(i);
            }
        }

        // Rules carry GUIDs only (runtime asset paths are empty in the release build). A GUID that is not an ActionData
        // is reported once per session with its actual type.
        private static ActionData ResolveReactionAction(Frame f, long guid)
        {
            var action = guid > 0 ? Asset<ActionData>(f, guid) : null;
            if (action == null && ReactionActionMissing.Add(guid))
            {
                string type = "missing";
                try
                {
                    var raw = guid > 0 ? f.Context.ResourceManager.GetAsset(new AssetGuid { Value = guid }) : null;
                    if (raw != null) type = raw.GetIl2CppType().FullName;
                }
                catch (Exception e) { type = "?" + e.GetType().Name; }
                Write("reaction action not resolved: " + guid + " (asset type " + type + ", needs ActionData)");
            }
            return action;
        }

        // ---- minion lifecycle: no enemy auto-regen, optional lifetime ----------------------
        // Raised minions are still NPCs, so HealthSystem.UpdateEnemyHealthRegen refilled them whenever no
        // player was in regen distance (e.g. right after a teleport). Skip it for minions. The shipped data
        // has no minion lifetime; minion_lifetime_seconds adds one (0 = unlimited).

        private static readonly Dictionary<ulong, long> MinionBirth = new();   // sim thread only; FP raw
        private static readonly HashSet<ulong> Expired = new();
        private static int _lifetimeSeconds, _regenLogs, _expireLogs;

        private static void InstallMinionLifecycle(MelonPreferences_Category category)
        {
            var entry = category.CreateEntry("minion_lifetime_seconds", NecromancyPolicy.DefaultMinionLifetimeSeconds,
                description: "Seconds a raised minion stays before it falls; 0 = until killed (original data has no limit).");
            _lifetimeSeconds = Math.Max(0, entry.Value);
            var teamEntry = category.CreateEntry("minion_team", NecromancyPolicy.TeamModePlayersNoFF,
                description: "players_noff = move raised minions from the player team to the shipped no-friendly-fire player team; native = leave the team unchanged.");
            _teamMode = (teamEntry.Value ?? "").Trim().ToLowerInvariant();
            Write("minion_team=" + _teamMode);
            var h = new HarmonyLib.Harmony("NRFW.Necromancy.MinionLifecycle");
            try
            {
                PatchPrefix(h, typeof(HealthSystem), "UpdateEnemyHealthRegen",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(HealthComponent).MakePointerType() }, nameof(BeforeEnemyRegen), typeof(void));
                Write("minion regen hook installed");
            }
            catch (Exception e) { Write("minion regen hook FAILED " + e.GetType().Name + ": " + e.Message); }
            try
            {
                PatchPrefix(h, typeof(CorpseMarkerSystem), "OnNpcDied",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(Damage), typeof(DamageResponse), typeof(int) }, nameof(BeforeNpcDied), typeof(void));
                Write("expired-minion corpse hook installed");
            }
            catch (Exception e) { Write("expired-minion corpse hook FAILED " + e.GetType().Name + ": " + e.Message); }
            Write("minion_lifetime_seconds=" + _lifetimeSeconds);
            _navDiagnosticsEnabled = category.CreateEntry("minion_nav_diagnostics", false,
                description: "Diagnostic only: hook AttachmentAPI.ResolveNavDataAttachment to log missing nav-data throws.").Value;
            if (NecromancyPolicy.ShouldInstallNavProbe(_navDiagnosticsEnabled))
            {
                try
                {
                    PatchPrefix(h, typeof(AttachmentAPI), "ResolveNavDataAttachment", new[] { typeof(Frame), typeof(EntityRef) },
                        nameof(BeforeResolveNavData), typeof(RuntimeNavigationData));
                    Write("nav-attachment probe installed (minion_nav_diagnostics=true)");
                }
                catch (Exception e) { Write("nav-attachment probe FAILED " + e.GetType().Name + ": " + e.Message); }
            }
            else
            {
                Write("nav-attachment probe disabled (minion_nav_diagnostics=false)");
            }
            var stuckEntry = category.CreateEntry("minion_stuck_teleport_in_combat", false,
                description: "true = vanilla stuck teleports; false = hold near the owner and while off-follow within teleport range, subject to the hold cap outside the near radius; each minion's profile stuck= mode refines this.");
            _stuckTeleportInCombat = stuckEntry.Value;
            _stuckHoldMaxSeconds = category.CreateEntry("minion_stuck_hold_max_seconds", 10,
                description: "Outside the near radius, seconds to hold stuck teleports without a hit in the last 5 seconds; 0 = unlimited.").Value;
            _stuckHoldNearRadius = category.CreateEntry("minion_stuck_hold_near_radius", 10f,
                description: "3D distance in meters from the owner within which stuck teleports are always held when stuck hold is enabled; 0 = disabled.").Value;
            _heightHoldMaxDy = category.CreateEntry("minion_height_hold_max_dy", 8f,
                description: "Height difference in meters up to which far/height/stuck pull-backs are held (with horizontal distance <= the teleport distance); beyond it vanilla applies; 0 = no height limit.").Value;
            _heightTeleportInRange = category.CreateEntry("minion_height_teleport_in_range", false,
                description: "true = vanilla height teleports; false = suppress them within the minion's teleport range.").Value;
            LoadMinionProfiles(category);
            _spacingEnabled = category.CreateEntry("minion_spacing", true,
                description: "T-013: give each minion of one owner its own formation ring, sized by the profile's spacing= personal radius (default boss 1.5, giant 1.2, elite 0.8, others 0.5 m), so they do not stand in one spot. false = shipped formation.").Value;
            _assistEnabled = category.CreateEntry("minion_assist_teleport", true,
                description: "T-013: while the owner is in combat with no minion nearby, teleport one minion to the owner: at once if a minion is not fighting, or when every minion is fighting and the owner's health is under minion_assist_health_ratio. false = off.").Value;
            _assistRadius = NecromancyPolicy.ClampAssistRadius(category.CreateEntry("minion_assist_radius", 6f,
                description: "Horizontal distance in meters within which a minion counts as fighting next to its owner (2 to 30).").Value);
            _assistHealthRatio = NecromancyPolicy.ClampAssistHealthRatio(category.CreateEntry("minion_assist_health_ratio", 0.5f,
                description: "Owner health fraction under which a fighting minion is pulled over when no idle minion is left (0 = never).").Value);
            _assistCooldown = NecromancyPolicy.ClampAssistCooldown(category.CreateEntry("minion_assist_cooldown_seconds", 6f,
                description: "Seconds between two assist teleports for one owner (1 to 120).").Value);
            Write(FormattableString.Invariant($"minion_spacing={_spacingEnabled}; minion_assist_teleport={_assistEnabled} radius={_assistRadius:0.##} health<{_assistHealthRatio:0.##} cooldown={_assistCooldown:0.##}s"));
            _bossFollowTeleportSeconds = NecromancyPolicy.ClampBossFollowTeleportSeconds(
                category.CreateEntry("boss_minion_follow_teleport_seconds", 1.5f,
                    description: "Seconds a Boss rune minion can stand still while following before a vanilla stuck teleport; <= 0 disables, capped at 10.").Value);
            _bossNavDynamic = category.CreateEntry("boss_minion_nav_dynamic_search", true,
                description: "T-016: let Boss rune minions re-pick the navmesh after changing area (turns on their NavMeshTracker dynamic search). false = vanilla Boss AI setting.").Value;
            Write("boss_minion_nav_dynamic_search=" + _bossNavDynamic);
            _minionNavDynamic = category.CreateEntry("minion_nav_dynamic_search", true,
                description: "T-036: let raised minions (not Boss rune ones, see boss_minion_nav_dynamic_search) re-pick the navmesh after changing area. false = the raised enemy's vanilla AI setting.").Value;
            Write("minion_nav_dynamic_search=" + _minionNavDynamic);
            _bossIdleFollowSeconds = NecromancyPolicy.ClampBossIdleFollowSeconds(
                category.CreateEntry("boss_minion_idle_follow_seconds", 3f,
                    description: "T-016: seconds a Boss rune minion may stand still (not following, no hits) while its owner is beyond the follow distance before its attack target is dropped so it walks back; doubled while it is executing an action; <= 0 disables, capped at 30.").Value);
            Write("boss_minion_idle_follow_seconds=" + _bossIdleFollowSeconds.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            if (_bossIdleFollowSeconds > 0 || _assistEnabled)
            {
                try
                {
                    PatchPrefix(h, typeof(RaisedMinionSystem), "IsTargetStillValid", new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) },
                        nameof(BeforeTargetStillValid), typeof(bool));
                    Write("boss-minion idle-follow hook installed");
                }
                catch (Exception e)
                {
                    _targetValidHookMissing = true;   // assist still teleports; the minion keeps whatever target it had
                    Write("boss-minion idle-follow hook FAILED " + e.GetType().Name + ": " + e.Message);
                }
            }
            try
            {
                PatchPrefix(h, typeof(RaisedMinionSystem), "Update", new[] { typeof(Frame) }, nameof(BeforeRaisedUpdate), typeof(void));
                Write("minion update teleport hooks installed");
            }
            catch (Exception e) { Write("minion update teleport hooks FAILED " + e.GetType().Name + ": " + e.Message); }
            try
            {
                Patch(h, typeof(Frame.FrameEvents), "RaisedMinionSpawned",
                    new[] { typeof(EntityRef), typeof(Il2CppPhoton.Deterministic.FPVector3), typeof(AssetGuid) },
                    nameof(AfterMinionSpawned), typeof(EventRaisedMinionSpawned));
                Write("minion spawn registration installed");
            }
            catch (Exception e) { Write("minion spawn registration FAILED " + e.GetType().Name + ": " + e.Message); }
            Write("minion_stuck_teleport_in_combat=" + _stuckTeleportInCombat);
            try
            {
                PatchPrefix(h, typeof(PathFollowingComponent), "SearchPath", new[] { typeof(Frame), typeof(EntityRef) },
                    nameof(BeforeSearchPath), typeof(void));
                Write("path-search nav guard installed");
            }
            catch (Exception e) { Write("path-search nav guard FAILED " + e.GetType().Name + ": " + e.Message); }
            var tpEntry = category.CreateEntry("minion_teleport_distance_multiplier", NecromancyPolicy.DefaultTeleportDistanceMultiplier,
                description: "Multiplier on the shipped 20 m distance at which a minion snaps back to the player (3 = 60 m; 1 = original).");
            _teleportMultiplier = tpEntry.Value;
            var npcEntry = category.CreateEntry("minion_npc", NecromancyPolicy.DefaultMinionNpc,
                description: "What raiseMinion summons: warrick_boss (Warrick the Torn), warrick_enemy, wildling, native (shipped data), or an NpcData GUID. revive is never changed.");
            var maxEntry = category.CreateEntry("minion_max_active", NecromancyPolicy.DefaultMinionMaxActive,
                description: "Most raiseMinion minions at once while minion_npc swaps the summon (shipped 5); 0 = keep the shipped value.");
            _minionNpc = NecromancyPolicy.MinionNpcGuid(npcEntry.Value);
            _minionMaxActive = maxEntry.Value;
            Write("minion_npc=" + npcEntry.Value + " -> " + (_minionNpc == 0 ? "native" : NecromancyPolicy.NpcName(_minionNpc)) + "; minion_max_active=" + _minionMaxActive);
            try
            {
                PatchPrefix(h, typeof(RaiseMinionActionData), "Execute", new[] { typeof(Frame), typeof(EntityRef) }, nameof(BeforeRaiseData), typeof(bool));
                PatchPrefix(h, typeof(RaiseMinionActionData), "CanRaiseNearby", new[] { typeof(Frame), typeof(EntityRef) }, nameof(BeforeRaiseData), typeof(bool));
                Write("minion_teleport_distance_multiplier=" + _teleportMultiplier);
            }
            catch (Exception e) { Write("minion teleport-distance hook FAILED " + e.GetType().Name + ": " + e.Message); }
            try
            {
                Patch(h, typeof(Frame.FrameEvents), "RaisedMinionTeleported",
                    new[] { typeof(EntityRef), typeof(Il2CppPhoton.Deterministic.FPVector3), typeof(Il2CppPhoton.Deterministic.FPVector3), typeof(AssetGuid) },
                    nameof(AfterMinionTeleported), typeof(EventRaisedMinionTeleported));
                Write("minion teleport log installed");
            }
            catch (Exception e) { Write("minion teleport log FAILED " + e.GetType().Name + ": " + e.Message); }
        }

        // Every minion comes from RaiseMinionActionData.Execute, so scaling the asset there (and in CanRaiseNearby)
        // covers all of them. Written values are remembered per asset so a reused asset is never scaled twice, and a
        // reloaded asset (back at the shipped value) is scaled again.
        private static readonly Dictionary<IntPtr, long> TeleportWritten = new();
        private static float _teleportMultiplier = NecromancyPolicy.DefaultTeleportDistanceMultiplier;

        private static bool _stuckTeleportInCombat, _heightTeleportInRange;
        private static volatile bool _stuckHoldOff;
        private static int _stuckResets, _stuckLogs, _stuckHoldMaxSeconds, _heightLogs;
        private static float _stuckHoldNearRadius;
        private static float _bossFollowTeleportSeconds;
        private static bool _bossFollowTeleportFailed;
        private static readonly Dictionary<ulong, (long Time, Il2CppPhoton.Deterministic.FPVector3 Position, int Logs)> BossFollowAnchors = new();
        private static readonly HashSet<ulong> TeleportMinions = new(); // sim thread; no visual-cache timeout
        private static readonly Dictionary<string, MinionProfile> TierProfiles = new();
        private static Dictionary<long, MinionProfile> _npcProfiles;
        private static readonly ConcurrentDictionary<ulong, (string Name, StuckHoldMode Mode, double Spacing)> MinionProfiles = new();
        private static readonly Dictionary<ulong, int> PendingMinionProfiles = new(); // sim thread; deadline in verified updates
        private const int ProfileRetryFrames = 30;   // verified updates to wait for NpcData before using the default profile
        private static int _profileRetryTick;
        private static readonly Dictionary<ulong, (long Duration, bool Released)> HeldStuck = new();
        private static readonly HashSet<ulong> HeldHeight = new();
        private static Frame _simFrame; // teleport events fire inside RaisedMinionSystem.Update

        // FollowStartDistance values raised for this frame (sim thread only). Restored by the postfix; if Update threw and
        // the postfix did not run, the next prefix restores them first. No Harmony __state/finalizer: neither is proven on
        // detoured IL2CPP methods in this runtime.
        // Field: 0 = FollowStartDistance (height branch), 1 = MaxDistanceBeforeTeleport (far branch),
        // 2 = EnemySearchRadius (T-016 idle-follow: no nearby-enemy search during this Update).
        private static readonly List<(EntityRef Minion, int Field, long Original)> FollowStartRestore = new();
        private static float _heightHoldMaxDy;

        internal static string MinionProfileName(ulong minionRaw) =>
            MinionProfiles.TryGetValue(minionRaw, out var profile) ? profile.Name : "";

        private static void LoadMinionProfiles(MelonPreferences_Category category)
        {
            var errors = new List<string>();
            foreach (var (tier, defaults) in new[]
            {
                ("boss", "stuck=offfollow"),
                ("giant", "stuck=offfollow"),
                ("elite", "stuck=offfollow"),
                ("normal", "stuck=offfollow")
            })
            {
                string key = "minion_profile_" + tier;
                TierProfiles[tier] = NecromancyPolicy.ParseMinionProfile(category.CreateEntry(key, defaults).Value, errors, key + " ");
            }
            _npcProfiles = NecromancyPolicy.ParseMinionProfileOverrides(category.CreateEntry("minion_profile_overrides", "",
                description: "Per-NPC profile instead of the tier profile: guid:key=value,key=value;guid:key=value").Value, errors);
            foreach (string error in errors) Write("minion profile config: " + error);
        }

        private static unsafe void BeforeRaisedUpdate(Frame __0)
        {
            _simFrame = null;
            MinionLandingCorrections.Clear();
            if (FollowStartRestore.Count > 0) RestoreFollowStartDistances(__0);
            bool holdTeleports = !_stuckHoldOff && (!_stuckTeleportInCombat || !_heightTeleportInRange);
            try
            {
                FirstHit(ref _raisedUpdateHit, nameof(BeforeRaisedUpdate));
                if (!_enabled || __0 == null || IsHotSlimmed(__0)) return;
                _simFrame = __0;
                bool verified = __0.IsVerified;
                if (CoopSafe(__0))
                {
                    // T-032: spacing rings, assist teleport, Boss follow fallbacks, profile values and the hold timers all read
                    // state kept outside the frame. Safe mode runs the stateless holds only.
                    if (verified)
                    {
                        CoopSkips(__0, CoopFeature.StuckHoldTimers, "stuck-hold cap and stuck= modes; fixed rule: hold near the owner, or in range while not following");
                        if (_spacingEnabled) CoopSkips(__0, CoopFeature.SpacingRings, "minion_spacing");
                        if (_assistEnabled) CoopSkips(__0, CoopFeature.AssistTeleport, "minion_assist_teleport");
                        if (_bossEnabled && _bossFollowTeleportSeconds > 0) CoopSkips(__0, CoopFeature.BossFollowTeleport, "boss_minion_follow_teleport_seconds");
                        if (_bossEnabled && _bossIdleFollowSeconds > 0) CoopSkips(__0, CoopFeature.BossIdleFollow, "boss_minion_idle_follow_seconds");
                        CoopSkips(__0, CoopFeature.ProfileValues, "minion_profile_* numeric overrides");
                    }
                    CoopRaisedUpdate(__0, verified);
                    return;
                }
                if (verified) RetryMinionProfiles(__0);
                _assistThisUpdate = 0;
                if (verified) TickSpacingAndAssist(__0);
                bool bossFollow = _bossEnabled && _bossFollowTeleportSeconds > 0 && !_bossFollowTeleportFailed;
                bool nav = (_minionNavDynamic || _bossEnabled && _bossNavDynamic) && !_bossNavFailed;
                bool bossIdle = _bossEnabled && _bossIdleFollowSeconds > 0 && !_targetValidHookMissing && !_bossIdleFollowFailed;
                // With spacing or assist on, the loop still runs so that vanished minions leave TeleportMinions.
                if (!holdTeleports && !bossFollow && !nav && !bossIdle && !_spacingEnabled && !_assistEnabled) return;
                if (!holdTeleports && !nav && !bossIdle && !verified) return;
                List<ulong> gone = null;
                foreach (ulong raw in TeleportMinions)
                {
                    var minion = new EntityRef { Raw = raw };
                    if (!EntityRefExtensions.Has<RaisedMinionComponent>(minion, __0))
                    {
                        if (verified) (gone ??= new List<ulong>()).Add(raw);
                        continue;
                    }
                    if (verified) Minions[raw] = Environment.TickCount64;
                    // Profile not applied yet (NpcData pending) = default hold behavior, same as an unprofiled 0.16.1 minion.
                    var mode = MinionProfiles.TryGetValue(raw, out var profile) ? profile.Mode : StuckHoldMode.OffFollow;
                    var comp = EntityRefExtensions.Get<RaisedMinionComponent>(minion, __0);
                    if (comp == null) continue;
                    // Written on predicted and verified frames alike (sim state); only logging is verified-only.
                    if (nav && !_bossNavFailed) EnsureNavDynamic(__0, minion, comp, verified);
                    if (bossIdle && !_bossIdleFollowFailed) ApplyBossIdleFollow(__0, minion, comp, verified);
                    long before = comp->StuckDuration.RawValue;
                    bool forceStuck = verified && bossFollow && !_bossFollowTeleportFailed && TryBossFollowTeleport(__0, minion, comp);
                    if (!holdTeleports || raw == _assistThisUpdate) continue;
                    if (before == 0) HeldStuck.Remove(raw);
                    bool checkStuck = !_stuckTeleportInCombat && mode != StuckHoldMode.Vanilla && before > 0;
                    if (_heightTeleportInRange && !checkStuck) continue;
                    var ownerTransform = GetSimTransform(__0, comp->Owner);
                    var minionTransform = GetSimTransform(__0, minion);
                    if (ownerTransform == null || minionTransform == null) continue;
                    var owner = ownerTransform->RawPosition;
                    var pos = minionTransform->RawPosition;
                    double dx = (owner.X.RawValue - pos.X.RawValue) / 65536.0,
                           dy = (owner.Y.RawValue - pos.Y.RawValue) / 65536.0,
                           dz = (owner.Z.RawValue - pos.Z.RawValue) / 65536.0;
                    double horizSq = dx * dx + dz * dz;
                    double d3 = Math.Sqrt(horizSq + dy * dy);
                    double horiz = Math.Sqrt(horizSq);
                    double maxDist = comp->MaxDistanceBeforeTeleport.RawValue / 65536.0;
                    // Maintainer 2026-11-28: judge by horizontal distance (<= teleport distance) and height difference
                    // (<= minion_height_hold_max_dy) instead of the native 3D distance; beyond either, vanilla applies.
                    bool withinRange = NecromancyPolicy.InHoldRange(horiz, dy, maxDist, _heightHoldMaxDy);
                    long start = comp->FollowStartDistance.RawValue;
                    if (!_heightTeleportInRange && withinRange && d3 > maxDist)
                    {
                        FollowStartRestore.Add((minion, 1, comp->MaxDistanceBeforeTeleport.RawValue));
                        comp->MaxDistanceBeforeTeleport.RawValue = (long)((d3 + 1.0) * 65536.0);
                    }
                    if (!_heightTeleportInRange && withinRange && Math.Abs(dy) > 3.0 && horiz > start / 65536.0)
                    {
                        FollowStartRestore.Add((minion, 0, start));
                        comp->FollowStartDistance.RawValue = (long)((horiz + 1.0) * 65536.0);
                        if (verified && HeldHeight.Add(raw) && Interlocked.Increment(ref _heightLogs) <= 100)
                            Write("height-teleport held entity=" + NecromancyPolicy.EntityLabel(raw) +
                                  " dy=" + dy.ToString("0.#") + " horiz=" + horiz.ToString("0.#"));
                    }
                    else if (verified) HeldHeight.Remove(raw);

                    bool near = _stuckHoldNearRadius > 0 && d3 <= _stuckHoldNearRadius && (_heightHoldMaxDy <= 0 || Math.Abs(dy) <= _heightHoldMaxDy);
                    bool following = comp->IsFollowing.Value != 0;
                    if (forceStuck || !checkStuck || (!near && !withinRange)) continue;
                    HeldStuck.TryGetValue(raw, out var held);
                    if (!near) held.Duration += __0.DeltaTime.RawValue;
                    long? lastHit = MinionLastDamage.TryGetValue(raw, out long hit) ? hit : null;
                    if (!NecromancyPolicy.ShouldHoldStuck(mode, following, withinRange, near,
                        held.Duration, _stuckHoldMaxSeconds, __0.TimeSinceStart.RawValue, lastHit))
                    {
                        if (!held.Released)
                        {
                            Write("stuck-teleport released (no progress " + (held.Duration / 65536.0).ToString("0.##") +
                                  "s, no hits) entity=" + NecromancyPolicy.EntityLabel(raw));
                            HeldStuck[raw] = (held.Duration, true);
                        }
                        continue;
                    }
                    if (near) HeldStuck.Remove(raw);
                    else HeldStuck[raw] = held;
                    comp->StuckDuration = default;
                    int n = Interlocked.Increment(ref _stuckResets);
                    if (verified && before >= (2L << 16) && Interlocked.Increment(ref _stuckLogs) <= 100)
                        Write("stuck-teleport held (" + (near ? "near owner" : following ? "following in range" : "off-follow in range") +
                              ", stuck=" + mode.ToString().ToLowerInvariant() + ") entity=" +
                              NecromancyPolicy.EntityLabel(raw) + " stuck=" + (before / 65536.0).ToString("0.##") + "s resets=" + n);
                }
                if (gone != null) foreach (ulong raw in gone)
                {
                    TeleportMinions.Remove(raw);
                    MinionProfiles.TryRemove(raw, out _);
                    BossTargetSuppressed.TryRemove(raw, out _);
                    BossIdleAnchors.Remove(raw);
                    if (!holdTeleports) continue;
                    HeldStuck.Remove(raw);
                    HeldHeight.Remove(raw);
                    MinionLastDamage.TryRemove(raw, out _);
                }
            }
            catch (Exception e)
            {
                if (holdTeleports) BreakTeleportHolds(e);
                else DisableBossFollowTeleport(e);
            }
        }

        private static unsafe bool TryBossFollowTeleport(Frame f, EntityRef minion, RaisedMinionComponent* comp)
        {
            try
            {
                long action = comp->RaiseActionGuid.Value;
                if (!IsPrivateBossAction(action)) return false;
                var transform = GetSimTransform(f, minion);
                if (transform == null) return false;
                var pos = transform->RawPosition;
                long now = f.TimeSinceStart.RawValue;
                if (!BossFollowAnchors.TryGetValue(minion.Raw, out var anchor) || comp->IsFollowing.Value == 0 || EntranceActive(minion.Raw) ||
                    NecromancyPolicy.DistanceRaw(anchor.Position.X.RawValue, anchor.Position.Y.RawValue, anchor.Position.Z.RawValue,
                        pos.X.RawValue, pos.Y.RawValue, pos.Z.RawValue) >= 0.3)
                {
                    BossFollowAnchors[minion.Raw] = (now, pos, anchor.Logs);
                    return false;
                }

                double still = (now - anchor.Time) / 65536.0;
                if (!NecromancyPolicy.BossFollowStillExpired(still, _bossFollowTeleportSeconds)) return false;
                if (anchor.Logs < 20)
                {
                    var ownerTransform = GetSimTransform(f, comp->Owner);
                    string ownerDist = "?";
                    if (ownerTransform != null)
                    {
                        var owner = ownerTransform->RawPosition;
                        double dist = NecromancyPolicy.DistanceRaw(pos.X.RawValue, pos.Y.RawValue, pos.Z.RawValue,
                            owner.X.RawValue, owner.Y.RawValue, owner.Z.RawValue);
                        ownerDist = FormattableString.Invariant($"{dist:0.##}m");
                    }
                    Write(FormattableString.Invariant($"boss-minion FOLLOW-TELEPORT entity={NecromancyPolicy.EntityLabel(minion.Raw)} A={BossId(action)} still={still:0.##}s ownerDist={ownerDist} {FollowPathLabel(f, minion)}"));
                    ++anchor.Logs;
                }
                BossFollowAnchors[minion.Raw] = (now, pos, anchor.Logs);
                comp->StuckDuration.RawValue = 0x30000;
                return true;
            }
            catch (Exception e)
            {
                DisableBossFollowTeleport(e);
                return false;
            }
        }

        // MoveTowardPosition looks up the path on the minion itself. Missing/unreadable is not a zero-point path.
        private static unsafe string FollowPathLabel(Frame f, EntityRef minion)
        {
            try
            {
                int index = ComponentTypeId.GetComponentIndex("PathFollowingComponent");
                if (index > 0 && f.Has(minion, index))
                {
                    var path = (PathFollowingComponent*)f.GetPointer(minion, index);
                    return FormattableString.Invariant($"pathStatus={path->CurrentRequest.Status} pathPoints={path->WaypointCount}");
                }
                return "pathStatus=missing pathPoints=-";
            }
            catch { return "pathStatus=? pathPoints=?"; }
        }

        // T-016 round 3 (nav report, public 22928553): Warrick / Echo Knight AI ship NavMeshDynamicSearch=false, so
        // NavMeshTrackerSystem.Update (0x05B1F950, check 0x05B1FA53) never re-picks a navmesh, and RaisedMinionSystem's
        // teleports only move the transform. After an area change the minion keeps the old region's UseNavDataComponent,
        // SearchPath fails and it stands still. Turning the tracker flag on lets the native tracker rebind by itself.
        // Component access is non-generic (ComponentTypeId index + FrameBase.Has/GetPointer): managed generics for
        // component types this plugin has not used in play threw NullReferenceException before (T-015 0.18.3).
        // T-036: raised corpses keep their own world-enemy AI, which has the same false flag, so this now covers every
        // raised minion (Boss-rune ones under boss_minion_nav_dynamic_search, the rest under minion_nav_dynamic_search).
        private static bool _bossNavDynamic, _minionNavDynamic, _bossNavFailed;
        private static int _trackerComponentIndex = -1, _useNavComponentIndex = -1, _bossNavLogs;
        private static readonly Dictionary<ulong, int> BossNavIndex = new(); // verified frames only
        private static readonly HashSet<ulong> BossNavMissing = new();

        private static unsafe void EnsureNavDynamic(Frame f, EntityRef minion, RaisedMinionComponent* comp, bool verified)
        {
            try
            {
                long action = comp->RaiseActionGuid.Value;
                if (!NecromancyPolicy.WantsNavDynamicSearch(IsPrivateBossAction(action), _bossNavDynamic, _minionNavDynamic)) return;
                if (_trackerComponentIndex < 0 && !ResolveNavComponentIndices(f, minion)) return;
                if (!f.Has(minion, _trackerComponentIndex))
                {
                    if (verified && BossNavMissing.Add(minion.Raw) && Interlocked.Increment(ref _bossNavLogs) <= 200)
                        Write("minion NAV no NavMeshTrackerComponent entity=" + NecromancyPolicy.EntityLabel(minion.Raw) + " A=" + BossId(action));
                    return;
                }
                var tracker = (NavMeshTrackerComponent*)f.GetPointer(minion, _trackerComponentIndex);
                if (tracker == null) return;
                bool was = tracker->NavMeshDynamicSearch.Value != 0;
                if (!was) tracker->NavMeshDynamicSearch.Value = 1;
                if (!verified) return;
                int nav = f.Has(minion, _useNavComponentIndex) ? *(int*)f.GetPointer(minion, _useNavComponentIndex) : 0;
                bool known = BossNavIndex.TryGetValue(minion.Raw, out int old);
                BossNavIndex[minion.Raw] = nav;
                if ((!was || known && old != nav) && Interlocked.Increment(ref _bossNavLogs) <= 200)
                    Write(FormattableString.Invariant(
                        $"minion NAV {(was ? "rebind" : "dynamic-search ON")} entity={NecromancyPolicy.EntityLabel(minion.Raw)} A={BossId(action)} navIndex={(known ? old.ToString(System.Globalization.CultureInfo.InvariantCulture) : "?")}->{nav} trackerState={(int)tracker->State}"));
            }
            catch (Exception e)
            {
                _bossNavFailed = true;
                Write("minion NAV disabled: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // T-036 diagnostic: which navmesh an entity is bound to ("?" before the index self-check ran, "-" = none).
        private static unsafe string NavIndexLabel(Frame f, EntityRef e)
        {
            if (_useNavComponentIndex < 0 || _bossNavFailed) return "?";
            if (!e.IsValid || !f.Has(e, _useNavComponentIndex)) return "-";
            return (*(int*)f.GetPointer(e, _useNavComponentIndex)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static bool ResolveNavComponentIndices(Frame f, EntityRef minion)
        {
            int tracker = ComponentTypeId.GetComponentIndex("NavMeshTrackerComponent");
            int useNav = ComponentTypeId.GetComponentIndex("UseNavDataComponent");
            int raised = ComponentTypeId.GetComponentIndex("RaisedMinionComponent");
            // Self-check against generics already proven in play: the index for RaisedMinionComponent must report the
            // minion we are iterating, and the UseNavDataComponent index must agree with Has<UseNavDataComponent>.
            bool ok = tracker > 0 && useNav > 0 && raised > 0 && tracker != useNav && f.Has(minion, raised) &&
                      f.Has(minion, useNav) == EntityRefExtensions.Has<UseNavDataComponent>(minion, f);
            Write("minion NAV component index tracker=" + tracker + " useNav=" + useNav + " raised=" + raised + (ok ? " OK" : " MISMATCH; fix disabled"));
            if (!ok) { _bossNavFailed = true; return false; }
            _trackerComponentIndex = tracker;
            _useNavComponentIndex = useNav;
            return true;
        }

        // T-016 idle-follow (native RaisedMinionSystem.Update 0x05B497F0, public 22928553): the follow branch runs only
        // when the minion has no attack target (flag from AiControllerComponent.AttackTargetRef, then the owner's
        // target, then TryFindNearbyEnemy within EnemySearchRadius; 0x05B4A26F-0x05B4A3A6, IsFollowing=0 at 0x05B4A8C0).
        // IsTargetStillValid (0x05B4C6D0) checks existence, team and health but not distance. A Boss-rune minion that
        // stands still with a target while its owner walks away therefore never follows. While a minion is in
        // BossTargetSuppressed, IsTargetStillValid answers false for it and its EnemySearchRadius is 0 for the
        // duration of Update, so the native code clears the target itself and takes the follow branch.
        private static float _bossIdleFollowSeconds;
        private static bool _bossIdleFollowFailed;
        private static int _targetValidHit;
        private static int _bossIdleLogs;
        private static readonly ConcurrentDictionary<ulong, (long Started, bool HasFollowed)> BossTargetSuppressed = new(); // minion -> (sim start, hasFollowed); cutoff can clear off-thread
        private static readonly Dictionary<ulong, (long Time, Il2CppPhoton.Deterministic.FPVector3 Position)> BossIdleAnchors = new();

        private static unsafe bool BeforeTargetStillValid(Frame __0, EntityRef __1, EntityRef __2, ref bool __result)
        {
            try
            {
                if (!_enabled) return true;
                if (IsHotSlimmed(__0)) return true;
                FirstHit(ref _targetValidHit, nameof(BeforeTargetStillValid));
                if (BossTargetSuppressed.ContainsKey(__1.Raw))
                {
                    __result = false;
                    return false;
                }
                // T-013 assist teleport: for a short time after it, a target that is not around the owner is dropped.
                if (AssistRetarget.Count == 0 || __0 == null || !AssistRetarget.TryGetValue(__1.Raw, out var retarget)) return true;
                if (__0.TimeSinceStart.RawValue > retarget.Until)
                {
                    if (__0.IsVerified) AssistRetarget.Remove(__1.Raw);
                    return true;
                }
                var ownerTransform = GetSimTransform(__0, retarget.Owner);
                var targetTransform = GetSimTransform(__0, __2);
                if (ownerTransform == null || targetTransform == null) return true;
                var owner = ownerTransform->RawPosition;
                var target = targetTransform->RawPosition;
                double distance = NecromancyPolicy.DistanceRaw(owner.X.RawValue, owner.Y.RawValue, owner.Z.RawValue,
                    target.X.RawValue, target.Y.RawValue, target.Z.RawValue);
                if (!NecromancyPolicy.AssistDropsTarget(distance, NecromancyPolicy.AssistTargetKeepRadius(_assistRadius))) return true;
                __result = false;
                return false;
            }
            catch { return true; }
        }

        // T-018 summon entrance: the minion stands still on purpose while its entrance actions play, so neither the
        // idle-follow nor the follow-teleport fallback may count that time. Sim thread, same as TickEntrances.
        private static bool EntranceActive(ulong raw)
        {
            var session = _bossSession;
            return session != null && session.Entrances.ContainsKey(raw);
        }

        private static unsafe bool MinionActionBusy(Frame f, EntityRef minion)
        {
            if (!EntityRefExtensions.Has<ActionComponent>(minion, f)) return false;
            var actions = EntityRefExtensions.Get<ActionComponent>(minion, f);
            return actions != null && actions->IsExecuting(f, ActionComponent.ActionLayer);
        }

        private static unsafe void ApplyBossIdleFollow(Frame f, EntityRef minion, RaisedMinionComponent* comp, bool verified)
        {
            try
            {
                long action = comp->RaiseActionGuid.Value;
                if (!IsPrivateBossAction(action)) return;
                ulong raw = minion.Raw;
                bool active = BossTargetSuppressed.TryGetValue(raw, out var session);
                if (!active && !verified) return;
                var transform = GetSimTransform(f, minion);
                var ownerTransform = GetSimTransform(f, comp->Owner);
                if (transform == null || ownerTransform == null) return;
                var pos = transform->RawPosition;
                var owner = ownerTransform->RawPosition;
                double ownerDist = NecromancyPolicy.DistanceRaw(pos.X.RawValue, pos.Y.RawValue, pos.Z.RawValue,
                    owner.X.RawValue, owner.Y.RawValue, owner.Z.RawValue);
                long now = f.TimeSinceStart.RawValue;
                long? lastHit = MinionLastDamage.TryGetValue(raw, out long hit) ? hit : null;
                bool following = comp->IsFollowing.Value != 0;
                // A ringed minion (T-013 spacing) rests on its ring, not on the formation radius.
                double formation = SpacingRings.TryGetValue(raw, out double ring) ? ring : comp->FormationRadius.RawValue / 65536.0;
                double rest = NecromancyPolicy.RestDistance(formation, comp->FollowStopDistance.RawValue / 65536.0);
                if (active && verified)
                {
                    long started = session.Started;
                    if (following && !session.HasFollowed) BossTargetSuppressed[raw] = (started, true);
                    string end = NecromancyPolicy.BossIdleFollowEnd(ownerDist, rest, session.HasFollowed, following,
                        (now - started) / 65536.0, lastHit != null && lastHit.Value > started);
                    if (end != null)
                    {
                        BossTargetSuppressed.TryRemove(raw, out _);
                        BossIdleAnchors[raw] = (now, pos);
                        if (Interlocked.Increment(ref _bossIdleLogs) <= 300)
                            Write(FormattableString.Invariant($"boss-minion IDLE-FOLLOW end entity={NecromancyPolicy.EntityLabel(raw)} reason={end} after={(now - started) / 65536.0:0.#}s ownerDist={ownerDist:0.#}m"));
                        return;
                    }
                }
                if (!active)
                {
                    if (following || EntranceActive(raw) || !BossIdleAnchors.TryGetValue(raw, out var anchor) ||
                        NecromancyPolicy.DistanceRaw(anchor.Position.X.RawValue, anchor.Position.Y.RawValue, anchor.Position.Z.RawValue,
                            pos.X.RawValue, pos.Y.RawValue, pos.Z.RawValue) >= 0.3)
                    {
                        BossIdleAnchors[raw] = (now, pos);
                        return;
                    }
                    double still = (now - anchor.Time) / 65536.0;
                    if (still < _bossIdleFollowSeconds) return;
                    bool busy = MinionActionBusy(f, minion);
                    if (!NecromancyPolicy.BossIdleShouldFollow(following, ownerDist, rest,
                            still, _bossIdleFollowSeconds, busy, now, lastHit))
                        return;
                    BossTargetSuppressed[raw] = (now, false);
                    if (!_enabled) { BossTargetSuppressed.TryRemove(raw, out _); return; } // cutoff can race the write
                    if (Interlocked.Increment(ref _bossIdleLogs) <= 300)
                        Write(FormattableString.Invariant($"boss-minion IDLE-FOLLOW start entity={NecromancyPolicy.EntityLabel(raw)} A={BossId(action)} still={still:0.#}s ownerDist={ownerDist:0.#}m actionBusy={busy}"));
                }
                // Restored right after this Update (AfterRaisedUpdate) or at the start of the next one.
                FollowStartRestore.Add((minion, 2, comp->EnemySearchRadius.RawValue));
                comp->EnemySearchRadius.RawValue = 0;
            }
            catch (Exception e)
            {
                _bossIdleFollowFailed = true;
                BossTargetSuppressed.Clear();
                Write("boss-minion IDLE-FOLLOW disabled: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void DisableBossFollowTeleport(Exception e)
        {
            if (_bossFollowTeleportFailed) return;
            _bossFollowTeleportFailed = true;
            Write("boss-minion FOLLOW-TELEPORT disabled: " + e.GetType().Name + ": " + e.Message);
        }

        private static void BreakTeleportHolds(Exception e)
        {
            _stuckHoldOff = true;
            Write("teleport-hold ERROR " + e.GetType().Name + ": " + e.Message + "; teleport holds turned off, rest of the plugin unaffected");
        }

        private static unsafe TransformComponent* GetSimTransform(Frame f, EntityRef entity) =>
            entity.IsValid && EntityRefExtensions.Has<TransformComponent>(entity, f)
                ? EntityRefExtensions.Get<TransformComponent>(entity, f) : null;

        private static unsafe bool OffFollowWithinRange(RaisedMinionComponent* comp, double ownerDist) =>
            comp->IsFollowing.Value == 0 && ownerDist <= comp->MaxDistanceBeforeTeleport.RawValue / 65536.0;

        // ---- T-013 round 2: spacing rings and assist teleport ------------------------------------------------
        // Both run in the RaisedMinionSystem.Update prefix on verified frames only and use writes already proven in
        // play: RaisedMinionComponent FP fields, the FollowStartRestore one-Update override, and non-generic
        // component pointers (ComponentTypeId index + FrameBase.Has/GetPointer, as in T-016 round 3).
        // Static analysis only (public 22928553), not checked in play:
        //   HeroComponent.get_IsSelfInCombat 0x05B2FF20 = dword [this] & 0x4000;
        //   HealthComponent.get_Amount 0x009E1FC0 = [this+0x10], get_MaxAmount 0x00A71630 = [this+0x40] (FP raw);
        //   far pull-back 0x05B49E43: 3D owner distance > comp.MaxDistanceBeforeTeleport, target = owner position
        //   minus owner forward * FollowStopDistance, ground-snapped; the target checks are skipped on that Update.
        private const uint HeroSelfInCombatBit = 0x4000;
        private const int HealthAmountOffset = 0x10, HealthMaxAmountOffset = 0x40;
        private static bool _spacingEnabled, _spacingFailed, _assistEnabled, _assistFailed, _targetValidHookMissing, _assistHealthOff;
        private static float _assistRadius = 6f, _assistHealthRatio = 0.5f, _assistCooldown = 6f;
        private static int _heroComponentIndex = -1, _healthComponentIndex = -1, _spacingLogs, _assistLogs, _assistCombatLogs, _assistHealthLogs;
        private static ulong _assistThisUpdate;   // minion being assist-teleported in this Update; the holds leave it alone
        // All sim thread. SpacingBase = formation radius / follow start before any ring was written.
        private static readonly Dictionary<ulong, (long Formation, long Start)> SpacingBase = new();
        private static readonly Dictionary<ulong, double> SpacingRings = new();
        private static readonly Dictionary<ulong, long> SpacingRoster = new();   // owner -> hash of its spaced minions
        private static readonly Dictionary<ulong, long> AssistLast = new();      // owner -> sim time of its last assist
        private static readonly Dictionary<ulong, bool> AssistCombat = new();    // owner -> last logged combat state
        private static readonly Dictionary<ulong, (long Until, EntityRef Owner)> AssistRetarget = new();
        private static readonly List<(ulong Minion, ulong Owner, double Horizontal, double Dy, double Distance)> SpacingScratch = new();
        private static readonly List<(ulong Id, double BaseRadius, double Spacing)> RingScratch = new();
        private static readonly List<(double Distance, bool Near, bool Fighting, bool Eligible)> AssistScratch = new();

        private static unsafe void TickSpacingAndAssist(Frame f)
        {
            if (_spacingEnabled && !_spacingFailed && !_visualsOn)
            {
                // Rings need the slot-0 override, which lives in the GetMinionFormationSlot postfix of the visuals group.
                _spacingFailed = true;
                Write("minion SPACING off: formation-slot hook is not installed");
            }
            bool spacing = _spacingEnabled && !_spacingFailed, assist = _assistEnabled && !_assistFailed;
            if (!spacing && !assist) return;
            var rows = SpacingScratch;
            rows.Clear();
            try
            {
                foreach (ulong raw in TeleportMinions)
                {
                    var minion = new EntityRef { Raw = raw };
                    if (!EntityRefExtensions.Has<RaisedMinionComponent>(minion, f))
                    {
                        SpacingBase.Remove(raw);
                        SpacingRings.Remove(raw);
                        AssistRetarget.Remove(raw);
                        continue;
                    }
                    if (!MinionProfiles.ContainsKey(raw)) continue;   // profile pending: formation values not final yet
                    var comp = EntityRefExtensions.Get<RaisedMinionComponent>(minion, f);
                    if (comp == null || !comp->Owner.IsValid) continue;
                    var ownerTransform = GetSimTransform(f, comp->Owner);
                    var minionTransform = GetSimTransform(f, minion);
                    if (ownerTransform == null || minionTransform == null) continue;
                    var owner = ownerTransform->RawPosition;
                    var pos = minionTransform->RawPosition;
                    double dx = (owner.X.RawValue - pos.X.RawValue) / 65536.0,
                           dy = (owner.Y.RawValue - pos.Y.RawValue) / 65536.0,
                           dz = (owner.Z.RawValue - pos.Z.RawValue) / 65536.0;
                    double horizSq = dx * dx + dz * dz;
                    rows.Add((raw, comp->Owner.Raw, Math.Sqrt(horizSq), dy, Math.Sqrt(horizSq + dy * dy)));
                }
            }
            catch (Exception e)
            {
                _spacingFailed = _assistFailed = true;
                Write("minion SPACING/ASSIST disabled (roster): " + e.GetType().Name + ": " + e.Message);
                RestoreSpacingBases(f);
                return;
            }
            if (rows.Count == 0) return;
            rows.Sort(static (a, b) => a.Owner != b.Owner ? a.Owner.CompareTo(b.Owner) : a.Minion.CompareTo(b.Minion));
            for (int start = 0; start < rows.Count;)
            {
                int end = start + 1;
                while (end < rows.Count && rows[end].Owner == rows[start].Owner) ++end;
                if (spacing && !_spacingFailed) ApplySpacingRings(f, start, end);
                if (assist && !_assistFailed) TryAssistTeleport(f, start, end);
                start = end;
            }
        }

        private static unsafe void ApplySpacingRings(Frame f, int start, int end)
        {
            try
            {
                ulong owner = SpacingScratch[start].Owner;
                long roster = end - start;
                for (int i = start; i < end; ++i)
                {
                    ulong raw = SpacingScratch[i].Minion;
                    double spacing = MinionProfiles.TryGetValue(raw, out var profile) ? profile.Spacing : 0;
                    roster = unchecked(roster * 1000003 + (long)raw * 31 + BitConverter.DoubleToInt64Bits(spacing));
                }
                if (SpacingRoster.TryGetValue(owner, out long known) && known == roster)
                {
                    // Every verified Update: the ring only pulls inward (NecromancyPolicy.EffectiveRing).
                    for (int i = start; i < end; ++i)
                    {
                        var row = SpacingScratch[i];
                        if (!SpacingRings.TryGetValue(row.Minion, out double assigned) || !SpacingBase.TryGetValue(row.Minion, out var basis)) continue;
                        var ringed = EntityRefExtensions.Get<RaisedMinionComponent>(new EntityRef { Raw = row.Minion }, f);
                        if (ringed == null) continue;
                        ringed->FormationRadius.RawValue = (long)Math.Round(
                            NecromancyPolicy.EffectiveRing(row.Horizontal, basis.Formation / 65536.0, assigned) * 65536.0);
                    }
                    return;
                }

                var input = RingScratch;
                input.Clear();
                for (int i = start; i < end; ++i)
                {
                    ulong raw = SpacingScratch[i].Minion;
                    var comp = EntityRefExtensions.Get<RaisedMinionComponent>(new EntityRef { Raw = raw }, f);
                    if (comp == null) return;   // roster not stored: retried on the next verified Update
                    if (!SpacingBase.TryGetValue(raw, out var original))
                        SpacingBase[raw] = original = (comp->FormationRadius.RawValue, comp->FollowStartDistance.RawValue);
                    input.Add((raw, original.Formation / 65536.0, MinionProfiles.TryGetValue(raw, out var profile) ? profile.Spacing : 0));
                }
                var rings = NecromancyPolicy.AssignRings(input);
                foreach (var (raw, _, spacing) in input)
                {
                    var comp = EntityRefExtensions.Get<RaisedMinionComponent>(new EntityRef { Raw = raw }, f);
                    if (comp == null) return;
                    var original = SpacingBase[raw];
                    if (!rings.TryGetValue(raw, out double ring))
                    {
                        if (SpacingRings.Remove(raw))
                        {
                            comp->FormationRadius.RawValue = original.Formation;
                            comp->FollowStartDistance.RawValue = original.Start;
                        }
                        continue;
                    }
                    double stop = comp->FollowStopDistance.RawValue / 65536.0;
                    double followStart = NecromancyPolicy.RingFollowStart(original.Start / 65536.0, ring, stop);
                    // FormationRadius itself is written by the per-Update branch above, starting with the next Update.
                    comp->FollowStartDistance.RawValue = (long)Math.Round(followStart * 65536.0);
                    bool had = SpacingRings.TryGetValue(raw, out double old);
                    SpacingRings[raw] = ring;
                    if ((!had || Math.Abs(old - ring) > 0.01) && Interlocked.Increment(ref _spacingLogs) <= 200)
                        Write(FormattableString.Invariant($"minion SPACING entity={NecromancyPolicy.EntityLabel(raw)} owner={NecromancyPolicy.EntityLabel(owner)} spacing={spacing:0.##} ring={ring:0.##}m (was {original.Formation / 65536.0:0.##}m) rest<={NecromancyPolicy.RestDistance(ring, stop):0.##}m follow_start={followStart:0.##}m minions={end - start}"));
                }
                SpacingRoster[owner] = roster;
            }
            catch (Exception e)
            {
                _spacingFailed = true;
                Write("minion SPACING disabled: " + e.GetType().Name + ": " + e.Message);
                RestoreSpacingBases(f);
            }
        }

        // Rings without the slot-0 override could leave a rotated slot circling its owner, so when spacing is turned
        // off at runtime the radii go back first and the override (SpacingRings) is dropped after.
        private static unsafe void RestoreSpacingBases(Frame f)
        {
            try
            {
                foreach (var pair in SpacingBase)
                {
                    var minion = new EntityRef { Raw = pair.Key };
                    if (!SpacingRings.ContainsKey(pair.Key) || !EntityRefExtensions.Has<RaisedMinionComponent>(minion, f)) continue;
                    var comp = EntityRefExtensions.Get<RaisedMinionComponent>(minion, f);
                    if (comp == null) continue;
                    comp->FormationRadius.RawValue = pair.Value.Formation;
                    comp->FollowStartDistance.RawValue = pair.Value.Start;
                }
            }
            catch (Exception) { }
            SpacingRings.Clear();
            SpacingRoster.Clear();
        }

        private static bool ResolveAssistComponentIndices(Frame f, EntityRef owner)
        {
            int hero = ComponentTypeId.GetComponentIndex("HeroComponent");
            int health = ComponentTypeId.GetComponentIndex("HealthComponent");
            // The caller already saw Has<HeroComponent>(owner) through the generic proven in play, so the index must agree.
            bool ok = hero > 0 && f.Has(owner, hero);
            bool healthOk = ok && health > 0 && health != hero && f.Has(owner, health);
            Write("minion ASSIST component index hero=" + hero + " health=" + health +
                  (!ok ? " MISMATCH; assist teleport disabled" : healthOk ? " OK" : " OK, health unreadable; low-health rule off"));
            if (!ok) { _assistFailed = true; return false; }
            _heroComponentIndex = hero;
            _healthComponentIndex = health;
            if (health <= 0 || health == hero) _assistHealthOff = true;   // no usable index at all; a single bad read is per frame
            return true;
        }

        private static unsafe void TryAssistTeleport(Frame f, int start, int end)
        {
            try
            {
                var owner = new EntityRef { Raw = SpacingScratch[start].Owner };
                if (!EntityRefExtensions.Has<HeroComponent>(owner, f)) return;
                if (_heroComponentIndex < 0 && !ResolveAssistComponentIndices(f, owner)) return;
                if (!f.Has(owner, _heroComponentIndex)) return;
                var hero = (uint*)f.GetPointer(owner, _heroComponentIndex);
                if (hero == null) return;
                bool inCombat = (*hero & HeroSelfInCombatBit) != 0;
                double? health = null;
                if (!_assistHealthOff && f.Has(owner, _healthComponentIndex))
                {
                    var hp = (byte*)f.GetPointer(owner, _healthComponentIndex);
                    if (hp != null)
                    {
                        long amount = *(long*)(hp + HealthAmountOffset), max = *(long*)(hp + HealthMaxAmountOffset);
                        health = NecromancyPolicy.HealthRatio(amount, max);
                        // Unknown for this Update only (e.g. while the hero is being set up); the low-health rule waits.
                        if (health == null && Interlocked.Increment(ref _assistHealthLogs) <= 5)
                            Write("minion ASSIST owner health unreadable this update (amount raw " + amount + ", max raw " + max + ")");
                    }
                }
                string healthText = health is double ratio ? (ratio * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%" : "?";
                if ((!AssistCombat.TryGetValue(owner.Raw, out bool was) || was != inCombat))
                {
                    AssistCombat[owner.Raw] = inCombat;
                    if (Interlocked.Increment(ref _assistCombatLogs) <= 80)
                        Write("minion ASSIST owner=" + NecromancyPolicy.EntityLabel(owner.Raw) + " combat=" + (inCombat ? "on" : "off") +
                              " health=" + healthText + " minions=" + (end - start));
                }
                if (!inCombat) return;
                long now = f.TimeSinceStart.RawValue;
                double since = AssistLast.TryGetValue(owner.Raw, out long last) && last <= now ? (now - last) / 65536.0 : double.MaxValue;
                if (since < _assistCooldown) return;

                var candidates = AssistScratch;
                candidates.Clear();
                for (int i = start; i < end; ++i)
                {
                    var row = SpacingScratch[i];
                    if (NecromancyPolicy.AssistNear(row.Horizontal, row.Dy, _assistRadius)) return;   // someone is already next to the owner
                    long? hit = MinionLastDamage.TryGetValue(row.Minion, out long lastHit) ? lastHit : null;
                    candidates.Add((row.Distance, false, NecromancyPolicy.MinionFighting(now, hit), !EntranceActive(row.Minion)));
                }
                var (index, reason) = NecromancyPolicy.ChooseAssist(true, health, _assistHealthRatio, candidates, since, _assistCooldown);
                if (index < 0) return;

                var chosen = SpacingScratch[start + index];
                var minion = new EntityRef { Raw = chosen.Minion };
                var target = EntityRefExtensions.Get<RaisedMinionComponent>(minion, f);
                if (target == null) return;
                // One Update with a teleport distance of nothing: the native far pull-back moves it behind the owner.
                // Restored by AfterRaisedUpdate (or the next prefix), like the hold overrides.
                FollowStartRestore.Add((minion, 1, target->MaxDistanceBeforeTeleport.RawValue));
                target->MaxDistanceBeforeTeleport.RawValue = 1;
                _assistThisUpdate = chosen.Minion;
                AssistLast[owner.Raw] = now;
                if (!_targetValidHookMissing)
                    AssistRetarget[chosen.Minion] = (now + (long)(NecromancyPolicy.AssistRetargetSeconds * 65536), owner);
                if (Interlocked.Increment(ref _assistLogs) <= 200)
                    Write(FormattableString.Invariant($"minion ASSIST-TELEPORT entity={NecromancyPolicy.EntityLabel(chosen.Minion)} owner={NecromancyPolicy.EntityLabel(owner.Raw)} reason={(reason == AssistReason.IdleMinion ? "idle" : "lowhealth")} dist={chosen.Distance:0.#}m health={healthText} minions={end - start} profile={MinionProfileName(chosen.Minion)}"));
            }
            catch (Exception e)
            {
                _assistFailed = true;
                AssistRetarget.Clear();
                Write("minion ASSIST-TELEPORT disabled: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // Register only; the profile is applied by RetryMinionProfiles in the next RaisedMinionSystem.Update, which has
        // the frame (no __instance: binding the FrameEvents interop struct instance in a Harmony patch is not proven).
        private static void RegisterRaisedMinionTracking(EntityRef entity, AssetGuid raiseAction)
        {
            if (!_enabled || !entity.IsValid) return;
            Minions[entity.Raw] = Environment.TickCount64;
            if (_spacingEnabled || _assistEnabled ||
                (!_stuckHoldOff && (!_stuckTeleportInCombat || !_heightTeleportInRange)) ||
                (_minionNavDynamic && !_bossNavFailed) ||
                ((_bossFollowTeleportSeconds > 0 && !_bossFollowTeleportFailed || _bossNavDynamic && !_bossNavFailed ||
                  _bossIdleFollowSeconds > 0 && !_bossIdleFollowFailed) &&
                 IsPrivateBossAction(raiseAction.Value)))
                TeleportMinions.Add(entity.Raw);
            if (!CoopSafeNow && !MinionProfiles.ContainsKey(entity.Raw))
                PendingMinionProfiles.TryAdd(entity.Raw, _profileRetryTick + ProfileRetryFrames);
        }

        private static void AfterMinionSpawned(EntityRef __0, Il2CppPhoton.Deterministic.FPVector3 __1, AssetGuid __2)
        {
            try
            {
                FirstHit(ref _minionSpawnedHit, nameof(AfterMinionSpawned));
                if (!_enabled || !__0.IsValid || _hotSlimmedOnline) return;
                RegisterRaisedMinionTracking(__0, __2);
                TrackBossSpawn(__0, __2);
                TrackMinionGroundRiseSpawn(__0, __1, __2);
            }
            catch (Exception e) { Write("spawn-register ERROR " + e.GetType().Name + ": " + e.Message); }
        }

        private static void RetryMinionProfiles(Frame frame)
        {
            ++_profileRetryTick;
            foreach (var pending in PendingMinionProfiles)
            {
                bool last = _profileRetryTick >= pending.Value;
                try
                {
                    if (TryApplyMinionProfile(frame, new EntityRef { Raw = pending.Key }, useDefault: last) || last)
                        PendingMinionProfiles.Remove(pending.Key);
                }
                catch (Exception e)
                {
                    if (last) PendingMinionProfiles.Remove(pending.Key);
                    Write("minion profile retry ERROR " + e.GetType().Name + ": " + e.Message);
                }
            }
        }

        private static unsafe bool TryApplyMinionProfile(Frame frame, EntityRef minion, bool useDefault)
        {
            if (MinionProfiles.ContainsKey(minion.Raw)) return true;
            if (!EntityRefExtensions.Has<RaisedMinionComponent>(minion, frame)) return false;
            var comp = EntityRefExtensions.Get<RaisedMinionComponent>(minion, frame);
            if (comp == null) return false;
            long? guid = null;
            EnemyType? type = null;
            try
            {
                NpcData npc = null;
                if (EntityRefExtensions.Has<NpcAttachmentComponent>(minion, frame))
                {
                    var attachment = EntityRefExtensions.Get<NpcAttachmentComponent>(minion, frame);
                    if (attachment != null && !attachment->NpcData.IsDefault) npc = attachment->NpcData.Get(frame);
                }
                if (npc == null && !useDefault) return false;
                guid = npc?.Guid.Value;
                type = npc?.EnemyType;
            }
            catch (Exception)
            {
                if (!useDefault) return false;
                guid = null;
                type = null;
            }
            var (name, profile) = NecromancyPolicy.SelectMinionProfile(guid, (int?)type, TierProfiles, _npcProfiles);
            var mode = NecromancyPolicy.StuckModeOf(profile);
            double spacing = NecromancyPolicy.SpacingOf(profile, (int?)type);
            var applied = frame.IsVerified ? new List<string>() : null;
            ApplyProfileValue(ref comp->MaxDistanceBeforeTeleport, profile.TeleportDistance, "teleport", applied);
            ApplyProfileValue(ref comp->FollowStartDistance, profile.FollowStart, "follow_start", applied);
            ApplyProfileValue(ref comp->FollowStopDistance, profile.FollowStop, "follow_stop", applied);
            ApplyProfileValue(ref comp->FormationRadius, profile.FormationRadius, "formation_radius", applied);
            ApplyProfileValue(ref comp->EnemySearchRadius, profile.EnemySearchRadius, "enemy_search_radius", applied);
            ApplyProfileValue(ref comp->FollowSpeed, profile.FollowSpeed, "follow_speed", applied, multiplier: true);
            ApplyProfileValue(ref comp->PlayerAvoidanceRadius, profile.AvoidRadius, "avoid_radius", applied);
            ApplyProfileValue(ref comp->PlayerAvoidanceSpeed, profile.AvoidSpeed, "avoid_speed", applied, multiplier: true);
            MinionProfiles[minion.Raw] = (name, mode, spacing);
            if (applied != null)
            {
                var effectiveMode = _stuckTeleportInCombat ? StuckHoldMode.Vanilla : mode;
                applied.Add("stuck=" + effectiveMode.ToString().ToLowerInvariant());
                if (_spacingEnabled) applied.Add(FormattableString.Invariant($"spacing={spacing:0.##}"));
                string typeText = type == null ? "?" : Enum.IsDefined(typeof(EnemyType), type.Value) ? type.ToString() : $"unknown({(int)type.Value})";
                Write(FormattableString.Invariant($"minion PROFILE entity={NecromancyPolicy.EntityLabel(minion.Raw)} npc={guid?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"} type={typeText} profile={name} applied={string.Join(",", applied)}"));
            }
            return true;
        }

        private static void ApplyProfileValue(ref FP field, double? value, string key, List<string> applied, bool multiplier = false)
        {
            if (!value.HasValue) return;
            double raw = Math.Round(value.Value * (multiplier ? field.RawValue : 65536d));
            if (raw < long.MinValue || raw >= long.MaxValue) return;
            field.RawValue = (long)raw;
            applied?.Add(FormattableString.Invariant($"{key}={value.Value}"));
        }

        // Which native branch fired (static analysis T-011): far = 3D owner distance > comp.MaxDistanceBeforeTeleport;
        // height = |dy| > 3 m and horizontal > comp.FollowStartDistance; stuck = StuckDuration >= 3 s (not yet reset
        // when the event is raised). Read-only.
        private static unsafe string ClassifyTeleport(EntityRef minion, Il2CppPhoton.Deterministic.FPVector3 from,
            Il2CppPhoton.Deterministic.FPVector3 nativeTarget, Il2CppPhoton.Deterministic.FPVector3 landing)
        {
            var f = _simFrame;
            if (f == null || !EntityRefExtensions.Has<RaisedMinionComponent>(minion, f)) return "state=?";
            var comp = EntityRefExtensions.Get<RaisedMinionComponent>(minion, f);
            if (comp == null) return "state=?";
            var t = GetSimTransform(f, comp->Owner);
            string where = " offFollowWithinRange=?";
            string branch = comp->StuckDuration.RawValue >= (3L << 16) ? "stuck" : "?";
            if (t != null)
            {
                var owner = t->RawPosition;
                double dx = (from.X.RawValue - owner.X.RawValue) / 65536.0, dy = (from.Y.RawValue - owner.Y.RawValue) / 65536.0,
                       dz = (from.Z.RawValue - owner.Z.RawValue) / 65536.0;
                double d3 = Math.Sqrt(dx * dx + dy * dy + dz * dz), dh = Math.Sqrt(dx * dx + dz * dz);
                double maxD = comp->MaxDistanceBeforeTeleport.RawValue / 65536.0, start = comp->FollowStartDistance.RawValue / 65536.0;
                if (d3 > maxD) branch = "far";
                else if (branch != "stuck" && Math.Abs(dy) > 3.0 && dh > start) branch = "height";
                where = " offFollowWithinRange=" + OffFollowWithinRange(comp, d3) +
                        " ownerDist=" + d3.ToString("0.#") + " horiz=" + dh.ToString("0.#") + " dy=" + dy.ToString("0.#") +
                        " max=" + maxD.ToString("0.#") + " followStart=" + start.ToString("0.#") +
                        FormattableString.Invariant($" nativeTargetDy={(nativeTarget.Y.RawValue - owner.Y.RawValue) / 65536.0:0.##}m landedDy={(landing.Y.RawValue - owner.Y.RawValue) / 65536.0:0.##}m");
            }
            return "branch=" + branch + " stuck=" + (comp->StuckDuration.RawValue / 65536.0).ToString("0.##") +
                   "s following=" + (comp->IsFollowing.Value != 0) + where;
        }

        // Logs each native RaisedMinionSystem teleport (raised through Frame.FrameEvents). Predicted frames can raise
        // the same teleport again, so one line per minion per second.
        private static readonly Dictionary<ulong, long> LastTeleportLog = new();
        private static int _teleportLogs;

        private static void AfterMinionTeleported(EntityRef __0, Il2CppPhoton.Deterministic.FPVector3 __1,
            Il2CppPhoton.Deterministic.FPVector3 __2, EventRaisedMinionTeleported __result)
        {
            try
            {
                FirstHit(ref _minionTeleportedHit, nameof(AfterMinionTeleported));
                if (!_enabled || _hotSlimmedOnline) return;
                string landingMode = ApplyMinionLanding(_simFrame, __0, __1, __2, __result, out var landing);
                long now = Environment.TickCount64;
                lock (LastTeleportLog)
                {
                    if (LastTeleportLog.TryGetValue(__0.Raw, out long last) && now - last < 1000) return;
                    LastTeleportLog[__0.Raw] = now;
                }
                if (Interlocked.Increment(ref _teleportLogs) > 400) return;
                double d = NecromancyPolicy.DistanceRaw(__1.X.RawValue, __1.Y.RawValue, __1.Z.RawValue, landing.X.RawValue, landing.Y.RawValue, landing.Z.RawValue);
                Minions[__0.Raw] = Environment.TickCount64;
                string state;
                try { state = ClassifyTeleport(__0, __1, __2, landing); } catch (Exception ce) { state = "state=ERR " + ce.GetType().Name; }
                Write("minion TELEPORTED entity=" + __0.Raw + " " + NecromancyPolicy.EntityLabel(__0.Raw) + " moved=" + d.ToString("0.#") + " m " + state +
                    " landing=" + landingMode);
            }
            catch (Exception e) { VisualError("teleport-log", e); }
        }

        // T-010: raiseMinion (UseCorpseNpcType=false) summons the configured NPC instead of npcRisenWildlingSwordA.
        // The target must resolve to an NpcData asset first; otherwise the shipped summon is left alone. Written
        // values are remembered per asset so a reloaded asset is swapped again and an unchanged one is not touched.
        private static long _minionNpc;
        private static int _minionMaxActive;
        private static readonly Dictionary<IntPtr, (RaiseMinionActionData Data, AssetRefNpcData OriginalNpc, int OriginalMax, long Npc, int Max)> SummonWritten = new();
        private static readonly HashSet<IntPtr> SummonSkipLogged = new();
        private static readonly HashSet<IntPtr> SummonLoadFailureLogged = new();

        private static void ResetSummonOverrides()
        {
            // A resource manager can outlive the world. Do not bring an offline override into a safe session.
            foreach (var written in SummonWritten.Values)
            {
                try
                {
                    var data = written.Data;
                    if (data.MinionNpcData.Id.Value == written.Npc) data.MinionNpcData = written.OriginalNpc;
                    if (data.MaxActiveMinions == written.Max) data.MaxActiveMinions = written.OriginalMax;
                }
                catch (Exception e) { Write("summon reset ERROR " + e.GetType().Name + ": " + e.Message); }
            }
            SummonWritten.Clear();
            SummonSkipLogged.Clear();
            SummonLoadFailureLogged.Clear();
        }

        // 0.15.3 playtest: EntityRefExtensions.GetData<NpcData> returned nothing for a raised Warrick (npc=0).
        // The spawned NPC's data lives in NpcAttachmentComponent.NpcData (a storage index resolved by Get(Frame)).
        internal static long MinionNpcGuid(Frame f, EntityRef minion) => MinionNpcData(f, minion)?.Guid.Value ?? 0;

        internal static unsafe NpcData MinionNpcData(Frame f, EntityRef minion)
        {
            if (f == null || !EntityRefExtensions.Has<NpcAttachmentComponent>(minion, f)) return null;
            var a = EntityRefExtensions.Get<NpcAttachmentComponent>(minion, f);
            if (a == null || a->NpcData.IsDefault) return null;
            return a->NpcData.Get(f);
        }

        private static string MinionNpcText(Frame f, EntityRef minion)
        {
            try { return NecromancyPolicy.NpcName(MinionNpcGuid(f, minion)); }
            catch (Exception e) { return "?" + e.GetType().Name; }
        }

        private static void ApplySummon(Frame f, RaiseMinionActionData d)
        {
            if (_minionNpc == 0) return;
            if (f == null || d.UseCorpseNpcType)
            {
                if (SummonSkipLogged.Add(d.Pointer))
                    Write("summon SKIP asset=" + d.Guid.Value + " " + (f == null ? "no frame" : "UseCorpseNpcType=true (revive keeps the corpse's enemy)"));
                return;
            }
            if (CoopSkips(f, CoopFeature.SummonNpcReplacement, "minion_npc depends on local asset availability")) return;
            var currentRef = d.MinionNpcData;
            long current = currentRef.Id.Value;
            int currentMax = d.MaxActiveMinions;
            bool previouslyWritten = SummonWritten.TryGetValue(d.Pointer, out var w);
            if (previouslyWritten && w.Npc == current && w.Max == currentMax) return;
            var npc = f.Context?.ResourceManager?.GetAsset(new AssetGuid { Value = _minionNpc })?.TryCast<NpcData>();
            if (npc == null)
            {
                if (SummonLoadFailureLogged.Add(d.Pointer))
                    Write("summon KEEP " + NecromancyPolicy.NpcName(current) + ": " + NecromancyPolicy.NpcName(_minionNpc) + " is not a loadable NpcData yet; will retry");
                return;
            }
            int max = NecromancyPolicy.MinionMaxActive(_minionNpc, _minionMaxActive, currentMax);
            d.MinionNpcData = new AssetRefNpcData { Id = new AssetGuid { Value = _minionNpc } };
            d.MaxActiveMinions = max;
            SummonWritten[d.Pointer] = (d, previouslyWritten && w.Npc == current ? w.OriginalNpc : currentRef,
                previouslyWritten && w.Max == currentMax ? w.OriginalMax : currentMax, _minionNpc, max);
            Write("summon SWAP " + NecromancyPolicy.NpcName(current) + " -> " + NecromancyPolicy.NpcName(d.MinionNpcData.Id.Value) +
                  " (enemyType " + npc.EnemyType + "); max active " + currentMax + " -> " + d.MaxActiveMinions +
                  "; health x boss/giant/elite/normal " + Fp(d.HealthMultiplierBoss) + "/" + Fp(d.HealthMultiplierGiant) + "/" + Fp(d.HealthMultiplierElite) + "/" + Fp(d.HealthMultiplierNormal) +
                  "; damage x " + Fp(d.DamageMultiplierBoss) + "/" + Fp(d.DamageMultiplierGiant) + "/" + Fp(d.DamageMultiplierElite) + "/" + Fp(d.DamageMultiplierNormal));
        }

        private static string Fp(Il2CppPhoton.Deterministic.FP v) => (v.RawValue / 65536.0).ToString("0.##");

        private static bool BeforeRaiseData(Frame __0, RaiseMinionActionData __instance)
        {
            try
            {
                FirstHit(ref _raiseDataHit, nameof(BeforeRaiseData));
                if (!_enabled || __instance == null || IsHotSlimmed(__0)) return true;
                // Boss rune actions keep their own summon target; they still get the teleport-distance multiplier below.
                if (_minionNpc != 0 && !(_bossEnabled && _bossActions.Count > 0 && IsPrivateBossAction(__instance.Guid.Value)))
                    try { ApplySummon(__0, __instance); } catch (Exception e) { Error("summon", e); }
                var d = __instance.MaxDistanceBeforeTeleport;
                if (TeleportWritten.TryGetValue(__instance.Pointer, out long written) && written == d.RawValue) return true;
                long scaled = NecromancyPolicy.ScaledTeleportRaw(d.RawValue, _teleportMultiplier);
                TeleportWritten[__instance.Pointer] = scaled;
                if (scaled == d.RawValue) return true;
                Write("minion teleport distance " + (d.RawValue / 65536.0).ToString("0.##") + " -> " + (scaled / 65536.0).ToString("0.##") + " m");
                d.RawValue = scaled;
                __instance.MaxDistanceBeforeTeleport = d;
            }
            catch (Exception e) { Error("teleport-distance", e); }
            return true;
        }

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string prefix, Type returns)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, args, null);
            if (method == null || method.ReturnType != returns) throw new MissingMethodException(type.FullName, name);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(NecromancyMod).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static bool BeforeEnemyRegen(Frame __0, EntityRef __1)
        {
            try
            {
                FirstHit(ref _enemyRegenHit, nameof(BeforeEnemyRegen));
                if (!_enabled || __0 == null || IsHotSlimmed(__0) || !HasRaisedMinionsInFrame(__0) || !EntityRefExtensions.Has<RaisedMinionComponent>(__1, __0)) return true;
                if (__0.IsVerified && Interlocked.Increment(ref _regenLogs) <= 5) Write("regen SKIPPED for raised minion entity=" + __1.Raw);
                return false;
            }
            catch (Exception e) { Error("regen", e); return true; }
        }

        // A minion we expired leaves no raisable corpse.
        private static bool BeforeNpcDied(Frame __0, EntityRef __1)
        {
            FirstHit(ref _npcDiedHit, nameof(BeforeNpcDied));
            if (!Expired.Contains(__1.Raw) || IsHotSlimmed(__0)) return true;
            if (__0 != null && __0.IsVerified) Write("expired minion " + __1.Raw + " leaves no corpse");
            return false;
        }

        // Called from the verified end-of-frame tick.
        // 0.13.1 crashed on ~1200 "E.x does not have UseNavDataComponent" from PathFollowingSystem; the four entities
        // never appeared in this log because several log caps were already hit. List live minions in the Unity
        // E.index.version form every 5 s of simulation time (and whenever the set changes) so they can be matched.
        private static long _lastRosterRaw;
        private static string _lastRoster = "";
        private static int _rosterLogs, _rosterErrors;
        private static volatile bool _rosterOff;

        private static void LogRoster(Frame f)
        {
            if (Volatile.Read(ref _rosterLogs) >= 1000) return;
            long now = f.TimeSinceStart.RawValue;
            if (now - _lastRosterRaw < (5L << 16) && now >= _lastRosterRaw) return;
            var parts = new List<string>();
            foreach (var pair in MinionBirth)
            {
                var minion = new EntityRef { Raw = pair.Key };
                if (!EntityRefExtensions.Has<RaisedMinionComponent>(minion, f)) continue;
                bool nav = EntityRefExtensions.Has<UseNavDataComponent>(minion, f);
                parts.Add(NecromancyPolicy.EntityLabel(pair.Key) + (nav ? "" : "(NO-NAV)"));
            }
            parts.Sort(StringComparer.Ordinal);
            string roster = string.Join(" ", parts);
            if (roster == _lastRoster && now - _lastRosterRaw < (30L << 16)) return;
            _lastRosterRaw = now; _lastRoster = roster;
            if (Interlocked.Increment(ref _rosterLogs) <= 1000) Write("roster n=" + parts.Count + " " + roster);
        }

        // AttachmentAPI.ResolveNavDataAttachment calls Frame.Get<UseNavDataComponent> unconditionally and throws when
        // the entity has none; 0.13.1 died on ~1200 of those from PathFollowingComponent.SearchPath ("too many
        // exceptions"). Static analysis: SearchPath resolves nav data for its agent once it is outside the acceptance
        // radius, and a null result is dereferenced, so returning null is not safe. Guard one level up instead:
        // skip SearchPath for an agent without UseNavDataComponent (the entity simply gets no new path this frame;
        // NavMeshTrackerSystem adds the component once it stands on an active navmesh). The probe on
        // ResolveNavDataAttachment stays read-only and catches any other caller that still reaches the throw.
        private static readonly HashSet<ulong> NoNavLogged = new();
        private static int _noNavCount, _guardCount, _navHookErrors;

        private static bool BeforeSearchPath(Frame __0, EntityRef __1)
        {
            try
            {
                FirstHit(ref _searchPathHit, nameof(BeforeSearchPath));
                if (!_enabled || __0 == null || !__1.IsValid || IsHotSlimmed(__0) || !HasRaisedMinionsInFrame(__0)) return true;
                if (EntityRefExtensions.Has<UseNavDataComponent>(__1, __0)) return true;
            }
            catch (Exception e) { LogNavHookException("path-guard", e); return true; }

            try { LogNoNav(__0, __1, "GUARD skipped SearchPath", Interlocked.Increment(ref _guardCount)); }
            catch (Exception e) { LogNavHookException("path-guard", e); }
            return false;
        }

        private static void BeforeResolveNavData(Frame __0, EntityRef __1)
        {
            try
            {
                FirstHit(ref _resolveNavDataHit, nameof(BeforeResolveNavData));
                if (!_enabled || __0 == null || !__1.IsValid || IsHotSlimmed(__0) || !HasRaisedMinionsInFrame(__0)) return;
                if (EntityRefExtensions.Has<UseNavDataComponent>(__1, __0)) return;
                LogNoNav(__0, __1, "NO-NAV resolve (native will throw)", Interlocked.Increment(ref _noNavCount));
            }
            catch (Exception e) { LogNavHookException("nav-probe", e); }
        }

        private static void LogNavHookException(string stage, Exception e)
        {
            if (Interlocked.Increment(ref _navHookErrors) > 5) return;
            try { Write(stage + " ERROR " + e.GetType().Name + ": " + e.Message); }
            catch (Exception) { }
        }

        private static void LogNoNav(Frame f, EntityRef e, string what, int n)
        {
            bool first;
            lock (NoNavLogged) first = NoNavLogged.Add(e.Raw ^ (ulong)what.Length);
            if (!first) { if (n % 500 == 0) Write(what + " count=" + n); return; }
            bool minion = EntityRefExtensions.Has<RaisedMinionComponent>(e, f);
            bool corpse = EntityRefExtensions.Has<CorpseMarkerComponent>(e, f);
            Write(what + " entity=" + e.Raw + " " + NecromancyPolicy.EntityLabel(e.Raw) + " minion=" + minion + " corpseMarker=" + corpse +
                  " knownMinion=" + MinionBirth.ContainsKey(e.Raw) + " expired=" + Expired.Contains(e.Raw) + " seenAsMinion=" + Minions.ContainsKey(e.Raw) +
                  " verified=" + f.IsVerified + " count=" + n);
        }

        private static void TickLifetime(Frame f)
        {
            if (_lifetimeSeconds <= 0) return;
            long now = f.TimeSinceStart.RawValue;
            List<ulong> due = null, gone = null;
            foreach (var pair in MinionBirth)
            {
                var minion = new EntityRef { Raw = pair.Key };
                if (!EntityRefExtensions.Has<RaisedMinionComponent>(minion, f)) { (gone ??= new()).Add(pair.Key); continue; }
                if (NecromancyPolicy.LifetimeExpired(pair.Value, now, _lifetimeSeconds)) (due ??= new()).Add(pair.Key);
            }
            if (gone != null) foreach (var k in gone) MinionBirth.Remove(k);
            if (due == null) return;
            foreach (var k in due)
            {
                MinionBirth.Remove(k);
                Expired.Add(k);
                var minion = new EntityRef { Raw = k };
                DamageAPI.Kill(f, minion, default, default, PoiseLevel.None, true, DamageFlags.None, DamageVisualType.None);
                if (Interlocked.Increment(ref _expireLogs) <= 20) Write("minion EXPIRED after " + _lifetimeSeconds + "s entity=" + k);
            }
        }

        // ---- minion friendly fire ----------------------------------------------------------
        // Raised minions and heroes (or two minions) count as allies for damage. Hero-vs-hero keeps the
        // native result, so co-op/PvP friendly fire between players is untouched.

        private static int _allyLogs, _nativeAllyLogs;

        private static void InstallMinionFriendlyFire()
        {
            var ffHarmony = new HarmonyLib.Harmony("NRFW.Necromancy.MinionFriendlyFire");
            try
            {
                Patch(ffHarmony, typeof(TeamUtils), "AreAllies", new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) },
                    nameof(AfterAreAllies), typeof(bool));
                Write("minion friendly-fire hook installed");
            }
            catch (Exception e) { ffHarmony.UnpatchSelf(); Write("minion friendly-fire hook FAILED " + e.GetType().Name + ": " + e.Message); }
            // 0.11.0 gated IgnoreDamageRequest(Frame, ref Damage) and GetFriendlyFireCoefficient (FP return); in game that broke
            // ALL player damage (no plugin log lines, so the detours themselves were at fault). Removed in 0.11.1; see T-006.
        }

        private static void AfterAreAllies(Frame __0, EntityRef __1, EntityRef __2, ref bool __result)
        {
            if (__result)
            {
                if (_nativeAllyLogs < 10 && !Minions.IsEmpty && __0 != null && __0.IsVerified && (Minions.ContainsKey(__1.Raw) || Minions.ContainsKey(__2.Raw)) &&
                    Interlocked.Increment(ref _nativeAllyLogs) <= 10)
                    Write("AreAllies native=true hit=" + __1.Raw + (Minions.ContainsKey(__1.Raw) ? "(minion)" : "") + " source=" + __2.Raw + (Minions.ContainsKey(__2.Raw) ? "(minion)" : ""));
                return;
            }
            if (!_enabled || __0 == null || !__1.IsValid || !__2.IsValid || IsHotSlimmed(__0) || !HasRaisedMinionsInFrame(__0)) return;
            try
            {
                if (!EntityRefExtensions.Has<RaisedMinionComponent>(__1, __0) &&
                    !EntityRefExtensions.Has<RaisedMinionComponent>(__2, __0)) return;
                var hit = ClassifyDamageActor(__0, __1);
                var source = ClassifyDamageActor(__0, __2);
                bool aMinion = hit.RaisedByPlayer, bMinion = source.RaisedByPlayer;
                bool aHero = hit.Player, bHero = source.Player;
                if (!NecromancyPolicy.MinionPairIsAllied(aMinion, aHero, bMinion, bHero)) return;
                __result = true;
                if (__0.IsVerified && Interlocked.Increment(ref _allyLogs) <= 20)
                    Write("minion allies override hit=" + __1.Raw + (aMinion ? "(minion)" : aHero ? "(hero)" : "") +
                          " source=" + __2.Raw + (bMinion ? "(minion)" : bHero ? "(hero)" : ""));
            }
            catch (Exception e) { Error("friendly-fire", e); }
        }

        // ---- tome rune compatibility ------------------------------------------------------

        private static int _compatLogs;

        // Entity overload: exact match on the weapon item's data GUID.
        private static unsafe void AfterCompatibleByEntity(Frame __0, EntityRef __1, RuneData __2, ref bool __result)
        {
            if (__result || !_enabled || __0 == null || __2 == null || IsHotSlimmed(__0)) return;
            try
            {
                long rune = __2.Guid.Value;
                bool boss = IsReadyBossItem(__0, rune);
                if (!boss && !NecromancyPolicy.IsNecromancyRune(rune)) return;
                if (!EntityRefExtensions.Has<ItemComponent>(__1, __0)) return;
                var component = EntityRefExtensions.Get<ItemComponent>(__1, __0);
                if (component == null) return;
                long item = component->Data.Id.Value;
                if (!(boss ? NecromancyPolicy.IsNecromancyTome(item) : NecromancyPolicy.TomeAccepts(item, rune))) return;
                __result = true;
                if (Interlocked.Increment(ref _compatLogs) <= 10) Write("tome-runes ALLOW entity=" + __1.Raw + " rune=" + rune);
            }
            catch (Exception e) { Error("tome-runes/entity", e); }
        }

        // Component overload carries no item GUID; accept only class-less weapons (the tome is Class=None).
        private static unsafe void AfterCompatibleByComponent(Frame __0, WeaponComponent* __1, HeroRuneData __2, ref bool __result)
        {
            if (__result || !_enabled || __1 == null || __2 == null || IsHotSlimmed(__0)) return;
            try
            {
                long rune = __2.Guid.Value;
                int weaponClass = (int)__1->Class;
                if (!NecromancyPolicy.ClasslessAccepts(weaponClass, rune) && !(weaponClass == 0 && IsReadyBossItem(__0, rune))) return;
                __result = true;
                if (Interlocked.Increment(ref _compatLogs) <= 10) Write("tome-runes ALLOW classless weapon rune=" + rune);
            }
            catch (Exception e) { Error("tome-runes/component", e); }
        }

        // ---- diagnostics -------------------------------------------------------------------

        private const int FollowDiagnosticLimit = 1500;
        private static bool _followDiagnosticsEnabled, _followDiagnosticsFailed;
        private static int _followDiagnosticLines;
        private static readonly Dictionary<ulong, (long Time, Il2CppPhoton.Deterministic.FPVector3 Position)> MinionFollowSamples = new();

        private static void AfterCorpseUpdate(Frame __0)
        {
            if (__0 != null && __0.IsVerified && !IsHotSlimmed(__0) && Interlocked.Increment(ref _corpseTicks) == 1) Write("CorpseMarkerSystem running");
        }

        private static void AfterRaisedUpdate(Frame __0)
        {
            _simFrame = null;
            FinishMinionLandings(__0);
            if (FollowStartRestore.Count > 0) RestoreFollowStartDistances(__0);
            if (!_enabled || IsHotSlimmed(__0)) return;
            try
            {
                if (__0 != null && __0.IsVerified && Interlocked.Increment(ref _raisedTicks) == 1) Write("RaisedMinionSystem running");
            }
            catch (Exception e) { BreakTeleportHolds(e); }
            LogMinionFollow(__0);
            LogMinionSink(__0);
            CorrectSunkMinions(__0);
        }

        private static unsafe void LogMinionFollow(Frame f)
        {
            if (!_followDiagnosticsEnabled || _followDiagnosticsFailed || _followDiagnosticLines >= FollowDiagnosticLimit) return;
            try
            {
                if (!_enabled || f == null || !f.IsVerified) return;
                long now = f.TimeSinceStart.RawValue;
                foreach (var pair in f.GetComponentIterator<RaisedMinionComponent>())
                {
                    var minion = pair.Entity;
                    bool sampled = MinionFollowSamples.TryGetValue(minion.Raw, out var last);
                    if (sampled && now - last.Time < (1L << 16)) continue;
                    var comp = EntityRefExtensions.Get<RaisedMinionComponent>(minion, f);
                    if (comp == null) continue;
                    var minionTransform = GetSimTransform(f, minion);
                    if (minionTransform == null) continue;
                    var pos = minionTransform->RawPosition;
                    MinionFollowSamples[minion.Raw] = (now, pos);

                    var ownerTransform = GetSimTransform(f, comp->Owner);
                    if (ownerTransform == null) continue;
                    var owner = ownerTransform->RawPosition;
                    double dx = (owner.X.RawValue - pos.X.RawValue) / 65536.0,
                           dy = (owner.Y.RawValue - pos.Y.RawValue) / 65536.0,
                           dz = (owner.Z.RawValue - pos.Z.RawValue) / 65536.0;
                    double horizSq = dx * dx + dz * dz;
                    double ownerDist = Math.Sqrt(horizSq + dy * dy);
                    double stop = comp->FollowStopDistance.RawValue / 65536.0;
                    // A ringed minion (T-013 spacing) rests on its ring, so only log it beyond that.
                    double rest = SpacingRings.TryGetValue(minion.Raw, out double ring) ? NecromancyPolicy.RestDistance(ring, stop) : stop;
                    if (!(ownerDist > rest + 1.0)) continue;

                    string moved = sampled ? NecromancyPolicy.DistanceRaw(last.Position.X.RawValue, last.Position.Y.RawValue,
                        last.Position.Z.RawValue, pos.X.RawValue, pos.Y.RawValue, pos.Z.RawValue).ToString("0.##") + "m" : "?";
                    Write(FormattableString.Invariant($"minion FOLLOW entity={NecromancyPolicy.EntityLabel(minion.Raw)} RaiseActionGuid=0x{comp->RaiseActionGuid.Value:X16} IsFollowing={(comp->IsFollowing.Value != 0)} moved={moved} ownerDist={ownerDist:0.##}m horiz={Math.Sqrt(horizSq):0.##}m dy={dy:0.##}m StuckDuration={comp->StuckDuration.RawValue / 65536.0:0.##}s FollowStartDistance={comp->FollowStartDistance.RawValue / 65536.0:0.##}m FollowStopDistance={stop:0.##}m MaxDistanceBeforeTeleport={comp->MaxDistanceBeforeTeleport.RawValue / 65536.0:0.##}m actionBusy={MinionActionBusy(f, minion)} idleFollow={BossTargetSuppressed.ContainsKey(minion.Raw)} nav={NavIndexLabel(f, minion)} ownerNav={NavIndexLabel(f, comp->Owner)}"));
                    if (++_followDiagnosticLines == FollowDiagnosticLimit)
                    {
                        Write($"minion follow diagnostics reached {FollowDiagnosticLimit} lines; stopped for this session");
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                _followDiagnosticsFailed = true;
                Write("minion follow diagnostics disabled: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static unsafe void RestoreFollowStartDistances(Frame __0)
        {
            var pending = FollowStartRestore;
            Exception failure = null;
            for (int i = pending.Count - 1; i >= 0; --i)
            {
                var (minion, field, original) = pending[i];
                try
                {
                    if (EntityRefExtensions.Has<RaisedMinionComponent>(minion, __0))
                    {
                        var c = EntityRefExtensions.Get<RaisedMinionComponent>(minion, __0);
                        if (field == 1) c->MaxDistanceBeforeTeleport.RawValue = original;
                        else if (field == 2) c->EnemySearchRadius.RawValue = original;
                        else c->FollowStartDistance.RawValue = original;
                    }
                    pending.RemoveAt(i);
                }
                catch (Exception e) { failure ??= e; }
            }
            if (failure != null) BreakTeleportHolds(failure);
        }

        private static void AfterRaiseExecute(Frame __0, EntityRef __1, RaiseMinionActionData __instance, bool __result)
        {
            if (!_enabled || IsHotSlimmed(__0)) return;
            try
            {
                if (_bossEnabled && _bossActions.Count > 0 && __instance != null && IsPrivateBossAction(__instance.Guid.Value)) LogBossExecute(__0, __1, __instance, __result);
                else if (__0 != null && __0.IsVerified && Interlocked.Increment(ref _executes) <= 200)
                    Write("raise Execute caster=" + __1.Raw + " -> " + __result + " A=" + BossId(__instance?.Guid.Value ?? 0));
            }
            catch (Exception e) { BossError("Execute log", e); }
        }

        private static void AfterCanRaise(Frame __0, EntityRef __1, bool __result)
        {
            if (__0 != null && __0.IsVerified && !IsHotSlimmed(__0) && Interlocked.Increment(ref _canRaise) <= 10)
                Write("raise CanRaiseNearby caster=" + __1.Raw + " -> " + __result);
        }

        private static void AfterHealExecute(Frame __0, EntityRef __1, bool __result)
        {
            if (__0 != null && __0.IsVerified && !IsHotSlimmed(__0) && Interlocked.Increment(ref _heals) <= 100)
                Write("healMinions Execute caster=" + __1.Raw + " -> " + __result);
        }

        // ---- main thread helpers -----------------------------------------------------------

        private static void CaptureHero()
        {
            try
            {
                var view = ViewFrame.Active;
                ulong raw = 0;
                if (view != null && !view.IsDisposed)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid) raw = hero.Raw;
                }
                long previous = Interlocked.Exchange(ref _heroRaw, unchecked((long)raw));
                if (unchecked((ulong)previous) != raw && raw != 0) Write("hero bound=" + raw);
            }
            catch (Exception e) { VisualError("hero", e); }
        }

        private static void VisualError(string stage, Exception e)
        {
            int count = Interlocked.Increment(ref _visualErrors);
            if (count <= 5) Write(stage + " ERROR " + e.GetType().Name + ": " + e.Message);
            if (count != 5) return;
            _visualsDisabled = true;
            StopGroundRiseVisuals();
            // T-142: undo the looks already applied (tint, VFX clones and their materials, owned tint components)
            // once, on the next main-thread update, so the cutoff does not leave minions tinted until restart.
            RequestVisualRestore("visual-cutoff");
            Write("minion visuals disabled after repeated errors; simulation continues");
        }

        // T-142: error budgets and visual latches are per world. The simulation cutoff itself stays latched until
        // restart (its log says so); a new world only clears the counters. Visual and damage-feature latches are
        // local and bounded, so a new world gets a fresh budget for them.
        private static void ResetWorldBreakers()
        {
            Interlocked.Exchange(ref _errors, 0);
            Interlocked.Exchange(ref _visualErrors, 0);
            Interlocked.Exchange(ref _riseVisualsStopped, 0);
            _visualsDisabled = false;
            ResetDamageBreaker();
            RequestVisualRestore("world-reset");
        }

        // Main thread only (OnUpdate), outside every loop over the look tables: a restore removes entries.
        private static volatile string _visualRestoreReason;

        private static void RequestVisualRestore(string reason) => _visualRestoreReason = reason;

        private static void RunPendingVisualRestore()
        {
            string reason = _visualRestoreReason;
            if (reason == null) return;
            _visualRestoreReason = null;
            int effects = AddedEffects.Count, looks = LookStates.Count;
            if (effects == 0 && looks == 0) return;
            foreach (ulong minion in new List<ulong>(AddedEffects.Keys))
                RemoveAddedEffect(minion, reason);
            foreach (IntPtr key in new List<IntPtr>(LookStates.Keys))
            {
                try { RestoreMinionLook(key, reason); }
                catch (Exception e) { Write("visual restore look ERROR " + e.GetType().Name + ": " + e.Message); }
            }
            RecentlyBoundLookViews.Clear();
            Write("visual restore source=" + reason + " effects=" + effects + "->" + AddedEffects.Count +
                  " looks=" + looks + "->" + LookStates.Count);
        }

        private static void Error(string stage, Exception e)
        {
            int count = Interlocked.Increment(ref _errors);
            if (count <= 5) Write(stage + " ERROR " + e.GetType().Name + ": " + e.Message);
            if (count != 5 || !_enabled) return;
            DisableSimulation();
            StopGroundRiseVisuals();
            Write("disabled after repeated errors; restart required");
        }

        private static void DisableSimulation()
        {
            _enabled = false;
            BossTargetSuppressed.Clear();
        }

        private static int _searchPathHit, _resolveNavDataHit, _raisedUpdateHit, _minionSpawnedHit,
            _minionTeleportedHit, _raiseDataHit, _enemyRegenHit, _npcDiedHit;

        private static void FirstHit(ref int flag, string name)
        {
            if (Interlocked.Exchange(ref flag, 1) == 0) Write("hook FIRST HIT " + name);
        }

        private static void Write(string text)
        {
            if (Pending.Count < 512) Pending.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + " " + text);
        }

        private static void Flush(bool force = false)
        {
            // Keep the MelonLoader echo in its original order and update cadence.
            int remaining = force ? Pending.Count : 64;
            while (remaining-- > 0 && Pending.TryDequeue(out var line))
            {
                FileLogBatch.Add(line);
                MelonLogger.Msg("[necromancy] " + line);
            }
            if (FileLogBatch.Count == 0) return;
            bool due = _fileLogGate.TryTake(Environment.TickCount64, 500);
            if (!force && !due) return;
            try { File.AppendAllLines(_logPath, FileLogBatch); } catch { }
            finally { FileLogBatch.Clear(); }
        }
    }
}
