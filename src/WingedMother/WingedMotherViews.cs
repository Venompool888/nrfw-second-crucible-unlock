using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Wwise;
using Il2CppMoon.Wwise.MoonWwiseTypes;
using Il2CppQuantum;
using MelonLoader.NativeUtils;
using Nrfw;
using UnityEngine;
using EntityView = Il2CppMoon.Forsaken.EntityView;
using UnityObject = UnityEngine.Object;

namespace NRFW.WingedMother
{
    /// <summary>
    /// Unity main-thread view and resolver manager for The Winged Mother (T-175):
    /// 1. Restores the native Bat Parasite avatar (wormBatParasiteViewVariant/batParasiteAvatar) onto
    ///    tracked donor parasite views via a reversible per-view lease, keeping plaguedBoomerWormAvatar
    ///    active so PrimarySoundHost audio continues uninterrupted, rebinding RagdollCharacterDeathView
    ///    and CharacterReactiveForces, and retaining leases across OnUnboundFromEntity so dead corpses
    ///    stay as Bat Parasites until OnReturnedToPool.
    /// 2. Binds PrivatePincerGrabActionGuid and PrivateFrenzyProjectileActionGuid to cloned AssetBase
    ///    wrappers in Core.AssetCtx via ResolverViews, plus m_actionViewMap/GetActionView remapping.
    /// 3. Caches the active Winged Mother boss CharacterView and abdomen spawnLocation2 bone transform,
    ///    hides leftover developer debug damageSphere MeshRenderers, attaches a private mod-owned SoundHost
    ///    (never mutating boss PrimarySoundHost), and publishes live world coordinates to WingedMotherSimulation every Unity Update.
    /// </summary>
    internal static class WingedMotherViews
    {
        private const string ParasiteSourcePrefabName = "wormBatParasiteViewVariant";
        private const string ParasiteAvatarChildName = "batParasiteAvatar";
        private const string ParasiteGroundMovementPath = "baseActions/groundMovement";
        private const string ClonedParasiteAvatarName = "NRFW_BatParasiteAvatar";
        private const string DonorWormRigChildName = "plaguedBoomerWormRig";
        private const string RagdollDeathViewPath = "deathView/ragdollDeathView";
        private const float NativeParasiteStatsVerticalOffset = 1.5f;
        private const float NativeParasiteCameraTargetY = 0.77f;
        private const string AbdomenSpawnRelativePath =
            "spiderBatBossRig/Skeleton_GRP/root_JNT/spineC1_base1_JNT/abdomenC1_base1_JNT/" +
            "abdomenC1_base2_JNT/abdomenC1_base3_JNT/backSpikeL2_base1_SKN/spawnLocation2";
        private const string AbdomenSpawnFromRigPath =
            "Skeleton_GRP/root_JNT/spineC1_base1_JNT/abdomenC1_base1_JNT/" +
            "abdomenC1_base2_JNT/abdomenC1_base3_JNT/backSpikeL2_base1_SKN/spawnLocation2";
        private const string AbdomenSpawnNodeName = "spawnLocation2";
        private const int MaxParasiteSourceWaitAttempts = 12;
        private const long SourceRetryBackoffMs = 500L;
        private const int MaxVerboseSwapLogs = 24;
        private static readonly string[] BossDebugDamageSpherePaths =
        {
            "actions/attacks/wingSlamAOEAttack/damageSphere",
            "actions/attacks/wingAirBlastAttack/damageSphere",
            "actions/attacks/screamAttack/damageSphere",
        };

        private sealed class ParasiteAvatarLease
        {
            internal CharacterView View;
            internal CharacterViewAvatar OrigAvatar;
            internal GameObject OrigRig;
            internal bool OrigRigWasActive;
            internal GameObject ClonedAvatarGo;
            internal CharacterGroundMovementActionView OrigGroundMoveView;
            internal MoonAnimation OrigMovementAnim;
            internal float OrigStatsVerticalOffset;
            internal Transform OrigTargetLockTransform;
            internal Transform[] OrigTargetLockIndicatorTransforms;
            internal bool TargetLockSwapped;
            internal Transform OrigCameraTargetTf;
            internal Vector3 OrigCameraTargetLocalPos;
            internal RagdollCharacterDeathView Ragdoll;
            internal MoonAnimator OrigRagdollAnimator;
            internal Transform OrigRagdollPelvis;
            internal Collider OrigRagdollChest;
            internal MovementSoundsHandler MoveSoundsHandler;
            internal bool OrigMoveSoundsIsScreaming;
        }

        private static readonly WingedMotherCircuitBreaker HookBreaker = new("views-hook", 5);
        private static readonly WingedMotherCircuitBreaker PumpBreaker = new("views-pump", 5);
        private static readonly ResolverViews Releases = new(e => WingedMotherLog.Error("[views] resolver-release: " + e.GetType().Name + ": " + e.Message));
        private static readonly Dictionary<IntPtr, ParasiteAvatarLease> ParasiteLeases = new();

        private static int _unityMainThreadId;
        private static volatile bool _pendingUnityReset;

        // Context / pincerGrab & frenzyProjectile resolver binding state (Unity main thread only).
        private static IntPtr _boundCtxPtr;
        private static long _boundStoragePtr;
        private static ViewOwnership _pincerGrabRows;
        private static AssetBase _pincerGrabClonedWrapper;
        private static volatile bool _pincerGrabViewBound;
        private static bool _pincerGrabBindFailed;
        private static bool _pincerGrabWaitLogged;
        private static long _lastPincerGrabAttemptMs;

        private static IntPtr _frenzyBoundCtxPtr;
        private static long _frenzyBoundStoragePtr;
        private static ViewOwnership _frenzyProjectileRows;
        private static AssetBase _frenzyProjectileClonedWrapper;
        private static volatile bool _frenzyProjectileViewBound;
        private static bool _frenzyProjectileBindFailed;
        private static bool _frenzyProjectileWaitLogged;
        private static long _lastFrenzyProjectileAttemptMs;
        private static bool _frenzyRemapLogged;

        // Read-only Bat Parasite source prefab cache (NEVER mutate or destroy this source object).
        private static GameObject _parasiteAvatarSource;
        private static MoonAnimation _sourceParasiteMovementAnim;
        private static IntPtr _parasiteSourceCtxPtr;
        private static volatile bool _parasiteSourceReady;
        private static bool _parasiteSourceFailed;
        private static bool _parasiteSourceWaitLogged;
        private static bool _parasiteSourceUnavailableLogged;
        private static bool _parasiteRigMissingLogged;
        private static bool _parasiteLocomotionUnavailableLogged;
        private static int _parasiteSourceWaitCount;
        private static long _lastParasiteSourceAttemptMs;
        private static int _parasiteSwapLogCount;
        private static int _parasiteLocomotionLogCount;

        // Lazy-cached Il2CppSystem.Type handles (initialized on first main-thread use, never in .cctor).
        private static Il2CppSystem.Type _typeGroundMovement;
        private static Il2CppSystem.Type _typeCharacterAvatar;
        private static Il2CppSystem.Type _typeRagdollDeath;
        private static Il2CppSystem.Type _typeSoundHost;
        private static Il2CppSystem.Type _typeAnimationPlayer;
        private static Il2CppSystem.Type _typeActionView;
        private static Il2CppSystem.Type _typeMoonAnimator;
        private static Il2CppSystem.Type _typeCollider;
        private static Il2CppSystem.Type _typeMeshRenderer;
        private static Il2CppSystem.Type _typeMovementSoundsHandler;

        // Cached TargetLockIndicator[] inline-struct ABI (verified once against IL2CPP metadata).
        private static bool _targetLockAbiResolved;
        private static bool _targetLockAbiValid;
        private static int _targetLockElementSize;
        private static int _targetLockTransformFieldOffset;

        // Active Winged Mother boss view + abdomen spawnLocation2 cache + Boss view repairs (Bugs #3/#4 + debug spheres).
        private static CharacterView _activeBossView;
        private static Transform _activeBossAbdomenSpawn;
        private static ulong _activeBossRaw;
        private static CharacterView _repairedBossView;
        private static IntPtr _repairedBossViewPtr;
        private static SoundHost _attachedBossSoundHost;
        private static GameObject _attachedBossSoundHostGo;
        private static MovementSoundsHandler _disabledBossMoveSoundsHandler;
        private static bool _bossMoveSoundsWasEnabled;
        private static bool _injectedFrenzyActionMap;
        private static bool _bossDebugSpheresProcessed;
        private static bool _bossHitAudioRoutedLogged;
        private static bool _hitAudioErrorLogged;
        private static readonly List<MeshRenderer> HiddenBossDebugRenderers = new(3);

        // Run-4 polish: Direct x64 NativeHook on WwiseWeaponCompanion.OnWeaponStrikeConnected(AudioPackage) (RVA 0x8E12F80, icf=1).
        // AudioPackage is a 128-byte IL2CPP ValueType passed by unboxed pointer in RDX on Windows x64.
        // Scoped borrow: temporarily exposes _attachedBossSoundHost in DefenderView.PrimarySoundHost strictly for the
        // duration of OnWeaponStrikeConnected (which never calls Voices/MovementSoundsHandler) and unconditionally restores
        // null in finally — restoring 100% native weapon-impact, BossHarmedCurve RTPC, PlayDamageVisualSound, and
        // BloodHitMedium FireAndForget SFX while preserving Ruling 2 (zero Cerim DeathFall scream).
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private unsafe delegate void OnWeaponStrikeConnectedNative(IntPtr companion, byte* audioPackage, IntPtr methodInfo);

        private static unsafe readonly OnWeaponStrikeConnectedNative OnWeaponStrikeConnectedDetour = DetourOnWeaponStrikeConnected;
        private static NativeHook<OnWeaponStrikeConnectedNative> _onWeaponStrikeConnectedHook;
        private static int _audioPackageDefenderViewOffset = -1;
        private static int _entityViewPrimarySoundHostOffset = -1;

        internal static bool IsParasiteAvatarSourceReady => _parasiteSourceReady;
        internal static bool IsPincerGrabViewBound => _pincerGrabViewBound;
        internal static bool IsFrenzyProjectileViewBound => _frenzyProjectileViewBound;

        internal static void InstallHooks(HarmonyLib.Harmony harmony)
        {
            _unityMainThreadId = Environment.CurrentManagedThreadId;

            WingedMotherLog.Patch(
                harmony,
                typeof(EntityView),
                "GetActionView",
                new[] { typeof(ActionData), typeof(bool).MakeByRefType() },
                typeof(WingedMotherViews),
                prefix: nameof(BeforeGetActionView),
                expectedReturnType: typeof(ActionView));

            WingedMotherLog.Patch(
                harmony,
                typeof(CharacterView),
                "OnBoundToEntity",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(WingedMotherViews),
                prefix: nameof(BeforeOnBoundToEntity),
                postfix: nameof(AfterOnBoundToEntity),
                expectedReturnType: typeof(void));

            WingedMotherLog.Patch(
                harmony,
                typeof(CharacterView),
                "OnUnboundFromEntity",
                Type.EmptyTypes,
                typeof(WingedMotherViews),
                prefix: nameof(BeforeOnUnboundFromEntity),
                expectedReturnType: typeof(void));

            WingedMotherLog.Patch(
                harmony,
                typeof(CharacterView),
                "OnReturnedToPool",
                Type.EmptyTypes,
                typeof(WingedMotherViews),
                prefix: nameof(BeforeOnReturnedToPool),
                expectedReturnType: typeof(void));

            WingedMotherLog.Patch(
                harmony,
                typeof(EntityView),
                "OnDestroy",
                Type.EmptyTypes,
                typeof(WingedMotherViews),
                prefix: nameof(BeforeEntityViewOnDestroy),
                expectedReturnType: typeof(void));

            WingedMotherLog.Patch(
                harmony,
                typeof(PairedActionView),
                "OnBoundToEntity",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(WingedMotherViews),
                postfix: nameof(AfterPairedActionViewOnBoundToEntity),
                expectedReturnType: typeof(void));

            InstallWeaponStrikeAudioNativeHook();

            WingedMotherLog.Info("[views] hooks installed (GetActionView, OnBoundToEntity, OnUnboundFromEntity, OnReturnedToPool, OnDestroy, PairedActionView.OnBoundToEntity, Native:WwiseWeaponCompanion.OnWeaponStrikeConnected)");
        }

        internal static void UninstallNativeHooks()
        {
            var hook = Volatile.Read(ref _onWeaponStrikeConnectedHook);
            if (hook != null)
            {
                try
                {
                    hook.Detach();
                }
                catch (Exception ex)
                {
                    WingedMotherLog.Warn("[views] WwiseWeaponCompanion.OnWeaponStrikeConnected NativeHook detach failed: " + ex.GetType().Name + ": " + ex.Message);
                }
                Volatile.Write(ref _onWeaponStrikeConnectedHook, null);
            }
            _audioPackageDefenderViewOffset = -1;
            _entityViewPrimarySoundHostOffset = -1;
        }

        private static unsafe void InstallWeaponStrikeAudioNativeHook()
        {
            if (Volatile.Read(ref _onWeaponStrikeConnectedHook) != null)
                return;

            if (IntPtr.Size != 8)
                throw new InvalidOperationException("WwiseWeaponCompanion.OnWeaponStrikeConnected NativeHook requires Windows x64.");

            RuntimeHelpers.RunClassConstructor(typeof(WwiseWeaponCompanion).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(HeroDamageAudioObserver.AudioPackage).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(EntityView).TypeHandle);

            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;

            IntPtr pkgClass = Il2CppClassPointerStore<HeroDamageAudioObserver.AudioPackage>.NativeClassPtr;
            if (pkgClass == IntPtr.Zero || !IL2CPP.il2cpp_class_is_valuetype(pkgClass))
                throw new InvalidOperationException("HeroDamageAudioObserver.AudioPackage IL2CPP valuetype metadata unavailable.");

            uint align = 0;
            int pkgSize = IL2CPP.il2cpp_class_value_size(pkgClass, ref align);
            FieldInfo defFieldInfo = typeof(HeroDamageAudioObserver.AudioPackage).GetField("NativeFieldInfoPtr_DefenderView", flags);
            if (defFieldInfo?.GetValue(null) is not IntPtr defFieldPtr || defFieldPtr == IntPtr.Zero)
                throw new MissingFieldException(typeof(HeroDamageAudioObserver.AudioPackage).FullName, "NativeFieldInfoPtr_DefenderView");

            int defOffset = checked((int)IL2CPP.il2cpp_field_get_offset(defFieldPtr)) - 2 * IntPtr.Size;
            if (pkgSize < 0x40 || pkgSize > 0x200 || defOffset < 0 || defOffset + IntPtr.Size > pkgSize || (defOffset % IntPtr.Size) != 0)
            {
                throw new InvalidOperationException(
                    "AudioPackage.DefenderView native layout mismatch (size=" + pkgSize + " defOff=" + defOffset + ").");
            }

            FieldInfo hostFieldInfo = typeof(EntityView).GetField("NativeFieldInfoPtr_PrimarySoundHost", flags);
            if (hostFieldInfo?.GetValue(null) is not IntPtr hostFieldPtr || hostFieldPtr == IntPtr.Zero)
                throw new MissingFieldException(typeof(EntityView).FullName, "NativeFieldInfoPtr_PrimarySoundHost");

            int hostOffset = checked((int)IL2CPP.il2cpp_field_get_offset(hostFieldPtr));
            if (hostOffset < 2 * IntPtr.Size || hostOffset > 0x400 || (hostOffset % IntPtr.Size) != 0)
            {
                throw new InvalidOperationException(
                    "EntityView.PrimarySoundHost native offset invalid (off=0x" + hostOffset.ToString("X") + ").");
            }

            FieldInfo methodField = typeof(WwiseWeaponCompanion).GetField(
                "NativeMethodInfoPtr_OnWeaponStrikeConnected_Public_Void_AudioPackage_0",
                flags);
            if (methodField?.GetValue(null) is not IntPtr methodInfoPtr || methodInfoPtr == IntPtr.Zero)
                throw new MissingFieldException(typeof(WwiseWeaponCompanion).FullName, "NativeMethodInfoPtr_OnWeaponStrikeConnected_Public_Void_AudioPackage_0");

            IntPtr nativeTarget = Marshal.ReadIntPtr(methodInfoPtr);
            if (nativeTarget == IntPtr.Zero)
                throw new InvalidOperationException("WwiseWeaponCompanion.OnWeaponStrikeConnected native target pointer resolved to zero.");

            _audioPackageDefenderViewOffset = defOffset;
            _entityViewPrimarySoundHostOffset = hostOffset;

            var hook = new NativeHook<OnWeaponStrikeConnectedNative>(
                nativeTarget,
                Marshal.GetFunctionPointerForDelegate(OnWeaponStrikeConnectedDetour));
            Volatile.Write(ref _onWeaponStrikeConnectedHook, hook);
            try
            {
                hook.Attach();
            }
            catch
            {
                Volatile.Write(ref _onWeaponStrikeConnectedHook, null);
                _audioPackageDefenderViewOffset = -1;
                _entityViewPrimarySoundHostOffset = -1;
                throw;
            }
        }

        private static unsafe void DetourOnWeaponStrikeConnected(IntPtr companion, byte* audioPackage, IntPtr methodInfo)
        {
            var hook = Volatile.Read(ref _onWeaponStrikeConnectedHook);
            if (hook == null)
                return;

            IntPtr bossPtr = _repairedBossViewPtr;
            int defOff = _audioPackageDefenderViewOffset;
            int hostOff = _entityViewPrimarySoundHostOffset;

            if (audioPackage != null && bossPtr != IntPtr.Zero && defOff >= 0 && hostOff > 0)
            {
                IntPtr defenderPtr = *(IntPtr*)(audioPackage + defOff);
                if (defenderPtr == bossPtr)
                {
                    IntPtr hostSlot = IntPtr.Zero;
                    bool borrowed = false;
                    try
                    {
                        var host = _attachedBossSoundHost;
                        if (WingedMotherConfig.Current.Enabled &&
                            IsAlive(host) &&
                            host.IsActive &&
                            IsAlive(_attachedBossSoundHostGo))
                        {
                            hostSlot = IntPtr.Add(defenderPtr, hostOff);
                            if (*(IntPtr*)hostSlot == IntPtr.Zero)
                            {
                                IL2CPP.il2cpp_gc_wbarrier_set_field(defenderPtr, hostSlot, host.Pointer);
                                borrowed = true;
                                if (!_bossHitAudioRoutedLogged)
                                {
                                    _bossHitAudioRoutedLogged = true;
                                    WingedMotherLog.Diag("MOD_COMPLETION",
                                        "BOSS_HIT_AUDIO_ROUTED scopedBorrow=true hostId=" + (host.Id != 0UL ? host.Id : host.GameObject));
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        if (!_hitAudioErrorLogged)
                        {
                            _hitAudioErrorLogged = true;
                            WingedMotherLog.Warn("[views] DetourOnWeaponStrikeConnected borrow error (fail-open): " + ex.GetType().Name + ": " + ex.Message);
                        }
                    }

                    if (borrowed)
                    {
                        try
                        {
                            hook.Trampoline(companion, audioPackage, methodInfo);
                        }
                        finally
                        {
                            IL2CPP.il2cpp_gc_wbarrier_set_field(defenderPtr, hostSlot, IntPtr.Zero);
                        }
                        return;
                    }
                }
            }

            hook.Trampoline(companion, audioPackage, methodInfo);
        }

        internal static CharacterView TryGetActiveBossView(out ulong bossRaw)
        {
            bossRaw = _activeBossRaw;
            var view = _activeBossView;
            if (bossRaw == 0UL || !IsAlive(view))
            {
                bossRaw = 0UL;
                return null;
            }
            return view;
        }

        internal static SoundHost TryGetPrivateBossSoundHost(CharacterView bossView)
        {
            if (!IsAlive(_attachedBossSoundHost) || !IsAlive(_attachedBossSoundHostGo))
                return null;
            if (bossView != null && bossView.Pointer != IntPtr.Zero &&
                _repairedBossViewPtr != IntPtr.Zero &&
                bossView.Pointer != _repairedBossViewPtr)
                return null;
            return _attachedBossSoundHost;
        }

        internal static void Pump()
        {
            if (_unityMainThreadId == 0)
                _unityMainThreadId = Environment.CurrentManagedThreadId;

            if (_pendingUnityReset)
            {
                _pendingUnityReset = false;
                CleanupUnityStateOnMainThread();
            }

            IntPtr? live;
            try
            {
                live = Releases.LiveStorage();
                if (live.HasValue && live.Value == IntPtr.Zero)
                {
                    bool hasActiveRealmState =
                        WingedMotherAssets.ActiveStoragePtr != 0L ||
                        _boundStoragePtr != 0L ||
                        _frenzyBoundStoragePtr != 0L ||
                        _pincerGrabRows != null ||
                        _frenzyProjectileRows != null ||
                        _parasiteSourceReady ||
                        ParasiteLeases.Count > 0 ||
                        _activeBossRaw != 0UL ||
                        _repairedBossViewPtr != IntPtr.Zero ||
                        IsAlive(_attachedBossSoundHostGo) ||
                        IsAlive(_disabledBossMoveSoundsHandler) ||
                        HiddenBossDebugRenderers.Count > 0 ||
                        PumpBreaker.IsTripped ||
                        HookBreaker.IsTripped;
                    if (hasActiveRealmState)
                        WingedMotherMod.OnSessionReset();
                    return;
                }
            }
            catch (Exception)
            {
                return;
            }

            if (PumpBreaker.IsTripped) return;

            try
            {
                Releases.Drain();

                if (!WingedMotherConfig.Current.Enabled)
                {
                    if (_pincerGrabRows != null ||
                        _frenzyProjectileRows != null ||
                        ParasiteLeases.Count > 0 ||
                        _activeBossRaw != 0UL ||
                        _repairedBossViewPtr != IntPtr.Zero ||
                        IsAlive(_attachedBossSoundHostGo) ||
                        IsAlive(_disabledBossMoveSoundsHandler) ||
                        HiddenBossDebugRenderers.Count > 0)
                        CleanupUnityStateOnMainThread();
                    return;
                }

                if (!live.HasValue)
                    return;

                if (_activeBossRaw != 0UL)
                    PublishAbdomenSpawnPosition();

                long liveStoragePtr = live.Value.ToInt64();
                long storagePtr = WingedMotherAssets.ActiveStoragePtr;
                var resolver = Il2CppMoon.Forsaken.Core.AssetCtx;
                IntPtr resolverPtr = resolver != null ? resolver.Pointer : IntPtr.Zero;

                bool ctxChanged = (_boundCtxPtr != IntPtr.Zero && _boundCtxPtr != resolverPtr) ||
                                  (_frenzyBoundCtxPtr != IntPtr.Zero && _frenzyBoundCtxPtr != resolverPtr);
                bool storageChanged = (_boundStoragePtr != 0L && (_boundStoragePtr != storagePtr || _boundStoragePtr != liveStoragePtr)) ||
                                      (_frenzyBoundStoragePtr != 0L && (_frenzyBoundStoragePtr != storagePtr || _frenzyBoundStoragePtr != liveStoragePtr));
                if (ctxChanged || storageChanged)
                {
                    RetirePincerGrabView("context-or-session-changed");
                    RetireFrenzyProjectileView("context-or-session-changed");
                    Releases.Drain();
                }

                if (_parasiteSourceCtxPtr != IntPtr.Zero && _parasiteSourceCtxPtr != resolverPtr)
                    ClearParasiteSourceCache();

                if (storagePtr == 0L || storagePtr != liveStoragePtr || resolver == null || resolverPtr == IntPtr.Zero)
                    return;

                bool wantParasite = WingedMotherConfig.Current.EnableParasiteAvatarSwap;
                bool wantPincer = WingedMotherConfig.Current.EnablePincerGrabFix;
                bool wantFrenzy = WingedMotherConfig.Current.EnableFrenzyProjectileFix;
                bool parasiteDone = !wantParasite || _parasiteSourceFailed ||
                                    (_parasiteSourceReady && IsAlive(_parasiteAvatarSource));
                bool pincerDone = !wantPincer || _pincerGrabBindFailed ||
                                  (_pincerGrabViewBound && _boundStoragePtr == storagePtr && _boundCtxPtr == resolverPtr);
                bool frenzyDone = !wantFrenzy || _frenzyProjectileBindFailed ||
                                  (_frenzyProjectileViewBound && _frenzyBoundStoragePtr == storagePtr && _frenzyBoundCtxPtr == resolverPtr);
                if (parasiteDone && pincerDone && frenzyDone)
                    return;

                var ctx = resolver.TryCast<RuntimeAssetResolutionContext>();
                if (ctx == null || ctx.Pointer == IntPtr.Zero || ctx.m_assetByGuid == null || ctx.m_loadedWrappers == null)
                    return;

                if (wantParasite && !parasiteDone)
                    EnsureParasiteAvatarSource(ctx);

                if (wantPincer && !pincerDone)
                    EnsurePincerGrabView(ctx, storagePtr);

                if (wantFrenzy && !frenzyDone)
                    EnsureFrenzyProjectileView(ctx, storagePtr);
            }
            catch (Exception e)
            {
                PumpBreaker.Record("pump", e);
            }
        }

        internal static void ResetSession()
        {
            ulong prevBossRaw = _activeBossRaw;
            if (prevBossRaw != 0UL)
                WingedMotherSimulation.ReportAbdomenSpawnWorldPos(prevBossRaw, 0f, 0f, 0f, false);

            HookBreaker.Reset();
            PumpBreaker.Reset();

            if (_unityMainThreadId != 0 && Environment.CurrentManagedThreadId == _unityMainThreadId)
            {
                _pendingUnityReset = false;
                CleanupUnityStateOnMainThread();
            }
            else
            {
                _pendingUnityReset = true;
            }
        }

        private static void CleanupUnityStateOnMainThread()
        {
            try
            {
                ReleaseAllParasiteLeases();
                ClearActiveBossView(notifySimulation: true, releaseRepairs: true);
                if (_repairedBossViewPtr != IntPtr.Zero ||
                    IsAlive(_attachedBossSoundHostGo) ||
                    IsAlive(_disabledBossMoveSoundsHandler) ||
                    HiddenBossDebugRenderers.Count > 0 ||
                    _injectedFrenzyActionMap)
                {
                    ReleaseBossViewRepairs(_repairedBossView);
                }
                RetirePincerGrabView("session-reset");
                RetireFrenzyProjectileView("session-reset");
                Releases.Finish();
                ClearParasiteSourceCache();
                _frenzyRemapLogged = false;
                _bossHitAudioRoutedLogged = false;
                _hitAudioErrorLogged = false;
                _parasiteSwapLogCount = 0;
                _parasiteLocomotionLogCount = 0;
                _parasiteRigMissingLogged = false;
                _parasiteLocomotionUnavailableLogged = false;
            }
            catch (Exception e)
            {
                WingedMotherLog.Error("[views] cleanup failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // ---- Harmony Hooks ----------------------------------------------------------------------

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeGetActionView(EntityView __instance, ref ActionData __0)
        {
            if (HookBreaker.IsTripped || __0 == null || !WingedMotherConfig.Current.Enabled ||
                !WingedMotherConfig.Current.EnableFrenzyProjectileFix)
                return;

            try
            {
                if (__0.Guid.Value != WingedMotherCatalog.PrivateFrenzyProjectileActionGuid)
                    return;

                var shipped = WingedMotherAssets.GetShippedFrenzyProjectileAction();
                if (shipped != null && shipped.Pointer != IntPtr.Zero)
                {
                    __0 = shipped;
                    if (!_frenzyRemapLogged)
                    {
                        _frenzyRemapLogged = true;
                        WingedMotherLog.Diag("NATIVE_BUG_FIX",
                            "FRENZY_VIEW_BOUND privateGuid=0x" + WingedMotherCatalog.PrivateFrenzyProjectileActionGuid.ToString("X") +
                            " -> shippedGuid=" + WingedMotherCatalog.FrenzyProjectileAction);
                    }
                }
            }
            catch (Exception e)
            {
                HookBreaker.Record("BeforeGetActionView", e);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeOnBoundToEntity(CharacterView __instance, Frame __0, EntityRef __1)
        {
            if (__instance == null || __instance.Pointer == IntPtr.Zero)
                return;

            try
            {
                // Always release any prior parasite lease / boss view even if HookBreaker tripped (P32-I2-MEDIUM-1).
                if (ParasiteLeases.ContainsKey(__instance.Pointer))
                    ReleaseParasiteLease(__instance);

                if (_repairedBossViewPtr == __instance.Pointer &&
                    (__1.Raw == 0UL || !WingedMotherSimulation.IsActiveOrCorpseWingedMotherBoss(__1)))
                {
                    ReleaseBossViewRepairs(__instance);
                }

                if (_activeBossView != null && _activeBossView.Pointer == __instance.Pointer && _activeBossRaw != __1.Raw)
                    ClearActiveBossView(notifySimulation: true, releaseRepairs: false);

                if (HookBreaker.IsTripped || __1.Raw == 0UL || !WingedMotherConfig.Current.Enabled)
                    return;

                if (WingedMotherSimulation.IsActiveOrCorpseWingedMotherBoss(__1))
                {
                    EnsureBossViewRepairs(__instance);
                    return;
                }

                if (WingedMotherConfig.Current.EnableParasiteAvatarSwap &&
                    WingedMotherSimulation.IsTrackedParasite(__0, __1))
                {
                    TryApplyParasiteAvatarSwap(__instance, __1.Raw);
                }
            }
            catch (Exception e)
            {
                if (!HookBreaker.IsTripped)
                    HookBreaker.Record("BeforeOnBoundToEntity", e);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterOnBoundToEntity(CharacterView __instance, Frame __0, EntityRef __1)
        {
            if (HookBreaker.IsTripped || __instance == null || __instance.Pointer == IntPtr.Zero ||
                __1.Raw == 0UL || !WingedMotherConfig.Current.Enabled)
                return;

            try
            {
                if (!WingedMotherSimulation.IsActiveWingedMotherBoss(__1))
                    return;

                _activeBossView = __instance;
                _activeBossRaw = __1.Raw;
                EnsureBossViewRepairs(__instance);
                _activeBossAbdomenSpawn = FindAbdomenSpawnTransform(__instance);
                PublishAbdomenSpawnPosition();

                WingedMotherLog.Diag("NATIVE",
                    "BOSS_VIEW_BOUND bossRaw=" + __1.Raw +
                    " viewPtr=0x" + __instance.Pointer.ToInt64().ToString("X") +
                    " spawnLocation2=" + IsAlive(_activeBossAbdomenSpawn).ToString().ToLowerInvariant());
            }
            catch (Exception e)
            {
                HookBreaker.Record("AfterOnBoundToEntity", e);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeOnUnboundFromEntity(CharacterView __instance)
        {
            // CRITICAL (P36 Track 1): CharacterView.OnUnboundFromEntity does NOT hide or pool a dead NPC view;
            // dead corpses stay active & visible on the ground (with m_viewEffects/CharacterReactiveForces ticking)
            // until CharacterView.CanViewBeDestroyed returns true and OnReturnedToPool runs.
            // Never release ParasiteAvatarLease or BossViewRepairs here — only stop publishing boss abdomen coords.
            if (__instance == null || __instance.Pointer == IntPtr.Zero)
                return;

            if (_activeBossView == null)
                return;

            try
            {
                if (_activeBossView.Pointer == __instance.Pointer)
                    ClearActiveBossView(notifySimulation: true, releaseRepairs: false);
            }
            catch (Exception e)
            {
                if (!HookBreaker.IsTripped)
                    HookBreaker.Record("BeforeOnUnboundFromEntity", e);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeOnReturnedToPool(CharacterView __instance)
        {
            SafeReleaseView(__instance, "BeforeOnReturnedToPool");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeEntityViewOnDestroy(EntityView __instance)
        {
            if (__instance == null || __instance.Pointer == IntPtr.Zero)
                return;

            if (HookBreaker.IsTripped &&
                ParasiteLeases.Count == 0 &&
                _activeBossView == null &&
                _repairedBossViewPtr == IntPtr.Zero &&
                !IsAlive(_attachedBossSoundHostGo) &&
                !IsAlive(_disabledBossMoveSoundsHandler) &&
                HiddenBossDebugRenderers.Count == 0 &&
                !_injectedFrenzyActionMap)
                return;

            try
            {
                var charView = __instance.TryCast<CharacterView>();
                if (charView != null)
                    ReleaseForCharacterView(charView);
            }
            catch (Exception e)
            {
                if (!HookBreaker.IsTripped)
                    HookBreaker.Record("BeforeEntityViewOnDestroy", e);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterPairedActionViewOnBoundToEntity(PairedActionView __instance, Frame __0, EntityRef __1)
        {
            if (HookBreaker.IsTripped || !IsAlive(__instance) || !WingedMotherConfig.Current.Enabled ||
                !WingedMotherConfig.Current.EnablePincerGrabFix)
                return;

            try
            {
                var attackerView = __instance.AttackerCharacterView;
                bool isWingedMother =
                    (IsAlive(_activeBossView) && IsAlive(attackerView) && attackerView.Pointer == _activeBossView.Pointer) ||
                    (__instance.AttackerEntity.IsValid && WingedMotherSimulation.IsActiveWingedMotherBoss(__instance.AttackerEntity));
                if (!isWingedMother)
                    return;

                var attackerTimeline = __instance.AttackerTimeline;
                if (!IsAlive(attackerTimeline))
                    return;

                var markers = attackerTimeline.MarkerRecords;
                if (markers == null || markers.Pointer == IntPtr.Zero || markers.Count == 0)
                    return;

                for (int i = markers.Count - 1; i >= 0; --i)
                {
                    if (i >= markers.Count)
                    {
                        i = markers.Count - 1;
                        if (i < 0) break;
                    }

                    var marker = markers[i];
                    if (marker == null || marker.Pointer == IntPtr.Zero)
                        continue;

                    if (marker.ConstrainedTo.Id == -2)
                    {
                        var markerId = marker.m_id;
                        attackerTimeline.RemoveMarkerRecord(markerId);
                        WingedMotherLog.Diag("NATIVE_BUG_FIX",
                            "PINCER_TIMELINE_DANGLING_MARKER_REMOVED id=" + markerId.Id + " constrainedTo=-2");
                    }
                }
            }
            catch (Exception e)
            {
                HookBreaker.Record("AfterPairedActionViewOnBoundToEntity", e);
            }
        }

        private static void SafeReleaseView(CharacterView view, string stage)
        {
            if (view == null || view.Pointer == IntPtr.Zero)
                return;

            if (HookBreaker.IsTripped &&
                ParasiteLeases.Count == 0 &&
                _activeBossView == null &&
                _repairedBossViewPtr == IntPtr.Zero &&
                !IsAlive(_attachedBossSoundHostGo) &&
                !IsAlive(_disabledBossMoveSoundsHandler) &&
                HiddenBossDebugRenderers.Count == 0 &&
                !_injectedFrenzyActionMap)
                return;

            try
            {
                ReleaseForCharacterView(view);
            }
            catch (Exception e)
            {
                if (!HookBreaker.IsTripped)
                    HookBreaker.Record(stage, e);
            }
        }

        private static void ReleaseForCharacterView(CharacterView view)
        {
            if (view == null || view.Pointer == IntPtr.Zero) return;

            if (ParasiteLeases.ContainsKey(view.Pointer))
                ReleaseParasiteLease(view);

            if (_repairedBossViewPtr == view.Pointer)
                ReleaseBossViewRepairs(view);

            if (_activeBossView != null && _activeBossView.Pointer == view.Pointer)
                ClearActiveBossView(notifySimulation: true, releaseRepairs: true);
        }

        // ---- Bat Parasite Source Prefab Discovery ([RESTORED_NATIVE_ASSET]) ---------------------

        private static void EnsureParasiteAvatarSource(RuntimeAssetResolutionContext ctx, bool bypassBackoff = false)
        {
            if (_parasiteSourceReady && IsAlive(_parasiteAvatarSource))
                return;

            if (_parasiteSourceReady && !IsAlive(_parasiteAvatarSource))
                ClearParasiteSourceCache();

            if (_parasiteSourceFailed)
                return;

            long nowMs = Environment.TickCount64;
            if (!bypassBackoff && _lastParasiteSourceAttemptMs != 0L && nowMs - _lastParasiteSourceAttemptMs < SourceRetryBackoffMs)
                return;
            _lastParasiteSourceAttemptMs = nowMs;

            try
            {
                var carrierGuid = MakeGuid(WingedMotherCatalog.WormSpitAttackCarrier);
                if (!ctx.TryFindWrapperImpl(carrierGuid, out var spitBase, true) || spitBase == null)
                {
                    ++_parasiteSourceWaitCount;
                    if (!_parasiteSourceWaitLogged)
                    {
                        _parasiteSourceWaitLogged = true;
                        WingedMotherLog.Diag("RESTORED_NATIVE_ASSET",
                            "PARASITE_AVATAR_SOURCE_WAITING carrierGuid=" + WingedMotherCatalog.WormSpitAttackCarrier);
                    }
                    else if (_parasiteSourceWaitCount >= MaxParasiteSourceWaitAttempts && !_parasiteSourceUnavailableLogged)
                    {
                        _parasiteSourceUnavailableLogged = true;
                        WingedMotherLog.Warn("[RESTORED_NATIVE_ASSET] PARASITE_AVATAR_SOURCE_UNAVAILABLE carrierGuid=" +
                            WingedMotherCatalog.WormSpitAttackCarrier + " (parasites keep donor worm rig)");
                    }
                    return;
                }

                var spitAsset = spitBase.TryCast<RangedAttackDataAsset>();
                var sourceView = IsAlive(spitAsset) ? spitAsset.View : null;
                var rootGo = IsAlive(sourceView) && IsAlive(sourceView.transform) && IsAlive(sourceView.transform.root)
                    ? sourceView.transform.root.gameObject
                    : null;

                if (!IsAlive(rootGo) || !string.Equals(rootGo.name, ParasiteSourcePrefabName, StringComparison.Ordinal))
                {
                    _parasiteSourceFailed = true;
                    WingedMotherLog.Warn("[RESTORED_NATIVE_ASSET] PARASITE_AVATAR_SOURCE_MISMATCH root=" +
                        (IsAlive(rootGo) ? rootGo.name : "null") + " expected=" + ParasiteSourcePrefabName);
                    return;
                }

                var avatarTf = rootGo.transform.Find(ParasiteAvatarChildName);
                var avatarGo = IsAlive(avatarTf) ? avatarTf.gameObject : null;
                if (!IsAlive(avatarGo))
                {
                    _parasiteSourceFailed = true;
                    WingedMotherLog.Warn("[RESTORED_NATIVE_ASSET] PARASITE_AVATAR_CHILD_MISSING child=" + ParasiteAvatarChildName);
                    return;
                }

                _parasiteAvatarSource = avatarGo;
                _sourceParasiteMovementAnim = ResolveGroundMovementAnimation(rootGo.transform);
                _parasiteSourceCtxPtr = ctx.Pointer;
                _parasiteSourceReady = true;
                WingedMotherLog.Diag("RESTORED_NATIVE_ASSET",
                    "PARASITE_AVATAR_SOURCE_READY prefab=" + rootGo.name +
                    " child=" + avatarGo.name +
                    " locomotionBlendSpace=" + (IsAlive(_sourceParasiteMovementAnim) ? _sourceParasiteMovementAnim.name : "none") +
                    " carrierGuid=" + WingedMotherCatalog.WormSpitAttackCarrier);
            }
            catch (Exception e)
            {
                _parasiteSourceFailed = true;
                WingedMotherLog.Warn("[RESTORED_NATIVE_ASSET] PARASITE_AVATAR_SOURCE_ERROR: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static MoonAnimation ResolveGroundMovementAnimation(Transform prefabRoot)
        {
            if (!IsAlive(prefabRoot)) return null;
            var gmTf = prefabRoot.Find(ParasiteGroundMovementPath);
            if (!IsAlive(gmTf)) return null;
            var gm = gmTf.GetComponent(GetCachedIl2CppType<CharacterGroundMovementActionView>(ref _typeGroundMovement))
                ?.TryCast<CharacterGroundMovementActionView>();
            if (!IsAlive(gm)) return null;
            var anim = gm.MovementAnimation;
            return IsAlive(anim) ? anim : null;
        }

        private static void ClearParasiteSourceCache()
        {
            // Never destroy _parasiteAvatarSource or _sourceParasiteMovementAnim;
            // both are read-only Addressables assets owned by the game.
            _parasiteAvatarSource = null;
            _sourceParasiteMovementAnim = null;
            _parasiteSourceCtxPtr = IntPtr.Zero;
            _parasiteSourceReady = false;
            _parasiteSourceFailed = false;
            _parasiteSourceWaitLogged = false;
            _parasiteSourceUnavailableLogged = false;
            _parasiteLocomotionUnavailableLogged = false;
            _parasiteSourceWaitCount = 0;
            _lastParasiteSourceAttemptMs = 0L;
        }

        // ---- Bat Parasite Per-View Avatar Lease Swap --------------------------------------------

        private static void TryApplyParasiteAvatarSwap(CharacterView view, ulong entityRaw)
        {
            if (!_parasiteSourceReady || !IsAlive(_parasiteAvatarSource))
            {
                var ctx = Il2CppMoon.Forsaken.Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
                if (ctx != null && ctx.Pointer != IntPtr.Zero)
                    EnsureParasiteAvatarSource(ctx, bypassBackoff: true);
            }

            if (!_parasiteSourceReady || !IsAlive(_parasiteAvatarSource))
            {
                if (!_parasiteSourceUnavailableLogged)
                {
                    _parasiteSourceUnavailableLogged = true;
                    WingedMotherLog.Warn("[RESTORED_NATIVE_ASSET] PARASITE_AVATAR_SWAP_SKIPPED sourceNotReady=true entity=" + entityRaw);
                }
                return;
            }

            var origAvatar = view.CharacterAvatarView;
            if (!IsAlive(origAvatar))
            {
                LogRigMissingOnce("origAvatar-null", entityRaw);
                return;
            }

            // CRITICAL: Keep plaguedBoomerWormAvatar ACTIVE because PrimarySoundHost is attached to it.
            // Hide ONLY the child rig GameObject (plaguedBoomerWormRig).
            var origRig = ResolveDonorRigObject(origAvatar);
            if (!IsAlive(origRig) || origRig.Pointer == origAvatar.gameObject.Pointer)
            {
                LogRigMissingOnce("origRig-missing-or-root", entityRaw);
                return;
            }

            GameObject clonedGo = null;
            bool rigHidden = false;
            bool origRigWasActive = origRig.activeSelf;
            bool avatarSwapped = false;
            CharacterGroundMovementActionView donorGroundMove = null;
            MoonAnimation origMovementAnim = null;
            bool locomotionSwapped = false;
            float origStatsVerticalOffset = view.StatsViewVerticalOffset;
            bool statsOffsetSwapped = false;
            Transform origTargetLockTransform = null;
            Transform[] origTargetLockIndicatorTransforms = null;
            bool targetLockSwapped = false;
            Transform origCameraTargetTf = null;
            Vector3 origCameraTargetLocalPos = default;
            bool cameraTargetSwapped = false;
            RagdollCharacterDeathView ragdoll = null;
            MoonAnimator origRagdollAnimator = null;
            Transform origRagdollPelvis = null;
            Collider origRagdollChest = null;
            bool ragdollRebound = false;
            MovementSoundsHandler moveSounds = null;
            bool origMoveSoundsIsScreaming = false;
            bool moveSoundsGuarded = false;

            try
            {
                var clonedObj = UnityObject.Instantiate((UnityObject)_parasiteAvatarSource);
                clonedGo = clonedObj?.TryCast<GameObject>();
                if (!IsAlive(clonedGo))
                    throw new InvalidOperationException("batParasiteAvatar Instantiate returned null");

                clonedGo.SetActive(false);
                clonedGo.name = ClonedParasiteAvatarName;
                clonedGo.hideFlags = HideFlags.DontSave;

                DisableSoundHostsInHierarchy(clonedGo.transform);

                // Moon's Unity build only exports the 3-arg Transform.SetParent overload;
                // the 2-arg overload is an unstripped NotSupportedException stub.
                clonedGo.transform.SetParent(view.transform, false, false);
                clonedGo.transform.localPosition = Vector3.zero;
                clonedGo.transform.localRotation = Quaternion.identity;
                clonedGo.transform.localScale = Vector3.one;

                clonedGo.SetActive(true);

                var batAvatar = clonedGo.GetComponent(GetCachedIl2CppType<CharacterViewAvatar>(ref _typeCharacterAvatar))
                    ?.TryCast<CharacterViewAvatar>();
                if (!IsAlive(batAvatar))
                    throw new InvalidOperationException("cloned batParasiteAvatar missing CharacterViewAvatar");

                var batAnim = batAvatar.m_animator;
                if (!IsAlive(batAnim))
                    batAnim = batAvatar.Animator;
                if (!IsAlive(batAnim))
                    batAnim = FindComponentInHierarchy<MoonAnimator>(clonedGo.transform, GetCachedIl2CppType<MoonAnimator>(ref _typeMoonAnimator));
                if (!IsAlive(batAnim))
                    throw new InvalidOperationException("cloned batParasiteAvatar missing MoonAnimator");

                batAnim.AssureInitialized();
                batAvatar.CacheEntityView(view);

                origRig.SetActive(false);
                rigHidden = true;

                view.CharacterAvatarView = batAvatar;
                avatarSwapped = true;
                RebindCharacterReactiveForces(view, IsAlive(batAvatar.Pelvis) ? batAvatar.Pelvis : view.transform);

                // Restore native Bat Parasite locomotion blendspace (movementBlendSpaceBatParasiteAlt:
                // idleAlt + batParasiteWalkAlt animating all 24 bat wing/fang/jaw bones).
                if (IsAlive(_sourceParasiteMovementAnim))
                {
                    donorGroundMove = view.GroundMovementView;
                    if (!IsAlive(donorGroundMove))
                    {
                        var gmTf = view.transform.Find(ParasiteGroundMovementPath);
                        donorGroundMove = IsAlive(gmTf)
                            ? gmTf.GetComponent(GetCachedIl2CppType<CharacterGroundMovementActionView>(ref _typeGroundMovement))
                                ?.TryCast<CharacterGroundMovementActionView>()
                            : null;
                    }

                    if (IsAlive(donorGroundMove))
                    {
                        origMovementAnim = donorGroundMove.MovementAnimation;
                        donorGroundMove.MovementAnimation = _sourceParasiteMovementAnim;
                        donorGroundMove.m_activeMovementAnimation = null;
                        locomotionSwapped = true;

                        if (_parasiteLocomotionLogCount == 0 ||
                            (WingedMotherConfig.Current.VerboseDiagnostics && _parasiteLocomotionLogCount < MaxVerboseSwapLogs))
                        {
                            ++_parasiteLocomotionLogCount;
                            WingedMotherLog.Diag("RESTORED_NATIVE_ASSET",
                                "PARASITE_LOCOMOTION_BOUND entity=" + entityRaw +
                                " blendSpace=" + _sourceParasiteMovementAnim.name +
                                " orig=" + (IsAlive(origMovementAnim) ? origMovementAnim.name : "null"));
                        }
                    }
                    else if (!_parasiteLocomotionUnavailableLogged)
                    {
                        _parasiteLocomotionUnavailableLogged = true;
                        WingedMotherLog.Warn("[RESTORED_NATIVE_ASSET] PARASITE_LOCOMOTION_SKIPPED reason=donor-groundMovement-missing entity=" + entityRaw);
                    }
                }
                else if (!_parasiteLocomotionUnavailableLogged)
                {
                    _parasiteLocomotionUnavailableLogged = true;
                    WingedMotherLog.Warn("[RESTORED_NATIVE_ASSET] PARASITE_LOCOMOTION_SKIPPED reason=source-blendspace-null entity=" + entityRaw);
                }

                ClearActionAnimationPlayerCaches(view.transform);
                RefreshCharacterViewEffectsRenderers(view);

                // Align overhead HP bar, lock-on indicator bone, and camera target height to
                // native wormBatParasiteViewVariant anchors (1.5m / root_JNT / y=0.77m).
                view.StatsViewVerticalOffset = NativeParasiteStatsVerticalOffset;
                statsOffsetSwapped = true;

                var batLockTarget = IsAlive(batAvatar.Root) ? batAvatar.Root : batAvatar.Pelvis;
                if (IsAlive(batLockTarget))
                {
                    origTargetLockTransform = view.TargetLockIndicatorTransform;
                    view.TargetLockIndicatorTransform = batLockTarget;
                    targetLockSwapped = true;

                    var indicators = view.TargetLockIndicators;
                    if (indicators != null && indicators.Pointer != IntPtr.Zero && indicators.Length > 0 &&
                        EnsureTargetLockIndicatorAbi(indicators))
                    {
                        var saved = new Transform[indicators.Length];
                        for (int i = 0; i < indicators.Length; ++i)
                        {
                            var entry = indicators[i];
                            if (entry != null && entry.Pointer != IntPtr.Zero)
                                saved[i] = entry.Transform;
                        }
                        origTargetLockIndicatorTransforms = saved;

                        for (int i = 0; i < indicators.Length; ++i)
                            TrySetTargetLockIndicatorTransform(indicators, i, batLockTarget);
                    }
                }

                var camTarget = view.CameraTarget;
                if (IsAlive(camTarget) && IsAlive(camTarget.transform))
                {
                    origCameraTargetTf = camTarget.transform;
                    origCameraTargetLocalPos = origCameraTargetTf.localPosition;
                    origCameraTargetTf.localPosition = new Vector3(
                        origCameraTargetLocalPos.x,
                        NativeParasiteCameraTargetY,
                        origCameraTargetLocalPos.z);
                    cameraTargetSwapped = true;
                }

                var ragdollTf = view.transform.Find(RagdollDeathViewPath);
                if (IsAlive(ragdollTf))
                {
                    ragdoll = ragdollTf.GetComponent(GetCachedIl2CppType<RagdollCharacterDeathView>(ref _typeRagdollDeath))
                        ?.TryCast<RagdollCharacterDeathView>();
                    if (IsAlive(ragdoll))
                    {
                        origRagdollAnimator = ragdoll.Animator;
                        origRagdollPelvis = ragdoll.Pelvis;
                        origRagdollChest = ragdoll.ChestCollider;
                        ragdollRebound = true;

                        // Never null ragdoll.m_controller (only allocated in .ctor); Reset() + Init() rebinds cleanly.
                        if (ragdoll.m_controller != null && ragdoll.m_controller.Pointer != IntPtr.Zero)
                            ragdoll.Reset();

                        ragdoll.Animator = batAnim;
                        var batPelvis = batAvatar.Pelvis;
                        ragdoll.Pelvis = IsAlive(batPelvis) ? batPelvis : null;
                        var colliderType = GetCachedIl2CppType<Collider>(ref _typeCollider);
                        var batChest = IsAlive(batPelvis)
                            ? FindComponentInHierarchy<Collider>(batPelvis, colliderType)
                            : FindComponentInHierarchy<Collider>(clonedGo.transform, colliderType);
                        if (!IsAlive(batChest) && IsAlive(batPelvis))
                            batChest = FindComponentInHierarchy<Collider>(clonedGo.transform, colliderType);
                        ragdoll.ChestCollider = IsAlive(batChest) ? batChest : null;

                        if (ragdoll.m_controller != null && ragdoll.m_controller.Pointer != IntPtr.Zero)
                            ragdoll.Init();
                    }
                }

                // Ruling 2 (Cold-Auditor guard): PrivateParasiteEntityDataGuid has KillFallHeight=0 so a 4m
                // scream_summon drop fails MovementSoundsHandler's downward raycast unconditionally. Suppress
                // DeathFall scream while leased (restored on release) without touching normal parasite audio.
                moveSounds = view.CharacterMovementSoundsHandler;
                if (!IsAlive(moveSounds))
                {
                    var mshType = GetCachedIl2CppType<MovementSoundsHandler>(ref _typeMovementSoundsHandler);
                    if (mshType != null && mshType.Pointer != IntPtr.Zero)
                        moveSounds = view.GetComponent(mshType)?.TryCast<MovementSoundsHandler>();
                }
                if (IsAlive(moveSounds))
                {
                    origMoveSoundsIsScreaming = moveSounds.m_isScreaming;
                    moveSounds.m_isScreaming = true;
                    moveSoundsGuarded = true;
                }

                ParasiteLeases[view.Pointer] = new ParasiteAvatarLease
                {
                    View = view,
                    OrigAvatar = origAvatar,
                    OrigRig = origRig,
                    OrigRigWasActive = origRigWasActive,
                    ClonedAvatarGo = clonedGo,
                    OrigGroundMoveView = locomotionSwapped ? donorGroundMove : null,
                    OrigMovementAnim = origMovementAnim,
                    OrigStatsVerticalOffset = origStatsVerticalOffset,
                    OrigTargetLockTransform = origTargetLockTransform,
                    OrigTargetLockIndicatorTransforms = origTargetLockIndicatorTransforms,
                    TargetLockSwapped = targetLockSwapped,
                    OrigCameraTargetTf = cameraTargetSwapped ? origCameraTargetTf : null,
                    OrigCameraTargetLocalPos = origCameraTargetLocalPos,
                    Ragdoll = ragdollRebound ? ragdoll : null,
                    OrigRagdollAnimator = origRagdollAnimator,
                    OrigRagdollPelvis = origRagdollPelvis,
                    OrigRagdollChest = origRagdollChest,
                    MoveSoundsHandler = moveSoundsGuarded ? moveSounds : null,
                    OrigMoveSoundsIsScreaming = origMoveSoundsIsScreaming,
                };

                if (_parasiteSwapLogCount == 0 ||
                    (WingedMotherConfig.Current.VerboseDiagnostics && _parasiteSwapLogCount < MaxVerboseSwapLogs))
                {
                    ++_parasiteSwapLogCount;
                    WingedMotherLog.Diag("RESTORED_NATIVE_ASSET",
                        "PARASITE_AVATAR_SWAPPED entity=" + entityRaw +
                        " viewPtr=0x" + view.Pointer.ToInt64().ToString("X") +
                        " soundHostPreserved=" + IsAlive(view.PrimarySoundHost).ToString().ToLowerInvariant() +
                        " locomotionBound=" + locomotionSwapped.ToString().ToLowerInvariant() +
                        " statsOffset=1.5 camY=" + (cameraTargetSwapped ? "0.77" : "orig") +
                        " lockBoneRebound=" + targetLockSwapped.ToString().ToLowerInvariant() +
                        " lockIndicators=" + (origTargetLockIndicatorTransforms != null ? origTargetLockIndicatorTransforms.Length : 0) +
                        " ragdollRebound=" + ragdollRebound.ToString().ToLowerInvariant());
                }
            }
            catch (Exception e)
            {
                try
                {
                    if (cameraTargetSwapped && IsAlive(origCameraTargetTf))
                        origCameraTargetTf.localPosition = origCameraTargetLocalPos;
                    if (origTargetLockIndicatorTransforms != null)
                        RestoreTargetLockIndicators(view, origTargetLockIndicatorTransforms);
                    if (targetLockSwapped && IsAlive(view))
                        view.TargetLockIndicatorTransform = origTargetLockTransform;
                    if (statsOffsetSwapped && IsAlive(view))
                        view.StatsViewVerticalOffset = origStatsVerticalOffset;
                    if (locomotionSwapped && IsAlive(donorGroundMove))
                    {
                        donorGroundMove.MovementAnimation = origMovementAnim;
                        donorGroundMove.m_activeMovementAnimation = null;
                    }
                    if (IsAlive(clonedGo))
                    {
                        clonedGo.SetActive(false);
                        if (IsAlive(clonedGo.transform))
                            clonedGo.transform.SetParent(null, false, false);
                    }
                    if (rigHidden && IsAlive(origRig))
                        origRig.SetActive(origRigWasActive);
                    if (avatarSwapped && IsAlive(view) && IsAlive(origAvatar))
                    {
                        view.CharacterAvatarView = origAvatar;
                        RebindCharacterReactiveForces(view, origAvatar.Pelvis);
                        ClearActionAnimationPlayerCaches(view.transform);
                        RefreshCharacterViewEffectsRenderers(view);
                    }
                    else if (IsAlive(view))
                    {
                        RebindCharacterReactiveForces(view, IsAlive(origAvatar) ? origAvatar.Pelvis : null);
                    }
                    if (moveSoundsGuarded && IsAlive(moveSounds))
                        moveSounds.m_isScreaming = origMoveSoundsIsScreaming;
                    if (ragdollRebound && IsAlive(ragdoll))
                    {
                        if (ragdoll.m_controller != null && ragdoll.m_controller.Pointer != IntPtr.Zero)
                            ragdoll.Reset();
                        ragdoll.Animator = origRagdollAnimator;
                        ragdoll.Pelvis = origRagdollPelvis;
                        ragdoll.ChestCollider = origRagdollChest;
                        if (ragdoll.m_controller != null && ragdoll.m_controller.Pointer != IntPtr.Zero)
                            ragdoll.Init();
                    }
                    if (IsAlive(clonedGo))
                        UnityObject.Destroy(clonedGo);
                }
                catch (Exception cleanupErr)
                {
                    WingedMotherLog.Error("[views] parasite swap rollback error: " + cleanupErr.GetType().Name + ": " + cleanupErr.Message);
                }

                HookBreaker.Record("TryApplyParasiteAvatarSwap", e);
            }
        }

        private static void ReleaseParasiteLease(CharacterView view)
        {
            if (view == null || view.Pointer == IntPtr.Zero) return;
            if (!ParasiteLeases.TryGetValue(view.Pointer, out var lease)) return;
            ParasiteLeases.Remove(view.Pointer);
            RestoreParasiteLease(lease);
        }

        private static void ReleaseAllParasiteLeases()
        {
            if (ParasiteLeases.Count == 0) return;
            var snapshot = new List<ParasiteAvatarLease>(ParasiteLeases.Values);
            ParasiteLeases.Clear();
            for (int i = 0; i < snapshot.Count; ++i)
                RestoreParasiteLease(snapshot[i]);
        }

        private static void RestoreParasiteLease(ParasiteAvatarLease lease)
        {
            if (lease == null) return;
            try
            {
                bool viewAlive = IsAlive(lease.View);

                if (IsAlive(lease.MoveSoundsHandler))
                    lease.MoveSoundsHandler.m_isScreaming = lease.OrigMoveSoundsIsScreaming;

                if (IsAlive(lease.OrigCameraTargetTf))
                    lease.OrigCameraTargetTf.localPosition = lease.OrigCameraTargetLocalPos;

                if (viewAlive)
                {
                    lease.View.StatsViewVerticalOffset = lease.OrigStatsVerticalOffset;
                    if (lease.OrigTargetLockIndicatorTransforms != null)
                        RestoreTargetLockIndicators(lease.View, lease.OrigTargetLockIndicatorTransforms);
                    if (lease.TargetLockSwapped)
                        lease.View.TargetLockIndicatorTransform = lease.OrigTargetLockTransform;
                }

                if (IsAlive(lease.OrigGroundMoveView))
                {
                    lease.OrigGroundMoveView.MovementAnimation = lease.OrigMovementAnim;
                    lease.OrigGroundMoveView.m_activeMovementAnimation = null;
                }

                if (IsAlive(lease.ClonedAvatarGo))
                {
                    lease.ClonedAvatarGo.SetActive(false);
                    if (IsAlive(lease.ClonedAvatarGo.transform))
                        lease.ClonedAvatarGo.transform.SetParent(null, false, false);
                }

                if (IsAlive(lease.OrigRig))
                    lease.OrigRig.SetActive(lease.OrigRigWasActive);

                if (viewAlive && IsAlive(lease.OrigAvatar))
                    lease.View.CharacterAvatarView = lease.OrigAvatar;

                // CRITICAL (P36 Track 1): Rebind/detach CharacterReactiveForces BEFORE destroying ClonedAvatarGo
                // so UpdateForces() never dereferences a destroyed batAvatar.Pelvis transform.
                if (viewAlive)
                    RebindCharacterReactiveForces(lease.View, IsAlive(lease.OrigAvatar) ? lease.OrigAvatar.Pelvis : null);

                if (IsAlive(lease.Ragdoll))
                {
                    if (lease.Ragdoll.m_controller != null && lease.Ragdoll.m_controller.Pointer != IntPtr.Zero)
                        lease.Ragdoll.Reset();
                    lease.Ragdoll.Animator = lease.OrigRagdollAnimator;
                    lease.Ragdoll.Pelvis = lease.OrigRagdollPelvis;
                    lease.Ragdoll.ChestCollider = lease.OrigRagdollChest;
                    if (viewAlive &&
                        IsAlive(lease.View.gameObject) &&
                        lease.View.gameObject.activeInHierarchy &&
                        lease.Ragdoll.m_controller != null &&
                        lease.Ragdoll.m_controller.Pointer != IntPtr.Zero)
                        lease.Ragdoll.Init();
                }

                if (viewAlive)
                {
                    ClearActionAnimationPlayerCaches(lease.View.transform);
                    RefreshCharacterViewEffectsRenderers(lease.View);
                }

                if (IsAlive(lease.ClonedAvatarGo))
                    UnityObject.Destroy(lease.ClonedAvatarGo);
            }
            catch (Exception e)
            {
                WingedMotherLog.Error("[views] restore parasite lease failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static bool EnsureTargetLockIndicatorAbi(Il2CppReferenceArray<CharacterView.TargetLockIndicator> indicators)
        {
            if (indicators == null || indicators.Pointer == IntPtr.Zero)
                return false;

            if (!_targetLockAbiResolved)
            {
                _targetLockAbiResolved = true;
                IntPtr elemClass = Il2CppClassPointerStore<CharacterView.TargetLockIndicator>.NativeClassPtr;
                if (elemClass == IntPtr.Zero)
                {
                    RuntimeHelpers.RunClassConstructor(typeof(CharacterView.TargetLockIndicator).TypeHandle);
                    elemClass = Il2CppClassPointerStore<CharacterView.TargetLockIndicator>.NativeClassPtr;
                }
                if (elemClass == IntPtr.Zero || !IL2CPP.il2cpp_class_is_valuetype(elemClass))
                {
                    WingedMotherLog.Warn("[views] TargetLockIndicator ABI mismatch: missing valuetype class");
                    return false;
                }

                uint alignment = 0;
                int valueSize = IL2CPP.il2cpp_class_value_size(elemClass, ref alignment);
                int elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(indicators.Pointer));
                IntPtr field = IL2CPP.il2cpp_class_get_field_from_name(elemClass, "Transform");
                if (field == IntPtr.Zero || valueSize <= 0 || valueSize != elementSize)
                {
                    WingedMotherLog.Warn("[views] TargetLockIndicator ABI mismatch: valueSize=" + valueSize + " elementSize=" + elementSize);
                    return false;
                }

                int fieldOff = checked((int)IL2CPP.il2cpp_field_get_offset(field)) - 2 * IntPtr.Size;
                if (fieldOff < 0 || fieldOff + IntPtr.Size > elementSize)
                {
                    WingedMotherLog.Warn("[views] TargetLockIndicator.Transform offset invalid: off=" + fieldOff + " elemSize=" + elementSize);
                    return false;
                }

                _targetLockElementSize = elementSize;
                _targetLockTransformFieldOffset = fieldOff;
                _targetLockAbiValid = true;
            }

            if (!_targetLockAbiValid)
                return false;

            int arrayElemSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(indicators.Pointer));
            return arrayElemSize == _targetLockElementSize;
        }

        private static bool TrySetTargetLockIndicatorTransform(
            Il2CppReferenceArray<CharacterView.TargetLockIndicator> indicators,
            int index,
            Transform value)
        {
            if (!EnsureTargetLockIndicatorAbi(indicators))
                return false;
            if (index < 0 || index >= indicators.Length)
                return false;

            IntPtr elemPtr = IntPtr.Add(indicators.Pointer, checked(4 * IntPtr.Size + index * _targetLockElementSize));
            IntPtr slot = IntPtr.Add(elemPtr, _targetLockTransformFieldOffset);
            IntPtr valuePtr = IsAlive(value) ? value.Pointer : IntPtr.Zero;
            IL2CPP.il2cpp_gc_wbarrier_set_field(indicators.Pointer, slot, valuePtr);
            return true;
        }

        private static void RestoreTargetLockIndicators(CharacterView view, Transform[] origTransforms)
        {
            if (!IsAlive(view) || origTransforms == null || origTransforms.Length == 0)
                return;

            var indicators = view.TargetLockIndicators;
            if (indicators == null || indicators.Pointer == IntPtr.Zero || indicators.Length != origTransforms.Length)
                return;

            for (int i = 0; i < origTransforms.Length; ++i)
                TrySetTargetLockIndicatorTransform(indicators, i, origTransforms[i]);
        }

        private static GameObject ResolveDonorRigObject(CharacterViewAvatar origAvatar)
        {
            if (!IsAlive(origAvatar)) return null;
            var rig = origAvatar.RigGameObject;
            if (IsAlive(rig) && rig.Pointer != origAvatar.gameObject.Pointer)
                return rig;

            var child = origAvatar.transform?.Find(DonorWormRigChildName);
            if (IsAlive(child) && IsAlive(child.gameObject) && child.gameObject.Pointer != origAvatar.gameObject.Pointer)
                return child.gameObject;

            return null;
        }

        private static void LogRigMissingOnce(string reason, ulong entityRaw)
        {
            if (_parasiteRigMissingLogged) return;
            _parasiteRigMissingLogged = true;
            WingedMotherLog.Warn("[RESTORED_NATIVE_ASSET] PARASITE_AVATAR_SWAP_SKIPPED reason=" + reason + " entity=" + entityRaw);
        }

        // ---- PincerGrab PairedActionView Resolver Binding ([MOD_COMPLETION]) --------------------

        private static void EnsurePincerGrabView(RuntimeAssetResolutionContext ctx, long storagePtr)
        {
            if (_pincerGrabViewBound || _pincerGrabBindFailed)
                return;

            var privateAsset = WingedMotherAssets.GetPrivatePincerGrabAsset();
            if (privateAsset == null || privateAsset.Pointer == IntPtr.Zero)
                return;

            long nowMs = Environment.TickCount64;
            if (_lastPincerGrabAttemptMs != 0L && nowMs - _lastPincerGrabAttemptMs < SourceRetryBackoffMs)
                return;
            _lastPincerGrabAttemptMs = nowMs;

            AssetBase clonedWrapper = null;
            ViewOwnership rows = null;
            try
            {
                var shippedGuid = MakeGuid(WingedMotherCatalog.PincerGrabAction);
                if (!ctx.TryFindWrapperImpl(shippedGuid, out var grabWrapperBase, true) || grabWrapperBase == null)
                {
                    if (!_pincerGrabWaitLogged)
                    {
                        _pincerGrabWaitLogged = true;
                        WingedMotherLog.Diag("MOD_COMPLETION",
                            "PINCER_GRAB_VIEW_WAITING shippedGuid=" + WingedMotherCatalog.PincerGrabAction);
                    }
                    return;
                }

                if (grabWrapperBase.AssetGuid.Value != WingedMotherCatalog.PincerGrabAction)
                    throw new InvalidOperationException("shipped pincerGrab wrapper GUID mismatch: " + grabWrapperBase.AssetGuid.Value);

                var privateGuid = MakeGuid(WingedMotherCatalog.PrivatePincerGrabActionGuid);
                if (!Releases.CanInsert(ctx, privateGuid))
                    return;

                var clonedObj = UnityObject.Instantiate((UnityObject)grabWrapperBase);
                clonedWrapper = clonedObj?.TryCast<AssetBase>();
                if (!IsAlive(clonedWrapper))
                    throw new InvalidOperationException("pincerGrab wrapper Instantiate failed");

                clonedWrapper.AssetGuid = privateGuid;
                clonedWrapper.hideFlags = HideFlags.DontSave;
                clonedWrapper.name = "NRFW_WingedMother_PincerGrabAction";

                var liveNow = Releases.LiveStorage();
                if (Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer ||
                    WingedMotherAssets.ActiveStoragePtr != storagePtr ||
                    !liveNow.HasValue || liveNow.Value.ToInt64() != storagePtr)
                {
                    UnityObject.Destroy(clonedWrapper);
                    return;
                }

                rows = new ViewOwnership();
                ResolverViews.Insert(rows, ctx, privateGuid, privateAsset, clonedWrapper);

                if (!ctx.TryFindWrapperImpl(privateGuid, out var found, false) ||
                    found == null || found.Pointer != clonedWrapper.Pointer ||
                    found.AssetGuid.Value != privateGuid.Value ||
                    !ctx.m_assetByGuid.TryGetValue(privateGuid, out var foundAsset) ||
                    foundAsset == null || foundAsset.Pointer != privateAsset.Pointer)
                    throw new InvalidOperationException("pincerGrab wrapper readback verification failed");

                _pincerGrabRows = rows;
                _pincerGrabClonedWrapper = clonedWrapper;
                _boundCtxPtr = ctx.Pointer;
                _boundStoragePtr = storagePtr;
                _pincerGrabViewBound = true;

                WingedMotherLog.Diag("MOD_COMPLETION",
                    "PINCER_GRAB_VIEW_BOUND privateGuid=0x" + WingedMotherCatalog.PrivatePincerGrabActionGuid.ToString("X") +
                    " templateGuid=" + WingedMotherCatalog.PincerGrabAction);
            }
            catch (Exception e)
            {
                _pincerGrabBindFailed = true;
                WingedMotherLog.Warn("[MOD_COMPLETION] PINCER_GRAB_VIEW_FAILED: " + e.GetType().Name + ": " + e.Message);
                if (rows != null)
                {
                    var owned = clonedWrapper;
                    Releases.Retire(rows, () =>
                    {
                        if (IsAlive(owned)) UnityObject.Destroy(owned);
                    });
                    Releases.Drain();
                }
                else if (IsAlive(clonedWrapper))
                {
                    UnityObject.Destroy(clonedWrapper);
                }
            }
        }

        private static void RetirePincerGrabView(string reason)
        {
            if (_pincerGrabRows != null)
            {
                var rows = _pincerGrabRows;
                var owned = _pincerGrabClonedWrapper;
                _pincerGrabRows = null;
                _pincerGrabClonedWrapper = null;
                Releases.Retire(rows, () =>
                {
                    if (IsAlive(owned)) UnityObject.Destroy(owned);
                });
                WingedMotherLog.Diag("MOD_COMPLETION", "PINCER_GRAB_VIEW_RETIRED reason=" + reason);
            }
            else if (IsAlive(_pincerGrabClonedWrapper))
            {
                UnityObject.Destroy(_pincerGrabClonedWrapper);
                _pincerGrabClonedWrapper = null;
            }

            _boundCtxPtr = IntPtr.Zero;
            _boundStoragePtr = 0L;
            _pincerGrabViewBound = false;
            _pincerGrabBindFailed = false;
            _pincerGrabWaitLogged = false;
            _lastPincerGrabAttemptMs = 0L;
        }

        // ---- Frenzy 360 Projectile ActionView Resolver Binding ([NATIVE_BUG_FIX]) ---------------

        private static void EnsureFrenzyProjectileView(RuntimeAssetResolutionContext ctx, long storagePtr)
        {
            if (_frenzyProjectileViewBound || _frenzyProjectileBindFailed)
                return;

            var privateAsset = WingedMotherAssets.GetPrivateFrenzyProjectileAsset();
            if (privateAsset == null || privateAsset.Pointer == IntPtr.Zero)
                return;

            long nowMs = Environment.TickCount64;
            if (_lastFrenzyProjectileAttemptMs != 0L && nowMs - _lastFrenzyProjectileAttemptMs < SourceRetryBackoffMs)
                return;
            _lastFrenzyProjectileAttemptMs = nowMs;

            AssetBase clonedWrapper = null;
            ViewOwnership rows = null;
            try
            {
                var shippedGuid = MakeGuid(WingedMotherCatalog.FrenzyProjectileAction);
                if (!ctx.TryFindWrapperImpl(shippedGuid, out var frenzyWrapperBase, true) || frenzyWrapperBase == null)
                {
                    if (!_frenzyProjectileWaitLogged)
                    {
                        _frenzyProjectileWaitLogged = true;
                        WingedMotherLog.Diag("NATIVE_BUG_FIX",
                            "FRENZY_ACTION_VIEW_WAITING shippedGuid=" + WingedMotherCatalog.FrenzyProjectileAction);
                    }
                    return;
                }

                if (frenzyWrapperBase.AssetGuid.Value != WingedMotherCatalog.FrenzyProjectileAction)
                    throw new InvalidOperationException("shipped frenzyProjectile wrapper GUID mismatch: " + frenzyWrapperBase.AssetGuid.Value);

                var privateGuid = MakeGuid(WingedMotherCatalog.PrivateFrenzyProjectileActionGuid);
                if (!Releases.CanInsert(ctx, privateGuid))
                    return;

                var clonedObj = UnityObject.Instantiate((UnityObject)frenzyWrapperBase);
                clonedWrapper = clonedObj?.TryCast<AssetBase>();
                if (!IsAlive(clonedWrapper))
                    throw new InvalidOperationException("frenzyProjectile wrapper Instantiate failed");

                clonedWrapper.AssetGuid = privateGuid;
                clonedWrapper.hideFlags = HideFlags.DontSave;
                clonedWrapper.name = "NRFW_WingedMother_FrenzyProjectileAction";

                var liveNow = Releases.LiveStorage();
                if (Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer ||
                    WingedMotherAssets.ActiveStoragePtr != storagePtr ||
                    !liveNow.HasValue || liveNow.Value.ToInt64() != storagePtr)
                {
                    UnityObject.Destroy(clonedWrapper);
                    return;
                }

                rows = new ViewOwnership();
                ResolverViews.Insert(rows, ctx, privateGuid, privateAsset, clonedWrapper);

                if (!ctx.TryFindWrapperImpl(privateGuid, out var found, false) ||
                    found == null || found.Pointer != clonedWrapper.Pointer ||
                    found.AssetGuid.Value != privateGuid.Value ||
                    !ctx.m_assetByGuid.TryGetValue(privateGuid, out var foundAsset) ||
                    foundAsset == null || foundAsset.Pointer != privateAsset.Pointer)
                    throw new InvalidOperationException("frenzyProjectile wrapper readback verification failed");

                _frenzyProjectileRows = rows;
                _frenzyProjectileClonedWrapper = clonedWrapper;
                _frenzyBoundCtxPtr = ctx.Pointer;
                _frenzyBoundStoragePtr = storagePtr;
                _frenzyProjectileViewBound = true;

                WingedMotherLog.Diag("NATIVE_BUG_FIX",
                    "FRENZY_ACTION_VIEW_CTX_BOUND privateGuid=0x" + WingedMotherCatalog.PrivateFrenzyProjectileActionGuid.ToString("X") +
                    " templateGuid=" + WingedMotherCatalog.FrenzyProjectileAction);
            }
            catch (Exception e)
            {
                _frenzyProjectileBindFailed = true;
                WingedMotherLog.Warn("[NATIVE_BUG_FIX] FRENZY_ACTION_VIEW_FAILED: " + e.GetType().Name + ": " + e.Message);
                if (rows != null)
                {
                    var owned = clonedWrapper;
                    Releases.Retire(rows, () =>
                    {
                        if (IsAlive(owned)) UnityObject.Destroy(owned);
                    });
                    Releases.Drain();
                }
                else if (IsAlive(clonedWrapper))
                {
                    UnityObject.Destroy(clonedWrapper);
                }
            }
        }

        private static void RetireFrenzyProjectileView(string reason)
        {
            if (_frenzyProjectileRows != null)
            {
                var rows = _frenzyProjectileRows;
                var owned = _frenzyProjectileClonedWrapper;
                _frenzyProjectileRows = null;
                _frenzyProjectileClonedWrapper = null;
                Releases.Retire(rows, () =>
                {
                    if (IsAlive(owned)) UnityObject.Destroy(owned);
                });
                WingedMotherLog.Diag("NATIVE_BUG_FIX", "FRENZY_ACTION_VIEW_RETIRED reason=" + reason);
            }
            else if (IsAlive(_frenzyProjectileClonedWrapper))
            {
                UnityObject.Destroy(_frenzyProjectileClonedWrapper);
                _frenzyProjectileClonedWrapper = null;
            }

            _frenzyBoundCtxPtr = IntPtr.Zero;
            _frenzyBoundStoragePtr = 0L;
            _frenzyProjectileViewBound = false;
            _frenzyProjectileBindFailed = false;
            _frenzyProjectileWaitLogged = false;
            _lastFrenzyProjectileAttemptMs = 0L;
        }

        // ---- Winged Mother Boss View & Abdomen Spawn Bone Tracking ------------------------------

        private static Transform FindAbdomenSpawnTransform(CharacterView bossView)
        {
            if (!IsAlive(bossView) || !IsAlive(bossView.transform))
                return null;

            var direct = bossView.transform.Find(AbdomenSpawnRelativePath);
            if (IsAlive(direct))
                return direct;

            var avatarRig = bossView.CharacterAvatarView?.RigGameObject;
            if (IsAlive(avatarRig) && IsAlive(avatarRig.transform))
            {
                var fromRig = avatarRig.transform.Find(AbdomenSpawnFromRigPath);
                if (IsAlive(fromRig))
                    return fromRig;
            }

            return FindChildByNameIterative(bossView.transform, AbdomenSpawnNodeName);
        }

        private static void PublishAbdomenSpawnPosition()
        {
            if (_activeBossRaw == 0UL)
                return;

            var bossRef = new EntityRef { Raw = _activeBossRaw };
            if (!IsAlive(_activeBossView) || !WingedMotherSimulation.IsActiveOrCorpseWingedMotherBoss(bossRef))
            {
                ClearActiveBossView(notifySimulation: true, releaseRepairs: false);
                return;
            }

            // Retain _activeBossView while boss is a lingering corpse so DeathReactionAction audio plays cleanly,
            // but stop publishing abdomen egg-lay coordinates once the boss is no longer active.
            if (!WingedMotherSimulation.IsActiveWingedMotherBoss(bossRef))
            {
                WingedMotherSimulation.ReportAbdomenSpawnWorldPos(_activeBossRaw, 0f, 0f, 0f, false);
                return;
            }

            if (!IsAlive(_activeBossAbdomenSpawn))
                _activeBossAbdomenSpawn = FindAbdomenSpawnTransform(_activeBossView);

            if (IsAlive(_activeBossAbdomenSpawn))
            {
                Vector3 pos = _activeBossAbdomenSpawn.position;
                if (float.IsFinite(pos.x) && float.IsFinite(pos.y) && float.IsFinite(pos.z))
                {
                    WingedMotherSimulation.ReportAbdomenSpawnWorldPos(_activeBossRaw, pos.x, pos.y, pos.z, true);
                    return;
                }
            }

            WingedMotherSimulation.ReportAbdomenSpawnWorldPos(_activeBossRaw, 0f, 0f, 0f, false);
        }

        private static void ClearActiveBossView(bool notifySimulation, bool releaseRepairs = true)
        {
            ulong prevRaw = _activeBossRaw;
            var prevView = _activeBossView;
            _activeBossView = null;
            _activeBossAbdomenSpawn = null;
            _activeBossRaw = 0UL;
            if (releaseRepairs)
                ReleaseBossViewRepairs(IsAlive(prevView) ? prevView : _repairedBossView);
            if (notifySimulation && prevRaw != 0UL)
                WingedMotherSimulation.ReportAbdomenSpawnWorldPos(prevRaw, 0f, 0f, 0f, false);
        }

        private static void EnsureBossViewRepairs(CharacterView bossView)
        {
            if (!IsAlive(bossView))
                return;

            IntPtr viewPtr = bossView.Pointer;
            if (_repairedBossViewPtr != IntPtr.Zero && _repairedBossViewPtr != viewPtr)
                ReleaseBossViewRepairs(_repairedBossView);
            _repairedBossView = bossView;
            _repairedBossViewPtr = viewPtr;

            // Hide leftover developer debug hitbox MeshRenderers (4x HDR red additive spheres) on
            // wingSlamAOEAttack / wingAirBlastAttack / screamAttack while keeping GameObject + colliders intact.
            if (!_bossDebugSpheresProcessed && IsAlive(bossView.transform))
            {
                _bossDebugSpheresProcessed = true;
                var meshRendererType = GetCachedIl2CppType<MeshRenderer>(ref _typeMeshRenderer);
                if (meshRendererType != null && meshRendererType.Pointer != IntPtr.Zero)
                {
                    for (int i = 0; i < BossDebugDamageSpherePaths.Length; ++i)
                    {
                        var sphereTf = bossView.transform.Find(BossDebugDamageSpherePaths[i]);
                        if (!IsAlive(sphereTf)) continue;
                        var mr = sphereTf.GetComponent(meshRendererType)?.TryCast<MeshRenderer>();
                        if (IsAlive(mr) && mr.enabled)
                        {
                            mr.enabled = false;
                            HiddenBossDebugRenderers.Add(mr);
                        }
                    }

                    if (HiddenBossDebugRenderers.Count > 0)
                    {
                        WingedMotherLog.Diag("NATIVE_BUG_FIX",
                            "BOSS_DEBUG_SPHERES_HIDDEN count=" + HiddenBossDebugRenderers.Count);
                    }
                }
            }

            // Bug #3: GenericNpcEntityView overrides CharacterView.GetActionView and reads m_actionViewMap directly,
            // bypassing EntityView.GetActionView remapping. Map PrivateFrenzyProjectileActionGuid -> shipped ActionView.
            if (!_injectedFrenzyActionMap && WingedMotherConfig.Current.EnableFrenzyProjectileFix)
            {
                var map = bossView.m_actionViewMap;
                if (map != null)
                {
                    var privKey = MakeGuid(WingedMotherCatalog.PrivateFrenzyProjectileActionGuid);
                    if (map.TryGetValue(privKey, out var existingAv) && IsAlive(existingAv))
                    {
                        _injectedFrenzyActionMap = true;
                    }
                    else if (map.TryGetValue(MakeGuid(WingedMotherCatalog.FrenzyProjectileAction), out var shippedAv) &&
                             IsAlive(shippedAv))
                    {
                        map[privKey] = shippedAv;
                        _injectedFrenzyActionMap = true;
                        WingedMotherLog.Diag("NATIVE_BUG_FIX",
                            "FRENZY_ACTION_MAP_BOUND privateGuid=0x" + WingedMotherCatalog.PrivateFrenzyProjectileActionGuid.ToString("X") +
                            " -> shippedGuid=" + WingedMotherCatalog.FrenzyProjectileAction);
                    }
                }
            }

            // Ruling 2 (P0 Cerim falling scream): spiderBatBossEntityData ships with CharacterType=0 (Hero),
            // causing FulfillVoiceAssignment to write CustomVoiceSwitch=Hero and GenericMovementSoundsHandler
            // to post Cerim's DeathFall scream during aerial attacks whenever PrimarySoundHost is non-null.
            // 1) Reversibly disable MovementSoundsHandler on the active boss view.
            if (!IsAlive(_disabledBossMoveSoundsHandler))
            {
                MovementSoundsHandler msh = bossView.CharacterMovementSoundsHandler;
                if (!IsAlive(msh))
                {
                    var mshType = GetCachedIl2CppType<MovementSoundsHandler>(ref _typeMovementSoundsHandler);
                    if (mshType != null && mshType.Pointer != IntPtr.Zero)
                        msh = bossView.GetComponent(mshType)?.TryCast<MovementSoundsHandler>();
                }
                if (IsAlive(msh))
                {
                    _disabledBossMoveSoundsHandler = msh;
                    _bossMoveSoundsWasEnabled = msh.enabled;
                    if (msh.enabled)
                        msh.enabled = false;
                }
            }

            // 2) Attach a strictly PRIVATE mod-owned child SoundHost on the boss view root for
            // WingedMotherPresentation (exposed via TryGetPrivateBossSoundHost). NEVER permanently assign
            // bossView.PrimarySoundHost — leaving it null prevents native VoiceEfforts/DeathFall leaks,
            // while DetourOnWeaponStrikeConnected transiently borrows this host strictly during
            // WwiseWeaponCompanion.OnWeaponStrikeConnected so player-hits-boss impact & blood SFX play natively.
            if (!IsAlive(_attachedBossSoundHostGo) && IsAlive(bossView.gameObject))
            {
                GameObject child = null;
                try
                {
                    var soundHostType = GetCachedIl2CppType<SoundHost>(ref _typeSoundHost);
                    if (soundHostType == null || soundHostType.Pointer == IntPtr.Zero)
                        return;

                    child = new GameObject("NRFW_WingedMotherSoundHost");
                    child.SetActive(false);
                    child.transform.SetParent(bossView.transform, false, false);

                    var host = child.AddComponent(soundHostType)?.TryCast<SoundHost>();
                    if (!IsAlive(host))
                    {
                        child.transform.SetParent(null, false, false);
                        UnityObject.Destroy(child);
                        return;
                    }

                    host.SyncPosition = true;
                    host.StartEvents = new Il2CppReferenceArray<EventReference>(0);
                    host.StopFadeCurve = (AkCurveInterpolation)4;
                    host.StopFadeTime = 0.1f;
                    host.Offset = Vector3.zero;
                    host.UseSpatialRoomReverb = true;
                    child.SetActive(true);

                    _attachedBossSoundHost = host;
                    _attachedBossSoundHostGo = child;
                    WingedMotherLog.Diag("MOD_COMPLETION",
                        "BOSS_SOUND_HOST_ATTACHED private=true id=" + (host.Id != 0UL ? host.Id : host.GameObject));
                }
                catch
                {
                    if (IsAlive(child))
                    {
                        child.transform.SetParent(null, false, false);
                        UnityObject.Destroy(child);
                    }
                    throw;
                }
            }
        }

        private static void ReleaseBossViewRepairs(CharacterView bossView)
        {
            if (!IsAlive(bossView))
                bossView = _repairedBossView;

            for (int i = 0; i < HiddenBossDebugRenderers.Count; ++i)
            {
                var mr = HiddenBossDebugRenderers[i];
                if (!IsAlive(mr)) continue;
                try
                {
                    mr.enabled = true;
                }
                catch (Exception)
                {
                }
            }
            HiddenBossDebugRenderers.Clear();
            _bossDebugSpheresProcessed = false;

            if (_injectedFrenzyActionMap && IsAlive(bossView))
            {
                try
                {
                    bossView.m_actionViewMap?.Remove(MakeGuid(WingedMotherCatalog.PrivateFrenzyProjectileActionGuid));
                }
                catch (Exception)
                {
                }
            }
            _injectedFrenzyActionMap = false;

            if (IsAlive(_disabledBossMoveSoundsHandler))
            {
                try
                {
                    _disabledBossMoveSoundsHandler.enabled = _bossMoveSoundsWasEnabled;
                }
                catch (Exception)
                {
                }
            }
            _disabledBossMoveSoundsHandler = null;
            _bossMoveSoundsWasEnabled = false;

            if (IsAlive(_attachedBossSoundHostGo))
            {
                try
                {
                    _attachedBossSoundHostGo.transform.SetParent(null, false, false);
                    UnityObject.Destroy(_attachedBossSoundHostGo);
                }
                catch (Exception)
                {
                }
            }
            _attachedBossSoundHost = null;
            _attachedBossSoundHostGo = null;
            _repairedBossView = null;
            _repairedBossViewPtr = IntPtr.Zero;
            _bossHitAudioRoutedLogged = false;
        }

        // ---- Non-Generic IL2CPP Hierarchy Helpers (Zero GetComponentsInChildren<T>) -------------

        private static void DisableSoundHostsInHierarchy(Transform root)
        {
            if (!IsAlive(root)) return;
            var soundHostType = GetCachedIl2CppType<SoundHost>(ref _typeSoundHost);
            var stack = new Stack<Transform>(16);
            stack.Push(root);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (!IsAlive(current)) continue;
                var hosts = current.GetComponents(soundHostType);
                if (hosts != null)
                {
                    for (int i = 0; i < hosts.Length; ++i)
                    {
                        var host = hosts[i]?.TryCast<SoundHost>();
                        if (IsAlive(host))
                            host.enabled = false;
                    }
                }
                int childCount = current.childCount;
                for (int i = 0; i < childCount; ++i)
                    stack.Push(current.GetChild(i));
            }
        }

        private static void ClearActionAnimationPlayerCaches(Transform viewRoot)
        {
            if (!IsAlive(viewRoot)) return;
            var fapType = GetCachedIl2CppType<ForsakenAnimationPlayer>(ref _typeAnimationPlayer);
            var actionViewType = GetCachedIl2CppType<ActionView>(ref _typeActionView);
            var stack = new Stack<Transform>(48);
            stack.Push(viewRoot);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (!IsAlive(current)) continue;

                var faps = current.GetComponents(fapType);
                if (faps != null)
                {
                    for (int i = 0; i < faps.Length; ++i)
                    {
                        var fap = faps[i]?.TryCast<ForsakenAnimationPlayer>();
                        if (IsAlive(fap))
                            fap.m_animator = null;
                    }
                }

                var actionViews = current.GetComponents(actionViewType);
                if (actionViews != null)
                {
                    for (int i = 0; i < actionViews.Length; ++i)
                    {
                        var av = actionViews[i]?.TryCast<ActionView>();
                        if (IsAlive(av))
                            av.m_animator = null;
                    }
                }

                int childCount = current.childCount;
                for (int i = 0; i < childCount; ++i)
                    stack.Push(current.GetChild(i));
            }
        }

        private static void RefreshCharacterViewEffectsRenderers(CharacterView view)
        {
            if (!IsAlive(view)) return;
            var fx = IsAlive(view.m_viewEffects) ? view.m_viewEffects : view.ViewEffects;
            if (IsAlive(fx))
                fx.CollectCharacterRenderers();
        }

        private static void RebindCharacterReactiveForces(CharacterView view, Transform targetPelvis)
        {
            if (!IsAlive(view)) return;

            var fxMain = view.m_viewEffects;
            var fxProp = view.ViewEffects;

            RebindReactiveForcesOnEffects(fxMain, view, targetPelvis);
            if (IsAlive(fxProp) && (!IsAlive(fxMain) || fxProp.Pointer != fxMain.Pointer))
                RebindReactiveForcesOnEffects(fxProp, view, targetPelvis);
        }

        private static void RebindReactiveForcesOnEffects(CharacterViewEffects fx, CharacterView view, Transform targetPelvis)
        {
            if (!IsAlive(fx)) return;

            var crf = fx.CharacterReactiveForces;
            if (!IsAlive(crf)) return;

            // Binary-proven (CRF.UpdateForces 0x9146200): both null and destroyed m_pelvisTransform throw NRE
            // whenever m_initialized (+0x28) && m_forcesCreated (+0x2B) are true.
            // Assign an alive Transform + m_firstPositionUpdate=true to prevent velocity-spike impulse;
            // only detach via OnReturnedToPool() if no alive Transform remains (scene teardown).
            var safeTarget = IsAlive(targetPelvis)
                ? targetPelvis
                : (IsAlive(view) ? view.transform : null);

            if (IsAlive(safeTarget))
            {
                crf.m_pelvisTransform = safeTarget;
                crf.m_firstPositionUpdate = true;
            }
            else
            {
                crf.OnReturnedToPool();
                crf.m_pelvisTransform = null;
            }
        }

        private static T FindComponentInHierarchy<T>(Transform root, Il2CppSystem.Type il2cppType) where T : Component
        {
            if (!IsAlive(root) || il2cppType == null || il2cppType.Pointer == IntPtr.Zero) return null;
            var stack = new Stack<Transform>(16);
            stack.Push(root);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (!IsAlive(current)) continue;
                var found = current.GetComponent(il2cppType)?.TryCast<T>();
                if (IsAlive(found))
                    return found;
                int childCount = current.childCount;
                for (int i = 0; i < childCount; ++i)
                    stack.Push(current.GetChild(i));
            }
            return null;
        }

        private static Il2CppSystem.Type GetCachedIl2CppType<T>(ref Il2CppSystem.Type slot)
        {
            if (slot == null || slot.Pointer == IntPtr.Zero)
                slot = Il2CppType.Of<T>();
            return slot;
        }

        private static Transform FindChildByNameIterative(Transform root, string targetName)
        {
            if (!IsAlive(root) || string.IsNullOrEmpty(targetName)) return null;
            var stack = new Stack<Transform>(64);
            stack.Push(root);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (!IsAlive(current)) continue;
                if (string.Equals(current.name, targetName, StringComparison.Ordinal))
                    return current;
                int childCount = current.childCount;
                for (int i = 0; i < childCount; ++i)
                    stack.Push(current.GetChild(i));
            }
            return null;
        }

        private static AssetGuid MakeGuid(long value) => new() { Value = value };

        private static bool IsAlive(UnityObject obj) => obj != null && obj.Pointer != IntPtr.Zero;
    }
}
