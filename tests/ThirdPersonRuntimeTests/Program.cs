using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using UnityEngine;
using ThirdPerson;

return ThirdPersonMod.RunScenarios();

namespace ThirdPerson
{
    public sealed partial class ThirdPersonMod
    {
        internal static int RunScenarios()
        {
            var mod = new ThirdPersonMod();
            _enabled = true; _self = mod;
            _settings = ThirdPersonPolicy.NormalizeSettings(true,"F7",4.2f,1.65f,1.45f,.55f,65,2,true,true,true);
            var keys = new HashSet<int>();
            ReadKey = vk => keys.Contains(vk) ? short.MinValue : (short)0;
            var a = new PlayerCamera();
            var original = new ThirdPersonCameraConfig { DefaultDistance=11, ThirdPersonFOV=87 };
            var b = new PlayerCamera { Local=false, ThirdPersonConfig=original, Current=PlayerCameraMode.ThirdPerson };
            a.ThirdPersonConfig=original; PlayerCamera.All.AddRange(new[]{b,a});
            var frame = new Frame();
            var logs = mod.LoggerInstance.Lines;
            int total=0, failed=0;
            void Check(bool ok, string label)
            {
                total++; if (!ok) failed++;
                Console.WriteLine((ok ? "PASS " : "FAIL ") + label);
            }
            void Session() { AfterCreateSystems(); mod.OnUpdate(); }
            void Tap() { keys.Add(0x76); mod.OnUpdate(); keys.Clear(); mod.OnUpdate(); }
            void Enter() { if (!TryToggleFromHub()) throw new Exception("unexpected queue rejection: " + _hubBanner); AfterEndOfFrame(frame); mod.OnUpdate(); }
            Session();
            keys.UnionWith(new[]{0x76,0x11}); mod.OnUpdate(); keys.Remove(0x11); mod.OnUpdate(); keys.Clear(); mod.OnUpdate();
            GUIUtility.keyboardControl=1; keys.Add(0x76); mod.OnUpdate(); GUIUtility.keyboardControl=0; mod.OnUpdate(); keys.Clear(); mod.OnUpdate();
            Check(a.Writes==0,"modifier release and text-focus release do not create a bare key edge");
            Tap(); var owned=a.ThirdPersonConfig;
            Check(a.Writes==1 && a.Mode==PlayerCameraMode.ThirdPerson && owned!=original && original.DefaultDistance==11 && owned.DefaultDistance==4.2f,"real OnUpdate hotkey clones existing asset before profile");
            ApplyLiveSettings(6,2,2,1,70,3,false,false,false);
            Check(owned.DefaultDistance==4.2f && original.ThirdPersonFOV==87,"UI only publishes immutable settings");
            mod.OnUpdate();
            Check(owned.DefaultDistance==6 && owned.ThirdPersonFOV==70 && b.ThirdPersonConfig.DefaultDistance==11,"view applies snapshot only to owned config");
            AfterOnExitThirdPerson(a); a.Current=PlayerCameraMode.Gameplay;
            Check(a.ThirdPersonConfig==original && owned.Destroyed && !_trackedThirdPerson,"native exit returns original reference and destroys clone");
            Enter(); var clone=a.ThirdPersonConfig; var replacement=new ThirdPersonCameraConfig(); a.ThirdPersonConfig=replacement; AfterOnExitThirdPerson(a); a.Current=PlayerCameraMode.Gameplay;
            Check(a.ThirdPersonConfig==replacement && clone.Destroyed && !replacement.Destroyed,"exit does not overwrite another owner's replacement");
            a.ThirdPersonConfig=null; Resources.Templates=new[]{original}; Enter(); clone=a.ThirdPersonConfig; AfterMainMenu();
            Check(a.ThirdPersonConfig==null && a.Current==PlayerCameraMode.Gameplay && clone.Destroyed && original.DefaultDistance==11 && !TryToggleFromHub(),"main menu restores null after cloning resource template");
            Session(); Resources.Templates=Array.Empty<UnityEngine.Object>(); Enter(); clone=a.ThirdPersonConfig; a.Target=null; mod.OnUpdate();
            Check(a.Current==PlayerCameraMode.Gameplay && a.ThirdPersonConfig==null && clone.Destroyed,"target loss exits and frees freshly created config");
            a.Target=new(); Enter(); clone=a.ThirdPersonConfig; a.Destroyed=true; mod.OnUpdate(); BeforeInitializeThirdPersonMode(b); BeforeOnEnterThirdPersonMode(b,true); BeforeSetCameraMode(b,PlayerCameraMode.ThirdPerson,out _);
            Check(clone.Destroyed && FindLocalPlayerCamera()==null && !TryToggleFromHub() && b.Writes==0 && b.ThirdPersonConfig==original && !_trackedThirdPerson,"destroyed local with live remote: zero remote writes");
            a=new PlayerCamera {ThirdPersonConfig=original}; PlayerCamera.All.Add(a); Session();
            bool queued=TryToggleFromHub(); bool duplicate=TryToggleFromHub(); AfterCreateSystems(); AfterEndOfFrame(frame); mod.OnUpdate();
            Check(queued && !duplicate && a.Writes==0 && logs.Any(l=>l.Contains("reason=session-reset")),"pending intent dropped across session even with same hero raw");
            TryToggleFromHub(); AfterEndOfFrame(frame); AfterCreateSystems(); mod.OnUpdate();
            Check(a.Writes==0,"already-approved intent cannot cross session");
            TryToggleFromHub(); AfterEndOfFrame(frame); a.m_playerControllerView.HeroView.EntityRef.Raw=2; mod.OnUpdate();
            Check(a.Writes==0 && logs.Last().Contains("view-changed"),"role changed after approval rejected by view");
            a.m_playerControllerView.HeroView.EntityRef.Raw=1;
            foreach (string fault in new[]{"predicted","online","missing-game","game-error","wrong-hero"})
            {
                frame.Verified=fault!="predicted"; frame.Current=fault=="missing-game" ? null : new Game {IsOffline=fault!="online"}; frame.ThrowGame=fault=="game-error"; frame.Hero=fault=="wrong-hero"?2UL:1UL;
                bool accepted=TryToggleFromHub(); AfterEndOfFrame(frame); mod.OnUpdate();
                Check(accepted && a.Writes==0 && _session.Request==null && _hubBanner.Contains("丢弃"),"fail closed: " + fault);
            }
            Session(); frame=new Frame {ThrowVerified=true}; var broken=new PlayerCamera{ThrowLocal=true}; var modeFault=new PlayerCamera{ThrowMode=true};
            bool contained=true, isolated=false, reset=false, stale=false;
            int baseline=logs.Count;
            for (int i=0;i<1800;i++)
            {
                if (i==900)
                {
                    isolated=frame.Reads==8 && broken.LocalReads==8 && modeFault.ModeReads==8 && _session.Validation.Disabled && !Disabled("OnUpdate");
                    Tap(); isolated &= a.Writes==1;
                    AfterCreateSystems(); frame.ThrowVerified=false; broken.ThrowLocal=false; modeFault.ThrowMode=false; mod.OnUpdate();
                    reset=(!_session.Validation.Disabled && !Disabled("BeforeSetCameraMode") && !Disabled("AfterCalculateDesiredThirdPersonTransform") && a.Current==PlayerCameraMode.Gameplay && a.ThirdPersonConfig==original);
                }
                if (i<900 || i==901 || i==1100) TryToggleFromHub();
                int writesBeforeTick = a.Writes;
                if (i==1100) AfterCreateSystems();
                AfterEndOfFrame(frame); mod.OnUpdate();
                if (i==1100) stale=a.Writes==writesBeforeTick+1 && a.Current==PlayerCameraMode.Gameplay;
                var pos=new Vector3(1,2,3); var look=new Vector3(0,0,1);
                AfterCalculateDesiredThirdPersonTransform(broken,ref pos,ref look,0.016f);
                BeforeSetCameraMode(modeFault,PlayerCameraMode.Gameplay,out var prev);
                contained &= i<900 ? pos.x==1 && prev==PlayerCameraMode.Default : pos.x==2 && prev==PlayerCameraMode.Gameplay;
            }
            var stressLogs=logs.Skip(baseline).ToList();
            Check(contained && isolated,"1800 frames: getter exceptions contained, fallback state/transform, independent fuses");
            Check(stressLogs.Count(l=>l.Contains("DISABLED ") && l.Contains("suppressed=7"))==3 && stressLogs.Count(l=>l.Contains("System.Exception:"))==3 && stressLogs.Count(l=>l.Contains("get_IsVerified()"))==1 && stressLogs.Count<40,"1800 frames: first stack + bounded diagnostics");
            Check(reset && stale && frame.Reads==9,"session rotation during frame storm restores state and invalidates old UI request");
            Enter(); clone=a.ThirdPersonConfig; a.ThrowMode=true;
            for(int i=0;i<1800;i++) mod.OnUpdate();
            bool updateFused = Disabled("OnUpdate"); a.ThrowMode=false; AfterMainMenu();
            Check(updateFused && a.ThirdPersonConfig==original && clone.Destroyed && !TryToggleFromHub(),"menu cleanup independent of fused view update");
            Session(); a.FailConfigWrites=1; BeforeInitializeThirdPersonMode(a);
            Check(a.ThirdPersonConfig==original && _runtimeConfig==null && original.ThirdPersonFOV==87,"failed bind leaves no owned config and no shared asset changes");
            Enter(); clone=a.ThirdPersonConfig; a.FailConfigWrites=1; AfterMainMenu(); mod.OnUpdate();
            Check(a.ThirdPersonConfig==original && clone.Destroyed && !_resetCleanupPending,"transient restore failure in menu retries before accepting new work");
            Session(); Enter(); clone=a.ThirdPersonConfig; mod.OnDeinitializeMelon();
            Check(a.ThirdPersonConfig==original && a.Current==PlayerCameraMode.Gameplay && clone.Destroyed && b.Writes==0,"unload restores mode/config and frees owned object");
            Console.WriteLine($"SCENARIOS {total-failed}/{total} passed; simulation stress frames=1800; additional view-fault ticks=1800");
            return failed==0 ? 0 : 1;
        }
    }
}
