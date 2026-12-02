using System;
using System.Threading;
using Il2CppQuantum;
using Il2CppMoon.Forsaken;

namespace CrucibleUnlock
{
    internal static partial class BowgunInputRepair
    {
        private sealed record Shot(long Generation, ulong Hero, ulong Item, long Deadline);
        private static Shot _shot;
        private static volatile bool _keyboard;
        internal static void EnableKeyboard(bool enabled) { _keyboard = enabled; CancelRoute(); }
        private static void CancelRoute() => Volatile.Write(ref _shot, null);
        internal static void ResetBinding() { CancelRoute(); Interlocked.Exchange(ref _boundHeroRaw, 0); }
        private static long _captureUntil => Volatile.Read(ref _shot)?.Deadline ?? -1;
        private static bool MatchesRoute(Frame frame, EntityRef item, EntityRef hero, bool offhand)
        {
            var shot = Volatile.Read(ref _shot);
            return shot != null && offhand && shot.Hero == hero.Raw && shot.Item == item.Raw &&
                shot.Hero == unchecked((ulong)Volatile.Read(ref _boundHeroRaw)) && Environment.TickCount64 <= shot.Deadline &&
                TrialSession.For(frame)?.Generation == shot.Generation && EquipmentAPI.GetEquippedOffhand(frame, hero).Raw == item.Raw;
        }
        private static void PublishRoute(long generation, EntityRef hero, EntityRef item) =>
            Volatile.Write(ref _shot, new Shot(generation, hero.Raw, item.Raw, Environment.TickCount64 + 2500));
        private static void AfterInput(QuantumLocalInputSource __instance, Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (Interlocked.Exchange(ref _callbackSeen, 1) == 0)
                TrialRepairLog.Write("[bowgun-lb/r2] INPUT_CALLBACK_ENTERED frame=" + (__0 != null));
            if (!_enabled || __instance == null || __0 == null) { CancelRoute(); return; }
            try
            {
                var revised = __instance.m_revisedInput;
                var hero = new EntityRef { Raw = unchecked((ulong)Volatile.Read(ref _boundHeroRaw)) };
                var session = TrialSession.For(__0);
                if (revised == null || session == null) { CancelRoute(); return; }
                var input = __instance.m_input;
                // Native logical action 2 feeds Input.Offhand; default gamepad binding is LB.
                // GetButton respects game focus, category locks and the game's input buffer.
                bool lb = revised.GetButton(RevisedInputActions.Default_Block, true);
                bool special = revised.GetButton(RevisedInputActions.Default_SpecialAttack, true);
                bool gameplay = input.GameplayInputSent && !revised.CinematicLock &&
                    !__instance.m_cancellingMenu && __instance.m_menuBuffer <= 0;
                bool gamepad = revised.CurrentInputStyleDetected == CurrentInputStyle.Gamepad;
                bool supported = gamepad || (_keyboard && revised.CurrentInputStyleDetected == CurrentInputStyle.KeyboardAndMouse);
                if (!gameplay || !supported) { CancelRoute(); return; }
                int mask = (lb ? 1 : 0) | (special ? 2 : 0);
                int previousMask = Interlocked.Exchange(ref _lastButtonMask, mask);
                if (mask == 0 && _captureUntil < Environment.TickCount64) return;
                var item = hero.IsValid ? EquipmentAPI.GetEquippedOffhand(__0, hero) : default;
                var armament = item.IsValid ? ArmamentAPI.TryGetRuntimeArmament(__0, item) : null;
                if (mask != 0 && mask != previousMask && Interlocked.Increment(ref _buttonLogs) <= 20)
                    TrialRepairLog.Write("[bowgun-lb/r2] BUTTON_CHECK block=" + lb + "; special=" + special +
                        "; style=" + revised.CurrentInputStyleDetected + "; gameplay=" + gameplay +
                        "; sent=" + (bool)input.GameplayInputSent + "; menu=" + __instance.m_cancellingMenu +
                        "; menuBuffer=" + __instance.m_menuBuffer + "; cinematic=" + revised.CinematicLock +
                        "; hero=" + hero.Raw + "; offhand=" + item.Raw +
                        "; armament=" + (armament == null ? 0 : armament.Id.Value));
                if (armament?.Id.Value != BowgunInputPolicy.ArmamentGuid || !hero.IsValid || !item.IsValid) { CancelRoute(); return; }
                if (!lb) return;

                // Use the same bool -> Button representation as native input polling.
                // Quantum updates WasPressed from held input per simulation frame, so holding
                // LB is not turned into repeated synthetic press/release events.
                input.Offhand = true;
                input.Attack = true;
                input.Modifiers = (InputModifier)BowgunInputPolicy.ShotModifiers((int)input.Modifiers);
                __instance.m_input = input;
                Volatile.Write(ref _lastRoutedModifiers, (int)input.Modifiers);
                PublishRoute(session.Generation, hero, item);
                if (Interlocked.Increment(ref _inputLogs) <= 8)
                    TrialRepairLog.Write("[bowgun-lb] INPUT_ROUTED hero=" + hero.Raw + "; item=" + item.Raw + "; modifiers=" + input.Modifiers);
            }
            catch (Exception e) { CancelRoute(); Error("input", e); }
        }

        private static void ApplyWeaponClass(WeaponStaticData weapon)
        {
            if (_weaponClass <= 0) return;
            int current = (int)weapon.Class;
            if (current == _weaponClass) return;
            bool write = BowgunInputPolicy.ShouldWriteWeaponClass(_weaponClass, current);
            if (write)
            {
                weapon.Class = (WeaponClass)_weaponClass;
                if ((int)weapon.Class != _weaponClass) throw new InvalidOperationException("weapon class readback mismatch");
            }
            if (Interlocked.Increment(ref _classLogs) <= 8) TrialRepairLog.Write("[bowgun-lb] WEAPON_CLASS old=" + current + "; configured=" + _weaponClass + "; written=" + write);
        }
        private static void BeforeHudState(Frame __0, EntityRef __1, out bool __state)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) { __state = default; return; }
            __state = _suppressHudBlock;
            _suppressHudBlock = false;
            if (!_enabled) return;
            try
            {
                if (TrialSession.For(__0) == null || !__1.IsValid || __1.Raw != unchecked((ulong)Volatile.Read(ref _boundHeroRaw))) return;
                var item = EquipmentAPI.GetEquippedOffhand(__0, __1);
                _suppressHudBlock = item.IsValid && ArmamentAPI.TryGetRuntimeArmament(__0, item)?.Id.Value == BowgunInputPolicy.ArmamentGuid;
            }
            catch (Exception e) { Error("hud-scope", e); }
        }
        private static void AfterHudButton(RevisedInput __instance, int __0, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || !_suppressHudBlock || !__result) return;
            try
            {
                if (__0 != RevisedInputActions.Default_Block) return;
                var style = __instance.CurrentInputStyleDetected;
                if (style != CurrentInputStyle.Gamepad && !(_keyboard && style == CurrentInputStyle.KeyboardAndMouse)) return;
                __result = false;
                if (Interlocked.Increment(ref _hudLogs) <= 8) TrialRepairLog.Write("[bowgun-lb] HUD_LB_CONSUMED style=" + style);
            }
            catch (Exception e) { Error("hud-read", e); }
        }
        private static void AfterHudState(bool __state) {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            _suppressHudBlock = __state;
        }
    }
}
