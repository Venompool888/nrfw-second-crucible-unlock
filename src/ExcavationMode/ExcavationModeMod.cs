using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        "NRFW Third Person Camera", "NRFW Town Economy", "NRFW Weapons", "NRFW World Events Director", "NRFW World Extras",
        "NRFW Excavation Hub"
    };

    private static string _expectedStore;
    private string _state;
    private string _gameRoot = "unknown";
    private string _actualStore;
    private bool? _offline;
    private string _reason;
    private long _nextCheck;
    private ExcavationRuntimeChecks _runtimeChecks;
    private bool? _storeMatches;
    private string _versionLabelPrefix;
    private string _versionLabel;
    private string _warningLabel;
    private MelonPreferences_Entry<bool> _showVersionLabel;
    private GUIStyle _versionLabelStyle;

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
        string commit = Read("GitCommit");
        LoggerInstance.Msg($"[nrfw-build] plugin={Info.Name} version={Info.Version} line={Read("NrfwLine")} " +
            $"branch={Read("GitBranch")} commit={commit} dirty={Read("GitDirty")} built={Read("BuildTimeUtc")}");
        _versionLabelPrefix = $"NRFW 挖掘版 {Info.Version} · {commit} · 离线 ";
        RefreshVersionLabel();
        _showVersionLabel = MelonPreferences.CreateCategory("NRFWExcavationMode", "NRFW Excavation Mode")
            .CreateEntry("show_version_label", true);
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
        string reason = ExcavationModePolicy.CheckStartupPaths(config, dataPath, localLow);
        if (reason != null) return reason;

        string csvPath = Path.Combine(dataPath, "StreamingAssets", OverrideCsv);
        bool storeExists = Directory.Exists(config.DataStoreRoot);
        bool hasReparsePoint = storeExists && HasStartupReparsePoint(config.DataStoreRoot);
        reason = ExcavationModePolicy.CheckStartupFiles(storeExists,
            storeExists && !hasReparsePoint && File.Exists(Path.Combine(config.DataStoreRoot, "NRFW-SEEDED.json")),
            File.Exists(csvPath), hasReparsePoint);
        if (reason != null) return reason;
        reason = ExcavationModePolicy.CheckOverrideCsv(File.ReadAllText(csvPath), config.DataStoreRoot, dataPath);
        if (reason != null) return reason;

        PublicBuildGate.Verify(Path.Combine(gameRoot, "Mods"), null);
        using var process = Process.GetCurrentProcess();
        long processAgeMs = (long)(DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalMilliseconds;
        _runtimeChecks = new ExcavationRuntimeChecks(Environment.TickCount64 - Math.Max(0, processAgeMs));
        Volatile.Write(ref _expectedStore, config.DataStoreRoot);
        HarmonyInstance.Patch(AccessTools.Method(typeof(ConfigurationOverrides), nameof(ConfigurationOverrides.GetStringOverride),
            new[] { typeof(string), typeof(bool) }), prefix: new HarmonyMethod(typeof(ExcavationModeMod), nameof(OverrideString)));
        return null;
    }

    private static bool IsReparsePoint(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static bool HasStartupReparsePoint(string root)
    {
        if (IsReparsePoint(root)) return true;
        foreach (string directory in Directory.EnumerateDirectories(root))
        {
            if (IsReparsePoint(directory)) return true;
            if (Path.GetFileName(directory).All(c => c is >= '0' and <= '9') &&
                Directory.EnumerateDirectories(directory).Any(IsReparsePoint)) return true;
        }
        return false;
    }

    private static bool HasRuntimeReparsePoint(string actualStore, string root)
    {
        actualStore = ExcavationModePolicy.NormalizePath(actualStore);
        if (!ExcavationModePolicy.IsWithin(actualStore, root)) return false;
        if (IsReparsePoint(root)) return true;
        if (string.Equals(actualStore, root, StringComparison.OrdinalIgnoreCase)) return false;

        int start = Path.EndsInDirectorySeparator(root) ? root.Length : root.Length + 1;
        for (int end = actualStore.IndexOf(Path.DirectorySeparatorChar, start); end != -1;
            end = actualStore.IndexOf(Path.DirectorySeparatorChar, end + 1))
        {
            if (IsReparsePoint(actualStore[..end])) return true;
        }
        return IsReparsePoint(actualStore);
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
        long now = Environment.TickCount64;
        if (_state is not ("pending" or "ready") || now < _nextCheck) return;
        _nextCheck = now + 2000;

        (string State, string Reason) result;
        try
        {
            var view = ViewFrame.Active;
            var save = view?.OfflineSaveData;
            bool initialized = save?.m_isInitialized == true;
            string actualStore = initialized ? save.DataStoreDirectory : null;
            bool hasReparsePoint = HasRuntimeReparsePoint(actualStore, _expectedStore);
            bool? storeMatches = ExcavationModePolicy.CheckStore(_expectedStore, actualStore, hasReparsePoint);
            bool? offline = _offline;
            if (storeMatches != false)
            {
                var session = view?.GetQtnSession();
                offline = session?.GameStarted == true ? session.Game?.IsOffline : null;
            }
            result = _runtimeChecks.Check(now, initialized, _expectedStore, actualStore, offline, hasReparsePoint);
            _actualStore = actualStore;
            if (_offline != offline || _storeMatches != storeMatches)
            {
                _offline = offline;
                _storeMatches = storeMatches;
                RefreshVersionLabel();
            }
        }
        catch (Exception e)
        {
            if (!_runtimeChecks.RecordException()) return;
            _actualStore = null;
            _offline = _storeMatches = null;
            RefreshVersionLabel();
            result = ("failed", "runtime check error (" + e.GetType().Name + ")");
        }

        if (result.State == _state) return;
        Publish(result.State, result.Reason);
        if (result.State == "failed") DisableOverlays();
    }

    private void Publish(string state, string reason)
    {
        _state = state;
        _reason = reason;
        if (state == "failed") _warningLabel = "EXCAVATION MODE FAILED — overlays disabled\n" + reason;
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

        // Some overlays used private Harmony instances instead of HarmonyInstance.
        ScanOverlayPatches(assemblies, remove: true);
        ScanOverlayPatches(assemblies, remove: false);
    }

    private void ScanOverlayPatches(HashSet<Assembly> assemblies, bool remove)
    {
        try
        {
            foreach (var original in HarmonyLib.Harmony.GetAllPatchedMethods().ToArray())
            {
                var info = HarmonyLib.Harmony.GetPatchInfo(original);
                if (info == null) continue;
                foreach (var patch in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers))
                {
                    try
                    {
                        var method = patch.PatchMethod;
                        if (!assemblies.Contains(method.Module.Assembly)) continue;
                        if (remove) HarmonyInstance.Unpatch(original, method);
                        else LoggerInstance.Error($"Residual overlay patch: {method.DeclaringType}.{method.Name} on {original}");
                    }
                    catch (Exception e) { LoggerInstance.Error($"Overlay patch cleanup on {original}: {e.Message}"); }
                }
            }
        }
        catch (Exception e) { LoggerInstance.Error("Failed to scan overlay patches: " + e.Message); }
    }

    private void RefreshVersionLabel() =>
        _versionLabel = _versionLabelPrefix + StatusMark(_offline) + " · 独立存档 " + StatusMark(_storeMatches);

    private static string StatusMark(bool? status) => status switch { true => "✓", false => "✗", null => "?" };

    private static GUIStyle CreateVersionLabelStyle()
    {
        var style = new GUIStyle(GUI.skin.label) { fontSize = 12 };
        try
        {
            var setter = typeof(GUIStyle).GetMethod("set_font");
            var creator = setter?.GetParameters()[0].ParameterType.GetMethod("CreateDynamicFontFromOSFont",
                new[] { typeof(string), typeof(int) });
            var font = creator?.Invoke(null, new object[] { "Microsoft YaHei", 12 });
            if (font != null) setter.Invoke(style, new[] { font });
        }
        catch { }
        return style;
    }

    public override void OnGUI()
    {
        try
        {
            if (Event.current?.type != EventType.Repaint) return;
            var previousColor = GUI.color;
            try
            {
                if (_state == "failed")
                {
                    GUI.color = Color.red;
                    GUI.Box(new Rect(16, 16, 580, 54), _warningLabel);
                }
                if (_showVersionLabel?.Value == false || _versionLabel == null) return;

                _versionLabelStyle ??= CreateVersionLabelStyle();
                float y = Screen.height - 28;
                float width = Math.Min(380, Screen.width - 20);
                GUI.color = new Color(0f, 0f, 0f, 0.55f);
                GUI.DrawTexture(new Rect(8, y, width, 20), Texture2D.whiteTexture);
                GUI.color = _state switch { "ready" => Color.green, "failed" => Color.red, _ => Color.yellow };
                GUI.Label(new Rect(12, y, width - 8, 20), _versionLabel, _versionLabelStyle);
            }
            finally { GUI.color = previousColor; }
        }
        catch { }
    }
}
