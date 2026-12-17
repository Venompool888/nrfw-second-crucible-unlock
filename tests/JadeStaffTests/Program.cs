#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NRFWJadeStaff;

int passed = 0;
int failed = 0;

void Assert(bool condition, string message)
{
    if (condition)
    {
        ++passed;
    }
    else
    {
        ++failed;
        Console.Error.WriteLine("FAIL: " + message);
    }
}

void AssertThrows<TException>(Action action, string message) where TException : Exception
{
    try
    {
        action();
        ++failed;
        Console.Error.WriteLine("FAIL (expected " + typeof(TException).Name + "): " + message);
    }
    catch (TException)
    {
        ++passed;
    }
    catch (Exception ex)
    {
        ++failed;
        Console.Error.WriteLine("FAIL (wrong exception " + ex.GetType().Name + "): " + message);
    }
}

bool Near(float a, float b, float eps = 1e-4f) => MathF.Abs(a - b) <= eps;
bool NearD(double a, double b, double eps = 1e-4) => Math.Abs(a - b) <= eps;

// 1. .jmesh binary round-trip & validation
{
    var positions = new[]
    {
        new Vec3(-0.02f, 0f, -0.975f),
        new Vec3(0.02f, 0f, -0.975f),
        new Vec3(0f, 0.02f, 0.975f),
        new Vec3(0f, -0.02f, 0.975f),
    };
    var mesh = new JadeMeshData
    {
        Name = "jade_staff_classic",
        Bounds = Bounds3.FromPositions(positions),
        Positions = positions,
        Normals = new[] { new Vec3(0f, 1f, 0f), new Vec3(0f, 1f, 0f), new Vec3(0f, 0f, 1f), new Vec3(0f, 0f, -1f) },
        Tangents = new[] { new Vec4(1f, 0f, 0f, 1f), new Vec4(1f, 0f, 0f, 1f), new Vec4(1f, 0f, 0f, -1f), new Vec4(1f, 0f, 0f, -1f) },
        Uv0 = new[] { new Vec2(0f, 0f), new Vec2(1f, 0f), new Vec2(0.5f, 1f), new Vec2(0.5f, 0.5f) },
        ColorsRgba = new uint[] { 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFF7CEBB3u, 0xFF24EB77u },
        Submeshes = new[]
        {
            new JadeSubmeshData { MaterialSlot = "staff_body", Indices = new[] { 0, 1, 2 } },
            new JadeSubmeshData { MaterialSlot = "staff_emissive", Indices = new[] { 1, 3, 2 } },
        },
    };

    using var ms = new MemoryStream();
    JadeMeshFormat.Write(ms, mesh);
    ms.Position = 0;
    JadeMeshData roundTrip = JadeMeshFormat.Read(ms);

    Assert(roundTrip.Name == "jade_staff_classic", "jmesh name round-trip");
    Assert(roundTrip.Positions.Length == 4, "jmesh vertex count");
    Assert(roundTrip.Normals != null && roundTrip.Normals.Length == 4, "jmesh normals present");
    Assert(roundTrip.Tangents != null && roundTrip.Tangents.Length == 4, "jmesh tangents present");
    Assert(roundTrip.Uv0 != null && roundTrip.Uv0.Length == 4, "jmesh uv0 present");
    Assert(roundTrip.ColorsRgba != null && roundTrip.ColorsRgba[2] == 0xFF7CEBB3u, "jmesh color round-trip");
    Assert(roundTrip.Submeshes.Length == 2, "jmesh submesh count");
    Assert(roundTrip.Submeshes[1].MaterialSlot == "staff_emissive", "jmesh submesh slot");
    Assert(Near(roundTrip.Bounds.Size.Z, 1.95f), "jmesh bounds Z size");

    byte[] raw = ms.ToArray();
    raw[0] ^= 0xFF;
    AssertThrows<InvalidDataException>(() => JadeMeshFormat.Read(new MemoryStream(raw)), "jmesh rejects bad magic");

    byte[] withTrail = new byte[ms.Length + 1];
    Buffer.BlockCopy(ms.ToArray(), 0, withTrail, 0, (int)ms.Length);
    AssertThrows<InvalidDataException>(() => JadeMeshFormat.Read(new MemoryStream(withTrail)), "jmesh rejects trailing byte");

    var badIndexMesh = new JadeMeshData
    {
        Name = "bad",
        Bounds = mesh.Bounds,
        Positions = positions,
        Submeshes = new[] { new JadeSubmeshData { MaterialSlot = "s", Indices = new[] { 0, 1, 9 } } },
    };
    AssertThrows<InvalidDataException>(() => JadeMeshFormat.Write(new MemoryStream(), badIndexMesh), "jmesh rejects out-of-range index");
}

// 2. .jmotion binary round-trip, sampling & validation
{
    var clip = new JadeMotionClip
    {
        ClipId = "jade_b2",
        FrameRate = 60f,
        FrameCount = 3,
        BoneNames = new[] { "spineC1_mainJoint1_JNT", "armR1_mainJoint1_JNT" },
        HipsLocalPosition = new[] { new Vec3(0f, 0.95f, 0f), new Vec3(0f, 0.90f, 0.10f), new Vec3(0f, 0.92f, 0.20f) },
        BoneLocalRotations = new[]
        {
            Quat.Identity, Quat.Identity,
            new Quat(0f, MathF.Sin(0.25f), 0f, MathF.Cos(0.25f)), new Quat(MathF.Sin(0.5f), 0f, 0f, MathF.Cos(0.5f)),
            new Quat(0f, MathF.Sin(0.5f), 0f, MathF.Cos(0.5f)), new Quat(MathF.Sin(1.0f), 0f, 0f, MathF.Cos(1.0f)),
        },
        RootPosition = new[] { new Vec3(0f, 0f, 0f), new Vec3(0f, 0f, 0.2f), new Vec3(0f, 0f, 0.4f) },
        RootYawDeg = new[] { 0f, 10f, 20f },
        WeaponTrack = new[]
        {
            new WeaponPose6DoF(new Vec3(0.2f, 1.0f, 0.1f), Quat.Identity, Vec3.One, true),
            new WeaponPose6DoF(new Vec3(0.3f, 1.1f, 0.3f), new Quat(0f, 0f, MathF.Sin(0.4f), MathF.Cos(0.4f)), Vec3.One, true),
            new WeaponPose6DoF(new Vec3(0.4f, 1.2f, 0.5f), new Quat(0f, 0f, MathF.Sin(0.8f), MathF.Cos(0.8f)), Vec3.One, false),
        },
        Events = new[]
        {
            new JadeMotionEvent(0, JadeMotionEventKind.HitStart, 0, 1.0f, "b2_hit1"),
            new JadeMotionEvent(1, JadeMotionEventKind.ComboWindowStart, 0, 0f, "next_b2124"),
            new JadeMotionEvent(2, JadeMotionEventKind.HitEnd, 0, 0f, "b2_hit1_end"),
        },
    };

    using var ms = new MemoryStream();
    JadeMotionFormat.Write(ms, clip);
    ms.Position = 0;
    JadeMotionClip roundTrip = JadeMotionFormat.Read(ms);

    Assert(roundTrip.ClipId == "jade_b2", "jmotion clipId round-trip");
    Assert(roundTrip.FrameCount == 3 && Near(roundTrip.FrameRate, 60f), "jmotion frame metadata");
    Assert(roundTrip.HasRootMotion && roundTrip.HasWeaponTrack, "jmotion optional tracks present");
    Assert(roundTrip.Events.Length == 3 && roundTrip.Events[1].Kind == JadeMotionEventKind.ComboWindowStart, "jmotion events round-trip");

    var aligned = new[] { Quat.Identity, new Quat(0, 0, 0, -1) };
    Assert(JadePoseBlend.MatchesStart(roundTrip, clip.HipsLocalPosition[0], aligned, clip.WeaponTrack[0]),
        "matched pose including sign-equivalent joint preserves the incoming clip's original timing");
    Assert(!JadePoseBlend.MatchesStart(roundTrip, clip.HipsLocalPosition[0], aligned, clip.WeaponTrack[1]),
        "displaced staff requires a handoff despite matching joints");
    Assert(!JadePoseBlend.MatchesStart(roundTrip, clip.HipsLocalPosition[1], aligned, clip.WeaponTrack[0]),
        "pelvis mismatch requires a handoff");
    aligned[1] = clip.BoneLocalRotations[3];
    Assert(!JadePoseBlend.MatchesStart(roundTrip, clip.HipsLocalPosition[0], aligned, clip.WeaponTrack[0]),
        "one misaligned arm still requires a handoff");

    var pose = new Quat[roundTrip.BoneNames.Length];
    roundTrip.Sample(0.5f / 60f, pose, out Vec3 hips, out Vec3 rootPos, out float rootYaw, out WeaponPose6DoF wp);
    Assert(Near(hips.Z, 0.05f), "jmotion sample hips lerp");
    Assert(Near(rootPos.Z, 0.10f) && Near(rootYaw, 5f), "jmotion sample root motion lerp");
    Assert(Near(wp.LocalPosition.X, 0.25f) && wp.Visible, "jmotion sample weapon 6DoF");
    Assert(Near(pose[0].LengthSquared, 1f, 1e-3f), "jmotion sample unit quaternion");

    var badClip = new JadeMotionClip
    {
        ClipId = "bad",
        FrameRate = 60f,
        FrameCount = 1,
        BoneNames = new[] { "spineC1_mainJoint1_JNT", "spineC1_mainJoint1_JNT" },
        HipsLocalPosition = new[] { Vec3.Zero },
        BoneLocalRotations = new[] { Quat.Identity, Quat.Identity },
    };
    AssertThrows<InvalidDataException>(() => JadeMotionFormat.Write(new MemoryStream(), badClip), "jmotion rejects duplicate bones");
}

// 3. manifest.json dual-skin round-trip & path safety
{
    var manifest = new JadeAssetManifest
    {
        SchemaVersion = JadeAssetManifest.CurrentSchemaVersion,
        DefaultSkin = "classic",
        Skins = new Dictionary<string, JadeSkinManifest>(StringComparer.OrdinalIgnoreCase)
        {
            ["classic"] = new JadeSkinManifest
            {
                Id = "classic",
                DisplayNameZh = "经典翡翠长棍",
                DisplayNameEn = "Classic Jade Staff",
                Staff = new JadeModelAssetRef { MeshPath = "skins/classic/staff.jmesh", Scale = 1f },
                Glaive = new JadeModelAssetRef { MeshPath = "skins/classic/glaive.jmesh" },
                WeaponIcon = "skins/classic/weapon_icon.png",
                RuneIcon = "skins/classic/rune_icon.png",
            },
            ["emissive"] = new JadeSkinManifest
            {
                Id = "emissive",
                DisplayNameZh = "流光翡翠长棍",
                DisplayNameEn = "Emissive Jade Staff",
                Staff = new JadeModelAssetRef { MeshPath = "skins/emissive/staff.jmesh" },
                Glaive = new JadeModelAssetRef { MeshPath = "skins/emissive/glaive.jmesh" },
            },
        },
        Motions = new Dictionary<string, JadeMotionManifestEntry>(StringComparer.OrdinalIgnoreCase)
        {
            ["jade_b2"] = new JadeMotionManifestEntry { Path = "motions/jade_b2.jmotion", FrameCount = 113, FrameRate = 60f },
            ["jade_b2124"] = new JadeMotionManifestEntry { Path = "motions/jade_b2124.jmotion", FrameCount = 174, FrameRate = 60f },
        },
    };

    string json = JadeAssetManifestIO.Serialize(manifest);
    JadeAssetManifest parsed = JadeAssetManifestIO.Parse(json);
    Assert(parsed.Skins.Count == 2, "manifest dual skins count");
    Assert(parsed.ResolveSkin("emissive")?.Id == "emissive", "manifest resolve emissive skin");
    Assert(parsed.ResolveSkin("unknown")?.Id == "classic", "manifest resolve fallback default skin");
    Assert(parsed.Motions["jade_b2124"].FrameCount == 174, "manifest motion metadata");

    AssertThrows<InvalidDataException>(() => JadeAssetManifestIO.ValidateRelativePath("../escape.jmesh"), "manifest blocks parent traversal");
    AssertThrows<InvalidDataException>(() => JadeAssetManifestIO.ValidateRelativePath("/abs/path.jmesh"), "manifest blocks rooted path");
}

// 4. Asset directory resolution, skin normalization & GUID subspace uniqueness
{
    var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Path.Combine("game", "UserData", "JadeStaff"),
        Path.Combine("local", "NRFW", "JadeStaffAssets"),
        "overrideDir",
    };

    Assert(JadeAssetPathResolver.ResolveAssetDirectory("overrideDir", "game", "local", existing.Contains) == "overrideDir",
        "asset resolver prioritizes explicit override");
    Assert(JadeAssetPathResolver.ResolveAssetDirectory("", "game", "local", existing.Contains) == Path.Combine("game", "UserData", "JadeStaff"),
        "asset resolver prioritizes GameDir/UserData/JadeStaff");
    existing.Remove(Path.Combine("game", "UserData", "JadeStaff"));
    Assert(JadeAssetPathResolver.ResolveAssetDirectory("", "game", "local", existing.Contains) == Path.Combine("local", "NRFW", "JadeStaffAssets"),
        "asset resolver falls back to LOCALAPPDATA");
    existing.Clear();
    Assert(JadeAssetPathResolver.ResolveAssetDirectory("", "game", "local", existing.Contains) == null,
        "asset resolver returns null when missing");

    Assert(JadeStaffPolicy.NormalizeSkinKey("EMISSIVE") == "emissive", "skin normalization emissive");
    Assert(JadeStaffPolicy.NormalizeSkinKey("classic") == "classic", "skin normalization classic");
    Assert(JadeStaffPolicy.NormalizeSkinKey("other") == "classic", "skin normalization fallback");

    // GUID uniqueness & disjointness from all external plugins (full Golden Unique 18-action / 3-rune moveset)
    var allGuids = JadeStaffPolicy.AllCustomDynamicGuids;
    Assert(allGuids.Length == 32, "32 custom dynamic GUIDs including a dedicated follow-up projectile");
    Assert(allGuids.Distinct().Count() == allGuids.Length, "all 32 custom GUIDs are unique");
    Assert(JadeStaffPolicy.AllCustomActionGuids.Length == 18, "18 custom actions declared");
    Assert(JadeStaffPolicy.AllCustomRuneItemGuids.Length == 3, "3 exclusive static runes declared");
    Assert(JadeStaffPolicy.AllRuneDescriptors.Length == 3, "3 rune descriptors declared");
    foreach (long g in allGuids)
    {
        ulong ug = unchecked((ulong)g);
        Assert((ug & 0x8000000000000000UL) != 0, "custom GUID has high dynamic bit set: 0x" + ug.ToString("X16"));
        Assert(!JadeStaffPolicy.KnownExternalPluginGuids.Contains(g), "custom GUID disjoint from external plugins");
    }
    Assert(JadeStaffPolicy.GuidSubspaceBase == 0x00004A4144450000UL, "GUID subspace uses JADE ASCII prefix");
    Assert(JadeStaffPolicy.Hooks.Length == 22 && JadeStaffPolicy.Hooks.Count(h => h.Method == "PerFormMoveHorizontal") == 1,
        "22 hooks, one native horizontal movement clamp");
    Assert(JadeStaffPolicy.ActionTypeDodge == 16 && JadeStaffPolicy.ActionTypeQuickDodge == 32 &&
        JadeStaffPolicy.ActionTypeDodgeCancelMask == 48 &&
        (JadeStaffPolicy.ActionTypeDodgeCancelMask & JadeStaffPolicy.ActionTypeMelee) == 0,
        "Dodge|QuickDodge cancel mask (48) is disjoint from Melee (2)");

    // All 18 Action GUID -> Clip ID queries
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionRunFlowerGuid, out string runFlower) &&
        runFlower == "jade_run_flower", "run extension has its own non-rune clip");
    Assert(!JadeStaffPolicy.TryGetClipIdForActionGuid(0L, out string nativeClip) && nativeClip.Length == 0,
        "locomotion without an action keeps the native two-handed polearm pose");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionJadeB1Guid, out string c0) && c0 == "jade_b1", "B1 clip mapping");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionJadeB2Guid, out string c1) && c1 == "jade_b2", "B2 clip mapping");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionJadeB2124Guid, out string c2) && c2 == "jade_b2124", "B2124 clip mapping");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionJadeB2124KicksGuid, out string c2k) && c2k == "jade_b2124_kicks", "B2124 Kicks clip mapping");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionRunShadowKickGuid, out string c5) && c5 == "jade_run_shadow_kick", "Run Shadow Kick clip mapping");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionRollTripGuid, out string c6) && c6 == "jade_roll_trip", "Roll Trip clip mapping");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionQuickstepStrikeGuid, out string c7) && c7 == "jade_quickstep_strike", "Quickstep Strike clip mapping");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionChargeD2Guid, out string c8) && c8 == "jade_charge_d2", "Charge D2 clip mapping");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionPlungeSlamGuid, out string c9) && c9 == "jade_staff_slam", "Plunge Slam shares jade_staff_slam clip");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionParryGuid, out string c10) && c10 == "jade_db4", "Parry clip mapping");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionRazorRang1Guid, out string c3) && c3 == "jade_razorrang_1", "RazorRang1 clip mapping");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionRazorRang2Guid, out string c4) && c4 == "jade_razorrang_2", "RazorRang2 clip mapping");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionRuneSpinningBoGuid, out string c11) && c11 == "jade_spinning_bo", "Spinning Bo clip mapping");
    Assert(JadeStaffPolicy.TryGetClipIdForActionGuid(JadeStaffPolicy.ActionRuneStaffSlamGuid, out string c12) && c12 == "jade_staff_slam", "Staff Slam clip mapping");
    Assert(!JadeStaffPolicy.TryGetClipIdForActionGuid(12345L, out _), "unknown action returns false");
    Assert(JadeStaffPolicy.IsJadeStaffWeaponGuid(JadeStaffPolicy.WeaponItemGuid), "weapon GUID query");
    Assert(JadeStaffPolicy.IsJadeRazorRangProjectileGuid(JadeStaffPolicy.RazorRangProjectileGuid), "projectile GUID query");
    Assert(JadeStaffPolicy.ProjectileForThrow(JadeStaffPolicy.ActionRazorRang1Guid) == JadeStaffPolicy.RazorRangProjectileGuid &&
           JadeStaffPolicy.ProjectileForThrow(JadeStaffPolicy.ActionRazorRang2Guid) == JadeStaffPolicy.RazorRangSecondProjectileGuid &&
           JadeStaffPolicy.IsJadeRazorRangProjectileGuid(JadeStaffPolicy.RazorRangSecondProjectileGuid) &&
           !JadeStaffPolicy.IsJadeRazorRangProjectileGuid(JadeStaffPolicy.ThrowAxeProjectileTemplateGuid),
        "overlapping throws keep their own projectile identity and leave the template alone");
    AssertThrows<ArgumentOutOfRangeException>(() => JadeStaffPolicy.ProjectileForThrow(JadeStaffPolicy.ActionJadeB2Guid),
        "non-throw cannot be mapped to the assisted projectile");
    Assert(JadeStaffPolicy.IsJadeRazorRangActionGuid(JadeStaffPolicy.ActionRazorRang1Guid) &&
           JadeStaffPolicy.IsJadeRazorRangActionGuid(JadeStaffPolicy.ActionRazorRang2Guid) &&
           !JadeStaffPolicy.IsJadeRazorRangActionGuid(JadeStaffPolicy.ActionRuneSpinningBoGuid), "razorRang action GUID query");
    Assert(JadeStaffPolicy.IsJadeRuneItemGuid(JadeStaffPolicy.RazorRangRuneItemGuid) &&
           JadeStaffPolicy.IsJadeRuneItemGuid(JadeStaffPolicy.RuneSpinningBoItemGuid) &&
           JadeStaffPolicy.IsJadeRuneItemGuid(JadeStaffPolicy.RuneStaffSlamItemGuid) &&
           !JadeStaffPolicy.IsJadeRuneItemGuid(JadeStaffPolicy.WeaponItemGuid), "all 3 rune item GUIDs recognized");

    // Verify all 18 custom ActionData DynamicAssetDB paths are strictly unique and disjoint from the 3 rune paths
    var actionPaths = JadeStaffPolicy.AllCustomActionGuids
        .Select(g =>
        {
            JadeStaffPolicy.TryGetClipIdForActionGuid(g, out string clipId);
            return JadeStaffPolicy.GetUniqueActionAssetPath(g, clipId);
        })
        .ToArray();
    Assert(actionPaths.Length == 18 && actionPaths.All(p => !string.IsNullOrWhiteSpace(p)),
        "all 18 custom action DynamicAssetDB paths non-empty");
    Assert(actionPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 18,
        "all 18 custom action DynamicAssetDB paths strictly unique (no Plunge/Rune3 jade_staff_slam collision)");
    var runePaths = JadeStaffPolicy.AllRuneDescriptors.Select(d => "NRFW/JadeStaff/Rune_" + d.ClipId).ToArray();
    Assert(runePaths.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 3 &&
           !actionPaths.Intersect(runePaths, StringComparer.OrdinalIgnoreCase).Any(),
        "all 3 rune DynamicAssetDB paths unique and disjoint from action paths");
    Assert(JadeStaffPolicy.GrantedWeaponRarity == JadeStaffPolicy.ItemRarityGold && JadeStaffPolicy.BaseItemValue >= 400,
        "Golden Unique weapon rarity & base value");
    Assert(JadeStaffPolicy.IsValidGoldenWeaponEnchantment(3, 2, true), "valid Golden Weapon enchant accepted");
    Assert(!JadeStaffPolicy.IsValidGoldenWeaponEnchantment(1, 2, true), "Purple enchant rejected for Gold Unique");
    Assert(!JadeStaffPolicy.IsValidGoldenWeaponEnchantment(3, 128, true), "Ring-only Gold enchant rejected for Weapon");
    Assert(!JadeStaffPolicy.IsValidGoldenWeaponEnchantment(3, 2, false), "empty-modifier enchant rejected");
}

// 5. The optional single-hit B1 precedes both complete existing attacks.
{
    var b1 = JadeStaffPolicy.DefaultB1Spec;
    var b2 = JadeStaffPolicy.DefaultB2Spec;
    var finisher = JadeStaffPolicy.DefaultB2124Spec;
    var kicks = JadeStaffPolicy.DefaultB2124KicksSpec;
    Assert(!JadeStaffPolicy.DefaultIncludeB1Opener, "B1 opener is excluded by default for 3-stage B2->Spin->Kicks combo");
    Assert(JadeStaffPolicy.NormalComboActions(false, true).SequenceEqual(new[] { b2.ActionGuid, finisher.ActionGuid, kicks.ActionGuid }),
        "default three-stage combo selects B2, B2124_Spin and B2124_Kicks in order when Studio is active");
    Assert(JadeStaffPolicy.NormalComboActions(true, true).SequenceEqual(new[] { b1.ActionGuid, b2.ActionGuid, finisher.ActionGuid, kicks.ActionGuid }),
        "opt-in four-stage combo selects B1, B2, B2124_Spin and B2124_Kicks in order when Studio is active");
    Assert(JadeStaffPolicy.NormalComboActions(true).SequenceEqual(new[] { b1.ActionGuid, b2.ActionGuid, finisher.ActionGuid }),
        "three-stage B1 fallback selects B1, B2 and B2124 when Studio is absent");
    Assert(JadeStaffPolicy.NormalComboActions(false).SequenceEqual(new[] { b2.ActionGuid, finisher.ActionGuid }),
        "legacy package without Kicks or B1 selects B2 and B2124");
    Assert(b1.HitWindows.Length == 1 && b1.HitWindows[0].StartFrame == 14 && b1.HitWindows[0].EndFrame == 20 &&
        b1.QueueStartFrame == 2 && b1.EarlyDodgeCancelFrame == 21 &&
        b1.NextAttackStartFrame == 29 && b1.InterruptActionFrame >= b1.NextAttackStartFrame,
        "B1 opens early queue (F2) and early Dodge cancel (F21) without cutting the hit short");
    Assert(b2.QueueStartFrame == 2 && b2.EarlyDodgeCancelFrame == 27 &&
        finisher.QueueStartFrame == 2 && finisher.EarlyDodgeCancelFrame == 71 &&
        kicks.QueueStartFrame == 2 && kicks.EarlyDodgeCancelFrame == 57 &&
        kicks.NextAttackStartFrame == 57 && kicks.InterruptActionFrame == 58 &&
        kicks.InterruptMoveFrame == 74 && kicks.InterruptAllFrame == 78 &&
        kicks.InterruptAllFrame < kicks.TotalFrames,
        "all normal combo specs open early AllowActionQueueing (F2), early Dodge|QuickDodge cancel, and Scimitar-parity Kicks movement-cancel F74/F78");
    Assert(JadeStaffPolicy.SupportsChargeHold(b1.ActionGuid) && JadeStaffPolicy.SupportsChargeHold(b2.ActionGuid) &&
        !JadeStaffPolicy.SupportsChargeHold(finisher.ActionGuid) && !JadeStaffPolicy.SupportsChargeHold(kicks.ActionGuid) &&
        b1.StaminaCost == 12 && b2.StaminaCost == 14 && finisher.StaminaCost == 18 && kicks.StaminaCost == 10 &&
        b1.StaminaCost + JadeStaffPolicy.ChargeD2IncrementalStaminaCost == 24 &&
        b2.StaminaCost + JadeStaffPolicy.ChargeD2IncrementalStaminaCost == 26,
        "rebalanced stamina economy (12/14/18 fallback, 10 kicks, +12 charge delta) and charge hold support");
    Assert(NearD(JadeStaffPolicy.NormalComboStaminaRecoveryFreezeSeconds, 0.12, 1e-6) &&
        NearD(JadeStaffPolicy.ColliderExtendToOwnerRadiusMultiplier, 0.75, 1e-6),
        "Scimitar-parity StaminaRecoveryFreezeTime (0.12s) and collider ExtendToOwnerRadiusMultiplier (0.75)");
    Assert(NearD(b1.HitWindows[0].KickbackMulti, 0.60, 1e-6) &&
        NearD(b2.HitWindows[0].KickbackMulti, 0.35, 1e-6) &&
        NearD(b2.HitWindows[1].KickbackMulti, 0.42, 1e-6) &&
        NearD(b2.HitWindows[2].KickbackMulti, 0.55, 1e-6) &&
        NearD(finisher.HitWindows[0].KickbackMulti, 0.38, 1e-6) &&
        NearD(finisher.HitWindows[1].KickbackMulti, 0.42, 1e-6) &&
        NearD(finisher.HitWindows[2].KickbackMulti, 0.45, 1e-6) &&
        NearD(finisher.HitWindows[3].KickbackMulti, 1.45, 1e-6) && finisher.HitWindows[3].KnockDown &&
        NearD(kicks.HitWindows[0].KickbackMulti, 0.35, 1e-6) && !kicks.HitWindows[0].KnockDown &&
        NearD(kicks.HitWindows[1].KickbackMulti, 0.35, 1e-6) && !kicks.HitWindows[1].KnockDown &&
        NearD(kicks.HitWindows[2].KickbackMulti, 1.45, 1e-6) && kicks.HitWindows[2].KnockDown,
        "keep-in-pocket kickback ladder across normal hits and heavy 1.45 knockdown finishers");
    var expectedForwardExtras = new (long Guid, double Scale, double OptDist, double RotVel, double DirVel, double ExtraFwd)[]
    {
        (b1.ActionGuid, 1.45, 0.70, 960.0, 300.0, 0.35),
        (b2.ActionGuid, 1.40, 0.65, 1080.0, 300.0, 0.40),
        (finisher.ActionGuid, 1.35, 0.65, 900.0, 270.0, 0.45),
        (kicks.ActionGuid, 1.35, 0.30, 1080.0, 270.0, 0.55),
    };
    foreach (var (ng, expScale, expOpt, expRot, expDir, expFwd) in expectedForwardExtras)
    {
        Assert(JadeStaffPolicy.IsNormalComboActionGuid(ng) && JadeStaffPolicy.DefaultClampBackwardRm(ng) &&
            NearD(JadeStaffPolicy.DefaultExtraForwardMeters(ng), expFwd, 1e-6) &&
            JadeStaffPolicy.TryGetDefaultMovementSpec(ng, out var mv) &&
            NearD(mv.RootMotionScale, expScale, 1e-6) &&
            NearD(mv.RootMotionCrossfadeDuration, 0.10, 1e-6) &&
            !mv.DisableOptimalDistance &&
            mv.OptimalDistanceToTarget <= 0.70 + 1e-6 &&
            NearD(mv.OptimalDistanceToTarget, expOpt, 1e-6) &&
            !mv.UseLinearRootMotionStretch &&
            NearD(mv.RotateToTargetAngularVelocity, expRot, 1e-6) &&
            NearD(mv.DirectionControlAngularVelocity, expDir, 1e-6),
            "normal combo Bible-aligned Movement, backward-RM clamp & extra forward lunge for " + ng);
    }
    foreach (long mvNonNormal in new[]
    {
        JadeStaffPolicy.ActionRunShadowKickGuid,
        JadeStaffPolicy.ActionChargeEarlyGuid,
        JadeStaffPolicy.ActionChargeD2Guid,
        JadeStaffPolicy.ActionRiposteGuid,
        JadeStaffPolicy.ActionRollTripGuid,
        JadeStaffPolicy.ActionQuickstepStrikeGuid,
        JadeStaffPolicy.ActionPlungeSlamGuid,
    })
    {
        double expectedFwd = mvNonNormal == JadeStaffPolicy.ActionQuickstepStrikeGuid ? 1.10
            : mvNonNormal == JadeStaffPolicy.ActionRollTripGuid ? 0.55 : 0.0;
        Assert(!JadeStaffPolicy.DefaultClampBackwardRm(mvNonNormal) &&
            NearD(JadeStaffPolicy.DefaultExtraForwardMeters(mvNonNormal), expectedFwd, 1e-6) &&
            JadeStaffPolicy.TryGetDefaultMovementSpec(mvNonNormal, out _),
            "non-normal melee move uses Bible-aligned Movement & differentiated lunge without backward-RM clamp: " + mvNonNormal);
    }
    foreach (long untouched in new[]
    {
        JadeStaffPolicy.ActionRunFlowerGuid,
        JadeStaffPolicy.ActionChargeHoldGuid,
        JadeStaffPolicy.ActionParryGuid,
        JadeStaffPolicy.ActionRazorRang1Guid,
        JadeStaffPolicy.ActionRazorRang2Guid,
        JadeStaffPolicy.ActionRuneSpinningBoGuid,
        JadeStaffPolicy.ActionRuneStaffSlamGuid,
    })
    {
        Assert(!JadeStaffPolicy.DefaultClampBackwardRm(untouched) &&
            NearD(JadeStaffPolicy.DefaultExtraForwardMeters(untouched), 0.0, 1e-6) &&
            !JadeStaffPolicy.TryGetDefaultMovementSpec(untouched, out _),
            "special/utility action leaves backward-RM clamp, extra forward lunge, and default Movement untouched: " + untouched);
    }
    var fast = JadeStaffPolicy.ResolveTimeScaleRegions(b1, JadeStaffPolicy.GetMoveFeelSpec(b1.ActionGuid), 1.5);
    Assert(fast[0].EndFrame == JadeStaffPolicy.ChargeHoldBranchFrame && fast[0].BaseLine <= 0.85, "B1 charge window preserved at max speed");

    var target = new JadeMotionClip { ClipId = b2.ClipId, BoneNames = new[] { "hips" } };
    JadeMotionClip Opener(string joint = "hips", float fps = 60, int start = 14, bool visible = true) => new()
    {
        ClipId = b1.ClipId, FrameRate = fps, FrameCount = 87, BoneNames = new[] { joint },
        RootPosition = new Vec3[87], RootYawDeg = new float[87], HipsLocalPosition = new Vec3[87],
        BoneLocalRotations = Enumerable.Repeat(Quat.Identity, 87).ToArray(),
        WeaponTrack = Enumerable.Repeat(new WeaponPose6DoF(Vec3.Zero, Quat.Identity, new Vec3(1, 1, 1), visible), 87).ToArray(),
        Events = new[] { new JadeMotionEvent(start, JadeMotionEventKind.HitStart, 1, 0, "b1_thrust") },
    };
    Assert(JadeStaffPolicy.TryResolveB1(Opener(), target, out var spec) && spec.TotalFrames == 87, "B1 accepts matching full motion");
    Assert(!JadeStaffPolicy.TryResolveB1(null, target, out _) && !JadeStaffPolicy.TryResolveB1(Opener(), null, out _) &&
        !JadeStaffPolicy.TryResolveB1(Opener("wrong"), target, out _) && !JadeStaffPolicy.TryResolveB1(Opener(fps: 30), target, out _) &&
        !JadeStaffPolicy.TryResolveB1(Opener(visible: false), target, out _) && !JadeStaffPolicy.TryResolveB1(Opener(start: 10), target, out _) &&
        !JadeStaffPolicy.TryResolveB1(Opener(start: 28), target, out _), "invalid, mismatched or charge-overlapping B1 is skipped");
    var follow = new JadePoseBlend();
    var clip = Opener();
    for (int f = 0; f < clip.FrameCount; ++f)
    {
        clip.HipsLocalPosition[f] = new Vec3(0, 0, f);
        clip.WeaponTrack[f] = clip.WeaponTrack[f] with { LocalPosition = new Vec3(f, 0, 0) };
    }
    follow.Begin(clip.WeaponTrack[29]);
    follow.ContinueB1(clip, 29f / 60);
    var hips = Vec3.Zero;
    var joints = new Quat[1];
    follow.SampleFollowThrough(3f / 60, joints, ref hips);
    Assert(Near(follow.TargetPoseTime(0), 5f / 60) && Near(follow.TargetPoseTime(10f / 60), 10f / 60) &&
        Near(follow.TargetPoseTime(12f / 60), 12f / 60), "B2 grip converges before the first hit");
    Assert(Near(hips.Z, 30.2f) && Near(follow.Source.LocalPosition.X, 30.2f) && Near(follow.Weight(0), 0),
        "B1 keeps returning through B2 frame 3, with both skeleton and staff advancing");
    follow.SampleFollowThrough(3f / 60, joints, ref hips);
    Assert(Near(hips.Z, 30.2f) && Near(follow.Weight(5f / 60), 0.5f) && Near(follow.Weight(10f / 60), 1),
        "hit-stop is stable and B2 takes over before the charge decision");
    follow.Begin(WeaponPose6DoF.Hidden);
    follow.SampleFollowThrough(4f / 60, joints, ref hips);
    Assert(Near(hips.Z, 30.2f) && Near(follow.TargetPoseTime(0), 0) && !follow.Source.Visible, "cancelling B2 cannot leak the previous B1 pose");

    string sibling = Path.Combine("pkg", "motions", "jade_b1.jmotion");
    string studio = Path.Combine("local", "NRFW", "CerimStudio", "exports", "JadeStaff", "jade_b1.jmotion");
    Assert(JadeAssetPathResolver.ResolveB1Motion("pkg", "local", _ => true) == sibling &&
        JadeAssetPathResolver.ResolveB1Motion("pkg", "local", path => path == studio) == studio &&
        JadeAssetPathResolver.ResolveB1Motion("pkg", null, _ => false) == null, "local B1 takes priority over the standalone studio export");
}

// Existing B2 and B2124 timing and .jmotion event overrides
{
    var b2 = JadeStaffPolicy.DefaultB2Spec;
    Assert(b2.TotalFrames == 96 && b2.StartupFrames + b2.ActiveFrames + b2.RecoveryFrames == 96, "B2 segments sum to 96");
    Assert(b2.HitWindows.Length == 3, "B2 has 3 hit windows");
    Assert(b2.HitWindows.Select(h => h.SubDamageId).SequenceEqual(new[] { 0, 1, 2 }), "B2 distinct SubDamageIds 0,1,2");
    Assert(b2.NextAttackStartFrame == 42 && b2.QueueStartFrame < b2.NextAttackStartFrame, "B2 seamless chain at frame 42");

    var b2124 = JadeStaffPolicy.DefaultB2124Spec;
    Assert(b2124.TotalFrames == 136 && b2124.StartupFrames + b2124.ActiveFrames + b2124.RecoveryFrames == 136, "B2124 segments sum to 136");
    Assert(b2124.HitWindows.Length == 4, "B2124 has 4 hit windows");
    Assert(b2124.HitWindows.Select(h => h.SubDamageId).SequenceEqual(new[] { 0, 1, 2, 3 }), "B2124 distinct SubDamageIds 0..3");
    Assert(b2124.HitWindows[3].KnockDown, "B2124 4th hit leap finisher knocks down");

    // Verify ResolveTimingFromClip honors .jmotion event overrides cleanly
    var customClip = new JadeMotionClip
    {
        ClipId = "jade_b2",
        FrameRate = 60f,
        FrameCount = 115,
        BoneNames = new[] { "spineC1_mainJoint1_JNT" },
        HipsLocalPosition = Enumerable.Repeat(Vec3.Zero, 115).ToArray(),
        BoneLocalRotations = Enumerable.Repeat(Quat.Identity, 115).ToArray(),
        Events = new[]
        {
            new JadeMotionEvent(14, JadeMotionEventKind.HitStart, 0, 0f, "h1s"),
            new JadeMotionEvent(18, JadeMotionEventKind.HitEnd, 0, 0f, "h1e"),
            new JadeMotionEvent(44, JadeMotionEventKind.ComboWindowStart, 0, 0f, "combo"),
            new JadeMotionEvent(50, JadeMotionEventKind.CancelWindowStart, 0, 0f, "cancel"),
        },
    };
    var resolved = JadeStaffPolicy.ResolveTimingFromClip(customClip, b2);
    Assert(resolved.TotalFrames == 115 && resolved.StartupFrames + resolved.ActiveFrames + resolved.RecoveryFrames == 115,
        "resolved clip segments sum to 115");
    Assert(resolved.HitWindows[0].StartFrame == 14 && resolved.HitWindows[0].EndFrame == 18, "resolved clip hit 1 override");
    Assert(resolved.NextAttackStartFrame == 44 && resolved.InterruptActionFrame == 50, "resolved clip combo/cancel overrides");

    // Verify ResolveTimingFromClip bumps EarlyDodgeCancelFrame out of any overridden hit window
    var shiftedHitB2Clip = new JadeMotionClip
    {
        ClipId = "jade_b2",
        FrameRate = 60f,
        FrameCount = 96,
        BoneNames = new[] { "spineC1_mainJoint1_JNT" },
        HipsLocalPosition = Enumerable.Repeat(Vec3.Zero, 96).ToArray(),
        BoneLocalRotations = Enumerable.Repeat(Quat.Identity, 96).ToArray(),
        Events = new[]
        {
            new JadeMotionEvent(12, JadeMotionEventKind.HitStart, 0, 0f, "h1s"),
            new JadeMotionEvent(16, JadeMotionEventKind.HitEnd, 0, 0f, "h1e"),
            new JadeMotionEvent(24, JadeMotionEventKind.HitStart, 1, 0f, "h2s"),
            new JadeMotionEvent(28, JadeMotionEventKind.HitEnd, 1, 0f, "h2e"),
        },
    };
    var resolvedShifted = JadeStaffPolicy.ResolveTimingFromClip(shiftedHitB2Clip, b2);
    Assert(resolvedShifted.EarlyDodgeCancelFrame == 29 &&
           resolvedShifted.HitWindows.All(h => resolvedShifted.EarlyDodgeCancelFrame < h.StartFrame || resolvedShifted.EarlyDodgeCancelFrame > h.EndFrame),
        "ResolveTimingFromClip bumps EarlyDodgeCancelFrame past overridden hit window");

    // Verify exact MotionRetargeter 1-based SubId + queue_b2124 + seamless_chain_frame schema
    var packerB2Clip = new JadeMotionClip
    {
        ClipId = "jade_b2",
        FrameRate = 60f,
        FrameCount = 113,
        BoneNames = new[] { "spineC1_mainJoint1_JNT" },
        HipsLocalPosition = Enumerable.Repeat(Vec3.Zero, 113).ToArray(),
        BoneLocalRotations = Enumerable.Repeat(Quat.Identity, 113).ToArray(),
        Events = new[]
        {
            new JadeMotionEvent(12, JadeMotionEventKind.HitStart, 1, 1.65f, "b2_hit1"),
            new JadeMotionEvent(15, JadeMotionEventKind.HitEnd, 1, 1.75f, "b2_hit1"),
            new JadeMotionEvent(18, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_b2124"),
            new JadeMotionEvent(18, JadeMotionEventKind.HitStart, 2, 1.76f, "b2_hit2"),
            new JadeMotionEvent(25, JadeMotionEventKind.HitEnd, 2, 1.71f, "b2_hit2"),
            new JadeMotionEvent(30, JadeMotionEventKind.HitStart, 3, 1.88f, "b2_hit3"),
            new JadeMotionEvent(38, JadeMotionEventKind.HitEnd, 3, 1.85f, "b2_hit3"),
            new JadeMotionEvent(42, JadeMotionEventKind.Custom, 0, 0.700f, "seamless_chain_frame"),
            new JadeMotionEvent(46, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
            new JadeMotionEvent(66, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_all"),
        },
    };
    var resolvedPacker = JadeStaffPolicy.ResolveTimingFromClip(packerB2Clip, b2);
    Assert(resolvedPacker.QueueStartFrame == 18 && resolvedPacker.NextAttackStartFrame == 42,
        "packer queue_b2124(f18) and seamless_chain_frame(f42) stay distinct");
    Assert(resolvedPacker.InterruptActionFrame == 46 && resolvedPacker.InterruptAllFrame == 66,
        "packer cancel_action(f46) and cancel_all(f66) resolve accurately");
    Assert(resolvedPacker.HitWindows[2].StartFrame == 30 && resolvedPacker.HitWindows[2].EndFrame == 38,
        "packer 1-based hit3 maps to SubDamageId=2");

    // Verify 3-tier CancelWindowStart schema (SubId=1 cancel_action, SubId=2 cancel_move, SubId=3 cancel_all)
    var threeTierCancelClip = new JadeMotionClip
    {
        ClipId = "jade_run_shadow_kick",
        FrameRate = 60f,
        FrameCount = 117,
        BoneNames = new[] { "spineC1_mainJoint1_JNT" },
        HipsLocalPosition = Enumerable.Repeat(Vec3.Zero, 117).ToArray(),
        BoneLocalRotations = Enumerable.Repeat(Quat.Identity, 117).ToArray(),
        Events = new[]
        {
            new JadeMotionEvent(11, JadeMotionEventKind.HitStart, 1, 0f, "hit1"),
            new JadeMotionEvent(26, JadeMotionEventKind.HitEnd, 1, 0f, "hit1"),
            new JadeMotionEvent(46, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
            new JadeMotionEvent(54, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
            new JadeMotionEvent(62, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
        },
    };
    var resolvedCancel = JadeStaffPolicy.ResolveTimingFromClip(threeTierCancelClip, JadeStaffPolicy.DefaultRunShadowKickSpec);
    Assert(resolvedCancel.InterruptActionFrame == 46 &&
           resolvedCancel.InterruptMoveFrame == 54 &&
           resolvedCancel.InterruptAllFrame == 62,
        "3-tier cancel_action(f46) / cancel_move(f54) / cancel_all(f62) resolve distinctly");
}

// 6. Razor-Rang Hold-to-Chain 2nd Throw State Machine (tap / hold+focus / hold+no-focus / mid-release / rollback)
{
    int branchFrame = JadeStaffPolicy.DefaultRazorRang1Spec.HoldBranchFrame; // 25

    // Case A: Quick tap (held 4 frames then released before branch) -> FinishNotHeld
    var tapState = new RazorRangHoldState();
    RazorRangHoldOutcome last = RazorRangHoldOutcome.Wait;
    for (int f = 0; f <= branchFrame + 2; ++f)
    {
        bool holding = f < 4;
        var res = JadeStaffPolicy.StepRazorRangHold(tapState, 1, JadeStaffPolicy.FrameToRawFP(f), branchFrame, holding, hasEnoughFocusForSecond: true);
        if (res != RazorRangHoldOutcome.Wait) last = res;
    }
    Assert(last == RazorRangHoldOutcome.FinishNotHeld, "quick tap finishes without 2nd throw");

    // Case B: Continuous hold with enough Focus -> TriggerSecondThrow exactly once at branch frame
    var holdOkState = new RazorRangHoldState();
    int triggers = 0;
    for (int f = 0; f <= branchFrame + 5; ++f)
    {
        var res = JadeStaffPolicy.StepRazorRangHold(holdOkState, 2, JadeStaffPolicy.FrameToRawFP(f), branchFrame, isHoldingInput: true, hasEnoughFocusForSecond: true);
        if (res == RazorRangHoldOutcome.TriggerSecondThrow) ++triggers;
    }
    Assert(triggers == 1, "continuous hold with sufficient Focus triggers 2nd throw exactly once");

    // Case C: Continuous hold with insufficient Focus -> FinishInsufficientFocus (recovers cleanly)
    var holdNoFocusState = new RazorRangHoldState();
    RazorRangHoldOutcome noFocusResult = RazorRangHoldOutcome.Wait;
    for (int f = 0; f <= branchFrame + 2; ++f)
    {
        var res = JadeStaffPolicy.StepRazorRangHold(holdNoFocusState, 3, JadeStaffPolicy.FrameToRawFP(f), branchFrame, isHoldingInput: true, hasEnoughFocusForSecond: false);
        if (res != RazorRangHoldOutcome.Wait) noFocusResult = res;
    }
    Assert(noFocusResult == RazorRangHoldOutcome.FinishInsufficientFocus, "hold with insufficient Focus skips 2nd throw safely");

    // Case D: Released at frame 12 then re-pressed at frame 20 -> ReleaseSeen blocks accidental chain
    var rePressState = new RazorRangHoldState();
    RazorRangHoldOutcome rePressResult = RazorRangHoldOutcome.Wait;
    for (int f = 0; f <= branchFrame + 1; ++f)
    {
        bool holding = f < 12 || f >= 20;
        var res = JadeStaffPolicy.StepRazorRangHold(rePressState, 4, JadeStaffPolicy.FrameToRawFP(f), branchFrame, holding, hasEnoughFocusForSecond: true);
        if (res != RazorRangHoldOutcome.Wait) rePressResult = res;
    }
    Assert(rePressResult == RazorRangHoldOutcome.FinishNotHeld, "mid-windup release prevents accidental chain");

    // Case E: Quantum rollback resets state cleanly and still triggers on replay
    var rollbackState = new RazorRangHoldState();
    for (int f = 0; f < 15; ++f)
        JadeStaffPolicy.StepRazorRangHold(rollbackState, 5, JadeStaffPolicy.FrameToRawFP(f), branchFrame, isHoldingInput: false, hasEnoughFocusForSecond: true);
    Assert(rollbackState.ReleaseSeen, "pre-rollback state saw release");
    int rollbackTriggers = 0;
    for (int f = 0; f <= branchFrame + 1; ++f)
    {
        var res = JadeStaffPolicy.StepRazorRangHold(rollbackState, 5, JadeStaffPolicy.FrameToRawFP(f), branchFrame, isHoldingInput: true, hasEnoughFocusForSecond: true);
        if (res == RazorRangHoldOutcome.TriggerSecondThrow) ++rollbackTriggers;
    }
    Assert(rollbackTriggers == 1, "Quantum rollback resets hold state and replays cleanly");

    // Case F: 30Hz + high AttackSpeed (SpeedScalar = 1.6 -> ~3.2 frames per tick, only 8 ticks to f25) still chains
    var fastState = new RazorRangHoldState();
    int fastTriggers = 0;
    for (int tick = 0; tick <= 9; ++tick)
    {
        double actionSec = tick * (1.0 / 30.0) * 1.6;
        var res = JadeStaffPolicy.StepRazorRangHold(fastState, 6, JadeStaffPolicy.SecondsToRawFP(actionSec), branchFrame, isHoldingInput: true, hasEnoughFocusForSecond: true);
        if (res == RazorRangHoldOutcome.TriggerSecondThrow) ++fastTriggers;
    }
    Assert(fastTriggers == 1, "30Hz + 1.6x attack speed hold triggers 2nd throw reliably");

    // Case G: Single-tick jump directly at branch frame without prior hold is rejected
    var singleTickState = new RazorRangHoldState();
    var singleRes = JadeStaffPolicy.StepRazorRangHold(singleTickState, 7, JadeStaffPolicy.FrameToRawFP(branchFrame), branchFrame, isHoldingInput: true, hasEnoughFocusForSecond: true);
    Assert(singleRes == RazorRangHoldOutcome.FinishNotHeld, "single-tick branch sample without continuous hold is rejected");
}

// 7. Two-phase Razor-Rang trajectory math (Safe chest-front spawn + 0.08s radius ramp + Orbit 360 deg -> Straight launch -> Expire) & dual concurrent isolation
{
    double dt = 1.0 / 60.0;
    double orbitDur = JadeStaffPolicy.RazorRangOrbitDurationSeconds;
    double radius = JadeStaffPolicy.RazorRangOrbitRadiusMeters;
    double spawnFwd = JadeStaffPolicy.RazorRangSpawnForwardOffsetMeters;
    double rampSec = JadeStaffPolicy.RazorRangOrbitRampSeconds;
    double maxOrbitSpeed = JadeStaffPolicy.RazorRangMaxOrbitSpeedMetersPerSec;
    double chestY = JadeStaffPolicy.RazorRangChestHeightOffsetMeters;
    double speed = JadeStaffPolicy.RazorRangStraightSpeedMetersPerSec;
    double maxLife = JadeStaffPolicy.RazorRangMaxLifetimeSeconds;

    // Verify monotonic 0.10s OutQuad radius ramp from chest-front 0.42m -> 1.12m
    Assert(NearD(chestY, 0.78, 1e-6), "Razor-Rang height matches Buckler 0.78m parity");
    Assert(NearD(speed, 38.0, 1e-6) && NearD(maxLife, 1.00, 1e-6) && NearD(JadeStaffPolicy.RazorRangSpinDegPerSec, 1800.0, 1e-6),
        "Razor-Rang straight speed=38 m/s, maxLife=1.00s (~24.7m range), spin=1800 deg/s");
    Assert(NearD(JadeStaffPolicy.ComputeOrbitRadiusAtTime(0.0, radius), spawnFwd, 1e-6),
        "orbit radius starts at safe chest-front 0.42m");
    Assert(NearD(JadeStaffPolicy.ComputeOrbitRadiusAtTime(0.05, radius), spawnFwd + (radius - spawnFwd) * 0.75, 1e-6),
        "orbit radius at midpoint (0.05s) follows OutQuad curve (0.75 progress)");
    Assert(NearD(JadeStaffPolicy.ComputeOrbitRadiusAtTime(rampSec, radius), radius, 1e-6),
        "orbit radius reaches full 1.12m at 0.10s");
    Assert(NearD(JadeStaffPolicy.ComputeOrbitRadiusAtTime(0.25, radius), radius, 1e-6),
        "orbit radius holds 1.12m after ramp");
    double prevR = 0.0;
    for (int i = 0; i <= 10; ++i)
    {
        double ri = JadeStaffPolicy.ComputeOrbitRadiusAtTime(i * 0.01, radius);
        Assert(ri >= prevR - 1e-9, "orbit radius ramp is monotonically non-decreasing at step " + i);
        prevR = ri;
    }

    // Simulate projectile 1 starting at chest-front (0, +1.05, +0.35) orbiting around moving hero -> straight flight
    double px = 10.0, py = chestY, pz = 5.0 + spawnFwd;
    double startAngle = JadeStaffPolicy.ComputeInitialOrbitAngleRad(px, pz, 10.0, 5.0, 0.0, 1.0);
    Assert(NearD(startAngle, Math.PI * 0.5, 1e-6), "chest-front spawn computes pi/2 start angle along +Z");
    bool straight = false;
    int enteredStraightCount = 0;
    bool wallBlockedDuringOrbit = true;
    for (int step = 0; step < 120; ++step)
    {
        double t = step * dt;
        double heroX = 10.0 + t * 0.5; // hero walking slowly while glaive orbits
        double heroZ = 5.0;
        var res = JadeStaffPolicy.ComputeRazorRangFlightStep(
            t, dt, orbitDur, radius, chestY, speed, maxLife,
            orbitStartAngleRad: startAngle, alreadyStraight: straight,
            px, py, pz, heroX, 0.0, heroZ, aimDirX: 0.0, aimDirZ: 1.0);

        if (res.Phase == RazorRangFlightPhase.Orbit)
        {
            if (res.ShouldAllowWallStop) wallBlockedDuringOrbit = false;
            double vMag = Math.Sqrt(res.VelocityX * res.VelocityX + res.VelocityY * res.VelocityY + res.VelocityZ * res.VelocityZ);
            Assert(vMag <= maxOrbitSpeed + 1e-6, "orbit velocity respects <= 36 m/s clamp at step " + step);
            px += res.VelocityX * dt;
            py += res.VelocityY * dt;
            pz += res.VelocityZ * dt;
            double distFromHero = Math.Sqrt((px - heroX) * (px - heroX) + (pz - heroZ) * (pz - heroZ));
            double expectedR = JadeStaffPolicy.ComputeOrbitRadiusAtTime(t + dt, radius);
            Assert(NearD(distFromHero, expectedR, 0.03), "orbit tracks smooth ramped radius around moving hero at step " + step);
        }
        else if (res.Phase == RazorRangFlightPhase.Straight)
        {
            if (res.EnteredStraightThisTick)
            {
                ++enteredStraightCount;
                straight = true;
            }
            Assert(res.ShouldAllowWallStop, "straight phase allows wall stop");
            Assert(NearD(res.VelocityX, 0.0, 1e-3) && NearD(res.VelocityZ, speed, 1e-3), "straight phase flies along aim dir at straightSpeed");
            px += res.VelocityX * dt;
            pz += res.VelocityZ * dt;
        }
        else if (res.Phase == RazorRangFlightPhase.Expired)
        {
            Assert(res.ShouldExpire && t >= maxLife - 1e-6, "expires at maxLifetime");
            break;
        }
    }
    Assert(wallBlockedDuringOrbit, "orbit phase suppresses wall stop");
    Assert(enteredStraightCount == 1, "orbit->straight transition fires exactly once");
    Assert(pz > 20.0, "straight flight travels far along +Z aim");

    // Verify orbit velocity clamp <= 36 m/s even if hero teleports/dashes far away mid-orbit
    var dashClampStep = JadeStaffPolicy.ComputeRazorRangFlightStep(
        0.10, dt, orbitDur, radius, chestY, speed, maxLife,
        orbitStartAngleRad: 0.0, alreadyStraight: false,
        curX: 0.0, curY: chestY, curZ: 0.0,
        ownerX: 25.0, ownerY: 2.0, ownerZ: -15.0,
        aimDirX: 0.0, aimDirZ: 1.0);
    double dashSpeed = Math.Sqrt(
        dashClampStep.VelocityX * dashClampStep.VelocityX +
        dashClampStep.VelocityY * dashClampStep.VelocityY +
        dashClampStep.VelocityZ * dashClampStep.VelocityZ);
    Assert(NearD(dashSpeed, maxOrbitSpeed, 1e-4) && dashSpeed <= 36.0 + 1e-6,
        "orbit velocity hard-clamps to <= 36 m/s on extreme hero displacement");

    // Verify dual concurrent flights (proj 1 in Straight while proj 2 in Orbit) produce independent phases
    var p1 = JadeStaffPolicy.ComputeRazorRangFlightStep(0.60, dt, orbitDur, radius, chestY, speed, maxLife, 0.0, true, 0, chestY, 8, 0, 0, 0, 0, 1);
    var p2 = JadeStaffPolicy.ComputeRazorRangFlightStep(0.10, dt, orbitDur, radius, chestY, speed, maxLife, 0.0, false, radius, chestY, 0, 0, 0, 0, 1, 0);
    Assert(p1.Phase == RazorRangFlightPhase.Straight && p2.Phase == RazorRangFlightPhase.Orbit,
        "two simultaneous projectiles operate independently in Straight and Orbit phases");

    // Verify frame-0 orbit speed from chest-front spawn is smooth and bounded (no wall-tunneling snap)
    var frame0Step = JadeStaffPolicy.ComputeRazorRangFlightStep(
        0.0, dt, orbitDur, radius, chestY, speed, maxLife,
        startAngle, alreadyStraight: false,
        10.0, chestY, 5.0 + spawnFwd,
        10.0, 0.0, 5.0, 0.0, 1.0);
    double frame0Speed = Math.Sqrt(frame0Step.VelocityX * frame0Step.VelocityX + frame0Step.VelocityZ * frame0Step.VelocityZ);
    Assert(frame0Speed > 5.0 && frame0Speed <= maxOrbitSpeed + 1e-6,
        "frame-0 orbit speed from chest-front spawn is smooth and <= 36 m/s");

    double fallbackAngle = JadeStaffPolicy.ComputeInitialOrbitAngleRad(10.0, 5.0, 10.0, 5.0, 0.0, 1.0);
    Assert(NearD(fallbackAngle, Math.PI * 0.5, 1e-6), "zero-offset fallback places orbit start at chest-front (+Z)");

    // Verify the initial reference direction. The guide approaches it over time.
    var candsNear = new[]
    {
        new RazorRangSoftLockCandidate(1UL, 6.0 * Math.Sin(12.0 * Math.PI / 180.0), 6.0 * Math.Cos(12.0 * Math.PI / 180.0)),
    };
    Assert(JadeStaffPolicy.ComputeRazorRangSoftLockAim(0, 0, 0, 1, candsNear, 9.5, 0.866, 18.0, out double ax1, out double az1, out var picked) && picked.EntityRaw == 1,
        "soft-lock engages target at +12 deg / 6m inside +-30 deg cone");
    double deg1 = Math.Atan2(ax1, az1) * (180.0 / Math.PI);
    Assert(NearD(deg1, 12.0, 0.1), "soft-lock aligns cleanly to +12 deg target");

    var candsEdge = new[]
    {
        new RazorRangSoftLockCandidate(2UL, 7.0 * Math.Sin(26.0 * Math.PI / 180.0), 7.0 * Math.Cos(26.0 * Math.PI / 180.0)),
    };
    Assert(JadeStaffPolicy.ComputeRazorRangSoftLockAim(0, 0, 0, 1, candsEdge, 9.5, 0.866, 18.0, out double ax2, out double az2, out _),
        "soft-lock engages target at +26 deg / 7m inside +-30 deg cone");
    double deg2 = Math.Atan2(ax2, az2) * (180.0 / Math.PI);
    Assert(NearD(deg2, 18.0, 0.1), "soft-lock caps max correction strictly to 18 deg");

    var candsOut = new[]
    {
        new RazorRangSoftLockCandidate(3UL, 5.0 * Math.Sin(45.0 * Math.PI / 180.0), 5.0 * Math.Cos(45.0 * Math.PI / 180.0)),
        new RazorRangSoftLockCandidate(4UL, 0.0, 12.0),
    };
    Assert(!JadeStaffPolicy.ComputeRazorRangSoftLockAim(0, 0, 0, 1, candsOut, 9.5, 0.866, 18.0, out double ax3, out double az3, out _) &&
           NearD(ax3, 0.0, 1e-6) && NearD(az3, 1.0, 1e-6),
        "soft-lock ignores targets outside +-30 deg cone or > 9.5m range");
}

// 8. Staff OBB collider axis alignment (+Y -> staff +Z)
{
    static Vec3 RotateVec(Quat q, Vec3 v)
    {
        float tx = 2f * (q.Y * v.Z - q.Z * v.Y);
        float ty = 2f * (q.Z * v.X - q.X * v.Z);
        float tz = 2f * (q.X * v.Y - q.Y * v.X);
        return new Vec3(
            v.X + q.W * tx + (q.Y * tz - q.Z * ty),
            v.Y + q.W * ty + (q.Z * tx - q.X * tz),
            v.Z + q.W * tz + (q.X * ty - q.Y * tx));
    }

    Quat[] samples =
    {
        Quat.Identity,
        new Quat(0f, 0.70710678f, 0f, 0.70710678f),
        new Quat(0.25f, -0.5f, 0.35f, 0.75f).Normalized(),
    };
    for (int i = 0; i < samples.Length; ++i)
    {
        Quat aligned = JadeStaffPolicy.AlignStaffColliderRotation(samples[i]);
        Vec3 obbAxis = RotateVec(aligned, new Vec3(0f, 1f, 0f));
        Vec3 staffAxis = RotateVec(samples[i], new Vec3(0f, 0f, 1f));
        Assert(Near(obbAxis.X, staffAxis.X, 1e-4f) &&
               Near(obbAxis.Y, staffAxis.Y, 1e-4f) &&
               Near(obbAxis.Z, staffAxis.Z, 1e-4f),
            $"aligned OBB +Y axis matches staff +Z axis for sample {i}");
    }
}

// 9. Grant & Riposte policy helpers
{
    Assert(JadeStaffPolicy.DefaultStarterGrant == "*", "starter_grant defaults to '*' for immediate offline playtest delivery");
    Assert(JadeStaffPolicy.GrantSettleFrames >= 30 && JadeStaffPolicy.GrantSettleFrames <= 60,
        "GrantSettleFrames delivers within ~1s of world entry (30..60)");
    Assert(JadeStaffPolicy.IsTargetCharacter("HeroA", "heroa"), "grant character match case-insensitive");
    Assert(!JadeStaffPolicy.IsTargetCharacter("", "HeroA"), "empty grant character does not match");
    string csv = JadeStaffPolicy.AddGrant("", "HeroA", JadeStaffPolicy.WeaponGrantKey);
    Assert(JadeStaffPolicy.HasGrant(csv, "heroe", JadeStaffPolicy.WeaponGrantKey) == false, "grant miss on other char");
    Assert(JadeStaffPolicy.HasGrant(csv, "HEROA", JadeStaffPolicy.WeaponGrantKey), "grant hit case-insensitive");
    string deduped = JadeStaffPolicy.AddGrant(csv, "heroe", JadeStaffPolicy.WeaponGrantKey);
    string dedupedAgain = JadeStaffPolicy.AddGrant(deduped, "HEROA", JadeStaffPolicy.WeaponGrantKey);
    Assert(dedupedAgain == deduped, "AddGrant is idempotent (no duplicate character grant entries)");
    Assert(JadeStaffPolicy.ShouldAddBoStaffRiposteFinisher(new[] { JadeStaffPolicy.WeaponClassHalberd }), "adds BoStaff riposte when Halberd present");
    Assert(!JadeStaffPolicy.ShouldAddBoStaffRiposteFinisher(new[] { JadeStaffPolicy.WeaponClassHalberd, JadeStaffPolicy.WeaponClassBoStaff }), "skips duplicate BoStaff riposte");
}

// 10. Full Golden Unique moveset specs, TimeScaleRegions pacing & Hold-to-Charge D2 state machine
{
    var allSpecs = new[]
    {
        JadeStaffPolicy.DefaultB1Spec,
        JadeStaffPolicy.DefaultB2Spec,
        JadeStaffPolicy.DefaultB2124Spec,
        JadeStaffPolicy.DefaultB2124KicksSpec,
        JadeStaffPolicy.DefaultRunShadowKickSpec,
        JadeStaffPolicy.DefaultRollTripSpec,
        JadeStaffPolicy.DefaultQuickstepStrikeSpec,
        JadeStaffPolicy.DefaultChargeD2Spec,
        JadeStaffPolicy.ChargeHoldSpec,
        JadeStaffPolicy.ChargeEarlySpec,
        JadeStaffPolicy.RiposteSpec,
        JadeStaffPolicy.DefaultPlungeSlamSpec,
        JadeStaffPolicy.DefaultParrySpec,
        JadeStaffPolicy.DefaultRazorRang1Spec,
        JadeStaffPolicy.DefaultRazorRang2Spec,
        JadeStaffPolicy.DefaultSpinningBoSpec,
        JadeStaffPolicy.DefaultStaffSlamSpec,
    };
    Assert(allSpecs.Length == 17 && allSpecs.Select(s => s.ActionGuid).Append(JadeStaffPolicy.ActionRunFlowerGuid)
        .OrderBy(g => g).SequenceEqual(JadeStaffPolicy.AllCustomActionGuids.OrderBy(g => g)), "17 base specs plus Studio-only run continuation");
    foreach (var s in allSpecs)
    {
        Assert(s.StartupFrames + s.ActiveFrames + s.RecoveryFrames == s.TotalFrames,
            $"segments sum to TotalFrames for {s.ClipId}");
        var feel = JadeStaffPolicy.GetMoveFeelSpec(s.ActionGuid);
        Assert(feel.CombatSpeedScale >= JadeStaffPolicy.MinCombatSpeedScale &&
               feel.CombatSpeedScale <= JadeStaffPolicy.MaxCombatSpeedScale,
            $"valid CombatSpeedScale for {s.ClipId}");
        var regions = JadeStaffPolicy.ResolveTimeScaleRegions(s, feel, 1.0);
        if (s.ActionGuid == JadeStaffPolicy.ActionChargeHoldGuid)
            Assert(regions.Length == 1 && regions[0].BaseLine == 1 && regions[0].EndFrame == s.TotalFrames, "steady hold clock");
        else Assert(regions.Length >= 3, $"high-contrast multi-region TimeScaleRegions (>=3) for {s.ClipId}");
        Assert(JadeStaffPolicy.ShouldClearSegmentsForTimeScaleRegions(regions),
            $"TimeScaleRegions requires clearing Segments on {s.ClipId} so ActionSystem honors ActionCtx.SpeedScalar");
        if (s.ActionGuid == JadeStaffPolicy.ActionJadeB2Guid)
        {
            Assert(regions.Length == 5 &&
                   regions[0].StartFrame == 0 &&
                   regions[0].EndFrame == JadeStaffPolicy.ChargeHoldBranchFrame &&
                   NearD(regions[0].BaseLine, JadeStaffPolicy.ChargeWindupBaseTimeScale, 1e-4) &&
                   regions[0].BaseLine <= JadeStaffPolicy.ChargeWindupMaxTimeScale &&
                   regions[1].BaseLine >= 1.45,
                "B2 uses 5-region nonlinear TimeScale (0.78x f0..f11 windup <=0.85x + 1.48x explosive strike + follow-through)");
            var fastRegions = JadeStaffPolicy.ResolveTimeScaleRegions(s, feel, 1.50);
            Assert(fastRegions.Length == 5 &&
                   fastRegions[0].BaseLine <= JadeStaffPolicy.ChargeWindupMaxTimeScale &&
                   fastRegions[0].BaseLine <= 0.85 + 1e-6 &&
                   fastRegions[1].BaseLine <= JadeStaffPolicy.MaxCombatSpeedScale + 1e-6,
                "B2 windup stays <=0.85x and strike <=1.75x even at max attack_speed_scale=1.50");
            var slowRegions = JadeStaffPolicy.ResolveTimeScaleRegions(s, feel, 0.75);
            Assert(slowRegions.Length == 5 &&
                   slowRegions[0].BaseLine >= JadeStaffPolicy.ChargeWindupMinTimeScale - 1e-6,
                "B2 windup stays >=0.70x at min attack_speed_scale=0.75");
        }
        else if (s.ActionGuid == JadeStaffPolicy.ActionRazorRang1Guid || s.ActionGuid == JadeStaffPolicy.ActionRazorRang2Guid)
        {
            var fastRr = JadeStaffPolicy.ResolveTimeScaleRegions(s, feel, 1.50);
            Assert(NearD(regions[1].BaseLine, 1.00, 1e-6) && NearD(fastRr[1].BaseLine, 1.00, 1e-6),
                $"Razor-Rang orbit window stays locked at 1.00x even at 1.50x attack_speed_scale ({s.ClipId})");
        }
        else if (s.ActionGuid == JadeStaffPolicy.ActionParryGuid)
        {
            var fastParry = JadeStaffPolicy.ResolveTimeScaleRegions(s, feel, 1.50);
            Assert(regions[1].StartFrame == 6 && regions[1].EndFrame == 18 &&
                   NearD(regions[1].BaseLine, 1.00, 1e-6) && NearD(fastParry[1].BaseLine, 1.00, 1e-6),
                "Parry active window (f6..18) stays locked at 1.00x");
        }

        // Verify multi-peak steering curve keys are monotonically increasing and non-empty
        var steerKeys = JadeStaffPolicy.BuildMultiPeakSteeringKeys(feel.SteeringWindows, s.TotalFrames, s.StartupFrames);
        Assert(steerKeys.Length >= 3 && steerKeys[0].Frame == 0 && steerKeys[^1].Frame == s.TotalFrames,
            $"multi-peak steering curve spans 0..{s.TotalFrames} for {s.ClipId}");
        for (int k = 1; k < steerKeys.Length; ++k)
            Assert(steerKeys[k].Frame > steerKeys[k - 1].Frame, $"steering curve frames strictly increasing for {s.ClipId}");
    }

    // Verify 2.88m halberd-calibrated staff collider bounds, focus ladder (30/25/40/50), balance threshold, Sturdy windows & damage budget
    Assert(!JadeStaffPolicy.ShouldClearSegmentsForTimeScaleRegions(null) &&
           !JadeStaffPolicy.ShouldClearSegmentsForTimeScaleRegions(Array.Empty<JadeTimeScaleRegionSpec>()),
        "ShouldClearSegmentsForTimeScaleRegions returns false when no regions are configured");
    Assert(NearD(JadeStaffPolicy.StaffColliderExtentX, 0.26, 1e-6) &&
           NearD(JadeStaffPolicy.StaffColliderExtentY, 1.42, 1e-6) &&
           NearD(JadeStaffPolicy.StaffColliderExtentZ, 0.26, 1e-6) &&
           NearD(JadeStaffPolicy.FootColliderRadius, 0.45, 1e-6) &&
           JadeStaffPolicy.WeaponColliderTypeSphere == 1,
        "2.88m staff collider extents == (0.26, 1.42, 0.26) and Foot Sphere radius == 0.45m (type=1)");
    Assert(JadeStaffPolicy.SectionImmunitySturdy == 45 &&
           JadeStaffPolicy.SeismicCrushCascadeGuid == 4114976018804110809L &&
           NearD(JadeStaffPolicy.BoStaffBalanceRepairRatioThreshold, 0.95, 1e-6) &&
           NearD(JadeStaffPolicy.MaxCombatSpeedScale, 1.75, 1e-6),
        "Sturdy(45), SeismicCrushCascadeGuid, 0.95 balance repair ratio, and 1.75 MaxCombatSpeedScale verified");
    Assert(JadeStaffPolicy.DefaultFocusCost == 30 &&
           JadeStaffPolicy.ComputeSecondThrowFocusCost(30) == 25 &&
           JadeStaffPolicy.DefaultSpinningBoFocusCost == 40 &&
           JadeStaffPolicy.DefaultStaffSlamFocusCost == 50,
        "Focus ladder verified: RazorRang1=30, RazorRang2=25 (total 55), SpinningBo=40, StaffSlam=50");
    Assert(JadeStaffPolicy.DefaultB1Spec.TotalFrames == 87 &&
           JadeStaffPolicy.DefaultB2Spec.TotalFrames == 96 &&
           JadeStaffPolicy.DefaultB2124Spec.TotalFrames == 136 &&
           JadeStaffPolicy.DefaultB2124KicksSpec.TotalFrames == 87 &&
           JadeStaffPolicy.DefaultChargeD2Spec.TotalFrames == 40 &&
           JadeStaffPolicy.ChargeEarlySpec.TotalFrames == 40 &&
           JadeStaffPolicy.ChargeHoldSpec.TotalFrames == 54 &&
           JadeStaffPolicy.RiposteSpec.TotalFrames == 54 &&
           JadeStaffPolicy.DefaultRunShadowKickSpec.TotalFrames == 74 &&
           JadeStaffPolicy.DefaultRollTripSpec.TotalFrames == 68 &&
           JadeStaffPolicy.DefaultQuickstepStrikeSpec.TotalFrames == 60 &&
           JadeStaffPolicy.DefaultParrySpec.TotalFrames == 84 &&
           JadeStaffPolicy.DefaultSpinningBoSpec.TotalFrames == 86 &&
           JadeStaffPolicy.DefaultStaffSlamSpec.TotalFrames == 76 &&
           JadeStaffPolicy.DefaultPlungeSlamSpec.TotalFrames == 76 &&
           JadeStaffPolicy.DefaultRazorRang1Spec.TotalFrames == 72 &&
           JadeStaffPolicy.DefaultRazorRang2Spec.TotalFrames == 72,
        "all 17 specs match the playable cuts");
    Assert(NearD(JadeStaffPolicy.DefaultB2Spec.HitWindows.Sum(h => 1.0 + h.DamageCompoundingMod), 2.08, 1e-4) &&
           NearD(JadeStaffPolicy.DefaultB2124Spec.HitWindows.Sum(h => 1.0 + h.DamageCompoundingMod), 3.00, 1e-4) &&
           NearD(JadeStaffPolicy.DefaultB2124Spec.HitWindows.Take(2).Sum(h => 1.0 + h.DamageCompoundingMod), 1.17, 1e-4) &&
           NearD(JadeStaffPolicy.DefaultB2124KicksSpec.HitWindows.Sum(h => 1.0 + h.DamageCompoundingMod), 1.83, 1e-4) &&
           NearD(JadeStaffPolicy.DefaultSpinningBoSpec.HitWindows.Sum(h => 1.0 + h.DamageCompoundingMod), 2.45, 1e-4) &&
           NearD(JadeStaffPolicy.DefaultStaffSlamSpec.HitWindows.Sum(h => 1.0 + h.DamageCompoundingMod), 2.00, 1e-4) &&
           NearD(JadeStaffPolicy.DefaultPlungeSlamSpec.HitWindows.Sum(h => 1.0 + h.DamageCompoundingMod), 1.50, 1e-4) &&
           NearD(1.0 + JadeStaffPolicy.RazorRangDamageCompoundingMod, 0.78, 1e-4),
        "re-calibrated total damage multipliers match Halberd-parity budget (Spin 1.17 + Kicks 1.83 = 3.00)");
    Assert(JadeStaffPolicy.GetMoveFeelSpec(JadeStaffPolicy.ActionChargeD2Guid).SturdyWindow == null &&
           JadeStaffPolicy.GetMoveFeelSpec(JadeStaffPolicy.ActionChargeEarlyGuid).SturdyWindow == null &&
           JadeStaffPolicy.GetMoveFeelSpec(JadeStaffPolicy.ActionRunShadowKickGuid).SturdyWindow == null &&
           JadeStaffPolicy.GetMoveFeelSpec(JadeStaffPolicy.ActionPlungeSlamGuid).SturdyWindow == null &&
           JadeStaffPolicy.GetMoveFeelSpec(JadeStaffPolicy.ActionRuneSpinningBoGuid).SturdyWindow == new JadeSturdyWindowSpec(10, 43, 15.0) &&
           JadeStaffPolicy.GetMoveFeelSpec(JadeStaffPolicy.ActionRuneStaffSlamGuid).SturdyWindow == new JadeSturdyWindowSpec(10, 23, 30.0),
        "SturdyWindow hyper-armor is restricted strictly to Focus-spending Rune Specials");
    foreach (long mvGuid in new[]
             {
                 JadeStaffPolicy.ActionJadeB1Guid, JadeStaffPolicy.ActionJadeB2Guid,
                 JadeStaffPolicy.ActionJadeB2124Guid, JadeStaffPolicy.ActionJadeB2124KicksGuid,
                 JadeStaffPolicy.ActionRollTripGuid, JadeStaffPolicy.ActionQuickstepStrikeGuid,
                 JadeStaffPolicy.ActionRunShadowKickGuid, JadeStaffPolicy.ActionChargeD2Guid,
                 JadeStaffPolicy.ActionRiposteGuid, JadeStaffPolicy.ActionPlungeSlamGuid,
             })
    {
        Assert(JadeStaffPolicy.TryGetDefaultMovementSpec(mvGuid, out var mv) && !mv.UseLinearRootMotionStretch && !mv.DisableOptimalDistance,
            $"TryGetDefaultMovementSpec resolves Bible-aligned movement for 0x{mvGuid:X}");
    }
    Assert(JadeStaffPolicy.TryGetDefaultMovementSpec(JadeStaffPolicy.ActionRollTripGuid, out var rollMv) && NearD(rollMv.OptimalDistanceToTarget, 0.50, 1e-6) &&
           JadeStaffPolicy.TryGetDefaultMovementSpec(JadeStaffPolicy.ActionQuickstepStrikeGuid, out var qsMv) && NearD(qsMv.OptimalDistanceToTarget, 0.50, 1e-6) &&
           JadeStaffPolicy.TryGetDefaultMovementSpec(JadeStaffPolicy.ActionPlungeSlamGuid, out var plungeMv) && NearD(plungeMv.OptimalDistanceToTarget, 1.00, 1e-6),
        "Mobility (0.50m) and plunge (1.00m) OptDist match Bible tiers");
    foreach (var spec in new[]
             {
                 JadeStaffPolicy.DefaultRollTripSpec, JadeStaffPolicy.DefaultQuickstepStrikeSpec,
                 JadeStaffPolicy.DefaultRunShadowKickSpec, JadeStaffPolicy.DefaultChargeD2Spec,
                 JadeStaffPolicy.RiposteSpec, JadeStaffPolicy.DefaultPlungeSlamSpec, JadeStaffPolicy.DefaultParrySpec,
             })
    {
        Assert(spec.InterruptActionFrame - spec.NextAttackStartFrame >= 6,
            $"Cancel hierarchy preserves >=6F commitment gap before dodge on {spec.ClipId}");
    }
    Assert(NearD(JadeStaffPolicy.ChargeWindupBaseTimeScale, 0.78, 1e-6) &&
           NearD(JadeStaffPolicy.ChargeWindupMaxTimeScale, 0.85, 1e-6) &&
           NearD(JadeStaffPolicy.ChargeHoldMinActionSeconds, 0.15, 1e-6),
        "Charge D2 gamepad anti-misfire constants (0.78x base, <=0.85x cap, 0.15s min hold)");
    Assert(JadeStaffPolicy.DefaultEnableCustomWwiseAudio, "native Wwise audio defaults enabled");
    Assert(JadeStaffPolicy.GetMoveFeelSpec(JadeStaffPolicy.ActionChargeD2Guid).IsChargedAttack, "Charge D2 marked IsChargedAttack");
    CombatTests.Run(Assert);
    ChargeGripTests.Run(Assert);
    Assert(JadeStaffPolicy.ChargeHoldSpec.StaminaCost == JadeStaffPolicy.ChargeD2IncrementalStaminaCost &&
           JadeStaffPolicy.DefaultB1Spec.StaminaCost + JadeStaffPolicy.ChargeHoldSpec.StaminaCost == 24 &&
           JadeStaffPolicy.DefaultB2Spec.StaminaCost + JadeStaffPolicy.ChargeHoldSpec.StaminaCost == 26 &&
           JadeStaffPolicy.DefaultChargeD2Spec.StaminaCost == 0 && JadeStaffPolicy.ChargeEarlySpec.StaminaCost == 0,
        "Charge D2 uses incremental stamina delta (12 B1 / 14 B2 + 12 hold = 24 / 26 total, no double drain)");
    Assert(Near(JadeStaffPolicy.ClampAttackSpeedMultiplier(2.5f), 1.50f, 1e-4f), "attack_speed_scale upper clamp 1.50");
    Assert(Near(JadeStaffPolicy.ClampAttackSpeedMultiplier(0.2f), 0.75f, 1e-4f), "attack_speed_scale lower clamp 0.75");
    Assert(Near(JadeStaffPolicy.ClampAttackSpeedMultiplier(float.NaN), 1.0f, 1e-4f), "attack_speed_scale NaN fallback 1.0");

    // Hold-to-Charge D2 state machine (strictly before B2 Hit 1 f12)
    int chBranch = JadeStaffPolicy.ChargeHoldBranchFrame;
    Assert(chBranch < JadeStaffPolicy.DefaultB2Spec.HitWindows[0].StartFrame, "Charge D2 branch precedes B2 Hit 1");

    // Tap attack (held 3 frames) -> KeepNormalAttack
    var chTap = new JadeChargeHoldState();
    JadeChargeHoldOutcome chTapOut = JadeChargeHoldOutcome.Wait;
    for (int f = 0; f <= chBranch + 1; ++f)
    {
        var r = JadeStaffPolicy.StepNormalChargeHold(chTap, 10, JadeStaffPolicy.FrameToRawFP(f), chBranch, isHoldingAttackInput: f < 3);
        if (r != JadeChargeHoldOutcome.Wait) chTapOut = r;
    }
    Assert(chTapOut == JadeChargeHoldOutcome.KeepNormalAttack, "light tap stays on normal B2 attack");

    // Continuous hold across f0..f11 -> BeginCharge exactly once
    var chHold = new JadeChargeHoldState();
    int chTriggers = 0;
    for (int f = 0; f <= chBranch + 3; ++f)
    {
        var r = JadeStaffPolicy.StepNormalChargeHold(chHold, 11, JadeStaffPolicy.FrameToRawFP(f), chBranch, isHoldingAttackInput: true);
        if (r == JadeChargeHoldOutcome.BeginCharge) ++chTriggers;
    }
    Assert(chTriggers == 1, "continuous hold enters the preparation exactly once");

    // 30Hz + 1.5x attack speed hold -> still triggers Charge D2
    var chFast = new JadeChargeHoldState();
    int chFastTriggers = 0;
    for (int tick = 0; tick <= 6; ++tick)
    {
        double sec = tick * (1.0 / 30.0) * 1.5;
        var r = JadeStaffPolicy.StepNormalChargeHold(chFast, 12, JadeStaffPolicy.SecondsToRawFP(sec), chBranch, isHoldingAttackInput: true);
        if (r == JadeChargeHoldOutcome.BeginCharge) ++chFastTriggers;
    }
    Assert(chFastTriggers == 1, "30Hz + 1.5x attack speed hold triggers Charge D2 reliably");

    // Mid-windup release then re-press -> KeepNormalAttack
    var chRelease = new JadeChargeHoldState();
    JadeChargeHoldOutcome chRelOut = JadeChargeHoldOutcome.Wait;
    for (int f = 0; f <= chBranch + 1; ++f)
    {
        bool holding = f < 5 || f >= 9;
        var r = JadeStaffPolicy.StepNormalChargeHold(chRelease, 13, JadeStaffPolicy.FrameToRawFP(f), chBranch, holding);
        if (r != JadeChargeHoldOutcome.Wait) chRelOut = r;
    }
    Assert(chRelOut == JadeChargeHoldOutcome.KeepNormalAttack, "mid-windup release blocks Charge D2");

    // Late-start press (f4..f11 = 0.117s < 0.15s min hold) -> KeepNormalAttack (gamepad anti-misfire)
    var chLate = new JadeChargeHoldState();
    JadeChargeHoldOutcome chLateOut = JadeChargeHoldOutcome.Wait;
    for (int f = 4; f <= chBranch + 1; ++f)
    {
        var r = JadeStaffPolicy.StepNormalChargeHold(chLate, 14, JadeStaffPolicy.FrameToRawFP(f), chBranch, isHoldingAttackInput: true);
        if (r != JadeChargeHoldOutcome.Wait) chLateOut = r;
    }
    Assert(chLateOut == JadeChargeHoldOutcome.KeepNormalAttack, "late-start hold < 0.15s does not misfire Charge D2");
}

// The rest socket follows the returning wrist. Its angle relative to a fixed
// end pose can cross 180 degrees even when the wrist moves continuously.
{
    static Quat Yaw(float degrees)
    {
        float half = degrees * MathF.PI / 360;
        return new Quat(0, MathF.Sin(half), 0, MathF.Cos(half));
    }
    static float Degrees(Quat a, Quat b) =>
        360f / MathF.PI * MathF.Acos(Math.Clamp(MathF.Abs(a.X*b.X + a.Y*b.Y + a.Z*b.Z + a.W*b.W), 0, 1));
    var end = new WeaponPose6DoF(Vec3.Zero, Quat.Identity, Vec3.One, true);
    var blend = new JadePoseBlend();
    foreach (int hz in new[] { 30, 60, 120 })
    {
        blend.BeginRelease(end, 1f, JadePoseBlend.GripRelease);
        var previous = end;
        float peak = 0;
        int frames = (int)MathF.Ceiling(hz * JadePoseBlend.GripRelease);
        for (int i = 0; i <= frames; i++)
        {
            float weight = blend.ReleaseWeight(i == 0 ? 0 : 1f / hz);
            var socket = end with { LocalRotation = Yaw(50 + 170 * (1 - weight)) };
            var current = blend.ReturnToGrip(socket, end, weight);
            peak = Math.Max(peak, Degrees(previous.LocalRotation, current.LocalRotation));
            previous = current;
        }
        Assert(peak < 1300f / hz, $"Moving grip never flips at 180 degrees ({hz} Hz, peak {peak:F1})");
        Assert(blend.GripSamples == frames + 1 && Near(blend.PeakGripDegrees, peak, 0.1f),
            "Grip diagnostics capture peak rotation over one release");
        Assert(Degrees(previous.LocalRotation, Yaw(220)) < 0.1f, "Release reaches the live socket");

        var snapshot = end with { LocalPosition = new Vec3(1, 2, 3), LocalScale = new Vec3(1, 1, 0.5f) };
        blend.BeginRelease(snapshot, 1, JadePoseBlend.ActionCancelRelease);
        var first = blend.ReturnToGrip(end with { LocalRotation = Yaw(150) }, snapshot, 1);
        Assert(blend.GripSamples == 1 && Near(first.LocalPosition.X, 1) && Near(first.LocalPosition.Z, 3) &&
            Degrees(first.LocalRotation, Quat.Identity) < 0.1f, "Dodge starts from the snapshot without stale grip offsets");
        var a = blend.ReturnToGrip(end with { LocalRotation = Yaw(170) }, snapshot, 0.583f);
        var b = blend.ReturnToGrip(end with { LocalRotation = Yaw(190) }, snapshot, 0.259f);
        Assert(Degrees(a.LocalRotation,b.LocalRotation) < 75 && Near(b.LocalScale.Z, 0.8705f),
            "Quick release stays on one arc when the hand passes 180 degrees and unfolds to normal size");
        var socketEnd = end with { LocalRotation = Yaw(220), LocalPosition = new Vec3(2,1,0) };
        var restored = blend.ReturnToGrip(socketEnd, snapshot, 0);
        Assert(restored.LocalPosition == socketEnd.LocalPosition && restored.LocalScale == Vec3.One &&
            Degrees(restored.LocalRotation, socketEnd.LocalRotation) < 0.1f, "No residual grip translation, rotation or scale");
        blend.BeginRelease(socketEnd, 1, JadePoseBlend.GripRelease);
        blend.ReturnToGrip(end, end, 1);
        Assert(blend.PeakGripDegrees < 0.1f, "First grip sample excludes accumulated motion before the final frame");
    }
}

// The rendered pose, not frame cadence, determines the segment boundary.
{
    var blend = new JadePoseBlend();
    var source = new WeaponPose6DoF(new Vec3(1f, 0f, 0f), Quat.Identity, Vec3.One, true);
    var target = source with { LocalPosition = new Vec3(3f, 0f, 0f) };
    foreach (int fps in new[] { 30, 60, 120 })
    {
        blend.Begin(source);
        Assert(Near(blend.Weight(0), 0), $"f0 retains outgoing pose at {fps}fps");
        float atTwo = 0;
        for (int i = 1; i <= fps / 30; i++)
            atTwo = blend.Weight((float)i / fps);
        Assert(atTwo > 0.2f && atTwo < 0.5f, $"f2 leaves room for charge handoff at {fps}fps");
        Assert(Near(atTwo, blend.Weight(2f / 60)), $"hit stop freezes blend at {fps}fps");
        Assert(Near(blend.Weight(6f / 60), 1), "charge pose complete before f7");
    }
    blend.Begin(source);
    Assert(blend.Weight(4f / 60, JadeStaffPolicy.ActionJadeB2Guid) <= 0.55f,
        "return to B2 has room for a near half-turn after the finisher");
    Assert(Near(blend.Weight(10f / 60, JadeStaffPolicy.ActionJadeB2Guid), 1),
        "return to B2 finishes before the hold branch");
    blend.BlendStaff(target, 0.25f, Quat.Identity);
    Assert(Near(blend.BlendStaff(target, 0.5f, Quat.Identity).LocalPosition.X, 2), "staff and hips share immutable transition source");
    blend.Begin(source);
    Assert(blend.BlendStaff(WeaponPose6DoF.Hidden, 0.25f, Quat.Identity) == WeaponPose6DoF.Hidden, "throw never drags staff toward hidden origin");
    blend.Begin(WeaponPose6DoF.Hidden);
    Assert(blend.BlendStaff(target, 0.5f, Quat.Identity) == target, "returning staff does not grow out of the origin");

    blend.Begin(source);
    Assert(Near(blend.SampleTime(1, 0.1f, 0), 0.1f), "first sample never interpolates across actions");
    float early = blend.SampleTime(2, 0.116f, 0.25f);
    float late = blend.SampleTime(2, 0.116f, 0.75f);
    Assert(early > 0.1f && late > early && late <= 0.116f, "two draws within one simulation tick advance smoothly");
    Assert(Near(blend.SampleTime(3, 0.116f, 0.4f), 0.116f), "frozen action time never extrapolates");
    Assert(Near(blend.SampleTime(2, 0.075f, 0.5f), 0.075f), "prediction correction drops stale interpolation history");
    Assert(Near(blend.SampleTime(3, 0.09f, float.NaN), 0.09f), "invalid interpolation factor uses action time");

    blend.Begin(source);
    float oneFrame = blend.ReleaseWeight(1f / 60);
    Assert(oneFrame > 0.7f && oneFrame < 1f, "one missing action frame fades instead of snapping to idle");
    Assert(blend.ReleaseWeight(0.1f) == 0, "interrupted pose fully returns to native animation");

    // Dual release durations (0.22s idle vs 0.075s action cancel) and startWeight continuity (no pop 0.45 -> 1.0)
    Assert(Near(JadePoseBlend.IdleRelease, 0.22f) && Near(JadePoseBlend.ActionCancelRelease, 0.075f) &&
        Near(JadePoseBlend.NaturalBlendOutSeconds, 0.18f),
        "JadePoseBlend release durations and natural blend-out constants verified");
    blend.BeginRelease(source, startWeight: 0.45f, duration: JadePoseBlend.IdleRelease);
    Assert(blend.Releasing, "BeginRelease marks blend as releasing immediately");
    float idleZero = blend.ReleaseWeight(0f);
    float idleHalf = blend.ReleaseWeight(JadePoseBlend.IdleRelease * 0.5f);
    float idleAfterCancelWindow = blend.ReleaseWeight(0.01f);
    float idleDone = blend.ReleaseWeight(JadePoseBlend.IdleRelease);
    Assert(Near(idleZero, 0.45f) && idleHalf < 0.45f && Near(idleHalf, 0.225f) &&
        idleAfterCancelWindow > 0.15f && Near(idleDone, 0f),
        "idle release preserves startWeight=0.45 continuity without popping to 1.0 and eases over 0.22s");

    blend.BeginRelease(source, startWeight: 1f, duration: JadePoseBlend.IdleRelease);
    float idleAt75ms = blend.ReleaseWeight(JadePoseBlend.ActionCancelRelease);
    blend.BeginRelease(source, startWeight: 1f, duration: JadePoseBlend.ActionCancelRelease);
    float cancelAt75ms = blend.ReleaseWeight(JadePoseBlend.ActionCancelRelease);
    Assert(idleAt75ms > 0.5f && Near(cancelAt75ms, 0f),
        "idle release (0.22s) stays smooth past 75ms while dodge/action cancel (0.075s) completes snappily");

    // Playable actions finish at full weight before grip return; ChargeHold and fallback specs keep bounded pre-fade
    float kicksBlendOut = JadePoseBlend.ComputeBlendOutSeconds(JadeStaffPolicy.DefaultB2124KicksSpec, 87f / 60f, 60f);
    float d2BlendOut = JadePoseBlend.ComputeBlendOutSeconds(JadeStaffPolicy.DefaultChargeD2Spec, 40f / 60f, 60f);
    float runKickBlendOut = JadePoseBlend.ComputeBlendOutSeconds(JadeStaffPolicy.DefaultRunShadowKickSpec, 59f / 60f, 60f);
    float b1BlendOut = JadePoseBlend.ComputeBlendOutSeconds(JadeStaffPolicy.DefaultB1Spec, 87f / 60f, 60f);
    float holdBlendOut = JadePoseBlend.ComputeBlendOutSeconds(JadeStaffPolicy.ChargeHoldSpec, 54f / 60f, 60f);
    float fallbackBlendOut = JadePoseBlend.ComputeBlendOutSeconds(null, 1.0f, 60f);
    float shortFallbackBlendOut = JadePoseBlend.ComputeBlendOutSeconds(null, 0.40f, 60f);
    Assert(Near(kicksBlendOut, 0f) && Near(d2BlendOut, 0f) && Near(runKickBlendOut, 0f) && Near(b1BlendOut, 0f) &&
        JadePoseBlend.FinishBeforeFade(JadeStaffPolicy.DefaultChargeD2Spec) &&
        !JadePoseBlend.FinishBeforeFade(JadeStaffPolicy.ChargeHoldSpec) &&
        holdBlendOut < 0.02f && Near(fallbackBlendOut, 0.18f) && Near(shortFallbackBlendOut, 0.10f),
        "FinishBeforeFade eliminates premature pre-blend on playable moves while ChargeHold/null spec stay bounded");

    // Zero-cost melee follow-ups must resolve ActionCostType.Unspecified so exhausted AttackStaminaCost cannot block them
    Assert(JadeStaffPolicy.ResolveActionCostType(false, 0, 0) == JadeStaffPolicy.ActionCostTypeUnspecified &&
        JadeStaffPolicy.ResolveActionCostType(false, JadeStaffPolicy.DefaultB1Spec.StaminaCost, 0) == JadeStaffPolicy.ActionCostTypeMeleeAttack &&
        JadeStaffPolicy.ResolveActionCostType(true, 0, JadeStaffPolicy.DefaultRazorRang1Spec.FocusCost) == JadeStaffPolicy.ActionCostTypeSpecial,
        "ResolveActionCostType uses Unspecified for zero-cost follow-ups, MeleeAttack for stamina attacks, Special for runes");

    blend.Begin(source, resumeSeconds: 0.55f);
    Assert(Near(blend.Weight(0.55f), 0), "mid-action resume starts at last rendered pose");
    Assert(blend.Weight(0.58f) > 0 && blend.Weight(0.58f) < 0.5f, "resume advances relative to restored action time");
}

// Visual rebinding must not rewind a running action's audio.
{
    var cursor = new JadeCueCursor();
    long action = JadeStaffPolicy.ActionJadeB2Guid;
    Assert(cursor.Advance(action, 31, 20, out int previous) && previous == -1, "first request starts cue window");
    Assert(!cursor.Advance(action, 31, 50, out previous) && previous == 20, "same request after render gap skips prior cues");
    cursor.Advance(action, 31, 40, out _);
    Assert(!cursor.Advance(action, 31, 49, out previous) && previous == 50, "rollback does not replay crossed cues");
    Assert(cursor.Advance(action, 32, 1, out previous) && previous == -1, "repeat action with new request can play again");
    Assert(cursor.Advance(JadeStaffPolicy.ActionChargeD2Guid, 32, 0, out previous) && previous == -1,
        "different action on same request has a fresh cue window");
}

// Isolated roll flips in a staff track must not smear ordinary fast spins.
{
    Quat Turn(float degrees) => new(0, 0, MathF.Sin(degrees * MathF.PI / 360), MathF.Cos(degrees * MathF.PI / 360));
    var pose = new WeaponPose6DoF(Vec3.One, Turn(0), Vec3.One, true);
    var blend = new JadePoseBlend();
    blend.Begin(pose);
    var before = blend.BlendStaff(pose with { LocalRotation = Turn(179) }, 0.35f, Quat.Identity);
    var after = blend.BlendStaff(pose with { LocalRotation = Turn(181) }, 0.65f, before.LocalRotation);
    Assert(after.LocalRotation.Z > 0.8f && after.LocalRotation.W > 0.4f, "moving target crosses 180 degrees without reversing the handoff");
    var negated = JadePoseBlend.BlendRotation(Turn(0), Turn(-179), before.LocalRotation, 0.65f);
    Assert(Near(negated.Z, after.LocalRotation.Z), "joint handoff is invariant to quaternion sign");
    var track = new[] { 0, 0, 174, 174 }.Select(d =>
        new WeaponPose6DoF(Vec3.One, Turn(d), Vec3.One, true)).ToArray();
    Quat At(float frame) => JadePoseBlend.StaffRotation(track, frame);
    Assert(At(1).Z > 0.2f && At(2).W > 0.2f, "isolated roll flip is spread across adjacent samples");
    Assert(Near(At(1.5f).Z, Turn(87).Z), "flip midpoint stays centered on the authored key");
    Assert(At(0) == Quat.Identity && Near(At(3).Z, Turn(174).Z), "clip endpoints remain authored");
    Assert(track[1].LocalRotation == Quat.Identity, "render filter does not rewrite the simulation track");
    track[0] = WeaponPose6DoF.Hidden;
    Assert(At(1) == Quat.Identity, "no correction across visibility boundaries");
    track[0] = track[1] with { LocalRotation = Turn(-90) };
    track[2] = track[1] with { LocalRotation = Turn(90) };
    Assert(At(1) == Quat.Identity && Near(At(2).Z, Turn(90).Z), "sustained fast rotation is not a discontinuity");
    track[0] = track[1] with { LocalRotation = Turn(-13) };
    track[2] = track[1] with { LocalRotation = Turn(124) };
    track[3] = track[1] with { LocalRotation = Turn(172) };
    Assert(At(1).Z > 0.2f, "a 124 degree roll spike followed by a 48 degree step is eased");
}

// Render the same RGBA buffers that the plugin uploads. A readable glyph needs
// a dark stone, open corners and a different silhouette even in a 32 px slot.
{
    var silhouettes = new List<bool[]>();
    foreach (var rune in JadeStaffPolicy.AllRuneDescriptors)
    {
        byte[]? rgba = JadeRuneArt.Render(rune.IconVfxKey);
        Assert(rgba?.Length == 256 * 256 * 4, $"slot {rune.SlotIndex} has its own rune stone");
        if (rgba == null) continue;
        int opaque = 0, clipped = 0;
        int[] light = new int[32 * 32];
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
        {
            int i = (y * 256 + x) * 4;
            if (rgba[i + 3] == 0) continue;
            if (x < 3 || x > 252 || y < 3 || y > 252) clipped++;
            if (rgba[i + 3] > 230) opaque++;
            if (rgba[i] > 165 && rgba[i + 1] > 150) light[(y / 8) * 32 + x / 8]++;
        }
        Assert(opaque > 23000 && opaque < 44000 && clipped == 0, $"slot {rune.SlotIndex} unclipped stone with transparent margins");
        var glyph = light.Select(n => n >= 22).ToArray();
        Assert(glyph.Count(b => b) > 45, $"slot {rune.SlotIndex} glyph survives at 32px");
        foreach (var other in silhouettes)
            Assert(glyph.Zip(other, (a,b) => a != b).Count(b => b) > 55, "rune silhouettes distinguishable at 32px");
        silhouettes.Add(glyph);
    }
    Assert(JadeRuneArt.Render("missing") == null, "unknown rune never falls through to the first icon");
}

StudioComboTests.Run(Assert, AssertThrows<InvalidDataException>);
EmeraldTests.Run(Assert);
ParticleBufferTests.Run(Assert, AssertThrows<InvalidOperationException>, AssertThrows<ArgumentOutOfRangeException>);
RazorRangFlightTests.Run(Assert);
LiveTuningTests.Run(Assert);
ComboChainTraceTests.Run(Assert);
Console.WriteLine($"JadeStaffTests: passed={passed} failed={failed}");
return failed == 0 ? 0 : 1;
