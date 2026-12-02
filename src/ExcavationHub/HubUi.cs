using System;
using System.Collections.Generic;
using System.Threading;
using MelonLoader;
using UnityEngine;

namespace ExcavationHub
{
    public sealed partial class ExcavationHubMod
    {
        private const float TopBarHeight = 46f;
        private const float BottomBarHeight = 42f;

        private static string _activeCategory = HubPolicy.CatOverview;
        private static readonly Dictionary<string, string> ActiveSubTabByCategory =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private static Vector2 _overviewScroll;
        private static Vector2 _moduleContentScroll;
        private static Vector2 _codexListScroll;
        private static Vector2 _codexDetailScroll;

        // Archaeology Codex UI state
        private static int _codexCategoryFilter = -1; // -1 = all, 0..3 = FragmentCategory
        private static string _codexSearch = "";
        private static string _selectedFragmentId = ArchaeologyCodexCatalog.All[0].Id;

        // Bottom status bar toast
        private static string _statusToast = "就绪 — 按 F2 开关总控台，点击左侧分类浏览已对接挖掘模块与考古档案馆";

        private static void SetToast(string message)
        {
            _statusToast = DateTime.Now.ToString("HH:mm:ss") + "  " + (message ?? "");
        }

        private static void DrawHubWindow()
        {
            GUI.depth = -100;

            HubRect hub = HubPolicy.ComputeHubRect(Screen.width, Screen.height);
            Rect winRect = new Rect(hub.X, hub.Y, hub.Width, hub.Height);

            // Outer obsidian backdrop + crisp 2px Cerim amber-gold border
            HubTheme.DrawSolidRect(winRect, HubTheme.TexObsidian);
            HubTheme.DrawBorder(winRect, 2f, HubTheme.TexGold);
            HubTheme.DrawBorder(new Rect(winRect.x + 2f, winRect.y + 2f, winRect.width - 4f, winRect.height - 4f), 1f, HubTheme.TexGoldDim);

            // Top Chrome Bar
            Rect topRect = new Rect(winRect.x + 2f, winRect.y + 2f, winRect.width - 4f, TopBarHeight);
            DrawTopBar(topRect);
            HubTheme.DrawSolidRect(new Rect(topRect.x, topRect.yMax, topRect.width, 1f), HubTheme.TexGoldDim);

            // Bottom Status Bar
            Rect bottomRect = new Rect(winRect.x + 2f, winRect.yMax - BottomBarHeight - 2f, winRect.width - 4f, BottomBarHeight);
            HubTheme.DrawSolidRect(new Rect(bottomRect.x, bottomRect.y - 1f, bottomRect.width, 1f), HubTheme.TexBorder);
            DrawBottomBar(bottomRect);

            // Middle body (Left Rail + Main Content)
            float bodyY = topRect.yMax + 1f;
            float bodyH = Math.Max(100f, bottomRect.y - 1f - bodyY);
            float railW = HubPolicy.ComputeLeftRailWidth(hub.Width);

            Rect railRect = new Rect(winRect.x + 2f, bodyY, railW, bodyH);
            DrawLeftRail(railRect);
            HubTheme.DrawSolidRect(new Rect(railRect.xMax, bodyY, 1f, bodyH), HubTheme.TexBorder);

            Rect mainRect = new Rect(railRect.xMax + 1f, bodyY, Math.Max(120f, winRect.xMax - 2f - (railRect.xMax + 1f)), bodyH);
            DrawMainPane(mainRect);

            ConsumeHubEvents(winRect);
        }

        private static void DrawTopBar(Rect rect)
        {
            HubTheme.DrawSolidRect(rect, HubTheme.TexChrome);

            GUILayout.BeginArea(new Rect(rect.x + 12f, rect.y + 6f, rect.width - 24f, rect.height - 12f));
            GUILayout.BeginHorizontal();

            GUILayout.Label(
                "<b><color=#D4A44A>❖ 恶意不息 · 考古挖掘总控台</color></b>  <color=#8E897F>v" + HubPolicy.Version + "</color>",
                HubTheme.StyleTitle,
                GUILayout.Height(32f));

            GUILayout.FlexibleSpace();

            // Live session status pill
            GUILayout.Label(BuildSessionBadgeText(), HubTheme.StyleBadge, GUILayout.Height(32f));
            GUILayout.Space(10f);

            if (GUILayout.Button("<b>[" + _settings.HotkeyName + " / Esc 关闭]</b>", HubTheme.StyleActionBtn, GUILayout.Width(116f), GUILayout.Height(28f)))
            {
                SetHubOpen(false, closedByEscape: false);
            }

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private static string BuildSessionBadgeText()
        {
            int offline = Volatile.Read(ref _offlineState);
            int level = Volatile.Read(ref _heroLevel);
            string sessionPart = offline switch
            {
                1 => "<color=#34D399><b>● 单机安全</b></color>",
                2 => "<color=#FBBF24><b>● 联机只读</b></color>",
                _ => "<color=#94A3B8><b>● 主菜单 / 待入世</b></color>",
            };
            string levelPart = level > 0 ? "  <color=#E8E4DC>Lv." + level + "</color>" : "";
            string modPart = "  <color=#D4A44A>已对接 " + Registry.Count + " 模块</color>";
            return sessionPart + levelPart + modPart;
        }

        private static void DrawLeftRail(Rect rect)
        {
            HubTheme.DrawSolidRect(rect, HubTheme.TexRail);

            float pad = 8f;
            float y = rect.y + 10f;
            float btnW = rect.width - pad * 2f;
            float btnH = 38f;

            for (int i = 0; i < HubPolicy.Categories.Length; i++)
            {
                HubCategoryDefinition cat = HubPolicy.Categories[i];
                bool selected = string.Equals(_activeCategory, cat.Id, StringComparison.Ordinal);

                int badgeCount = cat.Id == HubPolicy.CatArchaeology
                    ? 1 + Registry.CountModulesForCategory(cat.Id)
                    : Registry.CountModulesForCategory(cat.Id);

                string suffix = cat.Id == HubPolicy.CatOverview
                    ? ""
                    : "  <color=#9E988D>(" + badgeCount + ")</color>";

                string label = selected
                    ? "<b>" + cat.Title + "</b>" + suffix
                    : cat.Title + suffix;

                Rect btnRect = new Rect(rect.x + pad, y, btnW, btnH);
                if (GUI.Button(btnRect, label, selected ? HubTheme.StyleRailBtnActive : HubTheme.StyleRailBtn))
                {
                    _activeCategory = cat.Id;
                }

                if (selected)
                {
                    HubTheme.DrawSolidRect(new Rect(btnRect.x, btnRect.y + 3f, 3f, btnRect.height - 6f), HubTheme.TexGold);
                }

                y += btnH + 5f;
            }

            // Bottom subtle CJK font indicator
            Rect footRect = new Rect(rect.x + 10f, rect.yMax - 26f, rect.width - 20f, 20f);
            string fontTag = HubTheme.HasCjkFont
                ? "<color=#34D399>● 中文字体已就绪</color>"
                : "<color=#FBBF24>● 默认字体回退</color>";
            GUI.Label(footRect, fontTag, HubTheme.StyleSmall);
        }

        private static void DrawMainPane(Rect rect)
        {
            Rect inner = new Rect(rect.x + 12f, rect.y + 10f, Math.Max(100f, rect.width - 24f), Math.Max(80f, rect.height - 18f));
            GUILayout.BeginArea(inner);

            if (_activeCategory == HubPolicy.CatOverview)
            {
                DrawOverviewTab(inner.width);
            }
            else if (_activeCategory == HubPolicy.CatArchaeology)
            {
                DrawArchaeologyCategory(inner.width, inner.height);
            }
            else
            {
                DrawDockedCategory(_activeCategory, inner.width);
            }

            GUILayout.EndArea();
        }

        // ---- Category 1: Overview & Guide -------------------------------------------------------

        private static void DrawOverviewTab(float width)
        {
            float contentW = Math.Max(200f, width - 28f);
            _overviewScroll = GUILayout.BeginScrollView(_overviewScroll, GUILayout.ExpandHeight(true));

            // Section 1: Loaded Module Status Matrix
            GUILayout.Label("<b>一、已对接挖掘模块状态矩阵（" + Registry.Count + " 个模块）</b>", HubTheme.StyleSectionHeader);
            HubTheme.DrawHorizontalRule(contentW, HubTheme.TexGoldDim, 1f);
            GUILayout.Space(4f);

            if (Registry.Count == 0)
            {
                GUILayout.BeginVertical(HubTheme.StyleCard);
                GUILayout.Label(
                    HubPolicy.WrapText("当前尚未扫描到带 ExcavationHubBridge 的挖掘模块。请确认其它 NRFW*.dll 已安装于 Mods/ 目录；内置「考古残片档案馆（24 条）」与总览速查仍可随时使用。", contentW - 24f),
                    HubTheme.StyleMuted);
                GUILayout.EndVertical();
            }
            else
            {
                for (int i = 0; i < Registry.AllModules.Count; i++)
                {
                    DockedModuleEntry m = Registry.AllModules[i];
                    GUILayout.BeginVertical(HubTheme.StyleCard);
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(
                        HubTheme.FormatBadgeRichText(m.StatusBadge) + "  <b>" + m.TabTitle + "</b>  <color=#8E897F>(" + m.AssemblyName + ")</color>",
                        HubTheme.StyleBody);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("前往分页 ▸", HubTheme.StyleActionBtn, GUILayout.Width(86f), GUILayout.Height(24f)))
                    {
                        NavigateToModule(m);
                    }
                    GUILayout.EndHorizontal();

                    string summary = Registry.SafeGetStatusSummary(m);
                    if (!string.IsNullOrWhiteSpace(summary))
                    {
                        GUILayout.Label(HubPolicy.WrapText(summary, contentW - 28f, 12), HubTheme.StyleMuted);
                    }
                    GUILayout.EndVertical();
                }
            }

            GUILayout.Space(10f);

            // Section 2: Shop Directory Cheat Sheet
            GUILayout.Label("<b>二、圣礼城商人货架与解锁速查</b>", HubTheme.StyleSectionHeader);
            HubTheme.DrawHorizontalRule(contentW, HubTheme.TexGoldDim, 1f);
            GUILayout.Space(4f);

            for (int i = 0; i < HubPolicy.ShopDirectory.Length; i++)
            {
                ShopDirectoryEntry shop = HubPolicy.ShopDirectory[i];
                GUILayout.BeginVertical(HubTheme.StyleCard);
                GUILayout.Label(
                    "<b><color=#D4A44A>" + shop.VendorName + "</color></b>  <color=#9E988D>· " + shop.Location + " · [" + shop.SourceMods + "]</color>",
                    HubTheme.StyleBody);
                GUILayout.Label(HubPolicy.WrapText(shop.StockSummary, contentW - 28f, 12), HubTheme.StyleMuted);
                GUILayout.EndVertical();
            }

            GUILayout.Space(10f);

            // Section 3: Custom-GUID Save Safety Notice
            GUILayout.Label("<b>三、自定义 GUID 物品与原档安全提示</b>", HubTheme.StyleSectionHeader);
            HubTheme.DrawHorizontalRule(contentW, HubTheme.TexGoldDim, 1f);
            GUILayout.Space(4f);

            GUILayout.BeginVertical(HubTheme.StyleWarningBox);
            GUILayout.Label(
                HubPolicy.WrapText("<color=#FBBF24><b>⚠ 仅以下 3 个模块包含自定义 GUID 物品；其余 82 件原版装备、8 枚戒指、11 种种子、职业 JSON 外置档案与所有临时生成实体均零原档污染：</b></color>", contentW - 28f, 12),
                HubTheme.StyleBody);
            GUILayout.Space(4f);
            for (int i = 0; i < HubPolicy.SaveSafetyNotices.Length; i++)
            {
                SaveSafetyNoticeEntry n = HubPolicy.SaveSafetyNotices[i];
                GUILayout.Label(
                    HubPolicy.WrapText("• <b>" + n.ModName + "</b>（" + n.CustomGuidItems + "）：" + n.Advice, contentW - 28f, 12),
                    HubTheme.StyleBody);
            }
            GUILayout.EndVertical();

            GUILayout.Space(10f);

            // Section 4: Hotkey Cheat Sheet
            GUILayout.Label("<b>四、零冲突快捷键速查表（严格隔离 Ctrl / Alt / Shift）</b>", HubTheme.StyleSectionHeader);
            HubTheme.DrawHorizontalRule(contentW, HubTheme.TexGoldDim, 1f);
            GUILayout.Space(4f);

            GUILayout.BeginVertical(HubTheme.StyleCard);
            for (int i = 0; i < HubPolicy.HotkeyReferences.Length; i++)
            {
                HotkeyReferenceEntry hk = HubPolicy.HotkeyReferences[i];
                GUILayout.Label(
                    HubPolicy.WrapText("<color=#D4A44A><b>[" + hk.KeyLabel + "]</b></color>  <b>" + hk.FeatureName + "</b> <color=#8E897F>(" + hk.ModName + ")</color> — " + hk.Notes, contentW - 28f, 12),
                    HubTheme.StyleBody);
            }
            GUILayout.EndVertical();

            GUILayout.Space(8f);
            GUILayout.EndScrollView();
        }

        // ---- Docked Categories (2..7) -----------------------------------------------------------

        private static void DrawDockedCategory(string categoryId, float width)
        {
            List<DockedModuleEntry> modules = Registry.GetModulesForCategory(categoryId);
            if (modules.Count == 0)
            {
                GUILayout.BeginVertical(HubTheme.StyleCard);
                GUILayout.Label("<b>该分类下暂未检测到已对接模块</b>", HubTheme.StyleSectionHeader);
                GUILayout.Space(4f);
                GUILayout.Label(
                    HubPolicy.WrapText("请确认对应功能的最新挖掘插件 DLL 已放入 Mods/ 目录。若您仅安装了部分模块，其余分类与考古档案馆可照常独立使用。", width - 36f),
                    HubTheme.StyleMuted);
                GUILayout.EndVertical();
                return;
            }

            string activeTabId = ResolveActiveSubTab(categoryId, modules);
            DockedModuleEntry active = modules[0];

            // Sub-tab bar
            GUILayout.BeginHorizontal();
            for (int i = 0; i < modules.Count; i++)
            {
                DockedModuleEntry m = modules[i];
                bool isSel = string.Equals(m.TabId, activeTabId, StringComparison.Ordinal);
                if (isSel) active = m;

                string btnText = (isSel ? "<b>" + m.TabTitle + "</b> " : m.TabTitle + " ") + HubTheme.FormatBadgeRichText(m.StatusBadge);
                if (GUILayout.Button(btnText, isSel ? HubTheme.StyleTabBtnActive : HubTheme.StyleTabBtn, GUILayout.Height(28f)))
                {
                    ActiveSubTabByCategory[categoryId] = m.TabId;
                    active = m;
                    _moduleContentScroll = Vector2.zero;
                }
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            // Module status summary banner
            string summary = Registry.SafeGetStatusSummary(active);
            if (!string.IsNullOrWhiteSpace(summary))
            {
                GUILayout.BeginVertical(HubTheme.StyleCardActive);
                GUILayout.Label(
                    HubTheme.FormatBadgeRichText(active.StatusBadge) + "  <b>" + active.TabTitle + "</b>  <color=#8E897F>[" + active.AssemblyName + "]</color>",
                    HubTheme.StyleBody);
                GUILayout.Label(HubPolicy.WrapText(summary, width - 36f, 12), HubTheme.StyleMuted);
                GUILayout.EndVertical();
                GUILayout.Space(4f);
            }

            // Docked plugin content viewport
            _moduleContentScroll = GUILayout.BeginScrollView(_moduleContentScroll, GUILayout.ExpandHeight(true));
            float innerWidth = Math.Max(220f, width - 30f);

            if (active.HasDrawContent)
            {
                HubTheme.ApplySkinForDockedContent();
                bool ok = Registry.SafeDrawContent(active, innerWidth);
                if (!ok)
                {
                    GUILayout.BeginVertical(HubTheme.StyleWarningBox);
                    GUILayout.Label("<b><color=#F87171>该模块渲染时发生异常（已安全隔离）</color></b>", HubTheme.StyleBody);
                    GUILayout.Label(HubPolicy.WrapText(active.LastError, innerWidth - 24f, 12), HubTheme.StyleMuted);
                    GUILayout.EndVertical();
                }
            }
            else
            {
                GUILayout.BeginVertical(HubTheme.StyleCard);
                GUILayout.Label(HubPolicy.WrapText("该模块仅提供状态总览，无额外交互控件。", innerWidth - 24f), HubTheme.StyleMuted);
                GUILayout.EndVertical();
            }

            GUILayout.EndScrollView();
        }

        // ---- Category 8: Archaeology Archive + Built-in Codex -----------------------------------

        private static void DrawArchaeologyCategory(float width, float height)
        {
            List<DockedModuleEntry> extraModules = Registry.GetModulesForCategory(HubPolicy.CatArchaeology);

            if (!ActiveSubTabByCategory.TryGetValue(HubPolicy.CatArchaeology, out string activeTabId) ||
                string.IsNullOrEmpty(activeTabId))
            {
                activeTabId = HubPolicy.BuiltInCodexTabId;
                ActiveSubTabByCategory[HubPolicy.CatArchaeology] = activeTabId;
            }

            // Sub-tab bar: Built-in Codex + any docked archive modules (e.g. Willem)
            GUILayout.BeginHorizontal();
            bool codexSelected = activeTabId == HubPolicy.BuiltInCodexTabId;
            if (GUILayout.Button(
                    (codexSelected ? "<b>考古残片档案馆 (24)</b> " : "考古残片档案馆 (24) ") + HubTheme.FormatBadgeRichText(HubPolicy.BadgeArchive),
                    codexSelected ? HubTheme.StyleTabBtnActive : HubTheme.StyleTabBtn,
                    GUILayout.Height(28f)))
            {
                ActiveSubTabByCategory[HubPolicy.CatArchaeology] = HubPolicy.BuiltInCodexTabId;
                codexSelected = true;
            }

            DockedModuleEntry activeDocked = null;
            for (int i = 0; i < extraModules.Count; i++)
            {
                DockedModuleEntry m = extraModules[i];
                bool isSel = string.Equals(activeTabId, m.TabId, StringComparison.Ordinal);
                if (isSel) activeDocked = m;
                if (GUILayout.Button(
                        (isSel ? "<b>" + m.TabTitle + "</b> " : m.TabTitle + " ") + HubTheme.FormatBadgeRichText(m.StatusBadge),
                        isSel ? HubTheme.StyleTabBtnActive : HubTheme.StyleTabBtn,
                        GUILayout.Height(28f)))
                {
                    ActiveSubTabByCategory[HubPolicy.CatArchaeology] = m.TabId;
                    codexSelected = false;
                    activeDocked = m;
                }
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            if (!codexSelected && activeDocked != null)
            {
                _moduleContentScroll = GUILayout.BeginScrollView(_moduleContentScroll, GUILayout.ExpandHeight(true));
                HubTheme.ApplySkinForDockedContent();
                Registry.SafeDrawContent(activeDocked, Math.Max(220f, width - 30f));
                GUILayout.EndScrollView();
                return;
            }

            DrawArchaeologyCodex(width, height - 38f);
        }

        private static void DrawArchaeologyCodex(float width, float availHeight)
        {
            // Row 1: Category filter pills
            GUILayout.BeginHorizontal();
            DrawCodexFilterPill(-1, "全部 (" + ArchaeologyCodexCatalog.All.Length + ")");
            for (int c = 0; c < 4; c++)
            {
                var cat = (FragmentCategory)c;
                DrawCodexFilterPill(c, ArchaeologyCodexCatalog.CategoryShortZh(cat) + " (" + ArchaeologyCodexCatalog.CountByCategory(cat) + ")");
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // Row 2: Search bar
            GUILayout.BeginHorizontal();
            GUILayout.Label("检索档案:", HubTheme.StyleMuted, GUILayout.Width(62f), GUILayout.Height(24f));
            string nextSearch = GUILayout.TextField(_codexSearch ?? "", 64, HubTheme.StyleTextField, GUILayout.ExpandWidth(true), GUILayout.Height(24f));
            if (!string.Equals(nextSearch, _codexSearch, StringComparison.Ordinal))
            {
                _codexSearch = nextSearch;
                _codexListScroll = Vector2.zero;
            }
            if (!string.IsNullOrEmpty(_codexSearch))
            {
                if (GUILayout.Button("清空", HubTheme.StyleActionBtn, GUILayout.Width(52f), GUILayout.Height(24f)))
                {
                    _codexSearch = "";
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            List<ArchaeologicalFragment> filtered = ArchaeologyCodexCatalog.Filter(_codexCategoryFilter, _codexSearch);
            if (filtered.Count == 0)
            {
                GUILayout.BeginVertical(HubTheme.StyleCard);
                GUILayout.Label("未找到匹配的考古残片。请尝试清除关键词或切换分类。", HubTheme.StyleMuted);
                GUILayout.EndVertical();
                return;
            }

            ArchaeologicalFragment selected = filtered[0];
            for (int i = 0; i < filtered.Count; i++)
            {
                if (string.Equals(filtered[i].Id, _selectedFragmentId, StringComparison.Ordinal))
                {
                    selected = filtered[i];
                    break;
                }
            }
            _selectedFragmentId = selected.Id;

            // Split View: Left scrollable list + Right detail pane
            float leftW = width < 640f ? 210f : 254f;
            float rightW = Math.Max(220f, width - leftW - 14f);

            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));

            // Left list
            GUILayout.BeginVertical(GUILayout.Width(leftW), GUILayout.ExpandHeight(true));
            _codexListScroll = GUILayout.BeginScrollView(_codexListScroll, GUILayout.Width(leftW), GUILayout.ExpandHeight(true));
            for (int i = 0; i < filtered.Count; i++)
            {
                ArchaeologicalFragment frag = filtered[i];
                bool isSel = string.Equals(frag.Id, selected.Id, StringComparison.Ordinal);
                string statusColor = ArchaeologyCodexCatalog.StatusColorHex(frag.Status);
                string statusText = ArchaeologyCodexCatalog.StatusBadgeZh(frag.Status);

                string cardText =
                    "<color=#9E988D>" + frag.Id + "</color>  <color=" + statusColor + "><b>[" + statusText + "]</b></color>\n" +
                    (isSel ? "<b>" + frag.Title + "</b>" : frag.Title);

                if (GUILayout.Button(cardText, isSel ? HubTheme.StyleListCardBtnActive : HubTheme.StyleListCardBtn, GUILayout.Width(leftW - 22f)))
                {
                    _selectedFragmentId = frag.Id;
                    _codexDetailScroll = Vector2.zero;
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Right detail pane
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            _codexDetailScroll = GUILayout.BeginScrollView(_codexDetailScroll, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawFragmentDetailPane(selected, rightW - 26f);
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
        }

        private static void DrawCodexFilterPill(int catIndex, string label)
        {
            bool active = _codexCategoryFilter == catIndex;
            if (GUILayout.Button(active ? "<b>" + label + "</b>" : label,
                    active ? HubTheme.StyleTabBtnActive : HubTheme.StyleTabBtn,
                    GUILayout.Height(25f)))
            {
                _codexCategoryFilter = catIndex;
                _codexListScroll = Vector2.zero;
            }
        }

        private static void DrawFragmentDetailPane(ArchaeologicalFragment frag, float innerW)
        {
            float wrapW = Math.Max(180f, innerW - 22f);
            string statusColor = ArchaeologyCodexCatalog.StatusColorHex(frag.Status);
            string statusText = ArchaeologyCodexCatalog.StatusBadgeZh(frag.Status);

            // Header Card
            GUILayout.BeginVertical(HubTheme.StyleCardActive);
            GUILayout.Label(
                "<color=" + statusColor + "><b>[" + statusText + "]</b></color>  <b><color=#D4A44A>" + frag.Title + "</color></b>",
                HubTheme.StyleSectionHeader);
            GUILayout.Label(
                HubPolicy.WrapText("<color=#A6A196>" + frag.Id + "  ·  " + ArchaeologyCodexCatalog.CategoryTitleZh(frag.Category) +
                "  ·  关联：" + frag.LinkedTicket + "  ·  入口：" + frag.LinkedHotkey + "</color>", wrapW, 12),
                HubTheme.StyleSmall);
            GUILayout.Label(HubPolicy.WrapText("<color=#CFC9BC>" + frag.Subtitle + "</color>", wrapW, 12), HubTheme.StyleMuted);
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // Action Buttons (if any)
            if (frag.PrimaryAction.IsValid || frag.SecondaryAction.IsValid)
            {
                GUILayout.BeginHorizontal();
                if (frag.PrimaryAction.IsValid)
                {
                    if (GUILayout.Button("<b>▸ " + frag.PrimaryAction.Label + "</b>", HubTheme.StyleGoldBtn, GUILayout.Height(28f)))
                    {
                        ExecuteFragmentAction(frag.PrimaryAction);
                    }
                }
                if (frag.SecondaryAction.IsValid)
                {
                    GUILayout.Space(6f);
                    if (GUILayout.Button(frag.SecondaryAction.Label, HubTheme.StyleActionBtn, GUILayout.Height(28f)))
                    {
                        ExecuteFragmentAction(frag.SecondaryAction);
                    }
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Space(6f);
            }

            // [实证 · Public 22928553] Block
            GUILayout.BeginVertical(HubTheme.StyleEvidenceBox);
            GUILayout.Label("<b><color=#34D399>[实证 · Public 22928553]</color></b>", HubTheme.StyleBody);
            GUILayout.Space(3f);
            for (int i = 0; i < frag.VerifiedEvidence.Length; i++)
            {
                GUILayout.Label(HubPolicy.WrapText("• " + frag.VerifiedEvidence[i], wrapW, 12), HubTheme.StyleBody);
                if (i + 1 < frag.VerifiedEvidence.Length) GUILayout.Space(2f);
            }
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // [剧情推断 / 设计还原] Block
            GUILayout.BeginVertical(HubTheme.StyleLoreBox);
            GUILayout.Label("<b><color=#A78BFA>[剧情推断 / 设计还原]</color></b>", HubTheme.StyleBody);
            GUILayout.Space(3f);
            GUILayout.Label(HubPolicy.WrapText(frag.StoryInference, wrapW, 12), HubTheme.StyleBody);
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // [删减 / 占位与实装说明] Block
            GUILayout.BeginVertical(HubTheme.StyleCard);
            GUILayout.Label("<b><color=#FBBF24>[删减 / 实装状态说明]</color></b>", HubTheme.StyleBody);
            GUILayout.Space(3f);
            GUILayout.Label(HubPolicy.WrapText(frag.WhyCutOrPlaceholder, wrapW, 12), HubTheme.StyleMuted);
            GUILayout.EndVertical();

            GUILayout.Space(8f);
        }

        private static void ExecuteFragmentAction(FragmentActionSpec action)
        {
            switch (action.Kind)
            {
                case FragmentActionKind.OpenHubTab:
                {
                    DockedModuleEntry target = Registry.FindByTabId(action.Target);
                    if (target != null)
                    {
                        NavigateToModule(target);
                        SetToast("已切换至模块：" + target.TabTitle);
                    }
                    else
                    {
                        SetToast("未找到已加载模块（" + action.Target + "），请检查 Mods/ 安装");
                    }
                    break;
                }
                case FragmentActionKind.TeleportSpot:
                {
                    if (Registry.TryExecuteTeleport(action.Target, out string spot, out string tabTitle))
                    {
                        SetToast("已通过 " + tabTitle + " 发起传送：" + spot + "（随时可点右下角「返回圣礼城」）");
                    }
                    else
                    {
                        SetToast("传送未执行：请确认已进入单机世界且 NRFWSandboxTools 已加载");
                    }
                    break;
                }
                case FragmentActionKind.SummonWillem:
                {
                    if (Registry.TryExecuteActionAcrossAny("bounties_willem", "summon_willem", "", out string tabTitle))
                    {
                        SetToast("已通过 " + tabTitle + " 召唤农民威廉（安全非交互展示）");
                    }
                    else
                    {
                        SetToast("召唤未执行：请确认已进入单机世界且 NRFWBountiesWillem 已加载");
                    }
                    break;
                }
                case FragmentActionKind.ToggleThirdPerson:
                {
                    if (Registry.TryExecuteActionAcrossAny("third_person", "toggle", "", out string tabTitle))
                    {
                        SetToast("已通过 " + tabTitle + " 切换越肩第三人称视角");
                    }
                    else
                    {
                        SetToast("未检测到 NRFWThirdPerson 或当前未在世界内（也可按 F7 直接切换）");
                    }
                    break;
                }
                case FragmentActionKind.SpawnFarmPlot:
                {
                    if (Registry.TryExecuteActionAcrossAny("farming", "spawn_plot", "", out string tabTitle))
                    {
                        SetToast("已通过 " + tabTitle + " 在脚前生成临时农田地块");
                    }
                    else
                    {
                        SetToast("农田未生成：请确认在单机安全区且 NRFWFarming 已加载");
                    }
                    break;
                }
            }
        }

        // ---- Bottom Status Bar ------------------------------------------------------------------

        private static void DrawBottomBar(Rect rect)
        {
            HubTheme.DrawSolidRect(rect, HubTheme.TexChrome);

            GUILayout.BeginArea(new Rect(rect.x + 12f, rect.y + 6f, rect.width - 24f, rect.height - 12f));
            GUILayout.BeginHorizontal();

            GUILayout.Label("<color=#D4A44A>●</color> " + _statusToast, HubTheme.StyleMuted, GUILayout.Height(28f));
            GUILayout.FlexibleSpace();

            if (GUILayout.Button("保存配置", HubTheme.StyleActionBtn, GUILayout.Width(86f), GUILayout.Height(28f)))
            {
                try
                {
                    MelonPreferences.Save();
                    SetToast("已保存全部 MelonPreferences 配置到 UserData/MelonPreferences.cfg");
                }
                catch (Exception e)
                {
                    SetToast("保存配置失败：" + e.Message);
                }
            }

            GUILayout.Space(6f);

            if (GUILayout.Button("<b>返回圣礼城</b>", HubTheme.StyleDangerBtn, GUILayout.Width(104f), GUILayout.Height(28f)))
            {
                if (Registry.TryExecuteActionAcrossAny("sandbox_tools", "return_sacrament", "", out string tabTitle))
                {
                    SetToast("已通过 " + tabTitle + " 触发安全回城（圣礼城主低语台）");
                }
                else
                {
                    SetToast("未能触发回城：请确认已进入单机世界且 NRFWSandboxTools 已加载");
                }
            }

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        // ---- First-Launch Welcome Toast ---------------------------------------------------------

        private static void DrawWelcomeToastIfEligible()
        {
            if (_welcomeDismissedSession) return;
            if (Volatile.Read(ref _worldEntered) == 0) return;

            double nowSec = Clock.Elapsed.TotalSeconds;
            if (_welcomeFirstShownSec < 0.0) _welcomeFirstShownSec = nowSec;
            if (nowSec - _welcomeFirstShownSec > HubPolicy.WelcomeAutoHideSeconds)
            {
                _welcomeDismissedSession = true;
                return;
            }

            GUI.depth = -90;
            HubRect toast = HubPolicy.ComputeWelcomeToastRect(Screen.width, Screen.height);
            Rect r = new Rect(toast.X, toast.Y, toast.Width, toast.Height);

            HubTheme.DrawSolidRect(r, HubTheme.TexObsidian);
            HubTheme.DrawBorder(r, 2f, HubTheme.TexGold);

            GUILayout.BeginArea(new Rect(r.x + 12f, r.y + 8f, r.width - 24f, r.height - 16f));
            GUILayout.Label("<b><color=#D4A44A>❖ 考古挖掘总控台已就绪</color></b>  <color=#34D399>(已对接 " + Registry.Count + " 模块)</color>", HubTheme.StyleBody);
            GUILayout.Space(2f);
            GUILayout.Label(
                HubPolicy.WrapText("按 [" + _settings.HotkeyName + "] 打开总控台，查看玩法控制、商人货架速查与 24 条考古档案馆。", r.width - 30f, 12),
                HubTheme.StyleMuted);
            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("<b>立即打开 " + _settings.HotkeyName + "</b>", HubTheme.StyleGoldBtn, GUILayout.Width(116f), GUILayout.Height(26f)))
            {
                SetHubOpen(true);
            }
            GUILayout.Space(8f);
            if (GUILayout.Button("不再提示", HubTheme.StyleActionBtn, GUILayout.Width(84f), GUILayout.Height(26f)))
            {
                MarkWelcomeAcknowledged(persist: true);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.EndArea();

            ConsumeToastMouseEvents(r);
        }

        // ---- Navigation & Event Consumption Helpers ---------------------------------------------

        private static void NavigateToModule(DockedModuleEntry module)
        {
            if (module == null) return;
            _activeCategory = module.Category;
            ActiveSubTabByCategory[module.Category] = module.TabId;
            _moduleContentScroll = Vector2.zero;
        }

        private static string ResolveActiveSubTab(string categoryId, List<DockedModuleEntry> modules)
        {
            if (ActiveSubTabByCategory.TryGetValue(categoryId, out string saved))
            {
                for (int i = 0; i < modules.Count; i++)
                {
                    if (string.Equals(modules[i].TabId, saved, StringComparison.Ordinal))
                        return saved;
                }
            }
            string first = modules[0].TabId;
            ActiveSubTabByCategory[categoryId] = first;
            return first;
        }

        private static void ConsumeHubEvents(Rect hubRect)
        {
            Event ev = Event.current;
            if (ev == null) return;

            EventType t = ev.type;
            if (t == EventType.MouseDown || t == EventType.MouseUp || t == EventType.MouseDrag || t == EventType.ScrollWheel)
            {
                if (hubRect.Contains(ev.mousePosition))
                {
                    ev.Use();
                }
            }
            else if (t == EventType.KeyDown || t == EventType.KeyUp)
            {
                if (ev.keyCode == KeyCode.Escape)
                {
                    if (t == EventType.KeyDown) SetHubOpen(false, closedByEscape: true);
                    ev.Use();
                }
                else
                {
                    ev.Use();
                }
            }
        }

        private static void ConsumeToastMouseEvents(Rect toastRect)
        {
            Event ev = Event.current;
            if (ev == null) return;
            EventType t = ev.type;
            if ((t == EventType.MouseDown || t == EventType.MouseUp) && toastRect.Contains(ev.mousePosition))
            {
                ev.Use();
            }
        }
    }
}
