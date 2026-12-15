using System.Text.Json;
using System.Text.RegularExpressions;
using System.Numerics;

namespace CerimStudio.Mk11;

// Local, read-only bindings. The browser cannot request arbitrary files,
// packages or animation names. No export path or original asset output.
internal static class PreviewLinks
{
    internal static readonly Dictionary<string,string[]> Required = new()
    {
        ["RAN"] = new[] { "BackPunch_2_2ndSpec_Miss", "BackPunch_2_2ndSpec_Hit" },
        ["KAN"] = new[] { "BackKick_3" },
        ["MIL"] = new[] { "BackPunch_3_2ndFrontKick", "BackKick_3_2ndFrontKick" },
    };

    internal static bool Allowed(string code, string name) =>
        Required.TryGetValue(code, out var names) && names.Contains(name, StringComparer.Ordinal);

    internal static int Run(string mode, string root, string code, string? link)
    {
        if (!Regex.IsMatch(code, @"\A[A-Z0-9]{3}\z") ||
            (mode == "--preview-link" && !Allowed(code, link ?? "")))
            throw new ArgumentException("Unknown preview binding.");
        Mk11Oodle.Init(Path.Combine(root, "Binaries", "Retail", "oo2core_5_win64.dll"));
        var pkg = new Mk11Package(Path.Combine(root, "Asset", $"CHAR_{code}_ScriptAssets.xxx"));
        var candidates = pkg.Exports.Where(e => e.OuterIndex > 0 && pkg.GetClassName(e) == "AnimSequence" &&
            pkg.GetObjectName(e.OuterIndex) is "Attacks" or "Movement" or "Specialmoves" or "Throws" or "Nav" or "Taunts" or "Finishers")
            .ToList();
        var clips = new List<Mk11AnimClip>();
        foreach (var e in candidates)
        {
            if (link != null && (pkg.GetObjectName(e.OuterIndex) != "Attacks" ||
                !(e.ObjectName == link || e.ObjectName.StartsWith(link + "_", StringComparison.Ordinal)))) continue;
            try { clips.Add(Mk11AnimDecoder.DecodeExport(pkg, e)); }
            catch (Exception) when (mode != "--preview-link" || e.ObjectName != link) { }
        }
        var pairs = Program.PairCompanionAnimations(clips.Select(c => (c.OuterName,c.Name,c.FindTrack("Hips") != null)));
        if (mode == "--preview-index")
        {
            var linked = clips.Where(c => c.OuterName == "Attacks" && Allowed(code,c.Name) && c.FindTrack("Hips") != null)
                .Select(c => new { name = c.Name, frames = c.NumFrames, duration = Math.Max(c.Duration, (c.NumFrames - 1)/60f) });
            var props = pairs.Where(p => p.Value.Count>0)
                .ToDictionary(p=>p.Key,p=>p.Value.Select(v=>v[(p.Key.Length+1)..]).Distinct().ToArray());
            Console.Write(JsonSerializer.Serialize(new {code,linked,props}));
            return 0;
        }
        if (mode == "--preview-grips")
        {
            Console.Write(JsonSerializer.Serialize(GripContacts.Measure(LoadBody(code), clips, pairs)));
            return 0;
        }
        return Preview(code, link!, clips, pairs);
    }

    private static RigHierarchy LoadBody(string code)
    {
        var dir = Path.Combine("web","public","assets",code,"meshes");
        using var cfg = JsonDocument.Parse(File.ReadAllText("studio.local.json"));
        var body = RigHierarchy.LoadFromGlb(Path.Combine(cfg.RootElement.GetProperty("mk11ArchiveDir").GetString()!,dir,code+"_SKIN_A.glb"));
        return body;
    }

    private static int Preview(string code, string link, List<Mk11AnimClip> clips, Dictionary<string,List<string>> pairs)
    {
        var source = clips.Single(c=>c.Name == link && c.FindTrack("Hips") != null);
        var body = LoadBody(code);
        var target = RigHierarchy.LoadFromCerimBindings(Path.Combine("work","bindings.json"));
        var props = clips.Where(c=>pairs[source.FullKey].Contains(c.FullKey)).ToList();
        var pose = CerimRetargeter.RetargetForStudio("linked_"+link,code,body,target,source,props);
        var view = new Dictionary<string,float[]>();
        // Per-joint offsets in the local viewer's bind space, at the exact
        // same sample times as the playerRig conversion. No source files
        // or reference animation files are written by this preview path.
        foreach (var bone in body.Nodes)
        {
            var tr = source.FindTrack(bone.Name);
            if (tr == null) continue;
            if (tr.RotTimes?.Length > 0)
            {
                var rotations = new float[pose.FrameCount*4];
                for (int i=0;i<pose.FrameCount;i++)
                {
                    var t = source.Duration*i/(pose.FrameCount-1);
                    var q = Mk11AnimDecoder.SampleQuat(tr.RotTimes,tr.RotValues,t,bone.RestRot);
                    q = Quaternion.Normalize(Quaternion.Conjugate(bone.RestRot)*q);
                    rotations[i*4]=q.X; rotations[i*4+1]=q.Y; rotations[i*4+2]=q.Z; rotations[i*4+3]=q.W;
                }
                view[bone.Name+".quaternion"]=rotations;
            }
            if (bone.Name=="Hips" && tr.TransTimes?.Length>0)
            {
                var offsets = new float[pose.FrameCount*3];
                for (int i=0;i<pose.FrameCount;i++)
                {
                    var t=source.Duration*i/(pose.FrameCount-1);
                    var p=Mk11AnimDecoder.SampleVec3(tr.TransTimes,tr.TransValues,t,bone.RestPos)-bone.RestPos;
                    offsets[i*3]=p.X; offsets[i*3+1]=p.Y; offsets[i*3+2]=p.Z;
                }
                view["Hips.position"]=offsets;
            }
        }
        Console.Write(CerimRetargeter.SerializeStudioClipJson(pose,view));
        return 0;
    }
}
