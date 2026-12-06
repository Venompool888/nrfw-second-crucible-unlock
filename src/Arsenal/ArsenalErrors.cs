using System;
using System.Collections.Generic;
using MelonLoader;

namespace Arsenal;

internal static class ArsenalErrors
{
    private const int MaxLoggedContexts = 32;
    private static readonly HashSet<string> LoggedContexts = new(StringComparer.Ordinal);

    internal static void ResetErrorBudget()
    {
        lock (LoggedContexts)
        {
            LoggedContexts.Clear();
        }
    }

    internal static bool TryConsumeErrorBudget(string context)
    {
        lock (LoggedContexts)
        {
            if (LoggedContexts.Count >= MaxLoggedContexts) return false;
            return LoggedContexts.Add(context ?? string.Empty);
        }
    }

    internal static void Error(string context, Exception ex)
    {
        if (!TryConsumeErrorBudget(context))
        {
            return;
        }

        MelonLogger.Error($"[{ArsenalCatalog.PluginName}] {context}: {ex}");
    }

    internal static void LogErrorUnchecked(string context, Exception ex)
    {
        MelonLogger.Error($"[{ArsenalCatalog.PluginName}] {context}: {ex}");
    }

    internal static void Error(string context, string message)
    {
        if (!TryConsumeErrorBudget(context))
        {
            return;
        }

        MelonLogger.Error($"[{ArsenalCatalog.PluginName}] {context}: {message}");
    }

    internal static void Log(string message)
    {
        MelonLogger.Msg($"[{ArsenalCatalog.PluginName}] {message}");
    }

    internal static void Warn(string message)
    {
        MelonLogger.Warning($"[{ArsenalCatalog.PluginName}] {message}");
    }
}
