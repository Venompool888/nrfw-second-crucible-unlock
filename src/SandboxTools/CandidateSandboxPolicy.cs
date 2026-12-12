using System;
using System.Collections.Generic;

namespace SandboxTools
{
    public enum CandidateRequestKind
    {
        PreflightOne = 1,
        PreflightAll = 2,
        SoloSpawn = 3,
        SoloClear = 4,
    }

    public readonly struct CandidateSessionContext
    {
        public bool IsConfirmedReady { get; }
        public bool IsOfflineSolo { get; }
        public bool IsVerifiedFrame { get; }
        public int PlayerConnectedCount { get; }
        public long SessionGeneration { get; }
        public IntPtr GamePointer { get; }
        public IntPtr StoragePointer { get; }

        public CandidateSessionContext(
            bool isConfirmedReady,
            bool isOfflineSolo,
            bool isVerifiedFrame,
            int playerConnectedCount,
            long sessionGeneration,
            IntPtr gamePointer,
            IntPtr storagePointer)
        {
            IsConfirmedReady = isConfirmedReady;
            IsOfflineSolo = isOfflineSolo;
            IsVerifiedFrame = isVerifiedFrame;
            PlayerConnectedCount = playerConnectedCount;
            SessionGeneration = sessionGeneration;
            GamePointer = gamePointer;
            StoragePointer = storagePointer;
        }
    }

    public readonly struct CandidateSimRequest
    {
        public long RequestId { get; }
        public CandidateRequestKind Kind { get; }
        public string CandidateKey { get; }
        public long SessionGeneration { get; }

        public CandidateSimRequest(long requestId, CandidateRequestKind kind, string candidateKey, long sessionGeneration)
        {
            RequestId = requestId;
            Kind = kind;
            CandidateKey = candidateKey ?? "";
            SessionGeneration = sessionGeneration;
        }
    }

    public sealed class ActiveSoloCandidate
    {
        public string CandidateKey { get; init; } = "";
        public long SessionGeneration { get; init; }
        public ulong PrimaryEntityRaw { get; init; }
        public List<ulong> DerivativeEntityRaws { get; } = new List<ulong>();
        public bool PrimaryWasAlive { get; set; }
        public bool PrimaryDeadOrGone { get; set; }
        public int DerivativesObserved { get; set; }
        public int DerivativesDestroyed { get; set; }
    }

    /// <summary>
    /// Pure-managed state machine enforcing confirmed-ready offline gating, single-consumption,
    /// world/session generation binding, solo active cap (max 1), and isolated entity cleanup.
    /// </summary>
    public sealed class CandidateSandboxStateMachine
    {
        private readonly HashSet<long> _consumedRequestIds = new HashSet<long>();
        private readonly Dictionary<string, string> _candidateStates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public long CurrentSessionGeneration { get; private set; }
        public IntPtr BoundGamePointer { get; private set; }
        public IntPtr BoundStoragePointer { get; private set; }
        public ActiveSoloCandidate ActiveSolo { get; private set; }
        public bool HasAnyActiveSolo => ActiveSolo != null;

        public CandidateSandboxStateMachine()
        {
            ResetStatesToUntested();
        }

        private void ResetStatesToUntested()
        {
            _candidateStates.Clear();
            foreach (CandidateSpec spec in CandidateRegistry.Candidates)
            {
                _candidateStates[spec.Key] = "untested";
            }
        }

        public void ResetForNewSession(long newGeneration, IntPtr gamePointer, IntPtr storagePointer)
        {
            CurrentSessionGeneration = newGeneration;
            BoundGamePointer = gamePointer;
            BoundStoragePointer = storagePointer;
            ActiveSolo = null;
            _consumedRequestIds.Clear();
            ResetStatesToUntested();
        }

        public void BindFramePointers(IntPtr gamePointer, IntPtr storagePointer)
        {
            if (BoundGamePointer == IntPtr.Zero && gamePointer != IntPtr.Zero)
                BoundGamePointer = gamePointer;
            if (BoundStoragePointer == IntPtr.Zero && storagePointer != IntPtr.Zero)
                BoundStoragePointer = storagePointer;
        }

        public bool TryBeginConsumeRequest(
            CandidateSimRequest request,
            CandidateSessionContext context,
            out string rejectReason)
        {
            if (request.RequestId <= 0)
            {
                rejectReason = "invalid-request-id";
                return false;
            }
            if (!_consumedRequestIds.Add(request.RequestId))
            {
                rejectReason = "request-already-consumed";
                return false;
            }
            if (!context.IsConfirmedReady)
            {
                rejectReason = "excavation-mode-not-confirmed-ready";
                return false;
            }
            if (!context.IsOfflineSolo || context.PlayerConnectedCount > 1)
            {
                rejectReason = "non-offline-or-multiplayer-blocked";
                return false;
            }
            if (!context.IsVerifiedFrame)
            {
                rejectReason = "unverified-frame-blocked";
                return false;
            }
            if (context.GamePointer == IntPtr.Zero || context.StoragePointer == IntPtr.Zero)
            {
                rejectReason = "missing-game-or-storage-pointer";
                return false;
            }
            if (request.SessionGeneration != CurrentSessionGeneration || context.SessionGeneration != CurrentSessionGeneration)
            {
                rejectReason = "session-generation-mismatch";
                return false;
            }
            if (BoundGamePointer != IntPtr.Zero && context.GamePointer != BoundGamePointer)
            {
                rejectReason = "cross-world-game-pointer-mismatch";
                return false;
            }
            if (BoundStoragePointer != IntPtr.Zero && context.StoragePointer != BoundStoragePointer)
            {
                rejectReason = "cross-world-storage-pointer-mismatch";
                return false;
            }
            if (request.Kind == CandidateRequestKind.SoloSpawn && ActiveSolo != null)
            {
                rejectReason = "solo-active-cap-reached";
                return false;
            }

            rejectReason = "ok";
            return true;
        }

        public void RecordPreflightResult(PreflightResult result)
        {
            if (result == null || string.IsNullOrWhiteSpace(result.Key)) return;
            if (_candidateStates.TryGetValue(result.Key, out string existing) && existing == "solo_passed")
            {
                if (!result.Passed)
                {
                    _candidateStates[result.Key] = "preflight_fail";
                }
                return;
            }
            _candidateStates[result.Key] = result.Passed ? "preflight_pass" : "preflight_fail";
        }

        public bool RecordSoloSpawned(string key, long sessionGeneration, ulong primaryEntityRaw)
        {
            if (string.IsNullOrWhiteSpace(key) || primaryEntityRaw == 0 || sessionGeneration != CurrentSessionGeneration || ActiveSolo != null)
            {
                return false;
            }

            ActiveSolo = new ActiveSoloCandidate
            {
                CandidateKey = key,
                SessionGeneration = sessionGeneration,
                PrimaryEntityRaw = primaryEntityRaw,
                PrimaryWasAlive = true,
                PrimaryDeadOrGone = false,
            };
            _candidateStates[key] = "solo_active";
            return true;
        }

        public bool RecordDerivativeEntity(ulong entityRaw)
        {
            if (ActiveSolo == null || entityRaw == 0 || entityRaw == ActiveSolo.PrimaryEntityRaw)
            {
                return false;
            }
            if (!ActiveSolo.DerivativeEntityRaws.Contains(entityRaw))
            {
                ActiveSolo.DerivativeEntityRaws.Add(entityRaw);
                ActiveSolo.DerivativesObserved++;
                return true;
            }
            return false;
        }

        public bool IsTrackedEntity(ulong entityRaw)
        {
            if (ActiveSolo == null || entityRaw == 0) return false;
            if (ActiveSolo.PrimaryEntityRaw == entityRaw) return true;
            return ActiveSolo.DerivativeEntityRaws.Contains(entityRaw);
        }

        public bool PruneAndCheckSoloCompleted(
            Func<ulong, bool> entityExists,
            Func<ulong, bool> entityIsAlive,
            out string completedKey)
        {
            completedKey = null;
            if (ActiveSolo == null || entityExists == null || entityIsAlive == null) return false;

            for (int i = ActiveSolo.DerivativeEntityRaws.Count - 1; i >= 0; i--)
            {
                ulong d = ActiveSolo.DerivativeEntityRaws[i];
                if (!entityExists(d) || !entityIsAlive(d))
                {
                    ActiveSolo.DerivativeEntityRaws.RemoveAt(i);
                    ActiveSolo.DerivativesDestroyed++;
                }
            }

            bool primaryAlive = entityExists(ActiveSolo.PrimaryEntityRaw) && entityIsAlive(ActiveSolo.PrimaryEntityRaw);
            if (!primaryAlive)
            {
                ActiveSolo.PrimaryDeadOrGone = true;
            }

            if (ActiveSolo.PrimaryDeadOrGone && ActiveSolo.DerivativeEntityRaws.Count == 0)
            {
                completedKey = ActiveSolo.CandidateKey;
                _candidateStates[completedKey] = "solo_passed";
                ActiveSolo = null;
                return true;
            }

            return false;
        }

        public ulong[] TakeEntitiesToClear(out string clearedKey)
        {
            if (ActiveSolo == null)
            {
                clearedKey = null;
                return Array.Empty<ulong>();
            }

            var list = new List<ulong>(1 + ActiveSolo.DerivativeEntityRaws.Count);
            for (int i = ActiveSolo.DerivativeEntityRaws.Count - 1; i >= 0; i--)
            {
                list.Add(ActiveSolo.DerivativeEntityRaws[i]);
            }
            list.Add(ActiveSolo.PrimaryEntityRaw);

            clearedKey = ActiveSolo.CandidateKey;
            if (ActiveSolo.PrimaryWasAlive)
            {
                _candidateStates[clearedKey] = "solo_passed";
            }
            ActiveSolo = null;
            return list.ToArray();
        }

        public string GetState(string key) =>
            key != null && _candidateStates.TryGetValue(key, out string state) ? state : "unknown";

        public IReadOnlyDictionary<string, string> CreateStateSnapshot() =>
            new Dictionary<string, string>(_candidateStates, StringComparer.OrdinalIgnoreCase);
    }
}
