using System.Numerics;

namespace CerimStudio.Mk11;

// Temporary, actor-relative constraints for the two studio views. No world
// poses, skeleton clips, geometry or platform-specific assets are emitted.
internal static class GripContacts
{
    internal static Dictionary<string, Dictionary<string, float[]>> Measure(
        RigHierarchy rig, List<Mk11AnimClip> clips, Dictionary<string, List<string>> pairs)
    {
        int right = rig.IndexByName["RightHand"], left = rig.IndexByName["LeftHand"];
        Vector3 Palm(string side, int hand)
        {
            if (!rig.IndexByName.TryGetValue(side + "HandMiddle1", out int mid) ||
                rig.Nodes[mid].ParentIndex != hand)
                return Vector3.UnitX * (side == "Right" ? .055f : -.055f);
            var center = rig.Nodes[mid].RestPos * .85f;
            if (rig.IndexByName.TryGetValue(side + "HandThumb1", out int thumb) &&
                rig.Nodes[thumb].ParentIndex == hand)
                center += rig.Nodes[thumb].RestPos * .15f;
            return center;
        }
        var palmR = Palm("Right", right);
        var palmL = Palm("Left", left);
        var joints = new SortedSet<int>();
        foreach (int hand in new[] { right, left })
            for (int i = hand; i >= 0; i = rig.Nodes[i].ParentIndex) joints.Add(i);
        var pos = new Vector3[rig.Nodes.Count];
        var rot = new Quaternion[pos.Length];
        var byName = clips.GroupBy(c => c.FullKey).ToDictionary(g => g.Key, g => g.First());
        var result = new Dictionary<string, Dictionary<string, float[]>>();
        foreach (var (name, props) in pairs)
        {
            if (props.Count == 0) continue;
            var body = byName[name];
            int count = body.NumFrames;
            if (count < 2 || count > 7201) continue;
            var channels = joints.Select(i => (i, rig.Nodes[i], body.FindTrack(rig.Nodes[i].Name))).ToArray();
            var targets = props.Select(key => byName[key])
                .Select(c => (clip: c, track: c.FindTrack("Root")))
                .Where(t => t.track?.TransTimes?.Length > 0 && t.track.RotTimes?.Length > 0)
                .Select(t => (t.clip, track: t.track!, values: new float[10 * count])).ToArray();
            if (targets.Length == 0) continue;
            for (int frame = 0; frame < count; frame++)
            {
                float phase = (float)frame / (count - 1);
                float time = phase * body.Duration;
                foreach (var (i, joint, tr) in channels)
                {
                    var p = Mk11AnimDecoder.SampleVec3(tr?.TransTimes, tr?.TransValues, time, joint.RestPos);
                    var q = Mk11AnimDecoder.SampleQuat(tr?.RotTimes, tr?.RotValues, time, joint.RestRot);
                    int parent = joint.ParentIndex;
                    pos[i] = parent < 0 ? p : pos[parent] + Vector3.Transform(p, rot[parent]);
                    rot[i] = parent < 0 ? q : Quaternion.Normalize(rot[parent] * q);
                }
                // Both transforms include the same root travel. The subtraction
                // cancels it, even when the studio's travel switch is off.
                var r = pos[right] + Vector3.Transform(palmR, rot[right]);
                var l = pos[left] + Vector3.Transform(palmL, rot[left]);
                foreach (var (clip, track, values) in targets)
                {
                    float t = phase * clip.Duration;
                    var p = Mk11AnimDecoder.SampleVec3(track.TransTimes, track.TransValues, t, Vector3.Zero);
                    var q = Mk11AnimDecoder.SampleQuat(track.RotTimes, track.RotValues, t, Quaternion.Identity);
                    Store(values.AsSpan(10 * frame, 10), r, l, rot[right], p, q);
                }
            }
            var rows = new Dictionary<string, float[]>();
            foreach (var (clip, _, values) in targets)
                if (values.All(float.IsFinite))
                    rows[clip.FullKey[(name.Length + 1)..]] = values;
            if (rows.Count > 0) result[name] = rows;
        }
        return result;
    }

    internal static void Store(Span<float> row, Vector3 right, Vector3 left,
        Quaternion wrist, Vector3 origin, Quaternion orientation)
    {
        var inverse = Quaternion.Conjugate(orientation);
        var qr = Quaternion.Normalize(Quaternion.Conjugate(wrist) * orientation);
        var r = Vector3.Transform(right - origin, inverse);
        var l = Vector3.Transform(left - origin, inverse);
        row[0] = qr.X; row[1] = qr.Y; row[2] = qr.Z; row[3] = qr.W;
        row[4] = r.X; row[5] = r.Y; row[6] = r.Z;
        row[7] = l.X; row[8] = l.Y; row[9] = l.Z;
        for (int i = 0; i < row.Length; i++) row[i] = MathF.Round(row[i], 5);
    }
}
