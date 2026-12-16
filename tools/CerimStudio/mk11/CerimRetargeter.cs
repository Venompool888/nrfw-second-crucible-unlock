#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace CerimStudio.Mk11;

internal sealed record RigNode(string Name, int ParentIndex, Vector3 RestPos, Quaternion RestRot);

internal sealed class RigHierarchy
{
    public List<RigNode> Nodes { get; } = new();
    public Dictionary<string, int> IndexByName { get; } = new(StringComparer.Ordinal);
    public Vector3[] RestWorldPos { get; private set; } = Array.Empty<Vector3>();
    public Quaternion[] RestWorldRot { get; private set; } = Array.Empty<Quaternion>();

    public static RigHierarchy LoadFromGlb(string glbPath)
    {
        byte[] buf = File.ReadAllBytes(glbPath);
        if (buf.Length < 20 || BitConverter.ToUInt32(buf, 0) != 0x46546C67u)
            throw new InvalidDataException("Invalid GLB file: " + Path.GetFileName(glbPath));
        int jsonLen = BitConverter.ToInt32(buf, 12);
        string jsonText = Encoding.UTF8.GetString(buf, 20, jsonLen);
        using var doc = JsonDocument.Parse(jsonText);
        var nodesArr = doc.RootElement.GetProperty("nodes");
        int count = nodesArr.GetArrayLength();

        var parents = new int[count];
        Array.Fill(parents, -1);
        for (int i = 0; i < count; i++)
        {
            if (nodesArr[i].TryGetProperty("children", out var ch))
                foreach (var c in ch.EnumerateArray()) parents[c.GetInt32()] = i;
        }

        var rig = new RigHierarchy();
        var visited = new bool[count];
        var oldToNew = new int[count];
        Array.Fill(oldToNew, -1);

        void Visit(int idx)
        {
            if (visited[idx]) return;
            if (parents[idx] >= 0) Visit(parents[idx]);
            visited[idx] = true;

            var el = nodesArr[idx];
            string name = el.TryGetProperty("name", out var nm) ? (nm.GetString() ?? $"Node_{idx}") : $"Node_{idx}";
            Vector3 t = Vector3.Zero;
            if (el.TryGetProperty("translation", out var te) && te.GetArrayLength() == 3)
                t = new Vector3(te[0].GetSingle(), te[1].GetSingle(), te[2].GetSingle());
            Quaternion r = Quaternion.Identity;
            if (el.TryGetProperty("rotation", out var re) && re.GetArrayLength() == 4)
                r = Quaternion.Normalize(new Quaternion(re[0].GetSingle(), re[1].GetSingle(), re[2].GetSingle(), re[3].GetSingle()));

            int newIdx = rig.Nodes.Count;
            oldToNew[idx] = newIdx;
            int pNew = parents[idx] >= 0 ? oldToNew[parents[idx]] : -1;
            rig.Nodes.Add(new RigNode(name, pNew, t, r));
            rig.IndexByName.TryAdd(name, newIdx);
        }

        for (int i = 0; i < count; i++) Visit(i);
        rig.ComputeRestWorld();
        return rig;
    }

    public static RigHierarchy LoadFromCerimBindings(string bindingsJsonPath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(bindingsJsonPath));
        var bones = doc.RootElement.GetProperty("bones");
        var rig = new RigHierarchy();
        foreach (var b in bones.EnumerateArray())
        {
            string name = b.GetProperty("name").GetString() ?? "";
            string? parentName = b.TryGetProperty("parent", out var pe) && pe.ValueKind == JsonValueKind.String
                ? pe.GetString()
                : null;
            var posArr = b.GetProperty("position");
            var rotArr = b.GetProperty("rotation");
            var t = new Vector3(posArr[0].GetSingle(), posArr[1].GetSingle(), posArr[2].GetSingle());
            var r = Quaternion.Normalize(new Quaternion(rotArr[0].GetSingle(), rotArr[1].GetSingle(), rotArr[2].GetSingle(), rotArr[3].GetSingle()));
            int pIdx = parentName != null && rig.IndexByName.TryGetValue(parentName, out int pi) ? pi : -1;
            int idx = rig.Nodes.Count;
            rig.Nodes.Add(new RigNode(name, pIdx, t, r));
            rig.IndexByName.TryAdd(name, idx);
        }
        rig.ComputeRestWorld();
        return rig;
    }

    private void ComputeRestWorld()
    {
        int n = Nodes.Count;
        RestWorldPos = new Vector3[n];
        RestWorldRot = new Quaternion[n];
        for (int i = 0; i < n; i++)
        {
            var node = Nodes[i];
            if (node.ParentIndex < 0)
            {
                RestWorldPos[i] = node.RestPos;
                RestWorldRot[i] = node.RestRot;
            }
            else
            {
                int p = node.ParentIndex;
                RestWorldPos[i] = RestWorldPos[p] + Vector3.Transform(node.RestPos, RestWorldRot[p]);
                RestWorldRot[i] = Quaternion.Normalize(RestWorldRot[p] * node.RestRot);
            }
        }
    }
}

internal sealed record RetargetedWeaponTrack(
    string CompanionKey,
    string BoneName,
    float[] Times,
    float[] Positions,
    float[] Rotations);

internal sealed record RetargetedStudioClip(
    string Id,
    string CharCode,
    string SourceAnim,
    string Category,
    int FrameCount,
    float Fps,
    float Duration,
    float RootDisplacementZ,
    float MaxDisplacement,
    float MaxHipsLiftY,
    float[] Times,
    float[] HipsPositions,
    Dictionary<string, float[]> BoneQuaternions,
    float[] RootMotionPositions,
    List<RetargetedWeaponTrack> WeaponTracks,
    float[] PeakTimes);

internal static class CerimRetargeter
{
    internal static readonly (string CerimBone, string Mk11Bone, string? Mk11RollChild)[] BoneMapping =
    {
        ("spineC1_mainJoint1_JNT", "Hips", null),
        ("spineC1_mainJoint2_JNT", "Spine", null),
        ("spineC1_mainJoint3_JNT", "Spine1", null),
        ("spineC1_mainJoint4_JNT", "Spine2", "Spine3"),
        ("neckC1_base1_JNT", "Neck", null),
        ("neckC1_base2_JNT", "Neck1", null),
        ("headC1_base1_JNT", "Head", null),
        ("shoulderL1_base1_JNT", "LeftShoulder", null),
        ("legL1_mainJoint1_JNT", "LeftUpLeg", "LeftUpLegRoll"),
        ("legL1_mainJoint2_JNT", "LeftLeg", "LeftLegRoll"),
        ("legL1_mainJoint3_JNT", "LeftFoot", null),
        ("armL1_mainJoint1_JNT", "LeftArm", "LeftArmRoll"),
        ("armL1_mainJoint2_JNT", "LeftForeArm", "LeftForeArmRoll"),
        ("armL1_mainJoint3_JNT", "LeftHand", null),
        ("shoulderR1_base1_JNT", "RightShoulder", null),
        ("legR1_mainJoint1_JNT", "RightUpLeg", "RightUpLegRoll"),
        ("legR1_mainJoint2_JNT", "RightLeg", "RightLegRoll"),
        ("legR1_mainJoint3_JNT", "RightFoot", null),
        ("armR1_mainJoint1_JNT", "RightArm", "RightArmRoll"),
        ("armR1_mainJoint2_JNT", "RightForeArm", "RightForeArmRoll"),
        ("armR1_mainJoint3_JNT", "RightHand", null),
    };

    internal static RetargetedStudioClip RetargetForStudio(
        string id,
        string charCode,
        RigHierarchy srcRig,
        RigHierarchy cerimRig,
        Mk11AnimClip charClip,
        IReadOnlyList<Mk11AnimClip> companionClips)
    {
        int frameCount = Math.Max(1, charClip.NumFrames);
        const float fps = 60f;
        float duration = frameCount > 1
            ? MathF.Max(charClip.Duration, (frameCount - 1) / fps)
            : 1f / fps;

        var mapByCerimIdx = new Dictionary<int, (string cerimBone, int mk11EffectiveIdx)>();
        foreach (var (cName, mName, rollName) in BoneMapping)
        {
            if (!cerimRig.IndexByName.TryGetValue(cName, out int cIdx))
                throw new InvalidDataException($"Missing Cerim bone '{cName}' in bindings.json.");
            if (!srcRig.IndexByName.TryGetValue(mName, out int mIdx))
                throw new InvalidDataException($"Missing MK11 bone '{mName}' in source skeleton.");
            int effIdx = rollName != null && srcRig.IndexByName.TryGetValue(rollName, out int ri) ? ri : mIdx;
            mapByCerimIdx[cIdx] = (cName, effIdx);
        }

        var cerimRefWorldRot = (Quaternion[])cerimRig.RestWorldRot.Clone();
        ApplyArmAPoseOffset(cerimRig, cerimRefWorldRot, "armL1_mainJoint1_JNT", +17f * MathF.PI / 180f);
        ApplyArmAPoseOffset(cerimRig, cerimRefWorldRot, "armR1_mainJoint1_JNT", -17f * MathF.PI / 180f);

        int srcHipsIdx = srcRig.IndexByName["Hips"];
        int srcRHIdx = srcRig.IndexByName["RightHand"];
        int srcLHIdx = srcRig.IndexByName["LeftHand"];
        int srcRFIdx = srcRig.IndexByName.GetValueOrDefault("RightFoot", srcHipsIdx);
        int srcLFIdx = srcRig.IndexByName.GetValueOrDefault("LeftFoot", srcHipsIdx);
        int cerimHipsIdx = cerimRig.IndexByName["spineC1_mainJoint1_JNT"];
        int cerimRHIdx = cerimRig.IndexByName["armR1_mainJoint3_JNT"];
        int cerimLHIdx = cerimRig.IndexByName["armL1_mainJoint3_JNT"];

        float hipScale = cerimRig.RestWorldPos[cerimHipsIdx].Y / MathF.Max(srcRig.RestWorldPos[srcHipsIdx].Y, 0.1f);
        Vector3 srcHipsRest = srcRig.RestWorldPos[srcHipsIdx];
        Vector3 cerimHipsRest = cerimRig.Nodes[cerimHipsIdx].RestPos;

        var posLocTrack = charClip.FindTrack("position_locator");
        var trackByBone = new Dictionary<string, Mk11AnimTrack>(StringComparer.Ordinal);
        foreach (var tr in charClip.Tracks) trackByBone.TryAdd(tr.BoneName, tr);

        Vector3 pl0 = posLocTrack != null
            ? Mk11AnimDecoder.SampleVec3(posLocTrack.TransTimes, posLocTrack.TransValues, 0f, Vector3.Zero)
            : Vector3.Zero;

        var times = new float[frameCount];
        var hipsPositions = new float[frameCount * 3];
        var rootMotionPositions = new float[frameCount * 3];
        var boneQuats = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (var m in BoneMapping)
            boneQuats[m.CerimBone] = new float[frameCount * 4];

        var companionSetup = companionClips.Select(cc =>
        {
            var wt = SelectPrimaryWeaponTrack(cc);
            return new
            {
                Clip = cc,
                Track = wt,
                Positions = new float[frameCount * 3],
                Rotations = new float[frameCount * 4],
            };
        }).Where(x => x.Track != null).ToList();

        int sn = srcRig.Nodes.Count;
        int cn = cerimRig.Nodes.Count;
        var srcWorldPos = new Vector3[sn];
        var srcWorldRot = new Quaternion[sn];
        var cerimWorldPos = new Vector3[cn];
        var cerimWorldRot = new Quaternion[cn];

        float maxDisp = 0f;
        float endDispZ = 0f;
        float maxLiftY = 0f;
        float minHipsY = float.PositiveInfinity;
        var limbSpeeds = new float[frameCount];
        Vector3 prevRH = default, prevLH = default, prevRF = default, prevLF = default;
        float dtStep = frameCount > 1 ? duration / (frameCount - 1) : 1f / fps;

        for (int f = 0; f < frameCount; f++)
        {
            float t = frameCount > 1 ? f * duration / (frameCount - 1) : 0f;
            float tSrc = frameCount > 1 ? f * charClip.Duration / (frameCount - 1) : 0f;
            times[f] = MathF.Round(t, 6);

            Vector3 pl = posLocTrack != null
                ? Mk11AnimDecoder.SampleVec3(posLocTrack.TransTimes, posLocTrack.TransValues, tSrc, pl0)
                : pl0;
            Vector3 plDelta = new(pl.X - pl0.X, 0f, pl.Z - pl0.Z);
            rootMotionPositions[f * 3 + 0] = MathF.Round(plDelta.X, 5);
            rootMotionPositions[f * 3 + 1] = 0f;
            rootMotionPositions[f * 3 + 2] = MathF.Round(plDelta.Z, 5);

            float horiz = MathF.Sqrt(plDelta.X * plDelta.X + plDelta.Z * plDelta.Z);
            if (horiz > maxDisp) maxDisp = horiz;
            if (f == frameCount - 1) endDispZ = plDelta.Z;

            // 1. Evaluate MK11 FK in glTF RH space with horizontal position_locator removed
            for (int i = 0; i < sn; i++)
            {
                var node = srcRig.Nodes[i];
                Vector3 lp = node.RestPos;
                Quaternion lr = node.RestRot;
                if (trackByBone.TryGetValue(node.Name, out var tr))
                {
                    if (tr.TransTimes != null && tr.TransTimes.Length > 0)
                        lp = Mk11AnimDecoder.SampleVec3(tr.TransTimes, tr.TransValues, tSrc, lp);
                    if (tr.RotTimes != null && tr.RotTimes.Length > 0)
                        lr = Mk11AnimDecoder.SampleQuat(tr.RotTimes, tr.RotValues, tSrc, lr);
                }
                if (i == srcHipsIdx)
                    lp = new Vector3(lp.X - pl.X, lp.Y, lp.Z - pl.Z);

                if (node.ParentIndex < 0)
                {
                    srcWorldPos[i] = lp;
                    srcWorldRot[i] = lr;
                }
                else
                {
                    int p = node.ParentIndex;
                    srcWorldPos[i] = srcWorldPos[p] + Vector3.Transform(lp, srcWorldRot[p]);
                    srcWorldRot[i] = Quaternion.Normalize(srcWorldRot[p] * lr);
                }
            }

            Vector3 srcHipsNow = srcWorldPos[srcHipsIdx];
            if (srcHipsNow.Y < minHipsY) minHipsY = srcHipsNow.Y;
            if (srcHipsNow.Y > maxLiftY) maxLiftY = srcHipsNow.Y;

            if (f > 0 && dtStep > 1e-5f)
            {
                float vRH = Vector3.Distance(srcWorldPos[srcRHIdx], prevRH) / dtStep;
                float vLH = Vector3.Distance(srcWorldPos[srcLHIdx], prevLH) / dtStep;
                float vRF = Vector3.Distance(srcWorldPos[srcRFIdx], prevRF) / dtStep;
                float vLF = Vector3.Distance(srcWorldPos[srcLFIdx], prevLF) / dtStep;
                limbSpeeds[f] = MathF.Max(MathF.Max(vRH, vLH), MathF.Max(vRF, vLF));
            }
            prevRH = srcWorldPos[srcRHIdx];
            prevLH = srcWorldPos[srcLHIdx];
            prevRF = srcWorldPos[srcRFIdx];
            prevLF = srcWorldPos[srcLFIdx];

            // 2. Retarget onto Cerim hierarchy directly in glTF RH space
            Vector3 cerimHipsLocal = cerimHipsRest + hipScale * (srcHipsNow - srcHipsRest);
            hipsPositions[f * 3 + 0] = MathF.Round(cerimHipsLocal.X, 5);
            hipsPositions[f * 3 + 1] = MathF.Round(cerimHipsLocal.Y, 5);
            hipsPositions[f * 3 + 2] = MathF.Round(cerimHipsLocal.Z, 5);

            for (int i = 0; i < cn; i++)
            {
                var node = cerimRig.Nodes[i];
                Vector3 lp = (i == cerimHipsIdx) ? cerimHipsLocal : node.RestPos;
                Quaternion lr = node.RestRot;

                if (mapByCerimIdx.TryGetValue(i, out var map))
                {
                    Quaternion srcAnimW = srcWorldRot[map.mk11EffectiveIdx];
                    Quaternion srcRestW = srcRig.RestWorldRot[map.mk11EffectiveIdx];
                    Quaternion deltaW = Quaternion.Normalize(srcAnimW * Quaternion.Conjugate(srcRestW));
                    Quaternion tgtW = Quaternion.Normalize(deltaW * cerimRefWorldRot[i]);
                    Quaternion parentW = node.ParentIndex >= 0 ? cerimWorldRot[node.ParentIndex] : Quaternion.Identity;
                    lr = Quaternion.Normalize(Quaternion.Conjugate(parentW) * tgtW);

                    var qArr = boneQuats[map.cerimBone];
                    if (f > 0)
                    {
                        int pi = (f - 1) * 4;
                        float dot = qArr[pi] * lr.X + qArr[pi + 1] * lr.Y + qArr[pi + 2] * lr.Z + qArr[pi + 3] * lr.W;
                        if (dot < 0f) lr = -lr;
                    }
                    qArr[f * 4 + 0] = MathF.Round(lr.X, 6);
                    qArr[f * 4 + 1] = MathF.Round(lr.Y, 6);
                    qArr[f * 4 + 2] = MathF.Round(lr.Z, 6);
                    qArr[f * 4 + 3] = MathF.Round(lr.W, 6);
                }

                if (node.ParentIndex < 0)
                {
                    cerimWorldPos[i] = lp;
                    cerimWorldRot[i] = lr;
                }
                else
                {
                    int p = node.ParentIndex;
                    cerimWorldPos[i] = cerimWorldPos[p] + Vector3.Transform(lp, cerimWorldRot[p]);
                    cerimWorldRot[i] = Quaternion.Normalize(cerimWorldRot[p] * lr);
                }
            }

            // 3. Hand-anchored 6DoF weapon tracks in glTF RH space
            Vector3 sRH = srcWorldPos[srcRHIdx];
            Vector3 sLH = srcWorldPos[srcLHIdx];
            Vector3 cRH = cerimWorldPos[cerimRHIdx];
            Vector3 cLH = cerimWorldPos[cerimLHIdx];

            foreach (var comp in companionSetup)
            {
                float wtTime = frameCount > 1 ? f * comp.Clip.Duration / (frameCount - 1) : 0f;
                Vector3 wp = Mk11AnimDecoder.SampleVec3(comp.Track!.TransTimes, comp.Track.TransValues, wtTime, Vector3.Zero);
                Quaternion wq = Mk11AnimDecoder.SampleQuat(comp.Track.RotTimes, comp.Track.RotValues, wtTime, Quaternion.Identity);
                Vector3 wRel = new(wp.X - pl.X, wp.Y, wp.Z - pl.Z);

                float dR = Vector3.Distance(wRel, sRH);
                float dL = Vector3.Distance(wRel, sLH);
                float wR = 1f / (dR + 0.08f);
                float wL = 1f / (dL + 0.08f);
                float wSum = wR + wL;
                wR /= wSum; wL /= wSum;

                Vector3 anchorSrc = sRH * wR + sLH * wL;
                Vector3 anchorTgt = cRH * wR + cLH * wL;
                Vector3 wTgt = anchorTgt + (wRel - anchorSrc);

                if (f > 0)
                {
                    int pi = (f - 1) * 4;
                    float dot = comp.Rotations[pi] * wq.X + comp.Rotations[pi + 1] * wq.Y +
                                comp.Rotations[pi + 2] * wq.Z + comp.Rotations[pi + 3] * wq.W;
                    if (dot < 0f) wq = -wq;
                }

                comp.Positions[f * 3 + 0] = MathF.Round(wTgt.X, 5);
                comp.Positions[f * 3 + 1] = MathF.Round(wTgt.Y, 5);
                comp.Positions[f * 3 + 2] = MathF.Round(wTgt.Z, 5);
                comp.Rotations[f * 4 + 0] = MathF.Round(wq.X, 6);
                comp.Rotations[f * 4 + 1] = MathF.Round(wq.Y, 6);
                comp.Rotations[f * 4 + 2] = MathF.Round(wq.Z, 6);
                comp.Rotations[f * 4 + 3] = MathF.Round(wq.W, 6);
            }
        }

        var weaponTracks = companionSetup.Select(c => new RetargetedWeaponTrack(
            c.Clip.FullKey,
            c.Track!.BoneName,
            times,
            c.Positions,
            c.Rotations)).ToList();

        float[] peakTimes = DetectVelocityPeaks(limbSpeeds, times);
        float hipsLift = float.IsFinite(minHipsY) ? MathF.Max(0f, maxLiftY - srcHipsRest.Y) : 0f;

        return new RetargetedStudioClip(
            id,
            charCode,
            charClip.FullKey,
            charClip.OuterName,
            frameCount,
            fps,
            duration,
            MathF.Round(endDispZ, 3),
            MathF.Round(maxDisp, 3),
            MathF.Round(hipsLift, 3),
            times,
            hipsPositions,
            boneQuats,
            rootMotionPositions,
            weaponTracks,
            peakTimes);
    }

    internal static Mk11AnimTrack? SelectPrimaryWeaponTrack(Mk11AnimClip clip)
    {
        var root = clip.FindTrack("Root");
        if (root != null && ((root.TransTimes?.Length ?? 0) > 0 || (root.RotTimes?.Length ?? 0) > 0))
            return root;
        return clip.Tracks.FirstOrDefault(t =>
            !string.Equals(t.BoneName, "position_locator", StringComparison.OrdinalIgnoreCase) &&
            ((t.TransTimes?.Length ?? 0) > 0 || (t.RotTimes?.Length ?? 0) > 0));
    }

    private static float[] DetectVelocityPeaks(float[] speeds, float[] times)
    {
        var peaks = new List<(float time, float speed)>();
        for (int i = 1; i < speeds.Length - 1; i++)
        {
            if (speeds[i] >= 3.5f && speeds[i] >= speeds[i - 1] && speeds[i] >= speeds[i + 1])
            {
                if (peaks.Count > 0 && times[i] - peaks[^1].time < 0.14f)
                {
                    if (speeds[i] > peaks[^1].speed)
                        peaks[^1] = (times[i], speeds[i]);
                }
                else
                {
                    peaks.Add((times[i], speeds[i]));
                }
            }
        }
        return peaks.OrderByDescending(p => p.speed).Take(4).OrderBy(p => p.time).Select(p => MathF.Round(p.time, 3)).ToArray();
    }

    private static void ApplyArmAPoseOffset(RigHierarchy rig, Quaternion[] worldRot, string armBoneName, float zAngleRad)
    {
        if (!rig.IndexByName.TryGetValue(armBoneName, out int armIdx)) return;
        Quaternion delta = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, zAngleRad);
        var affected = new bool[rig.Nodes.Count];
        affected[armIdx] = true;
        for (int i = 0; i < rig.Nodes.Count; i++)
        {
            int p = rig.Nodes[i].ParentIndex;
            if (p >= 0 && affected[p]) affected[i] = true;
            if (affected[i]) worldRot[i] = Quaternion.Normalize(delta * worldRot[i]);
        }
    }

    internal static string SerializeStudioClipJson(RetargetedStudioClip clip, Dictionary<string,float[]>? viewOffsets=null)
    {
        var tracks = new List<object>(1 + BoneMapping.Length)
        {
            new
            {
                name = "spineC1_mainJoint1_JNT.position",
                type = "vector",
                times = clip.Times,
                values = clip.HipsPositions,
            },
        };
        foreach (var (cerimBone, _, _) in BoneMapping)
        {
            tracks.Add(new
            {
                name = $"{cerimBone}.quaternion",
                type = "quaternion",
                times = clip.Times,
                values = clip.BoneQuaternions[cerimBone],
            });
        }

        var weaponMap = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var wt in clip.WeaponTracks)
        {
            weaponMap[wt.CompanionKey] = new
            {
                bone = wt.BoneName,
                times = wt.Times,
                positions = wt.Positions,
                rotations = wt.Rotations,
            };
        }

        var doc = new
        {
            format = "cerim.motion/1",
            clip = new
            {
                name = clip.Id,
                duration = MathF.Round(clip.Duration, 6),
                tracks,
            },
            mk11 = new
            {
                @char = clip.CharCode,
                sourceAnim = clip.SourceAnim,
                category = clip.Category,
                fps = clip.Fps,
                frames = clip.FrameCount,
                rootDisplacementZ = clip.RootDisplacementZ,
                maxDisplacement = clip.MaxDisplacement,
                maxHipsLiftY = clip.MaxHipsLiftY,
                rootMotion = new
                {
                    times = clip.Times,
                    positions = clip.RootMotionPositions,
                },
                weaponTracks = weaponMap,
                viewOffsets,
                peaks = clip.PeakTimes,
            },
        };
        return JsonSerializer.Serialize(doc);
    }
}
