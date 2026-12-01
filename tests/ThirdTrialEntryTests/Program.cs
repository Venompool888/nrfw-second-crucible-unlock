using System;
using System.Collections.Generic;
using System.Reflection;
using CrucibleUnlock;
using Il2CppQuantum;

namespace HarmonyLib
{
    class Harmony
    {
        internal string Id;
        internal static int Removed;
        internal Harmony(string id) { Id=id; }
        internal void UnpatchSelf() { ++Removed; }
    }
}
namespace Il2CppQuantum
{
    class Frame { public bool IsVerified; public long Selected; public bool AssetsReady; public int Number; }
    struct AssetGuid { public long Value; }
    struct AssetRefGameQuestStepData { public AssetGuid Id; }
    class InfiniteDungeonPlaylist { public AssetGuid Guid; public int PlaylistType; }
    static class QuestAPI { public static bool IsQuestStepComplete(Frame f,AssetRefGameQuestStepData s)=>false; }
    class QuantumConditionQuestStepState
    { public AssetRefGameQuestStepData Step; public int State; public bool Invert; public bool ConditionPassedInternal(Frame f,EntityRef e)=>false; }
    struct EntityRef { }
    class InfiniteDungeonDirector { public InfiniteDungeonPlaylist SelectNextPlaylist(Frame f)=>null; }
    static class InfiniteDungeonAPI { public static AssetRefGameQuestStepData GetSelectedPlaylistKey(Frame f)=>new AssetRefGameQuestStepData { Id=new AssetGuid { Value=f.Selected } }; }
}
namespace CrucibleUnlock
{
    static class TrialRepairLog
    {
        internal static readonly List<string> Messages=new List<string>();
        internal static void Write(string message) { Messages.Add(message); }
        internal static int Patched,FailAt;
        public static void Patch(HarmonyLib.Harmony h,Type type,string name,Type[] args,Type patchType,string prefix=null,string postfix=null,Type returnType=null)
        {
            var method=type.GetMethod(name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance,null,args,null);
            if(method==null||method.ReturnType!=returnType) throw new Exception("signature");
            if(++Patched==FailAt) throw new Exception("patch registration failed");
        }
    }
}
static class Program
{
    static int checks,errors;
    static readonly List<string> ErrorText=new List<string>();
    static bool views,viewsThrow;
    static InfiniteDungeonPlaylist own;
    static void Check(bool value,string why) { ++checks; if(!value) throw new Exception(why); }
    static object Invoke(Type type,string name,params object[] args)=>type.GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args);
    static InfiniteDungeonPlaylist Playlist(long guid,int type=1)=>new InfiniteDungeonPlaylist { Guid=new AssetGuid { Value=guid },PlaylistType=type };
    static AssetRefGameQuestStepData Step(long guid)=>new AssetRefGameQuestStepData { Id=new AssetGuid { Value=guid } };
    static void Install()
    {
        ThirdTrialEntry.Install(f=>f.AssetsReady?own:null,()=>{ if(viewsThrow) throw new InvalidOperationException("view state"); return views; },
            _=>{},e=>{ ++errors; ErrorText.Add(e); });
    }
    static bool Read(Type type,Frame f,long step,out bool result)
    {
        object[] args={f,Step(step),false};
        bool original=(bool)Invoke(type,"QuestPrefix",args); result=(bool)args[2]; return original;
    }
    static bool Read(Frame f,long step,out bool result)=>Read(typeof(ThirdTrialEntry),f,step,out result);
    static InfiniteDungeonPlaylist Select(Type type,Frame f,InfiniteDungeonPlaylist before)
    { object[] args={f,before}; Invoke(type,"AfterSelectNextPlaylist",args); return (InfiniteDungeonPlaylist)args[1]; }
    static InfiniteDungeonPlaylist Select(Frame f,InfiniteDungeonPlaylist before)=>Select(typeof(ThirdTrialEntry),f,before);
    static int Count(string text)=>TrialRepairLog.Messages.FindAll(x=>x.Contains(text)).Count;
    static void Main()
    {
        own=Playlist(ThirdTrialEntry.PrivatePlaylistGuid); views=true;
        var verified=new Frame { IsVerified=true,Selected=ThirdTrialEntry.TargetStepGuid,AssetsReady=true,Number=100 };
        var predicted=new Frame { IsVerified=false,Selected=ThirdTrialEntry.TargetStepGuid,AssetsReady=true,Number=103 };
        var original=Playlist(ThirdTrialEntry.OriginalPlaylistGuid,3);
        Install(); Check(TrialRepairLog.Patched==3,"three precise hooks");
        Check(!Read(verified,ThirdTrialEntry.TargetStepGuid,out var result)&&result,"third verified read override");
        Check(!Read(predicted,ThirdTrialEntry.TargetStepGuid,out result)&&result,"prediction same readiness");
        Check(Read(verified,346285554720904463L,out result)&&!result,"second original read untouched");
        Check(Read(verified,0,out result),"foreign quest untouched");
        Check(ReferenceEquals(Select(predicted,original),own),"prediction remaps own source");
        Check(Count("SOURCE REMAPPED")==0,"predicted remap is not logged (logs follow verified frames)");
        Check(ReferenceEquals(Select(verified,original),own),"verified remaps own source");
        Check(ReferenceEquals(Select(verified,original),own)&&Count("SOURCE REMAPPED")==1&&Count("frame=100")==1,"verified remap diagnostic once with frame number");
        verified.Selected=346285554720904463L;
        Check(ReferenceEquals(Select(verified,original),original),"selected second protected");
        verified.Selected=ThirdTrialEntry.TargetStepGuid;
        var foreign=Playlist(123);
        Check(ReferenceEquals(Select(verified,foreign),foreign),"other mod source protected");
        Check(Select(verified,null)==null,"absent original not invented");

        // T-043: Unity view readiness is never a simulation input.
        views=false;
        Check(!Read(verified,ThirdTrialEntry.TargetStepGuid,out result)&&result,"views not ready: verified completion read unchanged");
        Check(!Read(predicted,ThirdTrialEntry.TargetStepGuid,out result)&&result,"views not ready: predicted completion read unchanged");
        Check(ReferenceEquals(Select(verified,original),own)&&ReferenceEquals(Select(predicted,original),own),"views not ready: remap unchanged");
        Check(!ThirdTrialEntry.CurrentViewsReady,"views flag still exposed to view code");
        viewsThrow=true;
        Check(!ThirdTrialEntry.CurrentViewsReady&&ThirdTrialEntry.Enabled,"view-state exception never seals the simulation route");
        Check(!Read(verified,ThirdTrialEntry.TargetStepGuid,out result)&&result,"view-state exception does not change simulation reads");
        viewsThrow=false; views=true;
        Check(ThirdTrialEntry.CurrentViewsReady,"views flag recovers");

        // Not ready (Absent/Foreign from the runtime): fail closed, never the vanilla source.
        verified.AssetsReady=false;
        Check(!Read(verified,ThirdTrialEntry.TargetStepGuid,out result)&&!result,"Frame content not ready: completion reads false");
        Check(Select(verified,original)==null,"Frame content not ready: stripped Horde blocked");
        Check(!Read(predicted,ThirdTrialEntry.TargetStepGuid,out result),"ready other Frame cannot make unavailable Frame ready");
        Check(ThirdTrialEntry.Enabled,"not ready is not an error");
        verified.AssetsReady=true;
        for(int state=0;state<=2;state++) foreach(bool invert in new[]{false,true})
        {
            var condition=new QuantumConditionQuestStepState { Step=Step(ThirdTrialEntry.TargetStepGuid),State=state,Invert=invert };
            object[] args={condition,verified,false};
            bool runOriginal=(bool)Invoke(typeof(ThirdTrialEntry),"ConditionPrefix",args);
            Check(state==2 ? !runOriginal&&(bool)args[2]==!invert : runOriginal,"exact completion state scope/invert semantics");
        }

        // T-043 review: no latch. An error fails closed for that call only, on predicted and
        // verified frames alike; the next call answers from the Frame again. A peer that saw
        // the error therefore answers like a late joiner that never simulated that frame.
        own=Playlist(123);
        Check(Select(predicted,original)==null&&ThirdTrialEntry.Enabled,"predicted invalid readiness blocks this call without latching");
        Check(!Read(predicted,ThirdTrialEntry.TargetStepGuid,out result)&&!result&&ThirdTrialEntry.Enabled,"predicted error read false, still enabled");
        ThirdTrialEntry.Flush(); Check(errors==0,"predicted error is not logged or latched");
        own=Playlist(ThirdTrialEntry.PrivatePlaylistGuid);
        Check(!Read(predicted,ThirdTrialEntry.TargetStepGuid,out result)&&result,"next predicted call answers from content again");
        own=Playlist(123);
        Check(Select(verified,original)==null&&ThirdTrialEntry.Enabled,"verified invalid readiness blocks the stripped source for this call, no seal");
        var invertedFalse=new QuantumConditionQuestStepState { Step=Step(ThirdTrialEntry.TargetStepGuid),State=2,Invert=true };
        object[] inverted={invertedFalse,verified,false};
        Check(!(bool)Invoke(typeof(ThirdTrialEntry),"ConditionPrefix",inverted)&&(bool)inverted[2]&&ThirdTrialEntry.Enabled,"verified error keeps an inverted condition true, no seal");
        own=Playlist(ThirdTrialEntry.PrivatePlaylistGuid);
        var nextVerified=new Frame { IsVerified=true,Selected=ThirdTrialEntry.TargetStepGuid,AssetsReady=true,Number=101 };
        Check(!Read(nextVerified,ThirdTrialEntry.TargetStepGuid,out result)&&result&&ReferenceEquals(Select(nextVerified,original),own),
            "next verified frame answers from content again (same as a late joiner)");
        Check(errors==0,"simulation deferred error logging"); ThirdTrialEntry.Flush();
        Check(errors==2&&ErrorText[0].Contains("VERIFIED frame 100")&&ErrorText[0].Contains("no seal")&&ErrorText[0].Contains("MAY DESYNC"),
            "loader flush reports each verified error with frame, no-seal and desync risk");
        own=Playlist(123);
        for(int i=0;i<TrialErrorPolicy.MaxVerifiedReports+10;i++) Read(new Frame { IsVerified=true,Selected=ThirdTrialEntry.TargetStepGuid,AssetsReady=true,Number=300+i },ThirdTrialEntry.TargetStepGuid,out result);
        for(int i=0;i<20;i++) ThirdTrialEntry.Flush();
        Check(errors==TrialErrorPolicy.MaxVerifiedReports&&ThirdTrialEntry.Enabled,"verified error reports are bounded and never seal");
        own=Playlist(ThirdTrialEntry.PrivatePlaylistGuid);
        ThirdTrialEntry.Dispose(); Check(HarmonyLib.Harmony.Removed==1,"unpatch own owner");
        own=Playlist(ThirdTrialEntry.PrivatePlaylistGuid,3); Install();
        Check(!Read(predicted,ThirdTrialEntry.TargetStepGuid,out result)&&!result&&ThirdTrialEntry.Enabled,"wrong type on predicted frame: fail closed, no seal");
        Check(!Read(verified,ThirdTrialEntry.TargetStepGuid,out result)&&!result&&ThirdTrialEntry.Enabled,"wrong type on verified frame: fail closed, no seal");
        own=Playlist(ThirdTrialEntry.PrivatePlaylistGuid);
        Check(!Read(verified,ThirdTrialEntry.TargetStepGuid,out result)&&result,"after a wrong-type error the content answer returns");
        ThirdTrialEntry.Dispose(); own=Playlist(ThirdTrialEntry.PrivatePlaylistGuid); Install();
        ThirdTrialEntry.StopWithoutUnityReads();
        Check(!ThirdTrialEntry.CurrentViewsReady&&Read(verified,ThirdTrialEntry.TargetStepGuid,out result),"shutdown no entry reads");
        ThirdTrialEntry.Dispose();
        TrialRepairLog.FailAt=TrialRepairLog.Patched+2;
        bool failed=false; int removed=HarmonyLib.Harmony.Removed;
        try { Install(); } catch(Exception) { failed=true; }
        Check(failed&&!ThirdTrialEntry.Enabled&&HarmonyLib.Harmony.Removed==removed+1,"partial patch install rolled back");
        TrialRepairLog.FailAt=0;
        FourthEntry();
        Console.WriteLine("Third/fourth trial entry checks passed: "+checks+"; managed fake Frame/Harmony; no game assemblies loaded");
    }

    // T-043: the fourth entry follows the same content/latch rules.
    static void FourthEntry()
    {
        var type=typeof(FourthTrialEntry);
        var fourth=Playlist(FourthTrialEntry.PrivatePlaylistGuid,2);
        var current=fourth;
        int fourthErrors=0; var fourthText=new List<string>();
        var verified=new Frame { IsVerified=true,Selected=FourthTrialEntry.TargetStepGuid,AssetsReady=true,Number=200 };
        var predicted=new Frame { IsVerified=false,Selected=FourthTrialEntry.TargetStepGuid,AssetsReady=true,Number=204 };
        var vanilla=Playlist(FourthTrialEntry.OriginalPlaylistGuid,2);
        int before=TrialRepairLog.Patched;
        FourthTrialEntry.Install(f=>f.AssetsReady?current:null,_=>{},e=>{ ++fourthErrors; fourthText.Add(e); });
        Check(TrialRepairLog.Patched==before+3&&FourthTrialEntry.Enabled,"fourth: three precise hooks");
        Check(!Read(type,verified,FourthTrialEntry.TargetStepGuid,out bool result)&&result,"fourth: verified read override");
        Check(!Read(type,predicted,FourthTrialEntry.TargetStepGuid,out result)&&result,"fourth: predicted read identical");
        Check(Read(type,verified,346285554720904463L,out result),"fourth: other steps untouched");
        Check(ReferenceEquals(Select(type,predicted,vanilla),fourth)&&ReferenceEquals(Select(type,verified,vanilla),fourth),"fourth: remap on both frames");
        Check(Count("[fourth-entry] SOURCE REMAPPED")==1,"fourth: remap logged once (verified)");
        verified.Selected=346285554720904463L;
        Check(ReferenceEquals(Select(type,verified,vanilla),vanilla),"fourth: other selected key untouched");
        verified.Selected=FourthTrialEntry.TargetStepGuid;
        var other=Playlist(77,2);
        Check(ReferenceEquals(Select(type,verified,other),other),"fourth: other mod source protected");
        verified.AssetsReady=false;
        Check(!Read(type,verified,FourthTrialEntry.TargetStepGuid,out result)&&!result,"fourth: not ready reads false");
        Check(Select(type,verified,vanilla)==null,"fourth: not ready blocks the vanilla fourth playlist");
        verified.AssetsReady=true;
        for(int state=0;state<=2;state++) foreach(bool invert in new[]{false,true})
        {
            var condition=new QuantumConditionQuestStepState { Step=Step(FourthTrialEntry.TargetStepGuid),State=state,Invert=invert };
            object[] args={condition,verified,false};
            bool runOriginal=(bool)Invoke(type,"ConditionPrefix",args);
            Check(state==2 ? !runOriginal&&(bool)args[2]==!invert : runOriginal,"fourth: completion state scope/invert semantics");
        }
        current=Playlist(FourthTrialEntry.PrivatePlaylistGuid,1);
        Check(Select(type,predicted,vanilla)==null&&FourthTrialEntry.Enabled,"fourth: predicted error fails closed without seal");
        var condition2=new QuantumConditionQuestStepState { Step=Step(FourthTrialEntry.TargetStepGuid),State=2,Invert=true };
        object[] cargs={condition2,predicted,false};
        Check(!(bool)Invoke(type,"ConditionPrefix",cargs)&&(bool)cargs[2]&&FourthTrialEntry.Enabled,"fourth: predicted error keeps inverted condition true, no seal");
        FourthTrialEntry.Flush(); Check(fourthErrors==0,"fourth: predicted error not logged");
        Check(!Read(type,verified,FourthTrialEntry.TargetStepGuid,out result)&&!result&&FourthTrialEntry.Enabled,"fourth: verified error fails closed, no seal");
        Check(Select(type,verified,vanilla)==null&&FourthTrialEntry.Enabled,"fourth: verified error blocks the vanilla fourth playlist for this call");
        current=fourth;
        Check(!Read(type,predicted,FourthTrialEntry.TargetStepGuid,out result)&&result&&ReferenceEquals(Select(type,predicted,vanilla),fourth),
            "fourth: next call answers from content again (no sticky seal)");
        var later=new Frame { IsVerified=true,Selected=FourthTrialEntry.TargetStepGuid,AssetsReady=true,Number=201 };
        Check(!Read(type,later,FourthTrialEntry.TargetStepGuid,out result)&&result,"fourth: next verified frame reads Ready, like a late joiner");
        FourthTrialEntry.Flush();
        Check(fourthErrors==2&&fourthText[0].Contains("VERIFIED frame 200")&&fourthText[0].Contains("no seal")&&fourthText[0].Contains("MAY DESYNC"),
            "fourth: verified errors reported with frame, no-seal and desync risk");
        FourthTrialEntry.StopWithoutUnityReads();
        Check(Read(type,verified,FourthTrialEntry.TargetStepGuid,out result),"fourth: shutdown no entry reads");
    }
}
