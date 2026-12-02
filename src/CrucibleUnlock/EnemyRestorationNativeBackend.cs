using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;
using Il2CppPhoton.Deterministic;

namespace CrucibleUnlock
{
    // Only constructed from the real simulation OnInit callback, never a polled Frame.
    internal sealed class EnemyRestorationNativeBackend : IEnemyRestorationBackend
    {
        private readonly Frame _frame;
        private readonly Dictionary<long,IntPtr> _attemptedPointers=new Dictionary<long,IntPtr>();
        public EnemyRestorationNativeBackend(Frame frame) { _frame=frame ?? throw new ArgumentNullException(nameof(frame)); }
        public object Find(long guid) => _frame.DynamicAssetDB.FindAsset(new AssetGuid { Value=guid });

        public object Clone(long sourceGuid, EnemyAssetRole role)
        {
            var source=_frame.Context.ResourceManager.GetAsset(new AssetGuid { Value=sourceGuid });
            if(source==null || !IsRole(source,role)) throw new InvalidOperationException("Enemy source missing/type mismatch: " + sourceGuid);
            // Round-trip with the game's actual asset serializer; no shallow sharing of
            // mutable action containers, movement settings or NPC affix maps.
            var serializer=_frame.Context.AssetSerializer;
            var bytes=IAssetSerializerExtensions.AssetToByteArray(serializer,source);
            var clones=IAssetSerializerExtensions.AssetsFromByteArray(serializer,bytes);
            if(clones==null || clones.Length!=1 || clones[0]==null || clones[0].Pointer==source.Pointer || !IsRole(clones[0],role))
                throw new InvalidOperationException("Enemy deep clone failed: " + sourceGuid);
            return clones[0];
        }

        public object CreateView() => new EntityViewData();
        private static bool IsRole(AssetObject a, EnemyAssetRole role) => role switch {
            EnemyAssetRole.View => a.TryCast<EntityViewData>()!=null,
            EnemyAssetRole.Action => a.TryCast<ActionData>()!=null,
            EnemyAssetRole.Weapon => a.TryCast<EnemyWeaponData>()!=null,
            EnemyAssetRole.Host => a.TryCast<HumanoidEnemyData>()!=null || a.TryCast<GenericNpcEntityData>()!=null,
            EnemyAssetRole.Controller => a.TryCast<HumanoidEnemyAiControllerData>()!=null || a.TryCast<GenericBossAiControllerData>()!=null || a.TryCast<GenericAiControllerData>()!=null,
            EnemyAssetRole.Npc => a.TryCast<NpcHumanoidEnemyData>()!=null || a.TryCast<NpcGenericData>()!=null,
            _ => false
        };

        private static FP Fp(double value) => new FP { RawValue = EnemyRestorationRegistration.ToFpRaw(value) };
        private static FPVector3 Vec3(double[] values) => new FPVector3 { X = Fp(values[0]), Y = Fp(values[1]), Z = Fp(values[2]) };
        private static FPQuaternion Quat(double x, double y, double z, double w) => new FPQuaternion { X = Fp(x), Y = Fp(y), Z = Fp(z), W = Fp(w) };
        private static FPQuaternion Quat(double[] values) => Quat(values[0], values[1], values[2], values[3]);

        public void Configure(object obj, EnemyAssetDefinition d)
        {
            var a=(AssetObject)obj;
            a.Guid=new AssetGuid { Value=d.Guid }; a.Path=d.Path;
            var p=d.Profile;
            switch(d.Role)
            {
                case EnemyAssetRole.Action:
                    var repair=d.ActionRepair ?? throw new InvalidOperationException("Action repair spec missing: " + d.Path);
                    var action=a.Cast<ActionData>();
                    ConfigureActionRepair(action,repair,d.Path);
                    VerifyActionSerializerRoundTrip(action,repair,d.Path);
                    break;
                case EnemyAssetRole.Host:
                    if(p.IsGeneric)
                    {
                        var ghost=a.Cast<GenericNpcEntityData>();
                        ghost.ViewData=new AssetRefEntityViewData { Id=new AssetGuid { Value=p.ViewGuid } };
                        ghost.IsBoss=false;
                    }
                    else
                    {
                        var host=a.Cast<HumanoidEnemyData>();
                        host.ViewData=new AssetRefEntityViewData { Id=new AssetGuid { Value=p.ViewGuid } };
                        host.IsBoss=false;
                    }
                    break;
                case EnemyAssetRole.Controller:
                    if(p.IsGeneric)
                    {
                        if(a.TryCast<HumanoidEnemyAiControllerData>()!=null)
                            throw new InvalidOperationException("Generic profile received humanoid AI controller: " + p.Key);
                        var gai=a.Cast<AiControllerData>();
                        if(gai.UnlockActions!=null)
                            gai.UnlockActions.Actions=new Il2CppReferenceArray<UnlockActionSelection>(0);
                        gai.AffixMoveset=new AssetRefAffixMovesetData();
                    }
                    else
                    {
                        var ai=a.Cast<HumanoidEnemyAiControllerData>();
                        RequireWeapon(p.WeaponGuid);
                        if(p.OffhandGuid!=0) RequireWeapon(p.OffhandGuid);
                        ai.Weapon=new AssetRefEnemyWeaponData { Id=new AssetGuid { Value=p.EffectiveMainWeaponGuid } };
                        ai.OffHandItem=new AssetRefEnemyWeaponData { Id=new AssetGuid { Value=p.EffectiveOffhandWeaponGuid } };
                        // Preserve template ActionList (Unreachable / Player Is Healing anti-abuse actions).
                        ai.UnlockActions.Actions=new Il2CppReferenceArray<UnlockActionSelection>(0);
                        ai.AffixMoveset=new AssetRefAffixMovesetData();
                        if(p.CombatSpacing!=null) ApplyCombatSpacing(ai,p.CombatSpacing,p.Key);
                    }
                    break;
                case EnemyAssetRole.Npc:
                    var npcBase=a.Cast<NpcData>();
                    if(p.IsGeneric)
                    {
                        var gnpc=a.Cast<NpcGenericData>();
                        gnpc.EntityData=new AssetRefEntityData { Id=new AssetGuid { Value=p.HostGuid } };
                        gnpc.ControllerData=new AssetRefAiControllerData { Id=new AssetGuid { Value=p.ControllerGuid } };
                        gnpc.ViewDataOverride=new AssetRefEntityViewData { Id=new AssetGuid { Value=p.ViewGuid } };
                    }
                    else
                    {
                        var npc=a.Cast<NpcHumanoidEnemyData>();
                        npc.EntityData=new AssetRefHumanoidEnemyData { Id=new AssetGuid { Value=p.HostGuid } };
                        npc.ControllerData=new AssetRefHumanoidEnemyAiControllerData { Id=new AssetGuid { Value=p.ControllerGuid } };
                        npc.ViewDataOverride=new AssetRefEntityViewData { Id=new AssetGuid { Value=p.ViewGuid } };
                        npc.UseRandomGender=false;
                    }
                    npcBase.TeamData=new AssetRefTeamData { Id=new AssetGuid { Value=p.TeamGuid } };
                    npcBase.CharacterType=(CharacterType)p.CharacterType; npcBase.EnemyFaction=(EnemyFaction)p.EnemyFaction;
                    if(p.CombatStyle>0) npcBase.EnemyCombatStyle=(Il2Cpp.EnemyCombatStyle)p.CombatStyle;
                    if(p.AdditionalAffixes!=null)
                    {
                        for(int i=0;i<p.AdditionalAffixes.Length;i++) RequireAffix(p.AdditionalAffixes[i]);
                        npcBase.AdditionalAffixes=BuildAffixArray(p.AdditionalAffixes);
                    }
                    npcBase.SpawnRate=new FP { RawValue=0 };
                    npcBase.NativeRegions=new Il2CppSystem.Collections.Generic.List<GameplayBalanceRegions>();
                    // LootSource is a native value struct projected as a managed class.
                    // Its generated parameterless constructors collide; the getters box
                    // the existing native value, and the setters copy the complete value.
                    var emptyLoot=new Il2CppStructArray<AssetRefLootSourceData>(0);
                    ClearLoot(npcBase,"LootCollection",emptyLoot);
                    ClearLoot(npcBase,"LootCollectionTwoPlayer",emptyLoot);
                    ClearLoot(npcBase,"LootCollectionThreePlayer",emptyLoot);
                    ClearLoot(npcBase,"LootCollectionFourPlayer",emptyLoot);
                    break;
                case EnemyAssetRole.Weapon:
                    var w=a.Cast<EnemyWeaponData>();
                    if(p.BlockedActions!=null && p.BlockedActions.Length>0) PruneWeapon(w,p.BlockedActions);
                    if(p.UnmutedActions!=null && p.UnmutedActions.Length>0) UnmuteWeaponActions(w,p.UnmutedActions,p.Key);
                    if(p.ActionRepairs!=null && p.ActionRepairs.Length>0) RemapWeaponActions(w,p.ActionRepairs,p.Key);
                    if(p.ParriedHitReactionGuid>0)
                    {
                        RequireAction(p.ParriedHitReactionGuid);
                        w.ParriedHitReaction=new AssetRefActionData { Id=new AssetGuid { Value=p.ParriedHitReactionGuid } };
                    }
                    if(p.RecoilReactionGuid>0)
                    {
                        RequireAction(p.RecoilReactionGuid);
                        w.RecoilReaction=new AssetRefActionData { Id=new AssetGuid { Value=p.RecoilReactionGuid } };
                    }
                    break;
            }
        }

        private static List<TimelineActionData> CollectTimelines(ActionData action)
        {
            var result=new List<TimelineActionData>();
            var seen=new HashSet<IntPtr>();
            void Add(TimelineActionData timeline)
            {
                if(timeline!=null && timeline.Pointer!=IntPtr.Zero && seen.Add(timeline.Pointer))
                    result.Add(timeline);
            }
            Add(action.TimelineData);
            var states=action.States;
            if(states!=null)
                for(int i=0;i<states.Count;i++)
                    Add(states[i]);
            return result;
        }

        private void ConfigureActionRepair(ActionData action, EnemyActionRepair repair, string path)
        {
            var timelines=CollectTimelines(action);
            if(timelines.Count==0)
                throw new InvalidOperationException("Cloned action has no TimelineActionData: " + path);
            if(string.Equals(repair.Mode,EnemyRestorationCatalog.RepairModeConvertSpawnToProjectile,StringComparison.Ordinal))
            {
                RequireProjectile(repair.TargetGuid);
                int convertedTimelines=0;
                for(int t=0;t<timelines.Count;t++)
                {
                    var timeline=timelines[t];
                    var spawns=timeline.SpawnEntityEvents;
                    bool hadSpawns=spawns!=null && spawns.Count>0;
                    timeline.SpawnEntityEvents=new Il2CppSystem.Collections.Generic.List<ActionSpawnEntityEvent>();
                    if(!hadSpawns) continue;
                    var projectiles=new Il2CppSystem.Collections.Generic.List<ActionProjectileEvent>();
                    for(int k=0;k<repair.Projectiles.Length;k++)
                    {
                        var spec=repair.Projectiles[k];
                        var spawnParams=new SpawnTransformParams
                        {
                            PosType=SpawnPositioningType.ExplicitPivot,
                            OrientationType=SpawnOrientationType.PlayerOrientation,
                            BoneId=CharacterBoneId.None,
                            LocalPos=Vec3(spec.LocalPos),
                            LocalRot=Quat(0.0,0.0,0.0,1.0),
                            Range=default,
                            PlayerIndex=0,
                            UseSpawnDirection=false,
                            UseSpawnDirectionAsFallback=false,
                            SpawnDirection=default
                        };
                        var direction=new ActionProjectileDirectionSettings
                        {
                            Enabled=repair.DirectionEnabled,
                            IncludeMovement=repair.DirectionIncludeMovement,
                            TargetMoveSpeedMax=Fp(repair.DirectionTargetMoveSpeedMax),
                            HorizontalAngleMax=Fp(repair.DirectionHorizontalAngleMax),
                            HorizontalAngleOffset=Fp(repair.DirectionHorizontalAngleOffset),
                            TargetSnapConeAngle=Fp(repair.DirectionTargetSnapConeAngle),
                            DisableHoming=repair.DirectionDisableHoming
                        };
                        var ev=new ActionProjectileEvent
                        {
                            SpawnTime=Fp(spec.SpawnTime),
                            ReleaseTime=Fp(spec.ReleaseTime),
                            WindowsStartTime=Fp(spec.SpawnTime),
                            WindowEndTime=Fp(spec.ReleaseTime),
                            OverrideProjectile=new AssetRefProjectileData { Id=new AssetGuid { Value=repair.TargetGuid } },
                            SpawnParams=spawnParams,
                            FollowSpawnTransform=false,
                            TargetGroup=(DamageTargetGroup)repair.TargetGroup,
                            TargetMode=(ActionProjectileTargetMode)repair.TargetMode,
                            DirectionSettings=direction,
                            BehaviorOverride=default,
                            Charge=Fp(repair.Charge)
                        };
                        projectiles.Add(ev);
                    }
                    timeline.ProjectileEvents=projectiles;
                    convertedTimelines++;
                }
                if(convertedTimelines==0)
                    throw new InvalidOperationException("Action repair expected SpawnEntityEvents to convert: " + path);
            }
            else if(string.Equals(repair.Mode,EnemyRestorationCatalog.RepairModeReplaceSpawnEntity,StringComparison.Ordinal))
            {
                RequireEntity(repair.TargetGuid);
                int replaced=0;
                for(int t=0;t<timelines.Count;t++)
                {
                    var spawns=timelines[t].SpawnEntityEvents;
                    if(spawns==null) continue;
                    for(int i=0;i<spawns.Count;i++)
                    {
                        var ev=spawns[i];
                        if(ev==null) continue;
                        if(repair.ReplacedMissingGuid!=0 && ev.entityToSpawn.Id.Value!=repair.ReplacedMissingGuid) continue;
                        ev.entityToSpawn=new AssetRefEntityData { Id=new AssetGuid { Value=repair.TargetGuid } };
                        if(repair.LocalPosOverride!=null || repair.LocalRotOverride!=null)
                        {
                            var sp=ev.SpawnParams ?? new SpawnTransformParams();
                            if(repair.LocalPosOverride!=null) sp.LocalPos=Vec3(repair.LocalPosOverride);
                            if(repair.LocalRotOverride!=null) sp.LocalRot=Quat(repair.LocalRotOverride);
                            ev.SpawnParams=sp;
                        }
                        replaced++;
                    }
                }
                if(replaced==0)
                    throw new InvalidOperationException("Action repair found no matching SpawnEntityEvent to replace: " + path);
            }
            else
            {
                throw new InvalidOperationException("Unsupported action repair mode: " + repair.Mode);
            }
        }

        private void VerifyActionSerializerRoundTrip(ActionData action, EnemyActionRepair repair, string path)
        {
            var serializer=_frame.Context.AssetSerializer;
            var bytes=IAssetSerializerExtensions.AssetToByteArray(serializer,action);
            var copies=IAssetSerializerExtensions.AssetsFromByteArray(serializer,bytes);
            var copy=copies?.Length==1 ? copies[0]?.TryCast<ActionData>() : null;
            if(copy==null || copy.Pointer==action.Pointer || !MatchesAction(copy,repair))
                throw new InvalidOperationException("Repaired action failed asset serializer round-trip fidelity check: " + path);
        }

        private static bool Vec3Matches(FPVector3 actual, double[] expected) =>
            actual.X.RawValue==EnemyRestorationRegistration.ToFpRaw(expected[0]) &&
            actual.Y.RawValue==EnemyRestorationRegistration.ToFpRaw(expected[1]) &&
            actual.Z.RawValue==EnemyRestorationRegistration.ToFpRaw(expected[2]);

        private static bool QuatMatches(FPQuaternion actual, double x, double y, double z, double w) =>
            actual.X.RawValue==EnemyRestorationRegistration.ToFpRaw(x) &&
            actual.Y.RawValue==EnemyRestorationRegistration.ToFpRaw(y) &&
            actual.Z.RawValue==EnemyRestorationRegistration.ToFpRaw(z) &&
            actual.W.RawValue==EnemyRestorationRegistration.ToFpRaw(w);

        private static bool MatchesAction(ActionData action, EnemyActionRepair repair)
        {
            if(action==null || repair==null) return false;
            var timelines=CollectTimelines(action);
            if(timelines.Count==0) return false;
            if(string.Equals(repair.Mode,EnemyRestorationCatalog.RepairModeConvertSpawnToProjectile,StringComparison.Ordinal))
            {
                int matchedTimelines=0;
                for(int t=0;t<timelines.Count;t++)
                {
                    var timeline=timelines[t];
                    if(timeline.SpawnEntityEvents!=null && timeline.SpawnEntityEvents.Count>0) return false;
                    var projs=timeline.ProjectileEvents;
                    if(projs==null || projs.Count==0) continue;
                    if(projs.Count!=repair.Projectiles.Length) return false;
                    for(int k=0;k<projs.Count;k++)
                    {
                        var ev=projs[k];
                        var spec=repair.Projectiles[k];
                        if(ev==null || ev.OverrideProjectile.Id.Value!=repair.TargetGuid) return false;
                        if(ev.SpawnTime.RawValue!=EnemyRestorationRegistration.ToFpRaw(spec.SpawnTime) ||
                            ev.ReleaseTime.RawValue!=EnemyRestorationRegistration.ToFpRaw(spec.ReleaseTime) ||
                            ev.WindowsStartTime.RawValue!=EnemyRestorationRegistration.ToFpRaw(spec.SpawnTime) ||
                            ev.WindowEndTime.RawValue!=EnemyRestorationRegistration.ToFpRaw(spec.ReleaseTime))
                            return false;
                        var sp=ev.SpawnParams;
                        if(sp==null || sp.PosType!=SpawnPositioningType.ExplicitPivot ||
                            sp.OrientationType!=SpawnOrientationType.PlayerOrientation ||
                            sp.BoneId!=CharacterBoneId.None || !Vec3Matches(sp.LocalPos,spec.LocalPos) ||
                            !QuatMatches(sp.LocalRot,0.0,0.0,0.0,1.0) || sp.UseSpawnDirection || sp.UseSpawnDirectionAsFallback)
                            return false;
                        if(ev.FollowSpawnTransform || (int)ev.TargetGroup!=repair.TargetGroup ||
                            (int)ev.TargetMode!=repair.TargetMode ||
                            ev.Charge.RawValue!=EnemyRestorationRegistration.ToFpRaw(repair.Charge))
                            return false;
                        var ds=ev.DirectionSettings;
                        if(ds==null || ds.Enabled!=repair.DirectionEnabled || ds.IncludeMovement!=repair.DirectionIncludeMovement ||
                            ds.TargetMoveSpeedMax.RawValue!=EnemyRestorationRegistration.ToFpRaw(repair.DirectionTargetMoveSpeedMax) ||
                            ds.HorizontalAngleMax.RawValue!=EnemyRestorationRegistration.ToFpRaw(repair.DirectionHorizontalAngleMax) ||
                            ds.HorizontalAngleOffset.RawValue!=EnemyRestorationRegistration.ToFpRaw(repair.DirectionHorizontalAngleOffset) ||
                            ds.TargetSnapConeAngle.RawValue!=EnemyRestorationRegistration.ToFpRaw(repair.DirectionTargetSnapConeAngle) ||
                            ds.DisableHoming!=repair.DirectionDisableHoming)
                            return false;
                    }
                    matchedTimelines++;
                }
                return matchedTimelines>0;
            }
            if(string.Equals(repair.Mode,EnemyRestorationCatalog.RepairModeReplaceSpawnEntity,StringComparison.Ordinal))
            {
                int targetMatches=0;
                for(int t=0;t<timelines.Count;t++)
                {
                    var spawns=timelines[t].SpawnEntityEvents;
                    if(spawns==null) continue;
                    for(int i=0;i<spawns.Count;i++)
                    {
                        var ev=spawns[i];
                        if(ev==null) return false;
                        long id=ev.entityToSpawn.Id.Value;
                        if(repair.ReplacedMissingGuid!=0 && id==repair.ReplacedMissingGuid) return false;
                        if(id!=repair.TargetGuid) continue;
                        if(repair.LocalPosOverride!=null && (ev.SpawnParams==null || !Vec3Matches(ev.SpawnParams.LocalPos,repair.LocalPosOverride)))
                            return false;
                        if(repair.LocalRotOverride!=null && (ev.SpawnParams==null || !QuatMatches(ev.SpawnParams.LocalRot,
                            repair.LocalRotOverride[0],repair.LocalRotOverride[1],repair.LocalRotOverride[2],repair.LocalRotOverride[3])))
                            return false;
                        targetMatches++;
                    }
                }
                return targetMatches>0;
            }
            return false;
        }

        private static void ApplyCombatSpacing(HumanoidEnemyAiControllerData ai, EnemyCombatSpacing spacing, string profileKey)
        {
            ai.UnlockActionsFromSlot=(MeleeWeaponSlot)spacing.UnlockActionsFromSlot;
            var combat=ai.CombatConfig ?? throw new InvalidOperationException("Humanoid CombatConfig missing: " + profileKey);
            var strafe=combat.StrafeConfig ?? throw new InvalidOperationException("Humanoid StrafeConfig missing: " + profileKey);
            strafe.EnableStrafe=spacing.EnableStrafe;
            strafe.StrafeDistanceMin=Fp(spacing.StrafeDistanceMin);
            strafe.StrafeDistanceOpt=Fp(spacing.StrafeDistanceOpt);
            strafe.StrafeDistanceMax=Fp(spacing.StrafeDistanceMax);
            strafe.BackAwaySpeed=Fp(spacing.BackAwaySpeed);
            var chase=combat.ChaseConfig ?? throw new InvalidOperationException("Humanoid ChaseConfig missing: " + profileKey);
            chase.EnableChase=spacing.EnableChase;
        }

        private static bool CombatSpacingMatches(HumanoidEnemyAiControllerData ai, EnemyCombatSpacing spacing)
        {
            if(spacing==null) return true;
            var combat=ai.CombatConfig;
            var strafe=combat?.StrafeConfig;
            var chase=combat?.ChaseConfig;
            return (int)ai.UnlockActionsFromSlot==spacing.UnlockActionsFromSlot &&
                strafe!=null && strafe.EnableStrafe==spacing.EnableStrafe &&
                strafe.StrafeDistanceMin.RawValue==EnemyRestorationRegistration.ToFpRaw(spacing.StrafeDistanceMin) &&
                strafe.StrafeDistanceOpt.RawValue==EnemyRestorationRegistration.ToFpRaw(spacing.StrafeDistanceOpt) &&
                strafe.StrafeDistanceMax.RawValue==EnemyRestorationRegistration.ToFpRaw(spacing.StrafeDistanceMax) &&
                strafe.BackAwaySpeed.RawValue==EnemyRestorationRegistration.ToFpRaw(spacing.BackAwaySpeed) &&
                chase!=null && chase.EnableChase==spacing.EnableChase;
        }

        private static void ForEachWeaponSelection(EnemyWeaponData weapon, Action<ActionSelection> visitor)
        {
            var groups=weapon.ActionList?.ActionGroups;
            var unlocks=weapon.UnlockActions?.Actions;
            if(groups==null || unlocks==null)
                throw new InvalidOperationException("Enemy weapon action containers are missing.");
            for(int i=0;i<groups.Length;i++)
            {
                var group=groups[i];
                if(group==null || group.Actions==null)
                    throw new InvalidOperationException("Enemy weapon action group is missing.");
                for(int j=0;j<group.Actions.Length;j++)
                {
                    var entry=group.Actions[j];
                    if(entry==null) throw new InvalidOperationException("Null weapon action selection.");
                    visitor(entry);
                }
            }
            for(int i=0;i<unlocks.Length;i++)
            {
                var unlock=unlocks[i];
                if(unlock==null || unlock.Action==null)
                    throw new InvalidOperationException("Null weapon unlock action selection.");
                visitor(unlock.Action);
            }
        }

        private static void UnmuteWeaponActions(EnemyWeaponData weapon, long[] unmuted, string profileKey)
        {
            var found=new HashSet<long>();
            ForEachWeaponSelection(weapon, entry =>
            {
                long id=entry.Data.Id.Value;
                if(!EnemyRestorationRegistration.ShouldUnmuteAction(id,unmuted)) return;
                if(entry.DebugParams==null) entry.DebugParams=new ActionDebugParams();
                entry.DebugParams.Mute=false;
                found.Add(id);
            });
            for(int i=0;i<unmuted.Length;i++)
                if(!found.Contains(unmuted[i]))
                    throw new InvalidOperationException("Expected unmuted weapon action not found on " + profileKey + ": " + unmuted[i]);
        }

        private static void RemapWeaponActions(EnemyWeaponData weapon, EnemyActionRepair[] repairs, string profileKey)
        {
            var matchedSources=new HashSet<long>();
            ForEachWeaponSelection(weapon, entry =>
            {
                long primary=entry.Data.Id.Value;
                long remapped=EnemyRestorationRegistration.RemapActionGuid(primary,repairs);
                if(remapped!=primary)
                {
                    entry.Data=new AssetRefCommonActionData { Id=new AssetGuid { Value=remapped } };
                    matchedSources.Add(primary);
                }
                var combos=entry.ComboParams;
                if(combos==null) return;
                for(int k=0;k<combos.Length;k++)
                {
                    var combo=combos[k];
                    if(combo==null) continue;
                    long comboId=combo.Action.Id.Value;
                    long remappedCombo=EnemyRestorationRegistration.RemapActionGuid(comboId,repairs);
                    if(remappedCombo!=comboId)
                    {
                        combo.Action=new AssetRefCommonActionData { Id=new AssetGuid { Value=remappedCombo } };
                        matchedSources.Add(comboId);
                    }
                }
            });
            for(int i=0;i<repairs.Length;i++)
                if(!matchedSources.Contains(repairs[i].SourceActionGuid))
                    throw new InvalidOperationException("Action repair source not referenced by weapon " + profileKey + ": " + repairs[i].SourceActionGuid);
        }

        private static bool WeaponActionsRemapped(EnemyWeaponData weapon, EnemyActionRepair[] repairs)
        {
            if(repairs==null || repairs.Length==0) return true;
            var sources=new HashSet<long>();
            var expectedClones=new HashSet<long>();
            for(int i=0;i<repairs.Length;i++)
            {
                sources.Add(repairs[i].SourceActionGuid);
                expectedClones.Add(repairs[i].ClonedActionGuid);
            }
            var seenClones=new HashSet<long>();
            bool ok=true;
            ForEachWeaponSelection(weapon, entry =>
            {
                long primary=entry.Data.Id.Value;
                if(sources.Contains(primary)) ok=false;
                if(expectedClones.Contains(primary)) seenClones.Add(primary);
                var combos=entry.ComboParams;
                if(combos==null) return;
                for(int k=0;k<combos.Length;k++)
                {
                    var combo=combos[k];
                    if(combo==null) continue;
                    long comboId=combo.Action.Id.Value;
                    if(sources.Contains(comboId)) ok=false;
                    if(expectedClones.Contains(comboId)) seenClones.Add(comboId);
                }
            });
            return ok && seenClones.Count==expectedClones.Count;
        }

        private static bool WeaponActionsUnmuted(EnemyWeaponData weapon, long[] unmuted, EnemyActionRepair[] repairs)
        {
            if(unmuted==null || unmuted.Length==0) return true;
            var expected=new HashSet<long>();
            for(int i=0;i<unmuted.Length;i++)
                expected.Add(EnemyRestorationRegistration.RemapActionGuid(unmuted[i],repairs));
            var seen=new HashSet<long>();
            bool ok=true;
            ForEachWeaponSelection(weapon, entry =>
            {
                long id=entry.Data.Id.Value;
                if(!expected.Contains(id)) return;
                if(entry.DebugParams!=null && entry.DebugParams.Mute) ok=false;
                seen.Add(id);
            });
            return ok && seen.Count==expected.Count;
        }

        private static Il2CppStructArray<AssetRefAffixData> BuildAffixArray(long[] guids)
        {
            var result=new Il2CppStructArray<AssetRefAffixData>(guids.Length);
            for(int i=0;i<guids.Length;i++)
                result[i]=new AssetRefAffixData { Id=new AssetGuid { Value=guids[i] } };
            return result;
        }

        private static void ClearLoot(NpcData npc, string fieldName,
            Il2CppStructArray<AssetRefLootSourceData> empty)
        {
            // LootSource is a native value struct projected as a class. Its NpcData
            // setter copies the whole struct with cpblk, skipping the GC barrier.
            // Write the sole native reference field in place through IL2CPP instead.
            var outer=IL2CPP.il2cpp_class_get_field_from_name(
                Il2CppClassPointerStore<NpcData>.NativeClassPtr,fieldName);
            var lootClass=Il2CppClassPointerStore<LootSource>.NativeClassPtr;
            var inner=IL2CPP.il2cpp_class_get_field_from_name(lootClass,"Sources");
            uint alignment=0;
            var size=IL2CPP.il2cpp_class_value_size(lootClass,ref alignment);
            if(outer==IntPtr.Zero || inner==IntPtr.Zero || size<=0 ||
                !IL2CPP.il2cpp_class_is_valuetype(lootClass))
                throw new InvalidOperationException("NPC loot field ABI is incompatible: " + fieldName);
            var innerOffset=checked((int)IL2CPP.il2cpp_field_get_offset(inner))-2*IntPtr.Size;
            if(innerOffset<0 || innerOffset+IntPtr.Size>size)
                throw new InvalidOperationException("NPC loot source offset is invalid.");
            var offset=checked((int)IL2CPP.il2cpp_field_get_offset(outer)+innerOffset);
            IL2CPP.il2cpp_gc_wbarrier_set_field(npc.Pointer,IntPtr.Add(npc.Pointer,offset),empty.Pointer);
        }

        private void RequireWeapon(long guid)
        {
            var asset=_frame.Context.ResourceManager.GetAsset(new AssetGuid { Value=guid });
            if(asset==null || asset.TryCast<EnemyWeaponData>()==null)
                throw new InvalidOperationException("Original enemy weapon/shield is missing: " + guid);
        }

        private void RequireAffix(long guid)
        {
            var asset=_frame.Context.ResourceManager.GetAsset(new AssetGuid { Value=guid });
            if(asset==null || asset.TryCast<AffixData>()==null)
                throw new InvalidOperationException("Enemy affix asset is missing: " + guid);
        }

        private void RequireAction(long guid)
        {
            var asset=_frame.Context.ResourceManager.GetAsset(new AssetGuid { Value=guid });
            if(asset==null || asset.TryCast<ActionData>()==null)
                throw new InvalidOperationException("Enemy reaction action asset is missing: " + guid);
        }

        private void RequireProjectile(long guid)
        {
            var asset=_frame.Context.ResourceManager.GetAsset(new AssetGuid { Value=guid });
            if(asset==null || asset.TryCast<ProjectileData>()==null)
                throw new InvalidOperationException("Replacement projectile asset is missing: " + guid);
        }

        private void RequireEntity(long guid)
        {
            var asset=_frame.Context.ResourceManager.GetAsset(new AssetGuid { Value=guid });
            if(asset==null || asset.TryCast<EntityData>()==null)
                throw new InvalidOperationException("Replacement spawn entity asset is missing: " + guid);
        }

        private static bool Keep(ActionSelection entry, long[] blocked)
        {
            if(entry==null) throw new InvalidOperationException("Null weapon action selection.");
            var combos=entry.ComboParams;
            return EnemyRestorationRegistration.KeepAction(entry.Data.Id.Value,
                combos==null?Array.Empty<long>():combos.Select(c=>c.Action.Id.Value),blocked);
        }
        private static void PruneWeapon(EnemyWeaponData weapon, long[] blocked)
        {
            int removed=0;
            var groups=weapon.ActionList?.ActionGroups;
            if(groups==null || weapon.UnlockActions==null || weapon.UnlockActions.Actions==null)
                throw new InvalidOperationException("Enemy weapon action containers are missing.");
            for(int i=0;i<groups.Length;i++)
            {
                var group=groups[i];
                if(group==null || group.Actions==null)
                    throw new InvalidOperationException("Enemy weapon action group is missing.");
                var before=group.Actions;
                var keep=before.Where(a=>Keep(a,blocked)).ToArray(); removed+=before.Length-keep.Length;
                if(keep.Length!=before.Length) SetGroupActions(groups,i,BuildActionArray(keep));
            }
            var unlocks=weapon.UnlockActions.Actions;
            var keptUnlocks=unlocks.Where(u=>Keep(u.Action,blocked)).ToArray(); removed+=unlocks.Length-keptUnlocks.Length;
            if(keptUnlocks.Length!=unlocks.Length)
                weapon.UnlockActions.Actions=BuildUnlockArray(keptUnlocks);
            if(removed==0 || !WeaponIsPruned(weapon,blocked))
                throw new InvalidOperationException("Expected incomplete weapon action was not fully pruned.");
        }

        private static Il2CppReferenceArray<ActionSelection> BuildActionArray(ActionSelection[] actions)
        {
            var result=new Il2CppReferenceArray<ActionSelection>(actions.Length);
            var elementSize=IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(result.Pointer));
            if(elementSize!=IntPtr.Size)
                throw new InvalidOperationException("Action reference array ABI is incompatible.");
            for(int i=0;i<actions.Length;i++)
            {
                if(actions[i]==null) throw new InvalidOperationException("Null retained weapon action.");
                var target=IntPtr.Add(result.Pointer,checked(4*IntPtr.Size+i*elementSize));
                IL2CPP.il2cpp_gc_wbarrier_set_field(result.Pointer,target,actions[i].Pointer);
            }
            return result;
        }

        private static Il2CppReferenceArray<UnlockActionSelection> BuildUnlockArray(UnlockActionSelection[] unlocks)
        {
            // Native UnlockActionSelection contains only MinLevel (byte) and
            // Action (reference). Populate a new value array without the
            // generated indexer's barrier-free CopyBlock.
            var result=new Il2CppReferenceArray<UnlockActionSelection>(unlocks.Length);
            var klass=Il2CppClassPointerStore<UnlockActionSelection>.NativeClassPtr;
            uint alignment=0;
            var size=IL2CPP.il2cpp_class_value_size(klass,ref alignment);
            var elementSize=IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(result.Pointer));
            var levelField=IL2CPP.il2cpp_class_get_field_from_name(klass,"MinLevel");
            var actionField=IL2CPP.il2cpp_class_get_field_from_name(klass,"Action");
            if(levelField==IntPtr.Zero || actionField==IntPtr.Zero || size<=0 ||
                size!=elementSize || !IL2CPP.il2cpp_class_is_valuetype(klass))
                throw new InvalidOperationException("Unlock action array ABI is incompatible.");
            var levelOffset=checked((int)IL2CPP.il2cpp_field_get_offset(levelField))-2*IntPtr.Size;
            var actionOffset=checked((int)IL2CPP.il2cpp_field_get_offset(actionField))-2*IntPtr.Size;
            if(levelOffset<0 || levelOffset>=size || actionOffset<0 || actionOffset+IntPtr.Size>size)
                throw new InvalidOperationException("Unlock action field offsets are invalid.");
            for(int i=0;i<unlocks.Length;i++)
            {
                var item=unlocks[i];
                if(item==null || item.Action==null) throw new InvalidOperationException("Null retained unlock action.");
                var element=IntPtr.Add(result.Pointer,checked(4*IntPtr.Size+i*elementSize));
                Marshal.WriteByte(IntPtr.Add(element,levelOffset),item.MinLevel);
                IL2CPP.il2cpp_gc_wbarrier_set_field(result.Pointer,
                    IntPtr.Add(element,actionOffset),item.Action.Pointer);
            }
            return result;
        }

        private static void SetGroupActions(Il2CppReferenceArray<ActionSelectionGroup> groups,
            int index, Il2CppReferenceArray<ActionSelection> actions)
        {
            // ActionSelectionGroup is a native value struct with reference fields.
            // ReferenceArray<T> reads it by boxing; mutating that box does not
            // update the array. Its generated indexer writes by CopyBlock without
            // a GC barrier, so write only the changed reference through IL2CPP.
            var groupClass=Il2CppClassPointerStore<ActionSelectionGroup>.NativeClassPtr;
            uint alignment=0;
            var valueSize=IL2CPP.il2cpp_class_value_size(groupClass,ref alignment);
            var arrayClass=IL2CPP.il2cpp_object_get_class(groups.Pointer);
            var elementSize=IL2CPP.il2cpp_array_element_size(arrayClass);
            var field=IL2CPP.il2cpp_class_get_field_from_name(groupClass,"Actions");
            if(field==IntPtr.Zero || valueSize<=0 || valueSize!=elementSize ||
                !IL2CPP.il2cpp_class_is_valuetype(groupClass))
                throw new InvalidOperationException("Action group array ABI is incompatible.");
            var boxedOffset=checked((int)IL2CPP.il2cpp_field_get_offset(field));
            var offset=boxedOffset-2*IntPtr.Size;
            if(offset<0 || offset+IntPtr.Size>elementSize || index<0 || index>=groups.Length)
                throw new InvalidOperationException("Action group field offset is invalid.");
            // The installed Interop.Runtime ArrayStartPointer uses an Il2CppObject
            // header plus bounds and max_length: four pointer-sized fields on x64.
            var target=IntPtr.Add(groups.Pointer,checked(4*IntPtr.Size+index*elementSize+offset));
            IL2CPP.il2cpp_gc_wbarrier_set_field(groups.Pointer,target,actions.Pointer);
        }

        private static bool WeaponIsPruned(EnemyWeaponData weapon, long[] blocked)
        {
            var groups=weapon.ActionList?.ActionGroups;
            var unlocks=weapon.UnlockActions?.Actions;
            if(groups==null || unlocks==null) return false;
            int retained=0;
            for(int i=0;i<groups.Length;i++)
            {
                var group=groups[i];
                if(group==null || group.Actions==null) return false;
                for(int j=0;j<group.Actions.Length;j++)
                {
                    if(!Keep(group.Actions[j],blocked)) return false;
                    retained++;
                }
            }
            for(int i=0;i<unlocks.Length;i++)
            {
                var unlock=unlocks[i];
                if(unlock==null || !Keep(unlock.Action,blocked)) return false;
                retained++;
            }
            return retained>0;
        }

        private static bool AffixesMatch(Il2CppStructArray<AssetRefAffixData> actual, long[] expected)
        {
            if(expected==null) return true;
            if(actual==null || actual.Length!=expected.Length) return false;
            for(int i=0;i<expected.Length;i++)
                if(actual[i].Id.Value!=expected[i]) return false;
            return true;
        }

        public bool Matches(object obj, EnemyAssetDefinition d)
        {
            var a=obj as AssetObject;
            if(a==null || a.Guid.Value!=d.Guid || a.Path!=d.Path || !IsRole(a,d.Role)) return false;
            var p=d.Profile;
            switch(d.Role)
            {
                case EnemyAssetRole.Action:
                    return MatchesAction(a.TryCast<ActionData>(),d.ActionRepair);
                case EnemyAssetRole.Host:
                    if(p.IsGeneric)
                    {
                        var ghost=a.TryCast<GenericNpcEntityData>();
                        return ghost!=null && ghost.ViewData.Id.Value==p.ViewGuid && !ghost.IsBoss;
                    }
                    var host=a.TryCast<HumanoidEnemyData>();
                    return host!=null && host.ViewData.Id.Value==p.ViewGuid && !host.IsBoss;
                case EnemyAssetRole.Controller:
                    if(p.IsGeneric)
                    {
                        if(a.TryCast<HumanoidEnemyAiControllerData>()!=null) return false;
                        var gai=a.TryCast<AiControllerData>();
                        return gai!=null && gai.AffixMoveset.Id.Value==0 &&
                            (gai.UnlockActions?.Actions==null || gai.UnlockActions.Actions.Length==0);
                    }
                    var ai=a.TryCast<HumanoidEnemyAiControllerData>();
                    return ai!=null && ai.Weapon.Id.Value==p.EffectiveMainWeaponGuid &&
                        ai.OffHandItem.Id.Value==p.EffectiveOffhandWeaponGuid && ai.AffixMoveset.Id.Value==0 &&
                        ai.UnlockActions.Actions.Length==0 && CombatSpacingMatches(ai,p.CombatSpacing);
                case EnemyAssetRole.Npc:
                    var nb=a.Cast<NpcData>();
                    bool identityOk;
                    if(p.IsGeneric)
                    {
                        var gn=a.TryCast<NpcGenericData>();
                        identityOk=gn!=null && gn.EntityData.Id.Value==p.HostGuid && gn.ControllerData.Id.Value==p.ControllerGuid &&
                            gn.ViewDataOverride.Id.Value==p.ViewGuid;
                    }
                    else
                    {
                        var n=a.TryCast<NpcHumanoidEnemyData>();
                        identityOk=n!=null && n.EntityData.Id.Value==p.HostGuid && n.ControllerData.Id.Value==p.ControllerGuid &&
                            n.ViewDataOverride.Id.Value==p.ViewGuid && !n.UseRandomGender;
                    }
                    return identityOk &&
                        nb.EntityDataAssetRef.Id.Value==p.HostGuid && nb.ControllerDataAssetRef.Id.Value==p.ControllerGuid &&
                        nb.TeamData.Id.Value==p.TeamGuid &&
                        (int)nb.CharacterType==p.CharacterType && (int)nb.EnemyFaction==p.EnemyFaction &&
                        (p.CombatStyle<=0 || (int)nb.EnemyCombatStyle==p.CombatStyle) &&
                        AffixesMatch(nb.AdditionalAffixes,p.AdditionalAffixes) &&
                        nb.SpawnRate.RawValue==0 && nb.NativeRegions!=null && nb.NativeRegions.Count==0 &&
                        EmptyLoot(nb.LootCollection) && EmptyLoot(nb.LootCollectionTwoPlayer) &&
                        EmptyLoot(nb.LootCollectionThreePlayer) && EmptyLoot(nb.LootCollectionFourPlayer);
                case EnemyAssetRole.Weapon:
                    var w=a.Cast<EnemyWeaponData>();
                    if(p.BlockedActions!=null && p.BlockedActions.Length>0 && !WeaponIsPruned(w,p.BlockedActions)) return false;
                    if(p.ActionRepairs!=null && p.ActionRepairs.Length>0 && !WeaponActionsRemapped(w,p.ActionRepairs)) return false;
                    if(p.UnmutedActions!=null && p.UnmutedActions.Length>0 && !WeaponActionsUnmuted(w,p.UnmutedActions,p.ActionRepairs)) return false;
                    if(p.ParriedHitReactionGuid>0 && w.ParriedHitReaction.Id.Value!=p.ParriedHitReactionGuid) return false;
                    if(p.RecoilReactionGuid>0 && w.RecoilReaction.Id.Value!=p.RecoilReactionGuid) return false;
                    return true;
                default:return true;
            }
        }
        private static bool EmptyLoot(LootSource loot) => loot!=null && loot.Sources!=null && loot.Sources.Length==0;
        public void Register(object asset, EnemyAssetDefinition d)
        {
            var a=(AssetObject)asset;
            if(((ulong)d.Guid>>62)!=3 || _attemptedPointers.ContainsKey(d.Guid) ||
                !Matches(a,d) || Find(d.Guid)!=null)
                throw new InvalidOperationException("Enemy asset changed or GUID occupied before registration: " + d.Path);
            // Native DynamicAssetDB.AddAsset(asset, explicitGuid) rejects an
            // asset whose own Guid is already nonzero. The explicit ID is applied
            // by AddAsset after its collision and dynamic-type checks.
            a.Guid=new AssetGuid { Value=0 };
            // Record ownership only when about to enter the native insertion.
            // The caller includes this slot in rollback even if AddAsset throws.
            _attemptedPointers.Add(d.Guid,a.Pointer);
            _frame.AddAsset(a,new AssetGuid { Value=d.Guid });
        }
        public void Remove(EnemyAssetDefinition d)
        {
            if(!_attemptedPointers.TryGetValue(d.Guid,out var attemptedPointer)) return;
            var found=Find(d.Guid);
            if(found==null) { _attemptedPointers.Remove(d.Guid); return; }
            if(((AssetObject)found).Pointer!=attemptedPointer)
                throw new InvalidOperationException("Refusing to remove an asset with a different native pointer: " + d.Path);
            if(!_frame.DisposeAsset(new AssetGuid { Value=d.Guid })) throw new InvalidOperationException("Enemy rollback disposal failed: " + d.Path);
            _attemptedPointers.Remove(d.Guid);
        }
    }
}
