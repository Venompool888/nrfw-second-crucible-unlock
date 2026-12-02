using System.Reflection;
using System.Text.Json;
using CrucibleUnlock;
using Il2CppQuantum;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
static class Program
{
    static int checks;
    static void Check(bool v,string why){++checks;if(!v)throw new Exception(why);}
    static object Invoke(string name,params object[] args)=>typeof(ThirdTrialRuntime).GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args);
    static InfiniteDungeonPlaylist Template()
    {
        using var stream=typeof(Program).Assembly.GetManifestResourceStream("NRFW.Tests.SecondPlaylist.json");
        using var doc=JsonDocument.Parse(stream);var d=doc.RootElement;
        long Guid(JsonElement e)=>e.GetProperty("Value").GetInt64();
        long Ref(JsonElement e)=>Guid(e.GetProperty("Id"));
        var p=new InfiniteDungeonPlaylist{Guid=new(){Value=Guid(d.GetProperty("Guid"))},Path=d.GetProperty("Path").GetString(),
            PlaylistType=(InfiniteDungeonPlaylistType)d.GetProperty("PlaylistType").GetInt32(),SpawnPoint=new(){Id=new(){Value=Ref(d.GetProperty("SpawnPoint"))}},
            DisableLootDrops=d.GetProperty("DisableLootDrops").GetBoolean(),DisableHealingItemsUsage=d.GetProperty("DisableHealingItemsUsage").GetBoolean(),
            DisableExperienceGain=d.GetProperty("DisableExperienceGain").GetBoolean(),LootDropModifierRaw=d.GetProperty("LootDropModifier").GetProperty("RawValue").GetInt64(),
            RespiteRoomRange=new(){X=d.GetProperty("RespiteRoomRange").GetProperty("X").GetInt32(),Y=d.GetProperty("RespiteRoomRange").GetProperty("Y").GetInt32()}};
        foreach(var e in d.GetProperty("Entries").EnumerateArray())
        {
            var ns=e.GetProperty("Nuggets");var nuggets=new Il2CppStructArray<AssetRefNuggetData>(ns.GetArrayLength());int i=0;
            foreach(var n in ns.EnumerateArray())nuggets[i++]=new(){Id=new(){Value=Ref(n)}};
            p.Entries.Add(new(){RandomizedFromType=e.GetProperty("RandomizedFromType").GetBoolean(),FloorType=(InfiniteDungeonFloorType)e.GetProperty("FloorType").GetInt32(),SpecificFloor=new(){Id=new(){Value=Ref(e.GetProperty("SpecificFloor"))}},Nuggets=nuggets});
        }
        p.ExtraLootSettings.Add("template-clone-marker",73);return p;
    }
    static string Snapshot(InfiniteDungeonPlaylist p)=>JsonSerializer.Serialize(new{guid=p.Guid.Value,p.Path,type=(int)p.PlaylistType,spawn=p.SpawnPoint.Id.Value,
        p.DisableLootDrops,p.DisableHealingItemsUsage,p.DisableExperienceGain,p.LootDropModifierRaw,p.RespiteRoomRange.X,p.RespiteRoomRange.Y,
        entries=p.Entries.Select(e=>new{e.RandomizedFromType,type=(int)e.FloorType,guid=e.SpecificFloor.Id.Value,nuggets=Enumerable.Range(0,e.Nuggets.Length).Select(i=>e.Nuggets[i].Id.Value).ToArray()}).ToArray(),extra=p.ExtraLootSettings});
    sealed class Fixture
    {
        public readonly Frame Frame=new();public readonly EnemyRestorationCatalog Catalog=EnemyRestorationCatalog.Load();
        public readonly ThirdTrialCatalog Rooms=ThirdTrialCatalog.LoadEmbedded();public readonly InfiniteDungeonPlaylist Original=Template();
        public bool FailAssets,FailPublish;
        public Fixture()
        {
            void Add(AssetObject a,long id){a.Guid=new(){Value=id};Frame.Assets[id]=a;}
            Add(new TeamData(),Catalog.TeamGuid);
            foreach(var p in Catalog.Profiles)
            {
                Add(new EntityData(),p.HostGuid);Add(new EntityViewData(),p.ViewGuid);
                if(p.IsGeneric)
                {
                    Add(new GenericBossAiControllerData{Path=p.Path("controller")},p.ControllerGuid);
                }
                else
                {
                    var ai=new HumanoidEnemyAiControllerData{Path=p.Path("controller"),Weapon=new(){Id=new(){Value=p.EffectiveMainWeaponGuid}},OffHandItem=new(){Id=new(){Value=p.EffectiveOffhandWeaponGuid}}};
                    Add(ai,p.ControllerGuid);Add(new EnemyWeaponData(),ai.Weapon.Id.Value);if(ai.OffHandItem.Id.Value!=0)Add(new EnemyWeaponData(),ai.OffHandItem.Id.Value);
                }
                var npc=new NpcData{Path=p.Path("npc"),CharacterType=p.CharacterType,CharacterVersion=p.Index+20};
                npc.Export.EntityData.Id=new(){Value=p.HostGuid};npc.Export.Controller.Id=new(){Value=p.ControllerGuid};npc.Export.EntityView.Id=new(){Value=p.ViewGuid};npc.Export.TeamData.Id=new(){Value=p.TeamGuid};Add(npc,p.NpcGuid);
            }
            foreach(var s in Rooms.Stages){Add(new InfiniteDungeonFloorData(),s.FloorGuid);foreach(long id in s.EntryNuggetGuids)Add(new NuggetData(),id);}
            Add(new WorldSpawnPointData(),ThirdTrialPolicy.SpawnPointGuid);
            Frame.Context.ResourceManager.Assets.Add(ThirdTrialPolicy.TemplatePlaylistGuid,Original);
        }
        public void Install()
        {
            TrialRepairLog.Hooks.Clear();
            ThirdTrialRuntime.StopWithoutNativeReads();EnemyRestorationRuntime.Catalog=Catalog;EnemyRestorationRuntime.CurrentViewsReady=true;
            EnemyRestorationRuntime.CurrentManager=Frame.Context.ResourceManager;
            EnemyRestorationRuntime.Published.Clear();EnemyRestorationRuntime.Publications=0;EnemyRestorationRuntime.FailPublish=FailPublish;
            EnemyRestorationRuntime.Prepare=f=>
            {
                f.InstanceDataStorage.Events.Add("assets");if(FailAssets)throw new InvalidOperationException("owned graph preparation failure");
                foreach(var p in Catalog.Profiles)foreach(long id in new[]{p.NpcGuid,p.HostGuid,p.ControllerGuid,p.ViewGuid})
                    f.DynamicAssetDB.Assets[id]=f.Assets[id];
                foreach(var p in Catalog.Profiles.Where(p=>p.HasPrivateWeapon))f.DynamicAssetDB.Assets[p.PrivateWeaponGuid]=f.Assets[p.PrivateWeaponGuid];
                f.PrivateAssetsPrepared=Catalog.Profiles.Length*4+Catalog.Profiles.Count(p=>p.HasPrivateWeapon);
            };
            ThirdTrialRuntime.Install();
        }
        public void Init()
        {
            if(Frame.OfficialContentExports==0)
                TrialRepairLog.Dispatch(typeof(InitializeContentSystem),"OnInit",Frame,()=>new InitializeContentSystem().OnInit(Frame));
            else Invoke("AfterInit",Frame); // Repeated mod callback, not repeated native export.
        }
        public InfiniteDungeonPlaylist Private=>Frame.DynamicAssetDB.FindAsset(new(){Value=ThirdTrialPolicy.PlaylistGuid})?.TryCast<InfiniteDungeonPlaylist>();
        public void CheckFailed(string reason,bool canRemain=false)
        {
            Install();Init();Check(!ThirdTrialRuntime.Enabled&&!ThirdTrialRuntime.IsFrameReady(Frame)&&ThirdTrialRuntime.ResolveReadyPlaylist(Frame)==null,reason+" sealed");
            Check(EnemyRestorationRuntime.Publications==0,reason+" cannot publish simulation views on partial bootstrap");
            if(!canRemain)Check(Frame.PlaylistAdds==0,reason+" no private playlist registration");
        }
    }
    static int Main(string[] args)
    {
        Exception failure=null;
        try { Run(); } catch(Exception error) { failure=error; Console.WriteLine("FAIL: "+error.Message); }
        string source=args.Length>0?args[0]:"src/CrucibleUnlock/ThirdTrialRuntime.cs";
        var report=new {source=Path.GetFullPath(source),
            actual_source_compiled=true,managed_fakes_only=true,checks,passed=failure==null,failure=failure?.ToString(),
            limitation="Actual ThirdRuntime/storage source with managed publisher fake verifies complete-bootstrap ordering, not native runtime publication or rendering."};
        if(args.Length>1)File.WriteAllText(args[1],JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        return failure==null?0:1;
    }
    static void Run()
    {
        CheckOfficialInitializationOrder();
        var f=new Fixture();string source=Snapshot(f.Original);f.Install();f.Init();
        Check(ThirdTrialRuntime.Enabled&&ThirdTrialRuntime.IsFrameReady(f.Frame),"actual OnInit ready");var p=f.Private;
        Check(EnemyRestorationRuntime.Publications==1&&f.Frame.InstanceDataStorage.Events.IndexOf("publish")>f.Frame.InstanceDataStorage.Events.IndexOf("playlist"),
            "Actual Third AfterInit publishes once only after full storage and playlist bootstrap");
        Check(p!=null&&p.Pointer!=f.Original.Pointer&&Snapshot(f.Original)==source,"real second fixture independently cloned and unchanged");
        Check(f.Frame.Context.AssetSerializer.Original.Pointer==f.Original.Pointer&&f.Original.Guid.Value==ThirdTrialPolicy.TemplatePlaylistGuid,"cloned exact mainline second source");
        Check(p.Entries.Count==8&&(int)p.PlaylistType==1&&p.SpawnPoint.Id.Value==ThirdTrialPolicy.SpawnPointGuid,"seven dual-enemy Arenas plus reward and third spawn/type");
        Check(p.RespiteRoomRange.X==5&&p.RespiteRoomRange.Y==5&&p.DisableLootDrops&&!p.DisableHealingItemsUsage&&!p.DisableExperienceGain&&p.LootDropModifierRaw==65536,"second respite and loot/experience flags cloned");
        Check(p.ExtraLootSettings["template-clone-marker"]==73&&!ReferenceEquals(p.ExtraLootSettings,f.Original.ExtraLootSettings),"unmodified serialized settings deep copied");
        Check(!ReferenceEquals(p.Entries,f.Original.Entries)&&!ReferenceEquals(p.Entries[7],f.Original.Entries[7]),"entries and reward independent");
        for(int i=0;i<7;i++)
        {
            var e=p.Entries[i];var s=f.Rooms.Stages[i];
            Check(!e.RandomizedFromType&&(int)e.FloorType==2&&e.SpecificFloor.Id.Value==s.FloorGuid&&Enumerable.Range(0,e.Nuggets.Length).Select(j=>e.Nuggets[j].Id.Value).SequenceEqual(s.EntryNuggetGuids),"fixed full nugget stage "+i);
        }
        Check(p.Entries[7].RandomizedFromType&&(int)p.Entries[7].FloorType==4,"native second reward retained");
        var events=f.Frame.InstanceDataStorage.Events;
        Check(events.IndexOf("official-content-complete")<events.IndexOf("assets")&&events.Count(x=>x=="tree")==14&&events.Count(x=>x=="block")==14,"native content then asset graph before private storage");
        Check(events.IndexOf("block")>events.LastIndexOf("tree")&&events.IndexOf("playlist")>events.LastIndexOf("block"),"Trees then all blocks then playlist order");
        Check(events.Skip(events.IndexOf("official-content-complete")+1).TakeWhile(x=>x!="block").Count(x=>x=="dependency")==70,"all seventy private typed dependencies before blocks; official Team reused");
        int writes=f.Frame.InstanceDataStorage.Writes,adds=f.Frame.PlaylistAdds,trees=f.Frame.TreeBuilds,blocks=f.Frame.BlockBuilds;f.Init();
        Check(f.Frame.InstanceDataStorage.Writes==writes&&f.Frame.PlaylistAdds==adds&&f.Frame.TreeBuilds==trees&&f.Frame.BlockBuilds==blocks&&ThirdTrialRuntime.IsFrameReady(f.Frame),"repeat OnInit no duplicate writes");
        Check(EnemyRestorationRuntime.Publications==1,"repeat complete bootstrap does not duplicate published snapshot");
        // T-043: Unity view state and resource-manager identity are not simulation inputs.
        EnemyRestorationRuntime.CurrentViewsReady=false;EnemyRestorationRuntime.CurrentManager=null;Next(f.Frame);
        Check(ThirdTrialRuntime.IsFrameReady(f.Frame)&&ReferenceEquals(ThirdTrialRuntime.ResolveReadyPlaylist(f.Frame),p),"views not ready: readiness unchanged");
        f.Frame.SourcePlaylist=ThirdTrialPolicy.PlaylistGuid;
        Check((bool)Invoke("BeforeRuleUpdate",f.Frame)&&ThirdTrialRuntime.TryGetNpc(f.Frame,f.Catalog.Profiles[3].Key,out _),"views not ready: private rule update and NPC lookup unchanged");
        EnemyRestorationRuntime.CurrentViewsReady=true;EnemyRestorationRuntime.CurrentManager=f.Frame.Context.ResourceManager;Next(f.Frame);
        Check(ReferenceEquals(ThirdTrialRuntime.ResolveReadyPlaylist(f.Frame),p),"exact ready private source");
        var other=new Frame{Number=5000};foreach(var a in f.Frame.Assets)other.Assets[a.Key]=a.Value;foreach(var a in f.Frame.DynamicAssetDB.Assets)other.DynamicAssetDB.Assets[a.Key]=a.Value;
        Check(!ThirdTrialRuntime.IsFrameReady(other),"Frame resolving an empty InstanceDataStorage is not ready (content: storage NPC missing)");
        other.InstanceDataStorage=f.Frame.InstanceDataStorage;Next(other);
        Check(ThirdTrialRuntime.IsFrameReady(other),"resource-manager identity irrelevant once Frame content matches");
        other.Context.ResourceManager=f.Frame.Context.ResourceManager;Next(other);
        Check(ThirdTrialRuntime.IsFrameReady(other),"same initialized storage valid for another Frame");
        foreach(var profile in f.Catalog.Profiles)foreach(long id in new[]{profile.NpcGuid,profile.ControllerGuid})
        {
            var a=f.Frame.DynamicAssetDB.Assets[id];f.Frame.DynamicAssetDB.Assets.Remove(id);Next(f.Frame);
            Check(!ThirdTrialRuntime.IsFrameReady(f.Frame),"every profile dynamic NPC/controller gate");f.Frame.DynamicAssetDB.Assets[id]=a;
        }
        Next(f.Frame);Check(ThirdTrialRuntime.IsFrameReady(f.Frame),"restored graph ready again");
        Snapshots(f,p);
        Check(ThirdTrialRuntime.TryGetNpc(f.Frame,f.Catalog.Profiles[0].Key,out var npc)&&npc.Id.Value==f.Catalog.Profiles[0].NpcGuid,"actual TryGetNpc ready graph");
        var lastReady=f.Catalog.Profiles[9];var cached=f.Frame.InstanceDataStorage.m_storageNpcData;
        int cachedIndex=cached.m_lookup[lastReady.NpcGuid]-1;var cachedNpc=cached.m_storage[cachedIndex];
        cached.m_storage[cachedIndex]=new NpcData{Guid=new(){Value=lastReady.NpcGuid}};Next(f.Frame);
        Check(!ThirdTrialRuntime.IsFrameReady(f.Frame),"same GUID but different content in the storage slot cannot grant readiness");
        cached.m_storage[cachedIndex]=(NpcData)FakeSerializer.CopyOf(cachedNpc);Next(f.Frame);
        Check(ThirdTrialRuntime.IsFrameReady(f.Frame),"content-equal storage object with another identity is ready");
        cached.m_storage[cachedIndex]=cachedNpc;
        var blockSlot=f.Frame.InstanceDataStorage.m_storageRuntimeNpcAttachments;int blockIndex=blockSlot.m_lookup[lastReady.NpcGuid];
        blockSlot.m_lookup.Remove(lastReady.NpcGuid);Next(f.Frame);Check(!ThirdTrialRuntime.IsFrameReady(f.Frame),"missing tenth runtime block prevents readiness");blockSlot.m_lookup[lastReady.NpcGuid]=blockIndex;
        var treeSlot=f.Frame.InstanceDataStorage.m_storageTree;var tree=treeSlot.m_storage[treeSlot.m_lookup[lastReady.ControllerGuid]-1];
        var owner=tree.OwnerGuid;tree.OwnerGuid=default;Next(f.Frame);Check(!ThirdTrialRuntime.IsFrameReady(f.Frame),"tenth tree requires exact owner");tree.OwnerGuid=owner;
        Next(f.Frame);Check(ThirdTrialRuntime.IsFrameReady(f.Frame),"restored after storage mutations");
        var badOrder=new Fixture();badOrder.Catalog.Profiles[0].Key="unexpected_profile_key";
        bool orderRejected=false;try{badOrder.Install();}catch(InvalidOperationException){orderRejected=true;}Check(orderRejected&&!ThirdTrialRuntime.Enabled&&badOrder.Frame.InstanceDataStorage.Writes==0,"profile set mismatch before initialization");
        foreach(string failure in new[]{"assets","npc","weapon","weaponGet","npcExport","tree","emptyTree","rootTree","treeAdd","blocks","blockMismatch","typeMismatch","versionMismatch","zeroInteraction","zeroSpawner","blockAdd","blockAddAfterInsert","template","clone","sameClone","cloneCount","reward","floor","nugget","spawn","foreign","playlistAdd","afterAdd","readback","pointerReadback","lootFlag","healingFlag","experienceFlag","respite"})
        {
            var b=new Fixture();var last=b.Catalog.Profiles[9];
            switch(failure)
            {
                case "assets":b.FailAssets=true;break;
                case "npc":b.Frame.Assets.Remove(last.NpcGuid);break;
                case "weapon":b.Frame.Assets.Remove(((HumanoidEnemyAiControllerData)b.Frame.Assets[last.ControllerGuid]).Weapon.Id.Value);break;
                case "weaponGet":b.Frame.BadWeaponGet=((HumanoidEnemyAiControllerData)b.Frame.Assets[last.ControllerGuid]).Weapon.Id.Value;break;
                case "npcExport":b.Frame.FailExport=last.NpcGuid;break;
                case "tree":b.Frame.FailTree=last.ControllerGuid;break;
                case "emptyTree":b.Frame.EmptyTree=last.ControllerGuid;break;
                case "rootTree":b.Frame.NoRootTree=last.ControllerGuid;break;
                case "treeAdd":b.Frame.InstanceDataStorage.FailTreeAdd=last.ControllerGuid;break;
                case "blocks":b.Frame.FailBlockExport=last.NpcGuid;break;
                case "blockMismatch":b.Frame.MismatchBlock=last.NpcGuid;break;
                case "typeMismatch":b.Frame.BadCharacterType=last.NpcGuid;break;
                case "versionMismatch":b.Frame.BadCharacterVersion=last.NpcGuid;break;
                case "zeroInteraction":b.Frame.NondefaultZeroInteraction=last.NpcGuid;break;
                case "zeroSpawner":b.Frame.NondefaultZeroSpawner=last.NpcGuid;break;
                case "blockAdd":b.Frame.InstanceDataStorage.FailBlockAdd=last.NpcGuid;break;
                case "blockAddAfterInsert":b.Frame.InstanceDataStorage.FailBlockAdd=last.NpcGuid;b.Frame.InstanceDataStorage.AddBeforeThrow=true;break;
                case "template":b.Frame.Context.ResourceManager.Assets.Clear();break;
                case "clone":b.Frame.Context.AssetSerializer.Fail=true;break;
                case "sameClone":b.Frame.Context.AssetSerializer.ReturnOriginal=true;break;
                case "cloneCount":b.Frame.Context.AssetSerializer.WrongCount=true;break;
                case "reward":b.Frame.Context.AssetSerializer.WrongReward=true;break;
                case "floor":b.Frame.Assets.Remove(b.Rooms.Stages[6].FloorGuid);break;
                case "nugget":b.Frame.Assets.Remove(b.Rooms.Stages[6].EntryNuggetGuids[^1]);break;
                case "spawn":b.Frame.Assets.Remove(ThirdTrialPolicy.SpawnPointGuid);break;
                case "foreign":b.Frame.DynamicAssetDB.Assets.Add(ThirdTrialPolicy.PlaylistGuid,new InfiniteDungeonPlaylist{Guid=new(){Value=ThirdTrialPolicy.PlaylistGuid},Path="foreign"});break;
                case "playlistAdd":b.Frame.FailPlaylistAdd=true;break;
                case "afterAdd":b.Frame.FailPlaylistAfterAdd=true;break;
                case "readback":b.Frame.WrongPlaylistReadback=true;break;
                case "pointerReadback":b.Frame.DifferentPointerReadback=true;break;
                case "lootFlag":b.Original.DisableLootDrops=false;break;
                case "healingFlag":b.Original.DisableHealingItemsUsage=true;break;
                case "experienceFlag":b.Original.DisableExperienceGain=true;break;
                case "respite":b.Original.RespiteRoomRange.X=4;break;
            }
            string before=Snapshot(b.Original);
            b.CheckFailed(failure,failure is "afterAdd" or "readback" or "pointerReadback");
            Check(Snapshot(b.Original)==before,"initialization failure leaves mainline second source untouched "+failure);
            foreach(long sourceGuid in new[]{ThirdTrialPolicy.PlaylistGuid,ThirdTrialPolicy.TemplatePlaylistGuid,ThirdTrialPolicy.OriginalPlaylistGuid,1485587607739743779L,0L})
            {
                b.Frame.SourcePlaylist=sourceGuid;Check((bool)Invoke("BeforeRuleUpdate",b.Frame)==(sourceGuid!=ThirdTrialPolicy.PlaylistGuid),"native clear/progress blocked only own source on "+failure);
            }
            Check(!ThirdTrialRuntime.TryGetNpc(b.Frame,last.Key,out _),"failed entry cannot expose NPC "+failure);
        }
        var failedRepeat=new Fixture();failedRepeat.Install();failedRepeat.Init();failedRepeat.FailAssets=true;failedRepeat.Init();
        Check(!ThirdTrialRuntime.Enabled&&!ThirdTrialRuntime.IsFrameReady(failedRepeat.Frame)&&EnemyRestorationRuntime.Publications==1,
            "Failed repeated bootstrap does not republish or grant readiness from a prior snapshot");
        AdoptsContentEqualPlaylist(p);
        PerGameInitialization();
        ViewPublicationIsPresentationOnly();
        AnswersAreFrameFunctions();
        SelfTest();
        FourthRuntime();
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a=>a.GetName().Name.StartsWith("Il2Cpp")||a.GetName().Name.StartsWith("Unity")),"no native/game assemblies loaded");
        Console.WriteLine("Actual ThirdTrialRuntime/FourthTrialRuntime source managed tests passed: "+checks+"; no game DLL references or execution.");
    }
    // T-043 helpers. A new frame number models the next simulated frame; the readiness
    // memo is keyed by (OnInit generation, Number, IsVerified), never by object identity.
    static void Next(Frame frame)=>frame.Number++;
    static int Logs(string text)=>TrialRepairLog.Messages.Count(m=>m.Contains(text));
    static string Last(string text)=>TrialRepairLog.Messages.LastOrDefault(m=>m.Contains(text))??"";
    static string DigestOf(string line){int i=line.IndexOf("digest=",StringComparison.Ordinal);return i<0?"":line.Substring(i+7,16);}
    // Models a Frame rebuilt by Frame.Deserialize / MoonOverrideSerialize: the same
    // per-game InstanceDataStorage, every dynamic asset a content-equal NEW object.
    static Frame SnapshotOf(Frame source,int number,bool verified,Func<AssetObject,AssetObject> copy=null)
    {
        var snap=new Frame{Number=number,IsVerified=verified,InstanceDataStorage=source.InstanceDataStorage};
        foreach(var a in source.Assets)snap.Assets[a.Key]=a.Value;
        foreach(var a in source.DynamicAssetDB.Assets)snap.DynamicAssetDB.Assets[a.Key]=(copy??FakeSerializer.CopyOf)(a.Value);
        return snap;
    }
    static Func<AssetObject,AssetObject> Changed(Action<AssetObject> change)=>a=>{var c=FakeSerializer.CopyOf(a);change(c);return c;};

    static void Snapshots(Fixture f,InfiniteDungeonPlaylist own)
    {
        var snap=SnapshotOf(f.Frame,7000,false);
        var copy=(InfiniteDungeonPlaylist)snap.DynamicAssetDB.Assets[ThirdTrialPolicy.PlaylistGuid];
        Check(snap.DynamicAssetDB.Assets.All(a=>a.Value.Pointer!=f.Frame.DynamicAssetDB.Assets[a.Key].Pointer)&&copy.Pointer!=own.Pointer,
            "snapshot Frame holds a new object for every dynamic asset");
        Check(ThirdTrialRuntime.IsFrameReady(snap)&&ReferenceEquals(ThirdTrialRuntime.ResolveReadyPlaylist(snap),copy),
            "rebuilt (online) Frame is ready and remaps to its own copy");
        var last=f.Catalog.Profiles[13];
        Check(ThirdTrialRuntime.TryGetNpc(snap,last.Key,out var npc)&&npc.Id.Value==last.NpcGuid,"rebuilt Frame exposes the restored NPC by GUID");
        Check(Logs("[third-entry] READY (content)")==0,"predicted frames are not logged");
        Check(ThirdTrialRuntime.IsFrameReady(SnapshotOf(f.Frame,7001,true))&&ThirdTrialRuntime.IsFrameReady(SnapshotOf(f.Frame,7002,true)),"verified rebuilt Frames ready");
        string ready=Last("[third-entry] READY (content)");
        Check(Logs("[third-entry] READY (content)")==1&&ready.Contains("frame=7001")&&DigestOf(ready).Length==16,"verified READY logged once with frame and digest");
        Check(DigestOf(ready)==DigestOf(Last("[third-trial] SIMULATION READY")),"OnInit original and rebuilt copy produce the same content digest");
        var foreign=SnapshotOf(f.Frame,7003,true,Changed(a=>{if(a is InfiniteDungeonPlaylist q)q.SpawnPoint=new(){Id=new(){Value=1}};}));
        Check(!ThirdTrialRuntime.IsFrameReady(foreign)&&ThirdTrialRuntime.ResolveReadyPlaylist(foreign)==null&&!ThirdTrialRuntime.TryGetNpc(foreign,last.Key,out _),
            "content-different Frame fails closed");
        Check(Logs("[third-entry] FOREIGN (content mismatch) field=SpawnPoint")==1&&Last("[third-entry] FOREIGN").Contains("frame=7003"),"FOREIGN logged with the field");
        var npcForeign=SnapshotOf(f.Frame,7004,true,Changed(a=>{if(a is NpcData n&&n.Guid.Value==last.NpcGuid)n.Export.EntityData.Id=new(){Value=1};}));
        Check(!ThirdTrialRuntime.IsFrameReady(npcForeign)&&Last("[third-entry] FOREIGN").Contains("field=Npc["+last.Key+"].EntityData"),"restored NPC content compared by GUID refs");
        var absent=SnapshotOf(f.Frame,7005,true);absent.DynamicAssetDB.Assets.Remove(ThirdTrialPolicy.PlaylistGuid);
        Check(!ThirdTrialRuntime.IsFrameReady(absent)&&Logs("[third-entry] WAIT (absent)")==1,"absent private playlist fails closed and logs WAIT (absent)");
        int count=TrialRepairLog.Messages.Count;
        Check(!ThirdTrialRuntime.IsFrameReady(SnapshotOf(f.Frame,7006,false,Changed(a=>{if(a is InfiniteDungeonPlaylist q)q.Path="x";})))&&TrialRepairLog.Messages.Count==count,
            "predicted foreign Frame fails closed without logging");
        Check(ThirdTrialRuntime.IsFrameReady(SnapshotOf(f.Frame,7007,true))&&Logs("[third-entry] READY (content)")==2,"return to READY is a logged state change");
        Check(ThirdTrialRuntime.IsFrameReady(SnapshotOf(f.Frame,7007,true,Changed(a=>{if(a is InfiniteDungeonPlaylist q)q.Path="x";}))),
            "memo: a frame with the same Number/IsVerified is answered from the per-frame memo (content is fixed within a game)");
        // T-043 review: the private run's progress freeze is a function of the Frame (its source
        // and its content), not of a sticky seal: Ready advances, Foreign/Absent freeze, on
        // every peer and late joiner alike. Other sources are never frozen.
        foreach(var frame in new[]{snap,foreign,absent})frame.SourcePlaylist=ThirdTrialPolicy.PlaylistGuid;
        Check((bool)Invoke("BeforeRuleUpdate",snap),"private source on a Ready Frame advances");
        Check(!(bool)Invoke("BeforeRuleUpdate",foreign)&&!(bool)Invoke("BeforeRuleUpdate",absent),"private source on a Foreign/Absent Frame freezes (content-derived)");
        foreach(var frame in new[]{foreign,absent})frame.SourcePlaylist=ThirdTrialPolicy.TemplatePlaylistGuid;
        Check((bool)Invoke("BeforeRuleUpdate",foreign)&&(bool)Invoke("BeforeRuleUpdate",absent),"other sources are never frozen by third-trial content");
        Check(ThirdTrialRuntime.IsFrameReady(SnapshotOf(f.Frame,7100,true)),"after Foreign/Absent verified frames, a content-equal Frame reads Ready again (no sticky state)");
    }

    // T-043 review: OnInit success is per game. A failed OnInit closes that game only and the
    // next game's OnInit runs the complete registration again without a reinstall, so a peer
    // never carries a seal (or skipped InstanceDataStorage entries) into a later session.
    static void PerGameInitialization()
    {
        var failedGame=new Fixture();failedGame.Install();failedGame.FailAssets=true;failedGame.Init();
        Check(!ThirdTrialRuntime.Enabled&&!ThirdTrialRuntime.IsFrameReady(failedGame.Frame)&&Last("[third-trial] UNAVAILABLE for this game").Contains("MAY DESYNC"),
            "failed OnInit closes this game and says this peer may desync");
        failedGame.Frame.SourcePlaylist=ThirdTrialPolicy.PlaylistGuid;
        Check(!(bool)Invoke("BeforeRuleUpdate",failedGame.Frame)&&!ThirdTrialRuntime.TryGetNpc(failedGame.Frame,failedGame.Catalog.Profiles[0].Key,out _),
            "failed OnInit: private progress frozen and no restored NPC for this game");
        failedGame.FailAssets=false; // The installed Prepare delegate reads this fixture's flag.
        var nextGame=new Fixture();
        TrialRepairLog.Dispatch(typeof(InitializeContentSystem),"OnInit",nextGame.Frame,()=>new InitializeContentSystem().OnInit(nextGame.Frame));
        Check(ThirdTrialRuntime.Enabled&&ThirdTrialRuntime.IsFrameReady(nextGame.Frame)&&nextGame.Frame.PlaylistAdds==1,
            "next game's OnInit (no reinstall) runs the full registration and reads Ready");
        var events=nextGame.Frame.InstanceDataStorage.Events;
        Check(events.Count(x=>x=="tree")==14&&events.Count(x=>x=="block")==14,"next game registers every restored storage entry again");
        // Own frame number: within one OnInit generation the memo identifies content by frame number.
        failedGame.Frame.Number=4242;
        Check(!ThirdTrialRuntime.IsFrameReady(failedGame.Frame),"the failed game's incomplete Frame still fails closed on content");
    }

    // T-043 review: view publication is presentation only. Its failure is logged and the
    // simulation (readiness, spawn lookup, progress) is unchanged.
    static void ViewPublicationIsPresentationOnly()
    {
        var b=new Fixture{FailPublish=true};b.Install();b.Init();
        Check(ThirdTrialRuntime.Enabled&&ThirdTrialRuntime.IsFrameReady(b.Frame)&&EnemyRestorationRuntime.Publications==0&&b.Frame.PlaylistAdds==1,
            "view publication failure leaves the simulation Ready");
        Check(Last("[third-trial] VIEW PUBLICATION FAILED").Contains("simulation unaffected")&&Last("[third-trial] SIMULATION READY").Length>0,
            "view publication failure logged as presentation-only");
        b.Frame.SourcePlaylist=ThirdTrialPolicy.PlaylistGuid;
        Check((bool)Invoke("BeforeRuleUpdate",b.Frame)&&ThirdTrialRuntime.TryGetNpc(b.Frame,b.Catalog.Profiles[5].Key,out _),
            "view publication failure: progress and spawn lookup unchanged");
    }

    // T-043 review: every simulation answer is a function of (Frame content, this game's
    // OnInit result). A peer that just ran OnInit (a late joiner) answers exactly like a
    // peer that already evaluated failing frames, for the same Frames.
    static void AnswersAreFrameFunctions()
    {
        var host=new Fixture();host.Install();host.Init();
        var frames=new[]
        {
            SnapshotOf(host.Frame,9000,true),
            SnapshotOf(host.Frame,9001,true,Changed(a=>{if(a is InfiniteDungeonPlaylist q)q.Entries[2].Nuggets[0]=new(){Id=new(){Value=5}};})),
            SnapshotOf(host.Frame,9002,true,Changed(a=>{if(a is NpcData n)n.Export.Controller.Id=new(){Value=6};})),
            SnapshotOf(host.Frame,9003,false),
        };
        frames[3].DynamicAssetDB.Assets.Remove(ThirdTrialPolicy.PlaylistGuid);
        string Answers()
        {
            var text=new List<string>();
            foreach(var frame in frames)
            {
                frame.Number+=10000; // a different frame number each round: no memo reuse
                var r=ThirdTrialRuntime.Evaluate(frame);
                frame.SourcePlaylist=ThirdTrialPolicy.PlaylistGuid;
                text.Add(r.State+"|"+r.Field+"|"+(bool)Invoke("BeforeRuleUpdate",frame)+"|"+ThirdTrialRuntime.TryGetNpc(frame,host.Catalog.Profiles[7].Key,out _)+
                    "|"+(ThirdTrialRuntime.ResolveReadyPlaylist(frame)!=null));
            }
            return string.Join(";",text);
        }
        string hostAnswers=Answers();
        Check(hostAnswers.StartsWith("Ready||True|True|True;Foreign|Entries[2].Nuggets[0]|False|False|False;",StringComparison.Ordinal),
            "host answers: Ready advances, Foreign freezes; got "+hostAnswers);
        string again=Answers();
        Check(again==hostAnswers,"repeating after Foreign/Absent verified frames gives the same answers (nothing sticky)");
        var joiner=new Fixture();
        TrialRepairLog.Dispatch(typeof(InitializeContentSystem),"OnInit",joiner.Frame,()=>new InitializeContentSystem().OnInit(joiner.Frame));
        Check(Answers()==hostAnswers,"a fresh OnInit (late joiner) answers the same Frames exactly like the host");
    }

    static void AdoptsContentEqualPlaylist(InfiniteDungeonPlaylist own)
    {
        var b=new Fixture();var restored=own.Copy();
        b.Frame.DynamicAssetDB.Assets.Add(ThirdTrialPolicy.PlaylistGuid,restored);
        b.Install();b.Init();
        Check(ThirdTrialRuntime.Enabled&&ThirdTrialRuntime.IsFrameReady(b.Frame)&&b.Frame.PlaylistAdds==0&&ReferenceEquals(ThirdTrialRuntime.ResolveReadyPlaylist(b.Frame),restored),
            "content-equal private playlist already in the Frame is adopted without a second AddAsset");
        Check(Logs("[third-trial] private playlist already in this Frame with equal content")>=1,"adoption logged");
    }

    static void SelfTest()
    {
        var ok=new Fixture();ok.Install();ok.Init();
        Check(Last("[third-trial] ONLINE-COPY CHECK").Contains("ONLINE-COPY CHECK ok;")&&Last("[third-trial] SIMULATION READY").Contains("predicate=strict"),
            "self-test: serializer copies keep every compared field");
        Check(ok.Frame.Context.AssetSerializer.Written.Count(x=>!FakeSerializer.IsTemplate(x))==29,"self-test round-trips the playlist plus 14 NPC and 14 controller assets");
        Check(Last("[third-trial] SIMULATION READY").Contains("storageIndex digest="),"storage indices logged at OnInit for peer comparison");
        var key=ok.Catalog.Profiles[11].Key;EnemyRestorationRuntime.LookupOptions.Clear();
        Check(ThirdTrialRuntime.TryGetNpc(SnapshotOf(ok.Frame,90,false),key,out _)&&EnemyRestorationRuntime.LookupOptions.Single()==TrialContentOptions.Strict,
            "strict self-test: the spawn lookup gets the strict predicate");
        var noPath=new Fixture();noPath.Frame.Context.AssetSerializer.DropPath=true;noPath.Install();noPath.Init();
        Check(ThirdTrialRuntime.Enabled&&Last("[third-trial] ONLINE-COPY CHECK").Contains("Path dropped")&&Last("[third-trial] SIMULATION READY").Contains("predicate=without-path"),
            "self-test: Path not kept -> Path dropped from the predicate");
        var pathless=SnapshotOf(noPath.Frame,100,false,Changed(a=>a.Path=null));
        Check(ThirdTrialRuntime.IsFrameReady(pathless),"Path-less online copies ready after the Path drop");
        // T-043 review: readiness and the spawn lookup use the same options, so a Frame that
        // reads Ready after the Path drop also resolves every restored NPC (no mid-run block).
        EnemyRestorationRuntime.LookupOptions.Clear();
        Check(noPath.Catalog.Profiles.All(profile=>ThirdTrialRuntime.TryGetNpc(pathless,profile.Key,out var n)&&n.Id.Value==profile.NpcGuid)&&
              EnemyRestorationRuntime.LookupOptions.Count==14&&EnemyRestorationRuntime.LookupOptions.All(o=>o==TrialContentOptions.WithoutPath),
            "Path-less online copies resolve every restored NPC; the lookup receives the without-path predicate");
        // T-043 review: a failed self-test (any field other than Path) makes every Frame of the
        // game read Foreign (online-copy), original objects and rebuilt copies alike.
        var lost=new Fixture();lost.Frame.Context.AssetSerializer.DropSpawnPoint=true;lost.Install();lost.Init();
        Check(Last("[third-trial] ONLINE-COPY CHECK").Contains("FAILED field=SpawnPoint")&&Last("[third-trial] SIMULATION REGISTERED").Contains("closed on every Frame"),
            "self-test failure names the field and closes the trial for this game");
        Check(!ThirdTrialRuntime.Enabled&&lost.Frame.PlaylistAdds==1&&lost.Frame.InstanceDataStorage.Events.Count(x=>x=="block")==14,
            "self-test failure still completes the storage registration (indices stay aligned with other peers)");
        var original=ThirdTrialRuntime.Evaluate(lost.Frame);
        var rebuilt=ThirdTrialRuntime.Evaluate(SnapshotOf(lost.Frame,101,false));
        var lostCopy=ThirdTrialRuntime.Evaluate(SnapshotOf(lost.Frame,102,false,Changed(a=>{if(a is InfiniteDungeonPlaylist q)q.SpawnPoint=default;})));
        Check(original.State==TrialFrameReadiness.Foreign&&original.Field=="online-copy:SpawnPoint"&&
              rebuilt.State==original.State&&rebuilt.Field==original.Field&&lostCopy.State==original.State&&lostCopy.Field==original.Field,
            "self-test failure: original objects, rebuilt copies and lossy copies give the identical answer");
        lost.Frame.SourcePlaylist=ThirdTrialPolicy.PlaylistGuid;
        Check(ThirdTrialRuntime.ResolveReadyPlaylist(lost.Frame)==null&&!(bool)Invoke("BeforeRuleUpdate",lost.Frame)&&
              !ThirdTrialRuntime.TryGetNpc(lost.Frame,lost.Catalog.Profiles[0].Key,out _),"self-test failure: remap null, progress frozen, no NPC");
        int onlineCopyLogs=Logs("[third-entry] FOREIGN (online-copy self-test failed)");
        ThirdTrialRuntime.Evaluate(SnapshotOf(lost.Frame,103,true));ThirdTrialRuntime.Evaluate(SnapshotOf(lost.Frame,104,true));
        Check(Logs("[third-entry] FOREIGN (online-copy self-test failed)")==onlineCopyLogs+1,"online-copy state logged once per state change (verified frames only)");
        Check(Last("[third-entry] FOREIGN (online-copy self-test failed)").Contains("field=online-copy:SpawnPoint")&&Last("[third-entry] FOREIGN (online-copy").Contains("frame=103"),
            "verified online-copy state logged once with frame number");
        var broken=new Fixture();broken.Frame.Context.AssetSerializer.FailSelfTest=true;broken.Install();broken.Init();
        var brokenResult=ThirdTrialRuntime.Evaluate(broken.Frame);
        Check(!ThirdTrialRuntime.Enabled&&broken.Frame.PlaylistAdds==1&&Last("[third-trial] ONLINE-COPY CHECK").Contains("FAILED exception=")&&
              brokenResult.State==TrialFrameReadiness.Foreign&&brokenResult.Field=="online-copy:exception:InvalidOperationException",
            "self-test exception: registration completes, every Frame reads Foreign (online-copy)");
        var recovered=new Fixture();recovered.Install();recovered.Init();
        Check(ThirdTrialRuntime.Enabled&&ThirdTrialRuntime.IsFrameReady(recovered.Frame),"a later game with a passing self-test reads Ready again");
    }

    sealed class FourthFixture
    {
        public readonly Frame Frame=new();public readonly InfiniteDungeonPlaylist Original=Template();
        public FourthFixture(bool keepersAssets=false)
        {
            void Add(AssetObject a,long id){a.Guid=new(){Value=id};Frame.Assets[id]=a;}
            Add(new InfiniteDungeonFloorData(),FourthTrialPolicy.BossFloorGuid);
            Add(new NuggetData(),FourthTrialPolicy.ExecutionerNuggetGuid);
            Add(new WorldSpawnPointData(),FourthTrialPolicy.SpawnPointGuid);
            if(keepersAssets)
            {
                Add(new InfiniteDungeonFloorData(),FourthKeepersPolicy.ArenaFloorGuid);
                Add(new NuggetData(),FourthKeepersPolicy.ArenaNuggetGuid);
                Add(new NuggetData(),FourthKeepersPolicy.ArenaLightsNuggetGuid);
                Add(new NuggetData(),FourthKeepersPolicy.ArenaEnvironmentNuggetGuid);
            }
            Frame.Context.ResourceManager.Assets.Add(FourthTrialPolicy.TemplatePlaylistGuid,Original);
        }
        public void Init()=>typeof(FourthTrialRuntime).GetMethod("AfterInit",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{Frame});
        public InfiniteDungeonPlaylist Private=>Frame.DynamicAssetDB.FindAsset(new(){Value=FourthTrialPolicy.PrivatePlaylistGuid})?.TryCast<InfiniteDungeonPlaylist>();
    }

    static void FourthRuntime()
    {
        FourthTrialRuntime.KeepersRouteProbe=null;
        FourthTrialRuntime.StopWithoutNativeReads();FourthTrialRuntime.Install();
        Check(TrialRepairLog.Hooks.Any(h=>h.PatchType==typeof(FourthTrialRuntime)&&h.Postfix=="AfterInit"&&h.TargetType==typeof(InitializeContentSystem)),"fourth: OnInit postfix registered");
        var f=new FourthFixture();string source=Snapshot(f.Original);f.Init();var p=f.Private;
        Check(FourthTrialRuntime.Enabled&&FourthTrialRuntime.IsFrameReady(f.Frame)&&f.Frame.FourthPlaylistAdds==1&&p!=null&&p.Pointer!=f.Original.Pointer,"fourth: OnInit registers a clone and is ready");
        Check(p.Entries.Count==2&&(int)p.PlaylistType==2&&p.SpawnPoint.Id.Value==FourthTrialPolicy.SpawnPointGuid&&p.Path==FourthTrialPolicy.Path&&
              !p.Entries[0].RandomizedFromType&&(int)p.Entries[0].FloorType==4&&p.Entries[0].SpecificFloor.Id.Value==FourthTrialPolicy.BossFloorGuid&&
              p.Entries[0].Nuggets.Length==1&&p.Entries[0].Nuggets[0].Id.Value==FourthTrialPolicy.ExecutionerNuggetGuid&&
              p.Entries[1].RandomizedFromType&&(int)p.Entries[1].FloorType==4&&p.RespiteRoomRange.X==0&&p.RespiteRoomRange.Y==0&&Snapshot(f.Original)==source,
            "fourth: Broken Vow BossRush + native reward; template untouched");
        Check(Last("[fourth-trial] ONLINE-COPY CHECK").Contains("ok;")&&DigestOf(Last("[fourth-trial] SIMULATION READY")).Length==16,"fourth: self-test ok and digest logged");
        var snap=SnapshotOf(f.Frame,10,true);var copy=snap.DynamicAssetDB.FindAsset(new(){Value=FourthTrialPolicy.PrivatePlaylistGuid});
        Check(copy.Pointer!=p.Pointer&&FourthTrialRuntime.IsFrameReady(snap)&&ReferenceEquals(FourthTrialRuntime.ResolveReadyPlaylist(snap),copy),
            "fourth: rebuilt (online) Frame is ready and remaps to its own copy");
        string ready=Last("[fourth-entry] READY (content)");
        Check(Logs("[fourth-entry] READY (content)")==1&&ready.Contains("frame=10")&&DigestOf(ready)==DigestOf(Last("[fourth-trial] SIMULATION READY")),
            "fourth: READY (content) logged once, digest equals the OnInit original's");
        Check(!FourthTrialRuntime.IsFrameReady(SnapshotOf(f.Frame,11,true,Changed(a=>{if(a is InfiniteDungeonPlaylist q)q.Entries[0].Nuggets[0]=new(){Id=new(){Value=1}};})))&&
              Last("[fourth-entry] FOREIGN").Contains("field=Entries[0].Nuggets[0]"),"fourth: foreign nugget fails closed and is named");
        var absent=SnapshotOf(f.Frame,12,true);absent.DynamicAssetDB.Assets.Clear();
        Check(!FourthTrialRuntime.IsFrameReady(absent)&&FourthTrialRuntime.ResolveReadyPlaylist(absent)==null&&Logs("[fourth-entry] WAIT (absent)")==1,"fourth: absent fails closed and logs WAIT (absent)");
        var noFloor=SnapshotOf(f.Frame,13,true);noFloor.Assets.Remove(FourthTrialPolicy.BossFloorGuid);
        Check(!FourthTrialRuntime.IsFrameReady(noFloor)&&Last("[fourth-entry] FOREIGN").Contains("field=Dependency:"+FourthTrialPolicy.BossFloorGuid),"fourth: missing static dependency fails closed");
        int count=TrialRepairLog.Messages.Count;
        Check(!FourthTrialRuntime.IsFrameReady(SnapshotOf(f.Frame,14,false,Changed(a=>a.Path="x")))&&TrialRepairLog.Messages.Count==count,"fourth: predicted frames not logged");
        var adopt=new FourthFixture();var restored=p.Copy();adopt.Frame.DynamicAssetDB.Assets.Add(FourthTrialPolicy.PrivatePlaylistGuid,restored);adopt.Init();
        Check(FourthTrialRuntime.Enabled&&adopt.Frame.FourthPlaylistAdds==0&&FourthTrialRuntime.IsFrameReady(adopt.Frame)&&
              ReferenceEquals(FourthTrialRuntime.ResolveReadyPlaylist(adopt.Frame),restored)&&Logs("[fourth-trial] private playlist already in this Frame with equal content")==1,
            "fourth: content-equal existing playlist adopted without a second AddAsset");
        var collide=new FourthFixture();collide.Frame.DynamicAssetDB.Assets.Add(FourthTrialPolicy.PrivatePlaylistGuid,
            new InfiniteDungeonPlaylist{Guid=new(){Value=FourthTrialPolicy.PrivatePlaylistGuid},Path="someone-else"});collide.Init();
        Check(!FourthTrialRuntime.Enabled&&!FourthTrialRuntime.IsFrameReady(collide.Frame)&&!FourthTrialRuntime.IsFrameReady(snap)&&collide.Frame.FourthPlaylistAdds==0&&
              Last("[fourth-trial] UNAVAILABLE").Contains("GUID collision: field=Path"),"fourth: content-different existing playlist is a collision and seals the route");
        Next(snap);Check(!FourthTrialRuntime.IsFrameReady(snap)&&Logs("[fourth-entry] SEALED")==1,"fourth: sealed module never reads Ready, logged once");
        Check(Last("[fourth-trial] UNAVAILABLE for this game").Contains("MAY DESYNC"),"fourth: failed OnInit names the desync risk");
        // T-043 review: the failed OnInit closes that game only; the next game re-registers.
        var nextGame=new FourthFixture();nextGame.Init();
        Check(FourthTrialRuntime.Enabled&&FourthTrialRuntime.IsFrameReady(nextGame.Frame)&&nextGame.Frame.FourthPlaylistAdds==1,
            "fourth: next game's OnInit (no reinstall) reads Ready again");
        // T-043 review: a failed self-test gives every Frame the same Foreign (online-copy) answer.
        var lost=new FourthFixture();lost.Frame.Context.AssetSerializer.DropSpawnPoint=true;lost.Init();
        var roots=(List<InfiniteDungeonPlaylist>)typeof(FourthTrialRuntime).GetField("CreatedPlaylists",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        Check(roots.Count==1 && ReferenceEquals(roots[0],lost.Private),"fourth: only the current game's clone remains rooted");
        var original=FourthTrialRuntime.Evaluate(lost.Frame);var rebuilt=FourthTrialRuntime.Evaluate(SnapshotOf(lost.Frame,20,false));
        Check(!FourthTrialRuntime.Enabled&&lost.Frame.FourthPlaylistAdds==1&&original.State==TrialFrameReadiness.Foreign&&original.Field=="online-copy:SpawnPoint"&&
              rebuilt.State==original.State&&rebuilt.Field==original.Field&&FourthTrialRuntime.ResolveReadyPlaylist(lost.Frame)==null,
            "fourth: self-test failure closes original and rebuilt Frames identically");
        Check(Last("[fourth-trial] SIMULATION REGISTERED").Contains("ONLINE-COPY CHECK FAILED field=SpawnPoint"),"fourth: self-test failure logged");

        try
        {
            FourthTrialRuntime.KeepersRouteProbe=_=>true;
            var keepers=new FourthFixture(keepersAssets:true);keepers.Init();
            var playlist=keepers.Private;
            Check(playlist!=null&&playlist.Entries.Count==3&&playlist.Path==FourthKeepersPolicy.Path,
                "fourth: true probe builds the three-entry Keepers playlist");
            var arena=playlist.Entries[0];
            Check(!arena.RandomizedFromType&&(int)arena.FloorType==2&&arena.SpecificFloor.Id.Value==FourthKeepersPolicy.ArenaFloorGuid&&
                  Enumerable.Range(0,arena.Nuggets.Length).Select(i=>arena.Nuggets[i].Id.Value).SequenceEqual(new[]
                  {FourthKeepersPolicy.ArenaNuggetGuid,FourthKeepersPolicy.ArenaLightsNuggetGuid,FourthKeepersPolicy.ArenaEnvironmentNuggetGuid}),
                "fourth: Keepers arena has the fixed floor and three ordered nuggets");
            Check(FourthTrialRuntime.Evaluate(keepers.Frame).State==TrialFrameReadiness.Ready,
                "fourth: Keepers playlist reads Ready");

            FourthTrialRuntime.KeepersRouteProbe=_=>throw new InvalidOperationException("fixture Keepers probe failure");
            var fallback=new FourthFixture(keepersAssets:true);fallback.Init();
            Check(fallback.Private?.Entries.Count==2&&fallback.Private.Path==FourthTrialPolicy.Path&&FourthTrialRuntime.IsFrameReady(fallback.Frame),
                "fourth: throwing probe falls back to the ready two-entry classic playlist");
        }
        finally
        {
            FourthTrialRuntime.KeepersRouteProbe=null;
            FourthTrialRuntime.StopWithoutNativeReads();
        }
    }
    static void CheckOfficialInitializationOrder()
    {
        var f=new Fixture();f.Install();
        var installed=TrialRepairLog.Hooks.Single(h=>h.Postfix=="AfterInit");
        Console.WriteLine("INIT ORDER actual production hook: "+installed.TargetType.Name+"."+installed.Method+" postfix "+installed.Postfix);
        TrialRepairLog.Dispatch(typeof(StartOfFrameSystem),"OnInit",f.Frame,()=>new StartOfFrameSystem().OnInit(f.Frame));
        bool noEarlyAssets=f.Frame.DynamicAssetDB.Assets.Count==0&&f.Frame.PrivateAssetsPrepared==0&&f.Frame.Exports==0&&f.Frame.PlaylistAdds==0;
        bool exported=false;Exception error=null;
        try
        {
            TrialRepairLog.Dispatch(typeof(InitializeContentSystem),"OnInit",f.Frame,()=>new InitializeContentSystem().OnInit(f.Frame));
            exported=true;
        }
        catch(Exception caught){error=caught;}
        Console.WriteLine("INIT ORDER official content exported="+exported+"; pooled="+f.Frame.OfficialPooledExports+"; error="+error?.Message);
        Check(exported,"official ExportRandomAssets must finish before bootstrap; observed: "+error);
        Check(noEarlyAssets,"StartOfFrame cannot create restored assets, export blocks or register playlist before content");
        Check(installed.TargetType==typeof(InitializeContentSystem),"bootstrap registered at verified content completion");
        var events=f.Frame.InstanceDataStorage.Events;
        Check(events.IndexOf("official-content-complete")<events.IndexOf("assets"),"all private asset creation after native content export");
        Check(f.Frame.PrivateAssetsPrepared==64,"all sixty-four graph assets prepared only after native export");
        Check(f.Frame.OfficialContentExports==1&&f.Frame.OfficialPooledExports==1,"unrelated official pooled exports continue");
        Check(f.Frame.InstanceDataStorage.m_storageTeamData.m_storage.Count==1,"official static Team reused without duplicate Add");
        var team=f.Frame.InstanceDataStorage.m_storageTeamData.m_storage[0];
        Check(team.Pointer==f.Frame.Assets[f.Catalog.TeamGuid].Pointer,"reuse exact official static Team pointer");
        Check(ThirdTrialRuntime.IsFrameReady(f.Frame)&&f.Frame.PlaylistAdds==1,"bootstrap ready after content");
        int writes=f.Frame.InstanceDataStorage.Writes;
        TrialRepairLog.Dispatch(typeof(StartOfFrameSystem),"OnInit",f.Frame,()=>new StartOfFrameSystem().OnInit(f.Frame));
        Check(f.Frame.InstanceDataStorage.Writes==writes,"start-of-frame no bootstrap side effects");
    }
}
