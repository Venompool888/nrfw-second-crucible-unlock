using System;
using System.Collections.Generic;

namespace Necromancy
{
    internal enum MinionRiseVfxMode { Ghost, Original, Off }

    internal readonly record struct MeltPoolSample(float PoolAlpha, float GlowAlpha, float GlowIntensity, bool Finished);

    internal static class MinionGroundRisePolicy
    {
        internal const bool DefaultEnabled = true;
        internal const bool DefaultPauseAi = true;
        internal const string DefaultVfxModeText = "ghost";
        internal const float DefaultDurationSeconds = 1.2f;
        internal const float MinDurationSeconds = 0.3f;
        internal const float MaxDurationSeconds = 4.0f;
        internal const double DefaultDepth = 2.4;
        internal const double MinDepth = 1.8;
        internal const double MaxDepth = 4.2;
        internal const double HeadMargin = 0.30;
        internal const double MeltPoolTailSeconds = 0.85;
        // Reverses heroEnterCrucibleRunTeleportActionData position.Y curve: -5.0 m in 2.9833336 s with endSlope=-4.377766.
        internal const double CrucibleNormalizedEndSlope = 2.61206;
        internal const long SimTimeoutRaw = 10L << 16;
        internal const int FallbackScanIntervalMs = 1000;

        internal static bool ShouldRunFallbackScan(bool hasPending, bool anyExpiring, ref bool expiringScanDone,
            ref NecromancyIntervalGate gate, long nowMs)
        {
            if (!hasPending)
            {
                expiringScanDone = false;
                return false;
            }
            if (!anyExpiring) expiringScanDone = false;
            if (gate.TryTake(nowMs, FallbackScanIntervalMs))
            {
                if (anyExpiring) expiringScanDone = true;
                return true;
            }
            if (anyExpiring && !expiringScanDone)
            {
                expiringScanDone = true;
                gate.Advance(nowMs, FallbackScanIntervalMs);
                return true;
            }
            return false;
        }

        internal static void ClearActiveVisuals<TRise, TPool>(Dictionary<ulong, TRise> rises, List<TPool> pools,
            Action<TRise> undoOffset, Action<TPool> destroyPool)
        {
            foreach (var rise in rises.Values)
                try { undoOffset(rise); } catch { }
            rises.Clear();
            foreach (var pool in pools)
                try { destroyPool(pool); } catch { }
            pools.Clear();
        }

        internal static MinionRiseVfxMode ParseVfxMode(string text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "original": case "crucible": case "cerim": return MinionRiseVfxMode.Original;
                case "off": case "none": case "false": case "0": return MinionRiseVfxMode.Off;
                default: return MinionRiseVfxMode.Ghost;
            }
        }

        internal static string VfxModeText(MinionRiseVfxMode mode) => mode switch
        {
            MinionRiseVfxMode.Original => "original",
            MinionRiseVfxMode.Off => "off",
            _ => "ghost",
        };

        internal static float ClampDuration(float seconds) =>
            !float.IsFinite(seconds) ? DefaultDurationSeconds : Math.Clamp(seconds, MinDurationSeconds, MaxDurationSeconds);

        internal static long DurationRaw(float seconds) => (long)Math.Round(ClampDuration(seconds) * 65536.0);

        internal static bool ShouldRiseFromGround(bool enabled, bool hasActiveCustomEntrance) =>
            enabled && !hasActiveCustomEntrance;

        internal static double ComputeStartDepth(double measuredHeight) =>
            !double.IsFinite(measuredHeight) || measuredHeight <= 0.1
                ? DefaultDepth
                : Math.Clamp(measuredHeight + HeadMargin, MinDepth, MaxDepth);

        internal static float ComputePoolScale(double startDepth) =>
            !double.IsFinite(startDepth) || startDepth <= 0.0
                ? 1.0f
                : (float)Math.Clamp(startDepth / 2.2, 0.85, 1.65);

        internal static float EvaluateOffsetY(double elapsed, double duration, double startDepth)
        {
            if (startDepth <= 0.0 || !double.IsFinite(startDepth)) return 0f;
            if (duration <= 0.0 || !double.IsFinite(duration) || elapsed >= duration) return 0f;
            double progress = elapsed <= 0.0 || !double.IsFinite(elapsed) ? 0.0 : Math.Clamp(elapsed / duration, 0.0, 1.0);
            double u = 1.0 - progress;
            const double m = CrucibleNormalizedEndSlope;
            double depthFraction = (3.0 - m) * u * u + (m - 2.0) * u * u * u;
            return (float)(-startDepth * depthFraction);
        }

        internal static MeltPoolSample EvaluateMeltPool(double elapsed, double duration)
        {
            if (duration <= 0.0 || !double.IsFinite(duration)) duration = DefaultDurationSeconds;
            if (elapsed < 0.0 || !double.IsFinite(elapsed)) elapsed = 0.0;

            double total = duration + MeltPoolTailSeconds;
            double fadeInEnd = duration * 0.15;
            float poolAlpha;
            if (elapsed < fadeInEnd)
                poolAlpha = (float)(elapsed / fadeInEnd);
            else if (elapsed <= duration)
                poolAlpha = 1f;
            else if (elapsed < total)
            {
                float inv = 1f - (float)((elapsed - duration) / MeltPoolTailSeconds);
                poolAlpha = inv * inv;
            }
            else
                poolAlpha = 0f;

            double glowPeak = duration * 0.18;
            double glowEnd = duration * 0.85;
            float glowAlpha;
            if (elapsed < glowPeak)
                glowAlpha = (float)(elapsed / glowPeak);
            else if (elapsed < glowEnd)
                glowAlpha = 1f - (float)((elapsed - glowPeak) / (glowEnd - glowPeak));
            else
                glowAlpha = 0f;

            return new MeltPoolSample(poolAlpha, glowAlpha, glowAlpha * glowAlpha, elapsed >= total);
        }
    }

    internal sealed class MinionRiseSimRun
    {
        internal long StartRaw { get; }
        internal long DurationRaw { get; }

        internal MinionRiseSimRun(long startRaw, long durationRaw)
        {
            StartRaw = startRaw;
            DurationRaw = durationRaw;
        }

        internal bool ShouldFinish(long nowRaw, bool alive, out string reason)
        {
            if (!alive) { reason = "minion gone"; return true; }
            if (nowRaw < StartRaw) { reason = "clock went backwards"; return true; }
            long elapsed = nowRaw - StartRaw;
            if (elapsed >= DurationRaw) { reason = "done"; return true; }
            if (elapsed > MinionGroundRisePolicy.SimTimeoutRaw) { reason = "timed out"; return true; }
            reason = null;
            return false;
        }
    }
}
