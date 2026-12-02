using System;
using System.Reflection;
using HarmonyLib;
using Il2CppMoon.Forsaken;

namespace WorldExtras
{
    internal static class ItemCompendiumModule
    {
        private sealed class Session
        {
            internal bool LoggedView, LoggedShow, Verified;
            internal int Activated;
            internal readonly FailureBudget Init = new(), View = new(), Show = new();
        }
        private static volatile Session _session = new();
        private static Action<string> _log;
        internal static void ResetSession() => _session = new();
        internal static int ActivatedItemsCount => _session.Activated;
        internal static bool VerifiedHasItemsTab => _session.Verified;

        internal static void Install(HarmonyLib.Harmony harmony, Action<string> log)
        {
            _log = log;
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
                            if (copy) views.Add(CompendiumItemCategory.UtilityRune, views[CompendiumItemCategory.Rune]);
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
