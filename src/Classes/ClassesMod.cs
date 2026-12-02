using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using MelonLoader;

[assembly: MelonInfo(typeof(Classes.ClassesMod), "NRFW Classes", Classes.ClassesPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace Classes;

public sealed partial class ClassesMod : MelonMod
{
    private static readonly ConcurrentQueue<string> PendingLogs = new();
    private static HarmonyLib.Harmony _harmony;
    private static volatile bool _enabled;
    private static string _logPath, _profilePath;
    private static long _uiEpoch;
    private static Binding _uiBinding;
    private static int _screenPreviewClassId;

    public override void OnApplicationQuit()
    {
        Nrfw.ProcessLifetime.BeginQuit();
        _enabled = false;
        FlushLogs();
    }

    public override void OnInitializeMelon()
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
        {
            HarmonyInstance.UnpatchSelf();
            Unregister("excavation mode not ready", silent: true);
            return;
        }
        string dir = MelonLoader.Utils.MelonEnvironment.UserDataDirectory;
        _logPath = Path.Combine(dir, "NRFWClasses.log");
        _profilePath = Path.Combine(dir, ClassesPolicy.ProfileFileName);
        Write("initializing " + ClassesPolicy.Version + " (" + ReadBuildMetadata() + ")");
        try
        {
            PublicBuildGate.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            LoadStore();
            _harmony = new HarmonyLib.Harmony("NRFW.Classes");
            Patch(typeof(SystemSetup), "CreateSystems", new[] { typeof(RuntimeConfig), typeof(SimulationConfig) }, nameof(AfterCreateSystems), typeof(Il2CppReferenceArray<SystemBase>));
            Patch(typeof(EndOfFrameSystem), "Update", new[] { typeof(Frame) }, nameof(AfterEndOfFrame));
            Patch(typeof(StatsSystem), "ExtractStats", new[] { typeof(Frame), typeof(EntityRef), typeof(AttributeComponent).MakePointerType(), typeof(StatsComponent).MakePointerType() }, nameof(AfterExtractStats));
            Patch(typeof(CharacterClassScreenMain), "Show", Type.EmptyTypes, nameof(AfterClassScreenShow));
            _enabled = true;
            Write("installed " + ClassesPolicy.Version + "; hooks=4/4");
        }
        catch (Exception e)
        {
            _enabled = false;
            _harmony?.UnpatchSelf();
            Write("DISABLED initialization: " + e);
        }
        FlushLogs();
    }

    public override void OnDeinitializeMelon()
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        lock (SimLock) { _enabled = false; ResetSession(); }
        try { _harmony?.UnpatchSelf(); }
        finally
        {
            _harmony = null;
            ClosePanel(force: true);
            _uiBinding = null;
            ReleaseStyles();
            ExcavationHubBridge.HubControlled = false;
            Write("deinitialized");
            FlushLogs();
        }
    }

    public override void OnUpdate()
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            FlushLogs();
            var b = _binding;
            if (_uiEpoch != b.Epoch)
            {
                ClosePanel();
                _hotkeyState = default;
                _uiPreviewClassId = 0;
                _classListScroll = default;
                _uiEpoch = b.Epoch;
            }
            bool hadBinding = _uiBinding != null;
            _uiBinding = null;
            if (!_enabled || _updateFault.Disabled) { ClosePanel(); return; }
            var view = ViewFrame.Active;
            if (b.Ready && view != null && !view.IsDisposed && view.Players.Item2 is {} players &&
                players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid && hero.Raw == b.Hero)
                _uiBinding = b;
            int preview = Interlocked.Exchange(ref _screenPreviewClassId, 0);
            if (preview > 0) _uiPreviewClassId = preview;
            if (ExcavationHubBridge.HubControlled || _guiFault.Disabled || _eofFault.Disabled ||
                (!_panelOpen && _cursorSaved) || (_panelOpen && ((hadBinding && _uiBinding == null) || !IsGameWindowFocused()))) ClosePanel();
            else PollHotkey();
            _updateFault.Success();
        }
        catch (Exception e) { _uiBinding = null; _updateFault.Fail(e); ClosePanel(); }
    }

    public override void OnGUI()
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            if (!_enabled || ExcavationHubBridge.HubControlled || !_panelOpen || _guiFault.Disabled) return;
            DrawClassesGui();
            _guiFault.Success();
        }
        catch (Exception e) { _guiFault.Fail(e); if (_guiFault.Disabled) ClosePanel(); }
    }

    private static string ReadBuildMetadata()
    {
        string branch = "unknown", commit = "unknown";
        foreach (var a in typeof(ClassesMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (a.Key == "GitBranch") branch = a.Value;
            if (a.Key == "GitCommit") commit = a.Value;
        }
        return branch + "@" + commit;
    }

    private static void Patch(Type type, string name, Type[] args, string postfix, Type returns = null)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var target = type.GetMethod(name, flags, null, args, null);
        if (target == null || target.ReturnType != (returns ?? typeof(void))) throw new MissingMethodException(type.FullName, name);
        _harmony.Patch(target, postfix: new HarmonyMethod(typeof(ClassesMod).GetMethod(postfix, flags) ?? throw new MissingMethodException(postfix)));
    }

    private static void AfterClassScreenShow(CharacterClassScreenMain __instance)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            if (!_enabled || _screenFault.Disabled || __instance == null) return;
            int id = (int)__instance.m_lastSelectedClass;
            if (ClassesCatalog.TryGetClass(id, out _)) Interlocked.Exchange(ref _screenPreviewClassId, id);
            _screenFault.Success();
        }
        catch (Exception e) { _screenFault.Fail(e); }
    }

    private static void Write(string message)
    {
        if (PendingLogs.Count < 256) PendingLogs.Enqueue(DateTime.UtcNow.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + message);
    }

    private static void FlushLogs()
    {
        if (PendingLogs.IsEmpty) return;
        var batch = new List<string>(32);
        while (batch.Count < 32 && PendingLogs.TryDequeue(out string line)) { batch.Add(line); MelonLogger.Msg("[classes] " + line); }
        try { if (!string.IsNullOrEmpty(_logPath)) File.AppendAllLines(_logPath, batch); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
