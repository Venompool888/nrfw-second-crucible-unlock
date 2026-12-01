using System;
using System.Globalization;
using System.Text;
using System.Threading;

namespace CrucibleUnlock
{
    // T-043. Online, the private trial assets in a Frame are rebuilt copies: every
    // Frame.Serialize (MoonOverrideSerialize, for example when this peer serves a
    // snapshot) and every received snapshot recreates each DynamicAssetDB asset with
    // equal content but a new native object. Simulation decisions therefore compare
    // CONTENT read from the Frame passed to the callback. They never use native object
    // identity, Unity view readiness, wall-clock time or caches keyed by a pointer.
    // This file is pure managed code so the rule can be tested without the game.
    public enum TrialFrameReadiness { Absent = 0, Ready = 1, Foreign = 2 }

    public enum TrialExistingAssetDecision { Create = 0, Accept = 1, Collision = 2 }

    public sealed class TrialContentOptions
    {
        public static readonly TrialContentOptions Strict = new TrialContentOptions(true, "strict");
        // Chosen only by the OnInit online-copy self-test, when the asset serializer is
        // shown not to keep AssetObject.Path. The serializer is part of the game build,
        // so every peer on the same build makes the same choice before the first frame.
        public static readonly TrialContentOptions WithoutPath = new TrialContentOptions(false, "without-path");
        private TrialContentOptions(bool comparePath, string name) { ComparePath = comparePath; Name = name; }
        public bool ComparePath { get; }
        public string Name { get; }
    }

    public sealed class TrialPlaylistEntryContent
    {
        public bool RandomizedFromType;
        public int FloorType;
        public long SpecificFloor;
        public long[] Nuggets; // null when the native array is missing
    }

    public sealed class TrialPlaylistContent
    {
        public bool IsPlaylist = true; // false: an asset with the GUID exists but is not a playlist
        public long Guid;
        public string Path;
        public int PlaylistType;
        public long SpawnPoint;
        public bool DisableLootDrops, DisableHealingItemsUsage, DisableExperienceGain;
        public int RespiteX, RespiteY;
        public TrialPlaylistEntryContent[] Entries; // null when the native list is missing
    }

    public sealed class TrialPlaylistEntrySpec
    {
        public bool RandomizedFromType;
        public int FloorType;
        // The native reward entry is copied from the second-trial template; only its
        // randomized reward shape is required, as before T-043.
        public bool CheckFloorAndNuggets = true;
        public long SpecificFloor;
        public long[] Nuggets;
    }

    public sealed class TrialPlaylistSpec
    {
        public long Guid;
        public string Path;
        public int PlaylistType;
        public long SpawnPoint;
        public bool DisableLootDrops, DisableHealingItemsUsage, DisableExperienceGain;
        public int RespiteX, RespiteY;
        public TrialPlaylistEntrySpec[] Entries;
    }

    // One restored third-trial profile as seen through the CURRENT Frame: dynamic
    // assets by GUID, and this peer's InstanceDataStorage entries (built by OnInit)
    // resolved through the Frame and compared by GUID.
    public sealed class TrialNpcContent
    {
        public bool NpcPresent;
        public long NpcGuid;
        public string NpcPath;
        public long Host, Controller, Team;
        public long StorageNpcGuid;
        public string StorageNpcPath;
        public long BlockId, BlockNpcGuid;
        public bool ControllerPresent;
        public long ControllerGuid;
        public string ControllerPath;
        public long TreeOwnerGuid;
    }

    public sealed class TrialNpcSpec
    {
        public string Key;
        public long NpcGuid;
        public string NpcPath;
        public long Host, Controller, Team;
        public string ControllerPath;
    }

    public sealed class TrialReadinessResult
    {
        // Not installed, or this game's OnInit did not succeed on this peer. Both are fixed
        // before the first frame of a game; neither is ever set from a simulation callback.
        public static readonly TrialReadinessResult Sealed = new TrialReadinessResult
        {
            State = TrialFrameReadiness.Foreign, Field = "module-unavailable", IsSealed = true,
            Options = TrialContentOptions.Strict
        };
        // The OnInit online-copy self-test failed on a compared field other than Path. The
        // build's asset serializer decides this, so every peer on the same build gets it, and
        // it applies to every Frame (original objects or rebuilt copies alike).
        public static TrialReadinessResult OnlineCopyUnavailable(string field) => new TrialReadinessResult
        {
            State = TrialFrameReadiness.Foreign, Field = "online-copy:" + (field ?? "unknown"),
            Options = TrialContentOptions.Strict
        };
        public TrialFrameReadiness State;
        public string Field;
        public bool IsSealed;
        public TrialContentOptions Options = TrialContentOptions.Strict;
        public TrialPlaylistContent Playlist;
        public long MissingDependency;
        public TrialNpcContent[] Npcs;
        private string _digest;

        // Stable across processes (FNV-1a over invariant text), so two players can
        // compare their log lines. Never derived from object identity.
        public string Digest => _digest ??= TrialFrameReadinessPolicy.Digest(this);
        public string LogKey => IsSealed ? "SEALED" : State + "|" + (Field ?? "");
    }

    public sealed class TrialOnlineCopyCheck
    {
        public bool Ok;
        public bool PathDropped;
        public string Field;
        public TrialContentOptions Options = TrialContentOptions.Strict;
        public TrialReadinessResult Copy;
    }

    public static class TrialFrameReadinessPolicy
    {
        public static TrialFrameReadiness EvaluatePlaylist(TrialPlaylistContent actual, TrialPlaylistSpec spec,
            TrialContentOptions options, out string field)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (actual == null) { field = "asset"; return TrialFrameReadiness.Absent; }
            field = PlaylistMismatch(actual, spec, options ?? TrialContentOptions.Strict);
            return field == null ? TrialFrameReadiness.Ready : TrialFrameReadiness.Foreign;
        }

        public static TrialReadinessResult Evaluate(TrialPlaylistContent playlist, TrialPlaylistSpec spec,
            long missingDependency, TrialNpcContent[] npcs, TrialNpcSpec[] npcSpecs, TrialContentOptions options)
        {
            options ??= TrialContentOptions.Strict;
            var result = new TrialReadinessResult
                { Playlist = playlist, MissingDependency = missingDependency, Npcs = npcs, Options = options };
            result.State = EvaluatePlaylist(playlist, spec, options, out result.Field);
            if (result.State != TrialFrameReadiness.Ready) return result;
            if (missingDependency != 0)
                return Foreign(result, "Dependency:" + missingDependency.ToString(CultureInfo.InvariantCulture));
            int expected = npcSpecs?.Length ?? 0;
            if (expected == 0) return result;
            if (npcs == null || npcs.Length != expected) return Foreign(result, "Npcs.Count");
            for (int i = 0; i < expected; ++i)
            {
                string field = NpcMismatch(npcs[i], npcSpecs[i], options);
                if (field != null) return Foreign(result, field);
            }
            return result;
        }

        public static TrialExistingAssetDecision DecideExisting(TrialFrameReadiness existing) => existing switch
        {
            TrialFrameReadiness.Absent => TrialExistingAssetDecision.Create,
            TrialFrameReadiness.Ready => TrialExistingAssetDecision.Accept,
            _ => TrialExistingAssetDecision.Collision
        };

        // OnInit self-test over asset-serializer copies. On failure the runtime answers
        // Foreign (field=online-copy:...) for EVERY Frame through TrialModuleGate, so the
        // answer never depends on whether a Frame still holds the OnInit originals or
        // rebuilt copies. The single exception is AssetObject.Path: if Path alone does
        // not survive the round trip it is dropped from the predicate (readiness and
        // spawn lookup alike), for every peer on the same build.
        public static TrialOnlineCopyCheck CheckOnlineCopy(Func<TrialContentOptions, TrialReadinessResult> evaluateCopy)
        {
            if (evaluateCopy == null) throw new ArgumentNullException(nameof(evaluateCopy));
            var strict = evaluateCopy(TrialContentOptions.Strict);
            if (strict?.State == TrialFrameReadiness.Ready)
                return new TrialOnlineCopyCheck { Ok = true, Options = TrialContentOptions.Strict, Copy = strict };
            if (strict != null && IsPathField(strict.Field))
            {
                var loose = evaluateCopy(TrialContentOptions.WithoutPath);
                if (loose?.State == TrialFrameReadiness.Ready)
                    return new TrialOnlineCopyCheck
                        { Ok = true, PathDropped = true, Field = strict.Field, Options = TrialContentOptions.WithoutPath, Copy = loose };
                return new TrialOnlineCopyCheck { Field = loose?.Field ?? strict.Field, Copy = loose };
            }
            return new TrialOnlineCopyCheck { Field = strict?.Field ?? "copy-missing", Copy = strict };
        }

        public static bool IsPathField(string field) =>
            field != null && (field == "Path" || field.EndsWith(".Path", StringComparison.Ordinal));

        private static TrialReadinessResult Foreign(TrialReadinessResult result, string field)
        {
            result.State = TrialFrameReadiness.Foreign;
            result.Field = field;
            return result;
        }

        private static string PlaylistMismatch(TrialPlaylistContent a, TrialPlaylistSpec s, TrialContentOptions o)
        {
            if (!a.IsPlaylist) return "Type";
            if (a.Guid != s.Guid) return "Guid";
            if (o.ComparePath && !string.Equals(a.Path, s.Path, StringComparison.Ordinal)) return "Path";
            if (a.PlaylistType != s.PlaylistType) return "PlaylistType";
            if (a.SpawnPoint != s.SpawnPoint) return "SpawnPoint";
            if (a.DisableLootDrops != s.DisableLootDrops) return "DisableLootDrops";
            if (a.DisableHealingItemsUsage != s.DisableHealingItemsUsage) return "DisableHealingItemsUsage";
            if (a.DisableExperienceGain != s.DisableExperienceGain) return "DisableExperienceGain";
            if (a.RespiteX != s.RespiteX || a.RespiteY != s.RespiteY) return "RespiteRoomRange";
            if (a.Entries == null || s.Entries == null || a.Entries.Length != s.Entries.Length) return "Entries.Count";
            for (int i = 0; i < s.Entries.Length; ++i)
            {
                var e = a.Entries[i];
                var x = s.Entries[i];
                string at = "Entries[" + i.ToString(CultureInfo.InvariantCulture) + "]";
                if (e == null) return at;
                if (e.RandomizedFromType != x.RandomizedFromType) return at + ".RandomizedFromType";
                if (e.FloorType != x.FloorType) return at + ".FloorType";
                if (!x.CheckFloorAndNuggets) continue;
                if (e.SpecificFloor != x.SpecificFloor) return at + ".SpecificFloor";
                if (e.Nuggets == null || x.Nuggets == null || e.Nuggets.Length != x.Nuggets.Length) return at + ".Nuggets.Count";
                for (int j = 0; j < x.Nuggets.Length; ++j)
                    if (e.Nuggets[j] != x.Nuggets[j])
                        return at + ".Nuggets[" + j.ToString(CultureInfo.InvariantCulture) + "]";
            }
            return null;
        }

        // The Frame's own NpcData asset for one profile. Shared by the readiness check and by
        // the spawn lookup (EnemyRestorationRuntime.TryGetNpc), so both apply the same
        // predicate under the same OnInit-chosen options (T-043: Path may be dropped).
        public static string NpcAssetMismatch(TrialNpcContent a, TrialNpcSpec s, TrialContentOptions o)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            o ??= TrialContentOptions.Strict;
            if (a == null || !a.NpcPresent) return "Npc[" + s.Key + "]";
            if (a.NpcGuid != s.NpcGuid) return "Npc[" + s.Key + "].Guid";
            if (o.ComparePath && !string.Equals(a.NpcPath, s.NpcPath, StringComparison.Ordinal)) return "Npc[" + s.Key + "].Path";
            if (a.Host != s.Host) return "Npc[" + s.Key + "].EntityData";
            if (a.Controller != s.Controller) return "Npc[" + s.Key + "].ControllerData";
            return null;
        }

        public static string NpcMismatch(TrialNpcContent a, TrialNpcSpec s, TrialContentOptions o)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            o ??= TrialContentOptions.Strict;
            string asset = NpcAssetMismatch(a, s, o);
            if (asset != null) return asset;
            string k = "[" + s.Key + "]";
            if (a.Team != s.Team) return "Npc" + k + ".TeamData";
            if (a.StorageNpcGuid != s.NpcGuid) return "StorageNpc" + k;
            if (o.ComparePath && !string.Equals(a.StorageNpcPath, s.NpcPath, StringComparison.Ordinal)) return "StorageNpc" + k + ".Path";
            if (a.BlockId != s.NpcGuid) return "Block" + k;
            if (a.BlockNpcGuid != s.NpcGuid) return "Block" + k + ".NpcData";
            if (!a.ControllerPresent) return "Controller" + k;
            if (a.ControllerGuid != s.Controller) return "Controller" + k + ".Guid";
            if (o.ComparePath && !string.Equals(a.ControllerPath, s.ControllerPath, StringComparison.Ordinal)) return "Controller" + k + ".Path";
            if (a.TreeOwnerGuid != s.Controller) return "Tree" + k;
            return null;
        }

        public static string Digest(TrialReadinessResult result)
        {
            if (result == null || result.IsSealed) return "0000000000000000";
            bool path = (result.Options ?? TrialContentOptions.Strict).ComparePath;
            var text = new StringBuilder(1024);
            var p = result.Playlist;
            if (p == null) text.Append("P:absent");
            else
            {
                text.Append("P:").Append(p.IsPlaylist ? '1' : '0').Append('|').Append(p.Guid.ToString(CultureInfo.InvariantCulture));
                if (path) text.Append('|').Append(p.Path ?? "<null>");
                text.Append('|').Append(p.PlaylistType.ToString(CultureInfo.InvariantCulture))
                    .Append('|').Append(p.SpawnPoint.ToString(CultureInfo.InvariantCulture))
                    .Append('|').Append(p.DisableLootDrops ? '1' : '0').Append(p.DisableHealingItemsUsage ? '1' : '0')
                    .Append(p.DisableExperienceGain ? '1' : '0')
                    .Append('|').Append(p.RespiteX.ToString(CultureInfo.InvariantCulture))
                    .Append(',').Append(p.RespiteY.ToString(CultureInfo.InvariantCulture));
                if (p.Entries == null) text.Append("|E:null");
                else foreach (var e in p.Entries)
                {
                    if (e == null) { text.Append("|E:null"); continue; }
                    text.Append("|E:").Append(e.RandomizedFromType ? '1' : '0').Append(',')
                        .Append(e.FloorType.ToString(CultureInfo.InvariantCulture)).Append(',')
                        .Append(e.SpecificFloor.ToString(CultureInfo.InvariantCulture)).Append(',');
                    if (e.Nuggets == null) text.Append("null");
                    else foreach (long n in e.Nuggets) text.Append(n.ToString(CultureInfo.InvariantCulture)).Append(';');
                }
            }
            text.Append("|D:").Append(result.MissingDependency.ToString(CultureInfo.InvariantCulture));
            if (result.Npcs != null)
                foreach (var n in result.Npcs)
                {
                    if (n == null) { text.Append("|N:null"); continue; }
                    text.Append("|N:").Append(n.NpcPresent ? '1' : '0').Append(',').Append(n.NpcGuid.ToString(CultureInfo.InvariantCulture));
                    if (path) text.Append(',').Append(n.NpcPath ?? "<null>");
                    text.Append(',').Append(n.Host.ToString(CultureInfo.InvariantCulture))
                        .Append(',').Append(n.Controller.ToString(CultureInfo.InvariantCulture))
                        .Append(',').Append(n.Team.ToString(CultureInfo.InvariantCulture))
                        .Append(',').Append(n.StorageNpcGuid.ToString(CultureInfo.InvariantCulture))
                        .Append(',').Append(n.BlockId.ToString(CultureInfo.InvariantCulture))
                        .Append(',').Append(n.BlockNpcGuid.ToString(CultureInfo.InvariantCulture))
                        .Append(',').Append(n.ControllerPresent ? '1' : '0')
                        .Append(',').Append(n.ControllerGuid.ToString(CultureInfo.InvariantCulture));
                    if (path) text.Append(',').Append(n.ControllerPath ?? "<null>");
                    text.Append(',').Append(n.TreeOwnerGuid.ToString(CultureInfo.InvariantCulture));
                }
            return Fnv64(text.ToString());
        }

        public static string Fnv64(string text)
        {
            ulong hash = 14695981039346656037UL;
            foreach (byte b in Encoding.UTF8.GetBytes(text ?? ""))
            {
                hash ^= b;
                hash *= 1099511628211UL;
            }
            return hash.ToString("x16", CultureInfo.InvariantCulture);
        }
    }

    // Per-frame memo. Keyed only by (OnInit generation, Frame.Number, Frame.IsVerified):
    // values the deterministic simulation gives every peer. The private asset content
    // never changes within one game, so a re-simulated frame with the same number reads
    // the same content. Never keyed by a native pointer.
    public sealed class TrialReadinessCache
    {
        private sealed class Entry
        {
            internal readonly int Generation, Number;
            internal readonly TrialReadinessResult Result;
            internal Entry(int generation, int number, TrialReadinessResult result)
            { Generation = generation; Number = number; Result = result; }
        }
        private Entry _verified, _predicted;

        public bool TryGet(int generation, int number, bool verified, out TrialReadinessResult result)
        {
            var entry = verified ? Volatile.Read(ref _verified) : Volatile.Read(ref _predicted);
            if (entry != null && entry.Generation == generation && entry.Number == number)
            {
                result = entry.Result;
                return true;
            }
            result = null;
            return false;
        }

        public void Store(int generation, int number, bool verified, TrialReadinessResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            var entry = new Entry(generation, number, result);
            if (verified) Volatile.Write(ref _verified, entry);
            else Volatile.Write(ref _predicted, entry);
        }

        public void Clear()
        {
            Volatile.Write(ref _verified, null);
            Volatile.Write(ref _predicted, null);
        }
    }

    // Logging only (never read by simulation decisions): one record per state change,
    // bounded per game so a flapping state cannot flood the loader log.
    public sealed class TrialReadinessLogGate
    {
        public const int MaxRecords = 24;
        private readonly object _gate = new object();
        private string _last;
        private int _count;

        public bool ShouldLog(string key)
        {
            lock (_gate)
            {
                if (string.Equals(key, _last, StringComparison.Ordinal) || _count >= MaxRecords) return false;
                _last = key;
                ++_count;
                return true;
            }
        }

        public void Reset()
        {
            lock (_gate) { _last = null; _count = 0; }
        }
    }

    // T-043: what a simulation callback answers, from module state fixed before the first
    // frame of a game plus the current Frame's content. There is deliberately no input that
    // a simulation callback can change: a sticky seal kept in a process static is not in the
    // Frame or its snapshots, so a late joiner (who starts from a snapshot and never
    // simulates the sealing frame) or a peer resetting from a snapshot would answer
    // differently from peers that did. Errors therefore fail closed per call only.
    public static class TrialModuleGate
    {
        public static TrialReadinessResult Decide(bool installed, bool initializedThisGame, string onlineCopyFailure,
            Func<TrialReadinessResult> evaluateContent)
        {
            if (evaluateContent == null) throw new ArgumentNullException(nameof(evaluateContent));
            if (!installed || !initializedThisGame) return TrialReadinessResult.Sealed;
            if (onlineCopyFailure != null) return TrialReadinessResult.OnlineCopyUnavailable(onlineCopyFailure);
            return evaluateContent() ?? TrialReadinessResult.Sealed;
        }
    }

    // T-043 error rule: no latch. A simulation-side error (quest/condition/remap read,
    // blocked spawn) fails closed for THAT call only and never changes a later answer.
    // An error caused by Frame content repeats on every peer and late joiner alike; an
    // error local to this process changes only that call on this peer, which may desync
    // that frame and is logged loudly. Logs follow verified frames only and are bounded.
    public static class TrialErrorPolicy
    {
        public const int MaxVerifiedReports = 64;
        public static bool ShouldReport(bool frameIsVerified, int reportedSoFar) =>
            frameIsVerified && reportedSoFar < MaxVerifiedReports;
    }
}
