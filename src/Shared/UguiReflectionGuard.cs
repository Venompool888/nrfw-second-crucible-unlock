using System;
using System.Reflection;

namespace Nrfw.Ui;

/// <summary>
/// Pure-managed reflection & Il2CppInterop proxy guard helpers shared across uGUI overlays and unit tests.
/// Ensures runtime-resolved Il2Cpp components (e.g. UnityEngine.Canvas returned as UnityEngine.Component)
/// are wrapped to their concrete proxy type before PropertyInfo.SetValue, avoiding TargetException.
/// </summary>
internal static class UguiReflectionGuard
{
    /// <summary>
    /// Ensures <paramref name="raw"/> is an instance of <paramref name="targetType"/>,
    /// wrapping <paramref name="pointer"/> via <see cref="Activator.CreateInstance(Type, object[])"/>
    /// when an Il2CppInterop base proxy (e.g. UnityEngine.Component) was returned.
    /// </summary>
    internal static object WrapProxy(object raw, IntPtr pointer, Type targetType)
    {
        if (raw == null || targetType == null) return null;
        if (targetType.IsInstanceOfType(raw)) return raw;
        if (pointer == IntPtr.Zero)
            throw new InvalidOperationException("Cannot wrap " + targetType.FullName + " from IntPtr.Zero.");

        object wrapped = Activator.CreateInstance(targetType, new object[] { pointer });
        if (wrapped == null || !targetType.IsInstanceOfType(wrapped))
            throw new InvalidOperationException("Failed to wrap " + targetType.FullName + " proxy from pointer.");

        return wrapped;
    }

    /// <summary>
    /// Strictly validates target/value types and writes <paramref name="prop"/>, throwing a descriptive
    /// <see cref="InvalidOperationException"/> or <see cref="MissingMemberException"/> on mismatch.
    /// </summary>
    internal static void SetPropertyStrict(object target, PropertyInfo prop, object value)
    {
        if (target == null) throw new ArgumentNullException(nameof(target));
        if (prop == null)
            throw new MissingMemberException("Required property missing on " + target.GetType().FullName + ".");
        if (!prop.CanWrite)
            throw new InvalidOperationException("Property " + prop.Name + " is read-only.");

        Type declaring = prop.DeclaringType;
        if (declaring == null || !declaring.IsInstanceOfType(target))
        {
            throw new InvalidOperationException(
                "Property " + (declaring?.FullName ?? "<unknown>") + "." + prop.Name +
                " target type mismatch (got " + target.GetType().FullName + ").");
        }

        if (value == null)
        {
            if (prop.PropertyType.IsValueType && Nullable.GetUnderlyingType(prop.PropertyType) == null)
            {
                throw new InvalidOperationException(
                    "Property " + declaring.FullName + "." + prop.Name + " cannot be null.");
            }
        }
        else if (!prop.PropertyType.IsInstanceOfType(value))
        {
            throw new InvalidOperationException(
                "Property " + declaring.FullName + "." + prop.Name + " value type mismatch (expected " +
                prop.PropertyType.FullName + ", got " + value.GetType().FullName + ").");
        }

        prop.SetValue(target, value);
    }

    /// <summary>
    /// Safely validates target/value types and writes <paramref name="prop"/>, reporting any mismatch
    /// or setter failure through <paramref name="logWarning"/> instead of throwing <see cref="TargetException"/>.
    /// </summary>
    internal static bool TrySetProperty(object target, PropertyInfo prop, object value, Action<string> logWarning, string diagKey)
    {
        if (target == null || prop == null || !prop.CanWrite)
        {
            logWarning?.Invoke((diagKey ?? "property") + ": unavailable target or read-only property");
            return false;
        }

        Type declaring = prop.DeclaringType;
        if (declaring == null || !declaring.IsInstanceOfType(target))
        {
            logWarning?.Invoke(
                (diagKey ?? prop.Name) + ": target type mismatch (expected " +
                (declaring?.FullName ?? "<unknown>") + ", got " + target.GetType().FullName + ")");
            return false;
        }

        if (value == null)
        {
            if (prop.PropertyType.IsValueType && Nullable.GetUnderlyingType(prop.PropertyType) == null)
            {
                logWarning?.Invoke((diagKey ?? prop.Name) + ": null value for value-type property " + prop.PropertyType.FullName);
                return false;
            }
        }
        else if (!prop.PropertyType.IsInstanceOfType(value))
        {
            logWarning?.Invoke(
                (diagKey ?? prop.Name) + ": value type mismatch (expected " +
                prop.PropertyType.FullName + ", got " + value.GetType().FullName + ")");
            return false;
        }

        try
        {
            prop.SetValue(target, value);
            return true;
        }
        catch (Exception ex)
        {
            Exception root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
            logWarning?.Invoke((diagKey ?? prop.Name) + ": " + root.GetType().Name + ": " + root.Message);
            return false;
        }
    }
}
