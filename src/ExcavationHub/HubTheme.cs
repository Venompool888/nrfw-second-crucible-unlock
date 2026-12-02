using System;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace ExcavationHub
{
    // "Cerim Archive" Dark Fantasy IMGUI theme.
    // 100% native Unity 6000 IMGUI safe:
    //   - ZERO calls to stripped GUIStyle setters (padding=, margin=, wordWrap=, fontStyle=, clipping=, fixedWidth/Height=)
    //   - Mutates style.padding/margin.left/right/top/bottom IN-PLACE
    //   - Uses richText=true + <b> instead of fontStyle
    //   - Loads dynamic Windows CJK OS font once via reflection into UnityEngine.Font (HideFlags.DontSave)
    internal static class HubTheme
    {
        private static readonly string[] CjkFontCandidates =
        {
            "Microsoft YaHei UI",
            "Microsoft YaHei",
            "SimHei",
            "Segoe UI",
        };

        private static bool _fontAttempted;
        private static UnityEngine.Object _cjkFontObj;
        private static MethodInfo _setSkinFont;
        private static MethodInfo _setStyleFont;
        private static MethodInfo _setStyleAlignment;
        private static Type _textAnchorType;
        private static GUISkin _lastStyledSkin;
        private static bool _stylesReady;

        // Mirrors UnityEngine.TextAnchor without requiring compile-time UnityEngine.TextRenderingModule.dll.
        private enum AlignKind
        {
            UpperLeft = 0,
            MiddleLeft = 3,
            MiddleCenter = 4,
        }

        // Cerim Archive palette colors
        internal static readonly Color ColObsidian = HexColor(0x12, 0x13, 0x18, 0.96f);
        internal static readonly Color ColChrome = HexColor(0x0D, 0x0E, 0x13, 0.98f);
        internal static readonly Color ColRail = HexColor(0x15, 0x17, 0x1F, 0.97f);
        internal static readonly Color ColCard = HexColor(0x1C, 0x1E, 0x26, 0.97f);
        internal static readonly Color ColCardActive = HexColor(0x27, 0x23, 0x1A, 0.98f);
        internal static readonly Color ColInsetEvidence = HexColor(0x13, 0x18, 0x1B, 0.98f);
        internal static readonly Color ColInsetLore = HexColor(0x1B, 0x16, 0x24, 0.98f);
        internal static readonly Color ColInsetWarning = HexColor(0x26, 0x1C, 0x12, 0.98f);
        internal static readonly Color ColGold = HexColor(0xD4, 0xA4, 0x4A, 1.00f);
        internal static readonly Color ColGoldDim = HexColor(0x7A, 0x5E, 0x2A, 0.85f);
        internal static readonly Color ColBorder = HexColor(0x2E, 0x31, 0x3D, 1.00f);
        internal static readonly Color ColParchment = HexColor(0xE8, 0xE4, 0xDC, 1.00f);
        internal static readonly Color ColMuted = HexColor(0xA6, 0xA1, 0x96, 1.00f);
        internal static readonly Color ColEmerald = HexColor(0x34, 0xD3, 0x99, 1.00f);
        internal static readonly Color ColAmber = HexColor(0xFB, 0xBF, 0x24, 1.00f);
        internal static readonly Color ColViolet = HexColor(0xA7, 0x8B, 0xFA, 1.00f);
        internal static readonly Color ColCrimson = HexColor(0xF8, 0x71, 0x71, 1.00f);

        // 1x1 cached solid textures (HideFlags.DontSave)
        internal static Texture2D TexObsidian;
        internal static Texture2D TexChrome;
        internal static Texture2D TexRail;
        internal static Texture2D TexCard;
        internal static Texture2D TexCardActive;
        internal static Texture2D TexEvidence;
        internal static Texture2D TexLore;
        internal static Texture2D TexWarning;
        internal static Texture2D TexBtn;
        internal static Texture2D TexBtnHover;
        internal static Texture2D TexBtnActive;
        internal static Texture2D TexBtnGold;
        internal static Texture2D TexBtnGoldHover;
        internal static Texture2D TexBtnDanger;
        internal static Texture2D TexBtnDangerHover;
        internal static Texture2D TexInput;
        internal static Texture2D TexGold;
        internal static Texture2D TexGoldDim;
        internal static Texture2D TexBorder;
        internal static Texture2D TexEmerald;
        internal static Texture2D TexAmber;
        internal static Texture2D TexViolet;
        internal static Texture2D TexCrimson;

        // Cached GUIStyles
        internal static GUIStyle StyleTitle;
        internal static GUIStyle StyleSectionHeader;
        internal static GUIStyle StyleBody;
        internal static GUIStyle StyleMuted;
        internal static GUIStyle StyleSmall;
        internal static GUIStyle StyleBadge;
        internal static GUIStyle StyleCard;
        internal static GUIStyle StyleCardActive;
        internal static GUIStyle StyleEvidenceBox;
        internal static GUIStyle StyleLoreBox;
        internal static GUIStyle StyleWarningBox;
        internal static GUIStyle StyleRailBtn;
        internal static GUIStyle StyleRailBtnActive;
        internal static GUIStyle StyleTabBtn;
        internal static GUIStyle StyleTabBtnActive;
        internal static GUIStyle StyleActionBtn;
        internal static GUIStyle StyleGoldBtn;
        internal static GUIStyle StyleDangerBtn;
        internal static GUIStyle StyleListCardBtn;
        internal static GUIStyle StyleListCardBtnActive;
        internal static GUIStyle StyleTextField;

        internal static bool HasCjkFont => _cjkFontObj != null;

        internal static void EnsureReady(Action<string> log)
        {
            if (!_fontAttempted)
            {
                _fontAttempted = true;
                LoadCjkFont(log);
            }

            GUISkin skin = GUI.skin;
            if (skin != null && !ReferenceEquals(skin, _lastStyledSkin))
            {
                ApplyFontToSkin(skin);
                _lastStyledSkin = skin;
            }

            if (_stylesReady && TexObsidian != null && TexGold != null)
                return;

            BuildTextures();
            BuildStyles(skin);
            _stylesReady = true;
        }

        internal static void ApplySkinForDockedContent()
        {
            GUISkin skin = GUI.skin;
            if (skin != null && _cjkFontObj != null && _setSkinFont != null)
            {
                try
                {
                    _setSkinFont.Invoke(skin, new object[] { _cjkFontObj });
                }
                catch { }
            }
        }

        internal static void DrawSolidRect(Rect rect, Texture2D tex)
        {
            if (tex != null) GUI.DrawTexture(rect, tex);
        }

        internal static void DrawBorder(Rect rect, float thickness, Texture2D tex)
        {
            if (tex == null || thickness <= 0f) return;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, thickness), tex);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), tex);
            GUI.DrawTexture(new Rect(rect.x, rect.y, thickness, rect.height), tex);
            GUI.DrawTexture(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), tex);
        }

        internal static void DrawHorizontalRule(float width, Texture2D tex, float height = 1f)
        {
            Rect r = GUILayoutUtility.GetRect(width, height, GUILayout.ExpandWidth(true));
            if (tex != null) GUI.DrawTexture(r, tex);
        }

        internal static string FormatBadgeRichText(string normalizedBadge)
        {
            string label = HubPolicy.BadgeDisplayZh(normalizedBadge);
            string color = normalizedBadge switch
            {
                HubPolicy.BadgeExp => "#FBBF24",
                HubPolicy.BadgeArchive => "#A78BFA",
                _ => "#34D399",
            };
            return "<color=" + color + "><b>[" + label + "]</b></color>";
        }

        private static void LoadCjkFont(Action<string> log)
        {
            try
            {
                _setSkinFont = typeof(GUISkin).GetMethod("set_font", BindingFlags.Public | BindingFlags.Instance);
                _setStyleFont = typeof(GUIStyle).GetMethod("set_font", BindingFlags.Public | BindingFlags.Instance);
                _setStyleAlignment = typeof(GUIStyle).GetMethod("set_alignment", BindingFlags.Public | BindingFlags.Instance);
                if (_setStyleAlignment != null)
                {
                    ParameterInfo[] ps = _setStyleAlignment.GetParameters();
                    if (ps.Length == 1) _textAnchorType = ps[0].ParameterType;
                }

                Type fontType = ResolveFontType();
                if (fontType == null)
                {
                    log?.Invoke("CJK font loader: UnityEngine.Font type not found; falling back to default skin font");
                    return;
                }

                object created = null;
                MethodInfo createArray = fontType.GetMethod(
                    "CreateDynamicFontFromOSFont",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(Il2CppStringArray), typeof(int) },
                    null);

                if (createArray != null)
                {
                    var il2Names = new Il2CppStringArray(CjkFontCandidates);
                    created = createArray.Invoke(null, new object[] { il2Names, 14 });
                }

                if (created == null)
                {
                    MethodInfo createSingle = fontType.GetMethod(
                        "CreateDynamicFontFromOSFont",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(string), typeof(int) },
                        null);
                    if (createSingle != null)
                    {
                        for (int i = 0; i < CjkFontCandidates.Length; i++)
                        {
                            created = createSingle.Invoke(null, new object[] { CjkFontCandidates[i], 14 });
                            if (created != null) break;
                        }
                    }
                }

                if (created is UnityEngine.Object fontObj && fontObj != null)
                {
                    fontObj.hideFlags = HideFlags.DontSave;
                    try { UnityEngine.Object.DontDestroyOnLoad(fontObj); } catch { }
                    _cjkFontObj = fontObj;
                    log?.Invoke("CJK dynamic OS font loaded (size=14, HideFlags.DontSave)");
                }
                else
                {
                    log?.Invoke("CJK font loader returned null; default IMGUI font remains active");
                }
            }
            catch (Exception ex)
            {
                log?.Invoke("CJK font loader failed safely: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static Type ResolveFontType()
        {
            Type t = Type.GetType("UnityEngine.Font, UnityEngine.TextRenderingModule");
            if (t != null) return t;

            Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < asms.Length; i++)
            {
                try
                {
                    string name = asms[i].GetName().Name ?? "";
                    if (!name.StartsWith("UnityEngine", StringComparison.Ordinal)) continue;
                    t = asms[i].GetType("UnityEngine.Font", throwOnError: false);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }

        private static void ApplyFontToSkin(GUISkin skin)
        {
            if (skin == null || _cjkFontObj == null) return;
            try
            {
                _setSkinFont?.Invoke(skin, new object[] { _cjkFontObj });
                ApplyFontToStyle(skin.label);
                ApplyFontToStyle(skin.button);
                ApplyFontToStyle(skin.box);
                ApplyFontToStyle(skin.textField);
                ApplyFontToStyle(skin.toggle);
                ApplyFontToStyle(skin.window);
            }
            catch { }
        }

        private static void ApplyFontToStyle(GUIStyle style)
        {
            if (style == null || _cjkFontObj == null || _setStyleFont == null) return;
            try
            {
                _setStyleFont.Invoke(style, new object[] { _cjkFontObj });
            }
            catch { }
        }

        private static void BuildTextures()
        {
            TexObsidian = MakeTex(ColObsidian);
            TexChrome = MakeTex(ColChrome);
            TexRail = MakeTex(ColRail);
            TexCard = MakeTex(ColCard);
            TexCardActive = MakeTex(ColCardActive);
            TexEvidence = MakeTex(ColInsetEvidence);
            TexLore = MakeTex(ColInsetLore);
            TexWarning = MakeTex(ColInsetWarning);

            TexBtn = MakeTex(HexColor(0x20, 0x23, 0x2D, 0.97f));
            TexBtnHover = MakeTex(HexColor(0x2C, 0x2B, 0x27, 0.98f));
            TexBtnActive = MakeTex(HexColor(0x38, 0x30, 0x1F, 0.98f));

            TexBtnGold = MakeTex(HexColor(0x47, 0x36, 0x18, 0.98f));
            TexBtnGoldHover = MakeTex(HexColor(0x5E, 0x47, 0x1F, 0.99f));

            TexBtnDanger = MakeTex(HexColor(0x44, 0x1D, 0x1D, 0.98f));
            TexBtnDangerHover = MakeTex(HexColor(0x5B, 0x26, 0x26, 0.99f));

            TexInput = MakeTex(HexColor(0x10, 0x12, 0x18, 0.98f));
            TexGold = MakeTex(ColGold);
            TexGoldDim = MakeTex(ColGoldDim);
            TexBorder = MakeTex(ColBorder);
            TexEmerald = MakeTex(ColEmerald);
            TexAmber = MakeTex(ColAmber);
            TexViolet = MakeTex(ColViolet);
            TexCrimson = MakeTex(ColCrimson);
        }

        private static void BuildStyles(GUISkin skin)
        {
            StyleTitle = NewLabelStyle(skin, 16, ColGold, AlignKind.MiddleLeft);
            StyleSectionHeader = NewLabelStyle(skin, 14, ColGold, AlignKind.MiddleLeft);
            StyleBody = NewLabelStyle(skin, 13, ColParchment, AlignKind.UpperLeft);
            StyleMuted = NewLabelStyle(skin, 12, ColMuted, AlignKind.UpperLeft);
            StyleSmall = NewLabelStyle(skin, 11, ColMuted, AlignKind.MiddleLeft);
            StyleBadge = NewLabelStyle(skin, 12, ColParchment, AlignKind.MiddleCenter);

            StyleCard = NewBoxStyle(skin, TexCard, 10, 10, 8, 8);
            StyleCardActive = NewBoxStyle(skin, TexCardActive, 10, 10, 8, 8);
            StyleEvidenceBox = NewBoxStyle(skin, TexEvidence, 10, 10, 8, 8);
            StyleLoreBox = NewBoxStyle(skin, TexLore, 10, 10, 8, 8);
            StyleWarningBox = NewBoxStyle(skin, TexWarning, 10, 10, 8, 8);

            StyleRailBtn = NewButtonStyle(skin, TexRail, TexBtnHover, TexBtnActive, ColParchment, 13, AlignKind.MiddleLeft, 12, 8, 8, 8);
            StyleRailBtnActive = NewButtonStyle(skin, TexCardActive, TexBtnActive, TexBtnActive, ColGold, 13, AlignKind.MiddleLeft, 12, 8, 8, 8);

            StyleTabBtn = NewButtonStyle(skin, TexBtn, TexBtnHover, TexBtnActive, ColParchment, 12, AlignKind.MiddleCenter, 10, 10, 5, 5);
            StyleTabBtnActive = NewButtonStyle(skin, TexBtnGold, TexBtnGoldHover, TexBtnGoldHover, ColParchment, 12, AlignKind.MiddleCenter, 10, 10, 5, 5);

            StyleActionBtn = NewButtonStyle(skin, TexBtn, TexBtnHover, TexBtnActive, ColParchment, 12, AlignKind.MiddleCenter, 10, 10, 5, 5);
            StyleGoldBtn = NewButtonStyle(skin, TexBtnGold, TexBtnGoldHover, TexBtnGoldHover, ColParchment, 12, AlignKind.MiddleCenter, 12, 12, 6, 6);
            StyleDangerBtn = NewButtonStyle(skin, TexBtnDanger, TexBtnDangerHover, TexBtnDangerHover, ColParchment, 12, AlignKind.MiddleCenter, 10, 10, 5, 5);

            StyleListCardBtn = NewButtonStyle(skin, TexCard, TexBtnHover, TexBtnActive, ColParchment, 12, AlignKind.UpperLeft, 10, 8, 6, 6);
            StyleListCardBtnActive = NewButtonStyle(skin, TexCardActive, TexCardActive, TexBtnActive, ColGold, 12, AlignKind.UpperLeft, 10, 8, 6, 6);

            StyleTextField = new GUIStyle(skin.textField);
            StyleTextField.fontSize = 13;
            ApplyAlignment(StyleTextField, AlignKind.MiddleLeft);
            StyleTextField.normal.background = TexInput;
            StyleTextField.normal.textColor = ColParchment;
            StyleTextField.focused.background = TexCardActive;
            StyleTextField.focused.textColor = ColParchment;
            StyleTextField.hover.background = TexInput;
            StyleTextField.hover.textColor = ColParchment;
            SetPaddingInPlace(StyleTextField, 8, 8, 4, 4);
            SetMarginInPlace(StyleTextField, 2, 2, 2, 2);
            ApplyFontToStyle(StyleTextField);
        }

        private static GUIStyle NewLabelStyle(GUISkin skin, int fontSize, Color textColor, AlignKind align)
        {
            var s = new GUIStyle(skin.label);
            s.fontSize = fontSize;
            s.richText = true;
            ApplyAlignment(s, align);
            s.normal.textColor = textColor;
            SetPaddingInPlace(s, 2, 2, 1, 1);
            SetMarginInPlace(s, 0, 0, 1, 1);
            ApplyFontToStyle(s);
            return s;
        }

        private static GUIStyle NewBoxStyle(GUISkin skin, Texture2D bg, int pl, int pr, int pt, int pb)
        {
            var s = new GUIStyle(skin.box);
            s.fontSize = 13;
            s.richText = true;
            ApplyAlignment(s, AlignKind.UpperLeft);
            s.normal.background = bg;
            s.normal.textColor = ColParchment;
            SetPaddingInPlace(s, pl, pr, pt, pb);
            SetMarginInPlace(s, 0, 0, 4, 4);
            ApplyFontToStyle(s);
            return s;
        }

        private static GUIStyle NewButtonStyle(
            GUISkin skin,
            Texture2D normalBg,
            Texture2D hoverBg,
            Texture2D activeBg,
            Color textColor,
            int fontSize,
            AlignKind align,
            int pl,
            int pr,
            int pt,
            int pb)
        {
            var s = new GUIStyle(skin.button);
            s.fontSize = fontSize;
            s.richText = true;
            ApplyAlignment(s, align);
            s.normal.background = normalBg;
            s.normal.textColor = textColor;
            s.hover.background = hoverBg;
            s.hover.textColor = ColParchment;
            s.active.background = activeBg;
            s.active.textColor = ColGold;
            SetPaddingInPlace(s, pl, pr, pt, pb);
            SetMarginInPlace(s, 2, 2, 2, 2);
            ApplyFontToStyle(s);
            return s;
        }

        private static void ApplyAlignment(GUIStyle style, AlignKind align)
        {
            if (style == null || _setStyleAlignment == null || _textAnchorType == null) return;
            try
            {
                _setStyleAlignment.Invoke(style, new object[] { Enum.ToObject(_textAnchorType, (int)align) });
            }
            catch { }
        }

        // CRITICAL: Never assign style.padding = new RectOffset(...); mutate in-place via native GetRectOffsetPtr!
        private static void SetPaddingInPlace(GUIStyle style, int left, int right, int top, int bottom)
        {
            RectOffset p = style.padding;
            if (p == null) return;
            p.left = left;
            p.right = right;
            p.top = top;
            p.bottom = bottom;
        }

        private static void SetMarginInPlace(GUIStyle style, int left, int right, int top, int bottom)
        {
            RectOffset m = style.margin;
            if (m == null) return;
            m.left = left;
            m.right = right;
            m.top = top;
            m.bottom = bottom;
        }

        private static Texture2D MakeTex(Color color)
        {
            var tex = new Texture2D(1, 1);
            tex.hideFlags = HideFlags.DontSave;
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }

        private static Color HexColor(byte r, byte g, byte b, float a) =>
            new Color(r / 255f, g / 255f, b / 255f, a);
    }
}
