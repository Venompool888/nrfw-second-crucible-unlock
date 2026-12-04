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
        private static int _sidlingEnterLogs;
        private static int _wallTapInputLogs;
        private static int _wallTapLogs;
        private static int _aiAlertPatchedCount;
        private static int _playerControllerCompIdx = -1;
        private static int _aiTargetableCompIdx = -1;
        private static int _actionCompIdx = -1;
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
            _sidlingEnterLogs = 0;
            _wallTapInputLogs = 0;
            _wallTapLogs = 0;
            _aiAlertPatchedCount = 0;
            CheckedAiControllers.Clear();
        }

        // ---- 1. Sidling (undetected auto-stick) & 100%-responsive X wall-tap -------------------

        private static unsafe bool IsHeroSidling(Frame f, EntityRef hero, long expectedGuid = StealthPolicy.HeroSneakingDataGuid)
        {
            var ac = TryGetCompPtr<ActionComponent>(f, hero, ref _actionCompIdx, "ActionComponent");
            if (ac == null) return false;
            var layer1 = ac->GetData(f, 1);
            return layer1 != null && layer1.Guid.Value == expectedGuid;
        }

        private static unsafe SneakingInstanceData* TryGetLayer1SneakingInstance(Frame f, EntityRef hero, long expectedGuid)
        {
            var ac = TryGetCompPtr<ActionComponent>(f, hero, ref _actionCompIdx, "ActionComponent");
            if (ac == null) return null;
            var layer1 = ac->GetData(f, 1);
            if (layer1 == null || layer1.Guid.Value != expectedGuid) return null;

            byte* acBytes = (byte*)ac;
            // ActionComponent.ActionInstanceDataAllocation @0x04 (int[2]: layer 0 @0x04, layer 1 @0x08)
            int allocSize = *(int*)(acBytes + 0x08);
            if (allocSize < StealthPolicy.SneakingInstanceDataMinSize) return null;

            // ActionComponent._ActionInstanceData_ @0x24 (Ptr[2]: layer 0 @0x24, layer 1 @0x28)
            int ptrOffset = *(int*)(acBytes + 0x28);
            if (ptrOffset <= 0) return null;

            var heap = f.Heap;
            if (heap == null) return null;
            return (SneakingInstanceData*)heap.Void(new Ptr { Offset = ptrOffset });
        }

        private static unsafe void BeforePlayerControllerUpdate(Frame __0, FP __1, EntityRef __2)
        {
            if (!_enabled || __0 == null || !__2.IsValid) return;
            try
            {
                var pcc = TryGetCompPtr<PlayerControllerComponent>(__0, __2, ref _playerControllerCompIdx, "PlayerControllerComponent");
                if (pcc == null) return;

                EntityRef hero = pcc->Hero;
                bool hasLockedTarget = hero.IsValid && pcc->HasLockedTarget(__0);
                int heroFlags = 0;
                int attackersCount = 0;
                bool isInvisible = false;
                bool currentlySidling = false;
                if (hero.IsValid)
                {
                    var hc = TryGetCompPtr<HeroComponent>(__0, hero, ref _heroCompIdx, "HeroComponent");
                    if (hc != null) heroFlags = (int)hc->Flags;
                    var at = TryGetCompPtr<AiTargetableComponent>(__0, hero, ref _aiTargetableCompIdx, "AiTargetableComponent");
                    if (at != null) attackersCount = at->AttackersCount;
                    isInvisible = AiTargetableComponent.IsInvisible(__0, hero);
                    currentlySidling = IsHeroSidling(__0, hero);
                }

                int before = (int)pcc->PluginInstanceData.DebugFlags;
                bool wantAuto = StealthPolicy.ShouldEnableAutoSneaking(
                    _wallSneakMode,
                    _sidlingEnabled,
                    heroFlags,
                    attackersCount,
                    isInvisible,
                    hasLockedTarget,
                    currentlySidling,
                    (before & StealthPolicy.DebugFlagAutoSneaking) != 0);

                int after = StealthPolicy.ApplySneakingDebugFlags(before, _sidlingEnabled, wantAuto);
                if (after == before) return;

                pcc->PluginInstanceData.DebugFlags = (PluginInstanceDebugFlags)after;
                if (__0.IsVerified && Interlocked.Increment(ref _sidlingApplyLogs) <= 20)
                    Write("sneaking DebugFlags controller=" + __2.Raw +
                          " 0x" + before.ToString("X", CultureInfo.InvariantCulture) +
                          " -> 0x" + after.ToString("X", CultureInfo.InvariantCulture) +
                          " (mode=" + StealthPolicy.WallSneakModeText(_wallSneakMode) +
                          " combat=" + ((heroFlags & StealthPolicy.HeroFlagSelfInCombat) != 0) +
                          " attackers=" + attackersCount +
                          " invis=" + isInvisible +
                          " locked=" + hasLockedTarget + ")");
            }
            catch (Exception e) { Error("sidling-flags", e); }
        }

        private static void AfterSneakingExecute(SneakingData __instance, Frame __0, EntityRef __1, bool __result)
        {
            if (!_enabled || !__result || __0 == null || !__0.IsVerified) return;
            if (Interlocked.Increment(ref _sidlingEnterLogs) <= 20)
                Write("sidling entered entity=" + __1.Raw +
                      " action=" + (__instance?.Guid.Value ?? 0) +
                      " mode=" + StealthPolicy.WallSneakModeText(_wallSneakMode));
        }

        private static unsafe void AfterSneakingOnPlayerControllerUpdate(
            SneakingData __instance,
            Frame __0,
            EntityRef __1,
            EntityRef __2,
            Il2CppQuantum.Input* __3,
            FP __4)
        {
            if (!_enabled || !_sidlingEnabled || __0 == null || __3 == null || !__2.IsValid) return;
            try
            {
                bool attackPressed = __3->Attack._frameDown > 0 && __3->Attack._frameDown == __3->Attack._frameCurrent;
                if (!attackPressed) return;

                long expectedGuid = __instance?.Guid.Value ?? StealthPolicy.HeroSneakingDataGuid;
                var inst = TryGetLayer1SneakingInstance(__0, __2, expectedGuid);
                if (inst == null) return;

                int state = (int)inst->State;
                var action = StealthPolicy.ShouldTriggerWallTap(_sidlingEnabled, attackPressed, state);
                if (action == WallTapAction.StartTapNow)
                {
                    inst->State = SneakingState.Tap;
                    inst->WantsTap = default;
                    inst->StateTime = default;
                    inst->DesiredMovementSpeed = default;
                    if (__0.IsVerified && Interlocked.Increment(ref _wallTapInputLogs) <= 25)
                        Write("wall-tap triggered (X) entity=" + __2.Raw + " fromState=" + state);
                }
                else if (action == WallTapAction.QueueTap)
                {
                    inst->WantsTap = new QBoolean { Value = 1 };
                    if (__0.IsVerified && Interlocked.Increment(ref _wallTapInputLogs) <= 25)
                        Write("wall-tap queued (X) entity=" + __2.Raw + " fromState=" + state);
                }
            }
            catch (Exception e) { Error("sneaking-wall-tap", e); }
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
