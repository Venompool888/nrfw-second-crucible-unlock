using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using MelonLoader;
using Nrfw;

[assembly: MelonInfo(typeof(CrucibleUnlock.ModMain), CrucibleUnlock.ModMain.PluginName, NrfwPluginVersion.Value, "NRFW research", "")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace CrucibleUnlock
{
    /// <summary>
    /// 第二试炼解锁 mod。
    ///
    /// 正式版固定 runtime-unlock：校验版本后覆盖第二试炼的两处完成状态读取，退出游戏即失效。
    /// 已验收修复固定启用，详细位移采样关闭；玩家可配置 Boss 痕迹数量及版本角标开关。
    /// 旧 mode / 修复开关 / 弩枪类别配置不再读取，也不改写或删除。
    ///
    /// 旧持久写入代码保留供研究，但本版本入口不执行 unlock / unlock-dry。
    ///
    /// 核心逻辑在 ReflectionPlan.cs / UnlockRunner.cs，与加载器和游戏类型解耦，可用 selftest.ps1 离线验证。
    /// </summary>
    public partial class ModMain : MelonMod
    {
        internal const string PluginName = "Crucible Unlock";
        private const string CategoryId = "CrucibleUnlock";
        private const string RuntimeMode = "runtime-unlock";
        private const int BowgunWeaponClass = 30;
        private const int TypeSweepLimit = 200;
        private const int RunnerSweepLimit = 60;
        private const int MembersPerType = 14;
        private const string PlanFileName = "unlock-plan.json";
        private const string MarkerFileName = "CrucibleUnlock.state.json";

        /// <summary>既有逆向结论里的目标：quest step GUID 与其 PrimeState GUID。</summary>
        private const long StepGuid = 346285554720904463L;
        private const long PrimeStateGuid = 3803516328734635953L;

        private static readonly string[] ProbeTypes =
        {
            "Quantum.QuestAPI",
            "Quantum.QuantumConditionQuestStepState",
            "Quantum.InfiniteDungeonAPI",
            "Quantum.InfiniteDungeonDirector",
            "Quantum.InfiniteDungeonBossRushPlaylistRuleDirector",
            "Quantum.BossBattleDirector",
            "Quantum.PrimeStatesAPI",
            "Quantum.PrimeStateCollection",
            "Quantum.RuntimeQuestStep",
        };

        private static readonly string[] FrameEntryTypes =
        {
            "QuantumRunner",
            "Quantum.QuantumRunner",
            "QuantumGame",
            "Quantum.QuantumGame",
            "Quantum.Frame",
            "Quantum.Frames",
            "Quantum.Simulation",
        };

        private static readonly HashSet<string> LogAllMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "Quantum.QuestAPI",
            "Quantum.PrimeStatesAPI",
            "Quantum.PrimeStateCollection",
            "Quantum.RuntimeQuestStep",
        };

        private static readonly string[] MethodKeywords =
        {
            "Complete", "QuestStep", "PrimeState", "Condition", "Playlist",
            "Boss", "Floor", "Teleport", "Finalize", "Offering", "Crucible", "State",
        };

        private static readonly string[] SweepNameParts = { "Quest", "Crucible", "PrimeState", "InfiniteDungeon" };
        private static readonly string[] RunnerSweepNameParts = { "Runner", "Session", "Simulation", "Frames" };
        private static readonly string[] RunnerMemberKeywords = { "Game", "Frame", "Session", "Default", "Runner", "Predicted", "Verified", "Simulation" };

        private sealed class MelonLog : ILog
        {
            private readonly MelonLogger.Instance _logger;
            public MelonLog(MelonLogger.Instance logger) { _logger = logger; }
            public void Info(string message) { _logger.Msg(message); }
            public void Warn(string message) { _logger.Warning(message); }
            public void Error(string message) { _logger.Error(message); }
        }

        private MelonPreferences_Entry<int> _bossTraceDropAmount;
        private MotionTraceSink _motionSink;
        private bool _motionActive;
        private long _lastMotionHealth;
        private bool _motionErrorReported;
        private long _lastMotionDropped;
        private string _baseDirectory;
        private bool _runtimeActive;
        private bool _phase2RepairActive;
        private string _versionLabelText;
        private bool _versionLabelRed;
        private bool _showVersionLabel;
        private bool _unsupportedBuildLabel;
        private string _buildCommit;
        private bool _buildDirty;
        private string _buildLine;
        private bool _buildMixed;
        private bool _onlineHotSlim = true;

        public override void OnInitializeMelon()
        {
            var build = NrfwBuildInfo.LogStartup(PluginName, message => LoggerInstance.Msg(message), message => LoggerInstance.Warning(message));
            _buildCommit = build.Commit;
            _buildDirty = build.Dirty;
            _buildLine = build.Line;
            _buildMixed = build.Mixed;
            MelonPreferences_Category category = MelonPreferences.CreateCategory(CategoryId, "Crucible Unlock");
            _showVersionLabel = category.CreateEntry("show_version_label", true, "显示版本角标", "重启生效").Value;
            if (_showVersionLabel)
            {
                _versionLabelRed = build.Mixed;
                _versionLabelText = VersionLabel.Format(NrfwPluginVersion.Value, build.Commit, build.Dirty, build.Line, build.Mixed);
                LoggerInstance.Msg($"[version-label] enabled text={_versionLabelText}");
            }
            else
            {
                LoggerInstance.Msg("[version-label] disabled");
            }
            _bossTraceDropAmount = category.CreateEntry("boss_trace_drop_amount", BossTraceDropApi.DefaultAmount,
                "第二试炼 Boss 痕迹掉落数量", "每个 Boss 原生痕迹掉落基数，0关闭，允许0至1000；多人修正沿用原生规则；重启生效");
            _onlineHotSlim = category.CreateEntry("online_hot_slim", true, "联机热瘦身",
                "联机进入世界时检测同房玩家是否安装并启用同一版本的试炼解锁，缺失或不一致时自动禁用本插件的联机模拟改动以维持联机稳定").Value;
            _baseDirectory = Path.GetDirectoryName(typeof(ModMain).Assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory;

            LoggerInstance.Msg("=====================================================");
            LoggerInstance.Msg($"{PluginName} {NrfwPluginVersion.Value} 已加载");
            LoggerInstance.Msg($"MelonLoader: {typeof(MelonMod).Assembly.GetName().Version}");
            LoggerInstance.Msg($"CLR: {Environment.Version}  64bit={Environment.Is64BitProcess}");
            LoggerInstance.Msg($"mode = {RuntimeMode}（内置）   目录 = {_baseDirectory}");
            LoggerInstance.Msg("guard_broken_warrick_music = True（内置）");
            LoggerInstance.Msg("trace_boss_motion = False（内置）");
            LoggerInstance.Msg("third_trial = True（内置；7房双怪搭配，14种恢复敌人；沿用正式版固定修复）");
            LoggerInstance.Msg("fourth_trial = True（背誓人 BossRush，T-027；离线世界第 1 层加守誓者三人议会，T-089）；broken_vow_complete = True");
            LoggerInstance.Msg("third/fourth online = 按当前帧内容判定就绪（T-043）；联机时所有玩家须装同版本 Crucible Unlock 与 Necromancy");
            LoggerInstance.Msg("repair_warrick_phase2_target = True（内置）");
            LoggerInstance.Msg("repair_bossrush_progression = True; repair_ritual_animator = True（内置）");
            LoggerInstance.Msg("floor_shuffler_heal = True; offering_gate = True（内置，T-042；联机各端须装同一版本）");
            LoggerInstance.Msg($"boss_trace_drop_amount = {_bossTraceDropAmount.Value}");
            LoggerInstance.Msg($"online_hot_slim = {_onlineHotSlim}");
            LoggerInstance.Msg($"bowgun_weapon_class = {BowgunWeaponClass}（Crossbow，内置）");
            LoggerInstance.Msg($"目标：quest step GUID {StepGuid} / PrimeState GUID {PrimeStateGuid}");
            LoggerInstance.Msg("=====================================================");
        }

        public override void OnLateInitializeMelon()
        {
            try
            {
                // Keep the public build guard before every repair installation.
                // Legacy preference keys cannot select probe mode or disable accepted repairs.
                BuildGuard.Verify(_baseDirectory, message => LoggerInstance.Msg(message));
                try { BossTraceDropApi.SetAmount(_bossTraceDropAmount.Value); }
                catch (ArgumentOutOfRangeException)
                {
                    BossTraceDropApi.ResetToDefault();
                    LoggerInstance.Warning("[boss-traces] invalid configuration; using default=" + BossTraceDropApi.DefaultAmount);
                }
                BrokenWarrickMusicGuard.Install(message => LoggerInstance.Msg(message), message => LoggerInstance.Error(message));
                try
                {
                    RuntimeUnlock.Install(message => LoggerInstance.Msg(message), message => LoggerInstance.Error(message));
                }
                catch (Exception installError)
                {
                    try { BrokenWarrickMusicGuard.Dispose(); }
                    catch (Exception rollbackError) { throw new AggregateException(installError, rollbackError); }
                    throw;
                }
                _runtimeActive = true;
                WarrickPhase2TargetRepair.Install(message => LoggerInstance.Msg(message), message => LoggerInstance.Error(message));
                _phase2RepairActive = true;
                // Detailed motion sampling is disabled in the player build.
                // T-144: one try per module, in the same order. Each Install unpatches itself before
                // throwing, so a failure leaves only that module off and the next module still installs.
                // None of these modules reads another one's installed state.
                try { BossRushProgressionRepair.Install(); }
                catch (Exception progressionError)
                {
                    LoggerInstance.Error("[bossrush-progress] installation failed; native floor progression only: " + progressionError);
                }
                try { BossTraceDropRepair.Install(); }
                catch (Exception traceError)
                {
                    LoggerInstance.Error("[boss-traces] installation failed; native boss trace amount: " + traceError);
                }
                bool brokenVowInstalled = false;
                try { BrokenVowBossRepair.Install(); brokenVowInstalled = true; }
                catch (Exception brokenVowError)
                {
                    LoggerInstance.Error("[broken-vow] installation failed; native Broken Vow HUD, identity and stats: " + brokenVowError);
                }
                try { BossTracePickupDiagnostics.Install(); }
                catch (Exception pickupError)
                {
                    LoggerInstance.Error("[boss-traces/pickups] installation failed; pickup diagnostics off: " + pickupError);
                }
                try { HuskBossNameRepair.Install(); }
                catch (Exception huskError)
                {
                    LoggerInstance.Error("[husk-name] installation failed; native Husk name and overhead bar: " + huskError);
                }
                try { EchoCapRepair.Install(); }
                catch (Exception echoError)
                {
                    LoggerInstance.Error("[echo-cap] installation failed; native echo cap: " + echoError);
                }
                try
                {
                    BowgunInputRepair.Configure(BowgunWeaponClass);
                    BowgunInputRepair.Install();
                }
                catch (Exception bowgunError)
                {
                    LoggerInstance.Error("[bowgun-lb] installation failed; native bowgun input: " + bowgunError);
                }
                bool thirdInstalled = false;
                try
                {
                    ThirdTrialEntry.Install(ThirdTrialRuntime.ResolveReadyPlaylist,
                        () => ThirdTrialRuntime.Enabled && EnemyRestorationRuntime.CurrentViewsReady,
                        message => LoggerInstance.Msg(message), message => LoggerInstance.Error(message));
                    LoggerInstance.Msg("[ritual-view] early preflight before enemy restoration detours");
                    RitualViewRepair.PrepareHelpers(message => LoggerInstance.Msg(message));
                    ThirdTrialHudRepair.PrepareHelpers(message => LoggerInstance.Msg(message));
                    EnemyRestorationVoiceRepair.PrepareHelpers(message => LoggerInstance.Msg(message));
                    EnemyRestorationRuntime.Install(_baseDirectory, attachSimulationHook: false);
                    ThirdTrialRuntime.Install();
                    ThirdTrialHudRepair.Install();
                    ThirdTrialSpawning.Install(message => LoggerInstance.Msg(message), message => LoggerInstance.Error(message));
                    thirdInstalled = true;
                }
                catch (Exception thirdError)
                {
                    ThirdTrialRuntime.Fail("module installation: " + thirdError);
                    ThirdTrialHudRepair.StopWithoutUnityReads();
                    EnemyRestorationRuntime.StopWithoutUnityReads();
                    LoggerInstance.Error("[third-trial] installation failed; third route sealed: " + thirdError);
                }
                bool fourthInstalled = false;
                try
                {
                    FourthTrialEntry.Install(FourthTrialRuntime.ResolveReadyPlaylist,
                        message => LoggerInstance.Msg(message), message => LoggerInstance.Error(message));
                    FourthTrialRuntime.Install();
                    fourthInstalled = true;
                    // T-089: the Keepers floor is optional. Its failure leaves the classic one-floor route.
                    try
                    {
                        FourthKeepersRuntime.Install();
                        KeepersBossConfigRepair.InstallSimulationAndHud();
                        FourthTrialRuntime.KeepersRouteProbe = FourthKeepersRuntime.PrepareGame;
                    }
                    catch (Exception keepersError)
                    {
                        FourthTrialRuntime.KeepersRouteProbe = null;
                        FourthKeepersRuntime.StopWithoutNativeReads();
                        KeepersBossConfigRepair.StopWithoutNativeReads();
                        LoggerInstance.Error("[fourth-keepers] installation failed; fourth trial keeps the Broken Vow only route: " + keepersError);
                    }
                }
                catch (Exception fourthError)
                {
                    FourthTrialRuntime.Fail("module installation: " + fourthError);
                    FourthTrialEntry.StopWithoutUnityReads();
                    LoggerInstance.Error("[fourth-trial] installation failed; fourth route sealed: " + fourthError);
                }
                try { RitualAnimatorRepair.Install(); }
                catch (Exception animatorError)
                {
                    LoggerInstance.Error("[ritual-animator] installation failed; native offering animation: " + animatorError);
                }
                TrialRepairLog.Flush(message => LoggerInstance.Msg(message));
                bool ritualViewInstalled = false;
                try
                {
                    RitualViewRepair.Install(message => LoggerInstance.Msg(message));
                    ritualViewInstalled = true;
                }
                catch (Exception ritualViewError)
                {
                    LoggerInstance.Error("[ritual-view] installation failed; offering view repair off, later view hooks skipped: " + ritualViewError);
                }
                // The view hooks below keep their place after the offering JIT preflight and, as before,
                // install only when the ritual view repair did.
                if (ritualViewInstalled)
                {
                    try { KeepersBossConfigRepair.InstallStandbyViewHooks(); }
                    catch (Exception standbyError)
                    {
                        KeepersBossConfigRepair.StopStandbyViewHooksWithoutUnityReads();
                        LoggerInstance.Warning("[keepers-boss] standby pose view hooks unavailable: " + standbyError);
                    }
                    // Binding a Unity view installs a detour on a type used by the offering JIT preflight.
                    LoggerInstance.Msg("[broken-vow-ground] offering preflight complete; installing view hooks");
                    try { BrokenVowGroundMark.Install(); }
                    catch (Exception groundError)
                    {
                        LoggerInstance.Error("[broken-vow-ground] installation failed; ground warning off: " + groundError);
                    }
                }
                string sig = OnlineSlimmingPolicy.ComputeSignature(
                    OnlineSlimmingPolicy.ModCrucible,
                    1,
                    $"ver={NrfwPluginVersion.Value}|rt={_runtimeActive}|bv={brokenVowInstalled}|t3={thirdInstalled}|t4={fourthInstalled}");
                CrucibleOnlineGate.Configure(
                    _onlineHotSlim,
                    sig,
                    message => LoggerInstance.Msg(message),
                    message => LoggerInstance.Warning(message));
                LoggerInstance.Msg("[runtime-unlock] 本轮临时解锁；不调用完成任务或写入存档接口。先在城里测试动作，再献祭进入首Boss。");
            }
            catch (UnsupportedBuildException error)
            {
                LoggerInstance.Error(error.Message);
                if (_versionLabelText != null)
                {
                    _unsupportedBuildLabel = true;
                    _versionLabelText = VersionLabel.Format(NrfwPluginVersion.Value, null, false, "public", false, unsupportedBuild: true);
                    _versionLabelRed = true;
                }
            }
            catch (Exception error)
            {
                LoggerInstance.Error($"执行失败: {error}");
            }
            // T-042: installed last, after every hook above that did install, and outside that try so a failing
            // view/cosmetic install (ritual animator/view, ground mark, bowgun ...) cannot silently drop the crash
            // heal or the gate. They need only the build guard and the runtime unlock, the existing boundary at
            // which this mod counts as active. Each failure is isolated.
            if (_runtimeActive)
            {
                try { FloorShufflerHeal.Install(); }
                catch (Exception healError)
                {
                    FloorShufflerHeal.StopWithoutNativeReads();
                    LoggerInstance.Error("[floor-shuffler] installation failed; heal disabled: " + healError);
                }
                try { OfferingGate.Install(); }
                catch (Exception gateError)
                {
                    OfferingGate.StopWithoutNativeReads();
                    LoggerInstance.Error("[offer-gate] installation failed; vanilla offering checks only: " + gateError);
                }
            }
        }

        public override void OnUpdate()
        {
            EnemyRestorationRuntime.PumpCurrentViews();
            ThirdTrialEntry.Flush();
            FourthTrialEntry.Flush();
            BowgunInputRepair.UpdateLocalHero();
            UpdateVersionLabel();
            TrialRepairLog.Flush(message => LoggerInstance.Msg(message));
            if (_runtimeActive) RuntimeUnlock.Flush();
            if (_motionSink != null && Stopwatch.GetTimestamp() - _lastMotionHealth >= 5L * Stopwatch.Frequency)
            {
                _lastMotionHealth = Stopwatch.GetTimestamp();
                if (_motionSink.Error != null && !_motionErrorReported)
                {
                    _motionErrorReported = true;
                    LoggerInstance.Error("[boss-motion] writer stopped: " + _motionSink.Error);
                }
                if (_motionSink.DroppedCount != _lastMotionDropped)
                {
                    _lastMotionDropped = _motionSink.DroppedCount;
                    LoggerInstance.Warning("[boss-motion] dropped records=" + _lastMotionDropped);
                }
            }
        }

        public override void OnLateUpdate()
        {
            if (_phase2RepairActive) WarrickPhase2TargetRepair.Tick();
            if (_motionActive) BossMotionTrace.LateUpdate();
            BrokenVowGroundMark.Tick();
        }

        private void StartMotionTrace()
        {
            string path = Path.Combine(Path.GetFullPath(Path.Combine(_baseDirectory, "motion-logs")),
                "boss-motion-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-pid" + Process.GetCurrentProcess().Id + ".jsonl");
            try
            {
                _motionSink = new MotionTraceSink(path);
                var start = _motionSink.NewRecord("trace_started");
                start.note = "CrucibleUnlock 0.9.17-third-trial-candidate-r17; build 22928553; hook-free motion sampling; ritual/progression hooks logged separately; phase2 target repair enabled=True; per-entity action target application reported in loader log; raw/interpolated/simulation-frame/teleport unknown";
                _motionSink.TryWrite(start);
                BossMotionTrace.Install(_motionSink, message => LoggerInstance.Msg(message), message => LoggerInstance.Error(message));
                _motionActive = true;
                LoggerInstance.Msg("[boss-motion] JSONL path: " + path);
            }
            catch (Exception error)
            {
                _motionSink?.Dispose();
                _motionActive = false;
                LoggerInstance.Error("[boss-motion] logging setup failed; unlock remains active: " + error);
            }
        }

        public override void OnApplicationQuit()
        {
            _phase2RepairActive = false;
            CrucibleOnlineGate.Shutdown();
            ThirdTrialHudRepair.StopWithoutUnityReads();
            ThirdTrialEntry.StopWithoutUnityReads();
            ThirdTrialSpawning.StopWithoutNativeReads();
            ThirdTrialRuntime.StopWithoutNativeReads();
            EnemyRestorationRuntime.StopWithoutUnityReads();
            FourthTrialEntry.StopWithoutUnityReads();
            FourthTrialRuntime.StopWithoutNativeReads();
            FloorShufflerHeal.StopWithoutNativeReads();
            OfferingGate.StopWithoutNativeReads();
            ThirdTrialEntry.Flush();
            FourthTrialEntry.Flush();
            WarrickPhase2TargetRepair.StopWithoutUnityReads();
            if (_runtimeActive) RuntimeUnlock.Flush();
            if (_motionSink != null)
            {
                BossMotionTrace.StopSampling();
                var end = _motionSink.NewRecord("trace_stopped");
                end.note = "application quit; dropped=" + _motionSink.DroppedCount;
                _motionSink.TryWrite(end);
                _motionActive = false;
                _motionSink.Dispose();
                LoggerInstance.Msg("[boss-motion] written=" + _motionSink.WrittenCount + " dropped=" + _motionSink.DroppedCount + " writerError=" + (_motionSink.Error ?? "none"));
            }
            // Process exit releases the detours. Avoid touching IL2CPP during teardown.
            LoggerInstance.Msg("[session] application quit; temporary unlock ends with this process");
        }

        // ---------------- 解锁流程 ----------------

        private void RunUnlockFlow()
        {
            string mode = RuntimeMode;
            if (mode == "probe")
            {
                LoggerInstance.Msg("[unlock] mode=probe：只做探测，不解析也不调用任何解锁接口。");
                return;
            }
            if (mode != "unlock" && mode != "unlock-dry")
            {
                LoggerInstance.Error($"[unlock] 未知 mode='{RuntimeMode}'；可选 probe / unlock-dry / unlock。本次不做任何事。");
                return;
            }

            UnlockPlan plan = LoadPlan(mode);
            plan.Mode = mode;
            string markerPath = Path.Combine(_baseDirectory, MarkerFileName);
            ILog log = new MelonLog(LoggerInstance);

            LoggerInstance.Msg($"[unlock] 计划：frame={plan.Frame?.Type}.{plan.Frame?.StaticMember}[{string.Join(".", plan.Frame?.Path ?? Array.Empty<string>())}]");
            LoggerInstance.Msg($"[unlock] 计划：read={plan.Read?.Type}.{plan.Read?.Method}  write={plan.Write?.Type}.{plan.Write?.Method}  confirm_write={plan.ConfirmWrite}");
            LoggerInstance.Msg($"[unlock] 完成标记文件：{markerPath}（存在={File.Exists(markerPath)}）");

            UnlockOutcome outcome = UnlockRunner.Run(
                plan,
                AppDomain.CurrentDomain.GetAssemblies(),
                log,
                () => File.Exists(markerPath),
                () => WriteMarker(markerPath, plan));

            LoggerInstance.Msg($"[unlock] 结果：frame={outcome.FrameResolved} marked={outcome.AlreadyMarked} read={outcome.ReadSucceeded}({outcome.ReadValue}) " +
                               $"alreadyCompleted={outcome.AlreadyCompleted} writeAttempted={outcome.WriteAttempted} writeOk={outcome.WriteSucceeded} verify={outcome.VerifyValue} marker={outcome.MarkerWritten}");
            if (!string.IsNullOrEmpty(outcome.Error)) LoggerInstance.Error($"[unlock] 错误：{outcome.Error}");
        }

        private void WriteMarker(string path, UnlockPlan plan)
        {
            try
            {
                string json = JsonSerializer.Serialize(new
                {
                    written_utc = DateTime.UtcNow.ToString("o"),
                    version = NrfwPluginVersion.Value,
                    step_guid = plan.StepGuid,
                    prime_state_guid = plan.PrimeStateGuid,
                    completed_values = plan.CompletedValues,
                    note = "本文件表示第二试炼解锁已按计划处理过；删除它不会撤销游戏内进度。",
                }, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(path, json);
                LoggerInstance.Msg($"[unlock] 已写完成标记：{path}");
            }
            catch (Exception error)
            {
                LoggerInstance.Error($"[unlock] 写完成标记失败（不影响游戏内状态）：{error.Message}");
            }
        }

        private UnlockPlan LoadPlan(string mode)
        {
            string path = Path.Combine(_baseDirectory, PlanFileName);
            if (File.Exists(path))
            {
                try
                {
                    UnlockPlan loaded = JsonSerializer.Deserialize<UnlockPlan>(
                        File.ReadAllText(path),
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                    if (loaded != null)
                    {
                        LoggerInstance.Msg($"[unlock] 已读取计划文件：{path}");
                        return loaded;
                    }
                    LoggerInstance.Warning($"[unlock] 计划文件解析为空，改用内置默认值：{path}");
                }
                catch (Exception error)
                {
                    LoggerInstance.Error($"[unlock] 计划文件解析失败，改用内置默认值：{error.Message}");
                }
            }
            else
            {
                LoggerInstance.Warning($"[unlock] 未找到计划文件（{path}），使用内置默认值；内置值与当前版本是否匹配需用探测结果核对。");
            }
            return DefaultPlan(mode);
        }

        /// <summary>内置默认计划：名字来自既有逆向结论，**必须**用 probe 结果核对后再用于 unlock。</summary>
        private static UnlockPlan DefaultPlan(string mode)
        {
            return new UnlockPlan
            {
                Mode = mode,
                ConfirmWrite = false,
                StepGuid = StepGuid,
                PrimeStateGuid = PrimeStateGuid,
                CompletedValues = new[] { "2" },
                Frame = new FramePlan
                {
                    Type = "QuantumRunner",
                    StaticMember = "Default",
                    Path = new[] { "Game", "Frames", "Predicted" },
                },
                Read = new CallPlan
                {
                    Type = "Quantum.PrimeStatesAPI",
                    Method = "GetValue",
                    Args = new[] { "frame", "guid64" },
                },
                Write = new CallPlan
                {
                    Type = "Quantum.QuestAPI",
                    Method = "CompleteQuestStep",
                    Args = new[] { "frame", "guid64" },
                },
            };
        }

        // ---------------- 探测 ----------------

        private void ProbeIl2CppAssemblies()
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            LoggerInstance.Msg($"[probe] 已加载程序集 {assemblies.Length} 个");

            List<Type> allTypes = new List<Type>();
            List<string> interestingAssemblies = new List<string>();
            foreach (Assembly assembly in assemblies)
            {
                string name = assembly.GetName().Name ?? "";
                if (name.IndexOf("Quantum", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Assembly-CSharp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Il2Cpp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("CERIMAL", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    interestingAssemblies.Add(name);
                }
                allTypes.AddRange(ReflectionPlan.SafeTypes(assembly));
            }
            interestingAssemblies.Sort(StringComparer.OrdinalIgnoreCase);
            LoggerInstance.Msg($"[probe] 相关程序集: {(interestingAssemblies.Count == 0 ? "(无)" : string.Join(", ", interestingAssemblies))}");
            LoggerInstance.Msg($"[probe] 可见类型总数: {allTypes.Count}");

            foreach (string fullName in ProbeTypes)
            {
                Type found = allTypes.FirstOrDefault(t => t != null && (t.FullName == fullName || t.FullName == "Il2Cpp" + fullName));
                if (found == null)
                {
                    LoggerInstance.Warning($"[probe] {fullName} -> 未找到");
                    continue;
                }

                LoggerInstance.Msg($"[probe] {fullName} -> {found.FullName}，程序集 {found.Assembly.GetName().Name}（方法 {ReflectionPlan.SafeMethods(found).Count()} 个）");
                bool logAll = LogAllMethods.Contains(fullName);
                foreach (MethodInfo method in ReflectionPlan.SafeMethods(found))
                {
                    if (!logAll && !MethodKeywords.Any(k => method.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    LoggerInstance.Msg($"        {ReflectionPlan.Describe(method)}");
                }
            }

            List<Type> swept = allTypes
                .Where(t => t != null && t.FullName != null &&
                            SweepNameParts.Any(p => t.FullName.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToList();
            LoggerInstance.Msg($"[probe] 名字含 {string.Join("/", SweepNameParts)} 的类型 {swept.Count} 个，列出前 {Math.Min(TypeSweepLimit, swept.Count)} 个：");
            foreach (Type type in swept.Take(TypeSweepLimit))
            {
                string markers = string.Join(",", ReflectionPlan.SafeMethods(type)
                    .Where(m => m.Name.IndexOf("Complete", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                m.Name.IndexOf("Condition", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                m.Name.IndexOf("Offering", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                m.Name.IndexOf("Playlist", StringComparison.OrdinalIgnoreCase) >= 0)
                    .Select(m => m.Name)
                    .Distinct()
                    .Take(6));
                LoggerInstance.Msg($"        {type.FullName}{(markers.Length > 0 ? "   [" + markers + "]" : "")}");
            }
            if (swept.Count > TypeSweepLimit) LoggerInstance.Msg($"[probe] （其余 {swept.Count - TypeSweepLimit} 个未列出）");

            LoggerInstance.Msg("[probe] 类型探测完成。");
        }

        private void ProbeFrameAccess()
        {
            LoggerInstance.Msg("[probe/frame] 开始探测 Frame 入口（阶段二需要）");
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            List<Type> allTypes = new List<Type>();
            foreach (Assembly assembly in assemblies) allTypes.AddRange(ReflectionPlan.SafeTypes(assembly));

            foreach (string fullName in FrameEntryTypes)
            {
                Type found = allTypes.FirstOrDefault(t => t != null && (t.FullName == fullName || t.FullName == "Il2Cpp" + fullName));
                if (found == null)
                {
                    LoggerInstance.Msg($"[probe/frame] {fullName} -> 未找到");
                    continue;
                }

                LoggerInstance.Msg($"[probe/frame] {fullName} -> 程序集 {found.Assembly.GetName().Name}");
                int shown = 0;
                foreach (string line in DescribeKeyMembers(found))
                {
                    LoggerInstance.Msg($"        {line}");
                    if (++shown >= MembersPerType) { LoggerInstance.Msg("        …"); break; }
                }
            }

            List<Type> swept = allTypes
                .Where(t => t != null && t.FullName != null &&
                            RunnerSweepNameParts.Any(p => t.FullName.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToList();
            LoggerInstance.Msg($"[probe/frame] 名字含 {string.Join("/", RunnerSweepNameParts)} 的类型 {swept.Count} 个，列出前 {Math.Min(RunnerSweepLimit, swept.Count)} 个：");
            foreach (Type type in swept.Take(RunnerSweepLimit))
            {
                string statics = string.Join(",", DescribeKeyMembers(type)
                    .Where(l => l.StartsWith("static", StringComparison.Ordinal))
                    .Take(4));
                LoggerInstance.Msg($"        {type.FullName}{(statics.Length > 0 ? "   [" + statics + "]" : "")}");
            }
            if (swept.Count > RunnerSweepLimit) LoggerInstance.Msg($"[probe/frame] （其余 {swept.Count - RunnerSweepLimit} 个未列出）");

            LoggerInstance.Msg("[probe/frame] 完成。");
        }

        private static IEnumerable<string> DescribeKeyMembers(Type type)
        {
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (!RunnerMemberKeywords.Any(k => property.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                yield return $"static prop {property.Name}: {property.PropertyType.Name}";
            }
            foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (!RunnerMemberKeywords.Any(k => field.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                yield return $"static field {field.Name}: {field.FieldType.Name}";
            }
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (!RunnerMemberKeywords.Any(k => property.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                yield return $"prop {property.Name}: {property.PropertyType.Name}";
            }
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (!RunnerMemberKeywords.Any(k => method.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                yield return $"static {ReflectionPlan.Describe(method)}";
            }
        }
    }
}
