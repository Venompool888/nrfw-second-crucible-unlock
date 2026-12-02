using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(BountiesWillem.BountiesWillemMod), "NRFW Bounties & Willem", BountiesWillem.BountiesWillemPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace BountiesWillem
{
    public sealed class BountiesWillemMod : MelonMod
    {
        private const int VkShift = 0x10;
        private const int VkControl = 0x11;
        private const int VkAlt = 0x12;
        private const int VkF11 = 0x7A;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static readonly HotkeyEdgeDetector HotkeyDetector = new();
        private static readonly CooldownGate ActionCooldown = new(BountiesWillemPolicy.DefaultSpawnCooldownSeconds);
        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        private static string _logPath;
        private static bool _enabled;
        private static bool _panelVisible;
        private static int _activeTab;
        private static bool _firebombVariantEnabled;
        private static WillemVariant _selectedWillemVariant = WillemVariant.SacramentFarmer;
        private static volatile bool _forceComfortRefresh;
        private static volatile bool _isOfflineSession;
        private static long _heroRaw;
        private static int _errors;
        private static Rect _windowRect = new(42f, 42f, 560f, 640f);
        private static Vector2 _scrollPos;
        private static uint _currentProcessId;
        private static bool _cjkFontChecked;
        private static object _cjkFontObject;

        private static MelonPreferences_Entry<bool> _openOnStart;
        private static MelonPreferences_Entry<bool> _defaultFirebomb;

        public override void OnApplicationQuit()
        {
            Nrfw.ProcessLifetime.BeginQuit();
            _enabled = false;
            FlushLogs();
        }

        public override void OnInitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _currentProcessId = (uint)Process.GetCurrentProcess().Id;
            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWBountiesWillem.log");

            var cat = MelonPreferences.CreateCategory("NRFWBountiesWillem", "NRFW Bounties, Housing Comfort & Willem");
            _openOnStart = cat.CreateEntry("open_panel_on_start", false,
                description: "Show the Ctrl+F11 panel automatically on startup (default false).");
            _defaultFirebomb = cat.CreateEntry("default_firebomb_variant", false,
                description: "Enable unused firebomb offhand weapon variant by default on compatible bounties.");
            _panelVisible = _openOnStart.Value;
            _firebombVariantEnabled = _defaultFirebomb.Value;

            string branch = ReadAssemblyMetadata("GitBranch");
            string commit = ReadAssemblyMetadata("GitCommit");
            Write("startup version=" + BountiesWillemPolicy.Version + " branch=" + branch + " commit=" + commit);

            try
            {
                BuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception ex)
            {
                _enabled = false;
                Write("DISABLED build guard failed: " + ex.Message);
                FlushLogs();
                return;
            }

            var harmony = new HarmonyLib.Harmony("NRFW.BountiesWillem");
            try
            {
                PatchPostfix(
                    harmony,
                    typeof(SystemSetup),
                    "CreateSystems",
                    new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                    nameof(AfterCreateSystems),
                    typeof(Il2CppReferenceArray<SystemBase>));
                PatchPostfix(
                    harmony,
                    typeof(EndOfFrameSystem),
                    "Update",
                    new[] { typeof(Frame) },
                    nameof(AfterEndOfFrame),
                    typeof(void));
                PatchPrefix(
                    harmony,
                    typeof(GameSaveData),
                    "StoreEntitySaveData",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(AssetGuid) },
                    nameof(BeforeStoreEntitySaveData),
                    typeof(void));

                _enabled = true;
                Write("hooks installed=3/3; press Ctrl+F11 in-game to toggle panel");
            }
            catch (Exception ex)
            {
                harmony.UnpatchSelf();
                _enabled = false;
                Write("DISABLED hook install failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            FlushLogs();
        }

        public override void OnDeinitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            BountyHuntRuntime.ResetSession(Write);
            HousingComfortRuntime.ResetSession();
            WillemShowcaseRuntime.ResetSession();
            FlushLogs();
        }

        public override void OnUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled) return;

            CaptureHero();
            PollHotkey();
            WillemShowcaseRuntime.TickOnMainThread(Write);
            FlushLogs();
        }

        public override void OnGUI()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || ExcavationHubBridge.HubControlled) return;
            if (!_panelVisible) return;

            EnsureStandaloneCjkFont();
            _windowRect = ClampWindowToScreen(_windowRect);
            GUILayout.BeginArea(_windowRect, GUI.skin.window);
            DrawPanelContents(standalone: true);
            GUILayout.EndArea();
        }

        // ---- Harmony hooks --------------------------------------------------------------------

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled) return;
            BountyHuntRuntime.ResetSession(Write);
            HousingComfortRuntime.ResetSession();
            WillemShowcaseRuntime.ResetSession();
            ActionCooldown.Reset();
            Write("new world simulation detected; runtime state reset");
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __0 == null) return;
            try
            {
                bool offline = __0.Game != null && __0.Game.IsOffline;
                _isOfflineSession = offline;

                ulong raw = unchecked((ulong)Interlocked.Read(ref _heroRaw));
                var hero = new EntityRef { Raw = raw };

                BountyHuntRuntime.TickOnFrame(__0, hero, offline, Write);

                bool forceComfort = _forceComfortRefresh;
                if (forceComfort) _forceComfortRefresh = false;
                HousingComfortRuntime.TickOnFrame(__0, hero, forceComfort);

                WillemShowcaseRuntime.TickOnFrame(__0, hero, offline, Write);
            }
            catch (Exception ex)
            {
                RecordError("end-of-frame", ex);
            }
        }

        // Prevent ANY ephemeral bounty target or Willem showcase entity from ever writing into Realm save data.
        private static bool BeforeStoreEntitySaveData(Frame __0, EntityRef __1, AssetGuid __2)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            if (!_enabled || !__1.IsValid) return true;
            if (BountyHuntRuntime.IsEphemeralEntity(__1.Raw) || WillemShowcaseRuntime.IsTrackedWillemEntity(__1.Raw))
                return false;
            return true;
        }

        // ---- IMGUI Panel ----------------------------------------------------------------------

        internal static void DrawHubContentInternal(float contentWidth)
        {
            if (!_enabled)
            {
                GUILayout.Label("【悬赏狩猎 · 舒适度透视 · Willem】已禁用（详见 UserData/NRFWBountiesWillem.log）");
                return;
            }
            DrawPanelContents(standalone: false);
        }

        private static void DrawPanelContents(bool standalone)
        {
            if (standalone)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("NRFW 悬赏狩猎 · 舒适度透视 · Willem  v" + BountiesWillemPolicy.Version);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("关闭 [Ctrl+F11]", GUILayout.Width(118f)))
                    _panelVisible = false;
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.Label("【悬赏狩猎 · 舒适度透视 · 农民 Willem】 " + BountiesWillemPolicy.Version);
            }

            GUILayout.Label("运行模式：" + (_isOfflineSession ? "单机安全模式（全功能可用）" : "在线/未入局（仅只读透视，已禁刷怪）"));

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_activeTab == 0 ? "[隐藏悬赏狩猎]" : "隐藏悬赏狩猎")) _activeTab = 0;
            if (GUILayout.Button(_activeTab == 1 ? "[家园舒适度透视]" : "家园舒适度透视"))
            {
                _activeTab = 1;
                _forceComfortRefresh = true;
            }
            if (GUILayout.Button(_activeTab == 2 ? "[农民 Willem 展示]" : "农民 Willem 展示")) _activeTab = 2;
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            if (standalone)
            {
                _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.Height(525f));
                DrawActiveSubTab();
                GUILayout.EndScrollView();
            }
            else
            {
                DrawActiveSubTab();
            }
        }

        private static void DrawActiveSubTab()
        {
            if (_activeTab == 0) DrawBountiesTab();
            else if (_activeTab == 1) DrawComfortTab();
            else DrawWillemTab();
        }

        private static void DrawBountiesTab()
        {
            var snap = BountyHuntRuntime.CurrentSnapshot;
            _firebombVariantEnabled = GUILayout.Toggle(
                _firebombVariantEnabled,
                "启用火焰弹变体（为副手空置目标挂载未用火焰弹武器，额外奖励金币，结束后还原）");

            if (!string.IsNullOrEmpty(snap.LastBannerMessage))
            {
                GUILayout.Space(4f);
                GUILayout.Label("状态：" + snap.LastBannerMessage);
            }

            if (!string.IsNullOrEmpty(snap.ActiveHuntName))
            {
                GUILayout.Space(6f);
                GUILayout.Label("当前悬赏：" + snap.ActiveHuntName +
                                "（进度 " + snap.DefeatedCount + "/" + snap.TotalTargets +
                                (snap.Completed ? " · 已完成）" : " · 进行中）"));
                for (int i = 0; i < snap.Targets.Length; ++i)
                {
                    var t = snap.Targets[i];
                    string hpText = t.Alive
                        ? string.Format("{0:0}/{1:0}", t.CurrentHealth, t.MaxHealth)
                        : "已击杀";
                    GUILayout.Label("  • " + t.AssetName + " [" + hpText + "]");
                }
                if (!snap.Completed && GUILayout.Button("撤回当前悬赏目标（不污染存档）"))
                    BountyHuntRuntime.RequestCancel();
            }

            GUILayout.Space(8f);
            double now = Clock.Elapsed.TotalSeconds;
            double remCd = ActionCooldown.RemainingSeconds(now);
            GUILayout.Label(remCd > 0.05
                ? string.Format("发起悬赏冷却中：{0:0.0}s", remCd)
                : "请在单机野外空地点击发起（所有目标均为非序列化临时实体）：");

            for (int i = 0; i < BountiesWillemPolicy.BountyHunts.Length; ++i)
            {
                var hunt = BountiesWillemPolicy.BountyHunts[i];
                bool firebombApplicable = _firebombVariantEnabled && BountiesWillemPolicy.SupportsFirebombVariant(hunt);
                int reward = BountiesWillemPolicy.CalculateRewardCopper(hunt, _firebombVariantEnabled);

                GUILayout.Space(6f);
                GUILayout.Label("[" + hunt.TierLabel + "] " + hunt.DisplayName +
                                (firebombApplicable ? " + 火焰弹变体" : ""));
                GUILayout.Label("  特点：" + hunt.Subtitle);
                GUILayout.Label("  击杀奖励：" + BountiesWillemPolicy.FormatCurrency(reward));

                if (GUILayout.Button("发起狩猎：" + hunt.DisplayName))
                {
                    if (!_isOfflineSession)
                        Write("blocked bounty spawn in non-offline session");
                    else if (ActionCooldown.TryAcquire(Clock.Elapsed.TotalSeconds))
                        BountyHuntRuntime.RequestSpawn(hunt.Key, _firebombVariantEnabled);
                }
            }

            GUILayout.Space(10f);
            GUILayout.Label("已核验 7 件未用火焰弹敌人武器（全部在库且非剥离）：");
            for (int i = 0; i < BountiesWillemPolicy.UnusedFirebombWeapons.Length; ++i)
            {
                var w = BountiesWillemPolicy.UnusedFirebombWeapons[i];
                GUILayout.Label("  " + (i + 1) + ". " + w.AssetName + " (" + w.WeaponGuid + ") - " + w.RoleHint);
            }
        }

        private static void DrawComfortTab()
        {
            var snap = HousingComfortRuntime.CurrentSnapshot;
            GUILayout.BeginHorizontal();
            GUILayout.Label("当前状态：" + snap.StatusNote);
            if (GUILayout.Button("刷新", GUILayout.Width(64f)))
                _forceComfortRefresh = true;
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.Label("当前房屋 GUID：" + (snap.CurrentHouseGuid > 0 ? snap.CurrentHouseGuid.ToString() : "不在房屋内") +
                            " | IsInPlayerHouse=" + snap.IsInPlayerHouse);
            GUILayout.Label("角色当前 RestedBonus：" + snap.ActiveRestedBonusName);

            GUILayout.Space(6f);
            GUILayout.Label("实时舒适度总分：" + snap.FinalComfortScore + " 分 | 当前档位：" + snap.CurrentGradeName);
            GUILayout.Label(snap.IsMaxGrade
                ? "下一档位：" + snap.NextGradeName
                : "下一档位：" + snap.NextGradeName + "（还差 " + snap.PointsToNextGrade + " 分）");
            GUILayout.Label("当前档位休息增益：" + snap.CurrentGradeBonusText);

            GUILayout.Space(6f);
            GUILayout.Label(string.Format(
                "分项明细：基础分 {0} + 分类多样性 {1} (+{2}%/类) + 独特家具 {3} (+{4}%/种) + 品阶 {5} (+{6}%/级)",
                snap.BaseScore,
                snap.CategoryVarietyBonus,
                snap.VarietyBonusPercentPerCategory,
                snap.ItemVarietyBonus,
                snap.VarietyBonusPercentPerUniqueItem,
                snap.TierBonus,
                snap.TierBonusPercentPerTierLevel));
            GUILayout.Label(string.Format(
                "家具统计：已放置 {0} 件 | 独特种类 {1} | 已覆盖分类 {2}/{3} | 同款重复保留倍率 {4}%",
                snap.ItemsPlaced,
                snap.UniqueItemTypes,
                snap.CategoriesFilled,
                snap.TotalCategories,
                snap.DuplicateDecayPercent));

            GUILayout.Space(8f);
            GUILayout.Label("8 大舒适度家具分类计数：");
            for (int i = 0; i < BountiesWillemPolicy.ComfortCategories.Length; ++i)
            {
                var cat = BountiesWillemPolicy.ComfortCategories[i];
                int count = cat.CategoryId < snap.CountsByCategory.Length ? snap.CountsByCategory[cat.CategoryId] : 0;
                string mark = count > 0 ? "[已覆盖]" : "[空缺]";
                GUILayout.Label("  " + mark + " " + cat.DisplayName + "：" + count + " 件");
            }

            GUILayout.Space(8f);
            GUILayout.Label("6 档原生舒适度阈值一览（原生配置含 " + snap.ConfigGradeCount + " 档，经反汇编确认无高阶截断）：");
            for (int i = 0; i < BountiesWillemPolicy.ComfortGrades.Length; ++i)
            {
                var g = BountiesWillemPolicy.ComfortGrades[i];
                bool reached = snap.NativeComfortAvailable && snap.FinalComfortScore >= g.MinComfortScore;
                GUILayout.Label(string.Format(
                    "  T{0} {1} ({2}+ 分) {3} -> {4}",
                    g.TierIndex + 1,
                    g.DisplayName,
                    g.MinComfortScore,
                    reached ? "[已达标]" : "",
                    BountiesWillemPolicy.FormatRestedBonusEffects(g)));
            }
        }

        private static void DrawWillemTab()
        {
            var snap = WillemShowcaseRuntime.CurrentSnapshot;
            GUILayout.Label("公测 22928553 离线只读审计结论：");
            GUILayout.Label("  • npcWillem (3714152329710136714) / willemViewData (3391463339937056861)：在库且未剥离");
            GUILayout.Label("  • sacramentFarmerHoeNpcView.prefab：存在于 Addressables 目录");
            GUILayout.Label("  • 原生商店 L1–L3 补货与升级活动（4 项）：已在 StrippedAssetGuidsSet 剥离");
            GUILayout.Label("  • willemLevel4/5/6LootSourceData：Groups=[]（空库存）");
            GUILayout.Label("  • 安全策略：禁止打开会引用已剥离活动的商店购买菜单，仅提供无商店交互的安全展示。");

            GUILayout.Space(6f);
            GUILayout.Label(string.Format(
                "实时探测：Probed={0} | npcWillem={1} | npcWillemSewers={2} | View={3} | 模式={4}",
                snap.Probed,
                snap.NpcWillemInFrame,
                snap.NpcWillemSewersInFrame,
                snap.WillemViewInFrame,
                snap.ResolvedMode));
            GUILayout.Label("状态：" + snap.StatusMessage);
            GUILayout.Label("当前展示：" + snap.ActiveShowcaseKind);

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_selectedWillemVariant == WillemVariant.SacramentFarmer ? "[圣礼城农夫版]" : "圣礼城农夫版"))
                _selectedWillemVariant = WillemVariant.SacramentFarmer;
            if (GUILayout.Button(_selectedWillemVariant == WillemVariant.Sewers ? "[下水道版]" : "下水道版"))
                _selectedWillemVariant = WillemVariant.Sewers;
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("召唤农民 Willem 安全展示"))
            {
                if (_isOfflineSession && ActionCooldown.TryAcquire(Clock.Elapsed.TotalSeconds))
                    WillemShowcaseRuntime.RequestSummon(_selectedWillemVariant);
            }
            if (GUILayout.Button("一键收回 Willem"))
                WillemShowcaseRuntime.RequestDismiss();
            GUILayout.EndHorizontal();
        }

        // ---- Helpers --------------------------------------------------------------------------

        internal static bool IsEnabled => _enabled;
        internal static bool IsOfflineSession => _isOfflineSession;

        internal static bool TryExecuteHubAction(string actionId, string arg)
        {
            if (!_enabled || string.IsNullOrEmpty(actionId)) return false;
            switch (actionId)
            {
                case "summon_willem":
                    if (!_isOfflineSession) return false;
                    if (!ActionCooldown.TryAcquire(Clock.Elapsed.TotalSeconds)) return false;
                    WillemShowcaseRuntime.RequestSummon(
                        string.Equals(arg, "sewers", StringComparison.OrdinalIgnoreCase)
                            ? WillemVariant.Sewers
                            : _selectedWillemVariant);
                    return true;
                case "dismiss_willem":
                    WillemShowcaseRuntime.RequestDismiss();
                    return true;
                case "spawn_bounty":
                    if (!_isOfflineSession || string.IsNullOrEmpty(arg)) return false;
                    if (!ActionCooldown.TryAcquire(Clock.Elapsed.TotalSeconds)) return false;
                    BountyHuntRuntime.RequestSpawn(arg, _firebombVariantEnabled);
                    return true;
                case "cancel_bounty":
                    BountyHuntRuntime.RequestCancel();
                    return true;
                case "refresh_comfort":
                    _forceComfortRefresh = true;
                    return true;
                default:
                    return false;
            }
        }

        // Non-generic asset lookup (avoids unspecialized IL2CPP Frame.FindAsset<T>).
        internal static T FindAsset<T>(Frame frame, long guid) where T : AssetObject
        {
            if (frame == null || guid == 0) return null;
            var ag = new AssetGuid { Value = guid };
            var dyn = frame.DynamicAssetDB?.FindAsset(ag);
            if (dyn != null)
            {
                var castDyn = dyn.TryCast<T>();
                if (castDyn != null) return castDyn;
            }
            return frame.Context?.ResourceManager?.GetAsset(ag)?.TryCast<T>();
        }

        private static void EnsureStandaloneCjkFont()
        {
            if (!_cjkFontChecked)
            {
                _cjkFontChecked = true;
                try
                {
                    var fontType = Type.GetType("UnityEngine.Font, UnityEngine.TextRenderingModule", false);
                    var createMethod = fontType?.GetMethod(
                        "CreateDynamicFontFromOSFont",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(Il2CppStringArray), typeof(int) },
                        null);
                    if (createMethod != null)
                    {
                        var names = new Il2CppStringArray(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Segoe UI" });
                        _cjkFontObject = createMethod.Invoke(null, new object[] { names, 14 });
                        if (_cjkFontObject is UnityEngine.Object uo)
                            uo.hideFlags = HideFlags.DontSave;
                    }
                }
                catch { }
            }

            if (_cjkFontObject != null && GUI.skin != null)
            {
                try
                {
                    var fontProp = typeof(GUISkin).GetProperty("font", BindingFlags.Public | BindingFlags.Instance);
                    if (fontProp != null && !ReferenceEquals(fontProp.GetValue(GUI.skin), _cjkFontObject))
                        fontProp.SetValue(GUI.skin, _cjkFontObject);
                }
                catch { }
            }
        }

        private static void PollHotkey()
        {
            if (ExcavationHubBridge.HubControlled) return;
            if (!IsGameWindowForeground())
            {
                HotkeyDetector.Update(false, false);
                return;
            }
            bool ctrl = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
            bool alt = (GetAsyncKeyState(VkAlt) & 0x8000) != 0;
            bool shift = (GetAsyncKeyState(VkShift) & 0x8000) != 0;
            bool f11 = (GetAsyncKeyState(VkF11) & 0x8000) != 0;
            if (HotkeyDetector.Update(ctrl && !alt && !shift, f11))
            {
                _panelVisible = !_panelVisible;
                if (_panelVisible) _forceComfortRefresh = true;
            }
        }

        private static bool IsGameWindowForeground()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            GetWindowThreadProcessId(hwnd, out uint pid);
            return pid == _currentProcessId;
        }

        private static Rect ClampWindowToScreen(Rect r)
        {
            float maxX = Math.Max(0f, Screen.width - r.width);
            float maxY = Math.Max(0f, Screen.height - r.height);
            r.x = Math.Clamp(r.x, 0f, maxX);
            r.y = Math.Clamp(r.y, 0f, maxY);
            return r;
        }

        private static void CaptureHero()
        {
            try
            {
                var view = ViewFrame.Active;
                ulong raw = 0;
                if (view != null && !view.IsDisposed)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid)
                        raw = hero.Raw;
                }
                long prev = Interlocked.Exchange(ref _heroRaw, unchecked((long)raw));
                if (unchecked((ulong)prev) != raw && raw != 0)
                    Write("hero bound=" + raw);
            }
            catch (Exception ex)
            {
                RecordError("capture-hero", ex);
            }
        }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string postfix, Type returns)
        {
            var method = ResolveMethod(type, name, args, returns);
            harmony.Patch(
                method,
                postfix: new HarmonyMethod(typeof(BountiesWillemMod).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string prefix, Type returns)
        {
            var method = ResolveMethod(type, name, args, returns);
            harmony.Patch(
                method,
                prefix: new HarmonyMethod(typeof(BountiesWillemMod).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static MethodInfo ResolveMethod(Type type, string name, Type[] args, Type returns)
        {
            var method = type.GetMethod(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static,
                null,
                args,
                null);
            if (method == null || method.ReturnType != returns)
                throw new MissingMethodException(type.FullName, name);
            return method;
        }

        private static string ReadAssemblyMetadata(string key)
        {
            foreach (var attr in typeof(BountiesWillemMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                if (attr.Key == key && !string.IsNullOrEmpty(attr.Value))
                    return attr.Value;
            return "unknown";
        }

        private static void RecordError(string stage, Exception ex)
        {
            if (Interlocked.Increment(ref _errors) <= 5)
                Write(stage + " ERROR " + ex.GetType().Name + ": " + ex.Message);
            if (_errors >= 5 && _enabled)
            {
                _enabled = false;
                Write("disabled after repeated errors; restart required");
            }
        }

        private static void Write(string text)
        {
            if (PendingLogs.Count < 512)
                PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + " " + text);
        }

        private static void FlushLogs()
        {
            if (PendingLogs.IsEmpty) return;
            var lines = new List<string>();
            while (lines.Count < 64 && PendingLogs.TryDequeue(out var line))
            {
                lines.Add(line);
                MelonLogger.Msg("[bounties-willem] " + line);
            }
            try { File.AppendAllLines(_logPath, lines); } catch { }
        }
    }
}
