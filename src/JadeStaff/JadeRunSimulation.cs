#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace NRFWJadeStaff
{
    internal static unsafe class JadeRunSimulation
    {
        private static readonly Dictionary<ulong, JadeRunState> Runs = new();
        private static Il2CppSystem.Collections.Generic.List<EntityRef>? _entities;
        private static int _action, _movement, _npc, _transform, _controller;
        private static int _velocityOffset = -1;
        private const double Inv = 1.0 / JadeStaffPolicy.RawFpOne;

        // These two Quantum value types are represented by boxed reference wrappers
        // in the generated assembly. Validate the actual unboxed fields by name,
        // type and size before opting in. Never dereference a managed wrapper pointer.
        private static void VerifyLayout()
        {
            if (Marshal.OffsetOf<ActionRuntime>(nameof(ActionRuntime.TargetHit)).ToInt32() != JadeStaffPolicy.ActionRuntimeTargetHitOffset ||
                Marshal.OffsetOf<CharacterControllerComponent>(nameof(CharacterControllerComponent.Radius)).ToInt32() != JadeStaffPolicy.ControllerRadiusOffset)
                throw new InvalidOperationException("rush component layout");

            RuntimeHelpers.RunClassConstructor(typeof(MovementComponent).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(MovementInternal).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(FPVector2).TypeHandle);
            var movement = Il2CppClassPointerStore<MovementComponent>.NativeClassPtr;
            var inner = Il2CppClassPointerStore<MovementInternal>.NativeClassPtr;
            var vector = Il2CppClassPointerStore<FPVector2>.NativeClassPtr;
            static int Field(IntPtr owner, string name, IntPtr expected)
            {
                if (owner == IntPtr.Zero || expected == IntPtr.Zero ||
                    !IL2CPP.il2cpp_class_is_valuetype(owner) || !IL2CPP.il2cpp_class_is_valuetype(expected))
                    throw new InvalidOperationException(name);
                IntPtr field = IL2CPP.il2cpp_class_get_field_from_name(owner, name);
                if (field == IntPtr.Zero || IL2CPP.il2cpp_class_from_type(IL2CPP.il2cpp_field_get_type(field)) != expected)
                    throw new InvalidOperationException(name);
                int offset = checked((int)IL2CPP.il2cpp_field_get_offset(field)) - 2 * IntPtr.Size;
                uint align = 0;
                int size = IL2CPP.il2cpp_class_value_size(expected, ref align);
                int total = IL2CPP.il2cpp_class_value_size(owner, ref align);
                if (offset < 0 || size <= 0 || offset > total - size || offset % 8 != 0)
                    throw new InvalidOperationException(name);
                return offset;
            }
            int outer = Field(movement, nameof(MovementComponent.Internal), inner);
            int velocity = Field(inner, nameof(MovementInternal.PlanarVelocity), vector);
            uint alignment = 0;
            if (outer != 0x80 || IL2CPP.il2cpp_class_value_size(vector, ref alignment) != sizeof(FPVector2))
                throw new InvalidOperationException("rush movement layout");
            _velocityOffset = checked(outer + velocity);
        }

        internal static void InstallHooks(HarmonyLib.Harmony harmony)
        {
            VerifyLayout();
            JadeStaffMod.PatchPrefix(harmony, typeof(MovementSystem), "PerFormMoveHorizontal",
                new[] { typeof(Frame), typeof(MovementData), typeof(FP), typeof(MovementComponent).MakePointerType(),
                    typeof(CharacterControllerComponent*), typeof(FPVector3), typeof(CharacterData),
                    typeof(PhysicsComponent).MakePointerType(), typeof(EntityRef) }, typeof(void),
                typeof(JadeRunSimulation), nameof(BeforeHorizontal));
        }

        internal static void Reset()
        {
            Runs.Clear();
            _entities?.Clear();
            _action = _movement = _npc = _transform = _controller = 0;
        }

        private static int Request(ActionComponent* ac) =>
            ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer];

        // Called only by the verified offline end-of-frame pass. No polling of
        // Unity input or the controller's buffered action/hold state.
        internal static bool Observe(Frame f, EntityRef hero, ActionComponent* ac, long guid,
            JadeStaffRegistry.RegistrySession session, int pawnIndex, int playerIndex)
        {
            if (guid != JadeStaffPolicy.ActionRunShadowKickGuid ||
                !session.Actions.TryGetValue(JadeStaffPolicy.ActionRunFlowerGuid, out var flower))
            {
                if (Runs.Count != 0) Runs.Remove(hero.Raw);
                return false;
            }

            if (_action <= 0)
            {
                _action = ComponentTypeId.GetComponentIndex("ActionComponent");
                _movement = ComponentTypeId.GetComponentIndex("MovementComponent");
                _transform = ComponentTypeId.GetComponentIndex("TransformComponent");
                _npc = ComponentTypeId.GetComponentIndex("NpcComponent");
                _controller = ComponentTypeId.GetComponentIndex("CharacterControllerComponent");
            }

            int request = Request(ac);
            long time = ac->ActionCtx.Time.RawValue;
            if (!Runs.TryGetValue(hero.Raw, out var state) || !state.Matches(request, time))
                state = new JadeRunState { Request = request };
            bool branch = state.Observe(f.Number, time, ac->ActionCtx.TargetHit.Value != 0,
                PressedAttack(f, hero, pawnIndex, playerIndex));
            Runs[hero.Raw] = state;
            if (state.Stop != JadeRunStop.Moving && state.StopTick == f.Number)
                JadeStaffMod.Write($"run 187F stop={state.Stop} request={request} travel={state.Travel:F3}m");
            if (!branch) return false;
            bool ok = JadeHeavyAndParryMoves.TryBranch(f, hero, ac, flower, JadeStaffPolicy.ActionRunFlowerGuid, out int result);
            JadeStaffMod.Write($"run 187F second press -> flower started={ok} request={request} result={result}");
            return ok;
        }

        private static bool PressedAttack(Frame f, EntityRef hero, int pawnIndex, int playerIndex)
        {
            if (pawnIndex <= 0 || playerIndex <= 0 || !f.Has(hero, pawnIndex)) return false;
            var pawn = (PawnComponent*)f.GetPointer(hero, pawnIndex);
            if (pawn == null || !pawn->ControllerRef.IsValid || !f.Has(pawn->ControllerRef, playerIndex)) return false;
            var pc = (PlayerControllerComponent*)f.GetPointer(pawn->ControllerRef, playerIndex);
            if (pc == null) return false;
            var input = f.GetPlayerInput(pc->Player);
            return input != null && JadeRunState.PlainAttack(input->Attack.WasPressed, (int)input->Modifiers);
        }

        // The authored root curve supplies velocity. Only shorten a horizontal
        // step, before native wall/terrain collision. Do not reposition the hero,
        // change vertical movement, mutate shared action data or inject damage.
        private static void BeforeHorizontal(Frame __0, FP __2, FPVector3 __5, EntityRef __8)
        {
            if (Runs.Count == 0 || !Runs.TryGetValue(__8.Raw, out var state)) return;
            try
            {
                var f = __0;
                var hero = __8;
                if (!JadeStaffMod.IsEnabled || _velocityOffset < 0 || _action <= 0 || _movement <= 0 ||
                    __2.RawValue <= 0 || !JadeStaffMod.IsOfflineFrame(f) ||
                    !f.Has(hero, _action) || !f.Has(hero, _movement)) return;
                var session = JadeStaffRegistry.SessionFor(f);
                if (session == null || !session.Specs.TryGetValue(JadeStaffPolicy.ActionRunShadowKickGuid, out var kick) ||
                    kick.Studio == null) return;
                var ac = (ActionComponent*)f.GetPointer(hero, _action);
                if (ac == null || ac->ActionLayerData.Id.Value != JadeStaffPolicy.ActionRunShadowKickGuid ||
                    Request(ac) != state.Request || ac->ActionCtx.Time.RawValue < JadeStaffPolicy.FrameToRawFP(JadeRun187.Launch - 1) ||
                    ac->ActionCtx.Time.RawValue > JadeStaffPolicy.FrameToRawFP(JadeRun187.Brake + 2)) return;
                var movement = (byte*)f.GetPointer(hero, _movement);
                if (movement == null) return;
                var v = (FPVector2*)(movement + _velocityOffset);
                double x = v->X.RawValue * Inv, z = v->Y.RawValue * Inv;
                double speed = Math.Sqrt(x*x + z*z);
                if (speed < 1e-6) return;

                if (ac->ActionCtx.TargetHit.Value != 0) state.Finish(f.Number, JadeRunStop.Hit);
                double step = speed * (__2.RawValue * Inv);
                int frame = Math.Clamp((int)Math.Round(ac->ActionCtx.Time.RawValue * Inv * 60), JadeRun187.Launch, JadeRun187.Brake);
                double footSide = kick.Studio.LeftFoot[frame].LocalPosition.X;
                double contact = state.Stop == JadeRunStop.Moving ?
                    Nearest(f, hero, __5, x / speed, z / speed, footSide) : 0;
                double allowed = state.LimitStep(f.Number, step, contact);
                if (allowed < step)
                {
                    double scale = allowed / step;
                    *v = new FPVector2
                    {
                        X = FP.FromRaw((long)(v->X.RawValue * scale)),
                        Y = FP.FromRaw((long)(v->Y.RawValue * scale)),
                    };
                }
                if (f.IsVerified) Runs[hero.Raw] = state;
            }
            catch (Exception ex) { JadeStaffMod.ReportError("run horizontal stop", ex); }
        }

        private static double Nearest(Frame f, EntityRef hero, FPVector3 from, double dx, double dz, double footSide)
        {
            double nearest = double.PositiveInfinity;
            if (_npc <= 0 || _transform <= 0) return nearest;
            _entities ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
            _entities.Clear();
            f.GetAllEntityRefs(_entities);
            for (int i = 0, count = _entities.Count; i < count; i++)
            {
                var e = _entities[i];
                if (!e.IsValid || e.Raw == hero.Raw || !f.Has(e, _npc) || !f.Has(e, _transform)) continue;
                var tf = (TransformComponent*)f.GetPointer(e, _transform);
                if (tf == null) continue;
                double x = (tf->RawPosition.X.RawValue - from.X.RawValue) * Inv;
                double z = (tf->RawPosition.Z.RawValue - from.Z.RawValue) * Inv;
                double ahead = x*dx + z*dz;
                if (ahead <= 0 || ahead > JadeRun187.Cap + 3.5) continue;
                double y = (tf->RawPosition.Y.RawValue - from.Y.RawValue) * Inv;
                double radius = 0.30;
                if (_controller > 0 && f.Has(e, _controller))
                {
                    var ctrl = (CharacterControllerComponent*)f.GetPointer(e, _controller);
                    if (ctrl != null && ctrl->Radius.RawValue > 0) radius = ctrl->Radius.RawValue * Inv;
                }
                double distance = JadeRun187.Contact(ahead, x*dz - z*dx - footSide, y, radius);
                if (distance < nearest && AiUtils.ExistsAlive(f, e) && AiUtils.AreEnemies(f, hero, e))
                    nearest = distance;
            }
            return nearest;
        }
    }
}
