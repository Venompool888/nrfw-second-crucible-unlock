using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;
using AltarAsset = Il2Cpp.CrucibleAltarInteractableDataAsset;

namespace CrucibleUnlock
{
    // T-042 part B. While any other player is inside a trial, no statue accepts an offering.
    //
    // Simulation: prefix on MakeCrucibleOfferingActionData.Execute (05A626D0, one action shared by every
    // statue). A refusal returns false exactly like the game's own refusal at 05A628E1: no playlist key write,
    // no OnCerimCryptPlaylistSelected signal, no base ActionData.Execute, no generation. The verdict reads only
    // the Frame passed in, so predicted and verified frames and every peer agree. On an unexpected exception
    // the prefix lets the game decide (returns true) instead of locking every offering.
    //
    // View: postfix on CrucibleAltarInteractableDataAsset.ShowInteractionHint hides the offering prompt and
    // shows the game's own "run already in progress" hint through the local HUD, the same path the game uses
    // (ViewFrame.Active.Players.Item2 -> bound PlayerHUD -> PlayerHint.Show). It never writes the frame.
    internal static class OfferingGate
    {
        internal const string OwnerId = "NRFW.CrucibleUnlock.OfferingGate";
        internal const string ViewOwnerId = "NRFW.CrucibleUnlock.OfferingGateView";
        private const int MaxRefusalLines = 200, MaxAllowedLines = 40;
        private const float HintSeconds = 1f;   // the game's CrucibleRunAlreadyInProgressHint duration
        private const int HintPriority = 100;   // the game's hint priority (08FAAF44)
        private static PatchOwner _harmony, _viewHarmony;
        private static volatile bool _installed, _viewInstalled, _hintEnabled, _viewAreaAvailable;
        private static int _errorLogged, _viewErrorLogged, _hintErrorLogged, _refusalLines, _allowedLines;
        private static long _nextRefusalLog;
        private static string _lastRefusal;
        private static readonly object LogGate = new object();

        private struct Sample
        {
            internal int State;
            internal bool OffererAreaKnown, OffererInArea;
            internal bool AreaFailed;
            internal OfferingGatePolicy.PlayerSample[] Players;
            internal OfferingGatePolicy.Verdict Verdict;
        }

        internal static bool Installed => _installed;

        internal static void Install()
        {
            if (_harmony != null) throw new InvalidOperationException("Offering gate already installed.");
            PrepareHelpers();
            var harmony = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(harmony, typeof(MakeCrucibleOfferingActionData), "Execute", new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(OfferingGate), prefix: nameof(BeforeExecute), returnType: typeof(bool));
                _harmony = harmony; _errorLogged = 0; _refusalLines = 0; _allowedLines = 0; _installed = true;
            }
            catch
            {
                _installed = false;
                harmony.UnpatchSelf();
                throw;
            }
            // View feedback is optional; the simulation gate stays active if this hook cannot be installed.
            var view = new PatchOwner(ViewOwnerId);
            try
            {
                TrialRepairLog.Patch(view, typeof(AltarAsset), "ShowInteractionHint", new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) },
                    typeof(OfferingGate), postfix: nameof(AfterShowInteractionHint), returnType: typeof(bool));
                TrialRepairLog.Patch(view, typeof(InitializeContentSystem), "OnInit", new[] { typeof(Frame) },
                    typeof(OfferingGate), postfix: nameof(ResetViewArea));
                _viewHarmony = view; _viewErrorLogged = 0; _hintErrorLogged = 0; _hintEnabled = true; _viewAreaAvailable = true; _viewInstalled = true;
            }
            catch (Exception error)
            {
                _viewInstalled = false;
                try { view.UnpatchSelf(); } catch { }
                TrialRepairLog.Write("[offer-gate] view prompt hook unavailable; simulation gate still active: " + error.GetType().Name + ": " + error.Message);
            }
            TrialRepairLog.Write("[offer-gate] installed: every statue refuses while dungeon is Generating/Resetting or another player is " +
                "in an active run (or inside the crucible area while the offerer is not); viewPrompt=" + _viewInstalled);
        }

        private static void ResetViewArea() => _viewAreaAvailable = true;

        private static void PrepareHelpers()
        {
            foreach (string name in new[] { nameof(BeforeExecute), nameof(Gate), nameof(Read), nameof(LogDecision),
                nameof(AfterShowInteractionHint), nameof(ViewGate), nameof(ShowHint) })
            {
                var method = typeof(OfferingGate).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
                if (method == null) throw new MissingMethodException(typeof(OfferingGate).FullName, name);
                RuntimeHelpers.PrepareMethod(method.MethodHandle);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool BeforeExecute(Frame __0, EntityRef __1, ref bool __result) => Gate(__0, __1, ref __result);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Gate(Frame frame, EntityRef hero, ref bool result)
        {
            if (!_installed || frame == null || !CrucibleOnlineGate.IsAllowed(frame)) return true;
            Sample sample;
            try { sample = Read(frame, hero, true); }
            catch (Exception error)
            {
                if (Interlocked.Exchange(ref _errorLogged, 1) == 0)
                    TrialRepairLog.Write("[offer-gate] ERROR reading frame; vanilla offering checks decide: " + error.GetType().Name + ": " + error.Message);
                return true;
            }
            if (frame.IsVerified) LogDecision(frame, sample);
            if (sample.Verdict == OfferingGatePolicy.Verdict.Allow) return true;
            result = false;   // the game's own refusal exit
            return false;
        }

        // Reads the frame only; never writes. allowAreaQuery lets the view side stop asking after a failure.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Sample Read(Frame frame, EntityRef hero, bool allowAreaQuery)
        {
            var sample = new Sample { State = (int)InfiniteDungeonAPI.GetDungeonState(frame) };
            bool selfKnown = RuntimeCharacterDataAPI.TryGetCharacterRef(frame, hero, out RuntimeCharacterReference self) && self.IsValid;
            int slots = System.Math.Max(0, System.Math.Min(frame.PlayerCount, OfferingGatePolicy.MaxSlots));
            var players = new OfferingGatePolicy.PlayerSample[slots];
            bool offererFound = false;
            for (int slot = 0; slot < slots; ++slot)
            {
                var p = new OfferingGatePolicy.PlayerSample { Slot = slot };
                PlayerRef player = slot;
                if (RuntimeCharacterDataAPI.TryGetCharacterRef(frame, player, out RuntimeCharacterReference character) && character.IsValid)
                {
                    p.HasCharacter = true;
                    EntityRef characterHero = RuntimeCharacterDataAPI.GetCharacterHero(frame, character);
                    p.IsOfferer = (selfKnown && character.Raw == self.Raw) || (characterHero.IsValid && characterHero.Raw == hero.Raw);
                    p.HeroExists = characterHero.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(characterHero, frame);
                    p.InActiveRun = InfiniteDungeonAPI.IsPlayerInActiveRun(frame, character);
                    if (p.HeroExists && allowAreaQuery)
                    {
                        p.AreaKnown = TryArea(frame, character, out p.InCrucibleArea);
                        sample.AreaFailed |= !p.AreaKnown;
                    }
                    if (p.IsOfferer && !offererFound)
                    {
                        offererFound = true;
                        sample.OffererAreaKnown = p.AreaKnown;
                        sample.OffererInArea = p.InCrucibleArea;
                    }
                }
                players[slot] = p;
            }
            if (!offererFound && selfKnown && allowAreaQuery)
            {
                sample.OffererAreaKnown = TryArea(frame, self, out sample.OffererInArea);
                sample.AreaFailed |= !sample.OffererAreaKnown;
            }
            sample.Players = players;
            sample.Verdict = OfferingGatePolicy.Decide(sample.State, sample.OffererAreaKnown, sample.OffererInArea, players);
            return sample;
        }

        // The native area query throws when the crucible area trigger is absent; treat that as unknown.
        private static bool TryArea(Frame frame, RuntimeCharacterReference character, out bool inside)
        {
            inside = false;
            try { inside = InfiniteDungeonAPI.IsPlayerInsideCrucibleArea(frame, character); return true; }
            catch { return false; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LogDecision(Frame frame, Sample sample)
        {
            try
            {
                long key = InfiniteDungeonAPI.GetSelectedPlaylistKey(frame).Id.Value;
                if (sample.Verdict == OfferingGatePolicy.Verdict.Allow)
                {
                    if (Interlocked.Increment(ref _allowedLines) <= MaxAllowedLines)
                        TrialRepairLog.Write("[offer-gate] ALLOWED state=" + sample.State + " key=" + key + " offererArea=" +
                            (!sample.OffererAreaKnown ? "?" : sample.OffererInArea ? "1" : "0") +
                            " players=" + OfferingGatePolicy.FormatPlayers(sample.Players) + " frame=" + frame.Number + " (vanilla checks follow)");
                    return;
                }
                string line = OfferingGatePolicy.FormatRefusal(sample.Verdict, sample.State, key, sample.Players,
                    sample.OffererAreaKnown, sample.OffererInArea);
                long now = Stopwatch.GetTimestamp();
                lock (LogGate)
                {
                    if (line == _lastRefusal && now < _nextRefusalLog) return;
                    _lastRefusal = line;
                    _nextRefusalLog = now + 2 * Stopwatch.Frequency;
                }
                int n = Interlocked.Increment(ref _refusalLines);
                if (n <= MaxRefusalLines) TrialRepairLog.Write(line + " frame=" + frame.Number);
                else if (n == MaxRefusalLines + 1) TrialRepairLog.Write("[offer-gate] further REFUSED lines suppressed this session");
            }
            catch { } // Diagnostics never change the verdict.
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterShowInteractionHint(AltarAsset __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            if (__result && _viewInstalled && __0 != null) ViewGate(__instance, __0, __1, ref __result);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ViewGate(AltarAsset asset, Frame frame, EntityRef hero, ref bool result)
        {
            if (!CrucibleOnlineGate.IsAllowed(frame)) return;
            try
            {
                var sample = Read(frame, hero, _viewAreaAvailable);
                // The view runs every frame near a statue; stop repeating a failing native area query there.
                if (sample.AreaFailed) _viewAreaAvailable = false;
                if (sample.Verdict == OfferingGatePolicy.Verdict.Allow) return;
                result = false;   // hide the offering prompt, like the game's own refusal hints
                if (_hintEnabled) ShowHint(asset);
            }
            catch (Exception error)
            {
                _viewInstalled = false;
                if (Interlocked.Exchange(ref _viewErrorLogged, 1) == 0)
                    TrialRepairLog.Write("[offer-gate] view check disabled after error; prompt left to the game, simulation gate unchanged: " +
                        error.GetType().Name + ": " + error.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ShowHint(AltarAsset asset)
        {
            try
            {
                var view = ViewFrame.Active;
                if (asset == null || view == null || view.IsDisposed) return;
                var players = view.Players.Item2;
                if (players == null || !players.TryGetBoundHud(out PlayerHUD hud) || hud == null) return;
                var hint = hud.Hint;
                var message = asset.CrucibleRunAlreadyInProgressHint;
                if (hint == null || message == null) return;
                string text = LocalizedMessageExtensions.GetText(message, null);
                if (string.IsNullOrEmpty(text)) return;
                hint.Show(text, HintSeconds, HintPriority, null, null, null, 0f);
            }
            catch (Exception error)
            {
                _hintEnabled = false;
                if (Interlocked.Exchange(ref _hintErrorLogged, 1) == 0)
                    TrialRepairLog.Write("[offer-gate] hint display disabled; prompt stays hidden: " + error.GetType().Name + ": " + error.Message);
            }
        }

        internal static void StopWithoutNativeReads() { _installed = false; _viewInstalled = false; }
    }
}
