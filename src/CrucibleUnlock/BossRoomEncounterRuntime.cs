using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Generalized boss-room spawner replacement and BossBattleDirector Pending verification/wake-up.
    //
    // Crucible boss rooms use BossEnemySpawnerOverride (05A04710), which overrides
    // NpcSpawnerData.OnUpdateEntityInstance and spawns directly via SpawningAPI.SpawnEntity
    // without calling NpcSpawnerData.TrySpawnEntityForSpawner. Hooking both ensures any donor
    // boss room is intercepted cleanly, writes exact NpcSpawnerComponent post-spawn state
    // (State=5, Spawned=1, NpcGuid, WasTriggered=Triggered), wakes MinionsList when WakeMode is
    // WakeAllOnPending, and reports loudly if a Pending boss room ever opens without replacement.
    internal static class BossRoomEncounterRuntime
    {
        private const int ExpectedNpcContainerSize = 0x18;
        private const int ExpectedNpcContainerEntityOffset = 8;
        private const int OffsetQListStride = 8;
        private const int OffsetQListItems = 12;
        private const int OffsetHealthFlag = 0x04;
        private const int OffsetHealthAmount = 0x10;
        private const int MaxLogs = 40;

        private static PatchOwner _harmony;
        private static volatile bool _enabled;
        private static volatile bool _routeActive;
        private static BossRoomEncounterSpec[] _activeSpecs;
        private static BossRoomEncounterSpec _activeSpawnedSpec;
        private static readonly ulong[] _activeMemberRaws = new ulong[BossRoomEncounterPolicy.MainBossCountMax];
        private static readonly long[] _activeMemberNpcGuids = new long[BossRoomEncounterPolicy.MainBossCountMax];
        private static int _activeMemberCount;
        private static int _pendingNotified;
        private static int _battleClearedNotified;

        private static int _npcSpawnerIndex = -1;
        private static int _transformIndex = -1;
        private static int _healthIndex = -1;
        private static int _offsetNpcSpawnerPayloadDifficultyOffset = -1;
        private static int _offsetNpcSpawnerState = -1;
        private static int _offsetNpcSpawnerSpawned = -1;
        private static int _offsetNpcSpawnerTriggered = -1;
        private static int _offsetNpcSpawnerWasTriggered = -1;
        private static int _offsetNpcSpawnerMinionsList = -1;
        private static int _offsetNpcSpawnerSpawningTime = -1;
        private static int _offsetNpcSpawnerNpcGuid = -1;
        private static int _offsetNpcSpawnerMainNpcEntity = -1;

        // Offline-only hint pointing to the active boss spawner entity; re-proved from Frame every use.
        private static long _activeSpawnerHint;

        // Diagnostic-only counters (never read by simulation decisions).
        private static int _spawnLogs;
        private static int _errorLogs;
        private static int _mismatchLogs;
        private static int _mismatchReported;
        private static int _keepAliveLogs;
        private static int _lastKeepAliveLiving = -1;

        internal static bool Installed => _enabled;
        internal static bool RouteActive => _enabled && _routeActive;
        internal static long ActiveSpawnerHint => Volatile.Read(ref _activeSpawnerHint);
        internal static BossRoomEncounterSpec[] ActiveSpecs => _activeSpecs;

        internal static unsafe void Install()
        {
            if (_enabled || _harmony != null)
                throw new InvalidOperationException("Boss-room encounter hooks are already installed.");
            var owner = new PatchOwner("NRFW.CrucibleUnlock.BossRoomEncounter");
            try
            {
                InstallCore(owner, ownsHarmony: true);
            }
            catch
            {
                _enabled = false;
                owner.UnpatchSelf();
                throw;
            }
        }

        internal static unsafe void Install(PatchOwner owner)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if (_enabled || _harmony != null)
                throw new InvalidOperationException("Boss-room encounter hooks are already installed.");
            InstallCore(owner, ownsHarmony: false);
        }

        private static unsafe void InstallCore(PatchOwner owner, bool ownsHarmony)
        {
            if (sizeof(EntityRef) != 8 || sizeof(NpcContainer) != ExpectedNpcContainerSize ||
                NpcContainer.SIZE != ExpectedNpcContainerSize ||
                Marshal.OffsetOf<NpcContainer>(nameof(NpcContainer.EntityInstanceRef)).ToInt64() != ExpectedNpcContainerEntityOffset ||
                sizeof(TransformComponent) <= 0)
                throw new InvalidOperationException("Entity/container/transform layout differs from the verified build.");

            IntPtr spawnerClass = Il2CppClassPointerStore<NpcSpawnerComponent>.NativeClassPtr;
            _offsetNpcSpawnerPayloadDifficultyOffset = ResolveNativeFieldOffset(spawnerClass, "PayloadDifficultyOffset");
            _offsetNpcSpawnerState = ResolveNativeFieldOffset(spawnerClass, "State");
            _offsetNpcSpawnerSpawned = ResolveNativeFieldOffset(spawnerClass, "Spawned");
            _offsetNpcSpawnerTriggered = ResolveNativeFieldOffset(spawnerClass, "Triggered");
            _offsetNpcSpawnerWasTriggered = ResolveNativeFieldOffset(spawnerClass, "WasTriggered");
            _offsetNpcSpawnerMinionsList = ResolveNativeFieldOffset(spawnerClass, "MinionsList");
            _offsetNpcSpawnerSpawningTime = ResolveNativeFieldOffset(spawnerClass, "SpawningTime");
            _offsetNpcSpawnerNpcGuid = ResolveNativeFieldOffset(spawnerClass, "NpcGuid");
            _offsetNpcSpawnerMainNpcEntity = ResolveNativeFieldOffset(spawnerClass, "MainNpc") + ExpectedNpcContainerEntityOffset;

            IntPtr healthClass = Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
            if (ResolveNativeFieldOffset(healthClass, "m_amount") != OffsetHealthAmount)
                throw new InvalidOperationException("HealthComponent.m_amount layout differs from the verified build.");

            _npcSpawnerIndex = -1;
            _transformIndex = -1;
            _healthIndex = -1;

            foreach (string method in new[]
            {
                nameof(HandleBeforeBossSpawnerUpdate),
                nameof(HandleBeforeStaticTrySpawn),
                nameof(HandleAfterBossEnterPending),
                nameof(HandleAfterAllAssociatedEnemiesDied),
                nameof(IsEntityAlive),
                nameof(TrySpawnReplacementGroup),
                nameof(TryResolveMemberNpc),
                nameof(TryResolveDirectNpc),
                nameof(PositionMember),
                nameof(TryReadReplacementGroup),
                nameof(TryReadPresentSpawnerEntities),
                nameof(TryLookupSpawnedMember),
                nameof(HasOtherLivingDeferringMember),
                nameof(CollectLivingPresentMembers),
                nameof(PushUniqueEntity),
                nameof(ReportUnreplacedIfNeeded)
            })
            {
                RuntimeHelpers.PrepareMethod(typeof(BossRoomEncounterRuntime)
                    .GetMethod(method, BindingFlagsAccess)?.MethodHandle
                    ?? throw new MissingMethodException(typeof(BossRoomEncounterRuntime).FullName, method));
            }

            TrialRepairLog.Patch(owner, typeof(BossEnemySpawnerOverride), "OnUpdateEntityInstance",
                new[] { typeof(Frame), typeof(FP), typeof(EntityRef) },
                typeof(BossRoomEncounterRuntime), prefix: nameof(BeforeBossSpawnerUpdate));
            TrialRepairLog.Patch(owner, typeof(NpcSpawnerData), "TrySpawnEntityForSpawner",
                new[] { typeof(Frame), typeof(EntityRef), typeof(NpcSpawnerData.SpawnFlags), typeof(EntityRef).MakeByRefType() },
                typeof(BossRoomEncounterRuntime), prefix: nameof(BeforeStaticTrySpawn), returnType: typeof(bool));
            TrialRepairLog.Patch(owner, typeof(BossBattleDirector), "OnEnterPending",
                new[] { typeof(Frame) },
                typeof(BossRoomEncounterRuntime), postfix: nameof(AfterBossEnterPending));
            TrialRepairLog.Patch(owner, typeof(BossBattleDirector), "AllAssociatedEnemiesHaveDied",
                new[] { typeof(Frame) },
                typeof(BossRoomEncounterRuntime), postfix: nameof(AfterAllAssociatedEnemiesDied), returnType: typeof(bool));

            if (ownsHarmony) _harmony = owner;
            _routeActive = false;
            _activeSpecs = null;
            _enabled = true;
            TrialRepairLog.Write("[boss-room] installed BossEnemySpawnerOverride.OnUpdateEntityInstance, NpcSpawnerData.TrySpawnEntityForSpawner, BossBattleDirector.OnEnterPending and AllAssociatedEnemiesHaveDied hooks");
        }

        private const System.Reflection.BindingFlags BindingFlagsAccess =
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;

        private static int ResolveNativeFieldOffset(IntPtr nativeClass, string fieldName)
        {
            IntPtr fieldPtr = nativeClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(nativeClass, fieldName);
            if (fieldPtr == IntPtr.Zero)
                throw new InvalidOperationException("Missing native field on NpcSpawnerComponent: " + fieldName);
            int offset = (int)((long)IL2CPP.il2cpp_field_get_offset(fieldPtr) - 2 * IntPtr.Size);
            if (offset < 0)
                throw new InvalidOperationException("Unexpected native field offset on NpcSpawnerComponent." + fieldName + ": " + offset);
            return offset;
        }

        internal static void ResetGame()
        {
            _routeActive = false;
            Volatile.Write(ref _activeMemberCount, 0);
            _activeSpecs = null;
            _activeSpawnedSpec = null;
            for (int i = 0; i < _activeMemberRaws.Length; ++i)
            {
                _activeMemberRaws[i] = 0;
                _activeMemberNpcGuids[i] = 0;
            }
            Volatile.Write(ref _activeSpawnerHint, 0L);
            _spawnLogs = 0;
            _errorLogs = 0;
            _mismatchLogs = 0;
            Volatile.Write(ref _mismatchReported, 0);
            Volatile.Write(ref _pendingNotified, 0);
            Volatile.Write(ref _battleClearedNotified, 0);
            _keepAliveLogs = 0;
            Volatile.Write(ref _lastKeepAliveLiving, -1);
            FourthTrialCustomBossRepair.ResetGame();
            FourthTrialBossApi.NotifyReset();
        }

        internal static void PrepareGame(Frame frame, BossRoomEncounterSpec[] specs)
        {
            ResetGame();
            if (frame == null || specs == null || specs.Length == 0) return;
            if (!_enabled) throw new InvalidOperationException("BossRoomEncounterRuntime is disabled.");

            int spawnerIndex = ComponentTypeId.GetComponentIndex("NpcSpawnerComponent");
            if (spawnerIndex <= 0) throw new InvalidOperationException("NpcSpawnerComponent index unavailable.");
            Volatile.Write(ref _npcSpawnerIndex, spawnerIndex);

            int transformIndex = ComponentTypeId.GetComponentIndex("TransformComponent");
            if (transformIndex <= 0) throw new InvalidOperationException("TransformComponent index unavailable.");
            Volatile.Write(ref _transformIndex, transformIndex);

            int healthIndex = ComponentTypeId.GetComponentIndex("HealthComponent");
            if (healthIndex <= 0) throw new InvalidOperationException("HealthComponent index unavailable.");
            Volatile.Write(ref _healthIndex, healthIndex);

            long[] firstSpecGuids = null;
            for (int s = 0; s < specs.Length; ++s)
            {
                var spec = specs[s];
                if (!BossRoomEncounterPolicy.ValidateSpec(spec, out string err))
                    throw new InvalidOperationException("Invalid BossRoomEncounterSpec: " + err);
                var resolvedGuids = new long[spec.Members.Length];
                for (int m = 0; m < spec.Members.Length; ++m)
                {
                    if (!TryResolveMemberNpc(frame, spec.Members[m], requireReadyViews: false, out var npc, out long resolvedGuid, out bool usedFallback) || npc.Id.Value == 0)
                        throw new InvalidOperationException(
                            $"Boss room '{spec.Id}' member[{m}] not ready (profile='{spec.Members[m].ProfileKey}', npcGuid={spec.Members[m].NpcGuid}, fallback={spec.Members[m].FallbackNpcGuid})");
                    if (usedFallback)
                        TrialRepairLog.Write($"[boss-room] primary npcGuid={spec.Members[m].NpcGuid} unavailable; using fallbackNpcGuid={resolvedGuid}");
                    resolvedGuids[m] = resolvedGuid;
                }
                if (s == 0) firstSpecGuids = resolvedGuids;
            }

            _activeSpecs = specs;
            _routeActive = true;
            if (specs.Length == 1 && specs[0].HudMode != BossRoomHudMode.KeepersDynamicMultiBar)
                FourthTrialBossApi.NotifyPrepared(frame, specs[0], firstSpecGuids);
            TrialRepairLog.Write("[boss-room] prepared " + specs.Length + " encounter replacement spec(s)");
        }

        private static bool TryResolveMemberNpc(Frame frame, BossRoomMemberPlacement member, bool requireReadyViews, out AssetRefNpcData npc, out long resolvedGuid, out bool usedFallback)
        {
            npc = default;
            resolvedGuid = 0;
            usedFallback = false;
            if (frame == null || member == null) return false;
            if (!string.IsNullOrWhiteSpace(member.ProfileKey))
            {
                bool found = requireReadyViews
                    ? ThirdTrialRuntime.TryGetNpc(frame, member.ProfileKey, out npc)
                    : EnemyRestorationRuntime.TryGetRegisteredNpc(frame, member.ProfileKey, out npc);
                if (!found) return false;
                resolvedGuid = npc.Id.Value;
                return resolvedGuid != 0;
            }
            if (member.NpcGuid != 0 && TryResolveDirectNpc(frame, member.NpcGuid, out npc, out resolvedGuid))
                return true;
            if (member.FallbackNpcGuid != 0 && TryResolveDirectNpc(frame, member.FallbackNpcGuid, out npc, out resolvedGuid))
            {
                usedFallback = true;
                return true;
            }
            return false;
        }

        private static bool TryResolveDirectNpc(Frame frame, long guid, out AssetRefNpcData npc, out long resolvedGuid)
        {
            npc = default;
            resolvedGuid = 0;
            if (frame == null || guid == 0) return false;
            var asset = frame.FindAsset<AssetObject>(new AssetGuid { Value = guid });
            var npcData = asset?.TryCast<NpcData>();
            if (npcData == null) return false;
            npc = new AssetRefNpcData { Id = new AssetGuid { Value = guid } };
            resolvedGuid = guid;
            return true;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe bool BeforeBossSpawnerUpdate(BossEnemySpawnerOverride __instance, Frame __0, FP __1, EntityRef __2) =>
            HandleBeforeBossSpawnerUpdate(__instance, __0, __2);

        private static unsafe bool HandleBeforeBossSpawnerUpdate(BossEnemySpawnerOverride spawnerData, Frame frame, EntityRef spawner)
        {
            if (!_enabled || !_routeActive || spawnerData == null || frame == null || spawner.Raw == 0) return true;
            var specs = _activeSpecs;
            if (specs == null || specs.Length == 0) return true;
            try
            {
                long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
                if (!BossRoomEncounterPolicy.HasPlaylistSpec(specs, source)) return true;

                int spawnerIndex = Volatile.Read(ref _npcSpawnerIndex);
                if (spawnerIndex <= 0 || !frame.Has(spawner, spawnerIndex)) return true;
                byte* spawnerPtr = (byte*)frame.GetPointer(spawner, spawnerIndex);
                if (spawnerPtr == null) return true;

                bool alreadySpawned = *(int*)(spawnerPtr + _offsetNpcSpawnerSpawned) > 0;
                if (alreadySpawned) return true;

                var instance = AttachmentAPI.NpcData.GetNpcInstanceData(frame, spawner);
                long spawnerNpcGuid = instance != null ? instance.Guid : *(long*)(spawnerPtr + _offsetNpcSpawnerNpcGuid);
                var spec = BossRoomEncounterPolicy.FindSpec(specs, source, spawnerNpcGuid);
                if (spec == null) return true;

                int behaviourType = instance?.SpawningBehaviour != null ? (int)instance.SpawningBehaviour.BehaviourType : 0;
                bool triggered = *(int*)(spawnerPtr + _offsetNpcSpawnerTriggered) > 0;
                bool wasTriggered = *(int*)(spawnerPtr + _offsetNpcSpawnerWasTriggered) > 0;
                bool conditionsPassed = true;
                if (instance != null)
                {
                    var req = instance.RequiredSpawnConditions;
                    if (req != null) conditionsPassed = req.ConditionPassed(frame, spawner);
                }

                if (!BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
                    true, source, spawnerNpcGuid, alreadySpawned, behaviourType, triggered, wasTriggered, conditionsPassed, spec))
                    return true;

                var difficulty = (EnemyDifficulty)(*(int*)(spawnerPtr + _offsetNpcSpawnerPayloadDifficultyOffset));
                if (!TrySpawnReplacementGroup(frame, spawner, spawnerPtr, spawnerNpcGuid, difficulty,
                    !spawnerData.SpawnAsReadyForCombat, spec, "BossEnemySpawnerOverride", out _))
                    return true;

                return false;
            }
            catch (Exception error)
            {
                ReportError(frame, "ERROR boss-override spawn; native boss kept: " + error);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe bool BeforeStaticTrySpawn(NpcSpawnerData __instance, Frame __0, EntityRef __1,
            NpcSpawnerData.SpawnFlags __2, ref EntityRef __3, ref bool __result) =>
            HandleBeforeStaticTrySpawn(__instance, __0, __1, __2, ref __3, ref __result);

        private static unsafe bool HandleBeforeStaticTrySpawn(NpcSpawnerData spawnerData, Frame frame, EntityRef spawner,
            NpcSpawnerData.SpawnFlags flags, ref EntityRef spawnedEntity, ref bool result)
        {
            if (!_enabled || !_routeActive || spawnerData == null || frame == null || spawner.Raw == 0) return true;
            var specs = _activeSpecs;
            if (specs == null || specs.Length == 0) return true;
            try
            {
                long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
                if (!BossRoomEncounterPolicy.HasPlaylistSpec(specs, source)) return true;

                int spawnerIndex = Volatile.Read(ref _npcSpawnerIndex);
                if (spawnerIndex <= 0 || !frame.Has(spawner, spawnerIndex)) return true;
                byte* spawnerPtr = (byte*)frame.GetPointer(spawner, spawnerIndex);
                if (spawnerPtr == null) return true;

                bool alreadySpawned = *(int*)(spawnerPtr + _offsetNpcSpawnerSpawned) > 0;
                var instance = AttachmentAPI.NpcData.GetNpcInstanceData(frame, spawner);
                long spawnerNpcGuid = instance != null ? instance.Guid : *(long*)(spawnerPtr + _offsetNpcSpawnerNpcGuid);
                var spec = BossRoomEncounterPolicy.FindSpec(specs, source, spawnerNpcGuid);
                if (!BossRoomEncounterPolicy.ShouldReplaceStaticTrySpawn(true, source, spawnerNpcGuid, alreadySpawned, spec))
                    return true;

                if (instance != null && !NpcSpawnerData.DoesMeetSpawnConditions(frame, instance, flags))
                    return true;

                var overrideData = spawnerData.TryCast<BossEnemySpawnerOverride>();
                bool spawnUnavailable = overrideData != null
                    ? !overrideData.SpawnAsReadyForCombat
                    : spec.WakeMode == BossRoomWakeMode.CoordinatorManaged;
                var difficulty = spawnerData.GetDifficulty(frame, spawner);
                if (!TrySpawnReplacementGroup(frame, spawner, spawnerPtr, spawnerNpcGuid, difficulty,
                    spawnUnavailable, spec, "NpcSpawnerData.TrySpawn", out EntityRef firstSpawned))
                    return true;

                spawnedEntity = firstSpawned;
                result = true;
                return false;
            }
            catch (Exception error)
            {
                ReportError(frame, "ERROR static try-spawn; native boss kept: " + error);
                return true;
            }
        }

        private static unsafe bool TrySpawnReplacementGroup(
            Frame frame,
            EntityRef spawner,
            byte* spawnerPtr,
            long spawnerNpcGuid,
            EnemyDifficulty difficulty,
            bool spawnUnavailable,
            BossRoomEncounterSpec spec,
            string via,
            out EntityRef firstSpawned)
        {
            firstSpawned = default;
            if (spec.HudMode == BossRoomHudMode.KeepersDynamicMultiBar && !FourthTrialRuntime.KeepersReadyForEntry(frame))
                return false;
            int count = spec.Members.Length;
            var npcRefs = new AssetRefNpcData[count];
            var resolvedGuids = new long[count];
            for (int i = 0; i < count; ++i)
            {
                if (!TryResolveMemberNpc(frame, spec.Members[i], requireReadyViews: true, out npcRefs[i], out resolvedGuids[i], out _))
                {
                    ReportError(frame, $"ERROR boss-room '{spec.Id}' member[{i}] not ready at spawner={spawner.Raw}; native kept");
                    return false;
                }
            }

            var spawned = new EntityRef[count];
            var finalPositions = new FPVector3[count];
            try
            {
                NpcSpawnerData.DestroyAllMinions(frame, spawner);
                *(EntityRef*)(spawnerPtr + _offsetNpcSpawnerMainNpcEntity) = default;
                *(long*)(spawnerPtr + _offsetNpcSpawnerNpcGuid) = spawnerNpcGuid;
                *(int*)(spawnerPtr + _offsetNpcSpawnerState) = BossRoomEncounterPolicy.BossSpawnerNativeSpawnedState;
                *(long*)(spawnerPtr + _offsetNpcSpawnerSpawningTime) = 0;

                for (int i = 0; i < count; ++i)
                {
                    spawned[i] = SpawningAPI.SpawnEntity(frame, spawner, npcRefs[i], difficulty, i > 0);
                    if (spawned[i].Raw == 0)
                        throw new InvalidOperationException($"Incomplete boss group at {i}/{count}.");
                }

                for (int i = 0; i < count; ++i)
                {
                    var placement = spec.Members[i];
                    if (placement.UseCustomPosition)
                        finalPositions[i] = PositionMember(frame, spawned[i], placement.XRaw, placement.YRaw, placement.ZRaw, placement.FacingRaw);
                    try { frame.Signals.OnNpcSpawned(spawned[i]); } catch (Exception) { }
                    try { frame.Events.NpcSpawned(spawned[i]); } catch (Exception) { }
                    if (spawnUnavailable)
                        BossBattleDirector.SetAvailableForFightStateOnEnemy(frame, spawned[i], false);
                }

                *(int*)(spawnerPtr + _offsetNpcSpawnerSpawned) = 1;
                *(long*)(spawnerPtr + _offsetNpcSpawnerNpcGuid) = spawnerNpcGuid;
                *(int*)(spawnerPtr + _offsetNpcSpawnerWasTriggered) = *(int*)(spawnerPtr + _offsetNpcSpawnerTriggered);
            }
            catch
            {
                // Failed positioning or activation must not leave a partial group
                // alongside the donor when the caller falls back to native spawning.
                NpcSpawnerData.DestroyAllSpawnedEntities(frame, spawner);
                *(int*)(spawnerPtr + _offsetNpcSpawnerState) = 0;
                *(int*)(spawnerPtr + _offsetNpcSpawnerSpawned) = 0;
                throw;
            }

            Volatile.Write(ref _activeMemberCount, 0);
            _activeSpawnedSpec = spec;
            var spawnedRaws = new ulong[count];
            for (int i = 0; i < count; ++i)
            {
                _activeMemberRaws[i] = spawned[i].Raw;
                _activeMemberNpcGuids[i] = resolvedGuids[i];
                spawnedRaws[i] = spawned[i].Raw;
            }
            for (int i = count; i < BossRoomEncounterPolicy.MainBossCountMax; ++i)
            {
                _activeMemberRaws[i] = 0;
                _activeMemberNpcGuids[i] = 0;
            }
            Volatile.Write(ref _activeMemberCount, count);
            Volatile.Write(ref _activeSpawnerHint, unchecked((long)spawner.Raw));
            Volatile.Write(ref _mismatchReported, 0);
            Volatile.Write(ref _pendingNotified, 0);
            Volatile.Write(ref _battleClearedNotified, 0);
            if (spec.HudMode != BossRoomHudMode.KeepersDynamicMultiBar)
                FourthTrialBossApi.NotifySpawned(frame, spec, spawner.Raw, spawnedRaws, resolvedGuids);

            var sb = new StringBuilder();
            sb.Append("SPAWNED id=").Append(spec.Id)
              .Append(" via=").Append(via)
              .Append(" spawner=").Append(spawner.Raw)
              .Append(" npcGuid=").Append(spawnerNpcGuid)
              .Append(" unavailable=").Append(spawnUnavailable)
              .Append(" entities=[");
            for (int i = 0; i < count; ++i)
            {
                if (i > 0) sb.Append(',');
                sb.Append(spawned[i].Raw);
                sb.Append("(npc=").Append(resolvedGuids[i]).Append(')');
                if (spec.Members[i].UseCustomPosition)
                {
                    var pos = finalPositions[i];
                    sb.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "@({0:0.00},{1:0.00},{2:0.00})",
                        pos.X.RawValue / 65536.0, pos.Y.RawValue / 65536.0, pos.Z.RawValue / 65536.0));
                }
            }
            sb.Append(']');
            ReportSpawn(frame, sb.ToString());

            firstSpawned = spawned[0];
            return true;
        }

        private static unsafe FPVector3 PositionMember(Frame frame, EntityRef entity, long xRaw, long yRaw, long zRaw, long facingRaw)
        {
            var desired = new FPVector3 { X = FP.FromRaw(xRaw), Y = FP.FromRaw(yRaw), Z = FP.FromRaw(zRaw) };
            int transformIndex = Volatile.Read(ref _transformIndex);
            if (transformIndex <= 0 || !Exists(frame, entity) || !frame.Has(entity, transformIndex)) return desired;
            BossRoomGround.TrySnap(frame, desired, out var snapped);
            var transform = (TransformComponent*)frame.GetPointer(entity, transformIndex);
            if (transform == null) return snapped;
            transform->Position = snapped;
            transform->Rotation = FP.FromRaw(facingRaw);
            return snapped;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterBossEnterPending(BossBattleDirector __instance, Frame __0) =>
            HandleAfterBossEnterPending(__instance, __0);

        private static void HandleAfterBossEnterPending(BossBattleDirector director, Frame frame)
        {
            if (!_enabled || !_routeActive || director == null || frame == null) return;
            var specs = _activeSpecs;
            if (specs == null || specs.Length == 0) return;
            try
            {
                long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
                int zone = director.ZoneGuid;
                var spec = BossRoomEncounterPolicy.FindSpecByZone(specs, source, zone);
                if (spec == null) return;

                long spawnerRaw = Volatile.Read(ref _activeSpawnerHint);
                EntityRef[] members = null;
                bool hasReplacement = spawnerRaw != 0 &&
                    TryReadReplacementGroup(frame, new EntityRef { Raw = unchecked((ulong)spawnerRaw) }, spec, out members);

                if (!hasReplacement)
                {
                    ReportUnreplacedIfNeeded(frame, spec, hasReplacement: false);
                    return;
                }

                if (BossRoomEncounterPolicy.ShouldWakeMinionsOnPending(true, source, zone, spec))
                {
                    int woken = 0;
                    for (int i = 1; i < members.Length; ++i)
                    {
                        if (!Exists(frame, members[i])) continue;
                        BossBattleDirector.SetAvailableForFightStateOnEnemy(frame, members[i], true);
                        woken++;
                    }
                    ReportSpawn(frame, $"WOKE_MINIONS id={spec.Id} zone={zone} woken={woken}");
                }
                if (spec.HudMode != BossRoomHudMode.KeepersDynamicMultiBar &&
                    Interlocked.CompareExchange(ref _pendingNotified, 1, 0) == 0)
                {
                    var raws = new ulong[members.Length];
                    for (int i = 0; i < members.Length; ++i) raws[i] = members[i].Raw;
                    FourthTrialBossApi.NotifyEnteredPending(frame, spec, unchecked((ulong)spawnerRaw), raws);
                }
            }
            catch (Exception error)
            {
                ReportError(frame, "ERROR on BossBattleDirector.OnEnterPending: " + error);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterAllAssociatedEnemiesDied(BossBattleDirector __instance, Frame __0, ref bool __result) =>
            HandleAfterAllAssociatedEnemiesDied(__instance, __0, ref __result);

        private static void HandleAfterAllAssociatedEnemiesDied(BossBattleDirector director, Frame frame, ref bool result)
        {
            if (!_enabled || !_routeActive || !result || director == null || frame == null) return;
            var specs = _activeSpecs;
            if (specs == null || specs.Length == 0) return;
            try
            {
                long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
                int zone = director.ZoneGuid;
                var spec = BossRoomEncounterPolicy.FindSpecByZone(specs, source, zone);
                if (spec == null) return;

                long spawnerRaw = Volatile.Read(ref _activeSpawnerHint);
                if (spawnerRaw == 0) return;
                if (!TryReadPresentSpawnerEntities(frame, new EntityRef { Raw = unchecked((ulong)spawnerRaw) },
                    spec.DonorSpawnerNpcGuid, out var m0, out var m1, out var m2, out var m3, out int presentCount))
                    return;

                int living = 0;
                for (int i = 0; i < presentCount; ++i)
                {
                    EntityRef candidate = i == 0 ? m0 : (i == 1 ? m1 : (i == 2 ? m2 : m3));
                    if (IsEntityAlive(frame, candidate)) living++;
                }

                if (!BossRoomEncounterPolicy.ShouldKeepBossBattleAlive(true, source, zone, result, living, spec))
                {
                    if (living == 0 && frame.IsVerified &&
                        spec.HudMode != BossRoomHudMode.KeepersDynamicMultiBar &&
                        Interlocked.CompareExchange(ref _battleClearedNotified, 1, 0) == 0)
                        FourthTrialBossApi.NotifyBattleCleared(frame, spec, unchecked((ulong)spawnerRaw));
                    return;
                }

                result = false;
                if (frame.IsVerified && living != Volatile.Read(ref _lastKeepAliveLiving) &&
                    Volatile.Read(ref _keepAliveLogs) < MaxLogs && Interlocked.Increment(ref _keepAliveLogs) <= MaxLogs)
                {
                    Volatile.Write(ref _lastKeepAliveLiving, living);
                    TrialRepairLog.Write($"[boss-room] KEEP_BATTLE_ALIVE id={spec.Id} zone={zone} living={living}; frame={frame.Number}");
                }
            }
            catch (Exception error)
            {
                ReportError(frame, "ERROR on BossBattleDirector.AllAssociatedEnemiesHaveDied: " + error);
            }
        }

        private static unsafe bool IsEntityAlive(Frame frame, EntityRef entity)
        {
            int healthIndex = Volatile.Read(ref _healthIndex);
            if (healthIndex <= 0 || !Exists(frame, entity) || !frame.Has(entity, healthIndex)) return false;
            byte* health = (byte*)frame.GetPointer(entity, healthIndex);
            return health != null && (*(uint*)(health + OffsetHealthFlag) > 0 || *(long*)(health + OffsetHealthAmount) > 0);
        }

        internal static void ReportUnreplacedIfNeeded(Frame frame, BossRoomEncounterSpec spec, bool hasReplacement)
        {
            if (spec == null || hasReplacement) return;
            if (Interlocked.CompareExchange(ref _mismatchReported, 1, 0) != 0) return;
            if (frame == null || !frame.IsVerified) return;
            if (Volatile.Read(ref _mismatchLogs) >= MaxLogs || Interlocked.Increment(ref _mismatchLogs) > MaxLogs) return;
            TrialRepairLog.Write($"[boss-room] ERROR UNREPLACED_BOSS_DETECTED id={spec.Id} zone={spec.DonorZoneGuid} spawnerNpcGuid={spec.DonorSpawnerNpcGuid} spawnerHint={Volatile.Read(ref _activeSpawnerHint)}; native boss entered Pending without replacement; frame={frame.Number}");
        }

        // Proves from the Frame that `spawner` matches `spec.DonorSpawnerNpcGuid` and reads
        // [MainNpc, MinionsList[0..N-2]] into `members`.
        internal static unsafe bool TryReadReplacementGroup(Frame frame, EntityRef spawner, BossRoomEncounterSpec spec,
            out EntityRef[] members)
        {
            members = null;
            if (frame == null || spec == null || spec.Members == null || spec.Members.Length < 1) return false;
            int spawnerIndex = Volatile.Read(ref _npcSpawnerIndex);
            if (spawnerIndex <= 0 || !Exists(frame, spawner) || !frame.Has(spawner, spawnerIndex)) return false;
            byte* spawnerPtr = (byte*)frame.GetPointer(spawner, spawnerIndex);
            if (spawnerPtr == null) return false;

            var instance = AttachmentAPI.NpcData.GetNpcInstanceData(frame, spawner);
            long spawnerNpcGuid = instance != null ? instance.Guid : *(long*)(spawnerPtr + _offsetNpcSpawnerNpcGuid);
            if (spawnerNpcGuid != spec.DonorSpawnerNpcGuid) return false;

            int count = spec.Members.Length;
            EntityRef first = *(EntityRef*)(spawnerPtr + _offsetNpcSpawnerMainNpcEntity);
            if (first.Raw == 0) return false;

            var result = new EntityRef[count];
            result[0] = first;
            if (count > 1)
            {
                int listOffset = *(int*)(spawnerPtr + _offsetNpcSpawnerMinionsList);
                if (listOffset <= 0) return false;
                byte* heap = (byte*)(IntPtr)frame.ResolveList(new Ptr { Offset = 0 });
                if (heap == null || (byte*)(IntPtr)frame.ResolveList(new Ptr { Offset = listOffset }) - heap != listOffset)
                    return false;
                byte* header = heap + listOffset;
                int listCount = *(int*)header;
                int stride = *(int*)(header + OffsetQListStride);
                int itemsOffset = *(int*)(header + OffsetQListItems);
                if (listCount < count - 1 || stride != ExpectedNpcContainerSize || itemsOffset <= 0) return false;
                for (int i = 1; i < count; ++i)
                {
                    EntityRef minion = *(EntityRef*)(heap + itemsOffset + (i - 1) * stride + ExpectedNpcContainerEntityOffset);
                    if (minion.Raw == 0) return false;
                    result[i] = minion;
                }
            }

            members = result;
            return true;
        }

        // Tolerates despawned/nulled MainNpc and dead MinionsList removals during live combat
        // (BossEnemySpawnerOverride 05A04A28 & UpdateMinions 059CBFFD destroy corpses ~1s after death).
        internal static unsafe bool TryReadPresentSpawnerEntities(
            Frame frame,
            EntityRef spawner,
            long expectedSpawnerNpcGuid,
            out EntityRef m0,
            out EntityRef m1,
            out EntityRef m2,
            out EntityRef m3,
            out int count)
        {
            m0 = default;
            m1 = default;
            m2 = default;
            m3 = default;
            count = 0;

            if (frame == null || expectedSpawnerNpcGuid == 0) return false;
            int spawnerIndex = Volatile.Read(ref _npcSpawnerIndex);
            if (spawnerIndex <= 0 || !Exists(frame, spawner) || !frame.Has(spawner, spawnerIndex)) return false;
            byte* spawnerPtr = (byte*)frame.GetPointer(spawner, spawnerIndex);
            if (spawnerPtr == null) return false;

            var instance = AttachmentAPI.NpcData.GetNpcInstanceData(frame, spawner);
            long spawnerNpcGuid = instance != null ? instance.Guid : *(long*)(spawnerPtr + _offsetNpcSpawnerNpcGuid);
            if (spawnerNpcGuid != expectedSpawnerNpcGuid) return false;

            EntityRef main = *(EntityRef*)(spawnerPtr + _offsetNpcSpawnerMainNpcEntity);
            PushUniqueEntity(frame, main, ref m0, ref m1, ref m2, ref m3, ref count);

            int listOffset = *(int*)(spawnerPtr + _offsetNpcSpawnerMinionsList);
            if (listOffset > 0)
            {
                byte* heap = (byte*)(IntPtr)frame.ResolveList(new Ptr { Offset = 0 });
                if (heap != null && (byte*)(IntPtr)frame.ResolveList(new Ptr { Offset = listOffset }) - heap == listOffset)
                {
                    byte* header = heap + listOffset;
                    int listCount = *(int*)header;
                    int stride = *(int*)(header + OffsetQListStride);
                    int itemsOffset = *(int*)(header + OffsetQListItems);
                    if (listCount > 0 && stride == ExpectedNpcContainerSize && itemsOffset > 0)
                    {
                        int limit = listCount < 16 ? listCount : 16;
                        for (int i = 0; i < limit && count < 4; ++i)
                        {
                            EntityRef minion = *(EntityRef*)(heap + itemsOffset + i * stride + ExpectedNpcContainerEntityOffset);
                            PushUniqueEntity(frame, minion, ref m0, ref m1, ref m2, ref m3, ref count);
                        }
                    }
                }
            }

            return true;
        }

        private static void PushUniqueEntity(Frame frame, EntityRef candidate,
            ref EntityRef m0, ref EntityRef m1, ref EntityRef m2, ref EntityRef m3, ref int count)
        {
            if (count >= 4 || !Exists(frame, candidate)) return;
            if ((count > 0 && m0.Raw == candidate.Raw) ||
                (count > 1 && m1.Raw == candidate.Raw) ||
                (count > 2 && m2.Raw == candidate.Raw) ||
                (count > 3 && m3.Raw == candidate.Raw))
                return;
            if (count == 0) m0 = candidate;
            else if (count == 1) m1 = candidate;
            else if (count == 2) m2 = candidate;
            else m3 = candidate;
            count++;
        }

        private static bool Exists(Frame frame, EntityRef entity) =>
            entity.Raw != 0 && EntityRefExtensions.ExistsAndNotPendingDestruction(entity, frame);

        private static void ReportSpawn(Frame frame, string text)
        {
            try
            {
                if (frame == null || !frame.IsVerified || Volatile.Read(ref _spawnLogs) >= MaxLogs) return;
                if (Interlocked.Increment(ref _spawnLogs) > MaxLogs) return;
                TrialRepairLog.Write("[boss-room] " + text + "; frame=" + frame.Number);
            }
            catch (Exception) { }
        }

        private static void ReportError(Frame frame, string text)
        {
            try
            {
                if (frame == null || !frame.IsVerified || Volatile.Read(ref _errorLogs) >= MaxLogs) return;
                if (Interlocked.Increment(ref _errorLogs) > MaxLogs) return;
                TrialRepairLog.Write("[boss-room] " + text + "; frame=" + frame.Number);
            }
            catch (Exception) { }
        }

        internal static bool TryLookupSpawnedMember(
            ulong entityRaw,
            out BossRoomEncounterSpec spec,
            out BossRoomMemberPlacement member,
            out int memberIndex)
        {
            member = null;
            memberIndex = -1;
            int activeCount = Volatile.Read(ref _activeMemberCount);
            spec = _activeSpawnedSpec;
            if (!_enabled || !_routeActive || entityRaw == 0 || activeCount <= 0 || spec == null || spec.Members == null)
                return false;
            int count = activeCount < spec.Members.Length ? activeCount : spec.Members.Length;
            for (int i = 0; i < count; ++i)
            {
                if (_activeMemberRaws[i] == entityRaw)
                {
                    member = spec.Members[i];
                    memberIndex = i;
                    return true;
                }
            }
            return false;
        }

        internal static bool HasOtherLivingDeferringMember(Frame frame, EntityRef victim)
        {
            if (!_enabled || !_routeActive || frame == null || victim.Raw == 0) return false;
            if (!TryLookupSpawnedMember(victim.Raw, out var spec, out _, out _)) return false;
            if (spec == null || !spec.DeferBossTracesUntilAllDead ||
                spec.HudMode == BossRoomHudMode.KeepersDynamicMultiBar)
                return false;
            long spawnerRaw = Volatile.Read(ref _activeSpawnerHint);
            if (spawnerRaw == 0) return false;
            if (!TryReadPresentSpawnerEntities(frame, new EntityRef { Raw = unchecked((ulong)spawnerRaw) },
                spec.DonorSpawnerNpcGuid, out var m0, out var m1, out var m2, out var m3, out int count))
                return false;
            for (int i = 0; i < count; ++i)
            {
                EntityRef candidate = i == 0 ? m0 : (i == 1 ? m1 : (i == 2 ? m2 : m3));
                if (candidate.Raw != 0 && candidate.Raw != victim.Raw && IsEntityAlive(frame, candidate))
                    return true;
            }
            return false;
        }

        internal static bool CollectLivingPresentMembers(
            Frame frame,
            out EntityRef a0,
            out EntityRef a1,
            out EntityRef a2,
            out EntityRef a3,
            out int activeCount)
        {
            a0 = default; a1 = default; a2 = default; a3 = default; activeCount = 0;
            if (!_enabled || !_routeActive || frame == null) return false;
            var spec = _activeSpawnedSpec;
            long spawnerRaw = Volatile.Read(ref _activeSpawnerHint);
            if (spec == null || spawnerRaw == 0) return false;
            if (!TryReadPresentSpawnerEntities(frame, new EntityRef { Raw = unchecked((ulong)spawnerRaw) },
                spec.DonorSpawnerNpcGuid, out var m0, out var m1, out var m2, out var m3, out int presentCount))
                return false;
            for (int i = 0; i < presentCount; ++i)
            {
                EntityRef candidate = i == 0 ? m0 : (i == 1 ? m1 : (i == 2 ? m2 : m3));
                if (!IsEntityAlive(frame, candidate)) continue;
                if (activeCount == 0) a0 = candidate;
                else if (activeCount == 1) a1 = candidate;
                else if (activeCount == 2) a2 = candidate;
                else if (activeCount == 3) a3 = candidate;
                activeCount++;
            }
            return true;
        }
        internal static void StopWithoutNativeReads()
        {
            _enabled = false;
            _routeActive = false;
            _activeSpecs = null;
            _activeSpawnedSpec = null;
            _activeMemberCount = 0;
        }
    }
}
