using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppMoon.Forsaken;
using Il2CppMoon.ViewSynchronization;
using Il2CppQuantum;
using UnityEngine;
using EntityView = Il2CppMoon.Forsaken.EntityView;
using UObject = UnityEngine.Object;

namespace CrucibleUnlock
{
    internal sealed class BrokenVowGroundMark
    {
        private const string DecalPath = "chargeLevel_Base/DecalScorchScale/DecalScorch";
        private static readonly List<BrokenVowGroundMark> Marks = new();
        private static Texture2D _disc;
        private static int _errors, _reports;
        private readonly EntityView _view;
        private readonly EntityRef _entity;
        private readonly float _diameter;
        private GameObject _decal;
        private Material _material;

        private BrokenVowGroundMark(EntityView view, EntityRef entity, float radius)
        {
            _view = view;
            _entity = entity;
            _diameter = radius * 2;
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
            for (int i = Marks.Count - 1; i >= 0; i--)
                if (Marks[i]._view.Pointer == __instance.Pointer) Remove(i);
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
            if (show && _decal == null) CreateDecal();
            if (_decal != null && _decal.activeSelf != show)
            {
                _decal.SetActive(show);
                if (_reports++ < 40) TrialRepairLog.Write("[broken-vow-ground] entity=" + _entity.Raw +
                    " frame=" + frame?.Number + " phase=" + phase + " radius=" + (_diameter / 2) + " visible=" + show);
            }
            return true;
        }

        private void CreateDecal()
        {
            var root = _view.transform;
            var source = root.Find(DecalPath);
            if (source == null) throw new InvalidOperationException("Missing ground decal on bound shield AOE");
            _decal = UObject.Instantiate(source.gameObject, root, false);
            _decal.SetActive(false);
            _decal.name = "Broken Vow active damage area";
            var tr = _decal.transform;
            tr.localPosition = Vector3.zero;
            tr.localRotation = source.parent.localRotation;
            var scale = root.lossyScale;
            tr.localScale = new Vector3(_diameter / MathF.Abs(scale.x), _diameter / MathF.Abs(scale.z), 6 / MathF.Abs(scale.y));
            var renderer = _decal.GetComponent<MeshRenderer>();
            _material = new Material(renderer.sharedMaterial);
            _material.SetTexture("_AlbedoTex", GetDisc());
            _material.SetColor("_AlbedoTint", Color.white);
            _material.SetFloat("_UseAlbedoAlpha", 1);
            _material.SetFloat("_UseAlphaMask", 0);
            _material.SetFloat("_Alpha", 1);
            renderer.sharedMaterial = _material;
            renderer.SetPropertyBlock(null);
            renderer.enabled = true;
        }

        private static Texture2D GetDisc()
        {
            if (_disc != null) return _disc;
            var bytes = BrokenVowGroundMarkPolicy.MakeDisc();
            var tex = new Texture2D(BrokenVowGroundMarkPolicy.TextureSize, BrokenVowGroundMarkPolicy.TextureSize,
                TextureFormat.RGBA32, false, false);
            try
            {
                var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                try { tex.LoadRawTextureData(pin.AddrOfPinnedObject(), bytes.Length); }
                finally { pin.Free(); }
                tex.Apply(false, true);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                _disc = tex;
                return tex;
            }
            catch { UObject.Destroy(tex); throw; }
        }

        private static void Remove(int index)
        {
            var mark = Marks[index];
            Marks.RemoveAt(index);
            try
            {
                if (mark._decal != null) { mark._decal.SetActive(false); UObject.Destroy(mark._decal); }
                if (mark._material != null) UObject.Destroy(mark._material);
                if (Marks.Count == 0 && _disc != null) { UObject.Destroy(_disc); _disc = null; }
            }
            catch (Exception error) { Report(error); }
        }

        private static void Report(Exception error)
        {
            if (_errors++ < 6) TrialRepairLog.Write("[broken-vow-ground] " + error);
        }
    }
}
