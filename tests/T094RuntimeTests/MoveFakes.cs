using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;
namespace Il2CppQuantum
{
    class InitializeContentSystem {} class IAssetSerializer {}
    class Context { internal Resources ResourceManager=new(); internal IAssetSerializer AssetSerializer=new(); }
    class Resources : Dictionary<long, Asset> {internal Asset GetAsset(AssetGuid g)=>GetValueOrDefault(g.Value); private Asset GetValueOrDefault(long k)=>TryGetValue(k,out var v)?v:null;}
    class Asset {internal T TryCast<T>() where T:class =>this as T; internal IntPtr Pointer=(IntPtr)32; internal Container ActionList=new();}
    class Container { internal Il2CppReferenceArray<ActionSelectionGroup> ActionGroups=new(0); }
    class AiControllerData:Asset {} class EnemyWeaponData:Asset {}
}
namespace Il2CppQuantum.AiControl
{
    class ActionSelection {static int next;internal IntPtr Pointer=(IntPtr)(++next);internal AssetRefNpcData Data;}
    class ActionSelectionGroup { internal Il2CppReferenceArray<ActionSelection> Actions=new(0); }
}
namespace BossRematch
{
    class MovePreflight {internal static bool Safe; internal int Skipped; internal MovePreflight(Frame f){} internal bool Allow(long host,long action,EnemyWeaponData weapon=null){if(!Safe)Skipped++;return Safe;} }
    static partial class MoveInjectionRuntime
    {
        internal static void Init(Frame f)=>BeforeContentInit(f);
        private static List<ActionSelection> BuildScratchPool(IAssetSerializer s,AiControllerData c,int n)=>new();
        private static List<ActionSelection> BuildWeaponScratchPool(IAssetSerializer s,EnemyWeaponData w,int n)=>new();
        private static ActionSelection TakeTemplate(List<ActionSelection> list,HashSet<IntPtr> used,int combos)=>new();
        private static bool ConfigureActionSelection(ActionSelection a,string name,long guid,long min,long max,long angle,long cooldown,long weight,long follow){a.Data.Id.Value=guid;return true;}
        private static Il2CppReferenceArray<ActionSelection> AppendActions(Il2CppReferenceArray<ActionSelection> old,params ActionSelection[] additions)=>new(){Items=old.Items.Concat(additions).ToArray()};
        private static void SetGroupActions(Il2CppReferenceArray<ActionSelectionGroup> g,int i,Il2CppReferenceArray<ActionSelection> a)=>g[i].Actions=a;
    }
}
