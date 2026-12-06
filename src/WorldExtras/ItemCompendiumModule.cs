using System;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppMoon.Forsaken;

namespace WorldExtras
{
    internal static unsafe class ItemCompendiumModule
    {
        private const string AddMethodField = "NativeMethodInfoPtr_Add_Public_Virtual_Final_New_Void_TKey_TValue_0";

        private sealed class Session
        {
            internal bool LoggedView, LoggedShow, Verified;
            internal int Activated;
            internal readonly FailureBudget Init = new(), View = new(), Show = new();
        }
        private static volatile Session _session = new();
        private static Action<string> _log;
        private static IntPtr _addMethod;
        internal static void ResetSession() => _session = new();
        internal static int ActivatedItemsCount => _session.Activated;
        internal static bool VerifiedHasItemsTab => _session.Verified;

        internal static void Install(HarmonyLib.Harmony harmony, Action<string> log)
        {
            _log = log;
            _addMethod = IntPtr.Zero;
            ResetSession();
            Patch(harmony, typeof(CompendiumCategoriesContainer), "Initialize", new[] { typeof(PlayerUIContext) }, nameof(BeforeCategoriesInitialize), false);
            Patch(harmony, typeof(CompendiumScreen), "Show", Type.EmptyTypes, nameof(AfterCompendiumShow), true);
            log("[compendium] hooks installed (2/2)");
        }

        private static void Patch(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string callback, bool postfix)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var method = type.GetMethod(name, flags, null, args, null);
            if (method == null || method.ReturnType != typeof(void)) throw new MissingMethodException(type.FullName, name);
            var hook = new HarmonyMethod(typeof(ItemCompendiumModule).GetMethod(callback, flags));
            harmony.Patch(method, prefix: postfix ? null : hook, postfix: postfix ? hook : null);
        }

        internal static void BeforeCategoriesInitialize(CompendiumCategoriesContainer __instance)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            var s = _session;
            try
            {
                if (s.Init.Disabled || __instance == null) return;
                var buttons = __instance.gameObject?.GetComponentsInChildren<CompendiumCategoryButton>(true);
                if (buttons == null) return;
                for (int i = 0; i < buttons.Length; ++i)
                {
                    var btn = buttons[i];
                    if (btn == null || btn.gameObject == null) continue;
                    int category = (int)btn.Category;
                    var controller = btn.CollectionController;
                    if (!WorldExtrasPolicy.ShouldInspectItems(category, controller != null)) continue;
                    if (!s.View.Disabled)
                    {
                        try
                        {
                            var views = controller.TryCast<CompendiumItemCollectionController>()?.CollectionViewData;
                            bool present = views != null && views.ContainsKey(CompendiumItemCategory.UtilityRune);
                            bool copy = views != null && WorldExtrasPolicy.ShouldCopyRuneView(views.ContainsKey(CompendiumItemCategory.Rune), present);
                            if (copy) CopyViewDataUnboxed(views, CompendiumItemCategory.Rune, CompendiumItemCategory.UtilityRune);
                            if (!s.LoggedView) _log?.Invoke($"[compendium] Items Rune -> UtilityRune: viewKeysAdded={(copy ? 1 : 0)}; alreadyPresent={present}");
                            s.LoggedView = true;
                            s.View.Success();
                        }
                        catch (Exception e) { s.View.Fail(_log, "[compendium] copy view", e); }
                    }
                    if (WorldExtrasPolicy.ShouldActivateCompendiumButton(category, true, btn.gameObject.activeSelf))
                    {
                        btn.gameObject.SetActive(true);
                        ++s.Activated;
                    }
                }
                s.Init.Success();
            }
            catch (Exception e) { s.Init.Fail(_log, "[compendium] initialize", e); }
        }

        // Il2CppInterop's generated Dictionary<TKey, TValue>.Add proxy passes a class-typed Il2CppSystem.ValueType
        // via Il2CppObjectBaseToPtr (the boxed object) without unboxing, causing native Add to copy the 16-byte
        // [Il2CppClass*, monitor] header into CompendiumCollectionViewData.Title/Description and crash in GetCollectionTitle.
        private static void CopyViewDataUnboxed(
            Il2CppSystem.Collections.Generic.Dictionary<CompendiumItemCategory, CompendiumCollectionViewData> views,
            CompendiumItemCategory sourceKey,
            CompendiumItemCategory targetKey)
        {
            var source = views[sourceKey];
            if (source == null || source.Pointer == IntPtr.Zero)
                throw new InvalidOperationException("CompendiumCollectionViewData source missing for " + sourceKey);

            IntPtr viewClass = Il2CppClassPointerStore<CompendiumCollectionViewData>.NativeClassPtr;
            if (viewClass == IntPtr.Zero)
                throw new InvalidOperationException("CompendiumCollectionViewData NativeClassPtr missing");
            if (!IL2CPP.il2cpp_class_is_valuetype(viewClass))
                throw new InvalidOperationException("CompendiumCollectionViewData is not an IL2CPP value type");
            if (IL2CPP.il2cpp_object_get_class(source.Pointer) != viewClass)
                throw new InvalidOperationException("CompendiumCollectionViewData boxed class mismatch");

            int instanceSize = IL2CPP.il2cpp_class_instance_size(viewClass);
            if (instanceSize < 72)
                throw new InvalidOperationException("CompendiumCollectionViewData instanceSize=" + instanceSize + " < 72");

            IntPtr titleField = IL2CPP.GetIl2CppField(viewClass, "Title");
            int titleOffset = titleField == IntPtr.Zero ? -1 : (int)IL2CPP.il2cpp_field_get_offset(titleField);
            if (titleOffset != 16)
                throw new InvalidOperationException("CompendiumCollectionViewData.Title offset=" + titleOffset + " != 16");

            IntPtr payloadPtr = IL2CPP.il2cpp_object_unbox(source.Pointer);
            if (payloadPtr == IntPtr.Zero || payloadPtr == source.Pointer)
                throw new InvalidOperationException("il2cpp_object_unbox failed for CompendiumCollectionViewData");

            IntPtr addMethod = ResolveDictionaryAddMethod(views);
            int key = (int)targetKey;
            IntPtr* args = stackalloc IntPtr[2];
            args[0] = (IntPtr)(&key);
            args[1] = payloadPtr;
            IntPtr exception = IntPtr.Zero;
            IL2CPP.il2cpp_runtime_invoke(addMethod, views.Pointer, (void**)args, ref exception);
            Il2CppException.RaiseExceptionIfNecessary(exception);
            GC.KeepAlive(source);
            GC.KeepAlive(views);

            bool valid = false;
            try
            {
                if (!views.ContainsKey(targetKey))
                    throw new InvalidOperationException("UtilityRune key missing after il2cpp_runtime_invoke Add");

                var verify = views[targetKey];
                if (verify == null || verify.Pointer == IntPtr.Zero)
                    throw new InvalidOperationException("UtilityRune read-back returned null");

                IntPtr srcTitle = source.Title?.Pointer ?? IntPtr.Zero;
                IntPtr dstTitle = verify.Title?.Pointer ?? IntPtr.Zero;
                if (dstTitle == viewClass)
                    throw new InvalidOperationException("UtilityRune Title pointer equals CompendiumCollectionViewData Il2CppClass*");

                bool match =
                    dstTitle == srcTitle &&
                    (verify.Description?.Pointer ?? IntPtr.Zero) == (source.Description?.Pointer ?? IntPtr.Zero) &&
                    (verify.ExecuteEntryButtonLabel?.Pointer ?? IntPtr.Zero) == (source.ExecuteEntryButtonLabel?.Pointer ?? IntPtr.Zero) &&
                    (verify.Icon?.Pointer ?? IntPtr.Zero) == (source.Icon?.Pointer ?? IntPtr.Zero) &&
                    (verify.Background?.Pointer ?? IntPtr.Zero) == (source.Background?.Pointer ?? IntPtr.Zero) &&
                    verify.SortOrder == source.SortOrder &&
                    verify.Layout == source.Layout &&
                    verify.LayoutFlags == source.LayoutFlags;
                if (!match)
                    throw new InvalidOperationException("UtilityRune read-back field mismatch after Add");

                GC.KeepAlive(verify);
                valid = true;
            }
            finally
            {
                if (!valid)
                {
                    try { if (views.ContainsKey(targetKey)) views.Remove(targetKey); } catch { }
                }
            }
        }

        private static IntPtr ResolveDictionaryAddMethod(
            Il2CppSystem.Collections.Generic.Dictionary<CompendiumItemCategory, CompendiumCollectionViewData> views)
        {
            IntPtr cached = _addMethod;
            if (cached != IntPtr.Zero) return cached;

            IntPtr method = IntPtr.Zero;
            FieldInfo field = typeof(Il2CppSystem.Collections.Generic.Dictionary<CompendiumItemCategory, CompendiumCollectionViewData>)
                .GetField(AddMethodField, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (field != null && field.GetValue(null) is IntPtr fromProxy && fromProxy != IntPtr.Zero)
                method = fromProxy;

            if (method == IntPtr.Zero)
            {
                for (IntPtr cls = IL2CPP.il2cpp_object_get_class(views.Pointer);
                     cls != IntPtr.Zero && method == IntPtr.Zero;
                     cls = IL2CPP.il2cpp_class_get_parent(cls))
                {
                    method = IL2CPP.il2cpp_class_get_method_from_name(cls, "Add", 2);
                }
            }

            if (method == IntPtr.Zero)
                throw new InvalidOperationException("native Dictionary.Add(TKey, TValue) not found");

            string nativeName = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_method_get_name(method));
            uint paramCount = IL2CPP.il2cpp_method_get_param_count(method);
            if (nativeName != "Add" || paramCount != 2)
                throw new InvalidOperationException("native Dictionary.Add lookup returned " + nativeName + "/" + paramCount);

            _addMethod = method;
            return method;
        }

        internal static void AfterCompendiumShow(CompendiumScreen __instance)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            var s = _session;
            try
            {
                if (s.Show.Disabled || s.LoggedShow || __instance == null) return;
                var map = __instance.CategoriesContainer?.m_categoryButtons;
                s.Verified = map != null && map.ContainsKey(CompendiumCategory.Items);
                _log?.Invoke($"[compendium] CompendiumScreen.Show verified: registeredCategories={map?.Count ?? -1}; hasItemsTab={s.Verified}");
                s.LoggedShow = true;
                s.Show.Success();
            }
            catch (Exception e) { s.Show.Fail(_log, "[compendium] show", e); }
        }
    }
}
