using System;
using System.Collections.Generic;

namespace CrucibleUnlock
{
    // T-042. Pure rules and raw-layout walker for the native FloorTypeShuffler. No IL2CPP types;
    // every input is frame memory or static playlist data, so all peers decide the same way.
    //
    // Native facts (build 22928553, verified by disassembly):
    //  - FloorTypeShuffler (component + 4, GetFloorShuffler 05F4C4C0) = { Ptr FloorTypeShuffles @0 }.
    //  - QListInternal header at heap + Ptr.Offset = { Count @0, ? @4, Stride @8, Items @0xC };
    //    element i = heap + Items + Stride * i (QList indexer 0042D6FC..0042D731, GetPointer 00054F49..00054F79).
    //  - FloorTypeShufflerEntry (16 bytes) = { Key FloorType @0, ShuffledFloorTypeList @4 }, and
    //    ShuffledFloorTypeList = { FloorType @0, ReadIndex @4, Ptr ShuffledFloors @8 }
    //    (FloorTypeShuffler::Add 05C98A92..05C98AFA; ReadNextToAppendToPlaylist 05C9845C/05C984B8).
    //  - TryGetValue (05C98B40) scans entries [0, Count) and matches entry+0 only, so a type whose entry is
    //    gone is never found and the next random read re-creates the list through Add + Reshuffle.
    //  - QList Add (04B9C010) treats header +4 as capacity and writes at Items + Stride * Count, so lowering
    //    Count frees the tail slots for reuse. ResetReadIndexUponRunCompleted (via Reset 05C98CB0) also loops
    //    [0, Count). No native code keeps an entry pointer or index across calls: FinishGenerating
    //    (05C9265A..05C926A3), AddRandomFloorOfType (05C973F6..05C97484) and UpdateShufflesAfterRun (05C96715)
    //    re-read GetFloorShuffler and TryGetValue each time, and they run after this heal returns.
    //  - "Orphan" therefore removes the entry from the table (compaction, survivor order kept): the list is
    //    detached, the table never holds more entries than there are floor types, and the detached list stays
    //    in the frame heap (freeing needs the generic FreeList<T> path; at most one small list per orphan).
    internal static class FloorShufflerPolicy
    {
        internal const int EntrySize = 16;
        internal const int GeneratedEntrySize = 32;
        internal const int MaxEntries = 256;   // corruption guard only; compaction keeps Count at the floor type count
        internal const int MaxFloors = 4096;

        internal enum HealAction { Keep, Orphan, ResetIndex }

        internal enum HealReason { None, Empty, OutOfRange, SpecificEntry }

        internal readonly struct Decision
        {
            internal readonly HealAction Action;
            internal readonly HealReason Reason;
            internal Decision(HealAction action, HealReason reason) { Action = action; Reason = reason; }
        }

        internal struct HealRecord
        {
            internal int Index, Key, ListType, Count, ReadIndex;
            internal HealAction Action;
            internal HealReason Reason;
        }

        // key: entry key FloorType; count: ShuffledFloors.Count; specificType: the playlist about to be
        // generated names this floor type in a SPECIFIC entry (native TryRemoveChunk would shrink the list).
        internal static Decision Classify(int key, int count, int readIndex, bool specificType)
        {
            if (key == 0) return new Decision(HealAction.Keep, HealReason.None);
            if (count <= 0) return new Decision(HealAction.Orphan, HealReason.Empty);
            if (specificType) return new Decision(HealAction.Orphan, HealReason.SpecificEntry);
            if (readIndex < 0 || readIndex >= count) return new Decision(HealAction.ResetIndex, HealReason.OutOfRange);
            return new Decision(HealAction.Keep, HealReason.None);
        }

        // FinishGenerating calls TryGetValue(floorData.FloorType) for a specific entry, where floorData is the
        // resolved SpecificFloor (05C9267F), not entry.FloorType. Fall back to entry.FloorType when unresolved.
        internal static int SpecificType(bool randomizedFromType, int entryFloorType, int resolvedFloorType)
        {
            if (randomizedFromType) return 0;
            return resolvedFloorType > 0 ? resolvedFloorType : entryFloorType;
        }

        internal static bool Contains(int[] types, int type)
        {
            if (types == null || type == 0) return false;
            for (int i = 0; i < types.Length; ++i) if (types[i] == type) return true;
            return false;
        }

        // A playlist that reads type T at random AND names a specific T creates the list during the same
        // FinishGenerating and then shrinks it; the pre-generation heal cannot prevent that. Current content has none.
        internal static int MixedType(int[] randomTypes, int[] specificTypes)
        {
            if (randomTypes == null || specificTypes == null) return 0;
            foreach (int type in randomTypes) if (type != 0 && Contains(specificTypes, type)) return type;
            return 0;
        }

        internal static string ActionName(HealAction action) =>
            action == HealAction.Orphan ? "orphan" : action == HealAction.ResetIndex ? "reset-index" : "keep";

        internal static string ReasonName(HealReason reason) =>
            reason == HealReason.Empty ? "empty" : reason == HealReason.OutOfRange ? "out-of-range" :
            reason == HealReason.SpecificEntry ? "specific-entry" : "none";

        internal static string Format(HealRecord r) =>
            "[floor-shuffler] HEALED type=" + r.Key + " count=" + r.Count + " readIndex=" + r.ReadIndex +
            " action=" + ActionName(r.Action) + " reason=" + ReasonName(r.Reason) + " entry=" + r.Index;

        // One heal attempt for one generation. It never latches: a failure skips this generation only, with no
        // writes (Heal validates everything before writing), so later generations still heal and the result stays
        // a function of frame memory and the playlist on every peer, late joiners included.
        internal static unsafe bool TryHeal(byte* heap, int shufflesOffset, int[] specificTypes, List<HealRecord> healed, out string error)
        {
            error = null;
            try { Heal(heap, shufflesOffset, specificTypes, healed); return true; }
            catch (InvalidOperationException layout) { error = layout.Message; return false; }
        }

        // Walks and heals the shuffler in place. heap = frame heap base, shufflesOffset = FloorTypeShuffles Ptr.Offset.
        // Validates every header before reading entries; throws on an unexpected layout without writing anything.
        // Orphaned entries are compacted out of the table (see the header note); index resets are written in place.
        internal static unsafe int Heal(byte* heap, int shufflesOffset, int[] specificTypes, List<HealRecord> healed)
        {
            if (heap == null) throw new InvalidOperationException("Frame heap base is null.");
            if (shufflesOffset == 0) return 0; // never allocated: nothing cached yet
            if (shufflesOffset < 0) throw new InvalidOperationException("Negative shuffler list offset " + shufflesOffset + ".");
            byte* header = heap + shufflesOffset;
            int count = *(int*)header, stride = *(int*)(header + 8), items = *(int*)(header + 12);
            if (count < 0 || count > MaxEntries) throw new InvalidOperationException("Shuffler entry count " + count + " out of range.");
            if (count == 0) return 0;
            if (stride != EntrySize || items <= 0) throw new InvalidOperationException("Shuffler list layout stride=" + stride + " items=" + items + ".");

            // Read and classify every entry first, then write; a bad header aborts before any write.
            var plan = new List<HealRecord>();
            for (int i = 0; i < count; ++i)
            {
                byte* entry = heap + items + (long)stride * i;
                int key = *(int*)entry, listType = *(int*)(entry + 4), readIndex = *(int*)(entry + 8), floors = *(int*)(entry + 12);
                if (key == 0) continue;
                int floorCount = 0;
                if (floors < 0) throw new InvalidOperationException("Negative floor list offset for type " + key + ".");
                if (floors > 0)
                {
                    byte* floorHeader = heap + floors;
                    floorCount = *(int*)floorHeader;
                    int floorStride = *(int*)(floorHeader + 8);
                    if (floorCount < 0 || floorCount > MaxFloors || (floorCount > 0 && floorStride != GeneratedEntrySize))
                        throw new InvalidOperationException("Floor list layout type=" + key + " count=" + floorCount + " stride=" + floorStride + ".");
                }
                var decision = Classify(key, floorCount, readIndex, Contains(specificTypes, key));
                if (decision.Action == HealAction.Keep) continue;
                plan.Add(new HealRecord { Index = i, Key = key, ListType = listType, Count = floorCount, ReadIndex = readIndex,
                    Action = decision.Action, Reason = decision.Reason });
            }
            if (plan.Count == 0) return 0;

            int write = 0, next = 0;
            for (int i = 0; i < count; ++i)
            {
                byte* entry = heap + items + (long)stride * i;
                HealAction action = next < plan.Count && plan[next].Index == i ? plan[next++].Action : HealAction.Keep;
                if (action == HealAction.Orphan) continue;
                if (action == HealAction.ResetIndex) *(int*)(entry + 8) = 0;
                if (write != i)
                {
                    int* from = (int*)entry, to = (int*)(heap + items + (long)stride * write);
                    to[0] = from[0]; to[1] = from[1]; to[2] = from[2]; to[3] = from[3];
                }
                ++write;
            }
            for (int i = write; i < count; ++i)
            {
                int* vacated = (int*)(heap + items + (long)stride * i);
                vacated[0] = 0; vacated[1] = 0; vacated[2] = 0; vacated[3] = 0;   // native reads only [0, Count)
            }
            *(int*)header = write;
            healed?.AddRange(plan);
            return plan.Count;
        }
    }
}
