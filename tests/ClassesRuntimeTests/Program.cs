using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using MelonLoader;

namespace Classes;

public sealed partial class ClassesMod
{
    public static unsafe void Main()
    {
        var temp = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "replay-" + Guid.NewGuid().ToString("N")));
        MelonLoader.Utils.MelonEnvironment.UserDataDirectory = temp.FullName;
        int passed = 0;
        void Check(bool ok, string scenario) { if (!ok) throw new Exception(scenario); Console.WriteLine("PASS " + scenario); passed++; }
        var mod = new ClassesMod();
        var f = new Frame();
        Il2CppReferenceArray<SystemBase> systems = new();
        void Reset() => AfterCreateSystems(ref systems);
        // T-135 removed the panel/Hub callers; drive the staged edit entry point directly.
        bool Select(int id) => Submit(_binding, EditKind.Select, id);
        bool SelectFirst() => Select(ClassesCatalog.All[0].EnumId);
        bool AddRank() => Submit(_binding, EditKind.Adjust, 0, +1);
        bool Respec() => Submit(_binding, EditKind.Respec);
        bool Clear() => Select(0);
        StatsComponent Extract() { var s = new StatsComponent {Value=17}; AfterExtractStats(f,f.Hero,null,&s); return s; }
        try
        {
            mod.OnInitializeMelon();
            Check(_enabled && HarmonyLib.Harmony.Hooks == 4, "install four real callback contracts");
            Check(!SelectFirst() && !Respec() && Requests.IsEmpty && !File.Exists(_profilePath), "menu preview cannot create default profile");
            Reset();
            var a = f.Data.CrossReferences.Characters[0];
            long idleStart = 0;
            int idleRefreshes = 0;
            for (int tick = 0; tick < 1800; ++tick)
            {
                switch (tick)
                {
                    case 1:
                        Check(SelectFirst() && !Requests.IsEmpty && !File.Exists(_profilePath), "edit request queues without side effects"); break;
                    case 2:
                        Check(_binding.Build.HasActiveEffects && Extract().Added > 0 && File.Exists(_profilePath), "verified consumer persists then publishes");
                        AddRank(); break;
                    case 3:
                        Check(_binding.Build.TraitRanks[0] == 1 && _binding.Build.Effects.Length >= 2, "trait request reaches sim");
                        StatsComponent.SIZE=16; Check(Extract().Added==0,"unexpected native layout rejected"); StatsComponent.SIZE=2840;
                        StatsComponent.FailAt = 2; var s = Extract(); StatsComponent.FailAt = 0;
                        Check(s.Value == 17 && s.Added == 0, "second Add throws after mutation: destination unchanged");
                        Respec(); break;
                    case 4:
                        Check(_binding.Build.TraitRanks[0] == 0, "respec committed");
                        {
                            string before = File.ReadAllText(_profilePath); var old = _binding;
                            if (OperatingSystem.IsWindows())
                            {
                                using (File.Open(_profilePath,FileMode.Open,FileAccess.Read,FileShare.Read)) { Clear(); AfterEndOfFrame(f); }
                            }
                            else
                            {
                                // POSIX rename ignores share locks: block the destination with a directory instead.
                                File.Move(_profilePath, _profilePath + ".held");
                                Directory.CreateDirectory(_profilePath);
                                try { Clear(); AfterEndOfFrame(f); }
                                finally { Directory.Delete(_profilePath); File.Move(_profilePath + ".held", _profilePath); }
                            }
                            Check(ReferenceEquals(_binding,old) && PendingLogs.Any(l => l.Contains("profile save failed")) && File.ReadAllText(_profilePath)==before && temp.GetFiles("*.tmp").Length==0, "locked destination: rollback memory, bytes, temp and log");
                        }
                        break;
                    case 5:
                        Clear(); f.Data.CrossReferences.Characters[0] = new(new(3,4));
                        Check(Extract().Added==0,"B reuses A raw before EOF: zero old effects"); break;
                    case 6:
                        Check(_binding.Build.ClassEnumId==0 && Requests.IsEmpty && _store.Profiles.Count==1,"B did not consume A request");
                        SelectFirst(); Reset();
                        Check(!_binding.Ready && Requests.IsEmpty && Extract().Added==0,"cross-session queue dropped immediately"); break;
                    case 7:
                        SelectFirst(); f.Verified=false; break;
                    case 8:
                        Check(!_binding.Ready && Requests.IsEmpty && _store.Profiles.Count==1,"prediction cannot approve edits"); f.Verified=true; break;
                    case 9:
                        SelectFirst(); f.IsOffline=false; break;
                    case 10:
                        Check(!_binding.Ready && Requests.IsEmpty && _store.Profiles.Count==1,"online transition rejects queued request"); f.IsOffline=true; f.Index=-1; break;
                    case 11:
                        Check(!_binding.Ready,"invalid save index read-only"); f.Index=0; f.ExistsNow=false; break;
                    case 12:
                        Check(!_binding.Ready,"nonexistent hero refused"); f.ExistsNow=true; f.Data.CrossReferences.Characters[0]=a; break;
                    case 13:
                        Check(_binding.Build.HasActiveEffects,"return to A restores A only");
                        Il2CppMoon.TheLoop.ViewFrame.ThrowActive=true;
                        for(int i=0;i<5;i++) mod.OnUpdate();
                        Il2CppMoon.TheLoop.ViewFrame.ThrowActive=false;
                        Check(_updateFault.Disabled && _uiBinding==null && !Select(0) && Requests.IsEmpty && !_eofFault.Disabled,"view getter fuse makes edits read-only without disabling simulation");
                        break;
                    case 14:
                        Reset(); Check(!_updateFault.Disabled && !_statsFault.Disabled,"new session rearms independent faults"); break;
                    case 16: idleStart=GC.GetAllocatedBytesForCurrentThread(); idleRefreshes=StatsSystem.Refresh; break;
                    case 916:
                        long idleBytes=GC.GetAllocatedBytesForCurrentThread()-idleStart;
                        Check(idleBytes==0 && StatsSystem.Refresh==idleRefreshes,"900 stable fake frames: zero managed allocations or redundant refreshes");
                        f.ThrowVerified=true; f.Reads=0; break;
                    case 1798:
                        Check(_eofFault.Disabled && f.Reads==5 && !_binding.Ready,"persistent IsVerified fault stops native reads after five failures");
                        Check(MelonLogger.Lines.Count(l=>l.Contains("EOF ERROR") && l.Contains("get_IsVerified"))==1 && MelonLogger.Lines.Count(l=>l.Contains("DISABLED EOF") && l.Contains("suppressed=4"))==1 && MelonLogger.Lines.Count<64,"one stack and one fuse, bounded logs");
                        Reset(); f.ThrowVerified=false; break;
                }
                AfterEndOfFrame(f); mod.OnUpdate();
            }
            Check(_binding.Build.HasActiveEffects && Extract().Added>0, "1800 frames: recovered, A class applied");
            var stale = _binding; Reset(); AfterEndOfFrame(f); mod.OnUpdate();
            Requests.Enqueue(new(stale, EditKind.Select, 0, 0)); AfterEndOfFrame(f);
            Check(_binding.Build.HasActiveEffects && Requests.IsEmpty,"late delivery after reset rejected even for same hero and slot");
            foreach (var cls in ClassesCatalog.All)
            {
                if (_binding.Build.ClassEnumId == cls.EnumId) continue;
                if (!Select(cls.EnumId)) throw new Exception("confirmed binding must accept edit: " + cls.EnumId);
                AfterEndOfFrame(f); mod.OnUpdate();
                if (_binding.Build.ClassEnumId!=cls.EnumId) throw new Exception("wrong class selection: " + cls.EnumId);
            }
            Check(true,"all 20 classes: explicit request commits the requested id");
            Clear(); AfterEndOfFrame(f);
            Check(_binding.Build.ClassEnumId==0,"clear request reaches verified consumer");
            mod.OnUpdate(); SelectFirst(); AfterEndOfFrame(f); mod.OnUpdate();
            mod.OnDeinitializeMelon(); Check(!_binding.Ready && !_enabled && HarmonyLib.Harmony.Hooks==0,"unload clears callbacks and authority");
            mod.OnInitializeMelon(); AfterEndOfFrame(f); Check(!_binding.Ready,"late EOF before next CreateSystems has no authority"); Reset(); AfterEndOfFrame(f);
            Check(_binding.Build.HasActiveEffects && HarmonyLib.Harmony.Hooks==4,"reload reads committed profile, no duplicate hooks");
            Il2CppMoon.TheLoop.ViewFrame.ThrowActive=true;
            for(int i=0;i<10;i++) mod.OnUpdate();
            Check(_updateFault.Disabled && _uiBinding==null && !_eofFault.Disabled,"view getter fuse blocks edits without disabling simulation");
            Il2CppMoon.TheLoop.ViewFrame.ThrowActive=false;
            Console.WriteLine($"ClassesRuntimeTests: {passed}/{passed} scenarios passed, 1800 simulation frames");
        }
        finally { mod.OnDeinitializeMelon(); temp.Delete(true); }
    }
}
