using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;

namespace ThirdPerson
{
    public sealed partial class ThirdPersonMod
    {
        // One outstanding intent, including while it is waiting for the view to apply it.
        private sealed record ToggleRequest(long Generation, ulong Hero, CameraModeKind From, bool Approved = false);
        private sealed class CameraSession
        {
            internal readonly long Generation;
            internal ToggleRequest Request;
            internal readonly FailureBudget Validation = new();
            internal readonly bool Active;
            internal CameraSession(long generation, bool active = false) { Generation = generation; Active = active; }
        }

        private static readonly object SessionLock = new();
        private static CameraSession _session = new(0);
        private static CameraSession _viewSession = _session;
        private static readonly Dictionary<string, FailureBudget> ViewErrors = new();
        private static bool ViewReady => _enabled && !_resetCleanupPending && _viewSession.Active && _viewSession == Volatile.Read(ref _session);
        private static FailureBudget Budget(string site) => ViewErrors.TryGetValue(site, out var b) ? b : ViewErrors[site] = new();
        private static bool Disabled(string site) => Budget(site).Disabled;
        private static void Success(string site) => Budget(site).Success();
        private static void RecordRuntimeError(string site, Exception e) => Report(Budget(site), site, e);
        private static void Report(FailureBudget budget, string site, Exception e)
        {
            string message = budget.Fail(site, e, Environment.TickCount64);
            if (message != null) { try { Error(message); } catch { /* Diagnostic sinks are best effort. */ } }
        }

        private static void ResetRequests(bool active = false)
        {
            CameraSession old;
            lock (SessionLock)
            {
                old = _session;
                Volatile.Write(ref _session, new CameraSession(old.Generation + 1, active));
            }
            if (Interlocked.Exchange(ref old.Request, null) is ToggleRequest req) Dropped(req, "session-reset");
        }

        private static void AfterCreateSystems()
        {
            try { ResetRequests(active: true); }
            catch (Exception e) { Report(Volatile.Read(ref _session).Validation, "AfterCreateSystems", e); }
        }

        private static void AfterMainMenu()
        {
            try { ResetRequests(); SyncViewSession(); }
            catch (Exception e) { RecordRuntimeError("AfterMainMenu", e); }
        }

        private static void SyncViewSession()
        {
            var session = Volatile.Read(ref _session);
            if (_viewSession == session)
            {
                if (_resetCleanupPending) FinishViewReset(session);
                return;
            }
            _viewSession = session;
            ViewErrors.Clear();
            ToggleKeyEdge.Reset();
            _hubBanner = "";
            _trackedThirdPerson = false;
            _resetCleanupPending = true;
            FinishViewReset(session);
            Log("camera session reset: generation=" + session.Generation + "; active=" + session.Active);
        }

        private static bool _resetCleanupPending;
        private static void FinishViewReset(CameraSession session)
        {
            try
            {
                if (Disabled("ResetCleanup")) return;
                ExitOwnedCamera(session.Active ? "session-reset" : "main-menu");
                _resetCleanupPending = false;
                Success("ResetCleanup");
            }
            catch (Exception e) { RecordRuntimeError("ResetCleanup", e); }
        }

        private static ulong BoundHero(PlayerCamera camera)
        {
            if (camera == null || !camera.IsLocalPlayerCamera) return 0;
            var controller = camera.m_playerControllerView;
            var hero = controller != null ? controller.HeroView : null;
            return hero != null && hero.IsBoundToEntity ? hero.EntityRef.Raw : 0;
        }

        private static bool QueueHubToggle()
        {
            try
            {
                var session = Volatile.Read(ref _session);
                if (!ViewReady || Disabled("HubToggle") || Disabled("OnUpdate") || session.Validation.Disabled)
                { _hubBanner = "当前会话不可用"; return false; }
                var camera = FindLocalPlayerCamera();
                var ctx = CaptureSafetyContext(camera);
                var decision = CameraModeStateMachine.EvaluateToggle(ctx);
                ulong hero = decision.Allowed ? BoundHero(camera) : 0;
                if (hero == 0) { _hubBanner = "切换已跳过：" + (decision.Allowed ? "unbound-hero" : decision.Reason); return false; }
                var request = new ToggleRequest(session.Generation, hero, ctx.CurrentMode);
                if (Interlocked.CompareExchange(ref session.Request, request, null) != null)
                { _hubBanner = "已有待处理的切换请求"; return false; }
                if (session != Volatile.Read(ref _session))
                {
                    if (ReferenceEquals(Interlocked.CompareExchange(ref session.Request, null, request), request)) Dropped(request, "session-changed");
                    return false;
                }
                Success("HubToggle");
                _hubBanner = "等待已验证的离线帧";
                return true;
            }
            catch (Exception e) { RecordRuntimeError("HubToggle", e); return false; }
        }

        private static void Dropped(ToggleRequest req, string reason)
        {
            _hubBanner = "切换请求已丢弃：" + reason;
            try { Log("toggle dropped: generation=" + req.Generation + "; reason=" + reason); }
            catch { /* Dropping the request must not depend on a diagnostic sink. */ }
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            try
            {
                var session = Volatile.Read(ref _session);
                if (!_enabled || session.Validation.Disabled) return;
                var req = Volatile.Read(ref session.Request);
                if (req == null || req.Approved) return;
                try
                {
                    bool verified = __0 != null && __0.IsVerified;
                    bool offline = verified && __0.Game?.IsOffline == true;
                    ulong actual = offline && __0.TryGetPlayerRef(new EntityRef { Raw = req.Hero }, out var player)
                        ? __0.GetPlayerHero(player).Raw : 0;
                    bool ok = RequestPolicy.CanApprove(req.Generation, Volatile.Read(ref _session).Generation, req.Hero, actual, verified, offline);
                    if (ReferenceEquals(Interlocked.CompareExchange(ref session.Request, ok ? req with { Approved = true } : null, req), req) && !ok)
                        Dropped(req, !verified ? "unverified" : !offline ? "not-offline" : "session-or-hero");
                    session.Validation.Success();
                }
                catch (Exception e)
                {
                    if (ReferenceEquals(Interlocked.CompareExchange(ref session.Request, null, req), req)) Dropped(req, "validation-error");
                    Report(session.Validation, "AfterEndOfFrame", e);
                }
            }
            catch (Exception e) { Report(Volatile.Read(ref _session).Validation, "AfterEndOfFrame", e); }
        }

        private static bool ApplyApprovedToggle(PlayerCamera camera, ToggleSafetyContext ctx)
        {
            var session = _viewSession;
            var req = Volatile.Read(ref session.Request);
            if (req == null || !req.Approved || !ReferenceEquals(Interlocked.CompareExchange(ref session.Request, null, req), req)) return false;
            lock (SessionLock)
            {
                if (!RequestPolicy.Matches(req.Generation, _session.Generation, req.Hero, BoundHero(camera)) || req.From != ctx.CurrentMode)
                { Dropped(req, "view-changed"); return false; }
                ExecuteCameraToggle(camera, ctx, "hub", out string message);
                _hubBanner = message;
            }
            return true;
        }
    }
}
