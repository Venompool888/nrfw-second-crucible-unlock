using System;
using System.Threading;

namespace CrucibleUnlock
{
    internal sealed record BowgunRoute(IntPtr Game, int Frame, ulong Hero, ulong Weapon, bool Offhand)
    {
        private const int MaxFrameDelay = 30;

        internal bool Matches(IntPtr game, int frame, ulong hero, ulong weapon, bool offhand)
            => Game == game && Hero == hero && Weapon == weapon && Offhand == offhand &&
                Frame <= frame && frame <= (long)Frame + MaxFrameDelay;
    }

    internal sealed class BowgunErrorBudget
    {
        private int _functional, _observer;

        // T-144: observers (HUD scope, poll and controller logging) only change what this machine
        // shows or logs. After three observer errors they stop running for the session instead of
        // throwing and being swallowed on every call; the firing route keeps its own budget.
        internal bool ObserversExhausted => Volatile.Read(ref _observer) >= 3;

        internal int Record(string stage, out bool disable)
        {
            if (stage is "poll-observer" or "controller-observer" or "hud-scope")
            {
                disable = false;
                return Interlocked.Increment(ref _observer);
            }
            int count = Interlocked.Increment(ref _functional);
            disable = count >= 3;
            return count;
        }
    }

    internal static class BowgunInputPolicy
    {
        internal const long ArmamentGuid = 3819488842592029946L;
        internal const long WeaponGuid = 1600292959367603929L;
        internal const long ActionGuid = 3675416429875070644L;
        internal const long ProjectileGuid = 3144285392061863817L;
        internal const int OffhandAttack1 = 2048;

        // HeroSpecialType 0..3 are the four offhand special slots; the offhand controller asks
        // WeaponStaticData.GetSpecialStart for one of them (native evidence:
        // research/bowgun-input-20261008/offhand-native.txt lines 8210/8239/8258/8277 use r9d = 3/2/1/0).
        internal const int MaxSpecialSlot = 3;

        internal static bool ShouldRoute(long armament, bool gameplay, bool gamepad, bool lb, bool? offline)
            => offline == true && armament == ArmamentGuid && gameplay && gamepad && lb;

        // No proven IL2CPP finalizer on public. If the previous postfix was skipped,
        // drop the stale scope rather than saving/restoring it (also safe on re-entry).
        internal static bool TryBeginHudScope(ref bool suppress)
        {
            bool clean = !suppress;
            suppress = false;
            return clean;
        }

        internal static int ShotModifiers(int original)
            => (original & ~(0x0f | 0x7800 | 0x20000 | 0x40000000 | 0x0f000000)) | OffhandAttack1;

        internal static bool CanUseRoutedWindow(bool offline, ulong controlledHero, ulong boundHero)
            => offline && boundHero != 0 && controlledHero == boundHero;

        // Only the reinforced bowgun, only its four special slots, and only while an LB shot
        // routed by this plugin is still in flight. The window matters: native GetSpecialCombo is
        // also called by unrelated paths (weapon view setup, rune selection, mainhand resolution),
        // and 0.9.10 crashed the runtime when it answered those calls too.
        internal static bool ShouldProvideSpecialCombo(long weaponGuid, int heroSpecialType, bool routedWindowActive)
            => routedWindowActive && weaponGuid == WeaponGuid && heroSpecialType >= 0 && heroSpecialType <= MaxSpecialSlot;

        // WeaponStaticData.Class lives at native offset 0x128 and feeds HeroView.WeaponClassParameter.
        // The reinforced bowgun ships with WeaponClass.None(0) while every real bow of the game
        // carries Greatbow(21); the interop type exposes no setter, so the field is written directly.
        internal const int ClassFieldOffset = 0x128;

        // Only ever write on top of the shipped value: if the field already holds anything else the
        // layout assumption is wrong and the weapon object must not be touched.
        internal static bool ShouldWriteWeaponClass(int configured, int current)
            => configured > 0 && current == 0;

        internal static bool ParseDiagnosticsFlag(string value) =>
            (value ?? "").Trim().ToLowerInvariant() is "1" or "true" or "on" or "yes";

        internal static bool ShouldInstallHook(bool diagnosticsOnly, bool diagnosticsEnabled) =>
            !diagnosticsOnly || diagnosticsEnabled;
    }
}
