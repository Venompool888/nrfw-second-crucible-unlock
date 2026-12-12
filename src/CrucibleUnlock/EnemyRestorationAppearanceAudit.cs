using System;
using System.Collections.Generic;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppMoon.Forsaken;
using UnityEngine;

namespace CrucibleUnlock
{
    // Non-blocking, read-only per-profile appearance baseline audit and local
    // fallback isolation helper. Never modifies shared prefabs and never calls
    // EnemyRestorationRuntime.Fail().
    internal static class EnemyRestorationAppearanceAudit
    {
        private const int MaxTraversalNodes = 512;
        private static IntPtr _auditedContext;
        private static IntPtr _auditedManager;
        private static int _reportedError;

        internal static void EnsureAndAudit(RuntimeAssetResolutionContext ctx, EnemyRestorationCatalog catalog)
        {
            if (ctx == null || catalog?.Profiles == null) return;
            var ctxPtr = ctx.Pointer;
            var managerPtr = Core.ResourceManager?.Pointer ?? IntPtr.Zero;
            if (ctxPtr == IntPtr.Zero) return;
            if (_auditedContext == ctxPtr && _auditedManager == managerPtr) return;

            _auditedContext = ctxPtr;
            _auditedManager = managerPtr;

            if (!EnemyRestorationAppearancePolicy.ValidateCatalogCoverage(catalog, out string coverageError))
            {
                TrialRepairLog.Write(EnemyRestorationAppearancePolicy.FormatAuditLog(
                    "*", "*", "*", "unavailable", "unavailable", "fallback", "catalog_drift:" + coverageError));
            }

            for (int i = 0; i < catalog.Profiles.Length; ++i)
            {
                var profile = catalog.Profiles[i];
                if (profile == null) continue;
                try
                {
                    bool hasSnapshot = EnemyRestorationViews.TryGetAuditSnapshot(ctx, profile.Key, out var root, out var wrapper);
                    string avatarName = null;
                    int costumeCount = 0;
                    int nonCostumeCount = 0;

                    if (hasSnapshot)
                    {
                        avatarName = ReadAvatarName(root, profile.IsGeneric);
                        CountCostumeSettings(wrapper, out costumeCount, out nonCostumeCount);
                    }

                    var record = EnemyRestorationAppearancePolicy.EvaluateProfileAudit(
                        profile, hasSnapshot, avatarName, costumeCount, nonCostumeCount);
                    TrialRepairLog.Write(record.ToLogLine());
                }
                catch (Exception error)
                {
                    var fallback = EnemyRestorationAppearancePolicy.EvaluateProfileAudit(
                        profile, false, null, 0, 0,
                        "exception:" + error.GetType().Name + ":" + error.Message);
                    TrialRepairLog.Write(fallback.ToLogLine());
                }
            }
        }

        private static string ReadAvatarName(GameObject root, bool isGeneric)
        {
            if (root == null || root.Pointer == IntPtr.Zero) return null;
            if (isGeneric) return root.name;

            var humanoid = root.GetComponent(Il2CppType.Of<HumanoidView>())?.TryCast<HumanoidView>();
            if (humanoid != null && humanoid.AvatarView != null && humanoid.AvatarView.Pointer != IntPtr.Zero)
                return humanoid.AvatarView.name;

            var character = root.GetComponent(Il2CppType.Of<CharacterView>())?.TryCast<CharacterView>();
            if (character != null && character.CharacterAvatarView != null && character.CharacterAvatarView.Pointer != IntPtr.Zero)
                return character.CharacterAvatarView.name;

            return FindAvatarNameInChildren(root);
        }

        private static string FindAvatarNameInChildren(GameObject root)
        {
            var avatarType = Il2CppType.Of<CharacterViewAvatar>();
            var stack = new Stack<Transform>();
            stack.Push(root.transform);
            int visited = 0;
            while (stack.Count > 0 && ++visited <= MaxTraversalNodes)
            {
                var current = stack.Pop();
                if (current == null || current.Pointer == IntPtr.Zero) continue;
                var avatar = current.gameObject.GetComponent(avatarType)?.TryCast<CharacterViewAvatar>();
                if (avatar != null && avatar.Pointer != IntPtr.Zero)
                    return avatar.name;
                int childCount = current.childCount;
                for (int i = 0; i < childCount; ++i)
                {
                    var child = current.GetChild(i);
                    if (child != null && child.Pointer != IntPtr.Zero) stack.Push(child);
                }
            }
            return null;
        }

        private static void CountCostumeSettings(EntityViewDataAsset wrapper, out int costumeCount, out int nonCostumeCount)
        {
            costumeCount = 0;
            nonCostumeCount = 0;
            var configs = wrapper?.ViewConfigs;
            if (configs == null) return;
            for (int i = 0; i < configs.Length; ++i)
            {
                var item = configs[i];
                if (item == null) continue;
                if (item.TryCast<HumanoidCostumeSettings>() != null) ++costumeCount;
                else ++nonCostumeCount;
            }
        }

        internal static void ReportError(Exception error)
        {
            if (Interlocked.Exchange(ref _reportedError, 1) == 0)
            {
                string reason = error == null
                    ? "audit_exception:unknown"
                    : "audit_exception:" + error.GetType().Name + ":" + error.Message;
                TrialRepairLog.Write(EnemyRestorationAppearancePolicy.FormatAuditLog(
                    "*", "*", "*", "unavailable", "unavailable", "fallback", reason));
            }
        }

        internal static void StopWithoutUnityReads()
        {
            _auditedContext = IntPtr.Zero;
            _auditedManager = IntPtr.Zero;
            Interlocked.Exchange(ref _reportedError, 0);
        }
    }
}
