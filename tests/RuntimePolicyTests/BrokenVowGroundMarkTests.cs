using System;
using CrucibleUnlock;

internal static class BrokenVowGroundMarkTests
{
    internal static void Run()
    {
        const long shieldSlam = 2349966605911163758L;
        const long echoKnight = 1391302550643816261L;
        const long otherSmallArea = 1731200086129670444L;
        bool Show(long guid, int state) => BrokenVowGroundMarkPolicy.ShouldShow(guid, state);
        if (!Show(shieldSlam, 0) || !Show(shieldSlam, 1) || Show(shieldSlam, 2) || Show(shieldSlam, 3))
            throw new Exception("Shield slam must stay visible until native damage has entered Linger.");
        if (Show(echoKnight, 1) || Show(otherSmallArea, 1))
            throw new Exception("Shared view or duplicate asset name must not enable the marker.");
        // Both areas can share a position. The older one enters Linger
        // while the later one is still active, then prediction rewinds.
        foreach (var (first, second, expected) in new[] { (1, 1, 2), (2, 1, 1), (1, 1, 2), (2, 2, 0) })
            if ((Show(shieldSlam, first) ? 1 : 0) + (Show(shieldSlam, second) ? 1 : 0) != expected)
                throw new Exception("Overlapping slams must follow individual native states.");

        var pixels = BrokenVowGroundMarkPolicy.MakeDisc();
        int size = BrokenVowGroundMarkPolicy.TextureSize;
        int Pixel(int x, int y) => 4 * (y * size + x);
        if (pixels.Length != size * size * 4) throw new Exception("Wrong decal dimensions.");
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            double d = Math.Sqrt(Math.Pow(x + .5 - size / 2, 2) + Math.Pow(y + .5 - size / 2, 2));
            int alpha = pixels[Pixel(x, y) + 3];
            if ((d >= size / 2) != (alpha == 0) || (d > size * .47 && d < size * .49 && alpha != 255))
                throw new Exception("Decal must have a continuous opaque rim inside the cylinder and clear corners.");
        }
        if (pixels[Pixel(249, 128)] <= pixels[Pixel(255, 128)] || pixels[Pixel(128, 128) + 3] >= 128)
            throw new Exception("Rim needs a dark outer edge and a translucent interior.");
        Console.WriteLine("PASS: Broken Vow shield slam scope, phases, independent overlapping areas and projected footprint.");
    }
}
