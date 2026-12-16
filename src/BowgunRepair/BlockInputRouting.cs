using System;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;

namespace BowgunRepair;

// Patch inspected CLR callbacks in our existing 0.9.16 module. Keep all native
// hooks and the tested gamepad path intact; fill only the missing keyboard path.
internal static class BlockInputRouting
{
    private static Func<bool> _coreEnabledGetter, _hudScopeGetter;
    private static Func<long> _heroGetter;
    private static Action<Frame,EntityRef,EntityRef> _publishOffhandRoute;
    private static Action _clearRoute;
    private static Func<int,int> _shotModifiers;
    private static Action<string> _log;
    private static HarmonyLib.Harmony _patches;
    private static bool _enabled;
    private static int _errors, _routes, _onlineInputSkipLogged;
    private static bool _held;

    internal static bool Enabled => _enabled;
    internal static unsafe void Install(Type core, Action<string> log)
    {
        if (sizeof(Input) != 0x110 || sizeof(Button) != 12 || sizeof(EntityRef) != 8 ||
            System.Runtime.InteropServices.Marshal.OffsetOf<Input>(nameof(Input.Attack)).ToInt32() != 0x28 ||
            System.Runtime.InteropServices.Marshal.OffsetOf<Input>(nameof(Input.Offhand)).ToInt32() != 0x94 ||
            System.Runtime.InteropServices.Marshal.OffsetOf<Input>(nameof(Input.Modifiers)).ToInt32() != 0x0c)
            throw new InvalidOperationException("Inspected keyboard input ABI differs");
        var coreEnabled=Field(core,"_enabled",typeof(bool));
        var heroField=Field(core,"_boundHeroRaw",typeof(long));
        _coreEnabledGetter=Expression.Lambda<Func<bool>>(Expression.Field(null,coreEnabled)).Compile();
        _heroGetter=Expression.Lambda<Func<long>>(Expression.Field(null,heroField)).Compile();
        _publishOffhandRoute=Method(core,"PublishOffhandRoute",typeof(void),typeof(Frame),typeof(EntityRef),typeof(EntityRef))
            .CreateDelegate<Action<Frame,EntityRef,EntityRef>>();
        _clearRoute=Method(core,"ClearRoute",typeof(void)).CreateDelegate<Action>();
        var hudScope=Field(core,"_suppressHudBlock",typeof(bool));
        if (!hudScope.IsDefined(typeof(ThreadStaticAttribute),false))
            throw new InvalidOperationException("Expected thread-scoped native HUD read guard");
        _hudScopeGetter=Expression.Lambda<Func<bool>>(Expression.Field(null,hudScope)).Compile();
        var policy=core.Assembly.GetType("CrucibleUnlock.BowgunInputPolicy",true);
        _shotModifiers=Method(policy,"ShotModifiers",typeof(int),typeof(int)).CreateDelegate<Func<int,int>>();
        var input=Method(core,"AfterInput",typeof(void),typeof(QuantumLocalInputSource),typeof(Frame));
        var hud=Method(core,"AfterHudButton",typeof(void),typeof(RevisedInput),typeof(int),typeof(bool).MakeByRefType());
        _log=log;
        _patches=new HarmonyLib.Harmony("NRFW.BowgunRepair.KeyboardBlock");
        try
        {
            _patches.Patch(input,prefix:new HarmonyMethod(typeof(BlockInputRouting),nameof(BeforeInput)) { priority=Priority.First });
            _patches.Patch(hud,prefix:new HarmonyMethod(typeof(BlockInputRouting),nameof(BeforeHudButton)) { priority=Priority.First });
            _enabled=true;
        }
        catch { _enabled=false; _patches.UnpatchSelf(); throw; }
        _log($"INPUT_EXTENSION_INSTALLED version={Nrfw.NrfwPluginVersion.Value}; two CLR callbacks; keyboard native Default_Block; core main-thread hero snapshot; existing gamepad route preserved");
    }

    private static FieldInfo Field(Type type,string name,Type expected)
    {
        var field=type.GetField(name,BindingFlags.Static|BindingFlags.NonPublic);
        if (field==null || field.FieldType!=expected || field.IsInitOnly)
            throw new MissingFieldException(type.FullName,name+" exact writable CLR field");
        return field;
    }
    private static MethodInfo Method(Type type,string name,Type result,params Type[] arguments)
    {
        var method=type.GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic,null,arguments,null);
        if (method==null || method.ReturnType!=result || method.GetMethodBody()==null)
            throw new MissingMethodException(type.FullName,name+" inspected CLR signature");
        return method;
    }
    private static bool CoreEnabled => _coreEnabledGetter();

    private static bool BeforeInput(QuantumLocalInputSource __0,Frame __1)
    {
        if (!_enabled || __0==null || __1==null) return true;
        try
        {
            if (!CoreEnabled) return true;
            var revised=__0.m_revisedInput;
            if (revised==null || revised.CurrentInputStyleDetected!=CurrentInputStyle.KeyboardAndMouse)
            { _held=false; return true; }
            _clearRoute(); // This keyboard sample replaces the previous input, including menu/release.
            bool block=revised.GetButton(RevisedInputActions.Default_Block,true);
            if (!block) { _held=false; return false; }
            var input=__0.m_input;
            bool gameplay=input.GameplayInputSent && !revised.CinematicLock &&
                !__0.m_cancellingMenu && __0.m_menuBuffer<=0;
            if (!gameplay) { _held=false; return false; }
            var hero=new EntityRef { Raw=unchecked((ulong)_heroGetter()) };
            if (!hero.IsValid) { _held=false; return false; }
            bool? offline=__1.Game?.IsOffline;
            if (offline==false && Volatile.Read(ref _onlineInputSkipLogged)!=0)
            { _held=false; return false; }
            // UpdateLocalHero publishes this value on the main thread and
            // clears it when unbound. This callback can run on Quantum's input
            // thread: never enter ViewFrame/PlayerViewsAPI here. Equipment and
            // armament must come from this callback's simulation frame.
            var item=EquipmentAPI.GetEquippedOffhand(__1,hero);
            var armament=item.IsValid ? ArmamentAPI.TryGetRuntimeArmament(__1,item) : null;
            long armamentId=armament?.Id.Value ?? 0;
            if (!BlockInputPolicy.ShouldRoute(armamentId,gameplay,item.IsValid,block,ControlStyle.KeyboardMouse,offline))
            {
                _held=false;
                if (offline==false && armamentId==RepairPolicy.Armament && Interlocked.Exchange(ref _onlineInputSkipLogged,1)==0)
                    _log("[bowgun-lb] ONLINE_SKIP_INPUT: keeping native keyboard block");
                return false; // Skip only the core CLR postfix, not native input polling.
            }
            // Match the baseline's held bool -> native Button representation.
            // No synthetic key polling or extra key down/up events.
            input.Offhand=true;
            input.Attack=true;
            input.Modifiers=(InputModifier)_shotModifiers((int)input.Modifiers);
            __0.m_input=input;
            _publishOffhandRoute(__1,hero,item);
            if (!_held && ++_routes<=24)
                _log("INPUT_ROUTED style=KeyboardAndMouse; action=Default_Block; hero="+hero.Raw+"; item="+item.Raw+"; modifiers="+input.Modifiers);
            _held=true;
            return false; // The old callback only handles gamepad, already skipped here.
        }
        catch (Exception e) { Error("keyboard routing",e); return true; }
    }

    private static bool BeforeHudButton(RevisedInput __0,int __1,ref bool __2)
    {
        if (!_enabled || !__2 || __1!=RevisedInputActions.Default_Block || __0==null) return true;
        try
        {
            if (!_hudScopeGetter() || !CoreEnabled || __0.CurrentInputStyleDetected!=CurrentInputStyle.KeyboardAndMouse) return true;
            if (!BlockInputPolicy.ShouldHideHudBlock(true,true,true,ControlStyle.KeyboardMouse)) return true;
            __2=false;
            return false;
        }
        catch (Exception e) { Error("keyboard HUD scope",e); return true; }
    }
    private static void Error(string stage,Exception error)
    {
        if (++_errors<=3) _log("INPUT_EXTENSION_ERROR stage="+stage+"; "+error);
        if (_errors>=3 && _enabled)
        { _enabled=false; _held=false; _log("INPUT_EXTENSION_DISABLED; original controller input and audio callbacks remain active"); }
    }
    internal static void Shutdown() { _enabled=false; _held=false; _patches?.UnpatchSelf(); }
}
