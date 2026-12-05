using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace Nrfw
{
    // Process-local coordinator for MelonLoader NativeHook<T> / Dobby detours shared across
    // independent plugins (e.g., NRFWAllies + NRFWNecromancy on DamageResolverSystem.ResolveDamage
    // and ProjectileData.OnCollisionWithDamageReceiver).
    //
    // Why: version.dll's Dobby FunctionInlineReplace reuses the same +/-2GB near-jump slot when a
    // second NativeHook<T> attaches to an already-hooked RVA, overwriting *slot with the second
    // detour while relocating the first `FF 25 [slot]` into the second trampoline -- causing instant
    // infinite recursion (0xc00000fd STATUS_STACK_OVERFLOW) on the first call.
    //
    // Uses strictly BCL types inside AppDomain.CurrentDomain so separate plugin assemblies share
    // one slot table without compile-time coupling.
    internal static unsafe class NativeDetourCoordinator
    {
        internal const string DefaultRegistryKey = "NRFW.NativeDetourCoordinator.v1";

        internal enum AcquireKind
        {
            Failed = 0,
            InstalledPrimary = 1,
            JoinedExisting = 2,
        }

        internal enum ReleaseKind
        {
            NotFound = 0,
            NotRegistered = 1,
            RemovedKeptShared = 2,
            RemovedAndDetached = 3,
        }

        internal readonly struct AcquireResult
        {
            public AcquireKind Kind { get; }
            public IntPtr Trampoline { get; }
            public IntPtr[][] HandlersBox { get; }
            public string Error { get; }

            public AcquireResult(AcquireKind kind, IntPtr trampoline, IntPtr[][] handlersBox, string error)
            {
                Kind = kind;
                Trampoline = trampoline;
                HandlersBox = handlersBox;
                Error = error;
            }
        }

        private static ConcurrentDictionary<long, object[]> GetOrCreateRegistry(string registryKey)
        {
            var existing = AppDomain.CurrentDomain.GetData(registryKey) as ConcurrentDictionary<long, object[]>;
            if (existing != null) return existing;

            lock (string.Intern(registryKey + ".InitLock"))
            {
                existing = AppDomain.CurrentDomain.GetData(registryKey) as ConcurrentDictionary<long, object[]>;
                if (existing == null)
                {
                    existing = new ConcurrentDictionary<long, object[]>();
                    AppDomain.CurrentDomain.SetData(registryKey, existing);
                }
                return existing;
            }
        }

        internal static bool IsNativeProloguePatched(IntPtr address)
        {
            if (address == IntPtr.Zero) return false;
            try
            {
                byte b0 = Marshal.ReadByte(address, 0);
                byte b1 = Marshal.ReadByte(address, 1);
                return b0 == 0xE9 || (b0 == 0xFF && b1 == 0x25);
            }
            catch
            {
                return false;
            }
        }

        internal static AcquireResult Acquire(
            IntPtr targetAddress,
            IntPtr handlerFnPtr,
            Func<IntPtr, bool> isProloguePatched,
            Func<IntPtr[][], (IntPtr Trampoline, Action Detach)> installPrimary,
            string registryKey = DefaultRegistryKey)
        {
            if (targetAddress == IntPtr.Zero || handlerFnPtr == IntPtr.Zero || installPrimary == null)
                return new AcquireResult(AcquireKind.Failed, IntPtr.Zero, null, "invalid coordinator acquire arguments");

            lock (string.Intern(registryKey + ".OpLock"))
            {
                var registry = GetOrCreateRegistry(registryKey);
                long key = targetAddress.ToInt64();
                if (registry.TryGetValue(key, out var existingSlot))
                {
                    var slotLock = existingSlot[0];
                    var trampoline = (IntPtr)existingSlot[1];
                    var existingBox = (IntPtr[][])existingSlot[2];
                    lock (slotLock)
                    {
                        var current = Volatile.Read(ref existingBox[0]) ?? Array.Empty<IntPtr>();
                        if (Array.IndexOf(current, handlerFnPtr) < 0)
                        {
                            var next = new IntPtr[current.Length + 1];
                            Array.Copy(current, next, current.Length);
                            next[current.Length] = handlerFnPtr;
                            Volatile.Write(ref existingBox[0], next);
                        }
                    }
                    return new AcquireResult(AcquireKind.JoinedExisting, trampoline, existingBox, null);
                }

                if (isProloguePatched != null && isProloguePatched(targetAddress))
                {
                    return new AcquireResult(
                        AcquireKind.Failed,
                        IntPtr.Zero,
                        null,
                        "native prologue already patched outside coordinator; refusing unsafe double-hook");
                }

                var handlersBox = new IntPtr[1][];
                handlersBox[0] = new[] { handlerFnPtr };

                IntPtr installedTrampoline = IntPtr.Zero;
                Action detach = null;
                try
                {
                    (installedTrampoline, detach) = installPrimary(handlersBox);
                }
                catch (Exception e)
                {
                    try { detach?.Invoke(); } catch { }
                    return new AcquireResult(AcquireKind.Failed, IntPtr.Zero, null, e.GetType().Name + ": " + e.Message);
                }

                if (installedTrampoline == IntPtr.Zero || installedTrampoline == targetAddress)
                {
                    try { detach?.Invoke(); } catch { }
                    return new AcquireResult(AcquireKind.Failed, IntPtr.Zero, null, "primary native hook did not provide a valid trampoline");
                }

                // Store strictly BCL types so any assembly can read/update the slot.
                var slot = new object[] { new object(), installedTrampoline, handlersBox, detach };
                registry[key] = slot;
                return new AcquireResult(AcquireKind.InstalledPrimary, installedTrampoline, handlersBox, null);
            }
        }

        internal static ReleaseKind Release(
            IntPtr targetAddress,
            IntPtr handlerFnPtr,
            string registryKey = DefaultRegistryKey)
        {
            if (targetAddress == IntPtr.Zero || handlerFnPtr == IntPtr.Zero)
                return ReleaseKind.NotFound;

            lock (string.Intern(registryKey + ".OpLock"))
            {
                if (AppDomain.CurrentDomain.GetData(registryKey) is not ConcurrentDictionary<long, object[]> registry)
                    return ReleaseKind.NotFound;

                long key = targetAddress.ToInt64();
                if (!registry.TryGetValue(key, out var slot))
                    return ReleaseKind.NotFound;

                var slotLock = slot[0];
                var handlersBox = (IntPtr[][])slot[2];
                int remainingCount;
                lock (slotLock)
                {
                    var current = Volatile.Read(ref handlersBox[0]) ?? Array.Empty<IntPtr>();
                    int idx = Array.IndexOf(current, handlerFnPtr);
                    if (idx < 0)
                        return ReleaseKind.NotRegistered;

                    if (current.Length == 1)
                    {
                        Volatile.Write(ref handlersBox[0], Array.Empty<IntPtr>());
                        remainingCount = 0;
                    }
                    else
                    {
                        var next = new IntPtr[current.Length - 1];
                        if (idx > 0) Array.Copy(current, 0, next, 0, idx);
                        if (idx < current.Length - 1) Array.Copy(current, idx + 1, next, idx, current.Length - idx - 1);
                        Volatile.Write(ref handlersBox[0], next);
                        remainingCount = next.Length;
                    }
                }

                if (remainingCount > 0)
                    return ReleaseKind.RemovedKeptShared;

                try { (slot[3] as Action)?.Invoke(); }
                finally { registry.TryRemove(key, out _); }
                return ReleaseKind.RemovedAndDetached;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void DispatchResolveDamage(
            IntPtr[][] handlersBox,
            IntPtr trampoline,
            IntPtr frame,
            IntPtr damage,
            IntPtr response,
            IntPtr method)
        {
            if (handlersBox != null)
            {
                var handlers = Volatile.Read(ref handlersBox[0]);
                if (handlers != null)
                {
                    for (int i = 0; i < handlers.Length; i++)
                    {
                        var fn = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, byte>)handlers[i];
                        if (fn(frame, damage, response, method) != 0)
                            return;
                    }
                }
            }

            if (trampoline != IntPtr.Zero)
                ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, void>)trampoline)(frame, damage, response, method);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void DispatchProjectileImpact(
            IntPtr[][] handlersBox,
            IntPtr trampoline,
            IntPtr self,
            IntPtr frame,
            ulong projectile,
            ulong receiver,
            IntPtr hitPosition,
            IntPtr hitNormal,
            IntPtr method)
        {
            if (handlersBox != null)
            {
                var handlers = Volatile.Read(ref handlersBox[0]);
                if (handlers != null)
                {
                    for (int i = 0; i < handlers.Length; i++)
                    {
                        var fn = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, ulong, ulong, IntPtr, IntPtr, IntPtr, byte>)handlers[i];
                        if (fn(self, frame, projectile, receiver, hitPosition, hitNormal, method) != 0)
                            return;
                    }
                }
            }

            if (trampoline != IntPtr.Zero)
                ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, ulong, ulong, IntPtr, IntPtr, IntPtr, void>)trampoline)(
                    self, frame, projectile, receiver, hitPosition, hitNormal, method);
        }
    }
}
