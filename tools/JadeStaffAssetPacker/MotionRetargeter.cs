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

internal static class JadeMotionRetargeter
{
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
        JadeMotionEvent[] events)
    {
        int frameCount = charClip.NumFrames;
        const float frameRate = 60f;
        int outBoneCount = BoneMapping.Length;

        var boneNames = BoneMapping.Select(m => m.CerimBone).ToArray();
        var mapByCerimIdx = new Dictionary<int, (int outSlot, int mk11Idx, int mk11EffectiveIdx)>();
        for (int s = 0; s < outBoneCount; s++)
        {
            var (cName, mName, rollName) = BoneMapping[s];
            int cIdx = cerimRig.IndexByName[cName];
            int mIdx = jadeRig.IndexByName[mName];
            int effIdx = rollName != null && jadeRig.IndexByName.TryGetValue(rollName, out int ri) ? ri : mIdx;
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
        int cerimRHIdx = cerimRig.IndexByName["armR1_mainJoint3_JNT"];
        int cerimLHIdx = cerimRig.IndexByName["armL1_mainJoint3_JNT"];

        float hipScale = cerimRig.RestWorldPos[cerimHipsIdx].Y / MathF.Max(jadeRig.RestWorldPos[jadeHipsIdx].Y, 0.1f);
        Vector3 jadeHipsRest = jadeRig.RestWorldPos[jadeHipsIdx];
        Vector3 cerimHipsRest = cerimRig.Nodes[cerimHipsIdx].RestPos;

        var posLocTrack = charClip.FindTrack("position_locator");
        var trackByBone = charClip.Tracks.ToDictionary(t => t.BoneName, StringComparer.Ordinal);
        var staffRootTrack = staffClip?.FindTrack("Root");

        Vector3 pl0 = posLocTrack != null
            ? Mk11AnimDecoder.SampleVec3(posLocTrack.TransTimes, posLocTrack.TransValues, 0f, Vector3.Zero)
            : Vector3.Zero;

        var hipsLocalOut = new Vec3[frameCount];
        var boneRotsOut = new Quat[frameCount * outBoneCount];
        var rootPosOut = new Vec3[frameCount];
        var rootYawOut = new float[frameCount];
        var weaponTrackOut = new WeaponPose6DoF[frameCount];

        int jn = jadeRig.Nodes.Count;
        int cn = cerimRig.Nodes.Count;
        var jadeWorldPos = new Vector3[jn];
        var jadeWorldRot = new Quaternion[jn];
        var cerimWorldPos = new Vector3[cn];
        var cerimWorldRot = new Quaternion[cn];

        for (int f = 0; f < frameCount; f++)
        {
            float t = frameCount > 1 ? f * charClip.Duration / (frameCount - 1) : 0f;

            Vector3 pl = posLocTrack != null
                ? Mk11AnimDecoder.SampleVec3(posLocTrack.TransTimes, posLocTrack.TransValues, t, pl0)
                : pl0;

            // Root motion delta (zeroed at frame 0, XZ horizontal translation in Unity LH).
            // All character turns are already baked into Hips/skeleton local rotations, so RootYawDeg stays 0
            // to prevent double-rotation, ±180° wrap spikes, and off-axis forward lunges in Quantum RmCurve.
            Vector3 plDeltaGltf = new(pl.X - pl0.X, 0f, pl.Z - pl0.Z);
            rootPosOut[f] = Mk11Coords.GltfToUnityPos(plDeltaGltf);
            rootYawOut[f] = 0f;

            // 1. Evaluate Jade FK in glTF RH space (subtracting horizontal position_locator so character stays over origin).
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
                {
                    // Remove horizontal root displacement (already in RootPosition / Quantum RmCurve); keep vertical jump height!
                    lp = new Vector3(lp.X - pl.X, lp.Y, lp.Z - pl.Z);
                }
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
            hipsLocalOut[f] = Mk11Coords.GltfToUnityPos(cerimHipsLocalGltf);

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
                    Quaternion parentW = node.ParentIndex >= 0 ? cerimWorldRot[node.ParentIndex] : Quaternion.Identity;
                    lr = Quaternion.Normalize(Quaternion.Conjugate(parentW) * tgtW);

                    // Keep quaternion hemisphere continuous across frames
                    Quat uq = Mk11Coords.GltfToUnityQuat(lr);
                    if (f > 0)
                    {
                        Quat prev = boneRotsOut[(f - 1) * outBoneCount + map.outSlot];
                        if (prev.X * uq.X + prev.Y * uq.Y + prev.Z * uq.Z + prev.W * uq.W < 0f)
                            uq = new Quat(-uq.X, -uq.Y, -uq.Z, -uq.W);
                    }
                    boneRotsOut[f * outBoneCount + map.outSlot] = uq;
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

            // 3. Hand-anchored 6DoF Bo Staff transform relative to root_JNT (compensates Cerim's ~1.5x arm length).
            if (staffVisible && staffRootTrack != null)
            {
                Vector3 staffP = Mk11AnimDecoder.SampleVec3(staffRootTrack.TransTimes, staffRootTrack.TransValues, t, Vector3.Zero);
                Quaternion staffQ = Mk11AnimDecoder.SampleQuat(staffRootTrack.RotTimes, staffRootTrack.RotValues, t, Quaternion.Identity);
                // Remove same horizontal root motion offset pl.X, pl.Z
                Vector3 staffRelGltf = new(staffP.X - pl.X, staffP.Y, staffP.Z - pl.Z);

                Vector3 jRH = jadeWorldPos[jadeRHIdx];
                Vector3 jLH = jadeWorldPos[jadeLHIdx];
                Vector3 cRH = cerimWorldPos[cerimRHIdx];
                Vector3 cLH = cerimWorldPos[cerimLHIdx];

                float dR = Vector3.Distance(staffRelGltf, jRH);
                float dL = Vector3.Distance(staffRelGltf, jLH);
                // Inverse-distance hand blend so smooth hand-swaps track whichever hand holds the staff!
                float wR = 1f / (dR + 0.08f);
                float wL = 1f / (dL + 0.08f);
                float wSum = wR + wL;
                wR /= wSum; wL /= wSum;

                Vector3 anchorSrc = jRH * wR + jLH * wL;
                Vector3 anchorTgt = cRH * wR + cLH * wL;
                Vector3 staffTgtGltf = anchorTgt + (staffRelGltf - anchorSrc);

                Quat wpQ = Mk11Coords.GltfToUnityQuat(staffQ);
                if (f > 0 && weaponTrackOut[f - 1].Visible)
                {
                    Quat prev = weaponTrackOut[f - 1].LocalRotation;
                    if (prev.X * wpQ.X + prev.Y * wpQ.Y + prev.Z * wpQ.Z + prev.W * wpQ.W < 0f)
                        wpQ = new Quat(-wpQ.X, -wpQ.Y, -wpQ.Z, -wpQ.W);
                }

                weaponTrackOut[f] = new WeaponPose6DoF(
                    Mk11Coords.GltfToUnityPos(staffTgtGltf),
                    wpQ,
                    Vec3.One,
                    true);
            }
            else
            {
                weaponTrackOut[f] = WeaponPose6DoF.Hidden;
            }
        }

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
            Events = events,
        };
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

    // Verified 60fps keyframe event tables matching MK11 script bytecode & kinematic analysis.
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
        new JadeMotionEvent(46, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_b2124"),
        new JadeMotionEvent(46, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(66, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_all"),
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
        new JadeMotionEvent(92, JadeMotionEventKind.Custom, 3, 2.33f, "vault_landing"),
        new JadeMotionEvent(95, JadeMotionEventKind.ComboWindowStart, 0, 0f, "queue_next"),
        new JadeMotionEvent(106, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(122, JadeMotionEventKind.ComboWindowEnd, 0, 0f, "queue_next"),
        new JadeMotionEvent(122, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_all"),
    };

    internal static JadeMotionEvent[] BuildRazorRang1Events() => new[]
    {
        new JadeMotionEvent(19, JadeMotionEventKind.ProjectileSpawn, 1, 0.35f, "razorrang_1_spawn"),
        new JadeMotionEvent(25, JadeMotionEventKind.HoldBranchCheck, 1, 0.417f, "hold_branch_razorrang_2"),
        new JadeMotionEvent(40, JadeMotionEventKind.ProjectileOrbitEnd, 1, 0.35f, "razorrang_1_straight"),
        new JadeMotionEvent(40, JadeMotionEventKind.ProjectileRelease, 1, 0f, "razorrang_1_release"),
        new JadeMotionEvent(42, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(56, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_all"),
    };

    internal static JadeMotionEvent[] BuildRazorRang2Events() => new[]
    {
        new JadeMotionEvent(30, JadeMotionEventKind.ProjectileSpawn, 2, 0.35f, "razorrang_2_spawn"),
        new JadeMotionEvent(51, JadeMotionEventKind.ProjectileOrbitEnd, 2, 0.35f, "razorrang_2_straight"),
        new JadeMotionEvent(51, JadeMotionEventKind.ProjectileRelease, 2, 0f, "razorrang_2_release"),
        new JadeMotionEvent(54, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(66, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_all"),
    };

    // ---- 7 New Full-Moveset MK11 Jade Signature Moves (60fps kinematically verified) ----

    // 1. Run Attack: Specialmoves.Specialmove_Shadow_Kick (117f, +2.84m flying lunge, staff tucked in hand)
    internal static JadeMotionEvent[] BuildRunShadowKickEvents() => new[]
    {
        new JadeMotionEvent(9,  JadeMotionEventKind.VfxCue, 1, 1.0f, "vfx_shadow_kick_dash"),
        new JadeMotionEvent(11, JadeMotionEventKind.HitStart, 1, 2.60f, "shadow_kick_hit1"),
        new JadeMotionEvent(26, JadeMotionEventKind.HitEnd, 1, 2.84f, "shadow_kick_hit1"),
        new JadeMotionEvent(46, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(54, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(62, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // 2. Roll Attack: Specialmoves.Specialmove_Trip (94f, low 2-hit staff sweep, maxZ=1.40m)
    internal static JadeMotionEvent[] BuildRollTripEvents() => new[]
    {
        new JadeMotionEvent(11, JadeMotionEventKind.HitStart, 1, 1.40f, "roll_trip_hit1"),
        new JadeMotionEvent(17, JadeMotionEventKind.HitEnd, 1, 1.40f, "roll_trip_hit1"),
        new JadeMotionEvent(22, JadeMotionEventKind.HitStart, 2, 1.33f, "roll_trip_hit2"),
        new JadeMotionEvent(28, JadeMotionEventKind.HitEnd, 2, 1.33f, "roll_trip_hit2"),
        new JadeMotionEvent(36, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(44, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(52, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // 3. Quickstep Attack: Attacks.FrontPunch_3 (87f, snappy advancing staff strike, +0.54m lunge, maxZ=1.64m)
    internal static JadeMotionEvent[] BuildQuickstepStrikeEvents() => new[]
    {
        new JadeMotionEvent(11, JadeMotionEventKind.HitStart, 1, 1.64f, "quickstep_hit1"),
        new JadeMotionEvent(18, JadeMotionEventKind.HitEnd, 1, 1.64f, "quickstep_hit1"),
        new JadeMotionEvent(30, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(38, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(46, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // 4. Charged Heavy Attack: Attacks.Duck_BackPunch_1 (93f, iconic D2 towering uppercut, y->2.55m)
    internal static JadeMotionEvent[] BuildChargeD2Events() => new[]
    {
        new JadeMotionEvent(6,  JadeMotionEventKind.VfxCue, 1, 1.0f, "vfx_d2_uppercut"),
        new JadeMotionEvent(7,  JadeMotionEventKind.HitStart, 1, 1.12f, "charge_d2_uppercut"),
        new JadeMotionEvent(16, JadeMotionEventKind.HitEnd, 1, 1.12f, "charge_d2_uppercut"),
        new JadeMotionEvent(28, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(36, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(44, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // 5. Plunge Attack & Rune 3: Specialmoves.Specialmove_Staff_Slam (101f, ground-shattering staff slam)
    internal static JadeMotionEvent[] BuildStaffSlamEvents() => new[]
    {
        new JadeMotionEvent(15, JadeMotionEventKind.HitStart, 1, 1.28f, "staff_slam_impact"),
        new JadeMotionEvent(18, JadeMotionEventKind.VfxCue, 1, 1.0f, "vfx_slam_shockwave"),
        new JadeMotionEvent(25, JadeMotionEventKind.HitEnd, 1, 1.28f, "staff_slam_impact"),
        new JadeMotionEvent(38, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(48, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(56, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // 6. Parry: Specialmoves.Specialmove_Reflect (131f, Bo Staff vertical spinning deflect shield)
    internal static JadeMotionEvent[] BuildParryEvents() => new[]
    {
        new JadeMotionEvent(6,  JadeMotionEventKind.VfxCue, 1, 1.0f, "vfx_parry_shield"),
        new JadeMotionEvent(6,  JadeMotionEventKind.HitStart, 1, 1.25f, "parry_deflect_window"),
        new JadeMotionEvent(28, JadeMotionEventKind.HitEnd, 1, 1.25f, "parry_deflect_window"),
        new JadeMotionEvent(42, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(54, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(68, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };

    // 7. Rune 2: Specialmoves.Spinning_Bo_Miss (106f, advancing 4-hit helicopter windmill spin, +1.52m)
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
        new JadeMotionEvent(60, JadeMotionEventKind.CancelWindowStart, 1, 0f, "cancel_action"),
        new JadeMotionEvent(66, JadeMotionEventKind.CancelWindowStart, 2, 0f, "cancel_move"),
        new JadeMotionEvent(72, JadeMotionEventKind.CancelWindowStart, 3, 0f, "cancel_all"),
    };
}
