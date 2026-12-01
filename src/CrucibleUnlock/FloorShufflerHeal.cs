using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppQuantum;
using Il2CppQuantum.Collections;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // T-042 part A. The native FloorTypeShuffler keeps one shuffled list per floor type for the whole session.
    // FinishGenerating shrinks an existing list for every SPECIFIC playlist entry (TryRemoveChunk, never
    // refilled, ReadIndex untouched), so second -> first -> second leaves the Reward list empty and the next
    // random Reward read throws "Impossible shuffle" on every verified tick until the game terminates.
    //
    // This postfix runs on SelectNextPlaylist, whose only caller is UpdateGenerating (05C912FC); FinishGenerating
    // follows at 05C91739 with the same playlist. It runs after every other SelectNextPlaylist postfix
    // (Priority.Last) so it sees the final playlist. It never wraps FinishGenerating or the shuffler methods.
    // Decisions and writes depend only on frame memory and the selected playlist asset; Director Update and
    // therefore this callback only run on verified frames, identically on every peer.
    internal static class FloorShufflerHeal
    {
        internal const string OwnerId = "NRFW.CrucibleUnlock.FloorShufflerHeal";
        private const int MaxLogLines = 200;
        private const int MaxPlaylistEntries = 64;
        private const int CheckpointFloorType = 5;
        private static PatchOwner _harmony;
        private static volatile bool _enabled;
        private static int _logLines, _errorLogged, _mixedLogged;

        internal static bool Enabled => _enabled;

        internal static void Install()
        {
            if (_harmony != null) throw new InvalidOperationException("Floor shuffler heal already installed.");
            VerifyLayout();
            PrepareHelpers();
            var harmony = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(harmony, typeof(InfiniteDungeonDirector), "SelectNextPlaylist", new[] { typeof(Frame) },
                    typeof(FloorShufflerHeal), postfix: nameof(AfterSelectNextPlaylist),
                    returnType: typeof(InfiniteDungeonPlaylist), priority: Priority.Last);
                _harmony = harmony; _logLines = 0; _errorLogged = 0; _mixedLogged = 0; _enabled = true;
                TrialRepairLog.Write("[floor-shuffler] installed: heal empty/out-of-range shuffle lists and orphan lists " +
                    "a specific playlist entry would shrink; verified generation only; layout verified");
            }
            catch
            {
                _enabled = false;
                harmony.UnpatchSelf();
                throw;
            }
        }

        // Install-time layout proof through IL2CPP class metadata; a mismatch keeps the heal uninstalled.
        private static void VerifyLayout()
        {
            RequireSize<FloorTypeShuffler>(4);
            RequireSize<FloorTypeShufflerEntry>(FloorShufflerPolicy.EntrySize);
            RequireSize<ShuffledFloorTypeList>(12);
            RequireSize<InfiniteDungeonGeneratedPlaylistEntry>(FloorShufflerPolicy.GeneratedEntrySize);
            RequireSize<QListInternal>(16);
            RequireSize<Ptr>(4);
            RequireField<FloorTypeShuffler>("FloorTypeShuffles", 0);
            RequireField<FloorTypeShufflerEntry>("FloorType", 0);
            RequireField<FloorTypeShufflerEntry>("ShuffledList", 4);
            RequireField<ShuffledFloorTypeList>("FloorType", 0);
            RequireField<ShuffledFloorTypeList>("ReadIndex", 4);
            RequireField<ShuffledFloorTypeList>("ShuffledFloors", 8);
            RequireField<QListInternal>("_count", 0);
        }

        private static IntPtr NativeClass<T>()
        {
            RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
            IntPtr klass = Il2CppClassPointerStore<T>.NativeClassPtr;
            if (klass == IntPtr.Zero || !IL2CPP.il2cpp_class_is_valuetype(klass))
                throw new InvalidOperationException("Native value type " + typeof(T).Name + " unavailable.");
            return klass;
        }

        private static void RequireSize<T>(int size)
        {
            uint alignment = 0;
            if (IL2CPP.il2cpp_class_value_size(NativeClass<T>(), ref alignment) != size)
                throw new InvalidOperationException("Native " + typeof(T).Name + " size differs from build 22928553.");
        }

        // Value-type field offsets reported by IL2CPP include the 16-byte object header.
        private static void RequireField<T>(string name, int valueOffset)
        {
            IntPtr field = IL2CPP.il2cpp_class_get_field_from_name(NativeClass<T>(), name);
            if (field == IntPtr.Zero || IL2CPP.il2cpp_field_get_offset(field) != (uint)(valueOffset + 16))
                throw new InvalidOperationException("Native " + typeof(T).Name + "." + name + " offset differs from build 22928553.");
        }

        private static void PrepareHelpers()
        {
            foreach (var method in new[]
            {
                typeof(FloorShufflerHeal).GetMethod(nameof(AfterSelectNextPlaylist), BindingFlags.NonPublic | BindingFlags.Static),
                typeof(FloorShufflerHeal).GetMethod(nameof(Heal), BindingFlags.NonPublic | BindingFlags.Static),
                typeof(FloorShufflerHeal).GetMethod(nameof(ReadPlaylist), BindingFlags.NonPublic | BindingFlags.Static),
                typeof(FloorShufflerPolicy).GetMethod(nameof(FloorShufflerPolicy.Heal), BindingFlags.NonPublic | BindingFlags.Static),
            })
            {
                if (method == null) throw new MissingMethodException(typeof(FloorShufflerHeal).FullName, "helper");
                RuntimeHelpers.PrepareMethod(method.MethodHandle);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterSelectNextPlaylist(Frame __0, ref InfiniteDungeonPlaylist __result)
        {
            if (_enabled && __0 != null) Heal(__0, __result);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe void Heal(Frame frame, InfiniteDungeonPlaylist playlist)
        {
            string stage = "playlist";
            try
            {
                int[] specific = Array.Empty<int>(), random = Array.Empty<int>();
                long playlistGuid = 0;
                if (playlist != null)
                {
                    playlistGuid = playlist.Guid.Value;
                    ReadPlaylist(frame, playlist, out specific, out random);
                }

                // Pointer-returning interop calls give raw native addresses. Prove it without dereferencing:
                // GetFloorShuffler is GetState + 4 natively (05F4C557), and ResolveList(Ptr) is heap + offset.
                stage = "pointers";
                byte* state = (byte*)(IntPtr)InfiniteDungeonAPI.GetState(frame);
                byte* shuffler = (byte*)(IntPtr)InfiniteDungeonAPI.GetFloorShuffler(frame);
                if (state == null || shuffler == null || shuffler - state != 4)
                    throw new InvalidOperationException("GetFloorShuffler is not GetState+4.");
                byte* heap = (byte*)(IntPtr)frame.ResolveList(new Ptr { Offset = 0 });
                int offset = *(int*)shuffler;
                if (offset != 0 && (byte*)(IntPtr)frame.ResolveList(new Ptr { Offset = offset }) - heap != offset)
                    throw new InvalidOperationException("ResolveList(Ptr) is not heap + offset.");

                stage = "heal";
                var healed = new List<FloorShufflerPolicy.HealRecord>();
                FloorShufflerPolicy.Heal(heap, offset, specific, healed);

                if (!frame.IsVerified) return;
                stage = "log";
                int mixed = FloorShufflerPolicy.MixedType(random, specific);
                if (mixed != 0 && Interlocked.Exchange(ref _mixedLogged, 1) == 0)
                    TrialRepairLog.Write("[floor-shuffler] WARN playlist=" + playlistGuid + " reads and names floor type=" + mixed +
                        " in one generation; that same-generation shrink is not prevented");
                foreach (var record in healed) Log(FloorShufflerPolicy.Format(record) + " frame=" + frame.Number + " playlist=" + playlistGuid);
            }
            catch (Exception error)
            {
                _enabled = false;
                if (Interlocked.Exchange(ref _errorLogged, 1) == 0)
                    TrialRepairLog.Write("[floor-shuffler] DISABLED after error stage=" + stage + ": " + error.GetType().Name + ": " + error.Message);
            }
        }

        // Floor types the coming FinishGenerating reads at random, and the floor types its specific entries
        // will pass to TryGetValue/TryRemoveChunk (resolved SpecificFloor.FloorType, like native).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadPlaylist(Frame frame, InfiniteDungeonPlaylist playlist, out int[] specific, out int[] random)
        {
            var specificTypes = new List<int>();
            var randomTypes = new List<int>();
            var entries = playlist.Entries;
            int count = entries == null ? 0 : entries.Count;
            if (count > MaxPlaylistEntries) throw new InvalidOperationException("Playlist has " + count + " entries.");
            for (int i = 0; i < count; ++i)
            {
                var entry = entries[i];
                if (entry == null) continue;
                if (entry.RandomizedFromType) { randomTypes.Add((int)entry.FloorType); continue; }
                int resolved = 0;
                long guid = entry.SpecificFloor.Id.Value;
                if (guid != 0)
                {
                    var data = frame.FindAsset<AssetObject>(new AssetGuid { Value = guid })?.TryCast<InfiniteDungeonFloorData>();
                    if (data != null) resolved = (int)data.FloorType;
                }
                int type = FloorShufflerPolicy.SpecificType(false, (int)entry.FloorType, resolved);
                if (type != 0 && !specificTypes.Contains(type)) specificTypes.Add(type);
            }
            var respite = playlist.RespiteRoomRange;
            if (respite.X != 0 || respite.Y != 0) randomTypes.Add(CheckpointFloorType);
            specific = specificTypes.ToArray();
            random = randomTypes.ToArray();
        }

        private static void Log(string line)
        {
            int n = Interlocked.Increment(ref _logLines);
            if (n <= MaxLogLines) TrialRepairLog.Write(line);
            else if (n == MaxLogLines + 1) TrialRepairLog.Write("[floor-shuffler] further HEALED lines suppressed this session");
        }

        internal static void StopWithoutNativeReads() => _enabled = false;
    }
}
