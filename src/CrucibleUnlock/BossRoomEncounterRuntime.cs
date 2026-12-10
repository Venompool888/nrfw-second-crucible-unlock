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

        private static volatile bool _enabled;
        private static volatile bool _routeActive;
        private static BossRoomEncounterSpec[] _activeSpecs;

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

        internal static unsafe void Install(PatchOwner owner)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if (_enabled) throw new InvalidOperationException("Boss-room encounter hooks are already installed.");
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
                nameof(PositionMember),
                nameof(TryReadReplacementGroup),
                nameof(TryReadPresentSpawnerEntities),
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
            _activeSpecs = null;
            Volatile.Write(ref _activeSpawnerHint, 0L);
            _spawnLogs = 0;
            _errorLogs = 0;
            _mismatchLogs = 0;
            Volatile.Write(ref _mismatchReported, 0);
            _keepAliveLogs = 0;
            Volatile.Write(ref _lastKeepAliveLiving, -1);
        }

        internal static void PrepareGame(Frame frame, BossRoomEncounterSpec[] specs)
        {
            ResetGame();
            if (!_enabled || frame == null || specs == null || specs.Length == 0) return;

            int spawnerIndex = ComponentTypeId.GetComponentIndex("NpcSpawnerComponent");
            if (spawnerIndex <= 0) throw new InvalidOperationException("NpcSpawnerComponent index unavailable.");
            Volatile.Write(ref _npcSpawnerIndex, spawnerIndex);

            int transformIndex = ComponentTypeId.GetComponentIndex("TransformComponent");
            if (transformIndex <= 0) throw new InvalidOperationException("TransformComponent index unavailable.");
            Volatile.Write(ref _transformIndex, transformIndex);

            int healthIndex = ComponentTypeId.GetComponentIndex("HealthComponent");
            if (healthIndex <= 0) throw new InvalidOperationException("HealthComponent index unavailable.");
            Volatile.Write(ref _healthIndex, healthIndex);

            for (int s = 0; s < specs.Length; ++s)
            {
                var spec = specs[s];
                if (!BossRoomEncounterPolicy.ValidateSpec(spec, out string err))
                    throw new InvalidOperationException("Invalid BossRoomEncounterSpec: " + err);
                for (int m = 0; m < spec.Members.Length; ++m)
                {
                    if (!ThirdTrialRuntime.TryGetNpc(frame, spec.Members[m].ProfileKey, out var npc) || npc.Id.Value == 0)
                        throw new InvalidOperationException($"Boss room '{spec.Id}' member profile not ready: {spec.Members[m].ProfileKey}");
                }
            }

            _activeSpecs = specs;
            _routeActive = true;
            TrialRepairLog.Write("[boss-room] prepared " + specs.Length + " encounter replacement spec(s)");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe bool BeforeBossSpawnerUpdate(BossEnemySpawnerOverride __instance, Frame __0, FP __1, EntityRef __2) =>
            HandleBeforeBossSpawnerUpdate(__instance, __0, __2);

        private static unsafe bool HandleBeforeBossSpawnerUpdate(BossEnemySpawnerOverride spawnerData, Frame frame, EntityRef spawner)
        {
            if (!_enabled || !_routeActive || spawnerData == null || frame == null || spawner.Raw == 0 || !CrucibleOnlineGate.IsAllowed(frame)) return true;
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
            if (!_enabled || !_routeActive || spawnerData == null || frame == null || spawner.Raw == 0 || !CrucibleOnlineGate.IsAllowed(frame)) return true;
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
            int count = spec.Members.Length;
            var npcRefs = new AssetRefNpcData[count];
            for (int i = 0; i < count; ++i)
            {
                if (!ThirdTrialRuntime.TryGetNpc(frame, spec.Members[i].ProfileKey, out npcRefs[i]))
                {
                    ReportError(frame, $"ERROR boss-room '{spec.Id}' profile '{spec.Members[i].ProfileKey}' not ready at spawner={spawner.Raw}; native kept");
                    return false;
                }
            }

            NpcSpawnerData.DestroyAllMinions(frame, spawner);
            *(EntityRef*)(spawnerPtr + _offsetNpcSpawnerMainNpcEntity) = default;
            *(long*)(spawnerPtr + _offsetNpcSpawnerNpcGuid) = spawnerNpcGuid;
            *(int*)(spawnerPtr + _offsetNpcSpawnerState) = BossRoomEncounterPolicy.BossSpawnerNativeSpawnedState;
            *(long*)(spawnerPtr + _offsetNpcSpawnerSpawningTime) = 0;

            var spawned = new EntityRef[count];
            for (int i = 0; i < count; ++i)
            {
                spawned[i] = SpawningAPI.SpawnEntity(frame, spawner, npcRefs[i], difficulty, i > 0);
                if (spawned[i].Raw == 0)
                {
                    NpcSpawnerData.DestroyAllSpawnedEntities(frame, spawner);
                    *(int*)(spawnerPtr + _offsetNpcSpawnerState) = 0;
                    *(int*)(spawnerPtr + _offsetNpcSpawnerSpawned) = 0;
                    ReportError(frame, $"ERROR boss-room '{spec.Id}' spawn incomplete at index {i}/{count} spawner={spawner.Raw}; native fallback");
                    return false;
                }
            }

            var finalPositions = new FPVector3[count];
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

            Volatile.Write(ref _activeSpawnerHint, unchecked((long)spawner.Raw));
            Volatile.Write(ref _mismatchReported, 0);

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
            var highProbe = new FPVector3 { X = desired.X, Y = FP.FromRaw(yRaw + BossRoomEncounterPolicy.GroundSnapHighLiftRaw), Z = desired.Z };
            FPVector3 highSnapped = highProbe;
            try { highSnapped = SpawningAPI.SnapPositionToGround(frame, highProbe); }
            catch (Exception) { }
            var lowProbe = new FPVector3 { X = desired.X, Y = FP.FromRaw(yRaw + BossRoomEncounterPolicy.GroundSnapLowLiftRaw), Z = desired.Z };
            FPVector3 lowSnapped = lowProbe;
            if (highSnapped.Y.RawValue >= highProbe.Y.RawValue)
            {
                try { lowSnapped = SpawningAPI.SnapPositionToGround(frame, lowProbe); }
                catch (Exception) { }
            }
            int stage = BossRoomEncounterPolicy.SelectGroundSnapStage(
                highProbe.Y.RawValue, highSnapped.Y.RawValue, lowProbe.Y.RawValue, lowSnapped.Y.RawValue);
            FPVector3 snapped = stage == 1 ? highSnapped : (stage == 2 ? lowSnapped : desired);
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
            if (!_enabled || !_routeActive || director == null || frame == null || !CrucibleOnlineGate.IsAllowed(frame)) return;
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
            if (!_enabled || !_routeActive || !result || director == null || frame == null || !CrucibleOnlineGate.IsAllowed(frame)) return;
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
                    return;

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

        internal static void StopWithoutNativeReads()
        {
            _enabled = false;
            _routeActive = false;
            _activeSpecs = null;
        }
    }
}
