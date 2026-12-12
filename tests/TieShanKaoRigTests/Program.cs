using UnityEngine;
using TieShanKao;
using Il2CppMoon.Forsaken;
using System.Text.Json;
using Bones = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.Transform>;

static void Check(bool ok, string text) { if (!ok) throw new Exception(text); }

static string FindRepoRoot()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        if (Directory.Exists(Path.Combine(dir.FullName, "src", "TieShanKao"))) return dir.FullName;
    return Environment.CurrentDirectory;
}

string repoRoot = FindRepoRoot();
var take = new Motion(File.OpenRead(Path.Combine(repoRoot, "src", "TieShanKao", "Assets", "TieShanKao.motion")));
// A minimal synthetic rig exercises driving the real skeleton directly without shipping any game models.
// With a local bindings export, replay its actual transforms and garment mappings instead.
static JsonDocument SyntheticFixture(Motion take)
{
    var bones = new List<object>();
    void Add(string name, string? parent, float x = 0, float y = 0) =>
        bones.Add(new { name, parent, position = new[] { x, y, 0f }, rotation = new[] { 0f, 0f, 0f, 1f } });
    Add("root_JNT", null);
    foreach (var name in take.Bones)
    {
        var parent = name switch
        {
            "armR1_mainJoint3_JNT" => "armR1_mainJoint2_JNT",
            "armR1_mainJoint2_JNT" => "armR1_mainJoint1_JNT",
            "armR1_mainJoint1_JNT" => "shoulderR1_base1_JNT",
            "shoulderR1_base1_JNT" => take.Bones[3],
            _ => "root_JNT"
        };
        Add(name, parent, name.StartsWith("armR") ? .25f : 0f, name == take.Bones[3] ? 1f : 0f);
    }
    Add("armR1_mainJoint3_SKN", "armR1_mainJoint3_JNT", .05f);
    var bindings = new
    {
        gloves_MDL = new[] { "armR1_mainJoint2_JNT", "armR1_mainJoint3_SKN" },
        pants_MDL = take.Bones.Take(3).ToArray(),
        torso_MDL = take.Bones
    };
    return JsonSerializer.SerializeToDocument(new { bones, bindings });
}

using var fixture = args.Length == 0 ? SyntheticFixture(take) : JsonDocument.Parse(File.ReadAllBytes(args[0]));
var d = fixture.RootElement;
var nodes = new Dictionary<string, Transform>();
foreach (var bone in d.GetProperty("bones").EnumerateArray())
{
    var key = bone.GetProperty("name").GetString()!;
    var node = nodes[key] = new GameObject(key).transform;
    var parent = bone.GetProperty("parent").GetString();
    if (parent != null) node.SetParent(nodes[parent], false, false);
    var p = bone.GetProperty("position"); var q = bone.GetProperty("rotation");
    node.localPosition = new(-p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle());
    node.localRotation = new(q[0].GetSingle(), -q[1].GetSingle(), -q[2].GetSingle(), q[3].GetSingle());
}

var hero = new HeroView();
var skins = new Dictionary<string, SkinnedMeshRenderer>();
var originals = new Dictionary<SkinnedMeshRenderer, Bones>();
var other = new SkinnedMeshRenderer { bones = new Bones(1) };
var spare = new GameObject("other player").transform;
var b0 = new Bones(1); b0[0] = spare; other.bones = b0; UnityEngine.Object.World.Add(other);

foreach (var binding in d.GetProperty("bindings").EnumerateObject())
{
    var data = binding.Value;
    var mesh = skins[binding.Name] = new SkinnedMeshRenderer();
    var array = new Bones(data.GetArrayLength());
    for (int j = 0; j < array.Length; j++)
    {
        var bone = data[j].GetString()!;
        array[j] = nodes.GetValueOrDefault(bone) ?? new GameObject(bone).transform;
    }
    originals[mesh] = array;
    mesh.bones = array;
    if (binding.Name != "gloves_MDL") hero.transform.renderers.Add(mesh);
    UnityEngine.Object.World.Add(mesh);
}

var rightWeaponView = (HeroWeaponView)hero.RightHandItemView;
var leftShieldView = new HeroShieldView();
hero.LeftHandItemView = leftShieldView;

var left = rightWeaponView.LeftWeaponRenderer;
var right = rightWeaponView.RightWeaponRenderer;
var hidden = new Renderer { enabled = false };
rightWeaponView.renderers.AddRange(new[] { right, hidden });

// Simulate a 2H weapon mesh re-parented onto RightHandWeaponSocket (outside HeroWeaponView)
// plus an extra socket-only sub-renderer and a pre-hidden trail renderer.
var reparentedWeaponRoot = new GameObject("greatswordRoot").transform;
var reparentedWeaponMesh = new SkinnedMeshRenderer();
var socketSubMesh = new Renderer();
var socketPreHidden = new Renderer { enabled = false };
reparentedWeaponRoot.renderers.AddRange(new Renderer[] { reparentedWeaponMesh, socketPreHidden });
rightWeaponView.RightHandWeaponTransform = reparentedWeaponRoot;
hero.RightHandWeaponSocket!.renderers.AddRange(new Renderer[] { reparentedWeaponMesh, socketSubMesh, socketPreHidden });

// Simulate a shield mesh re-parented onto LeftHandShieldSocket + Shield/FxHook/m_meshRenderers.
var shieldObj = new GameObject("shieldObj");
var shieldMesh = new Renderer();
var shieldFx = new Renderer();
shieldObj.transform.renderers.Add(shieldMesh);
leftShieldView.Shield = shieldObj;
leftShieldView.FxHook = new GameObject("shieldFx");
leftShieldView.FxHook.transform.renderers.Add(shieldFx);
leftShieldView.m_meshRenderers = new BonesWrapper(shieldMesh).Array;
hero.LeftHandShieldSocket!.renderers.Add(shieldMesh);

var root = nodes["root_JNT"];
var src = take.Bones.Select(k => nodes[k]).ToArray();
var idleHip = src[0].localPosition;
var idleRots = src.Select(j => j.localRotation).ToArray();
var buffer = new Quaternion[src.Length];
var armTip = nodes["armR1_mainJoint3_SKN"];
var startArmPos = armTip.position;
int baseGameObjects = UnityEngine.Object.World.OfType<GameObject>().Count();

// Expected hidden renderers: left, right, reparentedWeaponMesh, socketSubMesh, shieldMesh, shieldFx = 6 (pre-hidden excluded).
const int expectedHidden = 6;

// 1. Full playback and early interruption runs on the REAL skeleton.
foreach (var count in new[] { 901, 234 })
{
    int frame = 100;
    NativeRig rigRef;
    using (var rig = new NativeRig(hero, root, src, true, Console.WriteLine))
    {
        rigRef = rig;
        Check(!left.enabled && !right.enabled && !hidden.enabled, "hidden weapon item renderers");
        Check(!reparentedWeaponMesh.enabled && !socketSubMesh.enabled && !socketPreHidden.enabled, "hidden re-parented 2H weapon & socket");
        Check(!shieldMesh.enabled && !shieldFx.enabled, "hidden shield & fx");
        Check(skins["torso_MDL"].enabled && skins["pants_MDL"].enabled && skins["gloves_MDL"].enabled, "body & armor renderers stay visible");
        Check(rig.HiddenCount == expectedHidden, $"expected {expectedHidden} hidden renderers, got {rig.HiddenCount}");
        Check(UnityEngine.Object.World.OfType<GameObject>().Count() == baseGameObjects, "no proxy GameObjects created");
        foreach (var (mesh, bones) in originals)
            Check(mesh.bones.Values.SequenceEqual(bones.Values), "mesh bones never swapped");

        float max = 0;
        for (int i = 0; i < count; i++)
        {
            frame++;
            // Simulate PlayableGraph writing the idle pose onto the real skeleton each frame before NativeRig.Apply.
            src[0].localPosition = idleHip;
            for (int b = 0; b < src.Length; b++) src[b].localRotation = idleRots[b];

            float seconds = i / 75f;
            float weight = Math.Clamp(seconds / 0.12f, 0f, 1f);
            take.Sample(seconds, buffer, out var hip, out _, out _);
            if (i == 150)
            {
                right.enabled = true;
                reparentedWeaponMesh.enabled = true;
                shieldMesh.enabled = true;
            }

            bool applied = rig.Apply(frame, 1f / 75f, weight, hip, buffer);
            Check(applied, "applied once for frame");
            // Same-frame duplicate call (primary + fallback hook) must be ignored.
            Check(!rig.Apply(frame, 1f / 75f, weight, hip, buffer), "deduplicate same frame");

            Check(!left.enabled && !right.enabled && !hidden.enabled, "keep item renderers hidden");
            Check(!reparentedWeaponMesh.enabled && !socketSubMesh.enabled && !socketPreHidden.enabled, "keep re-parented weapon hidden");
            Check(!shieldMesh.enabled && !shieldFx.enabled, "keep shield hidden");
            Check(other.bones[0] == spare, "unrelated skin unchanged");
            if (weight >= 1f)
            {
                Check(Vector3.Distance(src[0].localPosition, hip) < 1e-5f, "pelvis driven directly");
                Check(1f - Math.Abs(Quaternion.Dot(src[0].localRotation, buffer[0])) < 1e-5f, "joint rotation driven directly");
            }
            max = Math.Max(max, Vector3.Distance(armTip.position, startArmPos));
        }

        // Paused frame guard: delta == 0f must not double-blend or advance AppliedFrames, while still enforcing hidden items.
        int beforePauseFrames = rig.AppliedFrames;
        var pausedHip = src[0].localPosition;
        right.enabled = true;
        reparentedWeaponMesh.enabled = true;
        take.Sample(0.06f, buffer, out var nextHip, out _, out _);
        Check(!rig.Apply(frame + 1, 0f, 0.5f, nextHip, buffer), "paused frame skipped");
        Check(rig.AppliedFrames == beforePauseFrames, "paused frame does not increment AppliedFrames");
        Check(src[0].localPosition == pausedHip, "paused frame does not double-lerp skeleton");
        Check(!right.enabled && !reparentedWeaponMesh.enabled, "paused frame still keeps held items hidden");

        // Clothing skin bone references still point directly to the animated real skeleton joints!
        Check(skins["gloves_MDL"].bones[1] == armTip && skins["torso_MDL"].bones[0] == src[0], "armor/clothing uses real animated skeleton");
        Console.WriteLine($"Max real hand travel {max:F3}m over {rig.AppliedFrames} frames");
        Check(max > .4f, "real arm movement");
    }
    Check(rigRef.RestoredCount == expectedHidden, "all hidden renderers restored");
    Check(left.enabled && right.enabled && !hidden.enabled, "restore item visibility");
    Check(reparentedWeaponMesh.enabled && socketSubMesh.enabled && !socketPreHidden.enabled, "restore 2H weapon & socket visibility");
    Check(shieldMesh.enabled && shieldFx.enabled, "restore shield & fx visibility");
    foreach (var (mesh, bones) in originals) Check(mesh.bones.Values.SequenceEqual(bones.Values), "bones intact after dispose");
}

// 2. Respect hideItems = false preference and idempotent Dispose.
using (var rig = new NativeRig(hero, root, src, false, Console.WriteLine))
{
    Check(left.enabled && right.enabled && reparentedWeaponMesh.enabled && shieldMesh.enabled && !hidden.enabled, "hideItems=false leaves held items visible");
    Check(rig.HiddenCount == 0, "zero hidden when disabled");
}
Check(left.enabled && right.enabled && reparentedWeaponMesh.enabled && shieldMesh.enabled && !hidden.enabled, "visibility intact after hideItems=false dispose");
Console.WriteLine("PASS: real skeleton, zero proxy rig, dedupe, pause guard, weapon/socket/shield visibility restore");

sealed class BonesWrapper
{
    public readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Renderer> Array;
    public BonesWrapper(Renderer r)
    {
        Array = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Renderer>(1);
        Array[0] = r;
    }
}
