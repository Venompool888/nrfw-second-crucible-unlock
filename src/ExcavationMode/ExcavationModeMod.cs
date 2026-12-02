using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Classes;
using HarmonyLib;
using Il2CppMoon;
using Il2CppMoon.TheLoop;
using MelonLoader;
using Nrfw;
using UnityEngine;

[assembly: MelonInfo(typeof(ExcavationMode.ExcavationModeMod), "NRFW Excavation Mode", "0.1.0-t068.1", "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]
[assembly: MelonPriority(-1000)]

namespace ExcavationMode;

public sealed class ExcavationModeMod : MelonMod
{
    private const string OverrideCsv = "config_overrides.csv";
    private static readonly HashSet<string> OverlayNames = new(StringComparer.Ordinal)
    {
        "NRFW Allies", "NRFW Arsenal", "NRFW Boss Rematch", "NRFW Bounties & Willem", "NRFW Classes", "NRFW Exotics",
        "NRFW Farming", "NRFW PvP Arena", "NRFW Sandbox & Cinema Tools", "NRFW Stealth", "NRFW Survival Mode",
        "NRFW Third Person Camera", "NRFW Town Economy", "NRFW Weapons", "NRFW World Events Director", "NRFW World Extras"
    };

    private static string _expectedStore;
    private string _state;
    private string _gameRoot = "unknown";
    private string _actualStore;
    private bool? _offline;
    private string _reason;
    private long _nextCheck;

    public override void OnInitializeMelon()
    {
        string reason;
        try { reason = InitializeMode(); }
        catch (Exception e)
        {
            Volatile.Write(ref _expectedStore, null);
            reason = "initialization error (" + e.GetType().Name + ")";
        }
        Publish(reason == null ? "pending" : "failed", reason ?? "-");

        var metadata = typeof(ExcavationModeMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToArray();
        string Read(string key) => metadata.FirstOrDefault(a => a.Key == key)?.Value ?? "unknown";
        LoggerInstance.Msg($"[nrfw-build] plugin={Info.Name} version={Info.Version} line={Read("NrfwLine")} " +
            $"branch={Read("GitBranch")} commit={Read("GitCommit")} dirty={Read("GitDirty")} built={Read("BuildTimeUtc")}");
    }

    private string InitializeMode()
    {
        string dataPath = ExcavationModePolicy.NormalizePath(Application.dataPath);
        if (dataPath == null || Path.GetDirectoryName(dataPath) is not string gameRoot) return "game root unavailable";
        _gameRoot = gameRoot;
        string configPath = Path.Combine(gameRoot, "UserData", "NRFWExcavationMode.json");
        if (!File.Exists(configPath)) return "config missing";
        var config = ExcavationModePolicy.ParseConfig(File.ReadAllText(configPath));
        if (config == null) return "invalid config";

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(profile)) return "LocalLow unavailable";
        string localLow = Path.Combine(profile, "AppData", "LocalLow");
        string reason = ExcavationModePolicy.CheckStartup(config, dataPath, localLow,
            Directory.Exists(config.DataStoreRoot), File.Exists(Path.Combine(config.DataStoreRoot, "NRFW-SEEDED.json")),
            File.Exists(Path.Combine(dataPath, "StreamingAssets", OverrideCsv)));
        if (reason != null) return reason;

        PublicBuildGate.Verify(Path.Combine(gameRoot, "Mods"), null);
        Volatile.Write(ref _expectedStore, config.DataStoreRoot);
        HarmonyInstance.Patch(AccessTools.Method(typeof(ConfigurationOverrides), nameof(ConfigurationOverrides.GetStringOverride),
            new[] { typeof(string), typeof(bool) }), prefix: new HarmonyMethod(typeof(ExcavationModeMod), nameof(OverrideString)));
        return null;
    }

    private static bool OverrideString(string __0, ref string __result)
    {
        string store = Volatile.Read(ref _expectedStore);
        if (store == null) return true;
        switch (__0)
        {
            case "DataStorePath": __result = store; return false;
            case "ForceOfflineMode": __result = "True"; return false;
            default: return true;
        }
    }

    public override void OnUpdate()
    {
        if (_state != "pending" || Environment.TickCount64 < _nextCheck) return;
        _nextCheck = Environment.TickCount64 + 1000;

        (string State, string Reason) result;
        try
        {
            var view = ViewFrame.Active;
            var save = view?.OfflineSaveData;
            _actualStore = save?.m_isInitialized == true ? save.DataStoreDirectory : null;
            var session = view?.GetQtnSession();
            _offline = session?.GameStarted == true ? session.Game?.IsOffline : null;
            result = ExcavationModePolicy.CheckRuntime(_expectedStore, _actualStore, _offline);
        }
        catch (Exception e) { result = ("failed", "runtime check error (" + e.GetType().Name + ")"); }

        if (result.State == _state) return;
        Publish(result.State, result.Reason);
        if (result.State == "failed") DisableOverlays();
    }

    private void Publish(string state, string reason)
    {
        _state = state;
        _reason = reason;
        AppDomain.CurrentDomain.SetData(ExcavationModeGate.StateKey, state);
        string store = string.IsNullOrWhiteSpace(_actualStore) ? "unknown" : _actualStore;
        LoggerInstance.Msg($"EXCAVATION MODE state={state} offline={_offline?.ToString() ?? "unknown"} datastore={store} gameRoot={_gameRoot} reason={reason}");
    }

    private void DisableOverlays()
    {
        var assemblies = new HashSet<Assembly>();
        foreach (var melon in MelonBase.RegisteredMelons.ToArray())
        {
            string name = melon.Info.Name;
            if (melon == this || name is "Crucible Unlock" or "NRFW Necromancy" or "Bowgun Audio Sync") continue;
            try
            {
                var assembly = melon.MelonAssembly.Assembly;
                if (!OverlayNames.Contains(name) && !assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                    .Any(a => a.Key == "NrfwLine" && a.Value == "excavation")) continue;
                assemblies.Add(assembly);
                try { melon.HarmonyInstance.UnpatchSelf(); }
                finally { melon.Unregister("Excavation mode failed: " + _reason, silent: true); }
            }
            catch (Exception e) { LoggerInstance.Error("Failed to disable " + name + ": " + e.Message); }
        }

        // Some overlays installed patches with private Harmony instances rather than HarmonyInstance.
        try
        {
            foreach (var original in HarmonyLib.Harmony.GetAllPatchedMethods().ToArray())
            {
                var info = HarmonyLib.Harmony.GetPatchInfo(original);
                if (info == null) continue;
                foreach (var patch in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers))
                {
                    var method = patch.PatchMethod;
                    if (assemblies.Contains(method.Module.Assembly)) HarmonyInstance.Unpatch(original, method);
                }
            }
        }
        catch (Exception e) { LoggerInstance.Error("Failed to remove overlay patches: " + e.Message); }
    }

    public override void OnGUI()
    {
        if (_state != "failed") return;
        try
        {
            var previousColor = GUI.color;
            try
            {
                GUI.color = Color.red;
                GUI.Box(new Rect(16, 16, 580, 54), "EXCAVATION MODE FAILED — overlays disabled\n" + _reason);
            }
            finally { GUI.color = previousColor; }
        }
        catch { }
    }
}
