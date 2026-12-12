using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2Cppframeworks.session;
using Il2CppPhoton.Client;
using Il2CppPhoton.Realtime;

namespace Arsenal;

internal static class ArsenalOnlinePeerGate
{
    private static readonly object GateLock = new();
    private static HarmonyLib.Harmony _harmony;
    private static bool _hooksInstalled;
    private static ArsenalConfig _config = new();
    private static string _localSignature = ArsenalOnlinePeerGatePolicy.ComputeSimulationSignature(new ArsenalConfig());
    private static bool _inOnlineRoom;
    private static RealtimeClient _lastClient;
    private static OnlinePeerGateVerdict _lastVerdict = new(
        Allowed: false,
        Reason: "NotInRoom",
        ActivePeerCount: 0,
        MatchedPeerCount: 0,
        MissingActors: Array.Empty<int>(),
        MismatchActors: Array.Empty<int>());
    private static string _lastLoggedSummary = string.Empty;

    internal static void Configure(ArsenalConfig config)
    {
        RealtimeClient clientToUpdate;
        string signatureToPush;
        bool allowCoop;
        lock (GateLock)
        {
            _config = config ?? new ArsenalConfig();
            _localSignature = ArsenalOnlinePeerGatePolicy.ComputeSimulationSignature(_config);
            clientToUpdate = _lastClient;
            signatureToPush = _localSignature;
            allowCoop = _config.AllowOnlineCoop;
        }

        if (clientToUpdate != null)
        {
            if (allowCoop)
            {
                PublishLocalCapability(clientToUpdate, signatureToPush, sendIfInRoom: clientToUpdate.InRoom);
            }
            RefreshFromClient(clientToUpdate, "Configure");
        }
    }

    internal static void InstallHooks(HarmonyLib.Harmony harmony)
    {
        if (_hooksInstalled || harmony == null)
        {
            return;
        }

        _harmony = harmony;
        _hooksInstalled = true;

        TryPatch(typeof(RealtimeClient), nameof(RealtimeClient.OpCreateRoom), new[] { typeof(EnterRoomArgs) },
            prefix: nameof(BeforeEnterRoom));
        TryPatch(typeof(RealtimeClient), nameof(RealtimeClient.OpJoinRoom), new[] { typeof(EnterRoomArgs) },
            prefix: nameof(BeforeEnterRoom));
        TryPatch(typeof(RealtimeClient), nameof(RealtimeClient.OpJoinOrCreateRoom), new[] { typeof(EnterRoomArgs) },
            prefix: nameof(BeforeEnterRoom));
        TryPatch(typeof(RealtimeClient), nameof(RealtimeClient.OpRejoinRoom),
            new[] { typeof(string), typeof(Il2CppSystem.Object) },
            prefix: nameof(BeforeEnterRoom));

        TryPatch(typeof(ConnectionCallbacksContainer), nameof(ConnectionCallbacksContainer.OnConnectedToMaster), Type.EmptyTypes,
            postfix: nameof(AfterConnectedToMaster));
        TryPatch(typeof(MatchMakingCallbacksContainer), nameof(MatchMakingCallbacksContainer.OnJoinedRoom), Type.EmptyTypes,
            postfix: nameof(AfterJoinedRoom));
        TryPatch(typeof(MatchMakingCallbacksContainer), nameof(MatchMakingCallbacksContainer.OnLeftRoom), Type.EmptyTypes,
            postfix: nameof(AfterLeftRoom));
        TryPatch(typeof(SessionHandlerOnline), nameof(SessionHandlerOnline.OnDisconnected),
            new[] { typeof(DisconnectCause) },
            postfix: nameof(AfterSessionDisconnected));
        TryPatch(typeof(SessionHandlerOnline), nameof(SessionHandlerOnline.OnDestroy), Type.EmptyTypes,
            postfix: nameof(AfterSessionDestroyed));

        TryPatch(typeof(InRoomCallbacksContainer), nameof(InRoomCallbacksContainer.OnPlayerEnteredRoom),
            new[] { typeof(Player) },
            postfix: nameof(AfterPlayerEnteredRoom));
        TryPatch(typeof(InRoomCallbacksContainer), nameof(InRoomCallbacksContainer.OnPlayerLeftRoom),
            new[] { typeof(Player) },
            postfix: nameof(AfterPlayerLeftRoom));
        TryPatch(typeof(InRoomCallbacksContainer), nameof(InRoomCallbacksContainer.OnPlayerPropertiesUpdate),
            new[] { typeof(Player), typeof(PhotonHashtable) },
            postfix: nameof(AfterPlayerPropertiesUpdate));
    }

    internal static void Reset()
    {
        lock (GateLock)
        {
            _inOnlineRoom = false;
            _lastClient = null;
            _lastLoggedSummary = string.Empty;
            _lastVerdict = new OnlinePeerGateVerdict(
                Allowed: false,
                Reason: "Reset",
                ActivePeerCount: 0,
                MatchedPeerCount: 0,
                MissingActors: Array.Empty<int>(),
                MismatchActors: Array.Empty<int>());
        }
    }

    internal static void OnSessionLeft()
    {
        ClearRoomState("SessionLeft");
    }

    internal static bool IsAllowedForFrame(bool isOffline)
    {
        if (isOffline)
        {
            return true;
        }

        lock (GateLock)
        {
            if (!_config.AllowOnlineCoop || !_config.OnlinePeerGate)
            {
                return false;
            }

            return _inOnlineRoom && _lastVerdict.Allowed;
        }
    }

    internal static bool IsViewBlockedInOnlineRoom()
    {
        lock (GateLock)
        {
            if (!_inOnlineRoom)
            {
                return false;
            }

            if (!_config.AllowOnlineCoop || !_config.OnlinePeerGate)
            {
                return true;
            }

            return !_lastVerdict.Allowed;
        }
    }

    internal static string GetStatusSummary()
    {
        lock (GateLock)
        {
            return $"inRoom={_inOnlineRoom} onlineCoop={_config.AllowOnlineCoop} gate={_config.OnlinePeerGate} allowed={_lastVerdict.Allowed} " +
                   $"reason={_lastVerdict.Reason} active={_lastVerdict.ActivePeerCount} matched={_lastVerdict.MatchedPeerCount}";
        }
    }

    private static void TryPatch(Type targetType, string methodName, Type[] argTypes, string prefix = null, string postfix = null)
    {
        try
        {
            MethodInfo target = AccessTools.Method(targetType, methodName, argTypes);
            if (target == null)
            {
                ArsenalErrors.Warn($"OnlinePeerGate: target not found {targetType.FullName}.{methodName}");
                return;
            }

            HarmonyMethod pre = prefix != null
                ? new HarmonyMethod(typeof(ArsenalOnlinePeerGate).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic))
                : null;
            HarmonyMethod post = postfix != null
                ? new HarmonyMethod(typeof(ArsenalOnlinePeerGate).GetMethod(postfix, BindingFlags.Static | BindingFlags.NonPublic))
                : null;
            _harmony.Patch(target, prefix: pre, postfix: post);
        }
        catch (Exception ex)
        {
            ArsenalErrors.Error($"OnlinePeerGate.TryPatch({targetType.Name}.{methodName})", ex);
        }
    }

    private static void BeforeEnterRoom(RealtimeClient __instance)
    {
        try
        {
            if (__instance == null)
            {
                return;
            }

            string signature;
            bool allowCoop;
            lock (GateLock)
            {
                _lastClient = __instance;
                signature = _localSignature;
                allowCoop = _config.AllowOnlineCoop;
            }

            if (allowCoop)
            {
                PublishLocalCapability(__instance, signature, sendIfInRoom: false);
            }
        }
        catch (Exception ex)
        {
            ArsenalErrors.Error("OnlinePeerGate.BeforeEnterRoom", ex);
        }
    }

    private static void AfterConnectedToMaster(ConnectionCallbacksContainer __instance)
    {
        try
        {
            RealtimeClient client = __instance?.client;
            if (client == null)
            {
                return;
            }

            string signature;
            bool allowCoop;
            lock (GateLock)
            {
                _lastClient = client;
                signature = _localSignature;
                allowCoop = _config.AllowOnlineCoop;
            }

            if (allowCoop)
            {
                PublishLocalCapability(client, signature, sendIfInRoom: false);
            }
        }
        catch (Exception ex)
        {
            ArsenalErrors.Error("OnlinePeerGate.AfterConnectedToMaster", ex);
        }
    }

    private static void AfterJoinedRoom(MatchMakingCallbacksContainer __instance)
    {
        try
        {
            RealtimeClient client = __instance?.client;
            if (client == null)
            {
                return;
            }

            string signature;
            bool allowCoop;
            lock (GateLock)
            {
                _lastClient = client;
                _inOnlineRoom = true;
                signature = _localSignature;
                allowCoop = _config.AllowOnlineCoop;
            }

            if (allowCoop)
            {
                PublishLocalCapability(client, signature, sendIfInRoom: true);
            }
            RefreshFromClient(client, "OnJoinedRoom");
        }
        catch (Exception ex)
        {
            ArsenalErrors.Error("OnlinePeerGate.AfterJoinedRoom", ex);
        }
    }

    private static void AfterLeftRoom()
    {
        ClearRoomState("OnLeftRoom");
    }

    private static void AfterSessionDisconnected(DisconnectCause __0)
    {
        ClearRoomState($"OnDisconnected({__0})");
    }

    private static void AfterSessionDestroyed()
    {
        ClearRoomState("OnDestroy");
    }

    private static void AfterPlayerEnteredRoom(InRoomCallbacksContainer __instance, Player __0)
    {
        try
        {
            RealtimeClient client = __instance?.client;
            if (client != null)
            {
                RefreshFromClient(client, $"OnPlayerEnteredRoom(actor={__0?.ActorNumber})");
            }
        }
        catch (Exception ex)
        {
            ArsenalErrors.Error("OnlinePeerGate.AfterPlayerEnteredRoom", ex);
        }
    }

    private static void AfterPlayerLeftRoom(InRoomCallbacksContainer __instance, Player __0)
    {
        try
        {
            RealtimeClient client = __instance?.client;
            if (client != null)
            {
                RefreshFromClient(client, $"OnPlayerLeftRoom(actor={__0?.ActorNumber})");
            }
        }
        catch (Exception ex)
        {
            ArsenalErrors.Error("OnlinePeerGate.AfterPlayerLeftRoom", ex);
        }
    }

    private static void AfterPlayerPropertiesUpdate(InRoomCallbacksContainer __instance, Player __0, PhotonHashtable __1)
    {
        try
        {
            RealtimeClient client = __instance?.client;
            if (client != null)
            {
                RefreshFromClient(client, $"OnPlayerPropertiesUpdate(actor={__0?.ActorNumber})");
            }
        }
        catch (Exception ex)
        {
            ArsenalErrors.Error("OnlinePeerGate.AfterPlayerPropertiesUpdate", ex);
        }
    }

    private static void PublishLocalCapability(RealtimeClient client, string signature, bool sendIfInRoom)
    {
        Player local = client?.LocalPlayer;
        if (local == null || string.IsNullOrEmpty(signature))
        {
            return;
        }

        Il2CppSystem.Object key = (Il2CppSystem.String)ArsenalOnlinePeerGatePolicy.CapabilityPropertyKey;
        Il2CppSystem.Object val = (Il2CppSystem.String)signature;

        PhotonHashtable existing = local.CustomProperties;
        if (existing == null)
        {
            existing = new PhotonHashtable();
            existing[key] = val;
            local.CustomProperties = existing;
        }
        else if (!TryReadSignature(existing, out string currentSig) || !string.Equals(currentSig, signature, StringComparison.Ordinal))
        {
            existing[key] = val;
        }

        if (sendIfInRoom && client.InRoom)
        {
            var props = new PhotonHashtable();
            props[key] = val;
            local.SetCustomProperties(props, null);
        }
    }

    private static void ClearRoomState(string trigger)
    {
        string logMsg = null;
        lock (GateLock)
        {
            bool wasInRoom = _inOnlineRoom;
            _inOnlineRoom = false;
            _lastVerdict = new OnlinePeerGateVerdict(
                Allowed: false,
                Reason: trigger,
                ActivePeerCount: 0,
                MatchedPeerCount: 0,
                MissingActors: Array.Empty<int>(),
                MismatchActors: Array.Empty<int>());
            string summary = $"room=false reason={trigger}";
            if (wasInRoom && summary != _lastLoggedSummary)
            {
                _lastLoggedSummary = summary;
                logMsg = $"OnlinePeerGate cleared ({trigger})";
            }
        }

        if (logMsg != null)
        {
            ArsenalErrors.Log(logMsg);
        }
    }

    private static void RefreshFromClient(RealtimeClient client, string trigger)
    {
        if (client == null)
        {
            return;
        }

        Room room = client.CurrentRoom;
        var peers = new List<OnlinePeerInfo>();
        if (room?.Players != null)
        {
            var e = room.Players.GetEnumerator();
            try
            {
                while (e.MoveNext())
                {
                    Player p = e.Current.Value;
                    if (p == null)
                    {
                        continue;
                    }

                    TryReadSignature(p.CustomProperties, out string cap);
                    peers.Add(new OnlinePeerInfo(p.ActorNumber, p.IsLocal, p.IsInactive, cap));
                }
            }
            finally
            {
                e.Dispose();
            }
        }

        string logMsg = null;
        lock (GateLock)
        {
            _lastClient = client;
            _inOnlineRoom = room != null && client.InRoom;
            OnlinePeerGateVerdict next = ArsenalOnlinePeerGatePolicy.Evaluate(
                isOffline: false,
                gateEnabled: _config.OnlinePeerGate,
                roomPresent: room != null,
                peers: peers,
                localSignature: _localSignature,
                allowOnlineCoop: _config.AllowOnlineCoop);
            _lastVerdict = next;

            string summary = $"{next.Allowed}|{next.Reason}|{next.ActivePeerCount}|{next.MatchedPeerCount}|" +
                             $"{string.Join(",", next.MissingActors)}|{string.Join(",", next.MismatchActors)}";
            if (summary != _lastLoggedSummary)
            {
                _lastLoggedSummary = summary;
                logMsg = $"OnlinePeerGate [{trigger}]: allowed={next.Allowed} reason={next.Reason} " +
                         $"peers={next.MatchedPeerCount}/{next.ActivePeerCount} " +
                         $"missing=[{string.Join(",", next.MissingActors)}] " +
                         $"mismatch=[{string.Join(",", next.MismatchActors)}]";
            }
        }

        if (logMsg != null)
        {
            ArsenalErrors.Log(logMsg);
        }
    }

    private static bool TryReadSignature(PhotonHashtable table, out string signature)
    {
        signature = null;
        if (table == null)
        {
            return false;
        }

        DictionaryEntryEnumerator enumerator = table.GetEnumerator();
        try
        {
            while (enumerator.MoveNext())
            {
                Il2CppSystem.Object keyObj = enumerator.Key;
                if (keyObj != null && string.Equals(keyObj.ToString(), ArsenalOnlinePeerGatePolicy.CapabilityPropertyKey, StringComparison.Ordinal))
                {
                    signature = enumerator.Value?.ToString();
                    return !string.IsNullOrEmpty(signature);
                }
            }
        }
        finally
        {
            enumerator.Dispose();
        }

        return false;
    }
}
