using System;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    internal static class EchoCapRepair
    {
        private static bool _enabled;
        private static int _errors;

        internal static void Install()
        {
            var owner = new PatchOwner("NRFW.CrucibleUnlock.SecondTrialEchoCap");
            try
            {
                TrialRepairLog.Patch(owner, typeof(InfiniteDungeonBasePlaylistRuleDirector), "OnPlayerRequestBoonScreenRoll",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(bool) }, typeof(EchoCapRepair), prefix: nameof(BeforeRoll));
                TrialRepairLog.Patch(owner, typeof(InfiniteDungeonBasePlaylistRuleDirector), "OnPlayerRequestBoonScreenRollSingle",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(int) }, typeof(EchoCapRepair), prefix: nameof(BeforeRoll));
                // A simulation tick, not a getter also called by HUD code on a local schedule.
                TrialRepairLog.Patch(owner, typeof(StartOfFrameSystem), "Update", new[] { typeof(Frame) },
                    typeof(EchoCapRepair), postfix: nameof(RestoreOutsideTrial));
                _errors = 0;
                _enabled = true;
                TrialRepairLog.Write("[echo-cap] installed per-hero shop cap=" + EchoCapPolicy.SecondTrialLimit);
            }
            catch { _enabled = false; owner.UnpatchSelf(); throw; }
        }

        private static void BeforeRoll(Frame __0, EntityRef __1)
        {
            if (!_enabled || __0 == null || !__1.IsValid || !CrucibleOnlineGate.IsAllowed(__0) || (_errors >= 3 && __0.Game?.IsOffline == true)) return;
            try
            {
                bool active = InfiniteDungeonAPI.IsCrucibleRunInProgress(__0);
                long playlist = active ? InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value : 0;
                int current = BoonsAPI.GetMaxBoons(__0, __1);
                if (!EchoCapPolicy.ShouldRaise(active, playlist, current)) return;
                BoonsAPI.SetMaxBoons(__0, __1, EchoCapPolicy.SecondTrialLimit);
                int readback = BoonsAPI.GetMaxBoons(__0, __1);
                if (readback != EchoCapPolicy.SecondTrialLimit)
                    throw new InvalidOperationException("hero cap readback=" + readback);
                if (__0.IsVerified)
                    TrialRepairLog.Write("[echo-cap] HERO_APPLIED entity=" + __1.Raw + "; " + current + " -> " + readback + "; before shop roll");
            }
            catch (Exception e) { Error("apply", e); }
        }

        // T-144: verified frames only. Predicted frames are always rebuilt from the latest verified
        // frame, so a restore written there is discarded; every peer simulates each verified frame
        // once, from the same verified state and confirmed input, so restoring there gives every
        // peer the same verified state (and a mid-join snapshot, which is a verified frame).
        // Native UpdateGenerating and BossRushProgressionRepair's SetFloor already rely on this.
        // Offline frames are verified, so offline restores on the same frame as before.
        // The error budget stays offline-only: the count includes local history, so online it
        // must not change what the simulation does (T-115).
        private static void RestoreOutsideTrial(Frame __0)
        {
            if (!_enabled || __0 == null || !__0.IsVerified || !CrucibleOnlineGate.IsAllowed(__0) || (_errors >= 3 && __0.Game?.IsOffline == true)) return;
            try
            {
                bool active = InfiniteDungeonAPI.IsCrucibleRunInProgress(__0);
                long playlist = active ? InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value : 0;
                if (EchoCapPolicy.InRaisedScope(active, playlist)) return;
                foreach (var pair in __0.GetComponentIterator<HeroComponent>())
                {
                    var hero = pair.Entity;
                    if (!__0.Has<BoonsComponent>(hero)) continue;
                    if (!EchoCapPolicy.ShouldRestore(BoonsAPI.GetMaxBoons(__0, hero))) continue;
                    BoonsAPI.SetMaxBoons(__0, hero, EchoCapPolicy.NativeDefault);
                    if (__0.IsVerified) TrialRepairLog.Write("[echo-cap] restored cap entity=" + hero.Raw);
                }
            }
            catch (Exception e) { Error("restore", e); }
        }

        private static void Error(string stage, Exception e)
        {
            if (_errors >= 3) return;
            ++_errors;
            TrialRepairLog.Write("[echo-cap] " + stage + " ERROR " + e.GetType().Name + ": " + e.Message);
        }
    }
}
