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
        private static readonly HashSet<long> CheckedAiControllers = new();
        private static readonly Dictionary<long, long> OriginalGroupAlertRaw = new();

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
            CheckedAiControllers.Clear();
        }

        // ---- 1. Sidling & optional AutoSneaking flag injection ----------------------------------

        private static unsafe void BeforePlayerControllerUpdate(Frame __0, FP __1, EntityRef __2)
        {
            if (!_enabled || __0 == null || !__2.IsValid) return;
            if (!_sidlingEnabled && !_autoSneakingEnabled) return;
            try
            {
                var pcc = TryGetCompPtr<PlayerControllerComponent>(__0, __2, ref _playerControllerCompIdx, "PlayerControllerComponent");
                if (pcc == null) return;

                int before = (int)pcc->PluginInstanceData.DebugFlags;
                int after = StealthPolicy.ApplySneakingDebugFlags(before, _sidlingEnabled, _autoSneakingEnabled);
                if (after == before) return;

                pcc->PluginInstanceData.DebugFlags = (PluginInstanceDebugFlags)after;
                if (__0.IsVerified && Interlocked.Increment(ref _sidlingApplyLogs) <= 10)
                    Write("sneaking DebugFlags controller=" + __2.Raw + " 0x" + before.ToString("X", CultureInfo.InvariantCulture) +
                          " -> 0x" + after.ToString("X", CultureInfo.InvariantCulture));
            }
            catch (Exception e) { Error("sidling-flags", e); }
        }

        private static void AfterWallTapPerformed(Frame __0, EntityRef __1)
        {
            if (!_enabled || __0 == null || !__0.IsVerified) return;
            if (Interlocked.Increment(ref _wallTapLogs) <= 25)
                Write("AINoiseSystem.OnSneakingWallTapPerformed entity=" + __1.Raw);
        }

        // ---- 2. Combat AI PerceptionData.GroupAlertRadius ---------------------------------------

        private static void BeforeAiCreateBehaviorTree(AiControllerData __instance, IAssetResolutionContext __0)
        {
            if (!_enabled || _groupAlertRadiusMeters <= 0f || __instance == null) return;
            try { PatchAiGroupAlertRadius(__instance, "CreateBehaviorTree"); }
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
            if (guid == 0 || !CheckedAiControllers.Add(guid)) return false;

            var perception = ai.PerceptionData;
            if (perception == null) return false;

            if (!OriginalGroupAlertRaw.TryGetValue(guid, out long originalRaw))
            {
                originalRaw = perception.GroupAlertRadius.RawValue;
                OriginalGroupAlertRaw[guid] = originalRaw;
            }

            bool isCritter = ai.TryCast<CritterAiControllerData>() != null;
            bool hasPerception = perception.HearingRadius.RawValue > 0 ||
                                 perception.HearingRadiusLoud.RawValue > 0 ||
                                 perception.VisionRadius.RawValue > 0;
            long targetRaw = StealthPolicy.ComputeGroupAlertRadiusRaw(originalRaw, hasPerception, isCritter, _groupAlertRadiusMeters);
            if (targetRaw == perception.GroupAlertRadius.RawValue) return false;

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
