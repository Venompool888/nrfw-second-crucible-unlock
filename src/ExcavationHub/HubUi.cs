using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppMoon.Forsaken.RewiredInput;
using MelonLoader;
using Nrfw.Ui;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ExcavationHub
{
    public sealed partial class ExcavationHubMod
    {
        private const float HubWinWidth = 1160f;
        private const float HubWinHeight = 740f;
        private const float TopBarHeight = 48f;
        private const float BottomBarHeight = 44f;
        private const float LeftRailWidth = 232f;

        private static string _activeCategory = HubPolicy.CatOverview;
        private static readonly Dictionary<string, string> ActiveSubTabByCategory =
            new Dictionary<string, string>(StringComparer.Ordinal);

        // Archaeology Codex UI state
        private static int _codexCategoryFilter = -1; // -1 = all, 0..3 = FragmentCategory
        private static string _codexSearch = "";
        private static string _selectedFragmentId = ArchaeologyCodexCatalog.All[0].Id;

        // Bottom status bar toast
        private static string _statusToast = "就绪 — 按 F2 开关总控台，点击左侧分类浏览已对接挖掘模块与考古档案馆";

        // uGUI Canvas & roots
        private static UguiCanvasRoot _hubCanvas;
        private static GameObject _hubModalRoot;
        private static GameObject _toastModalRoot;
        private static bool _canvasInitLogged;

        // Top / Bottom / Rail dynamic refs
        private static Text _sessionBadgeText;
        private static Text _bottomToastText;
        private static Text _fontStatusText;
        private static readonly Button[] RailButtons = new Button[HubPolicy.Categories.Length];
        private static readonly Text[] RailLabels = new Text[HubPolicy.Categories.Length];
        private static readonly GameObject[] RailAccents = new GameObject[HubPolicy.Categories.Length];

        // Main pane containers
        private static RectTransform _mainPaneRt;
        private static GameObject _overviewRoot;
        private static RectTransform _overviewContentRt;
        private static GameObject _archRoot;
        private static RectTransform _archSubTabRowRt;
        private static GameObject _codexSplitHost;
        private static GameObject _archDockedHost;
        private static RectTransform _codexFilterRowRt;
        private static InputField _codexSearchInput;
        private static RectTransform _codexListContentRt;
        private static RectTransform _codexDetailContentRt;
        private static ScrollRect _codexDetailScrollRect;
        private static GameObject _dockedRoot;
        private static RectTransform _dockedSubTabRowRt;
        private static GameObject _dockedSummaryCardGo;
        private static Text _dockedSummaryHeaderText;
        private static Text _dockedSummaryBodyText;
        private static ScrollRect _dockedScrollRect;
        private static RectTransform _dockedContentRt;

        // Dirty flags & smart diff state
        private static string _builtCategory = "";
        private static string _builtSubTab = "";
        private static int _lastRegistryCount = -1;
        private static int _lastCodexFilter = int.MinValue;
        private static string _lastCodexSearch = null;
        private static string _lastSelectedFragmentId = null;
        private static string _lastCapturedSignature = "";
        private static long _nextSlowRefreshTick;
        private static readonly List<BoundCapturedWidget> BoundWidgets = new List<BoundCapturedWidget>();

        // EventSystem backup state
        private static GameObject _fallbackEventSystemGo;
        private static ForsakenStandaloneInputModule _savedForsakenModule;
        private static bool _savedAllowMouse;
        private static bool _mouseOverrideApplied;

        private sealed class BoundCapturedWidget
        {
            internal CapturedNodeKind Kind;
            internal int ControlId;
            internal Text TextComp;
            internal Button ButtonComp;
            internal Toggle ToggleComp;
            internal bool LastBool;
            internal Slider SliderComp;
            internal float LastFloat;
            internal InputField InputComp;
            internal string LastText;
            internal ScrollRect ScrollComp;
        }

        private static void SetToast(string message)
        {
            _statusToast = DateTime.Now.ToString("HH:mm:ss") + "  " + (message ?? "");
            if (_bottomToastText != null)
                _bottomToastText.text = "<color=#D4A44A>●</color> " + _statusToast;
        }

        internal static void DestroyHubCanvasUi()
        {
            RestoreEventSystemMouse();
            BoundWidgets.Clear();
            _lastCapturedSignature = "";
            _builtCategory = "";
            _builtSubTab = "";
            try { _hubCanvas?.Destroy(); } catch { }
            _hubCanvas = null;
            _hubModalRoot = null;
            _toastModalRoot = null;
            if (_fallbackEventSystemGo != null)
            {
                try { UnityEngine.Object.Destroy(_fallbackEventSystemGo); } catch { }
                _fallbackEventSystemGo = null;
            }
        }

        private static void SyncHubCanvasUi()
        {
            if (_hubUiFailed)
            {
                ForceHubClosedAndRestoreInput();
                return;
            }

            bool welcomeEligible = !_hubOpen && IsWelcomeToastEligible();
            if (!_hubOpen && !welcomeEligible && (_hubCanvas == null || !_hubCanvas.IsAlive))
                return;

            EnsureHubCanvasCreated();
            if (_hubCanvas == null || !_hubCanvas.IsAlive)
            {
                TripHubUiCircuitBreaker("EnsureHubCanvasCreated",
                    new InvalidOperationException("Hub uGUI Canvas is unavailable or not alive."));
                return;
            }

            if (_hubModalRoot != null && _hubModalRoot.activeSelf != _hubOpen)
                _hubModalRoot.SetActive(_hubOpen);
            if (_toastModalRoot != null && _toastModalRoot.activeSelf != welcomeEligible)
                _toastModalRoot.SetActive(welcomeEligible);

            if (!_hubOpen)
            {
                if (_mouseOverrideApplied) RestoreEventSystemMouse();
                return;
            }

            EnsureEventSystemMouseEnabled();
            RefreshTopAndBottomChrome();
            RefreshLeftRail();

            // Determine active pane
            if (_activeCategory == HubPolicy.CatOverview)
            {
                ShowPane(_overviewRoot);
                bool needOverview = _builtCategory != HubPolicy.CatOverview || _lastRegistryCount != Registry.Count ||
                    Environment.TickCount64 >= _nextSlowRefreshTick;
                if (needOverview)
                {
                    _nextSlowRefreshTick = Environment.TickCount64 + 1200;
                    _builtCategory = HubPolicy.CatOverview;
                    _lastRegistryCount = Registry.Count;
                    RebuildOverviewContent();
                }
            }
            else if (_activeCategory == HubPolicy.CatArchaeology)
            {
                ShowPane(_archRoot);
                SyncArchaeologyPane();
            }
            else
            {
                ShowPane(_dockedRoot);
                SyncDockedCategoryPane();
            }
        }

        private static bool IsWelcomeToastEligible()
        {
            if (_welcomeDismissedSession) return false;
            if (Volatile.Read(ref _worldEntered) == 0) return false;
            double nowSec = Clock.Elapsed.TotalSeconds;
            if (_welcomeFirstShownSec < 0.0) _welcomeFirstShownSec = nowSec;
            if (nowSec - _welcomeFirstShownSec > HubPolicy.WelcomeAutoHideSeconds)
            {
                _welcomeDismissedSession = true;
                return false;
            }
            return true;
        }

        private static void EnsureHubCanvasCreated()
        {
            if (_hubCanvas != null && _hubCanvas.IsAlive) return;

            try
            {
                _hubCanvas = UguiCanvasHelper.CreateOverlayCanvas(
                    "NRFW_ExcavationHub_Canvas",
                    sortingOrder: 30000,
                    interactive: true);

                BuildHubModal();
                BuildWelcomeToastModal();

                _hubModalRoot.SetActive(false);
                _toastModalRoot.SetActive(false);

                if (!_canvasInitLogged)
                {
                    _canvasInitLogged = true;
                    Write("uGUI ScreenSpaceOverlay Canvas ready (1920x1080 ref, cjk=" + UguiCanvasHelper.HasCjkFont + ")");
                }
            }
            catch
            {
                DestroyHubCanvasUi();
                throw;
            }
        }

        private static void BuildHubModal()
        {
            // Full-screen dimmed raycast blocker
            var backdrop = UguiCanvasHelper.CreatePanel(
                _hubCanvas.RootRect,
                "HubBackdrop",
                new Color(0.02f, 0.03f, 0.05f, 0.52f),
                raycastTarget: true);
            UguiCanvasHelper.StretchFull(backdrop.rectTransform);
            _hubModalRoot = backdrop.gameObject;

            // Main Obsidian Window
            var winImg = UguiCanvasHelper.CreatePanel(backdrop.rectTransform, "HubWindow", HubTheme.ColObsidian, raycastTarget: true);
            UguiCanvasHelper.AnchorCenter(winImg.rectTransform, HubWinWidth, HubWinHeight);
            UguiCanvasHelper.AddBorder(winImg.rectTransform, HubTheme.ColGold, 2f);

            var innerBorderRt = UguiCanvasHelper.CreateRect(winImg.rectTransform, "InnerGoldBorder");
            UguiCanvasHelper.StretchFull(innerBorderRt, 2f, 2f, 2f, 2f);
            UguiCanvasHelper.AddBorder(innerBorderRt, HubTheme.ColGoldDim, 1f);

            // Top Chrome Bar
            var topBar = UguiCanvasHelper.CreatePanel(winImg.rectTransform, "TopBar", HubTheme.ColChrome, raycastTarget: false);
            topBar.rectTransform.anchorMin = new Vector2(0f, 1f);
            topBar.rectTransform.anchorMax = new Vector2(1f, 1f);
            topBar.rectTransform.pivot = new Vector2(0.5f, 1f);
            topBar.rectTransform.anchoredPosition = new Vector2(0f, -2f);
            topBar.rectTransform.sizeDelta = new Vector2(-4f, TopBarHeight);

            var topDivider = UguiCanvasHelper.CreatePanel(winImg.rectTransform, "TopDivider", HubTheme.ColGoldDim);
            topDivider.rectTransform.anchorMin = new Vector2(0f, 1f);
            topDivider.rectTransform.anchorMax = new Vector2(1f, 1f);
            topDivider.rectTransform.pivot = new Vector2(0.5f, 1f);
            topDivider.rectTransform.anchoredPosition = new Vector2(0f, -(2f + TopBarHeight));
            topDivider.rectTransform.sizeDelta = new Vector2(-4f, 1f);

            var titleText = UguiCanvasHelper.CreateText(
                topBar.rectTransform,
                "Title",
                "<b><color=#D4A44A>❖ 恶意不息 · 考古挖掘总控台</color></b>  <color=#8E897F>v" + HubPolicy.Version + "</color>",
                18,
                HubTheme.ColParchment,
                UguiCanvasHelper.AlignMiddleLeft,
                wrap: false);
            UguiCanvasHelper.AnchorTopLeft(titleText.rectTransform, 14f, 6f, 440f, 36f);

            _sessionBadgeText = UguiCanvasHelper.CreateText(
                topBar.rectTransform,
                "SessionBadge",
                "",
                14,
                HubTheme.ColParchment,
                UguiCanvasHelper.AlignMiddleRight,
                wrap: false);
            _sessionBadgeText.rectTransform.anchorMin = new Vector2(1f, 0.5f);
            _sessionBadgeText.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            _sessionBadgeText.rectTransform.pivot = new Vector2(1f, 0.5f);
            _sessionBadgeText.rectTransform.anchoredPosition = new Vector2(-148f, 0f);
            _sessionBadgeText.rectTransform.sizeDelta = new Vector2(460f, 32f);

            var closeBtn = UguiCanvasHelper.CreateButton(
                topBar.rectTransform,
                "CloseButton",
                "<b>[" + _settings.HotkeyName + " / Esc 关闭]</b>",
                13,
                new Color(0.14f, 0.16f, 0.21f, 0.98f),
                new Color(0.22f, 0.21f, 0.18f, 0.99f),
                new Color(0.28f, 0.24f, 0.15f, 1f),
                HubTheme.ColParchment,
                () => SetHubOpen(false, closedByEscape: false),
                out _);
            closeBtn.GetComponent<RectTransform>().anchorMin = new Vector2(1f, 0.5f);
            closeBtn.GetComponent<RectTransform>().anchorMax = new Vector2(1f, 0.5f);
            closeBtn.GetComponent<RectTransform>().pivot = new Vector2(1f, 0.5f);
            closeBtn.GetComponent<RectTransform>().anchoredPosition = new Vector2(-12f, 0f);
            closeBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(124f, 32f);

            // Bottom Status Bar
            var bottomBar = UguiCanvasHelper.CreatePanel(winImg.rectTransform, "BottomBar", HubTheme.ColChrome, raycastTarget: false);
            bottomBar.rectTransform.anchorMin = new Vector2(0f, 0f);
            bottomBar.rectTransform.anchorMax = new Vector2(1f, 0f);
            bottomBar.rectTransform.pivot = new Vector2(0.5f, 0f);
            bottomBar.rectTransform.anchoredPosition = new Vector2(0f, 2f);
            bottomBar.rectTransform.sizeDelta = new Vector2(-4f, BottomBarHeight);

            var bottomDivider = UguiCanvasHelper.CreatePanel(winImg.rectTransform, "BottomDivider", HubTheme.ColBorder);
            bottomDivider.rectTransform.anchorMin = new Vector2(0f, 0f);
            bottomDivider.rectTransform.anchorMax = new Vector2(1f, 0f);
            bottomDivider.rectTransform.pivot = new Vector2(0.5f, 0f);
            bottomDivider.rectTransform.anchoredPosition = new Vector2(0f, 2f + BottomBarHeight);
            bottomDivider.rectTransform.sizeDelta = new Vector2(-4f, 1f);

            _bottomToastText = UguiCanvasHelper.CreateText(
                bottomBar.rectTransform,
                "StatusToast",
                "<color=#D4A44A>●</color> " + _statusToast,
                13,
                HubTheme.ColMuted,
                UguiCanvasHelper.AlignMiddleLeft,
                wrap: false);
            _bottomToastText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _bottomToastText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _bottomToastText.rectTransform.offsetMin = new Vector2(14f, 4f);
            _bottomToastText.rectTransform.offsetMax = new Vector2(-232f, -4f);

            var saveBtn = UguiCanvasHelper.CreateButton(
                bottomBar.rectTransform,
                "SavePrefsButton",
                "保存配置",
                13,
                new Color(0.14f, 0.16f, 0.21f, 0.98f),
                new Color(0.22f, 0.21f, 0.18f, 0.99f),
                new Color(0.28f, 0.24f, 0.15f, 1f),
                HubTheme.ColParchment,
                () =>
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
                },
                out _);
            var saveRt = saveBtn.GetComponent<RectTransform>();
            saveRt.anchorMin = new Vector2(1f, 0.5f);
            saveRt.anchorMax = new Vector2(1f, 0.5f);
            saveRt.pivot = new Vector2(1f, 0.5f);
            saveRt.anchoredPosition = new Vector2(-128f, 0f);
            saveRt.sizeDelta = new Vector2(96f, 30f);

            var returnBtn = UguiCanvasHelper.CreateButton(
                bottomBar.rectTransform,
                "ReturnSacramentButton",
                "<b>返回圣礼城</b>",
                13,
                new Color(0.29f, 0.11f, 0.11f, 0.98f),
                new Color(0.40f, 0.15f, 0.15f, 0.99f),
                new Color(0.48f, 0.18f, 0.18f, 1f),
                HubTheme.ColParchment,
                () =>
                {
                    if (Registry.TryExecuteActionAcrossAny("sandbox_tools", "return_sacrament", "", out string tabTitle))
                        SetToast("已通过 " + tabTitle + " 触发安全回城（圣礼城主低语台）");
                    else
                        SetToast("未能触发回城：请确认已进入单机世界且 NRFWSandboxTools 已加载");
                },
                out _);
            var retRt = returnBtn.GetComponent<RectTransform>();
            retRt.anchorMin = new Vector2(1f, 0.5f);
            retRt.anchorMax = new Vector2(1f, 0.5f);
            retRt.pivot = new Vector2(1f, 0.5f);
            retRt.anchoredPosition = new Vector2(-12f, 0f);
            retRt.sizeDelta = new Vector2(108f, 30f);

            // Body Container (between TopDivider and BottomDivider)
            float bodyTop = 2f + TopBarHeight + 1f;
            float bodyBottom = 2f + BottomBarHeight + 1f;
            var bodyRt = UguiCanvasHelper.CreateRect(winImg.rectTransform, "Body");
            UguiCanvasHelper.StretchFull(bodyRt, 2f, bodyTop, 2f, bodyBottom);

            // Left Rail
            var railImg = UguiCanvasHelper.CreatePanel(bodyRt, "LeftRail", HubTheme.ColRail, raycastTarget: false);
            railImg.rectTransform.anchorMin = new Vector2(0f, 0f);
            railImg.rectTransform.anchorMax = new Vector2(0f, 1f);
            railImg.rectTransform.pivot = new Vector2(0f, 0.5f);
            railImg.rectTransform.anchoredPosition = Vector2.zero;
            railImg.rectTransform.sizeDelta = new Vector2(LeftRailWidth, 0f);

            var railDivider = UguiCanvasHelper.CreatePanel(bodyRt, "RailDivider", HubTheme.ColBorder);
            railDivider.rectTransform.anchorMin = new Vector2(0f, 0f);
            railDivider.rectTransform.anchorMax = new Vector2(0f, 1f);
            railDivider.rectTransform.pivot = new Vector2(0f, 0.5f);
            railDivider.rectTransform.anchoredPosition = new Vector2(LeftRailWidth, 0f);
            railDivider.rectTransform.sizeDelta = new Vector2(1f, 0f);

            float y = 12f;
            for (int i = 0; i < HubPolicy.Categories.Length; i++)
            {
                int idx = i;
                HubCategoryDefinition cat = HubPolicy.Categories[i];
                var btn = UguiCanvasHelper.CreateButton(
                    railImg.rectTransform,
                    "Rail_" + cat.Id,
                    cat.Title,
                    15,
                    HubTheme.ColRail,
                    new Color(0.17f, 0.17f, 0.16f, 0.98f),
                    new Color(0.22f, 0.19f, 0.13f, 0.98f),
                    HubTheme.ColParchment,
                    () =>
                    {
                        _activeCategory = HubPolicy.Categories[idx].Id;
                        _lastCapturedSignature = "";
                    },
                    out Text lbl,
                    UguiCanvasHelper.AlignMiddleLeft,
                    padX: 14f,
                    padY: 4f);
                UguiCanvasHelper.AnchorTopLeft(btn.GetComponent<RectTransform>(), 8f, y, LeftRailWidth - 16f, 42f);

                var accent = UguiCanvasHelper.CreatePanel(btn.transform, "ActiveAccent", HubTheme.ColGold);
                accent.rectTransform.anchorMin = new Vector2(0f, 0f);
                accent.rectTransform.anchorMax = new Vector2(0f, 1f);
                accent.rectTransform.pivot = new Vector2(0f, 0.5f);
                accent.rectTransform.anchoredPosition = Vector2.zero;
                accent.rectTransform.sizeDelta = new Vector2(3.5f, -6f);
                accent.gameObject.SetActive(false);

                RailButtons[i] = btn;
                RailLabels[i] = lbl;
                RailAccents[i] = accent.gameObject;
                y += 48f;
            }

            string fontTag = UguiCanvasHelper.HasCjkFont
                ? "<color=#34D399>● 中文字体已就绪</color>"
                : "<color=#FBBF24>● 默认字体回退</color>";
            _fontStatusText = UguiCanvasHelper.CreateText(
                railImg.rectTransform,
                "FontStatus",
                fontTag,
                12,
                HubTheme.ColMuted,
                UguiCanvasHelper.AlignMiddleLeft,
                wrap: false);
            UguiCanvasHelper.AnchorBottomLeft(_fontStatusText.rectTransform, 12f, 8f, LeftRailWidth - 24f, 22f);

            // Main Pane
            _mainPaneRt = UguiCanvasHelper.CreateRect(bodyRt, "MainPane");
            UguiCanvasHelper.StretchFull(_mainPaneRt, LeftRailWidth + 13f, 10f, 12f, 10f);

            BuildOverviewPane();
            BuildArchaeologyPane();
            BuildDockedPane();
        }

        private static void BuildOverviewPane()
        {
            var scroll = UguiCanvasHelper.CreateScrollView(
                _mainPaneRt,
                "OverviewScroll",
                out _overviewContentRt,
                new Color(0f, 0f, 0f, 0f),
                spacing: 8f,
                pad: 6);
            UguiCanvasHelper.StretchFull(scroll.GetComponent<RectTransform>());
            _overviewRoot = scroll.gameObject;
        }

        private static void BuildArchaeologyPane()
        {
            var archRt = UguiCanvasHelper.CreateRect(_mainPaneRt, "ArchaeologyPane");
            UguiCanvasHelper.StretchFull(archRt);
            _archRoot = archRt.gameObject;

            _archSubTabRowRt = UguiCanvasHelper.CreateRect(archRt, "ArchSubTabRow");
            _archSubTabRowRt.anchorMin = new Vector2(0f, 1f);
            _archSubTabRowRt.anchorMax = new Vector2(1f, 1f);
            _archSubTabRowRt.pivot = new Vector2(0.5f, 1f);
            _archSubTabRowRt.anchoredPosition = Vector2.zero;
            _archSubTabRowRt.sizeDelta = new Vector2(0f, 32f);
            var subHlg = UguiCanvasHelper.AddComp<HorizontalLayoutGroup>(_archSubTabRowRt.gameObject);
            subHlg.spacing = 6f;
            subHlg.childControlWidth = true;
            subHlg.childControlHeight = true;
            subHlg.childForceExpandWidth = false;
            subHlg.childForceExpandHeight = true;

            // Built-in Codex host
            var codexRt = UguiCanvasHelper.CreateRect(archRt, "CodexHost");
            UguiCanvasHelper.StretchFull(codexRt, 0f, 40f, 0f, 0f);
            _codexSplitHost = codexRt.gameObject;

            _codexFilterRowRt = UguiCanvasHelper.CreateRect(codexRt, "FilterRow");
            _codexFilterRowRt.anchorMin = new Vector2(0f, 1f);
            _codexFilterRowRt.anchorMax = new Vector2(1f, 1f);
            _codexFilterRowRt.pivot = new Vector2(0.5f, 1f);
            _codexFilterRowRt.anchoredPosition = Vector2.zero;
            _codexFilterRowRt.sizeDelta = new Vector2(0f, 28f);
            var fHlg = UguiCanvasHelper.AddComp<HorizontalLayoutGroup>(_codexFilterRowRt.gameObject);
            fHlg.spacing = 6f;
            fHlg.childControlWidth = true;
            fHlg.childControlHeight = true;
            fHlg.childForceExpandWidth = false;
            fHlg.childForceExpandHeight = true;

            // Search bar row
            var searchRow = UguiCanvasHelper.CreateRect(codexRt, "SearchRow");
            searchRow.anchorMin = new Vector2(0f, 1f);
            searchRow.anchorMax = new Vector2(1f, 1f);
            searchRow.pivot = new Vector2(0.5f, 1f);
            searchRow.anchoredPosition = new Vector2(0f, -34f);
            searchRow.sizeDelta = new Vector2(0f, 30f);

            var searchLbl = UguiCanvasHelper.CreateText(searchRow, "SearchLbl", "检索档案:", 13, HubTheme.ColMuted, UguiCanvasHelper.AlignMiddleLeft, wrap: false);
            UguiCanvasHelper.AnchorTopLeft(searchLbl.rectTransform, 0f, 2f, 70f, 26f);

            _codexSearchInput = UguiCanvasHelper.CreateInputField(
                searchRow,
                "SearchInput",
                _codexSearch,
                "输入关键字（例如 威廉 / hillsCaveC / 试炼）...",
                13,
                new Color(0.06f, 0.07f, 0.09f, 0.98f),
                HubTheme.ColBorder,
                HubTheme.ColParchment,
                HubTheme.ColMuted,
                64);
            var inputRt = _codexSearchInput.GetComponent<RectTransform>();
            UguiCanvasHelper.StretchFull(inputRt, 74f, 1f, 64f, 1f);

            var clearBtn = UguiCanvasHelper.CreateButton(
                searchRow,
                "ClearSearch",
                "清空",
                12,
                new Color(0.14f, 0.16f, 0.21f, 0.98f),
                new Color(0.22f, 0.21f, 0.18f, 0.99f),
                new Color(0.28f, 0.24f, 0.15f, 1f),
                HubTheme.ColParchment,
                () =>
                {
                    _codexSearch = "";
                    _codexSearchInput?.SetTextWithoutNotify("");
                },
                out _);
            var clrRt = clearBtn.GetComponent<RectTransform>();
            clrRt.anchorMin = new Vector2(1f, 0.5f);
            clrRt.anchorMax = new Vector2(1f, 0.5f);
            clrRt.pivot = new Vector2(1f, 0.5f);
            clrRt.anchoredPosition = Vector2.zero;
            clrRt.sizeDelta = new Vector2(56f, 28f);

            // Split View (Left List + Right Detail)
            var splitRt = UguiCanvasHelper.CreateRect(codexRt, "CodexSplit");
            UguiCanvasHelper.StretchFull(splitRt, 0f, 72f, 0f, 0f);

            var leftScroll = UguiCanvasHelper.CreateScrollView(
                splitRt,
                "CodexListScroll",
                out _codexListContentRt,
                new Color(0.07f, 0.08f, 0.11f, 0.7f),
                spacing: 5f,
                pad: 6);
            var leftRt = leftScroll.GetComponent<RectTransform>();
            leftRt.anchorMin = new Vector2(0f, 0f);
            leftRt.anchorMax = new Vector2(0f, 1f);
            leftRt.pivot = new Vector2(0f, 0.5f);
            leftRt.anchoredPosition = Vector2.zero;
            leftRt.sizeDelta = new Vector2(284f, 0f);
            UguiCanvasHelper.AddBorder(leftRt, HubTheme.ColBorder, 1f);

            _codexDetailScrollRect = UguiCanvasHelper.CreateScrollView(
                splitRt,
                "CodexDetailScroll",
                out _codexDetailContentRt,
                new Color(0.07f, 0.08f, 0.11f, 0.45f),
                spacing: 8f,
                pad: 8);
            UguiCanvasHelper.StretchFull(_codexDetailScrollRect.GetComponent<RectTransform>(), 294f, 0f, 0f, 0f);
            UguiCanvasHelper.AddBorder(_codexDetailScrollRect.GetComponent<RectTransform>(), HubTheme.ColBorder, 1f);

            // Docked archive host (if any docked module belongs to CatArchaeology)
            var archDockedRt = UguiCanvasHelper.CreateRect(archRt, "ArchDockedHost");
            UguiCanvasHelper.StretchFull(archDockedRt, 0f, 40f, 0f, 0f);
            _archDockedHost = archDockedRt.gameObject;
            _archDockedHost.SetActive(false);
        }

        private static void BuildDockedPane()
        {
            var dockedRt = UguiCanvasHelper.CreateRect(_mainPaneRt, "DockedPane");
            UguiCanvasHelper.StretchFull(dockedRt);
            _dockedRoot = dockedRt.gameObject;

            _dockedSubTabRowRt = UguiCanvasHelper.CreateRect(dockedRt, "DockedSubTabRow");
            _dockedSubTabRowRt.anchorMin = new Vector2(0f, 1f);
            _dockedSubTabRowRt.anchorMax = new Vector2(1f, 1f);
            _dockedSubTabRowRt.pivot = new Vector2(0.5f, 1f);
            _dockedSubTabRowRt.anchoredPosition = Vector2.zero;
            _dockedSubTabRowRt.sizeDelta = new Vector2(0f, 32f);
            var hlg = UguiCanvasHelper.AddComp<HorizontalLayoutGroup>(_dockedSubTabRowRt.gameObject);
            hlg.spacing = 6f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            // Summary Banner Card
            var sumImg = UguiCanvasHelper.CreatePanel(dockedRt, "SummaryCard", HubTheme.ColCardActive);
            sumImg.rectTransform.anchorMin = new Vector2(0f, 1f);
            sumImg.rectTransform.anchorMax = new Vector2(1f, 1f);
            sumImg.rectTransform.pivot = new Vector2(0.5f, 1f);
            sumImg.rectTransform.anchoredPosition = new Vector2(0f, -40f);
            sumImg.rectTransform.sizeDelta = new Vector2(0f, 64f);
            UguiCanvasHelper.AddBorder(sumImg.rectTransform, HubTheme.ColGoldDim, 1f);
            _dockedSummaryCardGo = sumImg.gameObject;

            _dockedSummaryHeaderText = UguiCanvasHelper.CreateText(sumImg.rectTransform, "SummaryTitle", "", 14, HubTheme.ColParchment, UguiCanvasHelper.AlignMiddleLeft, wrap: false);
            UguiCanvasHelper.AnchorTopLeft(_dockedSummaryHeaderText.rectTransform, 12f, 6f, 860f, 24f);

            _dockedSummaryBodyText = UguiCanvasHelper.CreateText(sumImg.rectTransform, "SummaryBody", "", 13, HubTheme.ColMuted, UguiCanvasHelper.AlignUpperLeft, wrap: true);
            UguiCanvasHelper.StretchFull(_dockedSummaryBodyText.rectTransform, 12f, 30f, 12f, 6f);

            // Docked Module ScrollView
            _dockedScrollRect = UguiCanvasHelper.CreateScrollView(
                dockedRt,
                "DockedContentScroll",
                out _dockedContentRt,
                new Color(0.06f, 0.07f, 0.10f, 0.55f),
                spacing: 6f,
                pad: 10);
            UguiCanvasHelper.StretchFull(_dockedScrollRect.GetComponent<RectTransform>(), 0f, 112f, 0f, 0f);
            UguiCanvasHelper.AddBorder(_dockedScrollRect.GetComponent<RectTransform>(), HubTheme.ColBorder, 1f);
        }

        private static void BuildWelcomeToastModal()
        {
            var toastImg = UguiCanvasHelper.CreatePanel(_hubCanvas.RootRect, "WelcomeToast", HubTheme.ColObsidian, raycastTarget: true);
            UguiCanvasHelper.AnchorBottomRight(toastImg.rectTransform, 24f, 24f, 440f, 134f);
            UguiCanvasHelper.AddBorder(toastImg.rectTransform, HubTheme.ColGold, 2f);
            _toastModalRoot = toastImg.gameObject;

            var title = UguiCanvasHelper.CreateText(
                toastImg.rectTransform,
                "ToastTitle",
                "<b><color=#D4A44A>❖ 考古挖掘总控台已就绪</color></b>  <color=#34D399>(已对接 " + Registry.Count + " 模块)</color>",
                15,
                HubTheme.ColParchment,
                UguiCanvasHelper.AlignMiddleLeft,
                wrap: false);
            UguiCanvasHelper.AnchorTopLeft(title.rectTransform, 14f, 10f, 412f, 24f);

            var desc = UguiCanvasHelper.CreateText(
                toastImg.rectTransform,
                "ToastDesc",
                "按 [" + _settings.HotkeyName + "] 打开总控台，查看玩法控制、商人货架速查与 24 条考古档案馆。",
                13,
                HubTheme.ColMuted,
                UguiCanvasHelper.AlignUpperLeft,
                wrap: true);
            UguiCanvasHelper.AnchorTopLeft(desc.rectTransform, 14f, 38f, 412f, 46f);

            var openBtn = UguiCanvasHelper.CreateButton(
                toastImg.rectTransform,
                "OpenNow",
                "<b>立即打开 " + _settings.HotkeyName + "</b>",
                13,
                new Color(0.28f, 0.21f, 0.09f, 0.98f),
                new Color(0.37f, 0.28f, 0.12f, 0.99f),
                new Color(0.45f, 0.34f, 0.15f, 1f),
                HubTheme.ColParchment,
                () => SetHubOpen(true),
                out _);
            UguiCanvasHelper.AnchorBottomLeft(openBtn.GetComponent<RectTransform>(), 14f, 12f, 128f, 30f);

            var dismissBtn = UguiCanvasHelper.CreateButton(
                toastImg.rectTransform,
                "Dismiss",
                "不再提示",
                13,
                new Color(0.14f, 0.16f, 0.21f, 0.98f),
                new Color(0.22f, 0.21f, 0.18f, 0.99f),
                new Color(0.28f, 0.24f, 0.15f, 1f),
                HubTheme.ColParchment,
                () => MarkWelcomeAcknowledged(persist: true),
                out _);
            UguiCanvasHelper.AnchorBottomLeft(dismissBtn.GetComponent<RectTransform>(), 152f, 12f, 96f, 30f);
        }

        private static void ShowPane(GameObject target)
        {
            if (_overviewRoot != null && _overviewRoot.activeSelf != ReferenceEquals(_overviewRoot, target))
                _overviewRoot.SetActive(ReferenceEquals(_overviewRoot, target));
            if (_archRoot != null && _archRoot.activeSelf != ReferenceEquals(_archRoot, target))
                _archRoot.SetActive(ReferenceEquals(_archRoot, target));
            if (_dockedRoot != null && _dockedRoot.activeSelf != ReferenceEquals(_dockedRoot, target))
                _dockedRoot.SetActive(ReferenceEquals(_dockedRoot, target));
        }

        private static void RefreshTopAndBottomChrome()
        {
            if (_sessionBadgeText != null)
                _sessionBadgeText.text = BuildSessionBadgeText();
            if (_bottomToastText != null)
                _bottomToastText.text = "<color=#D4A44A>●</color> " + _statusToast;
        }

        private static void RefreshLeftRail()
        {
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

                string text = selected ? "<b>" + cat.Title + "</b>" + suffix : cat.Title + suffix;

                if (RailLabels[i] != null)
                {
                    RailLabels[i].text = text;
                    RailLabels[i].color = selected ? HubTheme.ColGold : HubTheme.ColParchment;
                }
                if (RailAccents[i] != null && RailAccents[i].activeSelf != selected)
                    RailAccents[i].SetActive(selected);
                if (RailButtons[i] != null)
                {
                    var cb = RailButtons[i].colors;
                    cb.normalColor = selected ? HubTheme.ColCardActive : HubTheme.ColRail;
                    RailButtons[i].colors = cb;
                }
            }
        }

        // ---- Category 1: Overview ---------------------------------------------------------------

        private static void RebuildOverviewContent()
        {
            ClearChildren(_overviewContentRt);

            AddSectionHeading(_overviewContentRt, "<b>一、已对接挖掘模块状态矩阵（" + Registry.Count + " 个模块）</b>");

            if (Registry.Count == 0)
            {
                var card = AddCard(_overviewContentRt, HubTheme.ColCard, HubTheme.ColBorder);
                var lbl = UguiCanvasHelper.CreateText(
                    card,
                    "EmptyNotice",
                    "当前尚未扫描到带 ExcavationHubBridge 的挖掘模块。请确认其它 NRFW*.dll 已安装于 Mods/ 目录；内置「考古残片档案馆（24 条）」与总览速查仍可随时使用。",
                    13,
                    HubTheme.ColMuted,
                    UguiCanvasHelper.AlignUpperLeft,
                    wrap: true);
                AddLayoutMinHeight(lbl.gameObject, 22f);
            }
            else
            {
                for (int i = 0; i < Registry.AllModules.Count; i++)
                {
                    DockedModuleEntry m = Registry.AllModules[i];
                    var card = AddCard(_overviewContentRt, HubTheme.ColCard, HubTheme.ColBorder);

                    var headerRow = UguiCanvasHelper.CreateRect(card, "HeaderRow");
                    var hlg = UguiCanvasHelper.AddComp<HorizontalLayoutGroup>(headerRow.gameObject);
                    hlg.spacing = 8f;
                    hlg.childControlWidth = true;
                    hlg.childControlHeight = true;
                    hlg.childForceExpandWidth = false;
                    hlg.childForceExpandHeight = false;

                    var title = UguiCanvasHelper.CreateText(
                        headerRow,
                        "ModTitle",
                        HubTheme.FormatBadgeRichText(m.StatusBadge) + "  <b>" + m.TabTitle + "</b>  <color=#8E897F>(" + m.AssemblyName + ")</color>",
                        14,
                        HubTheme.ColParchment,
                        UguiCanvasHelper.AlignMiddleLeft,
                        wrap: false);
                    var tle = UguiCanvasHelper.AddComp<LayoutElement>(title.gameObject);
                    tle.flexibleWidth = 1f;
                    tle.minHeight = 26f;

                    var goBtn = UguiCanvasHelper.CreateButton(
                        headerRow,
                        "GoBtn",
                        "前往分页 ▸",
                        12,
                        new Color(0.14f, 0.16f, 0.21f, 0.98f),
                        new Color(0.24f, 0.22f, 0.16f, 0.99f),
                        new Color(0.32f, 0.26f, 0.14f, 1f),
                        HubTheme.ColGold,
                        () => NavigateToModule(m),
                        out _);
                    var gle = UguiCanvasHelper.AddComp<LayoutElement>(goBtn.gameObject);
                    gle.preferredWidth = 94f;
                    gle.minWidth = 94f;
                    gle.preferredHeight = 26f;

                    string summary = Registry.SafeGetStatusSummary(m);
                    if (!string.IsNullOrWhiteSpace(summary))
                    {
                        var sumLbl = UguiCanvasHelper.CreateText(card, "Summary", summary, 13, HubTheme.ColMuted, UguiCanvasHelper.AlignUpperLeft, wrap: true);
                        AddLayoutMinHeight(sumLbl.gameObject, 20f);
                    }
                }
            }

            AddSpacer(_overviewContentRt, 8f);
            AddSectionHeading(_overviewContentRt, "<b>二、圣礼城商人货架与解锁速查</b>");
            for (int i = 0; i < HubPolicy.ShopDirectory.Length; i++)
            {
                ShopDirectoryEntry shop = HubPolicy.ShopDirectory[i];
                var card = AddCard(_overviewContentRt, HubTheme.ColCard, HubTheme.ColBorder);
                var hdr = UguiCanvasHelper.CreateText(
                    card,
                    "ShopHeader",
                    "<b><color=#D4A44A>" + shop.VendorName + "</color></b>  <color=#9E988D>· " + shop.Location + " · [" + shop.SourceMods + "]</color>",
                    14,
                    HubTheme.ColParchment,
                    UguiCanvasHelper.AlignMiddleLeft,
                    wrap: true);
                AddLayoutMinHeight(hdr.gameObject, 20f);
                var body = UguiCanvasHelper.CreateText(card, "ShopStock", shop.StockSummary, 13, HubTheme.ColMuted, UguiCanvasHelper.AlignUpperLeft, wrap: true);
                AddLayoutMinHeight(body.gameObject, 20f);
            }

            AddSpacer(_overviewContentRt, 8f);
            AddSectionHeading(_overviewContentRt, "<b>三、自定义 GUID 物品与原档安全提示</b>");
            var warnCard = AddCard(_overviewContentRt, HubTheme.ColInsetWarning, HubTheme.ColGoldDim);
            var warnHdr = UguiCanvasHelper.CreateText(
                warnCard,
                "WarnHdr",
                "<color=#FBBF24><b>⚠ 仅以下 3 个模块包含自定义 GUID 物品；其余 82 件原版装备、8 枚戒指、11 种种子、职业 JSON 外置档案与所有临时生成实体均零原档污染：</b></color>",
                13,
                HubTheme.ColParchment,
                UguiCanvasHelper.AlignUpperLeft,
                wrap: true);
            AddLayoutMinHeight(warnHdr.gameObject, 20f);
            for (int i = 0; i < HubPolicy.SaveSafetyNotices.Length; i++)
            {
                SaveSafetyNoticeEntry n = HubPolicy.SaveSafetyNotices[i];
                var line = UguiCanvasHelper.CreateText(
                    warnCard,
                    "Notice_" + i,
                    "• <b>" + n.ModName + "</b>（" + n.CustomGuidItems + "）：" + n.Advice,
                    13,
                    HubTheme.ColParchment,
                    UguiCanvasHelper.AlignUpperLeft,
                    wrap: true);
                AddLayoutMinHeight(line.gameObject, 18f);
            }

            AddSpacer(_overviewContentRt, 8f);
            AddSectionHeading(_overviewContentRt, "<b>四、零冲突快捷键速查表（严格隔离 Ctrl / Alt / Shift）</b>");
            var hkCard = AddCard(_overviewContentRt, HubTheme.ColCard, HubTheme.ColBorder);
            for (int i = 0; i < HubPolicy.HotkeyReferences.Length; i++)
            {
                HotkeyReferenceEntry hk = HubPolicy.HotkeyReferences[i];
                var line = UguiCanvasHelper.CreateText(
                    hkCard,
                    "Hotkey_" + i,
                    "<color=#D4A44A><b>[" + hk.KeyLabel + "]</b></color>  <b>" + hk.FeatureName + "</b> <color=#8E897F>(" + hk.ModName + ")</color> — " + hk.Notes,
                    13,
                    HubTheme.ColParchment,
                    UguiCanvasHelper.AlignUpperLeft,
                    wrap: true);
                AddLayoutMinHeight(line.gameObject, 18f);
            }
        }

        // ---- Category 8: Archaeology Codex ------------------------------------------------------

        private static void SyncArchaeologyPane()
        {
            List<DockedModuleEntry> extraModules = Registry.GetModulesForCategory(HubPolicy.CatArchaeology);
            if (!ActiveSubTabByCategory.TryGetValue(HubPolicy.CatArchaeology, out string activeTabId) ||
                string.IsNullOrEmpty(activeTabId))
            {
                activeTabId = HubPolicy.BuiltInCodexTabId;
                ActiveSubTabByCategory[HubPolicy.CatArchaeology] = activeTabId;
            }

            bool needTabRebuild = _builtCategory != HubPolicy.CatArchaeology || _builtSubTab != activeTabId || _lastRegistryCount != Registry.Count;
            if (needTabRebuild)
            {
                _builtCategory = HubPolicy.CatArchaeology;
                _builtSubTab = activeTabId;
                _lastRegistryCount = Registry.Count;
                RebuildArchSubTabs(extraModules, activeTabId);
            }

            bool codexSelected = activeTabId == HubPolicy.BuiltInCodexTabId;
            if (_codexSplitHost != null && _codexSplitHost.activeSelf != codexSelected)
                _codexSplitHost.SetActive(codexSelected);
            if (_archDockedHost != null && _archDockedHost.activeSelf != !codexSelected)
                _archDockedHost.SetActive(!codexSelected);

            if (!codexSelected) return;

            if (_codexSearchInput != null)
            {
                string currentInput = _codexSearchInput.text ?? "";
                if (!string.Equals(currentInput, _codexSearch, StringComparison.Ordinal))
                    _codexSearch = currentInput;
            }

            bool needFilterRebuild = _lastCodexFilter != _codexCategoryFilter;
            bool needListRebuild = needTabRebuild || needFilterRebuild || !string.Equals(_lastCodexSearch, _codexSearch, StringComparison.Ordinal);
            bool needDetailRebuild = needListRebuild || !string.Equals(_lastSelectedFragmentId, _selectedFragmentId, StringComparison.Ordinal);

            if (needFilterRebuild)
            {
                _lastCodexFilter = _codexCategoryFilter;
                RebuildCodexFilterPills();
            }
            if (needListRebuild || needDetailRebuild)
            {
                _lastCodexSearch = _codexSearch;
                RebuildCodexListAndDetail(rebuildList: needListRebuild);
            }
        }

        private static void RebuildArchSubTabs(List<DockedModuleEntry> extraModules, string activeTabId)
        {
            ClearChildren(_archSubTabRowRt);

            bool codexSel = activeTabId == HubPolicy.BuiltInCodexTabId;
            var codexBtn = UguiCanvasHelper.CreateButton(
                _archSubTabRowRt,
                "CodexTab",
                (codexSel ? "<b>考古残片档案馆 (24)</b> " : "考古残片档案馆 (24) ") + HubTheme.FormatBadgeRichText(HubPolicy.BadgeArchive),
                13,
                codexSel ? new Color(0.28f, 0.21f, 0.09f, 0.98f) : new Color(0.13f, 0.14f, 0.18f, 0.97f),
                new Color(0.36f, 0.28f, 0.12f, 0.99f),
                new Color(0.45f, 0.34f, 0.15f, 1f),
                HubTheme.ColParchment,
                () =>
                {
                    ActiveSubTabByCategory[HubPolicy.CatArchaeology] = HubPolicy.BuiltInCodexTabId;
                    _builtSubTab = "";
                },
                out _);
            var cle = UguiCanvasHelper.AddComp<LayoutElement>(codexBtn.gameObject);
            cle.preferredWidth = 220f;

            for (int i = 0; i < extraModules.Count; i++)
            {
                DockedModuleEntry m = extraModules[i];
                bool isSel = string.Equals(activeTabId, m.TabId, StringComparison.Ordinal);
                var mBtn = UguiCanvasHelper.CreateButton(
                    _archSubTabRowRt,
                    "ArchMod_" + m.TabId,
                    (isSel ? "<b>" + m.TabTitle + "</b> " : m.TabTitle + " ") + HubTheme.FormatBadgeRichText(m.StatusBadge),
                    13,
                    isSel ? new Color(0.28f, 0.21f, 0.09f, 0.98f) : new Color(0.13f, 0.14f, 0.18f, 0.97f),
                    new Color(0.36f, 0.28f, 0.12f, 0.99f),
                    new Color(0.45f, 0.34f, 0.15f, 1f),
                    HubTheme.ColParchment,
                    () =>
                    {
                        ActiveSubTabByCategory[HubPolicy.CatArchaeology] = m.TabId;
                        _builtSubTab = "";
                    },
                    out _);
                var mle = UguiCanvasHelper.AddComp<LayoutElement>(mBtn.gameObject);
                mle.preferredWidth = 190f;
            }
        }

        private static void RebuildCodexFilterPills()
        {
            ClearChildren(_codexFilterRowRt);

            AddCodexFilterPill(-1, "全部 (" + ArchaeologyCodexCatalog.All.Length + ")", 86f);
            for (int c = 0; c < 4; c++)
            {
                var cat = (FragmentCategory)c;
                string lbl = ArchaeologyCodexCatalog.CategoryShortZh(cat) + " (" + ArchaeologyCodexCatalog.CountByCategory(cat) + ")";
                AddCodexFilterPill(c, lbl, 146f);
            }
        }

        private static void AddCodexFilterPill(int catIndex, string label, float prefW)
        {
            bool active = _codexCategoryFilter == catIndex;
            var btn = UguiCanvasHelper.CreateButton(
                _codexFilterRowRt,
                "Pill_" + catIndex,
                active ? "<b>" + label + "</b>" : label,
                12,
                active ? new Color(0.28f, 0.21f, 0.09f, 0.98f) : new Color(0.13f, 0.14f, 0.18f, 0.97f),
                new Color(0.36f, 0.28f, 0.12f, 0.99f),
                new Color(0.45f, 0.34f, 0.15f, 1f),
                active ? HubTheme.ColGold : HubTheme.ColParchment,
                () => { _codexCategoryFilter = catIndex; },
                out _);
            var le = UguiCanvasHelper.AddComp<LayoutElement>(btn.gameObject);
            le.preferredWidth = prefW;
        }

        private static void RebuildCodexListAndDetail(bool rebuildList)
        {
            List<ArchaeologicalFragment> filtered = ArchaeologyCodexCatalog.Filter(_codexCategoryFilter, _codexSearch);
            if (filtered.Count == 0)
            {
                if (rebuildList)
                {
                    ClearChildren(_codexListContentRt);
                    var emptyLbl = UguiCanvasHelper.CreateText(_codexListContentRt, "Empty", "未找到匹配的考古残片。", 13, HubTheme.ColMuted, UguiCanvasHelper.AlignUpperLeft, wrap: true);
                    AddLayoutMinHeight(emptyLbl.gameObject, 24f);
                }
                ClearChildren(_codexDetailContentRt);
                var detEmpty = UguiCanvasHelper.CreateText(_codexDetailContentRt, "EmptyDetail", "请尝试清除关键词或切换分类。", 13, HubTheme.ColMuted, UguiCanvasHelper.AlignUpperLeft, wrap: true);
                AddLayoutMinHeight(detEmpty.gameObject, 24f);
                _lastSelectedFragmentId = "";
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
            _lastSelectedFragmentId = selected.Id;

            if (rebuildList)
            {
                ClearChildren(_codexListContentRt);
                for (int i = 0; i < filtered.Count; i++)
                {
                    ArchaeologicalFragment frag = filtered[i];
                    bool isSel = string.Equals(frag.Id, selected.Id, StringComparison.Ordinal);
                    string statusColor = ArchaeologyCodexCatalog.StatusColorHex(frag.Status);
                    string statusText = ArchaeologyCodexCatalog.StatusBadgeZh(frag.Status);
                    string cardText = "<color=#9E988D>" + frag.Id + "</color>  <color=" + statusColor + "><b>[" + statusText + "]</b></color>\n" +
                        (isSel ? "<b>" + frag.Title + "</b>" : frag.Title);

                    var btn = UguiCanvasHelper.CreateButton(
                        _codexListContentRt,
                        "Frag_" + frag.Id,
                        cardText,
                        13,
                        isSel ? HubTheme.ColCardActive : HubTheme.ColCard,
                        new Color(0.22f, 0.20f, 0.16f, 0.98f),
                        new Color(0.28f, 0.24f, 0.15f, 0.99f),
                        isSel ? HubTheme.ColGold : HubTheme.ColParchment,
                        () =>
                        {
                            _selectedFragmentId = frag.Id;
                            RebuildCodexListAndDetail(rebuildList: true);
                        },
                        out Text lbl,
                        UguiCanvasHelper.AlignUpperLeft,
                        padX: 10f,
                        padY: 7f);
                    UguiCanvasHelper.ApplyTextRuntimeProps(lbl, UguiCanvasHelper.AlignUpperLeft, wrap: true, bold: false);
                    var le = UguiCanvasHelper.AddComp<LayoutElement>(btn.gameObject);
                    le.minHeight = 52f;
                    le.preferredHeight = 56f;
                }
            }

            // Detail pane
            ClearChildren(_codexDetailContentRt);
            string sCol = ArchaeologyCodexCatalog.StatusColorHex(selected.Status);
            string sTxt = ArchaeologyCodexCatalog.StatusBadgeZh(selected.Status);

            var hdrCard = AddCard(_codexDetailContentRt, HubTheme.ColCardActive, HubTheme.ColGoldDim);
            var hTitle = UguiCanvasHelper.CreateText(
                hdrCard,
                "FragTitle",
                "<color=" + sCol + "><b>[" + sTxt + "]</b></color>  <b><color=#D4A44A>" + selected.Title + "</color></b>",
                16,
                HubTheme.ColParchment,
                UguiCanvasHelper.AlignMiddleLeft,
                wrap: true);
            AddLayoutMinHeight(hTitle.gameObject, 24f);

            var hMeta = UguiCanvasHelper.CreateText(
                hdrCard,
                "FragMeta",
                "<color=#A6A196>" + selected.Id + "  ·  " + ArchaeologyCodexCatalog.CategoryTitleZh(selected.Category) +
                "  ·  关联：" + selected.LinkedTicket + "  ·  入口：" + selected.LinkedHotkey + "</color>",
                12,
                HubTheme.ColMuted,
                UguiCanvasHelper.AlignUpperLeft,
                wrap: true);
            AddLayoutMinHeight(hMeta.gameObject, 18f);

            var hSub = UguiCanvasHelper.CreateText(hdrCard, "FragSub", selected.Subtitle, 13, new Color(0.81f, 0.79f, 0.74f, 1f), UguiCanvasHelper.AlignUpperLeft, wrap: true);
            AddLayoutMinHeight(hSub.gameObject, 20f);

            if (selected.PrimaryAction.IsValid || selected.SecondaryAction.IsValid)
            {
                var actRow = UguiCanvasHelper.CreateRect(_codexDetailContentRt, "ActionRow");
                var hlg = UguiCanvasHelper.AddComp<HorizontalLayoutGroup>(actRow.gameObject);
                hlg.spacing = 8f;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = false;

                if (selected.PrimaryAction.IsValid)
                {
                    var spec = selected.PrimaryAction;
                    var pBtn = UguiCanvasHelper.CreateButton(
                        actRow,
                        "PrimaryAct",
                        "<b>▸ " + spec.Label + "</b>",
                        13,
                        new Color(0.28f, 0.21f, 0.09f, 0.98f),
                        new Color(0.37f, 0.28f, 0.12f, 0.99f),
                        new Color(0.45f, 0.34f, 0.15f, 1f),
                        HubTheme.ColParchment,
                        () => ExecuteFragmentAction(spec),
                        out _);
                    var ple = UguiCanvasHelper.AddComp<LayoutElement>(pBtn.gameObject);
                    ple.preferredWidth = Mathf.Clamp(spec.Label.Length * 14f + 44f, 140f, 320f);
                    ple.preferredHeight = 32f;
                }
                if (selected.SecondaryAction.IsValid)
                {
                    var spec = selected.SecondaryAction;
                    var sBtn = UguiCanvasHelper.CreateButton(
                        actRow,
                        "SecondaryAct",
                        spec.Label,
                        13,
                        new Color(0.14f, 0.16f, 0.21f, 0.98f),
                        new Color(0.22f, 0.21f, 0.18f, 0.99f),
                        new Color(0.28f, 0.24f, 0.15f, 1f),
                        HubTheme.ColParchment,
                        () => ExecuteFragmentAction(spec),
                        out _);
                    var sle = UguiCanvasHelper.AddComp<LayoutElement>(sBtn.gameObject);
                    sle.preferredWidth = Mathf.Clamp(spec.Label.Length * 13f + 36f, 120f, 280f);
                    sle.preferredHeight = 32f;
                }
            }

            var evCard = AddCard(_codexDetailContentRt, HubTheme.ColInsetEvidence, HubTheme.ColBorder);
            var evHdr = UguiCanvasHelper.CreateText(evCard, "EvHdr", "<b><color=#34D399>[实证 · Public 22928553]</color></b>", 14, HubTheme.ColParchment, UguiCanvasHelper.AlignMiddleLeft, wrap: false);
            AddLayoutMinHeight(evHdr.gameObject, 20f);
            for (int i = 0; i < selected.VerifiedEvidence.Length; i++)
            {
                var line = UguiCanvasHelper.CreateText(evCard, "Ev_" + i, "• " + selected.VerifiedEvidence[i], 13, HubTheme.ColParchment, UguiCanvasHelper.AlignUpperLeft, wrap: true);
                AddLayoutMinHeight(line.gameObject, 18f);
            }

            var loreCard = AddCard(_codexDetailContentRt, HubTheme.ColInsetLore, HubTheme.ColBorder);
            var loreHdr = UguiCanvasHelper.CreateText(loreCard, "LoreHdr", "<b><color=#A78BFA>[剧情推断 / 设计还原]</color></b>", 14, HubTheme.ColParchment, UguiCanvasHelper.AlignMiddleLeft, wrap: false);
            AddLayoutMinHeight(loreHdr.gameObject, 20f);
            var loreBody = UguiCanvasHelper.CreateText(loreCard, "LoreBody", selected.StoryInference, 13, HubTheme.ColParchment, UguiCanvasHelper.AlignUpperLeft, wrap: true);
            AddLayoutMinHeight(loreBody.gameObject, 20f);

            var cutCard = AddCard(_codexDetailContentRt, HubTheme.ColCard, HubTheme.ColBorder);
            var cutHdr = UguiCanvasHelper.CreateText(cutCard, "CutHdr", "<b><color=#FBBF24>[删减 / 实装状态说明]</color></b>", 14, HubTheme.ColParchment, UguiCanvasHelper.AlignMiddleLeft, wrap: false);
            AddLayoutMinHeight(cutHdr.gameObject, 20f);
            var cutBody = UguiCanvasHelper.CreateText(cutCard, "CutBody", selected.WhyCutOrPlaceholder, 13, HubTheme.ColMuted, UguiCanvasHelper.AlignUpperLeft, wrap: true);
            AddLayoutMinHeight(cutBody.gameObject, 20f);

            if (_codexDetailScrollRect != null)
                _codexDetailScrollRect.verticalNormalizedPosition = 1f;
        }

        // ---- Categories 2..7: Docked Modules + Captured uGUI ------------------------------------

        internal static DockedModuleEntry ResolveCurrentlySelectedDockedModule()
        {
            if (_activeCategory == HubPolicy.CatOverview) return null;
            if (_activeCategory == HubPolicy.CatArchaeology)
            {
                if (!ActiveSubTabByCategory.TryGetValue(HubPolicy.CatArchaeology, out string tabId) ||
                    string.IsNullOrEmpty(tabId) || tabId == HubPolicy.BuiltInCodexTabId)
                    return null;
                List<DockedModuleEntry> archMods = Registry.GetModulesForCategory(HubPolicy.CatArchaeology);
                for (int i = 0; i < archMods.Count; i++)
                {
                    if (string.Equals(archMods[i].TabId, tabId, StringComparison.Ordinal))
                        return archMods[i];
                }
                return null;
            }

            List<DockedModuleEntry> modules = Registry.GetModulesForCategory(_activeCategory);
            if (modules.Count == 0) return null;
            string activeTabId = ResolveActiveSubTab(_activeCategory, modules);
            for (int i = 0; i < modules.Count; i++)
            {
                if (string.Equals(modules[i].TabId, activeTabId, StringComparison.Ordinal))
                    return modules[i];
            }
            return modules[0];
        }

        private static void SyncDockedCategoryPane()
        {
            List<DockedModuleEntry> modules = Registry.GetModulesForCategory(_activeCategory);
            string activeTabId = modules.Count > 0 ? ResolveActiveSubTab(_activeCategory, modules) : "";
            DockedModuleEntry active = ResolveCurrentlySelectedDockedModule();

            bool needHeaderRebuild = _builtCategory != _activeCategory || _builtSubTab != activeTabId || _lastRegistryCount != Registry.Count;
            if (needHeaderRebuild)
            {
                _builtCategory = _activeCategory;
                _builtSubTab = activeTabId;
                _lastRegistryCount = Registry.Count;
                _lastCapturedSignature = "";
                RebuildDockedSubTabs(modules, activeTabId);
                if (_dockedScrollRect != null) _dockedScrollRect.verticalNormalizedPosition = 1f;
            }

            if (modules.Count == 0 || active == null)
            {
                if (_dockedSummaryCardGo != null) _dockedSummaryCardGo.SetActive(false);
                if (needHeaderRebuild)
                {
                    ClearChildren(_dockedContentRt);
                    BoundWidgets.Clear();
                    var emptyCard = AddCard(_dockedContentRt, HubTheme.ColCard, HubTheme.ColBorder);
                    var hdr = UguiCanvasHelper.CreateText(emptyCard, "NoModsHdr", "<b>该分类下暂未检测到已对接模块</b>", 15, HubTheme.ColGold, UguiCanvasHelper.AlignMiddleLeft, wrap: false);
                    AddLayoutMinHeight(hdr.gameObject, 22f);
                    var body = UguiCanvasHelper.CreateText(emptyCard, "NoModsBody", "请确认对应功能的最新挖掘插件 DLL 已放入 Mods/ 目录。若您仅安装了部分模块，其余分类与考古档案馆可照常独立使用。", 13, HubTheme.ColMuted, UguiCanvasHelper.AlignUpperLeft, wrap: true);
                    AddLayoutMinHeight(body.gameObject, 24f);
                }
                return;
            }

            if (_dockedSummaryCardGo != null) _dockedSummaryCardGo.SetActive(true);
            if (_dockedSummaryHeaderText != null)
            {
                _dockedSummaryHeaderText.text = HubTheme.FormatBadgeRichText(active.StatusBadge) + "  <b>" + active.TabTitle +
                    "</b>  <color=#8E897F>[" + active.AssemblyName + "]</color>";
            }
            if (_dockedSummaryBodyText != null)
            {
                string summary = Registry.SafeGetStatusSummary(active);
                _dockedSummaryBodyText.text = string.IsNullOrWhiteSpace(summary) ? "就绪" : summary;
            }

            if (!active.HasDrawContent)
            {
                if (_lastCapturedSignature != "__no_draw__")
                {
                    _lastCapturedSignature = "__no_draw__";
                    ClearChildren(_dockedContentRt);
                    BoundWidgets.Clear();
                    var card = AddCard(_dockedContentRt, HubTheme.ColCard, HubTheme.ColBorder);
                    var txt = UguiCanvasHelper.CreateText(card, "NoDraw", "该模块仅提供状态总览，无额外交互控件。", 13, HubTheme.ColMuted, UguiCanvasHelper.AlignUpperLeft, wrap: true);
                    AddLayoutMinHeight(txt.gameObject, 22f);
                }
                return;
            }

            // Poll live uGUI edits from user (Toggles, Sliders, InputFields, nested ScrollRects)
            PollBoundWidgetInteractions();

            // Sync captured IMGUI tree into uGUI widgets (smart diff!)
            CapturedTree tree = ImguiCaptureBridge.LatestTree;
            if (tree == null || !string.Equals(tree.ModuleTabId, active.TabId, StringComparison.Ordinal) || tree.Root == null)
                return;

            if (string.Equals(tree.Signature, _lastCapturedSignature, StringComparison.Ordinal))
            {
                UpdateBoundWidgetsInPlace(tree.Root);
            }
            else
            {
                _lastCapturedSignature = tree.Signature;
                RebuildCapturedWidgets(tree.Root);
            }
        }

        private static void RebuildDockedSubTabs(List<DockedModuleEntry> modules, string activeTabId)
        {
            ClearChildren(_dockedSubTabRowRt);
            for (int i = 0; i < modules.Count; i++)
            {
                DockedModuleEntry m = modules[i];
                bool isSel = string.Equals(m.TabId, activeTabId, StringComparison.Ordinal);
                string btnText = (isSel ? "<b>" + m.TabTitle + "</b> " : m.TabTitle + " ") + HubTheme.FormatBadgeRichText(m.StatusBadge);
                var btn = UguiCanvasHelper.CreateButton(
                    _dockedSubTabRowRt,
                    "SubTab_" + m.TabId,
                    btnText,
                    13,
                    isSel ? new Color(0.28f, 0.21f, 0.09f, 0.98f) : new Color(0.13f, 0.14f, 0.18f, 0.97f),
                    new Color(0.36f, 0.28f, 0.12f, 0.99f),
                    new Color(0.45f, 0.34f, 0.15f, 1f),
                    HubTheme.ColParchment,
                    () =>
                    {
                        ActiveSubTabByCategory[_activeCategory] = m.TabId;
                        _builtSubTab = "";
                        _lastCapturedSignature = "";
                        ImguiCaptureBridge.ClearPendingInteractions(m.TabId);
                    },
                    out _);
                var le = UguiCanvasHelper.AddComp<LayoutElement>(btn.gameObject);
                le.preferredWidth = Mathf.Clamp(m.TabTitle.Length * 14f + 78f, 128f, 240f);
            }
        }

        private static void PollBoundWidgetInteractions()
        {
            for (int i = 0; i < BoundWidgets.Count; i++)
            {
                BoundCapturedWidget w = BoundWidgets[i];
                switch (w.Kind)
                {
                    case CapturedNodeKind.Toggle:
                        if (w.ToggleComp != null && w.ToggleComp.isOn != w.LastBool)
                        {
                            w.LastBool = w.ToggleComp.isOn;
                            ImguiCaptureBridge.QueueToggleValue(w.ControlId, w.LastBool);
                        }
                        break;
                    case CapturedNodeKind.Slider:
                        if (w.SliderComp != null && Mathf.Abs(w.SliderComp.value - w.LastFloat) > 0.0005f)
                        {
                            w.LastFloat = w.SliderComp.value;
                            ImguiCaptureBridge.QueueSliderValue(w.ControlId, w.LastFloat);
                        }
                        break;
                    case CapturedNodeKind.TextField:
                        if (w.InputComp != null && !string.Equals(w.InputComp.text ?? "", w.LastText, StringComparison.Ordinal))
                        {
                            w.LastText = w.InputComp.text ?? "";
                            ImguiCaptureBridge.QueueTextValue(w.ControlId, w.LastText);
                        }
                        break;
                }
            }
        }

        private static void UpdateBoundWidgetsInPlace(CapturedNode root)
        {
            int idx = 0;
            UpdateNodeInPlace(root, ref idx);
        }

        private static void UpdateNodeInPlace(CapturedNode node, ref int idx)
        {
            if (node == null) return;
            for (int i = 0; i < node.Children.Count; i++)
            {
                CapturedNode c = node.Children[i];
                if (idx >= BoundWidgets.Count) return;
                BoundCapturedWidget w = BoundWidgets[idx++];

                switch (c.Kind)
                {
                    case CapturedNodeKind.Label:
                        if (w.TextComp != null && !string.Equals(w.TextComp.text, c.Text, StringComparison.Ordinal))
                            w.TextComp.text = c.Text;
                        break;
                    case CapturedNodeKind.Button:
                        if (w.TextComp != null && !string.Equals(w.TextComp.text, c.Text, StringComparison.Ordinal))
                            w.TextComp.text = c.Text;
                        if (w.ButtonComp != null && c.BgColor != Color.white)
                        {
                            var cb = w.ButtonComp.colors;
                            cb.normalColor = c.BgColor;
                            w.ButtonComp.colors = cb;
                        }
                        break;
                    case CapturedNodeKind.Toggle:
                        if (w.TextComp != null && !string.Equals(w.TextComp.text, c.Text, StringComparison.Ordinal))
                            w.TextComp.text = c.Text;
                        if (w.ToggleComp != null && w.LastBool != c.BoolValue)
                        {
                            w.LastBool = c.BoolValue;
                            w.ToggleComp.SetIsOnWithoutNotify(c.BoolValue);
                        }
                        break;
                    case CapturedNodeKind.Slider:
                        if (w.SliderComp != null && Mathf.Abs(w.LastFloat - c.FloatValue) > 0.0005f)
                        {
                            w.LastFloat = c.FloatValue;
                            w.SliderComp.SetValueWithoutNotify(c.FloatValue);
                        }
                        break;
                    case CapturedNodeKind.TextField:
                        if (w.InputComp != null && !w.InputComp.isFocused &&
                            !string.Equals(w.LastText, c.Text ?? "", StringComparison.Ordinal))
                        {
                            w.LastText = c.Text ?? "";
                            w.InputComp.SetTextWithoutNotify(w.LastText);
                        }
                        break;
                }

                if (c.Children.Count > 0)
                    UpdateNodeInPlace(c, ref idx);
            }
        }

        private static void RebuildCapturedWidgets(CapturedNode root)
        {
            ClearChildren(_dockedContentRt);
            BoundWidgets.Clear();
            BuildCapturedChildren(root, _dockedContentRt, insideHorizontal: false);
        }

        private static void BuildCapturedChildren(CapturedNode parentNode, RectTransform parentRt, bool insideHorizontal)
        {
            for (int i = 0; i < parentNode.Children.Count; i++)
            {
                CapturedNode c = parentNode.Children[i];
                switch (c.Kind)
                {
                    case CapturedNodeKind.Label:
                    {
                        Color txtCol = c.TintColor == Color.white ? HubTheme.ColParchment : c.TintColor;
                        var txt = UguiCanvasHelper.CreateText(parentRt, "Lbl_" + c.ControlId, c.Text, 14, txtCol, UguiCanvasHelper.AlignMiddleLeft, wrap: !insideHorizontal);
                        var le = UguiCanvasHelper.AddComp<LayoutElement>(txt.gameObject);
                        le.minHeight = 20f;
                        if (c.WidthHint > 0f) { le.preferredWidth = c.WidthHint; le.minWidth = c.WidthHint; }
                        else if (insideHorizontal) le.flexibleWidth = 1f;
                        BoundWidgets.Add(new BoundCapturedWidget { Kind = c.Kind, ControlId = c.ControlId, TextComp = txt });
                        break;
                    }
                    case CapturedNodeKind.Button:
                    {
                        int cid = c.ControlId;
                        Color normalBg = c.BgColor != Color.white ? c.BgColor : new Color(0.15f, 0.17f, 0.22f, 0.98f);
                        var btn = UguiCanvasHelper.CreateButton(
                            parentRt,
                            "Btn_" + cid,
                            c.Text,
                            13,
                            normalBg,
                            new Color(0.25f, 0.24f, 0.19f, 0.99f),
                            new Color(0.35f, 0.28f, 0.15f, 1f),
                            HubTheme.ColParchment,
                            () => ImguiCaptureBridge.QueueButtonClick(cid),
                            out Text lbl);
                        var le = UguiCanvasHelper.AddComp<LayoutElement>(btn.gameObject);
                        le.minHeight = c.HeightHint > 0f ? c.HeightHint : 30f;
                        le.preferredHeight = le.minHeight;
                        if (c.WidthHint > 0f)
                        {
                            float w = Math.Max(c.WidthHint, 36f);
                            le.preferredWidth = w;
                            le.minWidth = w;
                        }
                        else if (insideHorizontal)
                        {
                            le.flexibleWidth = 1f;
                        }
                        BoundWidgets.Add(new BoundCapturedWidget { Kind = c.Kind, ControlId = cid, ButtonComp = btn, TextComp = lbl });
                        break;
                    }
                    case CapturedNodeKind.Toggle:
                    {
                        var tog = UguiCanvasHelper.CreateToggle(
                            parentRt,
                            "Tog_" + c.ControlId,
                            c.Text,
                            c.BoolValue,
                            14,
                            new Color(0.08f, 0.09f, 0.13f, 0.98f),
                            HubTheme.ColGold,
                            HubTheme.ColParchment,
                            out Text lbl);
                        var le = UguiCanvasHelper.AddComp<LayoutElement>(tog.gameObject);
                        le.minHeight = 26f;
                        if (insideHorizontal) le.flexibleWidth = 1f;
                        BoundWidgets.Add(new BoundCapturedWidget
                        {
                            Kind = c.Kind,
                            ControlId = c.ControlId,
                            ToggleComp = tog,
                            TextComp = lbl,
                            LastBool = c.BoolValue,
                        });
                        break;
                    }
                    case CapturedNodeKind.Slider:
                    {
                        var sld = UguiCanvasHelper.CreateSlider(
                            parentRt,
                            "Slider_" + c.ControlId,
                            c.MinValue,
                            c.MaxValue,
                            c.FloatValue,
                            new Color(0.10f, 0.11f, 0.15f, 0.98f),
                            HubTheme.ColGoldDim,
                            HubTheme.ColGold);
                        var le = UguiCanvasHelper.AddComp<LayoutElement>(sld.gameObject);
                        le.minHeight = 24f;
                        le.preferredHeight = 24f;
                        if (c.WidthHint > 0f) le.preferredWidth = c.WidthHint;
                        else le.flexibleWidth = 1f;
                        BoundWidgets.Add(new BoundCapturedWidget
                        {
                            Kind = c.Kind,
                            ControlId = c.ControlId,
                            SliderComp = sld,
                            LastFloat = c.FloatValue,
                        });
                        break;
                    }
                    case CapturedNodeKind.TextField:
                    {
                        var inp = UguiCanvasHelper.CreateInputField(
                            parentRt,
                            "Input_" + c.ControlId,
                            c.Text,
                            "",
                            13,
                            new Color(0.07f, 0.08f, 0.11f, 0.98f),
                            HubTheme.ColBorder,
                            HubTheme.ColParchment,
                            HubTheme.ColMuted,
                            128);
                        var le = UguiCanvasHelper.AddComp<LayoutElement>(inp.gameObject);
                        le.minHeight = 28f;
                        le.preferredHeight = 28f;
                        if (c.WidthHint > 0f) le.preferredWidth = c.WidthHint;
                        else le.flexibleWidth = 1f;
                        BoundWidgets.Add(new BoundCapturedWidget
                        {
                            Kind = c.Kind,
                            ControlId = c.ControlId,
                            InputComp = inp,
                            LastText = c.Text ?? "",
                        });
                        break;
                    }
                    case CapturedNodeKind.Space:
                    {
                        var sp = UguiCanvasHelper.CreateRect(parentRt, "Space_" + c.ControlId);
                        var le = UguiCanvasHelper.AddComp<LayoutElement>(sp.gameObject);
                        if (insideHorizontal) { le.minWidth = c.SpacePixels; le.preferredWidth = c.SpacePixels; }
                        else { le.minHeight = c.SpacePixels; le.preferredHeight = c.SpacePixels; }
                        BoundWidgets.Add(new BoundCapturedWidget { Kind = c.Kind, ControlId = c.ControlId });
                        break;
                    }
                    case CapturedNodeKind.FlexibleSpace:
                    {
                        var fs = UguiCanvasHelper.CreateRect(parentRt, "Flex_" + c.ControlId);
                        var le = UguiCanvasHelper.AddComp<LayoutElement>(fs.gameObject);
                        if (insideHorizontal) le.flexibleWidth = 1f;
                        else le.flexibleHeight = 1f;
                        BoundWidgets.Add(new BoundCapturedWidget { Kind = c.Kind, ControlId = c.ControlId });
                        break;
                    }
                    case CapturedNodeKind.Horizontal:
                    {
                        RectTransform hRt = c.IsCard
                            ? AddCard(parentRt, HubTheme.ColCard, HubTheme.ColBorder, vertical: false)
                            : UguiCanvasHelper.CreateRect(parentRt, "Row_" + c.ControlId);
                        if (!c.IsCard)
                        {
                            var hlg = UguiCanvasHelper.AddComp<HorizontalLayoutGroup>(hRt.gameObject);
                            hlg.spacing = 8f;
                            hlg.childControlWidth = true;
                            hlg.childControlHeight = true;
                            hlg.childForceExpandWidth = false;
                            hlg.childForceExpandHeight = false;
                        }
                        if (c.WidthHint > 0f)
                        {
                            var le = UguiCanvasHelper.AddComp<LayoutElement>(hRt.gameObject);
                            le.preferredWidth = c.WidthHint;
                            le.minWidth = c.WidthHint;
                        }
                        BoundWidgets.Add(new BoundCapturedWidget { Kind = c.Kind, ControlId = c.ControlId });
                        BuildCapturedChildren(c, hRt, insideHorizontal: true);
                        break;
                    }
                    case CapturedNodeKind.Vertical:
                    {
                        RectTransform vRt = c.IsCard
                            ? AddCard(parentRt, HubTheme.ColCard, HubTheme.ColBorder, vertical: true)
                            : UguiCanvasHelper.CreateRect(parentRt, "Col_" + c.ControlId);
                        if (!c.IsCard)
                        {
                            var vlg = UguiCanvasHelper.AddComp<VerticalLayoutGroup>(vRt.gameObject);
                            vlg.spacing = 5f;
                            vlg.childControlWidth = true;
                            vlg.childControlHeight = true;
                            vlg.childForceExpandWidth = true;
                            vlg.childForceExpandHeight = false;
                        }
                        if (c.WidthHint > 0f)
                        {
                            var le = UguiCanvasHelper.AddComp<LayoutElement>(vRt.gameObject);
                            le.preferredWidth = c.WidthHint;
                            le.minWidth = c.WidthHint;
                        }
                        else if (insideHorizontal)
                        {
                            var le = UguiCanvasHelper.AddComp<LayoutElement>(vRt.gameObject);
                            le.flexibleWidth = 1f;
                        }
                        BoundWidgets.Add(new BoundCapturedWidget { Kind = c.Kind, ControlId = c.ControlId });
                        BuildCapturedChildren(c, vRt, insideHorizontal: false);
                        break;
                    }
                    case CapturedNodeKind.ScrollView:
                    {
                        var sv = UguiCanvasHelper.CreateScrollView(
                            parentRt,
                            "NestedScroll_" + c.ControlId,
                            out RectTransform svContentRt,
                            new Color(0.05f, 0.06f, 0.08f, 0.72f),
                            spacing: 4f,
                            pad: 6);
                        UguiCanvasHelper.AddBorder(sv.GetComponent<RectTransform>(), HubTheme.ColBorder, 1f);
                        var le = UguiCanvasHelper.AddComp<LayoutElement>(sv.gameObject);
                        le.minHeight = c.HeightHint > 0f ? c.HeightHint : 300f;
                        le.preferredHeight = le.minHeight;
                        if (c.WidthHint > 0f) { le.preferredWidth = c.WidthHint; le.minWidth = c.WidthHint; }
                        else le.flexibleWidth = 1f;
                        BoundWidgets.Add(new BoundCapturedWidget { Kind = c.Kind, ControlId = c.ControlId, ScrollComp = sv });
                        BuildCapturedChildren(c, svContentRt, insideHorizontal: false);
                        break;
                    }
                }
            }
        }

        // ---- Fragment Action Execution & Shared UI Builders -------------------------------------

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
                        SetToast("已通过 " + tabTitle + " 发起传送：" + spot + "（随时可点右下角「返回圣礼城」）");
                    else
                        SetToast("传送未执行：请确认已进入单机世界且 NRFWSandboxTools 已加载");
                    break;
                }
                case FragmentActionKind.SummonWillem:
                {
                    if (Registry.TryExecuteActionAcrossAny("bounties_willem", "summon_willem", "", out string tabTitle))
                        SetToast("已通过 " + tabTitle + " 召唤农民威廉（安全非交互展示）");
                    else
                        SetToast("召唤未执行：请确认已进入单机世界且 NRFWBountiesWillem 已加载");
                    break;
                }
                case FragmentActionKind.ToggleThirdPerson:
                {
                    if (Registry.TryExecuteActionAcrossAny("third_person", "toggle", "", out string tabTitle))
                        SetToast("已通过 " + tabTitle + " 切换越肩第三人称视角");
                    else
                        SetToast("未检测到 NRFWThirdPerson 或当前未在世界内（也可按 F7 直接切换）");
                    break;
                }
                case FragmentActionKind.SpawnFarmPlot:
                {
                    if (Registry.TryExecuteActionAcrossAny("farming", "spawn_plot", "", out string tabTitle))
                        SetToast("已通过 " + tabTitle + " 在脚前生成临时农田地块");
                    else
                        SetToast("农田未生成：请确认在单机安全区且 NRFWFarming 已加载");
                    break;
                }
            }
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

        private static void NavigateToModule(DockedModuleEntry module)
        {
            if (module == null) return;
            _activeCategory = module.Category;
            ActiveSubTabByCategory[module.Category] = module.TabId;
            _builtSubTab = "";
            _lastCapturedSignature = "";
            ImguiCaptureBridge.ClearPendingInteractions(module.TabId);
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

        private static void AddSectionHeading(RectTransform parent, string richText)
        {
            var hdr = UguiCanvasHelper.CreateText(parent, "SectionHeader", richText, 16, HubTheme.ColGold, UguiCanvasHelper.AlignMiddleLeft, wrap: false);
            AddLayoutMinHeight(hdr.gameObject, 24f);
            var rule = UguiCanvasHelper.CreatePanel(parent, "Rule", HubTheme.ColGoldDim);
            var le = UguiCanvasHelper.AddComp<LayoutElement>(rule.gameObject);
            le.minHeight = 1.5f;
            le.preferredHeight = 1.5f;
        }

        private static RectTransform AddCard(RectTransform parent, Color bgColor, Color borderColor, bool vertical = true)
        {
            var img = UguiCanvasHelper.CreatePanel(parent, "Card", bgColor, raycastTarget: false);
            UguiCanvasHelper.AddBorder(img.rectTransform, borderColor, 1f);
            if (vertical)
            {
                var vlg = UguiCanvasHelper.AddComp<VerticalLayoutGroup>(img.gameObject);
                vlg.spacing = 4f;
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;
                UguiCanvasHelper.SetPaddingInPlace(vlg, 10, 10, 8, 8);
            }
            else
            {
                var hlg = UguiCanvasHelper.AddComp<HorizontalLayoutGroup>(img.gameObject);
                hlg.spacing = 8f;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = false;
                UguiCanvasHelper.SetPaddingInPlace(hlg, 10, 10, 8, 8);
            }
            return img.rectTransform;
        }

        private static void AddSpacer(RectTransform parent, float height)
        {
            var sp = UguiCanvasHelper.CreateRect(parent, "Spacer");
            var le = UguiCanvasHelper.AddComp<LayoutElement>(sp.gameObject);
            le.minHeight = height;
            le.preferredHeight = height;
        }

        private static void AddLayoutMinHeight(GameObject go, float minH)
        {
            var le = UguiCanvasHelper.GetOrAddComp<LayoutElement>(go);
            le.minHeight = minH;
        }

        private static void ClearChildren(RectTransform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                if (child == null) continue;
                GameObject go = child.gameObject;
                go.SetActive(false);
                child.parent = null;
                UnityEngine.Object.Destroy(go);
            }
        }

        // ---- EventSystem Mouse Input Guarantee --------------------------------------------------

        private static void EnsureEventSystemMouseEnabled()
        {
            try
            {
                EventSystem es = EventSystem.current;
                if (es == null)
                {
                    if (_fallbackEventSystemGo == null)
                    {
                        _fallbackEventSystemGo = new GameObject("NRFW_Hub_EventSystem");
                        _fallbackEventSystemGo.hideFlags = HideFlags.DontSave;
                        UnityEngine.Object.DontDestroyOnLoad(_fallbackEventSystemGo);
                        UguiCanvasHelper.AddComp<EventSystem>(_fallbackEventSystemGo);
                        UguiCanvasHelper.AddComp<StandaloneInputModule>(_fallbackEventSystemGo);
                    }
                    else if (!_fallbackEventSystemGo.activeSelf)
                    {
                        _fallbackEventSystemGo.SetActive(true);
                    }
                    return;
                }

                if (_fallbackEventSystemGo != null && _fallbackEventSystemGo.activeSelf && !ReferenceEquals(es.gameObject, _fallbackEventSystemGo))
                {
                    _fallbackEventSystemGo.SetActive(false);
                }

                if (_mouseOverrideApplied)
                {
                    if (_savedForsakenModule != null)
                    {
                        if (!_savedForsakenModule.allowMouseInput)
                            _savedForsakenModule.allowMouseInput = true;
                        return;
                    }
                    _mouseOverrideApplied = false;
                }

                BaseInputModule mod = es.currentInputModule;
                ForsakenStandaloneInputModule forsakenMod = mod != null ? mod.TryCast<ForsakenStandaloneInputModule>() : null;
                if (forsakenMod == null)
                    forsakenMod = es.GetComponent(Il2CppType.Of<ForsakenStandaloneInputModule>())?.TryCast<ForsakenStandaloneInputModule>();
                if (forsakenMod != null)
                {
                    _savedForsakenModule = forsakenMod;
                    _savedAllowMouse = forsakenMod.allowMouseInput;
                    if (!_savedAllowMouse)
                        forsakenMod.allowMouseInput = true;
                    _mouseOverrideApplied = true;
                }
            }
            catch { }
        }

        private static void RestoreEventSystemMouse()
        {
            try
            {
                if (_mouseOverrideApplied && _savedForsakenModule != null)
                {
                    _savedForsakenModule.allowMouseInput = _savedAllowMouse;
                }
            }
            catch { }
            _mouseOverrideApplied = false;
            _savedForsakenModule = null;
        }
    }
}
