using UnityEngine;
using Il2CppMoon.Pooling;

namespace UnityEngine
{
    record struct Vector3(float x, float y, float z);
    struct Quaternion { public static Quaternion identity => default; }
    class GameObject : NativeRef
    {
        public Transform transform;
        public bool activeSelf;
        public int Changes;
        public void SetActive(bool value) { activeSelf = value; Changes++; }
        public GameObject() { transform = new Transform { gameObject = this }; }
    }
    class Transform : NativeRef
    {
        public GameObject gameObject;
        public Vector3 position;
        public Quaternion rotation;
        public Transform Trail;
        public Transform Find(string path) =>
            path == "humanoidAvatar/rigs/baseHero/playerRig/humanoidMeshTrail" ? Trail : null;
        public bool IsChildOf(Transform root) => this == root || root.Trail == this;
    }
}

namespace Il2CppMoon.Pooling
{
    struct PooledGuid { public ulong m_data1, m_data2; }
    enum PoolPriority { Normal }
    struct PooledPrefabRef
    {
        public PooledGuid Guid;
        public PoolRequest Request(GameObject owner, Vector3 pos, int count, PoolPriority priority)
        {
            var handle = new Slot { Owner = owner, Asset = Guid, Capacity = count, Pool = PoolingSystem.Active };
            handle.Pool.Slots.Add(handle);
            return new PoolRequest(handle);
        }
    }
    class Slot
    {
        public GameObject Owner;
        public PooledGuid Asset;
        public PoolingSystem Pool;
        public int Capacity;
        public bool Returned;
    }
    record struct PoolRequest(Slot Slot)
    {
        public bool IsDefault => Slot == null;
        public bool IsActive => !Slot.Returned;
        public bool CanSpawnNow => Slot.Pool.Loaded;
        public int CountRemaining => Slot.Capacity;
        public void Dispose()
        {
            if (Slot.Pool != PoolingSystem.Active || Slot.Returned) throw new Exception("stale or duplicate release");
            Slot.Returned = true;
        }
    }
    class PoolingSystem : NativeRef
    {
        public static PoolingSystem Active;
        public List<Slot> Slots = new();
        public List<(PooledGuid Guid, Vector3 Point)> Spawns = new();
        public object[] m_prefabs = new object[2];
        public bool Loaded = true, FailLookup;
        public bool TryResolvePrefab(PooledPrefabRef asset, out int index) { if (FailLookup) throw new InvalidOperationException("mock pool offline"); index = 1; return true; }
    }
}
namespace Il2CppMoon.Forsaken.Effects
{
    static class VFXManager
    {
        public static GameObject TrySpawn(PoolRequest request, Vector3 point, Quaternion rotation, Transform parent)
        {
            if (request.Slot.Pool != PoolingSystem.Active || !request.CanSpawnNow || !request.IsActive ||
                request.CountRemaining <= 0) throw new InvalidOperationException();
            request.Slot.Pool.Spawns.Add((request.Slot.Asset, point));
            request.Slot.Capacity--;
            return new GameObject();
        }
    }
}
