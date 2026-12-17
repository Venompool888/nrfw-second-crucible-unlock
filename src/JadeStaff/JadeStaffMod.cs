#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using MelonLoader;

[assembly: MelonInfo(typeof(NRFWJadeStaff.JadeStaffMod), NRFWJadeStaff.JadeStaffPolicy.PluginName, NRFWJadeStaff.JadeStaffPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace NRFWJadeStaff
{
    // T-190: Excavation-line MK11 Jade Bo Staff + Razor-Rang Rune weapon plugin.
    // External assets are loaded at runtime from <GameDir>/UserData/JadeStaff/ (fallback %LOCALAPPDATA%/NRFW/JadeStaffAssets/)
    // or an explicit MelonPreferences asset_dir override. No third-party copyrighted assets are stored in this repository.
    public sealed partial class JadeStaffMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static string? _logPath;
        private static volatile bool _enabled;
        private static volatile bool _worldSimSeen;
        private static bool _textHooksAttempted;
        private static bool _menuHookSkipLogged;

        private static MelonPreferences_Entry<string>? _skinEntry;
        private static MelonPreferences_Entry<string>? _grantedEntry;
        private static string _skinKey = JadeStaffPolicy.DefaultSkinKey;
        private static string _configuredAssetDir = "";
        private static bool _stockFillmore = true;
        private static bool _useEnglishText;
        private static int _focusCost = JadeStaffPolicy.DefaultFocusCost;
        private static float _attackSpeedScale = 1.0f;
        private static bool _enableCustomWwiseAudio = JadeStaffPolicy.DefaultEnableCustomWwiseAudio;
        private static bool _includeB1Opener = JadeStaffPolicy.DefaultIncludeB1Opener;
        private static string _starterGrant = JadeStaffPolicy.DefaultStarterGrant;
        private static volatile string _grantedCharacters = "";
        private static int _grantDirty;
        private static long _heroRaw;
        private static int _errors;

        private static HarmonyLib.Harmony? _simHarmony;
        private static HarmonyLib.Harmony? _textHarmony;

        internal static bool IsEnabled => _enabled;
        internal static bool UseEnglishText => _useEnglishText;
        internal static bool UseExternalRuneIcons { get; private set; }
        internal static bool StockFillmoreEnabled => _stockFillmore;
        internal static int ConfiguredFocusCost => _focusCost;
        internal static float ConfiguredAttackSpeedScale => _attackSpeedScale;
        internal static bool EnableCustomWwiseAudio => _enableCustomWwiseAudio;
        internal static bool EnablePlagueParticles { get; private set; } = true;
        internal static bool EnableEmeraldEnds { get; private set; } = true;
        internal static bool IncludeB1Opener => _includeB1Opener;
        internal static string ConfiguredStarterGrant => _starterGrant;
        internal static string ActiveSkinKey => _skinKey;
        internal static ulong BoundHeroRaw => unchecked((ulong)Interlocked.Read(ref _heroRaw));

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWJadeStaff.log");

            var category = MelonPreferences.CreateCategory("NRFWJadeStaff", "NRFW Jade Staff (Bo Staff & Razor-Rang)");
            bool masterEnabled = category.CreateEntry("enabled", true,
                description: "Master switch for NRFW Jade Staff plugin.").Value;
            _skinEntry = category.CreateEntry("skin", JadeStaffPolicy.DefaultSkinKey,
                description: "External weapon skin preset: classic or emissive.");
            _skinKey = JadeStaffPolicy.NormalizeSkinKey(_skinEntry.Value);
            UseExternalRuneIcons = category.CreateEntry("use_external_rune_icons", false,
                description: "Prefer each rune's external PNG when available. Default uses engraved rune stones.").Value;
            _configuredAssetDir = (category.CreateEntry("asset_dir", "",
                description: "Optional override directory for external JadeStaff assets (manifest.json, .jmesh, .jmotion, PNG). Empty = <GameDir>/UserData/JadeStaff/ then %LOCALAPPDATA%/NRFW/JadeStaffAssets/.").Value ?? "").Trim();
            _starterGrant = (category.CreateEntry("starter_grant", JadeStaffPolicy.DefaultStarterGrant,
                description: "Character name (case-insensitive) or '*' (default: every offline character) to receive a one-time Golden Unique Jade Bo Staff in inventory on first world entry. Set to empty '' to disable and buy from Fillmore.").Value ?? "").Trim();
            _grantedEntry = category.CreateEntry("granted_characters", "",
                description: "Comma-separated character:item keys already granted. Clear to allow re-granting.");
            _grantedCharacters = _grantedEntry.Value ?? "";
            _focusCost = JadeStaffPolicy.ClampFocusCost(category.CreateEntry("focus_cost", JadeStaffPolicy.DefaultFocusCost,
                description: "Focus cost for Razor-Rang 1st throw (10..100; default 30, 2nd hold-chain throw costs 25 -> 55 total).").Value);
            _attackSpeedScale = JadeStaffPolicy.ClampAttackSpeedMultiplier(category.CreateEntry("attack_speed_scale", 1.0f,
                description: "Global combat pacing multiplier for all Jade Staff moves (0.75..1.50; default 1.0 applies Moon Studios nonlinear TimeScaleRegions).").Value);
            _enableCustomWwiseAudio = category.CreateEntry("enable_custom_wwise_audio", JadeStaffPolicy.DefaultEnableCustomWwiseAudio,
                description: "Enable native NRFW Wwise Cerim gender-adaptive voice & weapon SFX cues for Jade Staff moves (uses in-game volume sliders and 3D reverb).").Value;
            JadeStaffAccent.Volume = JadeStaffPolicy.ClampAudioVolume(category.CreateEntry("staff_accent_volume", 0.65f,
                description: "Wwise staff motion and confirmed contacts (0..1, 0 = native cues only). Follows master and sound FX sliders.").Value);
            // Keep the existing preference for players who disabled enchantment particles.
            EnablePlagueParticles = category.CreateEntry("enable_staff_trail", true,
                description: "Emerald Plague mist and sweep on the classic jade sections. Visual only.").Value;
            EnableEmeraldEnds = category.CreateEntry("enable_emerald_ends", true,
                description: "Transparent jade surface with internal lights and an opaque inner wall. Disable to use the original staff material.").Value;
            _includeB1Opener = category.CreateEntry("include_b1_opener", JadeStaffPolicy.DefaultIncludeB1Opener,
                description: "Include B1 opener in normal combo (false = seamless 3-stage B2->Spin->Kicks; true = 4-stage B1->B2->Spin->Kicks).").Value;
            _stockFillmore = category.CreateEntry("stock_fillmore_shop", true,
                description: "Stock Golden Unique Jade Bo Staff at Fillmore's shop in offline mode.").Value;
            string lang = (category.CreateEntry("text_language", "zh",
                description: "Item & rune display language: zh or en.").Value ?? "zh").Trim();
            _useEnglishText = string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase);

            string branch = ReadAssemblyMeta("GitBranch");
            string commit = ReadAssemblyMeta("GitCommit");
            Write("startup version=" + JadeStaffPolicy.Version + " branch=" + branch + " commit=" + commit +
                  " skin=" + _skinKey + " focusCost=" + _focusCost +
                  " secondFocusCost=" + JadeStaffPolicy.ComputeSecondThrowFocusCost(_focusCost) +
                  " runeIcons=" + (UseExternalRuneIcons ? "external" : "stone") +
                  " speedScale=" + _attackSpeedScale.ToString("0.00") +
                  " wwiseAudio=" + _enableCustomWwiseAudio + " includeB1=" + _includeB1Opener + " fillmore=" + _stockFillmore + " enabled=" + masterEnabled);
            Write("UNINSTALL NOTICE: custom-GUID Jade Staff lives in your save while carried/equipped; unequip & discard it or back up your save before uninstalling NRFWJadeStaff.");

            if (!masterEnabled)
            {
                Write("disabled by [NRFWJadeStaff].enabled=false");
                Flush();
                return;
            }

            try
            {
                JadeStaffBuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
                VerifyComponentLayouts();
                // Pre-initialize the single ProjectileData subclass before patching virtual UpdateReleasedProjectile.
                RuntimeHelpers.RunClassConstructor(typeof(StingerProjectileData).TypeHandle);
            }
            catch (Exception e)
            {
                Write("DISABLED preflight failed: " + e.GetType().Name + ": " + e.Message);
                Flush();
                return;
            }

            try
            {
                JadeStaffAudio.SetEnabled(_enableCustomWwiseAudio);
                JadeStaffAssets.Initialize(_configuredAssetDir, _skinKey);
                JadeLiveRuntime.Initialize();
                if (_enableCustomWwiseAudio) JadeStaffAccent.Load(JadeStaffAssets.AssetDirectory);
                Write("external assets initialized: ready=" + JadeStaffAssets.IsReady + " skin=" + JadeStaffAssets.ActiveSkinId);
            }
            catch (Exception e)
            {
                ReportError("assets-init", e);
            }

            _simHarmony = new HarmonyLib.Harmony("NRFW.JadeStaff.Sim");
            try
            {
                JadeStaffRegistry.InstallHooks(_simHarmony);
                JadeRazorRangSim.InstallHooks(_simHarmony);
                JadeStaffAnimator.InstallHooks(_simHarmony);
                JadeStaffWeaponVisual.InstallHooks(_simHarmony);
                JadeRazorRangVisual.InstallHooks(_simHarmony);

                bool run = JadeStaffAssets.LoadStudioRun(_simHarmony);
                _enabled = true;
                Write($"sim+visual hooks installed ({(run ? 20 : 19)} immediate, 2 deferred text hooks pending main menu)");
            }
            catch (Exception e)
            {
                try { _simHarmony.UnpatchSelf(); } catch { }
                _simHarmony = null;
                _enabled = false;
                Write("DISABLED hook installation failed: " + e.GetType().Name + ": " + e.Message);
            }

            Flush();
        }

        public override void OnDeinitializeMelon()
        {
            _enabled = false;
            try { JadeStaffWeaponVisual.Shutdown(); } catch { }
            try { JadeRazorRangVisual.Shutdown(); } catch { }
            try { JadeStaffAnimator.Shutdown(); } catch { }
            try { JadeStaffViews.Shutdown(); } catch { }
            try { JadeStaffAudio.Shutdown(); } catch { }
            try { JadeLiveRuntime.Shutdown(); } catch { }
            try { JadeStaffAssets.Shutdown(); } catch { }
            try { JadeHeavyAndParryMoves.ResetChargeState(); } catch { }
            try { JadeRazorRangSim.ResetRuntime(); } catch { }
            try { JadeStaffRegistry.ResetSession(); } catch { }
            try { _textHarmony?.UnpatchSelf(); } catch { }
            try { _simHarmony?.UnpatchSelf(); } catch { }
            _textHarmony = null;
            _simHarmony = null;
            Flush();
        }

        public override void OnUpdate()
        {
            if (!_enabled)
            {
                Flush();
                return;
            }

            try
            {
                CaptureHero();
                TryInstallDeferredTextHooks();
                PollSkinHotSwap();
                JadeLiveRuntime.PollMainThread();

                var verifiedFrame = ViewFrame.Active != null && !ViewFrame.Active.IsDisposed
                    ? ViewFrame.Active.GetQtnVerified()
                    : null;
                JadeStaffViews.PumpViews(verifiedFrame);
                JadeImpactListener.Pump(verifiedFrame);
                JadeStaffShop.SaveGrantsIfDirty();
            }
            catch (Exception e)
            {
                ReportError("update", e);
            }

            Flush();
        }

        internal static void MarkWorldSimSeen() => _worldSimSeen = true;

        internal static string GetGrantedCharacters() => _grantedCharacters;

        internal static void RecordGrantCharacter(string updatedCsv)
        {
            _grantedCharacters = updatedCsv;
            Interlocked.Exchange(ref _grantDirty, 1);
        }

        internal static void PersistGrantsIfDirty()
        {
            if (Interlocked.Exchange(ref _grantDirty, 0) == 0 || _grantedEntry == null) return;
            try
            {
                _grantedEntry.Value = _grantedCharacters;
                MelonPreferences.Save();
                Write("granted_characters saved");
            }
            catch (Exception e)
            {
                ReportError("grant-save", e);
            }
        }

        private static void PollSkinHotSwap()
        {
            if (_skinEntry == null) return;
            string desired = JadeStaffPolicy.NormalizeSkinKey(_skinEntry.Value);
            if (string.Equals(desired, _skinKey, StringComparison.OrdinalIgnoreCase)) return;

            _skinKey = desired;
            Write("skin changed -> " + _skinKey);
            try
            {
                JadeStaffAssets.ReloadSkin(_skinKey);
                JadeStaffViews.OnSkinChanged();
                JadeStaffWeaponVisual.OnSkinChanged();
                JadeRazorRangVisual.OnSkinChanged();
            }
            catch (Exception e)
            {
                ReportError("skin-reload", e);
            }
        }

        private static void TryInstallDeferredTextHooks()
        {
            if (_textHooksAttempted) return;
            if (_worldSimSeen)
            {
                if (!_menuHookSkipLogged)
                {
                    _menuHookSkipLogged = true;
                    Write("deferred text hooks SKIPPED: world simulation started before first main-menu frame; cloned LocalizedMessage still supplies names");
                }
                return;
            }

            _textHooksAttempted = true;
            _textHarmony = new HarmonyLib.Harmony("NRFW.JadeStaff.Text");
            try
            {
                JadeStaffViews.InstallDeferredTextHooks(_textHarmony);
                Write("deferred text hooks installed (2/2) at main menu");
            }
            catch (Exception e)
            {
                try { _textHarmony.UnpatchSelf(); } catch { }
                _textHarmony = null;
                Write("deferred text hooks FAILED: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // Unified audited Harmony helpers: every hook across JadeStaff must go through PatchPrefix / PatchPostfix
        // so tools/JadeStaffHookAudit and ExcavationIcfAudit verify 1:1 parity against JadeStaffPolicy.Hooks.
        internal static void PatchPrefix(
            HarmonyLib.Harmony harmony,
            Type targetType,
            string methodName,
            Type[] args,
            Type returnType,
            Type handlerType,
            string handlerName)
        {
            var method = ResolveTargetMethod(targetType, methodName, args, returnType);
            var handler = ResolveHandlerMethod(handlerType, handlerName);
            harmony.Patch(method, prefix: new HarmonyMethod(handler));
        }

        internal static void PatchPostfix(
            HarmonyLib.Harmony harmony,
            Type targetType,
            string methodName,
            Type[] args,
            Type returnType,
            Type handlerType,
            string handlerName)
        {
            var method = ResolveTargetMethod(targetType, methodName, args, returnType);
            var handler = ResolveHandlerMethod(handlerType, handlerName);
            harmony.Patch(method, postfix: new HarmonyMethod(handler));
        }

        private static MethodInfo ResolveTargetMethod(Type targetType, string methodName, Type[] args, Type returnType)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var method = targetType.GetMethod(methodName, flags, null, args, null);
            if (method == null || method.ReturnType != (returnType ?? typeof(void)))
                throw new MissingMethodException(targetType.FullName, methodName);
            return method;
        }

        private static MethodInfo ResolveHandlerMethod(Type handlerType, string handlerName)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            var handler = handlerType.GetMethod(handlerName, flags);
            if (handler == null)
                throw new MissingMethodException(handlerType.FullName, handlerName);
            return handler;
        }

        private static unsafe void VerifyComponentLayouts()
        {
            if (sizeof(EntityRef) != 8 ||
                Marshal.OffsetOf<ActionComponent>(nameof(ActionComponent.CurrentExecutionRequestId)).ToInt32() != JadeStaffPolicy.ActionComponentCurrentRequestIdOffset ||
                Marshal.OffsetOf<ActionComponent>(nameof(ActionComponent.ActionCtx)).ToInt32() != JadeStaffPolicy.ActionComponentActionCtxOffset ||
                Marshal.OffsetOf<ActionRuntime>(nameof(ActionRuntime.StateIndex)).ToInt32() != JadeStaffPolicy.ActionRuntimeStateIndexOffset ||
                Marshal.OffsetOf<ActionRuntime>(nameof(ActionRuntime.HoldingInput)).ToInt32() != JadeStaffPolicy.ActionRuntimeHoldingInputOffset ||
                Marshal.OffsetOf<ActionRuntime>(nameof(ActionRuntime.IsChargeAttack)).ToInt32() != JadeStaffPolicy.ActionRuntimeIsChargeAttackOffset ||
                Marshal.OffsetOf<ActionRuntime>(nameof(ActionRuntime.TargetHit)).ToInt32() != JadeStaffPolicy.ActionRuntimeTargetHitOffset ||
                Marshal.OffsetOf<ActionRuntime>(nameof(ActionRuntime.SpeedScalar)).ToInt32() != JadeStaffPolicy.ActionRuntimeSpeedScalarOffset ||
                Marshal.OffsetOf<ActionRuntime>(nameof(ActionRuntime.Target)).ToInt32() != JadeStaffPolicy.ActionRuntimeTargetOffset ||
                Marshal.OffsetOf<ActionRuntime>(nameof(ActionRuntime.Weapon)).ToInt32() != JadeStaffPolicy.ActionRuntimeWeaponOffset ||
                Marshal.OffsetOf<ActionRuntime>(nameof(ActionRuntime.Time)).ToInt32() != JadeStaffPolicy.ActionRuntimeTimeOffset ||
                Marshal.OffsetOf<FocusComponent>(nameof(FocusComponent.m_amount)).ToInt32() != JadeStaffPolicy.FocusComponentAmountOffset ||
                Marshal.OffsetOf<FocusComponent>(nameof(FocusComponent.m_maxAmount)).ToInt32() != JadeStaffPolicy.FocusComponentMaxAmountOffset ||
                Marshal.OffsetOf<PawnComponent>(nameof(PawnComponent.ControllerRef)).ToInt32() != JadeStaffPolicy.PawnControllerRefOffset ||
                Marshal.OffsetOf<PlayerControllerComponent>(nameof(PlayerControllerComponent.Player)).ToInt32() != JadeStaffPolicy.PlayerControllerPlayerOffset ||
                Marshal.OffsetOf<PlayerControllerComponent>(nameof(PlayerControllerComponent.LockedTargetInternal)).ToInt32() != JadeStaffPolicy.PlayerControllerLockedTargetOffset ||
                Marshal.OffsetOf<PlayerControllerComponent>(nameof(PlayerControllerComponent.SoftLockTargetInternal)).ToInt32() != JadeStaffPolicy.PlayerControllerSoftLockTargetOffset ||
                Marshal.OffsetOf<PlayerControllerComponent>(nameof(PlayerControllerComponent.CurrentActionInfo)).ToInt32() != JadeStaffPolicy.PlayerControllerCurrentActionInfoOffset ||
                Marshal.OffsetOf<PlayerControllerComponent>(nameof(PlayerControllerComponent.QueuedPluginIndex)).ToInt32() != JadeStaffPolicy.PlayerControllerQueuedPluginIndexOffset ||
                Marshal.OffsetOf<PlayerControllerComponent>(nameof(PlayerControllerComponent.PluginInstanceData)).ToInt32() != JadeStaffPolicy.PlayerControllerPluginInstanceDataOffset ||
                Marshal.OffsetOf<PlayerControllerPluginInstanceData>(nameof(PlayerControllerPluginInstanceData.Mainhand)).ToInt32() != JadeStaffPolicy.PluginInstanceDataMainhandOffset ||
                Marshal.OffsetOf<MainhandPlayerControllerPluginInstanceData>(nameof(MainhandPlayerControllerPluginInstanceData.HeroAttackType)).ToInt32() != JadeStaffPolicy.MainhandHeroAttackTypeOffset ||
                Marshal.OffsetOf<MainhandPlayerControllerPluginInstanceData>(nameof(MainhandPlayerControllerPluginInstanceData.AttackType)).ToInt32() != JadeStaffPolicy.MainhandAttackTypeOffset ||
                Marshal.OffsetOf<MainhandPlayerControllerPluginInstanceData>(nameof(MainhandPlayerControllerPluginInstanceData.ShouldUpdateCombo)).ToInt32() != JadeStaffPolicy.MainhandShouldUpdateComboOffset ||
                Marshal.OffsetOf<MainhandPlayerControllerPluginInstanceData>(nameof(MainhandPlayerControllerPluginInstanceData.WasAttackReleased)).ToInt32() != JadeStaffPolicy.MainhandWasAttackReleasedOffset ||
                Marshal.OffsetOf<ComboComponent>(nameof(ComboComponent.CurrentLength)).ToInt32() != JadeStaffPolicy.ComboComponentCurrentLengthOffset ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.DamageFlags)).ToInt32() != JadeStaffPolicy.ProjectileDamageFlagsOffset ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.DamageId)).ToInt32() != JadeStaffPolicy.ProjectileDamageIdOffset ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.State)).ToInt32() != JadeStaffPolicy.ProjectileStateOffset ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.Data)).ToInt32() != JadeStaffPolicy.ProjectileDataOffset ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.DisableHoming)).ToInt32() != JadeStaffPolicy.ProjectileDisableHomingOffset ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.FiringWeaponData)).ToInt32() != JadeStaffPolicy.ProjectileFiringWeaponOffset ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.InstigatorRef)).ToInt32() != JadeStaffPolicy.ProjectileInstigatorOffset ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.StateTime)).ToInt32() != JadeStaffPolicy.ProjectileStateTimeOffset ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.Velocity)).ToInt32() != JadeStaffPolicy.ProjectileVelocityOffset ||
                Marshal.OffsetOf<TransformComponent>(nameof(TransformComponent.RawPosition)).ToInt32() != JadeStaffPolicy.TransformRawPositionOffset ||
                Marshal.OffsetOf<WeaponComponent>(nameof(WeaponComponent._RuneSlots_)).ToInt32() != JadeStaffPolicy.WeaponComponentRuneSlotsOffset)
            {
                throw new InvalidOperationException("Quantum component layout mismatch against build " + JadeStaffPolicy.ExpectedBuildId + ".");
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

        internal static bool IsOfflineFrame(Frame f)
        {
            try { return f?.Game?.IsOffline == true; }
            catch (Exception e) { ReportError("offline-read", e); return false; }
        }

        internal static AssetGuid MakeGuid(long value) => new() { Value = value };

        internal static T? ResolveAsset<T>(Frame f, long guid) where T : AssetObject =>
            f?.Context?.ResourceManager?.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();

        internal static void ReportError(string stage, Exception e)
        {
            if (Interlocked.Increment(ref _errors) <= 20)
                Write(stage + " ERROR " + e.GetType().Name + ": " + e.Message);
        }

        internal static void Write(string message)
        {
            if (PendingLogs.Count < 512)
                PendingLogs.Enqueue(DateTime.UtcNow.ToString("HH:mm:ss.fff") + " " + message);
        }

        private static void Flush()
        {
            if (PendingLogs.IsEmpty) return;
            var lines = new List<string>();
            while (lines.Count < 64 && PendingLogs.TryDequeue(out string? line))
            {
                lines.Add(line);
                MelonLogger.Msg("[jade-staff] " + line);
            }
            try
            {
                if (!string.IsNullOrEmpty(_logPath) && lines.Count > 0)
                    File.AppendAllLines(_logPath, lines);
            }
            catch
            {
            }
        }

        private static string ReadAssemblyMeta(string key)
        {
            try
            {
                foreach (var attr in typeof(JadeStaffMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                {
                    if (string.Equals(attr.Key, key, StringComparison.Ordinal) && !string.IsNullOrEmpty(attr.Value))
                        return attr.Value;
                }
            }
            catch
            {
            }
            return "unknown";
        }
    }
}
