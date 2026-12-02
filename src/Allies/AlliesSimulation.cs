using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Allies
{
    public sealed partial class AlliesMod
    {
        private enum CommandKind
        {
            SpawnAlly,
            DismissAllAllies,
            RecallSquad,
            SpawnPet,
            DismissPets,
            ApplyPetBuff,
            SetEnemyBrawl,
        }

        private readonly struct AlliesCommand
        {
            public readonly CommandKind Kind;
            public readonly string Key;
            public readonly CommandOwner Owner;

            public AlliesCommand(CommandKind kind, string key, CommandOwner owner)
            {
                Kind = kind;
                Key = key;
                Owner = owner;
            }
        }

        private sealed class TrackedCompanion
        {
            public ulong EntityRaw;
            public string Key;
            public string DisplayName;
            public long NpcGuid;
            public bool IsPet;
            public int LastPathFrame;
        }

        internal sealed class UiSnapshot
        {
            internal CommandOwner Owner { get; init; }
            public bool BuildGuardOk { get; init; }
            public bool SessionKnown { get; init; }
            public bool IsOffline { get; init; }
            public bool HeroBound { get; init; }
            public int ActiveAllies { get; init; }
            public int MaxAllies { get; init; }
            public int ActivePets { get; init; }
            public bool EnemyBrawlEnabled { get; init; }
            public int ConvertedEnemyCount { get; init; }
            public string ActiveAllySummary { get; init; }
            public string ActivePetName { get; init; }
            public string LastStatus { get; init; }
        }

        private static readonly ConcurrentQueue<AlliesCommand> CommandQueue = new();
        private static readonly ConcurrentDictionary<ulong, byte> TrackedSet = new();
        private static readonly List<TrackedCompanion> ActiveAlliesList = new();
        private static readonly List<TrackedCompanion> ActivePetsList = new();
        // At the 30-frame cadence this budgets at most 512 existence checks per simulated second.
        private const int MaxConvertedEnemies = 256;
        private const int BrawlLogSamples = 3;
        private static int _brawlPruneLogs, _brawlCapLogs;
        private static readonly HashSet<ulong> ConvertedEnemySet = new();
        private static readonly List<EntityRef> BrawlCandidates = new();
        private static readonly BrawlIndex BrawlPositions = new(AlliesPolicy.DefaultEnemyBrawlAggroRange);
        private static readonly HashSet<ulong> PendingRemoval = new();
        private static int _cleanupDelay;
        private static Il2CppSystem.Collections.Generic.List<EntityRef> _entityScanBuffer;

        private static volatile bool _hasTrackedCompanions;
        private static volatile int _sessionState; // 0 = unknown, 1 = offline, 2 = online/unsafe
        private static volatile UiSnapshot _uiSnapshot = new UiSnapshot { LastStatus = "等待进入游戏世界..." };
        private static volatile string _lastStatus = "就绪";

        // Non-generic Quantum component indices resolved once per session via ComponentTypeId.
        private static int _componentIndicesResolved; // 0 = pending, 1 = ok, -1 = failed
        private static int _heroIdx = -1;
        private static int _teamIdx = -1;
        private static int _transformIdx = -1;
        private static int _navTrackerIdx = -1;
        private static int _pathFollowingIdx = -1;
        private static int _damageResolverIdx = -1;
        private static int _healthIdx = -1;
        private static int _npcIdx = -1;
        private static int _pawnIdx = -1;
        private static int _projectileIdx = -1;
        private static int _cascadeIdx = -1;
        private static int _healthAmountOffset = -1;
        private static bool _healthOffsetValid;

        private static int _lastBrawlScanFrame;
        private static int _lastFollowTickFrame;
        private static int _navRebindLogs;
        private static int _teleportLogs;
        private static int _serializationBlockLogs;

        internal static bool IsTrackedCompanion(ulong raw) => raw != 0 && TrackedSet.ContainsKey(raw);

        private static bool EnqueueCommand(CommandKind kind, string key = null, UiSnapshot snapshot = null)
        {
            var snap = snapshot ?? _uiSnapshot;
            lock (SessionGate)
            {
                if (!_enabled || !snap.Owner.Allows(new(_session, _heroRaw), snap.HeroBound, snap.IsOffline) || CommandQueue.Count >= 32)
                {
                    Write("request dropped kind=" + kind + " session=" + snap.Owner.Session + " current=" + _session + " depth=" + CommandQueue.Count);
                    return false;
                }
                CommandQueue.Enqueue(new AlliesCommand(kind, key, snap.Owner));
                return true;
            }
        }

        private static void DropRequests(string reason)
        {
            int count = 0;
            while (CommandQueue.TryDequeue(out _)) count++;
            if (count != 0) Write("requests dropped reason=" + reason + " session=" + _session + " count=" + count);
        }

        private static void SetStatus(string message)
        {
            _lastStatus = message;
            Write("status: " + message);
        }

        private static void ResetSimulationSession()
        {
            if (_stopping && (!TrackedSet.IsEmpty || ConvertedEnemySet.Count != 0))
                Write("cleanup world retired session=" + _session + " unconfirmedOwned=" + TrackedSet.Count + " unconfirmedConverted=" + ConvertedEnemySet.Count);
            ++_session;
            _worldReady = true;
            _sessionState = 0;
            _heroRaw = 0;
            _componentIndicesResolved = 0;
            _heroIdx = _teamIdx = _transformIdx = _navTrackerIdx = _pathFollowingIdx = _damageResolverIdx = _healthIdx = _npcIdx = _pawnIdx = _projectileIdx = _cascadeIdx = -1;
            _healthOffsetValid = false;
            _healthAmountOffset = -1;
            _entityScanBuffer = null;
            _damageBlockLogs = _areAlliesLogs = _cleanupDelay = 0;
            PendingRemoval.Clear();
            Faults.Reset();
            _hasTrackedCompanions = false;
            TrackedSet.Clear();
            ActiveAlliesList.Clear();
            ActivePetsList.Clear();
            ConvertedEnemySet.Clear();
            _brawlPruneLogs = _brawlCapLogs = 0;
            BrawlCandidates.Clear();
            BrawlPositions.Clear();
            _lastBrawlScanFrame = -30;
            _lastFollowTickFrame = 0;
            _navRebindLogs = 0;
            _teleportLogs = 0;
            _serializationBlockLogs = 0;
            DropRequests("new-session");
            _lastStatus = "世界已切换，待命";
            PublishUiSnapshot(false, false);
        }

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                lock (SessionGate)
                {
                    bool retired = _stopping && (!TrackedSet.IsEmpty || ConvertedEnemySet.Count != 0);
                    ResetSimulationSession();
                    FinishStopIfClean(retired);
                    Write("new simulation session=" + _session);
                }
            }
            catch (Exception e) { Error("new-session", e); }
        }

        // Prevent any plugin-spawned companion or pet from being serialized into world saves.
        private static void AfterDoesSupportSerialization(EntityRef __1, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (!__result || !IsTrackedCompanion(__1.Raw)) return;
                __result = false;
                if (Interlocked.Increment(ref _serializationBlockLogs) <= 20) Write("blocked serialization (DoesSupportSerialization) entity=" + __1.Raw);
            }
            catch (Exception e) { __result = false; Error("support-serialization", e); }
        }

        private static bool BeforePreSerialize(EntityRef __2, ref BaseEcsPersistentData __4, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            try
            {
                if (!IsTrackedCompanion(__2.Raw)) return true;
                __4 = null;
                __result = false;
                if (Interlocked.Increment(ref _serializationBlockLogs) <= 20) Write("blocked serialization (PreSerialize) entity=" + __2.Raw);
                return false;
            }
            catch (Exception e) { __4 = null; __result = false; Error("pre-serialize", e); return false; }
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                lock (SessionGate) TickVerified(__0);
            }
            catch (Exception e)
            {
                lock (SessionGate)
                {
                    _heroRaw = 0;
                    DropRequests("frame-error");
                    if (_uiSnapshot.HeroBound) PublishUiSnapshot(false, false);
                    Error("end-of-frame", e);
                }
            }
        }

        private static void TickVerified(Frame f)
        {
            if ((!_enabled && !_stopping) || !_worldReady) return;
            bool cleanup = _stopping || Faults.Disabled("end-of-frame");
            if (cleanup && TrackedSet.IsEmpty && ConvertedEnemySet.Count == 0) { FinishStopIfClean(); return; }
            if (cleanup && _cleanupDelay-- > 0) return;
            if (cleanup) _cleanupDelay = 59;
            if (f == null || !f.IsVerified) { DropRequests("unverified"); return; }
            bool? offline = f.Game?.IsOffline;
            _sessionState = offline.HasValue ? (offline.Value ? 1 : 2) : 0;
            bool writable = AlliesPolicy.ShouldAllowWriteOperations(_buildGuardPassed, offline);
            if (writable && cleanup)
            {
                foreach (ulong raw in TrackedSet.Keys) Retire(f, raw);
                RestoreConvertedEnemies(f);
                FinishStopIfClean();
                return;
            }
            if (writable && _componentIndicesResolved == 0) ResolveComponentIndices();
            var hero = writable && _componentIndicesResolved == 1 && !cleanup ? ResolveLocalHero(f) : default;
            _heroRaw = hero.Raw;
            bool dirty = _uiSnapshot.Owner != new CommandOwner(_session, hero.Raw) || _uiSnapshot.SessionKnown != offline.HasValue || _uiSnapshot.IsOffline != (offline == true);
            if (writable && PendingRemoval.Count > 0 && f.Number % 60 == 0) RetryRemoval(f);
            if (writable && hero.IsValid)
            {
                if (!CommandQueue.IsEmpty) { DrainCommands(f, hero); dirty = true; }
                if (_hasTrackedCompanions && !Faults.Disabled("follow"))
                    try { TickCompanions(f, hero); Faults.Success("follow"); } catch (Exception e) { Error("follow", e); }
                if (Faults.Disabled("brawl"))
                {
                    if (ConvertedEnemySet.Count > 0 && f.Number % 60 == 0) RestoreConvertedEnemies(f);
                }
                else if ((_enemyFriendlyFireEnabled || ConvertedEnemySet.Count > 0) && f.Number - _lastBrawlScanFrame >= 30)
                {
                    _lastBrawlScanFrame = f.Number;
                    try { TickEnemyBrawl(f, hero); Faults.Success("brawl"); } catch (Exception e) { Error("brawl", e); }
                }
            }
            else DropRequests("unsafe-or-no-hero");
            if (dirty || _uiSnapshot.ActiveAllies != ActiveAlliesList.Count || _uiSnapshot.ActivePets != ActivePetsList.Count ||
                _uiSnapshot.ConvertedEnemyCount != ConvertedEnemySet.Count || _uiSnapshot.LastStatus != _lastStatus || _uiSnapshot.MaxAllies != _maxAllies)
                PublishUiSnapshot(offline == true, hero.IsValid);
            Faults.Success("end-of-frame");
        }

        private static void ResolveComponentIndices()
        {
            try
            {
                _heroIdx = ComponentTypeId.GetComponentIndex("HeroComponent");
                _teamIdx = ComponentTypeId.GetComponentIndex("TeamComponent");
                _transformIdx = ComponentTypeId.GetComponentIndex("TransformComponent");
                _navTrackerIdx = ComponentTypeId.GetComponentIndex("NavMeshTrackerComponent");
                _pathFollowingIdx = ComponentTypeId.GetComponentIndex("PathFollowingComponent");
                _damageResolverIdx = ComponentTypeId.GetComponentIndex("DamageResolverComponent");
                _healthIdx = ComponentTypeId.GetComponentIndex("HealthComponent");
                _npcIdx = ComponentTypeId.GetComponentIndex("NpcComponent");
                _pawnIdx = ComponentTypeId.GetComponentIndex("PawnComponent");
                _projectileIdx = ComponentTypeId.GetComponentIndex("ProjectileComponent");
                _cascadeIdx = ComponentTypeId.GetComponentIndex("CascadeInstanceComponent");
                _healthAmountOffset = -1;
                _healthOffsetValid = false;
                try
                {
                    IntPtr healthClass = Il2CppInterop.Runtime.Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
                    IntPtr fAmount = healthClass != IntPtr.Zero
                        ? Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_amount")
                        : IntPtr.Zero;
                    if (fAmount != IntPtr.Zero)
                    {
                        int off = checked((int)Il2CppInterop.Runtime.IL2CPP.il2cpp_field_get_offset(fAmount)) - 2 * IntPtr.Size;
                        if (off == 0x10)
                        {
                            _healthAmountOffset = off;
                            _healthOffsetValid = true;
                        }
                        else
                        {
                            Write("health m_amount offset mismatch: got 0x" + off.ToString("X") + " (expected 0x10); disabling raw HP read");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Write("health m_amount offset resolve failed: " + ex.GetType().Name + ": " + ex.Message);
                }

                _componentIndicesResolved = (_heroIdx > 0 && _teamIdx > 0 && _transformIdx > 0) ? 1 : -1;
                Write(FormattableString.Invariant(
                    $"component indices hero={_heroIdx} team={_teamIdx} transform={_transformIdx} nav={_navTrackerIdx} path={_pathFollowingIdx} dmg={_damageResolverIdx} hp={_healthIdx} hpOffValid={_healthOffsetValid} npc={_npcIdx} pawn={_pawnIdx}"));
            }
            catch (Exception e)
            {
                _componentIndicesResolved = -1;
                Error("component-indices", e);
            }
        }

        private static EntityRef ResolveLocalHero(Frame f)
        {
            var hero = f.GetPlayerHero(0);
            return IsHeroEntity(f, hero) && EntityRefExtensions.ExistsAndNotPendingDestruction(hero, f) ? hero : default;
        }

        private static bool IsHeroEntity(Frame f, EntityRef entity)
        {
            if (!entity.IsValid) return false;
            if (_heroIdx > 0) return f.Has(entity, _heroIdx);
            return false;
        }

        private static unsafe TransformComponent* GetTransformPtr(Frame f, EntityRef entity)
        {
            if (!entity.IsValid || _transformIdx <= 0 || !f.Has(entity, _transformIdx)) return null;
            return (TransformComponent*)f.GetPointer(entity, _transformIdx);
        }

        private static unsafe bool IsEntityAlive(Frame f, EntityRef entity)
        {
            if (!entity.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(entity, f))
                return false;
            if (_healthOffsetValid && _healthIdx > 0 && f.Has(entity, _healthIdx))
            {
                byte* hp = (byte*)f.GetPointer(entity, _healthIdx);
                if (hp != null)
                {
                    long amountRaw = *(long*)(hp + _healthAmountOffset);
                    if (amountRaw <= 0) return false;
                }
            }
            return true;
        }

        private static void DrainCommands(Frame f, EntityRef hero)
        {
            int processed = 0;
            while (processed < 8 && CommandQueue.TryDequeue(out var cmd))
            {
                processed++;
                if (!cmd.Owner.Allows(new(_session, hero.Raw), f.IsVerified, f.Game?.IsOffline == true))
                {
                    Write("request dropped kind=" + cmd.Kind + " issued=" + cmd.Owner + " current=" + new CommandOwner(_session, hero.Raw));
                    continue;
                }
                string stage = CommandStages[(int)cmd.Kind];
                if (Faults.Disabled(stage)) { Write("request dropped DISABLED " + stage); continue; }
                try
                {
                    ExecuteCommand(f, hero, cmd);
                    Faults.Success(stage);
                }
                catch (Exception e) { Error(stage, e); }
            }
        }

        private static readonly string[] CommandStages = Enum.GetNames<CommandKind>();

        private static void ExecuteCommand(Frame f, EntityRef hero, AlliesCommand cmd)
        {
                switch (cmd.Kind)
                {
                    case CommandKind.SpawnAlly:
                        HandleSpawnAlly(f, hero, cmd.Key);
                        break;
                    case CommandKind.DismissAllAllies:
                        HandleDismissList(f, ActiveAlliesList, "已解散全部佣兵");
                        break;
                    case CommandKind.RecallSquad:
                        HandleRecallAll(f, hero);
                        break;
                    case CommandKind.SpawnPet:
                        HandleSpawnPet(f, hero, cmd.Key);
                        break;
                    case CommandKind.DismissPets:
                        HandleDismissList(f, ActivePetsList, "已解散随行宠物");
                        break;
                    case CommandKind.ApplyPetBuff:
                        HandleApplyPetBuff(f, hero);
                        break;
                    case CommandKind.SetEnemyBrawl:
                        _settings = _settings with { Brawl = !_enemyFriendlyFireEnabled };
                        Interlocked.Exchange(ref _prefsDirty, 1);
                        if (!_enemyFriendlyFireEnabled) RestoreConvertedEnemies(f);
                        SetStatus(_enemyFriendlyFireEnabled ? "怪群互殴已开启（单机实验）" : "怪群互殴已关闭，待恢复=" + ConvertedEnemySet.Count);
                        break;
                }
        }

        private static unsafe void HandleSpawnAlly(Frame f, EntityRef hero, string key)
        {
            PruneDead(f, ActiveAlliesList);
            if (!AlliesPolicy.TryFindAllyByKey(key, out var def))
            {
                SetStatus("未知佣兵键: " + key);
                return;
            }

            if (!AlliesPolicy.CanSpawnMore(ActiveAlliesList.Count, _maxAllies))
            {
                SetStatus("佣兵已达上限 (" + ActiveAlliesList.Count + "/" + _maxAllies + ")，请先解散或提高上限");
                return;
            }

            var heroTransform = GetTransformPtr(f, hero);
            if (heroTransform == null)
            {
                SetStatus("无法读取主角坐标");
                return;
            }

            int slotIndex = ActiveAlliesList.Count;
            int totalSlots = Math.Max(1, ActiveAlliesList.Count + 1);
            FPVector3 spawnPos = ComputeSafeSlotPosition(f, heroTransform, slotIndex, totalSlots, _formationRadius, isPet: false);
            EntityRef spawned = SpawnNpcInternal(f, hero, def.NpcGuid, spawnPos, heroTransform->Rotation, invincible: false);
            if (!spawned.IsValid)
            {
                SetStatus("召唤失败: " + def.DisplayName);
                return;
            }

            ActiveAlliesList.Add(new TrackedCompanion
            {
                EntityRaw = spawned.Raw,
                Key = def.Key,
                DisplayName = def.DisplayName,
                NpcGuid = def.NpcGuid,
                IsPet = false,
            });
            SetStatus("已召唤 " + def.DisplayName + " (" + ActiveAlliesList.Count + "/" + _maxAllies + ")");
        }

        private static unsafe void HandleSpawnPet(Frame f, EntityRef hero, string key)
        {
            PruneDead(f, ActivePetsList);
            if (!AlliesPolicy.TryFindPetByKey(key, out var def))
            { SetStatus("未知犬种: " + key); return; }
            if (!AlliesPolicy.CanSpawnMorePets(ActivePetsList.Count, _maxPets))
            { SetStatus("请先解散当前宠物并等待销毁确认"); return; }

            var heroTransform = GetTransformPtr(f, hero);
            if (heroTransform == null)
            {
                SetStatus("无法读取主角坐标");
                return;
            }

            FPVector3 spawnPos = ComputeSafeSlotPosition(f, heroTransform, 0, 1, AlliesPolicy.DefaultPetFormationRadius, isPet: true);
            EntityRef spawned = SpawnNpcInternal(f, hero, def.NpcGuid, spawnPos, heroTransform->Rotation, invincible: true);
            if (!spawned.IsValid)
            {
                SetStatus("宠物召唤失败: " + def.DisplayName);
                return;
            }

            ActivePetsList.Add(new TrackedCompanion
            {
                EntityRaw = spawned.Raw,
                Key = def.Key,
                DisplayName = def.DisplayName,
                NpcGuid = def.NpcGuid,
                IsPet = true,
            });
            SetStatus("已召唤随行宠物 " + def.DisplayName);
        }

        private static unsafe EntityRef SpawnNpcInternal(Frame f, EntityRef hero, long npcGuid, FPVector3 position, FP rotation, bool invincible)
        {
            if (!_damageProtectionActive || PendingRemoval.Count > 0)
            {
                Write("spawn rejected protection=" + _damageProtectionActive + " pendingRemoval=" + PendingRemoval.Count);
                return default;
            }
            EntityRef integrationGroup = StreamingAPI.FindScopeEntityForChunkContainingEntity(f, hero);
            if (!Live(f, integrationGroup)) integrationGroup = IntegrationAPI.GetRootIntegrationGroup(f);
            if (!Live(f, integrationGroup) || !HasSpawnPrototype(f, npcGuid))
            {
                Write("spawn rejected session=" + _session + " npc=" + npcGuid + " scope=" + integrationGroup.Raw);
                return default;
            }
            var npcRef = new AssetRefNpcData { Id = new AssetGuid { Value = npcGuid } };
            EntityRef entity = SpawningAPI.SpawnEntity(f, npcRef, position, rotation, integrationGroup, EnemyDifficulty.Normal);
            if (!entity.IsValid) return default;

            TrackedSet[entity.Raw] = invincible ? (byte)2 : (byte)1;
            _hasTrackedCompanions = true;
            try
            {
                var team = Live(f, entity) && f.Has(entity, _teamIdx) ? (TeamComponent*)f.GetPointer(entity, _teamIdx) : null;
                if (team == null) throw new InvalidOperationException("missing companion team");
                team->Data = new AssetRefTeamData { Id = new AssetGuid { Value = AlliesPolicy.TeamDataPlayersNoFF } };
                EnsureNavDynamicSearch(f, entity);
                if (invincible)
                {
                    var dmg = _damageResolverIdx > 0 && f.Has(entity, _damageResolverIdx) ? (DamageResolverComponent*)f.GetPointer(entity, _damageResolverIdx) : null;
                    if (dmg == null) throw new InvalidOperationException("missing pet damage resolver");
                    dmg->IgnoreDamage.Value = 1;
                }
                var t = GetTransformPtr(f, entity);
                if (t == null) throw new InvalidOperationException("missing companion transform");
                t->SetHasDiscontinuousMovement();
                Write("spawned npc=" + npcGuid + " entity=" + entity.Raw + " scope=" + integrationGroup.Raw);
                return entity;
            }
            catch
            {
                Retire(f, entity.Raw);
                throw;
            }
        }

        private static void HandleDismissList(Frame f, List<TrackedCompanion> list, string statusMessage)
        {
            for (int i = list.Count - 1; i >= 0; i--) Retire(f, list[i].EntityRaw);
            if (statusMessage != null) SetStatus(list.Count == 0 ? statusMessage : "解散待确认 remaining=" + list.Count);
        }

        private static bool HasSpawnPrototype(Frame f, long id)
        {
            var storage = f.InstanceDataStorage;
            var npcs = storage?.m_storageNpcData;
            var hosts = storage?.m_storageEntityData;
            if (npcs?.m_lookup == null || npcs.m_storage == null || hosts?.m_lookup == null || hosts.m_storage == null ||
                !npcs.m_lookup.TryGetValue(id, out int i) || i <= 0 || i > npcs.m_storage.Count) return false;
            var npc = npcs.m_storage[i - 1];
            if (npc == null || npc.Guid.Value != id) return false;
            long host = npc.EntityDataAssetRef.Id.Value;
            return host != 0 && hosts.m_lookup.TryGetValue(host, out int j) && j > 0 && j <= hosts.m_storage.Count &&
                hosts.m_storage[j - 1]?.Guid.Value == host;
        }

        private static bool Live(Frame f, EntityRef entity) => entity.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(entity, f);

        private static bool Retire(Frame f, ulong raw)
        {
            PendingRemoval.Add(raw);
            try
            {
                var entity = new EntityRef { Raw = raw };
                if (Live(f, entity)) f.Destroy(entity);
                if (f.Exists(entity)) return false; // Pending is not gone; keep both save guards.
                ActiveAlliesList.RemoveAll(a => a.EntityRaw == raw);
                ActivePetsList.RemoveAll(a => a.EntityRaw == raw);
                PendingRemoval.Remove(raw);
                TrackedSet.TryRemove(raw, out _);
                _hasTrackedCompanions = !TrackedSet.IsEmpty;
                Faults.Success("dismiss-destroy");
                return true;
            }
            catch (Exception e) { Error("dismiss-destroy", e); return false; }
        }

        private static void RetryRemoval(Frame f)
        {
            foreach (ulong raw in new List<ulong>(PendingRemoval)) Retire(f, raw);
        }

        private static unsafe void HandleRecallAll(Frame f, EntityRef hero)
        {
            var heroTransform = GetTransformPtr(f, hero);
            if (heroTransform == null) return;
            PruneDead(f, ActiveAlliesList);
            PruneDead(f, ActivePetsList);

            int moved = 0;
            for (int i = 0; i < ActiveAlliesList.Count; i++)
            {
                var entity = new EntityRef { Raw = ActiveAlliesList[i].EntityRaw };
                if (PendingRemoval.Contains(entity.Raw)) continue;
                var target = ComputeSafeSlotPosition(f, heroTransform, i, ActiveAlliesList.Count, _formationRadius, isPet: false);
                if (TeleportEntitySafe(f, entity, target)) moved++;
            }
            for (int i = 0; i < ActivePetsList.Count; i++)
            {
                var entity = new EntityRef { Raw = ActivePetsList[i].EntityRaw };
                if (PendingRemoval.Contains(entity.Raw)) continue;
                var target = ComputeSafeSlotPosition(f, heroTransform, i, ActivePetsList.Count, AlliesPolicy.DefaultPetFormationRadius, isPet: true);
                if (TeleportEntitySafe(f, entity, target)) moved++;
            }
            SetStatus("已召回随行单位 (" + moved + ")");
        }

        private static unsafe void HandleApplyPetBuff(Frame f, EntityRef hero)
        {
            var modRef = new AssetRefModifierData { Id = new AssetGuid { Value = AlliesPolicy.PetDogStatusModifierA } };
            PayloadProxyGroup proxy = default;
            proxy.RegisterProxy(f, hero);
            var instance = ModifierSystem.AddModifier(f, hero, default, modRef, proxy, ScalingMeta.Default);
            if (instance != null)
                SetStatus("已施加官方撸狗增益 (" + AlliesPolicy.PetDogBuffDurationSeconds + "s)");
            else
                SetStatus("已请求撸狗增益（未返回新实例，可能已生效）");
        }

        private static unsafe void TickCompanions(Frame f, EntityRef hero)
        {
            PruneDead(f, ActiveAlliesList);
            PruneDead(f, ActivePetsList);
            if (!_hasTrackedCompanions) return;

            var heroTransform = GetTransformPtr(f, hero);
            if (heroTransform == null) return;

            bool runPathCheck = f.Number - _lastFollowTickFrame >= 15;
            if (runPathCheck) _lastFollowTickFrame = f.Number;

            TickCompanionList(f, heroTransform, ActiveAlliesList, isPetList: false, runPathCheck);
            TickCompanionList(f, heroTransform, ActivePetsList, isPetList: true, runPathCheck);
        }

        private static unsafe void TickCompanionList(Frame f, TransformComponent* heroTransform, List<TrackedCompanion> list, bool isPetList, bool runPathCheck)
        {
            int count = list.Count;
            double teleportDistSq = (double)_teleportDistance * _teleportDistance;
            double followStartSq = (double)AlliesPolicy.DefaultFollowStartDistance * AlliesPolicy.DefaultFollowStartDistance;
            float radius = isPetList ? AlliesPolicy.DefaultPetFormationRadius : _formationRadius;

            for (int i = 0; i < count; i++)
            {
                var item = list[i];
                var entity = new EntityRef { Raw = item.EntityRaw };
                if (PendingRemoval.Contains(item.EntityRaw)) continue;
                EnsureNavDynamicSearch(f, entity);

                var compTransform = GetTransformPtr(f, entity);
                if (compTransform == null) continue;

                var hPos = heroTransform->RawPosition;
                var cPos = compTransform->RawPosition;
                double dx = (hPos.X.RawValue - cPos.X.RawValue) / 65536.0;
                double dy = (hPos.Y.RawValue - cPos.Y.RawValue) / 65536.0;
                double dz = (hPos.Z.RawValue - cPos.Z.RawValue) / 65536.0;
                double distSq3D = dx * dx + dy * dy + dz * dz;

                if (distSq3D > teleportDistSq)
                {
                    var landing = ComputeSafeSlotPosition(f, heroTransform, i, count, radius, isPetList);
                    if (TeleportEntitySafe(f, entity, landing) && Interlocked.Increment(ref _teleportLogs) <= 80)
                        Write("safe-teleport " + item.Key + " entity=" + entity.Raw + " dist=" + Math.Sqrt(distSq3D).ToString("0.0", CultureInfo.InvariantCulture));
                    continue;
                }

                if (!runPathCheck) continue;

                // Combat allies fight freely while holding a valid attack target; pets always follow.
                if (!isPetList && HasActiveCombatTarget(f, entity)) continue;

                var slotPos = ComputeSafeSlotPosition(f, heroTransform, i, count, radius, isPetList);
                double sdx = (slotPos.X.RawValue - cPos.X.RawValue) / 65536.0;
                double sdz = (slotPos.Z.RawValue - cPos.Z.RawValue) / 65536.0;
                if (sdx * sdx + sdz * sdz < followStartSq) continue;

                TrySubmitFollowPath(f, entity, slotPos);
                item.LastPathFrame = f.Number;
            }
        }

        private static unsafe bool HasActiveCombatTarget(Frame f, EntityRef entity)
        {
            AiControllerComponent* ai = null;
            if (!AiUtils.TryGetAiControllerComponentFromPawn(f, entity, out ai) || ai == null)
                return false;
            return ai->HasAttackTarget(f);
        }

        private static unsafe void TrySubmitFollowPath(Frame f, EntityRef entity, FPVector3 destination)
        {
            if (_pathFollowingIdx <= 0) return;
            EntityRef pathOwner = entity;
            if (!f.Has(pathOwner, _pathFollowingIdx) && _pawnIdx > 0 && f.Has(entity, _pawnIdx))
            {
                var pawn = (PawnComponent*)f.GetPointer(entity, _pawnIdx);
                if (pawn != null && pawn->ControllerRef.IsValid && f.Has(pawn->ControllerRef, _pathFollowingIdx))
                    pathOwner = pawn->ControllerRef;
            }

            if (!f.Has(pathOwner, _pathFollowingIdx)) return;
            var pathComp = (PathFollowingComponent*)f.GetPointer(pathOwner, _pathFollowingIdx);
            if (pathComp == null) return;

            var req = new PathFollowingRequest(destination);
            req.SqrAcceptanceRadius = new FP { RawValue = (long)(AlliesPolicy.DefaultFollowStopDistance * AlliesPolicy.DefaultFollowStopDistance * 65536.0) };
            pathComp->SubmitRequest(f, ref req);
        }

        private static unsafe bool TeleportEntitySafe(Frame f, EntityRef entity, FPVector3 targetPos)
        {
            var t = GetTransformPtr(f, entity);
            if (t == null) return false;
            t->RawPosition = targetPos;
            t->SetHasDiscontinuousMovement();
            EnsureNavDynamicSearch(f, entity);
            return true;
        }

        private static unsafe void EnsureNavDynamicSearch(Frame f, EntityRef entity)
        {
            if (_navTrackerIdx <= 0 || !f.Has(entity, _navTrackerIdx)) return;
            var tracker = (NavMeshTrackerComponent*)f.GetPointer(entity, _navTrackerIdx);
            if (tracker == null || tracker->NavMeshDynamicSearch.Value != 0) return;
            tracker->NavMeshDynamicSearch.Value = 1;
            if (Interlocked.Increment(ref _navRebindLogs) <= 50)
                Write("enabled NavMeshDynamicSearch entity=" + entity.Raw);
        }

        private static unsafe FPVector3 ComputeSafeSlotPosition(Frame f, TransformComponent* heroTransform, int slotIndex, int totalSlots, float radius, bool isPet)
        {
            FPVector3 heroPos = heroTransform->RawPosition;
            double heroYawRad = heroTransform->Rotation.RawValue / 65536.0;
            var (ox, oz) = isPet
                ? AlliesPolicy.ComputePetOffset(radius, heroYawRad)
                : AlliesPolicy.ComputeFormationOffset(slotIndex, totalSlots, radius, heroYawRad);

            FPVector3 candidate = heroPos;
            candidate.X.RawValue += (long)Math.Round(ox * 65536.0);
            candidate.Z.RawValue += (long)Math.Round(oz * 65536.0);

            // Project onto simulation collision floor so companions never spawn or teleport beneath terrain.
            FPVector3 probe = candidate;
            probe.Y.RawValue = heroPos.Y.RawValue + AlliesPolicy.FloorProbeAboveHeroRaw;
            var probeDist = new FP { RawValue = AlliesPolicy.FloorProbeDistanceRaw };
            if (Physics.TryProjectToFloor(f, probe, probeDist, out FPVector3 projected) &&
                AlliesPolicy.IsSafeLandingHeight(projected.Y.RawValue, heroPos.Y.RawValue))
                return projected;

            FPVector3 heroProbe = heroPos;
            heroProbe.Y.RawValue = heroPos.Y.RawValue + AlliesPolicy.FloorProbeAboveHeroRaw;
            if (Physics.TryProjectToFloor(f, heroProbe, probeDist, out FPVector3 heroFloor) &&
                AlliesPolicy.IsSafeLandingHeight(heroFloor.Y.RawValue, heroPos.Y.RawValue))
                return heroFloor;

            return heroPos;
        }

        private static void PruneDead(Frame f, List<TrackedCompanion> list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var entity = new EntityRef { Raw = list[i].EntityRaw };
                if (!PendingRemoval.Contains(entity.Raw) && !IsEntityAlive(f, entity)) Retire(f, entity.Raw);
            }
        }

        // Module C: Experimental enemy-vs-enemy friendly-fire brawl using official teamDataEnemiesFriendlyFire.
        private static unsafe void TickEnemyBrawl(Frame f, EntityRef hero)
        {
            if (!_enemyFriendlyFireEnabled)
            {
                if (ConvertedEnemySet.Count > 0) RestoreConvertedEnemies(f);
                return;
            }

            int removed = ConvertedEnemySet.RemoveWhere(raw => !f.Exists(new EntityRef { Raw = raw }));
            if (removed > 0 && _brawlPruneLogs < BrawlLogSamples)
            {
                _brawlPruneLogs++;
                Write($"brawl prune session={_session} removed={removed} retained={ConvertedEnemySet.Count} cap={MaxConvertedEnemies}");
            }
            if (_teamIdx <= 0 || _npcIdx <= 0) return;
            var heroTransform = GetTransformPtr(f, hero);
            if (heroTransform == null) return;

            _entityScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
            _entityScanBuffer.Clear();
            f.GetAllEntityRefs(_entityScanBuffer);

            BrawlCandidates.Clear();
            BrawlPositions.Clear();
            double radiusSq = (double)AlliesPolicy.DefaultEnemyBrawlRadius * AlliesPolicy.DefaultEnemyBrawlRadius;
            var hPos = heroTransform->RawPosition;

            int deferred = 0;
            int total = _entityScanBuffer.Count;
            for (int i = 0; i < total; i++)
            {
                var entity = _entityScanBuffer[i];
                if (!entity.IsValid || !f.Has(entity, _npcIdx) || !f.Has(entity, _teamIdx)) continue;
                if (IsHeroEntity(f, entity) || IsTrackedCompanion(entity.Raw)) continue;
                if (!IsEntityAlive(f, entity)) continue;

                var t = GetTransformPtr(f, entity);
                if (t == null) continue;
                double dx = (hPos.X.RawValue - t->RawPosition.X.RawValue) / 65536.0;
                double dz = (hPos.Z.RawValue - t->RawPosition.Z.RawValue) / 65536.0;
                if (dx * dx + dz * dz > radiusSq) continue;

                var team = (TeamComponent*)f.GetPointer(entity, _teamIdx);
                if (team == null) continue;
                long teamGuid = team->Data.Id.Value;

                if (AlliesPolicy.ShouldConvertEnemyToFriendlyFire(true, true, false, false, teamGuid))
                {
                    if (ConvertedEnemySet.Count >= MaxConvertedEnemies && !ConvertedEnemySet.Contains(entity.Raw))
                    {
                        deferred++;
                        continue;
                    }
                    ConvertedEnemySet.Add(entity.Raw);
                    team->Data = new AssetRefTeamData { Id = new AssetGuid { Value = AlliesPolicy.TeamDataEnemiesFriendlyFire } };
                }

                if (team->Data.Id.Value == AlliesPolicy.TeamDataEnemiesFriendlyFire)
                {
                    BrawlCandidates.Add(entity);
                    BrawlPositions.Add(dx, dz);
                }
            }

            if (ConvertedEnemySet.Count == MaxConvertedEnemies && _brawlCapLogs < BrawlLogSamples)
            {
                _brawlCapLogs++;
                Write($"brawl cap session={_session} tracked={ConvertedEnemySet.Count} cap={MaxConvertedEnemies} deferred={deferred}");
            }

            // Nudge idle brawl-enabled enemies within range to pick a neighboring enemy target.
            for (int i = 0; i < BrawlCandidates.Count; i++)
            {
                var a = BrawlCandidates[i];
                AiControllerComponent* ai = null;
                if (!AiUtils.TryGetAiControllerComponentFromPawn(f, a, out ai) || ai == null || ai->HasAttackTarget(f))
                    continue;

                int nearest = BrawlPositions.Nearest(i);
                if (nearest >= 0) ai->SetAttackTarget(f, BrawlCandidates[nearest]);
            }
        }

        private static unsafe void RestoreConvertedEnemies(Frame f)
        {
            if (_teamIdx <= 0 || ConvertedEnemySet.Count == 0) return;
            foreach (ulong raw in new List<ulong>(ConvertedEnemySet))
            {
                try
                {
                    var entity = new EntityRef { Raw = raw };
                    if (!f.Exists(entity)) { ConvertedEnemySet.Remove(raw); continue; }
                    if (!Live(f, entity) || !f.Has(entity, _teamIdx)) continue;
                    var team = (TeamComponent*)f.GetPointer(entity, _teamIdx);
                    if (team == null) continue;
                    if (AlliesPolicy.ShouldRestoreEnemyFromFriendlyFire(false, true, team->Data.Id.Value))
                        team->Data = new AssetRefTeamData { Id = new AssetGuid { Value = AlliesPolicy.TeamDataEnemies } };
                    if (team->Data.Id.Value != AlliesPolicy.TeamDataEnemiesFriendlyFire) ConvertedEnemySet.Remove(raw);
                    Faults.Success("restore-team");
                }
                catch (Exception e) { Error("restore-team", e); }
            }
        }

        private static void PublishUiSnapshot(bool isOffline, bool heroBound)
        {
            string allySummary = ActiveAlliesList.Count == 0
                ? "无"
                : string.Join("、", ActiveAlliesList.ConvertAll(a => a.DisplayName));
            string petName = ActivePetsList.Count == 0 ? "无" : ActivePetsList[0].DisplayName;

            _uiSnapshot = new UiSnapshot
            {
                Owner = new(_session, heroBound ? _heroRaw : 0),
                BuildGuardOk = _buildGuardPassed,
                SessionKnown = _sessionState != 0,
                IsOffline = isOffline,
                HeroBound = heroBound,
                ActiveAllies = ActiveAlliesList.Count,
                MaxAllies = _maxAllies,
                ActivePets = ActivePetsList.Count,
                EnemyBrawlEnabled = _enemyFriendlyFireEnabled,
                ConvertedEnemyCount = ConvertedEnemySet.Count,
                ActiveAllySummary = allySummary,
                ActivePetName = petName,
                LastStatus = _lastStatus,
            };
        }
    }
}
