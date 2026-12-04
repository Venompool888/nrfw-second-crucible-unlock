using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using MelonLoader;

[assembly: MelonInfo(typeof(Stealth.StealthMod), "NRFW Stealth", Stealth.StealthPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace Stealth
{
    public sealed partial class StealthMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static string _logPath;
        private readonly HarmonyLib.Harmony _hooks = new("NRFW.Stealth");
        private static bool _enabled, _invisibilityEnabled, _spectreInShop, _riposteAllMeleeEnabled;
        private static float _groupAlertRadiusMeters;
        private static StealthCoopMode _coopMode;
        private static int _desiredFlags;
        private static MelonPreferences_Entry<string> _grantedCharactersEntry;
        private static string _targetCharacter, _grantReceipt;
        private static volatile bool _grantRequested;

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }
            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWStealth.log");
            var category = MelonPreferences.CreateCategory("NRFWStealth", "NRFW Stealth");
            _invisibilityEnabled = category.CreateEntry("invisibility_enabled", true, description: "Register the missing invisibility system, attach its hero effect and guard empty timelines.").Value;
            _spectreInShop = category.CreateEntry("spectre_in_shop", true, description: "Stock Eleanor's table and shelves only in confirmed offline worlds.").Value;
            _targetCharacter = (category.CreateEntry("grant_character", StealthPolicy.DefaultGrantCharacter, description: "Optional character to receive the utility rune once offline. Empty = disabled.").Value ?? "").Trim();
            _grantedCharactersEntry = category.CreateEntry("granted_characters", "", description: "Characters with confirmed grants (comma-separated, case-insensitive).");
            _grantRequested = StealthPolicy.ShouldGrantCharacter(_targetCharacter, _grantedCharactersEntry.Value);
            _desiredFlags = StealthPolicy.ApplySneakingDebugFlags(0, category.CreateEntry("sidling_enabled", true, description: "Enable wall-sneak and wall-tap on the local controller.").Value,
                category.CreateEntry("auto_sneaking_enabled", false, description: "Set AutoSneaking as well. False preserves manual control.").Value);
            _groupAlertRadiusMeters = StealthPolicy.ClampGroupAlertRadius(category.CreateEntry("group_alert_radius_meters", StealthPolicy.DefaultGroupAlertRadiusMeters, description: "Radius for perceptive combat AI with zero shipped radius (0-30m, 0 = vanilla).").Value);
            _riposteAllMeleeEnabled = category.CreateEntry("riposte_all_melee_enabled", true, description: "Extend humanoid and bruiser Riposte configs to all 29 melee classes.").Value;
            _coopMode = StealthPolicy.ParseCoopMode(category.CreateEntry("coop_sync", StealthPolicy.DefaultCoopMode, description: "on always skips local writes; auto/off require positive offline evidence.").Value);
            Write("startup version=" + StealthPolicy.Version + " flags=" + _desiredFlags + " invis=" + _invisibilityEnabled +
                " shop=" + _spectreInShop + " alert=" + _groupAlertRadiusMeters + " riposte=" + _riposteAllMeleeEnabled + " coop=" + _coopMode);

            try
            {
                StealthBuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
                Patch(typeof(SystemSetup), "CreateSystems", new[] { typeof(RuntimeConfig), typeof(SimulationConfig) }, nameof(AfterCreateSystems), typeof(Il2CppReferenceArray<SystemBase>));
                Patch(typeof(MoonQuantumGame), "OnDestroy", Type.EmptyTypes, nameof(BeforeGameDestroy));
                Patch(typeof(EndOfFrameSystem), "Update", new[] { typeof(Frame) }, nameof(AfterEndOfFrame));
                Patch(typeof(InitializeContentSystem), "OnInit", new[] { typeof(Frame) }, nameof(AfterInitializeContent));
                if (_invisibilityEnabled)
                {
                    Patch(typeof(ActionData), "CanExecute", new[] { typeof(Frame), typeof(EntityRef) }, nameof(BeforeActionDataCanExecute), typeof(bool));
                    Patch(typeof(InvisibilityActionData), "Execute", new[] { typeof(Frame), typeof(EntityRef) }, nameof(BeforeInvisibilityActionExecute), typeof(bool));
                    Patch(typeof(InvisibilityActionData), "Execute", new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterInvisibilityActionExecute), typeof(bool));
                    Patch(typeof(InvisibilityActionData), "Update", new[] { typeof(Frame), typeof(EntityRef), typeof(FP) }, nameof(AfterInvisibilityActionUpdate));
                    Patch(typeof(InvisibilityActionData), "HasFinished", new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterInvisibilityHasFinished), typeof(bool));
                    Patch(typeof(InvisibilityActionData), "PerformCleanup", new[] { typeof(Frame), typeof(EntityRef), typeof(bool) }, nameof(BeforeInvisibilityPerformCleanup));
                    Patch(typeof(InvisibilitySystem), "OnDamageResolved", new[] { typeof(Frame), typeof(Damage), typeof(DamageResponse) }, nameof(AfterInvisibilityDamageResolved));
                    Patch(typeof(InvisibilitySystem), "OnPlayerDied", new[] { typeof(Frame), typeof(EntityRef), typeof(Damage), typeof(DamageResponse), typeof(int) }, nameof(AfterInvisibilityPlayerDied));
                    Patch(typeof(HeroView), "OnEnable", Type.EmptyTypes, nameof(AfterHeroViewOnEnable));
                    Patch(typeof(HeroView), "OnBoundToEntity", new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterHeroViewBoundToEntity));
                    Patch(typeof(InvisibilityVisualEffect), "OnInvisibilityActivated", new[] { typeof(EventInvisibilityActivated) }, nameof(BeforeInvisibilityActivated));
                    Patch(typeof(InvisibilityVisualEffect), "OnInvisibilityDeactivated", new[] { typeof(EventInvisibilityDeactivated) }, nameof(AfterInvisibilityDeactivated));
                    Patch(typeof(TimelineActionView), "OnStartView", Type.EmptyTypes, nameof(BeforeTimelineStartView));
                    Patch(typeof(TimelineActionView), "OnUpdateView", new[] { typeof(float) }, nameof(BeforeTimelineUpdateView));
                }
                Patch(typeof(PlayerControllerData), "OnUpdateEntityInstance", new[] { typeof(Frame), typeof(FP), typeof(EntityRef) }, nameof(BeforePlayerControllerUpdate));
                Patch(typeof(AINoiseSystem), "OnSneakingWallTapPerformed", new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterWallTapPerformed));
                if (_groupAlertRadiusMeters > 0)
                    Patch(typeof(AiControllerData), "CreateBehaviorTree", new[] { typeof(IAssetResolutionContext) }, nameof(BeforeAiCreateBehaviorTree), typeof(Tree));
                if (_riposteAllMeleeEnabled)
                    Patch(typeof(FinisherWeaponConfig), "GetAction", new[] { typeof(WeaponClass) }, nameof(BeforeFinisherGetAction), typeof(AssetRefFinisherPairedActionData));
                _enabled = true;
                Write("installed all enabled hooks cleanly");
            }
            catch (Exception e) { _hooks.UnpatchSelf(); Write("DISABLED installation: " + e); }
            Flush();
        }

        private void Patch(Type type, string name, Type[] args, string callback, Type returns = null)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, args, null);
            if (method == null || method.ReturnType != (returns ?? typeof(void))) throw new MissingMethodException(type.FullName, name);
            var hook = new HarmonyMethod(typeof(StealthMod).GetMethod(callback, BindingFlags.NonPublic | BindingFlags.Static));
            if (callback.StartsWith("Before", StringComparison.Ordinal)) _hooks.Patch(method, prefix: hook);
            else _hooks.Patch(method, postfix: hook);
        }

        private static T Asset<T>(Frame f, long guid) where T : AssetObject =>
            f?.Context?.ResourceManager?.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();

        private static void Write(string text)
        {
            if (PendingLogs.Count < 512) PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + text);
        }

        private static void Flush()
        {
            if (PendingLogs.IsEmpty || string.IsNullOrEmpty(_logPath)) return;
            var batch = new List<string>();
            while (PendingLogs.TryDequeue(out string line)) batch.Add(line);
            if (batch.Count > 0) File.AppendAllLines(_logPath, batch);
        }
    }
}
