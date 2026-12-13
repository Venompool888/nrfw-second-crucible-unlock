using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Reflection.Emit;
using System.Reflection.Metadata.Ecma335;
var provider=new Names();
const string Q="Il2CppQuantum.";
var hooks=new[] {
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.EntityView","BindToEntity","Void",new[]{Q+"Frame",Q+"EntityRef","Il2CppMoon.ViewSynchronization.EntityViewState"},"BrokenVowGroundMark","AfterBind",false),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.EntityView","UnbindFromEntity","Void",Array.Empty<string>(),"BrokenVowGroundMark","BeforeUnbind",true),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"InitializeContentSystem","OnInit","Void",new[]{Q+"Frame"},"ThirdTrialRuntime","AfterInit",false),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Playmode.InitializeQuantumAssetDatabase","InitializeResourceManager","Void",new[]{"Il2CppMoon.TheLoop.ViewFrame"},"EnemyRestorationRuntime","BeforeResourceManagerReset",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Playmode.InitializeQuantumAssetDatabase","InitializeResourceManager","Void",new[]{"Il2CppMoon.TheLoop.ViewFrame"},"EnemyRestorationRuntime","AfterResourceManagerReset",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"QuestAPI","IsQuestStepComplete","System.Boolean",new[]{Q+"Frame",Q+"AssetRefGameQuestStepData"},"ThirdTrialEntry","QuestPrefix",true),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"QuantumConditionQuestStepState","ConditionPassedInternal","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"ThirdTrialEntry","ConditionPrefix",true),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"InfiniteDungeonDirector","SelectNextPlaylist",Q+"InfiniteDungeonPlaylist",new[]{Q+"Frame"},"ThirdTrialEntry","AfterSelectNextPlaylist",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"InfiniteDungeonRoguelitePlaylistRuleDirector","UpdateActiveRun","Void",new[]{Q+"Frame"},"ThirdTrialRuntime","BeforeRuleUpdate",true),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"DynamicNpcSpawnerData","Spawn",Q+"EntityRef",new[]{Q+"Frame",Q+"EntityRef",Q+"AssetRefNpcData","Il2CppPhoton.Deterministic.FPVector3","Il2CppPhoton.Deterministic.FP",Q+"EnemyDifficulty","System.Int64","System.String"},"ThirdTrialSpawning","BeforeSpawn",true),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"DynamicNpcSpawnerData","Spawn",Q+"EntityRef",new[]{Q+"Frame",Q+"EntityRef",Q+"AssetRefNpcData","Il2CppPhoton.Deterministic.FPVector3","Il2CppPhoton.Deterministic.FP",Q+"EnemyDifficulty","System.Int64","System.String"},"ThirdTrialSpawning","AfterSpawn",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"BossEnemySpawnerOverride","OnUpdateEntityInstance","Void",new[]{Q+"Frame","Il2CppPhoton.Deterministic.FP",Q+"EntityRef"},"BossRoomEncounterRuntime","BeforeBossSpawnerUpdate",true),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"NpcSpawnerData","TrySpawnEntityForSpawner","System.Boolean",new[]{Q+"Frame",Q+"EntityRef",Q+"NpcSpawnerData+SpawnFlags",Q+"EntityRef&"},"BossRoomEncounterRuntime","BeforeStaticTrySpawn",true),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"BossBattleDirector","OnEnterPending","Void",new[]{Q+"Frame"},"BossRoomEncounterRuntime","AfterBossEnterPending",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"BossBattleDirector","AllAssociatedEnemiesHaveDied","System.Boolean",new[]{Q+"Frame"},"BossRoomEncounterRuntime","AfterAllAssociatedEnemiesDied",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"StatsComponent","GetStat","Il2CppPhoton.Deterministic.FP",new[]{Q+"Frame",Q+"EntityRef",Q+"StatType",Q+"StatModification"},"KeepersBossConfigRepair","AfterGetStat",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"NpcAPI","IsBoss","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"KeepersBossConfigRepair","AfterIsBoss",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"FinisherPairedActionData","CharacterAllowsFinisher","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"KeepersBossConfigRepair","AfterCharacterAllowsFinisher",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"FinisherPairedActionData","RequiresStaggerForBackstab","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"KeepersBossConfigRepair","AfterRequiresStaggerForBackstab",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"NpcEntityData","ShouldShowHealthBar","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"KeepersBossConfigRepair","AfterOverheadHealth",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"GenericNpcEntityData","ShouldShowHealthBar","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"KeepersBossConfigRepair","AfterOverheadHealth",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"BossBattleAPI","GetValidBossesInZone","Void",new[]{Q+"Frame","System.Int32","Il2CppSystem.Collections.Generic.List`1<"+Q+"EntityRef>"},"KeepersBossConfigRepair","AfterGetValidBossesInZone",false),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.BossStatsView","UpdateHud","Void",new[]{Q+"Frame","System.Single",Q+"EntityRef"},"KeepersBossConfigRepair","AfterUpdateHud",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"StatsComponent","GetStat","Il2CppPhoton.Deterministic.FP",new[]{Q+"Frame",Q+"EntityRef",Q+"StatType",Q+"StatModification"},"FourthTrialCustomBossRepair","AfterGetStat",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"NpcAPI","IsBoss","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"FourthTrialCustomBossRepair","AfterIsBoss",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"FinisherPairedActionData","CharacterAllowsFinisher","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"FourthTrialCustomBossRepair","AfterCharacterAllowsFinisher",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"FinisherPairedActionData","RequiresStaggerForBackstab","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"FourthTrialCustomBossRepair","AfterRequiresStaggerForBackstab",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"NpcEntityData","ShouldShowHealthBar","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"FourthTrialCustomBossRepair","AfterOverheadHealth",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"GenericNpcEntityData","ShouldShowHealthBar","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"FourthTrialCustomBossRepair","AfterOverheadHealth",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"BossBattleAPI","GetValidBossesInZone","Void",new[]{Q+"Frame","System.Int32","Il2CppSystem.Collections.Generic.List`1<"+Q+"EntityRef>"},"FourthTrialCustomBossRepair","AfterGetValidBossesInZone",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"BossBattleAPI","GetFirstValidBossInZone",Q+"EntityRef",new[]{Q+"Frame","System.Int32"},"FourthTrialCustomBossRepair","AfterGetFirstValidBossInZone",false),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.BossStatsView","UpdateHud","Void",new[]{Q+"Frame","System.Single",Q+"EntityRef"},"FourthTrialCustomBossRepair","AfterUpdateHud",false),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.HumanoidEnemyView","OnUpdateCharacterView","Void",new[]{"Il2CppMoon.TheLoop.ViewFrame",Q+"Frame",Q+"EntityRef","System.Single"},"KeepersBossConfigRepair","AfterUpdateCharacterView",false),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.HumanoidEnemyView","OnReturnedToPool","Void",Array.Empty<string>(),"KeepersBossConfigRepair","BeforeHumanoidReturned",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.CharacterView","OnUnboundFromEntity","Void",Array.Empty<string>(),"KeepersBossConfigRepair","BeforeCharacterUnbound",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.EntityView","OnDestroy","Void",Array.Empty<string>(),"KeepersBossConfigRepair","BeforeEntityDestroyed",true),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"AiCoordinatorSystem","UpdateKeepers","Void",new[]{Q+"Frame",Q+"AiCoordinatorComponent*"},"FourthKeepersRuntime","BeforeUpdateKeepers",true),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"AiCoordinatorSystem","UpdateKeepers","Void",new[]{Q+"Frame",Q+"AiCoordinatorComponent*"},"FourthKeepersRuntime","AfterUpdateKeepers",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"InfiniteDungeonBossRushPlaylistRuleDirector","UpdateActiveRun","Void",new[]{Q+"Frame"},"FourthKeepersRuntime","BeforeRuleUpdate",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.HumanoidEnemyView","OnItemAssetResolved","Void",new[]{"Il2Cpp.EnemyItemDataBaseAsset","System.Boolean"},"EnemyRestorationActionHooks","BeforeItemAssetResolved",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.EntityView","GetActionView","Il2CppMoon.Forsaken.ActionView",new[]{Q+"ActionData","System.Boolean&"},"EnemyRestorationActionHooks","AfterGetActionView",false),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.HumanoidEnemyView","OnReturnedToPool","Void",Array.Empty<string>(),"EnemyRestorationActionHooks","BeforeHumanoidReturned",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.EntityView","OnDestroy","Void",Array.Empty<string>(),"EnemyRestorationActionHooks","BeforeEntityDestroyed",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.HumanoidEnemyView","OnItemViewInstantiated","Void",new[]{"UnityEngine.GameObject","Il2Cpp.EnemyItemDataBaseAsset","System.Boolean"},"EnemyRestorationActionHooks","AfterItemViewInstantiated",false),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.PlayerCrucibleHUD","UpdateCurrentFloor","Void",Array.Empty<string>(),"ThirdTrialHudRepair","BeforeUpdateCurrentFloor",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.PlayerCrucibleHUD","OnDisable","Void",Array.Empty<string>(),"ThirdTrialHudRepair","BeforeReleaseHud",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.PlayerCrucibleHUD","ResetHUD","Void",Array.Empty<string>(),"ThirdTrialHudRepair","BeforeReleaseHud",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.CharacterView","FulfillVoiceAssignment","Void",Array.Empty<string>(),"EnemyRestorationVoiceRepair","BeforeFulfill",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.CharacterView","FulfillVoiceAssignment","Void",Array.Empty<string>(),"EnemyRestorationVoiceRepair","AfterFulfill",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"InitializeContentSystem","OnInit","Void",new[]{Q+"Frame"},"FourthTrialRuntime","AfterInit",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"QuestAPI","IsQuestStepComplete","System.Boolean",new[]{Q+"Frame",Q+"AssetRefGameQuestStepData"},"FourthTrialEntry","QuestPrefix",true),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"QuantumConditionQuestStepState","ConditionPassedInternal","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"FourthTrialEntry","ConditionPrefix",true),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"InfiniteDungeonDirector","SelectNextPlaylist",Q+"InfiniteDungeonPlaylist",new[]{Q+"Frame"},"FourthTrialEntry","AfterSelectNextPlaylist",false),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.CharacterView","OnUnboundFromEntity","Void",Array.Empty<string>(),"EnemyRestorationVoiceRepair","BeforeUnbound",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.CharacterView","OnReturnedToPool","Void",Array.Empty<string>(),"EnemyRestorationVoiceRepair","BeforeReturned",true),
 new Spec("Il2Cpp__forsaken","Il2CppMoon.Forsaken.EntityView","OnDestroy","Void",Array.Empty<string>(),"EnemyRestorationVoiceRepair","BeforeDestroyed",true),
 // T-042: floor shuffler heal (runs after the third/fourth remap postfixes) and the offering gate.
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"InfiniteDungeonDirector","SelectNextPlaylist",Q+"InfiniteDungeonPlaylist",new[]{Q+"Frame"},"FloorShufflerHeal","AfterSelectNextPlaylist",false),
 new Spec("Il2Cppmoon.quantum.forsaken",Q+"MakeCrucibleOfferingActionData","Execute","System.Boolean",new[]{Q+"Frame",Q+"EntityRef"},"OfferingGate","BeforeExecute",true),
 new Spec("Il2Cpp__forsaken","Il2Cpp.CrucibleAltarInteractableDataAsset","ShowInteractionHint","System.Boolean",new[]{Q+"Frame",Q+"EntityRef",Q+"EntityRef"},"OfferingGate","AfterShowInteractionHint",false)
};
// T-042: every native API the heal and the gate call must exist exactly once with this signature,
// be referenced by the compiled plugin with the same signature, and not be an unstripping stub.
var callees=new[] {
 new Callee(Q+"InfiniteDungeonAPI","GetFloorShuffler",Q+"FloorTypeShuffler*",new[]{Q+"Frame"}),
 new Callee(Q+"InfiniteDungeonAPI","GetState",Q+"InfiniteDungeonStateComponent*",new[]{Q+"Frame"}),
 new Callee(Q+"Core.FrameBase","ResolveList",Q+"Collections.QListInternal*",new[]{Q+"Ptr"}),
 new Callee(Q+"InfiniteDungeonAPI","GetDungeonState",Q+"InfiniteDungeonState",new[]{Q+"Frame"}),
 new Callee(Q+"InfiniteDungeonAPI","GetSelectedPlaylistKey",Q+"AssetRefGameQuestStepData",new[]{Q+"Frame"}),
 new Callee(Q+"InfiniteDungeonAPI","IsPlayerInActiveRun","System.Boolean",new[]{Q+"Frame",Q+"RuntimeCharacterReference"}),
 new Callee(Q+"InfiniteDungeonAPI","IsPlayerInsideCrucibleArea","System.Boolean",new[]{Q+"Frame",Q+"RuntimeCharacterReference"}),
 new Callee(Q+"RuntimeCharacterDataAPI","TryGetCharacterRef","System.Boolean",new[]{Q+"Frame",Q+"PlayerRef",Q+"RuntimeCharacterReference&"}),
 new Callee(Q+"RuntimeCharacterDataAPI","TryGetCharacterRef","System.Boolean",new[]{Q+"Frame",Q+"EntityRef",Q+"RuntimeCharacterReference&"}),
 new Callee(Q+"RuntimeCharacterDataAPI","GetCharacterHero",Q+"EntityRef",new[]{Q+"Frame",Q+"RuntimeCharacterReference"}),
 new Callee(Q+"EntityRefExtensions","ExistsAndNotPendingDestruction","System.Boolean",new[]{Q+"EntityRef",Q+"Frame"}),
 new Callee(Q+"Frame","get_PlayerCount","System.Int32",Array.Empty<string>()),
 new Callee(Q+"InfiniteDungeonFloorData","get_FloorType",Q+"InfiniteDungeonFloorType",Array.Empty<string>()),
 new Callee("Il2Cpp.CrucibleAltarInteractableDataAsset","get_CrucibleRunAlreadyInProgressHint","Il2CppMoon.Forsaken.LocalizedMessage",Array.Empty<string>()),
 new Callee("Il2CppMoon.ViewSynchronization.Player.PlayerViewsAPI","TryGetBoundHud","System.Boolean",new[]{"Il2CppMoon.Forsaken.PlayerHUD&"}),
 new Callee("Il2CppMoon.Forsaken.PlayerHUD","get_Hint","Il2CppMoon.Forsaken.PlayerHint",Array.Empty<string>()),
 new Callee("Il2CppMoon.Forsaken.LocalizedMessageExtensions","GetText","System.String",new[]{"Il2CppMoon.Forsaken.LocalizedMessage","System.String"}),
 new Callee("Il2CppMoon.Forsaken.PlayerHint","Show","Void",new[]{"System.String","System.Single","System.Int32","UnityEngine.AudioClip",
  "Il2CppMoon.Wwise.MoonWwiseTypes.EventReference","Il2CppMoon.Wwise.MoonWwiseTypes.SwitchReference","System.Single"})
};
using var pluginFile=File.OpenRead(args[1]);using var pluginPe=new PEReader(pluginFile);var plugin=pluginPe.GetMetadataReader();
// A signature can exist while its generated implementation only throws.
// Audit every supplied generated assembly referenced by this plugin before
// treating hook/clone method signatures as usable native bridges.
var stubs=new HashSet<string>();
var definitions=new Dictionary<string,int>();
int inspectedDependencies=0;
foreach(var reference in plugin.AssemblyReferences) {
 var dependencyPath=Path.Combine(args[0],plugin.GetString(plugin.GetAssemblyReference(reference).Name)+".dll");
 if(!File.Exists(dependencyPath))continue; // CLR/loader references live elsewhere.
 using var dependencyFile=File.OpenRead(dependencyPath);using var dependencyPe=new PEReader(dependencyFile);
 var dependency=dependencyPe.GetMetadataReader();++inspectedDependencies;
 foreach(var th in dependency.TypeDefinitions)foreach(var mh in dependency.GetTypeDefinition(th).GetMethods()) {
  var method=dependency.GetMethodDefinition(mh);
  var defSig=method.DecodeSignature(provider,(object)null);
  var defKey=provider.GetTypeFromDefinition(dependency,th,0)+"::"+dependency.GetString(method.Name)+"("+string.Join(",",defSig.ParameterTypes)+")->"+defSig.ReturnType;
  definitions[defKey]=definitions.TryGetValue(defKey,out int seen)?seen+1:1;
  if(method.RelativeVirtualAddress==0)continue;
  var il=dependencyPe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
  if(il.Length<5||il[0]!=0x72||(BitConverter.ToInt32(il,1)&unchecked((int)0xff000000))!=0x70000000)continue;
  var message=dependency.GetUserString(MetadataTokens.UserStringHandle(BitConverter.ToInt32(il,1)&0xffffff));
  if(!message.Contains("unstripping failed",StringComparison.Ordinal))continue;
  var sig=method.DecodeSignature(provider,(object)null);
  stubs.Add(provider.GetTypeFromDefinition(dependency,th,0)+"::"+dependency.GetString(method.Name)+"("+string.Join(",",sig.ParameterTypes)+")");
 }
}
// T-115 also uses constructed generic iterator types: the MemberRef scan below
// only handles TypeRef parents. Check their open definitions and both tick hooks.
var midJoinBridges = new[] {
 Q+"StartOfFrameSystem::Update("+Q+"Frame)", Q+"InitializeContentSystem::OnInit("+Q+"Frame)",
 Q+"Core.FrameBase::GetComponentIterator()", Q+"ComponentIterator`1::GetEnumerator()",
 Q+"ComponentIterator`1+Enumerator::MoveNext()", Q+"ComponentIterator`1+Enumerator::get_Current()",
 Q+"EntityComponentPair`1::get_Entity()", Q+"Core.FrameBase::Has("+Q+"EntityRef)",
 Q+"Frame::get_Game()", Q+"MoonQuantumGame::get_IsOffline()"
};
foreach (string bridge in midJoinBridges)
 if (!definitions.Keys.Any(k=>k.StartsWith(bridge+"->",StringComparison.Ordinal)) || stubs.Contains(bridge))
  throw new Exception("T-115 missing or throwing interop bridge: "+bridge);
var resetArea = PluginMethod("CrucibleUnlock.OfferingGate", "ResetViewArea");
if (!pluginPe.GetMethodBody(plugin.GetMethodDefinition(resetArea).RelativeVirtualAddress).GetILBytes().Contains((byte)OpCodes.Ldc_I4_1.Value) ||
    !StaticStores(resetArea).Contains("CrucibleUnlock.OfferingGate._viewAreaAvailable"))
 throw new Exception("T-115 new world must re-arm the offering view area query.");
Console.WriteLine("PASS: T-115 world reset re-arms offering view; tick, hero iteration and mode queries are not throwing stubs.");
int stubFailures=0;
foreach(var mh in plugin.MemberReferences) {
 var method=plugin.GetMemberReference(mh);
 if(method.GetKind()!=MemberReferenceKind.Method||method.Parent.Kind!=HandleKind.TypeReference)continue;
 var sig=method.DecodeMethodSignature(provider,(object)null);
 var key=provider.GetTypeFromReference(plugin,(TypeReferenceHandle)method.Parent,0)+"::"+plugin.GetString(method.Name)+"("+string.Join(",",sig.ParameterTypes)+")";
 if(stubs.Contains(key)){++stubFailures;Console.WriteLine("FAIL: compiled plugin references throwing interop stub "+key);}
}
if(stubFailures!=0){Environment.ExitCode=1;return;}
Console.WriteLine("PASS: throwing interop stub references=0; generated dependencies inspected="+inspectedDependencies+"; PE metadata only.");
var pluginCallees=new HashSet<string>();
foreach(var mh in plugin.MemberReferences) {
 var member=plugin.GetMemberReference(mh);
 if(member.GetKind()!=MemberReferenceKind.Method||member.Parent.Kind!=HandleKind.TypeReference)continue;
 var sig=member.DecodeMethodSignature(provider,(object)null);
 pluginCallees.Add(provider.GetTypeFromReference(plugin,(TypeReferenceHandle)member.Parent,0)+"::"+plugin.GetString(member.Name)+"("+string.Join(",",sig.ParameterTypes)+")->"+sig.ReturnType);
}
foreach(var callee in callees) {
 string key=callee.Type+"::"+callee.Method+"("+string.Join(",",callee.Args)+")->"+callee.Return;
 if(!definitions.TryGetValue(key,out int defined)||defined!=1)throw new Exception("T-042 native API missing or ambiguous in generated assemblies: "+key);
 if(!pluginCallees.Contains(key))throw new Exception("T-042 plugin does not reference the audited native API: "+key);
}
Console.WriteLine("PASS: T-042 "+callees.Length+" native APIs (shuffler pointers, ResolveList(Ptr), dungeon state, player run/area, character refs, HUD hint) exist once, are referenced with exact signatures and are not stubs.");
foreach(var hook in hooks) {
 using var file=File.OpenRead(Path.Combine(args[0],hook.Assembly+".dll"));using var pe=new PEReader(file);var reader=pe.GetMetadataReader();
 var type=reader.TypeDefinitions.Single(t=>provider.GetTypeFromDefinition(reader,t,0)==hook.Type);
 int matches=reader.GetTypeDefinition(type).GetMethods().Count(m=>{
  var d=reader.GetMethodDefinition(m);var s=d.DecodeSignature(provider,(object)null);
  return reader.GetString(d.Name)==hook.Method && s.ReturnType==hook.Return && s.ParameterTypes.SequenceEqual(hook.Args);
 });
 if(matches!=1)throw new Exception("Target ABI mismatch: "+hook.Type+"."+hook.Method);
 var callbackType=plugin.TypeDefinitions.Single(t=>provider.GetTypeFromDefinition(plugin,t,0)=="CrucibleUnlock."+hook.CallbackType);
 var callback=plugin.GetTypeDefinition(callbackType).GetMethods().Single(m=>plugin.GetString(plugin.GetMethodDefinition(m).Name)==hook.Callback);
 var method=plugin.GetMethodDefinition(callback);var sig=method.DecodeSignature(provider,(object)null);
 foreach(var h in method.GetParameters()) {
  var parameter=plugin.GetParameter(h);if(parameter.SequenceNumber==0)continue;
  string name=plugin.GetString(parameter.Name),actual=sig.ParameterTypes[parameter.SequenceNumber-1],expected;
  if(name=="__instance")expected=hook.Type;
  else if(name=="__result")expected=hook.Return+"&";
  else if(name=="__state" && (hook.Callback=="BeforeUpdateKeepers" || hook.Callback=="AfterUpdateKeepers"))
    expected=hook.Prefix?"System.Int32&":"System.Int32";
  else if(name.StartsWith("__") && int.TryParse(name.Substring(2),out int i) && i<hook.Args.Length) {
    expected=hook.Args[i];
    if(hook.Callback=="BeforeSpawn" && name=="__2")expected+="&";
  } else throw new Exception("Unknown callback parameter "+name);
  if(actual!=expected)throw new Exception("Callback ABI mismatch "+hook.Callback+" "+name+": "+actual+" != "+expected);
 }
 if(sig.ReturnType!="Void" && !(hook.Prefix && sig.ReturnType=="System.Boolean"))throw new Exception("Bad callback return type");
 Console.WriteLine("PASS: "+hook.Type+"."+hook.Method+" / "+hook.Callback);
}
int patchCallSites=0;
foreach(var th in plugin.TypeDefinitions) {
 string callerType=provider.GetTypeFromDefinition(plugin,th,0);
 foreach(var mh in plugin.GetTypeDefinition(th).GetMethods()) {
  var mdef=plugin.GetMethodDefinition(mh);
  if(mdef.RelativeVirtualAddress==0)continue;
  string caller=callerType+"."+plugin.GetString(mdef.Name);
  var code=Decode(mh);
  for(int k=0;k<code.Count;k++) {
   if(code[k].Op.OperandType!=OperandType.InlineMethod)continue;
   if(MethodName(MetadataTokens.EntityHandle(code[k].Token))!="CrucibleUnlock.TrialRepairLog.Patch")continue;
   ++patchCallSites;
   int p=k-1;
   while(p>=0 && code[p].Op==OpCodes.Nop)--p;
   if(p<0 || !code[p].Op.Name.StartsWith("ldc.i4",StringComparison.Ordinal))
    throw new Exception("Unrecognized priority IL at TrialRepairLog.Patch in "+caller);
   --p;
   bool dynamicReturn=false;
   string expectedReturn;
   if(p>=0 && code[p].Op==OpCodes.Ldnull) {
    expectedReturn="Void";
    --p;
   } else if(p>=1 && code[p].Op.OperandType==OperandType.InlineMethod &&
             MethodName(MetadataTokens.EntityHandle(code[p].Token))=="System.Type.GetTypeFromHandle" &&
             code[p-1].Op==OpCodes.Ldtoken) {
    expectedReturn=TypeTokenName(code[p-1].Token);
    if(expectedReturn=="System.Void")expectedReturn="Void";
    p-=2;
   } else if(p>=0 && code[p].Op.OperandType==OperandType.InlineMethod &&
             MethodName(MetadataTokens.EntityHandle(code[p].Token)).EndsWith(".get_ReturnType",StringComparison.Ordinal)) {
    dynamicReturn=true;
    expectedReturn="";
   } else {
    throw new Exception("Unrecognized returnType IL at TrialRepairLog.Patch in "+caller);
   }
   if(dynamicReturn)continue;
   string ReadStringOrNull(ref int idx) {
    while(idx>=0 && code[idx].Op==OpCodes.Nop)--idx;
    if(idx>=0 && code[idx].Op==OpCodes.Ldnull){--idx;return null;}
    if(idx>=0 && code[idx].Op==OpCodes.Ldstr){string s=plugin.GetUserString(MetadataTokens.UserStringHandle(code[idx].Token));--idx;return s;}
    return "?";
   }
   string postfixArg=ReadStringOrNull(ref p);
   string prefixArg=ReadStringOrNull(ref p);
   string patchType=null;
   if(p>=1 && code[p].Op.OperandType==OperandType.InlineMethod &&
      MethodName(MetadataTokens.EntityHandle(code[p].Token))=="System.Type.GetTypeFromHandle" &&
      code[p-1].Op==OpCodes.Ldtoken) {
    patchType=TypeTokenName(code[p-1].Token);
    p-=2;
   }
   string targetMethod=null,targetType=null;
   for(int q=p;q>=Math.Max(0,k-45);q--) {
    if(code[q].Op==OpCodes.Ldstr && targetMethod==null) {
     targetMethod=plugin.GetUserString(MetadataTokens.UserStringHandle(code[q].Token));
     int r=q-1;
     if(r>=1 && code[r].Op.OperandType==OperandType.InlineMethod &&
        MethodName(MetadataTokens.EntityHandle(code[r].Token))=="System.Type.GetTypeFromHandle" &&
        code[r-1].Op==OpCodes.Ldtoken) {
      targetType=TypeTokenName(code[r-1].Token);
     }
     break;
    }
   }
   if(targetType!=null && targetMethod!=null) {
    string sigPrefix=targetType+"::"+targetMethod+"(";
    var matchingTypeDefs=definitions.Keys.Where(d=>d.StartsWith(sigPrefix,StringComparison.Ordinal)).ToList();
    if(matchingTypeDefs.Count==0)
     throw new Exception($"TrialRepairLog.Patch target missing in generated assemblies ({caller}): {targetType}.{targetMethod}");
    if(!matchingTypeDefs.Any(d=>d.EndsWith(")->"+expectedReturn,StringComparison.Ordinal)))
     throw new Exception($"TrialRepairLog.Patch returnType mismatch in {caller}: {targetType}.{targetMethod} passed returnType={expectedReturn}, actual generated overload(s): {string.Join(", ",matchingTypeDefs)}");
   }
   if(patchType!=null && patchType.StartsWith("CrucibleUnlock.",StringComparison.Ordinal)) {
    string shortType=patchType.Substring("CrucibleUnlock.".Length);
    foreach(string cb in new[]{prefixArg,postfixArg}.Where(x=>!string.IsNullOrEmpty(x) && x!="?")) {
     var matched=hooks.Where(h=>h.CallbackType==shortType && h.Callback==cb).ToList();
     foreach(var h in matched) {
      if(h.Return!=expectedReturn)
       throw new Exception($"TrialRepairLog.Patch vs hook Spec return mismatch in {caller}: {shortType}.{cb} passed returnType={expectedReturn}, hook Spec expects {h.Return}");
     }
    }
   }
  }
 }
}
Console.WriteLine($"PASS: {patchCallSites} TrialRepairLog.Patch call sites verified against target returnType and hook specs.");
var resources=plugin.ManifestResources.Select(h=>plugin.GetString(plugin.GetManifestResource(h).Name)).ToHashSet();
foreach(string resource in new[]{"NRFW.ThirdTrial.Rooms.json","NRFW.EnemyRestoration.Bindings.json","NRFW.ThirdBowlBlood.layout.json"})
 if(!resources.Contains(resource))throw new Exception("Missing embedded resource "+resource);
if(resources.Count(x=>x.StartsWith("NRFW.ThirdBowlBlood."))!=7)throw new Exception("Third blood resources incomplete");
var main = PluginMethod("CrucibleUnlock.ModMain", "OnUpdate");
var pump = PluginMethod("CrucibleUnlock.EnemyRestorationRuntime", "PumpCurrentViews");
if (!Calls(main).Contains("CrucibleUnlock.EnemyRestorationRuntime.PumpCurrentViews"))
 throw new Exception("Loader OnUpdate does not pump current enemy views.");
if (!Calls(pump).Contains("Il2CppMoon.Forsaken.Core.get_AssetCtx"))
 throw new Exception("View pump does not read the official current resolver.");
if (!Calls(pump).Contains("Il2CppMoon.Forsaken.Core.get_ResourceManager"))
 throw new Exception("View pump does not bind the simulation snapshot to the current resource manager.");
var viewEnsure=PluginMethod("CrucibleUnlock.EnemyRestorationViews", "Ensure");
if(Calls(viewEnsure).Contains("Il2CppQuantum.EntityViewData..ctor"))
 throw new Exception("Unity view registration constructs a second simulation data object.");
var rootChecks=Calls(PluginMethod("CrucibleUnlock.EnemyRestorationViews","VerifyRoot"));
if(!rootChecks.Contains("UnityEngine.GameObject.GetComponent") ||
 !rootChecks.Any(c=>c.EndsWith(".TryCast<Il2CppMoon.Forsaken.EntityView>")) ||
 !rootChecks.Any(c=>c.EndsWith(".TryCast<Il2CppMoon.Forsaken.HumanoidEnemyView>")))
 throw new Exception("Enemy prefab root lacks native EntityView and HumanoidEnemyView component validation.");
Console.WriteLine("PASS: enemy prefab roots validate native EntityView and HumanoidEnemyView through non-generic Unity GetComponent.");
var weaponEnsure = PluginMethod("CrucibleUnlock.EnemyRestorationWeaponViews", "Ensure");
var weaponSignature = plugin.GetMethodDefinition(weaponEnsure).DecodeSignature(provider,(object)null);
if (!weaponSignature.ParameterTypes.SequenceEqual(new[]{"Il2Cpp.RuntimeAssetResolutionContext","CrucibleUnlock.EnemyRestorationCatalog",Q+"EnemyWeaponData[]","System.Boolean"}) ||
    !Calls(pump).Contains("CrucibleUnlock.EnemyRestorationWeaponViews.Ensure"))
 throw new Exception("Main-thread pump does not require canonical private weapon wrappers before readiness.");
var weaponType=plugin.TypeDefinitions.Single(t=>provider.GetTypeFromDefinition(plugin,t,0)=="CrucibleUnlock.EnemyRestorationWeaponViews");
var weaponCalls=plugin.GetTypeDefinition(weaponType).GetMethods().Where(h=>plugin.GetMethodDefinition(h).RelativeVirtualAddress!=0).SelectMany(Calls).ToArray();
if(weaponCalls.Contains(Q+"EnemyWeaponData..ctor") || weaponCalls.Any(c=>c.EndsWith(".LoadOpResult")))
 throw new Exception("Unity private weapon registration constructs simulation data or activates a prefab while loading.");
var weaponRootChecks=Calls(PluginMethod("CrucibleUnlock.EnemyRestorationWeaponViews","VerifyRoot"));
if(!weaponRootChecks.Contains("UnityEngine.GameObject.GetComponent") ||
 !weaponRootChecks.Any(c=>c.EndsWith(".TryCast<Il2Cpp.EnemyWeaponView>")))
 throw new Exception("Private weapon root is not validated through native EnemyWeaponView.");
Console.WriteLine("PASS: private weapon wrappers require canonical simulation data and native item roots; no duplicate data or activating load result.");
// T-077: repaired action wrappers must instantiate concrete ActionDataAsset subclasses
// (ActionDataAsset/CommonActionDataAsset/MeleeAttackDataBaseAsset/AnimatedActionDataBaseAsset
// are abstract in IL2CPP global-metadata.dat even though Il2CppInterop strips abstract on proxies).
var actionEnsure = PluginMethod("CrucibleUnlock.EnemyRestorationActionViews", "Ensure");
var actionSignature = plugin.GetMethodDefinition(actionEnsure).DecodeSignature(provider,(object)null);
if (!actionSignature.ParameterTypes.SequenceEqual(new[]{"Il2Cpp.RuntimeAssetResolutionContext","CrucibleUnlock.EnemyRestorationCatalog",Q+"ActionData[]","System.Boolean"}) ||
    !Calls(pump).Contains("CrucibleUnlock.EnemyRestorationActionViews.Ensure"))
 throw new Exception("Main-thread pump does not require canonical repaired action wrappers before readiness.");
var actionViewType=plugin.TypeDefinitions.Single(t=>provider.GetTypeFromDefinition(plugin,t,0)=="CrucibleUnlock.EnemyRestorationActionViews");
var actionViewCalls=plugin.GetTypeDefinition(actionViewType).GetMethods().Where(h=>plugin.GetMethodDefinition(h).RelativeVirtualAddress!=0).SelectMany(Calls).ToArray();
if(!actionViewCalls.Contains("UnityEngine.ScriptableObject.CreateInstance<Il2Cpp.MeleeAttackDataAsset>"))
 throw new Exception("Repaired action wrappers do not instantiate concrete MeleeAttackDataAsset.");
var forbiddenAbstractAssets=new HashSet<string>(StringComparer.Ordinal){
 "UnityEngine.ScriptableObject.CreateInstance<Il2Cpp.AssetBase>",
 "UnityEngine.ScriptableObject.CreateInstance<Il2Cpp.CommonActionDataAsset>",
 "UnityEngine.ScriptableObject.CreateInstance<Il2Cpp.ActionDataAsset>",
 "UnityEngine.ScriptableObject.CreateInstance<Il2Cpp.MeleeAttackDataBaseAsset>",
 "UnityEngine.ScriptableObject.CreateInstance<Il2Cpp.AnimatedActionDataCommonAsset>",
 "UnityEngine.ScriptableObject.CreateInstance<Il2Cpp.AnimatedActionDataBaseAsset>"};
foreach(var th in plugin.TypeDefinitions) {
 string ownerName=provider.GetTypeFromDefinition(plugin,th,0);
 foreach(var mh in plugin.GetTypeDefinition(th).GetMethods()) {
  var md=plugin.GetMethodDefinition(mh);
  if(md.RelativeVirtualAddress==0)continue;
  foreach(string call in Calls(mh))
   if(forbiddenAbstractAssets.Contains(call))
    throw new Exception("Plugin instantiates abstract IL2CPP ScriptableObject wrapper in "+ownerName+"."+plugin.GetString(md.Name)+": "+call);
 }
}
Console.WriteLine("PASS: T-077 repaired action wrappers use concrete ActionDataAsset subclasses; zero CreateInstance calls on abstract IL2CPP ActionDataAsset/AssetBase types.");
foreach(string dynamicViewType in new[]{"EnemyRestorationViews","EnemyRestorationWeaponViews","EnemyRestorationActionViews"}) {
 var dvType=plugin.TypeDefinitions.Single(t=>provider.GetTypeFromDefinition(plugin,t,0)=="CrucibleUnlock."+dynamicViewType);
 var dvCalls=plugin.GetTypeDefinition(dvType).GetMethods().Where(h=>plugin.GetMethodDefinition(h).RelativeVirtualAddress!=0).SelectMany(Calls).ToArray();
 if(dvCalls.Any(c=>c.Contains("List`1<"+Q+"AssetObject>.Add",StringComparison.Ordinal)||c.Contains("List`1<"+Q+"AssetObject>.RemoveAt",StringComparison.Ordinal)))
  throw new Exception("T-163: dynamic view module mutates static ctx.m_allAssets list: "+dynamicViewType);
}
if(!Calls(pump).Contains("CrucibleUnlock.EnemyRestorationRuntime.RetireBoundViews"))
 throw new Exception("T-163: PumpCurrentViews must retire bound views on a new simulation snapshot for the same resolver.");
var retireCalls=Calls(PluginMethod("CrucibleUnlock.EnemyRestorationRuntime","RetireBoundViews"));
foreach(string dynamicViewType in new[]{"EnemyRestorationViews","EnemyRestorationWeaponViews","EnemyRestorationActionViews"})
 if(!retireCalls.Contains("CrucibleUnlock."+dynamicViewType+".RetireContext"))
  throw new Exception("T-163: RetireBoundViews does not retire "+dynamicViewType);
Console.WriteLine("PASS: T-163 dynamic enemy views/weapons/actions never mutate static ctx.m_allAssets, and PumpCurrentViews retires all three on session re-entry.");
foreach(string helper in new[]{"EnemyRestorationKeeperWeaponViews","EnemyRestorationReactionViews"})
 if(!Calls(pump).Contains("CrucibleUnlock."+helper+".Ensure"))
  throw new Exception("Pump does not gate animation source readiness: "+helper);
var animationInstall = Calls(PluginMethod("CrucibleUnlock.EnemyRestorationRuntime","Install"));
if(!animationInstall.Contains("CrucibleUnlock.EnemyRestorationActionHooks.Install"))
 throw new Exception("Animation hooks not installed within enemy module transaction.");
var ownerCalls=Calls(PluginMethod("CrucibleUnlock.EnemyRestorationOwnerScope","TryGetProfile"));
if(!ownerCalls.Contains(Q+"EntityRefExtensions.Get<"+Q+"NpcAttachmentComponent>") ||
 ownerCalls.Any(c=>c.Contains("Frame")&&c.EndsWith(".Get<"+Q+"NpcAttachmentComponent>")) ||
 ownerCalls.Contains(Q+"NpcAttachmentComponent..ctor") || ownerCalls.Any(c=>c.EndsWith(".get_QuantumAsset")))
 throw new Exception("Enemy owner proof does not use current native attachment pointers.");
foreach(string callback in new[]{"BeforeItemAssetResolved","AfterGetActionView","BeforeHumanoidReturned","BeforeEntityDestroyed","AfterItemViewInstantiated"}) {
 var handle=PluginMethod("CrucibleUnlock.EnemyRestorationActionHooks",callback);
 var definition=plugin.GetMethodDefinition(handle);
 if((definition.ImplAttributes & System.Reflection.MethodImplAttributes.NoInlining)==0 ||
 pluginPe.GetMethodBody(definition.RelativeVirtualAddress).GetILBytes().Length>120)
  throw new Exception("Animation detour callback is not short and isolated: "+callback);
}
var animationHooks=plugin.TypeDefinitions.Single(t=>provider.GetTypeFromDefinition(plugin,t,0)=="CrucibleUnlock.EnemyRestorationActionHooks");
var helperCalls=plugin.GetTypeDefinition(animationHooks).GetMethods().Where(h=>plugin.GetMethodDefinition(h).RelativeVirtualAddress!=0).SelectMany(Calls).ToArray();
if(!helperCalls.Contains("System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod"))
 throw new Exception("Animation hooks lack startup helper compilation.");
foreach(string type in new[]{"EnemyRestorationActionHooks","EnemyRestorationActionViews","EnemyRestorationActionViewBridge","EnemyRestorationKeeperWeaponViews","EnemyRestorationReactionViews","EnemyRestorationOwnerScope","EnemyRestorationAudioDiagnostics"}) {
 var h=plugin.TypeDefinitions.Single(t=>provider.GetTypeFromDefinition(plugin,t,0)=="CrucibleUnlock."+type);
 var calls=plugin.GetTypeDefinition(h).GetMethods().Where(m=>plugin.GetMethodDefinition(m).RelativeVirtualAddress!=0).SelectMany(Calls);
 if(calls.Any(c=>c.Contains("Il2Cpp")&&c.EndsWith(".GetEnumerator")))
  throw new Exception("Animation helper traverses a native enumerator: "+type);
}
var keeperEquipCalls=Calls(PluginMethod("CrucibleUnlock.EnemyRestorationKeeperWeaponViews","TryEquip"));
int keeperParent=keeperEquipCalls.IndexOf("UnityEngine.Transform.SetParent");
// C# emits the base virtual slot; its generated wrapper uses
// il2cpp_object_get_virtual_method to reach the native weapon override.
int keeperInit=keeperEquipCalls.FindIndex(c=>c=="Il2CppMoon.Forsaken.EnemyItemView.OnInstantiatedFromPool" ||
 c=="Il2Cpp.EnemyWeaponView.OnInstantiatedFromPool");
int keeperCallback=keeperEquipCalls.IndexOf("Il2CppMoon.Forsaken.HumanoidEnemyView.OnItemViewInstantiated");
if(keeperParent<0 || keeperInit<keeperParent || keeperCallback<keeperInit ||
 !keeperEquipCalls.Contains("CrucibleUnlock.EnemyRestorationKeeperWeaponViews.VerifyMeleeEffects"))
 throw new Exception("Keeper clone is not parented before native initialization/equipment with effect-owner readback.");
var audioCalls=Calls(PluginMethod("CrucibleUnlock.EnemyRestorationAudioDiagnostics","ObserveEquipment"));
if(!audioCalls.Contains("CrucibleUnlock.EnemyRestorationOwnerScope.TryGetProfile") ||
 audioCalls.Any(c=>c.StartsWith("Il2Cpp")&&(c.Contains(".set_")||c.EndsWith(".PlaySound")||c.EndsWith(".PostEvent"))))
 throw new Exception("Audio wiring diagnostics lack private owner proof or mutate native audio state.");
Console.WriteLine("PASS: keeper/reaction readiness, native owner proof, five short NoInlining callbacks, helper preparation, clone parenting and scoped read-only audio diagnostics.");
var viewSignature=plugin.GetMethodDefinition(viewEnsure).DecodeSignature(provider,(object)null);
if(!viewSignature.ParameterTypes.SequenceEqual(new[]{"Il2Cpp.RuntimeAssetResolutionContext","CrucibleUnlock.EnemyRestorationCatalog",Q+"EntityViewData[]"}))
 throw new Exception("Unity view registration does not require the canonical simulation views.");
var initCalls=Calls(PluginMethod("CrucibleUnlock.ThirdTrialRuntime","AfterInit"));
int storagePosition=initCalls.IndexOf("CrucibleUnlock.ThirdTrialStoragePolicy.Ensure");
int playlistPosition=initCalls.IndexOf("CrucibleUnlock.ThirdTrialRuntime.EnsurePlaylist");
int publishPosition=initCalls.IndexOf("CrucibleUnlock.EnemyRestorationRuntime.PublishSimulationViews");
if(storagePosition<0 || playlistPosition<=storagePosition || publishPosition<=playlistPosition)
 throw new Exception("Canonical views are not published after storage and playlist initialization.");
var runtime = plugin.TypeDefinitions.Single(t => provider.GetTypeFromDefinition(plugin,t,0)=="CrucibleUnlock.EnemyRestorationRuntime");
if (plugin.GetTypeDefinition(runtime).GetMethods().Any(m => plugin.GetString(plugin.GetMethodDefinition(m).Name)=="BeforeResolutionUpdate"))
 throw new Exception("Unused resolver Update callback remains.");
Console.WriteLine("PASS: loader OnUpdate calls current-view pump; pump reads Core.AssetCtx; unused resolver Update callback removed.");
Console.WriteLine("PASS: canonical simulation views required by Unity; no second EntityViewData construction; snapshot published after full bootstrap; current manager read.");
var spawnType=plugin.TypeDefinitions.Single(t=>provider.GetTypeFromDefinition(plugin,t,0)=="CrucibleUnlock.ThirdTrialSpawning");
var spawnCalls=plugin.GetTypeDefinition(spawnType).GetMethods()
 .Where(h=>plugin.GetMethodDefinition(h).RelativeVirtualAddress!=0).SelectMany(Calls).ToArray();
foreach(string component in new[]{"IdentityComponent","IntegrationGroupComponent","DynamicSpawnerComponent","DynamicNpcSpawnerComponent"}) {
 string generic="<"+Q+component+">";
 if(spawnCalls.Any(c=>c==Q+"Core.FrameBase.Get"+generic || c==Q+"FrameBase.Get"+generic || c==Q+"Frame.Get"+generic))
  throw new Exception("Spawner uses boxed component Get instead of official component pointer: "+component);
 if(!spawnCalls.Contains(Q+"EntityRefExtensions.Get"+generic))
  throw new Exception("Spawner lacks official component pointer read: "+component);
}
if(spawnCalls.Contains(Q+"DynamicSpawnerComponent..ctor") || spawnCalls.Contains(Q+"DynamicNpcSpawnerComponent..ctor"))
 throw new Exception("Spawner wraps raw component memory as a boxed IL2CPP object.");
if(Calls(PluginMethod("CrucibleUnlock.ThirdTrialSpawning","GeneratedEntryMatches"))
 .Any(c=>c.Contains("QListPtr") && (c.EndsWith(".op_Equality") || c.EndsWith(".op_Inequality"))))
 throw new Exception("Generated entry null guard invokes native QListPtr equality with a null object.");
Console.WriteLine("PASS: spawner reads four component pointers through official EntityRefExtensions.Get; no boxed Frame.Get component reads or raw-pointer object wrappers.");
// T-089 (2026-12-03 playtest: access violation in the runtime on the first Keepers diagnostic line,
// which no try/catch can stop): the Keepers code reads native components only through
// ComponentTypeId index + Frame.GetPointer. No managed generic over a component struct
// (Frame.TryGet<T>, Frame.Get<T>, EntityRefExtensions.Has<T>/Get<T>) may be compiled into it.
// Frame.TryGet<TransformComponent> is the one form already proven in play (Warrick phase-2 repair).
// Allowed: the forms already proven in play (round-1 spawner proof and layout reads, Warrick transform).
var keeperGenericAllowed=new HashSet<string>(StringComparer.Ordinal){
 "System.Runtime.InteropServices.Marshal.OffsetOf<"+Q+"AiControllerComponent>",
 "System.Runtime.InteropServices.Marshal.OffsetOf<"+Q+"AiCoordinatorComponent>"};
var keeperCalls=plugin.TypeDefinitions
 .Where(t=>{string tn=provider.GetTypeFromDefinition(plugin,t,0);return tn.StartsWith("CrucibleUnlock.FourthKeepersRuntime",StringComparison.Ordinal)||tn.StartsWith("CrucibleUnlock.BossRoomEncounterRuntime",StringComparison.Ordinal);})
 .SelectMany(t=>plugin.GetTypeDefinition(t).GetMethods())
 .Where(h=>plugin.GetMethodDefinition(h).RelativeVirtualAddress!=0).SelectMany(Calls).Distinct().ToList();
var keeperGenericReads=keeperCalls
 .Where(c=>c.Contains("Component>",StringComparison.Ordinal) && !c.EndsWith("<"+Q+"TransformComponent>",StringComparison.Ordinal) && !keeperGenericAllowed.Contains(c))
 .OrderBy(c=>c,StringComparer.Ordinal).ToList();
// Character/Health/spawner components are projected as Il2CppSystem.ValueType wrapper classes. Calling a
// property on one through a T* (p->X) reads the native header as an object reference: a FailFast in
// the runtime (the 2026-12-03 crash). Only real ExplicitLayout component structs may expose members here.
var keeperRealStructs=new HashSet<string>(StringComparer.Ordinal){"AiCoordinatorComponent","AiControllerComponent",
 "ActionComponent","DamageResolverComponent","PawnComponent","TransformComponent"};
var keeperWrapperMembers=keeperCalls
 .Select(c=>System.Text.RegularExpressions.Regex.Match(c,@"^Il2CppQuantum\.(\w+Component)\.(get|set)_\w+$"))
 .Where(m=>m.Success && !keeperRealStructs.Contains(m.Groups[1].Value)).Select(m=>m.Value)
 .OrderBy(c=>c,StringComparer.Ordinal).ToList();
foreach(var c in keeperGenericReads)Console.WriteLine("FAIL: T-089 Keepers code uses a managed generic over a native component: "+c);
foreach(var c in keeperWrapperMembers)Console.WriteLine("FAIL: T-089 Keepers code calls a member of a wrapper-class component (pointer dereference crashes the runtime): "+c);
if(keeperGenericReads.Count+keeperWrapperMembers.Count!=0)
 throw new Exception("T-089 Keepers component audit failed: "+keeperGenericReads.Count+" generic read(s), "+keeperWrapperMembers.Count+" wrapper member call(s).");
Console.WriteLine("PASS: T-089 Keepers code reads native components through the index path or proven forms only, and touches no member of a wrapper-class component.");
string fightStateKey=Q+"BossBattleDirector::SetAvailableForFightStateOnEnemy("+Q+"Frame,"+Q+"EntityRef,System.Boolean)->Void";
if(!definitions.TryGetValue(fightStateKey,out int fightStateDefs)||fightStateDefs!=1)
 throw new Exception("T-089 native fight-state API missing or ambiguous in generated assemblies: "+fightStateKey);
if(!keeperCalls.Contains(Q+"BossBattleDirector.SetAvailableForFightStateOnEnemy"))
 throw new Exception("T-089 Keepers code does not call BossBattleDirector.SetAvailableForFightStateOnEnemy.");
if(!Calls(PluginMethod("CrucibleUnlock.FourthKeepersRuntime","AfterUpdateKeepers")).Contains("CrucibleUnlock.FourthKeepersRuntime.HandlePhaseTwoWake"))
 throw new Exception("T-089 AfterUpdateKeepers does not re-enable phase-2 keepers fight state on transition.");
Console.WriteLine("PASS: T-089 Keepers fight-state wake-up uses BossBattleDirector.SetAvailableForFightStateOnEnemy (single generated definition, non-stub) and runs on phase 1 -> 2 in AfterUpdateKeepers.");
foreach(var bossRoomApi in new[]{
 Q+"BossEnemySpawnerOverride::get_SpawnAsReadyForCombat()->System.Boolean",
 Q+"AttachmentAPI+NpcData::GetNpcInstanceData("+Q+"Frame,"+Q+"EntityRef)->"+Q+"NpcInstanceData",
 Q+"ConditionCollection::ConditionPassed("+Q+"Frame,"+Q+"EntityRef)->System.Boolean",
 Q+"BossBattleDirector::OnEnterPending("+Q+"Frame)->Void",
 Q+"BossBattleDirector::AllAssociatedEnemiesHaveDied("+Q+"Frame)->System.Boolean",
 Q+"SpawningAPI::SpawnEntity("+Q+"Frame,"+Q+"EntityRef,"+Q+"AssetRefNpcData,"+Q+"EnemyDifficulty,System.Boolean)->"+Q+"EntityRef",
 Q+"SpawningAPI::SnapPositionToGround("+Q+"Frame,Il2CppPhoton.Deterministic.FPVector3)->Il2CppPhoton.Deterministic.FPVector3",
 Q+"NpcSpawnerData::DestroyAllMinions("+Q+"Frame,"+Q+"EntityRef)->Void",
 Q+"BossBattleAPI::TryGetBossBattle("+Q+"Frame,System.Int32,"+Q+"BossBattleDirector&)->System.Boolean",
 Q+"StatsSystemUtility::IsInvincible("+Q+"Frame,"+Q+"EntityRef)->System.Boolean"
}) {
 if(!definitions.TryGetValue(bossRoomApi,out int apiDefs)||apiDefs!=1)
  throw new Exception("T-089 Boss Room native API missing or ambiguous in generated assemblies: "+bossRoomApi);
}
if(!hooks.Any(h=>h.Type==Q+"BossEnemySpawnerOverride"&&h.Method=="OnUpdateEntityInstance"&&h.CallbackType=="BossRoomEncounterRuntime"&&h.Callback=="BeforeBossSpawnerUpdate"))
 throw new Exception("BossRoomEncounterRuntime must hook BossEnemySpawnerOverride.OnUpdateEntityInstance.");
if(keeperCalls.Any(c=>c.StartsWith(Q+"Core.FrameBase.ResolveList<",StringComparison.Ordinal)))
 throw new Exception("T-089 Keepers code calls generic FrameBase.ResolveList<T> instead of non-generic ResolveList(Ptr).");
Console.WriteLine("PASS: T-089 Keepers & generalized Boss Room native APIs + BossEnemySpawnerOverride hook verified; no generic ResolveList<T> call exists.");
Console.WriteLine("PASS: generated entry null guard does not call native QListPtr equality.");
var startupCalls=Calls(PluginMethod("CrucibleUnlock.ModMain","OnLateInitializeMelon"));
int entryInstall=startupCalls.IndexOf("CrucibleUnlock.ThirdTrialEntry.Install");
int restorationInstall=startupCalls.IndexOf("CrucibleUnlock.EnemyRestorationRuntime.Install");
foreach(var helper in new[]{"ThirdTrialHudRepair","EnemyRestorationVoiceRepair"}) {
 int early=startupCalls.IndexOf("CrucibleUnlock."+helper+".PrepareHelpers");
 var local=Calls(PluginMethod("CrucibleUnlock."+helper,"Install"));
 if(entryInstall<0 || early<=entryInstall || restorationInstall<=early ||
    local.IndexOf("CrucibleUnlock."+helper+".PrepareHelpers")<0 ||
    local.IndexOf("CrucibleUnlock."+helper+".PrepareHelpers")>=local.IndexOf("CrucibleUnlock.TrialRepairLog.Patch") ||
    !(Calls(PluginMethod("CrucibleUnlock."+helper,"PrepareHelpers")).Contains("System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod") ||
      (helper=="EnemyRestorationVoiceRepair" && Calls(PluginMethod("CrucibleUnlock."+helper,"PrepareHelpers")).Contains("CrucibleUnlock."+helper+".Prepare") &&
       Calls(PluginMethod("CrucibleUnlock."+helper,"Prepare")).Contains("System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod"))))
  throw new Exception("Missing full early/local helper preflight: "+helper);
 var th=plugin.TypeDefinitions.Single(t=>provider.GetTypeFromDefinition(plugin,t,0)=="CrucibleUnlock."+helper);
 var calls=plugin.GetTypeDefinition(th).GetMethods().Where(m=>plugin.GetMethodDefinition(m).RelativeVirtualAddress!=0).SelectMany(Calls).ToArray();
 if(calls.Any(c=>c.StartsWith("Il2Cpp",StringComparison.Ordinal)&&c.EndsWith(".GetEnumerator")))
  throw new Exception("R15 helper traverses a native enumerator: "+helper);
 if(calls.Any(c=>c.StartsWith("Il2Cpp")&&(c.EndsWith(".PlaySound")||c.EndsWith(".PostEvent"))))
  throw new Exception("R15 helper forces sound playback: "+helper);
 foreach(var callback in hooks.Where(h=>h.CallbackType==helper).Select(h=>h.Callback).Distinct()) {
  var mh=PluginMethod("CrucibleUnlock."+helper,callback);
  var d=plugin.GetMethodDefinition(mh);
  if((d.ImplAttributes & System.Reflection.MethodImplAttributes.NoInlining)==0 || pluginPe.GetMethodBody(d.RelativeVirtualAddress).GetILBytes().Length>128)
   throw new Exception("R15 callback must be short NoInlining: "+helper+"."+callback);
 }
}
if(!animationInstall.Contains("CrucibleUnlock.EnemyRestorationVoiceRepair.Install") ||
 !Calls(PluginMethod("CrucibleUnlock.EnemyRestorationVoiceRepair","Apply")).Contains("CrucibleUnlock.EnemyRestorationOwnerScope.TryGetProfile"))
 throw new Exception("Voice helper installation lacks module transaction or exact private owner proof.");
Console.WriteLine("PASS: new HUD/voice hooks have full early and repeated local helper preflight, short NoInlining callbacks, scoped owner proof; no native enumerators or forced sound playback.");
// T-042 install order and shape: after every existing hook/preflight, local preflight before Patch,
// short NoInlining callbacks, no wrapper around the throwing shuffler code, no generic QListPtr resolve.
int groundInstall=startupCalls.IndexOf("CrucibleUnlock.BrokenVowGroundMark.Install");
int healInstall=startupCalls.IndexOf("CrucibleUnlock.FloorShufflerHeal.Install");
int gateInstall=startupCalls.IndexOf("CrucibleUnlock.OfferingGate.Install");
if(groundInstall<0 || healInstall<=groundInstall || gateInstall<=healInstall)
 throw new Exception("T-042 heal/gate must install after every existing hook (BrokenVowGroundMark) in loader order.");
foreach(var helper in new[]{"FloorShufflerHeal","OfferingGate"}) {
 var local=Calls(PluginMethod("CrucibleUnlock."+helper,"Install"));
 int prepare=local.IndexOf("CrucibleUnlock."+helper+".PrepareHelpers"), patch=local.IndexOf("CrucibleUnlock.TrialRepairLog.Patch");
 if(prepare<0 || patch<0 || prepare>patch || !Calls(PluginMethod("CrucibleUnlock."+helper,"PrepareHelpers")).Contains("System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod"))
  throw new Exception("T-042 helper preflight must precede Patch: "+helper);
 foreach(var callback in hooks.Where(h=>h.CallbackType==helper).Select(h=>h.Callback).Distinct()) {
  var d=plugin.GetMethodDefinition(PluginMethod("CrucibleUnlock."+helper,callback));
  if((d.ImplAttributes & System.Reflection.MethodImplAttributes.NoInlining)==0 || pluginPe.GetMethodBody(d.RelativeVirtualAddress).GetILBytes().Length>128)
   throw new Exception("T-042 callback must be short NoInlining: "+helper+"."+callback);
 }
 var th=plugin.TypeDefinitions.Single(t=>provider.GetTypeFromDefinition(plugin,t,0)=="CrucibleUnlock."+helper);
 var calls=plugin.GetTypeDefinition(th).GetMethods().Where(m=>plugin.GetMethodDefinition(m).RelativeVirtualAddress!=0).SelectMany(Calls).ToArray();
 if(calls.Any(c=>c.Contains("ResolveList<")))
  throw new Exception("T-042 helper uses the generic QListPtr ResolveList path: "+helper);
}
// T-042 review: an upstream install failure must not skip the heal or the gate, so their call sites in
// OnLateInitializeMelon lie outside every try block that holds BrokenVowGroundMark.Install (the last view install).
var startupHandle=PluginMethod("CrucibleUnlock.ModMain","OnLateInitializeMelon");
var startupSites=CallSites(startupHandle);
var startupRegions=pluginPe.GetMethodBody(plugin.GetMethodDefinition(startupHandle).RelativeVirtualAddress).ExceptionRegions;
int groundSite=startupSites.Single(s=>s.Name=="CrucibleUnlock.BrokenVowGroundMark.Install").Offset;
foreach(string install in new[]{"CrucibleUnlock.FloorShufflerHeal.Install","CrucibleUnlock.OfferingGate.Install"}) {
 int site=startupSites.Single(s=>s.Name==install).Offset;
 if(startupRegions.Any(r=>r.TryOffset<=groundSite && groundSite<r.TryOffset+r.TryLength && r.TryOffset<=site && site<r.TryOffset+r.TryLength))
  throw new Exception("T-042: "+install+" shares a try block with the upstream installs; an earlier failure would skip it.");
}
// No per-call latch: every static field the simulation-thread entry reads to decide whether to act (the guard
// that gates frame writes or refusals) is written only by Install and the quit-time stop, never during play.
foreach(var (helper,entry) in new[]{("FloorShufflerHeal","AfterSelectNextPlaylist"),("OfferingGate","Gate")}) {
 var guards=StaticLoads(PluginMethod("CrucibleUnlock."+helper,entry)).Where(f=>f.StartsWith("CrucibleUnlock."+helper+".")).Distinct().ToArray();
 if(guards.Length==0)throw new Exception("T-042: "+helper+"."+entry+" has no install guard.");
 var th=plugin.TypeDefinitions.Single(t=>provider.GetTypeFromDefinition(plugin,t,0)=="CrucibleUnlock."+helper);
 foreach(var mh in plugin.GetTypeDefinition(th).GetMethods()) {
  var md=plugin.GetMethodDefinition(mh);string name=plugin.GetString(md.Name);
  if(md.RelativeVirtualAddress==0 || name=="Install" || name=="StopWithoutNativeReads")continue;
  foreach(string guard in guards)
   if(StaticStores(mh).Contains(guard))
    throw new Exception("T-042: "+helper+"."+name+" writes "+guard+" during play (simulation behaviour would depend on process history).");
 }
}
if(!Calls(PluginMethod("CrucibleUnlock.FloorShufflerHeal","Heal")).Contains("CrucibleUnlock.FloorShufflerPolicy.TryHeal"))
 throw new Exception("T-042: the heal does not go through the per-generation FloorShufflerPolicy.TryHeal.");
Console.WriteLine("PASS: T-042 heal/gate installs sit outside the upstream install try block; simulation entry guards are written only by Install/Stop (no per-call latch); heal uses TryHeal.");
var userStrings=new List<string>();
for(var us=MetadataTokens.UserStringHandle(1);!us.IsNil;us=plugin.GetNextHandle(us))userStrings.Add(plugin.GetUserString(us));
if(userStrings.Contains("g__SetActive"))throw new Exception("T-089: plugin still references the incomplete native g__SetActive helper instead of BossBattleDirector.SetAvailableForFightStateOnEnemy.");
foreach(string forbidden in new[]{"FinishGenerating","UpdateShufflesAfterRun","ReadNextToAppendToPlaylist","TryRemoveChunk","UpdateGenerating"})
 if(userStrings.Contains(forbidden))throw new Exception("T-042: plugin names throwing native shuffler code as a hook target: "+forbidden);
if(!userStrings.Contains("SelectNextPlaylist") || !userStrings.Contains("Execute") || !userStrings.Contains("ShowInteractionHint"))
 throw new Exception("T-042 hook target names missing.");
Console.WriteLine("PASS: T-042 heal/gate install after existing hooks with local preflight, short NoInlining callbacks, raw ResolveList(Ptr) only, and no hook names on FinishGenerating/shuffler/UpdateGenerating.");
// T-043: every simulation-side decision (quest/condition/remap/rule/spawn/readiness) must be a
// function of the Frame passed in. Walk the plugin's own call graph (call/callvirt/newobj/ldftn)
// from each root and fail on Unity view readiness, native object identity (get_Pointer),
// pointer-keyed process sets, or Unity/view-side statics. Delegates are not followed, so the
// runtime readiness entry points are roots themselves.
var simulationRoots=new (string Type,string Method)[]{
 ("ThirdTrialEntry","QuestPrefix"),("ThirdTrialEntry","ConditionPrefix"),("ThirdTrialEntry","AfterSelectNextPlaylist"),
 ("FourthTrialEntry","QuestPrefix"),("FourthTrialEntry","ConditionPrefix"),("FourthTrialEntry","AfterSelectNextPlaylist"),
 ("ThirdTrialRuntime","BeforeRuleUpdate"),("ThirdTrialSpawning","BeforeSpawn"),
 ("BossRoomEncounterRuntime","BeforeBossSpawnerUpdate"),("BossRoomEncounterRuntime","BeforeStaticTrySpawn"),("BossRoomEncounterRuntime","AfterBossEnterPending"),
 ("FourthKeepersRuntime","BeforeUpdateKeepers"),("FourthKeepersRuntime","AfterUpdateKeepers"),("FourthKeepersRuntime","BeforeRuleUpdate"),
 ("ThirdTrialRuntime","IsFrameReady"),("FourthTrialRuntime","IsFrameReady"),
 ("ThirdTrialRuntime","ResolveReadyPlaylist"),("FourthTrialRuntime","ResolveReadyPlaylist"),
 ("ThirdTrialRuntime","TryGetNpc"),("EnemyRestorationRuntime","TryGetNpc")};
var forbiddenCalls=new Func<string,bool>[]{
 c=>c.EndsWith(".get_CurrentViewsReady",StringComparison.Ordinal),
 c=>c=="CrucibleUnlock.EnemyRestorationRuntime.IsSimulationViewsReady",
 c=>c.EndsWith(".get_Pointer",StringComparison.Ordinal),
 c=>c.StartsWith("Il2CppMoon.Forsaken.Core.",StringComparison.Ordinal),
 c=>c.StartsWith("UnityEngine.",StringComparison.Ordinal),
 c=>c.StartsWith("System.Diagnostics.Stopwatch",StringComparison.Ordinal)};
var forbiddenFields=new HashSet<string>(StringComparer.Ordinal){"ReadyStorages","OwnedPlaylists","CreatedPlaylists","ViewSnapshots","_currentViewsReady","_readyViewManager"};
var simulationVisited=new HashSet<MethodDefinitionHandle>();
var simulationQueue=new Queue<(MethodDefinitionHandle Handle,string Root)>();
foreach(var root in simulationRoots)simulationQueue.Enqueue((PluginMethod("CrucibleUnlock."+root.Type,root.Method),root.Type+"."+root.Method));
var simulationViolations=new List<string>();
var simulationReferences=new HashSet<string>(StringComparer.Ordinal);
while(simulationQueue.Count>0) {
 var (handle,root)=simulationQueue.Dequeue();
 if(!simulationVisited.Add(handle))continue;
 var definition=plugin.GetMethodDefinition(handle);
 if(definition.RelativeVirtualAddress==0)continue;
 string self=provider.GetTypeFromDefinition(plugin,definition.GetDeclaringType(),0)+"."+plugin.GetString(definition.Name);
 foreach(var (name,isField,callee) in References(handle)) {
  simulationReferences.Add(name);
  if(isField? forbiddenFields.Contains(name.Substring(name.LastIndexOf('.')+1)) : forbiddenCalls.Any(f=>f(name)))
   simulationViolations.Add(root+" -> "+self+" references "+(isField?"field ":"")+name);
  if(callee is MethodDefinitionHandle next)simulationQueue.Enqueue((next,root));
 }
}
foreach(var violation in simulationViolations)Console.WriteLine("FAIL: T-043 simulation decision depends on process-local/view state: "+violation);
if(simulationViolations.Count!=0)throw new Exception("T-043 simulation determinism audit failed: "+simulationViolations.Count+" references.");
// Positive checks: readiness really reads the Frame (frame number/verified memo key and
// content adapters), OnInit runs the serializer self-test, owner proof uses the GUID policy.
foreach(string required in new[]{"Il2CppPhoton.Deterministic.DeterministicFrame.get_Number","Il2CppPhoton.Deterministic.DeterministicFrame.get_IsVerified",
 "CrucibleUnlock.TrialFrameContent.ReadPlaylist","CrucibleUnlock.TrialFrameContent.ReadNpc","CrucibleUnlock.TrialFrameContent.FirstMissingDependency",
 "CrucibleUnlock.TrialFrameReadinessPolicy.Evaluate","CrucibleUnlock.TrialReadinessCache.TryGet"})
 if(!simulationReferences.Contains(required))throw new Exception("T-043 readiness closure lacks required Frame-content read: "+required);
foreach(string trialRuntime in new[]{"ThirdTrialRuntime","FourthTrialRuntime"}) {
 var init=Calls(PluginMethod("CrucibleUnlock."+trialRuntime,"AfterInit"));
 var check=Calls(PluginMethod("CrucibleUnlock."+trialRuntime,"OnlineCopyCheck"));
 if(!init.Contains("CrucibleUnlock."+trialRuntime+".OnlineCopyCheck")||!check.Contains("CrucibleUnlock.TrialFrameContent.RoundTrip")||
    !check.Contains("CrucibleUnlock.TrialFrameReadinessPolicy.CheckOnlineCopy"))
  throw new Exception("OnInit lacks the asset-serializer online-copy self-test: "+trialRuntime);
 var ensure=Calls(PluginMethod("CrucibleUnlock."+trialRuntime,"EnsurePlaylist"));
 if(!ensure.Contains("CrucibleUnlock.TrialFrameReadinessPolicy.DecideExisting"))
  throw new Exception("EnsurePlaylist does not accept a content-equal existing playlist: "+trialRuntime);
}
var serializerRoundTrip=Calls(PluginMethod("CrucibleUnlock.TrialFrameContent","RoundTrip"));
if(!serializerRoundTrip.Contains(Q+"IAssetSerializerExtensions.AssetToByteArray")||!serializerRoundTrip.Contains(Q+"IAssetSerializerExtensions.AssetsFromByteArray"))
 throw new Exception("Online-copy self-test does not use the game's asset serializer.");
if(!ownerCalls.Contains("CrucibleUnlock.EnemyRestorationOwnerPolicy.Matches"))
 throw new Exception("Restored-enemy owner proof does not match the Frame copy by GUID/content.");
Console.WriteLine("PASS: T-043 simulation closure of "+simulationRoots.Length+" roots ("+simulationVisited.Count+" plugin methods) has no view readiness, get_Pointer, pointer-keyed sets or Unity statics; Frame number/verified memo, content adapters, OnInit serializer self-test, content-equal adoption and GUID owner proof present.");
// T-043 review (latches): a simulation decision must not write process state that a later
// decision reads. Such a static is not in the Frame or its snapshots, so a late joiner (who
// starts from a snapshot) or a peer that resets from one would answer differently. Only the
// diagnostic counters below are exempt; they gate log lines, never an answer.
var diagnosticOnly=new HashSet<string>(StringComparer.Ordinal){
 "CrucibleUnlock.ThirdTrialEntry._reportedEntryStates","CrucibleUnlock.ThirdTrialEntry._reportedErrors",
 "CrucibleUnlock.FourthTrialEntry._reportedStates","CrucibleUnlock.FourthTrialEntry._reportedErrors",
 "CrucibleUnlock.ThirdTrialSpawning._reportedProfiles","CrucibleUnlock.ThirdTrialSpawning._reportedResults",
 "CrucibleUnlock.ThirdTrialSpawning._reportedLogError","CrucibleUnlock.ThirdTrialSpawning._reportedBlocks",
 "CrucibleUnlock.ThirdTrialSpawning._componentLayoutVerified",
 "CrucibleUnlock.BossRoomEncounterRuntime._spawnLogs","CrucibleUnlock.BossRoomEncounterRuntime._errorLogs",
 "CrucibleUnlock.BossRoomEncounterRuntime._mismatchLogs","CrucibleUnlock.BossRoomEncounterRuntime._mismatchReported",
 "CrucibleUnlock.FourthKeepersRuntime._councilLogs",
 "CrucibleUnlock.FourthKeepersRuntime._guardLogs","CrucibleUnlock.FourthKeepersRuntime._errorLogs",
 "CrucibleUnlock.FourthKeepersRuntime._diagLogs","CrucibleUnlock.FourthKeepersRuntime._lastDiagTimeRaw",
 "CrucibleUnlock.FourthKeepersRuntime._moveLogs","CrucibleUnlock.FourthKeepersRuntime._grabLogs",
 "CrucibleUnlock.FourthKeepersRuntime._activeGrabOutcomeLogged",
 "CrucibleUnlock.FourthKeepersRuntime._ss2Action","CrucibleUnlock.FourthKeepersRuntime._gsAction",
 "CrucibleUnlock.FourthKeepersRuntime._lastObservedPhase","CrucibleUnlock.FourthKeepersRuntime._hudLogs"};
// T-089: the Keepers floor exists in offline games only (FourthKeepersPolicy.UseKeepersRoute), where
// no peer or late joiner can disagree. This counter is not an answer about the Frame: after a failed
// native coordinator create or a guard fault it stops further attempts in that game, so a failing
// native call cannot repeat every tick and feed the exception watchdog. Enabling the Keepers route
// online requires removing this exemption first.
// The phase-two grab clocks and failure limit are likewise reset for each offline game.
var offlineRouteOnly=new HashSet<string>(StringComparer.Ordinal){"CrucibleUnlock.FourthKeepersRuntime._faults",
 "CrucibleUnlock.BossRoomEncounterRuntime._activeSpawnerHint","CrucibleUnlock.BossRoomEncounterRuntime._pendingNotified","CrucibleUnlock.FourthTrialBossApi._activeMemberNpcGuids",
 "CrucibleUnlock.FourthKeepersRuntime._phaseTwoStart","CrucibleUnlock.FourthKeepersRuntime._lastGrab","CrucibleUnlock.FourthKeepersRuntime._activeGrabDirectorRaw","CrucibleUnlock.FourthKeepersRuntime._grabFaults"};
bool IsLogSink(string field)=>field.StartsWith("CrucibleUnlock.TrialRepairLog.",StringComparison.Ordinal);
var decisionAccess=StaticAccess(simulationVisited);
var latches=decisionAccess.Writes.Where(f=>decisionAccess.Reads.Contains(f)&&!diagnosticOnly.Contains(f)&&!offlineRouteOnly.Contains(f)&&!IsLogSink(f)).OrderBy(f=>f,StringComparer.Ordinal).ToList();
var sealCalls=simulationReferences.Where(c=>c.StartsWith("CrucibleUnlock.",StringComparison.Ordinal)&&
 (c.EndsWith(".Fail",StringComparison.Ordinal)||c.EndsWith(".FailInit",StringComparison.Ordinal)||c.EndsWith(".FailViews",StringComparison.Ordinal)||c.Contains(".StopWithout",StringComparison.Ordinal)))
 .OrderBy(c=>c,StringComparer.Ordinal).ToList();
foreach(var field in latches)Console.WriteLine("FAIL: T-043 simulation decision writes state a later decision reads (process-local latch): "+field);
foreach(var call in sealCalls)Console.WriteLine("FAIL: T-043 simulation decision calls a module seal/stop: "+call);
if(latches.Count+sealCalls.Count!=0)throw new Exception("T-043 latch audit failed: "+latches.Count+" latch fields, "+sealCalls.Count+" seal calls.");
// T-043 review (views): Unity view failures and resets stay on the view side. No static written
// by the view pump/reset closure may be read by a simulation decision or by OnInit registration
// (otherwise a view failure on one peer would close a later game's trial or skip its storage).
var viewRoots=new (string Type,string Method)[]{("EnemyRestorationRuntime","PumpCurrentViews"),("EnemyRestorationRuntime","BeforeResourceManagerReset"),("EnemyRestorationRuntime","AfterResourceManagerReset")};
var viewVisited=Closure(viewRoots);
var viewAccess=StaticAccess(viewVisited);
var initRoots=simulationRoots.Concat(new[]{("ThirdTrialRuntime","AfterInit"),("FourthTrialRuntime","AfterInit"),("EnemyRestorationRuntime","EnsureSimulationAssets")}).ToArray();
var initVisited=Closure(initRoots);
var initAccess=StaticAccess(initVisited);
var viewLeaks=viewAccess.Writes.Where(f=>initAccess.Reads.Contains(f)&&!IsLogSink(f)).OrderBy(f=>f,StringComparer.Ordinal).ToList();
foreach(var field in viewLeaks)Console.WriteLine("FAIL: T-043 simulation/OnInit reads state written by the Unity view pump/reset: "+field);
if(viewLeaks.Count!=0)throw new Exception("T-043 view isolation audit failed: "+viewLeaks.Count+" fields.");
var pumpCalls=Calls(pump);
if(!pumpCalls.Contains("CrucibleUnlock.EnemyRestorationRuntime.FailViews")||pumpCalls.Contains("CrucibleUnlock.EnemyRestorationRuntime.Fail"))
 throw new Exception("T-043: the view pump must fail through FailViews (view side only), never the module-wide Fail.");
if(!viewAccess.Writes.Contains("CrucibleUnlock.EnemyRestorationRuntime._viewsFailed")||initAccess.Reads.Contains("CrucibleUnlock.EnemyRestorationRuntime._viewsFailed"))
 throw new Exception("T-043: view failure flag missing from the view side or read by simulation/OnInit.");
// View publication is presentation only: inside ThirdTrialRuntime.AfterInit it must sit in its own
// catch that neither rethrows nor fails this game's initialization.
var thirdInit=PluginMethod("CrucibleUnlock.ThirdTrialRuntime","AfterInit");
if(!PresentationOnlyCall(thirdInit,"CrucibleUnlock.EnemyRestorationRuntime.PublishSimulationViews"))
 throw new Exception("T-043: PublishSimulationViews failure can still fail third-trial OnInit.");
Console.WriteLine("PASS: T-043 no latches: "+simulationVisited.Count+" decision methods write no state a later decision reads (exempt diagnostic counters: "+diagnosticOnly.Count+
 ") and call no seal/stop; view pump/reset closure ("+viewVisited.Count+" methods, "+viewAccess.Writes.Count+" static writes) shares no state with simulation/OnInit ("+initVisited.Count+
 " methods); pump fails through FailViews; view publication failure is non-fatal in OnInit.");
Console.WriteLine("PASS: "+hooks.Length+" third-trial callbacks on "+hooks.Select(h=>h.Type+"."+h.Method+"("+string.Join(",",h.Args)+")").Distinct().Count()+" native targets and required embedded manifests/blood resources; PE metadata only.");

MethodDefinitionHandle PluginMethod(string type, string method) {
 var t=plugin.TypeDefinitions.Single(t=>provider.GetTypeFromDefinition(plugin,t,0)==type);
 return plugin.GetTypeDefinition(t).GetMethods().Single(m=>plugin.GetString(plugin.GetMethodDefinition(m).Name)==method);
}
List<string> Calls(MethodDefinitionHandle method) => CallSites(method).Select(s=>s.Name).ToList();
List<(int Offset,string Name)> CallSites(MethodDefinitionHandle method) {
 var calls=new List<(int,string)>();
 foreach(var (offset,op,operand) in Instructions(method))
  if(op.OperandType==OperandType.InlineMethod && (op==OpCodes.Call || op==OpCodes.Callvirt || op==OpCodes.Newobj))
   calls.Add((offset,MethodName(MetadataTokens.EntityHandle(operand))));
 return calls;
}
List<string> StaticStores(MethodDefinitionHandle method) => StaticFields(method,OpCodes.Stsfld);
List<string> StaticLoads(MethodDefinitionHandle method) => StaticFields(method,OpCodes.Ldsfld);
List<string> StaticFields(MethodDefinitionHandle method, OpCode access) {
 var stores=new List<string>();
 foreach(var (offset,op,operand) in Instructions(method)) {
  if(op!=access)continue;
  var h=MetadataTokens.EntityHandle(operand);
  if(h.Kind!=HandleKind.FieldDefinition)continue;
  var f=plugin.GetFieldDefinition((FieldDefinitionHandle)h);
  stores.Add(provider.GetTypeFromDefinition(plugin,f.GetDeclaringType(),0)+"."+plugin.GetString(f.Name));
 }
 return stores;
}
List<(int Offset,OpCode Op,int Operand)> Instructions(MethodDefinitionHandle method) {
 var opcodes=typeof(OpCodes).GetFields().Where(f=>f.FieldType==typeof(OpCode)).Select(f=>(OpCode)f.GetValue(null)).ToDictionary(o=>unchecked((ushort)o.Value));
 var il=pluginPe.GetMethodBody(plugin.GetMethodDefinition(method).RelativeVirtualAddress).GetILBytes();
 var result=new List<(int,OpCode,int)>();
 for(int i=0;i<il.Length;) {
  int start=i;
  ushort code=il[i++]; if(code==0xfe)code=(ushort)(0xfe00|il[i++]);
  var op=opcodes[code]; int size=op.OperandType switch {
   OperandType.InlineNone=>0,
   OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar=>1,
   OperandType.InlineVar=>2,
   OperandType.InlineI8 or OperandType.InlineR=>8,
   OperandType.InlineSwitch=>4+4*BitConverter.ToInt32(il,i),
   _=>4
  };
  result.Add((start,op,size==4 && op.OperandType!=OperandType.InlineSwitch ? BitConverter.ToInt32(il,i) : 0));
  i+=size;
 }
 return result;
}
// Calls (call/callvirt/newobj/ldftn/ldvirtftn) and field accesses of one plugin method; plugin
// MethodDefinition targets are returned so the caller can walk the call graph.
List<(string Name,bool IsField,MethodDefinitionHandle? Callee)> References(MethodDefinitionHandle method) {
 var opcodes=typeof(OpCodes).GetFields().Where(f=>f.FieldType==typeof(OpCode)).Select(f=>(OpCode)f.GetValue(null)).ToDictionary(o=>unchecked((ushort)o.Value));
 var il=pluginPe.GetMethodBody(plugin.GetMethodDefinition(method).RelativeVirtualAddress).GetILBytes();
 var result=new List<(string,bool,MethodDefinitionHandle?)>();
 for(int i=0;i<il.Length;) {
  ushort code=il[i++]; if(code==0xfe)code=(ushort)(0xfe00|il[i++]);
  var op=opcodes[code]; int size=op.OperandType switch {
   OperandType.InlineNone=>0,
   OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar=>1,
   OperandType.InlineVar=>2,
   OperandType.InlineI8 or OperandType.InlineR=>8,
   OperandType.InlineSwitch=>4+4*BitConverter.ToInt32(il,i),
   _=>4
  };
  if(op.OperandType==OperandType.InlineMethod) {
   var h=MetadataTokens.EntityHandle(BitConverter.ToInt32(il,i));
   var target=h.Kind==HandleKind.MethodSpecification?plugin.GetMethodSpecification((MethodSpecificationHandle)h).Method:h;
   result.Add((MethodName(h),false,target.Kind==HandleKind.MethodDefinition?(MethodDefinitionHandle)target:null));
  }
  else if(op.OperandType==OperandType.InlineField) {
   var h=MetadataTokens.EntityHandle(BitConverter.ToInt32(il,i));
   string field=h.Kind==HandleKind.FieldDefinition
    ? provider.GetTypeFromDefinition(plugin,plugin.GetFieldDefinition((FieldDefinitionHandle)h).GetDeclaringType(),0)+"."+plugin.GetString(plugin.GetFieldDefinition((FieldDefinitionHandle)h).Name)
    : MethodName(h);
   result.Add((field,true,null));
  }
  i+=size;
 }
 return result;
}
// IL instructions of one plugin method with their offsets and raw operand tokens.
List<(int Offset,OpCode Op,int Token)> Decode(MethodDefinitionHandle method) {
 var opcodes=typeof(OpCodes).GetFields().Where(f=>f.FieldType==typeof(OpCode)).Select(f=>(OpCode)f.GetValue(null)).ToDictionary(o=>unchecked((ushort)o.Value));
 var il=pluginPe.GetMethodBody(plugin.GetMethodDefinition(method).RelativeVirtualAddress).GetILBytes();
 var result=new List<(int,OpCode,int)>();
 for(int i=0;i<il.Length;) {
  int offset=i;
  ushort code=il[i++]; if(code==0xfe)code=(ushort)(0xfe00|il[i++]);
  var op=opcodes[code]; int size=op.OperandType switch {
   OperandType.InlineNone=>0,
   OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar=>1,
   OperandType.InlineVar=>2,
   OperandType.InlineI8 or OperandType.InlineR=>8,
   OperandType.InlineSwitch=>4+4*BitConverter.ToInt32(il,i),
   _=>4
  };
  int token=size==4&&op.OperandType!=OperandType.InlineBrTarget&&op.OperandType!=OperandType.InlineI&&op.OperandType!=OperandType.ShortInlineR?BitConverter.ToInt32(il,i):0;
  result.Add((offset,op,token));
  i+=size;
 }
 return result;
}
string TypeTokenName(int token) {
 var h=MetadataTokens.EntityHandle(token);
 return h.Kind switch {
  HandleKind.TypeDefinition=>provider.GetTypeFromDefinition(plugin,(TypeDefinitionHandle)h,0),
  HandleKind.TypeReference=>provider.GetTypeFromReference(plugin,(TypeReferenceHandle)h,0),
  HandleKind.TypeSpecification=>provider.GetTypeFromSpecification(plugin,null,(TypeSpecificationHandle)h,0),
  _=>throw new Exception("Unexpected token kind for type: "+h.Kind)
 };
}
string FieldName(int token) {
 var h=MetadataTokens.EntityHandle(token);
 return h.Kind==HandleKind.FieldDefinition
  ? provider.GetTypeFromDefinition(plugin,plugin.GetFieldDefinition((FieldDefinitionHandle)h).GetDeclaringType(),0)+"."+plugin.GetString(plugin.GetFieldDefinition((FieldDefinitionHandle)h).Name)
  : MethodName(h);
}
// Static field reads and writes across a set of plugin methods. ldsfld reads, stsfld writes;
// ldsflda is classified by the call that consumes the address (Volatile.Read reads,
// Volatile.Write writes, Interlocked.* and anything else conservatively read and write).
(HashSet<string> Reads,HashSet<string> Writes) StaticAccess(IEnumerable<MethodDefinitionHandle> methods) {
 var reads=new HashSet<string>(StringComparer.Ordinal);var writes=new HashSet<string>(StringComparer.Ordinal);
 foreach(var handle in methods) {
  if(plugin.GetMethodDefinition(handle).RelativeVirtualAddress==0)continue;
  var code=Decode(handle);
  for(int k=0;k<code.Count;k++) {
   var (_,op,token)=code[k];
   if(op==OpCodes.Ldsfld)reads.Add(FieldName(token));
   else if(op==OpCodes.Stsfld)writes.Add(FieldName(token));
   else if(op==OpCodes.Ldsflda) {
    string field=FieldName(token);
    var next=code.Skip(k+1).FirstOrDefault(x=>x.Op.OperandType==OperandType.InlineMethod||x.Op==OpCodes.Stobj||x.Op==OpCodes.Initobj);
    string consumer=next.Op.OperandType==OperandType.InlineMethod?MethodName(MetadataTokens.EntityHandle(next.Token)):"";
    if(consumer.StartsWith("System.Threading.Volatile.Read",StringComparison.Ordinal))reads.Add(field);
    else if(consumer.StartsWith("System.Threading.Volatile.Write",StringComparison.Ordinal)||next.Op==OpCodes.Stobj||next.Op==OpCodes.Initobj)writes.Add(field);
    else {reads.Add(field);writes.Add(field);}
   }
  }
 }
 return (reads,writes);
}
// Plugin call graph (call/callvirt/newobj/ldftn) from the given roots; delegates' bodies are
// reached through ldftn. Returns every visited plugin method.
HashSet<MethodDefinitionHandle> Closure((string Type,string Method)[] roots) {
 var visited=new HashSet<MethodDefinitionHandle>();var queue=new Queue<MethodDefinitionHandle>();
 foreach(var root in roots)queue.Enqueue(PluginMethod("CrucibleUnlock."+root.Type,root.Method));
 while(queue.Count>0) {
  var handle=queue.Dequeue();
  if(!visited.Add(handle))continue;
  if(plugin.GetMethodDefinition(handle).RelativeVirtualAddress==0)continue;
  foreach(var (_,_,callee) in References(handle))if(callee is MethodDefinitionHandle next)queue.Enqueue(next);
 }
 return visited;
}
// True when every call to `callee` in `method` is inside its own innermost catch region whose
// handler neither throws/rethrows nor calls a Fail*/FailInit method.
bool PresentationOnlyCall(MethodDefinitionHandle method,string callee) {
 var body=pluginPe.GetMethodBody(plugin.GetMethodDefinition(method).RelativeVirtualAddress);
 var code=Decode(method);
 var offsets=code.Where(x=>x.Op.OperandType==OperandType.InlineMethod&&MethodName(MetadataTokens.EntityHandle(x.Token))==callee).Select(x=>x.Offset).ToList();
 if(offsets.Count==0)return false;
 foreach(int offset in offsets) {
  var region=body.ExceptionRegions.Where(r=>r.Kind==ExceptionRegionKind.Catch&&r.TryOffset<=offset&&offset<r.TryOffset+r.TryLength)
   .OrderBy(r=>r.TryLength).FirstOrDefault();
  if(region.TryLength==0)return false;
  // The innermost catch must be nested (not the method-wide one that fails initialization).
  if(body.ExceptionRegions.Count(r=>r.Kind==ExceptionRegionKind.Catch&&r.TryOffset<=offset&&offset<r.TryOffset+r.TryLength)<2)return false;
  var handler=code.Where(x=>x.Offset>=region.HandlerOffset&&x.Offset<region.HandlerOffset+region.HandlerLength).ToList();
  if(handler.Any(x=>x.Op==OpCodes.Throw||x.Op==OpCodes.Rethrow))return false;
  if(handler.Any(x=>x.Op.OperandType==OperandType.InlineMethod&&MethodName(MetadataTokens.EntityHandle(x.Token)) is string n&&
   n.StartsWith("CrucibleUnlock.",StringComparison.Ordinal)&&(n.EndsWith(".Fail",StringComparison.Ordinal)||n.EndsWith(".FailInit",StringComparison.Ordinal))))return false;
 }
 return true;
}
string MethodName(EntityHandle h) {
 if(h.Kind==HandleKind.MethodSpecification) {
  var spec=plugin.GetMethodSpecification((MethodSpecificationHandle)h);
  return MethodName(spec.Method)+"<"+string.Join(",",spec.DecodeSignature(provider,(object)null))+">";
 }
 if(h.Kind==HandleKind.MethodDefinition) {
  var m=plugin.GetMethodDefinition((MethodDefinitionHandle)h);
  return provider.GetTypeFromDefinition(plugin,m.GetDeclaringType(),0)+"."+plugin.GetString(m.Name);
 }
 var r=plugin.GetMemberReference((MemberReferenceHandle)h);
 string owner=r.Parent.Kind switch {
  HandleKind.TypeReference=>provider.GetTypeFromReference(plugin,(TypeReferenceHandle)r.Parent,0),
  HandleKind.TypeDefinition=>provider.GetTypeFromDefinition(plugin,(TypeDefinitionHandle)r.Parent,0),
  HandleKind.TypeSpecification=>provider.GetTypeFromSpecification(plugin,null,(TypeSpecificationHandle)r.Parent,0),
  _=>r.Parent.Kind.ToString()
 };
 return owner+"."+plugin.GetString(r.Name);
}
record Spec(string Assembly,string Type,string Method,string Return,string[] Args,string CallbackType,string Callback,bool Prefix);
record Callee(string Type,string Method,string Return,string[] Args);

sealed class Names : ISignatureTypeProvider<string, object>
{
    public string GetArrayType(string t, ArrayShape s) => t + "[" + new string(',', s.Rank - 1) + "]";
    public string GetByReferenceType(string t) => t + "&";
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
    public string GetGenericInstantiation(string t, ImmutableArray<string> a) => t + "<" + string.Join(",", a) + ">";
    public string GetGenericMethodParameter(object c, int i) => "!!" + i;
    public string GetGenericTypeParameter(object c, int i) => "!" + i;
    public string GetModifiedType(string m, string t, bool r) => t;
    public string GetPinnedType(string t) => t;
    public string GetPointerType(string t) => t + "*";
    public string GetPrimitiveType(PrimitiveTypeCode c) => c == PrimitiveTypeCode.Void ? "Void" : "System." + c;
    public string GetSZArrayType(string t) => t + "[]";
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k)
    {
        var t = r.GetTypeDefinition(h); var parent = t.GetDeclaringType();
        return parent.IsNil ? r.GetString(t.Namespace) + "." + r.GetString(t.Name) : GetTypeFromDefinition(r, parent, 0) + "+" + r.GetString(t.Name);
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
    {
        var t = r.GetTypeReference(h);
        return t.ResolutionScope.Kind == HandleKind.TypeReference
            ? GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + r.GetString(t.Name)
            : r.GetString(t.Namespace) + "." + r.GetString(t.Name);
    }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
}
