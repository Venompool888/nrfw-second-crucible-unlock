using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using Target = Stealth.StealthPolicy.Target;
using Fault = Stealth.StealthPolicy.Fault;

namespace Stealth
{
    public sealed partial class StealthMod
    {
        private static Target _binding = new(0, IntPtr.Zero, 0, 0), _request;
        private static int _coopState, _probeAttempts, _probeWait, _grantAttempts, _grantWait, _settled;
        private static bool _contentStarted, _ready, _stocked;
        private static readonly List<Action> RestoreAssets = new(), RestoreShopRows = new();
        private static readonly ConcurrentDictionary<string, Fault> Faults = new();
        private static bool Active(string site) => !Faults.TryGetValue(site, out var f) || Volatile.Read(ref f.Streak) < 3;
        private static void Success(string site)
        {
            if (Faults.TryGetValue(site, out var f))
                lock (f) { if (f.Streak < 3) Volatile.Write(ref f.Streak, 0); }
        }
        private static void Error(string site, Exception e)
        {
            var f = Faults.GetOrAdd(site, static _ => new Fault());
            lock (f)
            {
                if (f.Streak >= 3) return;
                var entry = f.Record(Environment.TickCount64);
                if (entry.First) Write(site + " ERROR " + e);
                if (entry.Summary > 0) Write(site + " suppressed=" + entry.Summary);
                if (f.Streak == 3) Write("DISABLED " + site + " epoch=" + _binding.Epoch + " suppressed=" + f.Suppressed);
            }
        }
        private static void Run(string site, Frame f, Action<Frame> work)
        {
            try { if (Active(site)) { work(f); Success(site); } }
            catch (Exception e) { Error(site, e); }
        }

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            try
            {
                if (!_enabled) return;
                ResetSessionState();
                if (_invisibilityEnabled && __result != null) RegisterMissingInvisibilitySystem(ref __result);
            }
            catch (Exception e) { Error("create-systems", e); }
        }
        private static void BeforeGameDestroy()
        {
            try { if (_enabled) ResetSessionState(); }
            catch (Exception e) { Error("destroy", e); }
        }
        private static void ResetSessionState()
        {
            var next = new Target(Volatile.Read(ref _binding).Epoch + 1, IntPtr.Zero, 0, 0);
            Volatile.Write(ref _binding, next);
            Volatile.Write(ref _coopState, 0);
            Drop(Interlocked.Exchange(ref _request, null), "reset");
            Faults.Clear();
            ReleaseShop();
            for (int i = RestoreAssets.Count - 1; i >= 0; --i)
                try { RestoreAssets[i](); } catch (Exception e) { Error("restore", e); }
            Write("session reset epoch=" + next.Epoch + " restoreChecks=" + RestoreAssets.Count);
            RestoreAssets.Clear();
            _contentStarted = _ready = _stocked = false;
            _probeAttempts = _probeWait = _grantAttempts = _grantWait = _settled = 0;
            ResetInvisibilitySession(); ResetSneakingAndAiSession(); ResetRiposteSession();
            // A confirmed receipt belongs to the configured character, not the next active world.
        }
        private static void AfterInitializeContent(Frame __0)
        {
            try
            {
                if (!_enabled || __0 == null || _contentStarted) return;
                _contentStarted = true;
                if (_invisibilityEnabled) Run("spectre-probe", __0, Probe);
                if (_groupAlertRadiusMeters > 0) Run("ai-init", __0, static _ => ScanLoadedAiPerception());
                if (_riposteAllMeleeEnabled) Run("riposte-init", __0, ExpandAllRiposteConfigs);
            }
            catch (Exception e) { Error("content-init", e); }
        }
        private static void Probe(Frame f)
        {
            ++_probeAttempts;
            _probeWait = StealthPolicy.RetryInterval;
            _ready = InitSpectreAndShop(f);
            if (_ready && f.IsVerified && _spectreInShop && StealthPolicy.AllowShopRows(_coopMode, f.Game?.IsOffline)) Run("shop", f, StockShop);
            if (!_ready) Write((_probeAttempts == StealthPolicy.AttemptLimit ? "DISABLED" : "deferred") + " spectre attachment epoch=" + _binding.Epoch + " attempt=" + _probeAttempts + " guid=" + StealthPolicy.SpectreRuneGuid);
        }
        private static void StockShop(Frame f)
        {
            StockEleanorSpectre(f);
            _stocked = true;
        }
        private static void ReleaseShop()
        {
            foreach (var restore in RestoreShopRows)
                try { restore(); } catch (Exception e) { Error("restore-shop", e); }
            RestoreShopRows.Clear();
            _stocked = false;
        }
        private static void Drop(Target request, string reason)
        {
            if (request != null) Write("DROP grant epoch=" + request.Epoch + " hero=" + request.Hero + " reason=" + reason);
        }
        private static void AfterEndOfFrame(Frame __0)
        {
            try
            {
                var request = Interlocked.Exchange(ref _request, null);
                ProcessFrame(__0, request);
            }
            catch (Exception e) { Error("end-of-frame", e); }
        }
        private static void ProcessFrame(Frame __0, Target request)
        {
            string site = "end-of-frame";
            try
            {
                if (!_enabled || !Active("end-of-frame") || __0 == null || !__0.IsVerified)
                { Drop(request, "unverified/unavailable"); return; }
                Success("end-of-frame");
                if (!_invisibilityEnabled) return;
                Run("enable-invisibility", __0, EnsureInvisibilitySystemEnabled);
                Run("invis-persistent-tick", __0, UpdatePersistentInvisibility);
                if (StealthPolicy.ProbeDue(_contentStarted, _ready, _probeAttempts, ref _probeWait)) Run("spectre-probe", __0, Probe);
                if (!Active("local-context")) { Drop(request, "disabled"); return; }
                site = "local-context";
                bool offline = StealthPolicy.AllowLocalWrites(_coopMode, __0.Game?.IsOffline);
                Volatile.Write(ref _coopState, offline ? 1 : 2);
                if (_ready && offline && _spectreInShop && !_stocked)
                    Run("shop", __0, StockShop);
                else if (!offline && _stocked) ReleaseShop();
                var target = Volatile.Read(ref _binding);
                if (request == null && (!_spectreInShop || _shelfTopUpDone) && (!_grantRequested || Volatile.Read(ref _grantReceipt) != null || _grantAttempts >= StealthPolicy.AttemptLimit))
                { Success("local-context"); return; }
                var hero = new EntityRef { Raw = target.Hero };
                RuntimeCharacterReference character = default;
                bool valid = offline && _ready && hero.IsValid && __0.Game.Pointer == target.Game &&
                    __0.GetPlayerHero(new PlayerRef { _index = target.Player }).Raw == target.Hero &&
                    RuntimeCharacterDataAPI.TryGetCharacterRef(__0, hero, out character) && character.IsValid && character.Raw == target.Character &&
                    InventoryAPI.GetInventoryEntity(__0, hero).IsValid;
                Success("local-context");
                if (!valid) { _settled = 0; Drop(request, "offline/attachment/binding/inventory"); return; }
                if (request != null)
                {
                    if (!StealthPolicy.RequestMatches(request, target)) Drop(request, "epoch/character");
                    else Run("hub-grant", __0, f => GiveSpectre(f, hero));
                }
                if (_settled < StealthPolicy.GrantSettleFrames && ++_settled < StealthPolicy.GrantSettleFrames) return;
                if (_spectreInShop && !_shelfTopUpDone) Run("shelf", __0, TopUpEleanorSpectreShelves);
                if (_grantRequested && Volatile.Read(ref _grantReceipt) == null && _grantAttempts < StealthPolicy.AttemptLimit && --_grantWait <= 0)
                    Run("configured-grant", __0, f =>
                    {
                        _grantWait = StealthPolicy.RetryInterval;
                        string name = SavesAPIReferenceExtensions.GetName(character, f);
                        if (!StealthPolicy.IsTargetCharacter(_targetCharacter, name)) return;
                        ++_grantAttempts;
                        if (GiveSpectre(f, hero)) Volatile.Write(ref _grantReceipt, name);
                        else if (_grantAttempts == StealthPolicy.AttemptLimit) Write("DISABLED configured-grant attempts=3");
                    });
            }
            catch (Exception e)
            {
                Volatile.Write(ref _coopState, 0);
                if (_stocked) ReleaseShop();
                Drop(request, "getter");
                Error(site, e);
            }
        }


        public override void OnUpdate()
        {
            try
            {
                if (!Active("update")) return;
                if (_enabled)
                {
                    CaptureHero();
                    if (_invisibilityEnabled) EnsureHeroVisualEffectFromTracker();
                    string receipt = Volatile.Read(ref _grantReceipt);
                    if (receipt != null && Active("save-receipt"))
                    {
                        try
                        {
                            _grantedCharactersEntry.Value = StealthPolicy.AddCharacter(_grantedCharactersEntry.Value, receipt);
                            MelonLoader.MelonPreferences.Save();
                            _grantRequested = false;
                            Volatile.Write(ref _grantReceipt, null);
                            Write("spectre grant recorded in preferences");
                            Success("save-receipt");
                        }
                        catch (Exception e) { Error("save-receipt", e); }
                    }
                }
                if (Active("flush"))
                {
                    try { Flush(); Success("flush"); }
                    catch (Exception e) { Error("flush", e); }
                }
                Success("update");
            }
            catch (Exception e) { Error("update", e); }
        }

        private static void CaptureHero()
        {
            var previous = Volatile.Read(ref _binding);
            try
            {
                if (!Active("capture-hero")) return;
                var view = ViewFrame.Active;
                var players = view == null || view.IsDisposed ? null : view.Players.Item2;
                IntPtr game = IntPtr.Zero; ulong raw = 0; int id = 0, slot = 0;
                if (players != null && players.TryGetLocalPlayerRef(out var player) && players.TryGetBoundHeroEntity(out Frame f, out EntityRef hero) && hero.IsValid &&
                    f?.Game != null && RuntimeCharacterDataAPI.TryGetCharacterRef(f, hero, out var character) && character.IsValid)
                { game = f.Game.Pointer; raw = hero.Raw; id = character.Raw; slot = player._index; }
                if (previous.Game != game || previous.Hero != raw || previous.Character != id || previous.Player != slot)
                    Interlocked.CompareExchange(ref _binding, new(previous.Epoch, game, raw, id, slot), previous);
                Success("capture-hero");
            }
            catch (Exception e)
            {
                Interlocked.CompareExchange(ref _binding, new(previous.Epoch, IntPtr.Zero, 0, 0), previous);
                Error("capture-hero", e);
            }
        }
        private static bool QueueGrant()
        {
            CaptureHero();
            var target = Volatile.Read(ref _binding);
            if (!_enabled || !_invisibilityEnabled || Volatile.Read(ref _coopState) != 1 || target.Hero == 0) return false;
            Interlocked.Exchange(ref _request, target);
            Write("queued grant epoch=" + target.Epoch + " hero=" + target.Hero);
            return true;
        }
    }
}
