using System;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using MelonLoader;
using UnityEngine;
using Obj = UnityEngine.Object;

[assembly: MelonInfo(typeof(TieShanKao.TieMod), "Tie Shan Kao", Nrfw.NrfwPluginVersion.Value, "NRFW research")]
[assembly: MelonGame("Moon Studios","NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace TieShanKao;

public sealed class TieMod : MelonMod
{
    private Motion? dance;
    private SoundBank? soundBank;
    private Texture2D? leather, glyph;
    private Sprite? icon;
    private Wheel? wheel;
    private AnimatorHook? animatorHook;
    private Performance? player;
    private HeroView? preferred;
    private KeyCode key = KeyCode.F8;
    private int requestFrame = -100, lastInput = -100;
    private bool queued, noLegacyInput, hideItems, enableAudio;
    private float queuedAt, audioVolume = 1f;
    private int issues;
    private string? notice;
    private float noticeUntil;

    private static Stream? OpenEmbedded(string name) => typeof(TieMod).Assembly.GetManifestResourceStream(name);

    private static Stream Data(string name) => OpenEmbedded(name) ?? throw new InvalidDataException(name);

    private static string ResolveDefaultAudioDir()
    {
        string modDir = Path.GetDirectoryName(typeof(TieMod).Assembly.Location) ?? "";
        string gameRoot = !string.IsNullOrEmpty(modDir) ? (Path.GetDirectoryName(modDir) ?? "") : "";
        return !string.IsNullOrEmpty(gameRoot) ? Path.Combine(gameRoot, "UserData", "TieShanKao", "Audio") : "";
    }

    private static Texture2D Texture(string name)
    {
        using var stream = Data(name);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var tex = new Texture2D(2,2,TextureFormat.RGBA32,false);
        tex.hideFlags = HideFlags.HideAndDontSave;
        Il2CppStructArray<byte> bytes = buffer.ToArray();
        if (!ImageConversion.LoadImage(tex,bytes,false))
        {
            Obj.Destroy(tex);
            throw new InvalidDataException(name);
        }
        tex.name = "TieShanKao."+name;
        tex.filterMode = FilterMode.Bilinear;
        return tex;
    }

    internal Sprite Icon
    {
        get
        {
            if (icon == null)
            {
                if (glyph == null) glyph = Texture("icon.png");
                icon = Sprite.Create(glyph,new Rect(0,0,glyph.width,glyph.height),new Vector2(.5f,.5f),100f);
                icon.name = "TieShanKaoGestureIcon";
                icon.hideFlags = HideFlags.HideAndDontSave;
            }
            return icon;
        }
    }

    public override void OnInitializeMelon()
    {
        Nrfw.NrfwBuildInfo.LogStartup("Tie Shan Kao", msg => LoggerInstance.Msg(msg), msg => LoggerInstance.Warning(msg));
        dance = new Motion(Data("dance.bin"));
        var prefs = MelonPreferences.CreateCategory("CerimTieShanKao");
        hideItems = prefs.CreateEntry("HideHeldItems",true,description:"Hide both hand items for the performance, then restore their prior visibility.").Value;
        string shortcut = prefs.CreateEntry("Shortcut","F8",description:"Unity KeyCode for start / stop, None to disable.").Value;
        if (Enum.TryParse<KeyCode>(shortcut,true,out var code) && Enum.IsDefined(typeof(KeyCode),code)) key = code;
        enableAudio = prefs.CreateEntry("EnableAudio",true,description:"Play synchronized voice and basketball audio during the gesture.").Value;
        audioVolume = Mathf.Clamp(prefs.CreateEntry("AudioVolume",1.0f,description:"Master volume multiplier for TieShanKao audio (0.0 to 1.5).").Value,0f,1.5f);
        string audioDirPref = prefs.CreateEntry("AudioDir","",description:"Optional override directory for local voice WAVs; empty uses UserData/TieShanKao/Audio.").Value;
        if (enableAudio)
        {
            try
            {
                string localAudioDir = !string.IsNullOrWhiteSpace(audioDirPref) ? audioDirPref.Trim() : ResolveDefaultAudioDir();
                soundBank = SoundBank.Load(OpenEmbedded, localAudioDir, msg => LoggerInstance.Msg(msg));
            }
            catch (Exception ex)
            {
                soundBank = null;
                LoggerInstance.Warning("Audio bank unavailable, continuing visual-only: " + ex.Message);
            }
        }
        animatorHook = new AnimatorHook();
        try { animatorHook.Install(Fail); }
        catch (Exception ex)
        {
            try { animatorHook.Shutdown(); } catch { }
            animatorHook = null;
            LoggerInstance.Error("Native animator hooks unavailable: " + ex);
        }
        if (prefs.CreateEntry("UseWheel",true,description:"Show in an empty gesture slot.").Value)
        {
            wheel = new Wheel(this);
            try { wheel.Install(); }
            catch (Exception ex)
            {
                try { wheel.Shutdown(); } catch { }
                wheel = null;
                LoggerInstance.Warning("Wheel hooks unavailable, using hotkey. "+ex.Message);
            }
        }
        LoggerInstance.Msg($"Ready. 12s / 1.25x, {dance.Bones.Length} joints, shortcut={key}, wheel={wheel!=null}, nativeHook={animatorHook?.Installed == true}, audio={(soundBank != null ? $"{soundBank.ReadyCueCount}/{soundBank.Timeline.Events.Length}" : "off")}, local visuals only.");
    }

    internal void Request(HeroView? fromScreen)
    {
        if (queued || player != null) return;
        notice = null;
        queued = true;
        preferred = fromScreen;
        requestFrame = Time.frameCount;
        queuedAt = Time.realtimeSinceStartup;
    }

    private void Toggle()
    {
        if (!Application.isFocused || Time.frameCount-lastInput < 2) return;
        lastInput = Time.frameCount;
        if (player != null || queued) { Stop("key"); return; }
        if (wheel?.Open == true) wheel.Play();
        else Request(null);
    }

    private static HeroView? LocalHero()
    {
        foreach (var hero in Obj.FindObjectsOfType<HeroView>())
            if (Performance.IsLocal(hero)) return hero;
        return null;
    }

    private void StartIfReady()
    {
        if (!queued || Time.frameCount <= requestFrame) return;
        if (Time.realtimeSinceStartup-queuedAt > 1.5f)
        {
            Stop("menu still open");
            Notify("请关闭菜单后重试");
            return;
        }
        if (Time.timeScale <= 0 || wheel?.Open == true) return;
        if (animatorHook == null || !animatorHook.Installed)
        {
            queued = false;
            preferred = null;
            Notify("动画钩子未就绪，请查看日志");
            return;
        }
        var target = preferred;
        preferred = null;
        queued = false;
        if (target == null || !Performance.IsLocal(target)) target = LocalHero();
        if (target == null) { Notify("请先进入世界并站稳"); return; }
        if (leather == null) leather = Texture("ball.png");
        player = new Performance(target,dance!,leather,hideItems,enableAudio ? soundBank : null,audioVolume,text=>LoggerInstance.Msg(text));
        animatorHook.Attach(player);
        LoggerInstance.Msg("Started on native MoonAnimator.");
    }

    public override void OnUpdate()
    {
        try
        {
            if (!Application.isFocused) { Stop("focus"); return; }
            if (!noLegacyInput)
            {
                try
                {
                    if (key != KeyCode.None && Input.GetKeyDown(key)) Toggle();
                    if (player != null && Input.GetKeyDown(KeyCode.Escape)) Stop("back");
                }
                catch (Exception e)
                {
                    noLegacyInput = true;
                    LoggerInstance.Warning("Using GUI keyboard events. "+e.Message);
                }
            }
            StartIfReady();
        }
        catch (Exception e) { Fail(e); }
    }

    public override void OnLateUpdate()
    {
        if (player == null) return;
        try
        {
            if (player.PendingStopReason != null) { Stop(player.PendingStopReason); return; }
            var cause = player.Interrupted();
            if (cause != null) { Stop(cause); return; }
            player.SyncPause(Time.timeScale <= 0f);
            if (player.CheckHookStalled(Time.realtimeSinceStartup))
                throw new InvalidOperationException("Native MoonAnimator hook did not fire.");
        }
        catch (Exception e) { Fail(e); }
    }

    public override void OnGUI()
    {
        if (key == KeyCode.None && notice == null) return;
        try
        {
            var evt = Event.current;
            if (notice != null && Time.realtimeSinceStartup >= noticeUntil) notice = null;
            if (notice != null && evt.type == EventType.Repaint)
                GUI.Box(new Rect((Screen.width-380)*.5f,Screen.height*.78f,380,32),notice);
            if (key == KeyCode.None) return;
            if (noLegacyInput && evt.type == EventType.KeyDown)
            {
                if (evt.keyCode == key) Toggle();
                else if (player != null && evt.keyCode == KeyCode.Escape) Stop("back");
            }
            if (evt.type != EventType.Repaint || wheel?.Open != true) return;
            // Keep a shortcut hint even if every native slot is occupied.
            float size = Mathf.Clamp(Screen.height*.055f,36f,80f);
            float x = Screen.width*.83f, y = Screen.height*.75f;
            GUI.Box(new Rect(x-6,y-6,size+12,size+34),"");
            GUI.DrawTexture(new Rect(x,y,size,size),Icon.texture);
            GUI.Label(new Rect(x+size*.5f-9,y+size+2,68,22),key.ToString());
        }
        catch (Exception e) { if (++issues<=3) LoggerInstance.Warning("Hint: "+e.Message); }
    }

    private void Stop(string reason)
    {
        queued = false;
        preferred = null;
        var p = player;
        player = null;
        if (p == null) return;
        animatorHook?.Detach(p);
        p.Dispose();
        LoggerInstance.Msg("Stopped: "+reason);
    }

    private void Notify(string text)
    {
        notice = "铁山靠 · " + text;
        noticeUntil = Time.realtimeSinceStartup+3;
        LoggerInstance.Warning(text);
    }

    private void Fail(Exception e)
    {
        try { Stop("cancelled"); } catch { }
        Notify("播放失败，请查看 MelonLoader/Latest.log");
        if (++issues <= 5) LoggerInstance.Warning(e.ToString());
    }

    public override void OnSceneWasUnloaded(int buildIndex, string sceneName)
    {
        try { if (player != null && player.Interrupted() != null) Stop("scene changed"); }
        catch (Exception e) { Fail(e); }
    }

    public override void OnDeinitializeMelon()
    {
        try { Stop("unload"); }
        finally
        {
            animatorHook?.Shutdown();
            wheel?.Shutdown();
            if (icon != null) Obj.Destroy(icon);
            if (glyph != null) Obj.Destroy(glyph);
            if (leather != null) Obj.Destroy(leather);
        }
    }
}
