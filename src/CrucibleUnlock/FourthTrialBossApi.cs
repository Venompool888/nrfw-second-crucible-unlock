using System;
using System.Collections.Generic;

namespace CrucibleUnlock
{
    public sealed class FourthTrialEncounterEventArgs : EventArgs
    {
        public object Frame { get; }
        public string PresetKey { get; }
        public string EncounterId { get; }
        public long SourcePlaylistGuid { get; }
        public int DonorZoneGuid { get; }
        public long DonorSpawnerNpcGuid { get; }
        public ulong SpawnerEntityRaw { get; }
        public ulong[] MemberEntityRaws { get; }
        public long[] MemberNpcGuids { get; }

        public FourthTrialEncounterEventArgs(
            object frame,
            string presetKey,
            string encounterId,
            long sourcePlaylistGuid,
            int donorZoneGuid,
            long donorSpawnerNpcGuid,
            ulong spawnerEntityRaw,
            ulong[] memberEntityRaws,
            long[] memberNpcGuids)
        {
            Frame = frame;
            PresetKey = presetKey ?? "";
            EncounterId = encounterId ?? "";
            SourcePlaylistGuid = sourcePlaylistGuid;
            DonorZoneGuid = donorZoneGuid;
            DonorSpawnerNpcGuid = donorSpawnerNpcGuid;
            SpawnerEntityRaw = spawnerEntityRaw;
            MemberEntityRaws = memberEntityRaws != null ? (ulong[])memberEntityRaws.Clone() : Array.Empty<ulong>();
            MemberNpcGuids = memberNpcGuids != null ? (long[])memberNpcGuids.Clone() : Array.Empty<long>();
        }
    }

    // Cross-plugin extension surface for Fourth Trial scene-boss replacements (e.g., Winged Mother).
    // Uses pure BCL types only so external plugins can subscribe or register presets cleanly.
    public static class FourthTrialBossApi
    {
        public const int ApiVersion = 1;
        public const long FourthTrialPlaylistGuid = FourthTrialPolicy.PrivatePlaylistGuid;
        public const long DefaultBossFloorGuid = FourthTrialOpeningConfigPolicy.BossFloorGuid;
        public const long DefaultDonorNuggetGuid = FourthTrialOpeningConfigPolicy.DarakNuggetGuid;
        public const long DefaultDonorSpawnerNpcGuid = FourthTrialOpeningConfigPolicy.DefaultDonorSpawnerNpcGuid;
        public const int DefaultDonorZoneGuid = FourthTrialOpeningConfigPolicy.DefaultDonorZoneGuid;

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, Func<FourthTrialOpeningConfig>> RegisteredPresets =
            new Dictionary<string, Func<FourthTrialOpeningConfig>>(StringComparer.OrdinalIgnoreCase);

        private static volatile bool _customEncounterActive;
        private static string _activePreset = "";
        private static string _activeEncounterId = "";
        private static int _activeDonorZoneGuid;
        private static long _activeDonorSpawnerNpcGuid;
        private static ulong _activeSpawnerEntityRaw;
        private static ulong[] _activeMemberEntityRaws = Array.Empty<ulong>();
        private static long[] _activeMemberNpcGuids = Array.Empty<long>();

        public static bool IsCustomOpeningBossActive => _customEncounterActive;
        public static string ActivePreset { get { lock (Sync) return _activePreset; } }
        public static string ActiveEncounterId { get { lock (Sync) return _activeEncounterId; } }
        public static int ActiveDonorZoneGuid { get { lock (Sync) return _activeDonorZoneGuid; } }
        public static long ActiveDonorSpawnerNpcGuid { get { lock (Sync) return _activeDonorSpawnerNpcGuid; } }
        public static ulong ActiveSpawnerEntityRaw { get { lock (Sync) return _activeSpawnerEntityRaw; } }

        public static ulong[] GetActiveMemberEntityRaws()
        {
            lock (Sync) return (ulong[])_activeMemberEntityRaws.Clone();
        }

        public static long[] GetActiveMemberNpcGuids()
        {
            lock (Sync) return (long[])_activeMemberNpcGuids.Clone();
        }

        public static bool IsManagedBossEntity(ulong entityRaw)
        {
            if (entityRaw == 0 || !_customEncounterActive) return false;
            lock (Sync)
            {
                for (int i = 0; i < _activeMemberEntityRaws.Length; ++i)
                    if (_activeMemberEntityRaws[i] == entityRaw) return true;
                return false;
            }
        }

        public static event EventHandler<FourthTrialEncounterEventArgs> EncounterPrepared;
        public static event EventHandler<FourthTrialEncounterEventArgs> BossesSpawned;
        public static event EventHandler<FourthTrialEncounterEventArgs> BattleEnteredPending;
        public static event EventHandler<FourthTrialEncounterEventArgs> BattleCleared;
        public static event EventHandler EncounterReset;

        public static void RegisterPreset(string presetName, Func<FourthTrialOpeningConfig> factory)
        {
            if (string.IsNullOrWhiteSpace(presetName)) throw new ArgumentNullException(nameof(presetName));
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            lock (Sync) RegisteredPresets[presetName.Trim()] = factory;
        }

        public static bool UnregisterPreset(string presetName)
        {
            if (string.IsNullOrWhiteSpace(presetName)) return false;
            lock (Sync) return RegisteredPresets.Remove(presetName.Trim());
        }

        internal static FourthTrialOpeningConfig TryCreateRegisteredPreset(string presetName)
        {
            if (string.IsNullOrWhiteSpace(presetName)) return null;
            Func<FourthTrialOpeningConfig> factory;
            lock (Sync)
            {
                if (!RegisteredPresets.TryGetValue(presetName.Trim(), out factory) || factory == null)
                    return null;
            }
            return factory();
        }

        internal static void ClearRegisteredPresetsForTest()
        {
            lock (Sync) RegisteredPresets.Clear();
        }

        internal static void NotifyReset()
        {
            lock (Sync)
            {
                _customEncounterActive = false;
                _activePreset = "";
                _activeEncounterId = "";
                _activeDonorZoneGuid = 0;
                _activeDonorSpawnerNpcGuid = 0;
                _activeSpawnerEntityRaw = 0;
                _activeMemberEntityRaws = Array.Empty<ulong>();
                _activeMemberNpcGuids = Array.Empty<long>();
            }
            InvokeSimple(EncounterReset);
        }

        internal static void NotifyPrepared(object frame, BossRoomEncounterSpec spec, long[] resolvedNpcGuids)
        {
            if (spec == null) return;
            FourthTrialEncounterEventArgs args;
            lock (Sync)
            {
                _customEncounterActive = true;
                _activePreset = spec.PresetKey ?? "";
                _activeEncounterId = spec.Id ?? "";
                _activeDonorZoneGuid = spec.DonorZoneGuid;
                _activeDonorSpawnerNpcGuid = spec.DonorSpawnerNpcGuid;
                _activeSpawnerEntityRaw = 0;
                _activeMemberEntityRaws = Array.Empty<ulong>();
                _activeMemberNpcGuids = resolvedNpcGuids != null ? (long[])resolvedNpcGuids.Clone() : Array.Empty<long>();
                args = new FourthTrialEncounterEventArgs(frame, _activePreset, _activeEncounterId,
                    spec.SourcePlaylistGuid, _activeDonorZoneGuid, _activeDonorSpawnerNpcGuid, 0, null, _activeMemberNpcGuids);
            }
            Invoke(EncounterPrepared, args);
        }

        internal static void NotifySpawned(object frame, BossRoomEncounterSpec spec, ulong spawnerRaw, ulong[] memberRaws, long[] memberNpcGuids)
        {
            if (spec == null) return;
            var rawsCopy = memberRaws != null ? (ulong[])memberRaws.Clone() : Array.Empty<ulong>();
            var guidsCopy = memberNpcGuids != null ? (long[])memberNpcGuids.Clone() : Array.Empty<long>();
            lock (Sync)
            {
                _activeSpawnerEntityRaw = spawnerRaw;
                _activeMemberEntityRaws = rawsCopy;
                if (memberNpcGuids != null) _activeMemberNpcGuids = guidsCopy;
            }
            var args = new FourthTrialEncounterEventArgs(frame, spec.PresetKey ?? "", spec.Id ?? "",
                spec.SourcePlaylistGuid, spec.DonorZoneGuid, spec.DonorSpawnerNpcGuid, spawnerRaw, rawsCopy, guidsCopy);
            Invoke(BossesSpawned, args);
        }

        internal static void NotifyEnteredPending(object frame, BossRoomEncounterSpec spec, ulong spawnerRaw, ulong[] memberRaws)
        {
            if (spec == null) return;
            long[] npcGuids;
            lock (Sync) npcGuids = _activeMemberNpcGuids;
            var args = new FourthTrialEncounterEventArgs(frame, spec.PresetKey ?? "", spec.Id ?? "",
                spec.SourcePlaylistGuid, spec.DonorZoneGuid, spec.DonorSpawnerNpcGuid, spawnerRaw, memberRaws, npcGuids);
            Invoke(BattleEnteredPending, args);
        }

        internal static void NotifyBattleCleared(object frame, BossRoomEncounterSpec spec, ulong spawnerRaw)
        {
            if (spec == null) return;
            ulong[] memberRaws;
            long[] npcGuids;
            lock (Sync)
            {
                _customEncounterActive = false;
                memberRaws = _activeMemberEntityRaws;
                npcGuids = _activeMemberNpcGuids;
            }
            var args = new FourthTrialEncounterEventArgs(frame, spec.PresetKey ?? "", spec.Id ?? "",
                spec.SourcePlaylistGuid, spec.DonorZoneGuid, spec.DonorSpawnerNpcGuid, spawnerRaw, memberRaws, npcGuids);
            Invoke(BattleCleared, args);
        }

        private static void Invoke(EventHandler<FourthTrialEncounterEventArgs> handler, FourthTrialEncounterEventArgs args)
        {
            if (handler == null) return;
            foreach (var d in handler.GetInvocationList())
            {
                try { ((EventHandler<FourthTrialEncounterEventArgs>)d)(null, args); }
                catch (Exception) { }
            }
        }

        private static void InvokeSimple(EventHandler handler)
        {
            if (handler == null) return;
            foreach (var d in handler.GetInvocationList())
            {
                try { ((EventHandler)d)(null, EventArgs.Empty); }
                catch (Exception) { }
            }
        }
    }
}
