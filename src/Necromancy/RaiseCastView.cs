using System;
using System.Globalization;
using Il2Cpp;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        // Build 22928553: both shipped corpse-raising actions reference castWall.qanim.
        private const long RaiseCastAnimationGuid = 3743475717207491928;
        private const int QuantumActionAnimationPriority = 10;
        private static IntPtr _raiseCastResolver;
        private static ClipAnimation _raiseCastClip;
        private static (IntPtr World, ulong Hero, long Action, int Request) _raiseCastExecution;
        private static IActiveAnimation _raiseCastPlayback;
        private static int _raiseCastFirstViewFrame;
        private static bool _raiseCastHandled, _raiseCastWaiting, _raiseCastDisabled;

        private static unsafe void UpdateRaiseCastView()
        {
            if (_raiseCastDisabled) return;
            try
            {
                var view = ViewFrame.Active;
                var frame = _enabled && view != null && !view.IsDisposed ? view.GetQtn() : null;
                var players = frame != null ? view.Players.Item2 : null;
                if (players == null || !players.TryGetBoundHeroEntity(out EntityRef hero) || !hero.IsValid)
                {
                    ResetRaiseCast();
                    _raiseCastResolver = IntPtr.Zero;
                    _raiseCastClip = null;
                    return;
                }

                // Preload the packaged source clip so its first use can start at the beginning of the cast.
                var ctx = Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
                var resolver = ctx?.Pointer ?? IntPtr.Zero;
                if (_raiseCastResolver != resolver)
                {
                    ResetRaiseCast();
                    _raiseCastResolver = resolver;
                    _raiseCastClip = null;
                }
                if (_raiseCastClip == null && ctx != null &&
                    ctx.TryFindWrapperImpl(BossGuid(RaiseCastAnimationGuid), out var wrapper, true))
                    _raiseCastClip = wrapper?.TryCast<QuantumAnimationDataAsset>()?.SourceAnim;

                var actions = EntranceActions(frame, hero);
                long guid = actions == null ? 0 : actions->ActionLayerData.Id.Value;
                var rune = IsPrivateBossAction(guid) ? BossAction(BossSessionFor(frame), guid)?.Rule : null;
                if (!BossRunePolicy.ShouldRestoreRaiseCast(guid, rune))
                {
                    ResetRaiseCast();
                    return;
                }

                // The native action layer's request ID distinguishes consecutive casts of the same rune.
                int request = ((int*)&actions->CurrentExecutionRequestId)[ActionComponent.ActionLayer];
                var execution = (frame.Context.Pointer, hero.Raw, guid, request);
                var previous = _raiseCastPlayback;
                if (_raiseCastExecution != execution)
                {
                    ResetRaiseCast();
                    _raiseCastExecution = execution;
                    _raiseCastFirstViewFrame = UnityEngine.Time.frameCount;
                }
                if (_raiseCastHandled) return;

                if (_raiseCastClip == null || !players.TryGetLocalPlayerRef(out PlayerRef player) ||
                    !players.TryGetHeroView(player, out HeroView heroView) || heroView == null ||
                    !heroView.IsBoundToEntity || heroView.EntityRef.Raw != hero.Raw ||
                    heroView.Animator is not MoonAnimator animator || animator == null || !animator.IsValid)
                {
                    if (!_raiseCastWaiting)
                    {
                        _raiseCastWaiting = true;
                        Write("raise castWall WAIT action=" + BossId(guid) + " request=" + request +
                              " clip=" + (_raiseCastClip != null));
                    }
                    return;
                }

                var source = _raiseCastClip.Cast<IAnimation>();
                var native = animator.GetActiveAnimation(source);
                // The native view updates before LateUpdate. If it started the clip, keep its playback and timeline.
                if (native?.IsScheduledOrPlaying == true && native.Pointer != previous?.Pointer)
                {
                    _raiseCastHandled = true;
                    Write("raise castWall NATIVE action=" + BossId(guid) + " request=" + request);
                    return;
                }
                var actionRef = new AssetRefActionData { Id = BossGuid(guid) };
                bool nativeView = heroView.HasViewForAction(actionRef);
                bool pendingView = heroView.HasPendingInstantiationRequest(actionRef.Id);
                // Let an attached or pending native view start before providing the fallback.
                if ((nativeView || pendingView) && _raiseCastFirstViewFrame == UnityEngine.Time.frameCount) return;

                var action = actions->GetData(frame, ActionComponent.ActionLayer);
                if (action == null || action.Guid.Value != guid) return;
                float elapsed = System.Math.Max(0, (float)(action.GetCurrentTimelineTime(frame, hero).RawValue / 65536.0));
                // Never launch the cast after its clip would already have ended.
                if (elapsed >= _raiseCastClip.GetDuration())
                {
                    _raiseCastHandled = true;
                    Write("raise castWall SKIP action=" + BossId(guid) + " request=" + request + " reason=clip-ended");
                    return;
                }

                // Same animator entry and priority as the native Quantum animation. A boxed empty nullable
                // represents "use the clip's layer" for this IL2CPP signature.
                var clipLayer = new Il2CppSystem.Nullable<MoonAnimatorLayerName>();
                _raiseCastPlayback = animator.Play(source, QuantumActionAnimationPriority, null, clipLayer, null);
                _raiseCastHandled = true;
                bool playing = _raiseCastPlayback?.IsScheduledOrPlaying == true;
                if (playing) _raiseCastPlayback.Time = elapsed;
                Write("raise castWall " + (playing ? "START" : "UNAVAILABLE") +
                      " action=" + BossId(guid) + " request=" + request + " elapsed=" + elapsed.ToString("0.000", CultureInfo.InvariantCulture) +
                      " nativeView=" + nativeView + " pendingView=" + pendingView);
            }
            catch (Exception e)
            {
                // Failure in the cosmetic path leaves the accepted simulation action running.
                _raiseCastDisabled = true;
                try { ResetRaiseCast(); } catch { }
                Write("raise castWall DISABLED " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void ResetRaiseCast()
        {
            var playback = _raiseCastPlayback;
            _raiseCastPlayback = null;
            _raiseCastHandled = false;
            _raiseCastWaiting = false;
            _raiseCastExecution = default;
            if (playback?.IsScheduledOrPlaying == true) playback.RequestStop();
        }
    }
}
