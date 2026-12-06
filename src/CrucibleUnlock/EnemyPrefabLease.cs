using System;
using Il2CppMoon.Pooling;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace CrucibleUnlock
{
    // One extra Addressables reference, independent of the pool's warm instance.
    internal sealed class EnemyPrefabLease
    {
        private Func<GameObject> read;
        private Action release;
        internal bool Failed { get; private set; }
        internal readonly string Key;

        internal EnemyPrefabLease(PoolingSystem pool, string key)
        {
            Key = key;
            var op = pool.LoadOpCreate(key);
            release = () => Addressables.Release((AsyncOperationHandle)op);
            read = () =>
            {
                if (!pool.LoadOpDone(op)) return null;
                var result = op.Result;
                if (result == null) throw new InvalidOperationException("Prefab load failed: " + key);
                return result;
            };
        }

        internal GameObject Read()
        {
            if (read == null) throw new InvalidOperationException("Prefab lease closed: " + Key);
            try { return read(); }
            catch { Failed = true; Release(); throw; }
        }

        internal void Release()
        {
            var owned = release;
            release = null;
            read = null;
            owned?.Invoke();
        }
    }
}
