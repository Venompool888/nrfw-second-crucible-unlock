using System;
using CrucibleUnlock;

internal static class BrokenVowBossPolicyTests
{
    internal static void Run()
    {
        foreach (long playlist in new[] { TrialRepairPolicy.PlaylistGuid, FourthTrialPolicy.PrivatePlaylistGuid })
        {
            if (!BrokenVowBossPolicy.Matches(true, playlist, BrokenVowBossPolicy.InstanceGuid) ||
                BrokenVowBossPolicy.Matches(false, playlist, BrokenVowBossPolicy.InstanceGuid) ||
                BrokenVowBossPolicy.Matches(true, playlist + 1, BrokenVowBossPolicy.InstanceGuid) ||
                BrokenVowBossPolicy.Matches(true, playlist, BrokenVowBossPolicy.InstanceGuid + 1) ||
                !BrokenVowBossPolicy.MatchesDirector(true, playlist, BrokenVowBossPolicy.DirectorStrategyGuid) ||
                BrokenVowBossPolicy.MatchesDirector(true, playlist, BrokenVowBossPolicy.DirectorStrategyGuid + 1))
                throw new Exception("Broken Vow scope mismatch for playlist " + playlist);
        }

        var view = new BrokenVowBossPolicy.ErrorBudget();
        var simulation = new BrokenVowBossPolicy.ErrorBudget();
        view.Record(); view.Record();
        if (view.Exhausted) throw new Exception("HUD must tolerate two errors");
        view.Record();
        if (!view.Exhausted || simulation.Exhausted) throw new Exception("HUD errors must stop only HUD hooks");

        if (BrokenVowBossPolicy.ScaleHealthRaw(100L * 65536) != 175L * 65536 ||
            BrokenVowBossPolicy.ScaleHealthRaw(0) != 0 ||
            BrokenVowBossPolicy.ScaleHealthRaw(long.MaxValue) != long.MaxValue)
            throw new Exception("Broken Vow health scaling mismatch");

        if (BrokenVowBossPolicy.ScaleDamageRaw(100L * 65536) != 115L * 65536 ||
            BrokenVowBossPolicy.ScaleDamageRaw(0) != 0 ||
            BrokenVowBossPolicy.ScaleDamageRaw(long.MaxValue) != long.MaxValue)
            throw new Exception("Broken Vow damage scaling mismatch");

        if (BrokenVowBossPolicy.ScaleBuildupThresholdRaw(65536L) != 131072L ||
            BrokenVowBossPolicy.ScaleBuildupThresholdRaw(0) != 0 ||
            BrokenVowBossPolicy.ScaleBuildupThresholdRaw(long.MaxValue) != long.MaxValue)
            throw new Exception("Broken Vow buildup threshold scaling mismatch");

        if (BrokenVowBossPolicy.AddPoiseDefenseRaw(0L) != 65536L ||
            BrokenVowBossPolicy.AddPoiseDefenseRaw(262144L) != 327680L ||
            BrokenVowBossPolicy.AddPoiseDefenseRaw(long.MaxValue) != long.MaxValue)
            throw new Exception("Broken Vow poise defense bonus mismatch");

        if (BrokenVowBossPolicy.AddPoiseDamageRaw(131072L) != 163840L ||
            BrokenVowBossPolicy.AddPoiseDamageRaw(long.MaxValue) != long.MaxValue)
            throw new Exception("Broken Vow poise damage bonus mismatch");

        if (BrokenVowBossPolicy.ScaleStatRaw(BrokenVowBossPolicy.StatMaxHealth, 100L * 65536) != 175L * 65536 ||
            BrokenVowBossPolicy.ScaleStatRaw(BrokenVowBossPolicy.StatDamage, 100L * 65536) != 115L * 65536 ||
            BrokenVowBossPolicy.ScaleStatRaw(BrokenVowBossPolicy.StatBuildupThresholdCoefficient, 65536L) != 131072L ||
            BrokenVowBossPolicy.ScaleStatRaw(BrokenVowBossPolicy.StatPoiseDefense, 262144L) != 327680L ||
            BrokenVowBossPolicy.ScaleStatRaw(BrokenVowBossPolicy.StatPoiseDamage, 131072L) != 163840L ||
            BrokenVowBossPolicy.ScaleStatRaw(999, 12345L) != 12345L)
            throw new Exception("Broken Vow stat dispatch mismatch");

        if (BrokenVowBossPolicy.ResolveName(BrokenVowBossPolicy.DirectorZoneGuid, true, "颠覆者达拉克") != "背誓人" ||
            BrokenVowBossPolicy.ResolveName(BrokenVowBossPolicy.DirectorZoneGuid, true, "Falstead Darak") != "Broken Vow" ||
            BrokenVowBossPolicy.ResolveName(BrokenVowBossPolicy.DirectorZoneGuid, false, "颠覆者达拉克") != "颠覆者达拉克" ||
            BrokenVowBossPolicy.ResolveName(BrokenVowBossPolicy.DirectorZoneGuid + 1, true, "颠覆者达拉克") != "颠覆者达拉克" ||
            BrokenVowBossPolicy.ResolveName(BrokenVowBossPolicy.DirectorZoneGuid, true, "背誓人") != "背誓人")
            throw new Exception("Broken Vow localized name resolution mismatch");

        Console.WriteLine("PASS: Broken Vow scope (2nd+4th), stats/resistances scaling, and localized HUD name checks.");
    }
}
