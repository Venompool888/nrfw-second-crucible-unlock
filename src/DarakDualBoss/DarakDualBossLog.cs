using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace DarakDualBoss
{
    internal static class DarakDualBossLog
    {
        private static readonly ConcurrentQueue<string> Pending = new();
        private static string _logPath;

        internal static void Init(string userDataDirectory)
        {
            _logPath = Path.Combine(userDataDirectory, "NRFWDarakDualBoss.log");
        }

        internal static void Write(string message)
        {
            string line = DateTime.UtcNow.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " [DarakDualBoss] " + message;
            Pending.Enqueue(line);
        }

        internal static void Flush()
        {
            if (string.IsNullOrEmpty(_logPath) || Pending.IsEmpty) return;
            var sb = new StringBuilder();
            while (Pending.TryDequeue(out string line))
                sb.AppendLine(line);
            if (sb.Length == 0) return;
            try
            {
                File.AppendAllText(_logPath, sb.ToString());
            }
            catch (Exception)
            {
            }
        }

        internal static void Patch(
            HarmonyLib.Harmony owner,
            Type targetType,
            string methodName,
            Type[] parameterTypes,
            Type patchHolder,
            string prefix = null,
            string postfix = null,
            Type expectedReturnType = null)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodInfo target = targetType.GetMethod(methodName, flags, null, parameterTypes, null)
                ?? throw new MissingMethodException(targetType.FullName, methodName);
            if (expectedReturnType != null && target.ReturnType != expectedReturnType)
                throw new InvalidOperationException("Unexpected return type for " + targetType.FullName + "." + methodName + ": " + target.ReturnType.FullName);

            HarmonyMethod pre = string.IsNullOrEmpty(prefix) ? null : new HarmonyMethod(patchHolder.GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new MissingMethodException(patchHolder.FullName, prefix));
            HarmonyMethod post = string.IsNullOrEmpty(postfix) ? null : new HarmonyMethod(patchHolder.GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new MissingMethodException(patchHolder.FullName, postfix));

            owner.Patch(target, prefix: pre, postfix: post);
        }
    }
}
