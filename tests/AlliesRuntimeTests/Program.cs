using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using UnityEngine;

namespace Allies
{
    public sealed partial class AlliesMod
    {
        private static int passed;
        private static void Expect(bool ok, string scenario)
        {
            if (!ok) throw new Exception("FAIL " + scenario);
            Console.WriteLine("PASS " + scenario); passed++;
        }
        private static void World()
        {
            Il2CppReferenceArray<SystemBase> systems = new(); AfterCreateSystems(ref systems);
        }
        private static bool Action(string action, string key=null) => ExcavationHubBridge.TryExecuteAction(action,key);
        private static bool Blocked(ulong raw)
        {
            bool support=true, serialize=true; BaseEcsPersistentData data=new();
            AfterDoesSupportSerialization(raw,ref support);
            return !BeforePreSerialize(raw,ref data,ref serialize) && !support && !serialize && data==null;
        }
        private static unsafe void TestBrawlChurn(Frame f)
        {
            _settings = _settings with { Brawl = true };
            TeamComponent* Team(ulong raw) => (TeamComponent*)f.GetPointer(raw, 2);
            Team(4)->Data.Id.Value = AlliesPolicy.TeamDataEnemies;
            TickEnemyBrawl(f, 1);
            ((TransformComponent*)f.GetPointer(4, 3))->RawPosition.X.RawValue = 100L << 16;
            for (ulong raw = 1000; raw < 11000; raw++)
            {
                f.Entities.Add(raw);
                Team(raw)->Data.Id.Value = AlliesPolicy.TeamDataEnemies;
                TickEnemyBrawl(f, 1);
                if (ConvertedEnemySet.Count != 2 || !ConvertedEnemySet.Contains(raw) || !ConvertedEnemySet.Contains(4))
                    throw new Exception("brawl ledger retained history or lost a live enemy at raw=" + raw);
                f.Entities.Remove(raw);
            }
            Expect(true, "10000 conversions track only current and distant live enemies");
            for (ulong raw = 12000; raw < 12256; raw++)
            {
                f.Entities.Add(raw);
                Team(raw)->Data.Id.Value = AlliesPolicy.TeamDataEnemies;
            }
            for (int i = 0; i < 12; i++) TickEnemyBrawl(f, 1);
            PendingLogs.FlushBatch(_logPath, 512);
            Expect(MelonLoader.MelonLogger.Lines.Count(s => s.Contains("brawl cap ") && s.Contains("tracked=256 cap=256 deferred=1")) == 3 &&
                MelonLoader.MelonLogger.Lines.Count(s => s.Contains("brawl prune ") && s.Contains("removed=1 retained=1 cap=256")) == 3, "per-world prune and capacity samples bounded");
            ulong deferred = f.Entities.Single(e => e >= 12000 && Team(e)->Data.Id.Value == AlliesPolicy.TeamDataEnemies);
            Expect(ConvertedEnemySet.Count == 256 && !ConvertedEnemySet.Contains(deferred), "at capacity leave overflow faction untouched");
            f.Entities.Remove(f.Entities.First(e => e >= 12000 && e != deferred));
            TickEnemyBrawl(f, 1);
            Expect(ConvertedEnemySet.Count == 256 && ConvertedEnemySet.Contains(deferred), "released slot admits deferred enemy");
            _settings = _settings with { Brawl = false };
            TickEnemyBrawl(f, 1);
            Expect(ConvertedEnemySet.Count == 0 && Team(4)->Data.Id.Value == AlliesPolicy.TeamDataEnemies, "disable restores live out-of-range enemy");
        }
        public static unsafe int Main()
        {
            var mod=new AlliesMod(); _enabled=_buildGuardPassed=true;
            var patches=_harmony=new HarmonyLib.Harmony("fake");
            ExcavationHubBridge.HubControlled=true;
            _enemyFriendlyFireEntry=new();
            using var f=new Frame();
            World();
            Expect(!Action("pet_buff"),"no hero after create");
            // Same Frame wrapper and reused entity raw throughout, including world transitions.
            UiSnapshot old=null;
            for (int n=1;n<=1800;n++)
            {
                f.Number=n;
                switch(n)
                {
                    case 2: GUILayout.Click="触发180s官方撸狗Buff"; ExcavationHubBridge.DrawHubContent(400); break;
                    case 3: Expect(f.Buffs==1 && GUILayout.Click==null,"real Hub button -> verified consumer"); Action("pet_buff"); f.Verified=false; break;
                    case 4: f.Verified=true; break;
                    case 5: Expect(f.Buffs==1,"predicted frame discards request"); Action("pet_buff"); f.Session.IsOffline=false; break;
                    case 6: Expect(!Action("pet_buff") && f.Buffs==1,"online transition invalidates offline snapshot"); f.Session.IsOffline=true; break;
                    case 7: Action("pet_buff"); f.NullGame=true; break;
                    case 8: Expect(!Action("pet_buff") && f.Buffs==1,"unknown game is not authoritative-offline"); f.NullGame=false; break;
                    case 9: Action("pet_buff"); f.Hero=4; break;
                    case 10: Expect(f.Buffs==1,"changed verified hero rejects old request"); f.MissingHero=true; break;
                    case 11: Expect(!Action("pet_buff"),"raw without HeroComponent not a hero"); f.MissingHero=false; break;
                    case 12: old=_uiSnapshot; Action("pet_buff"); World(); break;
                    case 13: Expect(f.Buffs==1 && !EnqueueCommand(CommandKind.ApplyPetBuff,snapshot:old),"world epoch rejects delayed click with reused raw"); f.Hero=1; break;
                    case 14: Action("spawn_ally","hammer"); f.Chunk=55; f.Root=56; break;
                    case 15: Expect(f.Spawns==0,"dead chunk + root: no native spawn"); f.Root=2; f.InstanceDataStorage.m_storageEntityData.m_lookup[42]=2; Action("spawn_ally","hammer"); break;
                    case 16: Expect(f.Spawns==0,"missing prototype: no native spawn"); f.InstanceDataStorage.m_storageEntityData.m_lookup[42]=1; Action("spawn_ally","hammer"); break;
                    case 17: Expect(f.Spawns==1 && f.UsedScope==2 && Blocked(101) && !Blocked(1),"live root fallback, both save guards selective");
                        f.ThrowDestroy=true; Action("dismiss_allies"); break;
                    case 18: Expect(Blocked(101) && ActiveAlliesList.Count==1,"destroy throws: both guards and owner survive");
                        f.ThrowDestroy=false; f.DelayDestroy=true; Action("dismiss_allies"); break;
                    case 19: Expect(Blocked(101) && f.Pending==101,"pending destruction is not confirmation"); f.Entities.Remove(101); f.Pending=0; f.DelayDestroy=false; break;
                    case 61: Expect(!Blocked(101) && ActiveAlliesList.Count==0,"verified absence releases ownership");
                        f.ThrowTeam=true; f.ThrowDestroy=true; f.Chunk=3; Action("spawn_pet",AlliesPolicy.PetDogs[0].Key); break;
                    case 62: Expect(f.Spawns==2 && f.UsedScope==3 && Blocked(102) && ActivePetsList.Count==0,"post-spawn fault: rollback failure quarantines entity"); f.ThrowDestroy=f.ThrowTeam=false; break;
                    case 121: Expect(!Blocked(102) && !f.Entities.Contains(102),"rollback retried without repeating spawn"); Action("toggle_brawl"); Action("toggle_brawl"); break;
                    case 122: Expect(!_enemyFriendlyFireEnabled,"two queued toggles cancel");
                        for(int i=0;i<32;i++) if(!Action("pet_buff")) throw new Exception("premature queue cap");
                        Expect(!Action("pet_buff"),"queue cap"); break;
                    case 123: Expect(f.Buffs==9,"max eight per verified frame"); World(); break;
                    case 124: old=_uiSnapshot; break;
                    case 200: Expect(ReferenceEquals(old,_uiSnapshot),"idle frames reuse published snapshot"); Action("pet_buff"); f.ThrowGame=true; break;
                    case 201: Expect(!Action("pet_buff") && f.Buffs==9,"throwing Game invalidates pending requests"); f.ThrowGame=false; break;
                    case 205: _damageProtectionActive=false; Action("spawn_ally","hammer"); break;
                    case 206: Expect(f.Spawns==2,"incompatible native protection refuses spawn"); _damageProtectionActive=true; break;
                    case 210:
                        MelonLoader.MelonPreferences.FailSave=true; _prefsDirty=1;
                        for(int j=0;j<100;j++) mod.OnUpdate();
                        Expect(Faults.Disabled("update") && !Faults.Disabled("end-of-frame"),"update entry contains repeated preference failures");
                        MelonLoader.MelonPreferences.FailSave=false; ExcavationHubBridge.HubControlled=false; _panelVisible=GUI.ThrowBox=true;
                        for(int j=0;j<100;j++) mod.OnGUI();
                        Expect(Faults.Disabled("gui"),"standalone GUI exceptions locally contained");
                        GUI.ThrowBox=false; ExcavationHubBridge.HubControlled=true; break;
                    case 250: World(); f.ThrowVerified=true; break;
                    case 1600:
                        PendingLogs.FlushBatch(_logPath, 512);
                        Expect(Faults.Disabled("end-of-frame") && MelonLoader.MelonLogger.Lines.Count(s=>s.Contains("end-of-frame DISABLED suppressed="))==1 && MelonLoader.MelonLogger.Lines.Count(s=>s.Contains("fake verified getter"))==1,"getter storm bounded; one stack, one breaker");
                        f.ThrowVerified=false; World(); break;
                    case 1601: Expect(_uiSnapshot.HeroBound && !Faults.Disabled("end-of-frame"),"next world recovers after breaker"); Action("spawn_ally","hammer"); Action("toggle_brawl"); ((TeamComponent*)f.GetPointer(4,2))->Data.Id.Value=AlliesPolicy.TeamDataEnemies; break;
                    case 1602: Expect(Blocked(103) && ConvertedEnemySet.Contains(4),"tracked mercenary and converted enemy"); break;
                    case 1700:
                        mod.OnDeinitializeMelon(); f.ThrowDestroy=true;
                        Expect(patches.Releases==0 && Blocked(103) && !Action("pet_buff"),"unload rejects UI, retains cleanup/save hooks"); break;
                    case 1701:
                        Expect(patches.Releases==0 && Blocked(103) && ((TeamComponent*)f.GetPointer(4,2))->Data.Id.Value==AlliesPolicy.TeamDataEnemies,"failed destroy does not lose faction rollback"); f.ThrowDestroy=false; break;
                }
                AfterEndOfFrame(f);
            }
            Expect(patches.Releases==1 && !Blocked(103) && !f.Exists(103) && !_stopping,"cleanup acknowledged before unpatch");
            // Park the simulation inside Destroy; deinit must not unpatch or clear the list under it.
            _enabled=true; _harmony=patches; World(); AfterEndOfFrame(f);
            Action("spawn_ally","hammer"); AfterEndOfFrame(f); Action("dismiss_allies");
            using var entered=new ManualResetEventSlim(); using var resume=new ManualResetEventSlim(); using var attempting=new ManualResetEventSlim();
            f.DuringDestroy=()=>{ entered.Set(); resume.Wait(TimeSpan.FromSeconds(5)); };
            var sim=Task.Run(()=>AfterEndOfFrame(f));
            Expect(entered.Wait(TimeSpan.FromSeconds(3)),"tick parked inside destroy");
            var unload=Task.Run(()=>{ attempting.Set(); mod.OnDeinitializeMelon(); });
            Expect(attempting.Wait(TimeSpan.FromSeconds(3)) && !Monitor.TryEnter(SessionGate) && Blocked(104) && patches.Releases==1,"in-flight tick owns teardown barrier and both save guards");
            resume.Set(); Task.WaitAll(sim,unload);
            Expect(!Blocked(104) && ConvertedEnemySet.Contains(4) && patches.Releases==1,"new world retained preference: live converted enemy still holds cleanup lease");
            AfterEndOfFrame(f);
            Expect(!Blocked(104) && patches.Releases==2,"concurrent unload commits after confirmed destruction");
            _enabled=true; World(); AfterEndOfFrame(f);
            TestBrawlChurn(f);
            Console.WriteLine($"AlliesRuntimeTests: {passed}/{passed} scenarios; 1800 consecutive frames + unload interleave"); return 0;
        }
    }
}
