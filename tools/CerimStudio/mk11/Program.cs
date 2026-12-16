#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CerimStudio.Mk11;

internal static class Program
{
    private static readonly string[] DefaultCombatOuters =
    {
        "Attacks", "Specialmoves", "Movement", "Throws", "Taunts", "Finishers",
    };

    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            PrintUsage();
            return 0;
        }

        try
        {
            if (args[0] == "--self-test")
                return RunSelfTests();
            if (args[0] is "--preview-index" or "--preview-link" or "--preview-grips")
            {
                var opt = ParseOpts(args, 1);
                return PreviewLinks.Run(args[0], RequirePath(opt, "mk11-game-dir"),
                    RequireArg(opt, "char"), opt.GetValueOrDefault("link"));
            }
            if (args[0] == "--inspect")
                return InspectCharacter(ParseOpts(args, 1));
            if (args[0] == "--export-studio")
                return ExportStudioPack(ParseOpts(args, 1));

            Console.Error.WriteLine("Unknown command: " + args[0]);
            PrintUsage();
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("CerimStudio Mk11StudioTool (T-191 generic offline exporter)");
        Console.WriteLine("  --self-test");
        Console.WriteLine("  --preview-index --char <CODE> --mk11-game-dir <dir>");
        Console.WriteLine("  --inspect --char <CODE> --mk11-game-dir <dir> --mk11-archive-dir <dir>");
        Console.WriteLine("  --export-studio --char <CODE> --mk11-game-dir <dir> --mk11-archive-dir <dir> --cerim-bindings <file> --out <dir> [--gears <csv>] [--filter <regex>] [--all-anims] [--tex-max-res 512]");
    }

    private static Dictionary<string, string> ParseOpts(string[] args, int startIdx)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = startIdx; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) continue;
            string key = args[i][2..];
            if (key is "all-anims")
            {
                map[key] = "true";
            }
            else if (i + 1 < args.Length)
            {
                map[key] = args[i + 1];
                i++;
            }
        }
        return map;
    }

    private static string RequireArg(Dictionary<string, string> opts, string key)
    {
        if (!opts.TryGetValue(key, out string? v) || string.IsNullOrWhiteSpace(v))
            throw new ArgumentException($"Missing required option --{key}");
        return v.Trim();
    }

    private static string RequirePath(Dictionary<string, string> opts, string key) =>
        Path.GetFullPath(RequireArg(opts, key));

    private sealed record Mk11AnimEntry(string Outer, string Name, bool HasHips);

    internal static Dictionary<string, List<string>> PairCompanionAnimations(
        IEnumerable<(string Outer, string Name, bool HasHips)> animEntries)
    {
        var byOuter = animEntries.GroupBy(e => e.Outer, StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var grp in byOuter)
        {
            var list = grp.Select(x => new Mk11AnimEntry(x.Outer, x.Name, x.HasHips)).ToList();
            var charAnims = list.Where(x => x.HasHips).ToList();
            var propAnims = list.Where(x => !x.HasHips).ToList();
            foreach (var ca in charAnims)
                result[$"{ca.Outer}.{ca.Name}"] = new List<string>();

            foreach (var pa in propAnims)
            {
                Mk11AnimEntry? bestOwner = null;
                int bestLen = -1;
                foreach (var ca in charAnims)
                {
                    if (pa.Name.Length > ca.Name.Length &&
                        pa.Name.StartsWith(ca.Name + "_", StringComparison.OrdinalIgnoreCase) &&
                        ca.Name.Length > bestLen)
                    {
                        bestOwner = ca;
                        bestLen = ca.Name.Length;
                    }
                }
                if (bestOwner != null)
                {
                    string ownerKey = $"{bestOwner.Outer}.{bestOwner.Name}";
                    result[ownerKey].Add($"{pa.Outer}.{pa.Name}");
                }
            }
            foreach (var list2 in result.Values)
                list2.Sort(StringComparer.OrdinalIgnoreCase);
        }
        return result;
    }

    private static string FindCharacterGlb(string archiveWebPublicDir, string charCode)
    {
        string meshesDir = Path.Combine(archiveWebPublicDir, "assets", charCode, "meshes");
        string preferred = Path.Combine(meshesDir, $"{charCode}_SKIN_A.glb");
        if (File.Exists(preferred)) return preferred;
        if (Directory.Exists(meshesDir))
        {
            string? any = Directory.GetFiles(meshesDir, $"{charCode}_SKIN_*.glb").OrderBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (any != null) return any;
        }
        throw new FileNotFoundException($"Missing character base GLB for '{charCode}' in {meshesDir}");
    }

    private static int InspectCharacter(Dictionary<string, string> opts)
    {
        string charCode = RequireArg(opts, "char").ToUpperInvariant();
        string mk11GameDir = RequirePath(opts, "mk11-game-dir");
        string mk11ArchiveDir = RequirePath(opts, "mk11-archive-dir");

        string oodlePath = Path.Combine(mk11GameDir, "Binaries", "Retail", "oo2core_5_win64.dll");
        string charXxxPath = Path.Combine(mk11GameDir, "Asset", $"CHAR_{charCode}_ScriptAssets.xxx");
        string gearXxxPath = Path.Combine(mk11GameDir, "Asset", $"GEARASSETS_{charCode}_ScriptAssets.xxx");
        string webPublicDir = Path.Combine(mk11ArchiveDir, "web", "public");
        string surfacesIndexPath = Path.Combine(webPublicDir, "surfaces", charCode, "index.json");

        Mk11Oodle.Init(oodlePath);
        var charPkg = new Mk11Package(charXxxPath);
        var gearPkg = File.Exists(gearXxxPath) ? new Mk11Package(gearXxxPath) : null;
        var surfaceIndex = File.Exists(surfacesIndexPath) ? new Mk11SurfaceIndex(surfacesIndexPath, charCode) : null;

        Console.WriteLine($"=== MK11 Inspect: {charCode} ===");
        if (gearPkg != null)
        {
            var meshes = gearPkg.Exports
                .Where(e => gearPkg.GetClassName(e) == "SkeletalMesh")
                .Select(e => e.ObjectName)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
            Console.WriteLine($"Gear SkeletalMeshes ({meshes.Count}):");
            foreach (string m in meshes.Where(m => m.Contains("_001", StringComparison.OrdinalIgnoreCase) || surfaceIndex?.Meshes.ContainsKey(m) == true).Take(30))
                Console.WriteLine($"  {m}");
        }

        var animExports = charPkg.Exports.Where(e => charPkg.GetClassName(e) == "AnimSequence").ToList();
        Console.WriteLine($"AnimSequences total: {animExports.Count}");
        foreach (var grp in animExports.GroupBy(e => e.OuterIndex > 0 ? charPkg.GetObjectName(e.OuterIndex) : "<root>").OrderByDescending(g => g.Count()))
            Console.WriteLine($"  Outer {grp.Key,-24}: {grp.Count()}");

        var decodedSample = new List<(string Outer, string Name, bool HasHips, Mk11AnimClip Clip)>();
        foreach (var exp in animExports)
        {
            try
            {
                var clip = Mk11AnimDecoder.DecodeExport(charPkg, exp);
                bool hasHips = clip.FindTrack("Hips") != null;
                decodedSample.Add((clip.OuterName, clip.Name, hasHips, clip));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  [WARN] Failed to decode {exp.ObjectName}: {ex.Message}");
            }
        }

        var pairs = PairCompanionAnimations(decodedSample.Select(d => (d.Outer, d.Name, d.HasHips)));
        var withProps = pairs.Where(kv => kv.Value.Count > 0).ToList();
        Console.WriteLine($"Character anims: {pairs.Count}, with companion weapon tracks: {withProps.Count}");
        foreach (var kv in withProps.Take(25))
            Console.WriteLine($"  {kv.Key,-44} -> [{string.Join(", ", kv.Value.Select(v => v[(v.IndexOf('.') + 1)..]))}]");

        return 0;
    }

    private static List<string> SelectDefaultGearMeshes(Mk11Package gearPkg, Mk11SurfaceIndex surfaceIndex, string? explicitGearsCsv)
    {
        var available = gearPkg.Exports
            .Where(e => gearPkg.GetClassName(e) == "SkeletalMesh")
            .Select(e => e.ObjectName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(explicitGearsCsv))
        {
            return explicitGearsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(g => available.Contains(g))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // Prefer _001 weapon meshes (GEAR_B / GEAR_C first, plus any GEAR_A weapon-like mesh if no B/C exists)
        var candidates = surfaceIndex.Meshes.Keys
            .Where(k => available.Contains(k) && k.Contains("_001", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k.Contains("_GEAR_B_", StringComparison.OrdinalIgnoreCase) ? 0
                : k.Contains("_GEAR_C_", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var primaryWeapons = candidates.Where(k =>
            k.Contains("_GEAR_B_", StringComparison.OrdinalIgnoreCase) ||
            k.Contains("_GEAR_C_", StringComparison.OrdinalIgnoreCase)).ToList();

        return primaryWeapons.Count > 0 ? primaryWeapons : candidates.Take(6).ToList();
    }

    private sealed record MoveListEntry(
        string Id,
        string Name,
        string? NameZh,
        string Category,
        string[] Inputs,
        string AnimName,
        string? WeaponSlot,
        int Order);

    private sealed record MoveListDoc(
        string CharName,
        string CharNameZh,
        Dictionary<string, MoveListEntry> ByAnimName);

    internal static string FormatMoveZh(string name, string? nameZh, string[] inputs)
    {
        if (!string.IsNullOrWhiteSpace(nameZh)) return nameZh.Trim();
        string inputTag = inputs.Length > 0
            ? string.Join("", inputs.Select(t => t switch
            {
                "F" => "→",
                "B" => "←",
                "D" => "↓",
                "U" => "↑",
                "UF" => "↗",
                "UB" => "↖",
                "DF" => "↘",
                "DB" => "↙",
                _ => t,
            }))
            : "";

        if (name.StartsWith("Kombo ", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrEmpty(inputTag) ? name : $"连段 {inputTag}";

        string? prefix = null;
        if (name.StartsWith("Standing Front Punch", StringComparison.OrdinalIgnoreCase)) prefix = "站立轻拳";
        else if (name.StartsWith("Standing Back Punch", StringComparison.OrdinalIgnoreCase)) prefix = "站立重拳";
        else if (name.StartsWith("Standing Front Kick", StringComparison.OrdinalIgnoreCase)) prefix = "站立轻踢";
        else if (name.StartsWith("Standing Back Kick", StringComparison.OrdinalIgnoreCase)) prefix = "站立重踢";
        else if (name.StartsWith("Back Front Punch", StringComparison.OrdinalIgnoreCase)) prefix = "后轻拳";
        else if (name.StartsWith("Back Back Punch", StringComparison.OrdinalIgnoreCase)) prefix = "后重拳";
        else if (name.StartsWith("Back Front Kick", StringComparison.OrdinalIgnoreCase)) prefix = "后轻踢";
        else if (name.StartsWith("Back Back Kick", StringComparison.OrdinalIgnoreCase)) prefix = "后重踢";
        else if (name.StartsWith("Forward Front Punch", StringComparison.OrdinalIgnoreCase)) prefix = "前轻拳";
        else if (name.StartsWith("Forward Back Punch", StringComparison.OrdinalIgnoreCase)) prefix = "前重拳";
        else if (name.StartsWith("Forward Front Kick", StringComparison.OrdinalIgnoreCase)) prefix = "前轻踢";
        else if (name.StartsWith("Forward Back Kick", StringComparison.OrdinalIgnoreCase)) prefix = "前重踢";
        else if (name.StartsWith("Crouching Front Punch", StringComparison.OrdinalIgnoreCase)) prefix = "下蹲轻拳";
        else if (name.StartsWith("Crouching Back Punch", StringComparison.OrdinalIgnoreCase)) prefix = "下蹲重拳";
        else if (name.StartsWith("Crouching Front Kick", StringComparison.OrdinalIgnoreCase)) prefix = "下蹲轻踢";
        else if (name.StartsWith("Crouching Back Kick", StringComparison.OrdinalIgnoreCase)) prefix = "下蹲重踢";
        else if (name.StartsWith("Jump Forward Front Punch", StringComparison.OrdinalIgnoreCase)) prefix = "前跳轻拳";
        else if (name.StartsWith("Jump Forward Back Punch", StringComparison.OrdinalIgnoreCase)) prefix = "前跳重拳";
        else if (name.StartsWith("Jump Forward Front Kick", StringComparison.OrdinalIgnoreCase)) prefix = "前跳轻踢";
        else if (name.StartsWith("Jump Forward Back Kick", StringComparison.OrdinalIgnoreCase)) prefix = "前跳重踢";

        if (prefix != null)
            return string.IsNullOrEmpty(inputTag) ? prefix : $"{prefix} ({inputTag})";
        return name;
    }

    private static MoveListDoc LoadMoveList(string webPublicDir, string charCode)
    {
        string path = Path.Combine(webPublicDir, "data", "moves", $"{charCode}.json");
        var byAnim = new Dictionary<string, MoveListEntry>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return new MoveListDoc(charCode, charCode, byAnim);

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        string charName = root.TryGetProperty("name", out var ne) ? (ne.GetString() ?? charCode) : charCode;
        string charNameZh = root.TryGetProperty("nameZh", out var nze) ? (nze.GetString() ?? charName) : charName;
        if (root.TryGetProperty("moves", out var movesEl) && movesEl.ValueKind == JsonValueKind.Array)
        {
            int order = 0;
            foreach (var el in movesEl.EnumerateArray())
            {
                string id = el.TryGetProperty("id", out var ie) ? (ie.GetString() ?? "") : "";
                string name = el.TryGetProperty("name", out var mne) ? (mne.GetString() ?? "") : "";
                string? nameZh = el.TryGetProperty("nameZh", out var mnze) ? mnze.GetString() : null;
                string cat = el.TryGetProperty("category", out var ce) ? (ce.GetString() ?? "normal") : "normal";
                string animName = el.TryGetProperty("animName", out var ae) ? (ae.GetString() ?? "") : "";
                string? weaponSlot = el.TryGetProperty("weaponSlot", out var we) ? we.GetString() : null;
                var inputs = el.TryGetProperty("inputs", out var inpEl) && inpEl.ValueKind == JsonValueKind.Array
                    ? inpEl.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray()
                    : Array.Empty<string>();
                if (!string.IsNullOrWhiteSpace(animName))
                    byAnim.TryAdd(animName, new MoveListEntry(id, name, nameZh, cat, inputs, animName, weaponSlot, order++));
            }
        }
        return new MoveListDoc(charName, charNameZh, byAnim);
    }

    private static int ExportStudioPack(Dictionary<string, string> opts)
    {
        string charCode = RequireArg(opts, "char").ToUpperInvariant();
        string mk11GameDir = RequirePath(opts, "mk11-game-dir");
        string mk11ArchiveDir = RequirePath(opts, "mk11-archive-dir");
        string cerimBindingsPath = RequirePath(opts, "cerim-bindings");
        string outDir = RequirePath(opts, "out");
        opts.TryGetValue("gears", out string? explicitGears);
        opts.TryGetValue("filter", out string? filterPattern);
        bool allAnims = opts.ContainsKey("all-anims");
        int maxTexRes = opts.TryGetValue("tex-max-res", out string? resStr) && int.TryParse(resStr, out int r)
            ? Math.Clamp(r, 128, 1024)
            : 512;

        Regex? filterRegex = !string.IsNullOrWhiteSpace(filterPattern)
            ? new Regex(filterPattern, RegexOptions.IgnoreCase)
            : null;

        string oodlePath = Path.Combine(mk11GameDir, "Binaries", "Retail", "oo2core_5_win64.dll");
        string charXxxPath = Path.Combine(mk11GameDir, "Asset", $"CHAR_{charCode}_ScriptAssets.xxx");
        string gearXxxPath = Path.Combine(mk11GameDir, "Asset", $"GEARASSETS_{charCode}_ScriptAssets.xxx");
        string gearPsfPath = Path.Combine(mk11GameDir, "Asset", $"GEARASSETS_{charCode}_ScriptAssets.psf");
        string webPublicDir = Path.Combine(mk11ArchiveDir, "web", "public");
        string surfacesRoot = Path.Combine(webPublicDir, "surfaces");
        string surfacesIndexPath = Path.Combine(surfacesRoot, charCode, "index.json");
        string charGlbPath = FindCharacterGlb(webPublicDir, charCode);

        Mk11Oodle.Init(oodlePath);
        var charPkg = new Mk11Package(charXxxPath);
        var gearPkg = new Mk11Package(gearXxxPath);
        using var gearPsf = new Mk11PsfArchive(gearPkg, gearPsfPath);
        var surfaceIndex = new Mk11SurfaceIndex(surfacesIndexPath, charCode);
        var moveList = LoadMoveList(webPublicDir, charCode);
        var srcRig = RigHierarchy.LoadFromGlb(charGlbPath);
        var cerimRig = RigHierarchy.LoadFromCerimBindings(cerimBindingsPath);

        string weaponsDir = Path.Combine(outDir, "weapons");
        string motionsDir = Path.Combine(outDir, "motions");
        Directory.CreateDirectory(weaponsDir);
        Directory.CreateDirectory(motionsDir);

        // 1. Export weapon GLBs
        var gearMeshes = SelectDefaultGearMeshes(gearPkg, surfaceIndex, explicitGears);
        var weaponEntries = new List<object>();
        Console.WriteLine($"[MK11:{charCode}] Exporting {gearMeshes.Count} weapon GLBs...");
        foreach (string gearName in gearMeshes)
        {
            try
            {
                var mesh = Mk11SkeletalMeshParser.ParseMesh(gearPkg, gearPsf, gearName, 0);
                surfaceIndex.Meshes.TryGetValue(gearName, out var mats);
                var baked = (mats ?? new List<SurfaceMaterialEntry>())
                    .Select(m => surfaceIndex.BakeGltfMaterial(surfacesRoot, m, maxTexRes))
                    .ToList();
                var glb = GlbWriter.BuildWeaponGlb(mesh, baked);
                string relPath = $"weapons/{gearName}.glb";
                File.WriteAllBytes(Path.Combine(outDir, relPath), glb.GlbBytes);
                Vector3 size = glb.Max - glb.Min;
                weaponEntries.Add(new
                {
                    id = gearName,
                    name = gearName,
                    url = $"/mk11/{charCode}/{relPath}",
                    vertices = glb.VertexCount,
                    triangles = glb.TriangleCount,
                    size = new[] { MathF.Round(size.X, 3), MathF.Round(size.Y, 3), MathF.Round(size.Z, 3) },
                });
                Console.WriteLine($"  Weapon {gearName,-32} verts={glb.VertexCount,5} tris={glb.TriangleCount,5} size=({size.X:F2},{size.Y:F2},{size.Z:F2})m");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  [WARN] Skipped weapon {gearName}: {ex.Message}");
            }
        }

        // 2. Decode & pair all AnimSequences
        var decodedByKey = new Dictionary<string, Mk11AnimClip>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<(string Outer, string Name, bool HasHips)>();
        foreach (var exp in charPkg.Exports.Where(e => charPkg.GetClassName(e) == "AnimSequence"))
        {
            try
            {
                var clip = Mk11AnimDecoder.DecodeExport(charPkg, exp);
                bool hasHips = clip.FindTrack("Hips") != null;
                decodedByKey[clip.FullKey] = clip;
                entries.Add((clip.OuterName, clip.Name, hasHips));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  [WARN] Skipped anim {exp.ObjectName}: {ex.Message}");
            }
        }

        var companionMap = PairCompanionAnimations(entries);
        var combatOuterSet = new HashSet<string>(DefaultCombatOuters, StringComparer.OrdinalIgnoreCase);
        var motionEntries = new List<object>();
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var matchedMoveAnims = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var orderedEntries = entries
            .Where(e => e.HasHips)
            .OrderByDescending(e => moveList.ByAnimName.ContainsKey(e.Name))
            .ThenBy(e => combatOuterSet.Contains(e.Outer) ? 0 : 1)
            .ThenBy(e => e.Outer, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var entry in orderedEntries)
        {
            string fullKey = string.IsNullOrEmpty(entry.Outer) ? entry.Name : $"{entry.Outer}.{entry.Name}";
            bool hasMove = moveList.ByAnimName.TryGetValue(entry.Name, out var moveEntry) && matchedMoveAnims.Add(entry.Name);
            bool inCombatOuter = string.IsNullOrEmpty(entry.Outer) || combatOuterSet.Contains(entry.Outer);
            if (!allAnims && !hasMove && !inCombatOuter)
                continue;
            if (filterRegex != null && !filterRegex.IsMatch(fullKey) && !(hasMove && filterRegex.IsMatch(moveEntry!.Name)))
                continue;

            var charClip = decodedByKey[fullKey];
            if (charClip.NumFrames < 2) continue;

            var compList = companionMap.TryGetValue(fullKey, out var keys)
                ? keys.Where(decodedByKey.ContainsKey).Select(k => decodedByKey[k]).ToList()
                : new List<Mk11AnimClip>();

            string baseId = Regex.Replace(fullKey, @"[^A-Za-z0-9._-]+", "_").Replace('.', '_');
            string clipId = baseId;
            int suffix = 2;
            while (!usedIds.Add(clipId)) clipId = $"{baseId}_{suffix++}";

            var retargeted = CerimRetargeter.RetargetForStudio(clipId, charCode, srcRig, cerimRig, charClip, compList);
            string relPath = $"motions/{clipId}.json";
            File.WriteAllText(Path.Combine(outDir, relPath), CerimRetargeter.SerializeStudioClipJson(retargeted), new UTF8Encoding(false));

            motionEntries.Add(new
            {
                id = retargeted.Id,
                name = charClip.Name,
                sourceAnim = retargeted.SourceAnim,
                category = retargeted.Category,
                url = $"/mk11/{charCode}/{relPath}",
                frames = retargeted.FrameCount,
                fps = retargeted.Fps,
                duration = MathF.Round(retargeted.Duration, 3),
                rootDisplacementZ = retargeted.RootDisplacementZ,
                maxDisplacement = retargeted.MaxDisplacement,
                maxHipsLiftY = retargeted.MaxHipsLiftY,
                weaponTrackKeys = retargeted.WeaponTracks.Select(w => w.CompanionKey).ToArray(),
                peaks = retargeted.PeakTimes,
                inMoveList = hasMove,
                moveListId = hasMove ? moveEntry!.Id : null,
                moveName = hasMove ? moveEntry!.Name : null,
                moveNameZh = hasMove ? FormatMoveZh(moveEntry!.Name, moveEntry.NameZh, moveEntry.Inputs) : null,
                moveCategory = hasMove ? moveEntry!.Category : null,
                inputs = hasMove ? moveEntry!.Inputs : Array.Empty<string>(),
                weaponSlot = hasMove ? moveEntry!.WeaponSlot : null,
                moveOrder = hasMove ? moveEntry!.Order : (int?)null,
            });
        }

        var catalog = new
        {
            format = "cerim.mk11-workshop/1",
            charCode,
            charName = moveList.CharName,
            charNameZh = moveList.CharNameZh,
            weapons = weaponEntries,
            motions = motionEntries,
        };
        File.WriteAllText(
            Path.Combine(outDir, "catalog.json"),
            JsonSerializer.Serialize(catalog, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));

        Console.WriteLine($"[MK11:{charCode}] Done: {weaponEntries.Count} weapons, {motionEntries.Count} motions -> catalog.json");
        return 0;
    }

    private static int RunSelfTests()
    {
        int passed = 0;
        void Check(bool cond, string label)
        {
            if (!cond) throw new Exception("Self-test failed: " + label);
            passed++;
        }

        // 1. Companion animation pairing heuristic (longest-prefix match)
        var pairs = PairCompanionAnimations(new[]
        {
            ("Attacks", "BackPunch_1", true),
            ("Attacks", "BackPunch_1_Katana", false),
            ("Attacks", "BackPunch_1_2ndBackKick", true),
            ("Attacks", "BackPunch_1_2ndBackKick_Katana", false),
            ("Specialmoves", "Spear", true),
            ("Specialmoves", "Spear_Chain", false),
            ("Specialmoves", "Spear_Kunai", false),
        });
        Check(PreviewLinks.Allowed("RAN","BackPunch_2_2ndSpec_Miss") &&
              PreviewLinks.Allowed("RAN","BackPunch_2_2ndSpec_Hit") &&
              !PreviewLinks.Allowed("RAN","BackPunch_2_2ndSpec_Hit_Victim"), "linked intermediate sequence");
        Check(PreviewLinks.Allowed("KAN","BackKick_3"), "linked opener");
        Check(PreviewLinks.Allowed("MIL","BackKick_3_2ndFrontKick") && PreviewLinks.Allowed("MIL","BackPunch_3_2ndFrontKick"), "linked endings");
        Check(!PreviewLinks.Allowed("KIT","Stance") && !PreviewLinks.Allowed("MIL","../unknown"), "reject unrelated preview bindings");
        Check(pairs["Attacks.BackPunch_1"].SequenceEqual(new[] { "Attacks.BackPunch_1_Katana" }),
            "Companion pairing keeps Hips follow-ups separate and pairs only direct prop tracks");
        Check(pairs["Attacks.BackPunch_1_2ndBackKick"].SequenceEqual(new[] { "Attacks.BackPunch_1_2ndBackKick_Katana" }),
            "Longest-prefix pairing assigns follow-up weapon track to follow-up anim");
        Check(pairs["Specialmoves.Spear"].Count == 2,
            "Multiple companion prop tracks paired cleanly");

        // 2. GlbWriter magic, alignment, and valid JSON chunk
        var mesh = new Mk11SkeletalMeshData
        {
            Name = "TestWeapon",
            Skeleton = new Mk11SkeletonData(new[] { "Root" }, new short[] { -1 }, new[] { Vector3.Zero }, new[] { Quaternion.Identity }),
            Positions = new[] { new Vector3(0, 0, 0), new Vector3(100, 0, 0), new Vector3(0, 100, 0) },
            Normals = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ },
            UVs = new[] { Vector2.Zero, Vector2.UnitX, Vector2.UnitY },
            Indices = new ushort[] { 0, 1, 2 },
            Joints = new ushort[12],
            Weights = new byte[12],
        };
        mesh.Sections.Add(new Mk11MeshSection(0, 0, 1));
        mesh.MaterialNames.Add("mat0");

        byte[] png = Mk11PngWriter.EncodeRgba(new byte[] { 255, 0, 0, 255 }, 1, 1);
        var glb = GlbWriter.BuildWeaponGlb(mesh, new[] { new BakedGltfTextures(png, null, null, null, 0f) });
        Check(glb.GlbBytes.Length % 4 == 0, "GLB total length 4-byte aligned");
        Check(BitConverter.ToUInt32(glb.GlbBytes, 0) == 0x46546C67u, "GLB magic is glTF");
        Check(BitConverter.ToUInt32(glb.GlbBytes, 4) == 2u, "GLB version 2");
        Check(BitConverter.ToUInt32(glb.GlbBytes, 8) == (uint)glb.GlbBytes.Length, "GLB total length header matches");
        int jsonLen = BitConverter.ToInt32(glb.GlbBytes, 12);
        string jsonText = Encoding.UTF8.GetString(glb.GlbBytes, 20, jsonLen);
        using (var doc = JsonDocument.Parse(jsonText))
        {
            Check(doc.RootElement.GetProperty("asset").GetProperty("version").GetString() == "2.0", "glTF JSON asset version 2.0");
            Check(doc.RootElement.GetProperty("meshes").GetArrayLength() == 1, "glTF JSON has 1 mesh");
            Check(doc.RootElement.GetProperty("textures").GetArrayLength() == 1, "glTF JSON embeds PNG texture");
        }

        // 3. Minimal CerimRetargeter -> cerim.motion/1 round-trip
        var srcRig = BuildMinimalMk11Rig();
        var cerimRig = BuildMinimalCerimRig();
        var anim = new Mk11AnimClip("Attacks", "TestSlash", 0.5f, 31, new List<Mk11AnimTrack>
        {
            new("position_locator", null, null, new[] { 0f, 0.5f }, new[] { 0f, 0f, 0f, 0f, 0f, 1.2f }),
            new("RightArm", new[] { 0f, 0.5f }, new[] { 0f, 0f, 0f, 1f, 0f, 0f, 0.382683f, 0.92388f }, null, null),
        });
        var prop = new Mk11AnimClip("Attacks", "TestSlash_Katana", 0.5f, 31, new List<Mk11AnimTrack>
        {
            new("Root", new[] { 0f, 0.5f }, new[] { 0f, 0f, 0f, 1f, 0f, 0.707107f, 0f, 0.707107f },
                new[] { 0f, 0.5f }, new[] { 0.2f, 1.0f, 0.1f, 0.2f, 1.0f, 1.3f }),
        });
        var ret = CerimRetargeter.RetargetForStudio("Attacks_TestSlash", "TST", srcRig, cerimRig, anim, new[] { prop });
        string motionJson = CerimRetargeter.SerializeStudioClipJson(ret);
        using (var mdoc = JsonDocument.Parse(motionJson))
        {
            Check(mdoc.RootElement.GetProperty("format").GetString() == "cerim.motion/1", "Output format is cerim.motion/1");
            Check(mdoc.RootElement.GetProperty("clip").GetProperty("tracks").GetArrayLength() == 1 + CerimRetargeter.BoneMapping.Length,
                "Clip has exact 22 playerRig tracks (pelvis pos + 21 bone quats)");
            Check(!mdoc.RootElement.GetProperty("mk11").TryGetProperty("weaponTrackKeys", out _) &&
                  mdoc.RootElement.GetProperty("mk11").GetProperty("weaponTracks").TryGetProperty("Attacks.TestSlash_Katana", out _),
                "mk11 metadata carries paired companion weapon track");
            Check(Math.Abs(mdoc.RootElement.GetProperty("mk11").GetProperty("rootDisplacementZ").GetSingle() - 1.2f) < 0.01f,
                "mk11 metadata preserves root displacement Z");
        }

        // 4. Move-list Chinese formatter
        Check(FormatMoveZh("Spear", "夺命飞镖", new[] { "B", "F", "1" }) == "夺命飞镖", "FormatMoveZh prefers explicit nameZh");
        Check(FormatMoveZh("Kombo F,4,2", null, new[] { "F", "4", "2" }) == "连段 →42", "FormatMoveZh formats Kombo inputs");
        Check(FormatMoveZh("Back Back Punch (B,2)", null, new[] { "B", "2" }) == "后重拳 (←2)", "FormatMoveZh formats normal attack");

        // Both wrists, prop and actor undergo the same travel and rotation.
        var orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        var origin = new Vector3(-4, 2, 3);
        var grip = new float[10];
        GripContacts.Store(grip, origin + Vector3.UnitX, origin - Vector3.UnitX, orientation, origin, orientation);
        Check(grip.Take(4).SequenceEqual(new[] { 0f, 0f, 0f, 1f }), "wrist relative rotation");
        Check(grip.Skip(4).SequenceEqual(new[] { 0f, 0f, 1f, 0f, 0f, -1f }), "palm coordinates cancel travel");

        Console.WriteLine($"PASS · Mk11StudioTool self-test ({passed} assertions)");
        return 0;
    }

    private static RigHierarchy BuildMinimalMk11Rig()
    {
        var nodes = new (string name, int p, float y)[]
        {
            ("Hips", -1, 1.0f), ("Spine", 0, 0.1f), ("Spine1", 1, 0.1f), ("Spine2", 2, 0.1f), ("Spine3", 3, 0.1f),
            ("Neck", 4, 0.1f), ("Neck1", 5, 0.05f), ("Head", 6, 0.1f),
            ("LeftShoulder", 4, 0f), ("LeftArm", 8, 0f), ("LeftForeArm", 9, 0f), ("LeftHand", 10, 0f),
            ("RightShoulder", 4, 0f), ("RightArm", 12, 0f), ("RightForeArm", 13, 0f), ("RightHand", 14, 0f),
            ("LeftUpLeg", 0, -0.1f), ("LeftLeg", 16, -0.4f), ("LeftFoot", 17, -0.4f),
            ("RightUpLeg", 0, -0.1f), ("RightLeg", 19, -0.4f), ("RightFoot", 20, -0.4f),
        };
        var rig = new RigHierarchy();
        foreach (var (name, p, y) in nodes)
        {
            int idx = rig.Nodes.Count;
            rig.Nodes.Add(new RigNode(name, p, new Vector3(0, y, 0), Quaternion.Identity));
            rig.IndexByName[name] = idx;
        }
        typeof(RigHierarchy).GetMethod("ComputeRestWorld", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(rig, null);
        return rig;
    }

    private static RigHierarchy BuildMinimalCerimRig()
    {
        var nodes = new (string name, int p, float y)[]
        {
            ("spineC1_mainJoint1_JNT", -1, 1.0f), ("spineC1_mainJoint2_JNT", 0, 0.1f),
            ("spineC1_mainJoint3_JNT", 1, 0.1f), ("spineC1_mainJoint4_JNT", 2, 0.1f),
            ("neckC1_base1_JNT", 3, 0.1f), ("neckC1_base2_JNT", 4, 0.05f), ("headC1_base1_JNT", 5, 0.1f),
            ("shoulderL1_base1_JNT", 3, 0f), ("armL1_mainJoint1_JNT", 7, 0f), ("armL1_mainJoint2_JNT", 8, 0f), ("armL1_mainJoint3_JNT", 9, 0f),
            ("shoulderR1_base1_JNT", 3, 0f), ("armR1_mainJoint1_JNT", 11, 0f), ("armR1_mainJoint2_JNT", 12, 0f), ("armR1_mainJoint3_JNT", 13, 0f),
            ("legL1_mainJoint1_JNT", 0, -0.1f), ("legL1_mainJoint2_JNT", 15, -0.4f), ("legL1_mainJoint3_JNT", 16, -0.4f),
            ("legR1_mainJoint1_JNT", 0, -0.1f), ("legR1_mainJoint2_JNT", 18, -0.4f), ("legR1_mainJoint3_JNT", 19, -0.4f),
        };
        var rig = new RigHierarchy();
        foreach (var (name, p, y) in nodes)
        {
            int idx = rig.Nodes.Count;
            rig.Nodes.Add(new RigNode(name, p, new Vector3(0, y, 0), Quaternion.Identity));
            rig.IndexByName[name] = idx;
        }
        typeof(RigHierarchy).GetMethod("ComputeRestWorld", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(rig, null);
        return rig;
    }
}
