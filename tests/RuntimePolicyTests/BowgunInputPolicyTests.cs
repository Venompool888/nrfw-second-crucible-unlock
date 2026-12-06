using System;
using CrucibleUnlock;

internal static class BowgunInputPolicyTests
{
    private static int _checks;
    private static void Check(bool condition, string name)
    {
        ++_checks;
        if (!condition) throw new Exception("FAIL bowgun: " + name);
    }

    internal static void Run()
    {
        const long bowgun = BowgunInputPolicy.ArmamentGuid;
        Check(BowgunInputPolicy.ShouldRoute(bowgun, true, true, true, offline: true), "offline LB with equipped bowgun routes a shot");
        Check(!BowgunInputPolicy.ShouldRoute(bowgun, true, true, true, offline: false), "online LB retains native input");
        Check(!BowgunInputPolicy.ShouldRoute(bowgun, true, true, true, offline: null), "unknown game retains native input");
        Check(!BowgunInputPolicy.ShouldRoute(bowgun + 1, true, true, true, offline: true), "other offhands retain native LB");
        Check(!BowgunInputPolicy.ShouldRoute(0, true, true, true, offline: true), "empty offhand retains native LB");
        Check(!BowgunInputPolicy.ShouldRoute(bowgun, false, true, true, offline: true), "menus cannot fire");
        Check(!BowgunInputPolicy.ShouldRoute(bowgun, true, false, true, offline: true), "keyboard input is unchanged");
        Check(!BowgunInputPolicy.ShouldRoute(bowgun, true, true, false, offline: true), "released LB does not inject attack");
        const int unrelated = 0x10000000 | 0x80 | 0x100;
        const int runeModifiers = 0x0f | 0x7800 | 0x20000 | 0x40000000 | 0x0f000000;
        Check(BowgunInputPolicy.ShotModifiers(unrelated | runeModifiers) == (unrelated | 2048),
            "clear conflicting rune selection bits, preserve parry/equipment/movement flags");
        Check(BowgunInputPolicy.ShotModifiers(0) == 2048, "one default offhand action");
        Check(BowgunInputPolicy.ShotModifiers(2048) == 2048, "repeated input polling is idempotent");
        const ulong local = 7, other = 8;
        Check(BowgunInputPolicy.CanUseRoutedWindow(true, local, local), "offline local hero can use the routed window");
        Check(!BowgunInputPolicy.CanUseRoutedWindow(true, other, local), "offline other hero keeps native combo");
        Check(!BowgunInputPolicy.CanUseRoutedWindow(false, local, local), "online local hero keeps native combo");
        Check(!BowgunInputPolicy.CanUseRoutedWindow(false, other, local), "online other hero keeps native combo");
        Check(!BowgunInputPolicy.CanUseRoutedWindow(true, 0, 0), "missing hero binding keeps native combo");
        const long bowgunWeapon = BowgunInputPolicy.WeaponGuid;
        Check(BowgunInputPolicy.ShouldProvideSpecialCombo(bowgunWeapon, 0, true), "bowgun offhand special slot 0 is supplied during a routed shot");
        Check(BowgunInputPolicy.ShouldProvideSpecialCombo(bowgunWeapon, BowgunInputPolicy.MaxSpecialSlot, true),
            "last bowgun offhand special slot is supplied during a routed shot");
        Check(!BowgunInputPolicy.ShouldProvideSpecialCombo(bowgunWeapon, 0, false),
            "weapon view setup and rune queries outside the routed window stay native");
        Check(!BowgunInputPolicy.ShouldProvideSpecialCombo(bowgunWeapon, BowgunInputPolicy.MaxSpecialSlot + 1, true),
            "out-of-range special slot keeps the native combo");
        Check(!BowgunInputPolicy.ShouldProvideSpecialCombo(bowgunWeapon, -1, true), "negative special slot keeps the native combo");
        Check(!BowgunInputPolicy.ShouldProvideSpecialCombo(bowgunWeapon + 1, 0, true), "other weapons keep their own special combos");
        Check(!BowgunInputPolicy.ShouldProvideSpecialCombo(0, 0, true), "empty weapon guid keeps the native combo");
        Check(BowgunInputPolicy.ShouldWriteWeaponClass(30, 0), "the shipped None class is replaced once");
        Check(!BowgunInputPolicy.ShouldWriteWeaponClass(30, 30), "an already applied class is not rewritten");
        Check(!BowgunInputPolicy.ShouldWriteWeaponClass(30, 21), "an unexpected class value is left untouched");
        Check(!BowgunInputPolicy.ShouldWriteWeaponClass(0, 0), "class writing can be disabled");
        var route = new BowgunRoute(new IntPtr(5), 100, local, 42, true);
        bool Matches(int frame = 100, ulong hero = local, ulong weapon = 42, bool offhand = true, int game = 5)
            => route.Matches(new IntPtr(game), frame, hero, weapon, offhand);
        Check(Matches(), "exact routed frame, game, hero, weapon and hand");
        Check(Matches(130), "last allowed frame is inclusive");
        Check(!Matches(99), "frame before the input stays native");
        Check(!Matches(131), "window expires after 30 frames");
        Check(Matches(101) && Matches(101) && Matches(102), "repeated native queries can reuse the same route");
        Check(!Matches(hero:other), "old hero cannot authorize a new binding");
        Check(!Matches(weapon:43) && !Matches(weapon:0), "different instance of same bowgun or no item");
        Check(!Matches(offhand:false), "mainhand query for same item");
        Check(!Matches(game:6), "world change with reused frame and entities");
        bool scope = true; // interrupted UpdateState: postfix never ran
        Check(!BowgunInputPolicy.TryBeginHudScope(ref scope) && !scope, "stale scope reset, suspect update stays native");
        Check(BowgunInputPolicy.TryBeginHudScope(ref scope), "next clean HUD update can suppress again");
        var errors = new BowgunErrorBudget();
        foreach (var stage in new[]{ "hud-scope", "controller-observer", "poll-observer", "poll-observer" })
        {
            errors.Record(stage, out bool disable);
            Check(!disable, stage + " never disables firing");
        }
        for (int i = 1; i <= 3; ++i)
        {
            int count = errors.Record("input", out bool disable);
            Check(count == i && disable == (i == 3), "functional errors keep their own three-strike budget");
        }
        var observers = new BowgunErrorBudget();
        observers.Record("hud-scope", out _);
        observers.Record("controller-observer", out _);
        Check(!observers.ObserversExhausted, "two observer errors keep observers running");
        for (int i = 0; i < 3; ++i) observers.Record("input", out _);
        Check(!observers.ObserversExhausted, "functional errors never stop observers");
        observers.Record("poll-observer", out bool observerDisable);
        Check(observers.ObserversExhausted && !observerDisable, "third observer error stops observers for the session, not firing");
        Check(errors.ObserversExhausted, "four observer errors in the first budget also stop observers");
        Check(!BowgunInputPolicy.ParseDiagnosticsFlag(null) && !BowgunInputPolicy.ParseDiagnosticsFlag("") &&
              !BowgunInputPolicy.ParseDiagnosticsFlag("0") && !BowgunInputPolicy.ParseDiagnosticsFlag("false"),
            "bowgun diagnostics default off");
        Check(BowgunInputPolicy.ParseDiagnosticsFlag("1") && BowgunInputPolicy.ParseDiagnosticsFlag(" true ") &&
              BowgunInputPolicy.ParseDiagnosticsFlag("ON") && BowgunInputPolicy.ParseDiagnosticsFlag("yes"),
            "bowgun diagnostics flag parses truthy values");
        Check(BowgunInputPolicy.ShouldInstallHook(diagnosticsOnly: false, diagnosticsEnabled: false),
            "functional hooks always install");
        Check(!BowgunInputPolicy.ShouldInstallHook(diagnosticsOnly: true, diagnosticsEnabled: false),
            "logging-only hooks skipped when diagnostics off");
        Check(BowgunInputPolicy.ShouldInstallHook(diagnosticsOnly: true, diagnosticsEnabled: true),
            "logging-only hooks install when diagnostics on");
        Console.WriteLine($"PASS: {_checks} bowgun input policy checks; no game assemblies loaded.");
    }
}
