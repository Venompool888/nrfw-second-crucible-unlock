using System;
using CrucibleUnlock;

internal static class EnemyRestorationPolicyTests
{
    private static int _checks;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        _checks++;
    }

    internal static void Run()
    {
        Check(EnemyRestorationWeaponAudioRepairPolicy.NeedsSoundHostRepair("dead_tide_bruiser"),
            "dead_tide_bruiser requires SoundHost repair");
        Check(EnemyRestorationWeaponAudioRepairPolicy.NeedsSoundHostRepair("inquisitor_double_daggers"),
            "inquisitor_double_daggers requires SoundHost repair");
        Check(!EnemyRestorationWeaponAudioRepairPolicy.NeedsSoundHostRepair("inquisitor_halberd"),
            "inquisitor_halberd does not require SoundHost repair");
        Check(!EnemyRestorationWeaponAudioRepairPolicy.NeedsSoundHostRepair(null),
            "null profile key ignored");
        Check(!EnemyRestorationWeaponAudioRepairPolicy.NeedsSoundHostRepair(""),
            "empty profile key ignored");

        var attempts = new EnemyRestorationWeaponAudioRepairPolicy.Attempts();
        var first = new IntPtr(1);
        var second = new IntPtr(2);
        int repairs = 0;
        bool Repair(bool success) { ++repairs; return success; }
        try { attempts.Run(first, () => throw new InvalidOperationException("repair failed")); }
        catch (InvalidOperationException) { }
        attempts.Run(first, () => Repair(false));
        attempts.Run(first, () => Repair(true));
        attempts.Run(first, () => Repair(true));
        Check(repairs == 2, "failed/partial audio repair can retry, then success suppresses further work");
        for (int i = 0; i < 4; ++i) attempts.Run(second, () => Repair(false));
        Check(repairs == 5, "three failed audio attempts exhaust only that clone's budget");
        attempts.Clear();
        attempts.Run(second, () => Repair(true));
        Check(repairs == 6, "audio attempt bookkeeping is cleared on world reset");

        long action = EnemyRestorationFireVfxPolicy.FlameThrowerActionGuid;
        Check(EnemyRestorationFireVfxPolicy.ShouldBeActive(action, 1.6f), "fire VFX active at window start");
        Check(EnemyRestorationFireVfxPolicy.ShouldBeActive(action, 4.0f), "fire VFX active mid-window");
        Check(EnemyRestorationFireVfxPolicy.ShouldBeActive(action, 7.2f), "fire VFX active at window end");
        Check(!EnemyRestorationFireVfxPolicy.ShouldBeActive(action, 1.59f), "fire VFX inactive before window start");
        Check(!EnemyRestorationFireVfxPolicy.ShouldBeActive(action, 7.21f), "fire VFX inactive after window end");
        Check(!EnemyRestorationFireVfxPolicy.ShouldBeActive(action, -1.0f), "fire VFX inactive for negative time");
        Check(!EnemyRestorationFireVfxPolicy.ShouldBeActive(action, float.NaN), "fire VFX inactive for NaN");
        Check(!EnemyRestorationFireVfxPolicy.ShouldBeActive(0L, 4.0f), "fire VFX inactive for zero action");
        Check(!EnemyRestorationFireVfxPolicy.ShouldBeActive(action + 1, 4.0f), "fire VFX inactive for wrong action");

        Console.WriteLine("PASS: " + _checks + " enemy restoration policy checks; no game assemblies loaded.");
    }
}
