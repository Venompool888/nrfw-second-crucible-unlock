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
        internal static void Start() { AfterCreateSystems(); Program.Check(_worldSimSeen, "world boundary latched"); }
        internal static void Prefix(Frame f) => BeforeContentInit(f);
        internal static void Postfix(Frame f) => AfterContentInit(f);
        internal static void Tick(Frame f, int n) { _session.HeroRaw = 17; while (n-- > 0) AfterEndOfFrame(f); }
        private static T Asset<T>(Frame f, long id) where T : AssetObject => f.Context.ResourceManager.GetAsset(new() { Value = id })?.TryCast<T>();
        private static AssetRefHeroItemData ItemRef(long id) => new() { Id = new() { Value = id } };
        private static void PatchShieldRuneTemplates(Frame f) { ++f.Prefixes; B.CloneForPrefix(f); }
        private static void SyncShieldRuneData(Frame f) => ++f.Syncs;
        private static void PatchPlugAndPlayRuneTemplates(Frame f) { }
        private static void PatchEquipmentAndConsumableTemplates(Frame f) { if (++f.Equips == 1 && f.FailEquipment) throw new Exception("template"); }
        private static void PatchBleedEnchantments(Frame f) { }
        private static void SyncPlugAndPlayRuneData(Frame f) { }
    }
    internal static partial class ArsenalBucklerRepair
    {
        internal static void Connect() => _log = M.Logs.Add;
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
        foreach (var item in ArsenalPolicy.GetAllShoppableItems()) Put(item.ItemGuid, new HeroItemData());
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
        M.Logs.Clear(); B.BoomerangEnabled = true;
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
        Run("text hook exceptions and context recovery", M.TestPresentation);
        Run("owner teardown and active flight cleanup twice", M.TestUnload);
        Run("upgrade cost level clamp and 8-error circuit breaker", UpgradeCostClamp);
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
    private static void UpgradeCostClamp()
    {
        ArsenalUpgradeCostGuard.Install(new HarmonyLib.Harmony(), M.Logs.Add);
        var ctx = new FakeAssetResolutionContext();
        ctx.Templates[210125241162334235L] = new ItemUpgradeTemplateData { UpgradeLevels = new Il2CppReferenceArray<ItemUpgradeTemplateLevelData>(16) };
        var shield = new HeroItemData { Guid = World.Id(1900163309539848596L), UpgradeTemplate = new() { Id = World.Id(210125241162334235L) } };

        int lvl = 29;
        for (int i = 0; i < 10; ++i)
        {
            lvl = 29;
            ArsenalUpgradeCostGuard.BeforeGetUpgradeIngredientsItemValue(ctx, shield, ref lvl);
            Check(lvl == 16, "level 29 clamped to 16");
        }
        Check(M.Logs.Count(l => l.StartsWith("upgrade-cost clamped item=1900163309539848596")) == 1, "per-GUID clamp log deduped");

        lvl = 12;
        ArsenalUpgradeCostGuard.BeforeGetUpgradeIngredientsItemValue(ctx, shield, ref lvl);
        Check(lvl == 12, "in-bounds level 12 unchanged");

        ctx.ThrowOnGet = true;
        for (int i = 0; i < 12; ++i)
        {
            lvl = 29;
            ArsenalUpgradeCostGuard.BeforeGetUpgradeIngredientsItemValue(ctx, shield, ref lvl);
            Check(lvl == 29, "fault does not alter level");
        }
        Check(M.Logs.Count(l => l.StartsWith("ERROR[upgrade-cost]")) == 1 && M.Logs.Count(l => l.StartsWith("DISABLED[upgrade-cost]")) == 1, "circuit breaker trips at 8 consecutive errors");

        ctx.ThrowOnGet = false;
        lvl = 29;
        ArsenalUpgradeCostGuard.BeforeGetUpgradeIngredientsItemValue(ctx, shield, ref lvl);
        Check(lvl == 29, "disabled guard stays disabled until session reset");

        M.Start();
        lvl = 29;
        ArsenalUpgradeCostGuard.BeforeGetUpgradeIngredientsItemValue(ctx, shield, ref lvl);
        Check(lvl == 16, "session reset re-enables upgrade-cost guard");
    }
}
