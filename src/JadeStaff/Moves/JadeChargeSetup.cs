#nullable enable
using System;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace NRFWJadeStaff
{
    // The verified build exposes the actual callback used by
    // MeleeAttackWindupData.ExecuteAction. Bind it as an IL2CPP delegate.
    // Its byte* parameter never crosses into a managed callback.
    internal static class JadeChargeSetup
    {
        private const string ExecuteCallback = "<ExecuteAction>b__0";
        private static bool _unavailable;
        private static JadeGripReports _reports;

        internal static void Reset()
        {
            _unavailable = false;
            _reports = default;
        }

        internal static ActionComponent.BeforeActionExecutedDelegate? Prepare(
            Frame f, EntityRef hero, EntityRef weapon, JadeBranchOrigin source, long guid, ActionData next)
        {
            if (_unavailable || !source.CanPrepare(guid) ||
                !JadeStaffRegistry.TryGetRegisteredAction(source.Action, out var prior)) return null;
            try
            {
                var melee = prior.TryCast<MeleeAttackDataBase>();
                if (melee == null || next.TryCast<MeleeAttackDataBase>() == null) return null;

                var target = melee.GetAttackTarget(f, hero);
                if (target.IsValid && !EntityRefExtensions.ExistsAndNotPendingDestruction(target, f))
                    target = default;
                bool release = JadeChargeGrip.IsRelease(guid);
                var setup = new MeleeAttackWindupData.__c__DisplayClass19_0
                {
                    f = f,
                    entity = hero,
                    desiredAction = next,
                    actionAndOverrideRef = default,
                    weapon = weapon,
                    target = target,
                    direction = melee.GetEffectiveAttackDirection(f, hero, FP._0),
                    isChargeAttack = release,
                    variablePower = release
                        ? prior.GetFPCurveValue(f, hero, QuantumFPCurveId.ChargeDamageMultiplier)
                        : FP._0,
                };
                // The runtime validates the target and the complete Invoke signature.
                // No fabricated method pointer, managed thunk or global Execute hook.
                var bound = Il2CppSystem.Delegate.CreateDelegate(
                    Il2CppType.Of<ActionComponent.BeforeActionExecutedDelegate>(),
                    (Il2CppSystem.Object)setup, ExecuteCallback, false, false)
                    ?.TryCast<ActionComponent.BeforeActionExecutedDelegate>();
                if (bound != null && bound.Target?.Pointer == setup.Pointer)
                    return bound;
                Disable("unbound");
            }
            catch (Exception ex)
            {
                Disable(ex.GetType().Name);
            }
            return null;
        }

        private static void Disable(string reason)
        {
            _unavailable = true;
            JadeStaffMod.Write("charge setup fallback reason=" + reason);
        }

        internal static void Report(long guid, int request, bool bound, bool weaponReady, bool chargeFlag)
        {
            if (!_reports.TryTake(guid)) return;
            JadeStaffMod.Write($"charge setup branch={JadeChargeView.Label(guid)} request={request}" +
                $" callback={bound} weaponAtReturn={weaponReady} chargeAtReturn={chargeFlag}");
        }
    }
}
