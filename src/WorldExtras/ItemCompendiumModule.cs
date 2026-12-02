using System;
using System.Reflection;
using HarmonyLib;
using Il2CppMoon.Forsaken;

namespace WorldExtras
{
    internal static class ItemCompendiumModule
    {
        private static Action<string> _log;
        private static bool _loggedShowCheck;
        private static bool _loggedRuneView;
        private static int _activatedItemsCount;
        private static bool _verifiedHasItemsTab;

        internal static int ActivatedItemsCount => _activatedItemsCount;
        internal static bool VerifiedHasItemsTab => _verifiedHasItemsTab;

        internal static void Install(HarmonyLib.Harmony harmony, Action<string> log)
        {
            _log = log;
            _loggedShowCheck = false;

            Patch(
                harmony,
                typeof(CompendiumCategoriesContainer),
                "Initialize",
                new[] { typeof(PlayerUIContext) },
                prefix: nameof(BeforeCategoriesInitialize));

            Patch(
                harmony,
                typeof(CompendiumScreen),
                "Show",
                Type.EmptyTypes,
                postfix: nameof(AfterCompendiumShow));

            log("[compendium] hooks installed (2/2)");
        }

        private static void Patch(
            HarmonyLib.Harmony harmony,
            Type type,
            string name,
            Type[] args,
            string prefix = null,
            string postfix = null)
        {
            var method = type.GetMethod(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static,
                null,
                args,
                null);
            if (method == null || method.ReturnType != typeof(void))
                throw new MissingMethodException(type.FullName, name);

            var pre = prefix != null
                ? new HarmonyMethod(typeof(ItemCompendiumModule).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static))
                : null;
            var post = postfix != null
                ? new HarmonyMethod(typeof(ItemCompendiumModule).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static))
                : null;
            harmony.Patch(method, prefix: pre, postfix: post);
        }

        // Prefix runs BEFORE CompendiumCategoriesContainer.Initialize scans active child buttons
        // via GetComponentsInChildren<CompendiumCategoryButton>(includeInactive: false).
        private static void BeforeCategoriesInitialize(CompendiumCategoriesContainer __instance)
        {
            if (__instance == null) return;
            try
            {
                var go = __instance.gameObject;
                if (go == null) return;
                var buttons = go.GetComponentsInChildren<CompendiumCategoryButton>(true);
                if (buttons == null) return;

                int activated = 0;
                int skippedNullController = 0;
                for (int i = 0; i < buttons.Length; i++)
                {
                    var btn = buttons[i];
                    if (btn == null || btn.gameObject == null) continue;

                    int category = (int)btn.Category;
                    bool hasController = btn.CollectionController != null;
                    bool active = btn.gameObject.activeSelf;

                    if (WorldExtrasPolicy.ShouldActivateCompendiumButton(category, hasController, active))
                    {
                        // T-093: isolated so a failed view copy never blocks activating the Items tab.
                        try
                        {
                            var items = btn.CollectionController.TryCast<CompendiumItemCollectionController>();
                            var views = items?.CollectionViewData;
                            bool hasUtility = views != null && views.ContainsKey(CompendiumItemCategory.UtilityRune);
                            bool copied = false;
                            if (views != null && WorldExtrasPolicy.ShouldCopyRuneView(
                                views.ContainsKey(CompendiumItemCategory.Rune), hasUtility))
                            {
                                views.Add(CompendiumItemCategory.UtilityRune, views[CompendiumItemCategory.Rune]);
                                copied = true;
                            }
                            if (!_loggedRuneView)
                            {
                                _loggedRuneView = true;
                                _log?.Invoke("[compendium] Items Rune -> UtilityRune: viewKeysAdded=" + (copied ? 1 : 0) +
                                    "; alreadyPresent=" + hasUtility);
                            }
                        }
                        catch (Exception e)
                        {
                            if (!_loggedRuneView)
                            {
                                _loggedRuneView = true;
                                _log?.Invoke("[compendium] Items Rune -> UtilityRune copy FAILED " + e.GetType().Name + ": " + e.Message);
                            }
                        }
                        btn.gameObject.SetActive(true);
                        activated++;
                        _activatedItemsCount++;
                        _log?.Invoke(
                            "[compendium] activated CategoryButton Items (category=" + category +
                            "; controller=" + btn.CollectionController.GetIl2CppType().Name + ")");
                    }
                    else if (!active && !hasController)
                    {
                        skippedNullController++;
                        _log?.Invoke(
                            "[compendium] kept inactive placeholder category=" + btn.Category +
                            " (" + category + ") because CollectionController is null");
                    }
                }

                if (activated > 0 || skippedNullController > 0)
                {
                    _log?.Invoke(
                        "[compendium] BeforeCategoriesInitialize summary: totalButtons=" + buttons.Length +
                        "; activatedItems=" + activated +
                        "; skippedNullController=" + skippedNullController);
                }
            }
            catch (Exception e)
            {
                _log?.Invoke("[compendium] BeforeCategoriesInitialize ERROR " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void AfterCompendiumShow(CompendiumScreen __instance)
        {
            if (__instance == null || _loggedShowCheck) return;
            try
            {
                var container = __instance.CategoriesContainer;
                var map = container?.m_categoryButtons;
                bool hasItems = map != null && map.ContainsKey(CompendiumCategory.Items);
                int count = map != null ? map.Count : -1;
                _verifiedHasItemsTab = hasItems;
                _loggedShowCheck = true;
                _log?.Invoke(
                    "[compendium] CompendiumScreen.Show verified: registeredCategories=" + count +
                    "; hasItemsTab=" + hasItems);
            }
            catch (Exception e)
            {
                _loggedShowCheck = true;
                _log?.Invoke("[compendium] AfterCompendiumShow ERROR " + e.GetType().Name + ": " + e.Message);
            }
        }
    }
}
