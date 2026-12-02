using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Il2Cppframeworks.session;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken.Survival;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using UObject = UnityEngine.Object;

namespace Survival;

public sealed partial class SurvivalMod
{
    private const int HudSampleIntervalFrames = 15, ExpectedHungerComponentSize = 0x28;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, SystemBase> TrackedSystems = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, SurvivalFaultBudget> Faults = new();
    private static readonly ConcurrentQueue<(long Generation, long Hero)> Requests = new();
    private static readonly ConcurrentQueue<SurvivalModeConfig> Retired = new();
    private static readonly SurvivalHud Hud = new();
    private static volatile SurvivalSettings _settings = SurvivalPolicy.CreateSafeDefaultSettings();
    private static volatile bool _installed, _sessionActive, _hudVisible;
    private static bool _initializedInFrame, _seenView;
    private static RuntimeConfig _owner;
    private static Session _candidate, _running;
    private static SurvivalModeConfig _source, _copy;
    private static string _sessionRealmName = string.Empty;
    private static long _generation, _boundHeroRaw, _hudRevision;
    private static int _sessionDeathCount, _lastDeathFrame, _enableChecks, _hungerCompIndex, _lastHudSampleFrame;
    private static SurvivalHudSnapshot _hudSnapshot;

    private static bool Disabled(string site) => Faults.TryGetValue(site, out var b) && b.Disabled;
    private static void Success(string site) { if (Faults.TryGetValue(site, out var b)) b.Success(); }
    private static void LogError(string site, Exception e, int threshold = 3)
    {
        lock (Gate)
        {
            if (!Faults.TryGetValue(site, out var b)) Faults.Add(site, b = new());
            var line = b.Failure(site, e, Environment.TickCount64, threshold);
            if (line != null) Write(line + " generation=" + _generation);
        }
    }

    private static void ResetSessionState(string reason)
    {
        if (_owner != null || _sessionActive || _candidate != null)
            Write($"session END generation={_generation} reason={reason} singleton=original");
        _sessionActive = false;
        _candidate = _running = null;
        _owner = null;
        if (_copy is not null) Retired.Enqueue(_copy);
        _source = _copy = null;
        _generation++;
        _boundHeroRaw = 0;
        _hudSnapshot = default;
        _hudRevision = 0;
        _hudVisible = _settings.ShowHud;
        _seenView = _initializedInFrame = false;
        _enableChecks = _sessionDeathCount = 0;
        _lastDeathFrame = _hungerCompIndex = -1;
        _lastHudSampleFrame = -1000;
        _sessionRealmName = string.Empty;
        TrackedSystems.Clear();
        Faults.Clear();
        DropRequests(reason);
    }

    private static void AfterCreateRuntimeConfig(Session __instance, RealmContents __0, ref RuntimeConfig __result)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            lock (Gate)
            {
                ResetSessionState("create-config");
                if (!_installed) return;
                string realm = __0?.RealmName;
                bool offline = __instance != null && __instance.IsOffline && !__instance.IsOnline;
                if (!SurvivalPolicy.ShouldActivateSession(_settings, offline, realm, out string why))
                { Write("session standby: reason=" + why); return; }
                if (__result?.User == null) { Write("session standby: reason=missing-runtime-user"); return; }
                ApplyRuntimeConfigUserData(__result.User, _settings);
                _candidate = __instance;
                _sessionRealmName = realm;
            }
        }
        catch (Exception e) { LogError("create-config", e); }
    }

    private static void AfterCreateSystems(RuntimeConfig __0, SimulationConfig __1, ref Il2CppReferenceArray<SystemBase> __result)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            lock (Gate)
            {
                var candidate = _candidate;
                string realm = _sessionRealmName;
                ResetSessionState("create-systems");
                if (!_installed || candidate == null || !candidate.IsOffline || candidate.IsOnline ||
                    __0?.User?.SurvivalEnabled != true || __result == null) return;
                AppendSystems(ref __result);
                _owner = __0;
                _running = candidate;
                _sessionRealmName = realm;
            }
        }
        catch (Exception e) { LogError("create-systems", e); }
    }

    private static void AfterSessionDestroy(Session __instance)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            lock (Gate)
            {
                var session = _running ?? _candidate;
                if (session != null && __instance?.Pointer == session.Pointer) ResetSessionState("session-destroy");
            }
        }
        catch (Exception e) { LogError("session-destroy", e); }
    }

    private static bool Owns(Frame f) => _owner != null && f?.RuntimeConfig?.Pointer == _owner.Pointer;

    public override void OnLateUpdate()
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            lock (Gate)
            {
                if (!_installed || _owner == null || Disabled("view")) return;
                var sessionGame = _running.Game;
                if (sessionGame == null)
                {
                    if (_seenView) ResetSessionState("session-game-ended");
                    return;
                }
                var view = ViewFrame.Active;
                var frame = view != null && !view.IsDisposed ? view.GetQtn() : null;
                if (!Owns(frame))
                {
                    if (_seenView) ResetSessionState("view-ended");
                    return;
                }
                var game = frame.Game;
                if (game == null || !game.IsOffline) { ResetSessionState("online-or-unknown"); return; }
                if (sessionGame.Pointer != game.Pointer)
                {
                    if (_seenView) ResetSessionState("session-owner-changed");
                    return;
                }
                _seenView = true;
                if (_copy is null)
                {
                    // Configure an unpublished private copy; never change the Resources asset.
                    var src = SurvivalModeConfig.Instance;
                    if (src == null) throw new InvalidOperationException("missing survival config");
                    var asset = UObject.Instantiate((UObject)src);
                    SurvivalModeConfig copy;
                    try
                    {
                        copy = asset?.TryCast<SurvivalModeConfig>() ?? throw new InvalidOperationException("could not clone survival config");
                        ConfigurePrivateCopy(copy, _settings);
                    }
                    catch { if (asset != null) UObject.Destroy(asset); throw; }
                    _source = src;
                    _copy = copy;
                    Write($"session ACTIVATED generation={_generation} offline=true singleton=private-copy");
                }
                _sessionActive = true;
                if (!Disabled("hero-binding"))
                {
                    try
                    {
                        var players = view.Players.Item2;
                        long hero = players != null && players.TryGetBoundHeroEntity(out EntityRef local) && local.IsValid ? unchecked((long)local.Raw) : 0;
                        if (hero != _boundHeroRaw) _hudSnapshot = default;
                        _boundHeroRaw = hero;
                        Success("hero-binding");
                    }
                    catch (Exception e) { _boundHeroRaw = 0; _hudSnapshot = default; LogError("hero-binding", e); }
                }
                Success("view");
            }
        }
        catch (Exception e) { lock (Gate) { _sessionActive = false; _boundHeroRaw = 0; _hudSnapshot = default; LogError("view", e); } }
    }

    private static void AfterGetSurvivalConfig(ref SurvivalModeConfig __result)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try { lock (Gate) { if (Disabled("config-view")) return;
            if (_sessionActive && __result is not null && __result.Pointer == _source.Pointer) __result = _copy;
            Success("config-view"); } }
        catch (Exception e) { LogError("config-view", e); }
    }

    private static void AfterIsSurvivalModeActiveNoArg(ref bool __result)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try { if (_sessionActive) __result = true; }
        catch (Exception e) { LogError("active", e); }
    }

    private static void AfterIsSurvivalModeActiveFrame(Frame __0, ref bool __result)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try { lock (Gate) { if (!_sessionActive || Disabled("active-frame")) return;
            if (Owns(__0) && __0.Game?.IsOffline == true) __result = true;
            Success("active-frame"); } }
        catch (Exception e) { LogError("active-frame", e); }
    }

    internal static bool ToggleHudVisible()
    {
        lock (Gate)
        {
            if (!_sessionActive || _boundHeroRaw == 0 || Disabled("end-of-frame") || Disabled("request") || Disabled("hud")) return false;
            Requests.Enqueue((_generation, _boundHeroRaw));
            return true;
        }
    }

    private static void DropRequests(string reason)
    {
        while (Requests.TryDequeue(out var r)) Write($"HUD DROP reason={reason} issued={r.Generation} generation={_generation} hero={r.Hero}");
    }

    private static void AfterEndOfFrame(Frame __0)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            lock (Gate)
            {
                if (!_sessionActive || Disabled("end-of-frame")) { DropRequests("inactive"); return; }
                if (!Owns(__0) || !__0.IsVerified) { DropRequests("not-owned-or-predicted"); Success("end-of-frame"); return; }
                if (__0.Game?.IsOffline != true) { ResetSessionState("online-or-unknown"); return; }
                while (Requests.TryDequeue(out var r))
                {
                    try
                    {
                        if (Disabled("request") || !SurvivalPolicy.MatchesRequest(r.Generation, _generation, r.Hero, _boundHeroRaw) ||
                            !__0.Exists(new EntityRef { Raw = unchecked((ulong)r.Hero) }))
                            Write($"HUD DROP reason=identity issued={r.Generation} generation={_generation} hero={r.Hero}");
                        else { _hudVisible = !_hudVisible; Write($"HUD visible={_hudVisible} generation={_generation}"); }
                        Success("request");
                    }
                    catch (Exception e) { LogError("request", e); Write($"HUD DROP reason=request-exception generation={_generation} hero={r.Hero}"); }
                }
                if (!Disabled("systems"))
                    try { EnsureTrackedSystemsEnabled(__0); Success("systems"); } catch (Exception e) { LogError("systems", e); }
                if (!_initializedInFrame && !Disabled("initialize"))
                {
                    try
                    {
                        SurvivalModeAPI.InitializeSurvivalMode(__0);
                        _initializedInFrame = true;
                        Write($"called InitializeSurvivalMode generation={_generation} frame={__0.Number}");
                    }
                    catch (Exception e) { LogError("initialize", e, 1); } // Native initialization has side effects; never replay a partial call.
                }
                int n = __0.Number;
                if (n < _lastHudSampleFrame || n - _lastHudSampleFrame >= HudSampleIntervalFrames)
                { _lastHudSampleFrame = n; SampleHudTelemetry(__0); }
                Success("end-of-frame");
            }
        }
        catch (Exception e) { lock (Gate) { DropRequests("frame-exception"); LogError("end-of-frame", e); } }
    }

    private static void AfterSurvivalPlayerDied(Frame __0, EntityRef __1, Damage __2, DamageResponse __3, int __4)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            lock (Gate)
            {
                if (!_sessionActive || Disabled("death")) return;
                if (Owns(__0) && __0.IsVerified && __0.Game?.IsOffline == true && _boundHeroRaw != 0 &&
                    __1.Raw == unchecked((ulong)_boundHeroRaw) && __0.Number != _lastDeathFrame)
                {
                    _lastDeathFrame = __0.Number;
                    _sessionDeathCount++;
                    Write($"hero died: generation={_generation} frame={_lastDeathFrame} deaths={_sessionDeathCount} remaining_respawns={SurvivalPolicy.RemainingRespawns(_settings.MaxRespawnAttempts, _sessionDeathCount)}");
                    _lastHudSampleFrame = -1000;
                }
                Success("death");
            }
        }
        catch (Exception e) { LogError("death", e); }
    }

    public override void OnUpdate()
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            FlushLogs();
            lock (Gate)
            {
                if (Disabled("update")) return;
                while (Retired.TryDequeue(out var retired)) UObject.Destroy(retired);
                if (_installed && _sessionActive && !Disabled("hotkey") && !Disabled("hud"))
                    try { if (PollHudHotkey()) ToggleHudVisible(); Success("hotkey"); }
                    catch (Exception e) { LogError("hotkey", e); }
                if (!Disabled("hud"))
                    try { Hud.Render(_generation, SurvivalPolicy.ShouldShowHud(_sessionActive, _hudVisible, _hudSnapshot.HasBoundHero), _hudRevision, _hudSnapshot); Success("hud"); }
                    catch (Exception e) { LogError("hud", e); Hud.Dispose(); }
                Success("update");
            }
        }
        catch (Exception e) { LogError("update", e); }
    }

    public override void OnDeinitializeMelon()
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        lock (Gate) { _installed = false; ResetSessionState("unload"); }
        try { OnUpdate(); Hud.Dispose(); }
        catch (Exception e) { LogError("unload", e); }
        finally { Unpatch(); FlushLogs(); }
    }
}
