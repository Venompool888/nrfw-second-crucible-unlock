using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
namespace HarmonyLib { class Harmony { public Harmony(string id) {} public void UnpatchSelf() {} } }
namespace Il2CppPhoton.Deterministic {
    struct FP { public long RawValue; public static FP FromRaw(long n)=>new(){RawValue=n}; }
    struct FPVector2 { public FP X,Y; } struct FPVector3 { public FP X,Y,Z; }
}
namespace Il2CppMoon.Forsaken {
    enum CurrentInputStyle { Gamepad, KeyboardAndMouse }
    static class RevisedInputActions { public const int Default_Block=2,Default_SpecialAttack=3; }
    class QuantumLocalInputSource { public RevisedInput m_revisedInput=new(); public Input m_input; public int m_menuBuffer; public bool m_cancellingMenu; }
    class RevisedInput { public bool CinematicLock,Block=true;public bool GetButton(int action,bool quantum)=>action==2 && Block; public bool Broken; public CurrentInputStyle Style; public CurrentInputStyle CurrentInputStyleDetected => Broken ? throw new Exception("released") : Style; }
}
namespace Il2CppQuantum {
    enum InputModifier {} struct Input {public bool GameplayInputSent,Attack,Offhand; public InputModifier Modifiers;}
    struct AssetGuid { public long Value; }
    struct Ref { public AssetGuid Id; public static implicit operator Ref(long n) => new(){Id=new(){Value=n}}; }
    struct EntityRef { public ulong Raw; public bool IsValid => Raw!=0; public static implicit operator EntityRef(ulong n)=>new(){Raw=n}; }
    struct IdentityComponent { public int Guid; }
    class MoonQuantumGame { public IntPtr Pointer; }
    class Frame {
        public object InstanceDataStorage=new(); public long RunStart=1;public MoonQuantumGame Game=new(); public Store DynamicAssetDB=new(); public Context Context=new();
        public bool IsVerified=true,Finished; public int Finishes; public EntityRef Item=2; public long Armament=CrucibleUnlock.BowgunInputPolicy.ArmamentGuid;
        public Dictionary<ulong,int> Identities=new(), Caps=new(); public HashSet<ulong> Dead=new();
        public bool Exists(EntityRef e)=>!Dead.Contains(e.Raw); public bool Has<T>(EntityRef e)=>Identities.ContainsKey(e.Raw);
        public T Get<T>(EntityRef e)=>(T)(object)new IdentityComponent{Guid=Identities[e.Raw]};
        public void AddAsset(AssetObject a, AssetGuid g)=>DynamicAssetDB.Assets.Add(g.Value,a);
    }
    class Context { public Store ResourceManager=new(); }
    class Store { public Dictionary<long,AssetObject> Assets=new(); public AssetObject GetAsset(AssetGuid g)=>Assets.GetValueOrDefault(g.Value); public AssetObject FindAsset(AssetGuid g)=>GetAsset(g); }
    class AssetObject { public IntPtr Pointer; public AssetGuid Guid; public string Path; public T TryCast<T>() where T:AssetObject=>this as T; }
    class Entry { public Ref[] Nuggets; public bool RandomizedFromType; public Ref SpecificFloor; public int FloorType; }
    class InfiniteDungeonPlaylist:AssetObject { public List<Entry> Entries=new(); public int PlaylistType; public Ref SpawnPoint; }
    enum InfiniteDungeonFloorType {} class InfiniteDungeonFloorData:AssetObject {public InfiniteDungeonFloorType FloorType;}
    class BoonData:AssetObject {public FP Weight;} class NuggetData:AssetObject {} class WorldSpawnPointData:AssetObject {}
    class InfiniteDungeonHordePlaylistRuleDirectorStrategyData:AssetObject {} class EnemyWaveSpawnerData:AssetObject {}
    struct AssetRefAiCoordinatorData { public AssetGuid Id; } struct AssetRefActionData { public AssetGuid Id; } struct AssetRefPairedActionData { public AssetGuid Id; }
    struct PureId { public PureId(long n){} } struct PureRefNpcInstanceData {public PureId Id;}
    class KeepersBossAiCoordinatorData:AssetObject {public PureRefNpcInstanceData KeeperSwordShield1,KeeperSwordShield2,KeeperGreatSword;public FPVector3 ArenaCenter;public FP ArenaRadius,DashDistFromTarget,SwordShieldGrabOffsetZ;public AssetRefActionData KeepersBlink,GreatSwordDash,SwordShieldDash;public FPVector2 DashCooldown,GreatSwordGrabReleaseWindow;public AssetRefPairedActionData SwordShieldGrab;}
    class BossBattleDirectorStrategyData:AssetObject {public int ZoneGuid;public BossBattleType BossBattleType;public bool CreateAiCoordinator; public AssetRefAiCoordinatorData AiCoordinatorData;}
    enum BossBattleType {} enum BossBattleState {Pending} class BossBattleDirector {public BossBattleState GetBattleState(Frame f)=>default;public static bool IsActiveState(BossBattleState s)=>true;}
    class InitializeContentSystem {} class EndOfFrameSystem {} class QuestAPI {} class InfiniteDungeonDirector {} class InfiniteDungeonBasePlaylistRuleDirector {}
    struct AssetRefGameQuestStepData { public AssetGuid Id; } struct AssetRefInfiniteDungeonPlaylist {public AssetGuid Id;}
    class QuantumConditionQuestStepState {public Ref Step; public int State;public bool Invert;}
    class InfiniteDungeonHordePlaylistRuleDirector {public Ref StrategyData=CrucibleUnlock.FifthTrialPolicy.RuleDirectorStrategyGuid;public bool IsDirectorActive(Frame f)=>true;}
    struct QBoolean {public bool Value;public static implicit operator bool(QBoolean b)=>b.Value;}
    static class InfiniteDungeonAPI {public static EntityRef StateEntity(Frame f)=>1; public static FP GetRunStartTime(Frame f)=>FP.FromRaw(f.RunStart); public static long Source=CrucibleUnlock.FifthTrialPolicy.FifthPlaylistGuid;public static Ref GetSelectedPlaylistKey(Frame f)=>CrucibleUnlock.FifthTrialPolicy.FifthStepGuid;public static bool IsCrucibleRunInProgress(Frame f)=>true;public static Ref GetSourcePlaylist(Frame f)=>Source;public static bool IsCurrentRoomFinished(Frame f)=>f.Finished;public static void FinishCurrentRoom(Frame f){f.Finished=true;f.Finishes++;}}
    static class EquipmentAPI {public static EntityRef GetEquippedOffhand(Frame f, EntityRef e)=>f.Item;}
    enum WeaponClass {} class WeaponStaticData {public WeaponClass Class;}
    class Armament {public AssetGuid Id;} static class ArmamentAPI {public static Armament TryGetRuntimeArmament(Frame f,EntityRef item)=>new(){Id=new(){Value=f.Armament}};}
    static class BoonsAPI {public static int GetMaxBoons(Frame f, EntityRef e)=>f.Caps[e.Raw];public static void SetMaxBoons(Frame f,EntityRef e,int n)=>f.Caps[e.Raw]=n;}
}
namespace CrucibleUnlock {
    static class EnemyRestorationRuntime { public static void BeginSession(){} } static class ThirdTrialStorageBackend {public static void BeginSession(){} }
    static class TrialRepairLog {public static List<string> Records=new(); public static void Write(string s)=>Records.Add(s);public static void Patch(HarmonyLib.Harmony h,Type t,string name,Type[] args,Type patch,string prefix=null,string postfix=null,Type returnType=null) {} }
    static partial class BowgunInputRepair {
        private static long _boundHeroRaw; private static bool _enabled=true; [ThreadStatic] private static bool _suppressHudBlock; private static int _hudLogs,_errors;
        private static void Error(string stage,Exception error){ if (++_errors<=3) TrialRepairLog.Write(stage); }
        private static int _weaponClass=21,_classLogs;
        public static void Class(WeaponStaticData w)=>ApplyWeaponClass(w);
        private static int _callbackSeen,_lastButtonMask,_buttonLogs,_lastRoutedModifiers,_inputLogs;
        public static void Route(Frame f, EntityRef hero) { _boundHeroRaw=(long)hero.Raw; var source=new Il2CppMoon.Forsaken.QuantumLocalInputSource{m_input=new Input{GameplayInputSent=true}}; AfterInput(source,f); }
        public static void Poll(Il2CppMoon.Forsaken.QuantumLocalInputSource source,Frame f)=>AfterInput(source,f);
        public static bool Match(Frame f,EntityRef item,EntityRef hero,bool hand)=>MatchesRoute(f,item,hero,hand);
        public static bool Read(Il2CppMoon.Forsaken.RevisedInput r,int button=2){bool result=true;AfterHudButton(r,button,ref result);return result;}
        public static void Hud(Frame f,EntityRef hero,Action original) {BeforeHudState(f,hero,out bool state);try {original();}finally{AfterHudState(state);} }
    }
}
