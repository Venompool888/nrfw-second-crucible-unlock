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
    //
    // No latch: _installed is fixed at loader init (cleared only at application quit). A failure inside one
    // call skips that generation's writes (or, for an unreadable playlist, only the specific-entry rule) and the
    // next generation tries again, so whether this peer heals never depends on its own process history.
    internal static class FloorShufflerHeal
    {
        internal const string OwnerId = "NRFW.CrucibleUnlock.FloorShufflerHeal";
        private const int MaxLogLines = 200;
        private const int MaxErrorLines = 20;
        private const int MaxPlaylistEntries = 64;
        private const int CheckpointFloorType = 5;
        private static PatchOwner _harmony;
        private static volatile bool _installed;
        private static int _logLines, _errorLines, _mixedLogged;

        internal static bool Installed => _installed;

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
                _harmony = harmony; _logLines = 0; _errorLines = 0; _mixedLogged = 0; _installed = true;
                TrialRepairLog.Write("[floor-shuffler] installed: heal empty/out-of-range shuffle lists and detach lists " +
                    "a specific playlist entry would shrink; verified generation only; layout verified; errors skip one generation");
            }
            catch
            {
                _installed = false;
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
            RequireField<QListInternal>("_items", 4);
            RequireField<QBuffer>("Length", 0);
            RequireField<QBuffer>("Stride", 4);
            RequireField<QBuffer>("Ptr", 8);
            RequireField<Ptr>("Offset", 0);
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
                typeof(FloorShufflerHeal).GetMethod(nameof(Error), BindingFlags.NonPublic | BindingFlags.Static),
                typeof(FloorShufflerPolicy).GetMethod(nameof(FloorShufflerPolicy.TryHeal), BindingFlags.NonPublic | BindingFlags.Static),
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
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || __0 is null) return;
            try { Heal(__0, __result); }
            catch (Exception error) { Error(__0, "generation", error.Message, "generation check interrupted"); }
        }

        // Never throws into native code and never disables itself; see the class note.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe void Heal(Frame frame, InfiniteDungeonPlaylist playlist)
        {
            int[] specific = Array.Empty<int>(), random = Array.Empty<int>();
            long playlistGuid = 0;
            if (playlist != null)
            {
                // An unreadable playlist (the same asset data on every peer) only drops the specific-entry rule;
                // the empty-list and out-of-range rules still run for this generation.
                try
                {
                    playlistGuid = playlist.Guid.Value;
                    ReadPlaylist(frame, playlist, out specific, out random);
                }
                catch (Exception error)
                {
                    specific = Array.Empty<int>(); random = Array.Empty<int>();
                    Error(frame, "playlist", error.GetType().Name + ": " + error.Message, "specific-entry rule skipped this generation");
                }
            }

            var healed = new List<FloorShufflerPolicy.HealRecord>();
            try
            {
                // Pointer-returning interop calls give raw native addresses. Prove it without dereferencing:
                // GetFloorShuffler is GetState + 4 natively (05F4C557), and ResolveList(Ptr) is heap + offset.
                byte* state = (byte*)(IntPtr)InfiniteDungeonAPI.GetState(frame);
                byte* shuffler = (byte*)(IntPtr)InfiniteDungeonAPI.GetFloorShuffler(frame);
                if (state == null || shuffler == null || shuffler - state != 4)
                {
                    Error(frame, "pointers", "GetFloorShuffler is not GetState+4", "no writes this generation");
                    return;
                }
                byte* heap = (byte*)(IntPtr)frame.ResolveList(new Ptr { Offset = 0 });
                int offset = *(int*)shuffler;
                if (heap == null || (offset != 0 && (byte*)(IntPtr)frame.ResolveList(new Ptr { Offset = offset }) - heap != offset))
                {
                    Error(frame, "pointers", "ResolveList(Ptr) is not heap + offset", "no writes this generation");
                    return;
                }
                if (!FloorShufflerPolicy.TryHeal(heap, offset, specific, healed, out string layout))
                {
                    Error(frame, "heal", layout, "no writes this generation");
                    return;
                }
            }
            catch (Exception error)
            {
                Error(frame, "pointers", error.GetType().Name + ": " + error.Message, "no writes this generation");
                return;
            }

            if (!frame.IsVerified) return;
            try
            {
                int mixed = FloorShufflerPolicy.MixedType(random, specific);
                if (mixed != 0 && Interlocked.Exchange(ref _mixedLogged, 1) == 0)
                    TrialRepairLog.Write("[floor-shuffler] WARN playlist=" + playlistGuid + " reads and names floor type=" + mixed +
                        " in one generation; that same-generation shrink is not prevented");
                foreach (var record in healed) Log(FloorShufflerPolicy.Format(record) + " frame=" + frame.Number + " playlist=" + playlistGuid);
            }
            catch { } // Diagnostics never change what was healed.
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Error(Frame frame, string stage, string message, string effect)
        {
            try
            {
                int n = Interlocked.Increment(ref _errorLines);
                if (n <= MaxErrorLines)
                    TrialRepairLog.Write("[floor-shuffler] SKIPPED stage=" + stage + " frame=" + frame.Number + ": " + message +
                        "; " + effect + "; heal stays active for the next generation");
                else if (n == MaxErrorLines + 1) TrialRepairLog.Write("[floor-shuffler] further SKIPPED lines suppressed this session");
            }
            catch { }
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
                    var id = new AssetGuid { Value = guid };
                    var asset = frame.DynamicAssetDB?.FindAsset(id) ?? frame.Context.ResourceManager.GetAsset(id);
                    var data = asset?.TryCast<InfiniteDungeonFloorData>();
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

        // Application quit only (ModMain.OnApplicationQuit); never called during play.
        internal static void StopWithoutNativeReads() => _installed = false;
    }
}
