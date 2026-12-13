using System;
using System.Collections.Generic;
using System.Linq;
using CrucibleUnlock;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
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
        Console.WriteLine("PASS: " + _checks + " enemy restoration bruiser body checks; no game assemblies loaded.");
        return 0;
    }

    private static void RunPolicyTests()
    {
        Check(EnemyRestorationBruiserBodyPolicy.TryGetTargetSpec("inquisitor_bruiser", new BruiserBodyConfig(), out var spec, out string skip) &&
              spec != null && skip == null, "inquisitor_bruiser spec enabled by default");
        Check(EnemyRestorationBruiserBodyPolicy.TryGetTargetSpec("inquisitor_bruiser", new BruiserBodyConfig { RestoreInquisitorBruiserBody = false }, out _, out skip) &&
              skip == "disabled_by_config", "inquisitor_bruiser disabled by config");
        Check(!EnemyRestorationBruiserBodyPolicy.TryGetTargetSpec("inquisitor_halberd", new BruiserBodyConfig(), out _, out _),
            "unrelated profile rejected");

        Check(EnemyRestorationBruiserBodyPolicy.StripMaterialInstanceSuffix("inquisitorBruiser_Material (Instance)") == "inquisitorBruiser_Material",
            "strip (Instance) suffix");
        Check(EnemyRestorationBruiserBodyPolicy.ValidateExtractedRigMetadata(
            spec, "bruiserInquisitorVariantViewBase", true, 3061048807940046743L, "inquisitorBruiserAvatar",
            new[] { "inquisitorBruiser_Material (Instance)" }, 1, out _), "valid extracted rig metadata accepted");
        Check(EnemyRestorationBruiserBodyPolicy.ValidateExtractedRigMetadata(
            spec, "bruiserInquisitorVariantViewBase", true, 0L, "inquisitorBruiserAvatar",
            new[] { "inquisitorBruiser_Material" }, 1, out _), "stripped zero QuantumAsset GUID allowed when avatar/material match");
        Check(!EnemyRestorationBruiserBodyPolicy.ValidateExtractedRigMetadata(
            spec, "bruiserViewBase", true, 0L, "inquisitorBruiserAvatar",
            new[] { "inquisitorBruiser_Material" }, 1, out string r1) && r1.StartsWith("unexpected_rig_root:", StringComparison.Ordinal),
            "wrong rig root rejected");
        Check(!EnemyRestorationBruiserBodyPolicy.ValidateExtractedRigMetadata(
            spec, "bruiserInquisitorVariantViewBase", true, 999L, "inquisitorBruiserAvatar",
            new[] { "inquisitorBruiser_Material" }, 1, out string r2) && r2.StartsWith("wrong_quantum_asset_guid:", StringComparison.Ordinal),
            "wrong nonzero QuantumAsset GUID rejected");
        Check(!EnemyRestorationBruiserBodyPolicy.ValidateExtractedRigMetadata(
            spec, "bruiserInquisitorVariantViewBase", true, 0L, "bruiserAvatar",
            new[] { "inquisitorBruiser_Material" }, 1, out string r3) && r3.StartsWith("unexpected_avatar:", StringComparison.Ordinal),
            "wrong avatar rejected");
        Check(!EnemyRestorationBruiserBodyPolicy.ValidateExtractedRigMetadata(
            spec, "bruiserInquisitorVariantViewBase", true, 0L, "inquisitorBruiserAvatar",
            new[] { "bruiserBanditGirl_Material" }, 1, out string r4) && r4.StartsWith("missing_expected_material:", StringComparison.Ordinal),
            "wrong material rejected");
        Check(!EnemyRestorationBruiserBodyPolicy.ValidateExtractedRigMetadata(
            spec, "bruiserInquisitorVariantViewBase", true, 0L, "inquisitorBruiserAvatar",
            new[] { "inquisitorBruiser_Material" }, 0, out string r5) && r5 == "no_enabled_skinned_meshes",
            "zero enabled skinned meshes rejected");

        var hostMap = new Dictionary<string, int>(StringComparer.Ordinal) { ["Pelvis"] = 0, ["Spine1"] = 1, ["Head"] = 2 };
        Check(EnemyRestorationBruiserBodyPolicy.TryMapSkeletonBones(hostMap, "Pelvis", new[] { "Pelvis", "Spine1", "Head" },
            out int rootIdx, out int[] mapped, out _) && rootIdx == 0 && mapped.SequenceEqual(new[] { 0, 1, 2 }),
            "100% bone mapping succeeds");
        Check(!EnemyRestorationBruiserBodyPolicy.TryMapSkeletonBones(hostMap, "MissingRoot", new[] { "Pelvis" },
            out _, out _, out string missingRoot) && missingRoot == "rootBone:MissingRoot",
            "missing rootBone rejected");
        Check(!EnemyRestorationBruiserBodyPolicy.TryMapSkeletonBones(hostMap, "Pelvis", new[] { "Pelvis", "MissingSpine" },
            out _, out _, out string missingBone) && missingBone == "MissingSpine",
            "missing child bone rejected");

        Check(!EnemyRestorationBruiserBodyPolicy.CanHideOriginalBody(false, 1, 1), "cannot hide before creation");
        Check(!EnemyRestorationBruiserBodyPolicy.CanHideOriginalBody(true, 2, 1), "cannot hide on partial creation");
        Check(EnemyRestorationBruiserBodyPolicy.CanHideOriginalBody(true, 2, 2), "can hide only when all created");

        // Multi-level secondary cloth bone chain under matched host ancestor succeeds
        var clothHostMap = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Pelvis"] = 0, ["Spine1"] = 1, ["headC1_base1_JNT"] = 2
        };
        var clothParents = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["beardClothC1_base1_SKN"] = "headC1_base1_JNT",
            ["beardClothC1_base2_SKN"] = "beardClothC1_base1_SKN",
        };
        Check(EnemyRestorationBruiserBodyPolicy.TryPlanSkeletonMapping(
            clothHostMap, "Pelvis",
            new[] { "Pelvis", "Spine1", "headC1_base1_JNT", "beardClothC1_base1_SKN", "beardClothC1_base2_SKN" },
            clothParents, out var clothPlan, out _) &&
            clothPlan.RootBoneHostIndex == 0 &&
            clothPlan.DirectMatchCount == 3 &&
            clothPlan.ProxyBoneCount == 2 &&
            clothPlan.ProxyBones[0].Name == "beardClothC1_base1_SKN" &&
            clothPlan.ProxyBones[0].ParentName == "headC1_base1_JNT" &&
            clothPlan.ProxyBones[0].IsParentHostBone &&
            clothPlan.ProxyBones[1].Name == "beardClothC1_base2_SKN" &&
            clothPlan.ProxyBones[1].ParentName == "beardClothC1_base1_SKN" &&
            !clothPlan.ProxyBones[1].IsParentHostBone,
            "multi-level secondary cloth bone chain plans top-down proxy bones");

        // Unparented missing bone rejected
        Check(!EnemyRestorationBruiserBodyPolicy.TryPlanSkeletonMapping(
            clothHostMap, "Pelvis",
            new[] { "Pelvis", "Spine1", "orphanCloth_SKN" },
            clothParents, out _, out string orphanReason) && orphanReason == "orphanCloth_SKN",
            "unparented missing bone rejected");

        // Cycle in source bone parent map rejected
        var cycleParents = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["cycleA"] = "cycleB",
            ["cycleB"] = "cycleA",
        };
        Check(!EnemyRestorationBruiserBodyPolicy.TryPlanSkeletonMapping(
            clothHostMap, "Pelvis",
            new[] { "Pelvis", "Spine1", "cycleA" },
            cycleParents, out _, out string cycleReason) && cycleReason == "cycleA",
            "cycle in parent map rejected");

        // Low direct-match ratio (<50%) rejected even if all remaining bones have parents
        var mostlyProxyParents = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["p1"] = "headC1_base1_JNT",
            ["p2"] = "p1",
            ["p3"] = "p2",
        };
        Check(!EnemyRestorationBruiserBodyPolicy.TryPlanSkeletonMapping(
            clothHostMap, "Pelvis",
            new[] { "Pelvis", "headC1_base1_JNT", "p1", "p2", "p3" },
            mostlyProxyParents, out _, out string lowRatioReason) && lowRatioReason == "skeleton_direct_match_too_low:2/5",
            "low direct-match ratio rejected");

        // Proxy count above MaxProxyBones rejected
        var manyHost = new Dictionary<string, int>(StringComparer.Ordinal) { ["Pelvis"] = 0 };
        var manyBones = new List<string> { "Pelvis" };
        var manyParents = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < 66; ++i)
        {
            string hName = "Host_" + i;
            manyHost[hName] = i + 1;
            manyBones.Add(hName);
        }
        for (int i = 0; i < EnemyRestorationBruiserBodyPolicy.MaxProxyBones + 1; ++i)
        {
            string pName = "Proxy_" + i;
            manyBones.Add(pName);
            manyParents[pName] = "Pelvis";
        }
        Check(!EnemyRestorationBruiserBodyPolicy.TryPlanSkeletonMapping(
            manyHost, "Pelvis", manyBones, manyParents, out _, out string capReason) &&
            capReason == $"proxy_bone_limit_exceeded:{EnemyRestorationBruiserBodyPolicy.MaxProxyBones + 1}",
            "proxy count above MaxProxyBones rejected");
    }

    private static void RunRuntimeTests(EnemyRestorationCatalog catalog)
    {
        var spec = EnemyRestorationBruiserBodyPolicy.Targets[0];
        var profile = catalog.Profiles.Single(p => p.Key == "inquisitor_bruiser");

        // 1. Positive end-to-end extraction, bone remap, ready-before-hide, weapon preservation, release restore
        ResetEnvironment();
        var ctx = new RuntimeAssetResolutionContext();
        var pool = new PoolingSystem();
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();

        var rig = BuildOriginalRig(spec, includeSpine: true);
        var weaponRoot = BuildWeaponRoot(rig);
        SetupWeaponPool(ctx, pool, spec.WeaponGuid, weaponRoot);

        EnemyRestorationBruiserBodyRepair.Configure(new BruiserBodyConfig { RestoreInquisitorBruiserBody = true });
        EnemyRestorationBruiserBodyRepair.Ensure(ctx, catalog);
        Check(pool.LoadOpResultCalls == 0, "Never uses LoadOpResult");

        var host = BuildHostBruiser(includeSpine: true, out var hostBodySmr, out var weaponSmr);
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        var weaponClone = new GameObject { name = "weaponClone" };
        var itemAsset = new EnemyItemDataBaseAsset { AssetGuid = new AssetGuid { Value = spec.WeaponGuid } };

        EnemyRestorationBruiserBodyRepair.RegisterOwner(host, weaponClone, itemAsset, true, catalog);
        Check(!hostBodySmr.enabled, "Original host body hidden after new body verified ready");
        Check(weaponSmr.enabled, "Host weapon renderer remains visible");
        var modContainerTf = FindModContainer(host.AvatarView.ModelGroup.transform);
        Check(modContainerTf != null && modContainerTf.gameObject.activeSelf, "Mod container created and active");
        var modMesh = modContainerTf.GetChild(0).gameObject.GetComponent(typeof(SkinnedMeshRenderer)) as SkinnedMeshRenderer;
        Check(modMesh != null && modMesh.enabled && modMesh.sharedMesh == (rig.AvatarComp.ModelGroup.GetComponent(typeof(SkinnedMeshRenderer)) as SkinnedMeshRenderer).sharedMesh,
            "Mod SkinnedMeshRenderer uses original mesh");
        Check(modMesh.rootBone != null && modMesh.rootBone.name == "Pelvis", "Mod SkinnedMeshRenderer rootBone mapped to host skeleton");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("key=inquisitor_bruiser;") && l.Contains("result=restored;") && l.Contains("reason=rig_remapped_ok")),
            "Structured restored log emitted");

        // 2. Return to pool restores original renderer and destroys mod container
        EnemyRestorationBruiserBodyRepair.Release(host);
        Check(hostBodySmr.enabled, "Original host body restored on Release");
        Check(FindModContainer(host.AvatarView.ModelGroup.transform) == null || !modContainerTf.gameObject.activeSelf,
            "Mod container deactivated/destroyed on Release");
        Check(UnityEngine.Object.Destroyed >= 1, "Mod container destroyed");

        // 3. Disabling config at runtime reverts active actor locally via Pump()
        var host2 = BuildHostBruiser(includeSpine: true, out var host2BodySmr, out _);
        EnemyRestorationBruiserBodyRepair.RegisterOwner(host2, weaponClone, itemAsset, true, catalog);
        Check(!host2BodySmr.enabled, "Second actor swapped when enabled");
        EnemyRestorationBruiserBodyRepair.Configure(new BruiserBodyConfig { RestoreInquisitorBruiserBody = false });
        EnemyRestorationBruiserBodyRepair.Pump();
        Check(host2BodySmr.enabled, "Disabling config reverts active actor via Pump()");

        // 4. World / ResourceManager switch reverts surviving actor on Pump()
        EnemyRestorationBruiserBodyRepair.Configure(new BruiserBodyConfig { RestoreInquisitorBruiserBody = true });
        var host3 = BuildHostBruiser(includeSpine: true, out var host3BodySmr, out _);
        EnemyRestorationBruiserBodyRepair.RegisterOwner(host3, weaponClone, itemAsset, true, catalog);
        Check(!host3BodySmr.enabled, "Third actor swapped before world switch");
        Core.ResourceManager = new FakeResourceManager();
        EnemyRestorationBruiserBodyRepair.Pump();
        Check(host3BodySmr.enabled, "ResourceManager switch reverts surviving actor");

        // 5. Missing bone in host skeleton falls back without hiding original body
        ResetEnvironment();
        ctx = new RuntimeAssetResolutionContext();
        pool = new PoolingSystem();
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();
        rig = BuildOriginalRig(spec, includeSpine: true);
        weaponRoot = BuildWeaponRoot(rig);
        SetupWeaponPool(ctx, pool, spec.WeaponGuid, weaponRoot);
        EnemyRestorationBruiserBodyRepair.Configure(new BruiserBodyConfig { RestoreInquisitorBruiserBody = true });
        EnemyRestorationBruiserBodyRepair.Ensure(ctx, catalog);
        var hostBadBones = BuildHostBruiser(includeSpine: false, out var badHostBodySmr, out _);
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationBruiserBodyRepair.RegisterOwner(hostBadBones, weaponClone, itemAsset, true, catalog);
        Check(badHostBodySmr.enabled, "Missing bone must keep original body visible");
        Check(FindModContainer(hostBadBones.AvatarView.ModelGroup.transform) == null, "Missing bone must not create mod container");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("result=fallback;") && l.Contains("reason=missing_bone:Spine1")),
            "Missing bone emits structured fallback log");

        // 6. AddComponent failure never hides original body
        ResetEnvironment();
        ctx = new RuntimeAssetResolutionContext();
        pool = new PoolingSystem();
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();
        rig = BuildOriginalRig(spec, includeSpine: true);
        weaponRoot = BuildWeaponRoot(rig);
        SetupWeaponPool(ctx, pool, spec.WeaponGuid, weaponRoot);
        EnemyRestorationBruiserBodyRepair.Configure(new BruiserBodyConfig { RestoreInquisitorBruiserBody = true });
        EnemyRestorationBruiserBodyRepair.Ensure(ctx, catalog);
        var hostFailAdd = BuildHostBruiser(includeSpine: true, out var failAddBodySmr, out _);
        GameObject.ThrowOnAddComponent = true;
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationBruiserBodyRepair.RegisterOwner(hostFailAdd, weaponClone, itemAsset, true, catalog);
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
        SetupWeaponPool(ctx, pool, spec.WeaponGuid, noRigWeapon);
        EnemyRestorationBruiserBodyRepair.Configure(new BruiserBodyConfig { RestoreInquisitorBruiserBody = true });
        EnemyRestorationBruiserBodyRepair.Ensure(ctx, catalog);
        var hostNoRig = BuildHostBruiser(includeSpine: true, out var noRigBodySmr, out _);
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationBruiserBodyRepair.RegisterOwner(hostNoRig, noRigWeapon, itemAsset, true, catalog);
        Check(noRigBodySmr.enabled, "Null PreviewRig.Rig keeps original body visible");
        Check(EnemyRestorationRuntime.CurrentViewsReady, "Null PreviewRig.Rig never disables EnemyRestorationRuntime");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("result=fallback;") && l.Contains("reason=preview_rig_missing")),
            "Null PreviewRig.Rig logs preview_rig_missing fallback");

        // 8. Async load pending + weaponClone missing PreviewRig does not permanently fail, and Pump completes restoration once Ensure finishes
        ResetEnvironment();
        ctx = new RuntimeAssetResolutionContext();
        pool = new PoolingSystem { AllOpsDone = false };
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();
        rig = BuildOriginalRig(spec, includeSpine: true);
        weaponRoot = BuildWeaponRoot(rig);
        SetupWeaponPool(ctx, pool, spec.WeaponGuid, weaponRoot);
        EnemyRestorationBruiserBodyRepair.Configure(new BruiserBodyConfig { RestoreInquisitorBruiserBody = true });
        EnemyRestorationBruiserBodyRepair.Ensure(ctx, catalog);
        var hostAsync = BuildHostBruiser(includeSpine: true, out var asyncBodySmr, out _);
        var cloneMissingRig = new GameObject { name = "weaponCloneCleared" };
        cloneMissingRig.ItemView = new EnemyItemView { PreviewRig = new CharacterPreviewRig { Rig = null } };
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationBruiserBodyRepair.RegisterOwner(hostAsync, cloneMissingRig, itemAsset, true, catalog);
        Check(asyncBodySmr.enabled, "Pending async source keeps original body visible before preflight");
        Check(!TrialRepairLog.Logs.Any(l => l.Contains("reason=preview_rig_missing")),
            "Pending async source does not permanently mark preview_rig_missing");
        pool.AllOpsDone = true;
        EnemyRestorationBruiserBodyRepair.Ensure(ctx, catalog);
        EnemyRestorationBruiserBodyRepair.Pump();
        Check(!asyncBodySmr.enabled, "Once Ensure finishes async load, Pump completes body replacement");
        Check(FindModContainer(hostAsync.AvatarView.ModelGroup.transform) != null,
            "Deferred Pump attaches active original-body container");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("result=restored;") && l.Contains("reason=rig_remapped_ok")),
            "Deferred restoration emits restored log");

        // 9. Pump safely removes natively destroyed UnityEngine.Object without throwing or touching destroyed host renderers, and isolates exceptions per actor
        ResetEnvironment();
        ctx = new RuntimeAssetResolutionContext();
        pool = new PoolingSystem();
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();
        rig = BuildOriginalRig(spec, includeSpine: true);
        weaponRoot = BuildWeaponRoot(rig);
        SetupWeaponPool(ctx, pool, spec.WeaponGuid, weaponRoot);
        EnemyRestorationBruiserBodyRepair.Configure(new BruiserBodyConfig { RestoreInquisitorBruiserBody = true });
        EnemyRestorationBruiserBodyRepair.Ensure(ctx, catalog);

        var hostDestroyed = BuildHostBruiser(includeSpine: true, out var destroyedBodySmr, out _);
        var hostThrowing = BuildHostBruiser(includeSpine: true, out var throwingBodySmr, out _);
        var hostSurvivor = BuildHostBruiser(includeSpine: true, out var survivorBodySmr, out _);
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationBruiserBodyRepair.RegisterOwner(hostDestroyed, weaponClone, itemAsset, true, catalog);
        EnemyRestorationBruiserBodyRepair.RegisterOwner(hostThrowing, weaponClone, itemAsset, true, catalog);
        EnemyRestorationBruiserBodyRepair.RegisterOwner(hostSurvivor, weaponClone, itemAsset, true, catalog);

        var destroyedContainer = FindModContainer(hostDestroyed.AvatarView.ModelGroup.transform).gameObject;
        hostDestroyed.NativeDestroyed = true;
        destroyedBodySmr.NativeDestroyed = true;
        destroyedContainer.NativeDestroyed = true;
        hostThrowing.ThrowOnIsBoundToEntity = true;
        EnemyRestorationBruiserBodyRepair.Configure(new BruiserBodyConfig { RestoreInquisitorBruiserBody = false });
        EnemyRestorationBruiserBodyRepair.Pump();
        Check(survivorBodySmr.enabled, "Surviving third actor still reverted by Pump despite earlier destroyed and throwing actors");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("reason=pump_actor_exception:")),
            "Per-actor exception isolated and logged without stopping Pump");

        // 10. Secondary cloth/tentacle bones missing on host get local-transform proxies and are cleaned up on Release and rollback
        ResetEnvironment();
        ctx = new RuntimeAssetResolutionContext();
        pool = new PoolingSystem();
        PoolingSystem.Active = pool;
        Core.ResourceManager = new FakeResourceManager();
        var rigWithCloth = BuildOriginalRigWithClothChain(spec, out var expectedCloth1Pos, out var expectedCloth2Rot, out var expectedCloth2Scale);
        SetupWeaponPool(ctx, pool, spec.WeaponGuid, BuildWeaponRoot(rigWithCloth));
        EnemyRestorationBruiserBodyRepair.Configure(new BruiserBodyConfig { RestoreInquisitorBruiserBody = true });
        EnemyRestorationBruiserBodyRepair.Ensure(ctx, catalog);

        var hostMissingCloth = BuildHostBruiser(includeSpine: true, out var clothHostBodySmr, out _, out var hostHeadBone);
        EnemyRestorationOwnerScope.ActiveProfile = profile;
        EnemyRestorationBruiserBodyRepair.RegisterOwner(hostMissingCloth, weaponClone, itemAsset, true, catalog);
        Check(!clothHostBodySmr.enabled, "Secondary cloth bones swap original body via proxies");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("key=inquisitor_bruiser;") && l.Contains("result=restored;") && l.Contains("reason=rig_remapped_ok(proxy=2)")),
            "Proxy swap emits proxy count in restored log");
        Check(hostHeadBone.childCount == 1 && hostHeadBone.GetChild(0).name == "NRFW_OriginalBody_Bone_beardClothC1_base1_SKN",
            "Proxy root attached under matched host head bone");
        var proxy1 = hostHeadBone.GetChild(0);
        Check(Math.Abs(proxy1.localPosition.x - expectedCloth1Pos.x) < 1e-4f && Math.Abs(proxy1.localPosition.y - expectedCloth1Pos.y) < 1e-4f,
            "Proxy root preserves source localPosition");
        Check(proxy1.childCount == 1 && proxy1.GetChild(0).name == "NRFW_OriginalBody_Bone_beardClothC1_base2_SKN",
            "Second-level proxy bone attached under first proxy bone");
        var proxy2 = proxy1.GetChild(0);
        Check(Math.Abs(proxy2.localRotation.w - expectedCloth2Rot.w) < 1e-4f && Math.Abs(proxy2.localScale.x - expectedCloth2Scale.x) < 1e-4f,
            "Nested proxy bone preserves localRotation and localScale");
        var clothContainer = FindModContainer(hostMissingCloth.AvatarView.ModelGroup.transform);
        var clothModMesh = clothContainer.GetChild(0).gameObject.GetComponent(typeof(SkinnedMeshRenderer)) as SkinnedMeshRenderer;
        Check(clothModMesh.bones.Length == 5 && clothModMesh.bones[3] == proxy1 && clothModMesh.bones[4] == proxy2,
            "Mod SkinnedMeshRenderer binds to created proxy Transforms");

        EnemyRestorationBruiserBodyRepair.Release(hostMissingCloth);
        Check(clothHostBodySmr.enabled, "Release restores host body after proxy swap");
        Check(hostHeadBone.childCount == 0, "Release detaches and destroys proxy bone roots under host head bone");

        var hostRollbackCloth = BuildHostBruiser(includeSpine: true, out var rollbackClothSmr, out _, out var rollbackHeadBone);
        GameObject.ThrowOnAddComponent = true;
        EnemyRestorationBruiserBodyRepair.RegisterOwner(hostRollbackCloth, weaponClone, itemAsset, true, catalog);
        GameObject.ThrowOnAddComponent = false;
        Check(rollbackClothSmr.enabled, "AddComponent failure with proxy bones keeps host body visible");
        Check(rollbackHeadBone.childCount == 0, "AddComponent failure cleans up created proxy bone roots");

        // 11. StopWithoutUnityReads performs zero Unity reads
        int readsBeforeStop = FakeReads.Count;
        FakeReads.Forbidden = true;
        EnemyRestorationBruiserBodyRepair.StopWithoutUnityReads();
        Check(FakeReads.Count == readsBeforeStop, "StopWithoutUnityReads performs zero Unity reads");
        FakeReads.Forbidden = false;
    }

    private static void ResetEnvironment()
    {
        EnemyRestorationBruiserBodyRepair.StopWithoutUnityReads();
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
            if (c.name.StartsWith("NRFW_OriginalBody_", StringComparison.Ordinal)) return c;
        }
        return null;
    }

    private static GameObject BuildWeaponRoot(GameObject rig)
    {
        var weaponRoot = new GameObject { name = "inquisitorBruiserGreatHammerViewVariant" };
        weaponRoot.ItemView = new EnemyItemView { PreviewRig = new CharacterPreviewRig { Rig = rig } };
        return weaponRoot;
    }

    private static void SetupWeaponPool(RuntimeAssetResolutionContext ctx, PoolingSystem pool, long weaponGuid, GameObject weaponRoot)
    {
        var prefabRef = new PooledPrefabRef { Guid = new Il2CppMoon.SerializableGuid { m_data1 = 100, m_data2 = 200 } };
        ctx.Wrappers[weaponGuid] = new EnemyWeaponDataAsset { AssetGuid = new AssetGuid { Value = weaponGuid }, PrefabRef = prefabRef };
        pool.m_prefabs = new[] { new PoolingSystem.PrefabData { LoadKey = "weapon-key", RootInstance = weaponRoot } };
    }

    private static GameObject BuildOriginalRig(BruiserBodyTargetSpec spec, bool includeSpine)
    {
        var rig = new GameObject { name = spec.ExpectedOriginalRootName };
        var avatarGo = new GameObject { name = spec.ExpectedOriginalAvatarName };
        var modelGroup = new GameObject { name = "ModelGroup" };
        modelGroup.transform.SetParent(avatarGo.transform);
        avatarGo.transform.SetParent(rig.transform);

        var smr = modelGroup.AddSkinnedMesh(new SkinnedMeshRenderer
        {
            enabled = true,
            sharedMesh = new Mesh { name = "inquisitorBruiserMesh" },
            sharedMaterials = MakeMaterials(spec.ExpectedOriginalMaterialName + " (Instance)"),
            rootBone = new GameObject { name = "Pelvis" }.transform,
            bones = MakeBoneArray(includeSpine ? new[] { "Pelvis", "Spine1" } : new[] { "Pelvis" }),
        });

        var avatar = new HumanoidViewAvatar { name = spec.ExpectedOriginalAvatarName, ModelGroup = modelGroup };
        avatarGo.AvatarComp = avatar;
        rig.Humanoid = new HumanoidEnemyView
        {
            AvatarView = avatar,
            QuantumAsset = new CharacterDataAsset { AssetGuid = new AssetGuid { Value = spec.ExpectedOriginalDataGuid } }
        };
        rig.AvatarComp = avatar;
        return rig;
    }

    private static GameObject BuildOriginalRigWithClothChain(
        BruiserBodyTargetSpec spec,
        out Vector3 cloth1Pos,
        out Quaternion cloth2Rot,
        out Vector3 cloth2Scale)
    {
        var rig = new GameObject { name = spec.ExpectedOriginalRootName };
        var avatarGo = new GameObject { name = spec.ExpectedOriginalAvatarName };
        var skeleton = new GameObject { name = "Skeleton" };
        skeleton.transform.SetParent(avatarGo.transform);
        var pelvis = new GameObject { name = "Pelvis" };
        pelvis.transform.SetParent(skeleton.transform);
        var spine = new GameObject { name = "Spine1" };
        spine.transform.SetParent(pelvis.transform);
        var head = new GameObject { name = "headC1_base1_JNT" };
        head.transform.SetParent(spine.transform);

        cloth1Pos = new Vector3 { x = 0.12f, y = -0.05f, z = 0.08f };
        var cloth1 = new GameObject { name = "beardClothC1_base1_SKN" };
        cloth1.transform.SetParent(head.transform);
        cloth1.transform.localPosition = cloth1Pos;

        cloth2Rot = new Quaternion { x = 0.1f, y = 0.2f, z = 0.3f, w = 0.9f };
        cloth2Scale = new Vector3 { x = 1.25f, y = 1.25f, z = 1.25f };
        var cloth2 = new GameObject { name = "beardClothC1_base2_SKN" };
        cloth2.transform.SetParent(cloth1.transform);
        cloth2.transform.localRotation = cloth2Rot;
        cloth2.transform.localScale = cloth2Scale;

        var modelGroup = new GameObject { name = "ModelGroup" };
        modelGroup.transform.SetParent(avatarGo.transform);
        avatarGo.transform.SetParent(rig.transform);

        var bones = new Il2CppReferenceArray<Transform>(5);
        bones[0] = pelvis.transform;
        bones[1] = spine.transform;
        bones[2] = head.transform;
        bones[3] = cloth1.transform;
        bones[4] = cloth2.transform;

        modelGroup.AddSkinnedMesh(new SkinnedMeshRenderer
        {
            enabled = true,
            sharedMesh = new Mesh { name = "inquisitorBruiserMesh" },
            sharedMaterials = MakeMaterials(spec.ExpectedOriginalMaterialName + " (Instance)"),
            rootBone = pelvis.transform,
            bones = bones,
        });

        var avatar = new HumanoidViewAvatar { name = spec.ExpectedOriginalAvatarName, ModelGroup = modelGroup };
        avatarGo.AvatarComp = avatar;
        rig.Humanoid = new HumanoidEnemyView
        {
            AvatarView = avatar,
            QuantumAsset = new CharacterDataAsset { AssetGuid = new AssetGuid { Value = spec.ExpectedOriginalDataGuid } }
        };
        rig.AvatarComp = avatar;
        return rig;
    }

    private static HumanoidEnemyView BuildHostBruiser(bool includeSpine, out SkinnedMeshRenderer bodySmr, out SkinnedMeshRenderer weaponSmr) =>
        BuildHostBruiser(includeSpine, out bodySmr, out weaponSmr, out _);

    private static HumanoidEnemyView BuildHostBruiser(bool includeSpine, out SkinnedMeshRenderer bodySmr, out SkinnedMeshRenderer weaponSmr, out Transform headBone)
    {
        var hostGo = new GameObject { name = "bruiserViewBase(Clone)" };
        var avatarGo = new GameObject { name = "bruiserAvatar" };
        avatarGo.transform.SetParent(hostGo.transform);
        var skeleton = new GameObject { name = "Skeleton" };
        skeleton.transform.SetParent(avatarGo.transform);
        var pelvis = new GameObject { name = "Pelvis" };
        pelvis.transform.SetParent(skeleton.transform);
        headBone = null;
        if (includeSpine)
        {
            var spine = new GameObject { name = "Spine1" };
            spine.transform.SetParent(pelvis.transform);
            var head = new GameObject { name = "headC1_base1_JNT" };
            head.transform.SetParent(spine.transform);
            headBone = head.transform;
        }
        var modelGroup = new GameObject { name = "ModelGroup" };
        modelGroup.transform.SetParent(avatarGo.transform);
        bodySmr = modelGroup.AddSkinnedMesh(new SkinnedMeshRenderer { enabled = true, sharedMesh = new Mesh { name = "hostBody" } });

        var rightSocket = new GameObject { name = "RightHandSocket" };
        rightSocket.transform.SetParent(modelGroup.transform);
        weaponSmr = rightSocket.AddSkinnedMesh(new SkinnedMeshRenderer { enabled = true, sharedMesh = new Mesh { name = "greatHammer" } });

        var avatar = new HumanoidViewAvatar
        {
            name = "bruiserAvatar",
            ModelGroup = modelGroup,
            SkeletonGroup = skeleton.transform,
            RightHandWeaponSocket = rightSocket.transform,
        };
        avatar.gameObject = avatarGo;

        return new HumanoidEnemyView
        {
            gameObject = hostGo,
            IsBoundToEntity = true,
            AvatarView = avatar,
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

    public class SkinnedMeshRenderer : Renderer
    {
        public Mesh sharedMesh { get; set; }
        public Transform rootBone { get; set; }
        public Il2CppReferenceArray<Transform> bones { get; set; }
        public SkinQuality quality { get; set; }
        public bool updateWhenOffscreen { get; set; }
    }

    public class GameObject : Object
    {
        public static bool ThrowOnAddComponent;
        public int layer;
        public bool activeSelf = true;
        public readonly Transform transform;
        public EnemyItemView ItemView;
        public HumanoidEnemyView Humanoid;
        public CharacterViewAvatar AvatarComp;
        private readonly List<Component> _components = new List<Component>();

        public GameObject() { transform = new Transform { gameObject = this }; }
        public GameObject(string objectName) : this() { name = objectName; }
        public void SetActive(bool active) => activeSelf = active;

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

namespace Il2CppMoon { public struct SerializableGuid { public ulong m_data1, m_data2; } }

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
