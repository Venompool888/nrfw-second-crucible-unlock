#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace TieShanKao;

internal sealed class Motion
{
    internal readonly float Duration, HideBallAt, Radius;
    internal readonly string[] Bones;
    internal readonly Vector3[] Hips, Centers;
    internal readonly Quaternion[] Rotations, Spins;
    public Motion(Stream stream)
    {
        using var r = new BinaryReader(stream);
        if (r.ReadUInt32() != 0x314b5354) throw new InvalidDataException("Motion format");
        Duration = r.ReadSingle();
        HideBallAt = r.ReadSingle();
        Radius = r.ReadSingle();
        var count = r.ReadUInt16();
        var channels = r.ReadUInt16();
        if (count != 901 || channels != 21 || Duration != 12 ||
            !(HideBallAt > 8 && HideBallAt < 9) || !(Radius > .11f && Radius < .13f))
            throw new InvalidDataException("Unexpected take");
        Bones = new string[channels];
        var seen = new HashSet<string>();
        for (int j=0; j<channels; j++)
        {
            Bones[j] = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
            if (!Bones[j].EndsWith("_JNT",StringComparison.Ordinal) || !seen.Add(Bones[j]))
                throw new InvalidDataException("Bad bone name");
        }
        Hips = new Vector3[count];
        Centers = new Vector3[count];
        Rotations = new Quaternion[count*channels];
        Spins = new Quaternion[count];
        for (int i=0; i<count; i++)
        {
            Hips[i] = Position();
            for (int j=0; j<channels; j++) Rotations[i*channels+j] = Rotation();
            Centers[i] = Position();
            Spins[i] = Rotation();
        }
        if (stream.Position != stream.Length) throw new InvalidDataException("Trailing bytes");
        Vector3 Position()
        {
            var v = new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            if (!float.IsFinite(v.LengthSquared())) throw new InvalidDataException("Position");
            return v;
        }
        Quaternion Rotation()
        {
            var q = new Quaternion(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            if (!(Math.Abs(q.LengthSquared()-1f)<.001f)) throw new InvalidDataException("Rotation");
            return Quaternion.Normalize(q);
        }
    }

    // The 1.25x retime is already in the file. Evaluate at the actual render
    // time, independent of GPU frame rate. End keys are inclusive.
    internal bool Sample(float seconds, Quaternion[] pose, out Vector3 hip, out Vector3 center, out Quaternion spin)
    {
        float sample = Math.Clamp(seconds/Duration,0,1)*(Hips.Length-1);
        int a = Math.Min((int)sample,Hips.Length-2), b = a+1;
        float f = sample-a;
        int n = Bones.Length;
        for (int j=0; j<n; j++)
            pose[j] = Quaternion.Slerp(Rotations[a*n+j],Rotations[b*n+j],f);
        hip = Vector3.Lerp(Hips[a],Hips[b],f);
        center = Vector3.Lerp(Centers[a],Centers[b],f);
        spin = Quaternion.Slerp(Spins[a],Spins[b],f);
        return seconds >= 0 && seconds < HideBallAt;
    }
}
