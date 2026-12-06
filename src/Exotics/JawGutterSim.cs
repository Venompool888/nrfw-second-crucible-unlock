using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace NRFWExotics
{
    internal readonly record struct JawGutterVisualSnapshot(
        ulong HeroRaw,
        ulong ItemRaw,
        ulong TargetRaw,
        long ActionGuid,
        int RequestId,
        HookshotPhase Phase,
        double PhaseT,
        double ElapsedSec,
        HookshotPullMode PullMode,
        double HookX,
        double HookY,
        double HookZ,
        double TargetX,
        double TargetY,
        double TargetZ,
        double HeroX,
        double HeroY,
        double HeroZ,
        double SpinAngleRad);

    public sealed partial class ExoticsMod
    {
        private static readonly object JawGutterSync = new();
        private static readonly Dictionary<ulong, JawGutterExecState> JawGutterExecStates = new();
        private static readonly Dictionary<ulong, JawGutterVisualSnapshot> JawGutterSnapshots = new();
        private static readonly Dictionary<long, ActionData> JawGutterPublishedActions = new();
        private static readonly List<EntityRef> JawGutterHeroes = new();
        private static readonly List<HookshotCandidate> JawGutterCandidates = new();
        private static Il2CppSystem.Collections.Generic.List<EntityRef> _jgScanBuffer;

        private static int _jgHeroIdx = -1;
        private static int _jgActionIdx = -1;
        private static int _jgTransformIdx = -1;
        private static int _jgNpcAttachIdx = -1;
        private static int _jgProjectileIdx = -1;
        private static int _jgWeaponCompIdx = -1;
        private static bool _jgIndicesResolved;
        private static int _jgLastHeroScanFrame = -999;

        private static bool _jawGutterSimDisabled;
        private static int _jawGutterSimErrors;

        private sealed class JawGutterExecState
        {
            public long ActionGuid;
            public int RequestId;
            public double StartTimeSec;
            public ulong TargetRaw;
            public HookshotPullMode PullMode;
            public bool PullInitialized;
            public bool HookDamageApplied;
            public double MoverStartX;
            public double MoverStartY;
            public double MoverStartZ;
            public double DestX;
            public double DestY;
            public double DestZ;
            public double HookX;
            public double HookY;
            public double HookZ;
            public double LastTargetX;
            public double LastTargetY;
            public double LastTargetZ;
            public readonly HashSet<ulong> ReflectedProjectiles = new();
            public readonly Dictionary<ulong, double> SpinHitCooldowns = new();
        }

        private static FP ToFP(double v) => new() { RawValue = (long)Math.Round(v * 65536.0) };
        private static double FromFP(FP fp) => fp.RawValue / 65536.0;

        internal static bool TryGetJawGutterVisualSnapshot(ulong heroRaw, out JawGutterVisualSnapshot snap)
        {
            lock (JawGutterSync)
                return JawGutterSnapshots.TryGetValue(heroRaw, out snap);
        }

        internal static bool TryGetPublishedJawGutterAction(long guidValue, out ActionData action)
        {
            lock (JawGutterSync)
                return JawGutterPublishedActions.TryGetValue(guidValue, out action) && action != null;
        }

        internal static void ResetJawGutterSim()
        {
            lock (JawGutterSync)
            {
                JawGutterExecStates.Clear();
                JawGutterSnapshots.Clear();
                JawGutterPublishedActions.Clear();
            }
            JawGutterHeroes.Clear();
            JawGutterCandidates.Clear();
            _jgScanBuffer = null;
            _jgLastHeroScanFrame = -999;
            _jawGutterSimDisabled = false;
            _jawGutterSimErrors = 0;
        }

        private static void EnsureJawGutterComponentIndices()
        {
            if (_jgIndicesResolved) return;
            _jgHeroIdx = ComponentTypeId.GetComponentIndex("HeroComponent");
            _jgActionIdx = ComponentTypeId.GetComponentIndex("ActionComponent");
            _jgTransformIdx = ComponentTypeId.GetComponentIndex("TransformComponent");
            _jgNpcAttachIdx = ComponentTypeId.GetComponentIndex("NpcAttachmentComponent");
            _jgProjectileIdx = ComponentTypeId.GetComponentIndex("ProjectileComponent");
            _jgWeaponCompIdx = ComponentTypeId.GetComponentIndex("WeaponComponent");
            _jgIndicesResolved = true;
        }

        // ---- Module A1 (T-153): Jaw Gutter Complete Restoration -------------------------------

        private static void PatchJawGutterFullPrefix(Frame f)
        {
            if (!_config.EnableJawGutterRestoration)
            {
                Write("module-A jawGutter SKIPPED: disabled by config");
                return;
            }

            var weapon = Asset<WeaponStaticData>(f, ExoticsPolicy.JawGutterItemGuid);
            if (weapon == null)
            {
                Write("WARN missing jawGutter WeaponStaticData");
                return;
            }

            // 1. Bind shipped lightShieldBlockData so LT/Right-Click triggers HeroPlagueWhipView lasso block + parry.
            bool blockBound = false;
            var blockAsset = Asset<WeaponBlockData>(f, JawGutterPolicy.LightShieldBlockDataGuid);
            if (blockAsset != null)
            {
                weapon.Block = new AssetRefWeaponBlockData { Id = new AssetGuid(JawGutterPolicy.LightShieldBlockDataGuid) };
                blockBound = weapon.Block.Id.Value == JawGutterPolicy.LightShieldBlockDataGuid;
            }

            // 2. Repair missing spawn entity (3335164190140140999 -> 1999764700697118155 tentaclePopupEntityData)
            //    on both shipped hook tentacle actions, plus animations/Focus cost/damage.
            bool tentacle2Repaired = RepairShippedTentacleAction(f, ExoticsPolicy.JawGutterSkill2Guid, "jawGutter_skill2", isSlamAction: true);
            bool tentacle1Repaired = RepairShippedTentacleAction(f, ExoticsPolicy.JawGutterSkill1Guid, "jawGutter_skill1", isSlamAction: false);

            // 3. Publish dynamic Hookshot Pull/Grapple and Reflect Spin actions before patching selection map.
            bool hookshotReady = _config.EnableJawGutterHookshot &&
                EnsurePublishedJawGutterAction(
                    f,
                    JawGutterPolicy.HookshotActionGuid,
                    "NRFW/Exotics/JawGutter/HookshotAction",
                    "jawGutter_hookshot",
                    JawGutterPolicy.CastLassoAnimGuid,
                    JawGutterPolicy.FocusCostHookshot,
                    startFrames: 16,
                    activeFrames: 21,
                    recoveryFrames: 17,
                    damageBase: JawGutterPolicy.HookshotBaseDamage,
                    poiseBase: JawGutterPolicy.HookshotPoiseDamage,
                    visualType: JawGutterPolicy.DamageVisualSlashHeavy);

            bool reflectReady = _config.EnableJawGutterReflect &&
                EnsurePublishedJawGutterAction(
                    f,
                    JawGutterPolicy.ReflectActionGuid,
                    "NRFW/Exotics/JawGutter/ReflectAction",
                    "jawGutter_reflect",
                    JawGutterPolicy.ShieldSpecialMultiHitAnimGuid,
                    JawGutterPolicy.FocusCostReflect,
                    startFrames: 9,
                    activeFrames: 72,
                    recoveryFrames: 8,
                    damageBase: JawGutterPolicy.SpinPulseDamage,
                    poiseBase: JawGutterPolicy.SpinPulsePoise,
                    visualType: JawGutterPolicy.DamageVisualSlashHeavy);

            // 4. Build enabled special rune list (at most 3 skills, filtering to published/enabled ones).
            var plannedSpecials = new List<long>(3);
            foreach (long guid in JawGutterPolicy.BuildEnabledJawGutterSpecials(_config))
            {
                if (guid == JawGutterPolicy.HookshotActionGuid && !hookshotReady) continue;
                if (guid == JawGutterPolicy.ReflectActionGuid && !reflectReady) continue;
                if (guid == ExoticsPolicy.JawGutterSkill2Guid && !tentacle2Repaired) continue;
                if (Asset<ActionData>(f, guid) != null || f.DynamicAssetDB.FindAsset(new AssetGuid(guid)) != null)
                    plannedSpecials.Add(guid);
            }
            if (plannedSpecials.Count == 0)
                plannedSpecials.Add(ExoticsPolicy.JawGutterSkill2Guid);

            long comboAction = hookshotReady ? JawGutterPolicy.HookshotActionGuid : ExoticsPolicy.JawGutterSkill2Guid;

            // T-074: patch shipped selection with snapshot/verify/rollback; never alter weapon.UpgradeTemplate (stays 0).
            if (!ApplyShippedSelectionPatch(f, "jawGutter", ExoticsPolicy.JawGutterActionsGuid, ExoticsPolicy.JawGutterItemGuid, new[]
                {
                    (ArmamentActionType.Specials, plannedSpecials.ToArray()),
                    (ArmamentActionType.NormalCombos, new[] { comboAction }),
                    (ArmamentActionType.Parries, new[] { ExoticsPolicy.SmallShieldParryActionGuid }),
                }))
            {
                Write("module-A jawGutter SKIPPED: shipped action selection left vanilla");
                return;
            }

            weapon.ThomasApproved = true;
            weapon.CanBeDropped = true;
            weapon.CanBeSold = true;
            weapon.AllowOffhandSpecials = true;

            Write("module-A jawGutter patched block=" + blockBound +
                  " tentacle2=" + tentacle2Repaired + " tentacle1=" + tentacle1Repaired +
                  " hookshot=" + hookshotReady + " reflect=" + reflectReady +
                  " specials=" + plannedSpecials.Count);
        }

        private static bool RepairShippedTentacleAction(Frame f, long actionGuid, string label, bool isSlamAction)
        {
            var action = Asset<ActionData>(f, actionGuid);
            if (action == null)
            {
                Write("WARN jawGutter missing tentacle ActionData " + actionGuid);
                return false;
            }

            int fixedSpawns = 0;
            var spawns = action.TimelineData?.SpawnEntityEvents;
            if (spawns != null)
            {
                for (int i = 0; i < spawns.Count; ++i)
                {
                    var ev = spawns[i];
                    if (ev == null) continue;
                    long cur = ev.entityToSpawn.Id.Value;
                    long rep = JawGutterPolicy.ResolveReplacementSpawnEntityGuid(cur);
                    if (rep != cur)
                    {
                        ev.entityToSpawn = new AssetRefEntityData { Id = new AssetGuid(rep) };
                        ++fixedSpawns;
                    }
                    if (isSlamAction)
                    {
                        ev.spawnTime = ToFP(JawGutterPolicy.TentacleSpawnTimeSeconds);
                        if (ev.unspawnTime.RawValue > 0 && ev.unspawnTime.RawValue <= ev.spawnTime.RawValue)
                            ev.unspawnTime = ToFP(JawGutterPolicy.TentacleActionDurationSeconds);
                    }
                }
            }

            bool animOk = RepairEmptyActionAnimations(
                f,
                actionGuid,
                ExoticsPolicy.PlagueRetchActionGuid,
                isSlamAction ? ExoticsPolicy.ActionArchetypeCombo : ExoticsPolicy.ActionArchetypeAoE,
                label);

            EnsureJawGutterActionFocusCost(action, JawGutterPolicy.FocusCostTentacle, label);
            action.ActionType = ActionType.Melee | ActionType.Special;
            action.CostType = ActionCostType.Special;

            var dmgCfg = action.DamageConfig;
            if (dmgCfg != null && dmgCfg.Damage.BaseDamage.RawValue <= 0 && dmgCfg.Damage.DamagePercentageModifier.RawValue <= 0)
            {
                var d = dmgCfg.Damage;
                d.BaseDamage = ToFP(24.0);
                d.DamagePercentageModifier = FP._1;
                d.VisualType = (DamageVisualType)JawGutterPolicy.DamageVisualPlague;
                dmgCfg.Damage = d;
            }

            var segs = action.Segments;
            if (segs != null && segs.Count >= 3)
            {
                int totalFrames = segs[0].FrameCount + segs[1].FrameCount + segs[2].FrameCount;
                if (totalFrames <= 0)
                {
                    segs[0].FrameCount = 30; segs[0].RetimingFrames = 0;
                    segs[1].FrameCount = 35; segs[1].RetimingFrames = 0;
                    segs[2].FrameCount = 34; segs[2].RetimingFrames = 0;
                }
            }

            Write("jawGutter tentacle repaired " + label + " spawnsFixed=" + fixedSpawns + " anim=" + animOk);
            return fixedSpawns > 0 || animOk;
        }

        private static bool EnsurePublishedJawGutterAction(
            Frame f,
            long actionGuidValue,
            string path,
            string label,
            long animGuid,
            int focusCost,
            int startFrames,
            int activeFrames,
            int recoveryFrames,
            float damageBase,
            float poiseBase,
            int visualType)
        {
            var guid = new AssetGuid(actionGuidValue);
            var existing = f.DynamicAssetDB.FindAsset(guid)?.TryCast<ActionData>();
            if (existing != null)
            {
                lock (JawGutterSync)
                    JawGutterPublishedActions[actionGuidValue] = existing;
                return true;
            }

            var template = Asset<ActionData>(f, ExoticsPolicy.JawGutterSkill2Guid);
            var serializer = f.Context?.AssetSerializer;
            if (template == null || serializer == null)
            {
                Write("WARN jawGutter missing template or serializer for " + label);
                return false;
            }

            try
            {
                var bytes = IAssetSerializerExtensions.AssetToByteArray(serializer, template);
                var copies = IAssetSerializerExtensions.AssetsFromByteArray(serializer, bytes);
                var copy = copies != null && copies.Length == 1 ? copies[0]?.TryCast<ActionData>() : null;
                if (copy == null || copy.Pointer == template.Pointer)
                {
                    Write("WARN jawGutter clone failed for " + label);
                    return false;
                }

                // DynamicAssetDB.AddAsset requires asset.Guid == default and assigns guid itself.
                copy.Guid = default;
                copy.Path = path;
                copy.Conditions = new Il2CppReferenceArray<ActionExecutionCondition>(0);
                copy.ActionType = ActionType.Melee | ActionType.Special;
                copy.ActionArchetype = (ActionArchetype)ExoticsPolicy.ActionArchetypeBasic;
                copy.CostType = ActionCostType.Special;

                var tl = copy.TimelineData;
                if (tl != null)
                {
                    tl.WeaponColliders?.Clear();
                    tl.SpawnEntityEvents?.Clear();
                    tl.SpawnMinionEvents?.Clear();
                    tl.ProjectileEvents?.Clear();
                    tl.SpecialEffectEvents?.Clear();

                    double totalSec = (startFrames + activeFrames + recoveryFrames) / 60.0;
                    FP totalFp = ToFP(totalSec);
                    tl.Duration = totalFp;

                    if (tl.Sections != null)
                    {
                        tl.Sections.Clear();
                        tl.Sections.Add(MakeJawGutterSection(QuantumActionSectionId.AllowActionQueueing, ToFP(totalSec * 0.72), totalFp));
                        tl.Sections.Add(MakeJawGutterSection(QuantumActionSectionId.InterruptibleByMovement, ToFP(totalSec * 0.80), totalFp));
                        tl.Sections.Add(MakeJawGutterSection(QuantumActionSectionId.InterruptibleByAll, ToFP(totalSec * 0.88), totalFp));
                    }
                }

                var segs = copy.Segments;
                if (segs != null && segs.Count >= 3)
                {
                    // Do not assign seg.DurationTime: native setter truncates FrameCount.
                    segs[0].FrameCount = startFrames; segs[0].RetimingFrames = 0;
                    segs[1].FrameCount = activeFrames; segs[1].RetimingFrames = 0;
                    segs[2].FrameCount = recoveryFrames; segs[2].RetimingFrames = 0;
                }

                if (copy.Animations != null && copy.Animations.Count > 0 && animGuid > 0)
                {
                    var animRef = new AssetRefQuantumAnimationData { Id = new AssetGuid(animGuid) };
                    int totalFrames = startFrames + activeFrames + recoveryFrames;
                    for (int i = 0; i < copy.Animations.Count; ++i)
                    {
                        var aa = copy.Animations[i];
                        if (aa == null) continue;
                        aa.Animation = animRef;
                        aa.FrameCount = totalFrames;
                    }
                }

                var dmgCfg = copy.DamageConfig;
                if (dmgCfg != null)
                {
                    var d = dmgCfg.Damage;
                    d.BaseDamage = ToFP(damageBase);
                    d.DamagePercentageModifier = FP._1;
                    d.BasePoiseOffset = ToFP(poiseBase);
                    d.PoisePercentageModifier = FP._1;
                    d.VisualType = (DamageVisualType)visualType;
                    dmgCfg.Damage = d;
                }

                EnsureJawGutterActionFocusCost(copy, focusCost, label);

                f.AddAsset(copy, guid);
                if (f.DynamicAssetDB.FindAsset(guid)?.Pointer != copy.Pointer || copy.Guid.Value != guid.Value)
                {
                    Write("WARN jawGutter AddAsset readback failed for " + label);
                    return false;
                }

                lock (JawGutterSync)
                    JawGutterPublishedActions[actionGuidValue] = copy;

                Write("jawGutter published " + label + " guid=" + actionGuidValue + " focus=" + focusCost);
                return true;
            }
            catch (Exception ex)
            {
                Write("WARN jawGutter publish failed for " + label + ": " + ex.Message);
                return false;
            }
        }

        private static ActionSection2 MakeJawGutterSection(QuantumActionSectionId id, FP start, FP end) => new()
        {
            Id = id,
            Start = start,
            End = end,
            WindowsStartTime = start,
            WindowEndTime = end,
            Mask = ActionType.Everything,
        };

        private static void EnsureJawGutterActionFocusCost(ActionData action, int focusAmount, string label)
        {
            var cost = action.Cost;
            var helpers = cost?.Costs;
            if (helpers != null && helpers.Length > 0 && helpers[0] != null)
            {
                helpers[0].Resource = Il2Cpp.ResourceType.Focus;
                if (helpers[0].Entries != null && helpers[0].Entries.Count > 0)
                {
                    var e = helpers[0].Entries[0];
                    e.Mode = CostMode.Flat;
                    e.Amount = new FP { RawValue = ExoticsPolicy.FocusAmountToFpRaw(focusAmount) };
                    helpers[0].Entries[0] = e;
                    return;
                }
            }

            if (action.AdditionalCost?.Costs != null && action.AdditionalCost.Costs.Length > 0)
            {
                var source = action.AdditionalCost;
                var addHelpers = source.Costs;
                if (addHelpers != null && addHelpers.Length > 0 && addHelpers[0]?.Entries != null && addHelpers[0].Entries.Count > 0)
                {
                    var helper = addHelpers[0];
                    helper.Resource = Il2Cpp.ResourceType.Focus;
                    var e = helper.Entries[0];
                    e.Mode = CostMode.Flat;
                    e.Amount = new FP { RawValue = ExoticsPolicy.FocusAmountToFpRaw(focusAmount) };
                    helper.Entries[0] = e;
                    action.Cost = source;
                    action.AdditionalCost = new MultiHeroActionCostHelper { Costs = new Il2CppReferenceArray<HeroActionCostHelper>(0) };
                }
            }
        }

        // ---- Runtime Simulation Tick (Hookshot Pull / Boss Grapple + Reflect Spin) -------------

        private static unsafe void TickJawGutterSim(Frame f)
        {
            if (_jawGutterSimDisabled || f == null || !f.IsVerified || !_config.EnableJawGutterRestoration)
                return;

            try
            {
                EnsureJawGutterComponentIndices();
                if (_jgHeroIdx <= 0 || _jgActionIdx <= 0 || _jgTransformIdx <= 0)
                    return;

                _jgScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();

                bool needFullEntityRefresh = f.Number - _jgLastHeroScanFrame >= 15 || JawGutterHeroes.Count == 0;
                if (needFullEntityRefresh)
                {
                    _jgScanBuffer.Clear();
                    f.GetAllEntityRefs(_jgScanBuffer);
                    JawGutterHeroes.Clear();
                    for (int i = 0; i < _jgScanBuffer.Count; ++i)
                    {
                        var e = _jgScanBuffer[i];
                        if (e.IsValid && f.Has(e, _jgHeroIdx) && f.Has(e, _jgActionIdx) && f.Has(e, _jgTransformIdx))
                            JawGutterHeroes.Add(e);
                    }
                    _jgLastHeroScanFrame = f.Number;
                }

                double nowSec = f.Number * FromFP(f.DeltaTime);
                bool worldEntitiesCollected = needFullEntityRefresh;

                for (int h = 0; h < JawGutterHeroes.Count; ++h)
                {
                    var hero = JawGutterHeroes[h];
                    if (!hero.IsValid || !f.Exists(hero) || !f.Has(hero, _jgActionIdx) || !f.Has(hero, _jgTransformIdx))
                        continue;

                    var offhand = EquipmentAPI.GetEquippedOffhand(f, hero);
                    var armament = offhand.IsValid ? ArmamentAPI.TryGetRuntimeArmament(f, offhand) : null;
                    if (armament == null || armament.Id.Value != ExoticsPolicy.JawGutterArmamentGuid)
                    {
                        ClearHeroJawGutterState(hero.Raw);
                        continue;
                    }

                    EnsureJawGutterStaticRuneSlots(f, hero, offhand);

                    var actions = (ActionComponent*)f.GetPointer(hero, _jgActionIdx);
                    var heroTf = (TransformComponent*)f.GetPointer(hero, _jgTransformIdx);
                    if (actions == null || heroTf == null)
                    {
                        ClearHeroJawGutterState(hero.Raw);
                        continue;
                    }

                    long actionGuid = actions->ActionLayerData.Id.Value;
                    bool isHookshot = _config.EnableJawGutterHookshot && actionGuid == JawGutterPolicy.HookshotActionGuid;
                    bool isReflect = _config.EnableJawGutterReflect && actionGuid == JawGutterPolicy.ReflectActionGuid;
                    bool isTentacle = _config.EnableJawGutterTentacle && actionGuid == ExoticsPolicy.JawGutterSkill2Guid;

                    if (!isHookshot && !isReflect && !isTentacle)
                    {
                        ClearHeroJawGutterState(hero.Raw);
                        continue;
                    }

                    int reqId = ((int*)&actions->CurrentExecutionRequestId)[ActionComponent.ActionLayer];
                    JawGutterExecState state;
                    lock (JawGutterSync)
                    {
                        if (!JawGutterExecStates.TryGetValue(hero.Raw, out state) ||
                            state.ActionGuid != actionGuid || state.RequestId != reqId)
                        {
                            state = new JawGutterExecState
                            {
                                ActionGuid = actionGuid,
                                RequestId = reqId,
                                StartTimeSec = nowSec,
                            };
                            JawGutterExecStates[hero.Raw] = state;
                        }
                    }

                    double elapsed = Math.Max(0.0, nowSec - state.StartTimeSec);
                    if (!isHookshot && !isReflect)
                    {
                        // Track tentacle action so visual layer does not conflict.
                        UpdateVisualSnapshot(hero.Raw, offhand.Raw, state, heroTf, HookshotPhase.Idle, 0.0, elapsed);
                        continue;
                    }

                    if (!worldEntitiesCollected)
                    {
                        _jgScanBuffer.Clear();
                        f.GetAllEntityRefs(_jgScanBuffer);
                        worldEntitiesCollected = true;
                    }

                    if (isHookshot)
                        StepHookshot(f, hero, offhand, heroTf, state, elapsed);
                    else
                        StepReflectSpin(f, hero, offhand, heroTf, state, elapsed);
                }

                _jawGutterSimErrors = 0;
            }
            catch (Exception ex)
            {
                if (++_jawGutterSimErrors >= 3)
                {
                    _jawGutterSimDisabled = true;
                    Write("ERROR jawGutter sim disabled after 3 errors: " + ex.Message);
                }
                else
                {
                    Write("WARN jawGutter sim error: " + ex.Message);
                }
            }
        }

        private static unsafe void StepHookshot(
            Frame f,
            EntityRef hero,
            EntityRef offhand,
            TransformComponent* heroTf,
            JawGutterExecState state,
            double elapsed)
        {
            double hx = FromFP(heroTf->RawPosition.X);
            double hy = FromFP(heroTf->RawPosition.Y);
            double hz = FromFP(heroTf->RawPosition.Z);

            var fwd = heroTf->Forward;
            double fx = FromFP(fwd.X);
            double fz = FromFP(fwd.Z);
            if (fx * fx + fz * fz < 1e-6) { fx = 0.0; fz = 1.0; }

            // Lock onto target on launch frame (allow narrow retries during early windup if empty).
            if (state.TargetRaw == 0UL && elapsed <= 0.12 && _jgNpcAttachIdx > 0)
            {
                JawGutterCandidates.Clear();
                for (int i = 0; i < _jgScanBuffer.Count; ++i)
                {
                    var e = _jgScanBuffer[i];
                    if (!e.IsValid || e.Raw == hero.Raw || !f.Has(e, _jgNpcAttachIdx) || !f.Has(e, _jgTransformIdx))
                        continue;
                    if (!AiUtils.ExistsAlive(f, e) || !AiUtils.AreEnemies(f, hero, e))
                        continue;

                    var tf = (TransformComponent*)f.GetPointer(e, _jgTransformIdx);
                    var npcAttach = (NpcAttachmentComponent*)f.GetPointer(e, _jgNpcAttachIdx);
                    if (tf == null || npcAttach == null) continue;

                    var npcData = npcAttach->NpcData.Get(f);
                    int enemyType = npcData != null ? (int)npcData.EnemyType : JawGutterPolicy.EnemyTypeNormal;
                    JawGutterCandidates.Add(new HookshotCandidate(
                        e.Raw,
                        FromFP(tf->RawPosition.X),
                        FromFP(tf->RawPosition.Y),
                        FromFP(tf->RawPosition.Z),
                        enemyType));
                }

                if (JawGutterPolicy.SelectHookshotTarget(hx, hy, hz, fx, fz, JawGutterCandidates, out var best))
                {
                    state.TargetRaw = best.EntityRaw;
                    state.PullMode = JawGutterPolicy.ClassifyHookshotPullMode(best.EnemyType);
                    state.LastTargetX = best.X;
                    state.LastTargetY = best.Y;
                    state.LastTargetZ = best.Z;
                }
            }

            EntityRef target = state.TargetRaw != 0UL ? new EntityRef { Raw = state.TargetRaw } : default;
            bool targetValid = target.IsValid && AiUtils.ExistsAlive(f, target) && f.Has(target, _jgTransformIdx);
            TransformComponent* targetTf = targetValid ? (TransformComponent*)f.GetPointer(target, _jgTransformIdx) : null;
            if (targetTf != null)
            {
                state.LastTargetX = FromFP(targetTf->RawPosition.X);
                state.LastTargetY = FromFP(targetTf->RawPosition.Y);
                state.LastTargetZ = FromFP(targetTf->RawPosition.Z);
            }

            bool hitTarget = state.TargetRaw != 0UL && targetValid;
            JawGutterPolicy.EvaluateHookshotProgress(elapsed, hitTarget, out HookshotPhase phase, out double t);

            // Compute flying hook head world position for chain visuals.
            double handY = hy + 1.15;
            double fwdLen = Math.Sqrt(fx * fx + fz * fz);
            double nx = fwdLen > 1e-6 ? fx / fwdLen : 0.0;
            double nz = fwdLen > 1e-6 ? fz / fwdLen : 1.0;

            if (phase == HookshotPhase.Outbound)
            {
                double goalX = hitTarget ? state.LastTargetX : hx + nx * (JawGutterPolicy.HookshotMaxRangeMeters * 0.75);
                double goalY = hitTarget ? state.LastTargetY + 1.05 : handY;
                double goalZ = hitTarget ? state.LastTargetZ : hz + nz * (JawGutterPolicy.HookshotMaxRangeMeters * 0.75);
                state.HookX = hx + (goalX - hx) * t;
                state.HookY = handY + (goalY - handY) * t;
                state.HookZ = hz + (goalZ - hz) * t;
            }
            else if (phase == HookshotPhase.LatchedPull && targetTf != null)
            {
                if (!state.HookDamageApplied)
                {
                    state.HookDamageApplied = true;
                    ApplyJawGutterDirectDamage(
                        f, hero, offhand, target,
                        state.LastTargetX, state.LastTargetY + 1.0, state.LastTargetZ,
                        nx, nz,
                        JawGutterPolicy.HookshotBaseDamage,
                        JawGutterPolicy.HookshotPoiseDamage,
                        JawGutterPolicy.DamageVisualSlashHeavy);
                }

                if (!state.PullInitialized)
                {
                    state.PullInitialized = true;
                    JawGutterPolicy.ComputePullDestination(
                        hx, hz, state.LastTargetX, state.LastTargetZ, state.PullMode,
                        out double destX, out double destZ);

                    double startX = state.PullMode == HookshotPullMode.GrappleHeroToTarget ? hx : state.LastTargetX;
                    double startY = state.PullMode == HookshotPullMode.GrappleHeroToTarget ? hy : state.LastTargetY;
                    double startZ = state.PullMode == HookshotPullMode.GrappleHeroToTarget ? hz : state.LastTargetZ;
                    double refY = state.PullMode == HookshotPullMode.GrappleHeroToTarget ? state.LastTargetY : hy;

                    var candidatePos = new FPVector3 { X = ToFP(destX), Y = ToFP(refY), Z = ToFP(destZ) };
                    if (NavMeshAPI.TryGetNavMeshPosition(f, candidatePos, out FPVector3 navPos, new Il2CppSystem.Nullable<FP>(ToFP(4.0))))
                    {
                        destX = FromFP(navPos.X);
                        refY = FromFP(navPos.Y);
                        destZ = FromFP(navPos.Z);
                    }
                    else if (Il2CppQuantum.Physics.TryProjectToFloor(f, candidatePos, ToFP(4.0), out FPVector3 floorPos))
                    {
                        destX = FromFP(floorPos.X);
                        refY = FromFP(floorPos.Y);
                        destZ = FromFP(floorPos.Z);
                    }

                    state.MoverStartX = startX;
                    state.MoverStartY = startY;
                    state.MoverStartZ = startZ;
                    state.DestX = destX;
                    state.DestY = refY;
                    state.DestZ = destZ;
                }

                double smooth = 1.0 - (1.0 - t) * (1.0 - t);
                double nextX = state.MoverStartX + (state.DestX - state.MoverStartX) * smooth;
                double nextY = state.MoverStartY + (state.DestY - state.MoverStartY) * smooth;
                double nextZ = state.MoverStartZ + (state.DestZ - state.MoverStartZ) * smooth;
                var nextPos = new FPVector3 { X = ToFP(nextX), Y = ToFP(nextY), Z = ToFP(nextZ) };

                if (state.PullMode == HookshotPullMode.GrappleHeroToTarget)
                {
                    heroTf->RawPosition = nextPos;
                    heroTf->SetHasDiscontinuousMovement();
                    state.HookX = state.LastTargetX;
                    state.HookY = state.LastTargetY + 1.1;
                    state.HookZ = state.LastTargetZ;
                }
                else
                {
                    targetTf->RawPosition = nextPos;
                    targetTf->SetHasDiscontinuousMovement();
                    state.HookX = nextX;
                    state.HookY = nextY + 1.05;
                    state.HookZ = nextZ;
                }
            }
            else if (phase == HookshotPhase.MissRetract)
            {
                double tipX = hx + nx * (JawGutterPolicy.HookshotMaxRangeMeters * 0.75 * (1.0 - t));
                double tipZ = hz + nz * (JawGutterPolicy.HookshotMaxRangeMeters * 0.75 * (1.0 - t));
                state.HookX = tipX;
                state.HookY = handY;
                state.HookZ = tipZ;
            }
            else
            {
                state.HookX = hx;
                state.HookY = handY;
                state.HookZ = hz;
            }

            UpdateVisualSnapshot(hero.Raw, offhand.Raw, state, heroTf, phase, t, elapsed);
        }

        private static unsafe void StepReflectSpin(
            Frame f,
            EntityRef hero,
            EntityRef offhand,
            TransformComponent* heroTf,
            JawGutterExecState state,
            double elapsed)
        {
            double hx = FromFP(heroTf->RawPosition.X);
            double hy = FromFP(heroTf->RawPosition.Y);
            double hz = FromFP(heroTf->RawPosition.Z);

            if (elapsed >= JawGutterPolicy.ReflectActiveStartSeconds && elapsed <= JawGutterPolicy.ReflectActiveEndSeconds)
            {
                double reflSq = JawGutterPolicy.ReflectRadiusMeters * JawGutterPolicy.ReflectRadiusMeters;
                double spinSq = JawGutterPolicy.SpinKnockbackRadiusMeters * JawGutterPolicy.SpinKnockbackRadiusMeters;

                for (int i = 0; i < _jgScanBuffer.Count; ++i)
                {
                    var e = _jgScanBuffer[i];
                    if (!e.IsValid || e.Raw == hero.Raw || !f.Has(e, _jgTransformIdx))
                        continue;

                    // 1. Reflect hostile projectiles inside the chain-spin sphere.
                    if (_jgProjectileIdx > 0 && f.Has(e, _jgProjectileIdx) && !state.ReflectedProjectiles.Contains(e.Raw))
                    {
                        var proj = (ProjectileComponent*)f.GetPointer(e, _jgProjectileIdx);
                        var pTf = (TransformComponent*)f.GetPointer(e, _jgTransformIdx);
                        if (proj != null && pTf != null &&
                            (int)proj->State == JawGutterPolicy.ProjectileStateReleased)
                        {
                            var inst = proj->InstigatorRef;
                            bool isHostile = !inst.IsValid || (inst.Raw != hero.Raw && AiUtils.AreEnemies(f, hero, inst));
                            if (isHostile)
                            {
                                double px = FromFP(pTf->RawPosition.X);
                                double py = FromFP(pTf->RawPosition.Y);
                                double pz = FromFP(pTf->RawPosition.Z);
                                double dx = px - hx;
                                double dy = Math.Abs(py - (hy + 1.0));
                                double dz = pz - hz;
                                if (dx * dx + dz * dz <= reflSq && dy <= JawGutterPolicy.ReflectVerticalMeters)
                                {
                                    bool hasInst = inst.IsValid && f.Exists(inst) && f.Has(inst, _jgTransformIdx);
                                    double ix = 0, iy = 0, iz = 0;
                                    if (hasInst)
                                    {
                                        var iTf = (TransformComponent*)f.GetPointer(inst, _jgTransformIdx);
                                        if (iTf != null)
                                        {
                                            ix = FromFP(iTf->RawPosition.X);
                                            iy = FromFP(iTf->RawPosition.Y);
                                            iz = FromFP(iTf->RawPosition.Z);
                                        }
                                        else hasInst = false;
                                    }

                                    JawGutterPolicy.ComputeReflectedVelocity(
                                        FromFP(proj->Velocity.X), FromFP(proj->Velocity.Y), FromFP(proj->Velocity.Z),
                                        px, py, pz, hasInst, ix, iy, iz, JawGutterPolicy.ReflectedSpeedMultiplier,
                                        out double vx, out double vy, out double vz);

                                    proj->Velocity = new FPVector3 { X = ToFP(vx), Y = ToFP(vy), Z = ToFP(vz) };
                                    proj->InstigatorRef = hero;
                                    proj->TargetGroup = (DamageTargetGroup)JawGutterPolicy.DamageTargetGroupEnemies;
                                    proj->DisableHoming = true;
                                    state.ReflectedProjectiles.Add(e.Raw);
                                }
                            }
                        }
                    }

                    // 2. Periodic close-range chain spin strike damage.
                    if (_jgNpcAttachIdx > 0 && f.Has(e, _jgNpcAttachIdx) && AiUtils.ExistsAlive(f, e) && AiUtils.AreEnemies(f, hero, e))
                    {
                        var eTf = (TransformComponent*)f.GetPointer(e, _jgTransformIdx);
                        if (eTf == null) continue;
                        double ex = FromFP(eTf->RawPosition.X);
                        double ey = FromFP(eTf->RawPosition.Y);
                        double ez = FromFP(eTf->RawPosition.Z);
                        double dx = ex - hx;
                        double dy = Math.Abs(ey - hy);
                        double dz = ez - hz;
                        if (dx * dx + dz * dz <= spinSq && dy <= JawGutterPolicy.ReflectVerticalMeters)
                        {
                            if (!state.SpinHitCooldowns.TryGetValue(e.Raw, out double nextHitTime) || elapsed >= nextHitTime)
                            {
                                state.SpinHitCooldowns[e.Raw] = elapsed + 0.35;
                                double dist = Math.Sqrt(dx * dx + dz * dz);
                                double dirX = dist > 1e-4 ? dx / dist : 0.0;
                                double dirZ = dist > 1e-4 ? dz / dist : 1.0;
                                ApplyJawGutterDirectDamage(
                                    f, hero, offhand, e,
                                    ex, ey + 1.0, ez, dirX, dirZ,
                                    JawGutterPolicy.SpinPulseDamage,
                                    JawGutterPolicy.SpinPulsePoise,
                                    JawGutterPolicy.DamageVisualSlashHeavy);
                            }
                        }
                    }
                }
            }

            double angle = elapsed * JawGutterPolicy.SpinOrbitRevsPerSecond * Math.PI * 2.0;
            state.HookX = hx + Math.Cos(angle) * JawGutterPolicy.SpinOrbitRadiusMeters;
            state.HookY = hy + 1.05;
            state.HookZ = hz + Math.Sin(angle) * JawGutterPolicy.SpinOrbitRadiusMeters;
            UpdateVisualSnapshot(hero.Raw, offhand.Raw, state, heroTf, HookshotPhase.Spinning, Math.Clamp(elapsed / JawGutterPolicy.ReflectDurationSeconds, 0.0, 1.0), elapsed);
        }

        private static void ApplyJawGutterDirectDamage(
            Frame f,
            EntityRef hero,
            EntityRef offhand,
            EntityRef target,
            double hitX,
            double hitY,
            double hitZ,
            double dirX,
            double dirZ,
            float baseDamage,
            float poiseDamage,
            int visualType)
        {
            var proxy = PayloadProxyAPI.Create(f, hero, offhand, AnonymousProxyTypeFlags.NonAttackAction);
            var balance = new DamageBalanceData
            {
                BaseDamage = ToFP(baseDamage),
                DamagePercentageModifier = FP._1,
                DamageCompoundingPercentageModifier = FP._0,
                FocusGainOnHitPercentageModifier = FP._0,
                BasePoiseOffset = ToFP(poiseDamage),
                PoisePercentageModifier = FP._1,
                BaseStaggerOffset = ToFP(poiseDamage * 0.5),
                KickbackMulti = FP._1,
                DamageSchool = DamageSchool.Physical,
                Parryable = ParryableMode.Inherit,
                VisualType = (DamageVisualType)visualType,
                AttackDirection = AttackDirection.Thrust,
            };
            var meta = new DamageMeta
            {
                DamageId = new DamageId { MainId = f.Number, SubId = 153 },
                Proxy = proxy,
                HitEntity = target,
                TargetGroup = (DamageTargetGroup)JawGutterPolicy.DamageTargetGroupEnemies,
                Flags = DamageFlags.SpecialAttack,
            };
            var dTf = new DamageTransform
            {
                Direction = new FPVector2 { X = ToFP(dirX), Y = ToFP(dirZ) },
                GameplayDirection = new FPVector2 { X = ToFP(dirX), Y = ToFP(dirZ) },
                HitPosition = new FPVector3 { X = ToFP(hitX), Y = ToFP(hitY), Z = ToFP(hitZ) },
                HitNormal = new FPVector3 { X = ToFP(-dirX), Y = FP._0, Z = ToFP(-dirZ) },
            };
            DamageAPI.RequestDamage(f, ref balance, ref meta, ref dTf);
        }

        private static unsafe void UpdateVisualSnapshot(
            ulong heroRaw,
            ulong itemRaw,
            JawGutterExecState state,
            TransformComponent* heroTf,
            HookshotPhase phase,
            double phaseT,
            double elapsed)
        {
            var snap = new JawGutterVisualSnapshot(
                HeroRaw: heroRaw,
                ItemRaw: itemRaw,
                TargetRaw: state.TargetRaw,
                ActionGuid: state.ActionGuid,
                RequestId: state.RequestId,
                Phase: phase,
                PhaseT: phaseT,
                ElapsedSec: elapsed,
                PullMode: state.PullMode,
                HookX: state.HookX,
                HookY: state.HookY,
                HookZ: state.HookZ,
                TargetX: state.LastTargetX,
                TargetY: state.LastTargetY,
                TargetZ: state.LastTargetZ,
                HeroX: FromFP(heroTf->RawPosition.X),
                HeroY: FromFP(heroTf->RawPosition.Y),
                HeroZ: FromFP(heroTf->RawPosition.Z),
                SpinAngleRad: elapsed * JawGutterPolicy.SpinOrbitRevsPerSecond * Math.PI * 2.0);
            lock (JawGutterSync)
                JawGutterSnapshots[heroRaw] = snap;
        }

        private static void ClearHeroJawGutterState(ulong heroRaw)
        {
            lock (JawGutterSync)
            {
                JawGutterExecStates.Remove(heroRaw);
                JawGutterSnapshots.Remove(heroRaw);
            }
        }

        private static unsafe void EnsureJawGutterStaticRuneSlots(Frame f, EntityRef hero, EntityRef offhand)
        {
            if (_jgWeaponCompIdx <= 0 || !offhand.IsValid || !f.Has(offhand, _jgWeaponCompIdx))
                return;

            var wc = (WeaponComponent*)f.GetPointer(offhand, _jgWeaponCompIdx);
            if (wc == null) return;

            int wantSlots = Math.Min(3, JawGutterPolicy.BuildEnabledJawGutterSpecials(_config).Length);
            if (wantSlots <= 0) return;

            var slots = (HeroRuneSlot*)&wc->_RuneSlots_;
            bool changed = false;
            for (int i = 0; i < wantSlots; ++i)
            {
                if (slots[i].Rune.m_index == 0 &&
                    (slots[i].IsStaticSlot.Value == 0 || slots[i].Unlocked.Value == 0 || slots[i].SlotOverwritten.Value != 0))
                {
                    slots[i].IsStaticSlot = new QBoolean { Value = 1 };
                    slots[i].Unlocked = new QBoolean { Value = 1 };
                    slots[i].SlotOverwritten = default;
                    changed = true;
                }
            }

            if (changed)
            {
                f.Events.RuneWeaponModificationEvent(hero, RuneModificationType.ArmamentReload, default, offhand, 0);
                Write("jawGutter static-slots synced offhand=" + offhand.Raw + " slots=" + wantSlots);
            }
        }
    }
}
