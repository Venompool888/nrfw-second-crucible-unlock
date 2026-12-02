using System;
using System.Collections.Concurrent;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Nrfw;

namespace BossRematch
{
    internal sealed record LiveBossStatus
    {
        public long StrategyGuid { get; init; }
        public IntPtr Director { get; init; }
        public ulong Spawner { get; init; }
        public int BattleState { get; init; }
        public bool DirectorLoaded => Director != IntPtr.Zero;
        public bool SpawnerLoaded => Spawner != 0;
        public DateTime LastSeenUtc { get; init; }
        public int DefeatedFrame { get; init; } = -1;
        public DateTime DirectorSeenUtc { get; init; }
        public DateTime SpawnerSeenUtc { get; init; }
        public int ResetCount { get; init; }
    }

    internal static class BossRematchRuntime
    {
        private sealed record Reset(ActorStamp Actor, IntPtr Director, ulong Spawner, bool Force, long Until);
        private static volatile ActorStamp _actor = new(0, 0);
        private static readonly ConcurrentDictionary<string, LiveBossStatus> Live = new();
        private static readonly ConcurrentDictionary<string, Reset> Requested = new(), Approved = new();
        [ThreadStatic] private static (string Key, Reset Request) _executing;
        private static volatile int _mode;
        private static BossRematchConfig _config;
        internal static bool IsSinglePlayerAllowedNow => _actor.Hero != 0;
        internal static bool IsMultiplayerBlockedNow => _mode == 2;
        internal static int LoadedDirectorCount
        {
            get { int n = 0; foreach (var s in Live.Values) if (s.DirectorLoaded && Fresh(s)) n++; return n; }
        }
        private static bool Fresh(LiveBossStatus s) => (DateTime.UtcNow - s.DirectorSeenUtc).TotalSeconds <= 5;

        internal static void Install(HarmonyLib.Harmony owner, BossRematchConfig config)
        {
            _config = config;
            BossRematchLog.Patch(owner, typeof(MoonQuantumGame), "OnDestroy", Type.EmptyTypes, typeof(BossRematchRuntime), prefix: nameof(BeforeGameDestroy), expectedReturnType: typeof(void));
            BossRematchLog.Patch(owner, typeof(SystemSetup), "CreateSystems", new[] { typeof(RuntimeConfig), typeof(SimulationConfig) }, typeof(BossRematchRuntime), postfix: nameof(AfterCreateSystems), expectedReturnType: typeof(Il2CppReferenceArray<SystemBase>));
            BossRematchLog.Patch(owner, typeof(BossBattleDirectorStrategyData), "IsBossAlreadyDefeated", new[]{typeof(Frame)}, typeof(BossRematchRuntime), postfix: nameof(AfterIsBossAlreadyDefeated), expectedReturnType: typeof(bool));
            BossRematchLog.Patch(owner, typeof(BossBattleDirectorStrategyData), "IsBossBlockedByConditions", new[]{typeof(Frame)}, typeof(BossRematchRuntime), postfix: nameof(AfterIsBossBlockedByConditions), expectedReturnType: typeof(bool));
            BossRematchLog.Patch(owner, typeof(NpcSpawnerData), "DoesMeetSpawnConditions", new[]{typeof(Frame),typeof(NpcInstanceData),typeof(NpcSpawnerData.SpawnFlags)}, typeof(BossRematchRuntime), postfix: nameof(AfterDoesMeetSpawnConditions), expectedReturnType: typeof(bool));
            BossRematchLog.Patch(owner, typeof(BossBattleDirector), "Update", new[]{typeof(Frame)}, typeof(BossRematchRuntime), postfix: nameof(AfterBossBattleDirectorUpdate), expectedReturnType: typeof(void));
            BossRematchLog.Patch(owner, typeof(BossEnemySpawnerOverride), "OnUpdateEntityInstance", new[]{typeof(Frame),typeof(FP),typeof(EntityRef)}, typeof(BossRematchRuntime), postfix: nameof(AfterBossSpawnerUpdate), expectedReturnType: typeof(void));
        }

        internal static void AfterCreateSystems(Il2CppReferenceArray<SystemBase> __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try { if (__result != null) ResetSession(); }
            catch (Exception e) { Fail(nameof(AfterCreateSystems), e); }
        }
        internal static void BeforeGameDestroy()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try { ResetSession(); }
            catch (Exception e) { Fail(nameof(BeforeGameDestroy), e); }
        }
        internal static void ResetSession()
        {
            _actor = new(_actor.Generation + 1, 0);
            ClearRequests("new-session"); Live.Clear(); _mode = 0;
            HookFaults.Reset(); MoveInjectionRuntime.ResetSession();
            BossRematchLog.Write("[rematch] session generation=" + _actor.Generation);
        }
        private static void ClearRequests(string reason)
        {
            int count = Requested.Count + Approved.Count;
            Requested.Clear(); Approved.Clear();
            if (count != 0) BossRematchLog.Write($"[rematch] dropped {count} requests: {reason}");
        }
        internal static bool RequestManualReset(string bossKey, bool force)
        {
            return RequestManualReset(bossKey, force, _actor);
        }
        private static bool RequestManualReset(string bossKey, bool force, ActorStamp actor)
        {
            if (HookFaults.Disabled(nameof(AfterBossBattleDirectorUpdate)) || HookFaults.Disabled(nameof(AfterBossSpawnerUpdate)) || actor.Hero == 0 || !BossRematchPolicy.TryGetBossByKey(bossKey, out var spec) ||
                !Live.TryGetValue(spec.Key, out var s) || !s.DirectorLoaded || !Fresh(s)) return false;
            Requested[spec.Key] = new(actor, s.Director, s.Spawner, force, Environment.TickCount64 + 10000);
            BossRematchLog.Write($"[rematch] queued boss={spec.Key}; generation={actor.Generation}; hero={actor.Hero}; force={force}");
            return true;
        }
        internal static int RequestManualResetAllLoaded(bool force)
        {
            var actor = _actor;
            int n = 0; foreach (var k in Live.Keys) if (RequestManualReset(k, force, actor)) n++; return n;
        }
        internal static LiveBossStatus GetStatus(string key) => Live.TryGetValue(key, out var s) ? s : null;
        private static bool Observe(Frame f)
        {
            bool solo;
            ulong hero;
            try
            {
                if (f == null || !f.IsVerified)
                {
                    DropPending("unverified");
                    return false;
                }
                solo = f.Game?.IsOffline == true && BossRematchPolicy.IsSinglePlayerAllowed(true, f.PlayerConnectedCount);
                hero = solo ? f.GetPlayerHero(0).Raw : 0;
            }
            catch
            {
                if (_actor.Hero != 0) { _actor = new(_actor.Generation, 0); Live.Clear(); ClearRequests("permission unknown"); }
                _mode = 0;
                DropPending("permission unknown");
                throw;
            }
            if (_actor.Hero != hero)
            {
                _actor = new(_actor.Generation, hero);
                Live.Clear(); ClearRequests("hero/permission changed");
            }
            _mode = solo ? 1 : 2;
            return hero != 0;
        }
        private static void DropPending(string reason)
        {
            if (!Requested.IsEmpty || !Approved.IsEmpty) ClearRequests(reason);
        }
        private static bool Bypass(string key)
        {
            var cfg = _config.Current;
            return BossRematchPolicy.IsBossRematchEnabled(key, cfg.Auto, cfg.Keys) ||
                (_executing.Key == key && Valid(_executing.Request)) || (Approved.TryGetValue(key, out var r) && Valid(r));
        }
        private static bool Valid(Reset r) => r.Actor.Allows(_actor, true, _mode == 1) && BossRematchPolicy.RequestFresh(Environment.TickCount64, r.Until);
        private static void Fail(string site, Exception e) => HookFaults.Fail(site, e, BossRematchLog.Write);
        private static void AfterIsBossAlreadyDefeated(BossBattleDirectorStrategyData __instance, Frame __0, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try { const string s = nameof(AfterIsBossAlreadyDefeated); if (HookFaults.Disabled(s)) return;
                if (__result && Observe(__0) && BossRematchPolicy.TryGetBossByStrategyGuid(__instance.Guid.Value, out var b) && Bypass(b.Key)) __result = false;
                HookFaults.Success(s); }
            catch (Exception e) { Fail(nameof(AfterIsBossAlreadyDefeated), e); }
        }
        private static void AfterIsBossBlockedByConditions(BossBattleDirectorStrategyData __instance, Frame __0, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try { const string s = nameof(AfterIsBossBlockedByConditions); if (HookFaults.Disabled(s)) return;
                if (__result && Observe(__0) && BossRematchPolicy.TryGetBossByStrategyGuid(__instance.Guid.Value, out var b) && Bypass(b.Key)) __result = false;
                HookFaults.Success(s); }
            catch (Exception e) { Fail(nameof(AfterIsBossBlockedByConditions), e); }
        }
        private static void AfterDoesMeetSpawnConditions(Frame __0, NpcInstanceData __1, NpcSpawnerData.SpawnFlags __2, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try { const string s = nameof(AfterDoesMeetSpawnConditions); if (HookFaults.Disabled(s)) return;
                if (!__result && Observe(__0) && __1 != null && BossRematchPolicy.TryGetBossBySpawnerOverrideGuid(__1.SpawnerOverride.Id.Value, out var b) && Bypass(b.Key)) __result = true;
                HookFaults.Success(s); }
            catch (Exception e) { Fail(nameof(AfterDoesMeetSpawnConditions), e); }
        }
        internal static void AfterBossBattleDirectorUpdate(BossBattleDirector __instance, Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try { const string s = nameof(AfterBossBattleDirectorUpdate); if (HookFaults.Disabled(s)) return;
                if (Observe(__0) && __instance != null) Director(__instance, __0);
                HookFaults.Success(s); }
            catch (Exception e) { Fail(nameof(AfterBossBattleDirectorUpdate), e); }
        }
        private static void Director(BossBattleDirector d, Frame f)
        {
            long guid = d.StrategyData.Id.Value;
            if (!BossRematchPolicy.TryGetBossByStrategyGuid(guid, out var spec)) return;
            int state = (int)d.GetBattleState(f);
            var now = DateTime.UtcNow;
            var s = GetStatus(spec.Key) ?? new();
            if (s.Director != d.Pointer || s.StrategyGuid != guid || s.BattleState != state || (now - s.DirectorSeenUtc).TotalSeconds >= 1)
            {
                int start = state != BossRematchPolicy.BossStateDefeated ? -1 :
                    s.Director == d.Pointer && s.DefeatedFrame >= 0 ? s.DefeatedFrame : f.Number;
                Live[spec.Key] = s = s with { Director = d.Pointer, StrategyGuid = guid, BattleState = state,
                    LastSeenUtc = now, DirectorSeenUtc = now, DefeatedFrame = start };
            }
            if (Requested.TryRemove(spec.Key, out var r))
            {
                if (!Valid(r) || r.Director != s.Director || r.Spawner != s.Spawner || !BossRematchPolicy.ShouldAllowManualReset(state, true, r.Force))
                { BossRematchLog.Write($"[rematch] dropped reset boss={spec.Key}; state={state}; generation={r.Actor.Generation}"); return; }
            }
            else
            {
                var cfg = _config.Current;
                if (!BossRematchPolicy.ShouldAutoResetDirector(state, BossRematchPolicy.IsBossRematchEnabled(spec.Key, cfg.Auto, cfg.Keys), true,
                    s.DefeatedFrame < 0 ? 0 : (f.Number - (long)s.DefeatedFrame) / 60.0, cfg.Cooldown)) return;
                r = new(_actor, s.Director, s.Spawner, false, Environment.TickCount64 + 10000);
            }
            if (r.Force) d.DestroyAllAssociatedEnemiesForRespawn(f);
            d.SetState(f, BossBattleState.Inactive, default); d.ResetDestructiblesInArena(f);
            if (r.Spawner != 0) Approved[spec.Key] = r;
            else BossRematchLog.Write("[rematch] no observed spawner: director only boss=" + spec.Key);
            Live[spec.Key] = s with { DefeatedFrame = -1, BattleState = BossRematchPolicy.BossStateInactive, ResetCount = s.ResetCount + 1 };
            BossRematchLog.Write($"[rematch] reset director boss={spec.Key}; force={r.Force}; generation={r.Actor.Generation}");
        }
        internal static void AfterBossSpawnerUpdate(BossEnemySpawnerOverride __instance, Frame __0, FP __1, EntityRef __2)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try { const string s = nameof(AfterBossSpawnerUpdate); if (HookFaults.Disabled(s)) return;
                if (Observe(__0) && __instance != null && BossRematchPolicy.TryGetBossBySpawnerOverrideGuid(__instance.Guid.Value, out var b))
                {
                    var st = GetStatus(b.Key) ?? new();
                    var now = DateTime.UtcNow;
                    if (st.Spawner != __2.Raw || (now - st.SpawnerSeenUtc).TotalSeconds >= 1)
                        Live[b.Key] = st with { Spawner = __2.Raw, LastSeenUtc = now, SpawnerSeenUtc = now };
                    if (Approved.TryRemove(b.Key, out var r))
                    {
                        if (Valid(r) && r.Director == st.Director && r.Spawner == __2.Raw)
                        {
                            _executing = (b.Key, r);
                            try
                            {
                                if (r.Force) NpcSpawnerData.DespawnAllEntitiesForSpawner(__0, __2);
                                __instance.Respawn(__0, __2);
                                bool spawned = __instance.TrySpawnEntityForSpawner(__0, __2, NpcSpawnerData.SpawnFlags.ForceSpawn);
                                BossRematchLog.Write($"[rematch] spawner respawned boss={b.Key}; entity={__2.Raw}; spawned={spawned}");
                            }
                            finally { _executing = default; }
                        }
                        else BossRematchLog.Write("[rematch] dropped stale spawner approval boss=" + b.Key);
                    }
                }
                HookFaults.Success(s); }
            catch (Exception e) { Fail(nameof(AfterBossSpawnerUpdate), e); }
        }
    }
}
