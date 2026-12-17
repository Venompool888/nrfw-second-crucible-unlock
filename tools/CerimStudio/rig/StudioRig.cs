using AssetsTools.NET;
using AssetsTools.NET.Extra;
using SharpGLTF.Schema2;
using System.Numerics;
using System.Text.Json;

namespace CerimStudio;

// Read only the player's binding data. The studio assembles meshes from the local catalog.
internal static partial class StudioRig
{
    public static int ReadStudioRig(string aaDir, string catalogRoot, string folder)
    {
        using var profile = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "wardrobe.json")));
        var actor = profile.RootElement;
        if (actor.GetProperty("gender").GetString() != "Male")
            throw new InvalidDataException("当前工作区的基础网格与角色体型不匹配。");

        var am = new AssetsManager { UseQuickLookup = true };
        AssetsFileInstance Bundle(string prefix) => am.LoadAssetsFileFromBundle(
            am.LoadBundleFile(Directory.GetFiles(aaDir, prefix + "_assets_all_*.bundle").Single(), false), 0, false);
        var pool = Bundle("pooled_prefabs");
        var files = new[] { pool, Bundle("duplicateassetisolation"), Bundle("qdb"), Bundle("world"), Bundle("static") };
        AssetsFileInstance? Resolve(AssetsFileInstance src, int id)
        {
            if (id == 0) return src;
            if (id < 0 || id > src.file.Metadata.Externals.Count) return null;
            var path = src.file.Metadata.Externals[id - 1].PathName;
            return files!.FirstOrDefault(f => path.Contains(f.name, StringComparison.OrdinalIgnoreCase));
        }
        var catalog = am.GetBaseField(pool, pool.file.GetAssetsOfType(AssetClassID.AssetBundle).Single())["m_Container"]["Array"].Children;
        long Prefab(string name) => catalog.Single(e => Path.GetFileNameWithoutExtension(e["first"].AsString)
            .Equals(name, StringComparison.OrdinalIgnoreCase))["second"]["asset"]["m_PathID"].AsLong;
        AssetTypeValueField Read(long id) => am.GetBaseField(pool, pool.file.GetAssetInfo(id));
        long Id(AssetTypeValueField ptr) => ptr["m_FileID"].AsInt == 0 && ptr["m_PathID"].AsLong != 0
            ? ptr["m_PathID"].AsLong : throw new InvalidDataException("角色预制体存在无法解析的外部引用。");
        AssetTypeValueField Go(AssetTypeValueField tr) => Read(Id(tr["m_GameObject"]));
        string BoneName(AssetTypeValueField ptr) => Go(Read(Id(ptr)))["m_Name"].AsString;
        IEnumerable<AssetTypeValueField> Components(AssetTypeValueField go, AssetClassID type) =>
            go["m_Component"]["Array"].Children.Select(c => pool.file.GetAssetInfo(Id(c["component"])))
                .Where(i => i.TypeId == (int)type).Select(i => am.GetBaseField(pool, i));
        IEnumerable<AssetTypeValueField> Children(AssetTypeValueField go) =>
            Components(go, AssetClassID.Transform).Single()["m_Children"]["Array"].Children.Select(c => Read(Id(c)));
        AssetTypeValueField Child(AssetTypeValueField parent, params string[] path) =>
            path.Aggregate(parent, (go, name) => Children(go).Select(Go).Single(c => c["m_Name"].AsString == name));

        long heroId = Prefab("heroView");
        var hero = Read(heroId);
        var avatar = Child(hero, "humanoidAvatar");
        var rig = Child(avatar, "rigs", "baseHero", "playerRig");
        var map = Components(avatar, AssetClassID.MonoBehaviour).Single(c => !c["JointsMapping"].IsDummy);
        var joints = map["JointsMapping"]["Array"].Children.ToDictionary(j => j["JointType"].AsInt, j => BoneName(j["Joint"]));
        var bones = new List<object>();
        void Bone(AssetTypeValueField tr, string? parent)
        {
            var go = Go(tr);
            var name = go["m_Name"].AsString;
            var t = tr["m_LocalPosition"];
            var r = tr["m_LocalRotation"];
            var s = tr["m_LocalScale"];
            // Same Unity → glTF convention as the catalog (reflection on the X axis).
            bones.Add(new { name, parent, position = new[] { -t["x"].AsFloat, t["y"].AsFloat, t["z"].AsFloat },
                rotation = new[] { r["x"].AsFloat, -r["y"].AsFloat, -r["z"].AsFloat, r["w"].AsFloat },
                scale = new[] { s["x"].AsFloat, s["y"].AsFloat, s["z"].AsFloat } });
            foreach (var next in Children(go))
                if (Go(next)["m_IsActive"].AsByte != 0) Bone(next, name);
        }
        Bone(Components(Child(rig, "Skeleton_GRP"), AssetClassID.Transform).Single(), null);

        int armor = 0, elements = 0;
        var bindings = new Dictionary<string, string[]>();
        var chains = new Dictionary<string, string>();
        var masks = new Dictionary<string, int>();
        foreach (var slot in actor.GetProperty("slots").EnumerateObject())
        {
            if (slot.Value.ValueKind == JsonValueKind.Null) throw new InvalidDataException("本次造型需要完整的四件衣物。");
            var wearable = Read(Prefab(slot.Value.GetProperty("prefabName").GetString()!));
            foreach (var mb in Components(wearable, AssetClassID.MonoBehaviour))
            {
                armor |= mb["ArmorMask"].IsDummy ? 0 : mb["ArmorMask"].AsInt;
                elements |= mb["ElementMask"].IsDummy ? 0 : mb["ElementMask"].AsInt;
                if (!mb["ModelElements"].IsDummy)
                    foreach (var e in mb["ModelElements"]["Array"].Children)
                        masks[Read(Id(e["ElementGameObject"]))["m_Name"].AsString] = e["Element"].AsInt;
                if (mb["MeshesInfo"].IsDummy) continue;
                foreach (var item in mb["MeshesInfo"]["Array"].Children)
                {
                    var smr = Read(Id(item["skinnedMesh"]));
                    var name = Go(smr)["m_Name"].AsString;
                    if (!name.EndsWith("_MDL", StringComparison.Ordinal)) continue;
                    var local = smr["m_Bones"]["Array"].Children;
                    bindings.Add(name, item["SkinningJoints"]["Array"].Children.Select((j, i) =>
                        j.AsInt < 0 ? BoneName(local[i]) : joints[j.AsInt]).ToArray());
                }
                foreach (var ec in mb["ExtraChains"]["Array"].Children)
                    chains.Add(BoneName(ec["chainRoot"]), joints[ec["Joint"].AsInt]);
            }
        }

        // Keep only the triangles still visible under the combined wardrobe. Match by rest
        // position, since the catalog's GLB index order is different from the Unity mesh.
        const string baseFile = "npcTutorialBosunFightData.glb";
        var shared = ModelRoot.Load(Path.Combine(catalogRoot, "models", "enemies", baseFile));
        var visible = new Dictionary<string, int[]>();
        foreach (string name in new[] { "body_MDL", "head_MDL" })
        {
            var go = Child(rig, "model_GRP", "male_GRP", name);
            var ptr = Components(go, AssetClassID.SkinnedMeshRenderer).Single()["m_Mesh"];
            var af = Resolve(pool, ptr["m_FileID"].AsInt)!;
            var mesh = ReadMask(af, am.GetBaseField(af, af.file.GetAssetInfo(ptr["m_PathID"].AsLong)));
            var hidden = new HashSet<Vector3>();
            for (int i = 0; i < mesh.Vertices.Length; i++)
                if ((mesh.VertexArmorBits[i] & armor) != 0) hidden.Add(mesh.Vertices[i]);
            var prim = shared.LogicalMeshes.Single(m => m.Name == name).Primitives.Single();
            var pos = prim.GetVertexAccessor("POSITION").AsVector3Array();
            var refVertices = new HashSet<Vector3>(mesh.Vertices);
            if (pos.Any(p => !refVertices.Contains(p))) throw new InvalidDataException("图鉴基础网格与 playerRig 不同版本。");
            visible[name] = prim.GetTriangleIndices().SelectMany(tri =>
            {
                var indices = new[] { tri.A, tri.B, tri.C };
                return indices.Count(i => hidden.Contains(pos[i])) < 2 ? indices : Array.Empty<int>();
            }).ToArray();
        }
        // Retain the actual parameters, input thresholds and nested layers, not just
        // the four representative states sampled above. No AnimationClip data is copied.
        var graph = new List<object>();
        var ids = new Dictionary<(string, long), int>();
        AssetTypeValueField? Follow(AssetsFileInstance af, AssetTypeValueField ptr)
        {
            if (ptr.IsDummy || ptr["m_PathID"].IsDummy || ptr["m_PathID"].AsLong == 0) return null;
            var target = Resolve(af, ptr["m_FileID"].AsInt);
            var info = target?.file.GetAssetInfo(ptr["m_PathID"].AsLong);
            return info == null ? null : am.GetBaseField(target!, info);
        }
        int? Visit(AssetsFileInstance from, AssetTypeValueField ptr)
        {
            if (ptr.IsDummy || ptr["m_PathID"].IsDummy || ptr["m_PathID"].AsLong == 0) return null;
            var af = Resolve(from, ptr["m_FileID"].AsInt);
            if (af == null) return null;
            var key = (af.name, ptr["m_PathID"].AsLong);
            if (ids.TryGetValue(key, out var prior)) return prior;
            var item = Follow(from, ptr);
            if (item == null) return null;
            int id = graph.Count;
            ids.Add(key, id);
            var inputs = new List<object>();
            string? RefName(string field) => Follow(af, item[field])?["m_Name"].AsString;
            graph.Add(new { id, name = item["m_Name"].AsString, x = RefName("Parameter") ?? RefName("m_parameterX"),
                y = RefName("m_parameterY"), clip = RefName("Clip"), inputs });
            if (!item["Inputs"].IsDummy)
                foreach (var edge in item["Inputs"]["Array"].Children)
                {
                    var v = edge["Value"];
                    float[]? at = v.IsDummy ? null : v.Children.Count == 2
                        ? new[] { v["x"].AsFloat, v["y"].AsFloat } : new[] { v.AsFloat };
                    inputs.Add(new { at, node = Visit(af, edge["Animation"]) });
                }
            return id;
        }
        var ground = Components(Child(hero, "states", "groundMovement"), AssetClassID.MonoBehaviour)
            .Single(c => !c["MovementAnimation"].IsDummy);
        if (Visit(pool, ground["MovementAnimation"]) != 0) throw new InvalidDataException("缺少玩家移动图。");
        File.WriteAllText(Path.Combine(folder, "movement.json"), JsonSerializer.Serialize(graph,
            new JsonSerializerOptions { WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }));
        var states = Children(Child(hero, "states")).Select(tr => Go(tr)["m_Name"].AsString).ToArray();
        var result = new { source = "heroView/humanoidAvatar/rigs/baseHero/playerRig", joints, bones, armor, elements,
            masks, chains, bindings, baseFile, visible, states };
        File.WriteAllText(Path.Combine(folder, "bindings.json"), JsonSerializer.Serialize(result));
        Console.WriteLine($"playerRig: {bones.Count} transforms / {joints.Count} mappings / {bindings.Count} wearable meshes");
        return 0;
    }
}
