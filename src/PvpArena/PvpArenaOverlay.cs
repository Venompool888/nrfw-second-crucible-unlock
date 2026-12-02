using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using UnityEngine;

namespace PvpArena
{
    public sealed partial class PvpArenaMod
    {
        // Ctrl+F10 IMGUI overlay (standalone fallback when ExcavationHub is not installed).
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private static readonly HotkeyChordDetector OverlayHotkey = new();
        private static bool _overlayVisible;
        private static int _activeTab; // 0 = [单人实装] Arena Master, 1 = [联机专属] Free Duel, 2 = [联机专属] Gallows FFA, 3 = [实验诊断] Local Arena
        private static Vector2 _overlayScroll = Vector2.zero;

        // Reflection-based CJK dynamic OS font fallback (zero TextRenderingModule compile ref).
        private static object _cjkFont;
        private static bool _cjkFontAttempted;
        private static PropertyInfo _skinFontProp;

        private static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        private static void EnsureStandaloneCjkFont()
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

        private static void PollOverlayHotkey()
        {
            bool fired = OverlayHotkey.Update(
                appFocused: Application.isFocused,
                ctrlDown: IsKeyDown(PvpArenaPolicy.VkControl),
                altDown: IsKeyDown(PvpArenaPolicy.VkMenuAlt),
                shiftDown: IsKeyDown(PvpArenaPolicy.VkShift),
                f10Down: IsKeyDown(PvpArenaPolicy.VkF10));

            if (fired)
            {
                _overlayVisible = !_overlayVisible;
                Write("[ui] overlay " + (_overlayVisible ? "OPENED" : "CLOSED") + " (Ctrl+F10)");
            }
        }

        private static void DrawOverlay()
        {
            if (!_overlayVisible) return;
            EnsureStandaloneCjkFont();

            float w = Math.Min(560f, Math.Max(340f, Screen.width - 48f));
            float h = Math.Min(620f, Math.Max(360f, Screen.height - 48f));
            const float x = 24f;
            const float y = 24f;

            var prevBg = GUI.backgroundColor;
            var prevContent = GUI.contentColor;

            try
            {
                GUI.backgroundColor = new Color(0.11f, 0.12f, 0.15f, 0.94f);
                GUI.contentColor = Color.white;
                GUI.Box(new Rect(x, y, w, h), "NRFW PvP & Arena Restoration  v" + PvpArenaPolicy.Version + "  [Ctrl+F10]");

                GUILayout.BeginArea(new Rect(x + 12f, y + 28f, w - 24f, h - 40f));
                DrawHubContentInternal(w - 24f, isEmbedded: false);
                GUILayout.EndArea();
            }
            finally
            {
                GUI.backgroundColor = prevBg;
                GUI.contentColor = prevContent;
            }
        }

        internal static void DrawHubContentInternal(float contentWidth, bool isEmbedded)
        {
            GUILayout.Label(
                "Hero=" + GetLocalHeroRef().Raw +
                " | Flags=0x" + ObservedGameFlags.ToString("X") +
                " | Duels=" + DuelActiveCount +
                " | LocalArenaIdx=" + LocalTestMatchIndex);

            GUILayout.BeginHorizontal();
            if (DrawTabButton("[单人实装] 大师护甲/NPC", _activeTab == 0)) _activeTab = 0;
            if (DrawTabButton("[联机专属] 自由决斗", _activeTab == 1)) _activeTab = 1;
            if (DrawTabButton("[联机专属] 绞刑架FFA", _activeTab == 2)) _activeTab = 2;
            if (DrawTabButton("[实验诊断] 本地竞技场", _activeTab == 3)) _activeTab = 3;
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            if (!isEmbedded)
                _overlayScroll = GUILayout.BeginScrollView(_overlayScroll, GUILayout.Height(400f));

            switch (_activeTab)
            {
                case 0:
                    DrawSoloArenaMasterTab();
                    break;
                case 1:
                    DrawDuelTab();
                    break;
                case 2:
                    DrawFfaTab();
                    break;
                default:
                    DrawLocalArenaDiagTab();
                    break;
            }

            if (!isEmbedded)
                GUILayout.EndScrollView();

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存配置 (MelonPreferences)"))
            {
                MelonPreferences.Save();
                Write("[ui] preferences saved");
            }
            if (!isEmbedded && GUILayout.Button("关闭面板 (Ctrl+F10)"))
            {
                _overlayVisible = false;
            }
            GUILayout.EndHorizontal();

            // Recent diagnostic logs tail
            string[] logs = SnapshotRecentLogs();
            if (logs.Length > 0)
            {
                GUILayout.Space(4f);
                GUILayout.Label("── 最近事件日志 ──");
                int start = Math.Max(0, logs.Length - 4);
                for (int i = start; i < logs.Length; i++)
                {
                    GUILayout.Label(logs[i]);
                }
            }
        }

        private static bool DrawTabButton(string label, bool selected)
        {
            var prev = GUI.backgroundColor;
            GUI.backgroundColor = selected ? new Color(0.28f, 0.52f, 0.78f, 1f) : new Color(0.20f, 0.22f, 0.26f, 1f);
            bool clicked = GUILayout.Button(label);
            GUI.backgroundColor = prev;
            return clicked;
        }

        private static void DrawSoloArenaMasterTab()
        {
            GUILayout.Label("[单人实装] 竞技场大师护甲上架与 NPC 召唤（单机可立即体验）");
            GUILayout.Label("未放出护甲：竞技场大师胸甲 + 腿甲（Set 1214747862514311865，真实原生 GUID，卸载安全）");
            GUILayout.Label("注意：埃莉诺仅向 L1 根货架表注入，已避免与 TownEconomy L4 继承链重复上架。");
            GUILayout.Space(4f);

            bool unlockArmor = GUILayout.Toggle(UnlockArenaMasterArmor, " 上架未放出竞技场大师护甲（胸甲 + 腿甲）");
            ArenaVendorTarget nextVendor = ArmorVendorTarget;
            GUILayout.BeginHorizontal();
            if (DrawTabButton("圣城护甲商 (Mira&Meri)", ArmorVendorTarget == ArenaVendorTarget.Armorer)) nextVendor = ArenaVendorTarget.Armorer;
            if (DrawTabButton("埃莉诺 (L1 根表)", ArmorVendorTarget == ArenaVendorTarget.Eleanor)) nextVendor = ArenaVendorTarget.Eleanor;
            if (DrawTabButton("两边都上架", ArmorVendorTarget == ArenaVendorTarget.Both)) nextVendor = ArenaVendorTarget.Both;
            GUILayout.EndHorizontal();

            if (unlockArmor != UnlockArenaMasterArmor || nextVendor != ArmorVendorTarget)
                UpdateArmorVendorSettings(unlockArmor, nextVendor, NpcSummonDistance);

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("立即刷新圣城商人货架"))
                RequestVendorRestock();
            if (GUILayout.Button("在前方召唤竞技场大师 NPC"))
                RequestSummonArenaMasterNpc();
            if (GUILayout.Button("清除大师 NPC"))
                RequestDespawnArenaMasterNpc();
            GUILayout.EndHorizontal();

            GUILayout.Label("状态: " + ArenaLastStatus + " | 已注入货架表=" + InjectedStockTableCount + " | MasterEntity=" + SpawnedArenaMasterEntityRaw);
        }

        private static void DrawDuelTab()
        {
            GUILayout.Label("[联机专属] 自由决斗参数覆写（需联机对手；单机无 AI 对手）");
            var cfg = DuelConfig;
            bool changed = false;

            bool over = GUILayout.Toggle(DuelOverrideEnabled, " 启用自由决斗运行期参数覆写 (4581900943963594870)");
            if (over != DuelOverrideEnabled)
            {
                DuelOverrideEnabled = over;
                if (PrefDuelOverrideEnabled != null) PrefDuelOverrideEnabled.Value = over;
            }

            GUILayout.BeginHorizontal();
            bool duelsEn = GUILayout.Toggle(cfg.DuelsEnabled, " DuelsEnabled");
            bool autoAcc = GUILayout.Toggle(cfg.AutoAcceptDuels, " AutoAcceptDuels");
            GUILayout.EndHorizontal();
            if (duelsEn != cfg.DuelsEnabled || autoAcc != cfg.AutoAcceptDuels) changed = true;

            float radius = DrawSliderRow("决斗半径 DuelRadius (m)", cfg.DuelRadius, PvpArenaPolicy.MinDuelRadius, PvpArenaPolicy.MaxDuelRadius, "0.0");
            float countdown = DrawSliderRow("倒计时 CountdownDuration (s)", cfg.CountdownDuration, PvpArenaPolicy.MinCountdownDuration, PvpArenaPolicy.MaxCountdownDuration, "0.0");
            float parryCd = DrawSliderRow("弹反冷却 DuelParryCooldown (s)", cfg.DuelParryCooldown, PvpArenaPolicy.MinDuelParryCooldown, PvpArenaPolicy.MaxDuelParryCooldown, "0.00");
            int focus = (int)Math.Round(DrawSliderRow("初始专注 StartingFocusValue (%)", cfg.StartingFocusValue, PvpArenaPolicy.MinStartingFocus, PvpArenaPolicy.MaxStartingFocus, "0"));

            if (Math.Abs(radius - cfg.DuelRadius) > 0.01f ||
                Math.Abs(countdown - cfg.CountdownDuration) > 0.01f ||
                Math.Abs(parryCd - cfg.DuelParryCooldown) > 0.01f ||
                focus != cfg.StartingFocusValue)
                changed = true;

            GUILayout.Label("决斗模式与平衡覆写 (DuelBalanceRuntimeAPI / DuelUIHUD):");
            DuelModePreset nextPreset = cfg.ModePreset;
            GUILayout.BeginHorizontal();
            if (DrawTabButton("Vanilla", cfg.ModePreset == DuelModePreset.Vanilla)) nextPreset = DuelModePreset.Vanilla;
            if (DrawTabButton("1v1 覆写", cfg.ModePreset == DuelModePreset.OneVOne)) nextPreset = DuelModePreset.OneVOne;
            if (DrawTabButton("2v2 覆写", cfg.ModePreset == DuelModePreset.TwoVTwo)) nextPreset = DuelModePreset.TwoVTwo;
            GUILayout.EndHorizontal();
            if (nextPreset != cfg.ModePreset) changed = true;

            float dmgScalar = DrawSliderRow("PvP 伤害倍率 PvpDamageScalar", cfg.PvpDamageScalar, PvpArenaPolicy.MinPvpDamageScalar, PvpArenaPolicy.MaxPvpDamageScalar, "0.00");
            if (Math.Abs(dmgScalar - cfg.PvpDamageScalar) > 0.01f) changed = true;

            if (changed)
                UpdateDuelConfig(new DuelConfigValues(duelsEn, autoAcc, radius, countdown, parryCd, focus, nextPreset, dmgScalar));

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("恢复原版决斗参数"))
                RequestDuelResetToVanilla();
            bool hudDiag = GUILayout.Toggle(_duelHudDiagnostics, " DuelUIHUD 诊断日志");
            if (hudDiag != _duelHudDiagnostics)
            {
                _duelHudDiagnostics = hudDiag;
                if (PrefDuelHudDiagnostics != null) PrefDuelHudDiagnostics.Value = hudDiag;
            }
            GUILayout.EndHorizontal();

            GUILayout.Label("HUD visible=" + DuelHudLastVisible + " | 2v2Layout=" + DuelHudLastTwoVTwo + " | Last=" + DuelLastEvent);
        }

        private static void DrawFfaTab()
        {
            GUILayout.Label("[联机专属] 圣城绞刑架自由混战区 (sacramentAGallowsFFAZoneStrategy: 3089636192571771173)");
            GUILayout.Label("默认保守关闭，不影响单机推图；仅作用于绞刑架 FFA 策略，关闭后自动还原原始 MoonGameFlags。");

            bool ffaOn = GUILayout.Toggle(FfaEnabled, " 开启 FFA 混战总开关（关闭即恢复原版标志位）");
            GUILayout.BeginHorizontal();
            bool pvpFlag = GUILayout.Toggle(FfaEnablePvpFlag, " MoonGameFlags.Pvp (1)");
            bool ffFlag = GUILayout.Toggle(FfaEnableFriendlyFireFlag, " FriendlyFire (4)");
            GUILayout.EndHorizontal();
            bool allowZone = GUILayout.Toggle(FfaAllowGallowsZone, " 允许绞刑架 FreeForAllPVPDirector 区域接入");

            if (ffaOn != FfaEnabled || pvpFlag != FfaEnablePvpFlag || ffFlag != FfaEnableFriendlyFireFlag || allowZone != FfaAllowGallowsZone)
                SetFfaSettings(ffaOn, pvpFlag, ffFlag, allowZone);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("手动接入本地角色 FFA"))
                RequestManualFfaEngage(true);
            if (GUILayout.Button("退出手动 FFA 并恢复"))
            {
                RequestManualFfaEngage(false);
                SetFfaSettings(false, pvpFlag, ffFlag, allowZone);
            }
            GUILayout.EndHorizontal();

            GUILayout.Label("状态: " + FfaLastStatus);
            GUILayout.Label(
                "当前 GameFlags=0x" + ObservedGameFlags.ToString("X") +
                " (Pvp=" + ((ObservedGameFlags & GameFlagToggleGuard.PvpBit) != 0) +
                ", FF=" + ((ObservedGameFlags & GameFlagToggleGuard.FriendlyFireBit) != 0) +
                ", ManualEngaged=" + FfaManualEngaged + ")");
        }

        private static void DrawLocalArenaDiagTab()
        {
            GUILayout.Label("[实验诊断] 回合制竞技场状态机本地验证（单人测试无匹配对手与独立竞技场场景）");
            var cfg = ArenaConfig;
            bool changed = false;

            GUILayout.BeginHorizontal();
            bool bypass = GUILayout.Toggle(cfg.BypassMatchmakingCheck, " BypassMatchmakingCheck");
            bool oneRematch = GUILayout.Toggle(cfg.OnlyRequireOneReadyRematch, " 单人可重开");
            GUILayout.EndHorizontal();
            if (bypass != cfg.BypassMatchmakingCheck || oneRematch != cfg.OnlyRequireOneReadyRematch) changed = true;

            float firstRound = DrawSliderRow("首回合倒计时 TimeToStartFirstRound (s)", cfg.TimeToStartFirstRound, PvpArenaPolicy.MinArenaFirstRoundSeconds, PvpArenaPolicy.MaxArenaFirstRoundSeconds, "0.0");
            float subRound = DrawSliderRow("后续回合 TimeToStartSubsequentRound (s)", cfg.TimeToStartSubsequentRound, PvpArenaPolicy.MinArenaTransitionSeconds, PvpArenaPolicy.MaxArenaTransitionSeconds, "0.0");
            int wins = (int)Math.Round(DrawSliderRow("获胜回合数 RoundWinsNeeded", cfg.RoundWinsNeeded, PvpArenaPolicy.MinRoundWinsNeeded, PvpArenaPolicy.MaxRoundWinsNeeded, "0"));
            int minP = (int)Math.Round(DrawSliderRow("最少人数 MinPlayers (1=单人测试)", cfg.MinPlayersRequired, PvpArenaPolicy.MinArenaPlayers, PvpArenaPolicy.MaxArenaPlayers, "0"));

            GUILayout.BeginHorizontal();
            bool tdm = GUILayout.Toggle(cfg.TeamDeathmatch, " 团队死斗 (TeamDeathmatch)");
            if (GUILayout.Button("恢复原版竞技场计时"))
                RequestArenaResetToVanilla();
            GUILayout.EndHorizontal();

            if (Math.Abs(firstRound - cfg.TimeToStartFirstRound) > 0.01f ||
                Math.Abs(subRound - cfg.TimeToStartSubsequentRound) > 0.01f ||
                wins != cfg.RoundWinsNeeded ||
                minP != cfg.MinPlayersRequired ||
                tdm != cfg.TeamDeathmatch)
                changed = true;

            if (changed)
            {
                UpdateArenaConfig(new ArenaConfigValues(
                    bypass, oneRematch, firstRound, subRound,
                    cfg.TimeToStartRestart, cfg.TimeToStartEnd, cfg.TimeToAutoLeave,
                    wins, minP, tdm));
            }

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("拉起本地测试竞技场回合"))
                RequestStartLocalArenaMatch();
            if (GUILayout.Button("中止测试回合"))
                RequestAbortLocalArenaMatch();
            GUILayout.EndHorizontal();

            GUILayout.Label("状态: " + ArenaLastStatus + " | LocalArenaIdx=" + LocalTestMatchIndex);
        }

        private static float DrawSliderRow(string label, float value, float min, float max, string fmt)
        {
            GUILayout.Label(label + ": " + value.ToString(fmt, CultureInfo.InvariantCulture));
            return GUILayout.HorizontalSlider(value, min, max);
        }
    }
}
