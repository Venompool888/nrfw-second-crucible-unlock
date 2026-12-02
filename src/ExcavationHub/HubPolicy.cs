using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ExcavationHub
{
    public readonly struct HubHookSpec
    {
        public string Assembly { get; }
        public string Type { get; }
        public string Method { get; }
        public string Return { get; }
        public string[] Args { get; }
        public bool Static { get; }
        public string Kind { get; } // "prefix" or "postfix"
        public string CallbackName { get; }

        public HubHookSpec(
            string assembly,
            string type,
            string method,
            string ret,
            string[] args,
            bool isStatic,
            string kind,
            string callbackName)
        {
            Assembly = assembly;
            Type = type;
            Method = method;
            Return = ret;
            Args = args;
            Static = isStatic;
            Kind = kind;
            CallbackName = callbackName;
        }
    }

    public readonly struct HubCategoryDefinition
    {
        public string Id { get; }
        public string Title { get; }
        public string ShortHint { get; }

        public HubCategoryDefinition(string id, string title, string shortHint)
        {
            Id = id;
            Title = title;
            ShortHint = shortHint;
        }
    }

    public readonly struct HubRect
    {
        public float X { get; }
        public float Y { get; }
        public float Width { get; }
        public float Height { get; }

        public HubRect(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public bool Contains(float px, float py) =>
            px >= X && px <= X + Width && py >= Y && py <= Y + Height;
    }

    public readonly struct HubSettings
    {
        public bool Enabled { get; }
        public string HotkeyName { get; }
        public int HotkeyVk { get; }
        public bool HotkeyUsedFallback { get; }
        public bool WelcomeShown { get; }

        public HubSettings(bool enabled, string hotkeyName, int hotkeyVk, bool hotkeyUsedFallback, bool welcomeShown)
        {
            Enabled = enabled;
            HotkeyName = hotkeyName;
            HotkeyVk = hotkeyVk;
            HotkeyUsedFallback = hotkeyUsedFallback;
            WelcomeShown = welcomeShown;
        }
    }

    public readonly struct ShopDirectoryEntry
    {
        public string VendorName { get; }
        public string Location { get; }
        public string StockSummary { get; }
        public string SourceMods { get; }

        public ShopDirectoryEntry(string vendorName, string location, string stockSummary, string sourceMods)
        {
            VendorName = vendorName;
            Location = location;
            StockSummary = stockSummary;
            SourceMods = sourceMods;
        }
    }

    public readonly struct HotkeyReferenceEntry
    {
        public string KeyLabel { get; }
        public string FeatureName { get; }
        public string ModName { get; }
        public string Notes { get; }

        public HotkeyReferenceEntry(string keyLabel, string featureName, string modName, string notes)
        {
            KeyLabel = keyLabel;
            FeatureName = featureName;
            ModName = modName;
            Notes = notes;
        }
    }

    public readonly struct SaveSafetyNoticeEntry
    {
        public string ModName { get; }
        public string CustomGuidItems { get; }
        public string Advice { get; }

        public SaveSafetyNoticeEntry(string modName, string customGuidItems, string advice)
        {
            ModName = modName;
            CustomGuidItems = customGuidItems;
            Advice = advice;
        }
    }

    public static class HubPolicy
    {
        public const string Version = "0.1.0-combo.20261203-1";
        public const string CategoryId = "NRFWExcavationHub";
        public const string DefaultHotkeyName = "F2";
        public const int DefaultHotkeyVk = 0x71;
        public const int VkEscape = 0x1B;
        public const long HotkeyCooldownMs = 220L;
        public const float WelcomeAutoHideSeconds = 18.0f;

        public const string CatOverview = "overview";
        public const string CatClassesAllies = "classes_allies";
        public const string CatSandboxWorld = "sandbox_world";
        public const string CatCombatTrials = "combat_trials";
        public const string CatFarmingHousing = "farming_housing";
        public const string CatTownGear = "town_gear";
        public const string CatSurvival = "survival";
        public const string CatArchaeology = "archaeology";

        public const string BadgeLive = "LIVE";
        public const string BadgeExp = "EXP";
        public const string BadgeArchive = "ARCHIVE";

        public const string BuiltInCodexTabId = "__archaeology_codex__";

        public static readonly HubCategoryDefinition[] Categories =
        {
            new HubCategoryDefinition(CatOverview, "总览与指引", "模块状态、商人货架速查、存档安全与快捷键"),
            new HubCategoryDefinition(CatClassesAllies, "职业与随从", "20 职业特质系统、9 名战斗友军与宠物狗"),
            new HubCategoryDefinition(CatSandboxWorld, "沙盒与世界", "世界导演、自由录片、隐藏景点与越肩视角"),
            new HubCategoryDefinition(CatCombatTrials, "战斗与试炼", "Boss 重战、未放出悬赏、竞技场与试炼状态"),
            new HubCategoryDefinition(CatFarmingHousing, "农耕与家园", "圣礼城农田耕种闭环与家园舒适度透视"),
            new HubCategoryDefinition(CatTownGear, "城镇与装备", "T4 商人、复原戒指/附魔、武器/战盾/异域装备与潜行"),
            new HubCategoryDefinition(CatSurvival, "生存模式", "3 命硬核生存模式状态与下一会话开关"),
            new HubCategoryDefinition(CatArchaeology, "考古档案馆", "24 条 Public 22928553 考古残片与历史展示"),
        };

        private const string Q = "Il2CppQuantum.";
        private const string Forsaken = "Il2CppMoon.Forsaken.";
        private const string FrameType = Q + "Frame";

        public static readonly HubHookSpec[] Hooks =
        {
            new HubHookSpec(
                "Il2Cppmoon.quantum.forsaken",
                Q + "SystemSetup",
                "CreateSystems",
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>",
                new[] { Q + "RuntimeConfig", Q + "SimulationConfig" },
                isStatic: true,
                kind: "postfix",
                callbackName: "AfterCreateSystems"),

            new HubHookSpec(
                "Il2Cppmoon.quantum.forsaken",
                Q + "EndOfFrameSystem",
                "Update",
                "Void",
                new[] { FrameType },
                isStatic: false,
                kind: "postfix",
                callbackName: "AfterEndOfFrame"),

            new HubHookSpec(
                "Il2Cpp__forsaken",
                Forsaken + "QuantumLocalInputSource",
                "UpdateQuantumInput",
                "Void",
                new[] { FrameType },
                isStatic: false,
                kind: "prefix",
                callbackName: "BeforeUpdateQuantumInput"),

            new HubHookSpec("Il2Cpp__forsaken", Forsaken + "QuantumLocalInputSource", "Poll", Q + "Input",
                new[] { FrameType }, isStatic: false, kind: "postfix", callbackName: "AfterPoll"),

            new HubHookSpec(
                "Il2Cpp__forsaken",
                Forsaken + "PlayerControllerView",
                "ProcessIfEscapeMenuToggleIsRequested",
                "Void",
                Array.Empty<string>(),
                isStatic: false,
                kind: "prefix",
                callbackName: "BeforeProcessEscapeMenu"),

            new HubHookSpec(
                "Il2Cpp__forsaken",
                Forsaken + "PlayerControllerView",
                "ProcessIfMenuToggleIsRequested",
                "Void",
                Array.Empty<string>(),
                isStatic: false,
                kind: "prefix",
                callbackName: "BeforeBlockMenuShortcut"),

            new HubHookSpec(
                "Il2Cpp__forsaken",
                Forsaken + "PlayerControllerView",
                "ProcessIfPlayerWantsToOpenChat",
                "Void",
                Array.Empty<string>(),
                isStatic: false,
                kind: "prefix",
                callbackName: "BeforeBlockMenuShortcut"),

            new HubHookSpec(
                "Il2Cpp__forsaken",
                Forsaken + "PlayerControllerView",
                "ProcessIfPlayerWantsToOpenMap",
                "Void",
                new[] { FrameType, "System.Boolean" },
                isStatic: false,
                kind: "prefix",
                callbackName: "BeforeBlockMenuShortcut"),

            new HubHookSpec(
                "Il2Cpp__forsaken",
                Forsaken + "PlayerControllerView",
                "ProcessIfPlayerWantsToOpenInventoryScreen",
                "Void",
                Array.Empty<string>(),
                isStatic: false,
                kind: "prefix",
                callbackName: "BeforeBlockMenuShortcut"),

            new HubHookSpec(
                "Il2Cpp__forsaken",
                Forsaken + "PlayerControllerView",
                "ProcessIfPlayerWantsToOpenActivityScreen",
                "Void",
                Array.Empty<string>(),
                isStatic: false,
                kind: "prefix",
                callbackName: "BeforeBlockMenuShortcut"),

            new HubHookSpec(
                "Il2Cpp__forsaken",
                Forsaken + "PlayerControllerView",
                "ProcessIfPlayerWantsToOpenActivitiesHud",
                "Void",
                Array.Empty<string>(),
                isStatic: false,
                kind: "prefix",
                callbackName: "BeforeBlockMenuShortcut"),
        };

        public static readonly ShopDirectoryEntry[] ShopDirectory =
        {
            new ShopDirectoryEntry(
                "埃莉诺 (Eleanor)",
                "圣礼城 · 附魔工坊",
                "8 枚复原高阶原版戒指（死亡抗拒、真理、重生勋章等）、11 枚修复战盾符文、竞技场大师护甲（胸/腿）、部分未放出符文与异域饰品",
                "TownEconomy / Arsenal / PvpArena / Exotics"),
            new ShopDirectoryEntry(
                "菲尔莫尔 (Fillmore)",
                "圣礼城 · 铁匠铺",
                "6 把复原武器（双节棍 / 弩 / 太刀等）、异域兵器与复原武器/副手补货、铁匠铺 T4 货架扩展",
                "Weapons / Exotics / Arsenal / TownEconomy"),
            new ShopDirectoryEntry(
                "格林尼奇 (Grinnich)",
                "圣礼城 · 杂货商",
                "农耕工具（农锄 + 水壶）与全部 11 种原版种子、异域烟斗（4 支）、未放出消耗品/箭头与杂货补货",
                "Farming / Exotics / Arsenal / TownEconomy"),
            new ShopDirectoryEntry(
                "米拉与梅里 (Mira & Meri)",
                "圣礼城 · 防具店",
                "6 套未放出护甲（守誓者、炽天使、审判官、暗影骑士、利爪、塞利姆）与 T4 防具商店扩展",
                "Arsenal / TownEconomy"),
            new ShopDirectoryEntry(
                "圣礼城 10 商人 & 丹诺斯",
                "圣礼城全城",
                "全部 10 位商人解锁 Tier-4 升级档位，随机附魔池新增 17 条未引用原版词条",
                "TownEconomy"),
            new ShopDirectoryEntry(
                "塞利姆试炼祭坛 & 低语台",
                "试炼大厅 / 全图低语台",
                "第 1–5 试炼 + 隐藏 ArenaF1 + 隐藏回声、死灵起尸三符文、低语台 2–4 档祝福与图鉴物品页",
                "CrucibleUnlock / Necromancy / WorldExtras"),
        };

        public static readonly SaveSafetyNoticeEntry[] SaveSafetyNotices =
        {
            new SaveSafetyNoticeEntry(
                "NRFWWeapons (T-049)",
                "6 把自定义 GUID 武器（双节棍、弩、太刀等）",
                "卸载 NRFWWeapons 前请丢弃背包/箱内这 6 把武器，或提前备份角色存档。"),
            new SaveSafetyNoticeEntry(
                "NRFWExotics (T-059)",
                "4 支自定义 GUID 烟斗（Pipe 36）",
                "卸载 NRFWExotics 前请丢弃这 4 支自定义烟斗；其余修复的原版异域武器均使用原版 GUID。"),
            new SaveSafetyNoticeEntry(
                "NRFWFarming (T-052)",
                "农锄（FarmHoe）与水壶（WateringCan）",
                "卸载 NRFWFarming 前请丢弃这两件农具；11 种种子、收获作物与 F9 临时农田均安全无污染。"),
        };

        public static readonly HotkeyReferenceEntry[] HotkeyReferences =
        {
            new HotkeyReferenceEntry("F2", "考古挖掘总控台（本面板）", "NRFWExcavationHub", "打开时按 Esc 关闭；自动解锁鼠标并拦截游戏输入"),
            new HotkeyReferenceEntry("F7", "官方越肩第三人称视角", "NRFWThirdPerson", "纯 F7（不含 Ctrl/Alt/Shift），不与总控台冲突"),
            new HotkeyReferenceEntry("F8", "自由相机", "FreeCam（若已安装）", "独立镜头开关"),
            new HotkeyReferenceEntry("F11", "官方纯净拍照模式", "NRFWSandboxTools", "纯 F11 隐藏游戏 HUD，适合配合隐藏景点截图"),
            new HotkeyReferenceEntry("F6", "生存模式饥饿 HUD", "NRFWSurvival", "仅当生存模式已启用时生效，严格隔离修饰键"),
        };

        private static readonly Dictionary<string, (string CanonicalName, int VirtualKey)> NamedVirtualKeys =
            new Dictionary<string, (string, int)>(StringComparer.OrdinalIgnoreCase)
            {
                ["F1"] = ("F1", 0x70),
                ["F2"] = ("F2", 0x71),
                ["F3"] = ("F3", 0x72),
                ["F4"] = ("F4", 0x73),
                ["F5"] = ("F5", 0x74),
                ["F6"] = ("F6", 0x75),
                ["F7"] = ("F7", 0x76),
                ["F8"] = ("F8", 0x77),
                ["F9"] = ("F9", 0x78),
                ["F10"] = ("F10", 0x79),
                ["F11"] = ("F11", 0x7A),
                ["F12"] = ("F12", 0x7B),
                ["INSERT"] = ("Insert", 0x2D),
                ["HOME"] = ("Home", 0x24),
                ["END"] = ("End", 0x23),
                ["PAGEUP"] = ("PageUp", 0x21),
                ["PAGEDOWN"] = ("PageDown", 0x22),
                ["PAUSE"] = ("Pause", 0x13),
                ["BACKQUOTE"] = ("Backquote", 0xC0),
                ["TILDE"] = ("Backquote", 0xC0),
                ["OEM3"] = ("Backquote", 0xC0),
            };

        public static bool IsValidCategory(string categoryId)
        {
            if (string.IsNullOrWhiteSpace(categoryId)) return false;
            for (int i = 0; i < Categories.Length; i++)
            {
                if (string.Equals(Categories[i].Id, categoryId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        public static string NormalizeCategory(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return CatOverview;
            string trimmed = raw.Trim();
            for (int i = 0; i < Categories.Length; i++)
            {
                if (string.Equals(Categories[i].Id, trimmed, StringComparison.OrdinalIgnoreCase))
                    return Categories[i].Id;
            }
            return CatOverview;
        }

        public static string NormalizeBadge(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return BadgeLive;
            string upper = raw.Trim().ToUpperInvariant();
            if (upper == BadgeLive || upper == BadgeExp || upper == BadgeArchive)
                return upper;
            return BadgeLive;
        }

        public static string BadgeDisplayZh(string normalizedBadge) => normalizedBadge switch
        {
            BadgeExp => "实验",
            BadgeArchive => "考古",
            _ => "实装",
        };

        public static bool TryParseVirtualKey(string raw, out string canonicalName, out int virtualKey)
        {
            canonicalName = "";
            virtualKey = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string token = raw.Trim();
            if (NamedVirtualKeys.TryGetValue(token, out var named))
            {
                canonicalName = named.CanonicalName;
                virtualKey = named.VirtualKey;
                return true;
            }

            if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(token.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hexVk) &&
                hexVk >= 0x08 && hexVk <= 0xFE)
            {
                canonicalName = "0x" + hexVk.ToString("X2", CultureInfo.InvariantCulture);
                virtualKey = hexVk;
                return true;
            }

            return false;
        }

        public static HubSettings NormalizeSettings(bool enabled, string hotkeyRaw, bool welcomeShown)
        {
            bool fallback = false;
            if (!TryParseVirtualKey(hotkeyRaw, out string canonical, out int vk))
            {
                canonical = DefaultHotkeyName;
                vk = DefaultHotkeyVk;
                fallback = true;
            }
            return new HubSettings(enabled, canonical, vk, fallback, welcomeShown);
        }

        public static HubRect ComputeHubRect(int screenWidth, int screenHeight)
        {
            float sw = Math.Max(320f, screenWidth);
            float sh = Math.Max(240f, screenHeight);
            float w = Math.Min(980f, Math.Max(300f, sw - 40f));
            float h = Math.Min(660f, Math.Max(220f, sh - 40f));
            float x = MathF.Floor((sw - w) * 0.5f);
            float y = MathF.Floor((sh - h) * 0.5f);
            return new HubRect(x, y, w, h);
        }

        public static HubRect ComputeWelcomeToastRect(int screenWidth, int screenHeight)
        {
            float sw = Math.Max(320f, screenWidth);
            float sh = Math.Max(240f, screenHeight);
            float w = Math.Min(410f, Math.Max(280f, sw - 40f));
            float h = 112f;
            float x = Math.Max(20f, sw - w - 22f);
            float y = Math.Max(20f, sh - h - 24f);
            return new HubRect(x, y, w, h);
        }

        public static float ComputeLeftRailWidth(float hubWidth) =>
            hubWidth < 720f ? 148f : 178f;

        // Pure-managed CJK-aware text wrapper so Unity IMGUI never needs stripped GUIStyle.set_wordWrap!
        public static string WrapText(string text, float availablePixelWidth, int fontSize = 13)
        {
            if (string.IsNullOrEmpty(text)) return "";
            float halfCharPx = Math.Max(5.5f, fontSize * 0.54f);
            int maxUnits = Math.Max(16, (int)MathF.Floor(Math.Max(100f, availablePixelWidth) / halfCharPx));

            var sb = new StringBuilder(text.Length + 32);
            int lineUnits = 0;
            int i = 0;
            int len = text.Length;

            while (i < len)
            {
                char c = text[i];
                if (c == '\r')
                {
                    i++;
                    continue;
                }
                if (c == '\n')
                {
                    sb.Append('\n');
                    lineUnits = 0;
                    i++;
                    continue;
                }

                // Preserve Unity rich-text tags (<b>, </b>, <color=#...>, </color>) as zero visual width.
                if (c == '<')
                {
                    int close = text.IndexOf('>', i + 1);
                    if (close > i && close - i <= 24)
                    {
                        sb.Append(text, i, close - i + 1);
                        i = close + 1;
                        continue;
                    }
                }

                int unit = IsWideGlyph(c) ? 2 : 1;
                if (lineUnits > 0 && lineUnits + unit > maxUnits)
                {
                    sb.Append('\n');
                    lineUnits = 0;
                    if (c == ' ')
                    {
                        i++;
                        continue;
                    }
                }

                sb.Append(c);
                lineUnits += unit;
                i++;
            }

            return sb.ToString();
        }

        private static bool IsWideGlyph(char c) =>
            c >= 0x2E80 && c <= 0x9FFF ||
            c >= 0xF900 && c <= 0xFAFF ||
            c >= 0xFE30 && c <= 0xFE4F ||
            c >= 0xFF00 && c <= 0xFF60 ||
            c >= 0x3000 && c <= 0x303F;
    }

    public sealed class StrictHotkeyEdgeDetector
    {
        private readonly long _cooldownMs;
        private bool _wasDown;
        private long _lastTriggerTickMs = long.MinValue;

        public StrictHotkeyEdgeDetector(long cooldownMs)
        {
            _cooldownMs = cooldownMs < 0 ? 0 : cooldownMs;
        }

        public bool Update(bool keyDown, bool ctrlDown, bool altDown, bool shiftDown, bool isFocused, long nowTickMs)
        {
            if (!isFocused)
            {
                _wasDown = true; // rearm only after observing a release in the foreground
                return false;
            }

            bool strictDown = keyDown && !ctrlDown && !altDown && !shiftDown;
            bool risingEdge = strictDown && !_wasDown;
            _wasDown = keyDown;

            if (!risingEdge) return false;
            if (_lastTriggerTickMs != long.MinValue && nowTickMs - _lastTriggerTickMs < _cooldownMs)
                return false;

            _lastTriggerTickMs = nowTickMs;
            return true;
        }

        public void Reset()
        {
            _wasDown = false;
            _lastTriggerTickMs = long.MinValue;
        }
    }
}
