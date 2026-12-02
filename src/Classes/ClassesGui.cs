using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Classes
{
    public sealed partial class ClassesMod
    {
        private const int VkControl = 0x11;
        private const int VkMenu = 0x12;
        private const int VkShift = 0x10;
        private const int VkF6 = 0x75;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        private static ComboKeyState _hotkeyState;
        private static bool _panelOpen;
        private static bool _cursorSaved;
        private static bool _prevCursorVisible;
        private static CursorLockMode _prevCursorLock;
        private static int _uiPreviewClassId;
        private static string _uiToast = "按 Ctrl+F6 开关面板；修改即时生效且不改写原存档";
        private static Vector2 _classListScroll;

        // Cached IMGUI styles & 1x1 solid textures (zero unstripping-stub calls: never sets wordWrap or fontStyle).
        private static bool _stylesReady;
        private static Texture2D _texBg;
        private static Texture2D _texCard;
        private static Texture2D _texCardActive;
        private static Texture2D _texBtn;
        private static Texture2D _texBtnHover;
        private static Texture2D _texBtnAccent;
        private static GUIStyle _styleWindow;
        private static GUIStyle _styleCard;
        private static GUIStyle _styleCardActive;
        private static GUIStyle _styleHeader;
        private static GUIStyle _styleLabel;
        private static GUIStyle _styleMuted;
        private static GUIStyle _styleBtn;
        private static GUIStyle _styleBtnSelected;
        private static GUIStyle _styleBtnSmall;

        private static bool IsGameWindowFocused()
        {
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return false;
                GetWindowThreadProcessId(hwnd, out uint pid);
                return pid == (uint)Environment.ProcessId;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsKeyDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

        private static void PollHotkey()
        {
            bool focused = IsGameWindowFocused();
            bool ctrl = focused && IsKeyDown(VkControl);
            bool f6 = focused && IsKeyDown(VkF6);
            bool alt = focused && IsKeyDown(VkMenu);
            bool shift = focused && IsKeyDown(VkShift);

            if (_hotkeyState.Update(focused, ctrl, f6, alt, shift))
            {
                SetPanelOpen(!_panelOpen);
            }
        }

        private static void SetPanelOpen(bool open)
        {
            if (_panelOpen == open) return;
            _panelOpen = open;
            if (open)
            {
                try
                {
                    _prevCursorVisible = Cursor.visible;
                    _prevCursorLock = Cursor.lockState;
                    _cursorSaved = true;
                    Cursor.visible = true;
                    Cursor.lockState = CursorLockMode.None;
                }
                catch { }
            }
            else
            {
                RestoreCursorIfOpen();
            }
        }

        private static void RestoreCursorIfOpen()
        {
            if (!_cursorSaved) return;
            _cursorSaved = false;
            try
            {
                Cursor.visible = _prevCursorVisible;
                Cursor.lockState = _prevCursorLock;
            }
            catch { }
        }

        private static Texture2D MakeTex(float r, float g, float b, float a)
        {
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, new Color(r, g, b, a));
            tex.Apply();
            return tex;
        }

        private static object _cjkFont;
        private static bool _cjkFontAttempted;
        private static PropertyInfo _skinFontProp;
        private static PropertyInfo _styleFontProp;

        private static void EnsureCjkFont()
        {
            if (!_cjkFontAttempted)
            {
                _cjkFontAttempted = true;
                try
                {
                    var fontType = Type.GetType("UnityEngine.Font, UnityEngine.TextRenderingModule", false);
                    var createArr = fontType?.GetMethod(
                        "CreateDynamicFontFromOSFont",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(Il2CppStringArray), typeof(int) },
                        null);
                    if (createArr != null)
                    {
                        var names = new Il2CppStringArray(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Segoe UI" });
                        _cjkFont = createArr.Invoke(null, new object[] { names, 14 });
                        if (_cjkFont is UnityEngine.Object uo)
                            uo.hideFlags = HideFlags.DontSave;
                    }
                    _skinFontProp = typeof(GUISkin).GetProperty("font", BindingFlags.Public | BindingFlags.Instance);
                    _styleFontProp = typeof(GUIStyle).GetProperty("font", BindingFlags.Public | BindingFlags.Instance);
                }
                catch { }
            }

            if (_cjkFont != null && _skinFontProp != null && GUI.skin != null)
            {
                try
                {
                    if (!ReferenceEquals(_skinFontProp.GetValue(GUI.skin), _cjkFont))
                        _skinFontProp.SetValue(GUI.skin, _cjkFont);
                }
                catch { }
            }
        }

        private static void ApplyStyleFont(GUIStyle style)
        {
            if (style == null || _cjkFont == null || _styleFontProp == null) return;
            try { _styleFontProp.SetValue(style, _cjkFont); } catch { }
        }

        private static void SetPaddingInPlace(GUIStyle style, int left, int right, int top, int bottom)
        {
            // Mutate via native GetRectOffsetPtr (never call stripped GUIStyle.set_padding / AssignRectOffset).
            var pad = style?.padding;
            if (pad == null) return;
            pad.left = left;
            pad.right = right;
            pad.top = top;
            pad.bottom = bottom;
        }

        private static void EnsureStyles()
        {
            EnsureCjkFont();
            if (_stylesReady && _texBg != null) return;

            _texBg = MakeTex(0.08f, 0.08f, 0.10f, 0.95f);
            _texCard = MakeTex(0.13f, 0.13f, 0.16f, 0.96f);
            _texCardActive = MakeTex(0.20f, 0.17f, 0.11f, 0.98f);
            _texBtn = MakeTex(0.18f, 0.19f, 0.23f, 0.96f);
            _texBtnHover = MakeTex(0.27f, 0.25f, 0.20f, 0.98f);
            _texBtnAccent = MakeTex(0.42f, 0.31f, 0.13f, 0.98f);

            var skin = GUI.skin;
            _styleWindow = new GUIStyle(skin.box);
            _styleWindow.normal.background = _texBg;
            SetPaddingInPlace(_styleWindow, 8, 8, 8, 8);
            ApplyStyleFont(_styleWindow);

            _styleCard = new GUIStyle(skin.box);
            _styleCard.normal.background = _texCard;
            SetPaddingInPlace(_styleCard, 8, 8, 6, 6);
            ApplyStyleFont(_styleCard);

            _styleCardActive = new GUIStyle(skin.box);
            _styleCardActive.normal.background = _texCardActive;
            SetPaddingInPlace(_styleCardActive, 8, 8, 6, 6);
            ApplyStyleFont(_styleCardActive);

            _styleHeader = new GUIStyle(skin.label);
            _styleHeader.fontSize = 15;
            _styleHeader.richText = true;
            _styleHeader.normal.textColor = new Color(0.95f, 0.84f, 0.56f, 1f);
            ApplyStyleFont(_styleHeader);

            _styleLabel = new GUIStyle(skin.label);
            _styleLabel.fontSize = 13;
            _styleLabel.richText = true;
            _styleLabel.normal.textColor = new Color(0.92f, 0.92f, 0.92f, 1f);
            ApplyStyleFont(_styleLabel);

            _styleMuted = new GUIStyle(skin.label);
            _styleMuted.fontSize = 12;
            _styleMuted.richText = true;
            _styleMuted.normal.textColor = new Color(0.70f, 0.72f, 0.76f, 1f);
            ApplyStyleFont(_styleMuted);

            _styleBtn = new GUIStyle(skin.button);
            _styleBtn.fontSize = 12;
            _styleBtn.richText = true;
            SetPaddingInPlace(_styleBtn, 8, 8, 3, 3);
            _styleBtn.normal.background = _texBtn;
            _styleBtn.normal.textColor = new Color(0.90f, 0.90f, 0.92f, 1f);
            _styleBtn.hover.background = _texBtnHover;
            _styleBtn.hover.textColor = new Color(1f, 0.95f, 0.78f, 1f);
            _styleBtn.active.background = _texBtnAccent;
            _styleBtn.active.textColor = Color.white;
            ApplyStyleFont(_styleBtn);

            _styleBtnSelected = new GUIStyle(_styleBtn);
            _styleBtnSelected.normal.background = _texBtnAccent;
            _styleBtnSelected.normal.textColor = new Color(1f, 0.96f, 0.82f, 1f);
            _styleBtnSelected.hover.background = _texBtnAccent;
            ApplyStyleFont(_styleBtnSelected);

            _styleBtnSmall = new GUIStyle(_styleBtn);
            SetPaddingInPlace(_styleBtnSmall, 4, 4, 2, 2);
            ApplyStyleFont(_styleBtnSmall);

            _stylesReady = true;
        }

        internal static string GetHubStatusSummary()
        {
            if (!_enabled) return "未启用";
            var snap = _activeSnapshot;
            int level = Volatile.Read(ref _heroLevel);
            int avail = ClassesPolicy.AvailablePointsForLevel(level);
            int spent = ClassesPolicy.SpentPoints(snap.TraitRanks);
            string cls = snap.ClassEnumId > 0 ? snap.ClassNameZh : "未选择职业";
            return cls + " | Lv." + level + " | 点数 " + Math.Max(0, avail - spent) + "/" + avail;
        }

        internal static void DrawHubContentInternal(float contentWidth)
        {
            if (!_enabled)
            {
                GUILayout.Label("NRFWClasses 未启用（请检查版本门控日志）。");
                return;
            }

            EnsureStyles();
            int level = Volatile.Read(ref _heroLevel);
            int availablePts = ClassesPolicy.AvailablePointsForLevel(level);
            int offlineState = Volatile.Read(ref _offlineState);
            var profile = CurrentProfile();
            var snapshot = _activeSnapshot;
            int spentPts = ClassesPolicy.SpentPoints(snapshot.TraitRanks);
            int remainingPts = Math.Max(0, availablePts - spentPts);

            string modeTag = offlineState switch
            {
                1 => "<color=#6EE7B7>单机已生效</color>",
                2 => "<color=#FCA5A5>联机保护·已暂停</color>",
                _ => "<color=#FCD34D>等待进入世界</color>"
            };

            GUILayout.BeginHorizontal();
            GUILayout.Label(
                "<b>20 官方职业与 60 特质</b>  |  " + modeTag + "  |  Lv." + level + "  剩余点数 <b>" + remainingPts + "/" + availablePts + "</b>",
                _styleLabel);
            if (GUILayout.Button("洗点 Respec", _styleBtnSmall, GUILayout.Width(86f)))
                ApplyRespec();
            if (snapshot.ClassEnumId > 0 && GUILayout.Button("取消职业加成", _styleBtnSmall, GUILayout.Width(96f)))
                ApplyClassSelection(0);
            GUILayout.EndHorizontal();

            string activeLabel = snapshot.ClassEnumId > 0
                ? "当前职业: <color=#FDE68A><b>" + snapshot.ClassNameZh + "</b> (" + snapshot.ClassNameEn + " #" + snapshot.ClassEnumId + ")</color>"
                : "当前职业: <color=#9CA3AF>未选择（从左侧点击任意职业立即启用）</color>";
            GUILayout.Label(activeLabel + "  <color=#9CA3AF>每3级+1特质点(上限10，不改写原存档)</color>", _styleMuted);

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();

            // Left: 20 classes scrollable column
            GUILayout.BeginVertical(GUILayout.Width(210f));
            _classListScroll = GUILayout.BeginScrollView(_classListScroll, GUILayout.Height(390f));
            for (int i = 0; i < ClassesCatalog.All.Length; ++i)
            {
                var c = ClassesCatalog.All[i];
                bool isEquipped = profile.SelectedClassId == c.EnumId;
                bool isPreview = _uiPreviewClassId == c.EnumId;
                string prefix = isEquipped ? "★ " : (isPreview ? "▸ " : "  ");
                string text = prefix + c.NameZh + " <color=#9CA3AF>" + c.NameEn + "</color>";
                var style = (isEquipped || isPreview) ? _styleBtnSelected : _styleBtn;
                if (GUILayout.Button(text, style, GUILayout.Height(24f)))
                {
                    _uiPreviewClassId = c.EnumId;
                    if (profile.SelectedClassId != c.EnumId)
                        ApplyClassSelection(c.EnumId);
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Right: Selected class overview + 3 trait cards + aggregated active stats
            GUILayout.BeginVertical();
            if (!ClassesCatalog.TryGetClass(_uiPreviewClassId, out var previewDef))
                previewDef = ClassesCatalog.All[0];

            bool viewingActive = profile.SelectedClassId == previewDef.EnumId;
            int[] shownRanks = viewingActive
                ? snapshot.TraitRanks
                : ClassesPolicy.NormalizeRanks(
                    profile.SavedBuilds.TryGetValue(previewDef.EnumId.ToString(CultureInfo.InvariantCulture), out var sb) ? sb : null,
                    availablePts);

            GUILayout.BeginVertical(viewingActive ? _styleCardActive : _styleCard);
            GUILayout.BeginHorizontal();
            GUILayout.Label(
                "<b>" + previewDef.NameZh + "</b> <color=#D1D5DB>" + previewDef.NameEn + " (#" + previewDef.EnumId + ")</color>",
                _styleHeader);
            if (!viewingActive && GUILayout.Button("启用此职业", _styleBtnSelected, GUILayout.Width(96f)))
                ApplyClassSelection(previewDef.EnumId);
            GUILayout.EndHorizontal();
            GUILayout.Label("<color=#CBD5E1>" + previewDef.RoleZh + "</color>", _styleMuted);
            GUILayout.Label(
                "<color=#FCD34D>固有精通：</color>" + previewDef.InnateEffect.LabelZh + " " +
                ClassesPolicy.FormatStatDelta(previewDef.InnateEffect.StatType, previewDef.InnateEffect.ModificationType, previewDef.InnateEffect.PerRankValue),
                _styleLabel);
            GUILayout.EndVertical();

            GUILayout.Space(4f);
            for (int slot = 0; slot < ClassesPolicy.TraitSlotCount; ++slot)
            {
                var trait = previewDef.Traits[slot];
                int rank = shownRanks[slot];
                GUILayout.BeginVertical(rank > 0 ? _styleCardActive : _styleCard);
                GUILayout.BeginHorizontal();
                GUILayout.Label(
                    "<color=#FDE68A><b>[" + (slot + 1) + "阶] " + trait.NameZh + "</b></color> <color=#9CA3AF>" +
                    trait.NameEn + "</color>  " + BuildRankPips(rank, trait.MaxRank) + " (" + rank + "/" + trait.MaxRank + ")",
                    _styleLabel);
                if (viewingActive)
                {
                    if (GUILayout.Button("-", _styleBtnSmall, GUILayout.Width(32f)))
                        ApplyTraitAdjustment(slot, -1);
                    if (GUILayout.Button("+", _styleBtnSmall, GUILayout.Width(32f)))
                        ApplyTraitAdjustment(slot, +1);
                }
                GUILayout.EndHorizontal();
                GUILayout.Label("<color=#CBD5E1>" + trait.SummaryZh + "</color>", _styleMuted);
                GUILayout.Label(FormatTraitEffectsLine(trait, rank), _styleLabel);
                GUILayout.EndVertical();
                GUILayout.Space(3f);
            }

            GUILayout.BeginVertical(_styleCard);
            GUILayout.Label(
                "<color=#93C5FD><b>当前生效总加成（实写项=" + Volatile.Read(ref _appliedStatsCount) + "）</b></color>",
                _styleMuted);
            GUILayout.Label(FormatActiveSummary(snapshot), _styleLabel);
            GUILayout.EndVertical();

            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            GUILayout.Label("<color=#9CA3AF>" + _uiToast + "</color>", _styleMuted);
        }

        private static void DrawClassesGui()
        {
            if (!_panelOpen) return;
            EnsureStyles();

            const float w = 780f;
            const float h = 520f;
            float x = Math.Max(12f, (Screen.width - w) * 0.5f);
            float y = Math.Max(12f, (Screen.height - h) * 0.5f);

            GUI.Box(new Rect(x, y, w, h), "", _styleWindow);

            int level = Volatile.Read(ref _heroLevel);
            int availablePts = ClassesPolicy.AvailablePointsForLevel(level);
            int offlineState = Volatile.Read(ref _offlineState);
            var profile = CurrentProfile();
            var snapshot = _activeSnapshot;
            int spentPts = ClassesPolicy.SpentPoints(snapshot.TraitRanks);
            int remainingPts = Math.Max(0, availablePts - spentPts);

            // Header bar
            GUI.Label(new Rect(x + 14f, y + 10f, 360f, 26f),
                "<b>职业与特质系统</b>  <color=#9CA3AF>NRFWClasses " + ClassesPolicy.Version + "</color>",
                _styleHeader);

            string modeTag = offlineState switch
            {
                1 => "<color=#6EE7B7>单机已生效</color>",
                2 => "<color=#FCA5A5>联机保护·已暂停</color>",
                _ => "<color=#FCD34D>等待进入世界</color>"
            };
            GUI.Label(new Rect(x + 380f, y + 10f, 220f, 26f),
                modeTag + "  |  Lv." + level + "  点数 <b>" + remainingPts + "/" + availablePts + "</b>",
                _styleLabel);

            if (GUI.Button(new Rect(x + w - 166f, y + 10f, 76f, 24f), "洗点 Respec", _styleBtnSmall))
                ApplyRespec();
            if (GUI.Button(new Rect(x + w - 84f, y + 10f, 70f, 24f), "关闭 ×", _styleBtnSmall))
                SetPanelOpen(false);

            // Status sub-bar
            string activeLabel = snapshot.ClassEnumId > 0
                ? "当前职业: <color=#FDE68A><b>" + snapshot.ClassNameZh + "</b> (" + snapshot.ClassNameEn + " #" + snapshot.ClassEnumId + ")</color>"
                : "当前职业: <color=#9CA3AF>未选择</color>";
            GUI.Label(new Rect(x + 14f, y + 38f, 480f, 20f),
                activeLabel + "   <color=#9CA3AF>槽位:" + _loadedProfileKey + " | 每3级+1点(上限10)</color>",
                _styleMuted);

            if (snapshot.ClassEnumId > 0)
            {
                if (GUI.Button(new Rect(x + w - 166f, y + 36f, 152f, 22f), "取消职业加成", _styleBtnSmall))
                    ApplyClassSelection(0);
            }

            // Left column: 20 curated official classes list
            float listX = x + 14f;
            float listY = y + 64f;
            float listW = 228f;
            float listH = h - 102f;
            GUI.Box(new Rect(listX, listY, listW, listH), "", _styleCard);

            float rowH = 26f;
            float contentH = ClassesCatalog.All.Length * (rowH + 3f) + 6f;
            _classListScroll = GUI.BeginScrollView(
                new Rect(listX + 4f, listY + 4f, listW - 8f, listH - 8f),
                _classListScroll,
                new Rect(0f, 0f, listW - 26f, contentH));

            for (int i = 0; i < ClassesCatalog.All.Length; ++i)
            {
                var c = ClassesCatalog.All[i];
                bool isEquipped = profile.SelectedClassId == c.EnumId;
                bool isPreview = _uiPreviewClassId == c.EnumId;
                string prefix = isEquipped ? "★ " : (isPreview ? "▸ " : "  ");
                string text = prefix + c.NameZh + " <color=#9CA3AF>" + c.NameEn + "</color>";
                var style = (isEquipped || isPreview) ? _styleBtnSelected : _styleBtn;

                if (GUI.Button(new Rect(2f, 3f + i * (rowH + 3f), listW - 30f, rowH), text, style))
                {
                    _uiPreviewClassId = c.EnumId;
                    if (profile.SelectedClassId != c.EnumId)
                        ApplyClassSelection(c.EnumId);
                }
            }
            GUI.EndScrollView();

            // Right column: Selected class details + 3 trait cards + aggregated active stats
            float rightX = listX + listW + 12f;
            float rightW = w - (rightX - x) - 14f;
            if (!ClassesCatalog.TryGetClass(_uiPreviewClassId, out var previewDef))
                previewDef = ClassesCatalog.All[0];

            bool viewingActive = profile.SelectedClassId == previewDef.EnumId;
            int[] shownRanks = viewingActive
                ? snapshot.TraitRanks
                : ClassesPolicy.NormalizeRanks(
                    profile.SavedBuilds.TryGetValue(previewDef.EnumId.ToString(CultureInfo.InvariantCulture), out var sb) ? sb : null,
                    availablePts);

            // Class overview card
            float topY = listY;
            GUI.Box(new Rect(rightX, topY, rightW, 74f), "", viewingActive ? _styleCardActive : _styleCard);
            GUI.Label(new Rect(rightX + 10f, topY + 6f, rightW - 140f, 22f),
                "<b>" + previewDef.NameZh + "</b>  <color=#D1D5DB>" + previewDef.NameEn + " (CharacterClass=" + previewDef.EnumId + ")</color>",
                _styleHeader);
            GUI.Label(new Rect(rightX + 10f, topY + 28f, rightW - 20f, 20f),
                "<color=#CBD5E1>" + previewDef.RoleZh + "</color>", _styleMuted);
            GUI.Label(new Rect(rightX + 10f, topY + 48f, rightW - 20f, 20f),
                "<color=#FCD34D>职业固有精通：</color>" + previewDef.InnateEffect.LabelZh + " " +
                ClassesPolicy.FormatStatDelta(previewDef.InnateEffect.StatType, previewDef.InnateEffect.ModificationType, previewDef.InnateEffect.PerRankValue),
                _styleLabel);

            if (!viewingActive)
            {
                if (GUI.Button(new Rect(rightX + rightW - 118f, topY + 8f, 108f, 24f), "启用此职业", _styleBtnSelected))
                    ApplyClassSelection(previewDef.EnumId);
            }

            // 3 Trait cards
            float cardY = topY + 82f;
            float cardH = 82f;
            for (int slot = 0; slot < ClassesPolicy.TraitSlotCount; ++slot)
            {
                var trait = previewDef.Traits[slot];
                int rank = shownRanks[slot];
                GUI.Box(new Rect(rightX, cardY, rightW, cardH), "", rank > 0 ? _styleCardActive : _styleCard);

                string pips = BuildRankPips(rank, trait.MaxRank);
                GUI.Label(new Rect(rightX + 10f, cardY + 6f, rightW - 140f, 22f),
                    "<color=#FDE68A><b>[" + (slot + 1) + "阶] " + trait.NameZh + "</b></color> <color=#9CA3AF>" +
                    trait.NameEn + "</color>  " + pips + " (" + rank + "/" + trait.MaxRank + ")",
                    _styleLabel);

                if (viewingActive)
                {
                    if (GUI.Button(new Rect(rightX + rightW - 94f, cardY + 6f, 38f, 24f), "－", _styleBtnSmall))
                        ApplyTraitAdjustment(slot, -1);
                    if (GUI.Button(new Rect(rightX + rightW - 50f, cardY + 6f, 38f, 24f), "＋", _styleBtnSmall))
                        ApplyTraitAdjustment(slot, +1);
                }

                GUI.Label(new Rect(rightX + 10f, cardY + 30f, rightW - 20f, 20f),
                    "<color=#CBD5E1>" + trait.SummaryZh + "</color>", _styleMuted);
                GUI.Label(new Rect(rightX + 10f, cardY + 52f, rightW - 20f, 22f),
                    FormatTraitEffectsLine(trait, rank), _styleLabel);

                cardY += cardH + 6f;
            }

            // Active aggregated stats summary card
            float summaryY = cardY + 2f;
            float summaryH = listY + listH - summaryY;
            GUI.Box(new Rect(rightX, summaryY, rightW, summaryH), "", _styleCard);
            GUI.Label(new Rect(rightX + 10f, summaryY + 5f, rightW - 20f, 20f),
                "<color=#93C5FD><b>当前生效总加成（已平衡钳位，实写项=" + Volatile.Read(ref _appliedStatsCount) + "）</b></color>",
                _styleMuted);
            GUI.Label(new Rect(rightX + 10f, summaryY + 25f, rightW - 20f, Math.Max(22f, summaryH - 30f)),
                FormatActiveSummary(snapshot), _styleLabel);

            // Footer toast
            GUI.Label(new Rect(x + 14f, y + h - 28f, w - 28f, 20f),
                "<color=#9CA3AF>" + _uiToast + "</color>", _styleMuted);
        }

        private static string BuildRankPips(int rank, int maxRank)
        {
            var sb = new StringBuilder(maxRank * 2);
            for (int i = 0; i < maxRank; ++i)
                sb.Append(i < rank ? "■" : "□");
            return "<color=#FBBF24>" + sb + "</color>";
        }

        private static string FormatTraitEffectsLine(TraitDefinition trait, int rank)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < trait.Effects.Length; ++i)
            {
                if (i > 0) sb.Append("   |   ");
                var eff = trait.Effects[i];
                string per = ClassesPolicy.FormatStatDelta(eff.StatType, eff.ModificationType, eff.PerRankValue);
                string cur = ClassesPolicy.FormatStatDelta(eff.StatType, eff.ModificationType, eff.PerRankValue * rank);
                sb.Append(eff.LabelZh).Append(" 每级 ").Append(per);
                if (rank > 0) sb.Append(" <color=#6EE7B7>(当前 ").Append(cur).Append(")</color>");
            }
            return sb.ToString();
        }

        private static string FormatActiveSummary(ActiveBuildSnapshot snapshot)
        {
            if (snapshot == null || !snapshot.HasActiveEffects)
                return "<color=#9CA3AF>当前无生效职业属性加成</color>";

            var sb = new StringBuilder();
            for (int i = 0; i < snapshot.Effects.Length; ++i)
            {
                if (i > 0) sb.Append(i % 4 == 0 ? "\n" : "   ·   ");
                var eff = snapshot.Effects[i];
                sb.Append(eff.LabelZh).Append(" <color=#6EE7B7>")
                  .Append(ClassesPolicy.FormatStatDelta(eff.StatType, eff.ModificationType, eff.Value))
                  .Append("</color>");
            }
            return sb.ToString();
        }
    }
}
