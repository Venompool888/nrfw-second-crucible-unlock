using System;
using System.Collections.Concurrent;

namespace Nrfw.Ui;

// Only BCL objects cross the independently compiled module boundary. A late
// consumer always writes to the queue of the opening that issued its request.
internal static class HubActionReceipt
{
    internal const string Key = "NRFW.ExcavationHub.ActionResults.v1";
    internal static Action<string> Capture(string action)
    {
        if (AppDomain.CurrentDomain.GetData(Key) is not ConcurrentQueue<string> inbox) return null;
        return message => inbox.Enqueue(action + ": " + message);
    }
}
