using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace PvpArena;
public sealed partial class PvpArenaMod : MelonLoader.MelonMod
{
    static int polls;
    static bool f10;
    static bool IsKeyDown(int vk) { polls++; return vk==PvpArenaPolicy.VkControl || (vk==PvpArenaPolicy.VkF10 && f10); }
    static void FlushLogs() { }
    static void DrawOverlay() { }
    private sealed class Pref<T> {public T Value;}
    private static Pref<bool> PrefDuelOverrideEnabled=new(){Value=true}, PrefArenaOverrideEnabled=new(){Value=true}, PrefFfaEnabled=new(), PrefFfaEnablePvpFlag=new(), PrefFfaEnableFriendlyFireFlag=new(), PrefFfaAllowGallowsZone=new(), PrefUnlockArenaMasterArmor=new(), PrefOnlyRequireOneReadyRematch=new(),PrefBypassMatchmakingCheck=new(),PrefArenaTeamDeathmatch=new(),PrefDuelsEnabled=new(),PrefAutoAcceptDuels=new(),PrefDuelHudDiagnostics=new();
    private static Pref<float> PrefNpcSummonDistance=new(),PrefDuelRadius=new(),PrefCountdownDuration=new(),PrefDuelParryCooldown=new(),PrefPvpDamageScalar=new(),PrefArenaFirstRoundSeconds=new(),PrefArenaSubsequentRoundSeconds=new(),PrefArenaRestartSeconds=new(),PrefArenaEndSeconds=new(),PrefArenaAutoLeaveSeconds=new();
    private static Pref<string> PrefArmorVendorTarget=new(),PrefDuelModePreset=new();
    private static Pref<int> PrefStartingFocusValue=new(),PrefArenaRoundWinsNeeded=new(),PrefArenaMinPlayers=new();
    private static bool _enabled=true;
    internal static bool IsModEnabled=>_enabled;
    internal static void DrawHubContentInternal(float w,bool isEmbedded)=>throw new NotSupportedException();
    private static T FindAsset<T>(Frame f,long guid) where T:AssetObject=> (f.DynamicAssetDB.GetValueOrDefault(guid) ?? f.Context.ResourceManager.GetValueOrDefault(guid)) as T;
    private static FP SecondsToFp(float seconds)=>new(){RawValue=(long)Math.Round(seconds*65536.0)};
    private static float FpToFloat(FP fp)=>fp.RawValue/65536f;
    private static readonly List<string> Logs=new();
    private static void Write(string s)=>Logs.Add(s);
    static int passed;
    static void Check(bool ok,string scenario){if(!ok)throw new Exception("FAIL: "+scenario);Console.WriteLine("PASS: "+scenario);passed++;}
    public static unsafe void Main()
    {
        var systems = new Il2CppReferenceArray<SystemBase>(1);
        var f=new Frame(); f.Exists.Add(f.Hero);
        GameData data=default; TransformComponent transform=default; f.Data=&data; f.Transform=&transform;
        var db=f.Context.ResourceManager;
        var tableA=new RewardVendorTableData(); var tableB=new RewardVendorTableData();
        var item=new HeroItemData {CanBeSold=true};
        db[PvpArenaPolicy.ArenaMasterBodyArmorGuid]=item;
        db[PvpArenaPolicy.SacramentArmorerStockTableGuids[0]]=tableA; db[PvpArenaPolicy.EleanorStockTableGuids[0]]=tableB;
        db[PvpArenaPolicy.UnconditionalStockTemplateTableGuid]=new VendorTableData {Items=new(new[]{new VendorTableData.VendorTableItem{Conditions=new()}})};
        db[PvpArenaPolicy.NpcArenaMasterSacramentGuid]=new NpcData();
        var duel=new DuelArenaDirectorStrategyData {DuelRadius=new(){RawValue=13}};
        db[PvpArenaPolicy.DuelArenaDirectorStrategyGuid]=duel;
        var vendor=new VendorInventoryRestockDirector(); f._DirectorSystem_k__BackingField.Directors.Add(new(){Value=vendor});
        var timing=f.SimulationConfig.Arena; timing.TimeToStartFirstRound.RawValue=17;
        AfterCreateSystems(ref systems);
        f.FaultGlobals=true;
        for(int i=0;i<1800;i++)
        {
            if(i==900) { RequestVendorRestock(); AfterCreateSystems(ref systems); f.FaultGlobals=false; }
            AfterEndOfFrame(f);
            if(i==29) Check(FfaTick.Disabled && !ArenaTick.Disabled && !DuelTick.Disabled,"30 consecutive FFA failures isolate only FFA");
            if(i==899) Check(f.GlobalsReads==30 && DuelAPI.Reads==30 && timing.TimeToStartFirstRound.RawValue!=17,"healthy arena and duel continue through 900 frames");
        }
        Check(Logs.Count(s=>s.Contains("ffa ERROR"))==1 && Logs.Any(s=>s.Contains("at Il2CppQuantum.Frame.get_GameComponent")) && Logs.Count(s=>s.Contains("DISABLED ffa") && s.Contains("suppressed 28"))==1,"one full getter stack, 28 suppressions and one trip");
        Check(!FfaTick.Disabled && f.GlobalsReads==930 && DuelAPI.Reads==60 && Logs.Count<40,"next session recovers; bounded logs across 1800 frames");
        Check(vendor.Count==0 && Logs.Any(s=>s.Contains("rejected restock")),"session switch rejects action despite reused frame and hero");
        RequestVendorRestock(); f.Hero++; AfterEndOfFrame(f); Check(vendor.Count==0,"changed hero rejected"); f.Exists.Add(f.Hero);
        foreach(var reason in new[]{"unverified","online","null game","throw game","throw verified","throw hero"})
        {
            RequestVendorRestock(); RequestStartLocalArenaMatch(); ExcavationHubBridge.TryExecuteAction("summon_arena_master",null);
            var game=f.Instance;
            f.Verified=reason!="unverified"; game.IsOffline=reason!="online"; f.Instance=reason=="null game"?null:game;
            f.FaultGame=reason=="throw game"; f.FaultVerified=reason=="throw verified"; f.FaultHero=reason=="throw hero";
            AfterEndOfFrame(f);
            f.Instance=game; game.IsOffline=f.Verified=true; f.FaultGame=f.FaultVerified=f.FaultHero=false;
            AfterEndOfFrame(f); Check(vendor.Count==0 && f.Spawns==0 && f.Starts==0,reason+" drops all local actions, no replay");
        }
        RequestSummonArenaMasterNpc();RequestDespawnArenaMasterNpc(); RequestStartLocalArenaMatch();RequestAbortLocalArenaMatch();AfterEndOfFrame(f);AfterEndOfFrame(f);
        Check(f.Spawns==0 && f.Starts==0,"cancel before consume does not resurrect");
        RequestDespawnArenaMasterNpc();RequestSummonArenaMasterNpc();AfterEndOfFrame(f);RequestSummonArenaMasterNpc();AfterEndOfFrame(f);
        Check(f.Spawns==1 && f.Exists.Contains(101),"opposite order summons once; repeated summon idempotent");
        RequestDespawnArenaMasterNpc();RequestVendorRestock();AfterEndOfFrame(f);Check(!f.Exists.Contains(101) && vendor.Count==1,"clear and restock independently applied");
        var foreign=new MatchmakingPVPDirectorStrategyData();f.DynamicAssetDB[PvpArenaPolicy.LocalTestMatchmakingStrategyGuid]=foreign;
        RequestStartLocalArenaMatch();AfterEndOfFrame(f);Check(f.Starts==0 && !foreign.HealOnRoundStart,"same-type foreign GUID never reused");
        f.DynamicAssetDB.Clear();RequestAbortLocalArenaMatch();RequestStartLocalArenaMatch();AfterEndOfFrame(f);RequestStartLocalArenaMatch();AfterEndOfFrame(f);
        Check(f.Starts==1 && LocalTestMatchIndex>=0,"last start wins; no duplicate active match");
        UpdateArmorVendorSettings(true,ArenaVendorTarget.Armorer,2);AfterEndOfFrame(f);
        Check(tableA.Items.Length==1 && tableB.Items.Length==0 && tableA.Items[0].Item.ItemData.Id.Value==PvpArenaPolicy.ArenaMasterBodyArmorGuid,"only resolved piece stocked at A");
        var other=new VendorTableData.VendorTableItem(); tableA.Items=new(new[]{tableA.Items[0],other});
        UpdateArmorVendorSettings(true,ArenaVendorTarget.Eleanor,3);AfterEndOfFrame(f);
        Check(tableA.Items.Length==1 && tableA.Items[0]==other && tableB.Items.Length==1,"A to B removes only our rows");
        UpdateArmorVendorSettings(false,ArenaVendorTarget.Both,3);AfterEndOfFrame(f);
        Check(tableB.Items.Length==0 && !item.ThomasApproved && !item.CanBeDropped && item.CanBeSold && item.BaseItemValue==0,"off restores item deltas without touching inventories");
        // Pause a real config write while the UI submits reset. A finally clearing a shared dirty bit loses this click.
        using var gate = new Barrier(2);
        var ui = Task.Run(() => { gate.SignalAndWait(); RequestDuelResetToVanilla(); gate.SignalAndWait(); });
        duel.OnRadiusWrite = () => { gate.SignalAndWait(); gate.SignalAndWait(); };
        UpdateDuelConfig(new(true,false,33,5,2,68,DuelModePreset.OneVOne,2));
        AfterEndOfFrame(f);ui.Wait();
        Check(duel.DuelRadius.RawValue==33*65536 && !duel.AutoAcceptDuels && duel.StartingFocusValue==68,"complete old config in in-flight write");
        AfterEndOfFrame(f); Check(duel.DuelRadius.RawValue==13 && !_duelOverrideEnabled,"racing reset survives and restores exact baseline next frame");
        DuelOverrideEnabled=true; AfterEndOfFrame(f);
        RequestArenaResetToVanilla();AfterEndOfFrame(f);Check(timing.TimeToStartFirstRound.RawValue==17,"arena reset restores unclamped baseline");
        ArenaOverrideEnabled=true; AfterEndOfFrame(f);
        db[PvpArenaPolicy.SacramentGallowsFfaZoneStrategyGuid]=new FreeForAllPVPDirectorStrategyData();
        SetFfaSettings(true,false,false,true);RequestManualFfaEngage(true);RequestManualFfaEngage(false);AfterEndOfFrame(f);
        Check(!FfaManualEngaged,"FFA last exit wins");
        RequestManualFfaEngage(false);RequestManualFfaEngage(true);AfterEndOfFrame(f);
        Check(FfaManualEngaged,"FFA last enter wins");
        f.Hero=0;AfterEndOfFrame(f);Check(!FfaManualEngaged,"unbinding releases original engagement, not replacement character");
        f.Hero=12;AfterEndOfFrame(f);SetFfaSettings(true,true,true,true);RequestSummonArenaMasterNpc();AfterEndOfFrame(f);
        Check((int)data.Flags==5 && SpawnedArenaMasterEntityRaw!=0,"teardown fixture has owned flags and NPC");
        f.Instance.Session.FrameVerified=f;
        BeforeGameDestroy(f.Instance);
        Check((int)data.Flags==0 && !f.Exists.Contains(102),"destroy uses current verified frame to restore flags and clear NPC");
        Check(duel.DuelRadius.RawValue==13 && timing.TimeToStartFirstRound.RawValue==17 && _owner.Hero==0 && LocalTestMatchIndex==-1,"destroy restores exact unclamped FP baselines and drops session state");
        AfterCreateSystems(ref systems); f.FaultVerified=true;int reads=f.VerifiedReads;
        for(int i=0;i<1800;i++)AfterEndOfFrame(f);
        Check(f.VerifiedReads==reads+30 && Logs.Count(s=>s.Contains("DISABLED AfterEndOfFrame"))==1,"frame gate getter trips once in 1800 bad frames");
        AfterCreateSystems(ref systems);f.FaultVerified=false;AfterEndOfFrame(f);
        Check(_verifiedFrames==1 && _owner.Hero==f.Hero,"successful create re-arms frame gate");
        var mod=new PvpArenaMod(); ExcavationHubBridge.HubControlled=true; f10=true; mod.OnUpdate();
        Check(polls==0 && !_overlayVisible,"docked OnUpdate does not poll keyboard");
        ExcavationHubBridge.HubControlled=false;mod.OnUpdate();mod.OnUpdate();Check(!_overlayVisible,"undock with held chord does not toggle");
        f10=false;mod.OnUpdate();f10=true;mod.OnUpdate();mod.OnUpdate();Check(_overlayVisible,"standalone Ctrl+F10 toggles once");
        Console.WriteLine($"PvpArenaRuntimeTests scenarios={passed}, passed={passed}");
    }
}
