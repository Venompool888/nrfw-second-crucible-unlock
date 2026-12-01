using System;
using System.Globalization;
using System.Runtime.InteropServices;
using MelonLoader;
using UnityEngine;

namespace PvpArena
{
    public sealed partial class PvpArenaMod
    {
        // Ctrl+F10 IMGUI overlay (zero conflict with F6/F7/F8/F9/bare F10).
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private static readonly HotkeyChordDetector OverlayHotkey = new();
        private static bool _overlayVisible;
        private static int _activeTab; // 0 = Module A (Duel), 1 = Module B (FFA), 2 = Module C (Arena & Master)

        private static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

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

            const float w = 520f;
            const float h = 600f;
            const float x = 24f;
            const float y = 24f;

            var prevBg = GUI.backgroundColor;
            var prevContent = GUI.contentColor;

            try
            {
                GUI.backgroundColor = new Color(0.11f, 0.12f, 0.15f, 0.94f);
                GUI.contentColor = Color.white;
                GUI.Box(new Rect(x, y, w, h), "NRFW PvP & Arena Restoration  v" + PvpArenaPolicy.Version + "  [Ctrl+F10]");

                float cy = y + 28f;
                float pad = x + 12f;
                float innerW = w - 24f;

                // Status bar
                GUI.Label(new Rect(pad, cy, innerW, 20f),
                    "Hero=" + GetLocalHeroRef().Raw +
                    " | Flags=0x" + ObservedGameFlags.ToString("X") +
                    " | Duels=" + DuelActiveCount +
                    " | LocalArenaIdx=" + LocalTestMatchIndex);
                cy += 24f;

                // Tab bar
                float tabW = (innerW - 12f) / 3f;
                if (DrawTabButton(new Rect(pad, cy, tabW, 26f), "[A] 自由决斗", _activeTab == 0)) _activeTab = 0;
                if (DrawTabButton(new Rect(pad + tabW + 6f, cy, tabW, 26f), "[B] 绞刑架 FFA", _activeTab == 1)) _activeTab = 1;
                if (DrawTabButton(new Rect(pad + (tabW + 6f) * 2f, cy, tabW, 26f), "[C] 竞技场与大师", _activeTab == 2)) _activeTab = 2;
                cy += 34f;

                if (_activeTab == 0)
                    cy = DrawDuelTab(pad, cy, innerW);
                else if (_activeTab == 1)
                    cy = DrawFfaTab(pad, cy, innerW);
                else
                    cy = DrawArenaTab(pad, cy, innerW);

                // Footer action buttons
                float footerY = y + h - 134f;
                float halfW = (innerW - 8f) * 0.5f;
                if (GUI.Button(new Rect(pad, footerY, halfW, 24f), "保存配置 (MelonPreferences)"))
                {
                    MelonPreferences.Save();
                    Write("[ui] preferences saved");
                }
                if (GUI.Button(new Rect(pad + halfW + 8f, footerY, halfW, 24f), "关闭面板 (Ctrl+F10)"))
                {
                    _overlayVisible = false;
                }

                // Recent diagnostic logs tail
                float logY = footerY + 30f;
                GUI.Box(new Rect(pad, logY, innerW, 96f), "");
                string[] logs = SnapshotRecentLogs();
                int start = Math.Max(0, logs.Length - 5);
                for (int i = start; i < logs.Length; i++)
                {
                    GUI.Label(new Rect(pad + 6f, logY + 4f + (i - start) * 18f, innerW - 12f, 18f), logs[i]);
                }
            }
            finally
            {
                GUI.backgroundColor = prevBg;
                GUI.contentColor = prevContent;
            }
        }

        private static bool DrawTabButton(Rect rect, string label, bool selected)
        {
            var prev = GUI.backgroundColor;
            GUI.backgroundColor = selected ? new Color(0.28f, 0.52f, 0.78f, 1f) : new Color(0.20f, 0.22f, 0.26f, 1f);
            bool clicked = GUI.Button(rect, label);
            GUI.backgroundColor = prev;
            return clicked;
        }

        private static float DrawDuelTab(float x, float y, float w)
        {
            var cfg = DuelConfig;
            bool changed = false;

            bool over = GUI.Toggle(new Rect(x, y, w, 22f), DuelOverrideEnabled, " 启用自由决斗运行期参数覆写 (4581900943963594870)");
            if (over != DuelOverrideEnabled)
            {
                DuelOverrideEnabled = over;
                if (PrefDuelOverrideEnabled != null) PrefDuelOverrideEnabled.Value = over;
            }
            y += 24f;

            bool duelsEn = GUI.Toggle(new Rect(x, y, w * 0.48f, 22f), cfg.DuelsEnabled, " DuelsEnabled");
            bool autoAcc = GUI.Toggle(new Rect(x + w * 0.5f, y, w * 0.5f, 22f), cfg.AutoAcceptDuels, " AutoAcceptDuels");
            if (duelsEn != cfg.DuelsEnabled || autoAcc != cfg.AutoAcceptDuels) changed = true;
            y += 26f;

            float radius = DrawSliderRow(x, ref y, w, "决斗半径 DuelRadius (m)", cfg.DuelRadius, PvpArenaPolicy.MinDuelRadius, PvpArenaPolicy.MaxDuelRadius, "0.0");
            float countdown = DrawSliderRow(x, ref y, w, "倒计时 CountdownDuration (s)", cfg.CountdownDuration, PvpArenaPolicy.MinCountdownDuration, PvpArenaPolicy.MaxCountdownDuration, "0.0");
            float parryCd = DrawSliderRow(x, ref y, w, "弹反冷却 DuelParryCooldown (s)", cfg.DuelParryCooldown, PvpArenaPolicy.MinDuelParryCooldown, PvpArenaPolicy.MaxDuelParryCooldown, "0.00");
            int focus = (int)Math.Round(DrawSliderRow(x, ref y, w, "初始专注 StartingFocusValue (%)", cfg.StartingFocusValue, PvpArenaPolicy.MinStartingFocus, PvpArenaPolicy.MaxStartingFocus, "0"));

            if (Math.Abs(radius - cfg.DuelRadius) > 0.01f ||
                Math.Abs(countdown - cfg.CountdownDuration) > 0.01f ||
                Math.Abs(parryCd - cfg.DuelParryCooldown) > 0.01f ||
                focus != cfg.StartingFocusValue)
                changed = true;

            // 1v1 / 2v2 preset row
            GUI.Label(new Rect(x, y, w, 20f), "决斗模式与平衡覆写 (DuelBalanceRuntimeAPI / DuelUIHUD):");
            y += 22f;
            float btnW = (w - 12f) / 3f;
            DuelModePreset nextPreset = cfg.ModePreset;
            if (DrawTabButton(new Rect(x, y, btnW, 24f), "Vanilla", cfg.ModePreset == DuelModePreset.Vanilla)) nextPreset = DuelModePreset.Vanilla;
            if (DrawTabButton(new Rect(x + btnW + 6f, y, btnW, 24f), "1v1 覆写", cfg.ModePreset == DuelModePreset.OneVOne)) nextPreset = DuelModePreset.OneVOne;
            if (DrawTabButton(new Rect(x + (btnW + 6f) * 2f, y, btnW, 24f), "2v2 覆写", cfg.ModePreset == DuelModePreset.TwoVTwo)) nextPreset = DuelModePreset.TwoVTwo;
            if (nextPreset != cfg.ModePreset) changed = true;
            y += 30f;

            float dmgScalar = DrawSliderRow(x, ref y, w, "PvP 伤害倍率 PvpDamageScalar", cfg.PvpDamageScalar, PvpArenaPolicy.MinPvpDamageScalar, PvpArenaPolicy.MaxPvpDamageScalar, "0.00");
            if (Math.Abs(dmgScalar - cfg.PvpDamageScalar) > 0.01f) changed = true;

            if (changed)
            {
                UpdateDuelConfig(new DuelConfigValues(duelsEn, autoAcc, radius, countdown, parryCd, focus, nextPreset, dmgScalar));
            }

            if (GUI.Button(new Rect(x, y, w * 0.48f, 24f), "恢复原版决斗参数"))
                RequestDuelResetToVanilla();

            bool hudDiag = GUI.Toggle(new Rect(x + w * 0.52f, y, w * 0.48f, 24f), _duelHudDiagnostics, " DuelUIHUD 诊断日志");
            if (hudDiag != _duelHudDiagnostics)
            {
                _duelHudDiagnostics = hudDiag;
                if (PrefDuelHudDiagnostics != null) PrefDuelHudDiagnostics.Value = hudDiag;
            }
            y += 30f;

            GUI.Label(new Rect(x, y, w, 20f), "HUD visible=" + DuelHudLastVisible + " | 2v2Layout=" + DuelHudLastTwoVTwo + " | Last=" + DuelLastEvent);
            return y + 24f;
        }

        private static float DrawFfaTab(float x, float y, float w)
        {
            GUI.Label(new Rect(x, y, w, 38f),
                "圣城绞刑架自由混战区 (sacramentAGallowsFFAZoneStrategy: 3089636192571771173)\n" +
                "默认保守关闭，不影响单机正常推图；关闭时自动恢复原始 MoonGameFlags。");
            y += 42f;

            bool ffaOn = GUI.Toggle(new Rect(x, y, w, 24f), FfaEnabled, " 开启 FFA 混战总开关 (关闭即恢复原版标志位)");
            y += 28f;
            bool pvpFlag = GUI.Toggle(new Rect(x, y, w * 0.48f, 22f), FfaEnablePvpFlag, " MoonGameFlags.Pvp (1)");
            bool ffFlag = GUI.Toggle(new Rect(x + w * 0.5f, y, w * 0.5f, 22f), FfaEnableFriendlyFireFlag, " FriendlyFire (4)");
            y += 26f;
            bool allowZone = GUI.Toggle(new Rect(x, y, w, 22f), FfaAllowGallowsZone, " 允许绞刑架 FreeForAllPVPDirector 区域接入");
            y += 30f;

            if (ffaOn != FfaEnabled || pvpFlag != FfaEnablePvpFlag || ffFlag != FfaEnableFriendlyFireFlag || allowZone != FfaAllowGallowsZone)
                SetFfaSettings(ffaOn, pvpFlag, ffFlag, allowZone);

            float halfW = (w - 8f) * 0.5f;
            if (GUI.Button(new Rect(x, y, halfW, 28f), "手动接入本地角色 FFA"))
                RequestManualFfaEngage(true);
            if (GUI.Button(new Rect(x + halfW + 8f, y, halfW, 28f), "退出手动 FFA 并恢复"))
            {
                RequestManualFfaEngage(false);
                SetFfaSettings(false, pvpFlag, ffFlag, allowZone);
            }
            y += 36f;

            GUI.Label(new Rect(x, y, w, 22f), "状态: " + FfaLastStatus);
            y += 22f;
            GUI.Label(new Rect(x, y, w, 22f),
                "当前 GameFlags=0x" + ObservedGameFlags.ToString("X") +
                " (Pvp=" + ((ObservedGameFlags & GameFlagToggleGuard.PvpBit) != 0) +
                ", FF=" + ((ObservedGameFlags & GameFlagToggleGuard.FriendlyFireBit) != 0) +
                ", ManualEngaged=" + FfaManualEngaged + ")");
            return y + 26f;
        }

        private static float DrawArenaTab(float x, float y, float w)
        {
            var cfg = ArenaConfig;
            bool changed = false;

            bool bypass = GUI.Toggle(new Rect(x, y, w * 0.54f, 22f), cfg.BypassMatchmakingCheck, " BypassMatchmakingCheck");
            bool oneRematch = GUI.Toggle(new Rect(x + w * 0.55f, y, w * 0.45f, 22f), cfg.OnlyRequireOneReadyRematch, " 单人可重开");
            if (bypass != cfg.BypassMatchmakingCheck || oneRematch != cfg.OnlyRequireOneReadyRematch) changed = true;
            y += 24f;

            float firstRound = DrawSliderRow(x, ref y, w, "首回合倒计时 TimeToStartFirstRound (s)", cfg.TimeToStartFirstRound, PvpArenaPolicy.MinArenaFirstRoundSeconds, PvpArenaPolicy.MaxArenaFirstRoundSeconds, "0.0");
            float subRound = DrawSliderRow(x, ref y, w, "后续回合 TimeToStartSubsequentRound (s)", cfg.TimeToStartSubsequentRound, PvpArenaPolicy.MinArenaTransitionSeconds, PvpArenaPolicy.MaxArenaTransitionSeconds, "0.0");
            int wins = (int)Math.Round(DrawSliderRow(x, ref y, w, "获胜回合数 RoundWinsNeeded", cfg.RoundWinsNeeded, PvpArenaPolicy.MinRoundWinsNeeded, PvpArenaPolicy.MaxRoundWinsNeeded, "0"));
            int minP = (int)Math.Round(DrawSliderRow(x, ref y, w, "最少人数 MinPlayers (1=单人本地测试)", cfg.MinPlayersRequired, PvpArenaPolicy.MinArenaPlayers, PvpArenaPolicy.MaxArenaPlayers, "0"));

            bool tdm = GUI.Toggle(new Rect(x, y, w * 0.5f, 22f), cfg.TeamDeathmatch, " 团队死斗 (TeamDeathmatch)");
            if (GUI.Button(new Rect(x + w * 0.52f, y, w * 0.48f, 22f), "恢复原版竞技场计时"))
                RequestArenaResetToVanilla();
            y += 26f;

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

            // Armor shop section
            bool unlockArmor = GUI.Toggle(new Rect(x, y, w, 22f), UnlockArenaMasterArmor,
                " 上架未放出竞技场大师护甲 (胸甲+腿甲, Set 1214747862514311865)");
            y += 24f;
            float btnW = (w - 12f) / 3f;
            ArenaVendorTarget nextVendor = ArmorVendorTarget;
            if (DrawTabButton(new Rect(x, y, btnW, 22f), "圣城护甲商", ArmorVendorTarget == ArenaVendorTarget.Armorer)) nextVendor = ArenaVendorTarget.Armorer;
            if (DrawTabButton(new Rect(x + btnW + 6f, y, btnW, 22f), "埃莉诺", ArmorVendorTarget == ArenaVendorTarget.Eleanor)) nextVendor = ArenaVendorTarget.Eleanor;
            if (DrawTabButton(new Rect(x + (btnW + 6f) * 2f, y, btnW, 22f), "两边都上架", ArmorVendorTarget == ArenaVendorTarget.Both)) nextVendor = ArenaVendorTarget.Both;
            y += 26f;

            if (unlockArmor != UnlockArenaMasterArmor || nextVendor != ArmorVendorTarget)
                UpdateArmorVendorSettings(unlockArmor, nextVendor, NpcSummonDistance);

            // Action buttons
            float halfW = (w - 8f) * 0.5f;
            if (GUI.Button(new Rect(x, y, halfW, 26f), "立即刷新圣城商人货架"))
                RequestVendorRestock();
            if (GUI.Button(new Rect(x + halfW + 8f, y, halfW, 26f), "召唤竞技场大师 NPC"))
                RequestSummonArenaMasterNpc();
            y += 30f;

            if (GUI.Button(new Rect(x, y, halfW, 26f), "拉起本地测试竞技场回合"))
                RequestStartLocalArenaMatch();
            if (GUI.Button(new Rect(x + halfW + 8f, y, halfW, 26f), "中止回合 / 清除大师 NPC"))
            {
                RequestAbortLocalArenaMatch();
                RequestDespawnArenaMasterNpc();
            }
            y += 32f;

            GUI.Label(new Rect(x, y, w, 20f),
                "状态: " + ArenaLastStatus + " | 货架表=" + InjectedStockTableCount + " | MasterEntity=" + SpawnedArenaMasterEntityRaw);
            return y + 22f;
        }

        private static float DrawSliderRow(float x, ref float y, float w, string label, float value, float min, float max, string fmt)
        {
            GUI.Label(new Rect(x, y, w * 0.62f, 20f), label + ": " + value.ToString(fmt, CultureInfo.InvariantCulture));
            float next = GUI.HorizontalSlider(new Rect(x + w * 0.64f, y + 4f, w * 0.36f, 16f), value, min, max);
            y += 24f;
            return next;
        }
    }
}
