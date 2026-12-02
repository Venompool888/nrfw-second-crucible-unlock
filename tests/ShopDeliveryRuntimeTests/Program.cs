using Il2CppQuantum;
using Nrfw;

var frame = new Frame();
var shop = new ShopDelivery();
var errors = new List<string>();
int creates = 0;
bool Run(long activity = 1, long guid = 2) => shop.Fill(frame, activity, guid, 5,
    count => { creates++; return new EntityRef { Raw = 88 }; }, null, errors.Add, (_, e) => errors.Add(e.Message));
int cases = 0;
void Check(bool ok, string scenario) { if (!ok) throw new Exception(scenario); Console.WriteLine("PASS " + scenario); cases++; }
Check(!Run() && creates == 0, "no permit");
frame.Allowed = true;
Check(!Run() && creates == 0, "late activity");
frame.InstanceDataStorage.m_storageRuntimeActivity.m_lookup.Add(1);
Check(!Run() && creates == 0, "late shelf");
frame.Shelf = 7; frame.Count = 2; frame.FailTransfer = true;
Check(!Run() && creates == 1 && frame.Count == 2, "failed transfer not done");
frame.FailTransfer = false;
Check(Run() && creates == 1 && frame.Count == 5, "retry same entity and only deficit");
frame.Count = 0;
Check(Run() && frame.Count == 0, "purchase not restocked by retry");
Check(!Run(3) && creates == 1, "second independent activity pending");
frame.InstanceDataStorage.m_storageRuntimeActivity.m_lookup.Add(3);
Check(Run(3) && frame.Count == 5, "second activity loads");
frame.Throw = true;
for (int i=0;i<1800;i++) Run(3, 4);
Check(frame.Throws == 3, "1800-frame persistent read fault fused by row");
frame.Throw = false; frame.Count = 0;
Check(Run(3, 5) && frame.Count == 5, "unrelated row healthy");
shop = new ShopDelivery(); frame.Count = 0;
Check(Run(3, 4) && frame.Count == 5, "new realm retries fused row and reused shelf raw");
var first = new TimelineActionData(); var second = new TimelineActionData();
var unsafeFirst = first.SpawnEntityEvents;
first.SpawnEntityEvents.Add(new() {entityToSpawn = new(1)});
second.SpawnEntityEvents.Add(new() {entityToSpawn = new(2)});
second.IgnoreSet = true;
bool jaw = false;
try { NRFWExotics.HookSpawnRepair.Apply(first, second, _ => false, _ => {}); jaw = true; } catch (InvalidOperationException) { }
Check(first.SpawnEntityEvents == unsafeFirst && !NRFWExotics.ExoticsPolicy.RepairAllowsSale(NRFWExotics.ExoticsPolicy.JawGutterItemGuid,jaw,true,true), "second spawn write ignored: rollback first and block sale");
second.IgnoreSet = false;
NRFWExotics.HookSpawnRepair.Apply(first, second, id => id == 2, _ => {});
Check(first.SpawnEntityEvents.Count == 0 && second.SpawnEntityEvents.Count == 1, "keep only verified spawn targets");
TownEconomy.TownEconomyMod.CheckWorld(frame, Check);
NRFWWeapons.WeaponsMod.CheckHands(Check);
TownEconomy.TownEconomyMod.CheckLateRestock(frame, Check);
Console.WriteLine($"ShopDeliveryRuntimeTests: {cases}/{cases} scenarios passed");

namespace Nrfw { internal static class ExcavationModeGate { internal static bool IsConfirmedOfflineSession(IntPtr game, IntPtr storage, bool offline) => game == (IntPtr)1 && storage == (IntPtr)2 && offline; } }
namespace Il2CppSystem.Collections.Generic { internal class List<T> : System.Collections.Generic.List<T> { static int seq; public IntPtr Pointer = new(++seq); } }
namespace Il2CppQuantum {
    internal class ActionSpawnEntityEvent { public Ref entityToSpawn; }
    internal class TimelineActionData { public bool IgnoreSet; private Il2CppSystem.Collections.Generic.List<ActionSpawnEntityEvent> events = new(); public Il2CppSystem.Collections.Generic.List<ActionSpawnEntityEvent> SpawnEntityEvents { get => events; set { if (!IgnoreSet) events=value; } } }
    internal struct EntityRef { public ulong Raw; public bool IsValid => Raw != 0; }
    internal struct AssetGuid { public long Value; }
    internal struct AssetRefHeroItemData { public AssetGuid Id; }
    internal struct RuntimeActivityId { public long InternalId; }
    internal enum NewInventoryItemSource { Loot }
    internal class Frame { public Game Game = new(); public bool Allowed { get => Game.IsOffline; set => Game.IsOffline=value; } public bool IsVerified=true; public int Number=30; public SimulationConfig SimulationConfig = new(); public bool FailTransfer, Throw; public int Throws, Count; public ulong Shelf; public Storage InstanceDataStorage = new(); }
    internal class Game { public IntPtr Pointer = (IntPtr)1; public bool IsOffline; }
    internal class Storage { public IntPtr Pointer = (IntPtr)2; public Rows m_storageRuntimeActivity = new(); public Storage Resolve(RuntimeActivityId id) => this; public Storage Get(Frame f) => this; public EntityRef GetInventoryEntity(Frame f) => new() { Raw=f.Shelf }; }
    internal class Rows { public Lookup m_lookup = new(); }
    internal class Lookup : HashSet<long> { public bool ContainsKey(long key) => Contains(key); }
    internal static class InventoryAPI {
        public static EntityRef GetInventoryEntity(Frame f, EntityRef e) => e;
        public static int GetItemMatchingCount(Frame f, EntityRef shelf, AssetRefHeroItemData id, bool nested) { if (f.Throw) { f.Throws++; throw new Exception("injected getter"); } return f.Count; }
        public static void TransferCount(Frame f, EntityRef shelf, EntityRef entity, int count, NewInventoryItemSource source, bool a, bool b, bool c) { if (!f.FailTransfer) f.Count += count; }
    }
}
