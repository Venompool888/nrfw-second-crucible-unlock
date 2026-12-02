using Il2CppPhoton.Deterministic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppInterop.Runtime.InteropTypes;

namespace Il2CppInterop.Runtime.InteropTypes
{
    public class Il2CppObjectBase { static long serial; public IntPtr Pointer { get; } = new(++serial); public T TryCast<T>() where T:class => this as T; }
}
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppReferenceArray<T> { readonly T[] items; public Il2CppReferenceArray(int n) { items=new T[n]; } public Il2CppReferenceArray(T[] a){items=a;} public int Length=>items.Length; public T this[int i] {get=>items[i];set=>items[i]=value;} }
}
namespace Il2CppPhoton.Deterministic { public struct FP { public long RawValue; } public struct FPVector3 {public FP X,Y,Z;} }
namespace Il2CppMoon.Forsaken { public class DuelUIHUD {public int OpponentPortraitSlotCount=>0; public void SetTwoVTwoUiActive(bool b){} } public class MatchmakingArenaResultsScreen {public bool AllowRematch;} }
namespace MelonLoader { public class MelonMod { public virtual void OnUpdate(){} public virtual void OnGUI(){} } }
namespace UnityEngine { public static class Application { public static bool isFocused=true; } public static class GUILayout {public static void Label(string s){} } }
namespace Il2CppQuantum
{
    public class SystemBase {} public class MoonQuantumGame {public bool IsOffline=true;public GameSession Session=new();} public class GameSession {public Il2CppObjectBase FrameVerified;}
    public struct EntityRef { public ulong Raw; public bool IsValid=>Raw!=0; }
    public struct AssetGuid {public long Value;} public struct AssetRefHeroItemData {public AssetGuid Id;} public struct AssetRefNpcData {public AssetGuid Id;}
    public struct AssetRefMatchmakingPVPDirectorStrategyData {public AssetGuid Id;} public struct AssetRefFreeForAllPVPDirectorStrategyData {public AssetGuid Id;}
    public class AssetObject:Il2CppObjectBase {public AssetGuid Guid;} public class Assets:Dictionary<long,AssetObject> { public AssetObject FindAsset(AssetGuid g)=>this.GetValueOrDefault(g.Value); public AssetObject GetAsset(AssetGuid g)=>FindAsset(g); }
    public class Context {public Assets ResourceManager=new();}
    public enum MoonGameFlags {None=0} public struct GameData { public MoonGameFlags Flags; }
    public struct TransformComponent { public FPVector3 RawPosition,Forward; public FP Rotation; }
    public unsafe class Frame:Il2CppObjectBase
    {
        public bool Verified=true, FaultVerified, FaultGame, FaultGlobals, FaultHero;
        public int VerifiedReads, GlobalsReads; public ulong Hero=12;
        public bool IsVerified {get { VerifiedReads++; return FaultVerified ? throw new InvalidOperationException("verified fault") : Verified; }}
        public MoonQuantumGame Instance=new(); public MoonQuantumGame Game=>FaultGame ? throw new Exception("game fault") : Instance;
        public EntityRef GetPlayerHero(int _) => FaultHero ? throw new Exception("hero fault") : new(){Raw=Hero};
        public GameData* Data; public GameData* _globals {get {GlobalsReads++; return FaultGlobals ? throw new NullReferenceException("globals fault") : Data;}} public GameData* GameComponent=>Data;
        public TransformComponent* Transform; public bool Has(EntityRef e,int i)=>e.IsValid; public void* GetPointer(EntityRef e,int i)=>Transform;
        public Context Context=new(); public Assets DynamicAssetDB=new(); public SimulationConfig _simulationConfig=new(); public DirectorSystem _DirectorSystem_k__BackingField=new();
        public void AddAsset(AssetObject a, AssetGuid g) { a.Guid=g; DynamicAssetDB.Add(g.Value,a); }
        public HashSet<ulong> Exists=new(); public int Spawns, Starts;
    }
    public static class ComponentTypeId {public static int GetComponentIndex(string _)=>1;}
    public static class EntityRefExtensions { public static bool Exists(EntityRef e,Frame f)=>f.Exists.Contains(e.Raw); public static void Destroy(EntityRef e,Frame f)=>f.Exists.Remove(e.Raw); }
    public static class StreamingAPI {public static EntityRef FindScopeEntityForChunkContainingEntity(Frame f, EntityRef e)=>e;} public static class IntegrationAPI {public static EntityRef GetRootIntegrationGroup(Frame f)=>default;}
    public enum EnemyDifficulty {Normal} public class NpcData:AssetObject {}
    public static class SpawningAPI {public static EntityRef SpawnEntity(Frame f, AssetRefNpcData a, FPVector3 v, FP r,EntityRef s,EnemyDifficulty d){ulong raw=(ulong)++f.Spawns+100;f.Exists.Add(raw);return new(){Raw=raw};}}
    public struct RuntimeCharacterReference {public int Index; public bool IsValid=>Index!=0;}
    public struct CharacterMask {public bool HasAny()=>true;public int Count()=>1;public static CharacterMask operator +(CharacterMask c,RuntimeCharacterReference r)=>c;}
    public static class RuntimeCharacterDataAPI { public static CharacterMask FindAllActiveCharacters(Frame f)=>default; public static bool TryGetCharacterRef(Frame f,EntityRef e,out RuntimeCharacterReference r){r=new(){Index=(int)e.Raw};return f.Exists.Contains(e.Raw);} }
    public class FreeForAllPVPDirectorStrategyData:AssetObject {}
    public class FreeForAllPVPDirector {public AssetRefFreeForAllPVPDirectorStrategyData StrategyData; public FreeForAllPVPDirector(AssetRefFreeForAllPVPDirectorStrategyData s){StrategyData=s;} public void OnCharacterEngaged(Frame f,RuntimeCharacterReference r){} public void OnCharacterDisengaged(Frame f,RuntimeCharacterReference r){} }
    public enum DuelEndReason {None} public class DuelPlayerCommand {public int CommandType; public EntityRef TargetPlayer;} public class DuelArenaDirector {public int GetActiveDuelCount(Frame f)=>0;}
    public static class DuelAPI {public static int Reads; public static int GetActiveDuelCount(Frame f)=>++Reads;public static bool AreDuelsEnabled(Frame f)=>true;}
    public class DuelArenaDirectorStrategyData:AssetObject {public bool DuelsEnabled,AutoAcceptDuels;private FP radius; public Action OnRadiusWrite; public FP DuelRadius {get=>radius;set {radius=value;var hook=OnRadiusWrite;OnRadiusWrite=null;hook?.Invoke();}} public FP CountdownDuration,DuelParryCooldown;public int StartingFocusValue;}
    public class SimulationConfig {public ArenaConfig Arena=new();public class ArenaConfig {public FP TimeToStartFirstRound,TimeToStartSubsequentRound,TimeToStartRestart,TimeToStartEnd,TimeToAutoLeave;public int[] TeamsData;} }
    public class ConditionCollection:Il2CppObjectBase {public Il2CppReferenceArray<AssetObject> WorldEvents,Quests,QuestSteps,Activities,Boons,HasItems,HasModifiers,TimesOfDay;public GoldCondition HasGold;} public class GoldCondition {public int Gold;}
    public class VendorTableData:AssetObject {public Il2CppReferenceArray<VendorTableItem> Items;public class VendorTableItem:Il2CppObjectBase {public PersistentItemInstance Item;public ConditionCollection Conditions;} }
    public class RewardVendorTableData:VendorTableData {} public class HeroItemData:AssetObject {public bool ThomasApproved,CanBeSold,CanBeDropped;public int BaseItemValue;}
    public enum ItemRarity {White} public class PersistentItemInstance {public AssetRefHeroItemData ItemData;public ItemRarity Rarity;public int Level,CreationLevel,Seed;public PersistentStackData Stack;public PersistentDurabilityData Durability;}
    public struct PersistentStackData {public int Count;} public struct PersistentDurabilityData {public int Durability;}
    public class DirectorSystem {public List<DirectorRef> Directors=new();} public class DirectorRef { public Il2CppObjectBase Value;public Il2CppObjectBase Get(Frame f)=>Value;} public class VendorInventoryRestockDirector:Il2CppObjectBase {public int Count;public void TryRestockVendor(Frame f)=>Count++;}
    public class MatchmakingPVPDirectorStrategyData:AssetObject {public ArenaMapData MapData;public ArenaSetupData SetupData;public bool BypassMatchmakingCheck,OnlyRequireOneReadyRematch,HealOnRoundStart,RestoreFocusOnRoundStart,RespawnOnRoundStart;public int MinPlayersRequiredForMatch,RoundWinsNeededForVictory;public FP TimeForMatchStart,TimeForRoundStart,TimeForRoundEnd,TimeForMatchEnd,TimeForMatchAbort;}
    public enum ArenaType {TeamDeathmatch,Deathmatch} public class ArenaMapData {public int MaxTeams;} public class ArenaSetupData {public string CreatingPlayerName;public ArenaType Type;}
    public class MatchmakingPVPDirector {public AssetRefMatchmakingPVPDirectorStrategyData MatchmakingStrategy; public MatchmakingPVPDirector(AssetRefMatchmakingPVPDirectorStrategyData s){MatchmakingStrategy=s;} bool active;public bool HasActiveMatch(Frame f)=>active;public void Update(Frame f){}public void InitializeState(Frame f){}public int StartMatch(Frame f,CharacterMask m){active=true;return ++f.Starts;}public void AbortMatch(Frame f,int i){active=false;} }
}
