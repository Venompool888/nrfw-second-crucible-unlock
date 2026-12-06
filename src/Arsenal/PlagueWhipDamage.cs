using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppQuantum;
using MelonLoader.NativeUtils;
using Nrfw;

namespace Arsenal
{
    public sealed partial class ArsenalMod
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private unsafe delegate void WhipResolveDamageNative(IntPtr frame, Damage* damage, DamageResponse* response, IntPtr method);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private unsafe delegate byte WhipResolveDamageFilterNative(IntPtr frame, Damage* damage, DamageResponse* response, IntPtr method);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool WhipProxyLookupNative(IntPtr group, ProxyTypeFlags kind, out EntityRef entity, IntPtr method);

        private static unsafe readonly WhipResolveDamageNative WhipResolveDamageDispatcher = DispatchResolveWhipDamage;
        private static unsafe readonly WhipResolveDamageFilterNative WhipResolveDamageFilter = BeforeResolvePlagueWhipDamage;
        private static readonly IntPtr WhipResolveDamageFilterPtr = Marshal.GetFunctionPointerForDelegate(WhipResolveDamageFilter);

        private static NativeHook<WhipResolveDamageNative> _whipResolveDamageHook;
        private static IntPtr[][] _whipResolveHandlersBox;
        private static IntPtr _whipResolveTrampoline;
        private static IntPtr _whipResolveTargetAddress;
        private static WhipProxyLookupNative _whipProxyLookup;
        private static IntPtr _whipProxyLookupMethod;
        private static volatile bool _whipDamageHookActive;
        private static int _whipTipBonusLogs;

        private static unsafe void InstallPlagueWhipDamageHook()
        {
            if (_whipDamageHookActive) return;
            try
            {
                VerifyWhipDamageLayouts();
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

                IntPtr resolve = FindWhipNativeEntry(typeof(DamageResolverSystem), "ResolveDamage",
                    new[] { typeof(Frame), typeof(Damage).MakeByRefType(), typeof(DamageResponse).MakeByRefType() },
                    true, typeof(void), IntPtr.Add(gameAssembly, ArsenalCatalog.ResolveDamageRva), out _);
                IntPtr lookup = FindWhipNativeEntry(typeof(PayloadProxyGroup), "TryGetProxyOfType",
                    new[] { typeof(ProxyTypeFlags), typeof(EntityRef).MakeByRefType() },
                    false, typeof(bool), IntPtr.Add(gameAssembly, ArsenalCatalog.TryGetProxyOfTypeRva), out _whipProxyLookupMethod);
                _whipProxyLookup = Marshal.GetDelegateForFunctionPointer<WhipProxyLookupNative>(lookup);

                var acquire = NativeDetourCoordinator.Acquire(
                    resolve,
                    WhipResolveDamageFilterPtr,
                    NativeDetourCoordinator.IsNativeProloguePatched,
                    handlersBox =>
                    {
                        Volatile.Write(ref _whipResolveHandlersBox, handlersBox);
                        var hook = new NativeHook<WhipResolveDamageNative>(
                            resolve,
                            Marshal.GetFunctionPointerForDelegate(WhipResolveDamageDispatcher));
                        hook.Attach();
                        _whipResolveDamageHook = hook;
                        Volatile.Write(ref _whipResolveTrampoline, hook.TrampolineHandle);
                        return (hook.TrampolineHandle, () => hook.Detach());
                    });

                if (acquire.Kind == NativeDetourCoordinator.AcquireKind.Failed)
                    throw new InvalidOperationException("ResolveDamage native hook failed: " + acquire.Error);

                Volatile.Write(ref _whipResolveHandlersBox, acquire.HandlersBox);
                Volatile.Write(ref _whipResolveTrampoline, acquire.Trampoline);
                _whipResolveTargetAddress = resolve;
                _whipDamageHookActive = true;
                Write("plagueWhip tip-damage hook installed (resolve=" + acquire.Kind + ")");
            }
            catch (Exception e)
            {
                StopPlagueWhipDamageHook();
                Write("plagueWhip tip-damage hook FAILED " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void StopPlagueWhipDamageHook()
        {
            _whipDamageHookActive = false;
            var resolve = Interlocked.Exchange(ref _whipResolveTargetAddress, IntPtr.Zero);
            if (resolve != IntPtr.Zero)
            {
                try { NativeDetourCoordinator.Release(resolve, WhipResolveDamageFilterPtr); }
                catch (Exception e) { ReportError("whip-damage-detach", e); }
            }
        }

        private static unsafe void VerifyWhipDamageLayouts()
        {
            uint alignment = 0;
            IntPtr responseClass = Il2CppInterop.Runtime.Il2CppClassPointerStore<DamageResponse>.NativeClassPtr;
            if (responseClass == IntPtr.Zero ||
                Il2CppInterop.Runtime.IL2CPP.il2cpp_class_value_size(responseClass, ref alignment) != 72 ||
                sizeof(EntityRef) != 8 || sizeof(DamageResponse) != 72 ||
                Marshal.OffsetOf<Damage>(nameof(Damage.Flags)).ToInt32() != 0x8 ||
                Marshal.OffsetOf<Damage>(nameof(Damage.HitEntity)).ToInt32() != 0x28 ||
                Marshal.OffsetOf<Damage>(nameof(Damage.Amount)).ToInt32() != 0x30 ||
                Marshal.OffsetOf<Damage>(nameof(Damage.HitPosition)).ToInt32() != 0xA0 ||
                Marshal.OffsetOf<Damage>(nameof(Damage.Proxy)).ToInt32() != 0xB8 ||
                Marshal.OffsetOf<TransformComponent>(nameof(TransformComponent.RawPosition)).ToInt32() != 0x08 ||
                Marshal.OffsetOf<ItemComponent>(nameof(ItemComponent.Data)).ToInt32() != 0x18)
                throw new InvalidOperationException("Damage struct layouts differ from public build " + ArsenalCatalog.TargetBuildId + ".");
        }

        private static IntPtr FindWhipNativeEntry(
            Type type,
            string name,
            Type[] args,
            bool isStatic,
            Type returnType,
            IntPtr expected,
            out IntPtr methodInfo)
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
                throw new InvalidOperationException(type.FullName + "." + name + " differs from public build " + ArsenalCatalog.TargetBuildId + ".");

            methodInfo = info;
            return expected;
        }

        private static unsafe void DispatchResolveWhipDamage(IntPtr frame, Damage* damage, DamageResponse* response, IntPtr method)
        {
            var trampoline = Volatile.Read(ref _whipResolveTrampoline);
            if (trampoline == IntPtr.Zero && _whipResolveDamageHook != null)
                trampoline = _whipResolveDamageHook.TrampolineHandle;
            NativeDetourCoordinator.DispatchResolveDamage(
                Volatile.Read(ref _whipResolveHandlersBox), trampoline, frame, (IntPtr)damage, (IntPtr)response, method);
        }

        private static bool TryGetWhipDamageProxy(IntPtr group, ProxyTypeFlags kind, out EntityRef entity) =>
            _whipProxyLookup(group, kind, out entity, _whipProxyLookupMethod) && entity.IsValid;

        private static unsafe byte BeforeResolvePlagueWhipDamage(IntPtr frame, Damage* damage, DamageResponse* response, IntPtr method)
        {
            if (!_whipDamageHookActive || !_enabled || !_config.EnablePlagueWhip || !_config.EnablePlagueWhipTipBonus ||
                frame == IntPtr.Zero || damage == null)
                return 0;

            try
            {
                var sim = new Frame(frame);
                if (!IsSimulationActiveForFrame(sim))
                    return 0;

                long beforeRaw = damage->Amount.RawValue;
                if (beforeRaw <= 0L)
                    return 0;

                IntPtr proxyPtr = (IntPtr)(&damage->Proxy);
                bool hasWeapon = TryGetWhipDamageProxy(proxyPtr, ProxyTypeFlags.Weapon, out var weaponRef);
                if (!hasWeapon)
                    return 0;

                var itemComp = TryGetCompPtr<ItemComponent>(sim, weaponRef, ref _itemCompIdx, "ItemComponent");
                long weaponGuid = itemComp != null ? itemComp->Data.Id.Value : 0L;
                if (weaponGuid != ArsenalCatalog.PlagueWhipItemGuid)
                    return 0;

                bool hasHero = TryGetWhipDamageProxy(proxyPtr, ProxyTypeFlags.Hero, out var heroRef);
                bool isProjOrCascade =
                    TryGetWhipDamageProxy(proxyPtr, ProxyTypeFlags.Projectile, out _) ||
                    TryGetWhipDamageProxy(proxyPtr, ProxyTypeFlags.Cascade, out _);
                if (!PlagueWhipPolicy.ShouldApplyWhipTipBonus((int)damage->Flags, hasWeapon, weaponGuid, hasHero, isProjOrCascade))
                    return 0;

                var heroTf = TryGetCompPtr<TransformComponent>(sim, heroRef, ref _transformCompIdx, "TransformComponent");
                if (heroTf == null)
                    return 0;

                const float fpToFloat = 1.0f / 65536.0f;
                float heroX = heroTf->RawPosition.X.RawValue * fpToFloat;
                float heroZ = heroTf->RawPosition.Z.RawValue * fpToFloat;

                float hitX = damage->HitPosition.X.RawValue * fpToFloat;
                float hitY = damage->HitPosition.Y.RawValue * fpToFloat;
                float hitZ = damage->HitPosition.Z.RawValue * fpToFloat;
                if (hitX * hitX + hitY * hitY + hitZ * hitZ <= 1e-4f)
                {
                    var targetTf = TryGetCompPtr<TransformComponent>(sim, damage->HitEntity, ref _transformCompIdx, "TransformComponent");
                    if (targetTf == null)
                        return 0;
                    hitX = targetTf->RawPosition.X.RawValue * fpToFloat;
                    hitZ = targetTf->RawPosition.Z.RawValue * fpToFloat;
                }

                float dx = hitX - heroX;
                float dz = hitZ - heroZ;
                float dist = MathF.Sqrt(dx * dx + dz * dz);
                float mult = PlagueWhipPolicy.ComputePlagueWhipTipMultiplier(dist);
                long afterRaw = PlagueWhipPolicy.ScaleFpDamageRaw(beforeRaw, mult);
                damage->Amount.RawValue = afterRaw;

                if (Interlocked.Increment(ref _whipTipBonusLogs) <= 30)
                {
                    Write($"plagueWhip tip-bonus dist={dist:F2}m mult={mult:F2}x dmg={beforeRaw * fpToFloat:F1}->{afterRaw * fpToFloat:F1}");
                }
            }
            catch (Exception e)
            {
                ReportError("whip-tip-damage", e);
            }

            return 0;
        }
    }
}
