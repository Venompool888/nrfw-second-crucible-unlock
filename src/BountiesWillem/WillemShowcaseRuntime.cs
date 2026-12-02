using System;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace BountiesWillem
{
    internal sealed class WillemShowcaseSnapshot
    {
        public bool Probed;
        public bool NpcWillemInFrame;
        public bool NpcWillemSewersInFrame;
        public bool WillemViewInFrame;
        public bool WillemSewersViewInFrame;
        public WillemMode ResolvedMode = WillemMode.DegradedReadOnly;
        public bool ActiveShowcaseSpawned;
        public string ActiveShowcaseKind = "无";
        public ulong ActiveQuantumEntityRaw;
        public string StatusMessage = "尚未探测资产（进入单机世界后自动核验）。";
    }

    internal static class WillemShowcaseRuntime
    {
        private static volatile bool _summonRequested;
        private static Action<string> _summonReceipt;
        private static volatile bool _dismissRequested;
        private static volatile WillemVariant _requestedVariant = WillemVariant.SacramentFarmer;

        private static readonly object Sync = new();
        private static ulong _spawnedEntityRaw;
        private static bool _probed;
        private static bool _npcWillemOk;
        private static bool _npcWillemSewersOk;
        private static bool _viewWillemOk;
        private static bool _viewSewersOk;
        private static int _transformIdx = -1;
        private static int _npcAttachmentIdx = -1;
        private static bool _indicesResolved;

        // Unity main-thread Addressables visual fallback state (only used if Quantum NPC showcase is unavailable).
        private static bool _fallbackLoadRequested;
        private static WillemVariant _fallbackVariant;
        private static Vector3 _fallbackSpawnPosition;
        private static bool _hasFallbackHandle;
        private static AsyncOperationHandle<GameObject> _fallbackHandle;
        private static GameObject _fallbackInstance;

        private static volatile WillemShowcaseSnapshot _snapshot = new();
        private static string _statusMessage = "尚未探测资产（进入单机世界后自动核验）。";

        internal static WillemShowcaseSnapshot CurrentSnapshot => _snapshot;

        private static readonly Action<string> UnobservedSummon = _ => { };
        internal static bool RequestSummon(WillemVariant variant)
        {
            var receipt = Nrfw.Ui.HubActionReceipt.Capture("bounties_willem/summon_willem") ?? UnobservedSummon;
            if (System.Threading.Interlocked.CompareExchange(ref _summonReceipt, receipt, null) != null)
            {
                receipt("拒绝：上一次召唤仍在处理中");
                return false;
            }
            _requestedVariant = variant;
            _summonRequested = true;
            return true;
        }

        internal static void RequestDismiss() => _dismissRequested = true;

        internal static bool IsTrackedWillemEntity(ulong entityRaw)
        {
            if (entityRaw == 0) return false;
            lock (Sync) { return _spawnedEntityRaw == entityRaw; }
        }

        internal static void ResetSession()
        {
            System.Threading.Interlocked.Exchange(ref _summonReceipt, null)?.Invoke("拒绝：世界已切换");
            _summonRequested = false;
            _dismissRequested = false;
            lock (Sync)
            {
                _spawnedEntityRaw = 0;
                _probed = false;
                _npcWillemOk = false;
                _npcWillemSewersOk = false;
                _viewWillemOk = false;
                _viewSewersOk = false;
                _indicesResolved = false;
                _transformIdx = -1;
                _npcAttachmentIdx = -1;
                _fallbackLoadRequested = false;
                _statusMessage = "会话已重置，等待进入世界后探测 Willem 资产。";
                PublishSnapshotLocked();
            }
            CleanupUnityFallback();
        }

        internal static unsafe void TickOnFrame(Frame frame, EntityRef hero, bool isOffline, Action<string> log)
        {
            if (frame == null) return;

            if (!_probed)
                ProbeAssets(frame, log);

            if (_dismissRequested)
            {
                _dismissRequested = false;
                _summonRequested = false;
                FinishSummon("拒绝：召唤已取消");
                DismissQuantumWillem(frame, log);
                _fallbackLoadRequested = false;
            }

            if (_summonRequested)
            {
                _summonRequested = false;
                if (!isOffline)
                {
                    SetStatus("仅单机模式支持召唤 Willem 安全展示实体。");
                    return;
                }
                if (!hero.IsValid || !EntityRefExtensions.Exists(hero, frame))
                {
                    SetStatus("未找到有效角色实体，请先进入游戏世界。");
                    return;
                }
                try { TrySummonShowcase(frame, hero, _requestedVariant, log); }
                catch (Exception e) { FinishSummon("失败：" + e.Message); throw; }
            }

            // Refresh survival of tracked Quantum showcase entity.
            lock (Sync)
            {
                if (_spawnedEntityRaw != 0)
                {
                    var e = new EntityRef { Raw = _spawnedEntityRaw };
                    if (!e.IsValid || !EntityRefExtensions.Exists(e, frame))
                    {
                        _spawnedEntityRaw = 0;
                        _statusMessage = "Willem 展示实体已被卸载或回收。";
                        PublishSnapshotLocked();
                    }
                }
            }
        }

        // Main-thread Unity update for Addressables fallback preview (if Quantum showcase fell back).
        internal static void TickOnMainThread(Action<string> log)
        {
            if (_dismissRequested)
                CleanupUnityFallback();

            bool startLoad = false;
            WillemVariant variant = WillemVariant.SacramentFarmer;
            Vector3 pos = Vector3.zero;
            lock (Sync)
            {
                if (_fallbackLoadRequested)
                {
                    _fallbackLoadRequested = false;
                    startLoad = true;
                    variant = _fallbackVariant;
                    pos = _fallbackSpawnPosition;
                }
            }

            if (startLoad)
            {
                CleanupUnityFallback();
                string address = BountiesWillemPolicy.ResolveWillemPrefabAddress(variant);
                try
                {
                    Il2CppSystem.Object key = address;
                    _fallbackHandle = Addressables.LoadAssetAsync<GameObject>(key);
                    _hasFallbackHandle = true;
                    _fallbackSpawnPosition = pos;
                    SetStatus("正在通过 Addressables 只读加载 Willem 预制体：" + address, terminal: false);
                    log?.Invoke("willem fallback Addressables load started: " + address);
                }
                catch (Exception ex)
                {
                    _hasFallbackHandle = false;
                    SetStatus("Willem 预制体降级加载失败（安全保护已拦截）：" + ex.GetType().Name);
                    log?.Invoke("willem fallback load failed safely: " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            if (_hasFallbackHandle && _fallbackInstance == null && _fallbackHandle.IsDone)
            {
                try
                {
                    if (_fallbackHandle.Status == AsyncOperationStatus.Succeeded && _fallbackHandle.Result != null)
                    {
                        _fallbackInstance = UnityEngine.Object.Instantiate(_fallbackHandle.Result, _fallbackSpawnPosition, Quaternion.identity);
                        _fallbackInstance.name = "NRFW_Willem_SafeShowcase";
                        SetStatus("已通过 Addressables 实例化只读 Willem 模型展示（无交互、无存档写入）。");
                        log?.Invoke("willem fallback prefab instantiated safely");
                    }
                    else
                    {
                        CleanupUnityFallback();
                        SetStatus("Addressables 未返回有效 Willem 预制体，已诚实降级为只读状态。");
                        log?.Invoke("willem fallback handle did not succeed; degraded read-only");
                    }
                }
                catch (Exception ex)
                {
                    CleanupUnityFallback();
                    SetStatus("Willem 预制体实例化异常，已诚实降级：" + ex.GetType().Name);
                    log?.Invoke("willem fallback instantiate error: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }

        private static void ProbeAssets(Frame frame, Action<string> log)
        {
            bool npcOk = false, sewersOk = false, viewOk = false, sewersViewOk = false;
            try { npcOk = BountiesWillemMod.FindAsset<NpcData>(frame, BountiesWillemPolicy.NpcWillemGuid) != null; } catch { }
            try { sewersOk = BountiesWillemMod.FindAsset<NpcData>(frame, BountiesWillemPolicy.NpcWillemSewersGuid) != null; } catch { }
            try { viewOk = BountiesWillemMod.FindAsset<AssetObject>(frame, BountiesWillemPolicy.WillemViewDataGuid) != null; } catch { }
            try { sewersViewOk = BountiesWillemMod.FindAsset<AssetObject>(frame, BountiesWillemPolicy.WillemSewersViewDataGuid) != null; } catch { }

            lock (Sync)
            {
                _probed = true;
                _npcWillemOk = npcOk;
                _npcWillemSewersOk = sewersOk;
                _viewWillemOk = viewOk;
                _viewSewersOk = sewersViewOk;
                var mode = BountiesWillemPolicy.EvaluateWillemMode(npcOk, viewOk, prefabAddressAvailable: true);
                _statusMessage = mode == WillemMode.SafeShowcaseNpc
                    ? "探测通过：npcWillem 与 willemViewData 均可解析（原生商店因 L1–L3 活动已剥离而保持禁用，仅开放安全展示）。"
                    : "Quantum 资产未解析，将自动降级为 Addressables 只读展示或安全只读状态。";
                PublishSnapshotLocked();
            }
            log?.Invoke("willem probe: npcWillem=" + npcOk + " npcWillemSewers=" + sewersOk +
                        " view=" + viewOk + " sewersView=" + sewersViewOk);
        }

        private static unsafe void TrySummonShowcase(Frame frame, EntityRef hero, WillemVariant variant, Action<string> log)
        {
            DismissQuantumWillem(frame, log);
            if (!_indicesResolved)
            {
                _transformIdx = ComponentTypeId.GetComponentIndex("TransformComponent");
                _npcAttachmentIdx = ComponentTypeId.GetComponentIndex("NpcAttachmentComponent");
                _indicesResolved = true;
            }

            if (_transformIdx <= 0 || !frame.Has(hero, _transformIdx))
            {
                SetStatus("无法读取角色坐标，暂不可召唤 Willem 展示。");
                return;
            }

            var heroTf = (TransformComponent*)frame.GetPointer(hero, _transformIdx);
            if (heroTf == null)
            {
                SetStatus("角色坐标指针为空。");
                return;
            }

            FPVector3 heroPos = heroTf->RawPosition;
            var fwd2 = heroTf->GetForward2D();
            double fx = fwd2.X.RawValue / 65536.0;
            double fz = fwd2.Y.RawValue / 65536.0;
            double flen = Math.Sqrt(fx * fx + fz * fz);
            if (flen < 0.001) { fx = 0.0; fz = 1.0; }
            else { fx /= flen; fz /= flen; }

            FPVector3 desired = new FPVector3
            {
                X = new FP { RawValue = heroPos.X.RawValue + (long)Math.Round(fx * 3.0 * 65536.0) },
                Y = heroPos.Y,
                Z = new FP { RawValue = heroPos.Z.RawValue + (long)Math.Round(fz * 3.0 * 65536.0) },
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

            long npcGuid = BountiesWillemPolicy.ResolveWillemNpcGuid(variant);
            long viewGuid = BountiesWillemPolicy.ResolveWillemViewGuid(variant);
            bool npcReady = BountiesWillemMod.FindAsset<NpcData>(frame, npcGuid) != null;
            bool viewReady = BountiesWillemMod.FindAsset<AssetObject>(frame, viewGuid) != null;
            EntityRef scopeEntity = BountyHuntRuntime.ResolveSpawnScopeEntity(frame, hero);

            if (npcReady && viewReady && scopeEntity.IsValid && EntityRefExtensions.Exists(scopeEntity, frame))
            {
                try
                {
                    EntityRef spawned = SpawningAPI.SpawnEntity(
                        frame,
                        new AssetRefNpcData(new AssetGuid(npcGuid)),
                        grounded,
                        default(FP),
                        scopeEntity,
                        EnemyDifficulty.Normal);

                    if (spawned.IsValid && EntityRefExtensions.Exists(spawned, frame))
                    {
                        // CRITICAL SAFETY: Strip InteractionController on spawned showcase Willem so the player
                        // can NEVER trigger the stripped L1-L3 VendorRestock activities or empty L4-L6 loot tables.
                        if (_npcAttachmentIdx > 0 && frame.Has(spawned, _npcAttachmentIdx))
                        {
                            var attach = (byte*)frame.GetPointer(spawned, _npcAttachmentIdx);
                            if (attach != null)
                                *(InteractionControllerDataRef*)(attach + BountiesWillemPolicy.NpcAttachmentInteractionControllerOffset) = default;
                        }

                        SpawningAPI.AddDespawnOnCulledComponent(frame, spawned);
                        lock (Sync)
                        {
                            _spawnedEntityRaw = spawned.Raw;
                            _statusMessage = "已召唤 Willem 安全展示实体（" +
                                             (variant == WillemVariant.Sewers ? "下水道版" : "圣礼城农夫版") +
                                             "，已屏蔽已剥离商店交互，非序列化）。";
                            PublishSnapshotLocked();
                        }
                        FinishSummon("成功：安全展示实体已生成");
                        log?.Invoke("willem safe showcase spawned: variant=" + variant + " entity=" + spawned.Raw + " (interaction cleared)");
                        return;
                    }
                }
                catch (Exception ex)
                {
                    log?.Invoke("willem Quantum spawn failed, falling back to visual prefab: " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            // Graceful fallback to read-only Addressables prefab showcase.
            lock (Sync)
            {
                _fallbackVariant = variant;
                _fallbackSpawnPosition = new Vector3(
                    (float)(grounded.X.RawValue / 65536.0),
                    (float)(grounded.Y.RawValue / 65536.0),
                    (float)(grounded.Z.RawValue / 65536.0));
                _fallbackLoadRequested = true;
                _statusMessage = "Quantum NPC 未能直接构造，切换至 Addressables 只读模型降级路径...";
                PublishSnapshotLocked();
            }
        }

        private static void DismissQuantumWillem(Frame frame, Action<string> log)
        {
            ulong existing;
            lock (Sync)
            {
                existing = _spawnedEntityRaw;
                _spawnedEntityRaw = 0;
            }
            if (existing != 0)
            {
                var e = new EntityRef { Raw = existing };
                if (e.IsValid && EntityRefExtensions.Exists(e, frame))
                {
                    try { EntityRefExtensions.Destroy(e, frame); }
                    catch { }
                }
                log?.Invoke("willem showcase entity dismissed: " + existing);
            }
            SetStatus("已收回 Willem 展示实体。", terminal: false);
        }

        private static void CleanupUnityFallback()
        {
            if (_fallbackInstance != null)
            {
                try { UnityEngine.Object.Destroy(_fallbackInstance); } catch { }
                _fallbackInstance = null;
            }
            if (_hasFallbackHandle)
            {
                try { Addressables.Release(_fallbackHandle); } catch { }
                _hasFallbackHandle = false;
            }
        }

        private static void FinishSummon(string msg) => System.Threading.Interlocked.Exchange(ref _summonReceipt, null)?.Invoke(msg);

        private static void SetStatus(string msg, bool terminal = true)
        {
            lock (Sync)
            {
                if (terminal) FinishSummon(msg);
                _statusMessage = msg ?? "";
                PublishSnapshotLocked();
            }
        }

        private static void PublishSnapshotLocked()
        {
            var mode = BountiesWillemPolicy.EvaluateWillemMode(_npcWillemOk, _viewWillemOk, prefabAddressAvailable: true);
            bool hasFallbackObj = _fallbackInstance != null;
            _snapshot = new WillemShowcaseSnapshot
            {
                Probed = _probed,
                NpcWillemInFrame = _npcWillemOk,
                NpcWillemSewersInFrame = _npcWillemSewersOk,
                WillemViewInFrame = _viewWillemOk,
                WillemSewersViewInFrame = _viewSewersOk,
                ResolvedMode = mode,
                ActiveShowcaseSpawned = _spawnedEntityRaw != 0 || hasFallbackObj,
                ActiveShowcaseKind = _spawnedEntityRaw != 0
                    ? "Quantum 安全展示 NPC（无商店交互）"
                    : (hasFallbackObj ? "Addressables 只读预制体" : "无"),
                ActiveQuantumEntityRaw = _spawnedEntityRaw,
                StatusMessage = _statusMessage,
            };
        }
    }
}
