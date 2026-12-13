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
        private readonly struct LogEntry
        {
            public readonly string FileLine;
            public readonly byte MelonLevel; // 0 = file only, 1 = Msg, 2 = Warning, 3 = Error
            public readonly string MelonText;

            public LogEntry(string fileLine, byte melonLevel, string melonText)
            {
                FileLine = fileLine;
                MelonLevel = melonLevel;
                MelonText = melonText;
            }
        }

        private static readonly ConcurrentQueue<LogEntry> Pending = new();
        private static string _logPath;
        private static Action<string> _melonMsg;
        private static Action<string> _melonWarn;
        private static Action<string> _melonError;

        internal static void Init(
            string userDataDirectory,
            Action<string> melonMsg = null,
            Action<string> melonWarn = null,
            Action<string> melonError = null)
        {
            _logPath = string.IsNullOrWhiteSpace(userDataDirectory)
                ? null
                : Path.Combine(userDataDirectory, "NRFWDarakDualBoss.log");
            _melonMsg = melonMsg;
            _melonWarn = melonWarn;
            _melonError = melonError;
        }

        internal static void Write(string message) => Enqueue(message, 0);

        internal static void Milestone(string message) => Enqueue(message, 1);

        internal static void Warn(string message) => Enqueue(message, 2);

        internal static void Error(string message) => Enqueue(message, 3);

        private static void Enqueue(string message, byte melonLevel)
        {
            string safe = message ?? "";
            string line = DateTime.UtcNow.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " [DarakDualBoss] " + safe;
            Pending.Enqueue(new LogEntry(line, melonLevel, melonLevel == 0 ? null : ("[NRFWDarakDualBoss] " + safe)));
        }

        internal static void Flush()
        {
            if (Pending.IsEmpty) return;
            var sb = new StringBuilder();
            while (Pending.TryDequeue(out LogEntry entry))
            {
                sb.AppendLine(entry.FileLine);
                if (entry.MelonLevel == 1)
                    try { _melonMsg?.Invoke(entry.MelonText); } catch (Exception) { }
                else if (entry.MelonLevel == 2)
                    try { _melonWarn?.Invoke(entry.MelonText); } catch (Exception) { }
                else if (entry.MelonLevel == 3)
                    try { _melonError?.Invoke(entry.MelonText); } catch (Exception) { }
            }
            if (sb.Length == 0 || string.IsNullOrEmpty(_logPath)) return;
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
            Type expectedReturnType = null,
            int? postfixPriority = null,
            string finalizer = null)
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
            HarmonyMethod fin = string.IsNullOrEmpty(finalizer) ? null : new HarmonyMethod(patchHolder.GetMethod(finalizer, BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new MissingMethodException(patchHolder.FullName, finalizer));
            if (post != null && postfixPriority.HasValue)
                post.priority = postfixPriority.Value;

            owner.Patch(target, prefix: pre, postfix: post, finalizer: fin);
        }
    }
}
