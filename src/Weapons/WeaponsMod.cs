using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken.Effects;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using MelonLoader;

[assembly: MelonInfo(typeof(NRFWWeapons.WeaponsMod), "NRFW Weapons", NRFWWeapons.WeaponsPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace NRFWWeapons
{
    // T-049: Restores three unimplemented player weapon classes (Nunchaku / Crossbow / Katana) as standalone runtime-cloned weapons.
    // Single-player oriented: offline Fillmore stocking & optional one-time starter pack grant; skips local mutations in multiplayer.
    // Uninstall note: unequip/discard custom-GUID weapons or back up saves before removing this plugin (same contract as Necromancy Codex).
    public sealed partial class WeaponsMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static string _logPath;
        private static bool _enabled;
        private static bool _englishText;
        private static bool _stockFillmore;
        private static bool _crossbowBowRunes;
        private static bool _useCustomPrefabs;
        private static bool _nunchakuSoftChain = true;
        private static bool _enableNunchakuFireThrowRune = true;
        private static bool _stockEleanorRunes = true;
        private static float _damageScale = WeaponsPolicy.DefaultDamageScale;
        private static CustomWeaponSpec[] _activeSpecs = Array.Empty<CustomWeaponSpec>();
        private static readonly Dictionary<long, CustomWeaponSpec> ActiveSpecsByItemGuid = new();
        private static readonly HashSet<long> AllManagedItemGuids = new(WeaponsPolicy.Weapons.Select(w => w.ItemGuid));

        private static MelonPreferences_Entry<string> _grantedEntry;
        private static string _grantCharacter = "";
        private static volatile string _grantedWeapons = "";
        private static int _grantDirty;

        private static HarmonyLib.Harmony _simHarmony;
        private static HarmonyLib.Harmony _textHarmony;
        private static volatile bool _worldSimSeen;
        private static bool _textHooksAttempted;
        private static bool _menuHookSkipLogged;
        private static long _heroRaw;
        private static int _errors;

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWWeapons.log");

            var category = MelonPreferences.CreateCategory("NRFWWeapons", "NRFW Weapons (Nunchaku / Crossbow / Katana)");
            bool masterEnabled = category.CreateEntry("enabled", true,
                description: "Master switch for NRFWWeapons (Nunchaku, Crossbow, Katana).").Value;
            bool nunchakuOn = category.CreateEntry("enable_nunchaku", true,
                description: "Enable Nunchaku class (Ironwhip Nunchaku, Whirlwind Nunchaku).").Value;
            bool crossbowOn = category.CreateEntry("enable_crossbow", true,
                description: "Enable two-handed Crossbow class (Siege Crossbow, Arbalest Crossbow).").Value;
            bool katanaOn = category.CreateEntry("enable_katana", true,
                description: "Enable two-handed Katana class (Sakura Katana, Crimson Odachi).").Value;
            string weaponFilter = category.CreateEntry("enabled_weapons", "",
                description: "Optional comma-separated weapon keys to enable (empty = all weapons of enabled classes). Keys: nunchaku_ironwhip, nunchaku_whirlwind, crossbow_siege, crossbow_arbalest, katana_sakura, katana_odachi.").Value;
            _stockFillmore = category.CreateEntry("stock_fillmore_shop", true,
                description: "Add enabled weapons to Fillmore's (Sacrament blacksmith) restock tables and top up his existing offline shelves.").Value;
            _crossbowBowRunes = category.CreateEntry("enable_crossbow_bow_runes", true,
                description: "Allow Crossbows (WeaponClass=30) to socket shipped Bow/Greatbow runes at Eleanor's shop.").Value;
            _useCustomPrefabs = category.CreateEntry("use_custom_prefabs", true,
                description: "Bind shipped-but-unreleased 3D weapon prefabs (ironwhipChains, crossbowA, crossbowTestC, grassCutter, obsidianHowl). False falls back to template visuals.").Value;
            _nunchakuSoftChain = category.CreateEntry("enable_nunchaku_soft_chain", true,
                description: "Enable runtime mesh splitting and physics chain bending for nunchaku weapons.").Value;
            _enableNunchakuFireThrowRune = category.CreateEntry("enable_nunchaku_fire_throw_rune", true,
                description: "Enable Nunchaku-exclusive Blazing Twin-Throw rune (T-133: throws and catches BOTH blazing nunchaku).").Value;
            _stockEleanorRunes = category.CreateEntry("stock_eleanor_runes", true,
                description: "Stock enabled custom weapon runes (Blazing Twin-Throw) at Eleanor's Sacrament rune shop.").Value;
            float rawScale = category.CreateEntry("damage_scale", WeaponsPolicy.DefaultDamageScale,
                description: "Global damage scaling multiplier for NRFWWeapons (clamped to 0.5 .. 2.0).").Value;
            _damageScale = WeaponsPolicy.ClampDamageScale(rawScale);
            string lang = category.CreateEntry("text_language", "zh",
                description: "Weapon name/description language: zh or en.").Value;
            _englishText = string.Equals(lang?.Trim(), "en", StringComparison.OrdinalIgnoreCase);
            _grantCharacter = (category.CreateEntry("grant_character", "",
                description: "Optional character name (case-insensitive) to receive a one-time starter pack of enabled White weapons in the bag. Default empty (buy from Fillmore).").Value ?? "").Trim();
            _grantedEntry = category.CreateEntry("granted_weapons", "",
                description: "Comma-separated character:weapon_key pairs already granted. Remove an entry to allow granting again.");
            _grantedWeapons = _grantedEntry.Value ?? "";

            string branch = ReadAssemblyMeta("GitBranch");
            string commit = ReadAssemblyMeta("GitCommit");
            Write("startup version=" + WeaponsPolicy.Version + " branch=" + branch + " commit=" + commit +
                  " damage_scale=" + _damageScale.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) +
                  " custom_prefabs=" + _useCustomPrefabs + " soft_chain=" + _nunchakuSoftChain +
                  " dual_throw_rune=" + _enableNunchakuFireThrowRune + " stock_eleanor=" + _stockEleanorRunes);
            Write("UNINSTALL NOTICE: custom-GUID weapons live in your save while carried/equipped; unequip & discard them or back up your save before uninstalling NRFWWeapons.");

            try
            {
                WeaponsBuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                Write("DISABLED build guard failed: " + e.GetType().Name + ": " + e.Message);
                Flush();
                return;
            }

            _activeSpecs = WeaponsPolicy.SelectEnabledWeapons(masterEnabled, nunchakuOn, crossbowOn, katanaOn, weaponFilter);
            ActiveSpecsByItemGuid.Clear();
            foreach (var spec in _activeSpecs) ActiveSpecsByItemGuid[spec.ItemGuid] = spec;

            if (_activeSpecs.Length == 0)
            {
                Write("no weapons enabled in [NRFWWeapons]; plugin idle");
                Flush();
                return;
            }

            _simHarmony = new HarmonyLib.Harmony("NRFW.Weapons.Sim");
            try
            {
                PatchPostfix(_simHarmony, typeof(SystemSetup), "CreateSystems",
                    new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                    nameof(AfterCreateSystems), typeof(Il2CppReferenceArray<SystemBase>));
                PatchPostfix(_simHarmony, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, nameof(AfterContentInit), typeof(void));
                PatchPostfix(_simHarmony, typeof(EndOfFrameSystem), "Update",
                    new[] { typeof(Frame) }, nameof(AfterEndOfFrame), typeof(void));
                PatchPrefix(_simHarmony, typeof(PlayerSerialization), "LoadHeroFromPlayerSerializedData",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(CharacterContents) },
                    nameof(BeforeHeroLoad), typeof(bool));
                PatchPostfix(_simHarmony, typeof(Il2CppMoon.Forsaken.HeroWeaponView), "OnEquip",
                    Array.Empty<Type>(), nameof(AfterWeaponViewEquip), typeof(void));
                PatchPostfix(_simHarmony, typeof(Il2CppMoon.Forsaken.HeroWeaponView), "OnUpdate",
                    new[] { typeof(float) }, nameof(AfterWeaponViewUpdate), typeof(void));
                PatchPrefix(_simHarmony, typeof(Il2CppMoon.Forsaken.HeroWeaponView), "CleanUp",
                    Type.EmptyTypes, nameof(BeforeWeaponViewCleanUp), typeof(void));
                PatchPostfix(_simHarmony, typeof(WeaponEnchantmentEffect), "LateUpdateTick",
                    Type.EmptyTypes, nameof(AfterWeaponEnchantmentLateUpdate), typeof(void));
                InstallDualThrowSimHooks(_simHarmony);

                Releases.Bind("Weapons", PumpWeaponViews, () => _session == _viewSession ? _session?.Storage ?? IntPtr.Zero : IntPtr.Zero, () => _viewContext,
                    visit =>
                    {
                        foreach (var v in WeaponViews.Values)
                            if (v.Weapon.ViewReady) visit(v.Wrapper, v.Rows.Insert);
                        VisitDualThrowViews(visit);
                    });
                _enabled = true;
                Write("sim hooks installed (17/17); active weapons=" + _activeSpecs.Length +
                      " [" + string.Join(", ", _activeSpecs.Select(s => s.Key)) + "]" +
                      " dualThrowRune=" + _enableNunchakuFireThrowRune);
            }
            catch (Exception e)
            {
                try { _simHarmony.UnpatchSelf(); } catch { }
                _simHarmony = null;
                _enabled = false;
                Write("DISABLED sim hooks install failed: " + e.GetType().Name + ": " + e.Message);
            }

            Flush();
        }

        public override void OnDeinitializeMelon()
        {
            _enabled = false;
            try { ResetDualThrowRuntimeState(); } catch { }
            try { DisposeAllNunchakuSoftChains(clearMeshCache: true); } catch { }
            RetireWeaponViews();
            Releases.Finish();
            try { _textHarmony?.UnpatchSelf(); } catch { }
            try { _simHarmony?.UnpatchSelf(); } catch { }
            Flush();
        }

        public override void OnUpdate()
        {
            if (!_enabled)
            {
                Flush();
                return;
            }

            CaptureHero();
            TryInstallDeferredTextHooks();
            PumpWeaponViews();
            SaveGrantsIfDirty();
            Flush();
        }

        public override void OnLateUpdate()
        {
            if (!_enabled) return;
            LateUpdateDualThrowChoreography();
        }

        // Installs HeroItemDataAsset.GetName/GetDescription on the very first OnUpdate frame (after all plugins'
        // OnLateInitializeMelon JIT preflights finish, and before any simulation world can start).
        private static void TryInstallDeferredTextHooks()
        {
            if (_textHooksAttempted) return;
            if (_worldSimSeen)
            {
                if (!_menuHookSkipLogged)
                {
                    _menuHookSkipLogged = true;
                    Write("deferred text hooks SKIPPED: world simulation started before first main-menu frame; cloned ItemNameMsg still provides weapon titles");
                }
                return;
            }

            _textHooksAttempted = true;
            _textHarmony = new HarmonyLib.Harmony("NRFW.Weapons.Text");
            try
            {
                PatchPostfix(_textHarmony, typeof(HeroItemDataAsset), "GetName", Type.EmptyTypes,
                    nameof(AfterWeaponName), typeof(string));
                PatchPostfix(_textHarmony, typeof(HeroItemDataAsset), "GetDescription", Type.EmptyTypes,
                    nameof(AfterWeaponDescription), typeof(string));
                Write("deferred text hooks installed (2/2) at main menu");
            }
            catch (Exception e)
            {
                try { _textHarmony.UnpatchSelf(); } catch { }
                _textHarmony = null;
                Write("deferred text hooks FAILED: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string handler, Type returns)
        {
            var method = ResolveMethod(type, name, args, returns);
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(WeaponsMod).GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string handler, Type returns)
        {
            var method = ResolveMethod(type, name, args, returns);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(WeaponsMod).GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static MethodInfo ResolveMethod(Type type, string name, Type[] args, Type returns)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, args, null);
            if (method == null || method.ReturnType != (returns ?? typeof(void)))
                throw new MissingMethodException(type.FullName, name);
            return method;
        }

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (!_enabled || __result == null) return;
            _worldSimSeen = true;
            ResetSession();
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            try
            {
                if (!_enabled || __0 == null || !__0.IsVerified) return;
                TickDualThrowQuarantine(__0);
                TickShopAndGrants(__0);
            }
            catch (Exception e)
            {
                ReportError("end-of-frame", e);
            }
        }

        private static void CaptureHero()
        {
            try
            {
                var view = ViewFrame.Active;
                ulong raw = 0;
                if (view != null && !view.IsDisposed)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid)
                        raw = hero.Raw;
                }
                long prev = Interlocked.Exchange(ref _heroRaw, unchecked((long)raw));
                if (unchecked((ulong)prev) != raw && raw != 0)
                    Write("hero bound=" + raw);
            }
            catch (Exception e)
            {
                ReportError("capture-hero", e);
            }
        }

        private static string HeroName(Frame f, EntityRef hero)
        {
            try
            {
                if (RuntimeCharacterDataAPI.TryGetCharacterRef(f, hero, out RuntimeCharacterReference character))
                    return SavesAPIReferenceExtensions.GetName(character, f) ?? "";
            }
            catch (Exception e)
            {
                ReportError("hero-name", e);
            }
            return "";
        }

        private static T Asset<T>(Frame f, long guid) where T : AssetObject =>
            f.Context.ResourceManager.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();

        private static AssetGuid MakeGuid(long value) => new AssetGuid { Value = value };
        private static string HexId(long value) => "0x" + value.ToString("X16");

        private static bool IsOfflineFrame(Frame f)
        {
            try { return f?.Game?.IsOffline == true; }
            catch (Exception e) { ReportError("offline-read", e); return false; }
        }

        private static string ReadAssemblyMeta(string key)
        {
            try
            {
                foreach (var attr in typeof(WeaponsMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                    if (string.Equals(attr.Key, key, StringComparison.Ordinal)) return attr.Value ?? "unknown";
            }
            catch { }
            return "unknown";
        }

        private static void ReportError(string stage, Exception e)
        {
            if (Interlocked.Increment(ref _errors) <= 12)
                Write(stage + " ERROR " + e.GetType().Name + ": " + e.Message);
        }

        private static void Write(string text)
        {
            if (PendingLogs.Count < 512)
                PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + " " + text);
        }

        private static void Flush()
        {
            if (PendingLogs.IsEmpty) return;
            var lines = new List<string>();
            while (lines.Count < 64 && PendingLogs.TryDequeue(out var line))
            {
                lines.Add(line);
                MelonLogger.Msg("[weapons] " + line);
            }
            try
            {
                if (!string.IsNullOrEmpty(_logPath))
                    File.AppendAllLines(_logPath, lines);
            }
            catch { }
        }
    }
}
