using System;
using System.Collections.Concurrent;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Farming
{
    public sealed partial class FarmingMod
    {
        private static int _pendingPlotSpawns;
        private static Action<string> _hubPlotReceipt;
        private static readonly Action<string> UnobservedPlot = _ => { };
        private static readonly ConcurrentQueue<PlotSpawnNotice> PendingPlotViews = new();

        private static int _farmableGroundIdx = -1;
        private static int _heroCompIdx = -1;
        private static int _transformCompIdx = -1;
        private static int _interactableCompIdx = -1;
        private static int _heroToolCompIdx = -1;

        private static int ResolveCompIdx(ref int cached, string name)
        {
            if (cached > 0) return cached;
            int idx = ComponentTypeId.GetComponentIndex(name);
            if (idx > 0) cached = idx;
            return idx;
        }

        private static unsafe T* TryGetCompPtr<T>(Frame f, EntityRef entity, ref int cachedIdx, string name) where T : unmanaged
        {
            if (f == null || !entity.IsValid) return null;
            int idx = ResolveCompIdx(ref cachedIdx, name);
            if (idx <= 0 || !f.Has(entity, idx)) return null;
            return (T*)f.GetPointer(entity, idx);
        }

        internal readonly struct TileVisualSnapshot
        {
            internal readonly FarmableTileState State;
            internal readonly long CropGuid;
            internal readonly bool IsWet;

            internal TileVisualSnapshot(FarmableTileState state, long cropGuid, bool isWet)
            {
                State = state;
                CropGuid = cropGuid;
                IsWet = isWet;
            }
        }

        private sealed class SpawnedPlotRecord
        {
            internal EntityRef Entity;
            internal long InstanceGuid;
            internal FarmableGroundStaticInstanceData StaticData;
            internal TileOffset[] Offsets;
            internal float CenterX, CenterY, CenterZ;
            internal float YawRadians;
            internal volatile TileVisualSnapshot[] LatestTiles;
            internal int SnapshotTick;
        }

        private sealed class PlotSpawnNotice
        {
            internal SpawnedPlotRecord Record;
        }

        // Prefix on FarmableGroundData.OnUpdateEntityInstance: enforces configured growth_rate_multiplier
        // on every FarmableGroundComponent before native growth simulation advances tiles.
        private static unsafe void BeforeFarmableGroundUpdate(Frame __0, FP __1, EntityRef __2)
        {
            if (!_enabled || __0 == null || !__2.IsValid) return;
            try
            {
                if (!Nrfw.FrameWriteGate.Allows(__0)) return;
                var fg = TryGetCompPtr<FarmableGroundComponent>(__0, __2, ref _farmableGroundIdx, "FarmableGroundComponent");
                if (fg == null) return;
                long desired = FarmingPolicy.GrowthMultiplierToFpRaw(_growthMultiplier);
                if (fg->GrowthRateMultiplier.RawValue != desired)
                    fg->GrowthRateMultiplier.RawValue = desired;
            }
            catch (Exception e) { Error("growth-rate", e); }
        }

        private static unsafe void ProcessPendingPlotSpawns(Frame f, EntityRef hero, FarmingSession session, bool? isOffline)
        {
            if (Volatile.Read(ref _pendingPlotSpawns) == 0 && Volatile.Read(ref _hubPlotReceipt) == null) return;
            var receipt = Interlocked.Exchange(ref _hubPlotReceipt, null);
            if (Interlocked.Exchange(ref _pendingPlotSpawns, 0) <= 0 && receipt == null) return;

            bool inCrucible = false;
            bool inCombat = false;
            try
            {
                if (RuntimeCharacterDataAPI.TryGetCharacterRef(f, hero, out RuntimeCharacterReference ch))
                    inCrucible = InfiniteDungeonAPI.IsPlayerInsideCrucibleArea(f, ch) || InfiniteDungeonAPI.IsPlayerInActiveRun(f, ch);
            }
            catch { }
            try
            {
                var hc = TryGetCompPtr<HeroComponent>(f, hero, ref _heroCompIdx, "HeroComponent");
                if (hc != null) inCombat = hc->IsInCombat();
            }
            catch { }

            if (!FarmingPolicy.CanSpawnPlotNow(_singleplayerOnly, isOffline, inCrucible, inCombat, hero.IsValid))
            {
                receipt?.Invoke(_lastHubFeedback = "拒绝：战斗、试炼或离线资格不满足");
                Write("plot spawn blocked by safety gate (inCrucible=" + inCrucible + " inCombat=" + inCombat + " offline=" + isOffline + ")");
                return;
            }

            try
            {
                SpawnFarmPlotInFrontOfHero(f, hero, session);
                receipt?.Invoke(_lastHubFeedback = "成功：农田地块已生成");
            }
            catch (Exception e)
            {
                receipt?.Invoke(_lastHubFeedback = "失败：" + e.Message);
                Error("spawn-plot", e);
            }
        }

        private static unsafe void SpawnFarmPlotInFrontOfHero(Frame f, EntityRef hero, FarmingSession session)
        {
            var fgData = Asset<FarmableGroundData>(f, FarmingPolicy.FarmableGroundDataGuid)
                ?? throw new InvalidOperationException("shipped FarmableGroundData missing");
            var storage = f.InstanceDataStorage ?? throw new InvalidOperationException("InstanceDataStorage missing");

            var heroTx = TryGetCompPtr<TransformComponent>(f, hero, ref _transformCompIdx, "TransformComponent");
            if (heroTx == null) throw new InvalidOperationException("hero TransformComponent missing");

            var heroPos = heroTx->RawPosition;
            var fwd2 = heroTx->GetForward2D();
            double fx = fwd2.X.RawValue / 65536.0;
            double fz = fwd2.Y.RawValue / 65536.0;
            double len = Math.Sqrt(fx * fx + fz * fz);
            if (len < 0.001) { fx = 0.0; fz = 1.0; }
            else { fx /= len; fz /= len; }

            double hx = heroPos.X.RawValue / 65536.0;
            double hy = heroPos.Y.RawValue / 65536.0;
            double hz = heroPos.Z.RawValue / 65536.0;
            double px = hx + fx * _spawnDistance;
            double py = hy;
            double pz = hz + fz * _spawnDistance;
            FP yaw = heroTx->Rotation;

            var spawnPos = new FPVector3
            {
                X = new FP { RawValue = (long)Math.Round(px * 65536.0) },
                Y = new FP { RawValue = (long)Math.Round(py * 65536.0) },
                Z = new FP { RawValue = (long)Math.Round(pz * 65536.0) },
            };

            double patchSize = fgData.PatchSize.RawValue > 0
                ? fgData.PatchSize.RawValue / 65536.0
                : FarmingPolicy.DefaultPatchSize;
            TileOffset[] offsets = FarmingPolicy.BuildTileOffsets(_gridWidth, _gridHeight, patchSize);
            var tileLocs = new Il2CppStructArray<FPVector2>(offsets.Length);
            for (int i = 0; i < offsets.Length; ++i)
            {
                tileLocs[i] = new FPVector2
                {
                    X = new FP { RawValue = (long)Math.Round(offsets[i].X * 65536.0) },
                    Y = new FP { RawValue = (long)Math.Round(offsets[i].Z * 65536.0) },
                };
            }

            int seq = ++session.NextPlotSequence;
            long instanceGuid = FarmingPolicy.DynamicPlotInstanceGuidBase + seq;

            // DisableSerialization = true guarantees dynamic mod plots are never written into the player's world save.
            var staticData = new FarmableGroundStaticInstanceData
            {
                EntityDataLink = new AssetRefEntityData { Id = MakeGuid(FarmingPolicy.FarmableGroundDataGuid) },
                Settings = new AssetRefFarmableGroundData { Id = MakeGuid(FarmingPolicy.FarmableGroundDataGuid) },
                InstanceGuid = instanceGuid,
                Name = "NRFWFarmPlot_" + seq,
                Position = spawnPos,
                Rotation = yaw,
                DisableSerialization = true,
                TileLocationsByIndex = tileLocs,
                ToolDurabilityDamagePerUse = 1,
            };

            var dataRef = storage.Add(staticData);
            var entity = InstantiationAPI.Create(
                f,
                default,
                fgData,
                spawnPos,
                yaw,
                new Il2CppSystem.Nullable<long>(instanceGuid),
                true,
                default);
            if (!entity.IsValid) throw new InvalidOperationException("InstantiationAPI.Create returned invalid EntityRef");

            // Bind LinkedEntityComponent so FarmableGroundData.PointToFarmTileIndex / Interact resolve TileLocationsByIndex.
            var linked = new LinkedEntityComponent { DataIndex = dataRef, Id = instanceGuid };
            f.Set(entity, linked);

            // Allocate FarmableTile array in the Quantum frame heap (matching FarmableGroundData.InitializeInstance).
            var fgComp = TryGetCompPtr<FarmableGroundComponent>(f, entity, ref _farmableGroundIdx, "FarmableGroundComponent");
            if (fgComp == null) throw new InvalidOperationException("FarmableGroundComponent missing on created plot");
            Ptr tilesPtr = f.HeapAllocateAndClear(offsets.Length * FarmingPolicy.FarmableTileNativeSize);
            fgComp->TilesLength = offsets.Length;
            fgComp->TilesMemory = tilesPtr;
            fgComp->GrowthRateMultiplier.RawValue = FarmingPolicy.GrowthMultiplierToFpRaw(_growthMultiplier);

            // Configure Box interaction trigger covering the entire farmable grid.
            var interactable = TryGetCompPtr<InteractableComponent>(f, entity, ref _interactableCompIdx, "InteractableComponent");
            if (interactable != null)
            {
                interactable->IsInteractable = true;
                interactable->SyncTriggerPosition(f);
                double halfW = (_gridWidth * patchSize) * 0.5 + 0.5;
                double halfH = (_gridHeight * patchSize) * 0.5 + 0.5;
                var shape = new PhysicsShapeConfig
                {
                    ColliderType = PhysicsColliderType.Box,
                    BoxExtents = new FPVector3
                    {
                        X = new FP { RawValue = (long)Math.Round(halfW * 65536.0) },
                        Y = new FP { RawValue = (long)Math.Round(1.5 * 65536.0) },
                        Z = new FP { RawValue = (long)Math.Round(halfH * 65536.0) },
                    },
                    Center = new FPVector3
                    {
                        X = default,
                        Y = new FP { RawValue = 32768L }, // 0.5m
                        Z = default,
                    },
                };
                interactable->SetTriggerShapeConfig(f, ref shape);
            }

            var rec = new SpawnedPlotRecord
            {
                Entity = entity,
                InstanceGuid = instanceGuid,
                StaticData = staticData,
                Offsets = offsets,
                CenterX = (float)px,
                CenterY = (float)py,
                CenterZ = (float)pz,
                YawRadians = (float)(yaw.RawValue / 65536.0),
                LatestTiles = new TileVisualSnapshot[offsets.Length],
            };
            session.Plots[entity.Raw] = rec;
            PendingPlotViews.Enqueue(new PlotSpawnNotice { Record = rec });

            Write("spawned FarmableGround entity=" + entity.Raw + " id=" + instanceGuid +
                  " tiles=" + offsets.Length + " (" + _gridWidth + "x" + _gridHeight + ")" +
                  " pos=(" + px.ToString("0.0") + "," + py.ToString("0.0") + "," + pz.ToString("0.0") + ")" +
                  " growth_x=" + _growthMultiplier.ToString("0.##"));
        }

        // Periodically snapshots each active FarmableGroundComponent's native FarmableTile[] array
        // so the Unity main thread can render tilled soil, wetness, and native 3D crop models without
        // dereferencing simulation memory from the render thread.
        private static unsafe void SnapshotPlotStates(Frame f, FarmingSession session)
        {
            if (session.Plots.Count == 0) return;
            var heap = f.Heap;
            if (heap == null) return;

            foreach (var rec in session.Plots.Values)
            {
                if (++rec.SnapshotTick % 4 != 0) continue;
                if (!EntityRefExtensions.ExistsAndNotPendingDestruction(rec.Entity, f)) continue;
                var fg = TryGetCompPtr<FarmableGroundComponent>(f, rec.Entity, ref _farmableGroundIdx, "FarmableGroundComponent");
                if (fg == null || fg->TilesLength <= 0 || fg->TilesMemory.Offset == 0) continue;

                void* rawPtr = heap.Void(fg->TilesMemory);
                if (rawPtr == null) continue;
                var tiles = (FarmableTile*)rawPtr;
                int count = Math.Min(fg->TilesLength, rec.Offsets.Length);
                var snap = new TileVisualSnapshot[count];
                for (int i = 0; i < count; ++i)
                {
                    var t = tiles[i];
                    snap[i] = new TileVisualSnapshot(t.State, t.CropData.Id.Value, t.WaterLevel.RawValue > 0);
                }
                rec.LatestTiles = snap;
            }
        }
    }
}
