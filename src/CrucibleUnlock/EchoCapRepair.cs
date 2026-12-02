using System;
using System.Collections.Generic;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    internal static class EchoCapRepair
    {
        private static readonly Dictionary<ulong, (TrialSession Session, EntityRef Hero, int Original)> Changed = new();
        internal static void ResetSession() => Changed.Clear();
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
                TrialRepairLog.Patch(owner, typeof(InfiniteDungeonAPI), "IsCrucibleRunInProgress",
                    new[] { typeof(Frame) }, typeof(EchoCapRepair), postfix: nameof(AfterRunStatus), returnType: typeof(bool));
                TrialRepairLog.Patch(owner, typeof(InfiniteDungeonAPI), "GetSourcePlaylist",
                    new[] { typeof(Frame) }, typeof(EchoCapRepair), postfix: nameof(AfterPlaylist),
                    returnType: typeof(AssetRefInfiniteDungeonPlaylist));
                _errors = 0;
                _enabled = true;
                TrialRepairLog.Write("[echo-cap] installed per-hero shop cap=" + EchoCapPolicy.SecondTrialLimit);
            }
            catch { _enabled = false; owner.UnpatchSelf(); throw; }
        }

        private static void BeforeRoll(Frame __0, EntityRef __1)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled) return;
            try
            {
                var session = TrialSession.For(__0);
                if (session == null || !__0.IsVerified || !__1.IsValid) return;
                bool active = InfiniteDungeonAPI.IsCrucibleRunInProgress(__0);
                long playlist = active ? InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value : 0;
                int current = BoonsAPI.GetMaxBoons(__0, __1);
                if (!EchoCapPolicy.ShouldRaise(active, playlist, current)) return;
                BoonsAPI.SetMaxBoons(__0, __1, EchoCapPolicy.SecondTrialLimit);
                int readback = BoonsAPI.GetMaxBoons(__0, __1);
                if (readback != EchoCapPolicy.SecondTrialLimit)
                    throw new InvalidOperationException("hero cap readback=" + readback);
                Changed[__1.Raw] = (session, __1, current);
                if (__0.IsVerified)
                    TrialRepairLog.Write("[echo-cap] HERO_APPLIED entity=" + __1.Raw + "; " + current + " -> " + readback + "; before shop roll");
            }
            catch (Exception e) { Error("apply", e); }
        }

        private static void Restore(Frame frame)
        {
            if (Changed.Count == 0) return;
            var session = TrialSession.For(frame);
            if (session == null) return;
            foreach (var entry in Changed.Values)
            {
                try
                {
                    if (entry.Session == session && frame.Exists(entry.Hero) && EchoCapPolicy.ShouldRestore(BoonsAPI.GetMaxBoons(frame, entry.Hero)))
                        BoonsAPI.SetMaxBoons(frame, entry.Hero, entry.Original);
                }
                catch (Exception e) { Error("restore/hero=" + entry.Hero.Raw, e); }
            }
            Changed.Clear();
            TrialRepairLog.Write("[echo-cap] restored per-hero cap outside second trial");
        }

        private static void AfterRunStatus(Frame __0, bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __result || Changed.Count == 0) return;
            try { if (__0 != null && __0.IsVerified) Restore(__0); }
            catch (Exception e) { Error("restore/run", e); }
        }

        private static void AfterPlaylist(Frame __0, AssetRefInfiniteDungeonPlaylist __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || Changed.Count == 0) return;
            try { if (__0 != null && __0.IsVerified && !FourthTrialPolicy.IsBossRushPlaylist(__result.Id.Value)) Restore(__0); }
            catch (Exception e) { Error("restore/playlist", e); }
        }

        private static void Error(string stage, Exception e)
        {
            if (++_errors <= 3) TrialRepairLog.Write("[echo-cap] " + stage + " ERROR " + e.GetType().Name + ": " + e.Message);

        }
    }
}
