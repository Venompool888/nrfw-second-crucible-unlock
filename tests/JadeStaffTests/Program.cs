#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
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
        Normals = new[]
        {
            new Vec3(0f, 1f, 0f),
            new Vec3(0f, 1f, 0f),
            new Vec3(0f, 0f, 1f),
            new Vec3(0f, 0f, -1f),
        },
        Tangents = new[]
        {
            new Vec4(1f, 0f, 0f, 1f),
            new Vec4(1f, 0f, 0f, 1f),
            new Vec4(1f, 0f, 0f, -1f),
            new Vec4(1f, 0f, 0f, -1f),
        },
        Uv0 = new[]
        {
            new Vec2(0f, 0f),
            new Vec2(1f, 0f),
            new Vec2(0.5f, 1f),
            new Vec2(0.5f, 0.5f),
        },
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

    // Corrupt magic & trailing bytes must fail
    byte[] raw = ms.ToArray();
    raw[0] ^= 0xFF;
    AssertThrows<InvalidDataException>(() => JadeMeshFormat.Read(new MemoryStream(raw)), "jmesh rejects bad magic");

    byte[] withTrail = new byte[ms.Length + 1];
    Buffer.BlockCopy(ms.ToArray(), 0, withTrail, 0, (int)ms.Length);
    AssertThrows<InvalidDataException>(() => JadeMeshFormat.Read(new MemoryStream(withTrail)), "jmesh rejects trailing byte");

    // Out-of-range index must fail on write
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
        HipsLocalPosition = new[]
        {
            new Vec3(0f, 0.95f, 0f),
            new Vec3(0f, 0.90f, 0.10f),
            new Vec3(0f, 0.92f, 0.20f),
        },
        BoneLocalRotations = new[]
        {
            Quat.Identity, Quat.Identity,
            new Quat(0f, MathF.Sin(0.25f), 0f, MathF.Cos(0.25f)), new Quat(MathF.Sin(0.5f), 0f, 0f, MathF.Cos(0.5f)),
            new Quat(0f, MathF.Sin(0.5f), 0f, MathF.Cos(0.5f)), new Quat(MathF.Sin(1.0f), 0f, 0f, MathF.Cos(1.0f)),
        },
        RootPosition = new[]
        {
            new Vec3(0f, 0f, 0f),
            new Vec3(0f, 0f, 0.2f),
            new Vec3(0f, 0f, 0.4f),
        },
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

    var pose = new Quat[roundTrip.BoneNames.Length];
    roundTrip.Sample(0.5f / 60f, pose, out Vec3 hips, out Vec3 rootPos, out float rootYaw, out WeaponPose6DoF wp);
    Assert(Near(hips.Z, 0.05f), "jmotion sample hips lerp");
    Assert(Near(rootPos.Z, 0.10f) && Near(rootYaw, 5f), "jmotion sample root motion lerp");
    Assert(Near(wp.LocalPosition.X, 0.25f) && wp.Visible, "jmotion sample weapon 6DoF");
    Assert(Near(pose[0].LengthSquared, 1f, 1e-3f), "jmotion sample unit quaternion");

    // Duplicate bone name must fail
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
                Staff = new JadeModelAssetRef
                {
                    MeshPath = "skins/classic/staff.jmesh",
                    Scale = 1f,
                    Materials = new Dictionary<string, JadeMaterialTextures>
                    {
                        ["staff_body"] = new JadeMaterialTextures
                        {
                            BaseColor = "skins/classic/staff_color.png",
                            Normal = "skins/classic/staff_normal.png",
                        },
                    },
                },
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

// 4. Asset directory resolution priority & policy checks
{
    var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Path.Combine("game", "UserData", "JadeStaff"),
        Path.Combine("local", "NRFW", "JadeStaffAssets"),
        "overrideDir",
    };

    string? r1 = JadeAssetPathResolver.ResolveAssetDirectory("overrideDir", "game", "local", existing.Contains);
    string? r2 = JadeAssetPathResolver.ResolveAssetDirectory("", "game", "local", existing.Contains);
    existing.Remove(Path.Combine("game", "UserData", "JadeStaff"));
    string? r3 = JadeAssetPathResolver.ResolveAssetDirectory("", "game", "local", existing.Contains);
    existing.Clear();
    string? r4 = JadeAssetPathResolver.ResolveAssetDirectory("", "game", "local", existing.Contains);

    Assert(r1 == "overrideDir", "asset resolver prioritizes explicit override");
    Assert(r2 == Path.Combine("game", "UserData", "JadeStaff"), "asset resolver prioritizes GameDir/UserData/JadeStaff");
    Assert(r3 == Path.Combine("local", "NRFW", "JadeStaffAssets"), "asset resolver falls back to LOCALAPPDATA");
    Assert(r4 == null, "asset resolver returns null when missing");

    Assert(JadeStaffPolicy.NormalizeSkinKey("EMISSIVE") == "emissive", "skin normalization emissive");
    Assert(JadeStaffPolicy.NormalizeSkinKey("classic") == "classic", "skin normalization classic");
    Assert(JadeStaffPolicy.NormalizeSkinKey("other") == "classic", "skin normalization fallback");

    // Verify DynamicExplicit GUID subspace has top two bits set and is disjoint from T015/T049/T059
    long g0 = JadeStaffPolicy.DynamicGuid(0, 1);
    Assert((unchecked((ulong)g0) & 0xC000000000000000UL) == 0xC000000000000000UL, "DynamicExplicit high bits set");
    Assert(JadeStaffPolicy.GuidSubspaceBase != 0x0000543031350000UL &&
           JadeStaffPolicy.GuidSubspaceBase != 0x0000543034390000UL &&
           JadeStaffPolicy.GuidSubspaceBase != 0x0000543035390000UL, "GUID subspace disjoint from existing plugins");
}

Console.WriteLine($"JadeStaffTests: passed={passed} failed={failed}");
return failed == 0 ? 0 : 1;
