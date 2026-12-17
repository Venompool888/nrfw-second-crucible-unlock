using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.Teleportation;
using MelonLoader.NativeUtils;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    /// <summary>
    /// Guards Crucible floor transitions against environmental InstaKill races:
    /// 1) Layer 1: Immediately calls PlayerTeleportationSystem.LockPlayer after
    ///    InfiniteDungeonDirector.TeleportToNextSpawnPoint / TeleportPlayersTo creates the
    ///    teleport entity, closing the Tick 0 unlocked window before SceneBoundsSystem /
    ///    StreamingSystem run.
    /// 2) Layer 2: Hooks DamageResolverSystem.TryIgnoreDamage (NativeHook, 0x5C0F4F0) to ignore
    ///    pure-environmental InstaKill damage (SceneBoundsSystem, DamageVolumeSystem, etc.,
    ///    which attach IgnoreInvincibility and bypass SpecialState.Invincible) while the hero has
    ///    an active InfiniteDungeonDirector teleport.
    /// Offline: all Crucible playlists; Online: only mod-private playlists where peers are content-gated.
    /// </summary>
    internal static unsafe class CrucibleTeleportGuard
    {
        private const int TryIgnoreDamageRva = 0x5C0F4F0;
        private const int ErrorBudget = 5;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool TryIgnoreDamageNative(IntPtr frame, Damage* damage, DamageResponse* response, IntPtr method);

        private static readonly TryIgnoreDamageNative TryIgnoreDetour = BeforeTryIgnoreDamage;
        private static NativeHook<TryIgnoreDamageNative> _tryIgnoreHook;
        private static PatchOwner _harmony;
        private static volatile bool _enabled;
        private static int _errors;
        private static int _heroIndex = -1;
        private static int _transformIndex = -1;
        private static int _lastIgnoreFrame = -1;
        private static ulong _lastIgnoreHero;

        internal static void Install()
        {
            if (_enabled) throw new InvalidOperationException("CrucibleTeleportGuard is already installed.");
            CheckLayouts();
            IntPtr tryIgnoreEntry = FindTryIgnoreDamageEntry();

            var owner = new PatchOwner("NRFW.CrucibleUnlock.CrucibleTeleportGuard");
            NativeHook<TryIgnoreDamageNative> hook = null;
            try
            {
                foreach (string method in new[]
                {
                    nameof(AfterTeleportToNextSpawnPoint),
                    nameof(AfterTeleportPlayersTo),
                    nameof(TryEarlyLock),
                    nameof(TryReadActiveDirectorTeleport)
                })
                {
                    RuntimeHelpers.PrepareMethod(typeof(CrucibleTeleportGuard)
                        .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)?.MethodHandle
                        ?? throw new MissingMethodException(typeof(CrucibleTeleportGuard).FullName, method));
                }

                TrialRepairLog.Patch(owner, typeof(InfiniteDungeonDirector), "TeleportToNextSpawnPoint",
                    new[] { typeof(Frame), typeof(RuntimeCharacterReference), typeof(EntityRef) },
                    typeof(CrucibleTeleportGuard), postfix: nameof(AfterTeleportToNextSpawnPoint));
                TrialRepairLog.Patch(owner, typeof(InfiniteDungeonDirector), "TeleportPlayersTo",
                    new[] { typeof(Frame), typeof(FPVector3), typeof(FP), typeof(EntityRef), typeof(int) },
                    typeof(CrucibleTeleportGuard), postfix: nameof(AfterTeleportPlayersTo));

                hook = new NativeHook<TryIgnoreDamageNative>(tryIgnoreEntry,
                    Marshal.GetFunctionPointerForDelegate(TryIgnoreDetour));
                hook.Attach();
                if (!hook.IsHooked || hook.TrampolineHandle == IntPtr.Zero || hook.TrampolineHandle == tryIgnoreEntry)
                    throw new InvalidOperationException("MelonLoader did not provide a TryIgnoreDamage trampoline.");

                _harmony = owner;
                _tryIgnoreHook = hook;
                _errors = 0;
                _heroIndex = -1;
                _transformIndex = -1;
                _lastIgnoreFrame = -1;
                _lastIgnoreHero = 0;
                _enabled = true;
                TrialRepairLog.Write("[crucible-teleport-guard] installed early LockPlayer bridge + TryIgnoreDamage env-InstaKill guard (offline=all, online=private-only)");
            }
            catch
            {
                _enabled = false;
                try { hook?.Detach(); } catch { }
                try { owner.UnpatchSelf(); } catch { }
                _tryIgnoreHook = null;
                _harmony = null;
                throw;
            }
        }

        internal static void StopWithoutNativeReads() => _enabled = false;

        private static void CheckLayouts()
        {
            if (IntPtr.Size != 8)
                throw new InvalidOperationException("Windows x64 is required.");

            uint alignment = 0;
            IntPtr responseClass = Il2CppClassPointerStore<DamageResponse>.NativeClassPtr;
            if (responseClass == IntPtr.Zero ||
                IL2CPP.il2cpp_class_value_size(responseClass, ref alignment) != 72 ||
                sizeof(EntityRef) != 8 || sizeof(DamageResponse) != 72 ||
                sizeof(HeroComponent) <= 0 || sizeof(PlayerTeleportationComponent) <= 0 ||
                (int)DamagePayloadResponseType.Ignored != CrucibleTeleportGuardPolicy.DamageResponseTypeIgnored ||
                (int)DamageFlags.InstaKill != CrucibleTeleportGuardPolicy.DamageFlagInstaKill ||
                (int)TeleportationState.Complete != CrucibleTeleportGuardPolicy.TeleportStateComplete ||
                (int)TeleportationState.Aborted != CrucibleTeleportGuardPolicy.TeleportStateAborted ||
                Marshal.OffsetOf<Damage>(nameof(Damage.Flags)).ToInt32() != 0x08 ||
                Marshal.OffsetOf<Damage>(nameof(Damage.HitEntity)).ToInt32() != 0x28 ||
                Marshal.OffsetOf<Damage>(nameof(Damage.Proxy)).ToInt32() != 0xB8 ||
                Marshal.OffsetOf<PayloadProxyGroup>(nameof(PayloadProxyGroup.m_anonymousProxies)).ToInt32() != 0x00 ||
                Marshal.OffsetOf<PayloadProxyGroup>(nameof(PayloadProxyGroup.m_availableProxySlotIndex)).ToInt32() != 0x04 ||
                Marshal.OffsetOf<DamageResponse>(nameof(DamageResponse.Type)).ToInt32() != 0x08 ||
                Marshal.OffsetOf<HeroComponent>(nameof(HeroComponent.DebugFlags)).ToInt32() != 0x04 ||
                Marshal.OffsetOf<PlayerTeleportationComponent>(nameof(PlayerTeleportationComponent.State)).ToInt32() != 0x28 ||
                Marshal.OffsetOf<PlayerTeleportationComponent>(nameof(PlayerTeleportationComponent.TeleportStartTime)).ToInt32() != 0x58)
            {
                throw new InvalidOperationException("Quantum teleport/damage layouts differ from public build 22928553.");
            }
        }

        private static IntPtr FindTryIgnoreDamageEntry()
        {
            IntPtr gameAssembly = IntPtr.Zero;
            using (var process = Process.GetCurrentProcess())
            {
                foreach (ProcessModule module in process.Modules)
                {
                    if (string.Equals(module.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase))
                    {
                        gameAssembly = module.BaseAddress;
                        break;
                    }
                }
            }
            if (gameAssembly == IntPtr.Zero)
                throw new InvalidOperationException("GameAssembly.dll module handle was not found.");

            IntPtr expected = IntPtr.Add(gameAssembly, TryIgnoreDamageRva);
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            var method = typeof(DamageResolverSystem).GetMethod("TryIgnoreDamage", flags, null,
                new[] { typeof(Frame), typeof(Damage).MakeByRefType(), typeof(DamageResponse).MakeByRefType() }, null);
            if (method == null || !method.IsStatic || method.ReturnType != typeof(bool))
                throw new MissingMethodException(typeof(DamageResolverSystem).FullName, "TryIgnoreDamage");

            FieldInfo nativeField = null;
            foreach (var field in typeof(DamageResolverSystem).GetFields(flags | BindingFlags.DeclaredOnly))
            {
                if (field.FieldType != typeof(IntPtr) || !field.IsStatic ||
                    !field.Name.StartsWith("NativeMethodInfoPtr_TryIgnoreDamage_", StringComparison.Ordinal))
                    continue;
                if (nativeField != null)
                    throw new AmbiguousMatchException(typeof(DamageResolverSystem).FullName + ".TryIgnoreDamage");
                nativeField = field;
            }

            if (nativeField?.GetValue(null) is not IntPtr info || info == IntPtr.Zero || Marshal.ReadIntPtr(info) != expected)
                throw new InvalidOperationException("DamageResolverSystem.TryIgnoreDamage differs from public build 22928553.");
            return expected;
        }

        private static void AfterTeleportToNextSpawnPoint(Frame __0, EntityRef __2)
        {
            if (!_enabled || __0 == null || !__2.IsValid) return;
            try { TryEarlyLock(__0, __2, -1); }
            catch (Exception e) { RecordError("early-lock-next", e); }
        }

        private static void AfterTeleportPlayersTo(Frame __0, int __4)
        {
            if (!_enabled || __0 == null) return;
            try
            {
                int count = Math.Max(0, Math.Min(__0.PlayerCount, 16));
                for (int slot = 0; slot < count; ++slot)
                {
                    PlayerRef playerRef = slot;
                    EntityRef hero = __0.GetPlayerHero(playerRef);
                    if (hero.IsValid) TryEarlyLock(__0, hero, __4);
                }
            }
            catch (Exception e) { RecordError("early-lock-all", e); }
        }

        private static void TryEarlyLock(Frame frame, EntityRef hero, int floorHint)
        {
            if (!EntityRefExtensions.ExistsAndNotPendingDestruction(hero, frame)) return;
            int heroIndex = ResolveHeroIndex();
            if (heroIndex <= 0 || !frame.Has(hero, heroIndex)) return;

            bool eligible = IsEligibleFrame(frame);
            if (!eligible) return;

            bool activeTp = TryReadActiveDirectorTeleport(frame, hero, out string instigator, out int tpState);
            var heroComp = (HeroComponent*)frame.GetPointer(hero, heroIndex);
            if (heroComp == null) return;

            if (!CrucibleTeleportGuardPolicy.ShouldEarlyLockHero(eligible, activeTp, heroComp->DebugFlags))
                return;

            var pts = frame.PlayerTeleportationSystem;
            if (pts == null) return;
            pts.LockPlayer(frame, hero);
            if (frame.IsVerified)
            {
                TrialRepairLog.Write("[crucible-teleport-guard] EARLY_LOCK hero=" + hero.Raw +
                    (floorHint >= 0 ? "; floor=" + floorHint : "") +
                    "; tpState=0x" + tpState.ToString("X") +
                    "; instigator=" + instigator);
            }
        }

        private static bool BeforeTryIgnoreDamage(IntPtr framePtr, Damage* damage, DamageResponse* response, IntPtr method)
        {
            if (_enabled && framePtr != IntPtr.Zero && damage != null && response != null)
            {
                int damageFlags = (int)damage->Flags;
                int slotIdx = damage->Proxy.m_availableProxySlotIndex;
                int anonProxies = (int)damage->Proxy.m_anonymousProxies;
                if (CrucibleTeleportGuardPolicy.IsEnvironmentalInstaKill(damageFlags, slotIdx, anonProxies))
                {
                    try
                    {
                        var frame = new Frame(framePtr);
                        EntityRef hit = damage->HitEntity;
                        int heroIndex = ResolveHeroIndex();
                        bool isHero = hit.IsValid && heroIndex > 0 && frame.Has(hit, heroIndex);
                        if (isHero)
                        {
                            bool eligible = IsEligibleFrame(frame);
                            string instigator = null;
                            int tpState = 0;
                            bool activeTp = eligible && TryReadActiveDirectorTeleport(frame, hit, out instigator, out tpState);
                            if (CrucibleTeleportGuardPolicy.ShouldIgnoreTeleportDamage(
                                    eligible, activeTp, isHero, damageFlags, slotIdx, anonProxies))
                            {
                                response->Type = DamagePayloadResponseType.Ignored;
                                LogIgnored(frame, hit, heroIndex, damageFlags, anonProxies, tpState, instigator);
                                return true;
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        RecordError("try-ignore-damage", e);
                    }
                }
            }
            return _tryIgnoreHook.Trampoline(framePtr, damage, response, method);
        }

        private static bool IsEligibleFrame(Frame frame)
        {
            bool inRun = InfiniteDungeonAPI.IsCrucibleRunInProgress(frame);
            if (!inRun) return false;
            long playlistGuid = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
            bool? offline = frame.Game?.IsOffline;
            return CrucibleTeleportGuardPolicy.IsEligibleScope(inRun, playlistGuid, offline);
        }

        private static bool TryReadActiveDirectorTeleport(Frame frame, EntityRef hero, out string instigator, out int tpState)
        {
            instigator = null;
            tpState = 0;
            PlayerRef playerRef = frame.GetPlayerRef(hero);
            PlayerTeleportationComponent* tp = null;
            bool exists = TeleportAPI.TeleportEntityExistsForPlayer(frame, playerRef, out instigator, out tp);
            if (!exists || tp == null) return false;
            tpState = (int)tp->State;
            long startTicks = tp->TeleportStartTime.Ticks;
            long clockTicks = frame.Global != null ? frame.Global->PersistentClock.CurrentTime.Ticks : 0;
            return CrucibleTeleportGuardPolicy.IsActiveCrucibleDirectorTeleport(
                exists, instigator, tpState, startTicks, clockTicks);
        }

        private static void LogIgnored(
            Frame frame,
            EntityRef hero,
            int heroIndex,
            int damageFlags,
            int anonProxies,
            int tpState,
            string instigator)
        {
            if (!frame.IsVerified) return;
            int frameNum = frame.Number;
            if (frameNum == _lastIgnoreFrame && hero.Raw == _lastIgnoreHero) return;
            _lastIgnoreFrame = frameNum;
            _lastIgnoreHero = hero.Raw;

            int debugFlags = 0;
            var heroComp = (HeroComponent*)frame.GetPointer(hero, heroIndex);
            if (heroComp != null) debugFlags = heroComp->DebugFlags;

            string posText = "?";
            int transformIndex = ResolveTransformIndex();
            if (transformIndex > 0 && frame.Has(hero, transformIndex))
            {
                var tr = (TransformComponent*)frame.GetPointer(hero, transformIndex);
                if (tr != null)
                {
                    var p = tr->RawPosition;
                    posText = "(" + p.X.AsFloat.ToString("F2") + "," + p.Y.AsFloat.ToString("F2") + "," + p.Z.AsFloat.ToString("F2") + ")";
                }
            }

            TrialRepairLog.Write("[crucible-teleport-guard] IGNORED_ENV_INSTAKILL hero=" + hero.Raw +
                "; frame=" + frameNum +
                "; flags=0x" + damageFlags.ToString("X") +
                "; anon=0x" + anonProxies.ToString("X") +
                "; tpState=0x" + tpState.ToString("X") +
                "; lockFlag=" + ((debugFlags & CrucibleTeleportGuardPolicy.LockHeroForTeleportFlag) != 0 ? "1" : "0") +
                "; pos=" + posText +
                "; instigator=" + instigator);
        }

        private static int ResolveHeroIndex()
        {
            int index = Volatile.Read(ref _heroIndex);
            if (index > 0) return index;
            index = ComponentTypeId.GetComponentIndex("HeroComponent");
            if (index > 0) Volatile.Write(ref _heroIndex, index);
            return index;
        }

        private static int ResolveTransformIndex()
        {
            int index = Volatile.Read(ref _transformIndex);
            if (index > 0) return index;
            index = ComponentTypeId.GetComponentIndex("TransformComponent");
            if (index > 0) Volatile.Write(ref _transformIndex, index);
            return index;
        }

        private static void RecordError(string stage, Exception e)
        {
            int count = Interlocked.Increment(ref _errors);
            if (count <= ErrorBudget)
                TrialRepairLog.Write("[crucible-teleport-guard] ERROR " + stage + ": " + e.GetType().Name + ": " + e.Message);
            if (count >= ErrorBudget)
            {
                _enabled = false;
                if (count == ErrorBudget)
                    TrialRepairLog.Write("[crucible-teleport-guard] disabled after errors; native teleport bounds handling only");
            }
        }
    }
}
