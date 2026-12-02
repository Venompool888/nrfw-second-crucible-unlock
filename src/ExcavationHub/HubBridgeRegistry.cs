using System;
using System.Collections.Generic;
using System.Reflection;

namespace ExcavationHub
{
    public sealed class DockedModuleEntry
    {
        public Type BridgeType { get; }
        public string AssemblyName { get; }
        public string Category { get; }
        public string TabId { get; }
        public string TabTitle { get; }
        public string StatusBadge { get; }
        public int SortOrder { get; }
        public bool HasDrawContent => DrawContentMethod != null;
        public bool HasStatusSummary => StatusSummaryMethod != null;
        public bool HasTryExecuteAction => TryExecuteActionMethod != null;

        internal PropertyInfo HubControlledProperty { get; }
        internal FieldInfo HubControlledField { get; }
        internal MethodInfo StatusSummaryMethod { get; }
        internal MethodInfo DrawContentMethod { get; }
        internal MethodInfo TryExecuteActionMethod { get; }

        public string LastError { get; internal set; } = "";

        internal DockedModuleEntry(
            Type bridgeType,
            string assemblyName,
            string category,
            string tabId,
            string tabTitle,
            string statusBadge,
            int sortOrder,
            PropertyInfo hubControlledProp,
            FieldInfo hubControlledField,
            MethodInfo statusSummaryMethod,
            MethodInfo drawContentMethod,
            MethodInfo tryExecuteActionMethod)
        {
            BridgeType = bridgeType;
            AssemblyName = assemblyName;
            Category = category;
            TabId = tabId;
            TabTitle = tabTitle;
            StatusBadge = statusBadge;
            SortOrder = sortOrder;
            HubControlledProperty = hubControlledProp;
            HubControlledField = hubControlledField;
            StatusSummaryMethod = statusSummaryMethod;
            DrawContentMethod = drawContentMethod;
            TryExecuteActionMethod = tryExecuteActionMethod;
        }
    }

    // Zero-coupling reflection registry for the locked ExcavationHubBridge contract.
    // Every reflection read/invoke is isolated so a misbehaving plugin can never crash the Hub.
    public sealed class HubBridgeRegistry
    {
        private const string ContractTypeName = "ExcavationHubBridge";
        private const BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.Static;

        private readonly List<DockedModuleEntry> _modules = new List<DockedModuleEntry>();
        private readonly HashSet<Type> _discoveredTypes = new HashSet<Type>();
        private readonly HashSet<string> _loggedErrorKeys = new HashSet<string>(StringComparer.Ordinal);
        private Action<string> _log;

        public IReadOnlyList<DockedModuleEntry> AllModules => _modules;
        public int Count => _modules.Count;

        public int ScanAssemblies(IEnumerable<Assembly> assemblies, Action<string> log = null, bool controlled = true)
        {
            if (log != null) _log = log;
            if (assemblies == null) return 0;

            int newlyAdded = 0;
            foreach (Assembly asm in assemblies)
            {
                if (asm == null) continue;
                string asmName = SafeGetAssemblyName(asm);
                if (IsSystemOrEngineAssembly(asmName)) continue;

                Type[] types = SafeGetExportedTypes(asm);
                for (int i = 0; i < types.Length; i++)
                {
                    Type t = types[i];
                    if (t == null || !t.IsClass || !string.Equals(t.Name, ContractTypeName, StringComparison.Ordinal))
                        continue;
                    if (_discoveredTypes.Contains(t)) continue;

                    DockedModuleEntry entry = TryBindBridge(t, asmName, controlled);
                    if (entry == null) continue;

                    _discoveredTypes.Add(t);
                    _modules.Add(entry);
                    newlyAdded++;
                }
            }

            if (newlyAdded > 0)
            {
                _modules.Sort(CompareModules);
            }

            return newlyAdded;
        }

        public List<DockedModuleEntry> GetModulesForCategory(string categoryId)
        {
            var result = new List<DockedModuleEntry>();
            for (int i = 0; i < _modules.Count; i++)
            {
                if (string.Equals(_modules[i].Category, categoryId, StringComparison.Ordinal))
                    result.Add(_modules[i]);
            }
            return result;
        }

        public int CountModulesForCategory(string categoryId)
        {
            int count = 0;
            for (int i = 0; i < _modules.Count; i++)
            {
                if (string.Equals(_modules[i].Category, categoryId, StringComparison.Ordinal))
                    count++;
            }
            return count;
        }

        public DockedModuleEntry FindByTabId(string tabIdHint)
        {
            if (string.IsNullOrWhiteSpace(tabIdHint)) return null;
            string hint = tabIdHint.Trim();

            for (int i = 0; i < _modules.Count; i++)
            {
                if (string.Equals(_modules[i].TabId, hint, StringComparison.OrdinalIgnoreCase))
                    return _modules[i];
            }

            string compactHint = NormalizeMatchToken(hint);
            for (int i = 0; i < _modules.Count; i++)
            {
                var m = _modules[i];
                string compactTab = NormalizeMatchToken(m.TabId);
                string compactAsm = NormalizeMatchToken(m.AssemblyName);
                string compactNs = NormalizeMatchToken(m.BridgeType.Namespace ?? "");
                if (compactTab == compactHint ||
                    compactAsm == compactHint ||
                    compactAsm == "nrfw" + compactHint ||
                    compactNs == compactHint)
                {
                    return m;
                }
            }

            for (int i = 0; i < _modules.Count; i++)
            {
                var m = _modules[i];
                if (m.TabId.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    m.AssemblyName.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return m;
                }
            }

            return null;
        }

        public string SafeGetStatusSummary(DockedModuleEntry entry)
        {
            if (Nrfw.ProcessLifetime.IsQuitting || entry == null || entry.StatusSummaryMethod == null) return "";
            try
            {
                object val = entry.StatusSummaryMethod.Invoke(null, null);
                return val as string ?? "";
            }
            catch (Exception ex)
            {
                Exception inner = Unwrap(ex);
                entry.LastError = "GetStatusSummary: " + inner.GetType().Name + ": " + inner.Message;
                LogOnce(entry.TabId, "GetStatusSummary", entry.LastError);
                return "[状态读取异常: " + inner.Message + "]";
            }
        }

        public bool SafeDrawContent(DockedModuleEntry entry, float contentWidth)
        {
            if (Nrfw.ProcessLifetime.IsQuitting || entry == null || entry.DrawContentMethod == null) return false;
            try
            {
                entry.DrawContentMethod.Invoke(null, new object[] { contentWidth });
                return true;
            }
            catch (Exception ex)
            {
                Exception inner = Unwrap(ex);
                entry.LastError = "DrawHubContent: " + inner.GetType().Name + ": " + inner.Message;
                LogOnce(entry.TabId, "DrawHubContent", entry.LastError);
                return false;
            }
        }

        public bool TryExecuteAction(DockedModuleEntry entry, string actionId, string arg)
        {
            if (Nrfw.ProcessLifetime.IsQuitting || entry == null || entry.TryExecuteActionMethod == null) return false;
            try
            {
                object res = entry.TryExecuteActionMethod.Invoke(null, new object[] { actionId ?? "", arg ?? "" });
                return res is bool b && b;
            }
            catch (Exception ex)
            {
                Exception inner = Unwrap(ex);
                entry.LastError = "TryExecuteAction(" + actionId + "): " + inner.GetType().Name + ": " + inner.Message;
                LogOnce(entry.TabId, "TryExecuteAction:" + actionId, entry.LastError);
                return false;
            }
        }

        public bool TryExecuteActionOnTab(string tabIdHint, string actionId, string arg, out string matchedTabTitle)
        {
            matchedTabTitle = "";
            DockedModuleEntry target = null;
            foreach (var module in _modules)
            {
                if (!string.Equals(module.TabId, tabIdHint, StringComparison.Ordinal)) continue;
                if (target != null) return false;
                target = module;
            }
            if (target != null && TryExecuteAction(target, actionId, arg))
            {
                matchedTabTitle = target.TabTitle;
                return true;
            }
            return false;
        }

        public bool TryExecuteActionAcrossAny(string preferredTabHint, string actionId, string arg, out string matchedTabTitle)
        {
            if (!string.IsNullOrWhiteSpace(preferredTabHint))
                return TryExecuteActionOnTab(preferredTabHint, actionId, arg, out matchedTabTitle);

            matchedTabTitle = "";
            return false;
        }

        public bool TryExecuteTeleport(string spotIdPipeAliases, out string matchedSpotId, out string matchedTabTitle)
        {
            matchedSpotId = "";
            matchedTabTitle = "";
            if (string.IsNullOrWhiteSpace(spotIdPipeAliases)) return false;

            string[] candidates = spotIdPipeAliases.Split('|', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < candidates.Length; i++)
            {
                string spot = candidates[i].Trim();
                if (spot.Length == 0) continue;
                if (TryExecuteActionAcrossAny("sandbox_tools", "teleport", spot, out matchedTabTitle))
                {
                    matchedSpotId = spot;
                    return true;
                }
            }
            return false;
        }

        internal void AcquireAll()
        {
            foreach (var module in _modules) SetHubControlled(module, true);
        }

        public void ReleaseAll()
        {
            for (int i = 0; i < _modules.Count; i++)
            {
                SetHubControlled(_modules[i], false);
            }
        }

        private DockedModuleEntry TryBindBridge(Type t, string asmName, bool controlled)
        {
            try
            {
                string rawCategory = ReadStaticString(t, "Category");
                string tabId = ReadStaticString(t, "TabId");
                string tabTitle = ReadStaticString(t, "TabTitle");
                string rawBadge = ReadStaticString(t, "StatusBadge");
                int sortOrder = ReadStaticInt(t, "SortOrder", 100);

                if (string.IsNullOrWhiteSpace(tabId))
                    tabId = !string.IsNullOrWhiteSpace(t.Namespace) ? t.Namespace : asmName;
                if (string.IsNullOrWhiteSpace(tabTitle))
                    tabTitle = tabId;

                string category = HubPolicy.NormalizeCategory(rawCategory);
                string badge = HubPolicy.NormalizeBadge(rawBadge);

                PropertyInfo hubCtrlProp = t.GetProperty("HubControlled", StaticFlags);
                if (hubCtrlProp != null && (!hubCtrlProp.CanWrite || hubCtrlProp.PropertyType != typeof(bool)))
                    hubCtrlProp = null;

                FieldInfo hubCtrlField = hubCtrlProp == null ? t.GetField("HubControlled", StaticFlags) : null;
                if (hubCtrlField != null && (hubCtrlField.IsInitOnly || hubCtrlField.FieldType != typeof(bool)))
                    hubCtrlField = null;

                MethodInfo statusSummary = t.GetMethod("GetStatusSummary", StaticFlags, null, Type.EmptyTypes, null);
                if (statusSummary != null && statusSummary.ReturnType != typeof(string))
                    statusSummary = null;

                MethodInfo drawContent = t.GetMethod("DrawHubContent", StaticFlags, null, new[] { typeof(float) }, null);
                if (drawContent != null && drawContent.ReturnType != typeof(void))
                    drawContent = null;

                MethodInfo tryExec = t.GetMethod("TryExecuteAction", StaticFlags, null, new[] { typeof(string), typeof(string) }, null);
                if (tryExec != null && tryExec.ReturnType != typeof(bool))
                    tryExec = null;

                var entry = new DockedModuleEntry(
                    t,
                    asmName,
                    category,
                    tabId.Trim(),
                    tabTitle.Trim(),
                    badge,
                    sortOrder,
                    hubCtrlProp,
                    hubCtrlField,
                    statusSummary,
                    drawContent,
                    tryExec);

                SetHubControlled(entry, controlled);
                _log?.Invoke(
                    "bridge docked: tab=" + entry.TabId +
                    " title='" + entry.TabTitle + "'" +
                    " category=" + entry.Category +
                    " badge=" + entry.StatusBadge +
                    " sort=" + entry.SortOrder +
                    " draw=" + entry.HasDrawContent +
                    " exec=" + entry.HasTryExecuteAction +
                    " asm=" + asmName);
                return entry;
            }
            catch (Exception ex)
            {
                Exception inner = Unwrap(ex);
                LogOnce(t.FullName ?? asmName, "Bind", "bridge bind failed: " + inner.GetType().Name + ": " + inner.Message);
                return null;
            }
        }

        private void SetHubControlled(DockedModuleEntry entry, bool controlled)
        {
            try
            {
                if (entry.HubControlledProperty != null)
                {
                    entry.HubControlledProperty.SetValue(null, controlled);
                }
                else if (entry.HubControlledField != null)
                {
                    entry.HubControlledField.SetValue(null, controlled);
                }
            }
            catch (Exception ex)
            {
                Exception inner = Unwrap(ex);
                LogOnce(entry.TabId, "HubControlled=" + controlled, "failed to set HubControlled: " + inner.Message);
                if (controlled) throw new InvalidOperationException("cannot acquire module " + entry.TabId, inner);
            }
        }

        private static string ReadStaticString(Type t, string memberName)
        {
            PropertyInfo prop = t.GetProperty(memberName, StaticFlags);
            if (prop != null && prop.CanRead && prop.PropertyType == typeof(string))
                return prop.GetValue(null) as string ?? "";

            FieldInfo field = t.GetField(memberName, StaticFlags);
            if (field != null && field.FieldType == typeof(string))
                return field.GetValue(null) as string ?? "";

            return "";
        }

        private static int ReadStaticInt(Type t, string memberName, int defaultValue)
        {
            PropertyInfo prop = t.GetProperty(memberName, StaticFlags);
            if (prop != null && prop.CanRead && prop.PropertyType == typeof(int))
            {
                object v = prop.GetValue(null);
                return v is int i ? i : defaultValue;
            }

            FieldInfo field = t.GetField(memberName, StaticFlags);
            if (field != null && field.FieldType == typeof(int))
            {
                object v = field.GetValue(null);
                return v is int i ? i : defaultValue;
            }

            return defaultValue;
        }

        private static int CompareModules(DockedModuleEntry a, DockedModuleEntry b)
        {
            int c = string.CompareOrdinal(a.Category, b.Category);
            if (c != 0) return c;
            c = a.SortOrder.CompareTo(b.SortOrder);
            if (c != 0) return c;
            return string.CompareOrdinal(a.TabId, b.TabId);
        }

        private static string NormalizeMatchToken(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            char[] buf = new char[raw.Length];
            int n = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                if (char.IsLetterOrDigit(ch))
                    buf[n++] = char.ToLowerInvariant(ch);
            }
            return new string(buf, 0, n);
        }

        private static string SafeGetAssemblyName(Assembly asm)
        {
            try { return asm.GetName().Name ?? ""; }
            catch { return ""; }
        }

        private static bool IsSystemOrEngineAssembly(string asmName)
        {
            if (string.IsNullOrEmpty(asmName)) return true;
            return asmName.StartsWith("System", StringComparison.Ordinal) ||
                   asmName.StartsWith("Microsoft.", StringComparison.Ordinal) ||
                   asmName.StartsWith("UnityEngine", StringComparison.Ordinal) ||
                   asmName.StartsWith("Unity.", StringComparison.Ordinal) ||
                   asmName.StartsWith("Il2Cpp", StringComparison.Ordinal) ||
                   asmName == "mscorlib" ||
                   asmName == "netstandard" ||
                   asmName == "0Harmony" ||
                   asmName == "MelonLoader" ||
                   asmName == "MonoMod.RuntimeDetour" ||
                   asmName == "MonoMod.Utils" ||
                   asmName == "NRFWExcavationHub";
        }

        private static Type[] SafeGetExportedTypes(Assembly asm)
        {
            try
            {
                return asm.GetExportedTypes();
            }
            catch (ReflectionTypeLoadException rtle)
            {
                return rtle.Types ?? Array.Empty<Type>();
            }
            catch
            {
                try { return asm.GetTypes(); }
                catch { return Array.Empty<Type>(); }
            }
        }

        private static Exception Unwrap(Exception ex) =>
            ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;

        private void LogOnce(string tabId, string op, string message)
        {
            string key = tabId + "|" + op;
            if (_loggedErrorKeys.Add(key))
            {
                _log?.Invoke("bridge error [" + tabId + "/" + op + "]: " + message);
            }
        }
    }
}
