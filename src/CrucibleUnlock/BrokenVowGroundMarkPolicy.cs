using System;

namespace CrucibleUnlock
{
    internal static class BrokenVowGroundMarkPolicy
    {
        internal const long AreaGuid = 2349966605911163758L;
        // Existing non-peak opacity keys of the public shield-slam decal tracks.
        internal const float CoreHoldTime = 1.2267f;
        internal const float SidesHoldTime = 1.51382f;

        internal static bool ShouldShow(long guid, int state) =>
            guid == AreaGuid && (state == 0 || state == 1); // Anticipation and Active in public build 22928553.

        // Preserve every authored intro key, including its tangents and weights.
        // The caller clamps the new curve at its last key for the sustain.
        internal static T[] HeldIntro<T>(T[] original, Func<T, float> time, float holdTime)
        {
            int index = Array.FindIndex(original, key => MathF.Abs(time(key) - holdTime) < .001f);
            if (index < 1 || index >= original.Length - 1)
                throw new InvalidOperationException("Missing authored hold key on shield slam decal");
            return original[..(index + 1)];
        }
    }
}
