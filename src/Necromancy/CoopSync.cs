using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using Il2CppQuantum;
using MelonLoader;
using Nrfw;

namespace Necromancy
{
    // T-032: an online session runs the same deterministic simulation on every peer and compares frame checksums.
    // Whatever this plugin writes into a frame must therefore be the same on every peer in the same frame. In safe
    // mode the plugin writes only what follows from frame data, assets and configuration: nothing that depends on
    // who the local player is, and nothing that depends on state kept outside the frame (a late joiner's snapshot
    // does not carry it). Offline sessions keep the shipped behaviour of this plugin unchanged.
    public sealed partial class NecromancyMod
    {
        private static CoopSyncMode _coopMode = CoopSyncMode.Auto;
        private static bool _onlineHotSlim = true;
        private static volatile bool _hotSlimmedOnline;
        private static bool _hotSlimSystemsDisabledLogged;
        private static volatile int _coopState;          // 0 = not decided for this session, 1 = normal, 2 = safe
        private static int _coopSkipLogged;              // one bit per CoopFeature already logged this session
        private static int _coopFingerprintLogs, _coopHoldLogs, _coopLastMinionCount = -1, _coopAssetChecks;
        private static long _coopDesyncCounter = long.MinValue;
        private static bool _coopDiagnosticsOff, _coopHoldFailed;
        private static readonly List<long[]> CoopRows = new();
        private static readonly List<EntityRef> CoopMinions = new();

        private static bool CoopSafeNow => _coopState == 2;   // for hooks that get no frame

        private static void InstallCoopSync(MelonPreferences_Category category)
        {
            string text = category.CreateEntry("coop_sync", CoopSyncPolicy.DefaultMode,
                description: "T-032 co-op sync: auto = safe mode in online sessions only; on = always (try it solo first); off = never. In safe mode the plugin only writes what every peer computes the same way: no minion lifetime, spacing rings, assist teleport, Boss follow fallbacks, shelf top-up or grants. Every player in a session must use the same value.").Value;
            _coopMode = CoopSyncPolicy.ParseMode(text);
            _onlineHotSlim = category.CreateEntry("online_hot_slim", true,
                description: "T-165 online hot-slimming: in online rooms, automatically disable Necromancy when any active peer lacks or mismatches it.").Value;
            Write("coop_sync=" + CoopSyncPolicy.ModeText(_coopMode) + " online_hot_slim=" + _onlineHotSlim);
        }

        private static void RegisterOnlineHotSlim()
        {
            string sig = OnlineSlimmingPolicy.ComputeSignature(OnlineSlimmingPolicy.ModNecromancy, 1, CoopConfigDigest());
            OnlineSlimmingCoordinator.RegisterMod(
                OnlineSlimmingPolicy.ModNecromancy,
                "死灵法术",
                sig,
                _onlineHotSlim,
                isOfflineOnly: false,
                OnHotSlimVerdictChanged,
                Write,
                Write);
        }

        private static void OnHotSlimVerdictChanged(bool allowed, string detail)
        {
            _hotSlimmedOnline = OnlineSlimmingCoordinator.IsInOnlineRoom() && !allowed;
            Write(detail);
        }

        private static bool IsHotSlimmed(Frame f)
        {
            if (f != null)
                return !OnlineSlimmingCoordinator.IsModAllowed(
                    OnlineSlimmingPolicy.ModNecromancy,
                    OnlineSlimmingCoordinator.TryReadOffline(f));
            return _hotSlimmedOnline;
        }

        private static void ResetCoopSession()
        {
            _coopState = 0;
            _hotSlimSystemsDisabledLogged = false;
            _coopSkipLogged = 0;
            _coopFingerprintLogs = 0;
            _coopHoldLogs = 0;
            _coopLastMinionCount = -1;
            _coopAssetChecks = 0;
            _coopDesyncCounter = long.MinValue;
            _coopDiagnosticsOff = false;
            _coopHoldFailed = false;
        }

        // Decided once per session, on the first verified frame any hook sees. Until then no optional write is made
        // (unless coop_sync = off): the first simulated frame of a session is a verified one, so this only matters
        // if a hook is ever reached earlier.
        private static bool CoopSafe(Frame f)
        {
            int state = _coopState;
            if (state != 0) return state == 2;
            bool verified = false;
            try { verified = f != null && f.IsVerified; }
            catch (Exception) { }
            return verified ? DecideCoop(f) : CoopSyncPolicy.SafeWhileUndecided(_coopMode);
        }

        private static bool DecideCoop(Frame f)
        {
            bool? offline = null;
            string source;
            MoonQuantumGame game = null;
            try
            {
                game = f.Game;
                if (game != null) offline = game.IsOffline;
                source = game != null ? "game" : "no game";
            }
            catch (Exception e) { source = "game " + e.GetType().Name; }
            if (offline == null)
                // Native: IsVerified && the game's offline flag; this frame is verified.
                try { offline = f.IsAuthoritativeVerified; source += ", frame"; }
                catch (Exception e) { source += ", frame " + e.GetType().Name; }

            bool safe = CoopSyncPolicy.Safe(_coopMode, offline);
            _coopState = safe ? 2 : 1;
            int number = -1, players = -1, connected = -1;
            try { number = f.Number; players = f.PlayerCount; connected = f.PlayerConnectedCount; }
            catch (Exception) { }
            try { if (game != null) _coopDesyncCounter = game.DesyncCounter; }
            catch (Exception) { }
            Write("coop-sync session offline=" + (offline.HasValue ? offline.Value.ToString() : "?") + " (" + source + ") mode=" +
                  CoopSyncPolicy.ModeText(_coopMode) + " safe=" + safe + " frame=" + number + " players=" + connected + "/" + players +
                  " desync=" + (_coopDesyncCounter == long.MinValue ? "?" : _coopDesyncCounter.ToString(CultureInfo.InvariantCulture)) +
                  " version=" + Nrfw.NrfwPluginVersion.Value);
            if (safe)
                try { Write("coop-sync config " + CoopConfigDigest() + " (every player in the session must show the same three values)"); }
                catch (Exception e) { Write("coop-sync config digest FAILED " + e.GetType().Name + ": " + e.Message); }
            return safe;
        }

        // InitializeContentSystem.OnInit: the session flag is read straight from the game object.
        private static bool CoopShopRows(Frame f)
        {
            bool? offline = null;
            try { var game = f.Game; if (game != null) offline = game.IsOffline; }
            catch (Exception) { }
            bool rows = CoopSyncPolicy.ShopRows(_coopMode, offline);
            if (!rows)
                Write("coop-sync SKIP " + CoopFeature.ShopRows + ": Boss runes are not added to Eleanor's restock tables (offline=" +
                      (offline.HasValue ? offline.Value.ToString() : "?") + " mode=" + CoopSyncPolicy.ModeText(_coopMode) +
                      "); unsold stock would be saved with the online world");
            return rows;
        }

        // True when the feature must not run in this session; the first skip of each feature is logged.
        private static bool CoopSkips(Frame f, CoopFeature feature, string what)
        {
            bool? offline = null;
            if (feature == CoopFeature.GroundRiseSim)
                try { offline = f.Game?.IsOffline; } catch (Exception) { }
            if (CoopSyncPolicy.Allows(feature, CoopSafe(f), offline)) return false;
            int bit = 1 << (int)feature;
            while (true)
            {
                int seen = _coopSkipLogged;
                if ((seen & bit) != 0) return true;
                if (Interlocked.CompareExchange(ref _coopSkipLogged, seen | bit, seen) == seen) break;
            }
            Write("coop-sync SKIP " + feature + ": " + what);
            return true;
        }

        // Everything in the configuration that changes what the simulation does in safe mode.
        private static string CoopConfigDigest()
        {
            var inv = CultureInfo.InvariantCulture;
            var settings = new StringBuilder();
            settings.Append(Nrfw.NrfwPluginVersion.Value).Append('|').Append(_teamMode).Append('|')
                .Append(_teleportMultiplier.ToString("R", inv)).Append('|').Append(_minionNpc).Append('|').Append(_minionMaxActive).Append('|')
                .Append(_stuckTeleportInCombat).Append('|').Append(_heightTeleportInRange).Append('|')
                .Append(_stuckHoldNearRadius.ToString("R", inv)).Append('|').Append(_heightHoldMaxDy.ToString("R", inv)).Append('|')
                .Append(_bossEnabled).Append('|').Append(_bossAnyWeapon).Append('|').Append(_bossShop).Append('|')
                .Append(_bossEntranceEnabled).Append('|').Append(_bossNavDynamic).Append('|').Append(_roarEnabled).Append('|').Append(_minionNavDynamic)
                .Append('|').Append(CoopSyncPolicy.RiseSettings(_riseEnabled, _risePauseAi, _riseDurationSeconds))
                .Append('|').Append(_spawnedAlliesTeam);

            var runes = new StringBuilder();
            int runeCount = 0;
            foreach (var rule in _bossRules ?? Array.Empty<BossRuneRule>())
            {
                if (!rule.Enabled) continue;
                ++runeCount;
                runes.Append(rule.Key).Append(',').Append(rule.Slot).Append(',').Append(rule.Npc).Append(',').Append(rule.MaxActive).Append(',')
                    .Append(rule.HealthRaw);
                var entrance = rule.Entrance;
                if (entrance != null)
                    runes.Append(',').Append(entrance.Enabled).Append(',').Append(entrance.PlayerAction).Append(',').Append(entrance.PlayerCutRaw)
                        .Append(',').Append(string.Join("/", entrance.MinionActions ?? Array.Empty<long>())).Append(',').Append(entrance.Invincible)
                        .Append(',').Append(entrance.PauseAi).Append(',').Append(entrance.MinionDelayRaw).Append(',').Append(entrance.MinionStartRaw);
                runes.Append(';');
            }

            var reactions = new StringBuilder();
            var table = _reactions;
            int reactionCount = table?.Rules.Length ?? 0;
            if (table != null)
                foreach (var rule in table.Rules)
                    reactions.Append(string.Join("/", rule.Npcs)).Append(',').Append(string.Join("/", rule.Profiles)).Append(',')
                        .Append(string.Join("/", rule.Tiers)).Append(',').Append(rule.Any).Append(',').Append(rule.Gesture).Append(',')
                        .Append(string.Join("/", rule.Actions)).Append(',').Append(rule.Pick).Append(',').Append(rule.CooldownSeconds).Append(';');

            return "settings=" + CoopSyncPolicy.Digest(settings.ToString()).ToString("X16", inv) +
                   " runes=" + CoopSyncPolicy.Digest(runes.ToString()).ToString("X16", inv) + "(" + runeCount + ")" +
                   " reactions=" + CoopSyncPolicy.Digest(reactions.ToString()).ToString("X16", inv) + "(" + reactionCount + ")";
        }

        // RaisedMinionSystem.Update prefix in safe mode. Every decision reads the frame only; the one-Update overrides
        // go through FollowStartRestore like the offline holds. Runs on predicted frames too: nothing is remembered.
        private static unsafe void CoopRaisedUpdate(Frame f, bool verified)
        {
            if (_coopHoldFailed) return;
            try
            {
                bool hold = !_stuckHoldOff && (!_stuckTeleportInCombat || !_heightTeleportInRange);
                // T-036: every raised minion re-picks its navmesh (frame data and config only, same write as the Boss rule).
                bool bossNav = (_minionNavDynamic || _bossEnabled && _bossNavDynamic) && !_bossNavFailed;
                if (!hold && !bossNav) return;
                var minions = CoopMinions;
                minions.Clear();
                foreach (var pair in f.GetComponentIterator<RaisedMinionComponent>())
                    if (pair.Entity.IsValid) minions.Add(pair.Entity);
                if (minions.Count == 0) return;
                // Preserve deterministic write/restore order. Nav's first candidate can also trip the
                // session-wide failure gate, which changes whether subsequent candidates are written.
                minions.Sort(static (a, b) => a.Raw.CompareTo(b.Raw));
                foreach (var minion in minions)
                {
                    var comp = EntityRefExtensions.Get<RaisedMinionComponent>(minion, f);
                    if (comp == null) continue;
                    if (bossNav && !_bossNavFailed) EnsureNavDynamic(f, minion, comp, verified);
                    if (!hold) continue;
                    long before = comp->StuckDuration.RawValue;
                    bool checkStuck = !_stuckTeleportInCombat && before > 0;
                    if (_heightTeleportInRange && !checkStuck) continue;
                    var ownerTransform = GetSimTransform(f, comp->Owner);
                    var minionTransform = GetSimTransform(f, minion);
                    if (ownerTransform == null || minionTransform == null) continue;
                    var owner = ownerTransform->RawPosition;
                    var pos = minionTransform->RawPosition;
                    double dx = (owner.X.RawValue - pos.X.RawValue) / 65536.0,
                           dy = (owner.Y.RawValue - pos.Y.RawValue) / 65536.0,
                           dz = (owner.Z.RawValue - pos.Z.RawValue) / 65536.0;
                    double horizSq = dx * dx + dz * dz;
                    double d3 = Math.Sqrt(horizSq + dy * dy);
                    double horiz = Math.Sqrt(horizSq);
                    double maxDist = comp->MaxDistanceBeforeTeleport.RawValue / 65536.0;
                    bool withinRange = NecromancyPolicy.InHoldRange(horiz, dy, maxDist, _heightHoldMaxDy);
                    long start = comp->FollowStartDistance.RawValue;
                    if (!_heightTeleportInRange && withinRange && d3 > maxDist)
                    {
                        FollowStartRestore.Add((minion, 1, comp->MaxDistanceBeforeTeleport.RawValue));
                        comp->MaxDistanceBeforeTeleport.RawValue = (long)((d3 + 1.0) * 65536.0);
                    }
                    if (!_heightTeleportInRange && withinRange && Math.Abs(dy) > 3.0 && horiz > start / 65536.0)
                    {
                        FollowStartRestore.Add((minion, 0, start));
                        comp->FollowStartDistance.RawValue = (long)((horiz + 1.0) * 65536.0);
                    }
                    if (!checkStuck) continue;
                    bool near = _stuckHoldNearRadius > 0 && d3 <= _stuckHoldNearRadius && (_heightHoldMaxDy <= 0 || Math.Abs(dy) <= _heightHoldMaxDy);
                    bool following = comp->IsFollowing.Value != 0;
                    if (!CoopSyncPolicy.HoldsStuck(following, withinRange, near)) continue;
                    comp->StuckDuration = default;
                    if (verified && before >= (2L << 16) && Interlocked.Increment(ref _coopHoldLogs) <= 100)
                        Write("coop-sync stuck-teleport held (" + (near ? "near owner" : "off-follow in range") + ") entity=" +
                              NecromancyPolicy.EntityLabel(minion.Raw) + " stuck=" + (before / 65536.0).ToString("0.##", CultureInfo.InvariantCulture) + "s");
                }
            }
            catch (Exception e)
            {
                _coopHoldFailed = true;
                Write("coop-sync hold ERROR " + e.GetType().Name + ": " + e.Message + "; safe-mode holds turned off for this session (this peer may now differ)");
            }
        }

        // Verified end-of-frame in safe mode: lines two players can compare. Same frame number + same hash = the
        // minions are in the same state on both machines; the first frame that differs is where they forked.
        private static unsafe void TickCoopDiagnostics(Frame f)
        {
            if (_coopDiagnosticsOff) return;
            try
            {
                int number = f.Number;
                if (number > 0 && number % CoopSyncPolicy.DesyncPollInterval == 0) PollCoopDesync(f, number);
                if (!CoopSyncPolicy.FingerprintDue(number, CoopSyncPolicy.FingerprintInterval)) return;
                if (_coopAssetChecks < 2) { ++_coopAssetChecks; LogCoopAssets(f, number); }

                var rows = CoopRows;
                rows.Clear();
                foreach (var pair in f.GetComponentIterator<RaisedMinionComponent>())
                {
                    var minion = pair.Entity;
                    if (!minion.IsValid) continue;
                    var comp = EntityRefExtensions.Get<RaisedMinionComponent>(minion, f);
                    if (comp == null) continue;
                    var t = GetSimTransform(f, minion);
                    rows.Add(new[]
                    {
                        unchecked((long)minion.Raw), unchecked((long)comp->Owner.Raw), comp->RaiseActionGuid.Value, comp->IsFollowing.Value,
                        comp->StuckDuration.RawValue, comp->FollowStartDistance.RawValue, comp->FollowStopDistance.RawValue,
                        comp->FormationRadius.RawValue, comp->MaxDistanceBeforeTeleport.RawValue, comp->EnemySearchRadius.RawValue,
                        t == null ? 0 : t->RawPosition.X.RawValue, t == null ? 0 : t->RawPosition.Y.RawValue, t == null ? 0 : t->RawPosition.Z.RawValue,
                        ReadTeam(f, minion),
                    });
                }
                int minions = rows.Count;
                if (minions == 0 && _coopLastMinionCount == 0) return;   // nothing to compare since the last line
                _coopLastMinionCount = minions;
                ulong minionHash = CoopSyncPolicy.Fingerprint(rows);

                rows.Clear();
                int players = f.PlayerCount;
                for (int player = 0; player < players && player < 16; ++player)
                {
                    var hero = f.GetPlayerHero(player);
                    if (!hero.IsValid) continue;
                    var t = GetSimTransform(f, hero);
                    rows.Add(new[]
                    {
                        unchecked((long)hero.Raw), player, t == null ? 0 : t->RawPosition.X.RawValue, t == null ? 0 : t->RawPosition.Y.RawValue,
                        t == null ? 0 : t->RawPosition.Z.RawValue,
                    });
                }
                int heroes = rows.Count;
                ulong heroHash = CoopSyncPolicy.Fingerprint(rows);
                if (Interlocked.Increment(ref _coopFingerprintLogs) <= CoopSyncPolicy.FingerprintLogLimit)
                    Write("coop-sync FP frame=" + number + " minions=" + minions + " hash=" + minionHash.ToString("X16", CultureInfo.InvariantCulture) +
                          " heroes=" + heroes + " heroHash=" + heroHash.ToString("X16", CultureInfo.InvariantCulture));
            }
            catch (Exception e)
            {
                _coopDiagnosticsOff = true;
                Write("coop-sync diagnostics disabled: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void PollCoopDesync(Frame f, int number)
        {
            var game = f.Game;
            if (game == null) return;
            long counter = game.DesyncCounter;
            if (counter == _coopDesyncCounter) return;
            Write("coop-sync DESYNC counter " + (_coopDesyncCounter == long.MinValue ? "?" : _coopDesyncCounter.ToString(CultureInfo.InvariantCulture)) +
                  " -> " + counter.ToString(CultureInfo.InvariantCulture) + " frame=" + number);
            _coopDesyncCounter = counter;
        }

        // A late joiner's frame comes from a snapshot: are the Boss rune assets this plugin registered at content
        // init still the ones the frame resolves? Read-only; logged twice per session.
        private static void LogCoopAssets(Frame f, int number)
        {
            var session = BossSessionFor(f);
            if (session == null) { Write("coop-sync assets frame=" + number + " no Boss rune session for this frame"); return; }
            int total = 0, resolved = 0, same = 0, runeRefs = 0;
            foreach (var rune in session.Runes.Values)
            {
                ++total;
                try
                {
                    var action = f.DynamicAssetDB.FindAsset(BossGuid(rune.Rule.ActionGuid));
                    var item = f.DynamicAssetDB.FindAsset(BossGuid(rune.Rule.ItemGuid));
                    if (action != null && item != null) ++resolved;
                    if (action != null && item != null && action.Pointer == rune.Action.Pointer && item.Pointer == rune.Item.Pointer) ++same;
                    if (!RunesAPI.GetRune(f, new AssetRefHeroItemData { Id = BossGuid(rune.Rule.ItemGuid) }).IsDefault) ++runeRefs;
                }
                catch (Exception) { }
            }
            Write("coop-sync assets frame=" + number + " runes=" + total + " dynamicResolved=" + resolved + " sameObject=" + same + " runeTable=" + runeRefs);
        }
    }
}
