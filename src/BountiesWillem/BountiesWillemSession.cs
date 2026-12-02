using System;
using System.Collections.Concurrent;
using Il2CppQuantum;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace BountiesWillem;

public sealed partial class BountiesWillemMod
{
    private sealed record Request(SessionBinding Issued, string Action, string Key, bool Firebomb, WillemVariant Variant, Action<string> Receipt);
    private static readonly object Lifecycle = new();
    private static readonly ConcurrentQueue<Request> Requests = new();
    private static readonly FaultGate FrameGate = new(), ViewGate = new(), InputGate = new(), MainGate = new(), GuiGate = new(),
        HuntGate = new(), HouseGate = new(), ShowcaseGate = new(), PreviewGate = new(), SetupGate = new(), SaveGate = new(),
        SpawnGate = new(), SummonGate = new(), CancelGate = new(), DismissGate = new(), StopGate = new();
    private static readonly FaultGate[] Gates = { FrameGate,ViewGate,InputGate,MainGate,GuiGate,HuntGate,HouseGate,ShowcaseGate,
        PreviewGate,SetupGate,SaveGate,SpawnGate,SummonGate,CancelGate,DismissGate,StopGate };
    private static volatile SessionBinding Binding = new(0,0);
    private static ulong viewHero;
    private static bool stopping, hubSummonPending;
    private static long epoch, comfortUntil, huntUntil;
    private static void Subscribe(bool comfort)
    {
        lock (Lifecycle)
        {
            if (comfort) comfortUntil = Environment.TickCount64 + 500;
            else huntUntil = Environment.TickCount64 + 500;
        }
    }
    private static void Guard(FaultGate gate,string site,Action action)
    {
        if (gate.Disabled) return;
        try { action(); gate.Success(); } catch (Exception ex) { gate.Fail(site,ex,Write); }
    }
    internal static bool TryExecuteHubAction(string actionId,string arg)
    {
        lock (Lifecycle)
        {
            var issued = Binding;
            if (!_enabled || issued.Hero == 0 || issued.Hero != viewHero || Requests.Count >= 32) return false;
            Action<string> receipt = actionId == "summon_willem" ? Nrfw.Ui.HubActionReceipt.Capture("bounties_willem/summon_willem") : null;
            if (receipt != null && hubSummonPending) { receipt("拒绝：上一次召唤仍在处理中"); return false; }
            switch (actionId)
            {
                case "spawn_bounty" when BountiesWillemPolicy.FindHunt(arg) != null && !SpawnGate.Disabled && !HuntGate.Disabled:
                case "summon_willem" when !SummonGate.Disabled && !ShowcaseGate.Disabled:
                    if (!ActionCooldown.TryAcquire(Clock.Elapsed.TotalSeconds)) return false;
                    break;
                case "cancel_bounty" when !CancelGate.Disabled:
                case "dismiss_willem" when !DismissGate.Disabled:
                case "refresh_comfort" when !HouseGate.Disabled: break;
                default: return false;
            }
            if (actionId is "summon_willem" or "dismiss_willem") WillemShowcaseRuntime.InvalidatePreview();
            if (receipt != null)
            {
                var deliver = receipt;
                hubSummonPending = true;
                receipt = message => { hubSummonPending = false; deliver(message); };
            }
            Requests.Enqueue(new(issued,actionId,arg,_firebombVariantEnabled,
                string.Equals(arg,"sewers",StringComparison.OrdinalIgnoreCase) ? WillemVariant.Sewers : _selectedWillemVariant,
                receipt));
            return true;
        }
    }
    private static void DropRequests(string why)
    {
        while (Requests.TryDequeue(out var r)) { r.Receipt?.Invoke("拒绝：" + why); Write("drop " + r.Action + " issued=" + r.Issued.Epoch + " current=" + Binding.Epoch + " reason=" + why); }
    }
    private static void ResetWorld()
    {
        Binding = new(++epoch,0); viewHero = 0; comfortUntil = huntUntil = 0;
        DropRequests("session-reset"); ActionCooldown.Reset(); HotkeyDetector.Suspend();
        foreach (var g in Gates) g.Reset();
        BountyHuntRuntime.ResetSession(); HousingComfortRuntime.ResetSession(); WillemShowcaseRuntime.ResetSession();
        Write("session reset epoch=" + Binding.Epoch);
    }
    private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            lock (Lifecycle)
            {
                if (!_enabled && !stopping) return;
                ResetWorld();
                if (stopping) FinishStop();
            }
        }
        catch (Exception ex) { SetupGate.Fail("session reset",ex,Write); }
    }
    private static void PublishHero(ulong raw)
    {
        if (Binding.Hero == raw) return;
        Binding = new(Binding.Epoch,raw);
        WillemShowcaseRuntime.InvalidatePreview();
    }
    private static void AfterEndOfFrame(Frame __0)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            lock (Lifecycle)
            {
                if ((!_enabled && !stopping) || Binding.Epoch == 0 || (stopping ? StopGate.Disabled : FrameGate.Disabled)) return;
                if (__0 == null || !__0.IsVerified || __0.Game?.IsOffline != true)
                {
                    PublishHero(0); DropRequests("not-verified-offline"); return;
                }
                if (stopping)
                {
                    BountyHuntRuntime.Cancel(__0,Write); WillemShowcaseRuntime.Dismiss(__0,Write);
                    if (!HasOwned) FinishStop();
                    return;
                }
                var hero = __0.GetPlayerHero(0);
                if (!hero.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(hero,__0)) hero = default;
                PublishHero(hero.Raw);
                bool force = Consume(__0,hero);
                TickModules(__0,hero,force); FrameGate.Success();
            }
        }
        catch (Exception ex)
        {
            lock (Lifecycle) { PublishHero(0); DropRequests("frame-error"); (stopping ? StopGate : FrameGate).Fail("end-of-frame",ex,Write); }
        }
    }
    private static bool Consume(Frame f,EntityRef hero)
    {
        bool refresh = false;
        while (Requests.TryDequeue(out var r))
        {
            if (!r.Issued.Accepts(Binding) || viewHero != hero.Raw)
            { r.Receipt?.Invoke("拒绝：角色或世界已切换"); Write("drop " + r.Action + " issued=" + r.Issued.Epoch + " current=" + Binding.Epoch + " reason=binding"); continue; }
            if (r.Action == "refresh_comfort") refresh = true;
            else Dispatch(f,hero,r);
        }
        return refresh;
    }
    private static void Dispatch(Frame f,EntityRef hero,Request r)
    {
        switch (r.Action)
        {
            case "spawn_bounty": Guard(SpawnGate,"bounty spawn",() => BountyHuntRuntime.Start(f,hero,r.Key,r.Firebomb,Write)); break;
            case "cancel_bounty": Guard(CancelGate,"bounty cancel",() => BountyHuntRuntime.Cancel(f,Write)); break;
            case "summon_willem":
                if (SummonGate.Disabled || ShowcaseGate.Disabled) { r.Receipt?.Invoke("拒绝：功能已熔断"); break; }
                Guard(SummonGate,"willem summon",() => {
                    try { WillemShowcaseRuntime.Summon(f,hero,r.Variant,r.Issued,Write,r.Receipt); }
                    catch (Exception ex) { if (!WillemShowcaseRuntime.AwaitingPreview) r.Receipt?.Invoke("失败：" + ex.Message); throw; }
                }); break;
            case "dismiss_willem": Guard(DismissGate,"willem dismiss",() => WillemShowcaseRuntime.Dismiss(f,Write)); break;
        }
    }
    private static void TickModules(Frame f,EntityRef hero,bool force)
    {
        long now = Environment.TickCount64;
        if (!HuntGate.Disabled) try { BountyHuntRuntime.Tick(f,hero,huntUntil >= now,Write); HuntGate.Success(); }
        catch (Exception ex) { HuntGate.Fail("bounty tick",ex,Write); }
        if (!ShowcaseGate.Disabled) try { WillemShowcaseRuntime.Tick(f,Write); ShowcaseGate.Success(); }
        catch (Exception ex) { ShowcaseGate.Fail("willem tick",ex,Write); }
        if (!HouseGate.Disabled && (force || comfortUntil >= now)) try { HousingComfortRuntime.Sample(f,hero,force,HouseGate); }
        catch (Exception ex) { HouseGate.Fail("housing sample",ex,Write); }
    }
    private static bool BeforeStoreEntitySaveData(Frame __0, EntityRef __1, AssetGuid __2)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return true;
        try
        {
            lock (Lifecycle) return !BountyHuntRuntime.IsEphemeralEntity(__1.Raw) && !WillemShowcaseRuntime.IsTrackedWillemEntity(__1.Raw);
        }
        catch (Exception ex) { SaveGate.Fail("save filter",ex,Write); return false; }
    }
    private static bool HasOwned => BountyHuntRuntime.HasOwned || WillemShowcaseRuntime.HasOwned;
    private static void StopRuntime()
    {
        lock (Lifecycle)
        {
            _enabled = false; stopping = true; BountyHuntRuntime.BeginUnload(); PublishHero(0); viewHero = 0; DropRequests("unload");
            WillemShowcaseRuntime.InvalidatePreview();
            try { WillemShowcaseRuntime.CleanupUnityFallback(); }
            finally
            {
                if (!HasOwned) FinishStop();
                else Write("unload pending: retaining save filter until verified simulation cleanup");
            }
        }
    }
    private static void FinishStop()
    {
        RemoveHooks(); stopping = false; Binding = new(0,0); BountyHuntRuntime.ResetSession();
        HousingComfortRuntime.ResetSession(); WillemShowcaseRuntime.ResetSession(); Write("unload complete owned=0 hooks=0"); FlushLogs();
    }
}
