using System;
using System.Collections.Generic;
using System.Linq;
using CrucibleUnlock;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Forsaken.Effects;
using Il2CppMoon.Pooling;
using Il2CppQuantum;
using UnityEngine;
using EntityView = Il2CppMoon.Forsaken.EntityView;

internal static class Program
{
    private static int _checks;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        ++_checks;
    }

    private static int Main()
    {
        var catalog = EnemyRestorationCatalog.Load();
        RunPolicyTests();
        RunRuntimeTests(catalog);
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a =>
            a.GetName().Name.StartsWith("Il2Cpp", StringComparison.OrdinalIgnoreCase) ||
            a.GetName().Name.StartsWith("Unity", StringComparison.OrdinalIgnoreCase)),
            "No game/Unity/IL2CPP assemblies loaded");
        Console.WriteLine("PASS: " + _checks + " enemy restoration dead tide bruiser checks; no game assemblies loaded.");
        return 0;
    }

    private static void RunPolicyTests()
    {
        Check(EnemyRestorationDeadTideBruiserPolicy.IsTargetProfile("dead_tide_bruiser", new DeadTideBruiserBodyConfig(), out string skip) &&
              skip == null, "dead_tide_bruiser enabled by default");
        Check(EnemyRestorationDeadTideBruiserPolicy.IsTargetProfile("dead_tide_bruiser", new DeadTideBruiserBodyConfig { RestoreDeadTideBruiserBody = false }, out skip) &&
              skip == "disabled_by_config", "dead_tide_bruiser disabled by config");
        Check(!EnemyRestorationDeadTideBruiserPolicy.IsTargetProfile("inquisitor_bruiser", new DeadTideBruiserBodyConfig(), out _),
            "unrelated profile rejected");

        Check(EnemyRestorationDeadTideBruiserPolicy.StripMaterialInstanceSuffix("fishermanBruiser_Material (Instance)") == "fishermanBruiser_Material",
            "strip (Instance) suffix");
        Check(EnemyRestorationDeadTideBruiserPolicy.ValidateExtractedRigMetadata(
            "bruiserDeadTideVariantBase", true, 1186962478952322393L, "fishermanBruiserAvatar",
            new[] { "fishermanBruiser_Material (Instance)" }, 1, out _), "valid extracted rig metadata accepted");
        Check(EnemyRestorationDeadTideBruiserPolicy.ValidateExtractedRigMetadata(
            "bruiserDeadTideVariantBase", true, 0L, "fishermanBruiserAvatar",
            new[] { "fishermanBruiser_Material" }, 1, out _), "stripped zero QuantumAsset GUID allowed");
        Check(!EnemyRestorationDeadTideBruiserPolicy.ValidateExtractedRigMetadata(
            "risenBruiserVariantBase", true, 0L, "fishermanBruiserAvatar",
            new[] { "fishermanBruiser_Material" }, 1, out string r1) && r1.StartsWith("unexpected_rig_root:", StringComparison.Ordinal),
            "wrong rig root rejected");
        Check(!EnemyRestorationDeadTideBruiserPolicy.ValidateExtractedRigMetadata(
            "bruiserDeadTideVariantBase", true, 999L, "fishermanBruiserAvatar",
            new[] { "fishermanBruiser_Material" }, 1, out string r2) && r2.StartsWith("wrong_quantum_asset_guid:", StringComparison.Ordinal),
            "wrong nonzero QuantumAsset GUID rejected");
        Check(!EnemyRestorationDeadTideBruiserPolicy.ValidateExtractedRigMetadata(
            "bruiserDeadTideVariantBase", true, 0L, "heavyBruiserBanditAvatar",
            new[] { "fishermanBruiser_Material" }, 1, out string r3) && r3.StartsWith("unexpected_avatar:", StringComparison.Ordinal),
            "wrong avatar rejected");
        Check(!EnemyRestorationDeadTideBruiserPolicy.ValidateExtractedRigMetadata(
            "bruiserDeadTideVariantBase", true, 0L, "fishermanBruiserAvatar",
            new[] { "heavyBruiserBanditMaterial" }, 1, out string r4) && r4.StartsWith("missing_expected_material:", StringComparison.Ordinal),
            "wrong material rejected");
        Check(!EnemyRestorationDeadTideBruiserPolicy.ValidateExtractedRigMetadata(
            "bruiserDeadTideVariantBase", true, 0L, "fishermanBruiserAvatar",
            new[] { "fishermanBruiser_Material" }, 0, out string r5) && r5 == "no_enabled_skinned_meshes",
            "zero enabled skinned meshes rejected");

        var hostMap = new Dictionary<string, int>(StringComparer.Ordinal) { ["Pelvis"] = 0, ["Spine1"] = 1 };
        Check(EnemyRestorationDeadTideBruiserPolicy.TryMapSkeletonBones(hostMap, "Pelvis", new[] { "Pelvis", "Spine1" },
            out int rootIdx, out int[] mapped, out _) && rootIdx == 0 && mapped.SequenceEqual(new[] { 0, 1 }),
            "100% bone mapping succeeds");
        Check(!EnemyRestorationDeadTideBruiserPolicy.TryMapSkeletonBones(hostMap, "MissingRoot", new[] { "Pelvis" },
            out _, out _, out string missingRoot) && missingRoot == "rootBone:MissingRoot",
            "missing rootBone rejected");
        Check(!EnemyRestorationDeadTideBruiserPolicy.TryMapSkeletonBones(hostMap, "Pelvis", new[] { "Pelvis", "MissingArm" },
            out _, out _, out string missingBone) && missingBone == "MissingArm",
            "missing child bone rejected");

        // Multi-level bag and hat prop bone chains under matched host ancestors succeed
        var propHostMap = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Pelvis"] = 0, ["Spine1"] = 1, ["spineC1_mainJoint4_JNT"] = 2, ["headC1_base1_JNT"] = 3
        };
        var propParents = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["backBag_part1_SKN"] = "spineC1_mainJoint4_JNT",
            ["backBag_part2_SKN"] = "backBag_part1_SKN",
            ["hat_part1_SKN"] = "headC1_base1_JNT",
            ["hat_part2_SKN"] = "hat_part1_SKN",
        };
        Check(EnemyRestorationDeadTideBruiserPolicy.TryPlanSkeletonMapping(
            propHostMap, "Pelvis",
            new[] { "Pelvis", "Spine1", "spineC1_mainJoint4_JNT", "headC1_base1_JNT", "backBag_part1_SKN", "backBag_part2_SKN", "hat_part1_SKN", "hat_part2_SKN" },
            propParents, out var propPlan, out _) &&
            propPlan.RootBoneHostIndex == 0 &&
            propPlan.DirectMatchCount == 4 &&
            propPlan.ProxyBoneCount == 4 &&
            propPlan.ProxyBones[0].Name == "backBag_part1_SKN" && propPlan.ProxyBones[0].IsParentHostBone &&
            propPlan.ProxyBones[1].Name == "backBag_part2_SKN" && !propPlan.ProxyBones[1].IsParentHostBone &&
            propPlan.ProxyBones[2].Name == "hat_part1_SKN" && propPlan.ProxyBones[2].IsParentHostBone &&
            propPlan.ProxyBones[3].Name == "hat_part2_SKN" && !propPlan.ProxyBones[3].IsParentHostBone,
            "multi-level bag/hat prop bone chains plan top-down proxy bones");

        Check(!EnemyRestorationDeadTideBruiserPolicy.TryPlanSkeletonMapping(
            propHostMap, "Pelvis",
            new[] { "Pelvis", "spineC1_mainJoint4_JNT", "unanchoredProp_SKN" },
            propParents, out _, out string orphanProp) && orphanProp == "unanchoredProp_SKN",
            "unanchored prop bone rejected");

        var cycleParents = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["loopA"] = "loopB",
            ["loopB"] = "loopA",
        };
        Check(!EnemyRestorationDeadTideBruiserPolicy.TryPlanSkeletonMapping(
            propHostMap, "Pelvis",
            new[] { "Pelvis", "spineC1_mainJoint4_JNT", "loopA" },
            cycleParents, out _, out string loopReason) && loopReason == "loopA",
            "cycle in dead-tide parent map rejected");

        var lowMatchParents = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["p1"] = "headC1_base1_JNT",
            ["p2"] = "p1",
            ["p3"] = "p2",
        };
        Check(!EnemyRestorationDeadTideBruiserPolicy.TryPlanSkeletonMapping(
            propHostMap, "Pelvis",
            new[] { "Pelvis", "headC1_base1_JNT", "p1", "p2", "p3" },
            lowMatchParents, out _, out string lowReason) && lowReason == "skeleton_direct_match_too_low:2/5",
            "low direct-match ratio rejected");

        var manyHost = new Dictionary<string, int>(StringComparer.Ordinal) { ["Pelvis"] = 0 };
        var manyBones = new List<string> { "Pelvis" };
        var manyParents = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < 66; ++i)
        {
            string hName = "Host_" + i;
            manyHost[hName] = i + 1;
            manyBones.Add(hName);
        }
        for (int i = 0; i < EnemyRestorationDeadTideBruiserPolicy.MaxProxyBones + 1; ++i)
        {
            string pName = "Prop_" + i;
            manyBones.Add(pName);
            manyParents[pName] = "Pelvis";
        }
        Check(!EnemyRestorationDeadTideBruiserPolicy.TryPlanSkeletonMapping(
            manyHost, "Pelvis", manyBones, manyParents, out _, out string capReason) &&
            capReason == $"proxy_bone_limit_exceeded:{EnemyRestorationDeadTideBruiserPolicy.MaxProxyBones + 1}",
            "dead-tide proxy count above MaxProxyBones rejected");

        // Death/corpse lifecycle policy: unbound while active in hierarchy must NOT revert prematurely
        Check(!EnemyRestorationDeadTideBruiserPolicy.ShouldRevertInstance(true, true, false, true, new IntPtr(1), new IntPtr(1)),
            "dying/dead corpse (unbound but activeInHierarchy) stays restored until pool return");
        Check(EnemyRestorationDeadTideBruiserPolicy.ShouldRevertInstance(true, true, false, false, new IntPtr(1), new IntPtr(1)),
            "unbound and inactive view reverts safely");
        Check(EnemyRestorationDeadTideBruiserPolicy.ShouldRevertInstance(true, false, false, true, new IntPtr(1), new IntPtr(1)),
            "disabling config reverts even active corpse");
        Check(EnemyRestorationDeadTideBruiserPolicy.ShouldRevertInstance(true, true, true, true, new IntPtr(1), new IntPtr(2)),
            "manager switch reverts active actor");
    }

    private static void RunRuntimeTests(EnemyRestorationCatalog catalog)
    {
        var profile = catalog.Profiles.Single(p => p.Key == "dead_tide_bruiser");
        Check(profile.HasPrivateWeapon && profile.BlockedActions.Contains(3305329071095191471L),
            "dead_tide_bruiser retains private weapon with crab spawn blocked");

        // 1. Positive end-to-end extraction, in-place swap, animator un-culling, great axe preservation, death/GibSystem survival, release restore
        ResetEnvironment();
        var ctx = new RuntimeAssetResolutionContext();
        var pool = new PoolingSystem();
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();

        var rig = BuildOriginalRig(includeSpine: true);
        var originalRigMesh = (rig.AvatarComp.ModelGroup.GetComponent(typeof(SkinnedMeshRenderer)) as SkinnedMeshRenderer).sharedMesh;
        var weaponRoot = BuildWeaponRoot(rig);
        SetupWeaponPool(ctx, pool, EnemyRestorationDeadTideBruiserPolicy.WeaponGuid, weaponRoot);

        EnemyRestorationDeadTideBruiserRepair.Configure(new DeadTideBruiserBodyConfig { RestoreDeadTideBruiserBody = true });
        EnemyRestorationDeadTideBruiserRepair.Ensure(ctx, catalog);
        Check(pool.LoadOpResultCalls == 0, "Never uses LoadOpResult");

        var host = BuildHostBruiser(includeSpine: true, out var hostBodySmr, out var weaponSmr);
        var originalHostMesh = hostBodySmr.sharedMesh;
        var originalHostBones = hostBodySmr.bones;
        var hostMoonAnimator = host.AvatarView.Animator;
        var hostUnityAnimator = hostMoonAnimator.UnityAnimator;
        var hostGib = FindGibSystem(host.transform);
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        var weaponClone = new GameObject { name = "deadTideAxeClone" };
        // Private weapon wrapper GUID is passed at runtime on OnItemViewInstantiated
        var itemAsset = new EnemyItemDataBaseAsset { AssetGuid = new AssetGuid { Value = profile.EffectiveMainWeaponGuid } };

        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(host, weaponClone, itemAsset, true, catalog);
        Check(hostBodySmr.enabled, "In-place swap keeps host body SkinnedMeshRenderer enabled so Animator/FaderGroup/GibSystem stay bound");
        Check(hostBodySmr.sharedMesh == originalRigMesh, "Host SkinnedMeshRenderer swapped in-place to original fisherman mesh");
        Check(hostBodySmr.rootBone != null && hostBodySmr.rootBone.name == "Pelvis", "Swapped SkinnedMeshRenderer uses host Pelvis rootBone");
        Check(weaponSmr.enabled, "Great axe renderer remains visible");
        Check(hostUnityAnimator.cullingMode == AnimatorCullingMode.AlwaysAnimate,
            "Unity Animator cullingMode promoted from CullCompletely to AlwaysAnimate while swapped");
        Check(hostMoonAnimator.m_isVisibleCachedFrame == -1 && hostMoonAnimator.m_isVisibleCached,
            "MoonAnimator visibility cache invalidated after swap");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("key=dead_tide_bruiser;") && l.Contains("result=restored;") && l.Contains("reason=rig_remapped_ok")),
            "Structured restored log emitted");

        // 1b. If game resets cullingMode mid-fight, Pump keeps AlwaysAnimate active
        hostUnityAnimator.cullingMode = AnimatorCullingMode.CullCompletely;
        EnemyRestorationDeadTideBruiserRepair.Pump();
        Check(hostUnityAnimator.cullingMode == AnimatorCullingMode.AlwaysAnimate,
            "Pump preserves AlwaysAnimate while swapped");

        // 1c. Death / corpse phase: IsBoundToEntity becomes false while activeInHierarchy stays true and GibSystem ticks
        hostGib.m_Inited = true;
        hostGib.isGibbed = true;
        hostGib.m_meshes.Add(new GibSystemMesh { m_skin = hostBodySmr });
        host.IsBoundToEntity = false;
        EnemyRestorationDeadTideBruiserRepair.Pump();
        Check(hostBodySmr.sharedMesh == originalRigMesh && hostBodySmr.enabled && !hostBodySmr.NativeDestroyed,
            "Dying/dead corpse stays restored while active in scene so GibSystem never sees null SkinnedMeshRenderer");
        Check(hostGib.ResetAndClearCalls == 0, "GibSystem is not prematurely cleared while corpse is still active");

        // 2. Return to pool sanitizes GibSystem, restores original host SMR and Animator cullingMode
        EnemyRestorationDeadTideBruiserRepair.Release(host);
        Check(hostGib.ResetAndClearCalls == 1, "Release sanitizes child GibSystem via ResetAndClear before restoring/destroying");
        Check(hostBodySmr.enabled && hostBodySmr.sharedMesh == originalHostMesh && hostBodySmr.bones == originalHostBones,
            "Original host body mesh, bones, and enabled state restored on Release");
        Check(hostUnityAnimator.cullingMode == AnimatorCullingMode.CullCompletely,
            "Original Unity Animator cullingMode restored on Release");

        // 2b. Unbound + inactive view reverts via Pump and prunes null GibSystem m_skin before ResetAndClear
        var hostPooled = BuildHostBruiser(includeSpine: true, out var pooledBodySmr, out _);
        var pooledOrigMesh = pooledBodySmr.sharedMesh;
        var pooledGib = FindGibSystem(hostPooled.transform);
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(hostPooled, weaponClone, itemAsset, true, catalog);
        Check(pooledBodySmr.sharedMesh == originalRigMesh, "Pooled test host swapped");
        var deadSkin = new SkinnedMeshRenderer { NativeDestroyed = true };
        pooledGib.m_Inited = true;
        pooledGib.m_meshes.Add(new GibSystemMesh { m_skin = deadSkin });
        pooledGib.m_meshes.Add(new GibSystemMesh { m_skin = pooledBodySmr });
        hostPooled.IsBoundToEntity = false;
        hostPooled.gameObject.SetActive(false);
        EnemyRestorationDeadTideBruiserRepair.Pump();
        Check(pooledGib.ResetAndClearCalls == 1 && pooledGib.SawNullSkinDuringReset == 0,
            "SanitizeGibSystems prunes destroyed m_skin entries BEFORE calling ResetAndClear");
        Check(pooledBodySmr.sharedMesh == pooledOrigMesh, "Unbound inactive host reverted by Pump");

        // 3. Disabling config at runtime reverts active actor locally via Pump()
        var host2 = BuildHostBruiser(includeSpine: true, out var host2BodySmr, out _);
        var host2OrigMesh = host2BodySmr.sharedMesh;
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(host2, weaponClone, itemAsset, true, catalog);
        Check(host2BodySmr.sharedMesh == originalRigMesh, "Second actor swapped when enabled");
        EnemyRestorationDeadTideBruiserRepair.Configure(new DeadTideBruiserBodyConfig { RestoreDeadTideBruiserBody = false });
        EnemyRestorationDeadTideBruiserRepair.Pump();
        Check(host2BodySmr.enabled && host2BodySmr.sharedMesh == host2OrigMesh, "Disabling config reverts active actor via Pump()");

        // 4. World / ResourceManager switch reverts surviving actor on Pump()
        EnemyRestorationDeadTideBruiserRepair.Configure(new DeadTideBruiserBodyConfig { RestoreDeadTideBruiserBody = true });
        var host3 = BuildHostBruiser(includeSpine: true, out var host3BodySmr, out _);
        var host3OrigMesh = host3BodySmr.sharedMesh;
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(host3, weaponClone, itemAsset, true, catalog);
        Check(host3BodySmr.sharedMesh == originalRigMesh, "Third actor swapped before world switch");
        Core.ResourceManager = new FakeResourceManager();
        EnemyRestorationDeadTideBruiserRepair.Pump();
        Check(host3BodySmr.enabled && host3BodySmr.sharedMesh == host3OrigMesh, "ResourceManager switch reverts surviving actor");

        // 5. Missing bone in host skeleton falls back without modifying original body
        ResetEnvironment();
        ctx = new RuntimeAssetResolutionContext();
        pool = new PoolingSystem();
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();
        rig = BuildOriginalRig(includeSpine: true);
        weaponRoot = BuildWeaponRoot(rig);
        SetupWeaponPool(ctx, pool, EnemyRestorationDeadTideBruiserPolicy.WeaponGuid, weaponRoot);
        EnemyRestorationDeadTideBruiserRepair.Configure(new DeadTideBruiserBodyConfig { RestoreDeadTideBruiserBody = true });
        EnemyRestorationDeadTideBruiserRepair.Ensure(ctx, catalog);
        var hostBadBones = BuildHostBruiser(includeSpine: false, out var badHostBodySmr, out _);
        var badOrigMesh = badHostBodySmr.sharedMesh;
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(hostBadBones, weaponClone, itemAsset, true, catalog);
        Check(badHostBodySmr.enabled && badHostBodySmr.sharedMesh == badOrigMesh, "Missing bone keeps original body intact");
        Check(FindModContainer(hostBadBones.AvatarView.ModelGroup.transform) == null, "Missing bone creates no mod container");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("result=fallback;") && l.Contains("reason=missing_bone:Spine1")),
            "Missing bone emits structured fallback log");

        // 6. Multi-mesh fallback container path: wires MoonAnimator.RenderersForVisibility and rolls back on AddComponent failure
        ResetEnvironment();
        ctx = new RuntimeAssetResolutionContext();
        pool = new PoolingSystem();
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();
        rig = BuildOriginalRig(includeSpine: true, secondMesh: true);
        weaponRoot = BuildWeaponRoot(rig);
        SetupWeaponPool(ctx, pool, EnemyRestorationDeadTideBruiserPolicy.WeaponGuid, weaponRoot);
        EnemyRestorationDeadTideBruiserRepair.Configure(new DeadTideBruiserBodyConfig { RestoreDeadTideBruiserBody = true });
        EnemyRestorationDeadTideBruiserRepair.Ensure(ctx, catalog);
        var hostMulti = BuildHostBruiser(includeSpine: true, out var multiHostBodySmr, out _);
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(hostMulti, weaponClone, itemAsset, true, catalog);
        var multiContainer = FindModContainer(hostMulti.AvatarView.ModelGroup.transform);
        Check(multiContainer != null && multiContainer.gameObject.activeSelf && !multiHostBodySmr.enabled,
            "Multi-mesh source uses fallback ModContainer and hides original host body");
        Check(hostMulti.AvatarView.Animator.RenderersForVisibility.Length == 2,
            "Fallback ModContainer updates MoonAnimator.RenderersForVisibility to newly created SMRs");
        EnemyRestorationDeadTideBruiserRepair.Release(hostMulti);
        Check(multiHostBodySmr.enabled && hostMulti.AvatarView.Animator.RenderersForVisibility.Length == 1 &&
              hostMulti.AvatarView.Animator.RenderersForVisibility[0] == multiHostBodySmr,
            "Release restores MoonAnimator.RenderersForVisibility and host body after fallback container");

        var hostFailAdd = BuildHostBruiser(includeSpine: true, out var failAddBodySmr, out _);
        GameObject.ThrowOnAddComponent = true;
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(hostFailAdd, weaponClone, itemAsset, true, catalog);
        GameObject.ThrowOnAddComponent = false;
        Check(failAddBodySmr.enabled, "Creation failure keeps original body visible");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("result=fallback;") && l.Contains("reason=apply_exception:")),
            "Creation failure logs fallback locally");

        // 7. Missing PreviewRig falls back locally without calling EnemyRestorationRuntime.Fail()
        ResetEnvironment();
        ctx = new RuntimeAssetResolutionContext();
        pool = new PoolingSystem();
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();
        var noRigWeapon = new GameObject { name = "noRigWeapon" };
        noRigWeapon.ItemView = new EnemyItemView { PreviewRig = new CharacterPreviewRig { Rig = null } };
        SetupWeaponPool(ctx, pool, EnemyRestorationDeadTideBruiserPolicy.WeaponGuid, noRigWeapon);
        EnemyRestorationDeadTideBruiserRepair.Configure(new DeadTideBruiserBodyConfig { RestoreDeadTideBruiserBody = true });
        EnemyRestorationDeadTideBruiserRepair.Ensure(ctx, catalog);
        var hostNoRig = BuildHostBruiser(includeSpine: true, out var noRigBodySmr, out _);
        var noRigOrigMesh = noRigBodySmr.sharedMesh;
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(hostNoRig, noRigWeapon, itemAsset, true, catalog);
        Check(noRigBodySmr.enabled && noRigBodySmr.sharedMesh == noRigOrigMesh, "Null PreviewRig.Rig keeps original body intact");
        Check(EnemyRestorationRuntime.CurrentViewsReady, "Null PreviewRig.Rig never disables EnemyRestorationRuntime");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("result=fallback;") && l.Contains("reason=preview_rig_missing")),
            "Null PreviewRig.Rig logs preview_rig_missing fallback");

        // 8. Async load pending + weaponClone missing PreviewRig does not permanently fail, and Pump completes restoration once Ensure finishes
        ResetEnvironment();
        ctx = new RuntimeAssetResolutionContext();
        pool = new PoolingSystem { AllOpsDone = false };
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();
        rig = BuildOriginalRig(includeSpine: true);
        var asyncRigMesh = (rig.AvatarComp.ModelGroup.GetComponent(typeof(SkinnedMeshRenderer)) as SkinnedMeshRenderer).sharedMesh;
        weaponRoot = BuildWeaponRoot(rig);
        SetupWeaponPool(ctx, pool, EnemyRestorationDeadTideBruiserPolicy.WeaponGuid, weaponRoot);
        EnemyRestorationDeadTideBruiserRepair.Configure(new DeadTideBruiserBodyConfig { RestoreDeadTideBruiserBody = true });
        EnemyRestorationDeadTideBruiserRepair.Ensure(ctx, catalog);
        var hostAsync = BuildHostBruiser(includeSpine: true, out var asyncBodySmr, out _);
        var asyncOrigMesh = asyncBodySmr.sharedMesh;
        var cloneMissingRig = new GameObject { name = "weaponCloneCleared" };
        cloneMissingRig.ItemView = new EnemyItemView { PreviewRig = new CharacterPreviewRig { Rig = null } };
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(hostAsync, cloneMissingRig, itemAsset, true, catalog);
        Check(asyncBodySmr.enabled && asyncBodySmr.sharedMesh == asyncOrigMesh, "Pending async source keeps original body intact before preflight");
        Check(!TrialRepairLog.Logs.Any(l => l.Contains("reason=preview_rig_missing")),
            "Pending async source does not permanently mark preview_rig_missing");
        pool.AllOpsDone = true;
        EnemyRestorationDeadTideBruiserRepair.Ensure(ctx, catalog);
        EnemyRestorationDeadTideBruiserRepair.Pump();
        Check(asyncBodySmr.enabled && asyncBodySmr.sharedMesh == asyncRigMesh, "Once Ensure finishes async load, Pump completes in-place body replacement");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("result=restored;") && l.Contains("reason=rig_remapped_ok")),
            "Deferred restoration emits restored log");

        // 9. Pump safely removes natively destroyed UnityEngine.Object without throwing or touching destroyed host renderers, and isolates exceptions per actor
        ResetEnvironment();
        ctx = new RuntimeAssetResolutionContext();
        pool = new PoolingSystem();
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();
        rig = BuildOriginalRig(includeSpine: true);
        weaponRoot = BuildWeaponRoot(rig);
        SetupWeaponPool(ctx, pool, EnemyRestorationDeadTideBruiserPolicy.WeaponGuid, weaponRoot);
        EnemyRestorationDeadTideBruiserRepair.Configure(new DeadTideBruiserBodyConfig { RestoreDeadTideBruiserBody = true });
        EnemyRestorationDeadTideBruiserRepair.Ensure(ctx, catalog);

        var hostDestroyed = BuildHostBruiser(includeSpine: true, out var destroyedBodySmr, out _);
        var hostThrowing = BuildHostBruiser(includeSpine: true, out var throwingBodySmr, out _);
        var hostSurvivor = BuildHostBruiser(includeSpine: true, out var survivorBodySmr, out _);
        var survivorOrigMesh = survivorBodySmr.sharedMesh;
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(hostDestroyed, weaponClone, itemAsset, true, catalog);
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(hostThrowing, weaponClone, itemAsset, true, catalog);
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(hostSurvivor, weaponClone, itemAsset, true, catalog);

        hostDestroyed.NativeDestroyed = true;
        destroyedBodySmr.NativeDestroyed = true;
        hostThrowing.ThrowOnIsBoundToEntity = true;
        EnemyRestorationDeadTideBruiserRepair.Configure(new DeadTideBruiserBodyConfig { RestoreDeadTideBruiserBody = false });
        EnemyRestorationDeadTideBruiserRepair.Pump();
        Check(survivorBodySmr.enabled && survivorBodySmr.sharedMesh == survivorOrigMesh,
            "Surviving third actor still reverted by Pump despite earlier destroyed and throwing actors");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("reason=pump_actor_exception:")),
            "Per-actor exception isolated and logged without stopping Pump");

        // 10. Secondary bag and hat prop bones missing on host get local-transform proxies and clean up AFTER restoring host SMR bones
        ResetEnvironment();
        ctx = new RuntimeAssetResolutionContext();
        pool = new PoolingSystem();
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();
        var rigWithProps = BuildOriginalRigWithPropChains(out var expectedBagPos, out var expectedHatRot, out var expectedHatScale);
        var propRigMesh = (rigWithProps.AvatarComp.ModelGroup.GetComponent(typeof(SkinnedMeshRenderer)) as SkinnedMeshRenderer).sharedMesh;
        SetupWeaponPool(ctx, pool, EnemyRestorationDeadTideBruiserPolicy.WeaponGuid, BuildWeaponRoot(rigWithProps));
        EnemyRestorationDeadTideBruiserRepair.Configure(new DeadTideBruiserBodyConfig { RestoreDeadTideBruiserBody = true });
        EnemyRestorationDeadTideBruiserRepair.Ensure(ctx, catalog);

        var hostMissingProps = BuildHostBruiser(includeSpine: true, out var propHostBodySmr, out _, out var hostSpine4Bone, out var hostHeadBone);
        var propHostOrigMesh = propHostBodySmr.sharedMesh;
        var propHostOrigBones = propHostBodySmr.bones;
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(hostMissingProps, weaponClone, itemAsset, true, catalog);
        Check(propHostBodySmr.enabled && propHostBodySmr.sharedMesh == propRigMesh,
            "Secondary prop bones swap host SMR in-place via proxies");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("key=dead_tide_bruiser;") && l.Contains("result=restored;") && l.Contains("reason=rig_remapped_ok(proxy=4)")),
            "Dead-tide proxy swap emits proxy count in restored log");
        Check(hostSpine4Bone.childCount == 2 && hostSpine4Bone.GetChild(1).name == "NRFW_DeadTideBody_Bone_backBag_part1_SKN",
            "Bag proxy root attached under matched host spineC1_mainJoint4_JNT");
        Check(hostHeadBone.childCount == 1 && hostHeadBone.GetChild(0).name == "NRFW_DeadTideBody_Bone_hat_part1_SKN",
            "Hat proxy root attached under matched host headC1_base1_JNT");
        var bagProxy1 = hostSpine4Bone.GetChild(1);
        var bagProxy2 = bagProxy1.GetChild(0);
        var hatProxy1 = hostHeadBone.GetChild(0);
        var hatProxy2 = hatProxy1.GetChild(0);
        Check(Math.Abs(bagProxy1.localPosition.x - expectedBagPos.x) < 1e-4f && Math.Abs(bagProxy1.localPosition.z - expectedBagPos.z) < 1e-4f,
            "Bag proxy preserves source localPosition");
        Check(Math.Abs(hatProxy2.localRotation.w - expectedHatRot.w) < 1e-4f && Math.Abs(hatProxy2.localScale.x - expectedHatScale.x) < 1e-4f,
            "Nested hat proxy preserves localRotation and localScale");
        Check(propHostBodySmr.bones.Length == 8 && propHostBodySmr.bones[4] == bagProxy1 && propHostBodySmr.bones[5] == bagProxy2 &&
              propHostBodySmr.bones[6] == hatProxy1 && propHostBodySmr.bones[7] == hatProxy2,
            "Swapped host SkinnedMeshRenderer binds to created proxy Transforms");

        EnemyRestorationDeadTideBruiserRepair.Release(hostMissingProps);
        Check(propHostBodySmr.enabled && propHostBodySmr.sharedMesh == propHostOrigMesh && propHostBodySmr.bones == propHostOrigBones,
            "Release restores dead-tide host SMR mesh and original bones after proxy swap");
        Check(hostSpine4Bone.childCount == 1 && hostHeadBone.childCount == 0,
            "Release detaches and destroys bag and hat proxy roots while preserving host head child");

        var hostRollbackProps = BuildHostBruiser(includeSpine: true, out var rollbackPropSmr, out _, out var rbSpine4Bone, out var rbHeadBone);
        var rollbackOrigMesh = rollbackPropSmr.sharedMesh;
        rollbackPropSmr.ThrowOnSetBones = true;
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(hostRollbackProps, weaponClone, itemAsset, true, catalog);
        rollbackPropSmr.ThrowOnSetBones = false;
        Check(rollbackPropSmr.enabled && rollbackPropSmr.sharedMesh == rollbackOrigMesh,
            "In-place swap failure restores original host mesh and keeps host body visible");
        Check(rbSpine4Bone.childCount == 1 && rbHeadBone.childCount == 0,
            "In-place swap failure cleans up bag and hat proxy roots");

        // 11. Inactive DMS sibling under ModelGroup is never chosen as primary swap target
        var hostWithDms = BuildHostBruiser(includeSpine: true, out var realBodySmr, out _, out _, out _, includeInactiveDms: true);
        var dmsGo = hostWithDms.AvatarView.ModelGroup.transform.GetChild(0).gameObject;
        var dmsSmr = dmsGo.GetComponent(typeof(SkinnedMeshRenderer)) as SkinnedMeshRenderer;
        var dmsOrigMesh = dmsSmr.sharedMesh;
        EnemyRestorationDeadTideBruiserRepair.RegisterOwner(hostWithDms, weaponClone, itemAsset, true, catalog);
        Check(dmsSmr.sharedMesh == dmsOrigMesh, "Inactive heavyBruiserBandit_DMS sibling is ignored and never mutated");
        Check(realBodySmr.sharedMesh == propRigMesh && realBodySmr.enabled, "Active heavyBruiserBandit_MDL is selected as primary in-place target");

        // 12. StopWithoutUnityReads performs zero Unity reads
        int readsBeforeStop = FakeReads.Count;
        FakeReads.Forbidden = true;
        EnemyRestorationDeadTideBruiserRepair.StopWithoutUnityReads();
        Check(FakeReads.Count == readsBeforeStop, "StopWithoutUnityReads performs zero Unity reads");
        FakeReads.Forbidden = false;
    }

    private static void ResetEnvironment()
    {
        EnemyRestorationDeadTideBruiserRepair.StopWithoutUnityReads();
        TrialRepairLog.Logs.Clear();
        EnemyRestorationRuntime.CurrentViewsReady = true;
        UnityEngine.Object.Destroyed = 0;
        GameObject.ThrowOnAddComponent = false;
        FakeReads.Forbidden = false;
    }

    private static Transform FindModContainer(Transform parent)
    {
        for (int i = 0; i < parent.childCount; ++i)
        {
            var c = parent.GetChild(i);
            if (c.name.StartsWith("NRFW_DeadTideBody_", StringComparison.Ordinal)) return c;
        }
        return null;
    }

    private static GameObject BuildWeaponRoot(GameObject rig)
    {
        var weaponRoot = new GameObject { name = "deadTideBruiserGreatAxeAViewVariant" };
        weaponRoot.ItemView = new EnemyItemView { PreviewRig = new CharacterPreviewRig { Rig = rig } };
        return weaponRoot;
    }

    private static void SetupWeaponPool(RuntimeAssetResolutionContext ctx, PoolingSystem pool, long weaponGuid, GameObject weaponRoot)
    {
        var prefabRef = new PooledPrefabRef { Guid = new Il2CppMoon.SerializableGuid { m_data1 = 100, m_data2 = 200 } };
        ctx.Wrappers[weaponGuid] = new EnemyWeaponDataAsset { AssetGuid = new AssetGuid { Value = weaponGuid }, PrefabRef = prefabRef };
        pool.m_prefabs = new[] { new PoolingSystem.PrefabData { LoadKey = "weapon-key", RootInstance = weaponRoot } };
    }

    private static GibSystem FindGibSystem(Transform root)
    {
        var stack = new Stack<Transform>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            var gib = cur.gameObject.GetComponent(typeof(GibSystem)) as GibSystem;
            if (gib != null) return gib;
            for (int i = 0; i < cur.childCount; ++i) stack.Push(cur.GetChild(i));
        }
        return null;
    }

    private static GameObject BuildOriginalRig(bool includeSpine, bool secondMesh = false)
    {
        var rig = new GameObject { name = EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalRootName };
        var avatarGo = new GameObject { name = EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalAvatarName };
        var modelGroup = new GameObject { name = "ModelGroup" };
        modelGroup.transform.SetParent(avatarGo.transform);
        avatarGo.transform.SetParent(rig.transform);

        modelGroup.AddSkinnedMesh(new SkinnedMeshRenderer
        {
            enabled = true,
            sharedMesh = new Mesh { name = "fishermanBruiserMesh" },
            sharedMaterials = MakeMaterials(EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalMaterialName + " (Instance)"),
            rootBone = new GameObject { name = "Pelvis" }.transform,
            bones = MakeBoneArray(includeSpine ? new[] { "Pelvis", "Spine1" } : new[] { "Pelvis" }),
        });
        if (secondMesh)
        {
            modelGroup.AddSkinnedMesh(new SkinnedMeshRenderer
            {
                enabled = true,
                sharedMesh = new Mesh { name = "fishermanBruiserMeshExtra" },
                sharedMaterials = MakeMaterials(EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalMaterialName + " (Instance)"),
                rootBone = new GameObject { name = "Pelvis" }.transform,
                bones = MakeBoneArray(includeSpine ? new[] { "Pelvis", "Spine1" } : new[] { "Pelvis" }),
            });
        }

        var avatar = new HumanoidViewAvatar { name = EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalAvatarName, ModelGroup = modelGroup };
        avatarGo.AvatarComp = avatar;
        rig.Humanoid = new HumanoidEnemyView
        {
            AvatarView = avatar,
            QuantumAsset = new CharacterDataAsset { AssetGuid = new AssetGuid { Value = EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalDataGuid } }
        };
        rig.AvatarComp = avatar;
        return rig;
    }

    private static GameObject BuildOriginalRigWithPropChains(
        out Vector3 bag1Pos,
        out Quaternion hat2Rot,
        out Vector3 hat2Scale)
    {
        var rig = new GameObject { name = EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalRootName };
        var avatarGo = new GameObject { name = EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalAvatarName };
        var skeleton = new GameObject { name = "Skeleton" };
        skeleton.transform.SetParent(avatarGo.transform);
        var pelvis = new GameObject { name = "Pelvis" };
        pelvis.transform.SetParent(skeleton.transform);
        var spine = new GameObject { name = "Spine1" };
        spine.transform.SetParent(pelvis.transform);
        var spine4 = new GameObject { name = "spineC1_mainJoint4_JNT" };
        spine4.transform.SetParent(spine.transform);
        var head = new GameObject { name = "headC1_base1_JNT" };
        head.transform.SetParent(spine4.transform);

        bag1Pos = new Vector3 { x = -0.15f, y = 0.09f, z = -0.22f };
        var bag1 = new GameObject { name = "backBag_part1_SKN" };
        bag1.transform.SetParent(spine4.transform);
        bag1.transform.localPosition = bag1Pos;
        var bag2 = new GameObject { name = "backBag_part2_SKN" };
        bag2.transform.SetParent(bag1.transform);

        var hat1 = new GameObject { name = "hat_part1_SKN" };
        hat1.transform.SetParent(head.transform);
        hat2Rot = new Quaternion { x = 0.05f, y = 0.15f, z = 0.25f, w = 0.95f };
        hat2Scale = new Vector3 { x = 1.15f, y = 1.15f, z = 1.15f };
        var hat2 = new GameObject { name = "hat_part2_SKN" };
        hat2.transform.SetParent(hat1.transform);
        hat2.transform.localRotation = hat2Rot;
        hat2.transform.localScale = hat2Scale;

        var modelGroup = new GameObject { name = "ModelGroup" };
        modelGroup.transform.SetParent(avatarGo.transform);
        avatarGo.transform.SetParent(rig.transform);

        var bones = new Il2CppReferenceArray<Transform>(8);
        bones[0] = pelvis.transform;
        bones[1] = spine.transform;
        bones[2] = spine4.transform;
        bones[3] = head.transform;
        bones[4] = bag1.transform;
        bones[5] = bag2.transform;
        bones[6] = hat1.transform;
        bones[7] = hat2.transform;

        modelGroup.AddSkinnedMesh(new SkinnedMeshRenderer
        {
            enabled = true,
            sharedMesh = new Mesh { name = "fishermanBruiserMesh" },
            sharedMaterials = MakeMaterials(EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalMaterialName + " (Instance)"),
            rootBone = pelvis.transform,
            bones = bones,
        });

        var avatar = new HumanoidViewAvatar { name = EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalAvatarName, ModelGroup = modelGroup };
        avatarGo.AvatarComp = avatar;
        rig.Humanoid = new HumanoidEnemyView
        {
            AvatarView = avatar,
            QuantumAsset = new CharacterDataAsset { AssetGuid = new AssetGuid { Value = EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalDataGuid } }
        };
        rig.AvatarComp = avatar;
        return rig;
    }

    private static HumanoidEnemyView BuildHostBruiser(bool includeSpine, out SkinnedMeshRenderer bodySmr, out SkinnedMeshRenderer weaponSmr) =>
        BuildHostBruiser(includeSpine, out bodySmr, out weaponSmr, out _, out _, includeInactiveDms: false);

    private static HumanoidEnemyView BuildHostBruiser(bool includeSpine, out SkinnedMeshRenderer bodySmr, out SkinnedMeshRenderer weaponSmr, out Transform spine4Bone, out Transform headBone, bool includeInactiveDms = false)
    {
        var hostGo = new GameObject { name = "risenBruiserVariantBase(Clone)" };
        var avatarGo = new GameObject { name = "heavyBruiserBanditAvatar" };
        avatarGo.transform.SetParent(hostGo.transform);
        var skeleton = new GameObject { name = "Skeleton" };
        skeleton.transform.SetParent(avatarGo.transform);
        var pelvis = new GameObject { name = "Pelvis" };
        pelvis.transform.SetParent(skeleton.transform);
        spine4Bone = null;
        headBone = null;
        if (includeSpine)
        {
            var spine = new GameObject { name = "Spine1" };
            spine.transform.SetParent(pelvis.transform);
            var spine4 = new GameObject { name = "spineC1_mainJoint4_JNT" };
            spine4.transform.SetParent(spine.transform);
            var head = new GameObject { name = "headC1_base1_JNT" };
            head.transform.SetParent(spine4.transform);
            spine4Bone = spine4.transform;
            headBone = head.transform;
        }
        var modelGroup = new GameObject { name = "ModelGroup" };
        modelGroup.transform.SetParent(avatarGo.transform);
        if (includeInactiveDms)
        {
            var dmsGo = new GameObject { name = "heavyBruiserBandit_DMS", activeSelf = false };
            dmsGo.transform.SetParent(modelGroup.transform);
            dmsGo.AddSkinnedMesh(new SkinnedMeshRenderer { enabled = true, sharedMesh = new Mesh { name = "hostBodyDms" } });
        }
        var bodyGo = new GameObject { name = "heavyBruiserBandit_MDL" };
        bodyGo.transform.SetParent(modelGroup.transform);
        var origBones = new Il2CppReferenceArray<Transform>(1);
        origBones[0] = pelvis.transform;
        bodySmr = bodyGo.AddSkinnedMesh(new SkinnedMeshRenderer
        {
            enabled = true,
            sharedMesh = new Mesh { name = "hostBody" },
            sharedMaterials = MakeMaterials("heavyBruiserBanditMaterial"),
            rootBone = pelvis.transform,
            bones = origBones,
        });

        var rightSocket = new GameObject { name = "RightHandSocket" };
        rightSocket.transform.SetParent(modelGroup.transform);
        weaponSmr = rightSocket.AddSkinnedMesh(new SkinnedMeshRenderer { enabled = true, sharedMesh = new Mesh { name = "greatAxe" } });

        var unityAnimator = new Animator { cullingMode = AnimatorCullingMode.CullCompletely };
        var visRenderers = new Il2CppReferenceArray<Renderer>(1);
        visRenderers[0] = bodySmr;
        var moonAnimator = new MoonAnimator
        {
            UnityAnimator = unityAnimator,
            m_unityAnimator = unityAnimator,
            RenderersForVisibility = visRenderers,
            m_isVisibleCachedFrame = 123,
            m_isVisibleCached = false,
        };

        var deathViewsGo = new GameObject { name = "humanoidDeathViews" };
        deathViewsGo.transform.SetParent(hostGo.transform);
        var gibGo = new GameObject { name = "GibSystem" };
        gibGo.transform.SetParent(deathViewsGo.transform);
        gibGo.AddComponentInstance(new GibSystem());

        var avatar = new HumanoidViewAvatar
        {
            name = "heavyBruiserBanditAvatar",
            ModelGroup = modelGroup,
            SkeletonGroup = skeleton.transform,
            RightHandWeaponSocket = rightSocket.transform,
            Animator = moonAnimator,
            m_animator = moonAnimator,
        };
        avatar.gameObject = avatarGo;

        return new HumanoidEnemyView
        {
            gameObject = hostGo,
            IsBoundToEntity = true,
            AvatarView = avatar,
            CharacterAnimator = moonAnimator,
            RightHandSocket = rightSocket,
        };
    }

    private static Il2CppReferenceArray<Material> MakeMaterials(params string[] names)
    {
        var arr = new Il2CppReferenceArray<Material>(names.Length);
        for (int i = 0; i < names.Length; ++i) arr[i] = new Material { name = names[i] };
        return arr;
    }

    private static Il2CppReferenceArray<Transform> MakeBoneArray(params string[] names)
    {
        var arr = new Il2CppReferenceArray<Transform>(names.Length);
        for (int i = 0; i < names.Length; ++i) arr[i] = new GameObject { name = names[i] }.transform;
        return arr;
    }
}

internal static class FakeReads
{
    public static int Count;
    public static bool Forbidden;
    public static void Read()
    {
        ++Count;
        if (Forbidden) throw new InvalidOperationException("Forbidden Unity read after StopWithoutUnityReads");
    }
}

namespace CrucibleUnlock
{
    internal static class TrialRepairLog
    {
        public static readonly List<string> Logs = new List<string>();
        public static void Write(string msg) => Logs.Add(msg);
    }

    internal static class EnemyRestorationRuntime
    {
        public static bool CurrentViewsReady = true;
    }

    internal static class EnemyRestorationOwnerScope
    {
        public static EnemyRestorationProfile ActiveProfile;
        internal static bool TryGetProfile(EntityView view, EnemyRestorationCatalog catalog, out EnemyRestorationProfile profile)
        {
            profile = ActiveProfile;
            return profile != null && view != null && view.IsBoundToEntity;
        }
    }
}

namespace Il2CppInterop.Runtime
{
    public static class Il2CppType { public static Type Of<T>() => typeof(T); }
}

namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppReferenceArray<T>
    {
        private readonly T[] _items;
        public Il2CppReferenceArray(int len) => _items = new T[len];
        public int Length => _items.Length;
        public T this[int i] { get => _items[i]; set => _items[i] = value; }
    }
}

public class FakeNative
{
    private static long _next;
    public IntPtr Pointer { get { FakeReads.Read(); return _ptr; } }
    private readonly IntPtr _ptr = new IntPtr(System.Threading.Interlocked.Increment(ref _next));
    public T TryCast<T>() where T : class => this as T;
}

namespace UnityEngine.Rendering { public enum ShadowCastingMode { Off, On, TwoSided, ShadowsOnly } }

namespace UnityEngine
{
    public enum HideFlags { None, DontSave }
    public enum SkinQuality { Auto, Bone1, Bone2, Bone4 }
    public enum AnimatorCullingMode { AlwaysAnimate = 0, CullUpdateTransforms = 1, CullCompletely = 2 }
    public struct Vector3 { public static readonly Vector3 zero = default; public static readonly Vector3 one = new Vector3 { x = 1, y = 1, z = 1 }; public float x, y, z; }
    public struct Quaternion { public static readonly Quaternion identity = new Quaternion { w = 1 }; public float x, y, z, w; }
    public struct Bounds { }

    public class Object : FakeNative
    {
        public virtual string name { get; set; }
        public HideFlags hideFlags;
        public bool NativeDestroyed;
        public static int Destroyed;
        public static void Destroy(Object o) { ++Destroyed; }
        private static bool IsFakeNull(Object o) => ReferenceEquals(o, null) || o.NativeDestroyed;
        public static bool operator ==(Object a, Object b) => IsFakeNull(a) ? IsFakeNull(b) : (!IsFakeNull(b) && ReferenceEquals(a, b));
        public static bool operator !=(Object a, Object b) => !(a == b);
        public override bool Equals(object obj) => obj is Object other ? this == other : ReferenceEquals(this, obj);
        public override int GetHashCode() => base.GetHashCode();
    }

    public class Mesh : Object { }
    public class Material : Object { }

    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform => gameObject?.transform;
        public override string name { get => base.name ?? gameObject?.name; set => base.name = value; }
    }

    public class Transform : Component
    {
        public readonly List<Transform> Children = new List<Transform>();
        public Transform Parent { get; private set; }
        public Transform parent => Parent;
        public Vector3 localPosition;
        public Quaternion localRotation;
        public Vector3 localScale = Vector3.one;
        public int childCount => Children.Count;
        public Transform GetChild(int idx) => Children[idx];
        public void SetParent(Transform parent)
        {
            Parent?.Children.Remove(this);
            Parent = parent;
            if (parent != null && !parent.Children.Contains(this)) parent.Children.Add(this);
        }
    }

    public class Renderer : Component
    {
        private bool _enabled = true;
        public bool enabled
        {
            get => NativeDestroyed ? throw new NullReferenceException("Renderer destroyed") : _enabled;
            set { if (NativeDestroyed) throw new NullReferenceException("Renderer destroyed"); _enabled = value; }
        }
        public Il2CppReferenceArray<Material> sharedMaterials { get; set; }
        public Rendering.ShadowCastingMode shadowCastingMode { get; set; }
        public bool receiveShadows { get; set; }
        public uint renderingLayerMaskExt { get; set; }
        public Bounds localBounds { get; set; }
    }

    public class Animator : Component
    {
        public AnimatorCullingMode cullingMode { get; set; }
    }

    public class SkinnedMeshRenderer : Renderer
    {
        public bool ThrowOnSetBones;
        private Il2CppReferenceArray<Transform> _bones;
        public Mesh sharedMesh { get; set; }
        public Transform rootBone { get; set; }
        public Il2CppReferenceArray<Transform> bones
        {
            get => _bones;
            set
            {
                if (ThrowOnSetBones) throw new InvalidOperationException("Injected bones assignment failure");
                _bones = value;
            }
        }
        public SkinQuality quality { get; set; }
        public bool updateWhenOffscreen { get; set; }
    }

    public class GameObject : Object
    {
        public static bool ThrowOnAddComponent;
        public int layer;
        public bool activeSelf = true;
        public bool activeInHierarchy
        {
            get
            {
                if (!activeSelf) return false;
                var p = transform?.parent;
                while (p != null)
                {
                    if (p.gameObject != null && !p.gameObject.activeSelf) return false;
                    p = p.parent;
                }
                return true;
            }
        }
        public readonly Transform transform;
        public EnemyItemView ItemView;
        public HumanoidEnemyView Humanoid;
        public CharacterViewAvatar AvatarComp;
        private readonly List<Component> _components = new List<Component>();

        public GameObject() { transform = new Transform { gameObject = this }; }
        public GameObject(string objectName) : this() { name = objectName; }
        public void SetActive(bool active) => activeSelf = active;

        public void AddComponentInstance(Component comp)
        {
            comp.gameObject = this;
            _components.Add(comp);
        }

        public SkinnedMeshRenderer AddSkinnedMesh(SkinnedMeshRenderer smr)
        {
            smr.gameObject = this;
            _components.Add(smr);
            return smr;
        }

        public Component AddComponent(Type t)
        {
            if (ThrowOnAddComponent) throw new InvalidOperationException("Injected AddComponent failure");
            if (t == typeof(SkinnedMeshRenderer)) return AddSkinnedMesh(new SkinnedMeshRenderer());
            return null;
        }

        public Component GetComponent(Type t)
        {
            if (t == typeof(EnemyItemView)) return ItemView;
            if (t == typeof(HumanoidEnemyView)) return Humanoid;
            if (t == typeof(CharacterViewAvatar)) return AvatarComp;
            return _components.FirstOrDefault(t.IsInstanceOfType);
        }

        public Component[] GetComponents(Type t) => _components.Where(t.IsInstanceOfType).ToArray();
    }
}

namespace Il2CppMoon
{
    public struct SerializableGuid { public ulong m_data1, m_data2; }
    public class MoonAnimator : UnityEngine.Component
    {
        public UnityEngine.Animator UnityAnimator { get; set; }
        public UnityEngine.Animator m_unityAnimator { get; set; }
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.Renderer> RenderersForVisibility { get; set; }
        public bool m_isVisibleCached { get; set; }
        public int m_isVisibleCachedFrame { get; set; }
    }
}

namespace Il2CppMoon.Forsaken.Effects
{
    public class GibMeshList : FakeNative
    {
        private readonly List<GibSystemMesh> _items = new List<GibSystemMesh>();
        public int Count => _items.Count;
        public GibSystemMesh this[int idx] { get => _items[idx]; set => _items[idx] = value; }
        public void Add(GibSystemMesh item) => _items.Add(item);
        public void RemoveAt(int idx) => _items.RemoveAt(idx);
        public void Clear() => _items.Clear();
    }

    public class GibSystemMesh : FakeNative
    {
        public UnityEngine.SkinnedMeshRenderer m_skin { get; set; }
    }

    public class GibSystem : UnityEngine.Component
    {
        public GibMeshList m_meshes { get; set; } = new GibMeshList();
        public bool m_Inited { get; set; }
        public bool isGibbed { get; set; }
        public int ResetAndClearCalls;
        public int SawNullSkinDuringReset;

        public void ResetAndClear()
        {
            ++ResetAndClearCalls;
            if (m_meshes != null)
            {
                for (int i = 0; i < m_meshes.Count; ++i)
                {
                    if (m_meshes[i] == null || m_meshes[i].m_skin == null)
                        ++SawNullSkinDuringReset;
                }
                m_meshes.Clear();
            }
            m_Inited = false;
            isGibbed = false;
        }
    }
}

namespace Il2CppQuantum
{
    public struct AssetGuid { public long Value; }
}

namespace Il2Cpp
{
    public class AssetBase : FakeNative { public AssetGuid AssetGuid; }
    public class CharacterDataAsset : AssetBase { }
    public class EnemyItemDataBaseAsset : AssetBase { }
    public class EnemyWeaponDataAsset : EnemyItemDataBaseAsset { public PooledPrefabRef PrefabRef; }
    public class RuntimeAssetResolutionContext : FakeNative
    {
        public readonly Dictionary<long, AssetBase> Wrappers = new Dictionary<long, AssetBase>();
        public bool TryFindWrapperImpl(AssetGuid guid, out AssetBase wrapper, bool trigger)
            => Wrappers.TryGetValue(guid.Value, out wrapper);
    }
}

namespace Il2CppMoon.Pooling
{
    public struct PooledPrefabRef { public SerializableGuid Guid; }
    public class PoolingSystem : FakeNative
    {
        public static PoolingSystem Active;
        public class PrefabData { public string LoadKey; public GameObject RootInstance; }
        public class Op { public GameObject Result; }
        public PrefabData[] m_prefabs;
        public int LoadOpResultCalls;
        public bool AllOpsDone = true;
        public bool TryResolvePrefab(PooledPrefabRef r, out int index) { index = 0; return m_prefabs != null && m_prefabs.Length > 0; }
        public Op LoadOpCreate(string key) => new Op { Result = m_prefabs?.FirstOrDefault(x => x.LoadKey == key)?.RootInstance };
        public bool LoadOpDone(Op op) => AllOpsDone;
        public void LoadOpResult(Op op) { ++LoadOpResultCalls; }
    }
}

namespace Il2CppMoon.Forsaken
{
    public static class Core { public static FakeResourceManager ResourceManager; }
    public class FakeResourceManager : FakeNative { }
    public class CharacterViewAvatar : UnityEngine.Component
    {
        public UnityEngine.GameObject ModelGroup;
        public UnityEngine.Transform SkeletonGroup;
        public UnityEngine.GameObject RigGameObject;
        public Il2CppMoon.MoonAnimator Animator;
        public Il2CppMoon.MoonAnimator m_animator;
    }
    public class HumanoidViewAvatar : CharacterViewAvatar
    {
        public UnityEngine.Transform RightHandWeaponSocket;
    }
    public class EntityView : UnityEngine.Component
    {
        private bool _isBoundToEntity;
        public bool ThrowOnIsBoundToEntity;
        public bool IsBoundToEntity
        {
            get
            {
                if (ThrowOnIsBoundToEntity) throw new InvalidOperationException("Injected IsBoundToEntity failure");
                if (NativeDestroyed) throw new NullReferenceException("Native Object destroyed");
                return _isBoundToEntity;
            }
            set => _isBoundToEntity = value;
        }
    }
    public class CharacterView : EntityView
    {
        public CharacterViewAvatar CharacterAvatarView;
        public Il2Cpp.CharacterDataAsset QuantumAsset;
        public Il2CppMoon.MoonAnimator CharacterAnimator;
        public Il2CppMoon.Forsaken.Effects.GibSystem GibSystem;
    }
    public class HumanoidView : CharacterView { public HumanoidViewAvatar AvatarView; }
    public class HumanoidEnemyView : HumanoidView
    {
        public EnemyItemView MainWeaponView;
        public EnemyItemView OffHandItemView;
        public UnityEngine.GameObject RightHandSocket;
        public UnityEngine.GameObject LeftHandSocket;
        public UnityEngine.GameObject LeftShieldSocket;
    }
    public class CharacterPreviewRig : FakeNative { public UnityEngine.GameObject Rig; }
    public class EnemyItemView : UnityEngine.Component { public CharacterPreviewRig PreviewRig; }
}
