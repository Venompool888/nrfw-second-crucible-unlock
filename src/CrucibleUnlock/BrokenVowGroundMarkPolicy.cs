using System;

namespace CrucibleUnlock
{
    internal static class BrokenVowGroundMarkPolicy
    {
        internal const long AreaGuid = 2349966605911163758L;
        internal const int TextureSize = 256;

        internal static bool ShouldShow(long guid, int state) =>
            guid == AreaGuid && (state == 0 || state == 1); // Anticipation and Active in public build 22928553.

        // Premade RGBA albedo for a projected disc. The outermost band is dark
        // so the bright inner rim stays legible against pale and dark floors.
        internal static byte[] MakeDisc()
        {
            var rgba = new byte[TextureSize * TextureSize * 4];
            for (int y = 0; y < TextureSize; y++)
            for (int x = 0; x < TextureSize; x++)
            {
                float u = (2 * x + 1f) / TextureSize - 1;
                float v = (2 * y + 1f) / TextureSize - 1;
                float r = MathF.Sqrt(u * u + v * v);
                if (r >= 1) continue;
                int i = 4 * (x + y * TextureSize);
                bool outer = r >= .974f;
                bool rim = r >= .915f;
                rgba[i] = outer ? (byte)48 : (byte)255;
                rgba[i + 1] = outer ? (byte)23 : rim ? (byte)192 : (byte)97;
                rgba[i + 2] = outer ? (byte)17 : rim ? (byte)54 : (byte)21;
                rgba[i + 3] = rim ? (byte)255 : (byte)45;
            }
            return rgba;
        }
    }
}
