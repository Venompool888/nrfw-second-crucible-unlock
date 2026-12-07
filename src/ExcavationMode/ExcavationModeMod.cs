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
using Nrfw.Ui;
using UnityEngine;
using UnityEngine.UI;

[assembly: MelonInfo(typeof(ExcavationMode.ExcavationModeMod), "NRFW Excavation Mode", "0.1.3-t116.3", "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]
[assembly: MelonPriority(-1000)]

namespace ExcavationMode;

public sealed partial class ExcavationModeMod : MelonMod
{
    private const string OverrideCsv = "config_overrides.csv";
    private static readonly HashSet<string> OverlayNames = new(StringComparer.Ordinal)
    {
        "NRFW Allies", "NRFW Arsenal", "NRFW Boss Rematch", "NRFW Bounties & Willem", "NRFW Classes", "NRFW Exotics",
        "NRFW Farming", "NRFW PvP Arena", "NRFW Sandbox & Cinema Tools", "NRFW Stealth", "NRFW Survival Mode",
        "NRFW Town Economy", "NRFW Weapons", "NRFW World Events Director", "NRFW World Extras"
    };

    private static string _expectedStore;
    private string _state;
    private string _gameRoot = "unknown";
    private string _actualStore;
    private bool? _offline;
    private string _reason;
    private long _nextCheck, _nextStoreCheck;
    private string _checkedPath, _checkedDirectory;
    private bool _checkedReparse, _disablePending;
    private int _updateErrors;
    private readonly ExcavationRuntimeChecks _runtimeChecks = new();
    private bool? _storeMatches;
    private string _versionLabelPrefix;
    private string _versionLabel;
    private string _warningLabel;
    private MelonPreferences_Entry<bool> _showVersionLabel;
    private UguiCanvasRoot _overlayCanvas;
    private GameObject _badgePanelGo;
    private Text _badgeText;
    private readonly Image[] _badgeBorders = new Image[4];
    private GameObject _warningPanelGo;
    private Text _warningText;
    private bool _overlayDirty = true;
    private bool _overlayInitLogged;
    private bool _overlayInitFailed;

    public override void OnApplicationQuit()
    {
        Nrfw.ProcessLifetime.BeginQuit();
        RevokePermission();
    }

    public override void OnInitializeMelon()
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        RevokePermission();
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
        InstallViewConsumers();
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
        if (Nrfw.ProcessLifetime.IsQuitting) return true;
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
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        TrySyncOverlayUi();

        try
        {
            if (_disablePending)
            {
                DisableOverlays();
                _disablePending = false;
            }
            else
            {
                Poll();
                if (_state == "ready") RefreshLateCandidates();
            }
        }
        catch (Exception e)
        {
            if (++_updateErrors <= 3 || _updateErrors % 600 == 0)
                LoggerInstance.Error("runtime publish/disable error: " + e.Message);
        }
    }

    private void Poll()
    {
        long now = Environment.TickCount64;
        if (_state is not ("pending" or "ready") || now < _nextCheck) return;
        _nextCheck = now + Math.Max(ExcavationModePolicy.PendingPollMs, ExcavationModePolicy.PollIntervalMs(_state));

        (string State, string Reason) result;
        try
        {
            var view = ViewFrame.Active;
            if (view != null) _runtimeChecks.ObserveViewFrame(now);
            if (view?.IsDisposed == true) view = null;
            var save = view?.OfflineSaveData;
            bool initialized = save?.m_isInitialized == true;
            string path = initialized ? save.DataStoreDirectory : null;
            if (ExcavationModePolicy.RecheckStore(now, _nextStoreCheck, path, _checkedPath))
            {
                _checkedDirectory = Directory.Exists(path) ? path : null;
                _checkedReparse = ExcavationModePolicy.IsWithin(_checkedDirectory, _expectedStore) &&
                    HasReparsePointInAncestors(ExcavationModePolicy.NormalizePath(_checkedDirectory));
                _checkedPath = path;
                _nextStoreCheck = now + ExcavationModePolicy.StoreRecheckMs;
            }
            string actualStore = _checkedDirectory;
            bool hasReparsePoint = _checkedReparse;
            bool? storeMatches = ExcavationModePolicy.CheckStore(_expectedStore, actualStore, hasReparsePoint);
            bool? offline = null;
            IntPtr gameId = IntPtr.Zero, storageId = IntPtr.Zero;
            if (storeMatches != false)
            {
                // No live view/session is normal at the menu. A throwing getter on a live view is bounded.
                offline = _runtimeChecks.ReadOffline(() =>
                {
                    var session = view?.SessionHandler?.Item1?.CurrentlyBoundHandle;
                    if (session == null || session.SessionHasManualDestructionInProgress() || !session.GameStarted) return null;
                    var game = session.Game ?? throw new InvalidOperationException("started session without game");
                    var frame = view.GetQtnVerified();
                    if (frame?.Game?.Pointer != game.Pointer || frame.InstanceDataStorage == null) return null;
                    gameId = game.Pointer;
                    storageId = frame.InstanceDataStorage.Pointer;
                    return game.IsOffline;
                }, out var error);
                if (error != null) throw new InvalidOperationException("offline read: " + error.GetType().Name, error);
            }
            result = _runtimeChecks.Check(now, initialized, _expectedStore, actualStore, offline, hasReparsePoint);
            ExcavationModeGate.PublishPermission(result.State, offline, storeMatches, gameId, storageId);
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
            RevokePermission();
            if (_offline != null)
            {
                _offline = null;
                RefreshVersionLabel();
            }
            if (!_runtimeChecks.RecordException(now))
            {
                if (_state == "ready") Publish("pending", "retrying runtime check");
                return;
            }
            _actualStore = null;
            _storeMatches = null;
            RefreshVersionLabel();
            result = ("failed", "runtime check error (" + (e.InnerException ?? e).GetType().Name + ")");
        }

        if (result.State == _state) return;
        _disablePending = result.State == "failed";
        try { Publish(result.State, result.Reason); }
        finally
        {
            if (_disablePending) { DisableOverlays(); _disablePending = false; }
        }
        TrySyncOverlayUi();
    }

    private static void RevokePermission() => ExcavationModeGate.PublishPermission(null, null, null, IntPtr.Zero, IntPtr.Zero);

    public override void OnDeinitializeMelon()
    {
        RevokePermission();
        _overlayInitFailed = false;
        // Process exit: the badge canvas belongs to a scene Unity is tearing down; skip Destroy.
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        DestroyOverlayUi();
    }

    private void DestroyOverlayUi()
    {
        try { _overlayCanvas?.Destroy(); } catch { }
        _overlayCanvas = null;
        _badgePanelGo = null;
        _badgeText = null;
        Array.Clear(_badgeBorders, 0, _badgeBorders.Length);
        _warningPanelGo = null;
        _warningText = null;
    }

    private void TrySyncOverlayUi()
    {
        if (_overlayInitFailed) return;
        try
        {
            SyncOverlayUi();
        }
        catch (Exception e)
        {
            _overlayInitFailed = true;
            DestroyOverlayUi();
            LoggerInstance.Error("ExcavationMode uGUI overlay disabled after error (circuit-breaker tripped): " + e);
        }
    }

    private void Publish(string state, string reason)
    {
        _state = state;
        _reason = reason;
        if (state == "failed") _warningLabel = "EXCAVATION MODE FAILED — overlays disabled\n" + reason;
        _overlayDirty = true;
        AppDomain.CurrentDomain.SetData(ExcavationModeGate.StateKey, state);
        string store = string.IsNullOrWhiteSpace(_actualStore) ? "unknown" : _actualStore;
        LoggerInstance.Msg($"EXCAVATION MODE state={state} offline={_offline?.ToString() ?? "unknown"} datastore={store} gameRoot={_gameRoot} reason={reason}");
    }

    private void DisableOverlays()
    {
        var assemblies = new HashSet<Assembly>();
        foreach (var melon in MelonBase.RegisteredMelons.ToArray())
        {
            string name = "unknown";
            try
            {
                name = melon.Info.Name;
                if (melon == this || name is "Crucible Unlock" or "NRFW Necromancy" or "Bowgun Audio Sync") continue;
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

    private void RefreshVersionLabel()
    {
        _versionLabel = _versionLabelPrefix + StatusMark(_offline) + " · 独立存档 " + StatusMark(_storeMatches);
        _overlayDirty = true;
    }

    private static string StatusMark(bool? status) => status switch { true => "✓", false => "✗", null => "?" };

    private void EnsureOverlayUi()
    {
        if (_overlayCanvas != null && _overlayCanvas.IsAlive) return;

        _overlayCanvas = UguiCanvasHelper.CreateOverlayCanvas(
            "NRFW_ExcavationMode_Canvas",
            sortingOrder: 29000,
            interactive: false);

        // Bottom-left version/isolation corner badge (1920x1080 reference -> scales cleanly to 4K)
        var badgeImg = UguiCanvasHelper.CreatePanel(
            _overlayCanvas.RootRect,
            "VersionBadge",
            new Color(0.05f, 0.06f, 0.09f, 0.80f),
            raycastTarget: false);
        _badgePanelGo = badgeImg.gameObject;
        UguiCanvasHelper.AnchorBottomLeft(badgeImg.rectTransform, 14f, 14f, 520f, 30f);

        // 4 border edges stored so we can tint border color with state
        Color initCol = StateColor(_state);
        Color borderCol = new Color(initCol.r, initCol.g, initCol.b, 0.72f);
        var bTop = UguiCanvasHelper.CreatePanel(badgeImg.rectTransform, "BTop", borderCol);
        bTop.rectTransform.anchorMin = new Vector2(0f, 1f); bTop.rectTransform.anchorMax = new Vector2(1f, 1f);
        bTop.rectTransform.pivot = new Vector2(0.5f, 1f); bTop.rectTransform.sizeDelta = new Vector2(0f, 1.5f);
        var bBot = UguiCanvasHelper.CreatePanel(badgeImg.rectTransform, "BBot", borderCol);
        bBot.rectTransform.anchorMin = new Vector2(0f, 0f); bBot.rectTransform.anchorMax = new Vector2(1f, 0f);
        bBot.rectTransform.pivot = new Vector2(0.5f, 0f); bBot.rectTransform.sizeDelta = new Vector2(0f, 1.5f);
        var bLeft = UguiCanvasHelper.CreatePanel(badgeImg.rectTransform, "BLeft", borderCol);
        bLeft.rectTransform.anchorMin = new Vector2(0f, 0f); bLeft.rectTransform.anchorMax = new Vector2(0f, 1f);
        bLeft.rectTransform.pivot = new Vector2(0f, 0.5f); bLeft.rectTransform.sizeDelta = new Vector2(2.5f, 0f);
        var bRight = UguiCanvasHelper.CreatePanel(badgeImg.rectTransform, "BRight", borderCol);
        bRight.rectTransform.anchorMin = new Vector2(1f, 0f); bRight.rectTransform.anchorMax = new Vector2(1f, 1f);
        bRight.rectTransform.pivot = new Vector2(1f, 0.5f); bRight.rectTransform.sizeDelta = new Vector2(1.5f, 0f);
        _badgeBorders[0] = bTop; _badgeBorders[1] = bBot; _badgeBorders[2] = bLeft; _badgeBorders[3] = bRight;

        _badgeText = UguiCanvasHelper.CreateText(
            badgeImg.rectTransform,
            "BadgeText",
            _versionLabel ?? "",
            fontSize: 15,
            color: initCol,
            alignCode: UguiCanvasHelper.AlignMiddleLeft,
            wrap: false,
            bold: true);
        UguiCanvasHelper.StretchFull(_badgeText.rectTransform, 10f, 2f, 10f, 2f);

        // Top-left red failure warning banner (shown only when _state == "failed")
        var warnImg = UguiCanvasHelper.CreatePanel(
            _overlayCanvas.RootRect,
            "FailureBanner",
            new Color(0.28f, 0.04f, 0.04f, 0.92f),
            raycastTarget: false);
        _warningPanelGo = warnImg.gameObject;
        UguiCanvasHelper.AnchorTopLeft(warnImg.rectTransform, 16f, 16f, 680f, 66f);
        UguiCanvasHelper.AddBorder(warnImg.rectTransform, new Color(0.95f, 0.25f, 0.25f, 1f), 2f);

        _warningText = UguiCanvasHelper.CreateText(
            warnImg.rectTransform,
            "WarningText",
            _warningLabel ?? "",
            fontSize: 16,
            color: new Color(1f, 0.85f, 0.85f, 1f),
            alignCode: UguiCanvasHelper.AlignMiddleLeft,
            wrap: true,
            bold: true);
        UguiCanvasHelper.StretchFull(_warningText.rectTransform, 12f, 6f, 12f, 6f);
        _warningPanelGo.SetActive(false);

        _overlayDirty = true;
        if (!_overlayInitLogged)
        {
            _overlayInitLogged = true;
            LoggerInstance.Msg($"version badge uGUI initialized state={_state} screen={Screen.width}x{Screen.height} cjk={UguiCanvasHelper.HasCjkFont}");
        }
    }

    private void SyncOverlayUi()
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        EnsureOverlayUi();
        if (_overlayCanvas == null || !_overlayCanvas.IsAlive) return;

        bool showFailed = _state == "failed";
        bool showBadge = _showVersionLabel?.Value != false && !string.IsNullOrEmpty(_versionLabel);

        if (_warningPanelGo != null && _warningPanelGo.activeSelf != showFailed)
            _warningPanelGo.SetActive(showFailed);
        if (_badgePanelGo != null && _badgePanelGo.activeSelf != showBadge)
            _badgePanelGo.SetActive(showBadge);

        if (!_overlayDirty) return;
        _overlayDirty = false;

        if (_warningText != null && showFailed)
            _warningText.text = _warningLabel ?? "EXCAVATION MODE FAILED";

        if (_badgeText != null && showBadge)
        {
            _badgeText.text = _versionLabel;
            Color stateCol = StateColor(_state);
            _badgeText.color = stateCol;
            Color borderCol = new Color(stateCol.r, stateCol.g, stateCol.b, 0.72f);
            for (int i = 0; i < _badgeBorders.Length; i++)
            {
                if (_badgeBorders[i] != null) _badgeBorders[i].color = borderCol;
            }
            if (_badgePanelGo != null)
            {
                float estWidth = Mathf.Clamp(_versionLabel.Length * 11f + 28f, 360f, 760f);
                var rt = _badgePanelGo.GetComponent(Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>())?.TryCast<RectTransform>();
                if (rt != null) rt.sizeDelta = new Vector2(estWidth, 30f);
            }
        }
    }

    private static Color StateColor(string state) => state switch
    {
        "ready" => new Color(0.20f, 0.85f, 0.55f, 1f),
        "failed" => new Color(0.98f, 0.35f, 0.35f, 1f),
        _ => new Color(0.98f, 0.76f, 0.20f, 1f),
    };
}
