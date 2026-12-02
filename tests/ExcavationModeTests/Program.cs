using System;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using ExcavationMode;
using Nrfw;
using Nrfw.Ui;

int passed = 0, failed = 0;
void Check(bool condition, string label)
{
    if (condition) passed++;
    else { failed++; Console.WriteLine("FAIL: " + label); }
}

string root = Path.Combine(Path.GetPathRoot(Path.GetTempPath()), "T-068-tests");
string gameRoot = Path.Combine(root, "Copy Library", "steamapps", "common", "NoRestForTheWicked");
string original = Path.Combine(root, "Steam Library", "steamapps", "common", "NoRestForTheWicked");
string dataPath = Path.Combine(gameRoot, "NoRestForTheWicked_Data");
string store = Path.Combine(root, "Copy Library", "DataStore");
string localLow = Path.Combine(root, "User", "AppData", "LocalLow");
string Config(int version, string dataStoreRoot, string expectedGameRoot, string originalGameRoot) =>
    JsonSerializer.Serialize(new { configVersion = version, dataStoreRoot, expectedGameRoot, originalGameRoot });

var config = ExcavationModePolicy.ParseConfig(Config(1, store + "/", gameRoot, original));
Check(config == new ExcavationConfig(store, gameRoot, original), "v1 absolute paths are parsed and normalized");
foreach (string json in new[] { "", "null", "{}", "{", "[]", Config(2, store, gameRoot, original),
    Config(1, "DataStore", gameRoot, original), Config(1, store, "", original), Config(1, store, gameRoot, null),
    Config(1, store, gameRoot, "relative"), Config(1, store, gameRoot, gameRoot.ToUpperInvariant()) })
    Check(ExcavationModePolicy.ParseConfig(json) == null, "invalid config: " + json);

Check(ExcavationModePolicy.PathsEqual(store, store.ToUpperInvariant() + "/./"), "normalized case-insensitive path equality");
Check(ExcavationModePolicy.IsWithin(dataPath.ToUpperInvariant(), gameRoot + "/"), "child under normalized root");
Check(ExcavationModePolicy.IsWithin(gameRoot, gameRoot), "same directory counts as within");
Check(!ExcavationModePolicy.IsWithin(gameRoot + "-old/data", gameRoot), "sibling with shared prefix is outside");
Check(!ExcavationModePolicy.IsWithin(gameRoot + "/../other/data", gameRoot), "dot-dot cannot escape root comparison");

foreach (var row in new (ExcavationConfig Config, string DataPath, bool Store, bool Seeded, bool Csv, string Error)[]
{
    (config, dataPath, true, true, true, null),
    (null, dataPath, true, true, true, "invalid config"),
    (config, original + "/data", true, true, true, "game is in original root"),
    (config with { OriginalGameRoot = root }, dataPath, true, true, true, "game is in original root"),
    (config, gameRoot, true, true, true, "game is outside expected root"),
    (config, gameRoot + "-old/data", true, true, true, "game is outside expected root"),
    (config with { DataStoreRoot = localLow }, dataPath, true, true, true, "datastore is in LocalLow"),
    (config with { DataStoreRoot = localLow + "/DataStore" }, dataPath, true, true, true, "datastore is in LocalLow"),
    (config with { DataStoreRoot = localLow + "-copy/DataStore" }, dataPath, true, true, true, null),
    (config, dataPath, false, true, true, "datastore missing"),
    (config, dataPath, true, false, true, "seed marker missing"),
    (config, dataPath, true, true, false, "override CSV missing"),
})
    Check((ExcavationModePolicy.CheckStartupPaths(row.Config, row.DataPath, localLow) ??
        ExcavationModePolicy.CheckStartupFiles(row.Store, row.Seeded, row.Csv)) == row.Error,
        "startup: " + (row.Error ?? "accepted"));

foreach (var row in new (string Store, bool? Offline, string State)[]
{
    (store.ToUpperInvariant() + "/", true, "ready"), (store, false, "failed"), (store, null, "pending"),
    (store + "-other", true, "failed"), (store + "-other", false, "failed"), (store + "-other", null, "failed"),
    (null, true, "pending"), (null, false, "failed"), (null, null, "pending"),
    ("relative", true, "failed"), (store + "/29466", true, "ready"), (store + "/29466", null, "pending"),
})
    Check(ExcavationModePolicy.CheckRuntime(store, row.Store, row.Offline).State == row.State,
        $"runtime: store={row.Store ?? "unknown"}, offline={row.Offline?.ToString() ?? "unknown"} -> {row.State}");

string Csv(string rows) => "Path,Configuration,Override\r\n" + rows;
string StoreRow(string value) => ",DataStorePath," + value + "\r\n";
string OfflineRow(string value) => ",ForceOfflineMode," + value + "\r\n";
string validRows = StoreRow(store) + OfflineRow("true");
foreach (var row in new (string Csv, string ExpectedStore, string Error)[]
{
    (Csv(validRows), store, null),
    (Csv("\r\n# comment,\"not a CSV field\r\n\n" + StoreRow(store) + "\"# quoted Path\",ignored\r\n" + OfflineRow("true") + "\r\n"), store, null),
    (Csv("# comment instead of required rows"), store, "override CSV missing DataStorePath"),
    ("Bad,Configuration,Override\r\n" + validRows, store, "override CSV header must be Path,Configuration,Override"),
    ("Configuration,Path,Override\r\n" + validRows, store, "override CSV header must be Path,Configuration,Override"),
    (Csv("DataStorePath,," + store + "\r\n" + OfflineRow("true")), store, "override CSV missing DataStorePath"),
    (Csv(StoreRow(store)), store, "override CSV missing ForceOfflineMode"),
    (Csv(OfflineRow("true")), store, "override CSV missing DataStorePath"),
    (Csv(StoreRow(store + "-different") + OfflineRow("true")), store, "override CSV DataStorePath mismatch"),
    (Csv(validRows + StoreRow(store + "-different")), store, "override CSV DataStorePath mismatch"),
    (Csv(StoreRow(store.ToUpperInvariant() + "/./") + OfflineRow("\"TrUe\"")), store, null),
    (Csv(StoreRow(store) + OfflineRow("false")), store, "override CSV ForceOfflineMode must be true"),
    (Csv(StoreRow(store) + OfflineRow("1")), store, "override CSV ForceOfflineMode must be true"),
    (Csv(StoreRow("\"" + store + ", copy\"") + OfflineRow(" true ")), store + ", copy", null),
    (Csv("\"a,\"\"b\"\"\",Other,\"first\r\nsecond\"\r\n" + validRows), store, null),
    (Csv("\"" + dataPath + "\",DataStorePath," + store + "\r\n" + OfflineRow("true")), store, null),
    (Csv("ignored,DataStorePath," + store + "\r\n" + OfflineRow("true")), store, "override CSV missing DataStorePath"),
    (Csv(validRows + ",Other,too,many\r\n"), store, "override CSV row must contain three columns"),
    (Csv(validRows + ",Other,\"unterminated"), store, "override CSV invalid quoting"),
    (Csv(validRows + ",Other,un\"quoted"), store, "override CSV invalid quoting"),
    (Csv(validRows + ",Other,\"quoted\"text"), store, "override CSV invalid quoting"),
    (Csv(validRows.TrimEnd('\r', '\n')), store, null),
})
    Check(ExcavationModePolicy.CheckOverrideCsv(row.Csv, row.ExpectedStore, dataPath) == row.Error,
        "override CSV: " + (row.Error ?? "accepted"));

Check(ExcavationModePolicy.CheckStartupFiles(true, true, true, true) == "datastore contains a reparse point",
    "startup rejects a root or scanned descendant reparse point");
Check(ExcavationModePolicy.CheckRuntime(store, store, true, true) == ("failed", "datastore contains a reparse point"),
    "runtime rejects a reparse point at the root");
Check(ExcavationModePolicy.CheckRuntime(store, store + "/29466/child", true, true) == ("failed", "datastore contains a reparse point"),
    "runtime rejects a reparse point in the path to a descendant");

var monitor = new ExcavationRuntimeChecks();
Check(monitor.Check(900000, false, store, null, null, false).State == "pending", "no timeout before the first active ViewFrame");
monitor.ObserveViewFrame(901000);
monitor.ObserveViewFrame(950000);
Check(monitor.Check(1500999, false, store, null, null, false).State == "pending", "uninitialized for under 600 seconds after ViewFrame");
Check(monitor.Check(1501000, false, store, null, null, false) == ("failed", "timeout"), "uninitialized for 600 seconds after first ViewFrame");
monitor = new ExcavationRuntimeChecks();
monitor.ObserveViewFrame(1000);
Check(monitor.Check(599000, true, store, null, null, false).State == "pending", "directory timeout starts upon initialization");
Check(monitor.Check(898999, true, store, " ", true, false).State == "pending", "initialized and missing directory for under 300 seconds");
Check(monitor.Check(899000, true, store, null, null, false) == ("failed", "timeout"), "initialized and missing directory for 300 seconds");
monitor = new ExcavationRuntimeChecks();
Check(monitor.Check(181000, true, store, store, null, false).State == "pending", "initialized with a directory: no game-entry timeout");
Check(monitor.Check(240000, true, store, null, null, false).State == "pending", "losing a known directory starts a new timeout");
Check(monitor.Check(250000, true, store, store, true, false).State == "ready", "directory recovers and game is offline");
Check(monitor.Check(251000, true, store, null, null, false).State == "pending", "ready can return to pending");
Check(monitor.Check(550999, true, store, null, null, false).State == "pending", "a successful directory read reset the missing timer");
Check(monitor.Check(552000, true, store, store, true, false).State == "ready" &&
    monitor.Check(554000, true, store, store + "-different", true, false).State == "failed", "datastore mismatch fails after ready");
monitor = new ExcavationRuntimeChecks();
Check(monitor.Check(1000, true, store, store, true, false).State == "ready" &&
    monitor.Check(3000, true, store, store, false, false).State == "failed", "going online fails after ready");
monitor = new ExcavationRuntimeChecks();
for (int i = 1; i <= 4; i++) Check(!monitor.RecordException(i * 2000L), "ignore consecutive exception " + i);
monitor.Check(9000, false, store, null, null, false);
for (int i = 1; i <= 4; i++) Check(!monitor.RecordException(10000 + i * 2000L), "success reset exception streak: " + i);
Check(monitor.RecordException(20000), "fail after five consecutive exceptions at the 2000 ms ready cadence (T-068 rule unchanged)");
monitor = new ExcavationRuntimeChecks();
for (int i = 1; i <= 5; i++) Check(!monitor.RecordException(i * 250L), "250 ms pending cadence: five exceptions in 1.25 s do not fail: " + i);
Check(monitor.RecordException(8250), "pending cadence: still fails once the streak spans 8 s");

monitor = new ExcavationRuntimeChecks();
for (int i = 0; i < 4; ++i) monitor.RecordException(i);
monitor.Check(4, true, store, store, true, false);
Check(!monitor.RecordException(5) && !monitor.RecordException(9005), "8 seconds but only two exceptions after success");

// T-074: a throwing session read means offline=unknown and never counts toward the exception rule.
monitor = new ExcavationRuntimeChecks();
for (int i = 0; i < 50; i++)
{
    bool? read = monitor.ReadOffline(() => throw new NullReferenceException("ViewFrame+0x320"), out var readError);
    Check(read == null && readError is NullReferenceException, "session read exception -> offline=null: " + i);
}
for (int i = 1; i <= 4; i++) Check(!monitor.RecordException(i * 2000L), "session-read throws did not advance the streak: " + i);
Check(monitor.RecordException(10000), "a genuine store-check exception still counts");
Check(monitor.ReadOffline(() => true, out var okError) == true && okError == null, "session read passes value through");
Check(monitor.ReadOffline(null, out _) == null, "no view -> offline=null");

Check(!ExcavationModePolicy.RecheckStore(250,2000,store,store) && ExcavationModePolicy.RecheckStore(2000,2000,store,store) &&
    ExcavationModePolicy.RecheckStore(250,2000,store + "/other",store), "filesystem cache expires at 2s or on path change");
// T-074: poll cadence.
Check(ExcavationModePolicy.PollIntervalMs("pending") == 250, "pending polls every 250 ms");
Check(ExcavationModePolicy.PollIntervalMs("ready") == 2000, "ready polls every 2000 ms");
Check(ExcavationModePolicy.PollIntervalMs("failed") == 0, "failed is not polled");
Check(ExcavationModePolicy.PollIntervalMs(null) == 0, "unknown state is not polled");

// T-074: version label layout.
const string labelText = "NRFW 挖掘版 0.1.0-combo.20261203-1 · abc1234 · 离线 ? · 独立存档 ?";
var l1080 = ExcavationModePolicy.ComputeLabelLayout(1920, 1080, labelText);
Check(l1080.Scale == 1f && l1080.FontSize == 13 && l1080.Height == 22f, "1920x1080: scale 1, font 13, strip 22");
Check(l1080.Y + l1080.Height <= 1080 && l1080.X >= 0 && l1080.X + l1080.Width <= 1920, "1920x1080: strip inside the screen");
var l4k = ExcavationModePolicy.ComputeLabelLayout(3840, 2160, labelText);
Check(l4k.Scale == 2f && l4k.FontSize == 26 && l4k.Height == 44f, "3840x2160: scale 2, font 26, strip 44");
Check(l4k.Y + l4k.Height <= 2160 && l4k.X + l4k.Width <= 3840 && l4k.Width > l1080.Width, "3840x2160: strip inside the screen and wider");
var tiny = ExcavationModePolicy.ComputeLabelLayout(200, 150, labelText);
Check(tiny.Scale == 1f && tiny.Width <= 180f && tiny.X >= 0 && tiny.Y >= 0, "tiny window: width clamps to Screen.width-20");
var huge = ExcavationModePolicy.ComputeLabelLayout(15360, 8640, labelText);
Check(huge.Scale == 3f && huge.FontSize == 39, "scale clamps at 3");
Check(ExcavationModePolicy.EstimateTextWidth("ab\r\n", 10) == ExcavationModePolicy.EstimateTextWidth("ab", 10), "newlines add no width");
Check(ExcavationModePolicy.EstimateTextWidth(null, 10) == 0f, "null text has no width");

var domain = AppDomain.CurrentDomain;
object initialMode = domain.GetData(ExcavationModeGate.StateKey);
domain.SetData(ExcavationModeGate.StateKey, "pending");
ExcavationModeGate.PublishPermission("pending", true, true, (IntPtr)7, (IntPtr)8);
Check(!ExcavationModeGate.IsConfirmedOfflineSession((IntPtr)7,(IntPtr)8,true), "pending cannot authorize writes");
ExcavationModeGate.PublishPermission("ready", true, true, (IntPtr)7, (IntPtr)8);
Check(!ExcavationModeGate.IsConfirmedOfflineSession((IntPtr)7,(IntPtr)8,true), "unpublished ready state cannot authorize writes");
domain.SetData(ExcavationModeGate.StateKey, "ready");
Check(ExcavationModeGate.IsConfirmedOfflineSession((IntPtr)7,(IntPtr)8,true) && !ExcavationModeGate.IsConfirmedOfflineSession((IntPtr)7,(IntPtr)9,true) && !ExcavationModeGate.IsConfirmedOfflineSession((IntPtr)7,(IntPtr)8,false), "ready proof bound to game, storage and live offline bit");
ExcavationModeGate.PublishPermission("ready", true, false, (IntPtr)7, (IntPtr)8);
Check(!ExcavationModeGate.IsConfirmedOfflineSession((IntPtr)7,(IntPtr)8,true), "store mismatch revokes");
object savedState = initialMode;
try
{
    foreach (var row in new (object State, bool Allowed)[]
    {
        (null, false), ("failed", false), ("pending", true), ("ready", true), ("Ready", false), ("invalid", false), (1, false),
    })
    {
        domain.SetData(ExcavationModeGate.StateKey, row.State);
        string logged = null;
        Check(ExcavationModeGate.Check(s => logged = s) == row.Allowed &&
            logged == (row.Allowed ? null : "挖掘模式未就绪，本插件停用"), "gate: " + (row.State ?? "absent"));
    }
}
finally { domain.SetData(ExcavationModeGate.StateKey, savedState); }

{
    string plugin = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "../../../../src/ExcavationMode/bin/Release/NRFWExcavationMode.dll");
    using var pe = new PEReader(File.OpenRead(plugin));
    var reader = pe.GetMetadataReader();
    var calls = new System.Collections.Generic.HashSet<string>();
    foreach (var h in reader.MemberReferences) calls.Add(reader.GetString(reader.GetMemberReference(h).Name));
    foreach (string call in new[] { "SessionHasManualDestructionInProgress", "GetItemCategory", "GetOrAddCollection", "FromItem", "AddEntry", "get_m_heroItemDataAssets", "get_m_toolItemViews", "set_m_leftHandItem", "set_m_rightHandItem" })
        Check(calls.Contains(call), "mode consumer PE contract: " + call);
    Check(!calls.Contains("get_m_allAssets"), "mode UI does not borrow or mutate the static QDB list");
    bool tagged = false, versioned = false, infoVersioned = false;
    foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
    {
        var attribute = reader.GetCustomAttribute(handle);
        if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
        var parent = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
        if (parent.Kind != HandleKind.TypeReference) continue;
        var type = reader.GetTypeReference((TypeReferenceHandle)parent);
        if (reader.StringComparer.Equals(type.Name, "MelonInfoAttribute"))
        {
            var info = reader.GetBlobReader(attribute.Value);
            info.ReadUInt16(); info.ReadSerializedString(); info.ReadSerializedString();
            versioned = info.ReadSerializedString() == "0.1.0-combo.20261203-1";
        }
        if (reader.StringComparer.Equals(type.Name, "AssemblyInformationalVersionAttribute"))
        {
            var version = reader.GetBlobReader(attribute.Value);
            infoVersioned = version.ReadUInt16() == 1 && version.ReadSerializedString() == "0.1.0-combo.20261203-1";
        }
        if (!reader.StringComparer.Equals(type.Namespace, "System.Reflection") ||
            !reader.StringComparer.Equals(type.Name, "AssemblyMetadataAttribute")) continue;
        var blob = reader.GetBlobReader(attribute.Value);
        if (blob.ReadUInt16() == 1 && blob.ReadSerializedString() == "NrfwLine" && blob.ReadSerializedString() == "excavation")
            tagged = true;
    }
    Check(versioned, "mode MelonInfo ticket version");
    Check(infoVersioned, "NRFWExcavationMode T-101 shared UI version");
    Check(tagged, "NRFWExcavationMode.dll PE metadata: NrfwLine=excavation");

    var asmRefs = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var arh in reader.AssemblyReferences)
    {
        asmRefs.Add(reader.GetString(reader.GetAssemblyReference(arh).Name));
    }
    Check(asmRefs.Contains("UnityEngine.UI"), "NRFWExcavationMode.dll references UnityEngine.UI for uGUI ScreenSpaceOverlay badge");
    Check(!asmRefs.Contains("UnityEngine.IMGUIModule"), "NRFWExcavationMode.dll no longer depends on invisible IMGUIModule");

    bool hasGuard = false, hasHelper = false, hasCircuitBreakerField = false, hasTrySync = false, hasDestroyOverlay = false;
    foreach (var th in reader.TypeDefinitions)
    {
        var td = reader.GetTypeDefinition(th);
        string ns = reader.GetString(td.Namespace);
        string tn = reader.GetString(td.Name);
        if (ns == "Nrfw.Ui" && tn == "UguiReflectionGuard") hasGuard = true;
        else if (ns == "Nrfw.Ui" && tn == "UguiCanvasHelper") hasHelper = true;
        else if (ns == "ExcavationMode" && tn == "ExcavationModeMod")
        {
            foreach (var fh in td.GetFields())
            {
                if (reader.GetString(reader.GetFieldDefinition(fh).Name) == "_overlayInitFailed")
                    hasCircuitBreakerField = true;
            }
            foreach (var mh in td.GetMethods())
            {
                string mn = reader.GetString(reader.GetMethodDefinition(mh).Name);
                if (mn == "TrySyncOverlayUi") hasTrySync = true;
                else if (mn == "DestroyOverlayUi") hasDestroyOverlay = true;
            }
        }
    }
    Check(hasGuard && hasHelper, "NRFWExcavationMode.dll compiles shared UguiReflectionGuard + UguiCanvasHelper");
    Check(hasCircuitBreakerField && hasTrySync && hasDestroyOverlay,
        "ExcavationModeMod includes _overlayInitFailed circuit-breaker and DestroyOverlayUi cleanup");
}

// UguiReflectionGuard pure-managed proxy wrapping & property checks
{
    var ptr = new IntPtr(0x12345678);
    var baseComp = new FakeComponentProxy(ptr);
    var renderModeProp = typeof(FakeCanvasProxy).GetProperty(nameof(FakeCanvasProxy.RenderMode))!;
    var sortingProp = typeof(FakeCanvasProxy).GetProperty(nameof(FakeCanvasProxy.SortingOrder))!;

    // Reproduces the exact Il2CppInterop base Component vs derived Canvas TargetException trap:
    bool rejectedBase = false;
    try { UguiReflectionGuard.SetPropertyStrict(baseComp, renderModeProp, 0); }
    catch (InvalidOperationException) { rejectedBase = true; }
    Check(rejectedBase, "SetPropertyStrict rejects base Component proxy with descriptive InvalidOperationException");

    object wrapped = UguiReflectionGuard.WrapProxy(baseComp, baseComp.Pointer, typeof(FakeCanvasProxy));
    Check(wrapped is FakeCanvasProxy fp && fp.Pointer == ptr, "WrapProxy wraps IntPtr into derived Canvas proxy");
    Check(ReferenceEquals(UguiReflectionGuard.WrapProxy(wrapped, ptr, typeof(FakeCanvasProxy)), wrapped),
        "WrapProxy is identity when already matching targetType");

    UguiReflectionGuard.SetPropertyStrict(wrapped, renderModeProp, 0);
    UguiReflectionGuard.SetPropertyStrict(wrapped, sortingProp, 29000);
    Check(((FakeCanvasProxy)wrapped).RenderMode == 0 && ((FakeCanvasProxy)wrapped).SortingOrder == 29000,
        "SetPropertyStrict writes properties cleanly after WrapProxy");

    bool rejectedZero = false;
    try { UguiReflectionGuard.WrapProxy(baseComp, IntPtr.Zero, typeof(FakeCanvasProxy)); }
    catch (InvalidOperationException) { rejectedZero = true; }
    Check(rejectedZero, "WrapProxy rejects IntPtr.Zero instead of producing broken wrapper");

    string warn = null;
    Check(!UguiReflectionGuard.TrySetProperty(baseComp, renderModeProp, 1, s => warn = s, "Canvas.renderMode") && warn != null,
        "TrySetProperty rejects mismatched proxy via logWarning without throwing");
    warn = null;
    Check(!UguiReflectionGuard.TrySetProperty(wrapped, sortingProp, "not-an-int", s => warn = s, "Canvas.sortingOrder") && warn != null,
        "TrySetProperty rejects mismatched value type without throwing");
    warn = null;
    Check(UguiReflectionGuard.TrySetProperty(wrapped, sortingProp, 30000, s => warn = s, "Canvas.sortingOrder") &&
          warn == null && ((FakeCanvasProxy)wrapped).SortingOrder == 30000,
        "TrySetProperty writes valid property cleanly");
}

Console.WriteLine($"ExcavationModeTests: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

internal class FakeComponentProxy
{
    public IntPtr Pointer { get; }
    public FakeComponentProxy(IntPtr pointer) => Pointer = pointer;
}

internal sealed class FakeCanvasProxy : FakeComponentProxy
{
    public FakeCanvasProxy(IntPtr pointer) : base(pointer) { }
    public int RenderMode { get; set; } = -1;
    public int SortingOrder { get; set; }
}
