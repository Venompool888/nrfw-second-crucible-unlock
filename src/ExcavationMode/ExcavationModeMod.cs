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

[assembly: MelonInfo(typeof(ExcavationMode.ExcavationModeMod), "NRFW Excavation Mode", "0.1.0-t074.1", "NRFW research")]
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
    private readonly ExcavationRuntimeChecks _runtimeChecks = new();
    private bool? _storeMatches;
    private string _versionLabelPrefix;
    private string _versionLabel;
    private string _warningLabel;
    private MelonPreferences_Entry<bool> _showVersionLabel;
    private GUIStyle _versionLabelStyle;
    private int _versionLabelFontSize;
    private bool _labelDrawnLogged;
    private string _lastGuiError;
    private int _guiErrorCount;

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
        Volatile.Write(ref _expectedStore, config.DataStoreRoot);
        HarmonyInstance.Patch(AccessTools.Method(typeof(ConfigurationOverrides), nameof(ConfigurationOverrides.GetStringOverride),
            new[] { typeof(string), typeof(bool) }), prefix: new HarmonyMethod(typeof(ExcavationModeMod), nameof(OverrideString)));
        return null;
    }

    private static bool IsReparsePoint(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static bool HasReparsePointInAncestors(string path)
    {
        string parent = Path.GetDirectoryName(path);
        return (parent != null && HasReparsePointInAncestors(parent)) || IsReparsePoint(path);
    }

    private static bool HasStartupReparsePoint(string root)
    {
        if (HasReparsePointInAncestors(root)) return true;
        foreach (string directory in Directory.EnumerateDirectories(root))
        {
            if (IsReparsePoint(directory)) return true;
            if (Path.GetFileName(directory).All(c => c is >= '0' and <= '9') &&
                Directory.EnumerateDirectories(directory).Any(IsReparsePoint)) return true;
        }
        return false;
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
        _nextCheck = now + Math.Max(ExcavationModePolicy.PendingPollMs, ExcavationModePolicy.PollIntervalMs(_state));

        (string State, string Reason) result;
        try
        {
            var view = ViewFrame.Active;
            if (view != null) _runtimeChecks.ObserveViewFrame(now);
            var save = view?.OfflineSaveData;
            bool initialized = save?.m_isInitialized == true;
            string actualStore = initialized ? save.DataStoreDirectory : null;
            if (!Directory.Exists(actualStore)) actualStore = null;
            bool hasReparsePoint = ExcavationModePolicy.IsWithin(actualStore, _expectedStore) &&
                HasReparsePointInAncestors(ExcavationModePolicy.NormalizePath(actualStore));
            bool? storeMatches = ExcavationModePolicy.CheckStore(_expectedStore, actualStore, hasReparsePoint);
            bool? offline = null;
            if (storeMatches != false)
            {
                // T-074: the session getter throws while a session is being built or torn down; that is "unknown".
                offline = _runtimeChecks.ReadOffline(() =>
                {
                    var session = view?.GetQtnSession();
                    return session?.GameStarted == true ? session.Game?.IsOffline : null;
                }, out _);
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
            if (_offline != null)
            {
                _offline = null;
                RefreshVersionLabel();
            }
            if (!_runtimeChecks.RecordException(now)) return;
            _actualStore = null;
            _storeMatches = null;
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

    private GUIStyle CreateVersionLabelStyle(int fontSize)
    {
        var style = new GUIStyle(GUI.skin.label) { fontSize = fontSize };
        try
        {
            var setter = typeof(GUIStyle).GetMethod("set_font");
            var creator = setter?.GetParameters()[0].ParameterType.GetMethod("CreateDynamicFontFromOSFont",
                new[] { typeof(string), typeof(int) });
            var font = creator?.Invoke(null, new object[] { "Microsoft YaHei", fontSize });
            if (font != null) setter.Invoke(style, new[] { font });
        }
        catch (Exception e) { LoggerInstance.Warning("version label: OS font unavailable, using skin font: " + e.GetType().Name); }
        return style;
    }

    public override void OnGUI()
    {
        try
        {
            var current = Event.current;
            if (current == null || current.type != EventType.Repaint) return;
            var previousColor = GUI.color;
            try
            {
                if (_state == "failed")
                {
                    GUI.color = Color.red;
                    GUI.Box(new Rect(16, 16, 580, 54), _warningLabel);
                }
                if (_showVersionLabel?.Value == false || _versionLabel == null) return;

                var layout = ExcavationModePolicy.ComputeLabelLayout(Screen.width, Screen.height, _versionLabel);
                if (_versionLabelStyle == null || _versionLabelFontSize != layout.FontSize)
                {
                    _versionLabelStyle = CreateVersionLabelStyle(layout.FontSize);
                    _versionLabelFontSize = layout.FontSize;
                }
                GUI.color = new Color(0f, 0f, 0f, 0.6f);
                GUI.DrawTexture(new Rect(layout.X, layout.Y, layout.Width, layout.Height), Texture2D.whiteTexture);
                GUI.color = _state switch { "ready" => Color.green, "failed" => Color.red, _ => Color.yellow };
                GUI.Label(new Rect(layout.X + layout.Padding, layout.Y, layout.Width - layout.Padding, layout.Height),
                    _versionLabel, _versionLabelStyle);
                if (!_labelDrawnLogged)
                {
                    _labelDrawnLogged = true;
                    LoggerInstance.Msg($"version label drawn state={_state} screen={Screen.width}x{Screen.height} " +
                        $"font={layout.FontSize} rect={layout.X},{layout.Y},{layout.Width}x{layout.Height}");
                }
            }
            finally { GUI.color = previousColor; }
        }
        catch (Exception e)
        {
            // T-074: never swallow silently; log the first occurrence of each distinct error, then a count every 600.
            string key = e.GetType().Name + ": " + e.Message;
            ++_guiErrorCount;
            if (key != _lastGuiError || _guiErrorCount % 600 == 0)
            {
                _lastGuiError = key;
                LoggerInstance.Error($"version label OnGUI error #{_guiErrorCount}: {key}");
            }
        }
    }
}
