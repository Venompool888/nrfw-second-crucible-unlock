using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace EchoCombo
{
    internal enum ComboNodeKind
    {
        Move,
        BlinkOut,
        Wait,
        BlinkIn,
    }

    internal enum BlinkPositionMode
    {
        TargetRelative,
        VanishRelative,
        Absolute,
    }

    internal sealed class ComboStep
    {
        internal ComboNodeKind Kind;
        internal string ClipName = "";
        internal long ActionGuid;
        internal double StartSec;
        internal double EndSec;
        internal double Speed = 1.0;
        internal double Duration;
        internal BlinkPositionMode PositionMode = BlinkPositionMode.TargetRelative;
        internal double OffsetX;
        internal double OffsetZ;
        internal bool FaceTarget = true;
        internal double YawDeg;

        internal long StartRaw => EchoComboPolicy.SecondsRaw(StartSec);
        internal long PlayDurationRaw => EchoComboPolicy.SecondsRaw(Math.Max(0.05, (EndSec - StartSec) / Math.Max(0.1, Speed)));
        internal long DurationRaw => EchoComboPolicy.SecondsRaw(Duration);
    }

    internal sealed class ComboRule
    {
        internal int Index;
        internal string Name = "";
        internal bool Enabled = true;
        internal double Chance = 1.0;
        internal double CooldownSeconds = 8.0;
        internal long OpenerGuid => Steps.Length > 0 ? Steps[0].ActionGuid : 0;
        internal ComboStep[] Steps = Array.Empty<ComboStep>();
        internal string Label => "#" + Index + (Name.Length > 0 ? "(" + Name + ")" : "");
    }

    internal sealed class ComboTable
    {
        internal readonly ComboRule[] Rules;
        internal readonly string[] Errors;

        internal ComboTable(ComboRule[] rules, string[] errors)
        {
            Rules = rules;
            Errors = errors;
        }
    }

    internal enum RunCommandKind
    {
        Wait,
        AbortAndEnterHidden,
        HoldHidden,
        ExitHiddenTeleportAndAdvance,
        ExecuteMove,
        Finish,
    }

    internal readonly record struct RunAction(
        RunCommandKind Command,
        int StepIndex,
        long ActionGuid,
        long StartRaw,
        ComboStep BlinkInStep,
        string Reason,
        bool AbortCurrent = false);

    internal sealed class EchoComboRun
    {
        private readonly ComboRule _rule;
        private readonly long _startRaw;
        private long _stepStartRaw;
        private int _index;
        private bool _isHidden;
        private bool _followUpExecuting;
        private bool _finished;

        internal bool IsHidden => _isHidden;
        internal int StepIndex => _index;

        internal EchoComboRun(ComboRule rule, long nowRaw)
        {
            _rule = rule ?? throw new ArgumentNullException(nameof(rule));
            _startRaw = _stepStartRaw = nowRaw;
            _index = 0;
        }

        internal RunAction Tick(long nowRaw, bool alive, bool executingOpenerOrFollowup)
        {
            if (_finished) return new RunAction(RunCommandKind.Finish, _index, 0, 0, null, "already finished");
            if (!alive) return Finish("entity gone");
            if (nowRaw < _stepStartRaw) return Finish("clock went backwards");
            if (_rule.Steps.Length == 0) return Finish("empty combo");

            // Hard safety ceiling so an entity can never get stranded invisible/disabled.
            if (nowRaw - _startRaw > EchoComboPolicy.MaxRunDurationRaw)
                return Finish("combo timed out");

            var step = _rule.Steps[_index];
            long elapsed = nowRaw - _stepStartRaw;

            switch (step.Kind)
            {
                case ComboNodeKind.Move when _index == 0:
                {
                    if (elapsed >= step.PlayDurationRaw)
                    {
                        return AdvanceFrom(nowRaw) with { AbortCurrent = executingOpenerOrFollowup };
                    }
                    // After brief 0.15s grace, if the opener was parried/aborted externally, cancel cleanly.
                    if (elapsed >= EchoComboPolicy.OpenerGraceRaw && !executingOpenerOrFollowup)
                        return Finish("opener interrupted");
                    return new RunAction(RunCommandKind.Wait, _index, step.ActionGuid, step.StartRaw, null, null);
                }

                case ComboNodeKind.BlinkOut:
                {
                    if (!_isHidden)
                    {
                        _isHidden = true;
                        AdvanceStepIndexOnly(nowRaw);
                        return new RunAction(RunCommandKind.AbortAndEnterHidden, _index, 0, 0, null, null);
                    }
                    return AdvanceFrom(nowRaw);
                }

                case ComboNodeKind.Wait:
                {
                    if (elapsed >= step.DurationRaw)
                        return AdvanceFrom(nowRaw);
                    return new RunAction(
                        _isHidden ? RunCommandKind.HoldHidden : RunCommandKind.Wait,
                        _index, 0, 0, null, null);
                }

                case ComboNodeKind.BlinkIn:
                {
                    _isHidden = false;
                    // Advance past blink_in so a subsequent Move starts on the exact same tick without an AI gap.
                    bool hasMore = _index + 1 < _rule.Steps.Length;
                    long followGuid = 0;
                    long followStart = 0;
                    if (hasMore)
                    {
                        _index++;
                        _stepStartRaw = nowRaw;
                        var nextStep = _rule.Steps[_index];
                        if (nextStep.Kind == ComboNodeKind.Move)
                        {
                            _followUpExecuting = true;
                            followGuid = nextStep.ActionGuid;
                            followStart = nextStep.StartRaw;
                        }
                        else
                        {
                            _followUpExecuting = false;
                        }
                    }
                    else
                    {
                        _finished = true;
                    }
                    return new RunAction(
                        RunCommandKind.ExitHiddenTeleportAndAdvance,
                        _index,
                        followGuid,
                        followStart,
                        step,
                        hasMore ? null : "done");
                }

                case ComboNodeKind.Move:
                {
                    if (!_followUpExecuting)
                    {
                        _followUpExecuting = true;
                        _stepStartRaw = nowRaw;
                        return new RunAction(RunCommandKind.ExecuteMove, _index, step.ActionGuid, step.StartRaw, null, null);
                    }
                    if (elapsed >= step.PlayDurationRaw)
                    {
                        return AdvanceFrom(nowRaw) with { AbortCurrent = executingOpenerOrFollowup };
                    }
                    if (elapsed >= EchoComboPolicy.FollowUpGraceRaw && !executingOpenerOrFollowup)
                    {
                        if (_index + 1 < _rule.Steps.Length)
                            return AdvanceFrom(nowRaw);
                        return Finish("done");
                    }
                    return new RunAction(
                        _isHidden ? RunCommandKind.HoldHidden : RunCommandKind.Wait,
                        _index, step.ActionGuid, step.StartRaw, null, null);
                }

                default:
                    return Finish("unsupported step");
            }
        }

        private void AdvanceStepIndexOnly(long nowRaw)
        {
            if (_index + 1 < _rule.Steps.Length)
            {
                _index++;
                _stepStartRaw = nowRaw;
                _followUpExecuting = false;
            }
        }

        private RunAction AdvanceFrom(long nowRaw)
        {
            if (_index + 1 >= _rule.Steps.Length)
                return Finish("done");

            _index++;
            _stepStartRaw = nowRaw;
            _followUpExecuting = false;

            var next = _rule.Steps[_index];
            if (next.Kind == ComboNodeKind.BlinkOut)
            {
                _isHidden = true;
                if (_index + 1 < _rule.Steps.Length)
                {
                    _index++;
                    _stepStartRaw = nowRaw;
                }
                return new RunAction(RunCommandKind.AbortAndEnterHidden, _index, 0, 0, null, null);
            }
            if (next.Kind == ComboNodeKind.BlinkIn)
            {
                _isHidden = false;
                bool hasMore = _index + 1 < _rule.Steps.Length;
                long followGuid = 0;
                long followStart = 0;
                if (hasMore)
                {
                    _index++;
                    _stepStartRaw = nowRaw;
                    var afterBlink = _rule.Steps[_index];
                    if (afterBlink.Kind == ComboNodeKind.Move)
                    {
                        _followUpExecuting = true;
                        followGuid = afterBlink.ActionGuid;
                        followStart = afterBlink.StartRaw;
                    }
                }
                else
                {
                    _finished = true;
                }
                return new RunAction(RunCommandKind.ExitHiddenTeleportAndAdvance, _index, followGuid, followStart, next, hasMore ? null : "done");
            }
            if (next.Kind == ComboNodeKind.Move)
            {
                _followUpExecuting = true;
                return new RunAction(RunCommandKind.ExecuteMove, _index, next.ActionGuid, next.StartRaw, null, null);
            }
            return new RunAction(_isHidden ? RunCommandKind.HoldHidden : RunCommandKind.Wait, _index, 0, 0, null, null);
        }

        private RunAction Finish(string reason)
        {
            _finished = true;
            return new RunAction(RunCommandKind.Finish, _index, 0, 0, null, reason);
        }
    }

    // One queue per owning game; only the end-of-frame hook drains it.
    internal sealed class PendingRestores<T>
    {
        internal const int MaxAttempts = 5;
        private readonly Dictionary<ulong, (T State, int Attempts)> _entries = new();
        internal int Count => _entries.Count;
        internal bool Contains(ulong entity) => _entries.ContainsKey(entity);
        internal void Add(ulong entity, T state) => _entries.TryAdd(entity, (state, 0));

        internal void Drain(Func<T, bool> restore, Action<T> exhausted)
        {
            foreach (var entity in new List<ulong>(_entries.Keys))
            {
                var (state, attempts) = _entries[entity];
                if (restore(state)) _entries.Remove(entity);
                else if (++attempts == MaxAttempts)
                {
                    _entries.Remove(entity);
                    exhausted(state);
                }
                else _entries[entity] = (state, attempts);
            }
        }
    }

    internal static class EchoComboPolicy
    {
        // null on either side means the action-layer request could not be read safely: never treat it as a match.
        internal static bool SameExecution(long expectedGuid, long layerGuid, int? savedRequest, int? currentRequest) =>
            savedRequest.HasValue && currentRequest.HasValue && savedRequest.Value == currentRequest.Value && expectedGuid == layerGuid;

        // ActionLayer metadata: Invalid=-1, Base=0, Action=1 (T-012). CurrentExecutionRequestId is read as a raw int
        // buffer indexed by layer, so a game update that moves the layer outside the audited slots must not read past it.
        internal const int RequestLayerSlots = 2;
        internal static bool IsValidRequestLayer(int layer) => layer >= 0 && layer < RequestLayerSlots;

        internal static bool AllowsSimulation(bool? offline) => offline == true;

        internal static void RestoreSaved<T>(ref T? saved, Action<T> restore) where T : struct
        {
            if (!saved.HasValue) return;
            restore(saved.Value);
            saved = null;
        }

        // restoreIfOwned writes the saved value only when the live value is still the one we wrote and returns
        // whether it wrote. Either way ownership is relinquished; a throw (component unavailable) keeps it for a retry.
        internal static bool RestoreOwned<T>(ref T? saved, Func<T, bool> restoreIfOwned) where T : struct
        {
            if (!saved.HasValue) return false;
            bool wrote = restoreIfOwned(saved.Value);
            saved = null;
            return wrote;
        }

        // Pending restores are keyed by the owning game's native pointer; every other key belongs to a finished session.
        internal static int RemoveOtherKeys<TKey, TValue>(Dictionary<TKey, TValue> map, TKey keep)
        {
            if (map.Count == 0) return 0;
            List<TKey> stale = null;
            var cmp = EqualityComparer<TKey>.Default;
            foreach (var key in map.Keys) if (!cmp.Equals(key, keep)) (stale ??= new List<TKey>()).Add(key);
            if (stale == null) return 0;
            foreach (var key in stale) map.Remove(key);
            return stale.Count;
        }

        // Fallback scene scan for hidden views the EntityViewTracker could not resolve:
        // runs on the first unresolved frame, then at most once per interval. Reset the counter to 0 when nothing is hidden.
        internal const int ViewRescanIntervalFrames = 30;
        internal static bool TakeViewRescan(ref int framesUntilScan)
        {
            if (--framesUntilScan > 0) return false;
            framesUntilScan = ViewRescanIntervalFrames;
            return true;
        }

        // Blink VFX prefab loading gives up after every key failed; a world reset allows a few fresh attempts per run.
        internal const int MaxVfxRetries = 3;

        // The plugin log is appended to across runs; move it aside at startup once it grows past this size.
        internal const long MaxLogBytes = 2L * 1024 * 1024;
        internal static bool ShouldRotateLog(long currentBytes) => currentBytes > MaxLogBytes;

        internal static void HideEnabled<T>(IEnumerable<T> items, List<T> changed, Func<T, bool> enabled, Action<T> disable)
        {
            foreach (var item in items)
            {
                if (!enabled(item)) continue;
                disable(item);
                changed.Add(item);
            }
        }

        internal const string ConfigFileName = "NRFWEchoCombos.json";
        internal const string LogFileName = "NRFWEchoCombo.log";
        internal const int MaxNodesPerCombo = 16;
        internal const int MaxCombos = 32;

        internal const long EchoKnightBossNpc = 790324362694538264L;
        internal const long EchoKnightPlagueBossNpc = 3396401964116667469L;

        internal const long OpenerGraceRaw = 9830L;        // ~0.15s
        internal const long FollowUpGraceRaw = 16384L;     // 0.25s
        internal const long MaxRunDurationRaw = 25L << 16; // 25s hard safety ceiling
        // Keep hidden Echo Knight at ground height (0m offset) so Boss camera never pulls up into the sky.
        internal const double ParkHeightMeters = 0.0;

        internal const float DefaultBlinkVfxScale = 1.45f;
        internal const float BlinkVfxLifetimeSeconds = 3.5f;
        // teleportSourceView / teleportTargetView child emitters already sit at localPosition.y = 1.0m.
        internal const float BlinkVfxHeightOffset = 0.0f;

        // Verified catalog.bin Addressables keys for Blink smoke + bright flash + Wwise SoundHost.
        internal static readonly string[] BlinkOutVfxKeys =
        {
            "pooled_prefab_3e6482e0d1d73d643a393d43a6d7c335",
            "Assets/AddressableAssets/quantumPrefabs/magic/teleportSourceView.prefab",
        };

        internal static readonly string[] BlinkInVfxKeys =
        {
            "pooled_prefab_ff158aabee4dac7468cd42f2ae551e16",
            "Assets/AddressableAssets/quantumPrefabs/magic/teleportTargetView.prefab",
        };

        internal sealed record HookContract(string TypeName, string MethodName, string ReturnType, string[] ParamTypes);

        internal static readonly HookContract[] Hooks =
        {
            new("Il2CppQuantum.MeleeAttackDataBase", "Execute", "System.Boolean", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }),
            new("Il2CppQuantum.AnimatedActionData", "Execute", "System.Boolean", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }),
            new("Il2CppQuantum.EndOfFrameSystem", "Update", "System.Void", new[] { "Il2CppQuantum.Frame" }),
        };

        // Verified from public build 22928553 enemies.json (npcEchoKnightBoss / npcEchoKnightBossPlagueSystem).
        private static readonly Dictionary<string, (long Guid, double DefaultDuration)> ClipToActionMap =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["attackDashForwardD1Step"] = (2814110073010214213L, 4.33),
                ["attackDashForwardD2ndStep"] = (1092255883855576134L, 4.65),
                ["attackSwipeTripleA1stStep"] = (2908228002438339425L, 5.98),
                ["attackSwipeTripleA2ndStep"] = (3148260221880196996L, 5.27),
                ["attackB"] = (2347234728323546403L, 7.43),
                ["attackSideStepC1stStep"] = (2609774486492414384L, 6.17),
                ["attackSideStepC2ndStepWithRM"] = (2452810073701474418L, 5.83),
                ["attackAoEE"] = (2209306885487320688L, 5.00),
                ["quickStepBackG"] = (993830931739073798L, 1.48),
                ["abilityA1stStep"] = (895915824571494626L, 8.93),
                ["abilityA2stStep"] = (3073357262319988442L, 4.90),
                ["abilityB"] = (1474956333765437885L, 6.78),
                ["tauntShort"] = (2653262915339319819L, 3.42),
                ["deathSpiderHorseRider"] = (2918908058815642059L, 4.55),
            };

        internal static bool IsEchoKnightNpc(long npcGuid) =>
            npcGuid == EchoKnightBossNpc || npcGuid == EchoKnightPlagueBossNpc;

        internal static bool TryResolveActionGuid(string clipName, out long guid, out double defaultDuration)
        {
            guid = 0;
            defaultDuration = 0;
            if (string.IsNullOrWhiteSpace(clipName)) return false;
            if (!ClipToActionMap.TryGetValue(clipName.Trim(), out var info)) return false;
            guid = info.Guid;
            defaultDuration = info.DefaultDuration;
            return true;
        }

        internal static long SecondsRaw(double seconds) => (long)Math.Round(seconds * 65536.0);

        internal static bool CooldownElapsed(long lastEndRaw, long nowRaw, double cooldownSeconds)
        {
            if (lastEndRaw == 0 || nowRaw < lastEndRaw) return true;
            if (cooldownSeconds <= 0) return true;
            return nowRaw - lastEndRaw >= SecondsRaw(cooldownSeconds);
        }

        // Deterministic hash of (entity, sim time) so game RNG is never mutated.
        internal static bool ShouldTrigger(ulong entityRaw, long nowRaw, double chance)
        {
            if (chance <= 0) return false;
            if (chance >= 1.0) return true;
            ulong z = entityRaw ^ unchecked((ulong)nowRaw);
            z = unchecked(z + 0x9E3779B97F4A7C15UL);
            z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
            z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
            z ^= z >> 31;
            double unit = (z & 0xFFFFFFUL) / (double)0x1000000UL;
            return unit < chance;
        }

        internal static (double X, double Z, double YawRad) ComputeBlinkLanding(
            ComboStep step,
            double vanishX,
            double vanishZ,
            double vanishYawRad,
            double targetX,
            double targetZ,
            double targetFwdX,
            double targetFwdZ)
        {
            double fwdLen = Math.Sqrt(targetFwdX * targetFwdX + targetFwdZ * targetFwdZ);
            double fx = fwdLen > 1e-4 ? targetFwdX / fwdLen : 0.0;
            double fz = fwdLen > 1e-4 ? targetFwdZ / fwdLen : -1.0;
            // Left-handed Y-up right vector for forward (fx, fz): (fz, -fx).
            // Matches 3D Studio convention where target faces -Z (0,-1): behind = +Z, left = +X.
            double rx = fz;
            double rz = -fx;

            double landX;
            double landZ;
            switch (step.PositionMode)
            {
                case BlinkPositionMode.TargetRelative:
                    landX = targetX - fx * step.OffsetZ - rx * step.OffsetX;
                    landZ = targetZ - fz * step.OffsetZ - rz * step.OffsetX;
                    break;
                case BlinkPositionMode.VanishRelative:
                {
                    double c = Math.Cos(vanishYawRad);
                    double s = Math.Sin(vanishYawRad);
                    landX = vanishX + step.OffsetX * c + step.OffsetZ * s;
                    landZ = vanishZ - step.OffsetX * s + step.OffsetZ * c;
                    break;
                }
                case BlinkPositionMode.Absolute:
                    landX = step.OffsetX;
                    landZ = step.OffsetZ;
                    break;
                default:
                    landX = targetX;
                    landZ = targetZ;
                    break;
            }

            double yawRad;
            if (step.FaceTarget)
            {
                double dx = targetX - landX;
                double dz = targetZ - landZ;
                yawRad = (dx * dx + dz * dz) > 1e-6 ? Math.Atan2(dx, dz) : vanishYawRad;
            }
            else
            {
                yawRad = step.YawDeg * (Math.PI / 180.0);
            }

            return (landX, landZ, yawRad);
        }

        internal static (long X, long Y, long Z, long W) YawToQuaternionRaw(double yawRad)
        {
            double half = yawRad * 0.5;
            long y = (long)Math.Round(Math.Sin(half) * 65536.0);
            long w = (long)Math.Round(Math.Cos(half) * 65536.0);
            return (0L, y, 0L, w);
        }

        internal static ComboTable ParseConfig(string json)
        {
            var rules = new List<ComboRule>();
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(json))
            {
                errors.Add("config json is empty");
                return new ComboTable(Array.Empty<ComboRule>(), errors.ToArray());
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(json, new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip,
                });
            }
            catch (JsonException ex)
            {
                errors.Add("invalid json: " + ex.Message);
                return new ComboTable(Array.Empty<ComboRule>(), errors.ToArray());
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    errors.Add("root json must be an object");
                    return new ComboTable(Array.Empty<ComboRule>(), errors.ToArray());
                }

                if (root.TryGetProperty("combos", out var combosEl))
                {
                    if (combosEl.ValueKind != JsonValueKind.Array)
                    {
                        errors.Add("combos must be an array");
                    }
                    else
                    {
                        int idx = 1;
                        foreach (var item in combosEl.EnumerateArray())
                        {
                            if (rules.Count >= MaxCombos)
                            {
                                errors.Add("max combos exceeded (" + MaxCombos + ")");
                                break;
                            }
                            if (TryParseRule(item, idx++, out var rule, out string err))
                            {
                                if (rule.Enabled) rules.Add(rule);
                            }
                            else
                            {
                                errors.Add(err);
                            }
                        }
                    }
                }
                else if (root.TryGetProperty("nodes", out _))
                {
                    if (TryParseRule(root, 1, out var rule, out string err))
                    {
                        if (rule.Enabled) rules.Add(rule);
                    }
                    else
                    {
                        errors.Add(err);
                    }
                }
                else
                {
                    errors.Add("json must contain 'combos' array or a single studio 'nodes' array");
                }
            }

            return new ComboTable(rules.ToArray(), errors.ToArray());
        }

        private static bool TryParseRule(JsonElement obj, int index, out ComboRule rule, out string error)
        {
            rule = null;
            error = null;
            if (obj.ValueKind != JsonValueKind.Object)
            {
                error = $"combo #{index}: entry must be an object";
                return false;
            }

            string name = obj.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                ? (nameEl.GetString() ?? "").Trim()
                : $"combo-{index}";
            bool enabled = !obj.TryGetProperty("enabled", out var enEl) || ReadBool(enEl, true, out enabled) && enabled;
            if (obj.TryGetProperty("enabled", out var enCheck) && enCheck.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                error = $"combo #{index}({name}): enabled must be boolean";
                return false;
            }

            double chance = 1.0;
            if (obj.TryGetProperty("chance", out var chEl))
            {
                if (chEl.ValueKind != JsonValueKind.Number || !chEl.TryGetDouble(out chance) || chance < 0 || chance > 1.0)
                {
                    error = $"combo #{index}({name}): chance must be in 0..1";
                    return false;
                }
            }

            double cooldown = 8.0;
            if (obj.TryGetProperty("cooldownSeconds", out var cdEl))
            {
                if (cdEl.ValueKind != JsonValueKind.Number || !cdEl.TryGetDouble(out cooldown) || cooldown < 0 || cooldown > 600)
                {
                    error = $"combo #{index}({name}): cooldownSeconds must be in 0..600";
                    return false;
                }
            }

            if (!obj.TryGetProperty("nodes", out var nodesEl) || nodesEl.ValueKind != JsonValueKind.Array)
            {
                error = $"combo #{index}({name}): nodes array is required";
                return false;
            }

            var steps = new List<ComboStep>();
            int nodeIdx = 0;
            foreach (var nodeEl in nodesEl.EnumerateArray())
            {
                nodeIdx++;
                if (nodeEl.ValueKind != JsonValueKind.Object)
                {
                    error = $"combo #{index}({name}) node #{nodeIdx}: must be an object";
                    return false;
                }
                if (nodeEl.TryGetProperty("enabled", out var nodeEnEl))
                {
                    if (!ReadBool(nodeEnEl, true, out bool nodeEnabled))
                    {
                        error = $"combo #{index}({name}) node #{nodeIdx}: enabled must be boolean";
                        return false;
                    }
                    if (!nodeEnabled) continue;
                }
                if (steps.Count >= MaxNodesPerCombo)
                {
                    error = $"combo #{index}({name}): exceeds max {MaxNodesPerCombo} enabled nodes";
                    return false;
                }
                if (!TryParseStep(nodeEl, out var step, out string stepErr))
                {
                    error = $"combo #{index}({name}) node #{nodeIdx}: {stepErr}";
                    return false;
                }
                steps.Add(step);
            }

            if (steps.Count == 0)
            {
                error = $"combo #{index}({name}): no enabled nodes";
                return false;
            }
            if (steps[0].Kind != ComboNodeKind.Move)
            {
                error = $"combo #{index}({name}): first enabled node must be 'move' opener";
                return false;
            }

            rule = new ComboRule
            {
                Index = index,
                Name = name,
                Enabled = enabled,
                Chance = chance,
                CooldownSeconds = cooldown,
                Steps = steps.ToArray(),
            };
            return true;
        }

        private static bool TryParseStep(JsonElement el, out ComboStep step, out string error)
        {
            step = null;
            error = null;
            if (!el.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String)
            {
                error = "missing string type";
                return false;
            }
            string type = (typeEl.GetString() ?? "").Trim();
            switch (type)
            {
                case "move":
                {
                    string clip = el.TryGetProperty("clipName", out var clipEl) && clipEl.ValueKind == JsonValueKind.String
                        ? (clipEl.GetString() ?? "").Trim()
                        : "";
                    long guid = 0;
                    double defaultDur = 5.0;
                    if (!string.IsNullOrEmpty(clip))
                    {
                        if (!TryResolveActionGuid(clip, out guid, out defaultDur))
                        {
                            error = $"unknown or unmapped Echo Knight clipName '{clip}'";
                            return false;
                        }
                    }
                    if (el.TryGetProperty("actionGuid", out var guidEl))
                    {
                        if (!TryReadGuid(guidEl, out guid) || guid <= 0)
                        {
                            error = "invalid actionGuid";
                            return false;
                        }
                    }
                    if (guid <= 0)
                    {
                        error = "move requires mapped clipName or positive actionGuid";
                        return false;
                    }

                    double startSec = 0;
                    if (el.TryGetProperty("startSec", out var sEl) && !TryReadRange(sEl, 0, 60, out startSec))
                    {
                        error = "invalid startSec";
                        return false;
                    }
                    double endSec = defaultDur;
                    if (el.TryGetProperty("endSec", out var eEl) && !TryReadRange(eEl, 0.01, 60, out endSec))
                    {
                        error = "invalid endSec";
                        return false;
                    }
                    if (endSec <= startSec + 0.02)
                    {
                        error = "endSec must be greater than startSec";
                        return false;
                    }
                    double speed = 1.0;
                    if (el.TryGetProperty("speed", out var spEl) && !TryReadRange(spEl, 0.1, 4.0, out speed))
                    {
                        error = "invalid speed";
                        return false;
                    }
                    step = new ComboStep
                    {
                        Kind = ComboNodeKind.Move,
                        ClipName = clip,
                        ActionGuid = guid,
                        StartSec = startSec,
                        EndSec = endSec,
                        Speed = speed,
                    };
                    return true;
                }

                case "blink_out":
                {
                    double vfxDur = 0.22;
                    if (el.TryGetProperty("vfxDuration", out var vEl) && !TryReadRange(vEl, 0, 5.0, out vfxDur))
                    {
                        error = "invalid vfxDuration";
                        return false;
                    }
                    step = new ComboStep { Kind = ComboNodeKind.BlinkOut, Duration = vfxDur };
                    return true;
                }

                case "wait":
                {
                    double dur = 1.0;
                    if (el.TryGetProperty("duration", out var dEl) && !TryReadRange(dEl, 0.05, 15.0, out dur))
                    {
                        error = "wait duration must be in 0.05..15";
                        return false;
                    }
                    step = new ComboStep { Kind = ComboNodeKind.Wait, Duration = dur };
                    return true;
                }

                case "blink_in":
                {
                    var mode = BlinkPositionMode.TargetRelative;
                    if (el.TryGetProperty("positionMode", out var pmEl))
                    {
                        if (pmEl.ValueKind != JsonValueKind.String) { error = "positionMode must be string"; return false; }
                        string pm = (pmEl.GetString() ?? "").Trim();
                        switch (pm)
                        {
                            case "target_relative": mode = BlinkPositionMode.TargetRelative; break;
                            case "vanish_relative": mode = BlinkPositionMode.VanishRelative; break;
                            case "absolute": mode = BlinkPositionMode.Absolute; break;
                            default:
                                // Reject only this combo; never fall back to the built-in test combo.
                                error = $"unknown positionMode '{pm}' (expected target_relative, vanish_relative or absolute)";
                                return false;
                        }
                    }
                    double ox = 0, oz = 2.8, yawDeg = 0, vfxDur = 0.22;
                    if (el.TryGetProperty("offsetX", out var oxEl) && !TryReadRange(oxEl, -50, 50, out ox)) { error = "invalid offsetX"; return false; }
                    if (el.TryGetProperty("offsetZ", out var ozEl) && !TryReadRange(ozEl, -50, 50, out oz)) { error = "invalid offsetZ"; return false; }
                    if (el.TryGetProperty("yawDeg", out var yEl) && !TryReadRange(yEl, -360, 360, out yawDeg)) { error = "invalid yawDeg"; return false; }
                    if (el.TryGetProperty("vfxDuration", out var vEl) && !TryReadRange(vEl, 0, 5.0, out vfxDur)) { error = "invalid vfxDuration"; return false; }
                    bool faceTarget = true;
                    if (el.TryGetProperty("faceTarget", out var ftEl) && !ReadBool(ftEl, true, out faceTarget)) { error = "faceTarget must be boolean"; return false; }
                    step = new ComboStep
                    {
                        Kind = ComboNodeKind.BlinkIn,
                        PositionMode = mode,
                        OffsetX = ox,
                        OffsetZ = oz,
                        FaceTarget = faceTarget,
                        YawDeg = yawDeg,
                        Duration = vfxDur,
                    };
                    return true;
                }

                default:
                    error = $"unknown node type '{type}'";
                    return false;
            }
        }

        private static bool ReadBool(JsonElement el, bool fallback, out bool value)
        {
            if (el.ValueKind == JsonValueKind.True) { value = true; return true; }
            if (el.ValueKind == JsonValueKind.False) { value = false; return true; }
            value = fallback;
            return false;
        }

        private static bool TryReadRange(JsonElement el, double min, double max, out double value)
        {
            value = 0;
            return el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out value) && !double.IsNaN(value) && value >= min && value <= max;
        }

        private static bool TryReadGuid(JsonElement el, out long guid)
        {
            guid = 0;
            if (el.ValueKind == JsonValueKind.Number) return el.TryGetInt64(out guid);
            if (el.ValueKind == JsonValueKind.String)
                return long.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out guid);
            return false;
        }

        internal static string DefaultConfigJson => @"{
  ""schemaVersion"": 1,
  ""combos"": [
    {
      ""name"": ""测试"",
      ""enabled"": true,
      ""chance"": 1.0,
      ""cooldownSeconds"": 8.0,
      ""arena"": {
        ""startPos"": { ""x"": 0, ""z"": -3, ""yawDeg"": 0 },
        ""targetPos"": { ""x"": 0, ""z"": 3 }
      },
      ""nodes"": [
        {
          ""id"": ""move_28_5qpu"",
          ""type"": ""move"",
          ""enabled"": true,
          ""clipName"": ""attackDashForwardD1Step"",
          ""label"": ""疾冲突刺 · 一段"",
          ""startSec"": 0,
          ""endSec"": 1.687,
          ""speed"": 1,
          ""blendIn"": 0.16,
          ""rootMotion"": ""carry"",
          ""yawOffsetDeg"": 0
        },
        {
          ""id"": ""blink_out_29_3n64"",
          ""type"": ""blink_out"",
          ""enabled"": true,
          ""label"": ""闪现消失"",
          ""vfxDuration"": 0.22,
          ""vfxStyle"": ""echo_void"",
          ""leaveGhost"": true
        },
        {
          ""id"": ""wait_30_xyv4"",
          ""type"": ""wait"",
          ""enabled"": true,
          ""label"": ""潜伏等待"",
          ""duration"": 1,
          ""visibleBehavior"": ""hold_pose""
        },
        {
          ""id"": ""blink_in_31_b94q"",
          ""type"": ""blink_in"",
          ""enabled"": true,
          ""label"": ""闪现现身"",
          ""vfxDuration"": 0.22,
          ""vfxStyle"": ""echo_void"",
          ""positionMode"": ""target_relative"",
          ""offsetX"": 0,
          ""offsetZ"": 1.8,
          ""faceTarget"": true,
          ""yawDeg"": 0
        },
        {
          ""id"": ""move_35_v8eb"",
          ""type"": ""move"",
          ""enabled"": true,
          ""clipName"": ""attackSwipeTripleA1stStep"",
          ""label"": ""三连横扫 · 一段"",
          ""startSec"": 0.45,
          ""endSec"": 5.98,
          ""speed"": 1,
          ""blendIn"": 0.16,
          ""rootMotion"": ""carry"",
          ""yawOffsetDeg"": 0
        }
      ]
    }
  ]
}
";
    }
}
