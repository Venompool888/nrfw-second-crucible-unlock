using System.Reflection;
using System.Runtime.Loader;
using Il2Cpp;
using Il2CppQuantum;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using Nrfw;
using NRFWWeapons;
using Visit = System.Action<Il2Cpp.HeroItemDataAsset,System.Action<System.Action,System.Func<bool>,System.Action>>;

int passed = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    ++passed;
}
VendorTableData Publish()
{
    var table = new VendorTableData();
    var vanilla = new VendorTableData.VendorTableItem { Address = (IntPtr)1 };
    var own = new VendorTableData.VendorTableItem { Address = (IntPtr)2 };
    FrameWriteGate.PublishStock(table, new(new[] {vanilla, own}), 1);
    return table;
}
GrowthChecks.Run(Check);
var mod = new WeaponsMod();
var releases = WeaponsMod.Releases;
var ctx = new RuntimeAssetResolutionContext { Address = (IntPtr)3 };
AssetGuid id = new(4);
var rows = new ViewOwnership();
ResolverViews.Insert(rows, ctx, id, new() { Address = (IntPtr)5 }, new() { Address = (IntPtr)6 });
var foreign = new AssetBase { Address = (IntPtr)7 };
ctx.m_loadedWrappers[id] = foreign;
int destroy = 0, errors = 0;
var retry = new ResolverViews(_ => errors++, _ => {});
var flaky = new ViewOwnership();
bool owned = true, fail = true;
flaky.Insert(() => {}, () => fail ? throw new Exception("unavailable") : owned, () => owned = false);
retry.Retire(flaky, () => destroy++);
retry.Finish();
Check(errors == 1 && MelonCoroutines.Started.Count == 1 && destroy == 0, "failed hot cleanup must retain owner and retry");
var scheduled = MelonCoroutines.Started.Single();
Check(scheduled.MoveNext(), "retry must yield");
fail = false;
Check(SpinWait.SpinUntil(() => !scheduled.MoveNext(), 2000) && !owned && destroy == 1, "hot retry removes and destroys exactly once");

releases.Retire(rows, () => { Engine.Touch(); destroy++; });
var first = Publish();
mod.OnDeinitializeMelon();
Check(!ProcessLifetime.IsQuitting, "unregister must not poison the next world");
Check(first.Raw.Data.Length == 1 && first.Raw.Data[0].Address == (IntPtr)1, "hot unload removes only the owned shop row");
Check(ctx.m_assetByGuid.Count == 0 && ctx.m_loadedWrappers[id] == foreign && destroy == 2, "release owned asset but not foreign wrapper");
Check(WeaponsMod.Unpatches == 2 && WeaponsMod.Retires == 1, "hot unload retires views and both patch owners");
Check(WeaponsMod.SoftChainDisposals == 1, "hot unload disposes nunchaku soft chains (trunk T-123) once");

// Queue a retry before quit, plus one not-yet-attempted row. Retrying the
// former or even matching the latter after quit is an engine access.
var delayed = new ViewOwnership();
delayed.Insert(() => {}, () => { Engine.Touch(); throw new Exception("unavailable"); }, () => Engine.Touch());
retry.Retire(delayed, Engine.Touch);
retry.Finish();
scheduled = MelonCoroutines.Started.Last();
Check(scheduled.MoveNext(), "second retry in flight");
releases.Retire(delayed, Engine.Touch);
releases.Bind("Fixture", Engine.Touch, () => IntPtr.Zero, () => ctx, _ => Engine.Touch());
const string key = "NRFW.SessionViews.Fixture";
var cachedProvider = (Action<Visit>)AppDomain.CurrentDomain.GetData(key);
var last = Publish();
// Load only a second copy of THIS all-fake test binary, never a mod/game DLL.
var peer = new AssemblyLoadContext("second fake plugin", isCollectible: true);
var peerState = peer.LoadFromAssemblyPath(Assembly.GetExecutingAssembly().Location).GetType("Nrfw.ProcessLifetime", true);
var peerQuery = peerState.GetProperty("IsQuitting", BindingFlags.NonPublic | BindingFlags.Static);
Check(!(bool)peerQuery.GetValue(null), "independent initialized plugin starts live");
int before = Engine.Calls;
mod.OnApplicationQuit();
Check(ProcessLifetime.IsQuitting && (bool)peerQuery.GetValue(null), "quit is visible across plugin assemblies");
Check(AppDomain.CurrentDomain.GetData(key) == null, "quit withdraws provider before deinit");
cachedProvider(null);
Check(!scheduled.MoveNext(), "already scheduled retry stops");
mod.OnDeinitializeMelon();
mod.OnApplicationQuit();
mod.OnDeinitializeMelon();
FrameWriteGate.PublishStock(last, null, 0);
Check(!FrameWriteGate.Allows(new Frame()), "no frame probe after quit");
Check(Engine.Calls == before && last.Raw.Data.Length == 2, "quit/deinit/repeat and late callbacks: zero engine access");
Check(AppDomain.CurrentDomain.GetData(key) == null && MelonCoroutines.Started.Count == 2, "drop provider and schedule no new retry");
Check(WeaponsMod.Unpatches == 2 && WeaponsMod.Retires == 1 && WeaponsMod.SoftChainDisposals == 1 && WeaponsMod.Flushes == 5, "only managed finalization on repeated exit");
peer.Unload();
PluginContracts.CheckAll(Check);
Console.WriteLine($"ProcessLifetime: {passed} managed lifecycle checks passed");
