using Il2CppQuantum;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Arsenal;
using B = Arsenal.ArsenalBucklerRepair;
using M = Arsenal.ArsenalMod;
using static Arsenal.ArsenalBucklerCatalog;

// Thin adapters for private callbacks. Only rune/animation editing, the log sink and the UI hero binding
// are outside this slice; CreateSystems, both OnInit handlers, native registration, guard and shops are real.
namespace Arsenal
{
    public sealed partial class ArsenalMod
    {
        private static bool _enabled = true, _worldSimSeen;
        private static ArsenalConfig _config = new();
        internal static readonly List<string> Logs = new();
        private static void Write(string line) => Logs.Add(line);
        internal static void ResetErrorBudget() => ArsenalErrors.ResetErrorBudget();
        internal static void Error(string ctx, Exception ex) { if (ArsenalErrors.TryConsume(ctx)) Logs.Add($"ERROR[{ctx}] {ex.GetType().Name}: {ex.Message}"); }
        internal static void Start() { AfterCreateSystems(); Program.Check(_worldSimSeen, "world boundary latched"); }
        internal static void Prefix(Frame f) => BeforeContentInit(f);
        internal static void Postfix(Frame f) => AfterContentInit(f);
        internal static void Tick(Frame f, int n) { _session.HeroRaw = 17; while (n-- > 0) AfterEndOfFrame(f); }
        internal static void TickOnline(Frame f, int n) { _session.HeroRaw = 0; while (n-- > 0) AfterEndOfFrame(f); }
        internal static bool CurrentModsApplied => _session?.ModsApplied ?? false;
        private static T Asset<T>(Frame f, long id) where T : AssetObject => f.Context.ResourceManager.GetAsset(new() { Value = id })?.TryCast<T>();
        private static AssetRefHeroItemData ItemRef(long id) => new() { Id = new() { Value = id } };
        private static void PatchShieldRuneTemplates(Frame f) { ++f.Prefixes; B.CloneForPrefix(f); }
        private static void SyncShieldRuneData(Frame f) => ++f.Syncs;
        private static void PatchPlugAndPlayRuneTemplates(Frame f) { }
        private static void PatchEquipmentAndConsumableTemplates(Frame f)
        {
            if (++f.Equips == 1 && f.FailEquipment) throw new Exception("template");
            if (Asset<HeroItemData>(f, ArsenalPolicy.GetAllShoppableItems()[0].ItemGuid) is HeroItemData item)
            {
                ArsenalQdbSnapshot.CaptureHeroItem(item);
                item.ThomasApproved = true;
            }
        }
        private static void PatchBleedEnchantments(Frame f) { }
        private static void SyncPlugAndPlayRuneData(Frame f) { }
    }
    internal static unsafe partial class ArsenalBucklerRepair
    {
        internal static void Connect() => _log = M.Logs.Add;
        static partial void ResolveHealthFieldOffsets(ref int amountOffset, ref int maxAmountOffset, ref bool offsetsValid)
        {
            amountOffset = ArsenalBucklerCatalog.HealthAmountOffset;
            maxAmountOffset = ArsenalBucklerCatalog.HealthMaxAmountOffset;
            offsetsValid = true;
        }
        internal static void CloneForPrefix(Frame f) { if (BoomerangEnabled) EnsureBucklerProjectileRegistered(f); }
        internal static object Publication => _ready;
        internal static ProjectileData Guard(Frame f, ActionProjectileEvent evt, ProjectileData native)
        { AfterGetProjectileData(f, evt, ref native); return native; }
        internal static bool Wall(ProjectileData p, Frame f, ulong raw)
        { bool stop = true; AfterShouldMissileStop(p, f, new() { Raw = raw }, ref stop); return stop; }
        internal static bool Update(ProjectileData p, Frame f, ulong raw) => BeforeUpdateReleasedProjectile(p, f, new() { Raw = raw }, default);
    }
}
namespace Il2CppQuantum { internal partial class Frame { public int Prefixes, Syncs, Equips; public bool FailEquipment; } }

internal sealed class World
{
    internal readonly Frame F = new();
    internal readonly ProjectileData Axe = new();
    internal readonly ActionData Action = new();
    internal List<ActionProjectileEvent> Events => Action.TimelineData.ProjectileEvents;
    internal ProjectileData Clone => F.DynamicAssetDB.FindAsset(Id(BucklerThrowProjectileGuid)) as ProjectileData;
    internal InstanceDataStorageSystem S => F.Storage;
    internal static AssetGuid Id(long value) => new() { Value = value };
    internal World(int pointer = 1, bool export = true)
    {
        M.Start(); S.Pointer = (IntPtr)pointer;
        Axe.ViewData = new() { Id = Id(ThrowAxeViewDataGuid) };
        Put(ThrowAxeProjectileTemplateGuid, Axe); Put(ShieldThrowActionGuid, Action);
        if (export) S.m_storageEntityData.Insert(Axe.Guid.Value, Axe);
        foreach (var vendor in ArsenalCatalog.Vendors)
            foreach (var (_, table) in vendor.StockTables) Put(table, new RewardVendorTableData());
        Put(ArsenalCatalog.IlariaLevel1StockTable, new VendorTableData { Items = new(1) { [0] = new() } });
        foreach (var item in ArsenalPolicy.GetAllShoppableItems())
        {
            if (item.ItemGuid == ArsenalCatalog.PlagueWhipItemGuid)
                Put(item.ItemGuid, new WeaponStaticData());
            else
                Put(item.ItemGuid, new HeroItemData());
        }
        Put(ArsenalCatalog.BalanceConfigGuid, new BalanceConfigData());
    }
    internal void Put(long id, AssetObject asset) { asset.Guid = Id(id); F.Context.ResourceManager.Static[id] = asset; }
    internal void Init() { M.Prefix(F); M.Postfix(F); }
    internal RewardVendorTableData Table(long id) => (RewardVendorTableData)F.Context.ResourceManager.GetAsset(Id(id));
    internal static ActionProjectileEvent Stale() => new() { OverrideProjectile = new() { Id = Id(BucklerThrowProjectileGuid) } };
    internal void Degraded(int adds)
    {
        Program.Check(Events.Count == 0 && S.Adds == adds && B.Publication == null, "event removed, exact Add count, unpublished");
        Program.Check(B.Guard(F, Stale(), Clone) == Axe && S.Adds == adds, "stale event falls back without writing");
    }
    internal void Ready()
    {
        var evt = Events.Single(); var clone = Clone;
        Program.Check(evt.OverrideProjectile.Id.Value == BucklerThrowProjectileGuid && clone != null && clone != Axe, "event targets distinct dynamic clone");
        Program.Check(S.Resolve(new EntityDataId { InternalId = clone.Guid.Value }).Get(F) == clone, "spawn path resolves exact clone");
        Program.Check(B.Guard(F, evt, clone) == clone && B.Guard(F, evt, null) == Axe, "native result retained only if usable");
    }
}

public static class Program
{
    internal static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static int passed, failed;
    private static void Run(string label, Action test)
    {
        M.Logs.Clear(); B.BoomerangEnabled = true; ArsenalOnlinePeerGate.Reset();
        M.RuneIconsApplied = false; M.WhipViewReverted = false; M.RigsDisposed = false;
        try { test(); ++passed; Console.WriteLine("PASS scenario: " + label); }
        catch (Exception e) { ++failed; Console.WriteLine("FAIL scenario: " + label + " " + e); }
    }
    public static int Main()
    {
        B.Connect();
        Run("native registration before event", () => { var w = new World(); M.Prefix(w.F); Check(w.Events.Count == 0 && w.Clone != null && w.S.Adds == 0, "prefix cannot publish"); M.Postfix(w.F); w.Ready(); Check(w.S.Adds == 1 && w.S.Resolves >= 2, "real native readback"); });
        Run("static export missing", () => { var w = new World(export:false); w.Events.Add(World.Stale()); w.Init(); w.Degraded(0); });
        Run("repeat OnInit", () => { var w = new World(); w.Init(); var evt = w.Events.Single(); w.Init(); w.Ready(); Check(w.S.Adds == 1 && evt == w.Events.Single() && w.F.Prefixes == 1 && w.F.Syncs == 1, "no duplicate work"); });
        Run("Add not readable in lookup", () => { var w = new World(); w.Events.Add(World.Stale()); w.S.LoseLookup = true; w.Init(); w.Degraded(1); });
        Run("foreign native row under same GUID", () => { var w = new World(); w.Events.Add(World.Stale()); w.S.m_storageEntityData.Insert(BucklerThrowProjectileGuid, new ProjectileData { Guid = World.Id(BucklerThrowProjectileGuid) }); w.Init(); w.Degraded(0); });
        Run("foreign dynamic projectile", () => { var w = new World(); w.F.AddAsset(new ProjectileData(), World.Id(BucklerThrowProjectileGuid)); w.Events.Add(World.Stale()); w.Init(); w.Degraded(0); });
        Run("native Resolve disagrees", () => { var w = new World(); w.Events.Add(World.Stale()); w.S.ResolveTemplate = true; w.Init(); w.Degraded(1); });
        Run("Add wrote then threw", () => { var w = new World(); w.S.ThrowAfterInsert = true; w.Events.Add(World.Stale()); w.Init(); w.Degraded(1); w.Init(); w.Ready(); Check(w.S.Adds == 1, "reuse partial Add"); });
        foreach (int pointer in new[] { 2, 1 }) Run("second world storage " + (pointer == 1 ? "reused address" : "new address"), () => {
            var a = new World(); a.Init(); a.Init(); a.Ready(); var oldClone = a.Clone;
            var b = new World(pointer); Check(a.Events.Count == 0 && B.Publication == null, "CreateSystems revoked first publication");
            Check(B.Guard(b.F, World.Stale(), oldClone) == b.Axe, "second world cannot consume old publication");
            b.Init(); b.Init(); b.Ready(); var table = b.Table(ArsenalCatalog.Vendors[0].StockTables[0].TableGuid);
            Check(a.F.Prefixes == 1 && a.F.Syncs == 1 && b.F.Prefixes == 1 && b.F.Syncs == 1 && table.Items.Length > 0 && b.S.Adds == 1 && b.Clone != oldClone, "each world received runes, stock and unique clone once"); });
        Run("unpublished guard ignores lookup and never caches", () => { var w = new World(); M.Prefix(w.F); w.S.m_storageEntityData.Insert(BucklerThrowProjectileGuid, w.Clone); for (int i = 0; i < 120; ++i) Check(B.Guard(w.F, World.Stale(), w.Clone) == w.Axe, "lookup is not proof"); Check(w.S.Adds == 0 && w.S.Resolves == 0 && B.Publication == null, "guard read only"); });
        Run("disabled", () => { B.BoomerangEnabled = false; var w = new World(); w.Events.Add(World.Stale()); w.Init(); w.Degraded(0); Check(w.Clone == null, "no dynamic clone either"); });
        Run("bad storage getter revokes previous readiness", () => { var w = new World(); w.Init(); w.F.FailStorage = true; M.Postfix(w.F); w.Degraded(1); });
        Run("failed module retries independently", () => { var w = new World(); w.F.FailEquipment = true; w.Init(); w.Init(); w.Init(); Check(w.F.Equips == 2 && w.F.Prefixes == 1 && w.F.Syncs == 1, "only failed module retried"); });
        Run("shelf offline gate and throwing frame getters", ShelfGate);
        Run("late activities and partial transfers", SlowShelves);
        Run("tier inheritance and independent branches", Inheritance);
        Run("stop quarantine survives pressure and ends at next session", FailedStop);
        Run("dead quarantine retires without disabling younger flights", RetiredStop);
        Run("wall bounce before and after clock rewind", WallRewind);
        Run("smooth boomerang arc and catch with live owner", BoomerangArcAndCatch);
        Run("captain america two-enemy pinball ricochet and return", CaptainAmericaTwoEnemyPinball);
        Run("captain america three-enemy spread + friendly npc ignored", CaptainAmericaThreeEnemySpreadAndAllyFilter);
        Run("captain america single-enemy hits once then arcs back cleanly", CaptainAmericaSingleEnemyReturn);
        Run("buckler throw rebinds FiringWeaponData to mainhand weapon and falls back cleanly when unarmed", BucklerMainhandWeaponBindingAndUnarmedFallback);
        Run("text hook exceptions and context recovery", M.TestPresentation);
        Run("owner teardown and active flight cleanup twice", M.TestUnload);
        Run("online peer gate: default public v1 keeps online rooms vanilla", OnlinePeerGatePublicV1DefaultVanilla);
        Run("online peer gate: solo room allows & stocks deterministically without HeroRaw", OnlinePeerGateSoloDeterministic);
        Run("online peer gate: all matched peers allow & unmodded fails closed", OnlinePeerGateMatchedVsUnmodded);
        Run("online peer gate: mid-session unmodded join reverts QDB/Armament/Views; leave cleanly reapplies", OnlinePeerGateMidSessionRevertAndReapply);
        Run("re-entry content validation: unique item rarities + PlagueWhip dynamic collider restored across shared-QDB sessions", ReentrySharedQdbValidation);
        Run("offline-to-online re-entry reverts prior static QDB mutations before content validation", OfflineToOnlineReentryRevertsStaticQdb);
        Console.WriteLine($"ArsenalRuntimeHarnessTests: {passed}/{passed+failed} scenarios passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
    private static void AddShelf(World w, int level, ulong shelf)
    {
        var store = w.S.m_storageRuntimeActivity ??= new();
        store.Insert(ArsenalCatalog.Vendors[0].RestockActivities[level-1].ActivityGuid, new() { Shelf = new() { Raw = shelf } });
    }
    private static void ShelfGate()
    {
        var w = new World(); w.Init(); AddShelf(w, 1, 10);
        w.F.FailVerified = true; M.Tick(w.F, 120); Check(w.F.VerifiedReads == 1, "getter fault backed off"); w.F.FailVerified = false;
        w.F.FailStorage = true; M.Tick(w.F, 600); w.F.FailStorage = false;
        w.F.Game = null; M.Tick(w.F, 700); w.F.Game = new() { Offline = false }; M.Tick(w.F, 700);
        w.F.Game.Fail = true; M.Tick(w.F, 700);
        Check(w.F.Created.Count == 0 && M.Logs.Count(l => l.StartsWith("ERROR[end-of-frame]")) == 1, "fail closed without error storm");
        w.F.Game = new(); M.Tick(w.F, 800); Check(w.F.Inventory.Count > 0, "healthy offline recovers");
    }
    private static void SlowShelves()
    {
        var w = new World(); w.Init(); M.Tick(w.F, 120); AddShelf(w, 1, 10);
        var items = ArsenalPolicy.GetVendorItems(ArsenalCatalog.Vendors[0].Bucket, new());
        long a = items[0].ItemGuid, b = items[1].ItemGuid;
        w.F.FailTransfer = b; M.Tick(w.F, 301); Check(w.F.Inventory.ContainsKey((10,a)) && !w.F.Inventory.ContainsKey((10,b)), "partial transfer");
        M.Tick(w.F, 602);
        int failedLines = M.Logs.Count(l => l.StartsWith("live-shelf "));
        M.Tick(w.F, 301 * 100);
        Check(failedLines > 0 && M.Logs.Count(l => l.StartsWith("live-shelf ")) == failedLines, "unchanged failure silent");
        w.F.Inventory.Remove((10,a)); w.F.FailTransfer = 0; AddShelf(w, 2, 11); M.Tick(w.F, 602);
        Check(M.Logs.Any(l => l.StartsWith("live-shelf ") && l.Contains("shelf=10 ") && l.EndsWith("failed=0")), "recovery logged");
        Check(w.F.Created.Values.Count(id => id == b) == 2, "one entity per shelf despite transfer failure");
        Check(!w.F.Inventory.ContainsKey((10,a)) && w.F.Inventory[(10,b)] == items[1].Count && w.F.Inventory.ContainsKey((11,a)), "no regrant of purchased item; late shelf filled");
    }
    private static void Inheritance()
    {
        var w = new World(); var tables = ArsenalCatalog.Vendors[2].StockTables;
        var l1 = tables[0].TableGuid; var l4 = tables[1].TableGuid; var l5 = tables[2].TableGuid; var l6 = tables[3].TableGuid;
        static AssetRefRewardVendorTableData[] Link(long id) => new[] { new AssetRefRewardVendorTableData { Id = World.Id(id) } };
        w.Init(); Check(w.Table(l5).Items.Length > 0, "standalone before late TownEconomy pass");
        w.Put(3, new RewardVendorTableData { AdditionalTables = Link(2) }); w.Put(2, new RewardVendorTableData { AdditionalTables = Link(l1) });
        w.Table(l4).AdditionalTables = Link(3); w.Table(l5).AdditionalTables = Link(l4); M.Tick(w.F, 90);
        Check(w.Table(l1).Items.Length > 0 && w.Table(l4).Items.Length == 0 && w.Table(l5).Items.Length == 0 && w.Table(l6).Items.Length == w.Table(l1).Items.Length, "one copy through chain; unrelated branch retained");
    }
    private static unsafe void WallRewind()
    {
        var w = new World(); w.Init(); ProjectileComponent p = new() { State = ProjectileState.Released };
        TransformComponent tf = default; w.F.Projectile = &p; w.F.Transform = &tf; w.F.Live.Add(1);
        p.StateTime.RawValue = 1000; Check(B.Update(w.Clone,w.F,1), "outbound");
        Check(!B.Wall(w.Clone,w.F,1) && p.DamageId == 1, "wall turned once");
        p.StateTime.RawValue = 500; p.DamageId = 0;
        Check(B.Update(w.Clone,w.F,1), "rewound before wall");
        p.StateTime.RawValue = 1500;
        Check(B.Update(w.Clone,w.F,1) && p.DamageId == 0, "without replayed collision old turn not reused");
        w.F.Game.Offline = false; Check(B.Wall(w.Clone,w.F,1) && p.DamageId == 0, "online ignores custom bounce");
    }
    private static unsafe void BoomerangArcAndCatch()
    {
        var w = new World(); w.Init();
        ProjectileComponent p = new()
        {
            State = ProjectileState.Released,
            InstigatorRef = new() { Raw = 99 },
            Velocity = new() { X = default, Y = default, Z = new() { RawValue = 18L * 65536L } },
        };
        TransformComponent ownerTf = default;
        TransformComponent projTf = new() { RawPosition = new() { X = default, Y = new() { RawValue = 65536L }, Z = new() { RawValue = (long)(5.5 * 65536.0) } } };
        w.F.Live.Add(1); w.F.Live.Add(99);
        w.F.Projectile = &p; w.F.Transform = &projTf; w.F.OwnerTransform = &ownerTf;
        p.StateTime.RawValue = (long)System.Math.Round(0.20 * 65536.0);
        Check(B.Update(w.Clone, w.F, 1) && p.DamageId == 0 && p.Velocity.Z.RawValue > 15L * 65536L && p.Velocity.Z.RawValue < 42L * 65536L,
            "outbound phase decelerates cleanly");
        p.StateTime.RawValue = (long)System.Math.Round(0.43 * 65536.0);
        Check(B.Update(w.Clone, w.F, 1) && p.DamageId == 1 && System.Math.Abs(p.Velocity.X.RawValue) > 4L * 65536L,
            "apex curves laterally and increments DamageId");
        p.StateTime.RawValue = (long)System.Math.Round(0.70 * 65536.0);
        Check(B.Update(w.Clone, w.F, 1) && p.Velocity.Z.RawValue < 0,
            "homing return steers back toward owner");
        projTf.RawPosition = new() { X = default, Y = new() { RawValue = 65536L }, Z = new() { RawValue = 32768L } }; // 0.5m from owner
        p.StateTime.RawValue = (long)System.Math.Round(0.85 * 65536.0);
        Check(!B.Update(w.Clone, w.F, 1) && w.Clone.Stops == 1,
            "entering catch radius stops projectile cleanly");
    }
    private static unsafe void CaptainAmericaTwoEnemyPinball()
    {
        var w = new World(); w.Init();
        B.RicochetEnabled = true;
        ProjectileComponent p = new()
        {
            State = ProjectileState.Released,
            InstigatorRef = new() { Raw = 99 },
            Velocity = new() { X = default, Y = default, Z = new() { RawValue = 18L * 65536L } },
        };
        TransformComponent ownerTf = default;
        TransformComponent projTf = new() { RawPosition = new() { Y = new() { RawValue = 65536L }, Z = new() { RawValue = (long)(1.0 * 65536.0) } } };
        TransformComponent enemyA = new() { RawPosition = new() { Z = new() { RawValue = (long)(5.0 * 65536.0) } } };
        TransformComponent enemyB = new() { RawPosition = new() { X = new() { RawValue = (long)(4.0 * 65536.0) }, Z = new() { RawValue = (long)(5.0 * 65536.0) } } };

        w.F.Live.Add(1); w.F.Live.Add(99); w.F.Live.Add(201); w.F.Live.Add(202);
        w.F.Npcs.Add(201); w.F.Npcs.Add(202);
        w.F.Hostiles.Add(201); w.F.Hostiles.Add(202);
        w.F.Projectile = &p; w.F.Transform = &projTf; w.F.OwnerTransform = &ownerTf;
        w.F.EntityTransforms[201] = (IntPtr)(&enemyA);
        w.F.EntityTransforms[202] = (IntPtr)(&enemyB);

        const double dt = 1.0 / 60.0;
        int maxDmgId = 0;
        bool returnedToCatch = false;
        long initialMod = w.Clone.StrikeDamageData[0].DamageCompoundingPercentageModifier.RawValue;
        var seenMods = new HashSet<long>();
        for (int tick = 0; tick < 280; ++tick)
        {
            p.StateTime.RawValue = (long)System.Math.Round(tick * dt * 65536.0);
            bool keepAlive = B.Update(w.Clone, w.F, 1);
            seenMods.Add(w.Clone.StrikeDamageData[0].DamageCompoundingPercentageModifier.RawValue);
            if (p.DamageId > maxDmgId) maxDmgId = p.DamageId;
            if (!keepAlive)
            {
                returnedToCatch = w.Clone.Stops == 1;
                break;
            }
            projTf.RawPosition.X.RawValue += (long)System.Math.Round(p.Velocity.X.RawValue * dt);
            projTf.RawPosition.Y.RawValue += (long)System.Math.Round(p.Velocity.Y.RawValue * dt);
            projTf.RawPosition.Z.RawValue += (long)System.Math.Round(p.Velocity.Z.RawValue * dt);
        }
        // Expect Pass-1..3 hits across 2 targets with MaxHitsPerEntity=3 (DamageId reaches 2) then return and catch.
        Check(maxDmgId == 2 && returnedToCatch && seenMods.Count >= 2 && initialMod > 0,
            $"two enemies trigger 3-pass ricochet (DamageId={maxDmgId}, dynamicMods={seenMods.Count}) then return and catch");
    }
    private static unsafe void CaptainAmericaThreeEnemySpreadAndAllyFilter()
    {
        var w = new World(); w.Init();
        B.RicochetEnabled = true;
        ProjectileComponent p = new()
        {
            State = ProjectileState.Released,
            InstigatorRef = new() { Raw = 99 },
            Velocity = new() { X = default, Y = default, Z = new() { RawValue = 18L * 65536L } },
        };
        TransformComponent ownerTf = default;
        TransformComponent projTf = new() { RawPosition = new() { Y = new() { RawValue = 65536L }, Z = new() { RawValue = (long)(0.5 * 65536.0) } } };
        TransformComponent enemyA = new() { RawPosition = new() { Z = new() { RawValue = (long)(4.0 * 65536.0) } } };
        TransformComponent enemyB = new() { RawPosition = new() { X = new() { RawValue = (long)(3.5 * 65536.0) }, Z = new() { RawValue = (long)(5.0 * 65536.0) } } };
        TransformComponent enemyC = new() { RawPosition = new() { X = new() { RawValue = (long)(-3.0 * 65536.0) }, Z = new() { RawValue = (long)(7.5 * 65536.0) } } };
        // Friendly NPC stands 2.61m left of enemyA (closer to A than B's 3.64m!), off the A->B->C->owner path.
        TransformComponent ally = new() { RawPosition = new() { X = new() { RawValue = (long)(-2.6 * 65536.0) }, Z = new() { RawValue = (long)(3.8 * 65536.0) } } };

        foreach (ulong id in new ulong[] { 1, 99, 201, 202, 203, 301 }) w.F.Live.Add(id);
        foreach (ulong id in new ulong[] { 201, 202, 203, 301 }) w.F.Npcs.Add(id);
        foreach (ulong id in new ulong[] { 201, 202, 203 }) w.F.Hostiles.Add(id); // 301 is friendly NPC
        w.F.Projectile = &p; w.F.Transform = &projTf; w.F.OwnerTransform = &ownerTf;
        w.F.EntityTransforms[201] = (IntPtr)(&enemyA);
        w.F.EntityTransforms[202] = (IntPtr)(&enemyB);
        w.F.EntityTransforms[203] = (IntPtr)(&enemyC);
        w.F.EntityTransforms[301] = (IntPtr)(&ally);

        const double dt = 1.0 / 60.0;
        byte* hpOwner = stackalloc byte[0x50];
        byte* hpA = stackalloc byte[0x50];
        byte* hpB = stackalloc byte[0x50];
        byte* hpC = stackalloc byte[0x50];
        *(long*)(hpOwner + ArsenalBucklerCatalog.HealthAmountOffset) = 150L * 65536L;
        *(long*)(hpOwner + ArsenalBucklerCatalog.HealthMaxAmountOffset) = 150L * 65536L;
        *(long*)(hpA + ArsenalBucklerCatalog.HealthAmountOffset) = 200L * 65536L;
        *(long*)(hpA + ArsenalBucklerCatalog.HealthMaxAmountOffset) = 200L * 65536L;
        *(long*)(hpB + ArsenalBucklerCatalog.HealthAmountOffset) = 200L * 65536L;
        *(long*)(hpB + ArsenalBucklerCatalog.HealthMaxAmountOffset) = 200L * 65536L;
        *(long*)(hpC + ArsenalBucklerCatalog.HealthAmountOffset) = 200L * 65536L;
        *(long*)(hpC + ArsenalBucklerCatalog.HealthMaxAmountOffset) = 200L * 65536L;
        w.F.EntityHealths[99] = (IntPtr)hpOwner;
        w.F.EntityHealths[201] = (IntPtr)hpA;
        w.F.EntityHealths[202] = (IntPtr)hpB;
        w.F.EntityHealths[203] = (IntPtr)hpC;

        bool nearA = false, nearB = false, nearC = false, nearAlly = false, caught = false;
        var dmgMods = new HashSet<long>();
        for (int tick = 0; tick < 220; ++tick)
        {
            p.StateTime.RawValue = (long)System.Math.Round(tick * dt * 65536.0);
            if (!B.Update(w.Clone, w.F, 1)) { caught = w.Clone.Stops == 1; break; }
            dmgMods.Add(w.Clone.StrikeDamageData[0].DamageCompoundingPercentageModifier.RawValue);
            projTf.RawPosition.X.RawValue += (long)System.Math.Round(p.Velocity.X.RawValue * dt);
            projTf.RawPosition.Y.RawValue += (long)System.Math.Round(p.Velocity.Y.RawValue * dt);
            projTf.RawPosition.Z.RawValue += (long)System.Math.Round(p.Velocity.Z.RawValue * dt);
            double px = projTf.RawPosition.X.RawValue / 65536.0;
            double pz = projTf.RawPosition.Z.RawValue / 65536.0;
            if ((px - 0) * (px - 0) + (pz - 4.0) * (pz - 4.0) < 1.0) nearA = true;
            if ((px - 3.5) * (px - 3.5) + (pz - 5.0) * (pz - 5.0) < 1.0) nearB = true;
            if ((px + 3.0) * (px + 3.0) + (pz - 7.5) * (pz - 7.5) < 1.0) nearC = true;
            if ((px + 2.6) * (px + 2.6) + (pz - 3.8) * (pz - 3.8) < 0.7) nearAlly = true;
        }
        Check(nearA && nearB && nearC && !nearAlly && caught && dmgMods.Count >= 2,
            $"three-enemy spread visits A/B/C ({nearA},{nearB},{nearC}), skips ally (!{nearAlly}), HP-scales ({dmgMods.Count} tiers), catches ({caught})");
    }
    private static unsafe void CaptainAmericaSingleEnemyReturn()
    {
        var w = new World(); w.Init();
        B.RicochetEnabled = true;
        ProjectileComponent p = new()
        {
            State = ProjectileState.Released,
            InstigatorRef = new() { Raw = 99 },
            Velocity = new() { X = default, Y = default, Z = new() { RawValue = 18L * 65536L } },
        };
        TransformComponent ownerTf = default;
        TransformComponent projTf = new() { RawPosition = new() { Y = new() { RawValue = 65536L }, Z = new() { RawValue = (long)(0.5 * 65536.0) } } };
        TransformComponent enemyA = new() { RawPosition = new() { Z = new() { RawValue = (long)(4.5 * 65536.0) } } };

        w.F.Live.Add(1); w.F.Live.Add(99); w.F.Live.Add(201);
        w.F.Npcs.Add(201); w.F.Hostiles.Add(201);
        w.F.Projectile = &p; w.F.Transform = &projTf; w.F.OwnerTransform = &ownerTf;
        w.F.EntityTransforms[201] = (IntPtr)(&enemyA);

        const double dt = 1.0 / 60.0;
        bool caught = false;
        for (int tick = 0; tick < 150; ++tick)
        {
            p.StateTime.RawValue = (long)System.Math.Round(tick * dt * 65536.0);
            if (!B.Update(w.Clone, w.F, 1)) { caught = w.Clone.Stops == 1; break; }
            projTf.RawPosition.X.RawValue += (long)System.Math.Round(p.Velocity.X.RawValue * dt);
            projTf.RawPosition.Y.RawValue += (long)System.Math.Round(p.Velocity.Y.RawValue * dt);
            projTf.RawPosition.Z.RawValue += (long)System.Math.Round(p.Velocity.Z.RawValue * dt);
        }
        Check(p.DamageId == 1 && caught,
            $"single enemy triggers return DamageId=1 (actual={p.DamageId}) without chasing same target twice");
    }
    private static unsafe void BucklerMainhandWeaponBindingAndUnarmedFallback()
    {
        var armed = new World(); armed.Init();
        armed.F.MainhandByHero[99] = new() { Raw = 777 };
        ProjectileComponent pArmed = new()
        {
            DamageFlags = DamageFlags.None | DamageFlags.IgnoreEntityBaseDamage,
            State = ProjectileState.Released,
            FiringWeaponData = new() { Raw = 555 },
            InstigatorRef = new() { Raw = 99 },
            Velocity = new() { Z = new() { RawValue = 18L * 65536L } },
        };
        TransformComponent ownerTf = default;
        TransformComponent projTf = new() { RawPosition = new() { Y = new() { RawValue = 65536L }, Z = new() { RawValue = 65536L } } };
        armed.F.Live.Add(1); armed.F.Live.Add(99);
        armed.F.Projectile = &pArmed; armed.F.Transform = &projTf; armed.F.OwnerTransform = &ownerTf;
        pArmed.StateTime.RawValue = 1092;
        Check(B.Update(armed.Clone, armed.F, 1) &&
              pArmed.FiringWeaponData.Raw == 777 &&
              (pArmed.DamageFlags & DamageFlags.IgnoreEntityBaseDamage) == 0 &&
              armed.Clone.StrikeDamageData[0].BaseDamage.RawValue == 0,
            "armed buckler throw rebinds FiringWeaponData to mainhand, clears IgnoreEntityBaseDamage, and keeps BaseDamage=0");

        var unarmed = new World(); unarmed.Init();
        ProjectileComponent pUnarmed = new()
        {
            DamageFlags = DamageFlags.None | DamageFlags.IgnoreEntityBaseDamage,
            State = ProjectileState.Released,
            FiringWeaponData = new() { Raw = 555 },
            InstigatorRef = new() { Raw = 99 },
            Velocity = new() { Z = new() { RawValue = 18L * 65536L } },
        };
        unarmed.F.Live.Add(1); unarmed.F.Live.Add(99);
        unarmed.F.Projectile = &pUnarmed; unarmed.F.Transform = &projTf; unarmed.F.OwnerTransform = &ownerTf;
        pUnarmed.StateTime.RawValue = 1092;
        long expectedFallback = (long)System.Math.Round(RicochetUnarmedFallbackBaseDamage * RawFpOne);
        Check(B.Update(unarmed.Clone, unarmed.F, 1) &&
              pUnarmed.FiringWeaponData.Raw == 555 &&
              (pUnarmed.DamageFlags & DamageFlags.IgnoreEntityBaseDamage) == 0 &&
              unarmed.Clone.StrikeDamageData[0].BaseDamage.RawValue == expectedFallback,
            "unarmed buckler throw preserves FiringWeaponData and applies fallback BaseDamage");
    }
    private static unsafe void RetiredStop()
    {
        var w = new World(); w.Init();
        ProjectileComponent p = new() { State = ProjectileState.Released, StateTime = Il2CppPhoton.Deterministic.FP._2 };
        TransformComponent tf = default; w.F.Projectile = &p; w.F.Transform = &tf;
        w.F.Live.Add(1);
        for (int i = 0; i < 3; ++i) B.Update(w.Clone,w.F,1);
        M.Tick(w.F, 540); w.F.Live.Add(2);
        for (int i = 0; i < 3; ++i) B.Update(w.Clone,w.F,2);
        w.F.Live.Remove(1); M.Tick(w.F, 60);
        Check(M.Logs.Any(l => l.Contains("reason=gone remaining=1")) && w.Events.Count == 1, "expired dead key cannot disable younger live key");
        M.Tick(w.F, 540);
        Check(w.Events.Count == 0 && M.Logs.Count(l => l.Contains("reason=expired")) == 1, "younger key expires at its own deadline");
    }
    private static unsafe void FailedStop()
    {
        var w = new World(); w.Init(); ProjectileComponent p = new() { State = ProjectileState.Released, StateTime = Il2CppPhoton.Deterministic.FP._2 }; TransformComponent tf = default;
        w.F.Projectile = &p; w.F.Transform = &tf; w.F.Live.Add(1);
        for (int i = 0; i < 120; ++i) Check(!B.Update(w.Clone,w.F,1), "failed stop must not run original");
        Check(w.Clone.Stops == 3 && M.Logs.Count(l => l.StartsWith("ERROR[boomerang-sim]")) == 1, "stop budget and full first error");
        Check(B.Update(w.Axe,w.F,1), "quarantine cannot intercept a non-buckler update");
        p.StateTime = default;
        for (ulong raw = 2; raw < 72; ++raw) { w.F.Live.Add(raw); Check(B.Update(w.Clone,w.F,raw), "other flights unaffected"); }
        Check(!B.Update(w.Clone,w.F,1) && w.Clone.Stops == 3, "active quarantine not evicted");
        M.Tick(w.F, 600); w.Init(); w.Degraded(1);
        Check(!B.Update(w.Clone,w.F,1) && w.Clone.Stops == 3, "expired live key cannot replay stop");
        var b = new World(); b.Init(); b.F.Projectile = &p; b.F.Transform = &tf; b.F.Live.Add(1); Check(B.Update(b.Clone,b.F,1), "same raw fresh flight");
        p.StateTime = Il2CppPhoton.Deterministic.FP._2;
        for (ulong raw = 1; raw <= 40; ++raw) { b.F.Live.Add(raw); for (int i=0; i<3; ++i) Check(!B.Update(b.Clone,b.F,raw), "no failed stop replay"); }
        Check(b.Clone.Stops == 24 && b.Events.Count == 0 && M.Logs.Count(l => l.Contains("reason=capacity")) == 1, "eight live faults trip once");
    }

    private static void OnlinePeerGatePublicV1DefaultVanilla()
    {
        string sig = ArsenalOnlinePeerGatePolicy.ComputeSimulationSignature(M.TestConfig);
        ArsenalOnlinePeerGate.InOnlineRoom = true;
        ArsenalOnlinePeerGate.Peers = new()
        {
            new OnlinePeerInfo(1, true, false, sig),
            new OnlinePeerInfo(2, false, false, sig),
        };

        var w = new World();
        w.F.Game = new() { Offline = false };
        var vanillaTable = w.Table(ArsenalCatalog.Vendors[0].StockTables[0].TableGuid);
        int origArmLen = w.F.ArmamentSystem.Armaments.Length;
        AddShelf(w, 1, 10);
        w.Init();
        M.TickOnline(w.F, ArsenalPolicy.ShelfSettleFrames + 5);
        Check(!M.CurrentModsApplied && vanillaTable.Items == null &&
              w.F.Inventory.Count == 0 &&
              w.F.ArmamentSystem.Armaments.Length == origArmLen &&
              w.Events.Count == 0 &&
              !M.IsViewActive(),
            "default allow_online_coop=false keeps online room vanilla even when all peers match");
    }

    private static void OnlinePeerGateSoloDeterministic()
    {
        string sig = ArsenalOnlinePeerGatePolicy.ComputeSimulationSignature(M.TestConfig);
        ArsenalOnlinePeerGate.AllowOnlineCoop = true;
        ArsenalOnlinePeerGate.InOnlineRoom = true;
        ArsenalOnlinePeerGate.Peers = new() { new OnlinePeerInfo(1, true, false, sig) };

        var w = new World();
        w.F.Game = new() { Offline = false };
        AddShelf(w, 1, 10);
        w.Init();
        Check(M.CurrentModsApplied && w.Table(ArsenalCatalog.Vendors[0].StockTables[0].TableGuid).Items.Length > 0,
            "solo online room activates mods on init");

        // Verified deterministic settle (no local _heroRaw) requires ShelfSettleFrames (90) verified ticks
        M.TickOnline(w.F, ArsenalPolicy.ShelfSettleFrames - 1);
        Check(w.F.Inventory.Count == 0, "does not stock before ShelfSettleFrames");
        M.TickOnline(w.F, 1);
        Check(w.F.Inventory.Count > 0, "stocks shelf deterministically without HeroRaw on frame 90");
    }

    private static void OnlinePeerGateMatchedVsUnmodded()
    {
        string sig = ArsenalOnlinePeerGatePolicy.ComputeSimulationSignature(M.TestConfig);
        ArsenalOnlinePeerGate.AllowOnlineCoop = true;
        ArsenalOnlinePeerGate.InOnlineRoom = true;
        ArsenalOnlinePeerGate.Peers = new()
        {
            new OnlinePeerInfo(1, true, false, sig),
            new OnlinePeerInfo(2, false, false, null), // unmodded peer present from start
        };

        var w = new World();
        w.F.Game = new() { Offline = false };
        var vanillaTable = w.Table(ArsenalCatalog.Vendors[0].StockTables[0].TableGuid);
        int origArmLen = w.F.ArmamentSystem.Armaments.Length;
        w.Init();
        M.TickOnline(w.F, ArsenalPolicy.ShelfSettleFrames + 5);
        Check(!M.CurrentModsApplied && vanillaTable.Items == null &&
              w.F.ArmamentSystem.Armaments.Length == origArmLen &&
              w.Events.Count == 0 &&
              !M.IsViewActive(),
            "unmodded peer in online room fails closed across QDB, ArmamentSystem, Buckler, and Views");

        // Now all peers have matching signature
        ArsenalOnlinePeerGate.Reset();
        ArsenalOnlinePeerGate.AllowOnlineCoop = true;
        ArsenalOnlinePeerGate.InOnlineRoom = true;
        ArsenalOnlinePeerGate.Peers = new()
        {
            new OnlinePeerInfo(1, true, false, sig),
            new OnlinePeerInfo(2, false, false, sig),
        };
        var wMatched = new World(pointer: 2);
        wMatched.F.Game = new() { Offline = false };
        wMatched.Init();
        Check(M.CurrentModsApplied && wMatched.Events.Count == 1 && M.IsViewActive(),
            "two matching modded peers activate Arsenal simulation and views");
    }

    private static void OnlinePeerGateMidSessionRevertAndReapply()
    {
        string sig = ArsenalOnlinePeerGatePolicy.ComputeSimulationSignature(M.TestConfig);
        ArsenalOnlinePeerGate.AllowOnlineCoop = true;
        ArsenalOnlinePeerGate.InOnlineRoom = true;
        ArsenalOnlinePeerGate.Peers = new() { new OnlinePeerInfo(1, true, false, sig) };

        var w = new World();
        w.F.Game = new() { Offline = false };
        int origArmLen = w.F.ArmamentSystem.Armaments.Length;
        var eleanorTable = w.Table(ArsenalCatalog.Vendors[0].StockTables[0].TableGuid);
        var whipStatic = (WeaponStaticData)w.F.Context.ResourceManager.GetAsset(World.Id(ArsenalCatalog.PlagueWhipItemGuid));
        var bal = (BalanceConfigData)w.F.Context.ResourceManager.GetAsset(World.Id(ArsenalCatalog.BalanceConfigGuid));
        w.Init();

        var mod = new ArsenalMod();
        mod.OnUpdate();
        Check(M.CurrentModsApplied && eleanorTable.Items.Length > 0 && w.Events.Count == 1 &&
              w.F.ArmamentSystem.Armaments.Length == origArmLen + 1 &&
              whipStatic.Class == WeaponClass.Whip &&
              bal.Weapon.CoreStatModifiers.ContainsKey(WeaponType.Whip) &&
              M.RuneIconsApplied && !M.WhipViewReverted,
            "initial online solo room has QDB, ArmamentSystem, Buckler, and Views active");

        // Unmodded peer joins mid-session -> full QDB/Armament/View revert
        ArsenalOnlinePeerGate.Peers = new()
        {
            new OnlinePeerInfo(1, true, false, sig),
            new OnlinePeerInfo(2, false, false, null),
        };
        M.TickOnline(w.F, 1);
        mod.OnUpdate();

        Check(!M.CurrentModsApplied &&
              eleanorTable.Items.Length == 0 &&
              w.Events.Count == 0 &&
              w.F.ArmamentSystem.Armaments.Length == origArmLen &&
              whipStatic.Class == WeaponClass.None &&
              !whipStatic.ThomasApproved &&
              !bal.Weapon.CoreStatModifiers.ContainsKey(WeaponType.Whip) &&
              !M.IsViewActive() && !M.RuneIconsApplied && M.WhipViewReverted && M.RigsDisposed,
            "mid-session unmodded join reverts vendor tables, Whip static/balance, ArmamentSystem, Buckler, and Views");

        // Unmodded peer leaves -> clean re-apply on next verified frame & update
        M.WhipViewReverted = false; M.RigsDisposed = false;
        ArsenalOnlinePeerGate.Peers = new() { new OnlinePeerInfo(1, true, false, sig) };
        M.TickOnline(w.F, 1);
        mod.OnUpdate();

        Check(M.CurrentModsApplied &&
              eleanorTable.Items.Length > 0 &&
              w.Events.Count == 1 &&
              w.F.ArmamentSystem.Armaments.Length == origArmLen + 1 &&
              whipStatic.Class == WeaponClass.Whip &&
              bal.Weapon.CoreStatModifiers.ContainsKey(WeaponType.Whip) &&
              M.IsViewActive() && M.RuneIconsApplied,
            "unmodded peer departure cleanly reapplies QDB, ArmamentSystem, Buckler, and Views");
    }

    private static List<string> SimulateValidateAssets(Frame f)
    {
        var errors = new List<string>();
        foreach (var kvp in f.Context.ResourceManager.Static)
        {
            if (kvp.Key != ArsenalCatalog.IlariaLevel1StockTable && kvp.Value is VendorTableData table && table.Items != null)
            {
                for (int i = 0; i < table.Items.Length; ++i)
                {
                    var item = table.Items[i]?.Item;
                    if (item == null) { errors.Add($"table {kvp.Key} row {i} null item"); continue; }
                    long id = item.ItemData.Id.Value;
                    var data = f.Context.ResourceManager.GetAsset(World.Id(id)) as HeroItemData;
                    if (data == null) { errors.Add($"table {kvp.Key} item {id} missing"); continue; }
                    if (data.UniqueItemConfig != null && data.UniqueItemConfig.IsUnique && item.Rarity != data.UniqueItemConfig.UniqueRarity)
                        errors.Add($"table {kvp.Key} item {id} invalid rarity {item.Rarity} != {data.UniqueItemConfig.UniqueRarity}");
                }
            }
            if (kvp.Value is WeaponStaticData ws && ws.WeaponCollider.Id.Value != 0)
            {
                long cid = ws.WeaponCollider.Id.Value;
                bool exists = f.Context.ResourceManager.GetAsset(ws.WeaponCollider.Id) != null ||
                              f.DynamicAssetDB.FindAsset(ws.WeaponCollider.Id) != null;
                if (!exists)
                    errors.Add($"WeaponStaticData {kvp.Key} WeaponCollider 0x{unchecked((ulong)cid):X} TargetAssetNotFound");
            }
            if (kvp.Value is ActionData act && act.TimelineData?.ProjectileEvents != null)
            {
                foreach (var evt in act.TimelineData.ProjectileEvents)
                {
                    long pid = evt?.OverrideProjectile.Id.Value ?? 0;
                    if (pid == 0) continue;
                    bool exists = f.Context.ResourceManager.GetAsset(evt.OverrideProjectile.Id) != null ||
                                  f.DynamicAssetDB.FindAsset(evt.OverrideProjectile.Id) != null;
                    if (!exists)
                        errors.Add($"ActionData {kvp.Key} OverrideProjectile 0x{unchecked((ulong)pid):X} TargetAssetNotFound");
                }
            }
        }
        return errors;
    }

    private static World CreateSharedQdbNextSession(World previous, int pointer, bool offline)
    {
        M.Start();
        var next = new World(pointer);
        next.F.Context.ResourceManager = previous.F.Context.ResourceManager;
        next.F.Game = new() { Offline = offline };
        return next;
    }

    private static void ReentrySharedQdbValidation()
    {
        var s1 = new World(pointer: 10);
        // Mirror public QDB: 7 clear gems + 2 bleed spikes are unique items with non-White UniqueRarity.
        long[] uniqueEleanorGuids =
        {
            4477757756196945340L, 2248649211323206320L, 126400104735597409L,
            4582487874410437966L, 2959059658305848422L, 384318304913998139L,
            1376567887329157542L, 4080977350168865337L, 3416366013415042330L,
        };
        foreach (long g in uniqueEleanorGuids)
        {
            var data = (HeroItemData)s1.F.Context.ResourceManager.GetAsset(World.Id(g));
            data.UniqueItemConfig = new UniqueItemConfig { IsUnique = true, UniqueRarity = ItemRarity.Blue };
        }
        // Also test a Gold unique weapon/item to prove general UniqueItemConfig handling.
        var whipStatic = (WeaponStaticData)s1.F.Context.ResourceManager.GetAsset(World.Id(ArsenalCatalog.PlagueWhipItemGuid));
        whipStatic.UniqueItemConfig = new UniqueItemConfig { IsUnique = true, UniqueRarity = ItemRarity.Gold };

        // Session 1: Prefix -> ValidateAssets -> Postfix
        M.Prefix(s1.F);
        var s1Errors = SimulateValidateAssets(s1.F);
        Check(s1Errors.Count == 0, "session 1 ValidateAssets passes cleanly");
        M.Postfix(s1.F);

        Check(whipStatic.WeaponCollider.Id.Value == ArsenalCatalog.PlagueWhipRuntimeColliderGuid,
            "session 1 binds PlagueWhip WeaponCollider to dynamic collider");
        foreach (var (_, tableGuid) in ArsenalCatalog.Vendors[0].StockTables)
        {
            var table = s1.Table(tableGuid);
            foreach (long g in uniqueEleanorGuids)
            {
                PersistentItemInstance found = null;
                for (int i = 0; i < table.Items.Length; ++i)
                    if (table.Items[i].Item.ItemData.Id.Value == g) { found = table.Items[i].Item; break; }
                Check(found != null && found.Rarity == ItemRarity.Blue, $"Eleanor table {tableGuid} item {g} has UniqueRarity Blue");
            }
        }
        AddShelf(s1, 1, 55);
        M.Tick(s1.F, ArsenalPolicy.ShelfSettleFrames + 2);
        foreach (long g in uniqueEleanorGuids)
            Check(s1.F.CreatedRarities.TryGetValue(g, out var r) && r == ItemRarity.Blue, $"live shelf creates unique item {g} with Blue rarity");

        // Repeat OnInit in SAME session must keep dynamic collider intact (DynamicAssetDB already holds it)
        M.Prefix(s1.F);
        Check(whipStatic.WeaponCollider.Id.Value == ArsenalCatalog.PlagueWhipRuntimeColliderGuid,
            "repeat OnInit in same session preserves live dynamic collider");
        Check(SimulateValidateAssets(s1.F).Count == 0, "repeat OnInit in same session validates cleanly");

        // Session 2 (exit to main menu -> re-enter): SAME static ResourceManager, FRESH DynamicAssetDB & Storage
        var s2 = CreateSharedQdbNextSession(s1, pointer: 11, offline: true);
        Check(s2.F.DynamicAssetDB.FindAsset(World.Id(ArsenalCatalog.PlagueWhipRuntimeColliderGuid)) == null,
            "session 2 starts with fresh empty DynamicAssetDB");

        M.Prefix(s2.F);
        Check(whipStatic.WeaponCollider.Id.Value == 0,
            "session 2 Prefix restores dangling dynamic WeaponCollider to vanilla before ValidateAssets");
        var s2Errors = SimulateValidateAssets(s2.F);
        Check(s2Errors.Count == 0, "session 2 ValidateAssets passes with 0 errors: " + string.Join("; ", s2Errors));

        M.Postfix(s2.F);
        Check(whipStatic.WeaponCollider.Id.Value == ArsenalCatalog.PlagueWhipRuntimeColliderGuid &&
              s2.F.DynamicAssetDB.FindAsset(World.Id(ArsenalCatalog.PlagueWhipRuntimeColliderGuid)) != null,
            "session 2 Postfix re-publishes dynamic PlagueWhip collider cleanly");
        Check(SimulateValidateAssets(s2.F).Count == 0, "session 2 post-init state validates cleanly");
    }

    private static void OfflineToOnlineReentryRevertsStaticQdb()
    {
        var s1 = new World(pointer: 20);
        var whipStatic = (WeaponStaticData)s1.F.Context.ResourceManager.GetAsset(World.Id(ArsenalCatalog.PlagueWhipItemGuid));
        var eleanorTable = s1.Table(ArsenalCatalog.Vendors[0].StockTables[0].TableGuid);
        var bal = (BalanceConfigData)s1.F.Context.ResourceManager.GetAsset(World.Id(ArsenalCatalog.BalanceConfigGuid));
        s1.Init();
        Check(whipStatic.WeaponCollider.Id.Value == ArsenalCatalog.PlagueWhipRuntimeColliderGuid &&
              whipStatic.ThomasApproved && eleanorTable.Items.Length > 0 &&
              bal.Weapon.CoreStatModifiers.ContainsKey(WeaponType.Whip),
            "offline session 1 mutates static QDB");

        // Session 2 enters online room with default allow_online_coop=false
        var s2 = CreateSharedQdbNextSession(s1, pointer: 21, offline: false);
        M.Prefix(s2.F);
        var errors = SimulateValidateAssets(s2.F);
        Check(errors.Count == 0, "online session 2 ValidateAssets passes with 0 errors: " + string.Join("; ", errors));
        Check(whipStatic.WeaponCollider.Id.Value == 0 &&
              !whipStatic.ThomasApproved &&
              whipStatic.Class == WeaponClass.None &&
              eleanorTable.Items.Length == 0 &&
              !bal.Weapon.CoreStatModifiers.ContainsKey(WeaponType.Whip),
            "online session 2 Prefix reverts prior offline static QDB mutations to vanilla");
        M.Postfix(s2.F);
        Check(!M.CurrentModsApplied, "online session 2 stays vanilla after Postfix");
    }
}
