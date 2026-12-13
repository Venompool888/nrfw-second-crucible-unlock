using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;

namespace DarakDualBoss
{
    /// <summary>
    /// Hooks InitializeContentSystem.OnInit (Prefix, before behavior trees compile) to:
    ///   1. Clone darakAiControllerData into a standalone GenericBossAiControllerData for npcDarakMutantHead,
    ///      trimmed strictly to leapAttack + handSwipe with low combat creep (avoiding walk-clip sliding).
    ///   2. Register the synthesized controller in DynamicAssetDB and bind it to npcDarakMutantHead.
    ///   3. Optionally attach darakHeadPoisonPuddleData onto darakMutantHeadLeapAttackData.TimelineData.SpawnEntityEvents.
    /// </summary>
    internal static class DarakHeadAiSetup
    {
        private static readonly List<AssetObject> CreatedAssets = new();
        private static readonly HashSet<IntPtr> AppliedLeapAssets = new();
        private static DarakDualBossConfig _config;
        private static bool _enabled;
        private static int _errors;

        internal static bool ReadyForCurrentGame { get; private set; }

        internal static void Install(HarmonyLib.Harmony owner, DarakDualBossConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _errors = 0;
            ReadyForCurrentGame = false;
            CreatedAssets.Clear();
            AppliedLeapAssets.Clear();

            DarakDualBossLog.Patch(
                owner,
                typeof(InitializeContentSystem),
                "OnInit",
                new[] { typeof(Frame) },
                typeof(DarakHeadAiSetup),
                prefix: nameof(BeforeContentInit),
                expectedReturnType: typeof(void));

            _enabled = true;
            DarakDualBossLog.Write("[ai-setup] installed InitializeContentSystem.OnInit prefix");
        }

        internal static void ResetSession()
        {
            ReadyForCurrentGame = false;
        }

        private static void BeforeContentInit(Frame __0)
        {
            ReadyForCurrentGame = false;
            DarakDualBossRuntime.ResetSession(__0);

            if (!_enabled || __0 == null || _config == null || !_config.Enabled.Value) return;
            if (!DarakDualBossRuntime.IsContentInitAllowed()) return;

            try
            {
                var rm = __0.Context?.ResourceManager;
                var serializer = __0.Context?.AssetSerializer;
                if (rm == null || serializer == null) return;

                var npcHead = rm.GetAsset(new AssetGuid { Value = DarakDualBossPolicy.NpcDarakMutantHeadGuid })?.TryCast<NpcGenericData>();
                var donor = rm.GetAsset(new AssetGuid { Value = DarakDualBossPolicy.TemplateBossControllerGuid })?.TryCast<GenericBossAiControllerData>();
                var leapAction = rm.GetAsset(new AssetGuid { Value = DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid })?.TryCast<MeleeAttackData>();
                var swipeAction = rm.GetAsset(new AssetGuid { Value = DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid })?.TryCast<MeleeAttackData>();
                if (npcHead == null || donor == null || leapAction == null || swipeAction == null)
                {
                    DarakDualBossLog.Write("[ai-setup] SKIP missing required Darak head QDB assets");
                    return;
                }

                EnsureHeadController(__0, rm, serializer, npcHead, donor);
                if (_config.EnablePoisonPuddle.Value)
                    EnsureLeapPoisonPuddle(rm, leapAction);

                ReadyForCurrentGame = true;
                DarakDualBossLog.Write("[ai-setup] READY controller=" + DarakDualBossPolicy.SyntheticHeadControllerGuid +
                    "; npc=" + DarakDualBossPolicy.NpcDarakMutantHeadGuid +
                    "; poisonPuddle=" + _config.EnablePoisonPuddle.Value);
            }
            catch (Exception error)
            {
                ReadyForCurrentGame = false;
                if (++_errors <= 3)
                    DarakDualBossLog.Write("[ai-setup] ERROR " + error.GetType().Name + ": " + error.Message);
                if (_errors >= 3)
                {
                    _enabled = false;
                    DarakDualBossLog.Write("[ai-setup] disabled after 3 errors; restart required");
                }
            }
        }

        private static void EnsureHeadController(
            Frame frame,
            IResourceManager rm,
            IAssetSerializer serializer,
            NpcGenericData npcHead,
            GenericBossAiControllerData donor)
        {
            var synthGuid = new AssetGuid { Value = DarakDualBossPolicy.SyntheticHeadControllerGuid };
            var existing = frame.DynamicAssetDB?.FindAsset(synthGuid)?.TryCast<GenericBossAiControllerData>();
            if (existing == null)
                existing = rm.GetAsset(synthGuid)?.TryCast<GenericBossAiControllerData>();

            GenericBossAiControllerData headAi = existing;
            if (headAi == null)
            {
                byte[] bytes = IAssetSerializerExtensions.AssetToByteArray(serializer, donor);
                headAi = CloneBossController(serializer, bytes, donor.Pointer);
                var scratchPool = CollectScratchActions(CloneBossController(serializer, bytes, donor.Pointer));
                if (scratchPool.Count < DarakDualBossPolicy.HeadMoves.Length)
                    throw new InvalidOperationException("Insufficient ActionSelection templates in donor controller.");

                headAi.Guid = synthGuid;
                headAi.Path = DarakDualBossPolicy.SyntheticHeadControllerPath;
                ConfigureHeadLocomotionAndPerception(headAi);
                RebuildHeadActionList(headAi, scratchPool);

                CreatedAssets.Add(headAi);
                frame.AddAsset(headAi, synthGuid);

                var readback = frame.DynamicAssetDB?.FindAsset(synthGuid)?.TryCast<GenericBossAiControllerData>();
                if (readback == null || readback.Pointer != headAi.Pointer)
                    throw new InvalidOperationException("DynamicAssetDB AddAsset readback mismatch for head controller.");
            }

            npcHead.ControllerData = new AssetRefAiControllerData { Id = synthGuid };
            npcHead.ControllerDataAssetRef = new AssetRefAiControllerData { Id = synthGuid };
        }

        private static GenericBossAiControllerData CloneBossController(
            IAssetSerializer serializer,
            byte[] bytes,
            IntPtr donorPtr)
        {
            var clones = IAssetSerializerExtensions.AssetsFromByteArray(serializer, bytes);
            var copy = clones != null && clones.Length == 1 ? clones[0]?.TryCast<GenericBossAiControllerData>() : null;
            if (copy == null || copy.Pointer == donorPtr)
                throw new InvalidOperationException("GenericBossAiControllerData clone failed.");
            return copy;
        }

        private static void ConfigureHeadLocomotionAndPerception(GenericBossAiControllerData headAi)
        {
            headAi.EnableLod = false;
            headAi.AffixMoveset = default;

            if (headAi.RangedRetaliationConfig != null)
                headAi.RangedRetaliationConfig.Enabled = false;

            if (headAi.UnlockActions != null)
                headAi.UnlockActions.Actions = new Il2CppReferenceArray<UnlockActionSelection>(0);

            if (headAi.PerceptionData != null)
            {
                headAi.PerceptionData.VisionRadius = FP.FromRaw(DarakDualBossPolicy.HeadVisionRadiusRaw);
                headAi.PerceptionData.VisionAngle = FP.FromRaw(DarakDualBossPolicy.HeadVisionAngleRaw);
                headAi.PerceptionData.HearingRadiusLoud = FP.FromRaw(DarakDualBossPolicy.HeadVisionRadiusRaw);
                headAi.PerceptionData.MaxDistanceFromOrigin = FP._0;
            }

            if (headAi.IdleConfig != null)
            {
                headAi.IdleConfig.WalkSpeed = FP.FromRaw(DarakDualBossPolicy.HeadMainCombatSpeedRaw);
                headAi.IdleConfig.PatrolSpeed = FP.FromRaw(DarakDualBossPolicy.HeadMainCombatSpeedRaw);
            }

            if (headAi.CombatConfig != null)
            {
                headAi.CombatConfig.MainCombatSpeed = FP.FromRaw(DarakDualBossPolicy.HeadMainCombatSpeedRaw);
                headAi.CombatConfig.AcceptanceDist = FP.FromRaw(DarakDualBossPolicy.HeadAcceptanceDistRaw);
                headAi.CombatConfig.AllowActionBasedTurns = false;
                if (headAi.CombatConfig.StrafeConfig != null)
                    headAi.CombatConfig.StrafeConfig.EnableStrafe = false;
                if (headAi.CombatConfig.ChaseConfig != null)
                    headAi.CombatConfig.ChaseConfig.EnableChase = false;
            }
        }

        private static void RebuildHeadActionList(
            GenericBossAiControllerData headAi,
            List<ActionSelection> scratchPool)
        {
            var actionList = headAi.ActionList
                ?? throw new InvalidOperationException("Cloned controller has null ActionList.");
            actionList.Conditions = new Il2CppStructArray<ConditionData>(0);

            var groups = actionList.ActionGroups;
            if (groups == null || groups.Length == 0)
                throw new InvalidOperationException("Cloned controller has no ActionGroups.");

            var headActions = new ActionSelection[DarakDualBossPolicy.HeadMoves.Length];
            for (int i = 0; i < DarakDualBossPolicy.HeadMoves.Length; ++i)
            {
                var template = scratchPool[i];
                ConfigureActionSelection(template, DarakDualBossPolicy.HeadMoves[i]);
                headActions[i] = template;
            }

            var emptyConditions = new Il2CppStructArray<ConditionData>(0);
            var emptyActions = new Il2CppReferenceArray<ActionSelection>(0);

            SetGroupField(groups, 0, "Conditions", emptyConditions.Pointer);
            SetGroupField(groups, 0, "Actions", ToRefArray(headActions).Pointer);

            for (int g = 1; g < groups.Length; ++g)
            {
                SetGroupField(groups, g, "Conditions", emptyConditions.Pointer);
                SetGroupField(groups, g, "Actions", emptyActions.Pointer);
            }
        }

        private static void ConfigureActionSelection(ActionSelection selection, HeadMoveSpec spec)
        {
            if (selection.DebugParams != null)
            {
                selection.DebugParams.Name = spec.DebugName;
                selection.DebugParams.Mute = false;
                selection.DebugParams.Solo = false;
            }

            selection.Data = new AssetRefCommonActionData { Id = new AssetGuid { Value = spec.ActionGuid } };
            selection.ActionId = ActionId.Default;
            selection.ComboParams = new Il2CppReferenceArray<ComboParams>(0);

            var sp = selection.SelectionParams;
            if (sp == null) return;

            sp.SelectionChance = FP.FromRaw(DarakDualBossPolicy.FpOne);
            sp.BaseWeight = FP.FromRaw(spec.WeightRaw);
            sp.Additives = new Il2CppStructArray<WeightData>(0);
            sp.Multipliers = new Il2CppStructArray<WeightData>(0);

            var distCond = spec.MinDistanceRaw > 0L
                ? Cond(DarakDualBossPolicy.CondDistance, DarakDualBossPolicy.CmpInRange, spec.MinDistanceRaw, spec.MaxDistanceRaw)
                : Cond(DarakDualBossPolicy.CondDistance, DarakDualBossPolicy.CmpLessOrEqual, 0L, spec.MaxDistanceRaw);

            sp.Conditions = MakeConditions(
                Cond(DarakDualBossPolicy.CondAngle, DarakDualBossPolicy.CmpAngle, spec.MaxAngleDegRaw, 0L),
                distCond);

            if (sp.Cooldown != null)
            {
                sp.Cooldown.Flags = CooldownFlags.None;
                sp.Cooldown.ReceiveChannels = CooldownChannel.None;
                sp.Cooldown.CooldownEvents = new Il2CppStructArray<CooldownEventData>(0);
                sp.Cooldown.BaseCooldown = new VariableCooldown
                {
                    BaseValue = FP.FromRaw(spec.CooldownRaw),
                    VariationFrac = FP.FromRaw(13107L), // 0.2
                };
            }
        }

        private static void EnsureLeapPoisonPuddle(IResourceManager rm, MeleeAttackData leapAction)
        {
            if (!AppliedLeapAssets.Add(leapAction.Pointer)) return;

            var puddle = rm.GetAsset(new AssetGuid { Value = DarakDualBossPolicy.DarakHeadPoisonPuddleGuid });
            if (puddle == null)
            {
                DarakDualBossLog.Write("[ai-setup] SKIP poison puddle asset missing: " + DarakDualBossPolicy.DarakHeadPoisonPuddleGuid);
                return;
            }

            var events = leapAction.TimelineData?.SpawnEntityEvents;
            if (events == null) return;

            for (int i = 0; i < events.Count; ++i)
            {
                var existing = events[i];
                if (existing != null && existing.entityToSpawn.Id.Value == DarakDualBossPolicy.DarakHeadPoisonPuddleGuid)
                    return;
            }

            FP spawnTime = FP.FromRaw((long)Math.Round(DarakDualBossPolicy.LeapPoisonSpawnFrame / 60.0 * DarakDualBossPolicy.FpOne));
            FP unspawnTime = FP.FromRaw((long)Math.Round(DarakDualBossPolicy.LeapPoisonUnspawnFrame / 60.0 * DarakDualBossPolicy.FpOne));
            FP forwardOffset = FP.FromRaw((long)Math.Round(DarakDualBossPolicy.LeapPoisonForwardOffsetMeters * DarakDualBossPolicy.FpOne));

            events.Add(new ActionSpawnEntityEvent
            {
                WindowsStartTime = spawnTime,
                WindowEndTime = unspawnTime,
                spawnTime = spawnTime,
                unspawnTime = unspawnTime,
                fireAndForget = true,
                TerrainCheckHeight = new FPVector2 { X = FP.FromRaw(-DarakDualBossPolicy.FpOne), Y = FP.FromRaw(DarakDualBossPolicy.FpOne) },
                SpawnInSafePosition = false,
                IgnoreTriggersForSafePosition = true,
                entityToSpawn = new AssetRefEntityData
                {
                    Id = new AssetGuid { Value = DarakDualBossPolicy.DarakHeadPoisonPuddleGuid },
                },
                SpawnParams = new SpawnTransformParams
                {
                    BoneId = (CharacterBoneId)0,
                    PosType = SpawnPositioningType.PlayerPosition,
                    OrientationType = SpawnOrientationType.PlayerOrientation,
                    LocalPos = new FPVector3 { X = FP._0, Y = FP._0, Z = forwardOffset },
                    LocalRot = new FPQuaternion { W = FP._1 },
                    UseSpawnDirection = false,
                    UseSpawnDirectionAsFallback = false,
                    SpawnDirection = default,
                },
            });

            DarakDualBossLog.Write("[ai-setup] wired poison puddle " + DarakDualBossPolicy.DarakHeadPoisonPuddleGuid +
                " onto leapAttack (" + DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid + ")");
        }

        private static List<ActionSelection> CollectScratchActions(GenericBossAiControllerData copy)
        {
            var pool = new List<ActionSelection>();
            var groups = copy.ActionList?.ActionGroups;
            if (groups == null) return pool;
            for (int g = 0; g < groups.Length; ++g)
            {
                var actions = groups[g].Actions;
                if (actions == null) continue;
                for (int i = 0; i < actions.Length; ++i)
                    if (actions[i] != null) pool.Add(actions[i]);
            }
            return pool;
        }

        private static ConditionData Cond(int param, int packedBits, long fp0Raw, long fp1Raw) => new()
        {
            Parameter = (ConditionType)param,
            Flags = 0,
            PackedBits = packedBits,
            Fp0 = FP.FromRaw(fp0Raw),
            Fp1 = FP.FromRaw(fp1Raw),
        };

        private static Il2CppStructArray<ConditionData> MakeConditions(params ConditionData[] items)
        {
            var arr = new Il2CppStructArray<ConditionData>(items.Length);
            for (int i = 0; i < items.Length; ++i) arr[i] = items[i];
            return arr;
        }

        private static Il2CppReferenceArray<ActionSelection> ToRefArray(ActionSelection[] items)
        {
            var arr = new Il2CppReferenceArray<ActionSelection>(items.Length);
            var elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(arr.Pointer));
            if (elementSize != IntPtr.Size)
                throw new InvalidOperationException("ActionSelection reference array ABI is incompatible.");
            for (int i = 0; i < items.Length; ++i)
            {
                if (items[i] == null) throw new InvalidOperationException("Null ActionSelection.");
                var target = IntPtr.Add(arr.Pointer, checked(4 * IntPtr.Size + i * elementSize));
                IL2CPP.il2cpp_gc_wbarrier_set_field(arr.Pointer, target, items[i].Pointer);
            }
            return arr;
        }

        private static void SetGroupField(
            Il2CppReferenceArray<ActionSelectionGroup> groups,
            int index,
            string fieldName,
            IntPtr valuePtr)
        {
            var groupClass = Il2CppClassPointerStore<ActionSelectionGroup>.NativeClassPtr;
            uint alignment = 0;
            var valueSize = IL2CPP.il2cpp_class_value_size(groupClass, ref alignment);
            var arrayClass = IL2CPP.il2cpp_object_get_class(groups.Pointer);
            var elementSize = IL2CPP.il2cpp_array_element_size(arrayClass);
            var field = IL2CPP.il2cpp_class_get_field_from_name(groupClass, fieldName);
            if (field == IntPtr.Zero || valueSize <= 0 || valueSize != elementSize ||
                !IL2CPP.il2cpp_class_is_valuetype(groupClass))
                throw new InvalidOperationException("ActionSelectionGroup array ABI is incompatible.");
            var offset = checked((int)IL2CPP.il2cpp_field_get_offset(field)) - 2 * IntPtr.Size;
            if (offset < 0 || offset + IntPtr.Size > elementSize || index < 0 || index >= groups.Length)
                throw new InvalidOperationException("ActionSelectionGroup field offset is invalid: " + fieldName);
            var target = IntPtr.Add(groups.Pointer, checked(4 * IntPtr.Size + index * elementSize + offset));
            IL2CPP.il2cpp_gc_wbarrier_set_field(groups.Pointer, target, valuePtr);
        }
    }
}
