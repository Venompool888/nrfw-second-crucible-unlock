using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Timeline;
using Il2CppMoon.Wwise;
using UnityEngine;

namespace CrucibleUnlock
{
    // Repairs missing MoonSoundHost references on private cloned weapon prefabs
    // (69 attacks on deadTideBruiserGreatAxeAViewVariant, 3 on inquisitorDoubleDaggersViewVariant).
    // Only touches the private runtime clone; shared source prefabs remain untouched.
    internal static class EnemyRestorationWeaponAudioRepair
    {
        private const int MaxNodesPerWeapon = 4096;
        private static readonly EnemyRestorationWeaponAudioRepairPolicy.Attempts WeaponAttempts = new EnemyRestorationWeaponAudioRepairPolicy.Attempts();
        private static readonly HashSet<string> LoggedProfiles = new HashSet<string>(StringComparer.Ordinal);
        private static int _reportedError;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void TryRepair(HumanoidEnemyView owner, GameObject clone,
            EnemyItemDataBaseAsset item, bool mainHand, EnemyRestorationCatalog catalog)
        {
            if (!mainHand || !EnemyRestorationRuntime.CurrentViewsReady ||
                ReferenceEquals(owner, null) || ReferenceEquals(clone, null) ||
                ReferenceEquals(item, null) || ReferenceEquals(catalog, null) ||
                owner.Pointer == IntPtr.Zero || clone.Pointer == IntPtr.Zero || item.Pointer == IntPtr.Zero)
                return;

            if (!EnemyRestorationOwnerScope.TryGetProfile(owner, catalog, out var profile) ||
                profile == null || !EnemyRestorationWeaponAudioRepairPolicy.NeedsSoundHostRepair(profile.Key))
                return;

            long itemGuid = item.AssetGuid.Value;
            if (itemGuid != profile.EffectiveMainWeaponGuid && itemGuid != profile.WeaponGuid) return;

            var cloneWeapon = clone.GetComponent(Il2CppType.Of<EnemyWeaponView>())?.TryCast<EnemyWeaponView>();
            var mainWeapon = owner.MainWeaponView;
            if (ReferenceEquals(cloneWeapon, null) || ReferenceEquals(mainWeapon, null) ||
                cloneWeapon.Pointer == IntPtr.Zero || mainWeapon.Pointer != cloneWeapon.Pointer ||
                cloneWeapon.WeaponData.Id.Value != profile.WeaponGuid)
                return;

            WeaponAttempts.Run(cloneWeapon.Pointer, () => RepairSoundHosts(clone, cloneWeapon, profile.Key));
        }

        private static bool RepairSoundHosts(GameObject clone, EnemyWeaponView cloneWeapon, string profileKey)
        {
            var soundHost = cloneWeapon.AudioCompanion?.WeaponSoundHost;
            if (ReferenceEquals(soundHost, null) || soundHost.Pointer == IntPtr.Zero) return false;

            var animators = CollectSoundAnimators(clone);
            if (animators.Count == 0) return false;

            MoonReference<SoundHost> templateRef = null;
            var missing = new List<WwiseSoundAnimator>();
            for (int i = 0; i < animators.Count; ++i)
            {
                var anim = animators[i];
                var existing = anim.MoonSoundHost;
                var resolved = existing?.SafeResolve(null);
                if (resolved != null && resolved.Pointer != IntPtr.Zero)
                {
                    if (templateRef == null && existing != null) templateRef = existing;
                    continue;
                }
                missing.Add(anim);
            }

            int repaired = 0;
            for (int i = 0; i < missing.Count; ++i)
            {
                var anim = missing[i];
                var sourceRef = anim.MoonSoundHost ?? templateRef;
                if (sourceRef == null) continue;
                var copy = sourceRef.Copy();
                if (copy == null || copy.Pointer == sourceRef.Pointer) continue;
                copy.SetStaticValue(soundHost);
                if (copy.SafeResolve(null)?.Pointer != soundHost.Pointer) continue;
                anim.MoonSoundHost = copy;
                ++repaired;
            }

            if (repaired > 0 && LoggedProfiles.Add(profileKey))
                TrialRepairLog.Write("[enemy-audio] repaired null MoonSoundHost count=" + repaired +
                    "/" + missing.Count + "; profile=" + profileKey + "; host=" +
                    "0x" + soundHost.Pointer.ToInt64().ToString("X"));
            return repaired == missing.Count;
        }

        private static List<WwiseSoundAnimator> CollectSoundAnimators(GameObject root)
        {
            var result = new List<WwiseSoundAnimator>();
            var wwiseType = Il2CppType.Of<WwiseSoundAnimator>();
            var stack = new Stack<Transform>();
            stack.Push(root.transform);
            int visited = 0;
            while (stack.Count > 0 && ++visited <= MaxNodesPerWeapon)
            {
                var current = stack.Pop();
                if (ReferenceEquals(current, null)) continue;
                var comps = current.gameObject.GetComponents(wwiseType);
                if (comps != null)
                {
                    for (int i = 0; i < comps.Length; ++i)
                    {
                        var anim = comps[i]?.TryCast<WwiseSoundAnimator>();
                        if (anim != null) result.Add(anim);
                    }
                }
                int childCount = current.childCount;
                for (int i = 0; i < childCount; ++i)
                {
                    var child = current.GetChild(i);
                    if (!ReferenceEquals(child, null)) stack.Push(child);
                }
            }
            return result;
        }

        internal static void StopWithoutUnityReads()
        {
            WeaponAttempts.Clear();
            LoggedProfiles.Clear();
            Interlocked.Exchange(ref _reportedError, 0);
        }

        internal static void ReportError(Exception error)
        {
            if (Interlocked.Exchange(ref _reportedError, 1) == 0)
                TrialRepairLog.Write("[enemy-audio] MoonSoundHost repair failed: " + error);
        }
    }
}
