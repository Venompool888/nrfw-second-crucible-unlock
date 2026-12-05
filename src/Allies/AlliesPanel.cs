using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MelonLoader;
using UnityEngine;

namespace Allies
{
    public sealed partial class AlliesMod
    {
        private const int VkShift = 0x10;
        private const int VkControl = 0x11;
        private const int VkAlt = 0x12;
        private const int VkF7 = 0x76;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        private static ComboKeyEdgeDetector _panelToggleDetector;
        private static bool _panelVisible;
        private static bool _showPrologueCrew;
        private static int _selectedPetIndex;
        private static uint _currentProcessId;

        private static bool IsGameWindowFocused()
        {
            try
            {
                if (_currentProcessId == 0)
                    _currentProcessId = (uint)Process.GetCurrentProcess().Id;
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                GetWindowThreadProcessId(fg, out uint pid);
                return pid == _currentProcessId;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void PollPanelHotkey()
        {
            if (ExcavationHubBridge.HubControlled) return;
            if (!IsGameWindowFocused())
            {
                _panelToggleDetector.Reset();
                return;
            }

            bool ctrlDown = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
            bool altDown = (GetAsyncKeyState(VkAlt) & 0x8000) != 0;
            bool shiftDown = (GetAsyncKeyState(VkShift) & 0x8000) != 0;
            bool f7Down = (GetAsyncKeyState(VkF7) & 0x8000) != 0;
            if (_panelToggleDetector.Update(ctrlDown && !altDown && !shiftDown, f7Down))
            {
                _panelVisible = !_panelVisible;
                Write("panel toggled visible=" + _panelVisible);
            }
        }

        private static void DrawAlliesPanel()
        {
            if (ExcavationHubBridge.HubControlled || !_panelVisible) return;

            UiSnapshot snap = _uiSnapshot;
            void EnqueueCommand(CommandKind kind, string key = null) => AlliesMod.EnqueueCommand(kind, key, snap);
            const float x = 18f;
            const float y = 18f;
            const float width = 340f;
            float height = _showPrologueCrew ? 476f : 446f;

            GUI.Box(new Rect(x, y, width, height), "NRFW Allies v" + AlliesPolicy.Version + "  [Ctrl+F7]");

            float cy = y + 26f;
            float pad = 10f;
            float innerW = width - pad * 2f;

            string modeBadge = !snap.BuildGuardOk
                ? "版本不匹配(已禁用)"
                : !snap.SessionKnown
                    ? "等待世界加载"
                    : snap.IsOffline
                        ? "单机离线(可写入)"
                        : "联机安全锁(只读)";
            GUI.Label(new Rect(x + pad, cy, innerW, 20f), "状态: " + modeBadge + " | 主角: " + (snap.HeroBound ? "已绑定" : "未就绪"));
            cy += 22f;

            // --- Module A: Combat Mercenaries & VIP Escort ---
            GUI.Label(new Rect(x + pad, cy, innerW, 20f),
                "A. 战斗佣兵 (" + snap.ActiveAllies + "/" + snap.MaxAllies + ") - 无友伤 / 换区重绑");
            cy += 22f;

            float colW = (innerW - 6f) * 0.5f;
            int primaryDrawn = 0;
            for (int i = 0; i < AlliesPolicy.CombatAllies.Length; i++)
            {
                var ally = AlliesPolicy.CombatAllies[i];
                if (!ally.IsPrimaryPanelSlot) continue;
                int col = primaryDrawn % 2;
                int row = primaryDrawn / 2;
                var btnRect = new Rect(x + pad + col * (colW + 6f), cy + row * 28f, colW, 24f);
                if (GUI.Button(btnRect, "召唤 " + ally.DisplayName))
                    EnqueueCommand(CommandKind.SpawnAlly, ally.Key);
                primaryDrawn++;
            }
            cy += ((primaryDrawn + 1) / 2) * 28f + 2f;

            // Squad management & optional prologue crew row
            float thirdW = (innerW - 12f) / 3f;
            if (GUI.Button(new Rect(x + pad, cy, thirdW, 24f), "召回全队"))
                EnqueueCommand(CommandKind.RecallSquad);
            if (GUI.Button(new Rect(x + pad + thirdW + 6f, cy, thirdW, 24f), "解散佣兵"))
                EnqueueCommand(CommandKind.DismissAllAllies);
            if (GUI.Button(new Rect(x + pad + (thirdW + 6f) * 2f, cy, thirdW, 24f), _showPrologueCrew ? "收起船员" : "序章船员+3"))
                _showPrologueCrew = !_showPrologueCrew;
            cy += 28f;

            if (_showPrologueCrew)
            {
                int crewIdx = 0;
                for (int i = 0; i < AlliesPolicy.CombatAllies.Length; i++)
                {
                    var ally = AlliesPolicy.CombatAllies[i];
                    if (ally.IsPrimaryPanelSlot) continue;
                    var btnRect = new Rect(x + pad + crewIdx * (thirdW + 6f), cy, thirdW, 24f);
                    if (GUI.Button(btnRect, ally.DisplayName))
                        EnqueueCommand(CommandKind.SpawnAlly, ally.Key);
                    crewIdx++;
                }
                cy += 28f;
            }

            // Max ally limit adjuster
            GUI.Label(new Rect(x + pad, cy + 2f, 150f, 20f), "小队上限: " + _maxAllies + " (1-" + AlliesPolicy.MaxMaxAllies + ")");
            if (GUI.Button(new Rect(x + pad + 160f, cy, 42f, 22f), "-"))
                AdjustMaxAllies(-1);
            if (GUI.Button(new Rect(x + pad + 208f, cy, 42f, 22f), "+"))
                AdjustMaxAllies(+1);
            cy += 26f;

            GUI.Label(new Rect(x + pad, cy, innerW, 20f), "在场佣兵: " + snap.ActiveAllySummary);
            cy += 24f;

            // --- Module B: Pet Dog & 180s Buff ---
            var selectedPet = AlliesPolicy.PetDogs[_selectedPetIndex % AlliesPolicy.PetDogs.Length];
            GUI.Label(new Rect(x + pad, cy, innerW, 20f),
                "B. 宠物狗随行 (" + snap.ActivePets + "/" + _maxPets + ": " + snap.ActivePetName + ")");
            cy += 22f;

            if (GUI.Button(new Rect(x + pad, cy, colW, 24f), "召唤 " + selectedPet.DisplayName))
                EnqueueCommand(CommandKind.SpawnPet, selectedPet.Key);
            if (GUI.Button(new Rect(x + pad + colW + 6f, cy, colW, 24f), "切换犬种 (" + (_selectedPetIndex + 1) + "/" + AlliesPolicy.PetDogs.Length + ")"))
                _selectedPetIndex = (_selectedPetIndex + 1) % AlliesPolicy.PetDogs.Length;
            cy += 28f;

            if (GUI.Button(new Rect(x + pad, cy, colW, 24f), "触发180s撸狗Buff"))
                EnqueueCommand(CommandKind.ApplyPetBuff);
            if (GUI.Button(new Rect(x + pad + colW + 6f, cy, colW, 24f), "解散宠物"))
                EnqueueCommand(CommandKind.DismissPets);
            cy += 30f;

            // --- Module C: Experimental Enemy Friendly-Fire Brawl ---
            GUI.Label(new Rect(x + pad, cy, innerW, 20f),
                "C. 怪群互殴 (实验性 | 受影响敌人数: " + snap.ConvertedEnemyCount + ")");
            cy += 22f;

            string brawlLabel = snap.EnemyBrawlEnabled ? "怪群互殴: [已开启] 点击关闭" : "怪群互殴: [已关闭] 点击开启";
            if (GUI.Button(new Rect(x + pad, cy, innerW, 26f), brawlLabel))
                EnqueueCommand(CommandKind.SetEnemyBrawl);
            cy += 32f;

            // Footer status
            GUI.Label(new Rect(x + pad, cy, innerW, 24f), "提示: " + snap.LastStatus);
        }

        internal static bool IsEnabled => _enabled;
        internal static UiSnapshot CurrentSnapshot => _uiSnapshot;

        internal static bool TryExecuteHubAction(string actionId, string arg)
        {
            if (!_enabled || string.IsNullOrEmpty(actionId)) return false;
            switch (actionId)
            {
                case "spawn_ally":
                    if (string.IsNullOrEmpty(arg)) return false;
                    return EnqueueCommand(CommandKind.SpawnAlly, arg);
                case "dismiss_allies":
                    return EnqueueCommand(CommandKind.DismissAllAllies);
                case "recall_squad":
                    return EnqueueCommand(CommandKind.RecallSquad);
                case "spawn_pet":
                    return EnqueueCommand(CommandKind.SpawnPet, string.IsNullOrEmpty(arg) ? AlliesPolicy.PetDogs[_selectedPetIndex % AlliesPolicy.PetDogs.Length].Key : arg);
                case "dismiss_pets":
                    return EnqueueCommand(CommandKind.DismissPets);
                case "pet_buff":
                    return EnqueueCommand(CommandKind.ApplyPetBuff);
                case "toggle_brawl":
                    return EnqueueCommand(CommandKind.SetEnemyBrawl);
                default:
                    return false;
            }
        }

        internal static void DrawHubContentInternal(float contentWidth)
        {
            GUILayout.Label("【佣兵小队 · 宠物狗 · 怪群互殴】 " + AlliesPolicy.Version);
            if (!_enabled)
            {
                GUILayout.Label("状态: 插件未启用（详见 UserData/NRFWAllies.log）");
                return;
            }

            UiSnapshot snap = _uiSnapshot;
            void EnqueueCommand(CommandKind kind, string key = null) => AlliesMod.EnqueueCommand(kind, key, snap);
            string modeBadge = !snap.BuildGuardOk
                ? "版本不匹配(已禁用)"
                : !snap.SessionKnown
                    ? "等待世界加载"
                    : snap.IsOffline
                        ? "单机离线(可写入)"
                        : "联机安全锁(只读)";
            GUILayout.Label("状态: " + modeBadge + " | 主角: " + (snap.HeroBound ? "已绑定" : "未就绪"));
            GUILayout.Space(6f);

            GUILayout.Label("A. 战斗佣兵 (" + snap.ActiveAllies + "/" + snap.MaxAllies + ") - 无友伤 / 换区重绑");
            int col = 0;
            for (int i = 0; i < AlliesPolicy.CombatAllies.Length; i++)
            {
                var ally = AlliesPolicy.CombatAllies[i];
                if (!ally.IsPrimaryPanelSlot) continue;
                if (col == 0) GUILayout.BeginHorizontal();
                if (GUILayout.Button("召唤 " + ally.DisplayName))
                    EnqueueCommand(CommandKind.SpawnAlly, ally.Key);
                col++;
                if (col == 2)
                {
                    GUILayout.EndHorizontal();
                    col = 0;
                }
            }
            if (col != 0) GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("召回全队")) EnqueueCommand(CommandKind.RecallSquad);
            if (GUILayout.Button("解散佣兵")) EnqueueCommand(CommandKind.DismissAllAllies);
            if (GUILayout.Button(_showPrologueCrew ? "收起序章船员" : "展开序章船员(+3)"))
                _showPrologueCrew = !_showPrologueCrew;
            GUILayout.EndHorizontal();

            if (_showPrologueCrew)
            {
                GUILayout.BeginHorizontal();
                for (int i = 0; i < AlliesPolicy.CombatAllies.Length; i++)
                {
                    var ally = AlliesPolicy.CombatAllies[i];
                    if (ally.IsPrimaryPanelSlot) continue;
                    if (GUILayout.Button("召唤 " + ally.DisplayName))
                        EnqueueCommand(CommandKind.SpawnAlly, ally.Key);
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("小队上限: " + _maxAllies + " (1-" + AlliesPolicy.MaxMaxAllies + ")");
            if (GUILayout.Button("-", GUILayout.Width(42f))) AdjustMaxAllies(-1);
            if (GUILayout.Button("+", GUILayout.Width(42f))) AdjustMaxAllies(+1);
            GUILayout.EndHorizontal();
            GUILayout.Label("在场佣兵: " + snap.ActiveAllySummary);

            GUILayout.Space(8f);
            var selectedPet = AlliesPolicy.PetDogs[_selectedPetIndex % AlliesPolicy.PetDogs.Length];
            GUILayout.Label("B. 宠物狗随行 (" + snap.ActivePets + "/" + _maxPets + ": " + snap.ActivePetName + ")");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("召唤 " + selectedPet.DisplayName))
                EnqueueCommand(CommandKind.SpawnPet, selectedPet.Key);
            if (GUILayout.Button("切换犬种 (" + (_selectedPetIndex + 1) + "/" + AlliesPolicy.PetDogs.Length + ")"))
                _selectedPetIndex = (_selectedPetIndex + 1) % AlliesPolicy.PetDogs.Length;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("触发180s官方撸狗Buff")) EnqueueCommand(CommandKind.ApplyPetBuff);
            if (GUILayout.Button("解散宠物")) EnqueueCommand(CommandKind.DismissPets);
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);
            GUILayout.Label("C. 怪群互殴 (单机实验 | 受影响敌人数: " + snap.ConvertedEnemyCount + ")");
            string brawlLabel = snap.EnemyBrawlEnabled ? "怪群互殴: [已开启] 点击关闭并恢复敌方阵营" : "怪群互殴: [已关闭] 点击开启";
            if (GUILayout.Button(brawlLabel))
                EnqueueCommand(CommandKind.SetEnemyBrawl);

            GUILayout.Space(4f);
            GUILayout.Label("提示: " + snap.LastStatus);
        }

        private static void AdjustMaxAllies(int delta)
        {
            lock (SessionGate) _settings = _settings with { MaxAllies = AlliesPolicy.ClampMaxAllies(_maxAllies + delta) };
            if (_maxAlliesEntry != null)
            {
                _maxAlliesEntry.Value = _maxAllies;
                MelonPreferences.Save();
            }
            SetStatus("小队上限已调整为 " + _maxAllies);
        }
    }
}
