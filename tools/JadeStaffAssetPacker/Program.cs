#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using JadeStaffAssetPacker;
using NRFWJadeStaff;

return Run(args);

static int Run(string[] args)
{
    if (args.Length == 0 || args[0] is "-h" or "--help")
    {
        PrintUsage();
        return 0;
    }

    try
    {
        if (args[0] == "--validate" && args.Length >= 2)
            return ValidatePackage(Path.GetFullPath(args[1]));

        if (args[0] == "--pack")
            return PackAssets(args);

        Console.Error.WriteLine("Unknown command: " + args[0]);
        PrintUsage();
        return 2;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine("ERROR: " + ex.Message);
        Console.Error.WriteLine(ex.StackTrace);
        return 1;
    }
}

static void PrintUsage()
{
    Console.WriteLine("JadeStaffAssetPacker (T-190 offline external asset packager)");
    Console.WriteLine("  --pack --mk11-game-dir <dir> --mk11-archive-dir <dir> --cerim-bindings <file> --out <dir> [--tex-max-res 1024]");
    Console.WriteLine("  --validate <package-dir>");
}

static string RequireArg(Dictionary<string, string> map, string key)
{
    if (!map.TryGetValue(key, out string? val) || string.IsNullOrWhiteSpace(val))
        throw new ArgumentException($"Missing required option --{key}");
    return Path.GetFullPath(val);
}

static int PackAssets(string[] args)
{
    var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (int i = 1; i < args.Length; i++)
    {
        if (args[i].StartsWith("--", StringComparison.Ordinal) && i + 1 < args.Length)
        {
            opts[args[i][2..]] = args[i + 1];
            i++;
        }
    }

    string mk11GameDir = RequireArg(opts, "mk11-game-dir");
    string mk11ArchiveDir = RequireArg(opts, "mk11-archive-dir");
    string cerimBindingsPath = RequireArg(opts, "cerim-bindings");
    string outDir = RequireArg(opts, "out");
    int maxTexRes = opts.TryGetValue("tex-max-res", out string? resStr) && int.TryParse(resStr, out int parsedRes)
        ? Math.Clamp(parsedRes, 256, 2048)
        : 1024;

    string oodlePath = Path.Combine(mk11GameDir, "Binaries", "Retail", "oo2core_5_win64.dll");
    string gearXxxPath = Path.Combine(mk11GameDir, "Asset", "GEARASSETS_JAD_ScriptAssets.xxx");
    string gearPsfPath = Path.Combine(mk11GameDir, "Asset", "GEARASSETS_JAD_ScriptAssets.psf");
    string charXxxPath = Path.Combine(mk11GameDir, "Asset", "CHAR_JAD_ScriptAssets.xxx");

    string webPublicDir = Path.Combine(mk11ArchiveDir, "web", "public");
    string surfacesRoot = Path.Combine(webPublicDir, "surfaces");
    string surfacesIndexPath = Path.Combine(surfacesRoot, "JAD", "index.json");
    string jadeSkinGlbPath = Path.Combine(webPublicDir, "assets", "JAD", "meshes", "JAD_SKIN_A.glb");
    string vfxDir = Path.Combine(webPublicDir, "assets", "JAD", "vfx");

    Console.WriteLine("[Pack] Initializing Oodle and loading source packages...");
    Mk11Oodle.Init(oodlePath);
    var gearPkg = new Mk11Package(gearXxxPath);
    using var gearPsf = new Mk11PsfArchive(gearPkg, gearPsfPath);
    var charPkg = new Mk11Package(charXxxPath);
    var surfaceIndex = new Mk11SurfaceIndex(surfacesIndexPath);
    var glaiveSpinClip = Mk11AnimDecoder.Decode(charPkg, "Glaive_Spin_JAD_Glaive_A");

    Directory.CreateDirectory(outDir);

    var manifest = new JadeAssetManifest
    {
        SchemaVersion = JadeAssetManifest.CurrentSchemaVersion,
        DefaultSkin = "classic",
    };

    var skinSpecs = new[]
    {
        (Id: "classic", Zh: "经典翡翠（原版长棍与回旋刃）", En: "Classic Jade (Original Staff & Razor-Rang)",
         StaffMesh: "JAD_GEAR_C_005", GlaiveMesh: "JAD_GEAR_B_001", BoostEmissive: false),
        (Id: "emissive", Zh: "流光翡翠（高模金属自发光）", En: "Emissive Jade (High-Poly Metal Glow)",
         StaffMesh: "JAD_GEAR_C_007", GlaiveMesh: "JAD_GEAR_B_006", BoostEmissive: true),
    };

    foreach (var spec in skinSpecs)
    {
        Console.WriteLine($"[Pack] Skin '{spec.Id}': Staff={spec.StaffMesh}, Glaive={spec.GlaiveMesh}...");

        var staffRef = PackWeaponModel(
            gearPkg, gearPsf, surfaceIndex, surfacesRoot, outDir,
            spec.Id, "staff", spec.StaffMesh, isGlaive: false, glaiveSpinClip,
            maxTexRes, spec.BoostEmissive, out var staffMesh, out var staffTextures);

        var glaiveRef = PackWeaponModel(
            gearPkg, gearPsf, surfaceIndex, surfacesRoot, outDir,
            spec.Id, "glaive", spec.GlaiveMesh, isGlaive: true, glaiveSpinClip,
            maxTexRes, spec.BoostEmissive, out var glaiveMesh, out var glaiveTextures);

        string weaponIconRel = $"icons/{spec.Id}/weapon_icon.png";
        string runeIconRel = $"icons/{spec.Id}/rune_icon.png";
        byte[] weaponIconRgba = JadeIconRenderer.RenderIcon(staffMesh, staffTextures, isStaff: true, emissiveStyle: spec.BoostEmissive);
        byte[] runeIconRgba = JadeIconRenderer.RenderIcon(glaiveMesh, glaiveTextures, isStaff: false, emissiveStyle: spec.BoostEmissive);
        Mk11PngWriter.WriteRgbaFile(Path.Combine(outDir, weaponIconRel), weaponIconRgba, 256, 256);
        Mk11PngWriter.WriteRgbaFile(Path.Combine(outDir, runeIconRel), runeIconRgba, 256, 256);

        manifest.Skins[spec.Id] = new JadeSkinManifest
        {
            Id = spec.Id,
            DisplayNameZh = spec.Zh,
            DisplayNameEn = spec.En,
            Staff = staffRef,
            Glaive = glaiveRef,
            WeaponIcon = weaponIconRel,
            RuneIcon = runeIconRel,
        };
    }

    // Copy VFX trail textures
    var vfxCopies = new[]
    {
        (Key: "staff_trail", Src: "JAD_WeaponTrail_Pmsk.png", Rel: "vfx/staff_trail.png"),
        (Key: "glaive_trail", Src: "JAD_GlaiveTrailB_Pmsk.png", Rel: "vfx/glaive_trail.png"),
    };
    Directory.CreateDirectory(Path.Combine(outDir, "vfx"));
    foreach (var v in vfxCopies)
    {
        string srcPath = Path.Combine(vfxDir, v.Src);
        if (!File.Exists(srcPath))
            throw new FileNotFoundException("Missing VFX trail texture.", srcPath);
        File.Copy(srcPath, Path.Combine(outDir, v.Rel), overwrite: true);
        manifest.VfxTextures[v.Key] = v.Rel;
    }

    // Retarget 4 core 60Hz motions onto Cerim playerRig
    Console.WriteLine("[Pack] Loading Jade & Cerim rest skeletons for motion retargeting...");
    var jadeRig = RigHierarchy.LoadFromGlb(jadeSkinGlbPath);
    var cerimRig = RigHierarchy.LoadFromCerimBindings(cerimBindingsPath);

    var motionSpecs = new[]
    {
        (Id: "jade_b2", CharAnim: "BackPunch_3", StaffAnim: (string?)"BackPunch_3_Staff",
         StaffVis: true, Events: JadeMotionRetargeter.BuildB2Events()),
        (Id: "jade_b2124", CharAnim: "BackPunch_3_2ndBackKick", StaffAnim: (string?)"BackPunch_3_2ndBackKick_Staff",
         StaffVis: true, Events: JadeMotionRetargeter.BuildB2124Events()),
        (Id: "jade_razorrang_1", CharAnim: "Specialmove_Glaive_Throw", StaffAnim: (string?)null,
         StaffVis: false, Events: JadeMotionRetargeter.BuildRazorRang1Events()),
        (Id: "jade_razorrang_2", CharAnim: "Specialmove_Glaive_Throw_JF_Alt_2", StaffAnim: (string?)null,
         StaffVis: false, Events: JadeMotionRetargeter.BuildRazorRang2Events()),
    };

    foreach (var ms in motionSpecs)
    {
        var charClip = Mk11AnimDecoder.Decode(charPkg, ms.CharAnim);
        var staffClip = ms.StaffAnim != null ? Mk11AnimDecoder.Decode(charPkg, ms.StaffAnim) : null;
        var retargeted = JadeMotionRetargeter.RetargetClip(
            ms.Id, jadeRig, cerimRig, charClip, staffClip, ms.StaffVis, ms.Events);

        string relPath = $"motions/{ms.Id}.jmotion";
        JadeMotionFormat.WriteFile(Path.Combine(outDir, relPath), retargeted);
        manifest.Motions[ms.Id] = new JadeMotionManifestEntry
        {
            Path = relPath,
            FrameCount = retargeted.FrameCount,
            FrameRate = retargeted.FrameRate,
        };
        var endRoot = retargeted.RootPosition.Length > 0 ? retargeted.RootPosition[^1] : Vec3.Zero;
        Console.WriteLine($"  Motion {ms.Id,-16}: {retargeted.FrameCount,3}f ({retargeted.DurationSeconds:F3}s) bones={retargeted.BoneNames.Length} events={retargeted.Events.Length} endRoot=({endRoot.X:F2},{endRoot.Y:F2},{endRoot.Z:F2})");
    }

    JadeAssetManifestIO.SaveFile(Path.Combine(outDir, JadeAssetPathResolver.ManifestFileName), manifest);
    Console.WriteLine("[Pack] Done. Running built-in validation...");
    return ValidatePackage(outDir);
}

static JadeModelAssetRef PackWeaponModel(
    Mk11Package gearPkg,
    Mk11PsfArchive gearPsf,
    Mk11SurfaceIndex surfaceIndex,
    string surfacesRoot,
    string outDir,
    string skinId,
    string kind,
    string meshName,
    bool isGlaive,
    Mk11AnimClip glaiveSpinClip,
    int maxTexRes,
    bool boostEmissive,
    out JadeMeshData builtMesh,
    out Dictionary<string, BakedSurfaceTextures> bakedBySlot)
{
    var mkMesh = Mk11SkeletalMeshParser.ParseMesh(gearPkg, gearPsf, meshName, 0);
    if (!surfaceIndex.Meshes.TryGetValue(meshName, out var surfaceMats) || surfaceMats.Count == 0)
        throw new KeyNotFoundException($"Missing surface metadata for '{meshName}' in surfaces/JAD/index.json.");

    string[] slotNames = surfaceMats.Select(m => m.Name).ToArray();
    builtMesh = isGlaive
        ? JadeMeshBuilder.BuildUnfoldedGlaiveMesh(mkMesh, glaiveSpinClip, slotNames)
        : JadeMeshBuilder.BuildStaffMesh(mkMesh, slotNames);

    string meshRel = $"meshes/{skinId}/{kind}.jmesh";
    JadeMeshFormat.WriteFile(Path.Combine(outDir, meshRel), builtMesh);

    bakedBySlot = new Dictionary<string, BakedSurfaceTextures>(StringComparer.Ordinal);
    var matDict = new Dictionary<string, JadeMaterialTextures>(StringComparer.Ordinal);

    // Deduplicate identical DDS map tuples within the same weapon mesh
    var ddsCache = new Dictionary<string, (JadeMaterialTextures matRef, BakedSurfaceTextures baked)>(StringComparer.Ordinal);
    int texSetIdx = 0;

    foreach (var sm in surfaceMats)
    {
        bool matBoost = boostEmissive || sm.Name.Contains("Emissive", StringComparison.OrdinalIgnoreCase);
        string key = $"{sm.ColorDds}|{sm.NormalDds}|{sm.IdDds}|{sm.ToneDds}|{sm.RmaDds}|{matBoost}";
        if (!ddsCache.TryGetValue(key, out var cached))
        {
            var baked = surfaceIndex.BakeMaterial(surfacesRoot, sm, maxTexRes, matBoost);
            string suffix = texSetIdx == 0 ? "" : $"_{texSetIdx}";
            texSetIdx++;
            string baseRel = $"textures/{skinId}/{kind}{suffix}_base.png";
            string normRel = $"textures/{skinId}/{kind}{suffix}_normal.png";
            string emisRel = $"textures/{skinId}/{kind}{suffix}_emissive.png";
            string mrRel = $"textures/{skinId}/{kind}{suffix}_mr.png";

            Mk11PngWriter.WriteRgbaFile(Path.Combine(outDir, baseRel), baked.BaseColorRgba, baked.Width, baked.Height);
            Mk11PngWriter.WriteRgbaFile(Path.Combine(outDir, normRel), baked.NormalRgba, baked.Width, baked.Height);
            Mk11PngWriter.WriteRgbaFile(Path.Combine(outDir, emisRel), baked.EmissiveRgba, baked.Width, baked.Height);
            Mk11PngWriter.WriteRgbaFile(Path.Combine(outDir, mrRel), baked.MetallicRoughnessRgba, baked.Width, baked.Height);

            var matRef = new JadeMaterialTextures
            {
                BaseColor = baseRel,
                Normal = normRel,
                Emissive = emisRel,
                MetallicRoughness = mrRel,
                EmissiveTintHex = baked.EmissiveTintHex,
                EmissiveIntensity = baked.EmissiveIntensity,
            };
            cached = (matRef, baked);
            ddsCache[key] = cached;
        }
        matDict[sm.Name] = cached.matRef;
        bakedBySlot[sm.Name] = cached.baked;
    }

    var sz = builtMesh.Bounds.Size;
    int tris = builtMesh.Submeshes.Sum(s => s.Indices.Length / 3);
    Console.WriteLine($"  Mesh {skinId}/{kind,-6} ({meshName}): verts={builtMesh.Positions.Length} tris={tris} subs={builtMesh.Submeshes.Length} size=({sz.X:F3},{sz.Y:F3},{sz.Z:F3})m");

    return new JadeModelAssetRef
    {
        MeshPath = meshRel,
        Scale = 1.0f,
        Materials = matDict,
    };
}

static int ValidatePackage(string root)
{
    string manifestPath = Path.Combine(root, JadeAssetPathResolver.ManifestFileName);
    if (!File.Exists(manifestPath))
    {
        Console.Error.WriteLine("Missing manifest.json in " + root);
        return 1;
    }

    JadeAssetManifest manifest = JadeAssetManifestIO.LoadFile(manifestPath);
    int meshesChecked = 0, motionsChecked = 0, pngsChecked = 0;
    var checkedPngs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    void CheckPng(string? rel, bool requireNonBlack)
    {
        if (string.IsNullOrWhiteSpace(rel)) return;
        JadeAssetManifestIO.ValidateRelativePath(rel);
        if (!checkedPngs.Add(rel)) return;
        string full = Path.Combine(root, rel);
        if (!File.Exists(full))
            throw new FileNotFoundException("Missing PNG referenced in manifest: " + rel);
        var (w, h, nonZeroRgb, nonZeroAlpha) = InspectPng(full);
        if (w <= 0 || h <= 0)
            throw new InvalidDataException($"Invalid PNG dimensions {w}x{h}: {rel}");
        if (requireNonBlack && (nonZeroRgb == 0 || nonZeroAlpha == 0))
            throw new InvalidDataException($"PNG appears all-black or fully transparent: {rel}");
        pngsChecked++;
    }

    foreach (var kv in manifest.Skins)
    {
        var skin = kv.Value;

        // Staff mesh validation (~1.95m along Z)
        var staff = JadeMeshFormat.ReadFile(Path.Combine(root, skin.Staff.MeshPath));
        JadeMeshFormat.Validate(staff);
        var sSz = staff.Bounds.Size;
        if (sSz.Z < 1.80f || sSz.Z > 2.10f)
            throw new InvalidDataException($"Staff '{kv.Key}' length {sSz.Z:F3}m outside expected [1.80, 2.10]m.");
        foreach (var sub in staff.Submeshes)
            if (!skin.Staff.Materials.ContainsKey(sub.MaterialSlot))
                throw new InvalidDataException($"Staff '{kv.Key}' missing material slot '{sub.MaterialSlot}'.");
        foreach (var m in skin.Staff.Materials.Values)
        {
            CheckPng(m.BaseColor, requireNonBlack: true);
            CheckPng(m.Normal, requireNonBlack: true);
            CheckPng(m.Emissive, requireNonBlack: false);
            CheckPng(m.MetallicRoughness, requireNonBlack: true);
        }
        meshesChecked++;

        // Unfolded Glaive mesh validation (horizontal XZ diameter 0.50-0.65m, thickness Y < 0.08m)
        var glaive = JadeMeshFormat.ReadFile(Path.Combine(root, skin.Glaive.MeshPath));
        JadeMeshFormat.Validate(glaive);
        var gSz = glaive.Bounds.Size;
        float horizDiag = MathF.Max(gSz.X, gSz.Z);
        if (horizDiag < 0.50f || horizDiag > 0.65f || gSz.Y >= 0.08f)
            throw new InvalidDataException($"Unfolded Glaive '{kv.Key}' bounds ({gSz.X:F3},{gSz.Y:F3},{gSz.Z:F3})m outside expected horizontal [0.50..0.65]m & thickness <0.08m.");
        foreach (var sub in glaive.Submeshes)
            if (!skin.Glaive.Materials.ContainsKey(sub.MaterialSlot))
                throw new InvalidDataException($"Glaive '{kv.Key}' missing material slot '{sub.MaterialSlot}'.");
        foreach (var m in skin.Glaive.Materials.Values)
        {
            CheckPng(m.BaseColor, requireNonBlack: true);
            CheckPng(m.Normal, requireNonBlack: true);
            CheckPng(m.Emissive, requireNonBlack: false);
            CheckPng(m.MetallicRoughness, requireNonBlack: true);
        }
        meshesChecked++;

        CheckPng(skin.WeaponIcon, requireNonBlack: true);
        CheckPng(skin.RuneIcon, requireNonBlack: true);

        Console.WriteLine($"  [OK] Skin '{kv.Key}': staff={staff.Positions.Length}v ({sSz.X:F3}x{sSz.Y:F3}x{sSz.Z:F3}m), glaive={glaive.Positions.Length}v ({gSz.X:F3}x{gSz.Y:F3}x{gSz.Z:F3}m)");
    }

    foreach (var kv in manifest.VfxTextures)
        CheckPng(kv.Value, requireNonBlack: true);

    foreach (var kv in manifest.Motions)
    {
        var clip = JadeMotionFormat.ReadFile(Path.Combine(root, kv.Value.Path));
        JadeMotionFormat.Validate(clip);
        float maxQuatErr = 0f;
        for (int i = 0; i < clip.BoneLocalRotations.Length; i++)
        {
            float err = MathF.Abs(clip.BoneLocalRotations[i].LengthSquared - 1f);
            if (err > maxQuatErr) maxQuatErr = err;
        }
        if (maxQuatErr >= 1e-4f)
            throw new InvalidDataException($"Motion '{kv.Key}' unit quaternion error {maxQuatErr:E2} >= 1e-4.");
        if (clip.HasWeaponTrack)
        {
            for (int i = 0; i < clip.WeaponTrack.Length; i++)
            {
                float err = MathF.Abs(clip.WeaponTrack[i].LocalRotation.LengthSquared - 1f);
                if (err >= 1e-4f)
                    throw new InvalidDataException($"Motion '{kv.Key}' weapon quat error {err:E2} >= 1e-4.");
            }
        }
        if (clip.Events.Length == 0)
            throw new InvalidDataException($"Motion '{kv.Key}' has no keyframe events.");
        float maxAbsYaw = 0f;
        if (clip.HasRootMotion)
        {
            for (int i = 0; i < clip.RootYawDeg.Length; i++)
            {
                float ay = MathF.Abs(clip.RootYawDeg[i]);
                if (ay > maxAbsYaw) maxAbsYaw = ay;
            }
            if (maxAbsYaw > 1e-4f)
                throw new InvalidDataException($"Motion '{kv.Key}' has non-zero RootYawDeg ({maxAbsYaw:F2} deg); rotations belong in skeleton tracks.");
        }
        motionsChecked++;
        var endR = clip.HasRootMotion ? clip.RootPosition[^1] : Vec3.Zero;
        Console.WriteLine($"  [OK] Motion '{kv.Key}': {clip.FrameCount}f @{clip.FrameRate}fps, bones={clip.BoneNames.Length}, events={clip.Events.Length}, maxQuatErr={maxQuatErr:E1}, maxAbsYaw={maxAbsYaw:F1}, endRootZ={endR.Z:F3}m");
    }

    Console.WriteLine($"VALID: skins={manifest.Skins.Count} meshes={meshesChecked} motions={motionsChecked} pngs={pngsChecked}");
    return 0;
}

static (int w, int h, int nonZeroRgb, int nonZeroAlpha) InspectPng(string path)
{
    byte[] raw = File.ReadAllBytes(path);
    if (raw.Length < 33 ||
        raw[0] != 137 || raw[1] != 80 || raw[2] != 78 || raw[3] != 71 ||
        raw[4] != 13 || raw[5] != 10 || raw[6] != 26 || raw[7] != 10)
        throw new InvalidDataException("Invalid PNG signature: " + Path.GetFileName(path));

    int w = BinaryPrimitives.ReadInt32BigEndian(raw.AsSpan(16, 4));
    int h = BinaryPrimitives.ReadInt32BigEndian(raw.AsSpan(20, 4));
    byte colorType = raw[25];
    int bpp = colorType switch { 0 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 1 };

    using var idat = new MemoryStream();
    int pos = 8;
    while (pos + 12 <= raw.Length)
    {
        int len = BinaryPrimitives.ReadInt32BigEndian(raw.AsSpan(pos, 4));
        string type = System.Text.Encoding.ASCII.GetString(raw, pos + 4, 4);
        if (type == "IDAT" && pos + 8 + len <= raw.Length)
            idat.Write(raw, pos + 8, len);
        pos += 12 + len;
        if (type == "IEND") break;
    }

    idat.Position = 0;
    using var z = new ZLibStream(idat, CompressionMode.Decompress);
    int stride = w * bpp;
    var scanline = new byte[stride + 1];
    int nonZeroRgb = 0, nonZeroAlpha = 0;
    for (int y = 0; y < h; y++)
    {
        int read = 0;
        while (read < scanline.Length)
        {
            int n = z.Read(scanline, read, scanline.Length - read);
            if (n == 0) break;
            read += n;
        }
        if (read < scanline.Length) break;
        for (int x = 0; x < w; x++)
        {
            int o = 1 + x * bpp;
            if (bpp == 4)
            {
                if (scanline[o] != 0 || scanline[o + 1] != 0 || scanline[o + 2] != 0) nonZeroRgb++;
                if (scanline[o + 3] != 0) nonZeroAlpha++;
            }
            else if (bpp == 3)
            {
                if (scanline[o] != 0 || scanline[o + 1] != 0 || scanline[o + 2] != 0) nonZeroRgb++;
                nonZeroAlpha++;
            }
            else
            {
                if (scanline[o] != 0) { nonZeroRgb++; nonZeroAlpha++; }
            }
        }
    }
    return (w, h, nonZeroRgb, nonZeroAlpha);
}
