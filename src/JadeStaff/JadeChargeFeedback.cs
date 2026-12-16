#nullable enable
namespace NRFWJadeStaff
{
    // Only verified end-of-frame observations of the same execution contribute.
    // TargetHit is a flag, so it cannot report the number of damage events.
    internal sealed class JadeChargeResult
    {
        internal readonly long Action;
        internal readonly int Request;
        internal int Samples { get; private set; }
        internal long SpeedRaw { get; private set; }
        internal long LastRaw { get; private set; }
        internal long? FirstHitRaw { get; private set; }

        internal JadeChargeResult(long action, int request)
        {
            Action = action;
            Request = request;
        }

        internal bool Observe(long action, int request, long timeRaw, long speedRaw, bool hit)
        {
            if (action != Action || request != Request) return false;
            Samples++;
            LastRaw = timeRaw;
            if (SpeedRaw == 0 && speedRaw > 0) SpeedRaw = speedRaw;
            if (hit) FirstHitRaw ??= timeRaw;
            return true;
        }
    }

    // Per hero and per diagnostic. A full normal-combo log must still leave
    // evidence for both D2 variants, even if they occur late in the session.
    internal struct JadeGripReports
    {
        private byte _ordinary, _spin, _hold, _early, _full;

        internal bool TryTake(long action, bool spin = false) => action switch
        {
            JadeStaffPolicy.ActionChargeHoldGuid => Take(ref _hold),
            JadeStaffPolicy.ActionChargeEarlyGuid => Take(ref _early),
            JadeStaffPolicy.ActionChargeD2Guid => Take(ref _full),
            _ => spin ? Take(ref _spin) : Take(ref _ordinary),
        };

        private static bool Take(ref byte count)
        {
            if (count >= 8) return false;
            count++;
            return true;
        }
    }

    internal record struct JadeChargeView(long Action, int Request, long Source, int SourceRequest,
        float SourceFrame, bool Blended, bool Aligned)
    {
        internal int Samples { get; private set; } = 0;
        internal float PeakCm { get; private set; } = 0;
        internal float PeakFrame { get; private set; } = 0;

        internal static string Label(long action) => action switch
        {
            JadeStaffPolicy.ActionJadeB1Guid => "B1",
            JadeStaffPolicy.ActionJadeB2Guid => "B2",
            JadeStaffPolicy.ActionChargeHoldGuid => "hold",
            JadeStaffPolicy.ActionChargeEarlyGuid => "early",
            JadeStaffPolicy.ActionChargeD2Guid => "full",
            0 => "none",
            _ => "other",
        };

        // Measure the final written staff, including floor clearance. Missing
        // calibration or an invisible prop contributes no sample.
        internal void Observe(float frame, WeaponPose6DoF pose, Vec3? palm, float scale)
        {
            if (!pose.Visible || palm is not { IsFinite: true } hand || !float.IsFinite(frame) ||
                !float.IsFinite(scale) || scale <= 0 || !pose.LocalPosition.IsFinite ||
                !pose.LocalRotation.IsFinite || !pose.LocalScale.IsFinite || pose.LocalScale.Z <= 0) return;
            float gap = JadeChargeGrip.PalmGapCm(pose, hand, scale);
            if (!float.IsFinite(gap)) return;
            if (Samples++ == 0 || gap > PeakCm)
            {
                PeakCm = gap;
                PeakFrame = frame;
            }
        }
    }

    // The live collider span can move in either direction. Keep it separate
    // from the conservative pose guard, which can only widen the original span.
    internal struct JadeChargeContact
    {
        internal int Start { get; private set; }
        internal int End { get; private set; }
        internal bool Valid => Start > 0 && End > Start;

        internal void Include(int start, int end)
        {
            if (start < 1 || end <= start) return;
            Start = Valid ? System.Math.Min(Start, start) : start;
            End = System.Math.Max(End, end);
        }

        internal int Cue(int authored)
        {
            if (!Valid) return authored;
            // Keep the completion accent near entry. Only the exertion
            // and the moving staff track the leading edge of contact.
            int lead = JadeStaffPolicy.DefaultChargeD2Spec.StartupFrames - authored;
            int frame = System.Math.Max(0, Start - lead);
            return authored == 2 ? System.Math.Min(authored, frame) : frame;
        }
    }

    // Per HeroView. A one-tick hold can be skipped by the view, or the same
    // execution can be presented twice after a prediction correction.
    internal struct JadeChargeSound
    {
        private int _lastHold;
        private bool _seen;
        internal uint PlayingId;

        internal uint Change(long action, int request, out bool play)
        {
            play = false;
            if (action == JadeStaffPolicy.ActionChargeHoldGuid)
            {
                if (_seen && _lastHold == request) return 0;
                _seen = true;
                _lastHold = request;
                play = true;
            }
            return Take();
        }

        internal uint Take()
        {
            uint id = PlayingId;
            PlayingId = 0;
            return id;
        }

        internal static bool CancelLightVoice(long prior, long next) =>
            prior == JadeStaffPolicy.ActionJadeB2Guid &&
            (next == JadeStaffPolicy.ActionChargeHoldGuid || JadeChargeGrip.IsRelease(next));

        internal static bool DeferLight(bool held, int frame) =>
            held && frame <= JadeStaffPolicy.ChargeHoldBranchFrame;

        internal static bool LightCueDue(bool crossed, bool held, int frame, ref bool pending)
        {
            if (!pending && !crossed) return false;
            pending = DeferLight(held, frame);
            return !pending;
        }
    }
}
