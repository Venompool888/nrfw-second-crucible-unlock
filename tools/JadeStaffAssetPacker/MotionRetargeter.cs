#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using NRFWJadeStaff;

namespace JadeStaffAssetPacker;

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

        // Topologically sort nodes so parents always precede children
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

internal sealed record ClipExagParams(
    int TrimmedFrames,
    int StrikeStartFrame,
    int StrikeEndFrame,
    int SeamZeroFrame,
    float SeamZeroRadius,
    bool HasAirVault,
    float D,
    float A,
    float K,
    float L,
    float E,
    float U,
    float V,
    float Push,
    float SmearXY,
    float SmearZ,
    float O);

internal sealed record MotionRetargetDiagnostics(
    int OrigFrames,
    int TrimmedFrames,
    float MaxWristIkErrMeters,
    float MaxFootIkErrMeters,
    float MaxQuatErr,
    float MaxSmearZ,
    float MinGroundGapMeters,
    int BackoffFrames,
    int GroundLiftFrames);

internal static class JadeMotionRetargeter
{
    private const float MaxShoulderWristDist = 0.765f;
    private const float DualHandSmearZCap = 1.025f;
    private const float SingleHandSmearZCap = 1.105f;
    private const float ShoulderCapsuleRadius = 0.095f;
    private const float StaffHalfLen = JadeMeshBuilder.HeroicStaffTargetLength * 0.5f; // 1.440m (2.880m Halberd-calibrated)

    // Official Moon Studios Cerim palm grip center in armL1/R1_mainJoint3_JNT local space (glTF RH):
    // Measured directly from bindings.json armL1_hand_weapon_socket = (+0.1223, -0.0225, +0.0176)
    // and verified symmetric across index/middle/thumb/handArc finger bones on RightHand.
    private static readonly Vector3 CerimPalmLocalL = new(+0.1223f, -0.0225f, +0.0176f);
    private static readonly Vector3 CerimPalmLocalR = new(-0.1223f, +0.0225f, -0.0176f);
    // MK11 Jade palm grip center in LeftHand/RightHand local space (0.85*Middle1 + 0.15*Thumb1 from JAD_SKIN_A.glb).
    private static readonly Vector3 JadePalmLocalL = new(-0.0713f, +0.0049f, +0.0099f);
    private static readonly Vector3 JadePalmLocalR = new(+0.0713f, -0.0049f, -0.0099f);

    // Moon Studios Top-Down 5-Stage Exaggeration & Dead-Tail Trimming table (#117 Section 二).
    internal static readonly Dictionary<string, ClipExagParams> ClipParams = new(StringComparer.Ordinal)
    {
        ["jade_b2"]               = new(96,  12, 38, 42, 4f, false, 0.038f, 16f, 1.28f,  9f, 1.16f, 1.00f, 1.12f, 0.055f, 1.04f, 1.065f,  9f),
        ["jade_b2124"]            = new(136, 30, 85, -1, 0f, true,  0.052f, 21f, 1.35f, 13f, 1.21f, 1.32f, 1.16f, 0.072f, 1.05f, 1.085f, 13f),
        ["jade_charge_d2"]        = new(62,   7, 16, -1, 0f, false, 0.075f, 24f, 1.38f,  8f, 1.24f, 1.00f, 1.20f, 0.080f, 1.07f, 1.095f, 15f),
        ["jade_run_shadow_kick"]  = new(74,  11, 26, -1, 0f, false, 0.026f, 12f, 1.18f, 17f, 1.10f, 1.00f, 1.08f, 0.018f, 1.02f, 1.025f,  7f),
        ["jade_roll_trip"]        = new(68,  11, 28, -1, 0f, false, 0.028f, 14f, 1.22f,  6f, 1.12f, 1.00f, 1.06f, 0.028f, 1.04f, 1.040f,  8f),
        ["jade_quickstep_strike"] = new(60,  11, 18, -1, 0f, false, 0.032f, 15f, 1.26f, 15f, 1.15f, 1.00f, 1.10f, 0.085f, 1.04f, 1.095f,  9f),
        ["jade_parry"]            = new(92,   6, 28, -1, 0f, false, 0.018f,  8f, 1.12f,  4f, 1.08f, 1.00f, 1.05f, 0.018f, 1.02f, 1.015f,  4f),
        ["jade_spinning_bo"]      = new(86,   8, 52, -1, 0f, false, 0.042f, 19f, 1.32f,  7f, 1.20f, 1.00f, 1.12f, 0.048f, 1.05f, 1.075f, 12f),
        ["jade_staff_slam"]       = new(76,  15, 25, -1, 0f, false, 0.068f, 26f, 1.42f, 19f, 1.25f, 1.00f, 1.22f, 0.090f, 1.08f, 1.105f, 17f),
        ["jade_razorrang_1"]      = new(72,  17, 21, 25, 3f, false, 0.035f, 18f, 1.30f, 11f, 1.19f, 1.00f, 1.10f, 0.065f, 1.05f, 1.080f, 10f),
        ["jade_razorrang_2"]      = new(72,  28, 32, -1, 0f, false, 0.045f, 23f, 1.36f, 14f, 1.23f, 1.00f, 1.15f, 0.082f, 1.06f, 1.100f, 14f),
    };

    // Exact 21-joint Cerim rig bone order (identical to TieShanKao NativeRig).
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

    internal static JadeMotionClip RetargetClip(
        string clipId,
        RigHierarchy jadeRig,
        RigHierarchy cerimRig,
        Mk11AnimClip charClip,
        Mk11AnimClip? staffClip,
        bool staffVisible,
        JadeMotionEvent[] events,
        out MotionRetargetDiagnostics diag)
    {
        int origFrames = charClip.NumFrames;
        ClipParams.TryGetValue(clipId, out var exag);
        int frameCount = exag != null ? Math.Min(exag.TrimmedFrames, origFrames) : origFrames;
        const float frameRate = 60f;
        int outBoneCount = BoneMapping.Length;

        var boneNames = BoneMapping.Select(m => m.CerimBone).ToArray();
        var outSlotToCerimIdx = new int[outBoneCount];
        var mapByCerimIdx = new Dictionary<int, (int outSlot, int mk11Idx, int mk11EffectiveIdx)>();
        for (int s = 0; s < outBoneCount; s++)
        {
            var (cName, mName, rollName) = BoneMapping[s];
            int cIdx = cerimRig.IndexByName[cName];
            int mIdx = jadeRig.IndexByName[mName];
            int effIdx = rollName != null && jadeRig.IndexByName.TryGetValue(rollName, out int ri) ? ri : mIdx;
            outSlotToCerimIdx[s] = cIdx;
            mapByCerimIdx[cIdx] = (s, mIdx, effIdx);
        }

        // Precompute Cerim rest world rotations with 17° A-pose arm-elevation compensation
        // (Cerim's rest arms hang ~17° lower than Jade's A-pose).
        var cerimRefWorldRot = (Quaternion[])cerimRig.RestWorldRot.Clone();
        ApplyArmAPoseOffset(cerimRig, cerimRefWorldRot, "armL1_mainJoint1_JNT", +17f * MathF.PI / 180f);
        ApplyArmAPoseOffset(cerimRig, cerimRefWorldRot, "armR1_mainJoint1_JNT", -17f * MathF.PI / 180f);

        int jadeHipsIdx = jadeRig.IndexByName["Hips"];
        int jadeRHIdx = jadeRig.IndexByName["RightHand"];
        int jadeLHIdx = jadeRig.IndexByName["LeftHand"];

        int cerimHipsIdx = cerimRig.IndexByName["spineC1_mainJoint1_JNT"];
        int cerimSpine2Idx = cerimRig.IndexByName["spineC1_mainJoint2_JNT"];
        int cerimSpine3Idx = cerimRig.IndexByName["spineC1_mainJoint3_JNT"];
        int cerimSpine4Idx = cerimRig.IndexByName["spineC1_mainJoint4_JNT"];
        int cerimShLIdx = cerimRig.IndexByName["shoulderL1_base1_JNT"];
        int cerimArmL1Idx = cerimRig.IndexByName["armL1_mainJoint1_JNT"];
        int cerimArmL2Idx = cerimRig.IndexByName["armL1_mainJoint2_JNT"];
        int cerimArmL3Idx = cerimRig.IndexByName["armL1_mainJoint3_JNT"];
        int cerimShRIdx = cerimRig.IndexByName["shoulderR1_base1_JNT"];
        int cerimArmR1Idx = cerimRig.IndexByName["armR1_mainJoint1_JNT"];
        int cerimArmR2Idx = cerimRig.IndexByName["armR1_mainJoint2_JNT"];
        int cerimArmR3Idx = cerimRig.IndexByName["armR1_mainJoint3_JNT"];
        int cerimLegL1Idx = cerimRig.IndexByName["legL1_mainJoint1_JNT"];
        int cerimLegL2Idx = cerimRig.IndexByName["legL1_mainJoint2_JNT"];
        int cerimLegL3Idx = cerimRig.IndexByName["legL1_mainJoint3_JNT"];
        int cerimLegR1Idx = cerimRig.IndexByName["legR1_mainJoint1_JNT"];
        int cerimLegR2Idx = cerimRig.IndexByName["legR1_mainJoint2_JNT"];
        int cerimLegR3Idx = cerimRig.IndexByName["legR1_mainJoint3_JNT"];

        float hipScale = cerimRig.RestWorldPos[cerimHipsIdx].Y / MathF.Max(jadeRig.RestWorldPos[jadeHipsIdx].Y, 0.1f);
        Vector3 jadeHipsRest = jadeRig.RestWorldPos[jadeHipsIdx];
        Vector3 cerimHipsRest = cerimRig.Nodes[cerimHipsIdx].RestPos;

        var posLocTrack = charClip.FindTrack("position_locator");
        var trackByBone = charClip.Tracks.ToDictionary(t => t.BoneName, StringComparer.Ordinal);
        var staffRootTrack = staffClip?.FindTrack("Root");

        Vector3 pl0 = posLocTrack != null
            ? Mk11AnimDecoder.SampleVec3(posLocTrack.TransTimes, posLocTrack.TransValues, 0f, Vector3.Zero)
            : Vector3.Zero;

        int jn = jadeRig.Nodes.Count;
        int cn = cerimRig.Nodes.Count;
        var jadeWorldPos = new Vector3[jn];
        var jadeWorldRot = new Quaternion[jn];

        // ---- Stage 0: Raw 60Hz Retarget into glTF RH Buffers (trimmed to exact frameCount using original timestamps!) ----
        var baseHipsPos = new Vector3[frameCount];
        var baseLocalRot = new Quaternion[frameCount][];
        var baseWorldPos = new Vector3[frameCount][];
        var baseWorldRot = new Quaternion[frameCount][];
        var baseWeaponPos = new Vector3[frameCount];
        var baseWeaponRot = new Quaternion[frameCount];
        var baseWeaponVis = new bool[frameCount];
        var rootPosOut = new Vec3[frameCount];
        var rootYawOut = new float[frameCount];

        for (int f = 0; f < frameCount; f++)
        {
            // Critical: sample at ORIGINAL clip 60Hz timestamp so trimming drops dead tail without time-stretching!
            float t = origFrames > 1 ? f * charClip.Duration / (origFrames - 1) : 0f;

            Vector3 pl = posLocTrack != null
                ? Mk11AnimDecoder.SampleVec3(posLocTrack.TransTimes, posLocTrack.TransValues, t, pl0)
                : pl0;

            Vector3 plDeltaGltf = new(pl.X - pl0.X, 0f, pl.Z - pl0.Z);
            rootPosOut[f] = Mk11Coords.GltfToUnityPos(plDeltaGltf);
            rootYawOut[f] = 0f;

            // 1. Evaluate Jade FK in glTF RH space (subtracting horizontal position_locator).
            for (int i = 0; i < jn; i++)
            {
                var node = jadeRig.Nodes[i];
                Vector3 lp = node.RestPos;
                Quaternion lr = node.RestRot;
                if (trackByBone.TryGetValue(node.Name, out var tr))
                {
                    if (tr.TransTimes != null && tr.TransTimes.Length > 0)
                        lp = Mk11AnimDecoder.SampleVec3(tr.TransTimes, tr.TransValues, t, lp);
                    if (tr.RotTimes != null && tr.RotTimes.Length > 0)
                        lr = Mk11AnimDecoder.SampleQuat(tr.RotTimes, tr.RotValues, t, lr);
                }
                if (i == jadeHipsIdx)
                    lp = new Vector3(lp.X - pl.X, lp.Y, lp.Z - pl.Z);

                if (node.ParentIndex < 0)
                {
                    jadeWorldPos[i] = lp;
                    jadeWorldRot[i] = lr;
                }
                else
                {
                    int p = node.ParentIndex;
                    jadeWorldPos[i] = jadeWorldPos[p] + Vector3.Transform(lp, jadeWorldRot[p]);
                    jadeWorldRot[i] = Quaternion.Normalize(jadeWorldRot[p] * lr);
                }
            }

            // 2. Retarget onto Cerim hierarchy top-down in glTF RH space.
            Vector3 jadeHipsNow = jadeWorldPos[jadeHipsIdx];
            Vector3 cerimHipsLocalGltf = cerimHipsRest + hipScale * (jadeHipsNow - jadeHipsRest);
            baseHipsPos[f] = cerimHipsLocalGltf;

            var lRots = new Quaternion[cn];
            var wPos = new Vector3[cn];
            var wRot = new Quaternion[cn];
            for (int i = 0; i < cn; i++)
            {
                var node = cerimRig.Nodes[i];
                Vector3 lp = (i == cerimHipsIdx) ? cerimHipsLocalGltf : node.RestPos;
                Quaternion lr = node.RestRot;

                if (mapByCerimIdx.TryGetValue(i, out var map))
                {
                    Quaternion srcAnimW = jadeWorldRot[map.mk11EffectiveIdx];
                    Quaternion srcRestW = jadeRig.RestWorldRot[map.mk11EffectiveIdx];
                    Quaternion deltaW = Quaternion.Normalize(srcAnimW * Quaternion.Conjugate(srcRestW));
                    Quaternion tgtW = Quaternion.Normalize(deltaW * cerimRefWorldRot[i]);
                    Quaternion parentW = node.ParentIndex >= 0 ? wRot[node.ParentIndex] : Quaternion.Identity;
                    lr = Quaternion.Normalize(Quaternion.Conjugate(parentW) * tgtW);
                }

                lRots[i] = lr;
                if (node.ParentIndex < 0)
                {
                    wPos[i] = lp;
                    wRot[i] = lr;
                }
                else
                {
                    int p = node.ParentIndex;
                    wPos[i] = wPos[p] + Vector3.Transform(lp, wRot[p]);
                    wRot[i] = Quaternion.Normalize(wRot[p] * lr);
                }
            }
            baseLocalRot[f] = lRots;
            baseWorldPos[f] = wPos;
            baseWorldRot[f] = wRot;

            // 3. Palm-center anchored 6DoF Bo Staff transform relative to root_JNT (glTF RH).
            // Anchors to Cerim's official fist/palm center (12.56cm distal from wrist) rather than the wrist bone,
            // snapping the shaft dead-center through gripping palm(s) to eliminate hand-staff floating gap.
            if (staffVisible && staffRootTrack != null)
            {
                Vector3 staffP = Mk11AnimDecoder.SampleVec3(staffRootTrack.TransTimes, staffRootTrack.TransValues, t, Vector3.Zero);
                Quaternion staffQ = Quaternion.Normalize(Mk11AnimDecoder.SampleQuat(staffRootTrack.RotTimes, staffRootTrack.RotValues, t, Quaternion.Identity));
                Vector3 staffRelGltf = new(staffP.X - pl.X, staffP.Y, staffP.Z - pl.Z);

                Vector3 jPalmR = jadeWorldPos[jadeRHIdx] + Vector3.Transform(JadePalmLocalR, jadeWorldRot[jadeRHIdx]);
                Vector3 jPalmL = jadeWorldPos[jadeLHIdx] + Vector3.Transform(JadePalmLocalL, jadeWorldRot[jadeLHIdx]);
                Vector3 cPalmR = wPos[cerimArmR3Idx] + Vector3.Transform(CerimPalmLocalR, wRot[cerimArmR3Idx]);
                Vector3 cPalmL = wPos[cerimArmL3Idx] + Vector3.Transform(CerimPalmLocalL, wRot[cerimArmL3Idx]);

                Quaternion invStaffQ = Quaternion.Conjugate(staffQ);
                Vector3 jLocR = Vector3.Transform(jPalmR - staffRelGltf, invStaffQ);
                Vector3 jLocL = Vector3.Transform(jPalmL - staffRelGltf, invStaffQ);

                float holdRSrc = ComputePalmHoldWeight(jLocR);
                float holdLSrc = ComputePalmHoldWeight(jLocL);
                float zGripR = Math.Clamp(jLocR.Z, -0.95f, +0.95f);
                float zGripL = Math.Clamp(jLocL.Z, -0.95f, +0.95f);

                float dR = DistToStaffSegment(jLocR);
                float dL = DistToStaffSegment(jLocL);
                float wR = 1f / (dR + 0.06f);
                float wL = 1f / (dL + 0.06f);
                float wSum = wR + wL;
                wR /= wSum; wL /= wSum;

                Vector3 anchorSrc = jPalmR * wR + jPalmL * wL;
                Vector3 anchorTgt = cPalmR * wR + cPalmL * wL;
                Vector3 outPos = anchorTgt + (staffRelGltf - anchorSrc);
                Quaternion outRot = staffQ;

                float dualW = holdRSrc * holdLSrc;
                float singleW = MathF.Max(holdRSrc, holdLSrc);
                if (dualW > 0.01f && MathF.Abs(zGripR - zGripL) > 0.10f)
                {
                    Vector3 origAxis = Vector3.Normalize(Vector3.Transform(Vector3.UnitZ, staffQ));
                    Vector3 palmSpan = (cPalmR - cPalmL) * (zGripR >= zGripL ? 1f : -1f);
                    if (palmSpan.LengthSquared() > 1e-4f)
                    {
                        Vector3 palmAxis = Vector3.Normalize(palmSpan);
                        Quaternion qAlign = FromToRotation(origAxis, palmAxis);
                        Quaternion snapRot = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, qAlign, dualW) * staffQ);
                        float zMid = 0.5f * (zGripR + zGripL);
                        Vector3 snapPos = 0.5f * (cPalmR + cPalmL) - Vector3.Transform(new Vector3(0f, 0f, zMid), snapRot);
                        outPos = Vector3.Lerp(outPos, snapPos, dualW);
                        outRot = snapRot;
                    }
                }
                else if (singleW > 0.01f)
                {
                    bool rightDominant = holdRSrc >= holdLSrc;
                    Vector3 domPalm = rightDominant ? cPalmR : cPalmL;
                    float domZ = rightDominant ? zGripR : zGripL;
                    Vector3 snapPos = domPalm - Vector3.Transform(new Vector3(0f, 0f, domZ), staffQ);
                    outPos = Vector3.Lerp(outPos, snapPos, singleW);
                }

                baseWeaponPos[f] = outPos;
                baseWeaponRot[f] = outRot;
                baseWeaponVis[f] = true;
            }
            else
            {
                baseWeaponPos[f] = Vector3.Zero;
                baseWeaponRot[f] = Quaternion.Identity;
                baseWeaponVis[f] = false;
            }
        }

        // ---- Stage 1..5: Moon Studios Top-Down 5-Stage Offline Exaggeration Pipeline ----
        var finalHipsPos = new Vector3[frameCount];
        var finalLocalRot = new Quaternion[frameCount][];
        var finalWeaponPos = new Vector3[frameCount];
        var finalWeaponRot = new Quaternion[frameCount];
        var finalWeaponScale = new Vector3[frameCount];
        for (int f = 0; f < frameCount; f++)
        {
            finalHipsPos[f] = baseHipsPos[f];
            finalLocalRot[f] = (Quaternion[])baseLocalRot[f].Clone();
            finalWeaponPos[f] = baseWeaponPos[f];
            finalWeaponRot[f] = baseWeaponRot[f];
            finalWeaponScale[f] = Vector3.One;
        }

        float maxWristIkErr = 0f;
        float maxFootIkErr = 0f;
        float maxSmearZ = 1.0f;
        float minGroundGapGlobal = float.PositiveInfinity;
        int backoffFrames = 0;
        int groundLiftFrames = 0;

        if (exag != null && frameCount > 4)
        {
            // Ground reference Y from Cerim rest feet and frame 0
            float restFootY = MathF.Min(cerimRig.RestWorldPos[cerimLegL3Idx].Y, cerimRig.RestWorldPos[cerimLegR3Idx].Y);
            float f0FootY = MathF.Min(baseWorldPos[0][cerimLegL3Idx].Y, baseWorldPos[0][cerimLegR3Idx].Y);
            float groundY = MathF.Min(restFootY, f0FootY);

            // Limb segment lengths from Cerim bindings
            float armReachL = Vector3.Distance(cerimRig.RestWorldPos[cerimArmL2Idx], cerimRig.RestWorldPos[cerimArmL1Idx])
                            + Vector3.Distance(cerimRig.RestWorldPos[cerimArmL3Idx], cerimRig.RestWorldPos[cerimArmL2Idx]);
            float armReachR = Vector3.Distance(cerimRig.RestWorldPos[cerimArmR2Idx], cerimRig.RestWorldPos[cerimArmR1Idx])
                            + Vector3.Distance(cerimRig.RestWorldPos[cerimArmR3Idx], cerimRig.RestWorldPos[cerimArmR2Idx]);
            float maxArmReachL = MathF.Min(MaxShoulderWristDist, armReachL * 0.990f);
            float maxArmReachR = MathF.Min(MaxShoulderWristDist, armReachR * 0.990f);

            float legReachL = Vector3.Distance(cerimRig.RestWorldPos[cerimLegL2Idx], cerimRig.RestWorldPos[cerimLegL1Idx])
                            + Vector3.Distance(cerimRig.RestWorldPos[cerimLegL3Idx], cerimRig.RestWorldPos[cerimLegL2Idx]);
            float legReachR = Vector3.Distance(cerimRig.RestWorldPos[cerimLegR2Idx], cerimRig.RestWorldPos[cerimLegR1Idx])
                            + Vector3.Distance(cerimRig.RestWorldPos[cerimLegR3Idx], cerimRig.RestWorldPos[cerimLegR2Idx]);
            float maxLegReachL = legReachL * 0.988f;
            float maxLegReachR = legReachR * 0.988f;

            // Precompute per-frame grip points (original unscaled metric coords!), hand contact weights, spine twist, arm abduction, foot locks, and weapon velocity.
            var gripLocalL = new Vector3[frameCount];
            var gripLocalR = new Vector3[frameCount];
            var holdL = new float[frameCount];
            var holdR = new float[frameCount];
            var srcTwistDeg = new float[frameCount];
            var srcAbdLDeg = new float[frameCount];
            var srcAbdRDeg = new float[frameCount];
            var weaponVel = new Vector3[frameCount];
            var tipSpeed = new float[frameCount];

            Quaternion restHipsW = cerimRig.RestWorldRot[cerimHipsIdx];
            Quaternion restSpine4W = cerimRig.RestWorldRot[cerimSpine4Idx];
            Vector3 restUpperDirL = Vector3.Normalize(cerimRig.RestWorldPos[cerimArmL2Idx] - cerimRig.RestWorldPos[cerimArmL1Idx]);
            Vector3 restUpperDirR = Vector3.Normalize(cerimRig.RestWorldPos[cerimArmR2Idx] - cerimRig.RestWorldPos[cerimArmR1Idx]);
            float restAbdL = MathF.Acos(Math.Clamp(Vector3.Dot(restUpperDirL, -Vector3.UnitY), -1f, 1f)) * (180f / MathF.PI);
            float restAbdR = MathF.Acos(Math.Clamp(Vector3.Dot(restUpperDirR, -Vector3.UnitY), -1f, 1f)) * (180f / MathF.PI);

            for (int f = 0; f < frameCount; f++)
            {
                var wp = baseWorldPos[f];
                var wr = baseWorldRot[f];

                // Swing-Twist decomposition of spine4 relative to hips around world +Y
                Quaternion hipsDelta = Quaternion.Normalize(wr[cerimHipsIdx] * Quaternion.Conjugate(restHipsW));
                Quaternion sp4Delta = Quaternion.Normalize(wr[cerimSpine4Idx] * Quaternion.Conjugate(restSpine4W));
                Quaternion spineRelW = Quaternion.Normalize(sp4Delta * Quaternion.Conjugate(hipsDelta));
                srcTwistDeg[f] = ExtractTwistDegY(spineRelW);

                // Source arm abduction angles relative to torso -Y
                Vector3 upDirL = Vector3.Normalize(wp[cerimArmL2Idx] - wp[cerimArmL1Idx]);
                Vector3 upDirR = Vector3.Normalize(wp[cerimArmR2Idx] - wp[cerimArmR1Idx]);
                Vector3 torsoDown = Vector3.Normalize(Vector3.Transform(-Vector3.UnitY, sp4Delta));
                float abdL = MathF.Acos(Math.Clamp(Vector3.Dot(upDirL, torsoDown), -1f, 1f)) * (180f / MathF.PI);
                float abdR = MathF.Acos(Math.Clamp(Vector3.Dot(upDirR, torsoDown), -1f, 1f)) * (180f / MathF.PI);
                srcAbdLDeg[f] = abdL - restAbdL;
                srcAbdRDeg[f] = abdR - restAbdR;

                if (baseWeaponVis[f])
                {
                    Quaternion invW = Quaternion.Conjugate(baseWeaponRot[f]);
                    Vector3 cPalmL = wp[cerimArmL3Idx] + Vector3.Transform(CerimPalmLocalL, wr[cerimArmL3Idx]);
                    Vector3 cPalmR = wp[cerimArmR3Idx] + Vector3.Transform(CerimPalmLocalR, wr[cerimArmR3Idx]);
                    Vector3 rawLocL = Vector3.Transform(cPalmL - baseWeaponPos[f], invW);
                    Vector3 rawLocR = Vector3.Transform(cPalmR - baseWeaponPos[f], invW);
                    holdL[f] = ComputeStaffHoldWeight(rawLocL);
                    holdR[f] = ComputeStaffHoldWeight(rawLocR);
                    // Snap palm target strictly onto staff centerline (0, 0, z) when firmly holding so hands never float off the shaft.
                    gripLocalL[f] = Vector3.Lerp(rawLocL, new Vector3(0f, 0f, Math.Clamp(rawLocL.Z, -1.00f, +1.00f)), holdL[f]);
                    gripLocalR[f] = Vector3.Lerp(rawLocR, new Vector3(0f, 0f, Math.Clamp(rawLocR.Z, -1.00f, +1.00f)), holdR[f]);
                }
            }

            // Weapon velocity & tip speed for L4 push direction & L5 smear pulses
            for (int f = 0; f < frameCount; f++)
            {
                if (!baseWeaponVis[f]) continue;
                int fm = Math.Max(0, f - 1);
                int fp = Math.Min(frameCount - 1, f + 1);
                float dt = MathF.Max(1f, fp - fm) / frameRate;
                weaponVel[f] = (baseWeaponPos[fp] - baseWeaponPos[fm]) / dt;

                if (f > 0 && baseWeaponVis[f - 1])
                {
                    Vector3 curA = baseWeaponPos[f] + Vector3.Transform(new Vector3(0, 0, StaffHalfLen), baseWeaponRot[f]);
                    Vector3 curB = baseWeaponPos[f] + Vector3.Transform(new Vector3(0, 0, -StaffHalfLen), baseWeaponRot[f]);
                    Vector3 prvA = baseWeaponPos[f - 1] + Vector3.Transform(new Vector3(0, 0, StaffHalfLen), baseWeaponRot[f - 1]);
                    Vector3 prvB = baseWeaponPos[f - 1] + Vector3.Transform(new Vector3(0, 0, -StaffHalfLen), baseWeaponRot[f - 1]);
                    tipSpeed[f] = MathF.Max(Vector3.Distance(curA, prvA), Vector3.Distance(curB, prvB)) * frameRate;
                }
            }

            // Dominant strike twist sign for anticipation counter-twist (-side) and follow-through overshoot (+side)
            float twistSum = 0f;
            int sLo = Math.Clamp(exag.StrikeStartFrame, 0, frameCount - 1);
            int sHi = Math.Clamp(exag.StrikeEndFrame, sLo, frameCount - 1);
            for (int f = sLo; f <= sHi; f++) twistSum += srcTwistDeg[f];
            float side = twistSum >= 0f ? 1f : -1f;

            // Grounded foot lock weights (3-frame enter hysteresis h<=3cm & v<=0.12m/s; 3-frame smooth release h>=5cm || v>=0.20m/s)
            float[] footLockL = ComputeFootLockWeights(baseWorldPos, cerimLegL3Idx, groundY, frameRate);
            float[] footLockR = ComputeFootLockWeights(baseWorldPos, cerimLegR3Idx, groundY, frameRate);

            // Compute C1 envelopes G, wAntic, wStrike, wFollow & peak tip speed during strike for L5 smear
            var gEnv = new float[frameCount];
            var wAnticArr = new float[frameCount];
            var wStrikeArr = new float[frameCount];
            var wFollowArr = new float[frameCount];
            float maxStrikeTipSpeed = 0f;
            int aF = exag.StrikeStartFrame;
            int bF = exag.StrikeEndFrame;

            for (int f = 0; f < frameCount; f++)
            {
                float g = Smoothstep(f / 3f) * Smoothstep((frameCount - 1 - f) / 4f);
                if (exag.SeamZeroFrame >= 0 && exag.SeamZeroRadius > 0f)
                    g *= Smoothstep(MathF.Abs(f - exag.SeamZeroFrame) / exag.SeamZeroRadius);
                gEnv[f] = g;
                wAnticArr[f] = g * Pulse(MathF.Max(0f, aF - 10f), MathF.Max(1f, aF - 2f), aF + 2f, f);
                wStrikeArr[f] = g * StepH(aF - 2f, aF + 2f, f) * (1f - StepH(bF, bF + 5f, f));
                wFollowArr[f] = g * Pulse(bF - 1f, bF + 4f, bF + 13f, f);

                if (wStrikeArr[f] > 0.1f && tipSpeed[f] > maxStrikeTipSpeed)
                    maxStrikeTipSpeed = tipSpeed[f];
            }

            // Scratch FK buffers reused per frame
            var workLocal = new Quaternion[cn];
            var workPos = new Vector3[cn];
            var workRot = new Quaternion[cn];
            int[] spineIndices = { cerimSpine2Idx, cerimSpine3Idx, cerimSpine4Idx };
            float[] spineWeights = { 0.20f, 0.33f, 0.47f };
            float[] pushSteps = { 1.0f, 0.9f, 0.8f, 0.7f, 0.6f, 0.5f, 0.4f, 0.3f, 0.2f, 0.1f, 0.0f };
            float[] exagSteps = { 1.0f, 0.9f, 0.8f, 0.7f, 0.6f, 0.5f, 0.4f, 0.3f, 0.2f, 0.1f, 0.0f };

            // Pass A: Find highest feasible (exagScale, pushScale) and required ground lift per frame
            var maxExagPerFrame = new float[frameCount];
            var maxPushPerFrame = new float[frameCount];
            var reqLiftPerFrame = new float[frameCount];
            var pushDirPerFrame = new Vector3[frameCount];

            for (int f = 0; f < frameCount; f++)
            {
                float g = gEnv[f];
                if (g <= 1e-6f) continue;

                float wAntic = wAnticArr[f];
                float wStrike = wStrikeArr[f];
                float wFollow = wFollowArr[f];
                float airW = exag.HasAirVault ? Pulse(75f, 83f, 92f, f) : 0f;

                float rawDistL = Vector3.Distance(baseWorldPos[f][cerimArmL1Idx], baseWorldPos[f][cerimArmL3Idx]);
                float rawDistR = Vector3.Distance(baseWorldPos[f][cerimArmR1Idx], baseWorldPos[f][cerimArmR3Idx]);
                float allowedArmL = MathF.Max(maxArmReachL, rawDistL + 0.002f);
                float allowedArmR = MathF.Max(maxArmReachR, rawDistR + 0.002f);

                float rawMinGroundGap = baseWeaponVis[f]
                    ? EvalStaffMinGroundGap(baseWeaponPos[f], baseWeaponRot[f], groundY)
                    : 1f;
                float rawMinShoulderGap = baseWeaponVis[f]
                    ? EvalStaffMinShoulderGap(baseWeaponPos[f], baseWeaponRot[f], baseWorldPos[f][cerimArmL1Idx], baseWorldPos[f][cerimArmR1Idx])
                    : 1f;

                Vector3 pushDir = Vector3.Zero;
                float velMag = weaponVel[f].Length();
                if (baseWeaponVis[f] && velMag >= 0.15f)
                {
                    Vector3 blended = 0.72f * (weaponVel[f] / velMag) + 0.28f * Vector3.UnitZ;
                    float bl = blended.Length();
                    pushDir = bl > 1e-5f ? blended / bl : Vector3.UnitZ;
                }
                pushDirPerFrame[f] = pushDir;

                bool foundFeasible = false;
                for (int ei = 0; ei < exagSteps.Length && !foundFeasible; ei++)
                {
                    float eScale = exagSteps[ei];
                    int pStart = ei == 0 ? 0 : pushSteps.Length - 1;
                    for (int pi = pStart; pi < pushSteps.Length; pi++)
                    {
                        float pScale = pushSteps[pi];
                        EvaluateStage1To4(
                            cerimRig, baseHipsPos[f], baseLocalRot[f], baseWorldPos[f], baseWorldRot[f],
                            baseWeaponPos[f], baseWeaponRot[f], baseWeaponVis[f],
                            cerimHipsIdx, cerimHipsRest.Y, spineIndices, spineWeights,
                            cerimShLIdx, cerimShRIdx, cerimArmL1Idx, cerimArmR1Idx, cerimArmL3Idx, cerimArmR3Idx,
                            cerimLegL1Idx, cerimLegR1Idx, cerimLegL3Idx, cerimLegR3Idx,
                            maxLegReachL, maxLegReachR, footLockL[f], footLockR[f],
                            exag, side, srcTwistDeg[f], srcAbdLDeg[f], srcAbdRDeg[f],
                            wAntic, wStrike, wFollow, airW,
                            holdL[f], holdR[f], pushDir, eScale, pScale,
                            workLocal, workPos, workRot,
                            out _, out Vector3 candWPos, out Quaternion candWRot,
                            out _, out _);

                        bool ok = true;
                        float candLift = 0f;
                        if (baseWeaponVis[f])
                        {
                            float gGap = EvalStaffMinGroundGap(candWPos, candWRot, groundY);
                            float targetGap = MathF.Min(0.012f, rawMinGroundGap);
                            float needLift = targetGap - gGap;
                            if (needLift > 0.085f && eScale > 0f)
                            {
                                ok = false;
                            }
                            else if (needLift > 0f)
                            {
                                candLift = Math.Clamp(needLift, 0f, 0.085f) * g;
                                candWPos.Y += candLift;
                            }

                            if (ok && eScale > 0f)
                            {
                                float sGap = EvalStaffMinShoulderGap(candWPos, candWRot, workPos[cerimArmL1Idx], workPos[cerimArmR1Idx]);
                                if (sGap < 0.018f && sGap < rawMinShoulderGap - 0.006f)
                                    ok = false;
                            }

                            if (ok)
                            {
                                if (holdL[f] > 0.05f)
                                {
                                    Vector3 curPalmL = workPos[cerimArmL3Idx] + Vector3.Transform(CerimPalmLocalL, workRot[cerimArmL3Idx]);
                                    Vector3 tgtPalmL = Vector3.Lerp(curPalmL, candWPos + Vector3.Transform(gripLocalL[f], candWRot), holdL[f]);
                                    Vector3 tgtWristL = tgtPalmL - Vector3.Transform(CerimPalmLocalL, workRot[cerimArmL3Idx]);
                                    if (Vector3.Distance(workPos[cerimArmL1Idx], tgtWristL) > allowedArmL)
                                        ok = false;
                                }
                                if (ok && holdR[f] > 0.05f)
                                {
                                    Vector3 curPalmR = workPos[cerimArmR3Idx] + Vector3.Transform(CerimPalmLocalR, workRot[cerimArmR3Idx]);
                                    Vector3 tgtPalmR = Vector3.Lerp(curPalmR, candWPos + Vector3.Transform(gripLocalR[f], candWRot), holdR[f]);
                                    Vector3 tgtWristR = tgtPalmR - Vector3.Transform(CerimPalmLocalR, workRot[cerimArmR3Idx]);
                                    if (Vector3.Distance(workPos[cerimArmR1Idx], tgtWristR) > allowedArmR)
                                        ok = false;
                                }
                            }
                        }

                        if (ok || (eScale == 0f && pScale == 0f))
                        {
                            maxExagPerFrame[f] = eScale;
                            maxPushPerFrame[f] = pScale;
                            reqLiftPerFrame[f] = candLift;
                            foundFeasible = true;
                            break;
                        }
                    }
                }
            }

            // Conservative minimum-preserving temporal smoothing (2 passes) so backoff transitions are C1 smooth without ever exceeding feasibility caps
            SmoothConservativeMin(maxExagPerFrame, gEnv, passes: 2);
            SmoothConservativeMin(maxPushPerFrame, gEnv, passes: 2);
            SmoothConservativeMax(reqLiftPerFrame, gEnv, maxCap: 0.085f, passes: 2);

            // Pass B: Apply smoothed (eScale, pScale, lift), solve exact analytical 2-Bone Wrist & Foot IK, and compute L5 Smear
            for (int f = 0; f < frameCount; f++)
            {
                float g = gEnv[f];
                if (g <= 1e-6f) continue; // Exact zero-boundary / seam redline: bit-identical to raw retarget!

                float wAntic = wAnticArr[f];
                float wStrike = wStrikeArr[f];
                float wFollow = wFollowArr[f];
                float airW = exag.HasAirVault ? Pulse(75f, 83f, 92f, f) : 0f;
                float chosenExag = maxExagPerFrame[f];
                float chosenPush = maxPushPerFrame[f];
                float chosenLift = reqLiftPerFrame[f];

                if (chosenExag < 0.999f || chosenPush < 0.999f) backoffFrames++;
                if (chosenLift > 1e-4f) groundLiftFrames++;

                EvaluateStage1To4(
                    cerimRig, baseHipsPos[f], baseLocalRot[f], baseWorldPos[f], baseWorldRot[f],
                    baseWeaponPos[f], baseWeaponRot[f], baseWeaponVis[f],
                    cerimHipsIdx, cerimHipsRest.Y, spineIndices, spineWeights,
                    cerimShLIdx, cerimShRIdx, cerimArmL1Idx, cerimArmR1Idx, cerimArmL3Idx, cerimArmR3Idx,
                    cerimLegL1Idx, cerimLegR1Idx, cerimLegL3Idx, cerimLegR3Idx,
                    maxLegReachL, maxLegReachR, footLockL[f], footLockR[f],
                    exag, side, srcTwistDeg[f], srcAbdLDeg[f], srcAbdRDeg[f],
                    wAntic, wStrike, wFollow, airW,
                    holdL[f], holdR[f], pushDirPerFrame[f], chosenExag, chosenPush,
                    workLocal, workPos, workRot,
                    out Vector3 chosenHips, out Vector3 finalWPosBeforeLift, out Quaternion chosenWRot,
                    out float finalDeltaAbdL, out float finalDeltaAbdR);
                Vector3 chosenWPos = finalWPosBeforeLift + new Vector3(0f, chosenLift, 0f);

                // Analytical 2-Bone Palm-Target IK (solves wrist so Cerim's PALM CENTER lands dead-on the staff centerline <0.006m)
                if (baseWeaponVis[f])
                {
                    Vector3 chestPos = workPos[cerimSpine4Idx];
                    if (holdL[f] > 1e-3f)
                    {
                        Quaternion desiredHandW = workRot[cerimArmL3Idx];
                        Vector3 curPalmL = workPos[cerimArmL3Idx] + Vector3.Transform(CerimPalmLocalL, desiredHandW);
                        Vector3 gripW = chosenWPos + Vector3.Transform(gripLocalL[f], chosenWRot);
                        Vector3 tgtPalmL = Vector3.Lerp(curPalmL, gripW, holdL[f]);
                        Vector3 tgtWristL = tgtPalmL - Vector3.Transform(CerimPalmLocalL, desiredHandW);
                        SolveTwoBoneIK(cerimRig, workLocal, workPos, workRot, chosenHips, cerimHipsIdx,
                            cerimArmL1Idx, cerimArmL2Idx, cerimArmL3Idx,
                            tgtWristL, 0.75f * finalDeltaAbdL * (MathF.PI / 180f), chestPos, desiredHandW, isLeg: false);
                        Vector3 solvedPalmL = workPos[cerimArmL3Idx] + Vector3.Transform(CerimPalmLocalL, workRot[cerimArmL3Idx]);
                        float errL = Vector3.Distance(solvedPalmL, tgtPalmL);
                        if (errL > maxWristIkErr) maxWristIkErr = errL;
                    }
                    if (holdR[f] > 1e-3f)
                    {
                        Quaternion desiredHandW = workRot[cerimArmR3Idx];
                        Vector3 curPalmR = workPos[cerimArmR3Idx] + Vector3.Transform(CerimPalmLocalR, desiredHandW);
                        Vector3 gripW = chosenWPos + Vector3.Transform(gripLocalR[f], chosenWRot);
                        Vector3 tgtPalmR = Vector3.Lerp(curPalmR, gripW, holdR[f]);
                        Vector3 tgtWristR = tgtPalmR - Vector3.Transform(CerimPalmLocalR, desiredHandW);
                        SolveTwoBoneIK(cerimRig, workLocal, workPos, workRot, chosenHips, cerimHipsIdx,
                            cerimArmR1Idx, cerimArmR2Idx, cerimArmR3Idx,
                            tgtWristR, 0.75f * finalDeltaAbdR * (MathF.PI / 180f), chestPos, desiredHandW, isLeg: false);
                        Vector3 solvedPalmR = workPos[cerimArmR3Idx] + Vector3.Transform(CerimPalmLocalR, workRot[cerimArmR3Idx]);
                        float errR = Vector3.Distance(solvedPalmR, tgtPalmR);
                        if (errR > maxWristIkErr) maxWristIkErr = errR;
                    }

                    float gGapFinal = EvalStaffMinGroundGap(chosenWPos, chosenWRot, groundY);
                    if (gGapFinal < minGroundGapGlobal) minGroundGapGlobal = gGapFinal;
                }

                // Analytical 2-Bone Grounded Foot IK (residual <0.008m)
                if (footLockL[f] > 1e-3f)
                {
                    Vector3 tgtFL = Vector3.Lerp(workPos[cerimLegL3Idx], baseWorldPos[f][cerimLegL3Idx], footLockL[f]);
                    SolveTwoBoneIK(cerimRig, workLocal, workPos, workRot, chosenHips, cerimHipsIdx,
                        cerimLegL1Idx, cerimLegL2Idx, cerimLegL3Idx,
                        tgtFL, 0f, Vector3.Zero, baseWorldRot[f][cerimLegL3Idx], isLeg: true);
                    float errFL = Vector3.Distance(workPos[cerimLegL3Idx], tgtFL);
                    if (errFL > maxFootIkErr) maxFootIkErr = errFL;
                }
                if (footLockR[f] > 1e-3f)
                {
                    Vector3 tgtFR = Vector3.Lerp(workPos[cerimLegR3Idx], baseWorldPos[f][cerimLegR3Idx], footLockR[f]);
                    SolveTwoBoneIK(cerimRig, workLocal, workPos, workRot, chosenHips, cerimHipsIdx,
                        cerimLegR1Idx, cerimLegR2Idx, cerimLegR3Idx,
                        tgtFR, 0f, Vector3.Zero, baseWorldRot[f][cerimLegR3Idx], isLeg: true);
                    float errFR = Vector3.Distance(workPos[cerimLegR3Idx], tgtFR);
                    if (errFR > maxFootIkErr) maxFootIkErr = errFR;
                }

                // Stage L5: Transient 2-4f Velocity-Peak Weapon Smear (dual-hand Z clamped <= 1.025, single-hand <= 1.105)
                Vector3 smearScale = Vector3.One;
                if (baseWeaponVis[f] && maxStrikeTipSpeed > 1.5f && wStrike > 1e-3f)
                {
                    float normSpd = Math.Clamp((tipSpeed[f] - 0.55f * maxStrikeTipSpeed) / (0.45f * maxStrikeTipSpeed), 0f, 1f);
                    float m = wStrike * MathF.Pow(normSpd, 1.5f) * chosenExag;
                    if (m > 1e-4f)
                    {
                        float dualFactor = holdL[f] * holdR[f];
                        float singleZ = MathF.Min(exag.SmearZ, SingleHandSmearZCap);
                        float dualZ = MathF.Min(exag.SmearZ, DualHandSmearZCap);
                        float targetZ = singleZ + (dualZ - singleZ) * dualFactor;
                        float sXY = 1f + (exag.SmearXY - 1f) * m;
                        float sZ = 1f + (targetZ - 1f) * m;
                        smearScale = new Vector3(sXY, sXY, sZ);
                        if (sZ > maxSmearZ) maxSmearZ = sZ;
                    }
                }

                finalHipsPos[f] = chosenHips;
                Array.Copy(workLocal, finalLocalRot[f], cn);
                finalWeaponPos[f] = chosenWPos;
                finalWeaponRot[f] = chosenWRot;
                finalWeaponScale[f] = smearScale;
            }
        }

        // ---- Export to Unity LH with Quaternion Unit-Length & Hemisphere Continuity ----
        var hipsLocalOut = new Vec3[frameCount];
        var boneRotsOut = new Quat[frameCount * outBoneCount];
        var weaponTrackOut = new WeaponPose6DoF[frameCount];
        float maxQuatErr = 0f;

        for (int f = 0; f < frameCount; f++)
        {
            hipsLocalOut[f] = Mk11Coords.GltfToUnityPos(finalHipsPos[f]);
            for (int s = 0; s < outBoneCount; s++)
            {
                Quat uq = Mk11Coords.GltfToUnityQuat(finalLocalRot[f][outSlotToCerimIdx[s]]);
                if (f > 0)
                {
                    Quat prev = boneRotsOut[(f - 1) * outBoneCount + s];
                    if (prev.X * uq.X + prev.Y * uq.Y + prev.Z * uq.Z + prev.W * uq.W < 0f)
                        uq = new Quat(-uq.X, -uq.Y, -uq.Z, -uq.W);
                }
                float qErr = MathF.Abs(uq.LengthSquared - 1f);
                if (qErr > maxQuatErr) maxQuatErr = qErr;
                boneRotsOut[f * outBoneCount + s] = uq;
            }

            if (baseWeaponVis[f])
            {
                Quat wpQ = Mk11Coords.GltfToUnityQuat(finalWeaponRot[f]);
                if (f > 0 && weaponTrackOut[f - 1].Visible)
                {
                    Quat prev = weaponTrackOut[f - 1].LocalRotation;
                    if (prev.X * wpQ.X + prev.Y * wpQ.Y + prev.Z * wpQ.Z + prev.W * wpQ.W < 0f)
                        wpQ = new Quat(-wpQ.X, -wpQ.Y, -wpQ.Z, -wpQ.W);
                }
                float wErr = MathF.Abs(wpQ.LengthSquared - 1f);
                if (wErr > maxQuatErr) maxQuatErr = wErr;
                var sc = finalWeaponScale[f];
                weaponTrackOut[f] = new WeaponPose6DoF(
                    Mk11Coords.GltfToUnityPos(finalWeaponPos[f]),
                    wpQ,
                    new Vec3(sc.X, sc.Y, sc.Z),
                    true);
            }
            else
            {
                weaponTrackOut[f] = WeaponPose6DoF.Hidden;
            }
        }

        // Clamp/filter events to trimmed frameCount (all verified events are already strictly < frameCount).
        var validEvents = events.Where(e => e.Frame >= 0 && e.Frame < frameCount).ToArray();

        diag = new MotionRetargetDiagnostics(
            origFrames,
            frameCount,
            maxWristIkErr,
            maxFootIkErr,
            maxQuatErr,
            maxSmearZ,
            float.IsInfinity(minGroundGapGlobal) ? 0f : minGroundGapGlobal,
            backoffFrames,
            groundLiftFrames);

        return new JadeMotionClip
        {
            ClipId = clipId,
            FrameRate = frameRate,
            FrameCount = frameCount,
            BoneNames = boneNames,
            HipsLocalPosition = hipsLocalOut,
            BoneLocalRotations = boneRotsOut,
            RootPosition = rootPosOut,
            RootYawDeg = rootYawOut,
            WeaponTrack = weaponTrackOut,
            Events = validEvents,
        };
    }

    private static void EvaluateStage1To4(
        RigHierarchy rig,
        Vector3 baseHips,
        Quaternion[] baseLocal,
        Vector3[] baseWPos,
        Quaternion[] baseWRot,
        Vector3 baseWepPos,
        Quaternion baseWepRot,
        bool wepVis,
        int hipsIdx,
        float restHipsY,
        int[] spineIndices,
        float[] spineWeights,
        int shLIdx,
        int shRIdx,
        int armL1Idx,
        int armR1Idx,
        int armL3Idx,
        int armR3Idx,
        int legL1Idx,
        int legR1Idx,
        int legL3Idx,
        int legR3Idx,
        float maxLegReachL,
        float maxLegReachR,
        float footLockL,
        float footLockR,
        ClipExagParams exag,
        float side,
        float srcTwistDeg,
        float srcAbdLDeg,
        float srcAbdRDeg,
        float wAntic,
        float wStrike,
        float wFollow,
        float airW,
        float holdL,
        float holdR,
        Vector3 pushDir,
        float eScale,
        float pScale,
        Quaternion[] workLocal,
        Vector3[] workPos,
        Quaternion[] workRot,
        out Vector3 outHips,
        out Vector3 outWepPos,
        out Quaternion outWepRot,
        out float outDeltaAbdL,
        out float outDeltaAbdR)
    {
        Array.Copy(baseLocal, workLocal, baseLocal.Length);

        // L1 Pelvis ΔY
        float d = baseHips.Y - restHipsY;
        float deltaY = Math.Clamp(
            MathF.Max(d, 0f) * (exag.U - 1f) * airW +
            MathF.Min(d, 0f) * (exag.V - 1f) * wStrike -
            exag.D * wAntic,
            -0.085f, +0.135f) * eScale;
        outHips = new Vector3(baseHips.X, baseHips.Y + deltaY, baseHips.Z);

        // Grounded foot reach guard (adjust hips before knee IK so locked legs never hyper-extend)
        EvaluateFk(rig, workLocal, outHips, hipsIdx, workPos, workRot);
        if (footLockL > 0.05f || footLockR > 0.05f)
        {
            float maxExcess = 0f;
            if (footLockL > 0.05f)
            {
                float distL = Vector3.Distance(workPos[legL1Idx], baseWPos[legL3Idx]);
                if (distL > maxLegReachL) maxExcess = MathF.Max(maxExcess, distL - maxLegReachL);
            }
            if (footLockR > 0.05f)
            {
                float distR = Vector3.Distance(workPos[legR1Idx], baseWPos[legR3Idx]);
                if (distR > maxLegReachR) maxExcess = MathF.Max(maxExcess, distR - maxLegReachR);
            }
            if (maxExcess > 0f && outHips.Y > baseHips.Y)
            {
                outHips.Y = MathF.Max(baseHips.Y, outHips.Y - maxExcess - 0.002f);
                EvaluateFk(rig, workLocal, outHips, hipsIdx, workPos, workRot);
            }
        }

        // L2 3-Segment Spine Swing-Twist amplification (0.20 / 0.33 / 0.47) & Forward Lean
        float tDeg = (-side * exag.A * wAntic
            + Math.Clamp(srcTwistDeg * (exag.K - 1f), -22f, +22f) * wStrike
            + side * exag.O * wFollow) * eScale;
        tDeg = Math.Clamp(tDeg, -32f, +32f);
        float leanDeg = Math.Clamp(exag.L * wStrike * eScale, 0f, 20f);

        // Hips-aligned horizontal left axis in glTF RH (+X pitches forward toward +Z)
        Vector3 hipsFwd = Vector3.Transform(Vector3.UnitZ, workRot[hipsIdx]);
        hipsFwd.Y = 0f;
        Vector3 leanAxis = hipsFwd.LengthSquared() > 1e-4f
            ? Vector3.Normalize(Vector3.Cross(Vector3.UnitY, Vector3.Normalize(hipsFwd)))
            : Vector3.UnitX;

        for (int j = 0; j < 3; j++)
        {
            int spIdx = spineIndices[j];
            float w = spineWeights[j];
            Quaternion qTwist = Quaternion.CreateFromAxisAngle(Vector3.UnitY, tDeg * w * (MathF.PI / 180f));
            Quaternion qLean = Quaternion.CreateFromAxisAngle(leanAxis, leanDeg * w * (MathF.PI / 180f));
            Quaternion qAdd = Quaternion.Normalize(qTwist * qLean);
            Quaternion tgtW = Quaternion.Normalize(qAdd * workRot[spIdx]);
            Quaternion parW = rig.Nodes[spIdx].ParentIndex >= 0 ? workRot[rig.Nodes[spIdx].ParentIndex] : Quaternion.Identity;
            workLocal[spIdx] = Quaternion.Normalize(Quaternion.Conjugate(parW) * tgtW);
            EvaluateFk(rig, workLocal, outHips, hipsIdx, workPos, workRot);
        }

        // L3 Clavicle 0.25*delta elevation (+ record 0.75*delta for 2-Bone IK elbow pole)
        outDeltaAbdL = Math.Clamp(srcAbdLDeg * (exag.E - 1f) * wStrike, -12f, +16f) * eScale;
        outDeltaAbdR = Math.Clamp(srcAbdRDeg * (exag.E - 1f) * wStrike, -12f, +16f) * eScale;

        ApplyClavicleElevation(rig, workLocal, workPos, workRot, shLIdx, armL1Idx, 0.25f * outDeltaAbdL * (MathF.PI / 180f));
        ApplyClavicleElevation(rig, workLocal, workPos, workRot, shRIdx, armR1Idx, 0.25f * outDeltaAbdR * (MathF.PI / 180f));
        EvaluateFk(rig, workLocal, outHips, hipsIdx, workPos, workRot);

        // L4 Weapon Anchor Shift + Spine Twist Follow + Outward Push
        if (!wepVis)
        {
            outWepPos = baseWepPos;
            outWepRot = baseWepRot;
            return;
        }

        Quaternion torsoDelta = Quaternion.Normalize(workRot[spineIndices[2]] * Quaternion.Conjugate(baseWRot[spineIndices[2]]));
        float holdSum = holdL + holdR;
        if (holdSum > 1e-3f)
        {
            Vector3 curPalmL = workPos[armL3Idx] + Vector3.Transform(CerimPalmLocalL, workRot[armL3Idx]);
            Vector3 curPalmR = workPos[armR3Idx] + Vector3.Transform(CerimPalmLocalR, workRot[armR3Idx]);
            Vector3 basePalmL = baseWPos[armL3Idx] + Vector3.Transform(CerimPalmLocalL, baseWRot[armL3Idx]);
            Vector3 basePalmR = baseWPos[armR3Idx] + Vector3.Transform(CerimPalmLocalR, baseWRot[armR3Idx]);
            Vector3 handDelta = ((curPalmL - basePalmL) * holdL + (curPalmR - basePalmR) * holdR) / holdSum;
            float handBlend = Math.Clamp(holdSum, 0f, 1f);
            outWepPos = baseWepPos + handDelta * handBlend;
            outWepRot = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, torsoDelta, 0.65f * handBlend) * baseWepRot);
        }
        else
        {
            outWepPos = baseWepPos + (outHips - baseHips);
            outWepRot = baseWepRot;
        }

        if (pushDir.LengthSquared() > 0.5f && exag.Push > 0f && wStrike > 0f)
            outWepPos += pushDir * (exag.Push * wStrike * pScale);
    }

    private static void ApplyClavicleElevation(
        RigHierarchy rig,
        Quaternion[] localRots,
        Vector3[] worldPos,
        Quaternion[] worldRot,
        int shIdx,
        int armIdx,
        float elevRad)
    {
        if (MathF.Abs(elevRad) < 1e-5f) return;
        Vector3 shToArm = worldPos[armIdx] - worldPos[shIdx];
        if (shToArm.LengthSquared() < 1e-6f) return;
        Vector3 axis = Vector3.Cross(shToArm, Vector3.UnitY);
        if (axis.LengthSquared() < 1e-6f) return;
        axis = Vector3.Normalize(axis);
        Quaternion qElev = Quaternion.CreateFromAxisAngle(axis, elevRad);
        Quaternion tgtW = Quaternion.Normalize(qElev * worldRot[shIdx]);
        Quaternion parW = rig.Nodes[shIdx].ParentIndex >= 0 ? worldRot[rig.Nodes[shIdx].ParentIndex] : Quaternion.Identity;
        localRots[shIdx] = Quaternion.Normalize(Quaternion.Conjugate(parW) * tgtW);
    }

    private static void EvaluateFk(
        RigHierarchy rig,
        Quaternion[] localRots,
        Vector3 hipsPos,
        int hipsIdx,
        Vector3[] worldPos,
        Quaternion[] worldRot)
    {
        int cn = rig.Nodes.Count;
        for (int i = 0; i < cn; i++)
        {
            var node = rig.Nodes[i];
            Vector3 lp = (i == hipsIdx) ? hipsPos : node.RestPos;
            Quaternion lr = localRots[i];
            if (node.ParentIndex < 0)
            {
                worldPos[i] = lp;
                worldRot[i] = lr;
            }
            else
            {
                int p = node.ParentIndex;
                worldPos[i] = worldPos[p] + Vector3.Transform(lp, worldRot[p]);
                worldRot[i] = Quaternion.Normalize(worldRot[p] * lr);
            }
        }
    }

    /// <summary>
    /// Exact analytical cosine-law 2-Bone IK solver (upper -> mid -> end), with outward elbow pole rotation hint
    /// and end-effector world orientation preservation.
    /// </summary>
    private static void SolveTwoBoneIK(
        RigHierarchy rig,
        Quaternion[] localRots,
        Vector3[] worldPos,
        Quaternion[] worldRot,
        Vector3 hipsPos,
        int hipsIdx,
        int upperIdx,
        int midIdx,
        int endIdx,
        Vector3 targetEndPos,
        float poleRollRad,
        Vector3 chestPos,
        Quaternion preserveEndWorldRot,
        bool isLeg)
    {
        Vector3 s = worldPos[upperIdx];
        Vector3 e0 = worldPos[midIdx];
        Vector3 w0 = worldPos[endIdx];

        float a = Vector3.Distance(e0, s);
        float b = Vector3.Distance(w0, e0);
        Vector3 toT = targetEndPos - s;
        float dist = toT.Length();
        if (a < 1e-4f || b < 1e-4f || dist < 1e-4f) return;

        float c = Math.Clamp(dist, MathF.Abs(a - b) + 1e-4f, (a + b) - 1e-4f);
        Vector3 dirT = toT / dist;

        float cosAlpha = Math.Clamp((a * a + c * c - b * b) / (2f * a * c), -1f, 1f);
        float sinAlpha = MathF.Sqrt(MathF.Max(0f, 1f - cosAlpha * cosAlpha));

        Vector3 eVec = e0 - s;
        Vector3 perp = eVec - dirT * Vector3.Dot(eVec, dirT);
        if (perp.LengthSquared() < 1e-8f)
        {
            Vector3 fallback = isLeg ? Vector3.UnitZ : -Vector3.UnitZ;
            perp = fallback - dirT * Vector3.Dot(fallback, dirT);
            if (perp.LengthSquared() < 1e-8f)
                perp = Vector3.Cross(dirT, Vector3.UnitX);
        }
        perp = Vector3.Normalize(perp);

        // Apply L3 outward elbow pole roll, automatically choosing the sign that moves the elbow away from chest when poleRollRad > 0
        if (!isLeg && MathF.Abs(poleRollRad) > 1e-4f)
        {
            float mag = MathF.Abs(poleRollRad);
            Vector3 pPlus = Vector3.Normalize(Vector3.Transform(perp, Quaternion.CreateFromAxisAngle(dirT, +mag)));
            Vector3 pMinus = Vector3.Normalize(Vector3.Transform(perp, Quaternion.CreateFromAxisAngle(dirT, -mag)));
            Vector3 ePlus = s + dirT * (a * cosAlpha) + pPlus * (a * sinAlpha);
            Vector3 eMinus = s + dirT * (a * cosAlpha) + pMinus * (a * sinAlpha);
            float dPlus = Vector3.DistanceSquared(ePlus, chestPos);
            float dMinus = Vector3.DistanceSquared(eMinus, chestPos);
            bool wantOutward = poleRollRad > 0f;
            perp = (wantOutward ? (dPlus >= dMinus) : (dPlus < dMinus)) ? pPlus : pMinus;
        }

        Vector3 e1 = s + dirT * (a * cosAlpha) + perp * (a * sinAlpha);

        // 1. Rotate upper bone so mid joint lands on e1
        Quaternion qUpper = FromToRotation(Vector3.Normalize(e0 - s), Vector3.Normalize(e1 - s));
        Quaternion newUpperW = Quaternion.Normalize(qUpper * worldRot[upperIdx]);
        Quaternion parUpperW = rig.Nodes[upperIdx].ParentIndex >= 0 ? worldRot[rig.Nodes[upperIdx].ParentIndex] : Quaternion.Identity;
        localRots[upperIdx] = Quaternion.Normalize(Quaternion.Conjugate(parUpperW) * newUpperW);
        EvaluateFk(rig, localRots, hipsPos, hipsIdx, worldPos, worldRot);

        // 2. Rotate mid bone so end joint lands on targetEndPos
        Vector3 eCur = worldPos[midIdx];
        Vector3 wCur = worldPos[endIdx];
        Vector3 curFore = wCur - eCur;
        Vector3 tgtFore = targetEndPos - eCur;
        if (curFore.LengthSquared() > 1e-8f && tgtFore.LengthSquared() > 1e-8f)
        {
            Quaternion qMid = FromToRotation(Vector3.Normalize(curFore), Vector3.Normalize(tgtFore));
            Quaternion newMidW = Quaternion.Normalize(qMid * worldRot[midIdx]);
            Quaternion parMidW = rig.Nodes[midIdx].ParentIndex >= 0 ? worldRot[rig.Nodes[midIdx].ParentIndex] : Quaternion.Identity;
            localRots[midIdx] = Quaternion.Normalize(Quaternion.Conjugate(parMidW) * newMidW);
            EvaluateFk(rig, localRots, hipsPos, hipsIdx, worldPos, worldRot);
        }

        // 3. Preserve end effector world rotation cleanly
        Quaternion parEndW = rig.Nodes[endIdx].ParentIndex >= 0 ? worldRot[rig.Nodes[endIdx].ParentIndex] : Quaternion.Identity;
        localRots[endIdx] = Quaternion.Normalize(Quaternion.Conjugate(parEndW) * preserveEndWorldRot);
        EvaluateFk(rig, localRots, hipsPos, hipsIdx, worldPos, worldRot);
    }

    private static Quaternion FromToRotation(Vector3 from, Vector3 to)
    {
        float dot = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
        if (dot > 0.999999f) return Quaternion.Identity;
        if (dot < -0.999999f)
        {
            Vector3 ortho = MathF.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
            Vector3 axis = Vector3.Normalize(Vector3.Cross(from, ortho));
            return Quaternion.CreateFromAxisAngle(axis, MathF.PI);
        }
        Vector3 c = Vector3.Cross(from, to);
        float w = 1f + dot;
        return Quaternion.Normalize(new Quaternion(c.X, c.Y, c.Z, w));
    }

    private static float ExtractTwistDegY(Quaternion q)
    {
        if (q.W < 0f) q = -q;
        float len = MathF.Sqrt(q.Y * q.Y + q.W * q.W);
        if (len < 1e-6f) return 0f;
        return 2f * MathF.Atan2(q.Y / len, q.W / len) * (180f / MathF.PI);
    }

    private static float DistToStaffSegment(Vector3 gripLocal)
    {
        float rad = MathF.Sqrt(gripLocal.X * gripLocal.X + gripLocal.Y * gripLocal.Y);
        float axial = MathF.Max(0f, MathF.Abs(gripLocal.Z) - 1.05f);
        return MathF.Sqrt(rad * rad + axial * axial);
    }

    private static float ComputePalmHoldWeight(Vector3 gripLocal)
    {
        float d = DistToStaffSegment(gripLocal);
        return 1f - Smoothstep((d - 0.10f) / 0.10f);
    }

    private static float ComputeStaffHoldWeight(Vector3 gripLocal)
    {
        float d = DistToStaffSegment(gripLocal);
        return 1f - Smoothstep((d - 0.12f) / 0.11f);
    }

    private static float[] ComputeFootLockWeights(Vector3[][] baseWorldPos, int footIdx, float groundY, float frameRate)
    {
        int n = baseWorldPos.Length;
        var w = new float[n];
        bool locked = false;
        int enterRun = 0;
        int releaseCountdown = 0;

        for (int f = 0; f < n; f++)
        {
            Vector3 fp = baseWorldPos[f][footIdx];
            float h = fp.Y - groundY;
            float vHoriz = 0f;
            if (f > 0)
            {
                Vector3 d = fp - baseWorldPos[f - 1][footIdx];
                vHoriz = MathF.Sqrt(d.X * d.X + d.Z * d.Z) * frameRate;
            }

            if (!locked)
            {
                if (h <= 0.03f && vHoriz <= 0.12f)
                {
                    enterRun++;
                    if (enterRun >= 3)
                    {
                        locked = true;
                        w[f] = 1f;
                        // Backfill smooth 2-frame ramp into lock
                        if (f >= 1) w[f - 1] = MathF.Max(w[f - 1], 0.67f);
                        if (f >= 2) w[f - 2] = MathF.Max(w[f - 2], 0.33f);
                    }
                }
                else
                {
                    enterRun = 0;
                }
            }
            else
            {
                if (h >= 0.05f || vHoriz >= 0.20f)
                {
                    locked = false;
                    enterRun = 0;
                    releaseCountdown = 3;
                }
                else
                {
                    w[f] = 1f;
                }
            }

            if (!locked && releaseCountdown > 0)
            {
                w[f] = Smoothstep(releaseCountdown / 3f);
                releaseCountdown--;
            }
        }
        return w;
    }

    private static float EvalStaffMinGroundGap(Vector3 wepPos, Quaternion wepRot, float groundY)
    {
        float minGap = float.PositiveInfinity;
        for (int k = 0; k < 33; k++)
        {
            float z = -StaffHalfLen + (2f * StaffHalfLen) * (k / 32f);
            Vector3 p = wepPos + Vector3.Transform(new Vector3(0f, 0f, z), wepRot);
            float gap = p.Y - groundY - JadeMeshBuilder.EvalTargetStaffRadius(z);
            if (gap < minGap) minGap = gap;
        }
        return minGap;
    }

    private static float EvalStaffMinShoulderGap(Vector3 wepPos, Quaternion wepRot, Vector3 shL, Vector3 shR)
    {
        float minGap = float.PositiveInfinity;
        for (int k = 0; k < 33; k++)
        {
            float z = -StaffHalfLen + (2f * StaffHalfLen) * (k / 32f);
            Vector3 p = wepPos + Vector3.Transform(new Vector3(0f, 0f, z), wepRot);
            float rStaff = JadeMeshBuilder.EvalTargetStaffRadius(z);
            float gL = Vector3.Distance(p, shL) - ShoulderCapsuleRadius - rStaff;
            float gR = Vector3.Distance(p, shR) - ShoulderCapsuleRadius - rStaff;
            float g = MathF.Min(gL, gR);
            if (g < minGap) minGap = g;
        }
        return minGap;
    }

    private static void SmoothConservativeMin(float[] values, float[] gEnv, int passes)
    {
        int n = values.Length;
        if (n < 3) return;
        var tmp = new float[n];
        for (int p = 0; p < passes; p++)
        {
            for (int f = 0; f < n; f++)
            {
                if (gEnv[f] <= 1e-6f) { tmp[f] = 0f; continue; }
                float l = f > 0 && gEnv[f - 1] > 1e-6f ? values[f - 1] : values[f];
                float c = values[f];
                float r = f + 1 < n && gEnv[f + 1] > 1e-6f ? values[f + 1] : values[f];
                float avg = 0.25f * l + 0.50f * c + 0.25f * r;
                tmp[f] = MathF.Min(c, avg);
            }
            Array.Copy(tmp, values, n);
        }
    }

    private static void SmoothConservativeMax(float[] values, float[] gEnv, float maxCap, int passes)
    {
        int n = values.Length;
        if (n < 3) return;
        var tmp = new float[n];
        for (int p = 0; p < passes; p++)
        {
            for (int f = 0; f < n; f++)
            {
                if (gEnv[f] <= 1e-6f) { tmp[f] = 0f; continue; }
                float l = f > 0 ? values[f - 1] : 0f;
                float c = values[f];
                float r = f + 1 < n ? values[f + 1] : 0f;
                float avg = 0.25f * l + 0.50f * c + 0.25f * r;
                tmp[f] = Math.Clamp(MathF.Max(c, avg), 0f, maxCap * gEnv[f]);
            }
            Array.Copy(tmp, values, n);
        }
    }

    private static float Smoothstep(float x)
    {
        float c = Math.Clamp(x, 0f, 1f);
        return c * c * (3f - 2f * c);
    }

    private static float StepH(float x0, float x1, float f) =>
        Smoothstep((f - x0) / MathF.Max(x1 - x0, 1e-4f));

    private static float Pulse(float x0, float xm, float x1, float f)
    {
        if (f <= x0 || f >= x1) return 0f;
        if (f <= xm) return Smoothstep((f - x0) / MathF.Max(xm - x0, 1e-4f));
        return Smoothstep((x1 - f) / MathF.Max(x1 - xm, 1e-4f));
    }

    private static void ApplyArmAPoseOffset(RigHierarchy rig, Quaternion[] worldRots, string rootArmBone, float deltaZRad)
    {
        if (!rig.IndexByName.TryGetValue(rootArmBone, out int rootIdx)) return;
        Quaternion delta = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, deltaZRad);
        var inSubtree = new HashSet<int> { rootIdx };
        for (int i = rootIdx; i < rig.Nodes.Count; i++)
        {
            if (i == rootIdx || inSubtree.Contains(rig.Nodes[i].ParentIndex))
            {
                inSubtree.Add(i);
                worldRots[i] = Quaternion.Normalize(delta * worldRots[i]);
            }
        }
    }

    // Verified 60fps keyframe event tables matching MK11 script bytecode, kinematic analysis,
    // and Moon Studios #118 cancel/combo windows in JadeStaffPolicy.Default*Spec.
    internal static JadeMotionEvent[] BuildB2Events() => new[]
    {
        new JadeMotionEvent(12, JadeMotionEventKind.HitStart, 1, 1.65f, "b2_hit1"),
        new JadeMotionEvent(15, JadeMotionEventKind.HitEnd, 1, 1.75f, "b2_hit1"),
        new JadeMotionEvent(18, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_b2124"),
        new JadeMotionEvent(18, JadeMotionEventKind.HitStart, 2, 1.76f, "b2_hit2"),
        new JadeMotionEvent(25, JadeMotionEventKind.HitEnd, 2, 1.71f, "b2_hit2"),
        new JadeMotionEvent(30, JadeMotionEventKind.HitStart, 3, 1.88f, "b2_hit3"),
        new JadeMotionEvent(38, JadeMotionEventKind.HitEnd, 3, 1.85f, "b2_hit3"),
        new JadeMotionEvent(42, JadeMotionEventKind.Custom, 0, 0.700f, "seamless_chain_frame"),
        new JadeMotionEvent(43, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_b2124"),
        new JadeMotionEvent(43, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(49, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(56, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    internal static JadeMotionEvent[] BuildB2124Events() => new[]
    {
        new JadeMotionEvent(30, JadeMotionEventKind.HitStart, 1, 2.45f, "b2124_hit1_sweep"),
        new JadeMotionEvent(35, JadeMotionEventKind.HitEnd, 1, 2.45f, "b2124_hit1_sweep"),
        new JadeMotionEvent(46, JadeMotionEventKind.HitStart, 2, 1.18f, "b2124_hit2_overhead"),
        new JadeMotionEvent(52, JadeMotionEventKind.HitEnd, 2, 1.18f, "b2124_hit2_overhead"),
        new JadeMotionEvent(64, JadeMotionEventKind.HitStart, 3, 2.59f, "b2124_hit3_lowslash"),
        new JadeMotionEvent(69, JadeMotionEventKind.HitEnd, 3, 2.59f, "b2124_hit3_lowslash"),
        new JadeMotionEvent(75, JadeMotionEventKind.Custom, 1, 0f, "vault_takeoff"),
        new JadeMotionEvent(81, JadeMotionEventKind.HitStart, 4, 1.01f, "b2124_hit4_vaultkick"),
        new JadeMotionEvent(83, JadeMotionEventKind.Custom, 2, 1.01f, "vault_apex"),
        new JadeMotionEvent(85, JadeMotionEventKind.HitEnd, 4, 1.01f, "b2124_hit4_vaultkick"),
        new JadeMotionEvent(90, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_next"),
        new JadeMotionEvent(92, JadeMotionEventKind.Custom, 3, 2.33f, "vault_landing"),
        new JadeMotionEvent(96, JadeMotionEventKind.ComboWindowStart, 1, 0f, "next_attack"),
        new JadeMotionEvent(96, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(102, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(108, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_next"),
        new JadeMotionEvent(108, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    internal static JadeMotionEvent[] BuildRazorRang1Events() => new[]
    {
        new JadeMotionEvent(19, JadeMotionEventKind.ProjectileSpawn, 1, 0.35f, "razorrang_1_spawn"),
        new JadeMotionEvent(25, JadeMotionEventKind.HoldBranchCheck, 1, 0.417f, "hold_branch_razorrang_2"),
        new JadeMotionEvent(38, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_next"),
        new JadeMotionEvent(40, JadeMotionEventKind.ProjectileOrbitEnd, 1, 0.35f, "razorrang_1_straight"),
        new JadeMotionEvent(40, JadeMotionEventKind.ProjectileRelease, 1, 0f, "razorrang_1_release"),
        new JadeMotionEvent(43, JadeMotionEventKind.ComboWindowStart, 1, 0f, "next_attack"),
        new JadeMotionEvent(43, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(48, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(54, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_next"),
        new JadeMotionEvent(54, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    internal static JadeMotionEvent[] BuildRazorRang2Events() => new[]
    {
        new JadeMotionEvent(30, JadeMotionEventKind.ProjectileSpawn, 2, 0.35f, "razorrang_2_spawn"),
        new JadeMotionEvent(48, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_next"),
        new JadeMotionEvent(51, JadeMotionEventKind.ProjectileOrbitEnd, 2, 0.35f, "razorrang_2_straight"),
        new JadeMotionEvent(51, JadeMotionEventKind.ProjectileRelease, 2, 0f, "razorrang_2_release"),
        new JadeMotionEvent(54, JadeMotionEventKind.ComboWindowStart, 1, 0f, "next_attack"),
        new JadeMotionEvent(54, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(59, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(64, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_next"),
        new JadeMotionEvent(64, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // ---- 7 New Full-Moveset MK11 Jade Signature Moves (60fps kinematically verified) ----

    // 1. Run Attack: Specialmoves.Specialmove_Shadow_Kick (trimmed 74f, +2.84m flying lunge, staff tucked in hand)
    internal static JadeMotionEvent[] BuildRunShadowKickEvents() => new[]
    {
        new JadeMotionEvent(9,  JadeMotionEventKind.VfxCue, 1, 1.0f, "vfx_shadow_kick_dash"),
        new JadeMotionEvent(11, JadeMotionEventKind.HitStart, 1, 2.60f, "shadow_kick_hit1"),
        new JadeMotionEvent(26, JadeMotionEventKind.HitEnd, 1, 2.84f, "shadow_kick_hit1"),
        new JadeMotionEvent(28, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_next"),
        new JadeMotionEvent(34, JadeMotionEventKind.ComboWindowStart, 1, 0f, "next_attack"),
        new JadeMotionEvent(34, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(40, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(46, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_next"),
        new JadeMotionEvent(46, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // 2. Roll Attack: Specialmoves.Specialmove_Trip (trimmed 68f, low 2-hit staff sweep, maxZ=1.40m)
    internal static JadeMotionEvent[] BuildRollTripEvents() => new[]
    {
        new JadeMotionEvent(11, JadeMotionEventKind.HitStart, 1, 1.40f, "roll_trip_hit1"),
        new JadeMotionEvent(17, JadeMotionEventKind.HitEnd, 1, 1.40f, "roll_trip_hit1"),
        new JadeMotionEvent(22, JadeMotionEventKind.HitStart, 2, 1.33f, "roll_trip_hit2"),
        new JadeMotionEvent(28, JadeMotionEventKind.HitEnd, 2, 1.33f, "roll_trip_hit2"),
        new JadeMotionEvent(28, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_next"),
        new JadeMotionEvent(34, JadeMotionEventKind.ComboWindowStart, 1, 0f, "next_attack"),
        new JadeMotionEvent(34, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(40, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(46, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_next"),
        new JadeMotionEvent(46, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // 3. Quickstep Attack: Attacks.FrontPunch_3 (trimmed 60f, snappy advancing staff strike, +0.54m lunge, maxZ=1.64m)
    internal static JadeMotionEvent[] BuildQuickstepStrikeEvents() => new[]
    {
        new JadeMotionEvent(11, JadeMotionEventKind.HitStart, 1, 1.64f, "quickstep_hit1"),
        new JadeMotionEvent(16, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_next"),
        new JadeMotionEvent(18, JadeMotionEventKind.HitEnd, 1, 1.64f, "quickstep_hit1"),
        new JadeMotionEvent(22, JadeMotionEventKind.ComboWindowStart, 1, 0f, "next_attack"),
        new JadeMotionEvent(22, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(27, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(33, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_next"),
        new JadeMotionEvent(33, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // 4. Charged Heavy Attack: Attacks.Duck_BackPunch_1 (trimmed 62f, iconic D2 towering uppercut, y->2.55m)
    internal static JadeMotionEvent[] BuildChargeD2Events() => new[]
    {
        new JadeMotionEvent(6,  JadeMotionEventKind.VfxCue, 1, 1.0f, "vfx_d2_uppercut"),
        new JadeMotionEvent(7,  JadeMotionEventKind.HitStart, 1, 1.12f, "charge_d2_uppercut"),
        new JadeMotionEvent(16, JadeMotionEventKind.HitEnd, 1, 1.12f, "charge_d2_uppercut"),
        new JadeMotionEvent(18, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_next"),
        new JadeMotionEvent(25, JadeMotionEventKind.ComboWindowStart, 1, 0f, "next_attack"),
        new JadeMotionEvent(25, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(30, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(36, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_next"),
        new JadeMotionEvent(36, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // 5. Plunge Attack & Rune 3: Specialmoves.Specialmove_Staff_Slam (trimmed 76f, ground-shattering staff slam)
    internal static JadeMotionEvent[] BuildStaffSlamEvents() => new[]
    {
        new JadeMotionEvent(15, JadeMotionEventKind.HitStart, 1, 1.28f, "staff_slam_impact"),
        new JadeMotionEvent(18, JadeMotionEventKind.VfxCue, 1, 1.0f, "vfx_slam_shockwave"),
        new JadeMotionEvent(25, JadeMotionEventKind.HitEnd, 1, 1.28f, "staff_slam_impact"),
        new JadeMotionEvent(28, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_next"),
        new JadeMotionEvent(35, JadeMotionEventKind.ComboWindowStart, 1, 0f, "next_attack"),
        new JadeMotionEvent(35, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(42, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(48, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_next"),
        new JadeMotionEvent(48, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // 6. Parry: Specialmoves.Specialmove_Reflect (trimmed 92f, Bo Staff vertical spinning deflect shield)
    internal static JadeMotionEvent[] BuildParryEvents() => new[]
    {
        new JadeMotionEvent(6,  JadeMotionEventKind.VfxCue, 1, 1.0f, "vfx_parry_shield"),
        new JadeMotionEvent(6,  JadeMotionEventKind.HitStart, 1, 1.25f, "parry_deflect_window"),
        new JadeMotionEvent(28, JadeMotionEventKind.HitEnd, 1, 1.25f, "parry_deflect_window"),
        new JadeMotionEvent(30, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_next"),
        new JadeMotionEvent(35, JadeMotionEventKind.ComboWindowStart, 1, 0f, "next_attack"),
        new JadeMotionEvent(35, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(42, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(50, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_next"),
        new JadeMotionEvent(50, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // 7. Rune 2: Specialmoves.Spinning_Bo_Miss (trimmed 86f, advancing 4-hit helicopter windmill spin, +1.52m)
    internal static JadeMotionEvent[] BuildSpinningBoEvents() => new[]
    {
        new JadeMotionEvent(6,  JadeMotionEventKind.VfxCue, 1, 1.0f, "vfx_spinning_bo_whirl"),
        new JadeMotionEvent(8,  JadeMotionEventKind.HitStart, 1, 1.32f, "spinning_bo_hit1"),
        new JadeMotionEvent(15, JadeMotionEventKind.HitEnd, 1, 1.32f, "spinning_bo_hit1"),
        new JadeMotionEvent(18, JadeMotionEventKind.HitStart, 2, 1.32f, "spinning_bo_hit2"),
        new JadeMotionEvent(26, JadeMotionEventKind.HitEnd, 2, 1.32f, "spinning_bo_hit2"),
        new JadeMotionEvent(29, JadeMotionEventKind.HitStart, 3, 1.40f, "spinning_bo_hit3"),
        new JadeMotionEvent(37, JadeMotionEventKind.HitEnd, 3, 1.40f, "spinning_bo_hit3"),
        new JadeMotionEvent(40, JadeMotionEventKind.HitStart, 4, 1.40f, "spinning_bo_hit4"),
        new JadeMotionEvent(52, JadeMotionEventKind.HitEnd, 4, 1.40f, "spinning_bo_hit4"),
        new JadeMotionEvent(52, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_next"),
        new JadeMotionEvent(58, JadeMotionEventKind.ComboWindowStart, 1, 0f, "next_attack"),
        new JadeMotionEvent(58, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(63, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(68, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_next"),
        new JadeMotionEvent(68, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };
}
