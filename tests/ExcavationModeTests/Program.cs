using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using ExcavationMode;
using Nrfw;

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
    Check(ExcavationModePolicy.CheckStartup(row.Config, row.DataPath, localLow, row.Store, row.Seeded, row.Csv) == row.Error,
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

var domain = AppDomain.CurrentDomain;
object savedState = domain.GetData(ExcavationModeGate.StateKey);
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

if (args.Length > 0)
{
    using var pe = new PEReader(File.OpenRead(args[0]));
    var reader = pe.GetMetadataReader();
    bool tagged = false;
    foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
    {
        var attribute = reader.GetCustomAttribute(handle);
        if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
        var parent = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
        if (parent.Kind != HandleKind.TypeReference) continue;
        var type = reader.GetTypeReference((TypeReferenceHandle)parent);
        if (!reader.StringComparer.Equals(type.Namespace, "System.Reflection") ||
            !reader.StringComparer.Equals(type.Name, "AssemblyMetadataAttribute")) continue;
        var blob = reader.GetBlobReader(attribute.Value);
        if (blob.ReadUInt16() == 1 && blob.ReadSerializedString() == "NrfwLine" && blob.ReadSerializedString() == "excavation")
            tagged = true;
    }
    Check(tagged, "NRFWExcavationMode.dll PE metadata: NrfwLine=excavation");
}

Console.WriteLine($"ExcavationModeTests: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
