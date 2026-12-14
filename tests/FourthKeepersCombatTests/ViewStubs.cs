using Il2Cpp;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Wwise;
using Il2CppQuantum;

class NativeRef
{
    private static int _next;
    public IntPtr Pointer = new(++_next);
    public T TryCast<T>() where T : class => this as T;
}

namespace Il2CppMoon.TheLoop { class ViewFrame { } }
namespace Il2CppMoon
{
    record struct SerializableGuid(ulong m_data1, ulong m_data2)
    {
        public SerializableGuid(string guid) : this(BitConverter.ToUInt64(Guid.Parse(guid).ToByteArray(), 0),
            BitConverter.ToUInt64(Guid.Parse(guid).ToByteArray(), 8)) { }
    }
    class MoonAnimator : NativeRef
    {
        public bool IsSuspended;
        public UnityAnimator UnityAnimator = new();
    }
    class UnityAnimator : NativeRef { public float speed = 1; }
}
namespace Il2CppMoon.Wwise.MoonWwiseTypes
{
    class SwitchReference : NativeRef { public SerializableGuid SerializedGuid, m_mediaGroupGuid; }
}
namespace Il2CppMoon.Wwise
{
    class SoundHost : NativeRef
    {
        public ulong Id, GameObject;
        public bool IsActive = true;
    }
}
namespace Il2Cpp
{
    class PairedActionDataBaseAsset { public AssetGuid AssetGuid; }
    class PairedActionView : EntityView
    {
        public CharacterView m_attackerView, m_victimView;
        public PairedActionDataBaseAsset QuantumAsset = new();
        public bool m_victimTimelineStarted;
        public Timeline VictimTimeline = new();
        public UnityEngine.Transform VictimChest => m_victimView.transform;
    }
    class Timeline { public List<TimelineRecord> EntityRecords = new(); }
    class TimelineRecord { public NativeRef TimelineItem; }
    static class FPMathUtils
    {
        public static UnityEngine.Vector3 ToUnityVector3(Il2CppPhoton.Deterministic.FPVector3 p) =>
            new(p.X.RawValue / 65536f, p.Y.RawValue / 65536f, p.Z.RawValue / 65536f);
    }
    static class AkSoundEngine
    {
        public static readonly List<(uint, ulong)> Played = new();
        public static bool Reject, Unavailable;
        public static uint PostEvent(uint id, ulong owner)
        {
            if (Unavailable) throw new InvalidOperationException("mock audio offline");
            Played.Add((id, owner));
            return Reject ? 0u : 1u;
        }
    }
    class WwiseWeaponCompanion : NativeRef
    {
        public SoundHost WeaponSoundHost;
        public EntityView Owner;
        public UnityEngine.Transform transform = new UnityEngine.GameObject().transform;
        public Il2CppMoon.Wwise.MoonWwiseTypes.SwitchReference WeaponTypeSwitch = new();
    }
    class EnemyWeaponView : NativeRef
    {
        public AssetRefActionData WeaponData;
        public WwiseWeaponCompanion AudioCompanion = new();
    }
    class EnemyShieldView : NativeRef { public WwiseWeaponCompanion AudioCompanion = new(); }
}
namespace Il2CppMoon.Forsaken
{
    static class EntityViewTracker
    {
        public static EntityView Local, Director;
        public static bool TryGetByEntityRef(Frame f, EntityRef entity, out EntityView view)
        {
            view = Local != null && entity == Local.EntityRef ? Local : Director != null && Director.EntityRef == entity ? Director : null;
            return view != null;
        }
    }
    class EntityView : NativeRef
    {
        public UnityEngine.GameObject gameObject = new();
        public UnityEngine.Transform transform => gameObject.transform;
        public EntityRef EntityRef;
        public bool IsBoundToEntity = true;
        public SoundHost PrimarySoundHost;
    }
    class Binding
    {
        public UnityEngine.Transform Target;
        public UnityEngine.Transform SafeResolve(object ctx) => Target;
    }
    class InstantiationAnimator : NativeRef
    {
        public int AttachBone = -1, PooledInstantiationMode = 2, PooledPreloadMode = 2, PositionHandling = 1, RotationHandling;
        public bool DestroyInstanceOnStop;
        public Binding InstantiationTransform = new();
        public Il2CppMoon.Pooling.PooledPrefabRef PooledPrefab;
    }
    class CharacterView : EntityView { public MoonAnimator CharacterAnimator = new(); }
    class HumanoidEnemyView : CharacterView
    {
        public EnemyWeaponView MainWeaponView, WeaponViewRight;
        public EnemyShieldView OffHandItemView;
    }
}
namespace CrucibleUnlock
{
    static class EnemyRestorationReactionViews
    {
        public static int Requests;
        public static bool TryPrimeShieldBlink() => ++Requests >= 2;
    }
    internal static partial class KeepersBossConfigRepair
    {
        public static bool InCouncil = true;
        private static bool _viewHooksEnabled = true, _enabled = true;
        private static readonly Dictionary<IntPtr, MoonAnimator> FrozenAnimators = new();
        private static readonly Dictionary<IntPtr, int> WarmupFrames = new();
        private static bool IsKeepersBossEntity(Frame f, EntityRef e) => TryIdentifyKeepersBoss(f, e, out _);
        private static void ViewError(string stage, Exception e) => throw new Exception(stage, e);
        internal static void Tick(Frame f, HumanoidEnemyView owner) =>
            AfterUpdateCharacterView(owner, null, f, owner.EntityRef, 1f / 60);
        internal static void Unbind(HumanoidEnemyView owner) => BeforeCharacterUnbound(owner);
        internal static void Despawn(HumanoidEnemyView owner) => BeforeHumanoidReturned(owner);
        internal static void Destroy(HumanoidEnemyView owner) => BeforeEntityDestroyed(owner);
    }
}
