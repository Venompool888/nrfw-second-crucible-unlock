using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using MelonLoader;

[assembly: MelonInfo(typeof(CrucibleUnlock.ModMain), "Crucible Unlock", "0.11.4-t176.1", "NRFW research", "")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace CrucibleUnlock
{
    /// <summary>
    /// 第二试炼解锁 mod。
    ///
    /// 正式版固定 runtime-unlock：校验版本后覆盖第二试炼的两处完成状态读取，退出游戏即失效。
    /// 已验收修复固定启用，详细位移采样关闭；玩家只配置 Boss 痕迹数量。
    /// 旧 mode / 修复开关 / 弩枪类别配置不再读取，也不改写或删除。
    ///
    /// 旧持久写入代码保留供研究，但本版本入口不执行 unlock / unlock-dry。
    ///
    /// 核心逻辑在 ReflectionPlan.cs / UnlockRunner.cs，与加载器和游戏类型解耦，可用 selftest.ps1 离线验证。
    /// </summary>
    public class ModMain : MelonMod
    {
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
        private MelonPreferences_Entry<bool> _enableArenaF1;
        private MelonPreferences_Entry<bool> _enableHiddenBoons;
        private MelonPreferences_Entry<bool> _enableSkipFloorBoons;
        private MelonPreferences_Entry<bool> _enableFifthTrial;
        private MelonPreferences_Entry<bool> _enableFourthKeepers;
        private MelonPreferences_Entry<bool> _enableKeepersCoordinator;
        private MelonPreferences_Entry<bool> _enableBountyElitesExpansion;
        private MelonPreferences_Entry<bool> _restoreInquisitorBruiserBody;
        private MelonPreferences_Entry<bool> _restoreDeadTideBruiserBody;
        private MelonPreferences_Entry<bool> _enableDualGroupChallenge;
        private MelonPreferences_Entry<bool> _enableDualGroupHotkeys;
        private MotionTraceSink _motionSink;
        private bool _motionActive;
        private long _lastMotionHealth;
        private bool _motionErrorReported;
        private long _lastMotionDropped;
        private string _baseDirectory;
        private bool _runtimeActive;
        private bool _phase2RepairActive;

        public override void OnInitializeMelon()
        {
            MelonPreferences_Category category = MelonPreferences.CreateCategory(CategoryId, "Crucible Unlock");
            _bossTraceDropAmount = category.CreateEntry("boss_trace_drop_amount", BossTraceDropApi.DefaultAmount,
                "第二试炼 Boss 痕迹掉落数量", "每个 Boss 原生痕迹掉落基数，0关闭，允许0至1000；多人修正沿用原生规则；重启生效");
            _enableArenaF1 = category.CreateEntry("enable_arena_f1", true,
                "激活隐藏试炼房 infiniteDungeonArenaF1", "运行期将 ArenaF1 FloorType 从 Unknown(0) 修正为 Arena(2)，回归试炼随机池；重启生效");
            _enableHiddenBoons = category.CreateEntry("enable_hidden_boons", true,
                "启用实证真逻辑 Weight=0 试炼回声", "恢复 13 条实证带真实载荷的核心/复活试炼回声权重，绝不启用空壳 NYI/POC；重启生效");
            _enableSkipFloorBoons = category.CreateEntry("enable_skip_floor_boons", true,
                "启用安全跳层/直达试炼回声", "恢复 5 条经边界核查的 SkipRooms 回声权重（不含无边界 SetNextRoom 回声）；重启生效");
            _enableFifthTrial = category.CreateEntry("enable_fifth_trial", true,
                "解锁第五试炼 BossHorde（7-Boss 车轮战）", "运行期解锁第五尊雕像并启用 BossHorde 波次诊断与可重复游玩保护；重启生效");
            _enableFourthKeepers = category.CreateEntry("enable_fourth_keepers", true,
                "第四试炼 · 守誓者议会", "离线挖掘副本中先挑战守誓者三人，再挑战背誓人。关闭后直通背誓人。重启生效");
            _enableKeepersCoordinator = category.CreateEntry("enable_keepers_coordinator", false,
                "守誓者协同器资源检查", "仅注册旧测试协同器并检查依赖。第四试炼使用独立设置。重启生效");
            _enableBountyElitesExpansion = category.CreateEntry("enable_bounty_elites_expansion", false,
                "[考古/占位] 冥使/血红悬赏精英元数据核验", "[考古/占位] 仅核验冥使 (ReaperHammer) 与血红 (TheRedKnife) QDB 资产完整性，当前尚未注入刷怪表；重启生效");
            _restoreInquisitorBruiserBody = category.CreateEntry("restore_inquisitor_bruiser_body", true,
                "复原 3-1 巨锤审判者红袍原身", "运行时从官方武器预览引用只读提取 bruiserInquisitorVariantViewBase 并做同骨架蒙皮重定向；关闭或异常时局部回退原貌");
            _restoreDeadTideBruiserBody = category.CreateEntry("restore_dead_tide_bruiser_body", true,
                "复原 7-1 巨斧死潮壮汉渔夫原身", "运行时从官方武器预览引用只读提取 bruiserDeadTideVariantBase 并做同骨架蒙皮重定向；关闭或异常时局部回退原貌");
            _enableDualGroupChallenge = category.CreateEntry("enable_dual_group_challenge", false,
                "[可选/默认关] 挖掘线双组挑战遭遇（Group A 双盾 / Group B 弓手+太刀）", "默认关闭；仅离线挖掘模式 ready 且单人验证帧启用，需单体通过后依次解锁，无持久掉落与额外奖励；重启生效");
            _enableDualGroupHotkeys = category.CreateEntry("dual_group_challenge_hotkeys", true,
                "双组挑战遭遇组合快捷键（Ctrl+Shift+1/2/0）", "仅在 enable_dual_group_challenge=true 时生效：Ctrl+Shift+1 发起/重试 A 组，Ctrl+Shift+2 发起/重试 B 组，Ctrl+Shift+0 安全退出清场；不占用 F6-F11");
            _baseDirectory = Path.GetDirectoryName(typeof(ModMain).Assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory;

            LoggerInstance.Msg("=====================================================");
            var metadata = typeof(ModMain).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToArray();
            string Read(string key) => metadata.FirstOrDefault(a => a.Key == key)?.Value ?? "unknown";
            LoggerInstance.Msg($"[nrfw-build] plugin={Info.Name} version={Info.Version} line={Read("NrfwLine")} " +
                $"branch={Read("GitBranch")} commit={Read("GitCommit")}");
            LoggerInstance.Msg($"MelonLoader: {typeof(MelonMod).Assembly.GetName().Version}");
            LoggerInstance.Msg($"CLR: {Environment.Version}  64bit={Environment.Is64BitProcess}");
            LoggerInstance.Msg($"mode = {RuntimeMode}（内置）   目录 = {_baseDirectory}");
            LoggerInstance.Msg("guard_broken_warrick_music = True（内置）");
            LoggerInstance.Msg("trace_boss_motion = False（内置）");
            LoggerInstance.Msg("third_trial = True（内置；7房双怪搭配，14种恢复敌人；沿用正式版固定修复）");
            LoggerInstance.Msg($"fourth_trial = True; fourth_keepers={_enableFourthKeepers.Value}; broken_vow_complete=True");
            LoggerInstance.Msg($"t050_expansion: arena_f1={_enableArenaF1.Value}; hidden_boons={_enableHiddenBoons.Value}; skip_boons={_enableSkipFloorBoons.Value}; fifth_trial={_enableFifthTrial.Value}; keepers={_enableKeepersCoordinator.Value}; bounty_elites={_enableBountyElitesExpansion.Value}; dual_challenge={_enableDualGroupChallenge.Value}");
            LoggerInstance.Msg($"bruiser_body_restoration: inquisitor_bruiser={_restoreInquisitorBruiserBody.Value}");
            LoggerInstance.Msg($"dead_tide_bruiser_body_restoration: dead_tide_bruiser={_restoreDeadTideBruiserBody.Value}");
            LoggerInstance.Msg("repair_warrick_phase2_target = True（内置）");
            LoggerInstance.Msg("repair_bossrush_progression = True; repair_ritual_animator = True（内置）");
            LoggerInstance.Msg($"boss_trace_drop_amount = {_bossTraceDropAmount.Value}");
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
                BossRushProgressionRepair.Install();
                BossTraceDropRepair.Install();
                BrokenVowBossRepair.Install();
                BossTracePickupDiagnostics.Install();
                HuskBossNameRepair.Install();
                EchoCapRepair.Install();
                BowgunInputRepair.Configure(BowgunWeaponClass);
                BowgunInputRepair.Install();
                try
                {
                    ThirdTrialEntry.Install(ThirdTrialRuntime.ResolveReadyPlaylist,
                        () => ThirdTrialRuntime.Enabled && EnemyRestorationRuntime.CurrentViewsReady,
                        message => LoggerInstance.Msg(message), message => LoggerInstance.Error(message));
                    LoggerInstance.Msg("[ritual-view] early preflight before enemy restoration detours");
                    RitualViewRepair.PrepareHelpers(message => LoggerInstance.Msg(message));
                    ThirdTrialHudRepair.PrepareHelpers(message => LoggerInstance.Msg(message));
                    EnemyRestorationVoiceRepair.PrepareHelpers(message => LoggerInstance.Msg(message));
                    EnemyRestorationBruiserBodyRepair.Configure(new BruiserBodyConfig
                    {
                        RestoreInquisitorBruiserBody = _restoreInquisitorBruiserBody.Value,
                    });
                    EnemyRestorationDeadTideBruiserRepair.Configure(new DeadTideBruiserBodyConfig
                    {
                        RestoreDeadTideBruiserBody = _restoreDeadTideBruiserBody.Value,
                    });
                    EnemyRestorationRuntime.Install(_baseDirectory, attachSimulationHook: false);
                    ThirdTrialRuntime.Install();
                    ThirdTrialHudRepair.Install();
                    ThirdTrialSpawning.Install(message => LoggerInstance.Msg(message), message => LoggerInstance.Error(message));
                }
                catch (Exception thirdError)
                {
                    ThirdTrialRuntime.Fail("module installation: " + thirdError);
                    ThirdTrialHudRepair.StopWithoutUnityReads();
                    EnemyRestorationRuntime.StopWithoutUnityReads();
                    LoggerInstance.Error("[third-trial] installation failed; third route sealed: " + thirdError);
                }
                try
                {
                    FourthTrialEntry.Install(FourthTrialRuntime.ResolveReadyPlaylist,
                        message => LoggerInstance.Msg(message), message => LoggerInstance.Error(message));
                    FourthTrialRuntime.Install();
                    if (_enableFourthKeepers.Value)
                    {
                        try
                        {
                            FourthKeepersRuntime.Install();
                            KeepersBossConfigRepair.InstallSimulationAndHud();
                        }
                        catch (Exception error)
                        {
                            FourthKeepersRuntime.StopWithoutNativeReads();
                            LoggerInstance.Error("[fourth-keepers] installation failed; keeping Broken Vow direct: " + error);
                        }
                    }
                }
                catch (Exception fourthError)
                {
                    FourthTrialRuntime.Fail("module installation: " + fourthError);
                    FourthTrialEntry.StopWithoutUnityReads();
                    LoggerInstance.Error("[fourth-trial] installation failed; fourth route sealed: " + fourthError);
                }
                try
                {
                    var expansionConfig = new CrucibleExpansionConfig
                    {
                        EnableArenaF1 = _enableArenaF1.Value,
                        EnableHiddenBoons = _enableHiddenBoons.Value,
                        EnableSkipFloorBoons = _enableSkipFloorBoons.Value,
                        EnableFifthTrial = _enableFifthTrial.Value,
                        EnableKeepersCoordinator = _enableKeepersCoordinator.Value,
                        EnableBountyElitesExpansion = _enableBountyElitesExpansion.Value,
                    };
                    CrucibleExpansionRuntime.Configure(expansionConfig);
                    CrucibleExpansionRuntime.Install();
                    if (expansionConfig.EnableFifthTrial)
                    {
                        FifthTrialEntry.Install(CrucibleExpansionRuntime.ResolveReadyFifthPlaylist,
                            message => LoggerInstance.Msg(message), message => LoggerInstance.Error(message));
                    }
                }
                catch (Exception expansionError)
                {
                    CrucibleExpansionRuntime.Fail("module installation: " + expansionError);
                    FifthTrialEntry.StopWithoutUnityReads();
                    LoggerInstance.Error("[crucible-expansion] installation failed; expansion sealed: " + expansionError);
                }
                try
                {
                    var dualConfig = new DualGroupChallengeConfig
                    {
                        Enabled = _enableDualGroupChallenge.Value,
                        EnableHotkeys = _enableDualGroupHotkeys.Value,
                    };
                    DualGroupChallengeRuntime.Install(dualConfig);
                }
                catch (Exception dualError)
                {
                    DualGroupChallengeRuntime.StopWithoutNativeReads();
                    LoggerInstance.Error("[dual-challenge] installation failed (baseline unaffected): " + dualError);
                }
                RitualAnimatorRepair.Install();
                TrialRepairLog.Flush(message => LoggerInstance.Msg(message));
                RitualViewRepair.Install(message => LoggerInstance.Msg(message));
                if (FourthKeepersRuntime.Installed)
                {
                    try { KeepersBossConfigRepair.InstallStandbyViewHooks(); }
                    catch (Exception error)
                    {
                        KeepersBossConfigRepair.StopStandbyViewHooksWithoutUnityReads();
                        LoggerInstance.Warning("[fourth-keepers] standby poses unavailable: " + error);
                    }
                }
                // Binding a Unity view installs a detour on a type used by the offering JIT preflight.
                LoggerInstance.Msg("[broken-vow-ground] offering preflight complete; installing view hooks");
                BrokenVowGroundMark.Install();
                LoggerInstance.Msg("[runtime-unlock] 本轮临时解锁；不调用完成任务或写入存档接口。先在城里测试动作，再献祭进入首Boss。");
            }
            catch (Exception error)
            {
                LoggerInstance.Error($"执行失败: {error}");
            }
        }

        public override void OnUpdate()
        {
            EnemyRestorationRuntime.PumpCurrentViews();
            ThirdTrialEntry.Flush();
            FourthTrialEntry.Flush();
            FifthTrialEntry.Flush();
            BowgunInputRepair.UpdateLocalHero();
            DualGroupChallengeRuntime.TickMainThread();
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
            ThirdTrialHudRepair.StopWithoutUnityReads();
            ThirdTrialEntry.StopWithoutUnityReads();
            ThirdTrialSpawning.StopWithoutNativeReads();
            ThirdTrialRuntime.StopWithoutNativeReads();
            EnemyRestorationRuntime.StopWithoutUnityReads();
            FourthTrialEntry.StopWithoutUnityReads();
            FourthTrialRuntime.StopWithoutNativeReads();
            FourthKeepersRuntime.StopWithoutNativeReads();
            FifthTrialEntry.StopWithoutUnityReads();
            CrucibleExpansionRuntime.StopWithoutNativeReads();
            DualGroupChallengeRuntime.StopWithoutNativeReads();
            ThirdTrialEntry.Flush();
            FourthTrialEntry.Flush();
            FifthTrialEntry.Flush();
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
                    version = "0.4.0",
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
