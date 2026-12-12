using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppQuantum;
using MelonLoader.NativeUtils;
using Nrfw;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        // Public 22928553, Windows x64. ResolveDamage has three pointer arguments and MethodInfo*.
        // OnCollisionWithDamageReceiver takes two EntityRefs by value and two 24-byte vectors
        // indirectly under the Windows x64 ABI. Forward those addresses without remarshal.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private unsafe delegate void ResolveDamageNative(IntPtr frame, Damage* damage, DamageResponse* response, IntPtr method);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ProjectileImpactNative(IntPtr self, IntPtr frame, ulong projectile, ulong receiver,
            IntPtr hitPosition, IntPtr hitNormal, IntPtr method);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private unsafe delegate byte ResolveDamageFilterNative(IntPtr frame, Damage* damage, DamageResponse* response, IntPtr method);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate byte ProjectileImpactFilterNative(IntPtr self, IntPtr frame, ulong projectile, ulong receiver,
            IntPtr hitPosition, IntPtr hitNormal, IntPtr method);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool ProxyLookupNative(IntPtr group, ProxyTypeFlags kind, out EntityRef entity, IntPtr method);

        private static unsafe readonly ResolveDamageNative ResolveDamageDispatcher = DispatchResolveDamage;
        private static readonly ProjectileImpactNative ProjectileImpactDispatcher = DispatchProjectileImpact;
        private static unsafe readonly ResolveDamageFilterNative ResolveDamageFilter = BeforeResolveRaisedDamage;
        private static readonly ProjectileImpactFilterNative ProjectileImpactFilter = BeforeRaisedProjectileImpact;
        private static readonly IntPtr ResolveDamageFilterPtr = Marshal.GetFunctionPointerForDelegate(ResolveDamageFilter);
        private static readonly IntPtr ProjectileImpactFilterPtr = Marshal.GetFunctionPointerForDelegate(ProjectileImpactFilter);

        private static NativeHook<ResolveDamageNative> _resolveDamageHook;
        private static NativeHook<ProjectileImpactNative> _projectileImpactHook;
        private static IntPtr[][] _resolveHandlersBox;
        private static IntPtr[][] _impactHandlersBox;
        private static IntPtr _resolveTrampoline;
        private static IntPtr _impactTrampoline;
        private static IntPtr _resolveTargetAddress;
        private static IntPtr _impactTargetAddress;
        private static ProxyLookupNative _proxyLookup;
        private static IntPtr _proxyLookupMethod;
        private static volatile bool _damageProtectionActive;
        private static int _damageProtectionLogs;
        private static int _damageErrors;

        private static readonly ConcurrentDictionary<(IntPtr Context, ulong Entity), ulong> RaisedDamageOwners = new();
        private static readonly ConcurrentDictionary<ulong, long> MinionLastDamage = new();

        private static unsafe void InstallRaisedMinionDamageProtection()
        {
            try
            {
                CheckDamageLayouts();
                using var process = Process.GetCurrentProcess();
                IntPtr gameAssembly = IntPtr.Zero;
                foreach (ProcessModule module in process.Modules)
                {
                    if (string.Equals(module.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase))
                    {
                        gameAssembly = module.BaseAddress;
                        break;
                    }
                }

                if (IntPtr.Size != 8 || gameAssembly == IntPtr.Zero)
                    throw new InvalidOperationException("Windows x64 GameAssembly is required.");

                IntPtr resolve = FindDamageEntry(typeof(DamageResolverSystem), "ResolveDamage",
                    new[] { typeof(Frame), typeof(Damage).MakeByRefType(), typeof(DamageResponse).MakeByRefType() },
                    true, typeof(void), IntPtr.Add(gameAssembly, 0x5C0C170), out _);
                IntPtr impact = FindDamageEntry(typeof(ProjectileData), "OnCollisionWithDamageReceiver",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef),
                        typeof(Il2CppPhoton.Deterministic.FPVector3), typeof(Il2CppPhoton.Deterministic.FPVector3) },
                    false, typeof(void), IntPtr.Add(gameAssembly, 0x5B522A0), out _);
                IntPtr lookup = FindDamageEntry(typeof(PayloadProxyGroup), "TryGetProxyOfType",
                    new[] { typeof(ProxyTypeFlags), typeof(EntityRef).MakeByRefType() },
                    false, typeof(bool), IntPtr.Add(gameAssembly, 0x5DCB8C0), out _proxyLookupMethod);
                _proxyLookup = Marshal.GetDelegateForFunctionPointer<ProxyLookupNative>(lookup);

                var resolveAcquire = NativeDetourCoordinator.Acquire(
                    resolve,
                    ResolveDamageFilterPtr,
                    NativeDetourCoordinator.IsNativeProloguePatched,
                    handlersBox =>
                    {
                        Volatile.Write(ref _resolveHandlersBox, handlersBox);
                        var hook = new NativeHook<ResolveDamageNative>(resolve, Marshal.GetFunctionPointerForDelegate(ResolveDamageDispatcher));
                        hook.Attach();
                        _resolveDamageHook = hook;
                        Volatile.Write(ref _resolveTrampoline, hook.TrampolineHandle);
                        return (hook.TrampolineHandle, () => hook.Detach());
                    });
                if (resolveAcquire.Kind == NativeDetourCoordinator.AcquireKind.Failed)
                    throw new InvalidOperationException("ResolveDamage native hook failed: " + resolveAcquire.Error);
                Volatile.Write(ref _resolveHandlersBox, resolveAcquire.HandlersBox);
                Volatile.Write(ref _resolveTrampoline, resolveAcquire.Trampoline);
                _resolveTargetAddress = resolve;

                var impactAcquire = NativeDetourCoordinator.Acquire(
                    impact,
                    ProjectileImpactFilterPtr,
                    NativeDetourCoordinator.IsNativeProloguePatched,
                    handlersBox =>
                    {
                        Volatile.Write(ref _impactHandlersBox, handlersBox);
                        var hook = new NativeHook<ProjectileImpactNative>(impact, Marshal.GetFunctionPointerForDelegate(ProjectileImpactDispatcher));
                        hook.Attach();
                        _projectileImpactHook = hook;
                        Volatile.Write(ref _impactTrampoline, hook.TrampolineHandle);
                        return (hook.TrampolineHandle, () => hook.Detach());
                    });
                if (impactAcquire.Kind == NativeDetourCoordinator.AcquireKind.Failed)
                    throw new InvalidOperationException("ProjectileImpact native hook failed: " + impactAcquire.Error);
                Volatile.Write(ref _impactHandlersBox, impactAcquire.HandlersBox);
                Volatile.Write(ref _impactTrampoline, impactAcquire.Trampoline);
                _impactTargetAddress = impact;

                _damageProtectionActive = true;
                Write("minion damage and projectile impact protection installed (resolve=" + resolveAcquire.Kind + ", impact=" + impactAcquire.Kind + ")");
            }
            catch (Exception e)
            {
                StopRaisedMinionDamageProtection();
                Write("minion damage protection setup FAILED " + e.GetType().Name + ": " + e.Message);
            }
        }

        // T-142: the damage hooks have their own error budget. Repeated failures turn off only the damage feature
        // (the detours stay attached and pass every call straight to the native code); the simulation keeps running.
        private static void DamageError(string stage, Exception e)
        {
            int count = Interlocked.Increment(ref _damageErrors);
            if (count <= 5) Write(stage + " ERROR " + e.GetType().Name + ": " + e.Message);
            if (count != 5 || !_damageProtectionActive) return;
            _damageProtectionActive = false;
            Write("minion damage protection disabled after repeated errors; rest of the plugin continues");
        }

        // A new world gets a fresh budget. A feature turned off by the budget stays off until restart.
        private static void ResetDamageBreaker() => Interlocked.Exchange(ref _damageErrors, 0);

        private static void StopRaisedMinionDamageProtection()
        {
            _damageProtectionActive = false;
            var impact = Interlocked.Exchange(ref _impactTargetAddress, IntPtr.Zero);
            if (impact != IntPtr.Zero)
            {
                try { NativeDetourCoordinator.Release(impact, ProjectileImpactFilterPtr); }
                catch (Exception e) { Write("minion-projectile-detach ERROR " + e.Message); }
            }
            var resolve = Interlocked.Exchange(ref _resolveTargetAddress, IntPtr.Zero);
            if (resolve != IntPtr.Zero)
            {
                try { NativeDetourCoordinator.Release(resolve, ResolveDamageFilterPtr); }
                catch (Exception e) { Write("minion-resolve-detach ERROR " + e.Message); }
            }
        }

        private static unsafe void CheckDamageLayouts()
        {
            uint alignment = 0;
            IntPtr responseClass = Il2CppInterop.Runtime.Il2CppClassPointerStore<DamageResponse>.NativeClassPtr;
            if (responseClass == IntPtr.Zero ||
                Il2CppInterop.Runtime.IL2CPP.il2cpp_class_value_size(responseClass, ref alignment) != 72 ||
                sizeof(EntityRef) != 8 || sizeof(DamageResponse) != 72 ||
                Marshal.OffsetOf<DamageResponse>(nameof(DamageResponse.Type)).ToInt32() != 8 ||
                Marshal.OffsetOf<Damage>(nameof(Damage.HitEntity)).ToInt32() != 0x28 ||
                Marshal.OffsetOf<Damage>(nameof(Damage.Proxy)).ToInt32() != 0xb8 ||
                Marshal.OffsetOf<RaisedMinionComponent>(nameof(RaisedMinionComponent.Owner)).ToInt32() != 0x10 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.InstigatorRef)).ToInt32() != 0x30 ||
                Marshal.OffsetOf<CascadeInstanceComponent>(nameof(CascadeInstanceComponent.Caster)).ToInt32() != 0x40)
                throw new InvalidOperationException("Damage and instigator layouts differ from public build 22928553.");
        }

        private static IntPtr FindDamageEntry(Type type, string name, Type[] args, bool isStatic, Type returnType,
            IntPtr expected, out IntPtr methodInfo)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            var method = type.GetMethod(name, flags, null, args, null);
            if (method == null || method.IsStatic != isStatic || method.ReturnType != returnType)
                throw new MissingMethodException(type.FullName, name);

            FieldInfo nativeField = null;
            foreach (var field in type.GetFields(flags | BindingFlags.DeclaredOnly))
            {
                if (field.FieldType != typeof(IntPtr) || !field.IsStatic ||
                    !field.Name.StartsWith("NativeMethodInfoPtr_" + name + "_", StringComparison.Ordinal))
                    continue;
                if (nativeField != null) throw new AmbiguousMatchException(type.FullName + "." + name);
                nativeField = field;
            }

            if (nativeField?.GetValue(null) is not IntPtr info || info == IntPtr.Zero || Marshal.ReadIntPtr(info) != expected)
                throw new InvalidOperationException(type.FullName + "." + name + " differs from public build 22928553.");
            methodInfo = info;
            return expected;
        }

        private static unsafe void DispatchResolveDamage(IntPtr frame, Damage* damage, DamageResponse* response, IntPtr method)
        {
            var trampoline = Volatile.Read(ref _resolveTrampoline);
            if (trampoline == IntPtr.Zero && _resolveDamageHook != null)
                trampoline = _resolveDamageHook.TrampolineHandle;
            NativeDetourCoordinator.DispatchResolveDamage(
                Volatile.Read(ref _resolveHandlersBox), trampoline, frame, (IntPtr)damage, (IntPtr)response, method);
        }

        private static void DispatchProjectileImpact(IntPtr self, IntPtr frame, ulong projectile, ulong receiver,
            IntPtr hitPosition, IntPtr hitNormal, IntPtr method)
        {
            var trampoline = Volatile.Read(ref _impactTrampoline);
            if (trampoline == IntPtr.Zero && _projectileImpactHook != null)
                trampoline = _projectileImpactHook.TrampolineHandle;
            NativeDetourCoordinator.DispatchProjectileImpact(
                Volatile.Read(ref _impactHandlersBox), trampoline, self, frame, projectile, receiver, hitPosition, hitNormal, method);
        }

        private static unsafe byte BeforeResolveRaisedDamage(IntPtr frame, Damage* damage, DamageResponse* response, IntPtr method)
        {
            if (_damageProtectionActive && frame != IntPtr.Zero && damage != null && response != null)
            {
                try
                {
                    var simulation = new Frame(frame);
                    bool hasOfflineSources = !CoopSafeNow && !RaisedDamageOwners.IsEmpty;
                    if (!NecromancyPolicy.ShouldRunMinionFrameHook(HasRaisedMinionsInFrame(simulation) ? 1 : 0, hasOfflineSources))
                        return 0;
                    var target = ClassifyDamageActor(simulation, damage->HitEntity);
                    if (target.Player || target.RaisedByPlayer)
                    {
                        var source = ReadDamageSource(simulation, (IntPtr)(&damage->Proxy));
                        if (BlocksRaisedDamage(source, target, "resolve"))
                        {
                            // This is also the native resolver's response when it cannot resolve a hit.
                            *response = default;
                            return 1;
                        }
                    }
                    else
                    {
                        try
                        {
                            if (!EntityRefExtensions.Has<RaisedMinionComponent>(target.Entity, simulation))
                            {
                                var source = ReadDamageSource(simulation, (IntPtr)(&damage->Proxy));
                                // T-032: only the offline holds read this; safe mode keeps nothing outside the frame.
                                if (source.RaisedByPlayer && !CoopSafeNow)
                                    MinionLastDamage[source.Entity.Raw] = simulation.TimeSinceStart.RawValue;
                            }
                        }
                        catch (Exception) { }
                    }
                }
                catch (Exception e) { DamageError("minion-damage-resolve", e); }
            }
            return 0;
        }

        private static byte BeforeRaisedProjectileImpact(IntPtr self, IntPtr frame, ulong projectile, ulong receiver,
            IntPtr hitPosition, IntPtr hitNormal, IntPtr method)
        {
            if (_damageProtectionActive && frame != IntPtr.Zero)
            {
                try
                {
                    var simulation = new Frame(frame);
                    bool hasOfflineSources = !CoopSafeNow && !RaisedDamageOwners.IsEmpty;
                    if (!NecromancyPolicy.ShouldRunMinionFrameHook(HasRaisedMinionsInFrame(simulation) ? 1 : 0, hasOfflineSources))
                        return 0;
                    var target = ClassifyDamageActor(simulation, new EntityRef { Raw = receiver });
                    if (target.Player || target.RaisedByPlayer)
                    {
                        var source = ClassifyDamageActor(simulation, FindDamageCaster(simulation, new EntityRef { Raw = projectile }), true);
                        if (BlocksRaisedDamage(source, target, "projectile-impact")) return 1;
                    }
                }
                catch (Exception e) { DamageError("minion-projectile-impact", e); }
            }
            return 0;
        }

        private readonly record struct DamageActor(EntityRef Entity, bool Player, ulong RaisedOwner)
        {
            internal bool RaisedByPlayer => RaisedOwner != 0;
        }

        private static bool BlocksRaisedDamage(DamageActor source, DamageActor target, string stage)
        {
            if (!NecromancyPolicy.BlocksRaisedMinionDamage(source.Player, source.RaisedByPlayer, target.Player, target.RaisedByPlayer))
                return false;
            if (Interlocked.Increment(ref _damageProtectionLogs) <= 40)
                Write("minion damage BLOCKED stage=" + stage + " source=" + source.Entity.Raw + " sourceOwner=" + source.RaisedOwner +
                      " target=" + target.Entity.Raw + " targetOwner=" + target.RaisedOwner);
            return true;
        }

        private static void RememberRaisedDamageSource(Frame frame, EntityRef minion)
        {
            if (!_damageProtectionActive) return;
            try
            {
                var context = frame.Context;
                if (context == null) return;
                var key = (context.Pointer, minion.Raw);
                if (RaisedDamageOwners.ContainsKey(key)) return;
                var actor = ClassifyDamageActor(frame, minion);
                if (actor.RaisedByPlayer) RaisedDamageOwners.TryAdd(key, actor.RaisedOwner);
            }
            catch (Exception e) { DamageError("remember-raised-source", e); }
        }

        private static unsafe DamageActor ClassifyDamageActor(Frame frame, EntityRef entity, bool useRetiredSource = false)
        {
            if (!entity.IsValid) return default;
            bool isRaised = EntityRefExtensions.Has<RaisedMinionComponent>(entity, frame);
            ulong currentOwner = 0;
            if (isRaised)
            {
                var minion = EntityRefExtensions.Get<RaisedMinionComponent>(entity, frame);
                if (minion != null && minion->Owner.IsValid)
                {
                    currentOwner = minion->Owner.Raw;
                    if (EntityRefExtensions.Has<HeroComponent>(minion->Owner, frame))
                        return new DamageActor(entity, false, currentOwner);
                }
            }

            // T-032: the retired-owner record is plugin state a late joiner does not have; safe mode goes by the frame alone.
            if (!CoopSafeNow && (isRaised || useRetiredSource && !EntityRefExtensions.ExistsAndNotPendingDestruction(entity, frame)))
            {
                var context = frame.Context;
                if (context != null && RaisedDamageOwners.TryGetValue((context.Pointer, entity.Raw), out ulong owner) &&
                    (!isRaised || owner == currentOwner))
                    return new DamageActor(entity, false, owner);
            }

            return new DamageActor(entity, EntityRefExtensions.Has<HeroComponent>(entity, frame), 0);
        }

        private static bool TryGetDamageProxy(IntPtr group, ProxyTypeFlags kind, out EntityRef entity)
            => _proxyLookup(group, kind, out entity, _proxyLookupMethod) && entity.IsValid;

        private static DamageActor ReadDamageSource(Frame frame, IntPtr proxy)
        {
            // Device components carry the actual caster, which can differ from the hero used for stats.
            if (TryGetDamageProxy(proxy, ProxyTypeFlags.Cascade, out var cascade))
            {
                var caster = FindDamageCaster(frame, cascade);
                if (caster.IsValid) return ClassifyDamageActor(frame, caster, true);
            }

            if (TryGetDamageProxy(proxy, ProxyTypeFlags.Projectile, out var projectile))
            {
                var caster = FindDamageCaster(frame, projectile);
                if (caster.IsValid) return ClassifyDamageActor(frame, caster, true);
            }

            var enemy = TryGetDamageProxy(proxy, ProxyTypeFlags.Enemy, out var enemyRef)
                ? ClassifyDamageActor(frame, enemyRef, true) : default;
            if (!TryGetDamageProxy(proxy, ProxyTypeFlags.Hero, out var heroRef))
                return enemy;
            if (!enemy.Entity.IsValid || enemy.Entity.Raw == heroRef.Raw)
                return ClassifyDamageActor(frame, heroRef, true);

            // When both are present, recognize a raised minion credited to its owner.
            return enemy.RaisedOwner == heroRef.Raw ? enemy : default;
        }

        private static unsafe EntityRef FindDamageCaster(Frame frame, EntityRef carrier)
        {
            // The input starts as a carrier. Only return an actor recovered from an actual owner field.
            for (int depth = 0; depth < 8 && carrier.IsValid; depth++)
            {
                EntityRef next;
                if (EntityRefExtensions.Has<ProjectileComponent>(carrier, frame))
                {
                    var projectile = EntityRefExtensions.Get<ProjectileComponent>(carrier, frame);
                    next = projectile == null ? default : projectile->InstigatorRef;
                }
                else if (EntityRefExtensions.Has<CascadeInstanceComponent>(carrier, frame))
                {
                    var cascade = EntityRefExtensions.Get<CascadeInstanceComponent>(carrier, frame);
                    next = cascade == null ? default : cascade->Caster;
                }
                else
                {
                    return depth != 0 ? carrier : default;
                }

                if (next.Raw == carrier.Raw) return default;
                carrier = next;
            }

            return default;
        }
    }
}
