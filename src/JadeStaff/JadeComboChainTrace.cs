#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace NRFWJadeStaff
{
    internal readonly record struct JadeComboChainSample(
        long ActionGuid,
        int RequestId,
        int LocalFrame,
        int SimTick,
        long WallMs,
        long? StaminaRaw,
        bool HasController,
        bool AttackDown,
        bool AttackWasPressed,
        bool AttackWasReleased,
        int InputModifiers,
        bool HasMoveInput,
        int QueuedPluginIndex,
        bool WasAttackReleased,
        bool ShouldUpdateCombo,
        int MainhandAttackType,
        int MainhandHeroAttackType,
        bool HoldingInput,
        int ComboLength,
        long ComboNextGuid,
        bool? AllowsQueue,
        bool? InterruptibleNext,
        bool? CanAffordKicks,
        bool? InterruptibleByKicks);

    // Pure managed, strictly read-only diagnostic observer for the 4-stage Studio normal combo
    // (B1 -> B2 -> B2124_Spin -> B2124_Kicks). Zero Unity/IL2CPP dependencies so offline tests
    // can replay and assert every classification branch directly.
    internal sealed class JadeComboChainTrace
    {
        internal const int MaxChains = 24;
        private const int MaxEventsPerStage = 12;
        private const int PostExitWatchTicks = 12;
        internal const int DefaultSpinComboWindowFrame = 66;
        private readonly int _spinComboWindowFrame;

        internal JadeComboChainTrace(int spinComboWindowFrame = DefaultSpinComboWindowFrame)
        {
            _spinComboWindowFrame = spinComboWindowFrame;
        }

        private readonly record struct PressEvent(
            int Frame,
            int QueuedIdx,
            bool WasRel,
            int Modifiers,
            bool? AllowsQueue,
            bool Swallowed);

        private readonly record struct QueueEvent(
            int Frame,
            int FromIdx,
            int ToIdx);

        private sealed class StageTrace
        {
            internal StageTrace(long actionGuid, int reqId, long startMs, int firstFrame, int startTick, long? entryStamina, bool hasController, bool prevStageEndedAttackDown)
            {
                ActionGuid = actionGuid;
                ReqId = reqId;
                StartMs = startMs;
                EndMs = startMs;
                FirstFrame = firstFrame;
                LastFrame = firstFrame;
                StartTick = startTick;
                EndTick = startTick;
                EntryStamina = entryStamina;
                LastStamina = entryStamina;
                MinStamina = entryStamina;
                HasController = hasController;
                PrevStageEndedAttackDown = prevStageEndedAttackDown;
                AttackHeldEntireStage = true;
                ExitQueuedPluginIndex = -1;
                ComboLen = -1;
            }

            internal readonly long ActionGuid;
            internal readonly int ReqId;
            internal readonly long StartMs;
            internal long EndMs;
            internal readonly int FirstFrame;
            internal int LastFrame;
            internal readonly int StartTick;
            internal int EndTick;
            internal readonly long? EntryStamina;
            internal long? LastStamina;
            internal long? MinStamina;
            internal bool HasController;
            internal readonly bool PrevStageEndedAttackDown;

            internal readonly List<PressEvent> Presses = new();
            internal readonly List<QueueEvent> QueueTransitions = new();

            internal bool SawWasRelZero;
            internal bool SawWasRelOne;
            internal bool HadAttackDown;
            internal bool AttackHeldEntireStage;
            internal bool LastAttackDown;
            internal bool SawReleaseInStage;
            internal bool AnyMoveInput;
            internal bool AnyHoldInput;
            internal int LastModifiers;
            internal int LastMainhandAttackType;
            internal int LastMainhandHeroAttackType;
            internal bool LastShouldUpdateCombo;
            internal int ExitQueuedPluginIndex;

            internal int ComboLen;
            internal long ComboNextGuid;
            internal bool? AffordKicksEntry;
            internal bool? AffordKicksAtWin;
            internal bool? AffordKicksExit;
            internal bool? IntNextAtWin;
            internal bool? IntKicksAtWin;
            internal bool HadQueueSetDuringStage;
            internal bool HadQueueDropDuringStage;
            internal string? DropContext;
        }

        private sealed class PostExitWatch
        {
            internal int ChainId;
            internal int ExitTick;
            internal long ExitMs;
            internal int RemainingTicks;
            internal bool Reported;
        }

        private readonly List<StageTrace> _stages = new(4);
        private bool _chainActive;
        private int _chainsLogged;
        private bool _prevAttackDown;
        private int _prevQueuedPluginIndex = -1;
        private PostExitWatch? _postExit;

        internal bool IsTracking => _chainActive || _postExit != null;
        internal bool Finished => _chainsLogged >= MaxChains && !_chainActive && _postExit == null;
        internal int LastQueuedPluginIndex => _prevQueuedPluginIndex;
        internal bool HasSpinComboNext =>
            _chainActive &&
            _stages.Count > 0 &&
            _stages[^1].ActionGuid == JadeStaffPolicy.ActionJadeB2124Guid &&
            _stages[^1].ComboNextGuid != 0;

        internal static bool IsNormalComboAction(long guid) =>
            guid is JadeStaffPolicy.ActionJadeB1Guid
                or JadeStaffPolicy.ActionJadeB2Guid
                or JadeStaffPolicy.ActionJadeB2124Guid
                or JadeStaffPolicy.ActionJadeB2124KicksGuid;

        private static bool IsChainStarter(long guid) =>
            guid is JadeStaffPolicy.ActionJadeB1Guid or JadeStaffPolicy.ActionJadeB2Guid;

        internal static string ShortActionName(long guid) => guid switch
        {
            JadeStaffPolicy.ActionJadeB1Guid => "B1",
            JadeStaffPolicy.ActionJadeB2Guid => "B2",
            JadeStaffPolicy.ActionJadeB2124Guid => "Spin",
            JadeStaffPolicy.ActionJadeB2124KicksGuid => "Kicks",
            0L => "idle",
            _ => "0x" + unchecked((ulong)guid).ToString("X"),
        };

        internal IReadOnlyList<string> Observe(in JadeComboChainSample s)
        {
            var output = new List<string>(2);

            try
            {
                if (_postExit != null)
                {
                    if (s.ActionGuid == 0L)
                    {
                        bool latePress = s.AttackWasPressed || (s.AttackDown && !_prevAttackDown);
                        if (latePress && !_postExit.Reported)
                        {
                            _postExit.Reported = true;
                            int dtTicks = Math.Max(0, s.SimTick - _postExit.ExitTick);
                            long dtMs = Math.Max(0L, s.WallMs - _postExit.ExitMs);
                            output.Add(
                                $"[combo-diag-post] #{_postExit.ChainId} latePress=+{dtTicks} ({dtMs}ms after Spin->idle)" +
                                $" q={s.QueuedPluginIndex} wasRel={(s.WasAttackReleased ? 1 : 0)} mod={s.InputModifiers}" +
                                $" allowQ={FmtBool(s.AllowsQueue)} st={FmtStamina(s.StaminaRaw)}");
                        }
                        _postExit.RemainingTicks--;
                        if (_postExit.RemainingTicks <= 0) _postExit = null;
                    }
                    else
                    {
                        _postExit = null;
                    }
                }

                if (_chainActive && _stages.Count > 0)
                {
                    var current = _stages[^1];
                    if (s.ActionGuid != current.ActionGuid || s.RequestId != current.ReqId)
                    {
                        bool continuesSameChain = IsNextStageInChain(current.ActionGuid, s.ActionGuid);
                        if (continuesSameChain)
                        {
                            // Reset prior stage's terminal queue snapshot so a fresh first-tick queue is detected cleanly.
                            _prevQueuedPluginIndex = -1;
                            var next = BeginStage(s, prevStageEndedAttackDown: current.LastAttackDown);
                            _stages.Add(next);
                            RecordTick(next, s, isStageFirstTick: true);
                        }
                        else
                        {
                            FlushCurrentChain(s, output);
                            if (current.ActionGuid == JadeStaffPolicy.ActionJadeB2124Guid && s.ActionGuid == 0L)
                            {
                                _postExit = new PostExitWatch
                                {
                                    ChainId = _chainsLogged,
                                    ExitTick = current.EndTick,
                                    ExitMs = current.EndMs,
                                    RemainingTicks = PostExitWatchTicks,
                                    Reported = false,
                                };
                                bool immediateIdlePress = s.AttackWasPressed || (s.AttackDown && !_prevAttackDown);
                                if (immediateIdlePress)
                                {
                                    _postExit.Reported = true;
                                    int dtTicks = Math.Max(0, s.SimTick - _postExit.ExitTick);
                                    long dtMs = Math.Max(0L, s.WallMs - _postExit.ExitMs);
                                    output.Add(
                                        $"[combo-diag-post] #{_postExit.ChainId} latePress=+{dtTicks} ({dtMs}ms after Spin->idle)" +
                                        $" q={s.QueuedPluginIndex} wasRel={(s.WasAttackReleased ? 1 : 0)} mod={s.InputModifiers}" +
                                        $" allowQ={FmtBool(s.AllowsQueue)} st={FmtStamina(s.StaminaRaw)}");
                                }
                            }

                            if (IsChainStarter(s.ActionGuid) && _chainsLogged < MaxChains)
                            {
                                StartNewChain(s, prevEndedAttackDown: current.LastAttackDown);
                                RecordTick(_stages[^1], s, isStageFirstTick: true);
                            }
                        }
                    }
                    else
                    {
                        RecordTick(current, s, isStageFirstTick: false);
                    }
                }
                else if (IsChainStarter(s.ActionGuid) && _chainsLogged < MaxChains)
                {
                    StartNewChain(s, prevEndedAttackDown: false);
                    RecordTick(_stages[^1], s, isStageFirstTick: true);
                }

                _prevAttackDown = s.AttackDown;
                _prevQueuedPluginIndex = s.QueuedPluginIndex;
            }
            catch (Exception)
            {
                _chainActive = false;
                _stages.Clear();
                _postExit = null;
            }

            return output;
        }

        private static bool IsNextStageInChain(long fromGuid, long toGuid) =>
            (fromGuid == JadeStaffPolicy.ActionJadeB1Guid && toGuid == JadeStaffPolicy.ActionJadeB2Guid) ||
            (fromGuid == JadeStaffPolicy.ActionJadeB2Guid && toGuid == JadeStaffPolicy.ActionJadeB2124Guid) ||
            (fromGuid == JadeStaffPolicy.ActionJadeB2124Guid && toGuid == JadeStaffPolicy.ActionJadeB2124KicksGuid);

        private void StartNewChain(in JadeComboChainSample s, bool prevEndedAttackDown)
        {
            _stages.Clear();
            _chainActive = true;
            _stages.Add(BeginStage(s, prevEndedAttackDown));
        }

        private static StageTrace BeginStage(in JadeComboChainSample s, bool prevStageEndedAttackDown) =>
            new(
                s.ActionGuid,
                s.RequestId,
                s.WallMs,
                s.LocalFrame,
                s.SimTick,
                s.StaminaRaw,
                s.HasController,
                prevStageEndedAttackDown);

        private void RecordTick(StageTrace st, in JadeComboChainSample s, bool isStageFirstTick)
        {
            st.EndMs = s.WallMs;
            st.LastFrame = s.LocalFrame;
            st.EndTick = s.SimTick;
            st.HasController &= s.HasController;
            st.LastAttackDown = s.AttackDown;
            st.AnyMoveInput |= s.HasMoveInput;
            st.AnyHoldInput |= s.HoldingInput;
            st.LastModifiers = s.InputModifiers;
            st.LastMainhandAttackType = s.MainhandAttackType;
            st.LastMainhandHeroAttackType = s.MainhandHeroAttackType;
            st.LastShouldUpdateCombo = s.ShouldUpdateCombo;
            st.ExitQueuedPluginIndex = s.QueuedPluginIndex;

            if (s.StaminaRaw.HasValue)
            {
                st.LastStamina = s.StaminaRaw.Value;
                if (!st.MinStamina.HasValue || s.StaminaRaw.Value < st.MinStamina.Value)
                    st.MinStamina = s.StaminaRaw.Value;
            }

            if (s.HasController)
            {
                if (s.WasAttackReleased) st.SawWasRelOne = true;
                else st.SawWasRelZero = true;
            }

            if (s.AttackDown) st.HadAttackDown = true;
            else st.AttackHeldEntireStage = false;

            if (s.WasAttackReleased || s.AttackWasReleased || !s.AttackDown)
                st.SawReleaseInStage = true;
            else if (s.HasController && !s.WasAttackReleased)
                st.AttackHeldEntireStage &= true;

            if (s.ComboLength >= 0) st.ComboLen = s.ComboLength;
            if (s.ComboNextGuid != 0) st.ComboNextGuid = s.ComboNextGuid;

            if (st.ActionGuid == JadeStaffPolicy.ActionJadeB2124Guid)
            {
                if (!st.AffordKicksEntry.HasValue && s.CanAffordKicks.HasValue)
                    st.AffordKicksEntry = s.CanAffordKicks.Value;
                if (s.LocalFrame >= _spinComboWindowFrame - 2 && s.LocalFrame <= _spinComboWindowFrame + 6)
                {
                    if (s.CanAffordKicks.HasValue) st.AffordKicksAtWin = s.CanAffordKicks.Value;
                    if (s.InterruptibleNext.HasValue) st.IntNextAtWin = s.InterruptibleNext.Value;
                    if (s.InterruptibleByKicks.HasValue) st.IntKicksAtWin = s.InterruptibleByKicks.Value;
                }
                if (s.CanAffordKicks.HasValue)
                    st.AffordKicksExit = s.CanAffordKicks.Value;
            }

            bool isNewPress = s.AttackWasPressed || (!isStageFirstTick && s.AttackDown && !_prevAttackDown);
            if (isNewPress && st.Presses.Count < MaxEventsPerStage)
            {
                st.Presses.Add(new PressEvent(
                    s.LocalFrame,
                    s.QueuedPluginIndex,
                    s.WasAttackReleased,
                    s.InputModifiers,
                    s.AllowsQueue,
                    Swallowed: !isStageFirstTick && _prevQueuedPluginIndex >= 0 && s.QueuedPluginIndex >= 0));
            }

            bool queueChanged = !isStageFirstTick
                ? s.QueuedPluginIndex != _prevQueuedPluginIndex
                : s.QueuedPluginIndex >= 0 && _prevQueuedPluginIndex < 0;

            if (queueChanged)
            {
                if (s.QueuedPluginIndex >= 0)
                    st.HadQueueSetDuringStage = true;
                else if (_prevQueuedPluginIndex >= 0 && !isStageFirstTick)
                {
                    st.HadQueueDropDuringStage = true;
                    st.DropContext =
                        $"f{s.LocalFrame}:affordK={FmtBool(s.CanAffordKicks)},allowQ={FmtBool(s.AllowsQueue)}," +
                        $"intNext={FmtBool(s.InterruptibleNext)},intK={FmtBool(s.InterruptibleByKicks)}," +
                        $"cNext={(s.ComboNextGuid != 0 ? ShortActionName(s.ComboNextGuid) : "?")},st={FmtStamina(s.StaminaRaw)}";
                }

                if (st.QueueTransitions.Count < MaxEventsPerStage)
                    st.QueueTransitions.Add(new QueueEvent(s.LocalFrame, isStageFirstTick ? -1 : _prevQueuedPluginIndex, s.QueuedPluginIndex));
            }
        }

        private void FlushCurrentChain(in JadeComboChainSample nextSample, List<string> output)
        {
            _chainsLogged++;
            _chainActive = false;

            var last = _stages[^1];
            string reason = ClassifyOutcome(_stages, nextSample.ActionGuid, _spinComboWindowFrame);
            long durMs = Math.Max(0L, last.EndMs - _stages[0].StartMs);
            string outcome = $"{ShortActionName(last.ActionGuid)}->{ShortActionName(nextSample.ActionGuid)}";

            var sb = new StringBuilder(256);
            sb.Append("[combo-diag] #").Append(_chainsLogged)
              .Append(" outcome=").Append(outcome)
              .Append(" reason=").Append(reason)
              .Append(" durMs=").Append(durMs)
              .Append(" | ");

            for (int i = 0; i < _stages.Count; i++)
            {
                if (i > 0) sb.Append(" > ");
                AppendStageSummary(sb, _stages[i]);
            }
            output.Add(sb.ToString());

            if (last.ActionGuid == JadeStaffPolicy.ActionJadeB2124Guid &&
                nextSample.ActionGuid != JadeStaffPolicy.ActionJadeB2124KicksGuid)
            {
                output.Add(FormatSpinStopDetail(_chainsLogged, _stages, nextSample));
            }

            _stages.Clear();
        }

        private static string ClassifyOutcome(IReadOnlyList<StageTrace> stages, long nextActionGuid, int spinComboWindowFrame)
        {
            StageTrace? b2 = null;
            StageTrace? spin = null;
            StageTrace? kicks = null;
            for (int i = 0; i < stages.Count; i++)
            {
                if (stages[i].ActionGuid == JadeStaffPolicy.ActionJadeB2Guid) b2 = stages[i];
                else if (stages[i].ActionGuid == JadeStaffPolicy.ActionJadeB2124Guid) spin = stages[i];
                else if (stages[i].ActionGuid == JadeStaffPolicy.ActionJadeB2124KicksGuid) kicks = stages[i];
            }

            if (kicks != null) return "COMPLETED_KICKS";
            if (spin == null) return "STOPPED_BEFORE_SPIN";

            bool exitedToNonCombo = nextActionGuid != 0L && !IsChainStarter(nextActionGuid);
            if (spin.LastFrame < spinComboWindowFrame || exitedToNonCombo)
                return "SPIN_INTERRUPTED_OTHER";

            if (spin.ComboNextGuid != 0L && spin.ComboNextGuid != JadeStaffPolicy.ActionJadeB2124KicksGuid)
                return "SPIN_COMBO_NEXT_MISMATCH";

            if ((spin.LastStamina.HasValue && spin.LastStamina.Value <= 0L) ||
                spin.AffordKicksAtWin == false ||
                spin.AffordKicksExit == false)
                return "SPIN_EXHAUSTED";

            if (spin.HadQueueDropDuringStage)
                return "SPIN_QUEUE_DROPPED";

            if (spin.ExitQueuedPluginIndex >= 0)
                return "SPIN_QUEUE_HELD_NOT_EXEC";

            if (spin.Presses.Count > 0 && !spin.HadQueueSetDuringStage)
            {
                bool hasWasRelZero = false;
                bool hasNonZeroMod = false;
                bool hasDisallowQueue = false;
                foreach (var p in spin.Presses)
                {
                    if (p.QueuedIdx >= 0) continue;
                    if (!p.WasRel) hasWasRelZero = true;
                    else if (p.Modifiers != 0) hasNonZeroMod = true;
                    else if (p.AllowsQueue == false) hasDisallowQueue = true;
                }
                if (hasWasRelZero) return "SPIN_PRESSED_NOT_QUEUED_WAS_REL_0";
                if (hasNonZeroMod) return "SPIN_PRESSED_NOT_QUEUED_MODIFIER";
                if (hasDisallowQueue) return "SPIN_PRESSED_NOT_QUEUED_NO_ALLOW_QUEUE";
                return "SPIN_PRESSED_NOT_QUEUED_OTHER";
            }

            if (spin.Presses.Count == 0)
            {
                if (b2 != null)
                {
                    foreach (var p in b2.Presses)
                    {
                        if (p.Swallowed) return "SPIN_NO_INPUT_B2_SWALLOWED";
                    }
                }
                if (spin.AttackHeldEntireStage || (spin.PrevStageEndedAttackDown && !spin.SawReleaseInStage))
                    return "SPIN_NO_INPUT_HELD_FROM_B2";
                return "SPIN_NO_INPUT";
            }

            return "SPIN_OTHER";
        }

        private static void AppendStageSummary(StringBuilder sb, StageTrace st)
        {
            sb.Append(ShortActionName(st.ActionGuid))
              .Append("(req=").Append(st.ReqId)
              .Append(",f").Append(st.FirstFrame).Append("..").Append(st.LastFrame)
              .Append(',').Append(Math.Max(0L, st.EndMs - st.StartMs)).Append("ms")
              .Append(",st=").Append(FmtStamina(st.EntryStamina)).Append("->").Append(FmtStamina(st.LastStamina))
              .Append(",press=[");
            for (int i = 0; i < st.Presses.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var p = st.Presses[i];
                sb.Append('f').Append(p.Frame);
                if (p.Swallowed) sb.Append("!SWALLOW(q=").Append(p.QueuedIdx).Append(')');
            }
            sb.Append("],q=[");
            for (int i = 0; i < st.QueueTransitions.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var q = st.QueueTransitions[i];
                sb.Append('f').Append(q.Frame).Append(':').Append(q.FromIdx).Append("->").Append(q.ToIdx);
            }
            sb.Append("],rel=").Append(FmtRelRange(st))
              .Append(",mv=").Append(st.AnyMoveInput ? 1 : 0);

            if (st.ActionGuid == JadeStaffPolicy.ActionJadeB2124Guid)
            {
                sb.Append(",cLen=").Append(st.ComboLen)
                  .Append(",cNext=").Append(st.ComboNextGuid != 0 ? ShortActionName(st.ComboNextGuid) : "?")
                  .Append(",affordK=").Append(FmtBool(st.AffordKicksEntry))
                  .Append('/').Append(FmtBool(st.AffordKicksAtWin))
                  .Append('/').Append(FmtBool(st.AffordKicksExit))
                  .Append(",intWin=").Append(FmtBool(st.IntNextAtWin))
                  .Append('/').Append(FmtBool(st.IntKicksAtWin))
                  .Append(",qExit=").Append(st.ExitQueuedPluginIndex);
            }
            sb.Append(')');
        }

        private static string FormatSpinStopDetail(int chainId, IReadOnlyList<StageTrace> stages, in JadeComboChainSample exitSample)
        {
            StageTrace? b2 = null;
            StageTrace? spin = null;
            for (int i = 0; i < stages.Count; i++)
            {
                if (stages[i].ActionGuid == JadeStaffPolicy.ActionJadeB2Guid) b2 = stages[i];
                else if (stages[i].ActionGuid == JadeStaffPolicy.ActionJadeB2124Guid) spin = stages[i];
            }

            var sb = new StringBuilder(220);
            sb.Append("[combo-diag-detail] #").Append(chainId);
            if (b2 != null)
            {
                sb.Append(" B2.press=[");
                AppendPressDetails(sb, b2.Presses);
                sb.Append("] B2.endAtk=").Append(b2.LastAttackDown ? 1 : 0);
            }
            if (spin != null)
            {
                sb.Append(" Spin.ctrl=").Append(spin.HasController ? 1 : 0)
                  .Append(" Spin.heldAll=").Append(spin.AttackHeldEntireStage ? 1 : 0)
                  .Append(" Spin.sawRel=").Append(spin.SawReleaseInStage ? 1 : 0)
                  .Append(" Spin.hold=").Append(spin.AnyHoldInput ? 1 : 0)
                  .Append(" Spin.updCombo=").Append(spin.LastShouldUpdateCombo ? 1 : 0)
                  .Append(" Spin.mhAtk=").Append(spin.LastMainhandAttackType).Append('/').Append(spin.LastMainhandHeroAttackType)
                  .Append(" Spin.mod=").Append(spin.LastModifiers)
                  .Append(" Spin.press=[");
                AppendPressDetails(sb, spin.Presses);
                sb.Append(']');
                if (!string.IsNullOrEmpty(spin.DropContext))
                    sb.Append(" Spin.drop=[").Append(spin.DropContext).Append(']');
            }
            sb.Append(" exitSample=(act=").Append(ShortActionName(exitSample.ActionGuid))
              .Append(",req=").Append(exitSample.RequestId)
              .Append(",q=").Append(exitSample.QueuedPluginIndex)
              .Append(",st=").Append(FmtStamina(exitSample.StaminaRaw)).Append(')');
            return sb.ToString();
        }

        private static void AppendPressDetails(StringBuilder sb, List<PressEvent> presses)
        {
            for (int i = 0; i < presses.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var p = presses[i];
                sb.Append('f').Append(p.Frame)
                  .Append(":q=").Append(p.QueuedIdx)
                  .Append(",rel=").Append(p.WasRel ? 1 : 0)
                  .Append(",mod=").Append(p.Modifiers)
                  .Append(",allowQ=").Append(FmtBool(p.AllowsQueue));
            }
        }

        private static string FmtRelRange(StageTrace st)
        {
            if (!st.HasController && !st.SawWasRelZero && !st.SawWasRelOne) return "?";
            if (st.SawWasRelZero && st.SawWasRelOne) return "0-1";
            return st.SawWasRelOne ? "1" : "0";
        }

        private static string FmtBool(bool? value) => value.HasValue ? (value.Value ? "1" : "0") : "?";

        private static string FmtStamina(long? raw) =>
            raw.HasValue ? (raw.Value / (double)JadeStaffPolicy.RawFpOne).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "?";
    }
}
