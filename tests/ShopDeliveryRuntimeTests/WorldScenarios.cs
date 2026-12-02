using Arsenal;
using Il2CppQuantum;
using Il2CppQuantum.Avoidance;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    internal class Il2CppReferenceArray<T> : List<T>
    {
        internal Il2CppReferenceArray(T[] values) : base(values) { }
        private static int _next;
        public IntPtr Pointer = (IntPtr)(++_next);
        public int Length => Count;
    }
}
namespace Il2CppInterop.Runtime { internal static class Il2CppType { public static Type Of<T>() => typeof(T); } }
namespace Il2CppQuantum
{
    internal class SystemBase { public Type GetIl2CppType() => GetType(); }
    internal struct FP { public long RawValue; }
    internal class SimulationConfig { public AiConfig Ai = new(); }
    internal class AiConfig { public bool AvoidanceEnabled; public int AvoidanceMaxAgents, AvoidanceMaxObstacles, AvoidanceUpdateInterval; public FP AvoidanceTimeHorizon, AvoidanceBoundRadiusScale; }
    internal class Ref { public AssetGuid Id; public Ref(long id) => Id.Value = id; }
    internal class Condition { public IntPtr Pointer = (IntPtr)1; }
    internal class Item { public Ref ItemData; }
    internal class VendorTableData {
        private static int next;
        public IntPtr Pointer = new(++next);
        internal class VendorTableItem { public Item Item; public Condition Conditions; public IntPtr Pointer; }
        public Il2CppReferenceArray<VendorTableItem> Items;
    }
    internal class RewardVendorTableData : VendorTableData { public Ref[] AdditionalTables; }
}
namespace Il2CppQuantum.Avoidance
{
    internal class LocalAvoidanceSystem : SystemBase { internal static int Calls; public void Update(Frame f) { if (!f.SimulationConfig.Ai.AvoidanceEnabled) throw new Exception(); Calls++; } }
}
namespace TownEconomy
{
    public sealed partial class TownEconomyMod
    {
        static bool _enabled=true, _enableVendorTier4=true, AvoidancePrefEnabled;
        static AvoidanceSettings _avoidance = new(false, 10, 12, 3, 1f, 1f);
        static Dictionary<long, RewardVendorTableData> tables = new();
        static T FindAsset<T>(Frame f, long guid) where T : class => tables.GetValueOrDefault(guid) as T;
        static Condition CopyUnconditionalStockConditions(Frame f) => new();
        static void Write(string s) { }
        static void LogError(string where, Exception e) => throw new Exception(where, e);
        internal static void CheckLateRestock(Frame f, Action<bool,string> check)
        {
            var old = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(Array.Empty<VendorTableData.VendorTableItem>());
            var visible = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(Array.Empty<VendorTableData.VendorTableItem>());
            var table = new RewardVendorTableData { Items = visible };
            var scope = new RestockScope { Applied = 1 };
            scope.Changes.Add((table, old, visible));
            Nrfw.ProcessLifetime.BeginQuit();
            AfterRestock(scope);
            check(table.Items == visible && scope.Applied == 1, "late finalizer does not inspect or restore projected rows");
            BeforeRestock(f, out var late);
            check(late == null, "late restock cannot publish a projection");
        }
        internal static void CheckWorld(Frame f, Action<bool,string> check)
        {
            var systems = new Il2CppReferenceArray<SystemBase>(Array.Empty<SystemBase>());
            SnapshotAvoidance(systems); AvoidancePrefEnabled=true; TickAvoidance(f);
            check(LocalAvoidanceSystem.Calls==0, "toggle not live in first realm");
            SnapshotAvoidance(systems); f.Game.Pointer=(IntPtr)3; TickAvoidance(f);
            check(LocalAvoidanceSystem.Calls==0 && !f.SimulationConfig.Ai.AvoidanceEnabled, "old game no ORCA config write");
            f.Game.Pointer=(IntPtr)1; TickAvoidance(f);
            check(LocalAvoidanceSystem.Calls==1 && _avoidanceActive && !f.SimulationConfig.Ai.AvoidanceEnabled && f.SimulationConfig.Ai.AvoidanceMaxAgents==0, "second realm runs with scoped config");
            AvoidancePrefEnabled=false; SnapshotAvoidance(systems); TickAvoidance(f);
            check(LocalAvoidanceSystem.Calls==1, "third realm switched off");
            AvoidancePrefEnabled=true; SnapshotAvoidance(new(new SystemBase[]{new LocalAvoidanceSystem()})); TickAvoidance(f);
            check(LocalAvoidanceSystem.Calls==1, "never double-run native system");

            foreach (var vendor in ArsenalCatalog.Vendors)
            {
                tables.Clear();
                var spec=TownEconomyPolicy.VendorTier4Specs.Single(s=>s.HighTierStockTableGuids.Contains(vendor.StockTables[1].TableGuid));
                var gear=ArsenalCatalog.EquipmentAndConsumables.Where(e=>e.Vendor==vendor.Bucket).Select(e=>e.ItemGuid).ToArray();
                var rowset=gear.Select(g=>new VendorTableData.VendorTableItem { Item=new Item{ItemData=new(g)}, Conditions=new Condition() }).ToArray();
                var root=vendor.StockTables[0].TableGuid;
                tables[root]=new(){Items=new(rowset)};
                // Independent sentinel for the shipped intermediate tier; L3 references L2, not L1 directly.
                tables[-2]=new(){AdditionalTables=new[]{new Ref(root)}};
                tables[spec.Level3StockTableGuid]=new(){AdditionalTables=new[]{new Ref(-2)}};
                long prev=spec.Level3StockTableGuid;
                foreach (var id in spec.HighTierStockTableGuids) { tables[id]=new(){ Items=new(rowset),AdditionalTables=new[]{new Ref(prev)} };prev=id; }
                var high=tables[prev]; var old=high.Items;
                f.Allowed=false; BeforeRestock(f,out var blocked); check(blocked==null && high.Items==old,vendor.Key+" offline gate");
                f.Allowed=true; BeforeRestock(f,out var scope);
                check(gear.Length>0 && gear.Distinct().Count()==gear.Length && tables[root].Items.Count==gear.Length && spec.HighTierStockTableGuids.All(id=>tables[id].Items.Count==0),vendor.Key+" each inherited GUID once");
                AfterRestock(scope); check(high.Items==old,vendor.Key+" original writer rows restored");
                high.AdditionalTables=null; BeforeRestock(f,out scope); check(high.Items==old,vendor.Key+" disconnected branch preserved"); AfterRestock(scope);
            }
        }
    }
}
