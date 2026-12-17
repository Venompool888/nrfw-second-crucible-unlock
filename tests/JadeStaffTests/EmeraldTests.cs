#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using NRFWJadeStaff;

internal static class EmeraldTests
{
    internal static void Run(Action<bool, string> check)
    {
        var resting = JadeEmerald.Plague(JadeFlow.Rest);
        var striking = JadeEmerald.Plague(JadeFlow.Strike);
        check(resting == (1f, 0f, false), "Rest uses the native mist alone, without bright dots");
        check(striking == (1f, 1f, true), "A staff strike uses both native densities and the Plague material");
        check(JadeEmerald.Plague(JadeFlow.Quiet) == (0f, 0f, false) &&
            JadeEmerald.Plague((JadeFlow)255) == (0f, 0f, false), "Sheathing and unknown states stop all emission");
        var smoke = JadeEmerald.PlagueTint(.039f, .039f, .078f);
        var mask = JadeEmerald.PlagueTint(1.4528301f, 1.4528301f, 4f);
        check(smoke.Y >= .82f && smoke.Y < 1f && mask.Y == 4f && smoke.X < smoke.Z && smoke.Z < smoke.Y &&
            Math.Abs(mask.Z / mask.Y - smoke.Z / smoke.Y) < .00001f, "Lift dark mist while retaining the separate HDR sweep");
        var black = JadeEmerald.PlagueTint(0, 0, 0);
        check(black.Y >= .82f && black.Y <= 1f && black.X < .08f && black.Z > .28f && black.Z < .5f,
            "Even black donor particles get an emerald midtone, below the HDR highlights");
        check(JadeEmerald.PlagueTint(float.NaN, 0, 1).IsFinite, "Invalid donor color cannot poison the material");
        var p = new Vec3[] {
            new(0,0,0), new(.02f,0,.44f), new(.02f,0,-.44f),
            new(-.021f,.001f,.445f), new(-.04f,.002f,1.44f), new(-.04f,-.002f,1.44f),
            new(-.021f,.001f,-.445f), new(-.04f,.002f,-1.44f), new(-.04f,-.002f,-1.44f),
            new(.022f,.002f,-.134f), new(.022f,-.002f,-.134f), new(.022f,-.002f,.134f), new(.022f,.002f,.134f)
        };
        JadeMeshData Fixture(string slot, bool both, bool bridge = false) => new()
        {
            Positions = p, Name = "JAD_GEAR_C_005", Bounds = Bounds3.FromPositions(p),
            Submeshes = new JadeSubmeshData[] {
                new() { MaterialSlot = slot, Indices = bridge ? new[]{ 3,4,5, 9,10,11, 0,1,2, 9,11,12, 6,7,8 }
                    : both ? new[]{ 0,1,2, 3,4,5, 6,7,8 } : new[]{0,1,2, 3,4,5} },
                new() { MaterialSlot = "metal", Indices = new[]{ 1,3,4 } }
            }
        };
        const string staff = "JAD_GEAR_C_005_Staff";
        var sample = Fixture(staff, true);
        var layout = JadeEmerald.Split(sample);
        check(layout != null && layout.Grip.Submeshes[0].Indices.SequenceEqual(new[]{0,1,2}) &&
            layout.Grip.Submeshes[1] == sample.Submeshes[1] && layout.Glass.Positions.SequenceEqual(p.Skip(3).Take(6)) &&
            sample.Submeshes[0].Indices.Length == 9, "Retain winding and metal even inside the same material slot");
        check(JadeEmerald.Split(Fixture(staff, false)) == null && JadeEmerald.Split(Fixture("custom", true)) == null,
            "Unknown or incomplete external staff falls back intact");
        if (layout == null) return;
        AssertLayout(sample, layout, check);
        var three = Fixture(staff, true, bridge: true);
        var full = JadeEmerald.Split(three);
        check(layout.Sections == 2 && layout.Count == 144 && full != null && full.Sections == 3 &&
            full.Section(0) == (.445f, 1.44f) && full.Section(1) == (-.445f, -1.44f) &&
            full.Section(2) == (-.134f, .134f) && full.Count == 164, "Independent end and bridge anchors without external assets");
        if (full != null) AssertLayout(three, full, check);
        var pixels = JadeEmerald.GlassMap();
        int low = 255, high = 0;
        bool emerald = true;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            low = Math.Min(low, pixels[i + 3]);
            high = Math.Max(high, pixels[i + 3]);
            emerald &= pixels[i+1] > pixels[i] && pixels[i+1] >= pixels[i+2];
        }
        check(emerald && low > 0 && low < 100 && high > 155 && high < 255 &&
            pixels.Length == 4 * JadeEmerald.Width * JadeEmerald.Height, "Emerald has clear windows, bright rims and no opaque texels");

        if (Environment.GetEnvironmentVariable("NRFW_TEST_JADE_EMERALD") != "1") return;
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NRFW", "JadeStaffAssets", "meshes");
        JadeMeshData Read(string skin, string model) => JadeMeshFormat.ReadFile(Path.Combine(root, skin, model + ".jmesh"));
        var model = Read("classic", "staff");
        var active = JadeEmerald.Split(model);
        check(active != null && active.Glass.Positions.Length == 400 * 3 &&
            active.Glass.Positions.Count(v => MathF.Abs(v.Z) <= active.Middle) == 120 * 3 &&
            active.Grip.Submeshes.Sum(s => s.Indices.Length) == 1352 * 3,
            "Classic staff includes 280 end, 120 bridge and 1352 opaque triangles");
        if (active != null)
        {
            AssertLayout(model, active, check);
            for (int section = 0; section < active.Sections; ++section)
                check(EnclosesCore(active, section), $"Opaque back faces enclose the core in section {section}");
            check(active.Middle is > .133f and < .135f && active.Sections == 3 &&
                active.Section(2) == (-active.Middle, active.Middle) &&
                active.Grip.Submeshes.SelectMany(s => s.Indices)
                    .All(i => MathF.Abs(model.Positions[i].Z) is > .13f and < .46f),
                "The small third glow stays between wrapped grips and preserves both ferrules");
            Console.WriteLine($"Studio emerald original: {model.Name}, glass={active.Glass.Positions.Length/3}, " +
                $"grip={active.Grip.Submeshes.Sum(s => s.Indices.Length)/3}, ends=±{active.Start:F4}..{active.End:F4}, bridge=±{active.Middle:F4}");
        }
        check(JadeEmerald.Split(Read("emissive", "staff")) == null && JadeEmerald.Split(Read("classic", "glaive")) == null,
            "Alternate staff and glaive keep their authored materials");
    }

    // Sample the real mesh from the axis. With front faces culled every radial
    // ray must meet an outward-facing wall beyond the core, never a reversed face.
    private static bool EnclosesCore(JadeEmerald.Layout layout, int section)
    {
        var (start, end) = layout.Section(section);
        var vertices = layout.Glass.Positions.Select(p => new Vector3(p.X, p.Y, p.Z)).ToArray();
        var indices = layout.Glass.Submeshes[0].Indices;
        for (int slice = 1; slice < 10; ++slice)
        for (int step = 0; step < 32; ++step)
        {
            float angle = (step + .37f) * MathF.Tau / 32;
            var dir = new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0);
            var origin = new Vector3(0, 0, start + (end - start) * slice / 10);
            bool found = false;
            for (int i = 0; i < indices.Length; i += 3)
            {
                var a = vertices[indices[i]];
                var ab = vertices[indices[i + 1]] - a;
                var ac = vertices[indices[i + 2]] - a;
                var p = Vector3.Cross(dir, ac);
                float det = Vector3.Dot(ab, p);
                if (Math.Abs(det) < 1e-9f) continue;
                var q = Vector3.Cross(origin - a, ab);
                float u = Vector3.Dot(origin - a, p) / det;
                float v = Vector3.Dot(dir, q) / det;
                // The two halves of the central ring differ by ~60 nm at z=0.
                const float epsilon = 1e-6f;
                if (u < -epsilon || v < -epsilon || u + v > 1 + epsilon ||
                    Vector3.Dot(ac, q) / det <= 0) continue;
                if (det > 0) return false;
                found = true;
            }
            if (!found) return false;
        }
        return true;
    }

    private static void AssertLayout(JadeMeshData model, JadeEmerald.Layout layout, Action<bool, string> check)
    {
        var shell = layout.Glass;
        var grip = layout.Grip;
        var original = model.Submeshes.Single(s => s.MaterialSlot == "JAD_GEAR_C_005_Staff");
        int inner = 0, outer = 0;
        bool unchanged = true;
        var preserved = grip.Submeshes.Single(s => s.MaterialSlot == original.MaterialSlot);
        // Check every oriented face in its original order, including the two caps.
        for (int i = 0; i < original.Indices.Length; i += 3)
        {
            bool opaque = inner + 2 < preserved.Indices.Length &&
                original.Indices.AsSpan(i, 3).SequenceEqual(preserved.Indices.AsSpan(inner, 3));
            if (opaque) inner += 3;
            else
            {
                for (int j = 0; j < 3; ++j)
                    unchanged &= outer < shell.Positions.Length && shell.Positions[outer++] == model.Positions[original.Indices[i+j]];
            }
        }
        check(unchanged && inner == preserved.Indices.Length && outer == shell.Positions.Length &&
            shell.Submeshes.Single().Indices.SequenceEqual(Enumerable.Range(0, outer)), "No transformed, reordered or duplicated triangles");
        check(shell.Positions.Length + grip.Submeshes.Sum(s => s.Indices.Length) == model.Submeshes.Sum(s => s.Indices.Length)
            && shell.Positions.All(v => MathF.Abs(v.Z) <= layout.Middle ||
                MathF.Abs(v.Z) >= layout.Start && MathF.Abs(v.Z) <= layout.End)
            && shell.Positions.Count(v => v.Z >= layout.Start) == shell.Positions.Count(v => v.Z <= -layout.Start)
            && ReferenceEquals(model.Positions, grip.Positions) && ReferenceEquals(model.Uv0, grip.Uv0),
            "Original silhouette, grip UVs and both long ends survive the material split");
        bool seam = true;
        for (int i = 0; i < shell.Positions.Length; i += 3)
        {
            var uv = shell.Uv0!;
            seam &= uv[i].IsFinite && uv[i+1].IsFinite && uv[i+2].IsFinite;
            if (Math.Abs(shell.Positions[i].Z - shell.Positions[i+1].Z) > .5f)
                seam &= Math.Abs(uv[i].Y - uv[i+1].Y) < .25f;
        }
        check(seam && layout.Start > .43f && layout.Start < .46f && layout.End > 1.43f && layout.End < 1.45f,
            "Glass wrap does not streak at the cylindrical seam");
        bool inside = true, moves = false;
        int first = 0, last = 0, bridge = 0;
        for (int frame = 0; frame < 300; ++frame)
        for (int i = 0; i < layout.Count; ++i)
        {
            var m = JadeEmerald.Mote(i, frame / 60f, layout);
            var p = m.Position;
            bool center = MathF.Abs(p.Z) < layout.Middle;
            if (center && m.Core && m.Alpha > 25) bridge++;
            float u = center ? 0 : (MathF.Abs(p.Z) - layout.Start) / (layout.End - layout.Start);
            inside &= p.IsFinite && (center || u > 0 && u < 1 && (p.Z > 0) == ((i & 1) == 0)) && m.Size > 0;
            if (m.Core)
            {
                float r = MathF.Sqrt(p.X * p.X + p.Y * p.Y);
                inside &= r + m.Size * .5f <= .021f + .018f * u;
                if (!center && m.Alpha > 25 && u < .15f) first++;
                if (m.Alpha > 25 && u > .85f) last++;
                moves |= p != JadeEmerald.Mote(i, 0, layout).Position;
            }
        }
        check(inside && moves && first > 0 && last > 0, "Moving core lights stay inside both tapered rods from ferrule to tip");
        check((bridge > 0) == (layout.Middle > 0), "Only illuminate the bridge when it exists");
    }
}
