#nullable enable
namespace NRFWJadeStaff
{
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
