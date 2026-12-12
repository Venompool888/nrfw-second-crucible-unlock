using System.Text.Json;
using CerimStudio;

using var config = JsonDocument.Parse(File.ReadAllText("studio.local.json"));
var gameRoot = config.RootElement.GetProperty("gameRoot").GetString()!;
var catalogRoot = config.RootElement.GetProperty("catalogRoot").GetString()!;
var bundles = Path.Combine(gameRoot,"NoRestForTheWicked_Data","StreamingAssets","aa","StandaloneWindows64");
return StudioRig.ReadStudioRig(bundles, catalogRoot, Path.GetFullPath("work"));
