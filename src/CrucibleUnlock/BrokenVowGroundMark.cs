using System;
using System.Collections.Generic;
using Il2CppMoon.Forsaken;
using Il2CppMoon.ViewSynchronization;
using Il2CppQuantum;
using UnityEngine;
using EntityView = Il2CppMoon.Forsaken.EntityView;

namespace CrucibleUnlock
{
    internal sealed class BrokenVowGroundMark
    {
        private static readonly List<BrokenVowGroundMark> Marks = new();
        private static int _errors, _reports;
        private readonly EntityView _view;
        private readonly EntityRef _entity;
        private readonly float _radius;
        private GroundLayer[] _layers;
        private bool? _visible;

        private BrokenVowGroundMark(EntityView view, EntityRef entity, float radius)
        {
            _view = view;
            _entity = entity;
            _radius = radius;
        }

        internal static void Install()
        {
            var owner = new HarmonyLib.Harmony("NRFW.CrucibleUnlock.BrokenVowGroundMark");
            try
            {
                TrialRepairLog.Patch(owner, typeof(EntityView), "BindToEntity",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(EntityViewState) },
                    typeof(BrokenVowGroundMark), postfix: nameof(AfterBind));
                TrialRepairLog.Patch(owner, typeof(EntityView), "UnbindFromEntity", Type.EmptyTypes,
                    typeof(BrokenVowGroundMark), prefix: nameof(BeforeUnbind));
                TrialRepairLog.Write("[broken-vow-ground] view hooks ready");
            }
            catch (Exception error) { owner.UnpatchSelf(); Report(error); }
        }

        private static unsafe void AfterBind(EntityView __instance, Frame __0, EntityRef __1)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (!__instance.IsBoundToEntity || __instance.EntityRef.Raw != __1.Raw ||
                    __instance.TryCast<DefaultEntityView>() == null || __0 == null || !__0.Has<EntityComponent>(__1)) return;
                var component = EntityRefExtensions.Get<EntityComponent>(__1, __0);
                if (component == null || component->Data.IsDefault) return;
                var data = component->Data.Get(__0);
                if (data?.Guid.Value != BrokenVowGroundMarkPolicy.AreaGuid) return;
                float radius = data.Cast<ContinuousAreaDamageData>().DamageRadius.AsFloat;
                if (!(radius > 0) || !float.IsFinite(radius)) return;
                // Native BindToEntity also accepts an already-bound view.
                // A repeated bind of the same area must keep its current decal.
                for (int i = Marks.Count - 1; i >= 0; i--)
                {
                    if (Marks[i]._view.Pointer != __instance.Pointer) continue;
                    if (Marks[i]._entity.Raw == __1.Raw) return;
                    Remove(i);
                }
                Marks.Add(new BrokenVowGroundMark(__instance, __1, radius));
            }
            catch (Exception error) { Report(error); }
        }

        private static void BeforeUnbind(EntityView __instance)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                for (int i = Marks.Count - 1; i >= 0; i--)
                    if (Marks[i]._view.Pointer == __instance.Pointer) Remove(i);
            }
            catch (Exception error) { Report(error); }
        }

        internal static void Tick()
        {
            for (int i = Marks.Count - 1; i >= 0; i--)
            {
                try { if (Marks[i].Refresh()) continue; }
                catch (Exception error) { Report(error); }
                Remove(i);
            }
        }

        private unsafe bool Refresh()
        {
            if (_view == null || !_view.IsBoundToEntity || _view.EntityRef.Raw != _entity.Raw) return false;
            var frame = _view.PredictedFrame;
            bool show = false;
            int phase = -1;
            if (frame != null && _entity.ExistsAndNotPendingDestruction(frame) && frame.Has<EntityComponent>(_entity))
            {
                // A rollback can reuse an entity handle. Verify its data before
                // interpreting the shared instance-data buffer as an area.
                var component = EntityRefExtensions.Get<EntityComponent>(_entity, frame);
                var data = component == null || component->Data.IsDefault ? null : component->Data.Get(frame);
                if (data?.Guid.Value == BrokenVowGroundMarkPolicy.AreaGuid)
                {
                    var instance = EntityInstanceDataHelper.GetInstanceData<ContinuousAreaDamageInstanceData>(_entity, frame);
                    if (instance != null)
                    {
                        phase = (int)instance->State;
                        show = BrokenVowGroundMarkPolicy.ShouldShow(data.Guid.Value, phase);
                    }
                }
            }
            if (_layers == null)
            {
                if (phase < 0) return true;
                var root = _view.transform;
                _layers = new[]
                {
                    new GroundLayer(root, "Scorch", null),
                    new GroundLayer(root, "Core", BrokenVowGroundMarkPolicy.CoreHoldTime),
                    new GroundLayer(root, "Sides", BrokenVowGroundMarkPolicy.SidesHoldTime)
                };
            }
            if (_visible != show)
            {
                foreach (var layer in _layers) layer.Show(show);
                _visible = show;
                if (_reports++ < 40) TrialRepairLog.Write("[broken-vow-ground] entity=" + _entity.Raw +
                    " frame=" + frame?.Number + " phase=" + phase + " radius=" + _radius + " visible=" + show +
                    " layers=native-scorch-core-sides");
            }
            return true;
        }

        private sealed class GroundLayer
        {
            private readonly FloatMaterialPropertyAnimator _track;
            private readonly AnimationCurve _original, _held;
            private readonly GameObject _target;
            private readonly bool _activeSelf;

            internal GroundLayer(Transform root, string layer, float? holdTime)
            {
                var node = root.Find("chargeLevel_Base/timelineAnimators/" + layer + "Decal_Alpha");
                _track = node == null ? null : node.GetComponent<FloatMaterialPropertyAnimator>();
                _target = _track?.Target?.SafeResolve(null);
                if (_target == null || !_target.transform.IsChildOf(root))
                    throw new InvalidOperationException("Missing shield slam decal target: " + layer);
                _activeSelf = _target.activeSelf;
                if (!holdTime.HasValue) return; // The original scorch already fades over ten seconds.
                _original = _track.Curve;
                Keyframe[] intro = BrokenVowGroundMarkPolicy.HeldIntro<Keyframe>(
                    _original.keys, key => key.time, holdTime.Value);
                _held = new AnimationCurve(intro) { postWrapMode = WrapMode.ClampForever };
            }

            internal void Show(bool visible)
            {
                if (_held != null && visible) ApplyCurve(_held);
                // Hide only the decal leaf. Particle emitters, impact and sound
                // are siblings and continue to follow the original timeline.
                if (_target.activeSelf != (visible && _activeSelf)) _target.SetActive(visible && _activeSelf);
            }

            internal void Restore()
            {
                try
                {
                    if (_held != null && _track != null) ApplyCurve(_original);
                }
                finally
                {
                    if (_target != null && _target.activeSelf != _activeSelf) _target.SetActive(_activeSelf);
                }
            }

            private void ApplyCurve(AnimationCurve curve)
            {
                _track.Curve = curve;
                // A late bind or an early pool return can happen during playback.
                // Sample at the track's own time without advancing the timeline.
                var renderers = _track.m_renderers;
                if (renderers != null && renderers.Count > 0)
                    _track.Set(_track.m_time, renderers);
            }
        }

        private static void Remove(int index)
        {
            var mark = Marks[index];
            Marks.RemoveAt(index);
            if (mark._layers == null) return;
            foreach (var layer in mark._layers)
            {
                try { layer.Restore(); }
                catch (Exception error) { Report(error); }
            }
        }

        private static void Report(Exception error)
        {
            if (_errors++ < 6) TrialRepairLog.Write("[broken-vow-ground] " + error);
        }
    }
}
