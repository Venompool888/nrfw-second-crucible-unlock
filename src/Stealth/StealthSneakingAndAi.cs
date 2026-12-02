using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Stealth
{
    // Module B: Sidling (wall-sneak) + wall-tap (PluginInstanceDebugFlags.Sidling = 0x40)
    // and combat AI PerceptionData.GroupAlertRadius elevation.
    public sealed partial class StealthMod
    {
        private static int _sidlingApplyLogs;
        private static int _wallTapLogs;
        private static int _aiAlertPatchedCount;
        private static int _playerControllerCompIdx = -1;
        private static readonly Dictionary<ulong, int> OwnedFlags = new();

        private static int ResolveCompIdx(ref int cached, string name)
        {
            if (cached > 0) return cached;
            int idx = ComponentTypeId.GetComponentIndex(name);
            if (idx > 0) cached = idx;
            return idx;
        }

        private static unsafe T* TryGetCompPtr<T>(Frame f, EntityRef entity, ref int cachedIdx, string name) where T : unmanaged
        {
            if (f == null || !entity.IsValid) return null;
            int idx = ResolveCompIdx(ref cachedIdx, name);
            if (idx <= 0 || !f.Has(entity, idx)) return null;
            return (T*)f.GetPointer(entity, idx);
        }

        private static void ResetSneakingAndAiSession()
        {
            _sidlingApplyLogs = 0;
            _wallTapLogs = 0;
            _aiAlertPatchedCount = 0;
            OwnedFlags.Clear();
            _playerControllerCompIdx = -1;
        }

        // ---- 1. Sidling & optional AutoSneaking flag injection ----------------------------------

        private static unsafe void BeforePlayerControllerUpdate(Frame __0, FP __1, EntityRef __2)
        {
            try
            {
                if (!Active("sidling-flags") || !_enabled || __0 == null || !__2.IsValid || !__0.IsVerified) return;
                var binding = Volatile.Read(ref _binding);
                int desired = Volatile.Read(ref _desiredFlags);
                OwnedFlags.TryGetValue(__2.Raw, out int owned);
                if ((desired | owned) == 0) return;
                var game = __0.Game;
                if (binding.Hero == 0 || game?.Pointer != binding.Game || !game.IsOffline ||
                    __0.GetPlayerController(new PlayerRef { _index = binding.Player }).Raw != __2.Raw) desired = 0;
                if ((desired | owned) == 0) { Success("sidling-flags"); return; }
                var pcc = TryGetCompPtr<PlayerControllerComponent>(__0, __2, ref _playerControllerCompIdx, "PlayerControllerComponent");
                if (pcc == null) return;

                int before = (int)pcc->PluginInstanceData.DebugFlags;
                int after = StealthPolicy.ApplyOwnedFlags(before, desired, ref owned);
                if (after != before) pcc->PluginInstanceData.DebugFlags = (PluginInstanceDebugFlags)after;
                if (owned == 0) OwnedFlags.Remove(__2.Raw); else OwnedFlags[__2.Raw] = owned;
                Success("sidling-flags");
                if (after != before && Interlocked.Increment(ref _sidlingApplyLogs) <= 10)
                    Write("sneaking DebugFlags controller=" + __2.Raw + " 0x" + before.ToString("X", CultureInfo.InvariantCulture) +
                          " -> 0x" + after.ToString("X", CultureInfo.InvariantCulture));
            }
            catch (Exception e) { Error("sidling-flags", e); }
        }

        private static void AfterWallTapPerformed(Frame __0, EntityRef __1)
        {
            try
            {
                if (!Active("wall-tap") || !_enabled || __0 == null || _wallTapLogs >= 25) return;
                if (__0.IsVerified) { Write("AINoiseSystem.OnSneakingWallTapPerformed entity=" + __1.Raw); ++_wallTapLogs; }
                Success("wall-tap");
            }
            catch (Exception e) { Error("wall-tap", e); }
        }

        // ---- 2. Combat AI PerceptionData.GroupAlertRadius ---------------------------------------

        private static void BeforeAiCreateBehaviorTree(AiControllerData __instance, IAssetResolutionContext __0)
        {
            try
            {
                if (!Active("ai-group-alert") || !_enabled || _groupAlertRadiusMeters <= 0f || __instance == null) return;
                PatchAiGroupAlertRadius(__instance, "CreateBehaviorTree"); Success("ai-group-alert");
            }
            catch (Exception e) { Error("ai-group-alert", e); }
        }

        private static void ScanLoadedAiPerception()
        {
            if (_groupAlertRadiusMeters <= 0f) return;
            try
            {
                var resolver = Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
                var all = resolver?.m_allAssets;
                if (all == null)
                {
                    Write("ai-group-alert init scan skipped (AssetCtx list unavailable); CreateBehaviorTree hook will patch lazily");
                    return;
                }
                int scanned = 0, patched = 0;
                for (int i = 0; i < all.Count; ++i)
                {
                    var ai = all[i]?.TryCast<AiControllerData>();
                    if (ai == null) continue;
                    ++scanned;
                    if (PatchAiGroupAlertRadius(ai, "OnInit")) ++patched;
                }
                Write("ai-group-alert init scan: aiAssets=" + scanned + " raised=" + patched +
                      " target=" + _groupAlertRadiusMeters.ToString("0.##", CultureInfo.InvariantCulture) + "m");
            }
            catch (Exception e) { Error("ai-group-alert-scan", e); }
        }

        private static bool PatchAiGroupAlertRadius(AiControllerData ai, string source)
        {
            long guid = ai.Guid.Value;
            if (guid == 0) return false;

            var perception = ai.PerceptionData;
            if (perception == null) return false;

            long originalRaw = perception.GroupAlertRadius.RawValue;
            if (originalRaw != 0) return false;

            bool isCritter = ai.TryCast<CritterAiControllerData>() != null;
            bool hasPerception = perception.HearingRadius.RawValue > 0 ||
                                 perception.HearingRadiusLoud.RawValue > 0 ||
                                 perception.VisionRadius.RawValue > 0;
            long targetRaw = StealthPolicy.ComputeGroupAlertRadiusRaw(originalRaw, hasPerception, isCritter, _groupAlertRadiusMeters);
            if (targetRaw == perception.GroupAlertRadius.RawValue) return false;

            RestoreAssets.Add(() => { if (perception.GroupAlertRadius.RawValue == targetRaw) perception.GroupAlertRadius = new FP { RawValue = originalRaw }; });
            perception.GroupAlertRadius = new FP { RawValue = targetRaw };
            int total = Interlocked.Increment(ref _aiAlertPatchedCount);
            if (total <= 12)
                Write("ai-group-alert raised (" + source + ") guid=" + guid +
                      " " + (originalRaw / 65536.0).ToString("0.##", CultureInfo.InvariantCulture) + "m -> " +
                      (targetRaw / 65536.0).ToString("0.##", CultureInfo.InvariantCulture) + "m");
            return true;
        }
    }
}
