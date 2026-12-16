#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppInterop.Runtime;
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
                    if (_dispatcher != null) Detach();
                    JadeStaffAccent.Stop();
                    return;
                }
                JadeStaffAccent.Pump();
                if (_failed || !JadeStaffAccent.HasHits)
                {
                    if (_dispatcher != null) Detach();
                    return;
                }
                var bus = QuantumEvents.Dispatcher;
                if (bus == null || bus.Pointer == IntPtr.Zero) return;
                int world = Volatile.Read(ref _world);
                ulong hero = JadeStaffMod.BoundHeroRaw;
                if (bus.Pointer == _dispatcher?.Pointer && _boundWorld == world && _boundHero == hero) return;
                if (_dispatcher != null) Detach();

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
                    EventDamageResolved.ID != 235 || (int)EventStage.Confirmed != 4)
                    throw new InvalidOperationException("unsupported damage listener layout");

                _handle = bus.NewHandle();
                _boundHero = hero;
                _boundWorld = world;
                _dispatcher = bus;
                bus.Register(_handle, EventDamageResolved.ID, listener, method, EventStage.Confirmed);
                JadeStaffMod.Write("Studio staff registered for confirmed damage responses");
            }
            catch (Exception e)
            {
                _failed = true;
                Detach();
                JadeStaffMod.Write("WARN Studio staff contact audio unavailable: " + e.Message);
            }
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
                if (bus != null && !_handle.IsDefault) bus.Unregister(_handle);
            }
            catch (Exception ex) { JadeStaffMod.ReportError("staff-response-detach", ex); }
            _handle = default;
            _boundHero = 0;
            _logs = 0;
            Hits.Clear();
        }
    }
}
