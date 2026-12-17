#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppQuantum;

namespace NRFWJadeStaff
{
    // Called only from the verified, offline end-of-frame observer. Never retain a component
    // pointer or touch the event dispatcher's single-reader queue.
    internal static unsafe class JadeContactObserver
    {
        private const int SlotCount = 10;
        private const int HealthAmountOffset = 0x10;
        private static readonly Dictionary<ulong, JadeContactTrace> Traces = new();
        private static int _resolver, _health;
        private static bool _ready, _disabled;

        internal static void Reset()
        {
            Traces.Clear();
            _ready = _disabled = false;
        }

        private static bool CheckLayout()
        {
            // Build 22928553. The interop wrapper only exposes the first fixed-buffer byte.
            // Validate its native storage before reading all ten slots, not the managed sizeof.
            IntPtr resolver = Il2CppClassPointerStore<DamageResolverComponent>.NativeClassPtr;
            IntPtr entry = Il2CppClassPointerStore<RegisteredDamage>.NativeClassPtr;
            uint align = 0;
            if (resolver == IntPtr.Zero || entry == IntPtr.Zero || sizeof(RegisteredDamage) != 12 ||
                IL2CPP.il2cpp_class_value_size(entry, ref align) != sizeof(RegisteredDamage) ||
                IL2CPP.il2cpp_class_value_size(resolver, ref align) != 4 + SlotCount * sizeof(RegisteredDamage) ||
                Marshal.OffsetOf<DamageResolverComponent>(nameof(DamageResolverComponent._RegisteredDamageIds_)).ToInt32() != 4 ||
                Marshal.OffsetOf<RegisteredDamage>(nameof(RegisteredDamage.Id)).ToInt32() != 4 ||
                Marshal.OffsetOf<RegisteredDamage>(nameof(RegisteredDamage.Frame)).ToInt32() != 0 ||
                Marshal.OffsetOf<DamageId>(nameof(DamageId.MainId)).ToInt32() != 0 ||
                Marshal.OffsetOf<DamageId>(nameof(DamageId.SubId)).ToInt32() != 4 ||
                Marshal.OffsetOf<ActionRuntime>(nameof(ActionRuntime.DamageId)).ToInt32() != 4) return false;
            _resolver = ComponentTypeId.GetComponentIndex("DamageResolverComponent");
            _health = ComponentTypeId.GetComponentIndex("HealthComponent");
            IntPtr type = Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
            IntPtr amount = type == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(type, "m_amount");
            return _resolver > 0 && _health > 0 && amount != IntPtr.Zero &&
                IL2CPP.il2cpp_class_value_size(type, ref align) >= HealthAmountOffset + sizeof(long) &&
                checked((int)IL2CPP.il2cpp_field_get_offset(amount)) - 2 * IntPtr.Size == HealthAmountOffset;
        }

        internal static void Observe(Frame f, JadeStaffRegistry.RegistrySession session, ulong hero, ActionComponent* ac, long action)
        {
            if (_disabled) return;
            try
            {
                Traces.TryGetValue(hero, out var trace);
                int request = ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer];
                if (trace != null && !trace.Matches(action, request) && trace.End() is { } row)
                    JadeStaffMod.Write(row);
                if (!session.Specs.TryGetValue(action, out var spec) || !JadeStudioCombo.IsStaffChain(spec)) return;
                if (!_ready)
                {
                    if (!CheckLayout()) throw new InvalidOperationException("component layout mismatch");
                    _ready = true;
                }

                trace ??= Traces[hero] = new JadeContactTrace();
                if (!trace.Active)
                {
                    trace.Begin(spec, request);
                    if (!trace.Active) return;
                    JadeStaffRegistry.ReadStaffReach(spec, out var windows, out _);
                    trace.SetWindows(windows);
                }

                var target = ac->ActionCtx.Target;
                int? ids = null;
                long? hp = null;
                if (target.IsValid && f.Exists(target) && f.Has(target, _resolver))
                {
                    var resolver = (DamageResolverComponent*)f.GetPointer(target, _resolver);
                    if (resolver != null && ac->ActionCtx.DamageId != 0)
                    {
                        int frame = f.GameFrameNumber;
                        var entries = (RegisteredDamage*)&resolver->_RegisteredDamageIds_;
                        int mask = 0;
                        for (int i = 0; i < SlotCount; i++)
                        {
                            var entry = entries[i];
                            mask |= JadeContactTrace.Match(frame, ac->ActionCtx.DamageId,
                                entry.Frame, entry.Id.MainId, entry.Id.SubId);
                        }
                        ids = mask;
                    }
                    if (f.Has(target, _health))
                    {
                        var health = (byte*)f.GetPointer(target, _health);
                        if (health != null) hp = *(long*)(health + HealthAmountOffset);
                    }
                }
                trace.Sample(f.Number, ac->ActionCtx.Time.RawValue, target.Raw, ids, hp);
            }
            catch (Exception ex)
            {
                _disabled = true;
                JadeStaffMod.Write("WARN Studio contact observation disabled: " + ex.Message);
            }
        }
    }
}
