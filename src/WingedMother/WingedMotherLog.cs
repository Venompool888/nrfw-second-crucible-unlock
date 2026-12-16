using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;

namespace NRFW.WingedMother
{
    /// <summary>
    /// Bounded failure circuit breaker so a runtime hook error disables cleanly without log spam.
    /// </summary>
    internal sealed class WingedMotherCircuitBreaker
    {
        private readonly string _scope;
        private readonly int _maxErrors;
        private int _errors;
        private int _tripped;

        public bool IsTripped => Volatile.Read(ref _tripped) != 0;

        public WingedMotherCircuitBreaker(string scope, int maxErrors = 5)
        {
            _scope = string.IsNullOrWhiteSpace(scope) ? "runtime" : scope;
            _maxErrors = maxErrors < 1 ? 1 : maxErrors;
        }

        public bool Record(string stage, Exception error)
        {
            int count = Interlocked.Increment(ref _errors);
            if (count <= _maxErrors)
            {
                string msg = error == null ? "unknown error" : (error.GetType().Name + ": " + error.Message);
                WingedMotherLog.Error("[" + _scope + "] " + stage + " (" + count + "/" + _maxErrors + "): " + msg);
            }
            if (count >= _maxErrors && Interlocked.Exchange(ref _tripped, 1) == 0)
            {
                WingedMotherLog.Error("[" + _scope + "] circuit breaker tripped after " + _maxErrors + " errors; subsystem disabled until session reset");
                return true;
            }
            return IsTripped;
        }

        public void Reset()
        {
            Interlocked.Exchange(ref _errors, 0);
            Interlocked.Exchange(ref _tripped, 0);
        }
    }

    internal static class WingedMotherLog
    {
        private static readonly ConcurrentQueue<string> Pending = new();
        private static string _logPath;

        internal static void Init(string userDataDirectory)
        {
            if (string.IsNullOrWhiteSpace(userDataDirectory)) return;
            _logPath = Path.Combine(userDataDirectory, "NRFWWingedMother.log");
        }

        internal static void Info(string message) => Enqueue("INFO", message);
        internal static void Warn(string message) => Enqueue("WARN", message);
        internal static void Error(string message) => Enqueue("ERROR", message);
        internal static void Diag(string category, string message) => Enqueue("DIAG", "[" + category + "] " + message);

        private static void Enqueue(string level, string message)
        {
            string line = DateTime.UtcNow.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) +
                " [WingedMother][" + level + "] " + (message ?? "");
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

        internal static MethodInfo Patch(
            HarmonyLib.Harmony owner,
            Type targetType,
            string methodName,
            Type[] parameterTypes,
            Type patchHolder,
            string prefix = null,
            string postfix = null,
            Type expectedReturnType = null)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if (targetType == null) throw new ArgumentNullException(nameof(targetType));
            if (patchHolder == null) throw new ArgumentNullException(nameof(patchHolder));

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodInfo target = targetType.GetMethod(methodName, flags, null, parameterTypes ?? Type.EmptyTypes, null)
                ?? throw new MissingMethodException(targetType.FullName, methodName);
            if (expectedReturnType != null && target.ReturnType != expectedReturnType)
                throw new InvalidOperationException("Unexpected return type for " + targetType.FullName + "." + methodName + ": " + target.ReturnType.FullName);

            HarmonyMethod pre = string.IsNullOrEmpty(prefix)
                ? null
                : new HarmonyMethod(patchHolder.GetMethod(prefix, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                    ?? throw new MissingMethodException(patchHolder.FullName, prefix));
            HarmonyMethod post = string.IsNullOrEmpty(postfix)
                ? null
                : new HarmonyMethod(patchHolder.GetMethod(postfix, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                    ?? throw new MissingMethodException(patchHolder.FullName, postfix));

            owner.Patch(target, prefix: pre, postfix: post);
            return target;
        }
    }
}
