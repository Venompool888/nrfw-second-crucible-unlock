using System;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Forsaken.Effects;
using Il2CppMoon.Pooling;
using UnityEngine;

namespace CrucibleUnlock
{
    // PoolRequest owns a reservation. Each one-shot PooledParticleSystem
    // owns its own lifetime, sound and return to the native pool.
    internal sealed class FourthKeeperEffects
    {
        private PoolRequest _source, _target, _burst, _spray;
        private IntPtr _pool;
        private int _retryFrame;

        private Transform _trail, _trailRoot;
        private bool _trailing;
        private const string TrailPath = "humanoidAvatar/rigs/baseHero/playerRig/humanoidMeshTrail";

        // The B variation can already own an active trail. Only revert the
        // inactive -> active transition made by this view, on this skeleton.
        internal void DashTrail(HumanoidEnemyView owner, bool visible)
        {
            if (visible == _trailing) return;
            _trailing = visible;
            if (visible)
            {
                var root = owner.transform;
                var trail = root.Find(TrailPath);
                if (trail == null || trail.gameObject.activeSelf) return;
                _trailRoot = root;
                _trail = trail;
                trail.gameObject.SetActive(true);
            }
            else
            {
                var trail = _trail;
                var root = _trailRoot;
                _trail = _trailRoot = null;
                if (root != null && trail != null && trail.IsChildOf(root) && trail.gameObject.activeSelf)
                    trail.gameObject.SetActive(false);
            }
        }

        internal void Warm(HumanoidEnemyView owner, int frame, bool shield)
        {
            var pool = PoolingSystem.Active;
            if (pool == null) return;
            if (pool.Pointer != _pool)
            {
                // Handles from an older world are invalid in the new pool.
                _pool = pool.Pointer;
                _source = _target = _burst = _spray = default;
                _retryFrame = 0;
            }
            if (frame < _retryFrame) return;
            _retryFrame = frame + 60;
            if (pool.m_prefabs == null) return;
            Request(owner, pool, ref _source, 4423891456379618016UL, 3874177213561387322UL);
            Request(owner, pool, ref _target, 12426819290581535403UL, 1593805528012868968UL);
            if (shield)
            {
                Request(owner, pool, ref _burst, 0x1c2467002f68674cUL, 0x03ca78688bbf06e8UL);
                Request(owner, pool, ref _spray, 0x6d04a6acb1a47e49UL, 0x1cf3d7b2f55bcdf9UL);
            }
        }

        private static void Request(HumanoidEnemyView owner, PoolingSystem pool, ref PoolRequest request,
            ulong first, ulong second)
        {
            if (!request.IsDefault && request.IsActive)
            {
                // A resolved handle can outlive its last available spawn.
                if (request.CountRemaining > 0) return;
                Dispose(ref request);
            }
            try
            {
                var prefab = new PooledPrefabRef();
                var guid = prefab.Guid;
                guid.m_data1 = first;
                guid.m_data2 = second;
                prefab.Guid = guid;
                if (pool.TryResolvePrefab(prefab, out var index) && index >= 0 && index < pool.m_prefabs.Length)
                    request = prefab.Request(owner.gameObject, owner.transform.position, 2, PoolPriority.Normal);
            }
            catch (Exception error) { FourthKeepersPresentation.Error(error); }
        }

        internal bool Portal(bool leaving, Vector3 at, Quaternion rotation) =>
            Spawn(leaving ? _source : _target, at, rotation);

        private bool Spawn(PoolRequest request, Vector3 at, Quaternion rotation)
        {
            if (_pool == IntPtr.Zero || PoolingSystem.Active?.Pointer != _pool || request.IsDefault ||
                !request.IsActive || request.CountRemaining <= 0 || !request.CanSpawnNow) return false;
            return VFXManager.TrySpawn(request, at, rotation, null) != null;
        }

        // Only the four empty slots of the shield's victim timeline. Keep
        // the native trigger positions without writing into a pooled template.
        internal void RelayImpact(PairedActionView pair, HumanoidEnemyView actor, EntityView victim, ulong director)
        {
            if (pair == null || !pair.IsBoundToEntity || pair.EntityRef.Raw != director ||
                pair.QuantumAsset?.AssetGuid.Value != FourthKeepersPolicy.SwordShieldGrabGuid ||
                pair.m_attackerView?.Pointer != actor.Pointer || pair.m_victimView?.Pointer != victim.Pointer ||
                !pair.m_victimTimelineStarted) return;
            var records = pair.VictimTimeline?.EntityRecords;
            if (records == null) return;
            int fixedRotation = 0, followRotation = 0;
            Transform anchor = null;
            for (int i = 0; i < records.Count; i++)
            {
                var slot = records[i]?.TimelineItem?.TryCast<InstantiationAnimator>();
                if (slot == null) continue;
                var guid = slot.PooledPrefab.Guid;
                if (guid.m_data1 != 0 || guid.m_data2 != 0 || slot.DestroyInstanceOnStop ||
                    (int)slot.PooledInstantiationMode != 2 || (int)slot.PooledPreloadMode != 2 ||
                    (int)slot.PositionHandling != 1 || (int)slot.AttachBone != -1) return;
                switch ((int)slot.RotationHandling)
                {
                    case 0: fixedRotation++; break;
                    case 4: followRotation++; break;
                    default: return;
                }
                if (anchor == null) anchor = slot.InstantiationTransform?.SafeResolve(null);
            }
            if (fixedRotation != 2 || followRotation != 2) return;
            if (anchor == null || !anchor.IsChildOf(victim.transform)) anchor = pair.VictimChest;
            if (anchor == null || !anchor.IsChildOf(victim.transform)) return;
            Spawn(_burst, anchor.position, Quaternion.identity);
            Spawn(_spray, anchor.position, anchor.rotation);
        }

        internal void Release()
        {
            if (_pool == IntPtr.Zero || PoolingSystem.Active?.Pointer != _pool) return;
            _pool = IntPtr.Zero;
            try
            {
                try { Dispose(ref _source); }
                finally { Dispose(ref _target); }
            }
            finally
            {
                try { Dispose(ref _burst); }
                finally { Dispose(ref _spray); }
            }
        }

        private static void Dispose(ref PoolRequest request)
        {
            if (!request.IsDefault && request.IsActive) request.Dispose();
            request = default;
        }
    }
}
