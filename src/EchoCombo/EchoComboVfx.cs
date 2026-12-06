using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace EchoCombo
{
    internal sealed class EchoComboVfx
    {
        private readonly struct SpawnRequest
        {
            internal readonly bool IsAppear;
            internal readonly float X;
            internal readonly float Y;
            internal readonly float Z;

            internal SpawnRequest(bool isAppear, float x, float y, float z)
            {
                IsAppear = isAppear;
                X = x;
                Y = y;
                Z = z;
            }
        }

        private sealed class Slot
        {
            internal readonly string Tag;
            internal readonly string[] Keys;
            internal int KeyIndex;
            internal bool HasHandle;
            internal bool Loading;
            internal bool Exhausted;
            internal AsyncOperationHandle<GameObject> Handle;
            internal GameObject Prefab;

            internal Slot(string tag, string[] keys)
            {
                Tag = tag;
                Keys = keys;
            }
        }

        private readonly Slot _outSlot = new("OUT", EchoComboPolicy.BlinkOutVfxKeys);
        private readonly Slot _inSlot = new("IN", EchoComboPolicy.BlinkInVfxKeys);
        private readonly ConcurrentQueue<SpawnRequest> _queue = new();
        private readonly List<(GameObject Obj, float DestroyAt)> _active = new();
        private readonly Action<string> _log;

        private Transform _stagingHost;
        private int _spawnLogCount;
        private int _exhaustedRetries;

        internal EchoComboVfx(Action<string> log)
        {
            _log = log;
        }

        internal void Enqueue(bool isAppear, float x, float y, float z) =>
            _queue.Enqueue(new SpawnRequest(isAppear, x, y, z));

        internal void Pump(bool enabled, float scale)
        {
            if (!enabled)
            {
                while (_queue.TryDequeue(out _)) { }
                CleanupExpired(forceAll: true);
                return;
            }

            EnsureSlot(_outSlot);
            EnsureSlot(_inSlot);

            while (_queue.TryDequeue(out var req))
            {
                var slot = req.IsAppear ? _inSlot : _outSlot;
                if (slot.Prefab == null)
                {
                    // Fallback to the other prefab if only one resolved so far.
                    slot = req.IsAppear ? _outSlot : _inSlot;
                }
                if (slot.Prefab != null)
                {
                    SpawnClone(slot.Prefab, req, scale);
                }
            }

            CleanupExpired(forceAll: false);
        }

        // Main thread only. Called after a world reset: give slots that failed every key a fresh pass,
        // at most EchoComboPolicy.MaxVfxRetries times per run so a missing asset cannot retry forever.
        internal void RetryExhausted()
        {
            if (!_outSlot.Exhausted && !_inSlot.Exhausted) return;
            if (_exhaustedRetries >= EchoComboPolicy.MaxVfxRetries) return;
            _exhaustedRetries++;
            ResetExhausted(_outSlot);
            ResetExhausted(_inSlot);
            _log($"blink-vfx RETRY {_exhaustedRetries}/{EchoComboPolicy.MaxVfxRetries} after world reset");
        }

        private static void ResetExhausted(Slot slot)
        {
            if (!slot.Exhausted) return;
            // An exhausted slot holds no handle: every failed key was released (or never got one).
            slot.Exhausted = false;
            slot.KeyIndex = 0;
        }

        internal void CleanupAll()
        {
            while (_queue.TryDequeue(out _)) { }
            CleanupExpired(forceAll: true);
            ReleaseSlot(_outSlot);
            ReleaseSlot(_inSlot);
            if (_stagingHost != null) UnityEngine.Object.Destroy(_stagingHost.gameObject);
            _stagingHost = null;
        }

        private void ReleaseSlot(Slot slot)
        {
            if (!slot.HasHandle) return;
            try { if (slot.Handle.IsValid()) Addressables.Release(slot.Handle); }
            catch (Exception ex) { _log($"blink-vfx release {slot.Tag} ERROR {ex.Message}"); }
            slot.Handle = default;
            slot.HasHandle = slot.Loading = false;
            slot.Prefab = null;
        }

        private Transform GetStagingHost()
        {
            if (_stagingHost == null)
            {
                var host = new GameObject("NRFW_EchoComboVfxHost");
                host.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(host);
                _stagingHost = host.transform;
            }
            return _stagingHost;
        }

        private void EnsureSlot(Slot slot)
        {
            if (slot.Prefab != null || slot.Exhausted) return;
            if (slot.Loading && slot.Handle.IsValid() && slot.Handle.IsDone)
            {
                slot.Loading = false;
                if (slot.Handle.Status == AsyncOperationStatus.Succeeded && slot.Handle.Result != null)
                {
                    slot.Prefab = slot.Handle.Result;
                    _log($"blink-vfx {slot.Tag} READY key={slot.Keys[slot.KeyIndex]} go={slot.Prefab.name}");
                    return;
                }
                _log($"blink-vfx {slot.Tag} FAILED key={slot.Keys[slot.KeyIndex]} status={slot.Handle.Status}");
                ReleaseSlot(slot);
                slot.KeyIndex++;
            }

            if (slot.Loading) return;
            if (slot.KeyIndex >= slot.Keys.Length)
            {
                slot.Exhausted = true;
                _log($"blink-vfx {slot.Tag} EXHAUSTED all keys");
                return;
            }

            try
            {
                string key = slot.Keys[slot.KeyIndex];
                slot.Handle = Addressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)key);
                slot.HasHandle = slot.Loading = true;
            }
            catch (Exception ex)
            {
                _log($"blink-vfx {slot.Tag} request error key={slot.Keys[slot.KeyIndex]} {ex.GetType().Name}: {ex.Message}");
                slot.KeyIndex++;
            }
        }

        private void SpawnClone(GameObject prefab, SpawnRequest req, float scale)
        {
            GameObject clone = null;
            try
            {
                var host = GetStagingHost();
                clone = UnityEngine.Object.Instantiate(prefab, host);
                if (clone == null) return;
                clone.SetActive(false);
                clone.name = req.IsAppear ? "NRFW_EchoBlinkIn" : "NRFW_EchoBlinkOut";

                // Strip pooling scripts BEFORE activating so Moon's pool never recycles our standalone clone,
                // while preserving ParticleSystems (BlinkSmoke / Distort) and SoundHost (Blink SFX).
                var behaviours = clone.GetComponentsInChildren<MonoBehaviour>(true);
                if (behaviours != null)
                {
                    foreach (var mb in behaviours)
                    {
                        if (mb == null) continue;
                        string tn = mb.GetIl2CppType().Name;
                        if (tn is "PooledParticleSystem" or "PooledObject")
                        {
                            mb.enabled = false;
                            try { UnityEngine.Object.DestroyImmediate(mb); }
                            catch { UnityEngine.Object.Destroy(mb); }
                        }
                    }
                }

                // Use 1-arg SetParent(Transform) — 2-arg SetParent(Transform, bool) is an unstripped stub.
                clone.transform.SetParent(null);
                clone.transform.position = new Vector3(req.X, req.Y + EchoComboPolicy.BlinkVfxHeightOffset, req.Z);
                clone.transform.rotation = Quaternion.identity;
                float safeScale = Math.Clamp(scale, 0.4f, 4.0f);
                clone.transform.localScale = new Vector3(safeScale, safeScale, safeScale);
                clone.SetActive(true);

                var particles = clone.GetComponentsInChildren<ParticleSystem>(true);
                int played = 0;
                if (particles != null)
                {
                    foreach (var ps in particles)
                    {
                        if (ps == null) continue;
                        ps.Clear(true);
                        ps.Play(true);
                        if (ps.isPlaying) played++;
                    }
                }

                _active.Add((clone, Time.unscaledTime + EchoComboPolicy.BlinkVfxLifetimeSeconds));
                if (++_spawnLogCount <= 40)
                {
                    _log($"blink-vfx SPAWN {(req.IsAppear ? "IN" : "OUT")} pos=({req.X:0.##},{req.Y + EchoComboPolicy.BlinkVfxHeightOffset:0.##},{req.Z:0.##}) particles={played}");
                }
            }
            catch (Exception ex)
            {
                _log($"blink-vfx spawn ERROR {ex.GetType().Name}: {ex.Message}");
                if (clone != null)
                {
                    try { UnityEngine.Object.Destroy(clone); } catch { }
                }
            }
        }

        private void CleanupExpired(bool forceAll)
        {
            if (_active.Count == 0) return;
            float now = forceAll ? float.MaxValue : Time.unscaledTime;
            for (int i = _active.Count - 1; i >= 0; --i)
            {
                var (obj, destroyAt) = _active[i];
                if (!forceAll && now < destroyAt) continue;
                _active.RemoveAt(i);
                if (obj != null)
                {
                    try
                    {
                        obj.SetActive(false);
                        UnityEngine.Object.Destroy(obj);
                    }
                    catch { }
                }
            }
        }
    }
}
