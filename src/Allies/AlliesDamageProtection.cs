using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppQuantum;
using MelonLoader.NativeUtils;
using Nrfw;

namespace Allies
{
    public sealed partial class AlliesMod
    {
        // Public 22928553, Windows x64 native detours for zero-friendly-fire companion protection.
        // Shares a single Dobby NativeHook<T> per target RVA via NativeDetourCoordinator with NRFWNecromancy:
        // - DamageResolverSystem.ResolveDamage (0x5C0C170): blocks melee/AoE/cascade friendly hits
        // - ProjectileData.OnCollisionWithDamageReceiver (0x5B522A0): blocks projectile friendly hits
        // - PayloadProxyGroup.TryGetProxyOfType (0x5DCB8C0): resolves true caster/owner entity from native proxy group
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
        private static unsafe readonly ResolveDamageFilterNative ResolveDamageFilter = BeforeResolveCompanionDamage;
        private static readonly ProjectileImpactFilterNative ProjectileImpactFilter = BeforeCompanionProjectileImpact;
        private static readonly IntPtr ResolveDamageFilterPtr = Marshal.GetFunctionPointerForDelegate(ResolveDamageFilter);
        private static readonly IntPtr ProjectileImpactFilterPtr = Marshal.GetFunctionPointerForDelegate(ProjectileImpactFilter);

        private static readonly object AttachGate = new();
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
        private static int _damageBlockLogs;
        private static int _areAlliesLogs;

        private static unsafe void InstallDamageProtection()
        {
            try
            {
                // This baseline can also be packaged with a pre-coordinator Necromancy.
                // Do not become its first (invisible to the old installer) native owner.
                if (System.IO.File.Exists(System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.ModsDirectory, "NRFWNecromancy.dll")) &&
                    !Array.Exists(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "NRFWNecromancy" &&
                        a.GetType("Nrfw.NativeDetourCoordinator")?.GetField("ProcessLifetimeForwarder", BindingFlags.NonPublic | BindingFlags.Static) != null))
                    throw new InvalidOperationException("shared hooks require Necromancy rebuilt with process-lifetime coordinator");
                VerifyDamageLayouts();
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
                    throw new InvalidOperationException("Windows x64 GameAssembly.dll is required.");

                IntPtr resolve = FindNativeEntry(typeof(DamageResolverSystem), "ResolveDamage",
                    new[] { typeof(Frame), typeof(Damage).MakeByRefType(), typeof(DamageResponse).MakeByRefType() },
                    true, typeof(void), IntPtr.Add(gameAssembly, AlliesPolicy.ResolveDamageRva), out _);
                IntPtr impact = FindNativeEntry(typeof(ProjectileData), "OnCollisionWithDamageReceiver",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef),
                        typeof(Il2CppPhoton.Deterministic.FPVector3), typeof(Il2CppPhoton.Deterministic.FPVector3) },
                    false, typeof(void), IntPtr.Add(gameAssembly, AlliesPolicy.ProjectileImpactRva), out _);
                IntPtr lookup = FindNativeEntry(typeof(PayloadProxyGroup), "TryGetProxyOfType",
                    new[] { typeof(ProxyTypeFlags), typeof(EntityRef).MakeByRefType() },
                    false, typeof(bool), IntPtr.Add(gameAssembly, AlliesPolicy.TryGetProxyOfTypeRva), out _proxyLookupMethod);
                _proxyLookup = Marshal.GetDelegateForFunctionPointer<ProxyLookupNative>(lookup);

                var resolveAcquire = NativeDetourCoordinator.Acquire(
                    resolve,
                    ResolveDamageFilterPtr,
                    NativeDetourCoordinator.IsNativeProloguePatched,
                    handlersBox =>
                    {
                        Volatile.Write(ref _resolveHandlersBox, handlersBox);
                        var hook = new NativeHook<ResolveDamageNative>(resolve, Marshal.GetFunctionPointerForDelegate(ResolveDamageDispatcher));
                        lock (AttachGate)
                        {
                            hook.Attach();
                            _resolveDamageHook = hook;
                            Volatile.Write(ref _resolveTrampoline, hook.TrampolineHandle);
                        }
                        return (hook.TrampolineHandle, () => hook.Detach());
                    });
                if (resolveAcquire.Kind == NativeDetourCoordinator.AcquireKind.Failed)
                    throw new InvalidOperationException("ResolveDamage native hook failed: " + resolveAcquire.Error);
                _resolveTargetAddress = resolve;

                var impactAcquire = NativeDetourCoordinator.Acquire(
                    impact,
                    ProjectileImpactFilterPtr,
                    NativeDetourCoordinator.IsNativeProloguePatched,
                    handlersBox =>
                    {
                        Volatile.Write(ref _impactHandlersBox, handlersBox);
                        var hook = new NativeHook<ProjectileImpactNative>(impact, Marshal.GetFunctionPointerForDelegate(ProjectileImpactDispatcher));
                        lock (AttachGate)
                        {
                            hook.Attach();
                            _projectileImpactHook = hook;
                            Volatile.Write(ref _impactTrampoline, hook.TrampolineHandle);
                        }
                        return (hook.TrampolineHandle, () => hook.Detach());
                    });
                if (impactAcquire.Kind == NativeDetourCoordinator.AcquireKind.Failed)
                    throw new InvalidOperationException("ProjectileImpact native hook failed: " + impactAcquire.Error);
                _impactTargetAddress = impact;

                _damageProtectionActive = true;
                Write("companion damage and projectile protection installed (resolve=" + resolveAcquire.Kind + ", impact=" + impactAcquire.Kind + ")");
            }
            catch (Exception e)
            {
                StopDamageProtection();
                Write("companion damage protection FAILED " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void StopDamageProtection()
        {
            _damageProtectionActive = false;
            var impact = Interlocked.Exchange(ref _impactTargetAddress, IntPtr.Zero);
            if (impact != IntPtr.Zero)
            {
                try { NativeDetourCoordinator.Release(impact, ProjectileImpactFilterPtr); }
                catch (Exception e) { Error("projectile-detach", e); }
            }
            var resolve = Interlocked.Exchange(ref _resolveTargetAddress, IntPtr.Zero);
            if (resolve != IntPtr.Zero)
            {
                try { NativeDetourCoordinator.Release(resolve, ResolveDamageFilterPtr); }
                catch (Exception e) { Error("resolve-detach", e); }
            }
        }

        private static unsafe void VerifyDamageLayouts()
        {
            uint alignment = 0;
            IntPtr responseClass = Il2CppInterop.Runtime.Il2CppClassPointerStore<DamageResponse>.NativeClassPtr;
            if (responseClass == IntPtr.Zero ||
                Il2CppInterop.Runtime.IL2CPP.il2cpp_class_value_size(responseClass, ref alignment) != 72 ||
                sizeof(EntityRef) != 8 || sizeof(DamageResponse) != 72 ||
                Marshal.OffsetOf<DamageResponse>(nameof(DamageResponse.Type)).ToInt32() != 8 ||
                Marshal.OffsetOf<Damage>(nameof(Damage.HitEntity)).ToInt32() != 0x28 ||
                Marshal.OffsetOf<Damage>(nameof(Damage.Proxy)).ToInt32() != 0xb8 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.InstigatorRef)).ToInt32() != 0x30 ||
                Marshal.OffsetOf<CascadeInstanceComponent>(nameof(CascadeInstanceComponent.Caster)).ToInt32() != 0x40)
                throw new InvalidOperationException("Damage struct layouts differ from public build " + AlliesPolicy.ExpectedSteamBuildId + ".");
        }

        private static IntPtr FindNativeEntry(Type type, string name, Type[] args, bool isStatic, Type returnType,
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
                throw new InvalidOperationException(type.FullName + "." + name + " differs from public build " + AlliesPolicy.ExpectedSteamBuildId + ".");

            methodInfo = info;
            return expected;
        }

        private static IntPtr ReadForwardTarget(ref IntPtr target)
        {
            var published = Volatile.Read(ref target);
            if (published != IntPtr.Zero) return published;
            lock (AttachGate) return target;
        }

        private static unsafe void DispatchResolveDamage(IntPtr frame, Damage* damage, DamageResponse* response, IntPtr method)
        {
            try
            {
                NativeDetourCoordinator.DispatchResolveDamage(Volatile.Read(ref _resolveHandlersBox),
                    ReadForwardTarget(ref _resolveTrampoline), frame, (IntPtr)damage, (IntPtr)response, method);
            }
            catch (Exception e) { Error("resolve-forward", e); }
        }

        private static void DispatchProjectileImpact(IntPtr self, IntPtr frame, ulong projectile, ulong receiver,
            IntPtr hitPosition, IntPtr hitNormal, IntPtr method)
        {
            try
            {
                NativeDetourCoordinator.DispatchProjectileImpact(Volatile.Read(ref _impactHandlersBox),
                    ReadForwardTarget(ref _impactTrampoline), self, frame, projectile, receiver, hitPosition, hitNormal, method);
            }
            catch (Exception e) { Error("impact-forward", e); }
        }

        private static unsafe byte BeforeResolveCompanionDamage(IntPtr frame, Damage* damage, DamageResponse* response, IntPtr method)
        {
            try
            {
                if (_damageProtectionActive && _hasTrackedCompanions && frame != IntPtr.Zero && damage != null && response != null && !Faults.Disabled("damage-resolve"))
                {
                    var sim = new Frame(frame);
                    if (!sim.IsVerified || sim.Game?.IsOffline != true) return 0;
                    var target = ClassifyActor(sim, damage->HitEntity);
                    if (target.IsPlayer || target.IsTrackedCompanion)
                    {
                        var source = ReadDamageSource(sim, (IntPtr)(&damage->Proxy));
                        if (AlliesPolicy.ShouldBlockFriendlyDamage(source.IsPlayer, source.IsTrackedCompanion, target.IsPlayer, target.IsTrackedCompanion))
                        {
                            *response = default;
                            if (Interlocked.Increment(ref _damageBlockLogs) <= 40)
                                Write("blocked friendly damage stage=resolve src=" + source.Entity.Raw + " dst=" + target.Entity.Raw);
                            Faults.Success("damage-resolve");
                            return 1;
                        }
                    }
                    Faults.Success("damage-resolve");
                }
            }
            catch (Exception e) { Error("damage-resolve", e); }

            return 0;
        }

        private static byte BeforeCompanionProjectileImpact(IntPtr self, IntPtr frame, ulong projectile, ulong receiver,
            IntPtr hitPosition, IntPtr hitNormal, IntPtr method)
        {
            try
            {
                if (_damageProtectionActive && _hasTrackedCompanions && frame != IntPtr.Zero && !Faults.Disabled("projectile-impact"))
                {
                    var sim = new Frame(frame);
                    if (!sim.IsVerified || sim.Game?.IsOffline != true) return 0;
                    var target = ClassifyActor(sim, new EntityRef { Raw = receiver });
                    if (target.IsPlayer || target.IsTrackedCompanion)
                    {
                        var caster = FindDamageCaster(sim, new EntityRef { Raw = projectile });
                        var source = ClassifyActor(sim, caster);
                        if (AlliesPolicy.ShouldBlockFriendlyDamage(source.IsPlayer, source.IsTrackedCompanion, target.IsPlayer, target.IsTrackedCompanion))
                        {
                            if (Interlocked.Increment(ref _damageBlockLogs) <= 40)
                                Write("blocked friendly damage stage=projectile src=" + source.Entity.Raw + " dst=" + target.Entity.Raw);
                            Faults.Success("projectile-impact");
                            return 1;
                        }
                    }
                    Faults.Success("projectile-impact");
                }
            }
            catch (Exception e) { Error("projectile-impact", e); }

            return 0;
        }

        private static void AfterAreAllies(Frame __0, EntityRef __1, EntityRef __2, ref bool __result)
        {
            try
            {
                if (__result || !_enabled || !_hasTrackedCompanions || Faults.Disabled("are-allies") || __0 == null || !__1.IsValid || !__2.IsValid) return;
                if (!IsTrackedCompanion(__1.Raw) && !IsTrackedCompanion(__2.Raw))
                    return;

                if (!__0.IsVerified || __0.Game?.IsOffline != true) return;
                var a = ClassifyActor(__0, __1);
                var b = ClassifyActor(__0, __2);
                if (!AlliesPolicy.ShouldForceAlliedTeamCheck(a.IsPlayer, a.IsTrackedCompanion, b.IsPlayer, b.IsTrackedCompanion))
                { Faults.Success("are-allies"); return; }

                __result = true;
                if (Interlocked.Increment(ref _areAlliesLogs) <= 20)
                    Write("AreAllies override a=" + __1.Raw + " b=" + __2.Raw);
                Faults.Success("are-allies");
            }
            catch (Exception e) { Error("are-allies", e); }
        }

        private readonly struct DamageActorInfo
        {
            public readonly EntityRef Entity;
            public readonly bool IsPlayer;
            public readonly bool IsTrackedCompanion;

            public DamageActorInfo(EntityRef entity, bool isPlayer, bool isTrackedCompanion)
            {
                Entity = entity;
                IsPlayer = isPlayer;
                IsTrackedCompanion = isTrackedCompanion;
            }
        }

        private static DamageActorInfo ClassifyActor(Frame frame, EntityRef entity)
        {
            if (!entity.IsValid) return default;
            if (IsTrackedCompanion(entity.Raw))
                return new DamageActorInfo(entity, false, true);
            bool isPlayer = IsHeroEntity(frame, entity);
            return new DamageActorInfo(entity, isPlayer, false);
        }

        private static bool TryGetDamageProxy(IntPtr group, ProxyTypeFlags kind, out EntityRef entity)
            => _proxyLookup(group, kind, out entity, _proxyLookupMethod) && entity.IsValid;

        private static DamageActorInfo ReadDamageSource(Frame frame, IntPtr proxy)
        {
            if (TryGetDamageProxy(proxy, ProxyTypeFlags.Cascade, out var cascade))
            {
                var caster = FindDamageCaster(frame, cascade);
                if (caster.IsValid) return ClassifyActor(frame, caster);
            }

            if (TryGetDamageProxy(proxy, ProxyTypeFlags.Projectile, out var projectile))
            {
                var caster = FindDamageCaster(frame, projectile);
                if (caster.IsValid) return ClassifyActor(frame, caster);
            }

            if (TryGetDamageProxy(proxy, ProxyTypeFlags.Enemy, out var enemyRef))
            {
                var enemy = ClassifyActor(frame, enemyRef);
                if (enemy.IsTrackedCompanion) return enemy;
                if (TryGetDamageProxy(proxy, ProxyTypeFlags.Hero, out var heroRef))
                    return ClassifyActor(frame, heroRef);
                return enemy;
            }

            if (TryGetDamageProxy(proxy, ProxyTypeFlags.Hero, out var heroOnly))
                return ClassifyActor(frame, heroOnly);

            return default;
        }

        private static unsafe EntityRef FindDamageCaster(Frame frame, EntityRef carrier)
        {
            for (int depth = 0; depth < 8 && carrier.IsValid; depth++)
            {
                EntityRef next;
                if (_projectileIdx > 0 && frame.Has(carrier, _projectileIdx))
                {
                    var projectile = (ProjectileComponent*)frame.GetPointer(carrier, _projectileIdx);
                    next = projectile == null ? default : projectile->InstigatorRef;
                }
                else if (_cascadeIdx > 0 && frame.Has(carrier, _cascadeIdx))
                {
                    var cascade = (CascadeInstanceComponent*)frame.GetPointer(carrier, _cascadeIdx);
                    next = cascade == null ? default : cascade->Caster;
                }
                else
                {
                    return depth == 0 ? default : carrier;
                }

                if (!next.IsValid || next.Raw == carrier.Raw) return default;
                carrier = next;
            }
            return carrier;
        }
    }
}
