#nullable enable
namespace NRFWJadeStaff
{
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
