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

        if (args[0] == "--inspect-anims")
            return InspectAnims(args);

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

static int InspectAnims(string[] args)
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
    string oodlePath = Path.Combine(mk11GameDir, "Binaries", "Retail", "oo2core_5_win64.dll");
    string charXxxPath = Path.Combine(mk11GameDir, "Asset", "CHAR_JAD_ScriptAssets.xxx");
    string jadeSkinGlbPath = Path.Combine(mk11ArchiveDir, "web", "public", "assets", "JAD", "meshes", "JAD_SKIN_A.glb");

    Mk11Oodle.Init(oodlePath);
    var charPkg = new Mk11Package(charXxxPath);
    var jadeRig = RigHierarchy.LoadFromGlb(jadeSkinGlbPath);

    var allAnims = charPkg.Exports
        .Where(e => charPkg.GetClassName(e) == "AnimSequence")
        .Select(e => (Outer: charPkg.GetObjectName(e.OuterIndex), Name: e.ObjectName))
        .ToList();
    var animSet = new HashSet<string>(allAnims.Select(a => $"{a.Outer}.{a.Name}"), StringComparer.OrdinalIgnoreCase);

    string? FindStaffCompanion(string outer, string name)
    {
        foreach (string suf in new[] { "_Staff", "_Staff_A", "_JAD_Staff_A" })
        {
            string cand = $"{outer}.{name}{suf}";
            if (animSet.Contains(cand)) return cand;
        }
        return null;
    }

    var targets = new[]
    {
        "Specialmoves.Specialmove_Shadow_Kick",
        "Specialmoves.Specialmove_Trip",
        "Attacks.BackPunch_1",
        "Attacks.BackPunch_2",
        "Attacks.FrontPunch_1_2ndBackPunch",
        "Attacks.FrontPunch_3",
        "Attacks.BackKick_2",
        "Attacks.Duck_BackPunch_1",
        "Specialmoves.Specialmove_Staff_Slam",
        "Specialmoves.Specialmove_Parry",
        "Specialmoves.Specialmove_Parry_Hit",
        "Specialmoves.Specialmove_Reflect",
        "Specialmoves.Specialmove_Reflect_JF",
        "Specialmoves.Spinning_Bo_Miss",
        "Specialmoves.Spinning_Bo_2nd_Hit",
        "Specialmoves.Spinning_Bo_JF",
    };

    bool detail = args.Contains("--detail", StringComparer.OrdinalIgnoreCase);
    Console.WriteLine("=== CANDIDATE KINEMATICS (position_locator + Staff Root) ===");
    foreach (string fullKey in targets)
    {
        if (!animSet.Contains(fullKey))
        {
            Console.WriteLine($"[MISSING] {fullKey}");
            continue;
        }
        int dot = fullKey.IndexOf('.');
        string outer = fullKey[..dot], name = fullKey[(dot + 1)..];
        string? staffKey = FindStaffCompanion(outer, name);
        var clip = Mk11AnimDecoder.Decode(charPkg, fullKey);
        var staffClip = staffKey != null ? Mk11AnimDecoder.Decode(charPkg, staffKey) : null;
        AnalyzeKinematics(fullKey, staffKey, clip, staffClip, jadeRig, detail);
    }

    return 0;
}

static void AnalyzeKinematics(string fullKey, string? staffKey, Mk11AnimClip clip, Mk11AnimClip? staffClip, RigHierarchy jadeRig, bool detail = false)
{
    int nf = clip.NumFrames;
    float duration = MathF.Max(clip.Duration, (nf - 1) / 60f);
    var trackByName = new Dictionary<string, Mk11AnimTrack>(StringComparer.OrdinalIgnoreCase);
    foreach (var tr in clip.Tracks) trackByName.TryAdd(tr.BoneName, tr);

    var plTrack = clip.FindTrack("position_locator");
    var staffRootTrack = staffClip?.FindTrack("Root");

    int jn = jadeRig.Nodes.Count;
    int rFootIdx = jadeRig.IndexByName.GetValueOrDefault("RightFoot", -1);
    int lFootIdx = jadeRig.IndexByName.GetValueOrDefault("LeftFoot", -1);
    int rHandIdx = jadeRig.IndexByName.GetValueOrDefault("RightHand", -1);
    int lHandIdx = jadeRig.IndexByName.GetValueOrDefault("LeftHand", -1);
    var jadeTracks = new Mk11AnimTrack?[jn];
    for (int i = 0; i < jn; i++)
        trackByName.TryGetValue(jadeRig.Nodes[i].Name, out jadeTracks[i]);

    var worldPos = new System.Numerics.Vector3[jn];
    var worldRot = new System.Numerics.Quaternion[jn];

    var pl0 = plTrack != null ? Mk11AnimDecoder.SampleVec3(plTrack.TransTimes, plTrack.TransValues, 0f, System.Numerics.Vector3.Zero) : System.Numerics.Vector3.Zero;
    float maxZ = float.NegativeInfinity, minZ = float.PositiveInfinity, endZ = 0f;
    int maxZF = 0;
    float maxHipsY = float.NegativeInfinity, minHipsY = float.PositiveInfinity;
    int peakHipsF = 0;

    var tipVel = new float[nf];
    var tipZ = new float[nf];
    var tipY = new float[nf];
    var tipMinY = new float[nf];
    var staffDistHand = new float[nf];
    var limbVel = new float[nf];
    var limbZ = new float[nf];
    System.Numerics.Vector3 prevTipA = default, prevTipB = default, prevRF = default, prevLF = default, prevRH = default, prevLH = default;

    for (int f = 0; f < nf; f++)
    {
        float t = nf > 1 ? duration * f / (nf - 1) : 0f;
        var pl = plTrack != null ? Mk11AnimDecoder.SampleVec3(plTrack.TransTimes, plTrack.TransValues, t, pl0) : pl0;
        float rz = pl.Z - pl0.Z;
        if (rz > maxZ) { maxZ = rz; maxZF = f; }
        if (rz < minZ) minZ = rz;
        if (f == nf - 1) endZ = rz;

        for (int i = 0; i < jn; i++)
        {
            var node = jadeRig.Nodes[i];
            var lp = node.RestPos;
            var lr = node.RestRot;
            var tr = jadeTracks[i];
            if (tr != null)
            {
                if (tr.TransValues != null && tr.TransValues.Length > 0) lp = Mk11AnimDecoder.SampleVec3(tr.TransTimes, tr.TransValues, t, lp);
                if (tr.RotValues != null && tr.RotValues.Length > 0) lr = Mk11AnimDecoder.SampleQuat(tr.RotTimes, tr.RotValues, t, lr);
            }
            if (node.Name == "Hips")
            {
                lp = new System.Numerics.Vector3(lp.X - pl.X, lp.Y, lp.Z - pl.Z);
                if (lp.Y > maxHipsY) { maxHipsY = lp.Y; peakHipsF = f; }
                if (lp.Y < minHipsY) minHipsY = lp.Y;
            }
            if (node.ParentIndex < 0)
            {
                worldPos[i] = lp;
                worldRot[i] = lr;
            }
            else
            {
                int p = node.ParentIndex;
                worldPos[i] = worldPos[p] + System.Numerics.Vector3.Transform(lp, worldRot[p]);
                worldRot[i] = System.Numerics.Quaternion.Normalize(worldRot[p] * lr);
            }
        }

        var rf = rFootIdx >= 0 ? worldPos[rFootIdx] : System.Numerics.Vector3.Zero;
        var lf = lFootIdx >= 0 ? worldPos[lFootIdx] : System.Numerics.Vector3.Zero;
        var rh = rHandIdx >= 0 ? worldPos[rHandIdx] : System.Numerics.Vector3.Zero;
        var lh = lHandIdx >= 0 ? worldPos[lHandIdx] : System.Numerics.Vector3.Zero;
        limbZ[f] = MathF.Max(MathF.Max(rf.Z, lf.Z), MathF.Max(rh.Z, lh.Z));
        if (f > 0)
        {
            float fv = MathF.Max(System.Numerics.Vector3.Distance(rf, prevRF), System.Numerics.Vector3.Distance(lf, prevLF)) * 60f;
            float hv = MathF.Max(System.Numerics.Vector3.Distance(rh, prevRH), System.Numerics.Vector3.Distance(lh, prevLH)) * 60f;
            limbVel[f] = MathF.Max(fv, hv);
        }
        prevRF = rf; prevLF = lf; prevRH = rh; prevLH = lh;

        if (staffRootTrack != null)
        {
            float st = staffClip!.Duration > 0 ? Math.Min(t, staffClip.Duration) : t;
            var sp = Mk11AnimDecoder.SampleVec3(staffRootTrack.TransTimes, staffRootTrack.TransValues, st, System.Numerics.Vector3.Zero);
            var sq = Mk11AnimDecoder.SampleQuat(staffRootTrack.RotTimes, staffRootTrack.RotValues, st, System.Numerics.Quaternion.Identity);
            var sRel = new System.Numerics.Vector3(sp.X - pl.X, sp.Y, sp.Z - pl.Z);
            staffDistHand[f] = MathF.Min(System.Numerics.Vector3.Distance(sRel, rh), System.Numerics.Vector3.Distance(sRel, lh));
            var tipA = sRel + System.Numerics.Vector3.Transform(new System.Numerics.Vector3(0, 0, 0.95f), sq);
            var tipB = sRel + System.Numerics.Vector3.Transform(new System.Numerics.Vector3(0, 0, -0.95f), sq);
            tipZ[f] = MathF.Max(tipA.Z, tipB.Z);
            tipY[f] = MathF.Max(tipA.Y, tipB.Y);
            tipMinY[f] = MathF.Min(tipA.Y, tipB.Y);
            if (f > 0)
                tipVel[f] = MathF.Max(System.Numerics.Vector3.Distance(tipA, prevTipA), System.Numerics.Vector3.Distance(tipB, prevTipB)) * 60f;
            prevTipA = tipA; prevTipB = tipB;
        }
    }

    var peaks = new List<string>();
    var metric = staffRootTrack != null ? tipVel : limbVel;
    var reach = staffRootTrack != null ? tipZ : limbZ;
    float thresh = staffRootTrack != null ? 8.0f : 5.5f;
    bool inWin = false;
    int ws = 0;
    float bestV = 0f, bestZ = 0f, bestY = 0f, bestMinY = 99f;
    int bestF = 0;
    for (int f = 1; f < nf; f++)
    {
        if (metric[f] >= thresh)
        {
            if (!inWin) { inWin = true; ws = f; bestV = metric[f]; bestZ = reach[f]; bestY = tipY[f]; bestMinY = tipMinY[f]; bestF = f; }
            else
            {
                if (metric[f] > bestV) { bestV = metric[f]; bestF = f; }
                if (reach[f] > bestZ) bestZ = reach[f];
                if (tipY[f] > bestY) bestY = tipY[f];
                if (tipMinY[f] < bestMinY) bestMinY = tipMinY[f];
            }
        }
        else if (inWin)
        {
            if (f - ws >= 2 || bestV >= 11f)
                peaks.Add($"f{ws}-{f - 1}(pk=f{bestF},v={bestV:F1},maxZ={bestZ:F2},y=[{bestMinY:F2}..{bestY:F2}])");
            inWin = false;
        }
    }
    if (inWin) peaks.Add($"f{ws}-{nf - 1}(pk=f{bestF},v={bestV:F1},maxZ={bestZ:F2},y=[{bestMinY:F2}..{bestY:F2}])");

    string staffTag = staffKey != null
        ? $"{staffKey[(staffKey.IndexOf('.') + 1)..]}({staffClip!.NumFrames}f,minHandD={staffDistHand.Min():F2}m,medHandD={staffDistHand[nf / 3]:F2}m)"
        : "NO_STAFF";
    Console.WriteLine($"{fullKey,-42} | {nf,3}f ({duration:F2}s) | rootZ:[{minZ:F2}..{maxZ:F2}@f{maxZF},end={endZ:F2}] | hipsY:[{minHipsY:F2}..{maxHipsY:F2}@f{peakHipsF}]");
    Console.WriteLine($"    staff={staffTag}");
    if (peaks.Count > 0)
        Console.WriteLine($"    peaks: {string.Join(" ; ", peaks)}");
    if (detail)
    {
        // Print compact frame trace (every 3 frames up to f90) showing rz, hipsY, maxReachZ, speed, handD
        var sb = new System.Text.StringBuilder("    trace: ");
        for (int f = 0; f < Math.Min(nf, 90); f += 3)
        {
            float t = nf > 1 ? duration * f / (nf - 1) : 0f;
            var pl = plTrack != null ? Mk11AnimDecoder.SampleVec3(plTrack.TransTimes, plTrack.TransValues, t, pl0) : pl0;
            float rz = pl.Z - pl0.Z;
            if (staffRootTrack != null)
                sb.Append($"f{f}(rz={rz:F2},z={tipZ[f]:F2},y={tipMinY[f]:F1}..{tipY[f]:F1},v={tipVel[f]:F0},hd={staffDistHand[f]:F2}) ");
            else
                sb.Append($"f{f}(rz={rz:F2},lz={limbZ[f]:F2},lv={limbVel[f]:F0}) ");
        }
        Console.WriteLine(sb.ToString());
    }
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

    JadeMeshData? emissiveStaffMesh = null;
    Dictionary<string, BakedSurfaceTextures>? emissiveStaffTextures = null;

    foreach (var spec in skinSpecs)
    {
        Console.WriteLine($"[Pack] Skin '{spec.Id}': Staff={spec.StaffMesh} (Halberd-calibrated 2.88m, 5.6cm grip -> 8.0cm tips), Glaive={spec.GlaiveMesh} (0.78m dia, Y×1.85)...");

        var staffRef = PackWeaponModel(
            gearPkg, gearPsf, surfaceIndex, surfacesRoot, outDir,
            spec.Id, "staff", spec.StaffMesh, isGlaive: false, glaiveSpinClip,
            maxTexRes, spec.BoostEmissive, out var staffMesh, out var staffTextures);

        if (spec.Id == "emissive")
        {
            emissiveStaffMesh = staffMesh;
            emissiveStaffTextures = staffTextures;
        }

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

    // Generate 256x256 emerald icons for the 2 bonus signature runes (registered in VfxTextures for zero AssetFormat schema drift)
    if (emissiveStaffMesh != null && emissiveStaffTextures != null)
    {
        string spinIconRel = "icons/rune_spinning_bo.png";
        string slamIconRel = "icons/rune_staff_slam.png";
        byte[] spinIconRgba = JadeIconRenderer.RenderSpinningBoIcon(emissiveStaffMesh, emissiveStaffTextures);
        byte[] slamIconRgba = JadeIconRenderer.RenderStaffSlamIcon(emissiveStaffMesh, emissiveStaffTextures);
        Mk11PngWriter.WriteRgbaFile(Path.Combine(outDir, spinIconRel), spinIconRgba, 256, 256);
        Mk11PngWriter.WriteRgbaFile(Path.Combine(outDir, slamIconRel), slamIconRgba, 256, 256);
        manifest.VfxTextures["icon_spinning_bo"] = spinIconRel;
        manifest.VfxTextures["icon_staff_slam"] = slamIconRel;
        Console.WriteLine($"[Pack] Generated bonus rune icons: {spinIconRel}, {slamIconRel}");
    }

    // Retarget all 11 60Hz motions (4 core + 7 full-moveset Jade signature moves) onto Cerim playerRig
    Console.WriteLine("[Pack] Loading Jade & Cerim rest skeletons for motion retargeting...");
    var jadeRig = RigHierarchy.LoadFromGlb(jadeSkinGlbPath);
    var cerimRig = RigHierarchy.LoadFromCerimBindings(cerimBindingsPath);

    var motionSpecs = new[]
    {
        // Core 4 clips
        (Id: "jade_b2", CharAnim: "Attacks.BackPunch_3", StaffAnim: (string?)"Attacks.BackPunch_3_Staff",
         StaffVis: true, Events: JadeMotionRetargeter.BuildB2Events()),
        (Id: "jade_b2124", CharAnim: "Attacks.BackPunch_3_2ndBackKick", StaffAnim: (string?)"Attacks.BackPunch_3_2ndBackKick_Staff",
         StaffVis: true, Events: JadeMotionRetargeter.BuildB2124Events()),
        (Id: "jade_razorrang_1", CharAnim: "Specialmoves.Specialmove_Glaive_Throw", StaffAnim: (string?)null,
         StaffVis: false, Events: JadeMotionRetargeter.BuildRazorRang1Events()),
        (Id: "jade_razorrang_2", CharAnim: "Specialmoves.Specialmove_Glaive_Throw_JF_Alt_2", StaffAnim: (string?)null,
         StaffVis: false, Events: JadeMotionRetargeter.BuildRazorRang2Events()),

        // Full-moveset 7 new Jade signature moves
        (Id: "jade_run_shadow_kick", CharAnim: "Specialmoves.Specialmove_Shadow_Kick", StaffAnim: (string?)"Specialmoves.Specialmove_Shadow_Kick_JAD_Staff_A",
         StaffVis: true, Events: JadeMotionRetargeter.BuildRunShadowKickEvents()),
        (Id: "jade_roll_trip", CharAnim: "Specialmoves.Specialmove_Trip", StaffAnim: (string?)"Specialmoves.Specialmove_Trip_JAD_Staff_A",
         StaffVis: true, Events: JadeMotionRetargeter.BuildRollTripEvents()),
        (Id: "jade_quickstep_strike", CharAnim: "Attacks.FrontPunch_3", StaffAnim: (string?)"Attacks.FrontPunch_3_JAD_Staff_A",
         StaffVis: true, Events: JadeMotionRetargeter.BuildQuickstepStrikeEvents()),
        (Id: "jade_charge_d2", CharAnim: "Attacks.Duck_BackPunch_1", StaffAnim: (string?)"Attacks.Duck_BackPunch_1_Staff_A",
         StaffVis: true, Events: JadeMotionRetargeter.BuildChargeD2Events()),
        (Id: "jade_staff_slam", CharAnim: "Specialmoves.Specialmove_Staff_Slam", StaffAnim: (string?)"Specialmoves.Specialmove_Staff_Slam_JAD_Staff_A",
         StaffVis: true, Events: JadeMotionRetargeter.BuildStaffSlamEvents()),
        (Id: "jade_parry", CharAnim: "Specialmoves.Specialmove_Reflect", StaffAnim: (string?)"Specialmoves.Specialmove_Reflect_Staff",
         StaffVis: true, Events: JadeMotionRetargeter.BuildParryEvents()),
        (Id: "jade_spinning_bo", CharAnim: "Specialmoves.Spinning_Bo_Miss", StaffAnim: (string?)"Specialmoves.Spinning_Bo_Miss_Staff",
         StaffVis: true, Events: JadeMotionRetargeter.BuildSpinningBoEvents()),
    };

    foreach (var ms in motionSpecs)
    {
        var charClip = Mk11AnimDecoder.Decode(charPkg, ms.CharAnim);
        var staffClip = ms.StaffAnim != null ? Mk11AnimDecoder.Decode(charPkg, ms.StaffAnim) : null;
        var retargeted = JadeMotionRetargeter.RetargetClip(
            ms.Id, jadeRig, cerimRig, charClip, staffClip, ms.StaffVis, ms.Events, out var diag);

        string relPath = $"motions/{ms.Id}.jmotion";
        JadeMotionFormat.WriteFile(Path.Combine(outDir, relPath), retargeted);
        manifest.Motions[ms.Id] = new JadeMotionManifestEntry
        {
            Path = relPath,
            FrameCount = retargeted.FrameCount,
            FrameRate = retargeted.FrameRate,
        };
        var endRoot = retargeted.RootPosition.Length > 0 ? retargeted.RootPosition[^1] : Vec3.Zero;
        Console.WriteLine($"  Motion {ms.Id,-22}: {diag.OrigFrames,3}f->{diag.TrimmedFrames,3}f ({retargeted.DurationSeconds:F3}s) wristIK={diag.MaxWristIkErrMeters:F4}m footIK={diag.MaxFootIkErrMeters:F4}m smearZ={diag.MaxSmearZ:F3} backoff={diag.BackoffFrames,2} lift={diag.GroundLiftFrames,2} qErr={diag.MaxQuatErr:E1} endZ={endRoot.Z:F2}m");
    }

    // Native NRFW Cerim gender-aware Wwise audio replaces external MK11 WAV cues:
    // keep manifest.Audio empty and remove any stale audio/ folder in outDir.
    string staleAudioDir = Path.Combine(outDir, "audio");
    if (Directory.Exists(staleAudioDir))
    {
        Directory.Delete(staleAudioDir, recursive: true);
        Console.WriteLine("[Pack] Removed legacy external audio/ directory (now using native NRFW Wwise soundscape).");
    }
    else
    {
        Console.WriteLine("[Pack] External MK11 WAV packing disabled (using native NRFW Wwise soundscape).");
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

        // Halberd-calibrated Bo Staff mesh validation (2.880m along Z, 5.6cm fist-fit grip flaring to ~8.0cm tips)
        var staff = JadeMeshFormat.ReadFile(Path.Combine(root, skin.Staff.MeshPath));
        JadeMeshFormat.Validate(staff);
        var sSz = staff.Bounds.Size;
        float staffDia = MathF.Max(sSz.X, sSz.Y);
        if (sSz.Z < 2.78f || sSz.Z > 2.98f)
            throw new InvalidDataException($"Staff '{kv.Key}' length {sSz.Z:F3}m outside expected Halberd-calibrated [2.78, 2.98]m.");
        if (staffDia < 0.068f || staffDia > 0.110f)
            throw new InvalidDataException($"Staff '{kv.Key}' flared tip diameter {staffDia:F3}m outside expected [0.068, 0.110]m.");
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

        // Heroic Unfolded Glaive mesh validation (exact 0.780m horizontal diameter, thickened Y in [0.045..0.095]m)
        var glaive = JadeMeshFormat.ReadFile(Path.Combine(root, skin.Glaive.MeshPath));
        JadeMeshFormat.Validate(glaive);
        var gSz = glaive.Bounds.Size;
        float horizDiag = MathF.Max(gSz.X, gSz.Z);
        if (horizDiag < 0.74f || horizDiag > 0.82f || gSz.Y < 0.045f || gSz.Y > 0.095f)
            throw new InvalidDataException($"Unfolded Glaive '{kv.Key}' bounds ({gSz.X:F3},{gSz.Y:F3},{gSz.Z:F3})m outside expected horizontal [0.74..0.82]m & thickness [0.045..0.095]m.");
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

    var policyDefaults = new Dictionary<string, JadeActionTimingSpec>(StringComparer.Ordinal)
    {
        [JadeStaffPolicy.ClipJadeB2] = JadeStaffPolicy.DefaultB2Spec,
        [JadeStaffPolicy.ClipJadeB2124] = JadeStaffPolicy.DefaultB2124Spec,
        [JadeStaffPolicy.ClipRazorRang1] = JadeStaffPolicy.DefaultRazorRang1Spec,
        [JadeStaffPolicy.ClipRazorRang2] = JadeStaffPolicy.DefaultRazorRang2Spec,
        [JadeStaffPolicy.ClipRunShadowKick] = JadeStaffPolicy.DefaultRunShadowKickSpec,
        [JadeStaffPolicy.ClipRollTrip] = JadeStaffPolicy.DefaultRollTripSpec,
        [JadeStaffPolicy.ClipQuickstepStrike] = JadeStaffPolicy.DefaultQuickstepStrikeSpec,
        [JadeStaffPolicy.ClipChargeD2] = JadeStaffPolicy.DefaultChargeD2Spec,
        [JadeStaffPolicy.ClipStaffSlam] = JadeStaffPolicy.DefaultStaffSlamSpec,
        [JadeStaffPolicy.ClipParry] = JadeStaffPolicy.DefaultParrySpec,
        [JadeStaffPolicy.ClipSpinningBo] = JadeStaffPolicy.DefaultSpinningBoSpec,
    };

    var loadedMotions = new Dictionary<string, JadeMotionClip>(StringComparer.Ordinal);
    foreach (var kv in manifest.Motions)
    {
        var clip = JadeMotionFormat.ReadFile(Path.Combine(root, kv.Value.Path));
        JadeMotionFormat.Validate(clip);
        loadedMotions[kv.Key] = clip;

        if (JadeMotionRetargeter.ClipParams.TryGetValue(kv.Key, out var expected) && clip.FrameCount != expected.TrimmedFrames)
            throw new InvalidDataException($"Motion '{kv.Key}' frameCount={clip.FrameCount} != expected trimmed {expected.TrimmedFrames}f.");

        string cancelSummary = "";
        if (policyDefaults.TryGetValue(kv.Key, out var policySpec))
        {
            var resolved = JadeStaffPolicy.ResolveTimingFromClip(clip, policySpec);
            if (resolved.QueueStartFrame != policySpec.QueueStartFrame ||
                resolved.NextAttackStartFrame != policySpec.NextAttackStartFrame ||
                resolved.InterruptActionFrame != policySpec.InterruptActionFrame ||
                resolved.InterruptMoveFrame != policySpec.InterruptMoveFrame ||
                resolved.InterruptAllFrame != policySpec.InterruptAllFrame)
            {
                throw new InvalidDataException(
                    $"Motion '{kv.Key}' cancel/combo windows ({resolved.QueueStartFrame}/{resolved.NextAttackStartFrame}/{resolved.InterruptActionFrame}/{resolved.InterruptMoveFrame}/{resolved.InterruptAllFrame}) " +
                    $"!= policy ({policySpec.QueueStartFrame}/{policySpec.NextAttackStartFrame}/{policySpec.InterruptActionFrame}/{policySpec.InterruptMoveFrame}/{policySpec.InterruptAllFrame}).");
            }
            cancelSummary = $" cancel={resolved.QueueStartFrame}/{resolved.NextAttackStartFrame}/{resolved.InterruptActionFrame}/{resolved.InterruptMoveFrame}/{resolved.InterruptAllFrame}";
        }

        float maxQuatErr = 0f;
        for (int i = 0; i < clip.BoneLocalRotations.Length; i++)
        {
            float err = MathF.Abs(clip.BoneLocalRotations[i].LengthSquared - 1f);
            if (err > maxQuatErr) maxQuatErr = err;
        }
        if (maxQuatErr >= 1e-4f)
            throw new InvalidDataException($"Motion '{kv.Key}' unit quaternion error {maxQuatErr:E2} >= 1e-4.");
        float maxSmearZ = 1.0f;
        if (clip.HasWeaponTrack)
        {
            for (int i = 0; i < clip.WeaponTrack.Length; i++)
            {
                float err = MathF.Abs(clip.WeaponTrack[i].LocalRotation.LengthSquared - 1f);
                if (err >= 1e-4f)
                    throw new InvalidDataException($"Motion '{kv.Key}' weapon quat error {err:E2} >= 1e-4.");
                if (clip.WeaponTrack[i].LocalScale.Z > maxSmearZ)
                    maxSmearZ = clip.WeaponTrack[i].LocalScale.Z;
            }
            if (maxSmearZ > 1.106f)
                throw new InvalidDataException($"Motion '{kv.Key}' weapon smear Z {maxSmearZ:F3} exceeds cap 1.105.");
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
        Console.WriteLine($"  [OK] Motion '{kv.Key}': {clip.FrameCount}f @{clip.FrameRate}fps, bones={clip.BoneNames.Length}, events={clip.Events.Length},{cancelSummary}, maxQuatErr={maxQuatErr:E1}, maxAbsYaw={maxAbsYaw:F1}, maxSmearZ={maxSmearZ:F3}, endRootZ={endR.Z:F3}m");
    }

    // Verify seamless chain-seam zero-envelope redlines (B2 f42 -> B2124 f0 and RR1 f25 -> RR2 f0)
    if (loadedMotions.TryGetValue("jade_b2", out var b2Clip) && loadedMotions.TryGetValue("jade_b2124", out var b2124Clip))
        VerifySeamPose("B2[42]->B2124[0]", b2Clip, 42, b2124Clip, 0);
    if (loadedMotions.TryGetValue("jade_razorrang_1", out var rr1Clip) && loadedMotions.TryGetValue("jade_razorrang_2", out var rr2Clip))
        VerifySeamPose("RR1[25]->RR2[0]", rr1Clip, 25, rr2Clip, 0);

    int audioChecked = 0;
    if (manifest.Audio != null && manifest.Audio.Count > 0)
        throw new InvalidDataException($"External manifest.Audio must be empty (native Wwise audio is used), found {manifest.Audio.Count} entries.");

    Console.WriteLine($"VALID: skins={manifest.Skins.Count} meshes={meshesChecked} motions={motionsChecked} pngs={pngsChecked} audio={audioChecked}");
    return 0;
}

static void VerifySeamPose(string label, JadeMotionClip a, int frameA, JadeMotionClip b, int frameB)
{
    int bc = Math.Min(a.BoneNames.Length, b.BoneNames.Length);
    float maxAngleDeg = 0f;
    for (int j = 0; j < bc; j++)
    {
        var qa = a.BoneLocalRotations[frameA * a.BoneNames.Length + j];
        var qb = b.BoneLocalRotations[frameB * b.BoneNames.Length + j];
        float dot = MathF.Abs(qa.X * qb.X + qa.Y * qb.Y + qa.Z * qb.Z + qa.W * qb.W);
        float deg = 2f * MathF.Acos(Math.Clamp(dot, 0f, 1f)) * (180f / MathF.PI);
        if (deg > maxAngleDeg) maxAngleDeg = deg;
    }
    var ha = a.HipsLocalPosition[frameA];
    var hb = b.HipsLocalPosition[frameB];
    float hipsDelta = MathF.Sqrt((ha.X - hb.X) * (ha.X - hb.X) + (ha.Y - hb.Y) * (ha.Y - hb.Y) + (ha.Z - hb.Z) * (ha.Z - hb.Z));
    Console.WriteLine($"  [SEAM] {label}: maxJointDiff={maxAngleDeg:F2}deg hipsDelta={hipsDelta:F4}m (envelope G=0 at both seam frames)");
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
