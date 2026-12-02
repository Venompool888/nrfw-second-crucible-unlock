using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace BountiesWillem
{
    internal sealed class BountyHuntSnapshot
    {
        public string ActiveHuntKey = "";
        public string ActiveHuntName = "";
        public bool FirebombVariantActive;
        public bool Completed;
        public int DefeatedCount;
        public int TotalTargets;
        public int LastRewardCopper;
        public string LastBannerMessage = "";
        public ActiveTargetStatus[] Targets = Array.Empty<ActiveTargetStatus>();
    }

    internal static class BountyHuntRuntime
    {
        private readonly record struct SpawnRequest(string HuntKey, bool FirebombVariant);

        private static readonly ConcurrentQueue<SpawnRequest> PendingSpawns = new();
        private static volatile bool _cancelRequested;

        private static readonly object Sync = new();
        private static readonly ActiveHuntTracker Tracker = new();
        private static readonly HashSet<ulong> EphemeralEntities = new();
        private static readonly Dictionary<long, AssetRefEnemyWeaponData> SavedOffHandByAiGuid = new();
        private static readonly Dictionary<long, HumanoidEnemyAiControllerData> PatchedAiControllers = new();

        private static int _transformComponentIndex = -1;
        private static int _healthComponentIndex = -1;
        private static int _healthAmountOffset = -1;
        private static int _healthMaxAmountOffset = -1;
        private static bool _healthOffsetsValid;
        private static bool _indicesResolved;

        private static volatile BountyHuntSnapshot _snapshot = new();
        private static int _lastRewardCopper;
        private static string _lastBanner = "";

        internal static BountyHuntSnapshot CurrentSnapshot => _snapshot;

        internal static void RequestSpawn(string huntKey, bool firebombVariant)
        {
            PendingSpawns.Enqueue(new SpawnRequest(huntKey, firebombVariant));
        }

        internal static void RequestCancel() => _cancelRequested = true;

        internal static bool IsEphemeralEntity(ulong entityRaw)
        {
            if (entityRaw == 0) return false;
            lock (Sync)
            {
                return EphemeralEntities.Contains(entityRaw);
            }
        }

        internal static void ResetSession(Action<string> log)
        {
            while (PendingSpawns.TryDequeue(out _)) { }
            _cancelRequested = false;
            lock (Sync)
            {
                RestorePatchedAiControllers(log);
                Tracker.Reset();
                EphemeralEntities.Clear();
                _indicesResolved = false;
                _transformComponentIndex = -1;
                _healthComponentIndex = -1;
                _healthAmountOffset = -1;
                _healthMaxAmountOffset = -1;
                _healthOffsetsValid = false;
                _lastRewardCopper = 0;
                _lastBanner = "";
                PublishSnapshotLocked();
            }
        }

        internal static unsafe void TickOnFrame(Frame frame, EntityRef hero, bool isOffline, Action<string> log)
        {
            if (frame == null) return;

            if (_cancelRequested)
            {
                _cancelRequested = false;
                if (isOffline)
                    CancelActiveHunt(frame, log);
                else
                    SetBanner("仅单机模式支持取消或发起悬赏狩猎。");
            }

            while (PendingSpawns.TryDequeue(out var req))
            {
                if (!isOffline)
                {
                    SetBanner("联机模式已禁用悬赏刷怪（防同步分歧）。");
                    continue;
                }
                if (!hero.IsValid || !EntityRefExtensions.Exists(hero, frame))
                {
                    SetBanner("未检测到有效角色实体，请先进入游戏世界。");
                    continue;
                }
                TryStartHunt(frame, hero, req.HuntKey, req.FirebombVariant, log);
            }

            UpdateActiveHunt(frame, hero, isOffline, log);
        }

        // 6-arg SpawningAPI.SpawnEntity asserts Quantum.Assert.Always(frame.Exists(scopeEntity)) inside 0x185b47200.
        // Always resolve a live chunk scope entity (fallback: root integration group) before spawning.
        internal static EntityRef ResolveSpawnScopeEntity(Frame frame, EntityRef hero)
        {
            if (frame == null) return default;
            if (hero.IsValid && EntityRefExtensions.Exists(hero, frame))
            {
                EntityRef chunkScope = StreamingAPI.FindScopeEntityForChunkContainingEntity(frame, hero);
                if (chunkScope.IsValid && EntityRefExtensions.Exists(chunkScope, frame))
                    return chunkScope;
            }
            EntityRef rootScope = IntegrationAPI.GetRootIntegrationGroup(frame);
            if (rootScope.IsValid && EntityRefExtensions.Exists(rootScope, frame))
                return rootScope;
            return default;
        }

        private static void ResolveIndices(Frame frame, Action<string> log)
        {
            if (_indicesResolved) return;
            _transformComponentIndex = ComponentTypeId.GetComponentIndex("TransformComponent");
            _healthComponentIndex = ComponentTypeId.GetComponentIndex("HealthComponent");

            try
            {
                IntPtr healthClass = Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
                IntPtr fAmount = healthClass != IntPtr.Zero ? IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_amount") : IntPtr.Zero;
                IntPtr fMaxAmount = healthClass != IntPtr.Zero ? IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_maxAmount") : IntPtr.Zero;
                if (fAmount != IntPtr.Zero && fMaxAmount != IntPtr.Zero)
                {
                    int amountOff = checked((int)IL2CPP.il2cpp_field_get_offset(fAmount)) - 2 * IntPtr.Size;
                    int maxOff = checked((int)IL2CPP.il2cpp_field_get_offset(fMaxAmount)) - 2 * IntPtr.Size;
                    if (BountiesWillemPolicy.ValidateHealthComponentOffsets(amountOff, maxOff))
                    {
                        _healthAmountOffset = amountOff;
                        _healthMaxAmountOffset = maxOff;
                        _healthOffsetsValid = true;
                    }
                    else
                    {
                        log?.Invoke("health offset mismatch: runtime amount=0x" + amountOff.ToString("X") +
                                    " max=0x" + maxOff.ToString("X") + "; disabling raw HP read");
                    }
                }
            }
            catch (Exception ex)
            {
                log?.Invoke("health offset resolve failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            _indicesResolved = true;
        }

        private static unsafe void TryStartHunt(Frame frame, EntityRef hero, string huntKey, bool firebombVariant, Action<string> log)
        {
            var hunt = BountiesWillemPolicy.FindHunt(huntKey);
            if (hunt == null)
            {
                SetBanner("未找到悬赏配置：" + huntKey);
                return;
            }

            // Clean up previous active targets before starting a new hunt.
            CancelActiveHunt(frame, log);
            ResolveIndices(frame, log);

            EntityRef scopeEntity = ResolveSpawnScopeEntity(frame, hero);
            if (!scopeEntity.IsValid || !EntityRefExtensions.Exists(scopeEntity, frame))
            {
                SetBanner("当前区块未就绪（缺少有效 scopeEntity），暂不可发起悬赏。");
                log?.Invoke("bounty spawn aborted: no valid scopeEntity");
                return;
            }

            if (_transformComponentIndex <= 0 || !frame.Has(hero, _transformComponentIndex))
            {
                SetBanner("无法读取角色坐标，暂不可发起悬赏。");
                return;
            }

            var heroTransform = (TransformComponent*)frame.GetPointer(hero, _transformComponentIndex);
            if (heroTransform == null)
            {
                SetBanner("角色坐标指针为空，暂不可发起悬赏。");
                return;
            }

            FPVector3 heroPos = heroTransform->RawPosition;
            var fwd2 = heroTransform->GetForward2D();
            double fx = fwd2.X.RawValue / 65536.0;
            double fz = fwd2.Y.RawValue / 65536.0;
            double flen = Math.Sqrt(fx * fx + fz * fz);
            if (flen < 0.001) { fx = 0.0; fz = 1.0; }
            else { fx /= flen; fz /= flen; }
            double rx = fz;
            double rz = -fx;

            var offsets = BountiesWillemPolicy.ComputeSpawnOffsets(
                hunt.Targets.Length,
                BountiesWillemPolicy.DefaultSpawnDistanceMeters,
                BountiesWillemPolicy.DefaultDuoSpreadMeters);

            var spawned = new List<(ulong EntityRaw, string AssetName, long NpcGuid)>();

            lock (Sync)
            {
                for (int i = 0; i < hunt.Targets.Length; ++i)
                {
                    var target = hunt.Targets[i];
                    var npcObj = BountiesWillemMod.FindAsset<NpcData>(frame, target.NpcGuid);
                    if (npcObj == null)
                    {
                        log?.Invoke("bounty asset missing: " + target.AssetName + " (" + target.NpcGuid + ")");
                        continue;
                    }

                    long firebombGuid = BountiesWillemPolicy.ResolveFirebombOffHandGuid(target, firebombVariant);
                    if (firebombGuid > 0 && target.AiControllerGuid > 0)
                        TryApplyFirebombOffHand(frame, target.AiControllerGuid, firebombGuid, log);

                    double worldDx = fx * offsets[i].Dz + rx * offsets[i].Dx;
                    double worldDz = fz * offsets[i].Dz + rz * offsets[i].Dx;
                    FPVector3 desired = new FPVector3
                    {
                        X = new FP { RawValue = heroPos.X.RawValue + (long)Math.Round(worldDx * 65536.0) },
                        Y = heroPos.Y,
                        Z = new FP { RawValue = heroPos.Z.RawValue + (long)Math.Round(worldDz * 65536.0) },
                    };

                    FPVector3 probe = new FPVector3
                    {
                        X = desired.X,
                        Y = new FP { RawValue = desired.Y.RawValue + 2L * 65536L },
                        Z = desired.Z,
                    };
                    FPVector3 grounded = Physics.TryProjectToFloor(frame, probe, new FP { RawValue = 8L * 65536L }, out var floorHit)
                        ? floorHit
                        : SpawningAPI.SnapPositionToGround(frame, desired);
                    var npcRef = new AssetRefNpcData(new AssetGuid(target.NpcGuid));
                    EntityRef entity = SpawningAPI.SpawnEntity(
                        frame,
                        npcRef,
                        grounded,
                        default(FP),
                        scopeEntity,
                        EnemyDifficulty.Normal);

                    if (!entity.IsValid || !EntityRefExtensions.Exists(entity, frame))
                    {
                        log?.Invoke("bounty spawn failed: " + target.AssetName);
                        continue;
                    }

                    // Mark despawn-on-culled and register in our non-serialization filter so realm save stays clean.
                    SpawningAPI.AddDespawnOnCulledComponent(frame, entity);
                    EphemeralEntities.Add(entity.Raw);
                    spawned.Add((entity.Raw, target.AssetName, target.NpcGuid));
                    log?.Invoke("bounty spawned: " + target.AssetName + " entity=" + entity.Raw +
                                " scope=" + scopeEntity.Raw +
                                (firebombGuid > 0 ? " firebombOffHand=" + firebombGuid : ""));
                }

                if (spawned.Count == 0)
                {
                    RestorePatchedAiControllers(log);
                    _lastBanner = "刷出失败：目标资产在当前帧不可解析或地表投影失败。";
                    PublishSnapshotLocked();
                    return;
                }

                Tracker.Start(hunt, firebombVariant, spawned);
                _lastRewardCopper = 0;
                _lastBanner = "已发起悬赏：" + hunt.DisplayName +
                              (Tracker.FirebombVariantActive ? " [火焰弹变体]" : "") +
                              "（目标数 " + spawned.Count + "，非序列化临时实体）";
                PublishSnapshotLocked();
            }
        }

        private static unsafe void UpdateActiveHunt(Frame frame, EntityRef hero, bool isOffline, Action<string> log)
        {
            int rewardToGrant = 0;
            string completedName = "";

            lock (Sync)
            {
                if (Tracker.ActiveHunt == null || Tracker.Completed) return;
                ResolveIndices(frame, log);

                rewardToGrant = Tracker.UpdateTargets(entityRaw =>
                {
                    var e = new EntityRef { Raw = entityRaw };
                    if (!e.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(e, frame))
                        return (false, 0.0, 1.0);

                    if (_healthOffsetsValid && _healthComponentIndex > 0 && frame.Has(e, _healthComponentIndex))
                    {
                        var hpPtr = (byte*)frame.GetPointer(e, _healthComponentIndex);
                        if (hpPtr != null)
                        {
                            long curRaw = *(long*)(hpPtr + _healthAmountOffset);
                            long maxRaw = *(long*)(hpPtr + _healthMaxAmountOffset);
                            double cur = curRaw / 65536.0;
                            double max = maxRaw > 0 ? maxRaw / 65536.0 : 1.0;
                            return (true, cur, max);
                        }
                    }
                    return (true, 1.0, 1.0);
                });

                if (rewardToGrant > 0)
                {
                    completedName = Tracker.ActiveHunt.DisplayName;
                    _lastRewardCopper = rewardToGrant;
                    RestorePatchedAiControllers(log);
                    foreach (var t in Tracker.Targets)
                        EphemeralEntities.Remove(t.EntityRaw);
                }

                PublishSnapshotLocked();
            }

            if (rewardToGrant > 0 && isOffline && hero.IsValid && EntityRefExtensions.Exists(hero, frame))
            {
                try
                {
                    InventoryAPI.AddGold(frame, hero, rewardToGrant, NewInventoryItemSource.Loot, true);
                    log?.Invoke("bounty completed: " + completedName + "; granted gold=" + rewardToGrant + " copper");
                    SetBanner("悬赏完成！" + completedName + " 已击败，发放奖励 " + BountiesWillemPolicy.FormatCurrency(rewardToGrant) + "。");
                }
                catch (Exception ex)
                {
                    log?.Invoke("bounty reward grant failed: " + ex.GetType().Name + ": " + ex.Message);
                    SetBanner("悬赏完成：" + completedName + " 已击败（金币发放异常，详见日志）。");
                }
            }
        }

        private static void CancelActiveHunt(Frame frame, Action<string> log)
        {
            lock (Sync)
            {
                foreach (var t in Tracker.Targets)
                {
                    var e = new EntityRef { Raw = t.EntityRaw };
                    if (e.IsValid && EntityRefExtensions.Exists(e, frame))
                    {
                        try { EntityRefExtensions.Destroy(e, frame); }
                        catch { }
                    }
                    EphemeralEntities.Remove(t.EntityRaw);
                }
                RestorePatchedAiControllers(log);
                bool hadHunt = Tracker.ActiveHunt != null;
                Tracker.Reset();
                if (hadHunt)
                {
                    _lastBanner = "已撤回当前悬赏目标并恢复原始 AI 武器配置。";
                    log?.Invoke("bounty hunt cancelled and cleaned up");
                }
                PublishSnapshotLocked();
            }
        }

        private static void TryApplyFirebombOffHand(Frame frame, long aiControllerGuid, long firebombWeaponGuid, Action<string> log)
        {
            try
            {
                var ai = BountiesWillemMod.FindAsset<HumanoidEnemyAiControllerData>(frame, aiControllerGuid);
                var weapon = BountiesWillemMod.FindAsset<EnemyWeaponData>(frame, firebombWeaponGuid);
                if (ai == null || weapon == null) return;

                if (!SavedOffHandByAiGuid.ContainsKey(aiControllerGuid))
                    SavedOffHandByAiGuid[aiControllerGuid] = ai.OffHandItem;

                ai.OffHandItem = new AssetRefEnemyWeaponData(new AssetGuid(firebombWeaponGuid));
                PatchedAiControllers[aiControllerGuid] = ai;
                log?.Invoke("applied firebomb offhand " + firebombWeaponGuid + " to AI " + aiControllerGuid);
            }
            catch (Exception ex)
            {
                log?.Invoke("firebomb offhand attach skipped: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void RestorePatchedAiControllers(Action<string> log)
        {
            if (PatchedAiControllers.Count == 0) return;
            foreach (var pair in PatchedAiControllers)
            {
                try
                {
                    if (SavedOffHandByAiGuid.TryGetValue(pair.Key, out var original))
                        pair.Value.OffHandItem = original;
                }
                catch (Exception ex)
                {
                    log?.Invoke("restore AI offhand error: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            PatchedAiControllers.Clear();
            SavedOffHandByAiGuid.Clear();
        }

        private static void SetBanner(string message)
        {
            lock (Sync)
            {
                _lastBanner = message ?? "";
                PublishSnapshotLocked();
            }
        }

        private static void PublishSnapshotLocked()
        {
            var targetsCopy = new ActiveTargetStatus[Tracker.Targets.Count];
            for (int i = 0; i < targetsCopy.Length; ++i)
                targetsCopy[i] = Tracker.Targets[i];

            _snapshot = new BountyHuntSnapshot
            {
                ActiveHuntKey = Tracker.ActiveHunt?.Key ?? "",
                ActiveHuntName = Tracker.ActiveHunt?.DisplayName ?? "",
                FirebombVariantActive = Tracker.FirebombVariantActive,
                Completed = Tracker.Completed,
                DefeatedCount = Tracker.DefeatedCount,
                TotalTargets = Tracker.TotalTargets,
                LastRewardCopper = _lastRewardCopper,
                LastBannerMessage = _lastBanner,
                Targets = targetsCopy,
            };
        }
    }
}
