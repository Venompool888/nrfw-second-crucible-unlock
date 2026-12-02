using System;
using Il2CppQuantum;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace BountiesWillem;

internal sealed record WillemShowcaseSnapshot(bool Probed = false, bool NpcWillemInFrame = false,
    bool NpcWillemSewersInFrame = false, bool WillemViewInFrame = false, bool WillemSewersViewInFrame = false,
    WillemMode ResolvedMode = WillemMode.DegradedReadOnly, string ActiveShowcaseKind = "无", string StatusMessage = "等待进入世界");

internal static class WillemShowcaseRuntime
{
    private static volatile WillemShowcaseSnapshot snapshot = new();
    internal static WillemShowcaseSnapshot CurrentSnapshot => snapshot;
    private static ulong owned, shown;
    private static int transform, attachment;
    private static bool retiring;
    internal static bool HasOwned => owned != 0;
    internal static bool IsTrackedWillemEntity(ulong raw) => raw != 0 && raw == owned;

    // Only these managed coordinates cross threads. Identity distinguishes successive loads of the same variant.
    private sealed record Preview(SessionBinding Binding, WillemVariant Variant, float X, float Y, float Z);
    private static Preview desired;
    // Main-thread only (under the lifecycle lock, including final unload).
    private static Preview loading;
    private static bool hasHandle;
    private static AsyncOperationHandle<GameObject> handle;
    private static GameObject instance;
    private static Action<string> previewReceipt;
    internal static bool AwaitingPreview => desired != null;
    internal static void InvalidatePreview() { desired = null; FinishPreview("拒绝：展示已取消"); }
    private static void FinishPreview(string message) { var receipt = previewReceipt; previewReceipt = null; receipt?.Invoke(message); }
    internal static void ResetSession()
    {
        InvalidatePreview(); owned = shown = 0; retiring = false; transform = attachment = 0; snapshot = new();
    }
    internal static void Tick(Frame f, Action<string> log)
    {
        if (retiring) Dismiss(f,log);
        if (owned != 0 && !EntityRefExtensions.Exists(new EntityRef { Raw = owned }, f))
        {
            owned = shown = 0; snapshot = snapshot with { ActiveShowcaseKind = "无", StatusMessage = "展示实体已卸载" };
        }
        if (snapshot.Probed) return;
        bool npc = BountiesWillemMod.FindAsset<NpcData>(f,BountiesWillemPolicy.NpcWillemGuid) != null;
        bool sewers = BountiesWillemMod.FindAsset<NpcData>(f,BountiesWillemPolicy.NpcWillemSewersGuid) != null;
        bool view = BountiesWillemMod.FindAsset<AssetObject>(f,BountiesWillemPolicy.WillemViewDataGuid) != null;
        bool sewerView = BountiesWillemMod.FindAsset<AssetObject>(f,BountiesWillemPolicy.WillemSewersViewDataGuid) != null;
        snapshot = snapshot with { Probed = true, NpcWillemInFrame = npc, NpcWillemSewersInFrame = sewers,
            WillemViewInFrame = view, WillemSewersViewInFrame = sewerView, ResolvedMode = BountiesWillemPolicy.EvaluateWillemMode(npc,view,true) };
        log("willem probe npc=" + npc + " view=" + view + " sewers=" + sewers + "/" + sewerView);
    }
    internal static void Dismiss(Frame f, Action<string> log)
    {
        InvalidatePreview(); shown = 0; retiring = HasOwned;
        snapshot = snapshot with { ActiveShowcaseKind = "无", StatusMessage = retiring ? "回收待确认；仍拦截存档" : "已收回" };
        if (!retiring || !BountyHuntRuntime.DestroyAndVerify(f,owned)) return;
        log("willem dismissed entity=" + owned); retiring = false; owned = 0;
        snapshot = snapshot with { StatusMessage = "已确认展示实体消失" };
    }
    internal static unsafe void Summon(Frame f, EntityRef hero, WillemVariant variant, SessionBinding binding, Action<string> log, Action<string> receipt)
    {
        Dismiss(f,log);
        if (HasOwned) { receipt?.Invoke("拒绝：旧实体仍在回收"); return; }
        if (transform <= 0) transform = ComponentTypeId.GetComponentIndex("TransformComponent");
        if (attachment <= 0) attachment = ComponentTypeId.GetComponentIndex("NpcAttachmentComponent");
        var pos = BountyHuntRuntime.Position(f,hero,transform,0,3);
        long npc = BountiesWillemPolicy.ResolveWillemNpcGuid(variant);
        var scope = BountyHuntRuntime.ResolveSpawnScopeEntity(f,hero);
        var preview = new Preview(binding,variant,pos.X.RawValue/65536f,pos.Y.RawValue/65536f,pos.Z.RawValue/65536f);
        if (attachment > 0 && scope.IsValid && BountiesWillemMod.FindAsset<NpcData>(f,npc) != null &&
            BountiesWillemMod.FindAsset<AssetObject>(f,BountiesWillemPolicy.ResolveWillemViewGuid(variant)) != null)
        {
            try
            {
                var e = SpawningAPI.SpawnEntity(f,new AssetRefNpcData(new AssetGuid(npc)),pos,default,scope,EnemyDifficulty.Normal);
                owned = e.Raw;
                if (!e.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(e,f) || !f.Has(e,attachment)) throw new InvalidOperationException("missing Willem attachment");
                var ptr = (NpcAttachmentComponent*)f.GetPointer(e,attachment);
                if (ptr == null) throw new InvalidOperationException("null Willem attachment");
                ptr->InteractionController = default;
                SpawningAPI.AddDespawnOnCulledComponent(f,e);
                // A structural change can relocate a component; read back through a fresh pointer.
                ptr = f.Has(e,attachment) ? (NpcAttachmentComponent*)f.GetPointer(e,attachment) : null;
                if (ptr == null || !ptr->InteractionController.IsDefault) throw new InvalidOperationException("interaction readback failed");
                shown = owned; snapshot = snapshot with { ActiveShowcaseKind = "Quantum 安全展示 NPC", StatusMessage = "已确认清除商店交互" };
                receipt?.Invoke(snapshot.StatusMessage);
                log("willem shown entity=" + shown + " interaction=verified-zero"); return;
            }
            catch
            {
                Dismiss(f,log);
                if (!HasOwned) { desired = preview; previewReceipt = receipt; }
                throw;
            }
        }
        desired = preview; previewReceipt = receipt; snapshot = snapshot with { StatusMessage = "Quantum 条件不满足；请求只读模型" };
    }
    internal static void TickOnMainThread(SessionBinding current, Action<string> log)
    {
        if (desired != null && !desired.Binding.Accepts(current)) InvalidatePreview();
        try
        {
        if (!ReferenceEquals(loading,desired))
        {
            CleanupUnityFallback();
            if (desired == null) return;
            Il2CppSystem.Object key = BountiesWillemPolicy.ResolveWillemPrefabAddress(desired.Variant);
            handle = Addressables.LoadAssetAsync<GameObject>(key); hasHandle = true; loading = desired;
        }
            if (!hasHandle || instance != null || !handle.IsDone) return;
            if (handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null) throw new InvalidOperationException("Willem preview load failed");
            instance = UnityEngine.Object.Instantiate(handle.Result,new Vector3(loading.X,loading.Y,loading.Z),Quaternion.identity);
            if (instance == null) throw new InvalidOperationException("Willem preview instance missing");
            snapshot = snapshot with { ActiveShowcaseKind = "Addressables 只读预制体", StatusMessage = "已展示只读模型" };
            FinishPreview(snapshot.StatusMessage);
            log("willem preview shown epoch=" + loading.Binding.Epoch);
        }
        catch (Exception ex) { FinishPreview("失败：" + ex.Message); InvalidatePreview(); CleanupUnityFallback(); throw; }
    }
    internal static void CleanupUnityFallback()
    {
        if (instance != null) UnityEngine.Object.Destroy(instance);
        instance = null;
        if (hasHandle) { Addressables.Release(handle); hasHandle = false; }
        if (loading != null && shown == 0) snapshot = snapshot with { ActiveShowcaseKind = "无", StatusMessage = "已收回只读模型" };
        loading = null;
    }
}
