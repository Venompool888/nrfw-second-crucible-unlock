#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Runtime;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using Il2CppQuantum.EventsSync;
using DamageListener = Il2CppSystem.Action<Il2CppQuantum.EventDamageResolved, Il2CppQuantum.EventsSync.EventStage>;

namespace NRFWJadeStaff
{
    // Native view subscription, not a detour. Only the local hero's verified simulation
    // writes short value records. Subscription lifetime and all playback stay on the view.
    internal static class JadeImpactListener
    {
        private static readonly JadeResolvedHits Hits = new();
        private static DamageListener? _receiver;
        private static MoonEventDispatcher? _dispatcher;
        private static MoonEventRegistrationHandle _handle;
        private static bool _failed;
        private static int _logs;
        private static int _world, _boundWorld;
        private static ulong _boundHero;

        internal static void Track(ulong hero, int tick, int main, int request, long action) =>
            Hits.Record(hero, tick, main, request, action);

        internal static void ClearSimulation()
        {
            Hits.Clear();
            // QuantumEvents.Clear can invalidate all registrations without replacing
            // the dispatcher. Rebind on the view thread even when it has the same address.
            Interlocked.Increment(ref _world);
        }

        internal static void Pump(Frame? frame)
        {
            if (!JadeStaffAudio.IsEnabled || JadeStaffAccent.Volume <= 0) return;
            try
            {
                if (frame == null || JadeStaffMod.BoundHeroRaw == 0 || !JadeStaffRegistry.WeaponViewReady ||
                    !JadeStaffWeaponVisual.HasStaffBinding || !JadeStaffMod.IsOfflineFrame(frame))
                {
                    if (_dispatcher != null && _boundHero != 0) Detach();
                    JadeStaffAccent.Stop();
                    return;
                }
                JadeStaffAccent.Pump();
                if (_failed || !JadeStaffAccent.HasHits)
                {
                    if (_dispatcher != null && _boundHero != 0) Detach();
                    return;
                }
                var bus = QuantumEvents.Dispatcher;
                if (bus == null || bus.Pointer == IntPtr.Zero) return;
                int world = Volatile.Read(ref _world);
                ulong hero = JadeStaffMod.BoundHeroRaw;
                if (bus.Pointer == _dispatcher?.Pointer && _boundWorld == world && _boundHero == hero) return;
                if (_dispatcher != null) Detach();
                if (_failed) return;

                // On 22928553 Dispatch calls method->methodPointer(listener, event, stage,
                // method). Use the interop delegate's own target and MethodInfo, keeping
                // the delegate rooted. Passing the code pointer as a MethodInfo is invalid.
                _receiver ??= DelegateSupport.ConvertDelegate<DamageListener>(
                    new Action<EventDamageResolved, EventStage>(OnResolved))
                    ?? throw new InvalidOperationException("missing damage listener");
                var listener = _receiver.m_target;
                IntPtr method = _receiver.method;
                if (listener == null || method == IntPtr.Zero || _receiver.method_ptr == IntPtr.Zero ||
                    Marshal.ReadIntPtr(method) != _receiver.method_ptr ||
                    EventDamageResolved.ID != JadeDamageRegistration.EventId ||
                    (int)EventStage.Confirmed != JadeDamageRegistration.Confirmed)
                    throw new InvalidOperationException("unsupported damage listener layout");

                _handle = bus.NewHandle();
                _boundHero = hero;
                _boundWorld = world;
                _dispatcher = bus;
                RegisterChecked(bus, _handle, new JadeDamageRegistration(listener.Pointer, method));
                JadeStaffMod.Write("Studio staff registered for confirmed damage responses handler=verified");
            }
            catch (Exception e)
            {
                _failed = true;
                Detach();
                JadeStaffMod.Write("WARN Studio staff contact audio unavailable: " + e.Message);
            }
        }

        // Build 22928553: generated Register uses ldarga on the handler argument.
        // The native invoker retains that address, so a later Dispatch would call
        // through a dead stack slot. Pass the rooted delegate's MethodInfo directly.
        private static unsafe void RegisterChecked(MoonEventDispatcher bus, MoonEventRegistrationHandle handle,
            JadeDamageRegistration registration)
        {
            var cls = Il2CppClassPointerStore<MoonEventDispatcher>.NativeClassPtr;
            if (cls == IntPtr.Zero || handle.IsDefault || registration.Listener == 0)
                throw new InvalidOperationException("missing damage registration target");
            var register = IL2CPP.il2cpp_class_get_method_from_name(cls, "Register", 5);
            if (register == IntPtr.Zero || IL2CPP.il2cpp_method_get_param_count(register) != 5)
                throw new InvalidOperationException("unsupported Register signature");
            var handlerType = IL2CPP.il2cpp_method_get_param(register, 3);
            int type = handlerType == IntPtr.Zero ? -1 : IL2CPP.il2cpp_type_get_type(handlerType);
            var info = UnityVersionHandler.Wrap((Il2CppMethodInfo*)register);
            if (info == null || !JadeDamageRegistration.Supports(IL2CPP.il2cpp_method_get_token(register),
                type, info.MethodPointer.ToInt64(), info.InvokerMethod.ToInt64()))
                throw new InvalidOperationException($"unsupported damage registration ABI type=0x{type:x}");

            int before = bus.m_eventHandlers.m_count;
            int id = JadeDamageRegistration.EventId, stage = JadeDamageRegistration.Confirmed;
            Span<nint> args = stackalloc nint[5];
            registration.Pack(args, (nint)(&handle), (nint)(&id), (nint)(&stage));
            IntPtr error = IntPtr.Zero;
            fixed (nint* data = args)
                IL2CPP.il2cpp_runtime_invoke(register, bus.Pointer, (void**)data, ref error);
            Il2CppInterop.Runtime.Il2CppException.RaiseExceptionIfNecessary(error);

            // New entries append to the dense array. Read the boxed entry back
            // before yielding to Dispatch. Pump unregisters on any discrepancy.
            var handlers = bus.m_eventHandlers;
            if (before < 0 || handlers.m_count != before + 1)
                throw new InvalidOperationException("damage handler count mismatch");
            var entry = handlers.m_entryValues[before];
            if (!registration.Matches(entry.Listener.Pointer, entry.Handler, entry.EventId, (int)entry.Stages))
                throw new InvalidOperationException("damage handler readback mismatch");
        }

        private static void OnResolved(EventDamageResolved e, EventStage stage)
        {
            if (stage != EventStage.Confirmed || _dispatcher == null || _failed || !JadeStaffMod.IsEnabled ||
                !JadeStaffAudio.IsEnabled || !JadeStaffAccent.HasHits || e == null) return;
            try
            {
                var hero = JadeStaffMod.BoundHeroRaw;
                if (hero == 0 || hero != _boundHero || _boundWorld != Volatile.Read(ref _world) ||
                    !e.HitEntity.IsValid || e.HitEntity.Raw == hero) return;
                var r = e.Response;
                bool blocked = r.Type == DamagePayloadResponseType.Blocked;
                if (!blocked && r.Type != DamagePayloadResponseType.Taken) return;
                var id = e.DamageId;
                if (!Hits.TryConfirm(hero, e.Tick, id.MainId, id.SubId, blocked, r.AmountTaken.RawValue, out var cue)) return;
                bool submitted = JadeStaffAccent.Play(cue, e, out string source);
                if (_logs < 60 && JadeStaffPolicy.TryGetClipIdForActionGuid(cue.Action, out var clip))
                {
                    ++_logs;
                    JadeStaffMod.Write($"Studio result clip={clip} req={cue.Request} sub={id.SubId} " +
                        $"response={r.Type} amountRaw={r.AmountTaken.RawValue} sound={cue.Sound}-{cue.Variant + 1} " +
                        $"submitted={(submitted ? 1 : 0)} source={source}");
                }
            }
            catch (Exception ex)
            {
                _failed = true;
                JadeStaffMod.ReportError("staff-confirmed-sound", ex);
            }
        }

        internal static void Detach()
        {
            var bus = _dispatcher;
            _dispatcher = null;
            try
            {
                if (bus != null && !_handle.IsDefault && !bus.Unregister(_handle) && _failed)
                    JadeStaffMod.Write("WARN Studio staff damage handle not found during failure cleanup");
            }
            catch (Exception ex)
            {
                _failed = true;
                _dispatcher = bus; // keep the outstanding handle for shutdown
                JadeStaffMod.ReportError("staff-response-detach", ex);
            }
            if (_dispatcher == null) _handle = default;
            _boundHero = 0;
            _logs = 0;
            Hits.Clear();
        }
    }
}
