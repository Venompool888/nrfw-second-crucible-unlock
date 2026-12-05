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
            TriggerPetInteraction,
            SpawnSanta,
            DismissSanta,
            SetEnemyBrawl,
        }

        private readonly struct AlliesCommand
        {
            public readonly CommandKind Kind;
            public readonly string Key;
            public readonly bool Flag;

            public AlliesCommand(CommandKind kind, string key = null, bool flag = false)
            {
                Kind = kind;
                Key = key;
                Flag = flag;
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
            public bool BuildGuardOk;
            public bool SessionKnown;
            public bool IsOffline;
            public bool HeroBound;
            public int ActiveAllies;
            public int MaxAllies;
            public int ActivePets;
            public int ActiveSantaCount;
            public bool EnemyBrawlEnabled;
            public int ConvertedEnemyCount;
            public string ActiveAllySummary;
            public string ActivePetName;
            public string LastStatus;
        }

        private static readonly ConcurrentQueue<AlliesCommand> CommandQueue = new();
        private static readonly ConcurrentDictionary<ulong, byte> TrackedSet = new();
        private static readonly List<TrackedCompanion> ActiveAlliesList = new();
        private static readonly List<TrackedCompanion> ActivePetsList = new();
        private static readonly List<TrackedCompanion> ActiveSantaList = new();
        private static readonly HashSet<ulong> ConvertedEnemySet = new();
        private static readonly List<EntityRef> BrawlCandidates = new();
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
        private static int _actionIdx = -1;
        private static int _healthAmountOffset = -1;
        private static bool _healthOffsetValid;

        private static int _lastBrawlScanFrame;
        private static int _lastFollowTickFrame;
        private static int _navRebindLogs;
        private static int _teleportLogs;
        private static int _serializationBlockLogs;

        internal static bool IsTrackedCompanion(ulong raw) => raw != 0 && TrackedSet.ContainsKey(raw);

        private static bool HasAnyTrackedCompanions() =>
            ActiveAlliesList.Count > 0 || ActivePetsList.Count > 0 || ActiveSantaList.Count > 0;

        private static void EnqueueCommand(CommandKind kind, string key = null, bool flag = false)
            => CommandQueue.Enqueue(new AlliesCommand(kind, key, flag));

        private static void SetStatus(string message)
        {
            _lastStatus = message;
            Write("status: " + message);
        }

        private static void ResetSimulationSession()
        {
            _sessionState = 0;
            _hasTrackedCompanions = false;
            TrackedSet.Clear();
            ActiveAlliesList.Clear();
            ActivePetsList.Clear();
            ActiveSantaList.Clear();
            ConvertedEnemySet.Clear();
            BrawlCandidates.Clear();
            _lastBrawlScanFrame = 0;
            _lastFollowTickFrame = 0;
            _navRebindLogs = 0;
            _teleportLogs = 0;
            _serializationBlockLogs = 0;
            while (CommandQueue.TryDequeue(out _)) { }
            _lastStatus = "世界已切换，待命";
            PublishUiSnapshot(false, false);
        }

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (!_enabled || __result == null) return;
            ResetSimulationSession();
            Write("new simulation session started; total systems=" + __result.Length);
        }

        // Prevent any plugin-spawned companion or pet from being serialized into world saves.
        private static void AfterDoesSupportSerialization(EntityRef __1, ref bool __result)
        {
            if (!__result || !_hasTrackedCompanions) return;
            if (!IsTrackedCompanion(__1.Raw)) return;
            __result = false;
            if (Interlocked.Increment(ref _serializationBlockLogs) <= 20)
                Write("blocked serialization (DoesSupportSerialization) entity=" + __1.Raw);
        }

        private static bool BeforePreSerialize(EntityRef __2, ref BaseEcsPersistentData __4, ref bool __result)
        {
            if (!_hasTrackedCompanions || !IsTrackedCompanion(__2.Raw))
                return true;
            __4 = null;
            __result = false;
            if (Interlocked.Increment(ref _serializationBlockLogs) <= 20)
                Write("blocked serialization (PreSerialize) entity=" + __2.Raw);
            return false;
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (!_enabled || __0 == null || !__0.IsVerified) return;
            try
            {
                if (_componentIndicesResolved == 0) ResolveComponentIndices();

                bool? offline = DetectOfflineSession(__0);
                bool canWrite = AlliesPolicy.ShouldAllowWriteOperations(_buildGuardPassed, offline);
                EntityRef hero = ResolveLocalHero(__0);

                if (canWrite && hero.IsValid)
                {
                    DrainCommands(__0, hero);
                    if (_hasTrackedCompanions)
                        TickCompanions(__0, hero);
                    TickEnemyBrawl(__0, hero);
                }
                else
                {
                    // Drain queued commands with clear feedback when in online/unsafe mode.
                    while (CommandQueue.TryDequeue(out _))
                        SetStatus(!_buildGuardPassed
                            ? "版本门控未通过，已禁用写入"
                            : "联机/非离线会话：安全模式已禁用写入");
                }

                if ((__0.Number & 7) == 0)
                    PublishUiSnapshot(offline == true, hero.IsValid);
            }
            catch (Exception e)
            {
                Error("end-of-frame", e);
            }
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
                _actionIdx = ComponentTypeId.GetComponentIndex("ActionComponent");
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

                _componentIndicesResolved = (_teamIdx > 0 && _transformIdx > 0) ? 1 : -1;
                Write(FormattableString.Invariant(
                    $"component indices hero={_heroIdx} team={_teamIdx} transform={_transformIdx} nav={_navTrackerIdx} path={_pathFollowingIdx} dmg={_damageResolverIdx} hp={_healthIdx} hpOffValid={_healthOffsetValid} npc={_npcIdx} pawn={_pawnIdx}"));
            }
            catch (Exception e)
            {
                _componentIndicesResolved = -1;
                Error("component-indices", e);
            }
        }

        private static bool? DetectOfflineSession(Frame f)
        {
            int state = _sessionState;
            if (state != 0) return state == 1;

            bool? offline = null;
            try
            {
                var game = f.Game;
                if (game != null) offline = game.IsOffline;
            }
            catch (Exception) { }

            if (offline == null)
            {
                try { offline = f.IsAuthoritativeVerified; }
                catch (Exception) { }
            }

            if (offline.HasValue)
            {
                _sessionState = offline.Value ? 1 : 2;
                Write("session safety offline=" + offline.Value + " frame=" + f.Number + " version=" + AlliesPolicy.Version);
            }

            return offline;
        }

        private static EntityRef ResolveLocalHero(Frame f)
        {
            ulong raw = unchecked((ulong)Interlocked.Read(ref _heroRaw));
            if (raw != 0)
            {
                var bound = new EntityRef { Raw = raw };
                if (bound.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(bound, f))
                    return bound;
            }

            try
            {
                var first = f.GetPlayerHero(0);
                if (first.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(first, f))
                    return first;
            }
            catch (Exception) { }

            return default;
        }

        private static bool IsHeroEntity(Frame f, EntityRef entity)
        {
            if (!entity.IsValid) return false;
            if (_heroIdx > 0) return f.Has(entity, _heroIdx);
            return entity.Raw == unchecked((ulong)Interlocked.Read(ref _heroRaw));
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
                    case CommandKind.TriggerPetInteraction:
                        HandleTriggerPetInteraction(f, cmd.Key);
                        break;
                    case CommandKind.SpawnSanta:
                        HandleSpawnSanta(f, hero);
                        break;
                    case CommandKind.DismissSanta:
                        HandleDismissList(f, ActiveSantaList, "已遣散隐藏 NPC：圣诞老人");
                        break;
                    case CommandKind.SetEnemyBrawl:
                        _enemyFriendlyFireEnabled = cmd.Flag;
                        if (_enemyFriendlyFireEntry != null)
                        {
                            _enemyFriendlyFireEntry.Value = cmd.Flag;
                            Interlocked.Exchange(ref _prefsDirty, 1);
                        }
                        if (!cmd.Flag) RestoreConvertedEnemies(f);
                        SetStatus(cmd.Flag ? "怪群互殴已开启（单机实验）" : "怪群互殴已关闭并恢复敌方阵营");
                        break;
                }
            }
            PublishUiSnapshot(true, hero.IsValid);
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
            EntityRef spawned = SpawnNpcInternal(f, def.NpcGuid, spawnPos, heroTransform->Rotation, invincible: false);
            if (!spawned.IsValid)
            {
                SetStatus("召唤失败: " + def.DisplayName);
                return;
            }

            TrackedSet[spawned.Raw] = 1;
            _hasTrackedCompanions = true;
            ActiveAlliesList.Add(new TrackedCompanion
            {
                EntityRaw = spawned.Raw,
                Key = def.Key,
                DisplayName = def.DisplayName,
                NpcGuid = def.NpcGuid,
                IsPet = false,
                LastPathFrame = f.Number,
            });
            SetStatus("已召唤 " + def.DisplayName + " (" + ActiveAlliesList.Count + "/" + _maxAllies + ")");
        }

        private static unsafe void HandleSpawnPet(Frame f, EntityRef hero, string key)
        {
            PruneDead(f, ActivePetsList);
            if (!AlliesPolicy.TryFindPetByKey(key, out var def))
                def = AlliesPolicy.PetDogs[0];

            // Replace existing pet cleanly when already at pet cap so switching dog breeds is one click.
            if (!AlliesPolicy.CanSpawnMorePets(ActivePetsList.Count, _maxPets))
                HandleDismissList(f, ActivePetsList, null);

            var heroTransform = GetTransformPtr(f, hero);
            if (heroTransform == null)
            {
                SetStatus("无法读取主角坐标");
                return;
            }

            FPVector3 spawnPos = ComputeSafeSlotPosition(f, heroTransform, 0, 1, AlliesPolicy.DefaultPetFormationRadius, isPet: true);
            EntityRef spawned = SpawnNpcInternal(f, def.NpcGuid, spawnPos, heroTransform->Rotation, invincible: true);
            if (!spawned.IsValid)
            {
                SetStatus("宠物召唤失败: " + def.DisplayName);
                return;
            }

            TrackedSet[spawned.Raw] = 2;
            _hasTrackedCompanions = true;
            ActivePetsList.Add(new TrackedCompanion
            {
                EntityRaw = spawned.Raw,
                Key = def.Key,
                DisplayName = def.DisplayName,
                NpcGuid = def.NpcGuid,
                IsPet = true,
                LastPathFrame = f.Number,
            });
            SetStatus("已召唤随行宠物 " + def.DisplayName);
        }

        private static unsafe EntityRef SpawnNpcInternal(Frame f, long npcGuid, FPVector3 position, FP rotation, bool invincible)
        {
            EntityRef integrationGroup = IntegrationAPI.GetRootIntegrationGroup(f);
            var npcRef = new AssetRefNpcData { Id = new AssetGuid { Value = npcGuid } };
            EntityRef entity = SpawningAPI.SpawnEntity(f, npcRef, position, rotation, integrationGroup, EnemyDifficulty.Normal);
            if (!entity.IsValid) return default;

            // Unify team to teamDataPlayersNoFF (1448319240138723968) to disable team friendly fire natively.
            if (_teamIdx > 0 && f.Has(entity, _teamIdx))
            {
                var team = (TeamComponent*)f.GetPointer(entity, _teamIdx);
                if (team != null)
                    team->Data = new AssetRefTeamData { Id = new AssetGuid { Value = AlliesPolicy.TeamDataPlayersNoFF } };
            }

            // Enable dynamic navmesh search so companions keep walking after changing regions.
            EnsureNavDynamicSearch(f, entity);

            // Make pet dogs immune to damage so they stay safe beside the player.
            if (invincible && _damageResolverIdx > 0 && f.Has(entity, _damageResolverIdx))
            {
                var dmg = (DamageResolverComponent*)f.GetPointer(entity, _damageResolverIdx);
                if (dmg != null) dmg->IgnoreDamage.Value = 1;
            }

            var t = GetTransformPtr(f, entity);
            if (t != null) t->SetHasDiscontinuousMovement();

            Write("spawned npc=" + npcGuid + " entity=" + entity.Raw + " invincible=" + invincible);
            return entity;
        }

        private static void HandleDismissList(Frame f, List<TrackedCompanion> list, string statusMessage)
        {
            int removed = 0;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var item = list[i];
                TrackedSet.TryRemove(item.EntityRaw, out _);
                var entity = new EntityRef { Raw = item.EntityRaw };
                if (entity.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(entity, f))
                {
                    try
                    {
                        f.Destroy(entity);
                        removed++;
                    }
                    catch (Exception e) { Error("dismiss-destroy", e); }
                }
            }
            list.Clear();
            _hasTrackedCompanions = HasAnyTrackedCompanions();
            if (!string.IsNullOrEmpty(statusMessage))
                SetStatus(statusMessage + " (" + removed + ")");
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
                var target = ComputeSafeSlotPosition(f, heroTransform, i, ActiveAlliesList.Count, _formationRadius, isPet: false);
                if (TeleportEntitySafe(f, entity, target)) moved++;
            }
            for (int i = 0; i < ActivePetsList.Count; i++)
            {
                var entity = new EntityRef { Raw = ActivePetsList[i].EntityRaw };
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

        private static unsafe void HandleTriggerPetInteraction(Frame f, string key)
        {
            PruneDead(f, ActivePetsList);
            if (ActivePetsList.Count == 0)
            {
                SetStatus("请先召唤宠物狗（如卡斯帕）后再触发狗窝/拉扯互动");
                return;
            }
            if (_actionIdx <= 0)
            {
                SetStatus("ActionComponent 索引未就绪，无法触发互动");
                return;
            }
            if (!AlliesPolicy.TryFindPetInteractionByKey(key, out var spec))
            {
                SetStatus("未知宠物互动动作: " + key);
                return;
            }

            ActionData action = null;
            try
            {
                action = f.Context?.ResourceManager?.GetAsset(new AssetGuid { Value = spec.ActionGuid })?.TryCast<ActionData>();
            }
            catch (Exception e) { Error("pet-action-lookup", e); }

            if (action == null)
            {
                SetStatus("未加载互动 ActionData: " + spec.ActionGuid);
                return;
            }

            int executed = 0;
            for (int i = 0; i < ActivePetsList.Count; ++i)
            {
                var pet = new EntityRef { Raw = ActivePetsList[i].EntityRaw };
                if (!EntityRefExtensions.ExistsAndNotPendingDestruction(pet, f) || !f.Has(pet, _actionIdx))
                    continue;
                try
                {
                    var actions = (ActionComponent*)f.GetPointer(pet, _actionIdx);
                    if (actions != null)
                    {
                        actions->Execute(f, action, null, false, default, ActionComponent.ActionLayer, false, true, default);
                        executed++;
                    }
                }
                catch (Exception e) { Error("pet-action-exec", e); }
            }
            SetStatus(executed > 0
                ? "已触发宠物动作「" + spec.DisplayName + "」(" + executed + ")"
                : "宠物实体暂不支持动作「" + spec.DisplayName + "」");
        }

        private static unsafe void HandleSpawnSanta(Frame f, EntityRef hero)
        {
            PruneDead(f, ActiveSantaList);
            if (ActiveSantaList.Count > 0)
                HandleDismissList(f, ActiveSantaList, null);

            var heroTransform = GetTransformPtr(f, hero);
            if (heroTransform == null)
            {
                SetStatus("无法读取主角坐标");
                return;
            }

            FPVector3 spawnPos = ComputeSafeSlotPosition(f, heroTransform, 0, 1, AlliesPolicy.DefaultPetFormationRadius, isPet: true);
            EntityRef spawned = SpawnNpcInternal(f, AlliesPolicy.NpcSantaGuid, spawnPos, heroTransform->Rotation, invincible: true);
            if (!spawned.IsValid)
            {
                SetStatus("召唤圣诞老人失败");
                return;
            }

            TrackedSet[spawned.Raw] = 3;
            _hasTrackedCompanions = true;
            ActiveSantaList.Add(new TrackedCompanion
            {
                EntityRaw = spawned.Raw,
                Key = "npc_santa",
                DisplayName = "圣诞老人",
                NpcGuid = AlliesPolicy.NpcSantaGuid,
                IsPet = false,
                LastPathFrame = f.Number,
            });
            SetStatus("已召唤隐藏彩蛋 NPC：圣诞老人（禁止写入存档）");
        }

        private static unsafe void TickCompanions(Frame f, EntityRef hero)
        {
            PruneDead(f, ActiveAlliesList);
            PruneDead(f, ActivePetsList);
            PruneDead(f, ActiveSantaList);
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
            bool changed = false;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var entity = new EntityRef { Raw = list[i].EntityRaw };
                if (!IsEntityAlive(f, entity))
                {
                    TrackedSet.TryRemove(list[i].EntityRaw, out _);
                    Write("companion retired/dead key=" + list[i].Key + " entity=" + list[i].EntityRaw);
                    list.RemoveAt(i);
                    changed = true;
                }
            }
            if (changed)
                _hasTrackedCompanions = HasAnyTrackedCompanions();
        }

        // Module C: Experimental enemy-vs-enemy friendly-fire brawl using official teamDataEnemiesFriendlyFire.
        private static unsafe void TickEnemyBrawl(Frame f, EntityRef hero)
        {
            if (!_enemyFriendlyFireEnabled)
            {
                if (ConvertedEnemySet.Count > 0) RestoreConvertedEnemies(f);
                return;
            }

            if (f.Number - _lastBrawlScanFrame < 30) return;
            _lastBrawlScanFrame = f.Number;

            if (_teamIdx <= 0 || _npcIdx <= 0) return;
            var heroTransform = GetTransformPtr(f, hero);
            if (heroTransform == null) return;

            _entityScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
            _entityScanBuffer.Clear();
            f.GetAllEntityRefs(_entityScanBuffer);

            BrawlCandidates.Clear();
            double radiusSq = (double)AlliesPolicy.DefaultEnemyBrawlRadius * AlliesPolicy.DefaultEnemyBrawlRadius;
            var hPos = heroTransform->RawPosition;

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
                    team->Data = new AssetRefTeamData { Id = new AssetGuid { Value = AlliesPolicy.TeamDataEnemiesFriendlyFire } };
                    ConvertedEnemySet.Add(entity.Raw);
                }

                if (team->Data.Id.Value == AlliesPolicy.TeamDataEnemiesFriendlyFire)
                    BrawlCandidates.Add(entity);
            }

            // Nudge idle brawl-enabled enemies within range to pick a neighboring enemy target.
            double aggroSq = (double)AlliesPolicy.DefaultEnemyBrawlAggroRange * AlliesPolicy.DefaultEnemyBrawlAggroRange;
            for (int i = 0; i < BrawlCandidates.Count; i++)
            {
                var a = BrawlCandidates[i];
                AiControllerComponent* ai = null;
                if (!AiUtils.TryGetAiControllerComponentFromPawn(f, a, out ai) || ai == null || ai->HasAttackTarget(f))
                    continue;
                var ta = GetTransformPtr(f, a);
                if (ta == null) continue;

                EntityRef nearest = default;
                double bestSq = aggroSq;
                for (int j = 0; j < BrawlCandidates.Count; j++)
                {
                    if (i == j) continue;
                    var b = BrawlCandidates[j];
                    var tb = GetTransformPtr(f, b);
                    if (tb == null) continue;
                    double dx = (ta->RawPosition.X.RawValue - tb->RawPosition.X.RawValue) / 65536.0;
                    double dz = (ta->RawPosition.Z.RawValue - tb->RawPosition.Z.RawValue) / 65536.0;
                    double dSq = dx * dx + dz * dz;
                    if (dSq < bestSq)
                    {
                        bestSq = dSq;
                        nearest = b;
                    }
                }

                if (nearest.IsValid)
                    ai->SetAttackTarget(f, nearest);
            }
        }

        private static unsafe void RestoreConvertedEnemies(Frame f)
        {
            if (_teamIdx <= 0 || ConvertedEnemySet.Count == 0)
            {
                ConvertedEnemySet.Clear();
                return;
            }

            foreach (ulong raw in ConvertedEnemySet)
            {
                var entity = new EntityRef { Raw = raw };
                if (!entity.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(entity, f) || !f.Has(entity, _teamIdx))
                    continue;
                var team = (TeamComponent*)f.GetPointer(entity, _teamIdx);
                if (team == null) continue;
                if (AlliesPolicy.ShouldRestoreEnemyFromFriendlyFire(false, true, team->Data.Id.Value))
                    team->Data = new AssetRefTeamData { Id = new AssetGuid { Value = AlliesPolicy.TeamDataEnemies } };
            }
            ConvertedEnemySet.Clear();
        }

        private static void PublishUiSnapshot(bool isOffline, bool heroBound)
        {
            string allySummary = ActiveAlliesList.Count == 0
                ? "无"
                : string.Join("、", ActiveAlliesList.ConvertAll(a => a.DisplayName));
            string petName = ActivePetsList.Count == 0 ? "无" : ActivePetsList[0].DisplayName;

            _uiSnapshot = new UiSnapshot
            {
                BuildGuardOk = _buildGuardPassed,
                SessionKnown = _sessionState != 0,
                IsOffline = isOffline,
                HeroBound = heroBound,
                ActiveAllies = ActiveAlliesList.Count,
                MaxAllies = _maxAllies,
                ActivePets = ActivePetsList.Count,
                ActiveSantaCount = ActiveSantaList.Count,
                EnemyBrawlEnabled = _enemyFriendlyFireEnabled,
                ConvertedEnemyCount = ConvertedEnemySet.Count,
                ActiveAllySummary = allySummary,
                ActivePetName = petName,
                LastStatus = _lastStatus,
            };
        }
    }
}
