using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2Cppframeworks.session;
using Il2CppPhoton.Client;
using Il2CppPhoton.Realtime;
using Il2CppQuantum;

namespace Nrfw
{
    /// <summary>
    /// Process-local cross-assembly coordinator for per-mod online hot-slimming (T-165).
    /// Each plugin compiles its own copy of this source file, so the shared AppDomain hub stores
    /// strictly BCL types (ConcurrentDictionary, object[], int[], string, Action delegates).
    /// </summary>
    internal static class OnlineSlimmingCoordinator
    {
        private const string HubKey = "NRFW.OnlineSlimmingCoordinator.v1";
        private const string HarmonyOwnerId = "NRFW.OnlineSlimming.Photon";

        // Hub keys:
        private const string KLock = "lock";
        private const string KHooksInstalled = "hooksInstalled";
        private const string KInRoomFlag = "inRoomFlag"; // int[1]: 0 = not in online room, 1 = in online room
        private const string KClient = "client";         // RealtimeClient
        private const string KMods = "mods";             // ConcurrentDictionary<string, object[]>
        private const string KRepublish = "republish";   // Action<string>
        private const string KLastSent = "lastSent";     // string[1]
        private const string KHookLog = "hookLog";       // Action<string>
        private const string KHookWarn = "hookWarn";     // Action<string>
        private const string KStateGen = "stateGen";     // int[1]

        // Per-mod entry layout (object[10]):
        private const int EDisplayName = 0;   // string
        private const int ESignature = 1;     // string
        private const int ESlimmingOn = 2;    // bool
        private const int EOfflineOnly = 3;   // bool
        private const int ECallback = 4;      // Action<bool, string>
        private const int EStateBox = 5;      // int[3]: [0]=onlineAllowed, [1]=slimmingOn, [2]=offlineOnly
        private const int ELastReason = 6;    // string
        private const int ELogger = 7;        // Action<string>
        private const int ELastSummary = 8;   // string
        private const int EHasRoomEval = 9;   // bool (reset when leaving room)

        private static readonly ConcurrentDictionary<string, object> Hub = GetOrCreateHub();
        private static readonly object HubLock = Hub[KLock];
        private static readonly int[] InRoomFlag = (int[])Hub[KInRoomFlag];
        private static readonly ConcurrentDictionary<string, object[]> Mods =
            (ConcurrentDictionary<string, object[]>)Hub[KMods];
        private static readonly string[] LastSentBox = (string[])Hub[KLastSent];
        private static readonly int[] StateGenBox = (int[])Hub[KStateGen];
        private static int _hookErrorCount;

        private static ConcurrentDictionary<string, object> GetOrCreateHub()
        {
            if (AppDomain.CurrentDomain.GetData(HubKey) is ConcurrentDictionary<string, object> existing)
                return existing;

            lock (string.Intern(HubKey + ".InitLock"))
            {
                if (AppDomain.CurrentDomain.GetData(HubKey) is ConcurrentDictionary<string, object> current)
                    return current;

                var hub = new ConcurrentDictionary<string, object>(StringComparer.Ordinal);
                hub[KLock] = new object();
                hub[KHooksInstalled] = false;
                hub[KInRoomFlag] = new int[1];
                hub[KClient] = null;
                hub[KMods] = new ConcurrentDictionary<string, object[]>(StringComparer.Ordinal);
                hub[KRepublish] = null;
                hub[KLastSent] = new[] { string.Empty };
                hub[KHookLog] = null;
                hub[KHookWarn] = null;
                hub[KStateGen] = new int[1];
                AppDomain.CurrentDomain.SetData(HubKey, hub);
                return hub;
            }
        }

        internal static bool? TryReadOffline(Frame f)
        {
            if (f == null) return null;
            try
            {
                var game = f.Game;
                return game != null ? game.IsOffline : null;
            }
            catch
            {
                return null;
            }
        }

        internal static bool IsInOnlineRoom() => Volatile.Read(ref InRoomFlag[0]) != 0;

        internal static int GetStateVersion() => Volatile.Read(ref StateGenBox[0]);

        internal static void RegisterMod(
            string modId,
            string displayName,
            string signature,
            bool slimmingEnabled,
            bool isOfflineOnly,
            Action<bool, string> onVerdictChanged,
            Action<string> log,
            Action<string> warn)
        {
            string normalizedId = NormalizeId(modId);
            if (normalizedId.Length == 0) return;

            EnsureInstalled(log, warn);

            lock (HubLock)
            {
                if (Mods.TryGetValue(normalizedId, out var existing))
                {
                    existing[EDisplayName] = displayName ?? normalizedId;
                    existing[ESignature] = signature ?? string.Empty;
                    existing[ESlimmingOn] = slimmingEnabled;
                    existing[EOfflineOnly] = isOfflineOnly;
                    existing[ECallback] = onVerdictChanged;
                    existing[ELogger] = log;
                    var box = (int[])existing[EStateBox];
                    Volatile.Write(ref box[1], slimmingEnabled ? 1 : 0);
                    Volatile.Write(ref box[2], isOfflineOnly ? 1 : 0);
                }
                else
                {
                    var box = new int[3];
                    box[0] = 0;
                    box[1] = slimmingEnabled ? 1 : 0;
                    box[2] = isOfflineOnly ? 1 : 0;
                    Mods[normalizedId] = new object[]
                    {
                        displayName ?? normalizedId,
                        signature ?? string.Empty,
                        slimmingEnabled,
                        isOfflineOnly,
                        onVerdictChanged,
                        box,
                        string.Empty,
                        log,
                        string.Empty,
                        false
                    };
                }
                Interlocked.Increment(ref StateGenBox[0]);
            }

            (Hub[KRepublish] as Action<string>)?.Invoke("Register:" + normalizedId);
        }

        internal static void UpdateModSignature(string modId, string signature)
        {
            string normalizedId = NormalizeId(modId);
            if (normalizedId.Length == 0) return;

            lock (HubLock)
            {
                if (!Mods.TryGetValue(normalizedId, out var entry)) return;
                entry[ESignature] = signature ?? string.Empty;
                Interlocked.Increment(ref StateGenBox[0]);
            }

            (Hub[KRepublish] as Action<string>)?.Invoke("Update:" + normalizedId);
        }

        internal static void UnregisterMod(string modId, bool notifyRoom = true)
        {
            string normalizedId = NormalizeId(modId);
            if (normalizedId.Length == 0) return;

            lock (HubLock)
            {
                if (!Mods.TryGetValue(normalizedId, out var entry)) return;
                entry[ESignature] = string.Empty;
                entry[ECallback] = null;
                var box = (int[])entry[EStateBox];
                Volatile.Write(ref box[0], 0);
                Interlocked.Increment(ref StateGenBox[0]);
            }

            if (notifyRoom)
                (Hub[KRepublish] as Action<string>)?.Invoke("Unregister:" + normalizedId);
        }

        internal static bool IsModAllowed(string modId, bool? isOffline)
        {
            if (isOffline == true) return true;
            if (string.IsNullOrEmpty(modId)) return false;

            if (!Mods.TryGetValue(modId, out var entry))
            {
                string norm = NormalizeId(modId);
                if (norm.Length == 0 || !Mods.TryGetValue(norm, out entry))
                    return false;
            }

            var box = (int[])entry[EStateBox];
            if (Volatile.Read(ref box[2]) != 0) return false; // offline-only mod
            if (Volatile.Read(ref box[1]) == 0) return true;  // slimming disabled by config
            if (Volatile.Read(ref InRoomFlag[0]) == 0) return false; // online/unknown outside room: fail closed
            return Volatile.Read(ref box[0]) != 0;
        }

        internal static bool IsModAllowedForSystemSetup(string modId)
        {
            bool inRoom = Volatile.Read(ref InRoomFlag[0]) != 0;
            if (!inRoom) return true;

            if (!Mods.TryGetValue(modId, out var entry))
            {
                string norm = NormalizeId(modId);
                if (norm.Length == 0 || !Mods.TryGetValue(norm, out entry))
                    return true;
            }

            var box = (int[])entry[EStateBox];
            return OnlineSlimmingPolicy.EvaluateForSystemSetup(
                inOnlineRoom: true,
                slimmingEnabled: Volatile.Read(ref box[1]) != 0,
                isOfflineOnly: Volatile.Read(ref box[2]) != 0,
                currentOnlineAllowed: Volatile.Read(ref box[0]) != 0);
        }

        internal static string[] GetSlimmedDisplayNames()
        {
            if (Volatile.Read(ref InRoomFlag[0]) == 0)
                return Array.Empty<string>();

            var list = new List<string>();
            foreach (var pair in Mods)
            {
                object[] entry = pair.Value;
                string sig = entry[ESignature] as string;
                if (string.IsNullOrEmpty(sig)) continue;

                var box = (int[])entry[EStateBox];
                bool slimOn = Volatile.Read(ref box[1]) != 0;
                bool offlineOnly = Volatile.Read(ref box[2]) != 0;
                bool allowed = Volatile.Read(ref box[0]) != 0;
                if (slimOn && (offlineOnly || !allowed))
                {
                    string name = entry[EDisplayName] as string;
                    if (!string.IsNullOrWhiteSpace(name))
                        list.Add(name);
                }
            }

            if (list.Count == 0)
                return Array.Empty<string>();

            list.Sort(StringComparer.Ordinal);
            return list.ToArray();
        }

        private static string NormalizeId(string modId) =>
            string.IsNullOrWhiteSpace(modId) ? string.Empty : modId.Trim().ToLowerInvariant();

        private static void EnsureInstalled(Action<string> log, Action<string> warn)
        {
            lock (HubLock)
            {
                if (Hub[KHookLog] == null && log != null) Hub[KHookLog] = log;
                if (Hub[KHookWarn] == null && warn != null) Hub[KHookWarn] = warn;

                if (Hub[KHooksInstalled] is bool installed && installed)
                    return;

                var harmony = new HarmonyLib.Harmony(HarmonyOwnerId);
                try
                {
                    Patch(harmony, typeof(RealtimeClient), nameof(RealtimeClient.OpCreateRoom),
                        new[] { typeof(EnterRoomArgs) }, prefix: nameof(BeforeEnterRoom));
                    Patch(harmony, typeof(RealtimeClient), nameof(RealtimeClient.OpJoinRoom),
                        new[] { typeof(EnterRoomArgs) }, prefix: nameof(BeforeEnterRoom));
                    Patch(harmony, typeof(RealtimeClient), nameof(RealtimeClient.OpJoinOrCreateRoom),
                        new[] { typeof(EnterRoomArgs) }, prefix: nameof(BeforeEnterRoom));
                    Patch(harmony, typeof(RealtimeClient), nameof(RealtimeClient.OpJoinRandomRoom),
                        new[] { typeof(JoinRandomRoomArgs) }, prefix: nameof(BeforeEnterRoom));
                    Patch(harmony, typeof(RealtimeClient), nameof(RealtimeClient.OpJoinRandomOrCreateRoom),
                        new[] { typeof(JoinRandomRoomArgs), typeof(EnterRoomArgs) }, prefix: nameof(BeforeEnterRoom));
                    Patch(harmony, typeof(RealtimeClient), nameof(RealtimeClient.OpRejoinRoom),
                        new[] { typeof(string), typeof(Il2CppSystem.Object) }, prefix: nameof(BeforeEnterRoom));

                    Patch(harmony, typeof(ConnectionCallbacksContainer), nameof(ConnectionCallbacksContainer.OnConnectedToMaster),
                        Type.EmptyTypes, postfix: nameof(AfterConnectedToMaster));
                    Patch(harmony, typeof(MatchMakingCallbacksContainer), nameof(MatchMakingCallbacksContainer.OnJoinedRoom),
                        Type.EmptyTypes, postfix: nameof(AfterJoinedRoom));
                    Patch(harmony, typeof(MatchMakingCallbacksContainer), nameof(MatchMakingCallbacksContainer.OnLeftRoom),
                        Type.EmptyTypes, postfix: nameof(AfterLeftRoom));

                    Patch(harmony, typeof(InRoomCallbacksContainer), nameof(InRoomCallbacksContainer.OnPlayerEnteredRoom),
                        new[] { typeof(Player) }, postfix: nameof(AfterPlayerEnteredRoom));
                    Patch(harmony, typeof(InRoomCallbacksContainer), nameof(InRoomCallbacksContainer.OnPlayerLeftRoom),
                        new[] { typeof(Player) }, postfix: nameof(AfterPlayerLeftRoom));
                    Patch(harmony, typeof(InRoomCallbacksContainer), nameof(InRoomCallbacksContainer.OnPlayerPropertiesUpdate),
                        new[] { typeof(Player), typeof(PhotonHashtable) }, postfix: nameof(AfterPlayerPropertiesUpdate));

                    Patch(harmony, typeof(SessionHandlerOnline), nameof(SessionHandlerOnline.OnDisconnected),
                        new[] { typeof(DisconnectCause) }, postfix: nameof(AfterSessionDisconnected));
                    Patch(harmony, typeof(SessionHandlerOnline), nameof(SessionHandlerOnline.OnDestroy),
                        Type.EmptyTypes, postfix: nameof(AfterSessionDestroyed));

                    Hub[KRepublish] = new Action<string>(RepublishAndRefresh);
                    Hub[KHooksInstalled] = true;
                    LogInfo("[hot-slim] coordinator installed 14 Photon/session hooks");
                }
                catch (Exception ex)
                {
                    try { harmony.UnpatchSelf(); } catch { }
                    LogWarn("[hot-slim] coordinator hook install failed: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }

        private static void Patch(HarmonyLib.Harmony harmony, Type targetType, string methodName, Type[] argTypes,
            string prefix = null, string postfix = null)
        {
            MethodInfo target = AccessTools.Method(targetType, methodName, argTypes);
            if (target == null)
                throw new MissingMethodException(targetType.FullName, methodName);

            HarmonyMethod pre = prefix != null
                ? new HarmonyMethod(typeof(OnlineSlimmingCoordinator).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic))
                : null;
            HarmonyMethod post = postfix != null
                ? new HarmonyMethod(typeof(OnlineSlimmingCoordinator).GetMethod(postfix, BindingFlags.Static | BindingFlags.NonPublic))
                : null;
            harmony.Patch(target, prefix: pre, postfix: post);
        }

        // ---- Harmony callbacks (all wrapped in try/catch; never throw into Photon/Quantum) ----

        private static void BeforeEnterRoom(RealtimeClient __instance)
        {
            try
            {
                if (__instance == null) return;
                lock (HubLock) Hub[KClient] = __instance;
                PublishLocalManifest(__instance, sendIfInRoom: false, forceSend: false);
            }
            catch (Exception ex) { LogHookError("BeforeEnterRoom", ex); }
        }

        private static void AfterConnectedToMaster(ConnectionCallbacksContainer __instance)
        {
            try
            {
                RealtimeClient client = __instance?.client;
                if (client == null) return;
                lock (HubLock) Hub[KClient] = client;
                PublishLocalManifest(client, sendIfInRoom: false, forceSend: false);
            }
            catch (Exception ex) { LogHookError("AfterConnectedToMaster", ex); }
        }

        private static void AfterJoinedRoom(MatchMakingCallbacksContainer __instance)
        {
            try
            {
                RealtimeClient client = __instance?.client;
                if (client == null) return;
                lock (HubLock)
                {
                    Hub[KClient] = client;
                    Volatile.Write(ref InRoomFlag[0], 1);
                    LastSentBox[0] = string.Empty;
                }
                PublishLocalManifest(client, sendIfInRoom: true, forceSend: true);
                RefreshFromClient(client, "OnJoinedRoom");
            }
            catch (Exception ex) { LogHookError("AfterJoinedRoom", ex); }
        }

        private static void AfterLeftRoom()
        {
            try { ClearRoomState("OnLeftRoom"); }
            catch (Exception ex) { LogHookError("AfterLeftRoom", ex); }
        }

        private static void AfterSessionDisconnected(DisconnectCause __0)
        {
            try { ClearRoomState("OnDisconnected(" + __0 + ")"); }
            catch (Exception ex) { LogHookError("AfterSessionDisconnected", ex); }
        }

        private static void AfterSessionDestroyed()
        {
            try { ClearRoomState("OnDestroy"); }
            catch (Exception ex) { LogHookError("AfterSessionDestroyed", ex); }
        }

        private static void AfterPlayerEnteredRoom(InRoomCallbacksContainer __instance, Player __0)
        {
            try
            {
                RealtimeClient client = __instance?.client;
                if (client != null)
                    RefreshFromClient(client, "OnPlayerEnteredRoom(actor=" + (__0 != null ? __0.ActorNumber.ToString() : "?") + ")");
            }
            catch (Exception ex) { LogHookError("AfterPlayerEnteredRoom", ex); }
        }

        private static void AfterPlayerLeftRoom(InRoomCallbacksContainer __instance, Player __0)
        {
            try
            {
                RealtimeClient client = __instance?.client;
                if (client != null)
                    RefreshFromClient(client, "OnPlayerLeftRoom(actor=" + (__0 != null ? __0.ActorNumber.ToString() : "?") + ")");
            }
            catch (Exception ex) { LogHookError("AfterPlayerLeftRoom", ex); }
        }

        private static void AfterPlayerPropertiesUpdate(InRoomCallbacksContainer __instance, Player __0, PhotonHashtable __1)
        {
            try
            {
                RealtimeClient client = __instance?.client;
                if (client != null)
                    RefreshFromClient(client, "OnPlayerPropertiesUpdate(actor=" + (__0 != null ? __0.ActorNumber.ToString() : "?") + ")");
            }
            catch (Exception ex) { LogHookError("AfterPlayerPropertiesUpdate", ex); }
        }

        // ---- Core coordination --------------------------------------------------------------

        private static void RepublishAndRefresh(string trigger)
        {
            try
            {
                RealtimeClient client;
                lock (HubLock) client = Hub[KClient] as RealtimeClient;
                if (client == null) return;

                bool inRoom = false;
                try { inRoom = client.InRoom; } catch { }
                PublishLocalManifest(client, sendIfInRoom: inRoom, forceSend: false);
                if (inRoom)
                    RefreshFromClient(client, trigger);
            }
            catch (Exception ex) { LogHookError("Republish:" + trigger, ex); }
        }

        private static string BuildLocalManifest()
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            lock (HubLock)
            {
                foreach (var pair in Mods)
                {
                    object[] entry = pair.Value;
                    bool offlineOnly = (bool)entry[EOfflineOnly];
                    string sig = entry[ESignature] as string;
                    if (!offlineOnly && !string.IsNullOrEmpty(sig))
                        dict[pair.Key] = sig;
                }
            }
            return OnlineSlimmingPolicy.FormatManifest(dict);
        }

        private static void PublishLocalManifest(RealtimeClient client, bool sendIfInRoom, bool forceSend)
        {
            Player local = client?.LocalPlayer;
            if (local == null) return;

            string manifest = BuildLocalManifest();
            Il2CppSystem.Object key = (Il2CppSystem.String)OnlineSlimmingPolicy.CapabilityPropertyKey;
            Il2CppSystem.Object val = string.IsNullOrEmpty(manifest) ? null : (Il2CppSystem.String)manifest;

            PhotonHashtable existing = local.CustomProperties;
            bool localChanged = false;
            if (existing == null)
            {
                if (!string.IsNullOrEmpty(manifest))
                {
                    existing = new PhotonHashtable();
                    existing[key] = val;
                    local.CustomProperties = existing;
                    localChanged = true;
                }
            }
            else
            {
                TryReadStringProperty(existing, OnlineSlimmingPolicy.CapabilityPropertyKey, out string current);
                if (!string.Equals(current ?? string.Empty, manifest ?? string.Empty, StringComparison.Ordinal))
                {
                    existing[key] = val;
                    localChanged = true;
                }
            }

            if (sendIfInRoom && client.InRoom)
            {
                bool shouldSend;
                lock (HubLock)
                {
                    shouldSend = forceSend || localChanged || !string.Equals(LastSentBox[0], manifest, StringComparison.Ordinal);
                    if (shouldSend) LastSentBox[0] = manifest;
                }
                if (shouldSend)
                {
                    var props = new PhotonHashtable();
                    props[key] = val;
                    local.SetCustomProperties(props, null);
                }
            }
        }

        private static void ClearRoomState(string trigger)
        {
            var pendingCallbacks = new List<(Action<bool, string> Callback, Action<string> Logger, string LogLine)>();
            bool wasInRoom;
            lock (HubLock)
            {
                wasInRoom = Volatile.Read(ref InRoomFlag[0]) != 0;
                Volatile.Write(ref InRoomFlag[0], 0);
                LastSentBox[0] = string.Empty;

                foreach (var pair in Mods)
                {
                    object[] entry = pair.Value;
                    var box = (int[])entry[EStateBox];
                    bool hadAllowed = Volatile.Read(ref box[0]) != 0;
                    bool hadEval = (bool)entry[EHasRoomEval];
                    Volatile.Write(ref box[0], 0);
                    entry[ELastReason] = string.Empty;
                    entry[ELastSummary] = string.Empty;
                    entry[EHasRoomEval] = false;

                    if (wasInRoom && (hadAllowed || hadEval))
                    {
                        var cb = entry[ECallback] as Action<bool, string>;
                        var logger = entry[ELogger] as Action<string>;
                        string detail = "[hot-slim] " + pair.Key + " room cleared (" + trigger + ")";
                        if (cb != null || logger != null)
                            pendingCallbacks.Add((cb, logger, detail));
                    }
                }
            }

            if (wasInRoom)
            {
                Interlocked.Increment(ref StateGenBox[0]);
                LogInfo("[hot-slim] room cleared (" + trigger + ")");
            }

            for (int i = 0; i < pendingCallbacks.Count; ++i)
            {
                var item = pendingCallbacks[i];
                try { item.Logger?.Invoke(item.LogLine); } catch { }
                try { item.Callback?.Invoke(false, item.LogLine); } catch { }
            }
        }

        private static void RefreshFromClient(RealtimeClient client, string trigger)
        {
            if (client == null) return;

            Room room = client.CurrentRoom;
            bool inRoom = room != null && client.InRoom;
            var peers = new List<OnlineSlimPeerSnapshot>();

            if (room?.Players != null)
            {
                var e = room.Players.GetEnumerator();
                try
                {
                    while (e.MoveNext())
                    {
                        Player p = e.Current.Value;
                        if (p == null) continue;
                        TryReadStringProperty(p.CustomProperties, OnlineSlimmingPolicy.CapabilityPropertyKey, out string manifestRaw);
                        TryReadStringProperty(p.CustomProperties, OnlineSlimmingPolicy.LegacyArsenalPropertyKey, out string legacyArsenal);
                        var parsed = OnlineSlimmingPolicy.ParseManifest(manifestRaw, legacyArsenal);
                        peers.Add(new OnlineSlimPeerSnapshot(p.ActorNumber, p.IsLocal, p.IsInactive, parsed));
                    }
                }
                finally
                {
                    e.Dispose();
                }
            }

            var notifications = new List<(Action<bool, string> Callback, bool Allowed, bool NotifyCallback, Action<string> Logger, string LogLine)>();
            lock (HubLock)
            {
                Hub[KClient] = client;
                Volatile.Write(ref InRoomFlag[0], inRoom ? 1 : 0);
                bool anyChanged = false;

                foreach (var pair in Mods)
                {
                    string modId = pair.Key;
                    object[] entry = pair.Value;
                    var box = (int[])entry[EStateBox];
                    string localSig = entry[ESignature] as string;
                    bool slimOn = (bool)entry[ESlimmingOn];
                    bool offlineOnly = (bool)entry[EOfflineOnly];

                    OnlineSlimVerdict next = OnlineSlimmingPolicy.EvaluateMod(
                        modId,
                        isOffline: false,
                        slimmingEnabled: slimOn,
                        isOfflineOnly: offlineOnly,
                        roomPresent: room != null,
                        peers: peers,
                        localSignature: localSig);

                    bool prevAllowed = Volatile.Read(ref box[0]) != 0;
                    bool prevEval = (bool)entry[EHasRoomEval];
                    string prevSummary = entry[ELastSummary] as string ?? string.Empty;

                    Volatile.Write(ref box[0], next.Allowed ? 1 : 0);
                    entry[ELastReason] = next.Reason;
                    entry[EHasRoomEval] = true;

                    string summary = next.Allowed + "|" + next.Reason + "|" + next.ActivePeerCount + "|" + next.MatchedPeerCount + "|" +
                                     string.Join(",", next.MissingActors) + "|" + string.Join(",", next.MismatchActors);

                    bool summaryChanged = !string.Equals(summary, prevSummary, StringComparison.Ordinal);
                    bool notifyCb = !prevEval || (next.Allowed != prevAllowed);

                    if (summaryChanged || notifyCb)
                    {
                        anyChanged = true;
                        entry[ELastSummary] = summary;
                        string logLine = "[hot-slim] " + modId + " [" + trigger + "]: allowed=" + next.Allowed +
                                         " reason=" + next.Reason +
                                         " peers=" + next.MatchedPeerCount + "/" + next.ActivePeerCount +
                                         " missing=[" + string.Join(",", next.MissingActors) + "]" +
                                         " mismatch=[" + string.Join(",", next.MismatchActors) + "]";
                        notifications.Add((
                            entry[ECallback] as Action<bool, string>,
                            next.Allowed,
                            notifyCb,
                            summaryChanged ? entry[ELogger] as Action<string> : null,
                            logLine));
                    }
                }
                if (anyChanged) Interlocked.Increment(ref StateGenBox[0]);
            }

            for (int i = 0; i < notifications.Count; ++i)
            {
                var item = notifications[i];
                if (item.Logger != null)
                {
                    try { item.Logger(item.LogLine); } catch { }
                }
                if (item.NotifyCallback && item.Callback != null)
                {
                    try { item.Callback(item.Allowed, item.LogLine); } catch { }
                }
            }
        }

        private static bool TryReadStringProperty(PhotonHashtable table, string keyName, out string value)
        {
            value = null;
            if (table == null || string.IsNullOrEmpty(keyName))
                return false;

            DictionaryEntryEnumerator enumerator = table.GetEnumerator();
            try
            {
                while (enumerator.MoveNext())
                {
                    Il2CppSystem.Object keyObj = enumerator.Key;
                    if (keyObj != null && string.Equals(keyObj.ToString(), keyName, StringComparison.Ordinal))
                    {
                        value = enumerator.Value?.ToString();
                        return !string.IsNullOrEmpty(value);
                    }
                }
            }
            finally
            {
                enumerator.Dispose();
            }

            return false;
        }

        private static void LogInfo(string message)
        {
            try { (Hub[KHookLog] as Action<string>)?.Invoke(message); } catch { }
        }

        private static void LogWarn(string message)
        {
            try { (Hub[KHookWarn] as Action<string>)?.Invoke(message); } catch { }
        }

        private static void LogHookError(string where, Exception ex)
        {
            if (Interlocked.Increment(ref _hookErrorCount) <= 10)
                LogWarn("[hot-slim] " + where + " ERROR " + ex.GetType().Name + ": " + ex.Message);
        }
    }
}
