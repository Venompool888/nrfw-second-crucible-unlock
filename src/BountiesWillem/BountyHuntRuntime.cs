using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace BountiesWillem;

internal sealed record BountyHuntSnapshot(string ActiveHuntName = "", bool Completed = false, int DefeatedCount = 0,
    int TotalTargets = 0, string LastBannerMessage = "", ActiveTargetStatus[] Targets = null);

// Simulation state; every entry (including the save prefix) is serialized by the lifecycle lock.
internal static class BountyHuntRuntime
{
    private static readonly OwnedEntities Owned = new();
    private static readonly ActiveHuntTracker Tracker = new();
    private static readonly FaultGate CleanupFault = new(), GrantFault = new();
    internal static void BeginUnload() => CleanupFault.Reset();
    private static volatile BountyHuntSnapshot snapshot = new();
    private static int hpIndex, transformIndex, humanoidIndex, ticks;
    private static ulong owner;
    private static bool cleanup;
    private static string banner = "";
    internal static BountyHuntSnapshot CurrentSnapshot => snapshot;
    internal static bool HasOwned => Owned.Count != 0;
    internal static bool IsEphemeralEntity(ulong raw) => Owned.Contains(raw);

    internal static void ResetSession()
    {
        Owned.NewWorld(); Tracker.Reset(); CleanupFault.Reset(); GrantFault.Reset(); cleanup = false; owner = 0;
        hpIndex = transformIndex = humanoidIndex = nextGrantTick = ticks = 0; banner = ""; Publish();
    }

    private static void ResolveIndices()
    {
        if (hpIndex > 0) return;
        transformIndex = ComponentTypeId.GetComponentIndex("TransformComponent");
        humanoidIndex = ComponentTypeId.GetComponentIndex("HumanoidEnemyComponent");
        var cls = Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
        int Offset(string name)
        {
            var field = cls == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(cls, name);
            return field == IntPtr.Zero ? -1 : checked((int)IL2CPP.il2cpp_field_get_offset(field)) - 2 * IntPtr.Size;
        }
        if (!BountiesWillemPolicy.ValidateHealthComponentOffsets(Offset("m_amount"), Offset("m_maxAmount")))
            throw new InvalidOperationException("unverified HealthComponent offsets");
        hpIndex = ComponentTypeId.GetComponentIndex("HealthComponent");
        if (hpIndex <= 0) throw new InvalidOperationException("no HealthComponent index");
    }

    internal static EntityRef ResolveSpawnScopeEntity(Frame f, EntityRef hero)
    {
        var scope = StreamingAPI.FindScopeEntityForChunkContainingEntity(f, hero);
        if (scope.IsValid && EntityRefExtensions.Exists(scope, f)) return scope;
        scope = IntegrationAPI.GetRootIntegrationGroup(f);
        return scope.IsValid && EntityRefExtensions.Exists(scope, f) ? scope : default;
    }

    internal static unsafe FPVector3 Position(Frame f, EntityRef hero, int index, double dx, double dz)
    {
        var tf = index > 0 && f.Has(hero, index) ? (TransformComponent*)f.GetPointer(hero, index) : null;
        if (tf == null) throw new InvalidOperationException("hero transform unavailable");
        var pos = tf->RawPosition; var forward = tf->GetForward2D();
        double x = forward.X.RawValue, z = forward.Y.RawValue, length = Math.Sqrt(x*x + z*z);
        if (length < 1) { x = 0; z = 1; } else { x /= length; z /= length; }
        pos.X.RawValue += (long)Math.Round((x*dz + z*dx)*65536);
        pos.Z.RawValue += (long)Math.Round((z*dz - x*dx)*65536);
        var probe = pos; probe.Y.RawValue += 2L*65536;
        return Physics.TryProjectToFloor(f, probe, new FP { RawValue = 8L*65536 }, out var hit) ? hit : SpawningAPI.SnapPositionToGround(f, pos);
    }

    internal static unsafe void Start(Frame f, EntityRef hero, string key, bool variant, Action<string> log)
    {
        var hunt = BountiesWillemPolicy.FindHunt(key) ?? throw new ArgumentException("unknown hunt " + key);
        ResolveIndices();
        var scope = ResolveSpawnScopeEntity(f, hero);
        if (!scope.IsValid) throw new InvalidOperationException("missing spawn scope");
        var offsets = BountiesWillemPolicy.ComputeSpawnOffsets(hunt.Targets.Length, BountiesWillemPolicy.DefaultSpawnDistanceMeters, BountiesWillemPolicy.DefaultDuoSpreadMeters);
        var positions = new FPVector3[offsets.Length];
        for (int i=0; i<positions.Length; i++)
        {
            var t = hunt.Targets[i]; var weapon = BountiesWillemPolicy.ResolveFirebombOffHandGuid(t, variant);
            if (BountiesWillemMod.FindAsset<NpcData>(f,t.NpcGuid) == null || (weapon != 0 && (humanoidIndex <= 0 || BountiesWillemMod.FindAsset<EnemyWeaponData>(f,weapon) == null)))
                throw new InvalidOperationException("missing bounty asset: " + t.AssetName);
            positions[i] = Position(f, hero, transformIndex, offsets[i].Dx, offsets[i].Dz);
        }
        Cancel(f, log);
        if (HasOwned) throw new InvalidOperationException("previous targets still quarantined");
        var spawned = new List<(ulong,string,long)>();
        try
        {
            for (int i=0; i<positions.Length; i++)
            {
                var target = hunt.Targets[i];
                var e = SpawningAPI.SpawnEntity(f,new AssetRefNpcData(new AssetGuid(target.NpcGuid)),positions[i],default,scope,EnemyDifficulty.Normal);
                Owned.Add(e.Raw);
                if (!e.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(e,f)) throw new InvalidOperationException("spawn failed: " + target.AssetName);
                SpawningAPI.AddDespawnOnCulledComponent(f,e);
                long weapon = BountiesWillemPolicy.ResolveFirebombOffHandGuid(target,variant);
                if (weapon != 0)
                {
                    var component = f.Has(e,humanoidIndex) ? (HumanoidEnemyComponent*)f.GetPointer(e,humanoidIndex) : null;
                    if (component == null || component->OffHandItem.Id.Value != 0) throw new InvalidOperationException("no vacant instance offhand");
                    component->OffHandItem = new AssetRefEnemyWeaponData(new AssetGuid(weapon));
                    if (component->OffHandItem.Id.Value != weapon) throw new InvalidOperationException("instance offhand readback failed");
                }
                spawned.Add((e.Raw,target.AssetName,target.NpcGuid));
            }
            Tracker.Start(hunt,variant,spawned); owner = hero.Raw; nextGrantTick = ticks = 0; GrantFault.Reset();
            banner = "已发起悬赏：" + hunt.DisplayName;
            log("bounty started key=" + key + " targets=" + spawned.Count + " instanceFirebomb=" + Tracker.FirebombVariantActive);
            Publish();
        }
        catch { Cancel(f,log); throw; }
    }

    internal static bool DestroyAndVerify(Frame f, ulong raw)
    {
        var e = new EntityRef { Raw = raw };
        if (EntityRefExtensions.ExistsAndNotPendingDestruction(e,f)) EntityRefExtensions.Destroy(e,f);
        return !EntityRefExtensions.Exists(e,f);
    }
    internal static void Cancel(Frame f, Action<string> log)
    {
        Tracker.Reset(); owner = 0; cleanup = true; Clean(f, log); banner = HasOwned ? "回收待确认；仍拦截存档" : "悬赏已撤回"; Publish();
    }
    private static void Clean(Frame f, Action<string> log)
    {
        if (CleanupFault.Disabled) return;
        Owned.Cleanup(raw => DestroyAndVerify(f,raw), ex => CleanupFault.Fail("bounty cleanup",ex,log));
        cleanup = HasOwned;
        if (!cleanup) CleanupFault.Success();
    }
    private static unsafe (bool,double,double) Probe(Frame f, ulong raw)
    {
        var e = new EntityRef { Raw = raw };
        if (!EntityRefExtensions.ExistsAndNotPendingDestruction(e,f)) return (false,0,0);
        var p = f.Has(e,hpIndex) ? (byte*)f.GetPointer(e,hpIndex) : null;
        return p == null ? (true,0,0) : (true, *(long*)(p+BountiesWillemPolicy.HealthAmountOffset)/65536d, *(long*)(p+BountiesWillemPolicy.HealthMaxAmountOffset)/65536d);
    }
    internal static void Tick(Frame f, EntityRef hero, bool subscribed, Action<string> log)
    {
        if (cleanup) Clean(f,log);
        if (Tracker.ActiveHunt == null || Tracker.RewardGranted || Tracker.GrantUncertain) return;
        if (hero.IsValid && hero.Raw != owner) { Cancel(f,log); return; }
        int due = Tracker.UpdateTargets(f,Probe);
        if (Tracker.Lost) { Cancel(f,log); banner = "目标卸载，未确认击杀，不发奖"; log("bounty lost; gold=0"); Publish(); return; }
        ++ticks;
        if (!GrantFault.Disabled && due > 0 && hero.Raw == owner && ticks >= nextGrantTick)
        {
            nextGrantTick = ticks + 120;
            int returned;
            try { returned = InventoryAPI.AddGold(f,hero,due,NewInventoryItemSource.Loot,true); }
            catch { Tracker.GrantUncertain = true; banner = "金币写入结果未知，不自动重发"; Publish(); throw; }
            if (Tracker.ConfirmGrant(due,returned))
            {
                banner = "悬赏完成！已发放 " + BountiesWillemPolicy.FormatCurrency(due); cleanup = true;
                log("bounty paid requested=" + due + " returned=" + returned); Publish();
            }
            else
            {
                if (returned != 0) Tracker.GrantUncertain = true;
                banner = returned == 0 ? "金币尚未发放；等待库存就绪" : "金币返回值异常，不自动重发"; Publish();
                GrantFault.Fail("bounty payment",new InvalidOperationException("requested=" + due + " returned=" + returned),log);
            }
        }
        else if (subscribed && ticks % 15 == 0) Publish();
    }
    private static int nextGrantTick;
    private static void Publish() => snapshot = new(Tracker.ActiveHunt?.DisplayName ?? "", Tracker.RewardGranted, Tracker.DefeatedCount,
        Tracker.TotalTargets,banner,System.Linq.Enumerable.ToArray(Tracker.Targets));
}
