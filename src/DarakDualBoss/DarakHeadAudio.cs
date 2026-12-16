using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Wwise;
using Il2CppMoon.Wwise.MoonWwiseTypes;
using Il2CppQuantum;
using UnityEngine;
using EntityView = Il2CppMoon.Forsaken.EntityView;
using UObject = UnityEngine.Object;

namespace DarakDualBoss
{
    /// <summary>
    /// Full 3D spatial Wwise audio driver for darakMutantHead via a private mod-owned child SoundHost
    /// ("NRFW_DarakHeadSoundHost"). Leaves native PrimarySoundHost untouched so player weapon-hit SFX
    /// and pooled prefabs stay 100% clean, while SyncPosition + UseSpatialRoomReverb deliver native 3D
    /// distance rolloff and arena reverb from the permanently resident Character SoundBank (Id=436743010).
    /// </summary>
    internal static class DarakHeadAudio
    {
        private sealed class HostEntry
        {
            public CharacterView View;
            public GameObject ChildGo;
            public SoundHost Host;
            public ulong EntityRaw;
        }

        private struct SimAudioSnapshot
        {
            public ulong HeadRaw;
            public long ActionGuid;
            public int CastId;
            public float ActionTimeSec;
            public bool HeadAlive;
            public bool RangedSpitMode;
            public bool UseEruptionLeapAudio;
            public bool Valid;
        }

        private readonly struct PendingOneShot
        {
            public readonly ulong HeadRaw;
            public readonly uint EventId;

            public PendingOneShot(ulong headRaw, uint eventId)
            {
                HeadRaw = headRaw;
                EventId = eventId;
            }
        }

        private const string ChildHostName = "NRFW_DarakHeadSoundHost";
        private const int MaxAudioErrorStrikes = 10;
        private const long ErrorStrikeCooldownMs = 1000L;
        private const int MaxPendingOneShots = 16;

        private static readonly object Sync = new();
        private static readonly Dictionary<IntPtr, HostEntry> HostsByView = new();
        private static readonly Dictionary<ulong, HostEntry> HostsByEntity = new();
        private static readonly Queue<PendingOneShot> PendingOneShots = new();
        private static readonly HashSet<uint> UnresolvedEventsLogged = new();
        private static readonly DarakHeadAudioScheduler Scheduler = new();

        private static DarakDualBossConfig _config;
        private static Il2CppSystem.Type _soundHostType;
        private static SimAudioSnapshot _latestSim;
        private static volatile bool _hooksInstalled;
        private static volatile bool _enabled;
        private static long _lastHeadSoundGoId;
        private static long _pendingStopGoId;
        private static int _sawDeathReaction;
        private static int _errors;
        private static long _lastErrorTick;
        private static int _disabledLogged;

        internal static void InstallViewHooks(HarmonyLib.Harmony owner, DarakDualBossConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _hooksInstalled = false;
            PrepareHandlers();

            DarakDualBossLog.Patch(
                owner,
                typeof(CharacterView),
                "OnBoundToEntity",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(DarakHeadAudio),
                postfix: nameof(AfterBoundToEntity),
                expectedReturnType: typeof(void));

            DarakDualBossLog.Patch(
                owner,
                typeof(CharacterView),
                "OnReturnedToPool",
                Type.EmptyTypes,
                typeof(DarakHeadAudio),
                prefix: nameof(BeforeReturnedToPool),
                expectedReturnType: typeof(void));

            DarakDualBossLog.Patch(
                owner,
                typeof(EntityView),
                "OnDestroy",
                Type.EmptyTypes,
                typeof(DarakHeadAudio),
                prefix: nameof(BeforeEntityViewDestroy),
                expectedReturnType: typeof(void));

            _hooksInstalled = true;
            _enabled = true;
            DarakDualBossLog.Write("[audio] installed 3 deferred DarakHeadAudio lifecycle hooks (OnBoundToEntity, OnReturnedToPool, EntityView.OnDestroy)");
        }

        private static void PrepareHandlers()
        {
            foreach (string name in new[]
            {
                nameof(AfterBoundToEntity),
                nameof(BeforeReturnedToPool),
                nameof(BeforeEntityViewDestroy),
                nameof(HandleBoundToEntity),
                nameof(HandleDetachView),
            })
            {
                RuntimeHelpers.PrepareMethod(typeof(DarakHeadAudio)
                    .GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).MethodHandle);
            }
        }

        internal static void Disable()
        {
            _hooksInstalled = false;
            _enabled = false;
            ScheduleDeferredStop(respectDeathReaction: false);
        }

        internal static void ResetSession()
        {
            ScheduleDeferredStop(respectDeathReaction: false);
            lock (Sync)
            {
                _latestSim = default;
                PendingOneShots.Clear();
                Scheduler.Reset();
            }
            Volatile.Write(ref _sawDeathReaction, 0);
            Volatile.Write(ref _errors, 0);
            Volatile.Write(ref _lastErrorTick, 0L);
            Volatile.Write(ref _disabledLogged, 0);
            if (_hooksInstalled)
                _enabled = true;
        }

        internal static void ShutdownOnMainThread()
        {
            _hooksInstalled = false;
            _enabled = false;
            try
            {
                FlushDeferredStop();
                ulong lastGoId = (ulong)Interlocked.Exchange(ref _lastHeadSoundGoId, 0L);
                if (lastGoId != 0UL && AkSoundEngine.IsInitialized())
                    AkSoundEngine.StopAll(lastGoId);
            }
            catch (Exception) { }

            List<HostEntry> toDestroy;
            lock (Sync)
            {
                toDestroy = new List<HostEntry>(HostsByView.Values);
                HostsByView.Clear();
                HostsByEntity.Clear();
                PendingOneShots.Clear();
                _latestSim = default;
                Scheduler.Reset();
            }

            for (int i = 0; i < toDestroy.Count; ++i)
                DestroyHostEntry(toDestroy[i], stopAudio: true);
        }

        internal static void PublishSimState(
            ulong headRaw,
            long actionGuid,
            int castId,
            float actionTimeSec,
            bool headAlive,
            bool rangedSpitMode,
            bool useEruptionLeapAudio)
        {
            if (!_enabled || headRaw == 0UL) return;

            if (actionGuid == DarakDualBossPolicy.DarakMutantHeadDeathReactionGuid)
                Volatile.Write(ref _sawDeathReaction, 1);

            lock (Sync)
            {
                if (_latestSim.Valid && _latestSim.HeadRaw != headRaw)
                    Volatile.Write(ref _sawDeathReaction, actionGuid == DarakDualBossPolicy.DarakMutantHeadDeathReactionGuid ? 1 : 0);

                _latestSim = new SimAudioSnapshot
                {
                    HeadRaw = headRaw,
                    ActionGuid = actionGuid,
                    CastId = castId,
                    ActionTimeSec = actionTimeSec,
                    HeadAlive = headAlive,
                    RangedSpitMode = rangedSpitMode,
                    UseEruptionLeapAudio = useEruptionLeapAudio,
                    Valid = true,
                };
            }
        }

        internal static void EnqueueOneShot(ulong headRaw, uint eventId)
        {
            if (!_enabled || headRaw == 0UL || eventId == 0u) return;
            lock (Sync)
            {
                if (PendingOneShots.Count >= MaxPendingOneShots)
                    PendingOneShots.Dequeue();
                PendingOneShots.Enqueue(new PendingOneShot(headRaw, eventId));
            }
        }

        internal static void EnqueueOneShots(ulong headRaw, uint[] eventIds)
        {
            if (!_enabled || headRaw == 0UL || eventIds == null || eventIds.Length == 0) return;
            lock (Sync)
            {
                for (int i = 0; i < eventIds.Length; ++i)
                {
                    if (eventIds[i] == 0u) continue;
                    if (PendingOneShots.Count >= MaxPendingOneShots)
                        PendingOneShots.Dequeue();
                    PendingOneShots.Enqueue(new PendingOneShot(headRaw, eventIds[i]));
                }
            }
        }

        internal static void NotifyEncounterEnded(ulong headRaw)
        {
            lock (Sync)
            {
                if (_latestSim.Valid && (headRaw == 0UL || _latestSim.HeadRaw == headRaw))
                {
                    _latestSim.Valid = false;
                    _latestSim.HeadAlive = false;
                }
            }
            ScheduleDeferredStop(respectDeathReaction: true);
        }

        internal static void PumpOnUpdate()
        {
            try
            {
                FlushDeferredStop();

                if (!_enabled || _config == null) return;
                if (!_config.Enabled.Value || !_config.EnableHeadAudio.Value)
                {
                    ulong activeGoId = (ulong)Interlocked.Exchange(ref _lastHeadSoundGoId, 0L);
                    if (activeGoId != 0UL && Volatile.Read(ref _sawDeathReaction) == 0 && AkSoundEngine.IsInitialized())
                        AkSoundEngine.StopAll(activeGoId);
                    return;
                }

                if (Time.timeScale <= 0.001f) return;
                if (!AkSoundEngine.IsInitialized()) return;

                SimAudioSnapshot snap;
                HostEntry entry = null;

                lock (Sync)
                {
                    snap = _latestSim;
                    if (snap.Valid && snap.HeadRaw != 0UL)
                        HostsByEntity.TryGetValue(snap.HeadRaw, out entry);
                }

                if (!snap.Valid || snap.HeadRaw == 0UL || entry == null) return;

                var host = entry.Host;
                if (!IsUnityAlive(host) || !host.IsActive) return;

                ulong goId = host.Id != 0UL ? host.Id : host.GameObject;
                if (goId == 0UL) return;

                Volatile.Write(ref _lastHeadSoundGoId, unchecked((long)goId));

                Span<uint> dueCues = stackalloc uint[8];
                int dueCount;
                PendingOneShot[] oneShots = null;
                lock (Sync)
                {
                    dueCount = Scheduler.EvaluateDueCues(
                        snap.HeadRaw,
                        snap.ActionGuid,
                        snap.CastId,
                        snap.ActionTimeSec,
                        snap.RangedSpitMode,
                        snap.UseEruptionLeapAudio,
                        dueCues);
                    if (Scheduler.SawDeathReaction)
                        Volatile.Write(ref _sawDeathReaction, 1);

                    if (PendingOneShots.Count > 0)
                    {
                        oneShots = PendingOneShots.ToArray();
                        PendingOneShots.Clear();
                    }
                }

                for (int i = 0; i < dueCount; ++i)
                    PostEventChecked(dueCues[i], goId, snap.HeadRaw);

                if (oneShots != null)
                {
                    for (int i = 0; i < oneShots.Length; ++i)
                    {
                        if (oneShots[i].HeadRaw == snap.HeadRaw)
                            PostEventChecked(oneShots[i].EventId, goId, snap.HeadRaw);
                    }
                }
            }
            catch (Exception e)
            {
                AudioError("pump", e);
            }
        }

        private static void PostEventChecked(uint eventId, ulong goId, ulong headRaw)
        {
            uint playingId = AkSoundEngine.PostEvent(eventId, goId);
            if (playingId == 0u)
            {
                bool logOnce;
                lock (Sync) { logOnce = UnresolvedEventsLogged.Add(eventId); }
                if (logOnce)
                {
                    DarakDualBossLog.Warn("[AUDIO_UNRESOLVED] AkSoundEngine.PostEvent returned 0 for eventId=" +
                        eventId + " goId=" + goId + " head=" + headRaw);
                }
            }
        }

        private static void ScheduleDeferredStop(bool respectDeathReaction)
        {
            if (respectDeathReaction && Volatile.Read(ref _sawDeathReaction) != 0)
                return;
            long prevGoId = Interlocked.Exchange(ref _lastHeadSoundGoId, 0L);
            if (prevGoId != 0L)
                Interlocked.Exchange(ref _pendingStopGoId, prevGoId);
        }

        private static void FlushDeferredStop()
        {
            long stopGoId = Interlocked.Exchange(ref _pendingStopGoId, 0L);
            if (stopGoId != 0L && AkSoundEngine.IsInitialized())
                AkSoundEngine.StopAll(unchecked((ulong)stopGoId));
        }

        // ---- Harmony trampolines ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterBoundToEntity(CharacterView __instance, Frame __0, EntityRef __1) =>
            HandleBoundToEntity(__instance, __0, __1);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeReturnedToPool(CharacterView __instance) =>
            HandleDetachView(__instance);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeEntityViewDestroy(EntityView __instance)
        {
            if (__instance == null || __instance.Pointer == IntPtr.Zero) return;
            try
            {
                HandleDetachView(__instance.TryCast<CharacterView>());
            }
            catch (Exception e) { AudioError("destroy", e); }
        }

        private static void HandleBoundToEntity(CharacterView view, Frame frame, EntityRef entity)
        {
            if (!_enabled || view == null || view.Pointer == IntPtr.Zero || frame == null || entity.Raw == 0UL) return;
            if (_config == null || !_config.Enabled.Value) return;
            if (!DarakDualBossRuntime.IsKnownHeadEntity(entity.Raw)) return;
            if (!DarakDualBossRuntime.IsConfirmedOffline(frame)) return;

            try
            {
                HostEntry staleEntry = null;
                lock (Sync)
                {
                    if (HostsByView.TryGetValue(view.Pointer, out var existing))
                    {
                        if (IsUnityAlive(existing.ChildGo) && IsUnityAlive(existing.Host))
                        {
                            if (existing.EntityRaw != entity.Raw)
                            {
                                if (HostsByEntity.TryGetValue(existing.EntityRaw, out var mapped) && ReferenceEquals(mapped, existing))
                                    HostsByEntity.Remove(existing.EntityRaw);
                                existing.EntityRaw = entity.Raw;
                                HostsByEntity[entity.Raw] = existing;
                            }
                            return;
                        }
                        staleEntry = existing;
                        HostsByView.Remove(view.Pointer);
                        if (HostsByEntity.TryGetValue(existing.EntityRaw, out var mappedStale) && ReferenceEquals(mappedStale, existing))
                            HostsByEntity.Remove(existing.EntityRaw);
                    }
                }

                if (staleEntry != null)
                    DestroyHostEntry(staleEntry, stopAudio: false);

                var created = CreatePrivateSoundHost(view, entity.Raw);
                if (created == null) return;

                lock (Sync)
                {
                    HostsByView[view.Pointer] = created;
                    HostsByEntity[entity.Raw] = created;
                }

                DarakDualBossLog.Write("[audio] attached private 3D SoundHost (" + ChildHostName +
                    ") to head entity=" + entity.Raw + " view=0x" + view.Pointer.ToInt64().ToString("X"));
            }
            catch (Exception e)
            {
                AudioError("bind", e);
            }
        }

        private static HostEntry CreatePrivateSoundHost(CharacterView view, ulong entityRaw)
        {
            GameObject child = null;
            try
            {
                var hostType = _soundHostType ??= Il2CppType.Of<SoundHost>();
                child = new GameObject(ChildHostName);
                child.SetActive(false);

                // Three-argument native SetParent preserves local transform and avoids the build 22928553 two-argument stub.
                child.transform.SetParent(view.transform, false, false);

                var comp = child.AddComponent(hostType);
                var host = comp?.TryCast<SoundHost>();
                if (host == null || host.Pointer == IntPtr.Zero)
                    throw new InvalidOperationException("Failed to add non-generic SoundHost component.");

                host.SyncPosition = true;
                host.StartEvents = new Il2CppReferenceArray<EventReference>(0);
                host.StopFadeCurve = (AkCurveInterpolation)4; // AkCurveInterpolation_Linear
                host.StopFadeTime = 0.1f;
                host.Offset = new Vector3(0f, 0.5f, 0f);
                host.UseSpatialRoomReverb = true;

                child.SetActive(true);

                return new HostEntry
                {
                    View = view,
                    ChildGo = child,
                    Host = host,
                    EntityRaw = entityRaw,
                };
            }
            catch
            {
                if (child != null && child.Pointer != IntPtr.Zero)
                {
                    try
                    {
                        child.SetActive(false);
                        UObject.Destroy(child);
                    }
                    catch (Exception) { }
                }
                throw;
            }
        }

        private static void HandleDetachView(CharacterView view)
        {
            if (view == null || view.Pointer == IntPtr.Zero) return;
            HostEntry entry;
            lock (Sync)
            {
                if (!HostsByView.TryGetValue(view.Pointer, out entry)) return;
                HostsByView.Remove(view.Pointer);
                if (HostsByEntity.TryGetValue(entry.EntityRaw, out var mapped) && ReferenceEquals(mapped, entry))
                    HostsByEntity.Remove(entry.EntityRaw);
            }

            try
            {
                bool stopAudio = Volatile.Read(ref _sawDeathReaction) == 0;
                DestroyHostEntry(entry, stopAudio);
            }
            catch (Exception e)
            {
                AudioError("detach", e);
            }
        }

        private static void DestroyHostEntry(HostEntry entry, bool stopAudio)
        {
            if (entry == null) return;
            try
            {
                if (stopAudio && IsUnityAlive(entry.Host) && AkSoundEngine.IsInitialized())
                {
                    ulong goId = entry.Host.Id != 0UL ? entry.Host.Id : entry.Host.GameObject;
                    if (goId != 0UL)
                        AkSoundEngine.StopAll(goId);
                }
            }
            catch (Exception) { }

            try
            {
                if (IsUnityAlive(entry.ChildGo))
                {
                    entry.ChildGo.SetActive(false);
                    UObject.Destroy(entry.ChildGo);
                }
            }
            catch (Exception) { }
        }

        private static bool IsUnityAlive(UObject obj)
            => obj != null && obj.Pointer != IntPtr.Zero && obj.m_CachedPtr != IntPtr.Zero;

        private static void AudioError(string stage, Exception error)
        {
            long now = Environment.TickCount64;
            long prev = Volatile.Read(ref _lastErrorTick);
            if (prev != 0L && now - prev < ErrorStrikeCooldownMs)
                return;
            if (Interlocked.CompareExchange(ref _lastErrorTick, now, prev) != prev)
                return;

            int count = Interlocked.Increment(ref _errors);
            if (count <= MaxAudioErrorStrikes)
                DarakDualBossLog.Error("[audio] ERROR (" + count + "/" + MaxAudioErrorStrikes + ") " + stage + ": " + error.GetType().Name + ": " + error.Message);
            if (count >= MaxAudioErrorStrikes && Interlocked.Exchange(ref _disabledLogged, 1) == 0)
            {
                _enabled = false;
                DarakDualBossLog.Error("[audio] disabled head audio after " + MaxAudioErrorStrikes + " errors; reloads cleanly on next session");
            }
        }
    }
}
