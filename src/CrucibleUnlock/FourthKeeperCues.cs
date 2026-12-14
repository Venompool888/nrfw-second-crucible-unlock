using static CrucibleUnlock.FourthKeepersPolicy;

namespace CrucibleUnlock
{
    internal struct KeeperSample
    {
        internal int Frame, Request;
        internal long Action, Time;
        internal ulong Director, Victim;
        internal bool Missed, Held, AtDestination;
    }

    internal struct KeeperFeedback
    {
        internal uint Blade, Shield, Body, Victim;
        internal bool Depart, Arrive, Trail;
    }

    // Lives on the view. Sample the simulation clock, including time dilation.
    // Each marker can be crossed once per execution, even after a view rollback.
    internal struct FourthKeeperCues
    {
        private int _frame, _request;
        private long _action;
        private ulong _director;
        private uint _played;
        private bool _started;

        private bool Due(long now, int bit, long at, long grace = 9830)
        {
            uint flag = 1u << bit;
            if (now < at || (_played & flag) != 0) return false;
            _played |= flag;
            return now - at <= grace;
        }

        // Melee windows in source frames (60 fps). These are swing sounds.
        // Physical contacts and blocks are owned by the game's damage system.
        private const uint Slash = 230534328u, Fast = 3027362419u, Vertical = 825628938u,
            Thrust = 254429022u, Short = 617021321u, Bash = 1382764847u,
            Rush = 1382764844u, Throw = 2499435508u;
        private static long At(int frame) => frame * SimulationSecondRaw / 60;

        private void SwordAndShield(long t, ref KeeperFeedback play)
        {
            switch (_action)
            {
                case 2441463125844474514L: // combo1
                    if (Due(t, 0, At(40))) play.Blade = Slash;
                    if (Due(t, 1, At(98))) play.Blade = Fast;
                    if (Due(t, 2, At(129))) play.Blade = Vertical;
                    break;
                case 3291275964824042458L: // combo2A
                    if (Due(t, 0, At(40))) play.Blade = Slash;
                    if (Due(t, 1, At(61))) play.Blade = Fast;
                    break;
                case 391605544557154539L: // combo2B
                    if (Due(t, 0, At(8))) play.Blade = Fast;
                    if (Due(t, 1, At(42))) play.Blade = Short;
                    break;
                case 3900872647672818715L: // combo2C
                    if (Due(t, 0, At(13))) play.Blade = Fast;
                    if (Due(t, 1, At(44))) play.Shield = Bash;
                    break;
                case 1414627102908408391L: // combo3A
                    if (Due(t, 0, At(49))) play.Blade = Slash;
                    if (Due(t, 1, At(79))) play.Blade = Fast;
                    break;
                case 1006999470585986710L: // combo3B: two sweeps, each with overlapping colliders
                    if (Due(t, 0, At(22))) play.Blade = Fast;
                    if (Due(t, 1, At(45))) play.Shield = Bash;
                    break;
                case 162137137991913126L: // combo3C
                    if (Due(t, 0, At(41), At(5))) play.Shield = Bash;
                    if (Due(t, 1, At(47))) play.Blade = Short;
                    if (Due(t, 2, At(76))) play.Blade = Vertical;
                    break;
                case 3495157669146512124L: // shieldThrow
                    if (Due(t, 0, At(23))) play.Shield = Throw;
                    break;
                case 1458640203253751914L: // shieldThrowAlt: both hands cross at frame 72
                    if (Due(t, 0, At(29))) play.Blade = Fast;
                    if (Due(t, 1, At(47))) play.Blade = Short;
                    if (Due(t, 2, At(72))) play.Shield = Bash;
                    break;
                case 23089946692099618L: // shieldRush
                    if (Due(t, 0, At(39))) play.Shield = Rush;
                    if (Due(t, 1, At(99))) play.Shield = Bash;
                    break;
                case SwordShieldDashGuid:
                    if (Due(t, 0, At(35))) play.Blade = Thrust;
                    break;
            }
        }

        private void Grab(in KeeperSample sample, bool greatSword, ref KeeperFeedback play)
        {
            long t = sample.Time;
            long contact = greatSword ? GreatSwordContactRaw : SwordShieldContactRaw;
            if (Due(t, 0, At(5))) play.Body = 1199887511u; // lift
            if (Due(t, 1, At(greatSword ? 52 : 38)))
                play.Blade = greatSword ? 1294706391u : Short;
            if (sample.Missed)
            {
                if (Due(t, 2, contact)) play.Body = 4212704829u;
                return;
            }
            if (!sample.Held) return;
            if (Due(t, 2, contact)) play.Body = 333064278u;
            // Victim shake and FX markers are independent of ApplyDamage.
            // Only follow a real lock. The paired system owns every hit.
            if (Due(t, 3, contact + At(6))) play.Victim = 2397222054u;
            if (Due(t, 4, contact + At(46))) play.Victim = 1665344007u;
            if (greatSword)
            {
                if (Due(t, 5, At(147))) play.Blade = 3079002572u;
            }
            else
            {
                if (Due(t, 5, At(135))) play.Shield = Bash;
                if (Due(t, 6, At(160))) play.Blade = Short;
            }
        }

        internal bool Advance(in KeeperSample sample, bool greatSword, out KeeperFeedback play)
        {
            play = default;
            if (_started && sample.Frame <= _frame) return false;
            // Both native follow-ups can replace the blink between rendered
            // frames. They confirm arrival even when section 5 wasn't sampled.
            if (_started && _action == KeepersBlinkGuid && (_played & 2) == 0 &&
                sample.Frame - _frame <= 15 && sample.Time < At(12) &&
                (sample.Action == (greatSword ? GreatSwordDashGuid : SwordShieldDashGuid) ||
                    (!greatSword && sample.Action == SwordShieldGrabGuid && sample.Director != 0)))
                play.Arrive = true;
            _frame = sample.Frame;
            bool start = !_started || _request != sample.Request || _action != sample.Action || _director != sample.Director;
            if (start)
            {
                _started = true;
                _request = sample.Request;
                _action = sample.Action;
                _director = sample.Director;
                _played = 0;
            }
            // The shield accelerates six frames before the greatsword.
            // Sample a window, never replay a missed frame of motion blur.
            play.Trail = _action == (greatSword ? GreatSwordDashGuid : SwordShieldDashGuid) &&
                sample.Time >= At(greatSword ? 36 : 30) && sample.Time < At(greatSword ? 60 : 54);
            if (_action == KeepersBlinkGuid)
            {
                play.Depart = Due(sample.Time, 0, 0, At(11));
                play.Arrive = sample.AtDestination && Due(sample.Time, 1, TeleportStart);
            }
            else if (_director != 0 && _action == (greatSword ? GreatSwordGrabGuid : SwordShieldGrabGuid))
                Grab(sample, greatSword, ref play);
            else if (!greatSword) SwordAndShield(sample.Time, ref play);
            return true;
        }
    }
}
