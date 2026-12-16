using System;
using System.Runtime.CompilerServices;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using EntityView = Il2CppMoon.Forsaken.EntityView;

namespace CrucibleUnlock
{
    internal static partial class KeepersBossConfigRepair
    {
        // ---- View-side standby statue pose hooks (short NoInlining trampolines + prepared handlers) ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterUpdateCharacterView(HumanoidEnemyView __instance, ViewFrame __0, Frame __1, EntityRef __2, float __3)
        {
            if (!_viewHooksEnabled || __instance == null) return;
            if (!FourthKeepersRuntime.RouteActive && !FourthKeepersPresentation.HasOwners && FrozenAnimators.Count == 0 && WarmupFrames.Count == 0) return;
            HandleCharacterViewUpdate(__instance, __1, __2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeHumanoidReturned(HumanoidEnemyView __instance)
        {
            if (__instance == null) return;
            FourthKeepersPresentation.Release(__instance.Pointer);
            if (FrozenAnimators.Count == 0 && WarmupFrames.Count == 0) return;
            RestoreViewAnimator(__instance.Pointer, __instance);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeCharacterUnbound(CharacterView __instance)
        {
            if (__instance == null) return;
            FourthKeepersPresentation.Release(__instance.Pointer);
            if (FrozenAnimators.Count == 0 && WarmupFrames.Count == 0) return;
            RestoreViewAnimator(__instance.Pointer, __instance);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeEntityDestroyed(EntityView __instance)
        {
            if (__instance == null) return;
            FourthKeepersPresentation.Release(__instance.Pointer);
            if (FrozenAnimators.Count == 0 && WarmupFrames.Count == 0) return;
            RestoreViewAnimator(__instance.Pointer, __instance.TryCast<CharacterView>());
        }

        private static void HandleCharacterViewUpdate(HumanoidEnemyView view, Frame frame, EntityRef entity)
        {
            try
            {
                IntPtr key = view.Pointer;
                if (key == IntPtr.Zero) return;

                bool greatSword = false;
                bool keeper = _enabled && FourthKeepersRuntime.RouteActive && frame != null && entity.Raw != 0 &&
                    TryIdentifyKeepersBoss(frame, entity, out greatSword);
                bool shouldStandby = keeper && FourthKeepersRuntime.IsKeeperStandingBy(frame, entity);
                if (keeper)
                    FourthKeepersPresentation.Tick(view, frame, entity, greatSword, shouldStandby);
                else if (FourthKeepersPresentation.HasOwners)
                    FourthKeepersPresentation.Release(key);

                if (shouldStandby)
                {
                    bool hasWeapon = view.MainWeaponView != null || view.WeaponViewRight != null;
                    if (!hasWeapon)
                    {
                        WarmupFrames[key] = 0;
                        return;
                    }
                    int frames = WarmupFrames.TryGetValue(key, out int prev) ? prev + 1 : 1;
                    WarmupFrames[key] = frames;

                    if (KeepersBossConfigPolicy.ShouldFreezeStandbyAnimator(true, true, frames))
                    {
                        var moonAnim = view.CharacterAnimator;
                        if (moonAnim != null && moonAnim.Pointer != IntPtr.Zero)
                        {
                            if (!moonAnim.IsSuspended) moonAnim.IsSuspended = true;
                            var unityAnim = moonAnim.UnityAnimator;
                            if (unityAnim != null && unityAnim.Pointer != IntPtr.Zero && unityAnim.speed != 0f)
                                unityAnim.speed = 0f;
                            FrozenAnimators[key] = moonAnim;
                        }
                    }
                }
                else if (FrozenAnimators.ContainsKey(key) || WarmupFrames.ContainsKey(key))
                {
                    RestoreViewAnimator(key, view);
                }
            }
            catch (Exception e) { ViewError("standby-update", e); }
        }

        private static void RestoreViewAnimator(IntPtr key, CharacterView view)
        {
            try
            {
                WarmupFrames.Remove(key);
                MoonAnimator moonAnim = null;
                if (FrozenAnimators.TryGetValue(key, out var tracked))
                {
                    FrozenAnimators.Remove(key);
                    moonAnim = tracked;
                }
                else if (view != null)
                {
                    moonAnim = view.CharacterAnimator;
                }
                if (moonAnim != null && moonAnim.Pointer != IntPtr.Zero)
                {
                    if (moonAnim.IsSuspended) moonAnim.IsSuspended = false;
                    var unityAnim = moonAnim.UnityAnimator;
                    if (unityAnim != null && unityAnim.Pointer != IntPtr.Zero && unityAnim.speed == 0f)
                        unityAnim.speed = 1f;
                }
            }
            catch (Exception e) { ViewError("standby-restore", e); }
        }
    }
}
