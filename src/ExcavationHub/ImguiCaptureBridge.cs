using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace ExcavationHub
{
    internal enum CapturedNodeKind
    {
        Root = 0,
        Vertical = 1,
        Horizontal = 2,
        ScrollView = 3,
        Label = 4,
        Button = 5,
        Toggle = 6,
        Slider = 7,
        TextField = 8,
        Space = 9,
        FlexibleSpace = 10,
    }

    internal sealed class CapturedNode
    {
        internal CapturedNodeKind Kind;
        internal int ControlId = -1;
        internal string Text = "";
        internal bool BoolValue;
        internal float FloatValue;
        internal float MinValue;
        internal float MaxValue;
        internal float SpacePixels;
        internal float WidthHint = -1f;
        internal float HeightHint = -1f;
        internal bool ExpandWidth;
        internal bool IsCard;
        internal Color TintColor = Color.white;
        internal Color BgColor = Color.white;
        internal Vector2 ScrollPos;
        internal readonly List<CapturedNode> Children = new List<CapturedNode>();
    }

    internal sealed class CapturedTree
    {
        internal string ModuleTabId = "";
        internal string Signature = "";
        internal CapturedNode Root;
    }

    /// <summary>
    /// Captures GUILayout/GUI calls made inside docked module DrawHubContent(float) passes
    /// and bridges interactive state (button clicks, toggles, sliders, text fields, scroll views)
    /// back into the docked module on the next OnGUI Repaint pass.
    /// Every patched method is verified icf_cnt=1 in MethodAddressToToken.db.
    /// </summary>
    internal static class ImguiCaptureBridge
    {
        private static HarmonyLib.Harmony _harmony;
        private static bool _installed;
        private static bool _capturing;

        private static CapturedNode _root;
        private static readonly Stack<CapturedNode> GroupStack = new Stack<CapturedNode>();
        private static int _nextControlId;
        private static Color _currentColor = Color.white;
        private static Color _currentBgColor = Color.white;
        private static Color _currentContentColor = Color.white;
        private static bool _currentEnabled = true;
        private static GUISkin _captureSkin;

        private static readonly Dictionary<IntPtr, (int Kind, float Value)> OptionHints = new Dictionary<IntPtr, (int, float)>();

        // Pending user interactions from uGUI Canvas controls
        private static string _activeModuleTabId = "";
        private static int _pendingButtonClickId = -1;
        private static readonly Dictionary<int, bool> PendingToggleValues = new Dictionary<int, bool>();
        private static readonly Dictionary<int, float> PendingSliderValues = new Dictionary<int, float>();
        private static readonly Dictionary<int, string> PendingTextValues = new Dictionary<int, string>();
        private static readonly Dictionary<int, Vector2> PendingScrollValues = new Dictionary<int, Vector2>();

        internal static CapturedTree LatestTree { get; private set; }

        internal static void Install(Action<string> log)
        {
            if (_installed) return;
            _installed = true;

            var harmony = new HarmonyLib.Harmony("NRFW.ExcavationHub.ImguiCapture");
            try
            {
                var optArrayType = typeof(Il2CppReferenceArray<GUILayoutOption>);

                PatchPrefix(harmony, typeof(GUILayout), "DoLabel",
                    new[] { typeof(GUIContent), typeof(GUIStyle), optArrayType }, nameof(BeforeDoLabel));
                PatchPrefix(harmony, typeof(GUILayout), "DoButton",
                    new[] { typeof(GUIContent), typeof(GUIStyle), optArrayType }, nameof(BeforeDoButton));
                PatchPrefix(harmony, typeof(GUILayout), "DoToggle",
                    new[] { typeof(bool), typeof(GUIContent), typeof(GUIStyle), optArrayType }, nameof(BeforeDoToggle));
                PatchPrefix(harmony, typeof(GUILayout), "DoHorizontalSlider",
                    new[] { typeof(float), typeof(float), typeof(float), typeof(GUIStyle), typeof(GUIStyle), optArrayType }, nameof(BeforeDoHorizontalSlider));
                PatchPrefix(harmony, typeof(GUILayout), "DoTextField",
                    new[] { typeof(string), typeof(int), typeof(bool), typeof(GUIStyle), optArrayType }, nameof(BeforeDoTextField));
                PatchPrefix(harmony, typeof(GUILayout), "Space",
                    new[] { typeof(float) }, nameof(BeforeSpace));
                PatchPrefix(harmony, typeof(GUILayout), "FlexibleSpace",
                    Type.EmptyTypes, nameof(BeforeFlexibleSpace));
                PatchPrefix(harmony, typeof(GUILayout), "BeginHorizontal",
                    new[] { typeof(GUIContent), typeof(GUIStyle), optArrayType }, nameof(BeforeBeginHorizontal));
                PatchPrefix(harmony, typeof(GUILayout), "BeginVertical",
                    new[] { typeof(GUIContent), typeof(GUIStyle), optArrayType }, nameof(BeforeBeginVertical));
                PatchPrefix(harmony, typeof(GUILayoutUtility), "EndLayoutGroup",
                    Type.EmptyTypes, nameof(BeforeEndLayoutGroup));
                PatchPrefix(harmony, typeof(GUILayout), "BeginScrollView",
                    new[] { typeof(Vector2), typeof(bool), typeof(bool), typeof(GUIStyle), typeof(GUIStyle), typeof(GUIStyle), optArrayType },
                    nameof(BeforeBeginScrollView));
                PatchPrefix(harmony, typeof(GUILayout), "EndScrollView",
                    Type.EmptyTypes, nameof(BeforeEndScrollViewNoArg));
                PatchPrefix(harmony, typeof(GUILayout), "EndScrollView",
                    new[] { typeof(bool) }, nameof(BeforeEndScrollViewBool));

                PatchPostfix(harmony, typeof(GUILayout), "Width", new[] { typeof(float) }, nameof(AfterWidth));
                PatchPostfix(harmony, typeof(GUILayout), "Height", new[] { typeof(float) }, nameof(AfterHeight));
                PatchPostfix(harmony, typeof(GUILayout), "ExpandWidth", new[] { typeof(bool) }, nameof(AfterExpandWidth));

                PatchPrefix(harmony, typeof(GUI), "set_color", new[] { typeof(Color) }, nameof(BeforeSetColor));
                PatchPrefix(harmony, typeof(GUI), "set_backgroundColor", new[] { typeof(Color) }, nameof(BeforeSetBgColor));
                PatchPrefix(harmony, typeof(GUI), "set_contentColor", new[] { typeof(Color) }, nameof(BeforeSetContentColor));
                PatchPrefix(harmony, typeof(GUI), "get_backgroundColor", Type.EmptyTypes, nameof(BeforeGetBgColor));
                PatchPrefix(harmony, typeof(GUI), "get_contentColor", Type.EmptyTypes, nameof(BeforeGetContentColor));
                PatchPrefix(harmony, typeof(GUI), "get_enabled", Type.EmptyTypes, nameof(BeforeGetEnabled));
                PatchPrefix(harmony, typeof(GUI), "set_enabled", new[] { typeof(bool) }, nameof(BeforeSetEnabled));
                PatchPrefix(harmony, typeof(GUI), "get_skin", Type.EmptyTypes, nameof(BeforeGetSkin));
                PatchPrefix(harmony, typeof(GUIUtility), "CheckOnGUI", Type.EmptyTypes, nameof(BeforeCheckOnGUI));

                _harmony = harmony;
                log?.Invoke("IMGUI->uGUI capture bridge installed (25 icf-unique GUILayout/GUI/GUIUtility hooks)");
            }
            catch (Exception ex)
            {
                try { harmony.UnpatchSelf(); } catch { }
                _harmony = null;
                log?.Invoke("WARN IMGUI capture hook install failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        internal static void Uninstall()
        {
            _capturing = false;
            _currentEnabled = true;
            ClearPendingInteractions("");
            LatestTree = null;
            if (_captureSkin != null)
            {
                try { UnityEngine.Object.Destroy(_captureSkin); } catch { }
                _captureSkin = null;
            }
            if (_harmony != null)
            {
                try { _harmony.UnpatchSelf(); } catch { }
                _harmony = null;
            }
            _installed = false;
        }

        internal static void ClearPendingInteractions(string newModuleTabId)
        {
            _activeModuleTabId = newModuleTabId ?? "";
            _pendingButtonClickId = -1;
            PendingToggleValues.Clear();
            PendingSliderValues.Clear();
            PendingTextValues.Clear();
            PendingScrollValues.Clear();
        }

        internal static void QueueButtonClick(int controlId) => _pendingButtonClickId = controlId;
        internal static void QueueToggleValue(int controlId, bool val) => PendingToggleValues[controlId] = val;
        internal static void QueueSliderValue(int controlId, float val) => PendingSliderValues[controlId] = val;
        internal static void QueueTextValue(int controlId, string val) => PendingTextValues[controlId] = val ?? "";
        internal static void QueueScrollValue(int controlId, Vector2 val) => PendingScrollValues[controlId] = val;

        internal static bool CaptureDraw(HubBridgeRegistry registry, DockedModuleEntry entry, float contentWidth)
        {
            if (registry == null || entry == null || !entry.HasDrawContent)
            {
                LatestTree = null;
                return false;
            }

            if (!string.Equals(_activeModuleTabId, entry.TabId, StringComparison.Ordinal))
            {
                ClearPendingInteractions(entry.TabId);
            }

            _root = new CapturedNode { Kind = CapturedNodeKind.Root };
            GroupStack.Clear();
            GroupStack.Push(_root);
            _nextControlId = 0;
            _currentColor = Color.white;
            _currentBgColor = Color.white;
            _currentContentColor = Color.white;
            _currentEnabled = true;
            OptionHints.Clear();

            bool ok;
            _capturing = true;
            try
            {
                ok = registry.SafeDrawContent(entry, contentWidth);
            }
            finally
            {
                _capturing = false;
                OptionHints.Clear();
                GroupStack.Clear();
            }

            // Button clicks are one-shot edge triggers.
            _pendingButtonClickId = -1;

            var sb = new StringBuilder(256);
            sb.Append(entry.TabId).Append(':');
            AppendSignature(_root, sb);

            LatestTree = new CapturedTree
            {
                ModuleTabId = entry.TabId,
                Signature = sb.ToString(),
                Root = _root,
            };
            _root = null;
            return ok;
        }

        private static CapturedNode CurrentParent => GroupStack.Count > 0 ? GroupStack.Peek() : _root;

        private static void AppendSignature(CapturedNode node, StringBuilder sb)
        {
            sb.Append((int)node.Kind);
            if (node.IsCard) sb.Append('c');
            if (node.WidthHint > 0f) sb.Append('w').Append((int)node.WidthHint);
            if (node.HeightHint > 0f) sb.Append('h').Append((int)node.HeightHint);
            if (node.Children.Count > 0)
            {
                sb.Append('[');
                for (int i = 0; i < node.Children.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    AppendSignature(node.Children[i], sb);
                }
                sb.Append(']');
            }
        }

        private static void ApplyOptions(CapturedNode node, Il2CppReferenceArray<GUILayoutOption> options)
        {
            if (options == null) return;
            for (int i = 0; i < options.Length; i++)
            {
                GUILayoutOption opt = options[i];
                if (opt == null) continue;
                if (OptionHints.TryGetValue(opt.Pointer, out var hint))
                {
                    if (hint.Kind == 0) node.WidthHint = hint.Value;
                    else if (hint.Kind == 1) node.HeightHint = hint.Value;
                    else if (hint.Kind == 2) node.ExpandWidth = hint.Value > 0.5f;
                }
            }
        }

        private static Color EffectiveTextColor() =>
            new Color(_currentColor.r * _currentContentColor.r,
                _currentColor.g * _currentContentColor.g,
                _currentColor.b * _currentContentColor.b,
                _currentColor.a * _currentContentColor.a);

        // ---- Harmony Patches --------------------------------------------------------------------

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string callback)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            MethodInfo target = type.GetMethod(name, flags, null, args, null);
            if (target == null) throw new MissingMethodException(type.FullName, name);
            MethodInfo hook = typeof(ImguiCaptureBridge).GetMethod(callback, BindingFlags.NonPublic | BindingFlags.Static);
            if (hook == null) throw new MissingMethodException(typeof(ImguiCaptureBridge).FullName, callback);
            harmony.Patch(target, prefix: new HarmonyMethod(hook) { priority = HarmonyLib.Priority.First });
        }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string callback)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            MethodInfo target = type.GetMethod(name, flags, null, args, null);
            if (target == null) throw new MissingMethodException(type.FullName, name);
            MethodInfo hook = typeof(ImguiCaptureBridge).GetMethod(callback, BindingFlags.NonPublic | BindingFlags.Static);
            if (hook == null) throw new MissingMethodException(typeof(ImguiCaptureBridge).FullName, callback);
            harmony.Patch(target, postfix: new HarmonyMethod(hook));
        }

        private static bool BeforeDoLabel(GUIContent __0, GUIStyle __1, Il2CppReferenceArray<GUILayoutOption> __2)
        {
            if (!_capturing) return true;
            var node = new CapturedNode
            {
                Kind = CapturedNodeKind.Label,
                ControlId = _nextControlId++,
                Text = __0?.text ?? "",
                TintColor = EffectiveTextColor(),
            };
            ApplyOptions(node, __2);
            CurrentParent?.Children.Add(node);
            return false;
        }

        private static bool BeforeDoButton(GUIContent __0, GUIStyle __1, Il2CppReferenceArray<GUILayoutOption> __2, ref bool __result)
        {
            if (!_capturing) return true;
            int id = _nextControlId++;
            var node = new CapturedNode
            {
                Kind = CapturedNodeKind.Button,
                ControlId = id,
                Text = __0?.text ?? "",
                TintColor = EffectiveTextColor(),
                BgColor = _currentBgColor,
            };
            ApplyOptions(node, __2);
            CurrentParent?.Children.Add(node);
            __result = _pendingButtonClickId == id;
            return false;
        }

        private static bool BeforeDoToggle(bool __0, GUIContent __1, GUIStyle __2, Il2CppReferenceArray<GUILayoutOption> __3, ref bool __result)
        {
            if (!_capturing) return true;
            int id = _nextControlId++;
            bool val = PendingToggleValues.TryGetValue(id, out bool pending) ? pending : __0;
            PendingToggleValues.Remove(id);
            var node = new CapturedNode
            {
                Kind = CapturedNodeKind.Toggle,
                ControlId = id,
                BoolValue = val,
                Text = __1?.text ?? "",
                TintColor = EffectiveTextColor(),
            };
            ApplyOptions(node, __3);
            CurrentParent?.Children.Add(node);
            __result = val;
            return false;
        }

        private static bool BeforeDoHorizontalSlider(
            float __0, float __1, float __2, GUIStyle __3, GUIStyle __4, Il2CppReferenceArray<GUILayoutOption> __5, ref float __result)
        {
            if (!_capturing) return true;
            int id = _nextControlId++;
            float val = PendingSliderValues.TryGetValue(id, out float pending) ? pending : __0;
            PendingSliderValues.Remove(id);
            var node = new CapturedNode
            {
                Kind = CapturedNodeKind.Slider,
                ControlId = id,
                FloatValue = val,
                MinValue = __1,
                MaxValue = __2,
            };
            ApplyOptions(node, __5);
            CurrentParent?.Children.Add(node);
            __result = val;
            return false;
        }

        private static bool BeforeDoTextField(
            string __0, int __1, bool __2, GUIStyle __3, Il2CppReferenceArray<GUILayoutOption> __4, ref string __result)
        {
            if (!_capturing) return true;
            int id = _nextControlId++;
            string val = PendingTextValues.TryGetValue(id, out string pending) ? pending : (__0 ?? "");
            PendingTextValues.Remove(id);
            var node = new CapturedNode
            {
                Kind = CapturedNodeKind.TextField,
                ControlId = id,
                Text = val,
            };
            ApplyOptions(node, __4);
            CurrentParent?.Children.Add(node);
            __result = val;
            return false;
        }

        private static bool BeforeSpace(float __0)
        {
            if (!_capturing) return true;
            CurrentParent?.Children.Add(new CapturedNode
            {
                Kind = CapturedNodeKind.Space,
                ControlId = _nextControlId++,
                SpacePixels = __0,
            });
            return false;
        }

        private static bool BeforeFlexibleSpace()
        {
            if (!_capturing) return true;
            CurrentParent?.Children.Add(new CapturedNode
            {
                Kind = CapturedNodeKind.FlexibleSpace,
                ControlId = _nextControlId++,
            });
            return false;
        }

        private static bool BeforeBeginHorizontal(GUIContent __0, GUIStyle __1, Il2CppReferenceArray<GUILayoutOption> __2)
        {
            if (!_capturing) return true;
            var node = new CapturedNode
            {
                Kind = CapturedNodeKind.Horizontal,
                ControlId = _nextControlId++,
                IsCard = IsStyledBox(__1),
            };
            ApplyOptions(node, __2);
            CurrentParent?.Children.Add(node);
            GroupStack.Push(node);
            return false;
        }

        private static bool BeforeBeginVertical(GUIContent __0, GUIStyle __1, Il2CppReferenceArray<GUILayoutOption> __2)
        {
            if (!_capturing) return true;
            var node = new CapturedNode
            {
                Kind = CapturedNodeKind.Vertical,
                ControlId = _nextControlId++,
                IsCard = IsStyledBox(__1),
            };
            ApplyOptions(node, __2);
            CurrentParent?.Children.Add(node);
            GroupStack.Push(node);
            return false;
        }

        private static bool IsStyledBox(GUIStyle style)
        {
            if (style == null) return false;
            try
            {
                GUIStyle none = GUIStyle.none;
                return none == null || style.Pointer != none.Pointer;
            }
            catch
            {
                return false;
            }
        }

        private static bool BeforeEndLayoutGroup()
        {
            if (!_capturing) return true;
            if (GroupStack.Count > 1) GroupStack.Pop();
            return false;
        }

        private static bool BeforeBeginScrollView(
            Vector2 __0, bool __1, bool __2, GUIStyle __3, GUIStyle __4, GUIStyle __5,
            Il2CppReferenceArray<GUILayoutOption> __6, ref Vector2 __result)
        {
            if (!_capturing) return true;
            int id = _nextControlId++;
            Vector2 pos = PendingScrollValues.TryGetValue(id, out Vector2 pending) ? pending : __0;
            PendingScrollValues.Remove(id);
            var node = new CapturedNode
            {
                Kind = CapturedNodeKind.ScrollView,
                ControlId = id,
                ScrollPos = pos,
            };
            ApplyOptions(node, __6);
            CurrentParent?.Children.Add(node);
            GroupStack.Push(node);
            __result = pos;
            return false;
        }

        private static bool BeforeEndScrollViewNoArg() => PopScrollGroupIfCapturing();
        private static bool BeforeEndScrollViewBool() => PopScrollGroupIfCapturing();

        private static bool PopScrollGroupIfCapturing()
        {
            if (!_capturing) return true;
            if (GroupStack.Count > 1) GroupStack.Pop();
            return false;
        }

        private static void AfterWidth(float __0, GUILayoutOption __result)
        {
            if (_capturing && __result != null) OptionHints[__result.Pointer] = (0, __0);
        }

        private static void AfterHeight(float __0, GUILayoutOption __result)
        {
            if (_capturing && __result != null) OptionHints[__result.Pointer] = (1, __0);
        }

        private static void AfterExpandWidth(bool __0, GUILayoutOption __result)
        {
            if (_capturing && __result != null) OptionHints[__result.Pointer] = (2, __0 ? 1f : 0f);
        }

        private static bool BeforeSetColor(Color __0)
        {
            if (!_capturing) return true;
            _currentColor = __0;
            return false;
        }

        private static bool BeforeSetBgColor(Color __0)
        {
            if (!_capturing) return true;
            _currentBgColor = __0;
            return false;
        }

        private static bool BeforeSetContentColor(Color __0)
        {
            if (!_capturing) return true;
            _currentContentColor = __0;
            return false;
        }

        private static bool BeforeGetBgColor(ref Color __result)
        {
            if (!_capturing) return true;
            __result = _currentBgColor;
            return false;
        }

        private static bool BeforeGetContentColor(ref Color __result)
        {
            if (!_capturing) return true;
            __result = _currentContentColor;
            return false;
        }

        private static bool BeforeGetEnabled(ref bool __result)
        {
            if (!_capturing) return true;
            __result = _currentEnabled;
            return false;
        }

        private static bool BeforeSetEnabled(bool __0)
        {
            if (!_capturing) return true;
            _currentEnabled = __0;
            return false;
        }

        private static bool BeforeCheckOnGUI() => !_capturing;

        private static bool BeforeGetSkin(ref GUISkin __result)
        {
            if (!_capturing) return true;
            __result = EnsureCaptureSkin();
            return false;
        }

        private static GUISkin EnsureCaptureSkin()
        {
            if (_captureSkin != null) return _captureSkin;
            var skin = ScriptableObject.CreateInstance<GUISkin>();
            skin.hideFlags = HideFlags.HideAndDontSave;
            if (skin.box == null) skin.box = new GUIStyle();
            if (skin.label == null) skin.label = new GUIStyle();
            if (skin.textField == null) skin.textField = new GUIStyle();
            if (skin.button == null) skin.button = new GUIStyle();
            if (skin.toggle == null) skin.toggle = new GUIStyle();
            if (skin.horizontalSlider == null) skin.horizontalSlider = new GUIStyle();
            if (skin.horizontalSliderThumb == null) skin.horizontalSliderThumb = new GUIStyle();
            if (skin.horizontalScrollbar == null) skin.horizontalScrollbar = new GUIStyle();
            if (skin.verticalScrollbar == null) skin.verticalScrollbar = new GUIStyle();
            if (skin.scrollView == null) skin.scrollView = new GUIStyle();
            _captureSkin = skin;
            return _captureSkin;
        }
    }
}
