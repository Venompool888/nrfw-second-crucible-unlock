using System;
using System.Collections.Generic;
using System.Globalization;

namespace CrucibleUnlock
{
    public enum DualGroupId
    {
        None = 0,
        GroupA = 1,
        GroupB = 2,
    }

    public enum DualGroupChallengeState
    {
        Disabled = 0,
        Locked = 1,
        Ready = 2,
        Active = 3,
        Cleared = 4,
    }

    public sealed class DualGroupMemberSpec
    {
        public DualGroupId Group { get; }
        public string Key { get; }
        public string AssetName { get; }
        public string DisplayName { get; }
        public long NpcTemplateGuid { get; }
        public long PrivateNpcGuid { get; }
        public long EntityGuid { get; }
        public long ControllerGuid { get; }
        public long MainWeaponGuid { get; }
        public long OffhandWeaponGuid { get; }
        public string ViewPrefab { get; }
        public string CostumeSummary { get; }

        public DualGroupMemberSpec(
            DualGroupId group,
            string key,
            string assetName,
            string displayName,
            long npcTemplateGuid,
            long privateNpcGuid,
            long entityGuid,
            long controllerGuid,
            long mainWeaponGuid,
            long offhandWeaponGuid,
            string viewPrefab,
            string costumeSummary)
        {
            Group = group;
            Key = key ?? throw new ArgumentNullException(nameof(key));
            AssetName = assetName ?? throw new ArgumentNullException(nameof(assetName));
            DisplayName = displayName ?? throw new ArgumentNullException(nameof(displayName));
            NpcTemplateGuid = npcTemplateGuid;
            PrivateNpcGuid = privateNpcGuid;
            EntityGuid = entityGuid;
            ControllerGuid = controllerGuid;
            MainWeaponGuid = mainWeaponGuid;
            OffhandWeaponGuid = offhandWeaponGuid;
            ViewPrefab = viewPrefab ?? "";
            CostumeSummary = costumeSummary ?? "";
        }

        public string PrivatePath => "crucible-expansion/dual-challenge/" + Key + "/npc";
    }

    public readonly struct DualGroupSessionGate
    {
        public bool IsConfirmedReadyOffline { get; }
        public bool IsVerifiedFrame { get; }
        public int PlayerConnectedCount { get; }
        public long SessionToken { get; }

        public DualGroupSessionGate(bool isConfirmedReadyOffline, bool isVerifiedFrame, int playerConnectedCount, long sessionToken)
        {
            IsConfirmedReadyOffline = isConfirmedReadyOffline;
            IsVerifiedFrame = isVerifiedFrame;
            PlayerConnectedCount = playerConnectedCount;
            SessionToken = sessionToken;
        }

        public bool AllowsWrite(out string reason)
        {
            if (!IsConfirmedReadyOffline)
            {
                reason = "excavation-mode-not-confirmed-ready";
                return false;
            }
            if (!IsVerifiedFrame)
            {
                reason = "unverified-frame";
                return false;
            }
            if (PlayerConnectedCount > 1)
            {
                reason = "multiplayer-blocked";
                return false;
            }
            if (SessionToken == 0L)
            {
                reason = "missing-session-token";
                return false;
            }
            reason = "ok";
            return true;
        }
    }

    public readonly struct DualGroupCleanupPlan
    {
        public ulong[] MainEntityRaws { get; }
        public ulong[] DerivativeEntityRaws { get; }
        public string Reason { get; }

        public DualGroupCleanupPlan(ulong[] mainEntityRaws, ulong[] derivativeEntityRaws, string reason)
        {
            MainEntityRaws = mainEntityRaws ?? Array.Empty<ulong>();
            DerivativeEntityRaws = derivativeEntityRaws ?? Array.Empty<ulong>();
            Reason = reason ?? "";
        }

        public int TotalCount => MainEntityRaws.Length + DerivativeEntityRaws.Length;
    }

    public enum DualGroupChallengeCommandKind
    {
        None = 0,
        StartOrRetryGroupA = 1,
        StartOrRetryGroupB = 2,
        SafeExit = 3,
    }

    public sealed class DualGroupChordEdgeDetector
    {
        private readonly long _cooldownMs;
        private bool _wasDown;
        private bool _wasFocused;
        private long _lastTriggerMs = long.MinValue;

        public DualGroupChordEdgeDetector(long cooldownMs = 300)
        {
            _cooldownMs = Math.Max(0L, cooldownMs);
        }

        public bool Update(bool chordDown, bool isFocused, long nowMs)
        {
            if (!isFocused)
            {
                _wasFocused = false;
                _wasDown = chordDown;
                return false;
            }

            if (!_wasFocused)
            {
                // Ignore a key held across window focus changes.
                _wasFocused = true;
                _wasDown = chordDown;
                return false;
            }

            bool rising = chordDown && !_wasDown;
            _wasDown = chordDown;
            if (!rising) return false;
            if (_lastTriggerMs != long.MinValue && nowMs - _lastTriggerMs < _cooldownMs)
                return false;
            _lastTriggerMs = nowMs;
            return true;
        }
    }

    public static class DualGroupChallengePolicy
    {
        public const string SharedCandidateStateKey = "NRFW.SandboxTools.CandidateState";
        public const long PrivateGuidOffsetBase = 4000000000000001000L;
        public const int MaxExtraRewards = 0;
        public const long FixedSpawnRateRaw = 0L;
        public const bool DisableLootDrops = true;
        public const bool DisableWorldRandomSpawn = true;
        public const int VkControl = 0x11;
        public const int VkShift = 0x10;
        public const int VkAlt = 0x12;
        public const int VkGroupAChord = 0x31; // Ctrl+Shift+1 (avoids F6-F11)
        public const int VkGroupBChord = 0x32; // Ctrl+Shift+2
        public const int VkExitChord = 0x30;   // Ctrl+Shift+0
        public const string HotkeyChordLabel = "Ctrl+Shift+1 (Group A) / Ctrl+Shift+2 (Group B) / Ctrl+Shift+0 (Safe Exit)";

        public const long HumanoidEntityGuid = 1508770382251668049L;

        public static long PrivateDynamicGuid(long offset)
        {
            if (offset <= 0 || offset >= 100000L)
                throw new ArgumentOutOfRangeException(nameof(offset));
            return unchecked((long)(0xC000000000000000UL | (ulong)(PrivateGuidOffsetBase + offset)));
        }

        public static bool IsPrivateDynamicGuid(long guid) => ((ulong)guid >> 62) == 3UL;

        public static readonly DualGroupMemberSpec[] Members =
        {
            new DualGroupMemberSpec(
                group: DualGroupId.GroupA,
                key: "bandit_axe_a",
                assetName: "npcBanditAxeFighterA_DONOTUSE",
                displayName: "斧盾强盗",
                npcTemplateGuid: 4378622706775177073L,
                privateNpcGuid: PrivateDynamicGuid(1L),
                entityGuid: HumanoidEntityGuid,
                controllerGuid: 4320902698989052374L,
                mainWeaponGuid: 1183986083754268057L,
                offhandWeaponGuid: 3795009997452316957L,
                viewPrefab: "humanoidEnemyViewBase",
                costumeSummary: "heroMaleRanger (-1)"),
            new DualGroupMemberSpec(
                group: DualGroupId.GroupA,
                key: "bandit_spear_a",
                assetName: "npcBanditSpearFighterA_DONOTUSE",
                displayName: "矛盾强盗",
                npcTemplateGuid: 545474626576239288L,
                privateNpcGuid: PrivateDynamicGuid(2L),
                entityGuid: HumanoidEntityGuid,
                controllerGuid: 108633074825124352L,
                mainWeaponGuid: 1074409801723657830L,
                offhandWeaponGuid: 955127813046693783L,
                viewPrefab: "humanoidEnemyViewBaseArmoredVariant",
                costumeSummary: "heroMaleRecklessTallbear (1)"),
            new DualGroupMemberSpec(
                group: DualGroupId.GroupB,
                key: "bandit_bow",
                assetName: "npcBanditBow_DONOTUSE",
                displayName: "强盗弓手",
                npcTemplateGuid: 3216831252264162284L,
                privateNpcGuid: PrivateDynamicGuid(3L),
                entityGuid: HumanoidEntityGuid,
                controllerGuid: 4090507395203687513L,
                mainWeaponGuid: 22204043429783986L,
                offhandWeaponGuid: 0L,
                viewPrefab: "humanoidEnemyViewBase",
                costumeSummary: "heroMaleWretchedArcher (-1)"),
            new DualGroupMemberSpec(
                group: DualGroupId.GroupB,
                key: "humanoid_katana_a",
                assetName: "npcHumanoidKatanaFighterA_DONOTUSE",
                displayName: "太刀测试兵",
                npcTemplateGuid: 4272911250869278791L,
                privateNpcGuid: PrivateDynamicGuid(4L),
                entityGuid: HumanoidEntityGuid,
                controllerGuid: 493231237874996514L,
                mainWeaponGuid: 1147381463084042673L,
                offhandWeaponGuid: 0L,
                viewPrefab: "humanoidEnemyViewBase",
                costumeSummary: "heroMaleRisenThief (-1)"),
        };

        // Stripped/deleted GUIDs from QDB build 22928553 that must never enter SpawnMinion/SpawnEntity/Action.
        public static readonly long[] KnownStrippedGuids =
        {
            64114430064722272L,   // spiderBatScreamAttackData MinionToSpawn
            554568190610494349L,  // spiderBatScreamAttackData ActionToPlayOnSpawn
            936029276717033294L,  // deadTideBruiserCrabSpawnData minion NPC
            1171047213681603186L, // tideLurkerData
            2082453292890251050L, // batParasiteData
            1923889656250661681L, // tideLurkerSpawnActionData
            3269209190375729029L, // tideLurkerBiteAttackData
            1803762274412812276L, // tideLurkerPinchAttackData
            3118347052105901368L, // batParasiteTurnRight180Data
            2666538531608622684L, // batParasiteTurnLeft180Data
            2104464830541763855L, // batParasiteTurnRight90Data
            1272262756171411988L, // batParasiteTurnLeft90Data
            832125499977927697L,  // PlaguedTurkey
            4463375776384680325L, // isolaSacra blacklist stripped placeholder
            4245833712652552824L, // isolaSacra blacklist stripped placeholder
        };

        private static readonly HashSet<long> StrippedSet = new HashSet<long>(KnownStrippedGuids);

        public static bool IsKnownStrippedGuid(long guid) => StrippedSet.Contains(guid);

        public static bool ValidateMemberSpec(DualGroupMemberSpec spec, out string error)
        {
            if (spec == null)
            {
                error = "null-spec";
                return false;
            }
            if (spec.Group != DualGroupId.GroupA && spec.Group != DualGroupId.GroupB)
            {
                error = "invalid-group";
                return false;
            }
            if (string.IsNullOrWhiteSpace(spec.Key) || string.IsNullOrWhiteSpace(spec.AssetName))
            {
                error = "missing-key-or-asset";
                return false;
            }
            if (spec.NpcTemplateGuid <= 0L || spec.EntityGuid <= 0L || spec.ControllerGuid <= 0L || spec.MainWeaponGuid <= 0L)
            {
                error = "invalid-static-guid";
                return false;
            }
            if (!IsPrivateDynamicGuid(spec.PrivateNpcGuid))
            {
                error = "private-npc-guid-must-be-dynamic-explicit";
                return false;
            }
            if (IsKnownStrippedGuid(spec.NpcTemplateGuid) || IsKnownStrippedGuid(spec.EntityGuid) ||
                IsKnownStrippedGuid(spec.ControllerGuid) || IsKnownStrippedGuid(spec.MainWeaponGuid) ||
                (spec.OffhandWeaponGuid != 0L && IsKnownStrippedGuid(spec.OffhandWeaponGuid)))
            {
                error = "stripped-guid-detected";
                return false;
            }
            error = "ok";
            return true;
        }

        public static DualGroupMemberSpec[] GetGroupMembers(DualGroupId group)
        {
            var list = new List<DualGroupMemberSpec>(2);
            foreach (var m in Members)
            {
                if (m.Group == group) list.Add(m);
            }
            return list.ToArray();
        }

        public static bool ShouldInstallRuntime(DualGroupChallengeConfig config) => config != null && config.Enabled;

        public static bool IsRequestGenerationValid(long expectedGeneration, long currentGeneration) =>
            currentGeneration != 0L && expectedGeneration == currentGeneration;

        public static DualGroupChallengeCommandKind ParseCommand(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return DualGroupChallengeCommandKind.None;
            switch (command.Trim().ToLowerInvariant())
            {
                case "start_a":
                case "retry_a":
                case "group_a":
                    return DualGroupChallengeCommandKind.StartOrRetryGroupA;
                case "start_b":
                case "retry_b":
                case "group_b":
                    return DualGroupChallengeCommandKind.StartOrRetryGroupB;
                case "exit":
                case "safe_exit":
                case "abort":
                    return DualGroupChallengeCommandKind.SafeExit;
                default:
                    return DualGroupChallengeCommandKind.None;
            }
        }

        public static bool IsExternalSoloStatusPassed(string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return false;
            string s = status.Trim().ToLowerInvariant();
            if (s.Contains("fail") || s.Contains("block") || s.Contains("error") ||
                s.Contains("missing") || s.Contains("pending") || s.Contains("preflight") || s == "solo_active")
                return false;
            return s == "solo_passed" || s == "passed" || s == "pass" || s == "ready";
        }

        public static string FormatStructuredLog(DualGroupMemberSpec spec, string result, string reason)
        {
            if (spec == null)
                return "[dual-challenge] key=none npc=0 view=none avatar=none costume=none result=" + (result ?? "unknown") + " reason=" + (reason ?? "-");
            return string.Create(CultureInfo.InvariantCulture,
                $"[dual-challenge] key={spec.Key} npc={spec.PrivateNpcGuid} (template={spec.NpcTemplateGuid}) view={spec.ViewPrefab} avatar={spec.ViewPrefab} costume={spec.CostumeSummary} result={result} reason={reason}");
        }
    }

    public sealed class DualGroupChallengeStateMachine
    {
        private readonly DualGroupChallengeConfig _config;
        private readonly HashSet<string> _soloPassedKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<ulong> _trackedMainEntities = new List<ulong>();
        private readonly List<ulong> _trackedDerivatives = new List<ulong>();
        private readonly HashSet<ulong> _deadMainEntities = new HashSet<ulong>();
        private readonly HashSet<ulong> _deadDerivatives = new HashSet<ulong>();

        public DualGroupChallengeState State { get; private set; }
        public DualGroupId ActiveGroup { get; private set; }
        public bool PreflightReady { get; private set; }
        public string PreflightFailureReason { get; private set; } = "";
        public bool GroupACleared { get; private set; }
        public bool GroupBCleared { get; private set; }
        public int GroupAClearCount { get; private set; }
        public int GroupBClearCount { get; private set; }
        public long ActiveSessionToken { get; private set; }
        public bool IsBaselineUnchanged => !_config.Enabled && State == DualGroupChallengeState.Disabled && ActiveGroup == DualGroupId.None;
        public IReadOnlyCollection<string> SoloPassedKeys => _soloPassedKeys;
        public int TrackedMainCount => _trackedMainEntities.Count;
        public int TrackedDerivativeCount => _trackedDerivatives.Count;

        public DualGroupChallengeStateMachine(DualGroupChallengeConfig config)
        {
            _config = (config ?? new DualGroupChallengeConfig()).Clone();
            State = _config.Enabled ? DualGroupChallengeState.Locked : DualGroupChallengeState.Disabled;
        }

        public void SetPreflightResult(bool ready, string reason = "")
        {
            if (!_config.Enabled) return;
            PreflightReady = ready;
            PreflightFailureReason = ready ? "" : (reason ?? "preflight-failed");
            RefreshIdleState();
        }

        public bool MarkSoloPassed(string key)
        {
            if (!_config.Enabled || string.IsNullOrWhiteSpace(key)) return false;
            bool added = _soloPassedKeys.Add(key.Trim());
            RefreshIdleState();
            return added;
        }

        public int SyncExternalCandidateSnapshot(IReadOnlyDictionary<string, string> snapshot)
        {
            if (!_config.Enabled || snapshot == null) return 0;
            int updated = 0;
            foreach (var member in DualGroupChallengePolicy.Members)
            {
                if ((snapshot.TryGetValue(member.Key, out string status) || snapshot.TryGetValue(member.AssetName, out status)) &&
                    DualGroupChallengePolicy.IsExternalSoloStatusPassed(status))
                {
                    if (_soloPassedKeys.Add(member.Key)) updated++;
                }
            }
            if (updated > 0) RefreshIdleState();
            return updated;
        }

        public bool AreGroupSolosPassed(DualGroupId group)
        {
            if (group != DualGroupId.GroupA && group != DualGroupId.GroupB) return false;
            if (!_config.RequireSoloPasses) return true;
            foreach (var member in DualGroupChallengePolicy.Members)
            {
                if (member.Group == group && !_soloPassedKeys.Contains(member.Key))
                    return false;
            }
            return true;
        }

        public bool CanOpenGroup(DualGroupId group, out string reason)
        {
            if (!_config.Enabled)
            {
                reason = "disabled-by-default";
                return false;
            }
            if (!PreflightReady)
            {
                reason = string.IsNullOrEmpty(PreflightFailureReason) ? "preflight-not-ready" : PreflightFailureReason;
                return false;
            }
            if (group != DualGroupId.GroupA && group != DualGroupId.GroupB)
            {
                reason = "invalid-group";
                return false;
            }
            if (!AreGroupSolosPassed(group))
            {
                reason = "solo-prerequisite-missing";
                return false;
            }
            if (group == DualGroupId.GroupB && !GroupACleared)
            {
                reason = "group-a-not-cleared";
                return false;
            }
            reason = "ok";
            return true;
        }

        public bool TryStartGroup(DualGroupId group, DualGroupSessionGate gate, out string reason)
        {
            if (!_config.Enabled)
            {
                reason = "disabled-by-default";
                return false;
            }
            if (!gate.AllowsWrite(out reason)) return false;
            if (State == DualGroupChallengeState.Active)
            {
                reason = "encounter-already-active";
                return false;
            }
            if (!CanOpenGroup(group, out reason)) return false;

            BeginActive(group, gate.SessionToken);
            reason = "ok";
            return true;
        }

        public bool TryRetryGroup(DualGroupId group, DualGroupSessionGate gate, out DualGroupCleanupPlan cleanupPlan, out string reason)
        {
            cleanupPlan = default;
            if (!_config.Enabled)
            {
                reason = "disabled-by-default";
                return false;
            }
            if (!gate.AllowsWrite(out reason)) return false;
            if (!CanOpenGroup(group, out reason)) return false;

            if (_trackedMainEntities.Count > 0 || _trackedDerivatives.Count > 0 || State == DualGroupChallengeState.Active)
                cleanupPlan = BuildCleanupAndClearTracking("retry-cleanup");

            BeginActive(group, gate.SessionToken);
            reason = "ok";
            return true;
        }

        public bool RegisterMainEntity(ulong entityRaw)
        {
            if (State != DualGroupChallengeState.Active || entityRaw == 0UL) return false;
            if (!_trackedMainEntities.Contains(entityRaw))
                _trackedMainEntities.Add(entityRaw);
            return true;
        }

        public bool RegisterDerivativeEntity(ulong parentEntityRaw, ulong derivativeEntityRaw)
        {
            if (State != DualGroupChallengeState.Active || derivativeEntityRaw == 0UL) return false;
            if (!IsTrackedEntity(parentEntityRaw)) return false;
            if (!_trackedDerivatives.Contains(derivativeEntityRaw))
                _trackedDerivatives.Add(derivativeEntityRaw);
            return true;
        }

        public bool IsTrackedEntity(ulong entityRaw) =>
            entityRaw != 0UL && (_trackedMainEntities.Contains(entityRaw) || _trackedDerivatives.Contains(entityRaw));

        public bool MarkEntityEliminated(ulong entityRaw, out bool allEliminated)
        {
            allEliminated = false;
            if (State != DualGroupChallengeState.Active || entityRaw == 0UL) return false;

            bool matched = false;
            if (_trackedMainEntities.Contains(entityRaw))
                matched |= _deadMainEntities.Add(entityRaw);
            if (_trackedDerivatives.Contains(entityRaw))
                matched |= _deadDerivatives.Add(entityRaw);

            allEliminated = AreAllTrackedEliminated();
            return matched;
        }

        public bool AreAllTrackedEliminated()
        {
            if (State != DualGroupChallengeState.Active || _trackedMainEntities.Count == 0) return false;
            foreach (ulong m in _trackedMainEntities)
                if (!_deadMainEntities.Contains(m)) return false;
            foreach (ulong d in _trackedDerivatives)
                if (!_deadDerivatives.Contains(d)) return false;
            return true;
        }

        public bool TryCompleteActive(DualGroupSessionGate gate, out DualGroupCleanupPlan cleanupPlan, out string reason)
        {
            cleanupPlan = default;
            if (!_config.Enabled)
            {
                reason = "disabled-by-default";
                return false;
            }
            if (!gate.AllowsWrite(out reason)) return false;
            if (State != DualGroupChallengeState.Active)
            {
                reason = "not-active";
                return false;
            }
            if (gate.SessionToken != ActiveSessionToken)
            {
                reason = "stale-session-token";
                return false;
            }
            if (!AreAllTrackedEliminated())
            {
                reason = "enemies-still-alive";
                return false;
            }

            if (ActiveGroup == DualGroupId.GroupA)
            {
                GroupACleared = true;
                GroupAClearCount++;
            }
            else if (ActiveGroup == DualGroupId.GroupB)
            {
                GroupBCleared = true;
                GroupBClearCount++;
            }

            cleanupPlan = BuildCleanupAndClearTracking("group-cleared");
            ActiveGroup = DualGroupId.None;
            ActiveSessionToken = 0L;
            State = DualGroupChallengeState.Cleared;
            reason = "ok";
            return true;
        }

        public DualGroupCleanupPlan SafeExit(string exitReason)
        {
            if (!_config.Enabled)
                return new DualGroupCleanupPlan(Array.Empty<ulong>(), Array.Empty<ulong>(), "disabled");

            var plan = BuildCleanupAndClearTracking(string.IsNullOrWhiteSpace(exitReason) ? "safe-exit" : exitReason);
            ActiveGroup = DualGroupId.None;
            ActiveSessionToken = 0L;
            State = DualGroupChallengeState.Locked;
            RefreshIdleState();
            return plan;
        }

        public DualGroupCleanupPlan OnSessionChanged(long newSessionToken)
        {
            if (!_config.Enabled)
                return new DualGroupCleanupPlan(Array.Empty<ulong>(), Array.Empty<ulong>(), "disabled");

            var plan = BuildCleanupAndClearTracking("session-changed");
            ActiveGroup = DualGroupId.None;
            ActiveSessionToken = newSessionToken;
            GroupACleared = false;
            GroupBCleared = false;
            GroupAClearCount = 0;
            GroupBClearCount = 0;
            _soloPassedKeys.Clear();
            PreflightReady = false;
            PreflightFailureReason = "";
            State = DualGroupChallengeState.Locked;
            RefreshIdleState();
            return plan;
        }

        private void BeginActive(DualGroupId group, long sessionToken)
        {
            _trackedMainEntities.Clear();
            _trackedDerivatives.Clear();
            _deadMainEntities.Clear();
            _deadDerivatives.Clear();
            ActiveGroup = group;
            ActiveSessionToken = sessionToken;
            State = DualGroupChallengeState.Active;
        }

        private DualGroupCleanupPlan BuildCleanupAndClearTracking(string reason)
        {
            var plan = new DualGroupCleanupPlan(_trackedMainEntities.ToArray(), _trackedDerivatives.ToArray(), reason);
            _trackedMainEntities.Clear();
            _trackedDerivatives.Clear();
            _deadMainEntities.Clear();
            _deadDerivatives.Clear();
            return plan;
        }

        private void RefreshIdleState()
        {
            if (!_config.Enabled)
            {
                State = DualGroupChallengeState.Disabled;
                return;
            }
            if (State == DualGroupChallengeState.Active) return;
            State = CanOpenGroup(DualGroupId.GroupA, out _) ? DualGroupChallengeState.Ready : DualGroupChallengeState.Locked;
        }
    }
}
