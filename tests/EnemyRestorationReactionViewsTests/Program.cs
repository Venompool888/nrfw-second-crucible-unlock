using System;
using CrucibleUnlock;
using Il2Cpp;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Timeline;
using Il2CppQuantum;
using UnityEngine;
using UO=UnityEngine.Object;

internal static class Program
{
 private static int checks;
 private static void Check(bool value,string text){if(!value)throw new Exception("FAIL "+text);++checks;}
 private static void Throws(Action action,string text){try{action();}catch(InvalidOperationException){++checks;return;}catch(AggregateException){++checks;return;}throw new Exception("Expected failure "+text);}
 private sealed class Fixture
 {
  public RuntimeAssetResolutionContext Ctx=new RuntimeAssetResolutionContext();
  public EnemyRestorationCatalog Catalog=new EnemyRestorationCatalog{Profiles=Array.Empty<EnemyRestorationProfile>()};
  public TimelineActionView Template;public HumanoidEnemyView Owner;public ActionData Action=new ActionData{Guid=new AssetGuid{Value=EnemyRestorationReactionViews.ParryGuid}};
  public Fixture(string key="keeper_sword_shield_left")
  {
   EnemyRestorationReactionViews.StopWithoutUnityReads();
   UO.FailDestroy=UO.FailClone=UO.ShareTimeline=UO.ForeignTrack=UO.FailActivate=false;
   ActionView.FailInitialize=ActionView.FailReturn=ActionView.WrongRegistration=false;
   MoonReference<MoonAnimator>.BadCopy=MoonReference<MoonAnimator>.BadResolve=false;
   MoonReference<Il2CppMoon.Wwise.SoundHost>.BadCopy=MoonReference<Il2CppMoon.Wwise.SoundHost>.BadResolve=false;
   WwiseWeaponAnimator.BadCompanion=WwiseWeaponAnimator.BadHost=false;
   long weaponGuid=key switch{"inquisitor_halberd"=>4005849407915979722L,"dead_tide_crossbow"=>4385191011019394010L,"dead_tide_great_curved_sword"=>1969620323811017082L,"dead_tide_curved_sword"=>4091733801493987324L,"inquisitor_double_daggers"=>1552071003108639402L,"inquisitor_staff"=>1394824603177888154L,"duelist_rapier"=>2394601029858631339L,"cave_greathammer"=>2556205555541014452L,"brute_female"=>0L,_=>717510086814971040L};
   EnemyRestorationOwnerScope.Profile=new EnemyRestorationProfile{Key=key,IsGeneric=key=="brute_female",WeaponGuid=weaponGuid};EnemyRestorationOwnerScope.Allowed=true;
   Core.AssetCtx=Ctx;
   var definition=new MoonAnimatorDefinition{name="playerMoonAnimatorDefinition"};
   var sourceAnimator=new MoonAnimator{Definition=definition};
   var sourceGo=new GameObject("parriedAttackHitReact");
   Template=new TimelineActionView{gameObject=sourceGo,Timeline=new MoonTimeline(),MainAnimatorRef=new MoonReference<MoonAnimator>(sourceAnimator)};sourceGo.Component=Template;
   var asset=new HitReactionDataAsset{AssetGuid=Action.Guid,View=Template};Template.QuantumAsset=asset;Ctx.Source=asset;
   for(int i=0;i<13;++i)
   {
    Component item=i==0?new ForsakenAnimationPlayer{Animation=new ClipAnimation{name="parriedHitReact",AnimatorDefinition=definition},Animator=new MoonReference<MoonAnimator>(sourceAnimator)}:
      i==1?new WeaponPreviewAnimator{WeaponRig=new GameObject().transform}:
      i==12?new WwiseSoundAnimator{MoonSoundHost=new MoonReference<Il2CppMoon.Wwise.SoundHost>(new Il2CppMoon.Wwise.SoundHost())}:
      i>=2&&i<=4?new QuantumTimeScaleAnimator():i==5?new WwiseVoiceAnimator():i>=6&&i<=9?new WwiseFootstepAnimator():new WwiseFoleyAnimator();
    item.gameObject=new GameObject();item.gameObject.Component=item;item.transform.SetParent(sourceGo.transform,false,false);
    Template.Timeline.EntityRecords.Add(new TimelineRecord{TimelineItem=item});
   }
   Owner=new HumanoidEnemyView{EntityRef=new EntityRef{Raw=45},CharacterAnimator=new MoonAnimator{Definition=definition},MainWeaponView=new EnemyWeaponView{gameObject=new GameObject(),WeaponData=new AssetRef{Id=new AssetGuid{Value=weaponGuid}}}};
   Owner.gameObject=new GameObject();Owner.gameObject.Component=Owner;
   var blockedGo=new GameObject("blockedAttackHitReaction");
   var blocked=new TimelineActionView{gameObject=blockedGo,Timeline=new MoonTimeline(),MainAnimatorRef=new MoonReference<MoonAnimator>(sourceAnimator)};blockedGo.Component=blocked;
   var blockedAsset=new HitReactionDataAsset{AssetGuid=new AssetGuid{Value=1496781608746759672L},View=blocked};blocked.QuantumAsset=blockedAsset;Ctx.BlockedSource=blockedAsset;
   for(int i=0;i<13;++i)
   {
    Component item=i==0?new ForsakenAnimationPlayer{Animation=new ClipAnimation{name="blockedHitReact",AnimatorDefinition=definition},Animator=new MoonReference<MoonAnimator>(sourceAnimator)}:
      i==1?new WeaponPreviewAnimator{WeaponRig=new GameObject().transform}:
      i==2?new WwiseWeaponAnimator{MoonSoundHost=new MoonReference<Il2CppMoon.Wwise.SoundHost>(null),UseWeaponSoundHost=true}:
      i==3||i==4?new WwiseFoleyAnimator():i==5?new QuantumTimeScaleAnimator():i==6||i==12?new WwiseVoiceAnimator():
      i==11?new WwiseSoundAnimator{MoonSoundHost=new MoonReference<Il2CppMoon.Wwise.SoundHost>(new Il2CppMoon.Wwise.SoundHost())}:new WwiseFootstepAnimator();
    item.gameObject=new GameObject();item.gameObject.Component=item;item.transform.SetParent(blockedGo.transform,false,false);
    blocked.Timeline.EntityRecords.Add(new TimelineRecord{TimelineItem=item});
   }
  }
  public bool Ensure()=>EnemyRestorationReactionViews.Ensure(Ctx,Catalog);
  public ActionView Repair()=>EnemyRestorationReactionViews.TryRepair(Owner,Action,Catalog);
 }
 public static void Main()
 {
  foreach(string key in new[]{"inquisitor_halberd","keeper_sword_shield_left","inquisitor_double_daggers","dead_tide_curved_sword","dead_tide_great_curved_sword","dead_tide_crossbow","inquisitor_staff","duelist_rapier","cave_greathammer"})
  {
   var f=new Fixture(key);Check(f.Ensure(),key+" template ready");
   var sourceAnim=(ForsakenAnimationPlayer)f.Template.Timeline.EntityRecords[0].TimelineItem;var sourceSound=(WwiseSoundAnimator)f.Template.Timeline.EntityRecords[12].TimelineItem;
   var sourceAnimRef=sourceAnim.Animator;var sourceSoundRef=sourceSound.MoonSoundHost;
   TrialRepairLog.FailReadyLog=true;
   var copy=(TimelineActionView)f.Repair();Check(copy!=null && copy.Pointer!=f.Template.Pointer,"independent reaction view survives diagnostic failure");
   TrialRepairLog.FailReadyLog=false;
   Check(copy.Timeline.Pointer!=f.Template.Timeline.Pointer,"independent mutable timeline");
   Check(f.Owner.Registered==copy && copy.EntityOwner==f.Owner,"official registration owns exact clone");
   var animation=(ForsakenAnimationPlayer)copy.Timeline.EntityRecords[0].TimelineItem;var audio=(WwiseSoundAnimator)copy.Timeline.EntityRecords[12].TimelineItem;
   Check(animation.Animator.Pointer!=sourceAnimRef.Pointer && animation.Animator.SafeResolve(null)==f.Owner.CharacterAnimator,"private animator binding");
   Check(audio.MoonSoundHost.Pointer!=sourceSoundRef.Pointer && audio.MoonSoundHost.SafeResolve(null)==f.Owner.MainWeaponView.AudioCompanion.WeaponSoundHost,"private weapon sound binding");
   Check(((WeaponPreviewAnimator)copy.Timeline.EntityRecords[1].TimelineItem).WeaponRig==f.Owner.MainWeaponView.transform,"preview target belongs to current weapon");
   Check(sourceAnim.Animator==sourceAnimRef && sourceSound.MoonSoundHost==sourceSoundRef && sourceAnimRef.SafeResolve(null)!=f.Owner.CharacterAnimator,"source references unchanged");
   Check(f.Repair()==copy,"idempotent owner copy");
   EnemyRestorationReactionViews.StopWithoutUnityReads();Check(f.Repair()==null,"stop prevents Unity repair");
   int destroyed=UO.Destroyed;EnemyRestorationReactionViews.Release(f.Owner);
   Check(copy.Returned && f.Owner.Registered==null && UO.Destroyed==destroyed+1,"release unregisters cleans context destroys own root");
   EnemyRestorationReactionViews.Release(f.Owner);Check(UO.Destroyed==destroyed+1,"repeat release no-op");
  }
  foreach(string skip in new[]{"sourcePending","foreignProfile","foreignScope","wrongAction","staleContext","weaponPending","soundPending"})
  {
   var f=new Fixture();if(skip=="sourcePending")f.Ctx.Source=null;
   Check(skip=="sourcePending"?!f.Ensure():f.Ensure(),"skip readiness "+skip);
   switch(skip){case "foreignProfile":EnemyRestorationOwnerScope.Profile.Key="inquisitor_greatsword";break;case "foreignScope":EnemyRestorationOwnerScope.Allowed=false;break;case "wrongAction":f.Action.Guid=new AssetGuid{Value=1};break;case "staleContext":Core.AssetCtx=new RuntimeAssetResolutionContext();break;case "weaponPending":f.Owner.MainWeaponView=null;break;case "soundPending":f.Owner.MainWeaponView.AudioCompanion.WeaponSoundHost=null;break;}
   int clones=UO.Instantiated;Check(f.Repair()==null && UO.Instantiated==clones,"skip creates no private hierarchy "+skip);
  }
  foreach(string fail in new[]{"shape","sourceGuid","clip","boundTemplate","cloneFailure","sharedTimeline","foreignTrack","rig","sharedAnimatorRef","unresolvedAnimator","sharedSoundRef","unresolvedSound","initialize","activate"})
  {
   var f=new Fixture();
   if(fail=="shape")f.Template.Timeline.EntityRecords.RemoveAt(0);
   if(fail=="sourceGuid")f.Ctx.Source.AssetGuid=new AssetGuid{Value=1};
   if(fail=="clip")((ForsakenAnimationPlayer)f.Template.Timeline.EntityRecords[0].TimelineItem).Animation.Clip=null;
   if(fail=="boundTemplate")f.Template.EntityOwner=f.Owner;
   if(fail=="shape"||fail=="sourceGuid"||fail=="clip"||fail=="boundTemplate"){Throws(()=>f.Ensure(),fail);continue;}
   Check(f.Ensure(),"failure fixture ready "+fail);
   switch(fail){case "cloneFailure":UO.FailClone=true;break;case "sharedTimeline":UO.ShareTimeline=true;break;case "foreignTrack":UO.ForeignTrack=true;break;case "rig":f.Owner.CharacterAnimator.Definition=new MoonAnimatorDefinition();break;case "sharedAnimatorRef":MoonReference<MoonAnimator>.BadCopy=true;break;case "unresolvedAnimator":MoonReference<MoonAnimator>.BadResolve=true;break;case "sharedSoundRef":MoonReference<Il2CppMoon.Wwise.SoundHost>.BadCopy=true;break;case "unresolvedSound":MoonReference<Il2CppMoon.Wwise.SoundHost>.BadResolve=true;break;case "initialize":ActionView.FailInitialize=true;break;case "activate":UO.FailActivate=true;break;}
   int destroyed=UO.Destroyed;Throws(()=>f.Repair(),fail);Check(UO.Destroyed==destroyed+1 && f.Owner.Registered==null,"failure destroys private root and unregisters "+fail);
  }
  foreach(string ownership in new[]{"sourcePointer","sourceView","sourceGuid","entity","weapon","animator","sound","missingMapEntry","foreignMapEntry"})
  {
   var f=new Fixture();Check(f.Ensure(),"ownership fixture ready");var copy=f.Repair();
   switch(ownership)
   {
    case "sourcePointer":f.Ctx.Source=new HitReactionDataAsset{AssetGuid=f.Action.Guid,View=f.Template};break;
    case "sourceView":((HitReactionDataAsset)f.Ctx.Source).View=new TimelineActionView();break;
    case "sourceGuid":f.Ctx.Source.AssetGuid=new AssetGuid{Value=9};break;
    case "entity":f.Owner.EntityRef=new EntityRef{Raw=99};break;
    case "weapon":f.Owner.MainWeaponView=new EnemyWeaponView{gameObject=new GameObject()};break;
    case "animator":f.Owner.CharacterAnimator=new MoonAnimator{Definition=f.Owner.CharacterAnimator.Definition};break;
    case "sound":f.Owner.MainWeaponView.AudioCompanion.WeaponSoundHost=new Il2CppMoon.Wwise.SoundHost();break;
    case "missingMapEntry":f.Owner.Registered=null;break;
    case "foreignMapEntry":f.Owner.Registered=new ActionView();break;
   }
   int count=UO.Instantiated;Throws(()=>f.Repair(),"ownership mutation "+ownership);Check(UO.Instantiated==count,"ownership mismatch cannot create second clone");
   EnemyRestorationReactionViews.Release(f.Owner);
   if(ownership=="foreignMapEntry")Check(f.Owner.Registered!=null && f.Owner.Registered!=copy,"cleanup preserves foreign action replacement");
  }
  int profilesLogged=0;
  foreach(var line in TrialRepairLog.Lines)if(line.Contains("SWORD PARRY READY profile="))++profilesLogged;
  Check(profilesLogged==9,"successful clone logs bounded to nine scoped profiles");
  {
   var f=new Fixture();Check(f.Ensure(),"foreign-map fixture ready");var foreign=new ActionView();f.Owner.Registered=foreign;int clones=UO.Instantiated;
   Throws(()=>f.Repair(),"foreign map collision");Check(f.Owner.Registered==foreign && UO.Instantiated==clones,"foreign action preserved without cloning");
  }
  {
   var f=new Fixture();Check(f.Ensure(),"wrong-registration fixture ready");ActionView.WrongRegistration=true;int destroyed=UO.Destroyed;
   Throws(()=>f.Repair(),"official registration did not return exact clone");Check(f.Owner.Registered!=null && f.Owner.Registered!=UO.LastClone.Component && UO.Destroyed==destroyed+1,"wrong registration preserves foreign map and destroys only copy");
  }
  foreach(string cleanup in new[]{"unregister","bothUnregister","context","destroy"})
  {
   var f=new Fixture();Check(f.Ensure(),"cleanup fixture ready");var copy=f.Repair();int destroyed=UO.Destroyed;
   if(cleanup=="unregister"||cleanup=="bothUnregister")f.Owner.FailUnregister=true;if(cleanup=="bothUnregister")f.Owner.FailGuidUnregister=true;if(cleanup=="context")ActionView.FailReturn=true;if(cleanup=="destroy")UO.FailDestroy=true;
   Throws(()=>EnemyRestorationReactionViews.Release(f.Owner),"cleanup failure "+cleanup);
   Check(UO.Destroyed==destroyed+(cleanup=="bothUnregister"?0:1),"destroy requires proven detached map "+cleanup);
   f.Owner.FailUnregister=f.Owner.FailGuidUnregister=false;ActionView.FailReturn=false;UO.FailDestroy=false;
   if(cleanup=="destroy"||cleanup=="bothUnregister"){Throws(()=>f.Repair(),"failed release cannot return copy as ready");EnemyRestorationReactionViews.Release(f.Owner);Check(f.Owner.Registered==null && UO.Destroyed==destroyed+(cleanup=="destroy"?2:1),"retained cleanup retry succeeds "+cleanup);}
  }
  {
   var f=new Fixture();Check(f.Ensure(),"failed-create-destroy fixture ready");UO.FailDestroy=UO.FailClone=true;int destroyed=UO.Destroyed;
   Throws(()=>f.Repair(),"creation destroy failure");UO.FailDestroy=UO.FailClone=false;
   Throws(()=>f.Repair(),"failed creation root retained inactive");EnemyRestorationReactionViews.Release(f.Owner);Check(UO.Destroyed==destroyed+2,"failed creation root retried from registry");
  }
  {
   var f=new Fixture();Check(f.Ensure(),"failed-initialize-map fixture ready");ActionView.FailInitialize=true;f.Owner.FailUnregister=f.Owner.FailGuidUnregister=true;int destroyed=UO.Destroyed;
   Throws(()=>f.Repair(),"creation registered then cleanup removal failed");Check(UO.Destroyed==destroyed && !UO.LastClone.transform.parent.gameObject.Active,"creation uncertain-map copy retained inactive");
   f.Owner.FailUnregister=f.Owner.FailGuidUnregister=ActionView.FailInitialize=false;
   Throws(()=>f.Repair(),"uncertain creation copy cannot become ready");EnemyRestorationReactionViews.Release(f.Owner);Check(f.Owner.Registered==null && UO.Destroyed==destroyed+1,"creation uncertain-map registry permits retry");
  }
  {
   var f=new Fixture();Check(f.Ensure(),"null-map cleanup fixture ready");f.Repair();var map=f.Owner.m_actionViewMap;f.Owner.m_actionViewMap=null;int destroyed=UO.Destroyed;
   Throws(()=>EnemyRestorationReactionViews.Release(f.Owner),"missing map cannot prove detached");Check(UO.Destroyed==destroyed,"missing map keeps copy for retry");
   f.Owner.m_actionViewMap=map;EnemyRestorationReactionViews.Release(f.Owner);Check(f.Owner.Registered==null && UO.Destroyed==destroyed+1,"map restoration cleanup succeeds");
  }
  BlockedTests();
  BlinkTests();
  {
   // T-041: Action-level rapier/knife/halberd parry & blocked GUIDs resolve to canonical templates,
   // and equipped PrivateWeaponGuid is recognized for BlockedGuid reactions.
   var f=new Fixture("duelist_rapier");
   EnemyRestorationOwnerScope.Profile.Index=11;
   EnemyRestorationOwnerScope.Profile.ParriedHitReactionGuid=2122162585542657617L;
   f.Owner.MainWeaponView.WeaponData=new AssetRef{Id=new AssetGuid{Value=EnemyRestorationOwnerScope.Profile.PrivateWeaponGuid}};
   Check(f.Ensure(),"duelist_rapier private-weapon alias fixture ready");
   var rapierParry=(TimelineActionView)EnemyRestorationReactionViews.TryRepair(f.Owner,new ActionData{Guid=new AssetGuid{Value=4012230656336904338L}},f.Catalog);
   var rapierBlocked=(TimelineActionView)EnemyRestorationReactionViews.TryRepair(f.Owner,new ActionData{Guid=new AssetGuid{Value=3179814013655028468L}},f.Catalog);
   Check(rapierParry!=null && rapierBlocked!=null && rapierParry.Pointer!=rapierBlocked.Pointer,"T-041 action-level rapier parry/blocked resolve to owned canonical reaction views");
   Check(f.Owner.m_actionViewMap.ContainsKey(new AssetGuid{Value=2122162585542657617L}) && f.Owner.m_actionViewMap.ContainsKey(Blocked),"T-041 cloned views register canonical template keys");
   EnemyRestorationReactionViews.Release(f.Owner);
  }
  {
   // T-041 + T-077: inquisitor_staff with private weapon still resolves action-level halberd parry/blocked aliases cleanly.
   var f=new Fixture("inquisitor_staff");
   EnemyRestorationOwnerScope.Profile.Index=10;
   EnemyRestorationOwnerScope.Profile.ParriedHitReactionGuid=2122162585542657617L;
   f.Owner.MainWeaponView.WeaponData=new AssetRef{Id=new AssetGuid{Value=EnemyRestorationOwnerScope.Profile.PrivateWeaponGuid}};
   Check(f.Ensure(),"inquisitor_staff private-weapon alias fixture ready");
   var staffParry=(TimelineActionView)EnemyRestorationReactionViews.TryRepair(f.Owner,new ActionData{Guid=new AssetGuid{Value=2167118018878239289L}},f.Catalog);
   var staffBlocked=(TimelineActionView)EnemyRestorationReactionViews.TryRepair(f.Owner,new ActionData{Guid=new AssetGuid{Value=2092594356886952694L}},f.Catalog);
   Check(staffParry!=null && staffBlocked!=null && staffParry.Pointer!=staffBlocked.Pointer,"T-041/T-077 inquisitor_staff private-weapon halberd parry/blocked aliases resolve to owned canonical views");
   EnemyRestorationReactionViews.Release(f.Owner);
  }
  Console.WriteLine("EnemyRestorationReactionViews pure orchestration tests: "+checks+" passed.");
 }
 private static readonly AssetGuid Blink=new AssetGuid{Value=3343704259559081122L};
 private static ActionView RepairBlink(Fixture f)=>EnemyRestorationReactionViews.TryRepair(f.Owner,new ActionData{Guid=Blink},f.Catalog);
 private static TimelineActionView AddBlink(Fixture f,bool right=false)
 {
  var go=new GameObject(right?"blinkDodgeRight":"blinkDodgeLeft");
  var view=new TimelineActionView{gameObject=go,Timeline=new MoonTimeline(),MainAnimatorRef=f.Template.MainAnimatorRef};go.Component=view;
  view.QuantumAsset=new AnimatedActionDataAsset{AssetGuid=right?new AssetGuid{Value=2303651043286609196L}:Blink,View=view};
  if(right)f.Ctx.RightBlinkSource=view.QuantumAsset;else f.Ctx.BlinkSource=view.QuantumAsset;
  foreach(var item in new Component[]{new ForsakenAnimationPlayer{Animator=f.Template.MainAnimatorRef,Animation=new ClipAnimation{name=right?"inquisitionSwordShieldBlinkDodgeRight":"inquisitionSwordShieldBlinkDodgeLeft",AnimatorDefinition=f.Owner.CharacterAnimator.Definition}},new QuantumActionSectionAnimator(),new QuantumActionSectionAnimator(),new WwiseVoiceAnimator{MoonCharacterView=new MoonReference<CharacterView>(new HumanoidEnemyView())}})
  {
   item.gameObject=new GameObject();item.transform.SetParent(go.transform,false,false);
   view.Timeline.EntityRecords.Add(new TimelineRecord{TimelineItem=item});
  }
  return view;
 }
 private static void BlinkTests()
 {
  foreach(var key in new[]{"keeper_greatsword","keeper_sword_shield_left","inquisitor_double_daggers"})
  {
   var f=new Fixture(key);var source=AddBlink(f);Check(f.Ensure(),"blink source ready");f.Owner.MainWeaponView=null;
   int clones=UO.Instantiated;EnemyRestorationOwnerScope.Allowed=false;
   Check(RepairBlink(f)==null&&UO.Instantiated==clones,"blink requires current private owner proof");EnemyRestorationOwnerScope.Allowed=true;
   var copy=(TimelineActionView)RepairBlink(f);
   if(key=="inquisitor_double_daggers"){Check(copy==null&&clones==UO.Instantiated,"non-keeper cannot clone blink");continue;}
   Check(copy!=null&&f.Owner.m_actionViewMap[Blink]==copy&&copy.transform.parent.gameObject.name=="NRFW_PrivateKeeperBlink","private blink registered: "+key);
   Check(((ForsakenAnimationPlayer)copy.Timeline.EntityRecords[0].TimelineItem).Animator.SafeResolve(null)==f.Owner.CharacterAnimator,"blink targets keeper animator");
   Check(((WwiseVoiceAnimator)copy.Timeline.EntityRecords[3].TimelineItem).MoonCharacterView.SafeResolve(null)==f.Owner&&((WwiseVoiceAnimator)source.Timeline.EntityRecords[3].TimelineItem).MoonCharacterView.SafeResolve(null)!=f.Owner,"voice targets only the cloned track's owner");
   Check(RepairBlink(f)==copy,"repeat blink returns own copy");EnemyRestorationReactionViews.Release(f.Owner);
   Check(copy.Returned&&!f.Owner.m_actionViewMap.ContainsKey(Blink),"blink cleanup removes owned map entry");
  }
  {
   var f=new Fixture("keeper_sword_shield_left"); AddBlink(f);
   Check(f.Ensure()&&f.Ctx.RightRequests==0,"normal readiness does not request the optional right clip");
   Check(!EnemyRestorationReactionViews.TryPrimeShieldBlink()&&f.Ctx.RightRequests==1,"request a late shield clip without blocking");
   AddBlink(f,true);
   Check(EnemyRestorationReactionViews.TryPrimeShieldBlink()&&f.Ctx.RightRequests==2,"late right source is ready for the first use");
   Core.AssetCtx=new RuntimeAssetResolutionContext();
   Check(!EnemyRestorationReactionViews.TryPrimeShieldBlink()&&Core.AssetCtx.RightRequests==0,"never prewarm a mismatched resolver");
  }
  foreach(string variant in new[]{"pair","otherTrial","greatsword","missing","wrongClip","badRig","badVoice"})
  {
   var f=new Fixture(variant=="greatsword"?"keeper_greatsword":"keeper_sword_shield_left");
   var left=AddBlink(f);
   var right=variant=="missing"?null:AddBlink(f,true);
   if(variant=="wrongClip")((ForsakenAnimationPlayer)right.Timeline.EntityRecords[0].TimelineItem).Animation.name="notTheRightClip";
   if(variant=="badRig")((ForsakenAnimationPlayer)right.Timeline.EntityRecords[0].TimelineItem).Animation.AnimatorDefinition=
      new MoonAnimatorDefinition{name="playerMoonAnimatorDefinition"};
   if(variant=="badVoice")right.Timeline.EntityRecords[3]=right.Timeline.EntityRecords[2];
   KeepersBossConfigRepair.InCouncil=variant!="otherTrial";
   Check(f.Ensure(),"base view remains available "+variant);
   var copy=(TimelineActionView)RepairBlink(f);
   string expected=variant=="pair"?"inquisitionSwordShieldBlinkDodgeRight":"inquisitionSwordShieldBlinkDodgeLeft";
   Check(copy!=null&&((ForsakenAnimationPlayer)copy.Timeline.EntityRecords[0].TimelineItem).EffectiveAnimation.name==expected,"directional blink "+variant);
   Check(copy.QuantumAsset==left.QuantumAsset&&f.Owner.m_actionViewMap[Blink]==copy,"native blink identity "+variant);
   Check(right==null||right.QuantumAsset.AssetGuid.Value==2303651043286609196L,"never edit a donor "+variant);
   Check(((WwiseVoiceAnimator)copy.Timeline.EntityRecords[3].TimelineItem).MoonCharacterView.SafeResolve(null)==f.Owner,"voice bound "+variant);
   EnemyRestorationReactionViews.Release(f.Owner);
  }
  KeepersBossConfigRepair.InCouncil=true;
  foreach(var fault in new[]{"missing","wrongSection","wrongName"})
  {
   var f=new Fixture();if(fault!="missing"){var v=AddBlink(f);if(fault=="wrongName")v.gameObject.name="other";else v.Timeline.EntityRecords[1]=v.Timeline.EntityRecords[3];}
   Check(f.Ensure()&&f.Ensure()&&RepairBlink(f)==null&&f.Repair()!=null&&RepairBlocked(f)!=null,"optional blink isolated: "+fault);
   EnemyRestorationReactionViews.Release(f.Owner);
  }
  // A wrapper that exists but fails validation is permanent for its context (one line per context);
  // a wrapper that is not loaded yet is retried, and logged only once per process.
  Check(TrialRepairLog.Lines.FindAll(s=>s.Contains("KEEPER BLINK unavailable")).Count==2,"invalid blink source logged once per context");
  Check(TrialRepairLog.Lines.FindAll(s=>s.Contains("KEEPER BLINK source not loaded yet")).Count==1,"missing blink source logged once");
  {
   // 2026-12-03 playtest: the keeper view (and the blink wrapper) loads after parry/blocked are ready.
   var f=new Fixture();Check(f.Ensure()&&RepairBlink(f)==null,"blink missing at first Ensure");
   AddBlink(f);Check(f.Ensure()&&RepairBlink(f)==null,"blink retry is rate-limited");
   System.Threading.Thread.Sleep(2100);
   Check(f.Ensure()&&RepairBlink(f)!=null,"late-loaded blink source is picked up by the retry");
   Check(TrialRepairLog.Lines.Exists(s=>s.Contains("KEEPER BLINK SOURCE READY")),"late blink source logged as ready");
   EnemyRestorationReactionViews.Release(f.Owner);
  }
  foreach(var foreign in new[]{null,new ActionView()})
  {
   var f=new Fixture();AddBlink(f);Check(f.Ensure(),"blink collision fixture ready");int clones=UO.Instantiated;f.Owner.m_actionViewMap[Blink]=foreign;
   Throws(()=>RepairBlink(f),"occupied blink GUID");EnemyRestorationReactionViews.Release(f.Owner);
   Check(f.Owner.m_actionViewMap[Blink]==foreign&&UO.Instantiated==clones,"occupied blink GUID not registered or removed");
  }
 }
 private static readonly AssetGuid Blocked=new AssetGuid{Value=1496781608746759672L};
 private static ActionView RepairBlocked(Fixture f)=>EnemyRestorationReactionViews.TryRepair(f.Owner,new ActionData{Guid=Blocked},f.Catalog);
 private static void BlockedTests()
 {
  foreach(var key in new[]{"inquisitor_halberd","keeper_sword_shield_left","inquisitor_double_daggers","dead_tide_curved_sword","dead_tide_great_curved_sword","dead_tide_crossbow","inquisitor_staff","duelist_rapier","cave_greathammer"})
  {
   var f=new Fixture(key);Check(f.Ensure(),"both canonical sources ready "+key);
   var parry=f.Repair();var blocked=(TimelineActionView)RepairBlocked(f);
   Check(blocked!=null,"canonical blocked fallback repairs scoped recoil "+key);
   Check(f.Owner.m_actionViewMap[Blocked]==blocked&&f.Owner.Registered==parry,"owner keeps simultaneous independent reaction map entries");
   var source=(TimelineActionView)((HitReactionDataAsset)f.Ctx.BlockedSource).View;
   var anim=(ForsakenAnimationPlayer)blocked.Timeline.EntityRecords[0].TimelineItem;
   Check(anim.Animation.name=="blockedHitReact"&&anim.Animation==((ForsakenAnimationPlayer)source.Timeline.EntityRecords[0].TimelineItem).Animation,"original blocked clip retained");
   Check(anim.Animator.SafeResolve(null)==f.Owner.CharacterAnimator,"blocked animator retargeted");
   Check(((WeaponPreviewAnimator)blocked.Timeline.EntityRecords[1].TimelineItem).WeaponRig==f.Owner.MainWeaponView.transform,"blocked weapon rig retargeted");
   Check(((WwiseSoundAnimator)blocked.Timeline.EntityRecords[11].TimelineItem).MoonSoundHost.SafeResolve(null)==f.Owner.MainWeaponView.AudioCompanion.WeaponSoundHost,"blocked sound host retargeted");
   Check(((WwiseWeaponAnimator)blocked.Timeline.EntityRecords[2].TimelineItem).MoonSoundHost.SafeResolve(null)==f.Owner.MainWeaponView.AudioCompanion.WeaponSoundHost,"blocked weapon sound host retargeted");
   Check(((WwiseWeaponAnimator)source.Timeline.EntityRecords[2].TimelineItem).MoonSoundHost.SafeResolve(null)==null,"blocked source weapon reference unchanged");
   int clones=UO.Instantiated;Check(RepairBlocked(f)==blocked&&f.Repair()==parry&&UO.Instantiated==clones,"two reaction idempotency independent");
   int destroyed=UO.Destroyed;EnemyRestorationReactionViews.StopWithoutUnityReads();EnemyRestorationReactionViews.Release(f.Owner);
   Check(parry.Returned&&blocked.Returned&&f.Owner.m_actionViewMap.Count==0&&UO.Destroyed==destroyed+2,"both reaction copies release after context stop");
  }
  foreach(var key in new[]{"inquisitor_greatsword","inquisitor_bruiser","keeper_greatsword","dead_tide_bruiser","brute_female"})
  {
   var f=new Fixture(key);Check(f.Ensure(),"blocked excluded fixture ready");int clones=UO.Instantiated;
   Check(RepairBlocked(f)==null&&UO.Instantiated==clones,"excluded weapon recoil cannot clone "+key);
  }
  foreach(var mutation in new[]{"profileWeapon","equippedWeapon","scope"})
  {
   var f=new Fixture();Check(f.Ensure(),"blocked gate fixture ready");
   if(mutation=="profileWeapon")EnemyRestorationOwnerScope.Profile.WeaponGuid=9;
   if(mutation=="equippedWeapon")f.Owner.MainWeaponView.WeaponData=new AssetRef{Id=new AssetGuid{Value=9}};
   if(mutation=="scope")EnemyRestorationOwnerScope.Allowed=false;
   int clones=UO.Instantiated;Check(RepairBlocked(f)==null&&UO.Instantiated==clones,"blocked exact owner/weapon guard "+mutation);
  }
  {
   var f=new Fixture();f.Ctx.BlockedSource=null;Check(!f.Ensure(),"pending blocked source keeps shared readiness closed");Check(f.Repair()==null,"partial source readiness cannot publish parry");
  }
  {
   var f=new Fixture();var t=(TimelineActionView)((HitReactionDataAsset)f.Ctx.BlockedSource).View;t.Timeline.EntityRecords[2].TimelineItem=new WwiseSoundAnimator{gameObject=t.Timeline.EntityRecords[2].TimelineItem.gameObject,MoonSoundHost=new MoonReference<Il2CppMoon.Wwise.SoundHost>(null)};
   Throws(()=>f.Ensure(),"blocked weapon track shape changed");
  }
  {
   var f=new Fixture();Check(f.Ensure(),"two-cleanup fixture ready");var a=f.Repair();var b=RepairBlocked(f);var foreign=new ActionView();f.Owner.m_actionViewMap[Blocked]=foreign;
   int destroyed=UO.Destroyed;EnemyRestorationReactionViews.Release(f.Owner);Check(f.Owner.Registered==null&&f.Owner.m_actionViewMap[Blocked]==foreign&&UO.Destroyed==destroyed+2,"two cleanup preserves one foreign replacement");
  }
  {
   var f=new Fixture();Check(f.Ensure(),"two partial-cleanup fixture ready");f.Repair();RepairBlocked(f);f.Owner.FailUnregister=f.Owner.FailGuidUnregister=true;
   int destroyed=UO.Destroyed;Throws(()=>EnemyRestorationReactionViews.Release(f.Owner),"both reaction cleanup failure");Check(UO.Destroyed==destroyed&&f.Owner.m_actionViewMap.Count==2,"both uncertain map copies retained");
   f.Owner.FailUnregister=f.Owner.FailGuidUnregister=false;EnemyRestorationReactionViews.Release(f.Owner);Check(UO.Destroyed==destroyed+2&&f.Owner.m_actionViewMap.Count==0,"both cleanup records independently retry");
  }
  foreach(var fault in new[]{"companionResolve","hostResolve","repeatCompanion","repeatHost"})
  {
   var f=new Fixture();Check(f.Ensure(),"weapon-audio exact binding fixture ready "+fault);
   TimelineActionView copy=null;
   if(fault.StartsWith("repeat"))copy=(TimelineActionView)RepairBlocked(f);
   if(fault=="companionResolve")WwiseWeaponAnimator.BadCompanion=true;
   if(fault=="hostResolve")WwiseWeaponAnimator.BadHost=true;
   if(fault=="repeatCompanion")((WwiseWeaponAnimator)copy.Timeline.EntityRecords[2].TimelineItem).m_cachedWeaponCompanion=new WwiseWeaponCompanion();
   if(fault=="repeatHost")((WwiseWeaponAnimator)copy.Timeline.EntityRecords[2].TimelineItem).m_cachedSoundHost=new Il2CppMoon.Wwise.SoundHost();
   int clones=UO.Instantiated;Throws(()=>RepairBlocked(f),"weapon-audio rejects foreign or unresolved binding "+fault);
   Check(fault.StartsWith("repeat")?UO.Instantiated==clones:f.Owner.m_actionViewMap.Count==0,"weapon-audio failure cannot publish incorrect view "+fault);
   WwiseWeaponAnimator.BadCompanion=WwiseWeaponAnimator.BadHost=false;EnemyRestorationReactionViews.Release(f.Owner);
  }
 }
}
