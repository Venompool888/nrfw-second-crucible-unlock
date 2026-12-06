using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppQuantum;
using MelonLoader;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        // ---- T-139: entities spawned by a raised minion (Broken Vow shield, Siren splits, Boomer worms) ----
        // Spawned children come through SpawningAPI.SpawnMinion (0x5B461A0): ActionData.SpawnMinion and
        // SplitActionData.PerformSplit also emit OnMinionSpawnedByAction, while CascadeInstanceComponent.SpawnNpc
        // (Plagued Boomer's 4 worms) skips OnMinionSpawnedByAction. Hooking SpawningAPI.SpawnMinion covers all callers;
        // OnMinionSpawnedByAction stays as an idempotent backstop. Promoting children with RaisedMinionComponent keeps
        // their creator's RaiseActionGuid tint (green for Boss Rune / Raise, blue for Revive), enables Siren gen-2 splits
        // and friendly-fire protection, and lets native CountActiveMinions count overflow toward the 5-minion summon cap.
        //
        // In public 22928553, ExecutionerData.AttachShield (0x5A50D90) is inlined into ActionData.UpdateCustomEvents
        // (0x5B8CC50) for ActionEventId.ExecutionerAttachShield (667), which reads SpawnerRefComponent and calls
        // NpcSpawnerData.DestroyAllSpawnedMinions (0x59CD170) without null/component checks.

        private static bool _spawnedAlliesTeam = true;
        private static int _spawningApiHit, _spawnedHit, _spawnedLogs, _attachShieldHit, _attachShieldLogs, _destroyMinionsHit, _destroyMinionsLogs;
        private static int _minionCompIndex = -1, _spawnerRefCompIndex = -1, _pawnCompIndex = -1, _npcSpawnerCompIndex = -1;
        private static int _raisedMinionCompIndex = -1, _instanceData16CompIndex = -1;
        private static Il2CppSystem.Collections.Generic.List<EntityRef> _spawnedEntityScan;
        private static readonly List<EntityRef> AttachShieldChildren = new();

        private static void InstallSpawnedMinionAllies(MelonPreferences_Category category)
        {
            _spawnedAlliesTeam = category.CreateEntry("minion_spawned_allies", true,
                description: "true = entities a raised minion spawns (Broken Vow's shield, Siren splits, Boomer worms) join the minion's team and raised appearance; false = keep their own team. Missing nav data is always repaired.").Value;
            var h = new HarmonyLib.Harmony("NRFW.Necromancy.SpawnedMinionAllies");
            try
            {
                Patch(h, typeof(SpawningAPI), "SpawnMinion",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(AssetRefNpcData), typeof(bool) }, nameof(AfterSpawningApiSpawnMinion), typeof(EntityRef));
                Patch(h, typeof(AiControllerSystem), "OnMinionSpawnedByAction",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef), typeof(AssetRefActionData) }, nameof(AfterMinionSpawnedByAction));
                PatchPrefix(h, typeof(ActionData), "UpdateCustomEvents",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(int) }, nameof(BeforeActionUpdateCustomEvents), typeof(void));
                PatchPrefix(h, typeof(NpcSpawnerData), "DestroyAllSpawnedMinions",
                    new[] { typeof(Frame), typeof(EntityRef) }, nameof(BeforeDestroyAllSpawnedMinions), typeof(void));
                Write("spawned-minion hook installed team=" + _spawnedAlliesTeam);
            }
            catch (Exception e) { h.UnpatchSelf(); Write("spawned-minion hook FAILED " + e.GetType().Name + ": " + e.Message); }
        }

        // __0 frame, __1 creator, __result spawned entity.
        private static void AfterSpawningApiSpawnMinion(Frame __0, EntityRef __1, EntityRef __result)
        {
            if (!_enabled || __0 == null || !__1.IsValid || !__result.IsValid || IsHotSlimmed(__0)) return;
            try
            {
                FirstHit(ref _spawningApiHit, nameof(AfterSpawningApiSpawnMinion));
                RepairSpawnedMinion(__0, __1, __result, "spawn");
            }
            catch (Exception e) { Error("spawning-api-minion", e); }
        }

        // __0 frame, __1 creator, __2 spawned entity. Idempotent backstop after SpawningAPI.SpawnMinion.
        private static void AfterMinionSpawnedByAction(Frame __0, EntityRef __1, EntityRef __2)
        {
            if (!_enabled || __0 == null || !__1.IsValid || !__2.IsValid || IsHotSlimmed(__0)) return;
            try
            {
                FirstHit(ref _spawnedHit, nameof(AfterMinionSpawnedByAction));
                RepairSpawnedMinion(__0, __1, __2, "action");
            }
            catch (Exception e) { Error("spawned-minion", e); }
        }

        // Runs on every simulated frame that performs the spawn (predicted and verified) so the change is part of the
        // deterministic frame state; only verified frames log and register view tracking.
        private static unsafe void RepairSpawnedMinion(Frame f, EntityRef creator, EntityRef spawned, string source)
        {
            bool creatorRaised = EntityRefExtensions.Has<RaisedMinionComponent>(creator, f);
            if (!creatorRaised) return;
            bool spawnedRaised = EntityRefExtensions.Has<RaisedMinionComponent>(spawned, f);
            bool creatorNav = EntityRefExtensions.Has<UseNavDataComponent>(creator, f);
            bool spawnedNav = EntityRefExtensions.Has<UseNavDataComponent>(spawned, f);
            int creatorNavIdx = creatorNav ? ReadSpawnedNavIndex(f, creator) : 0;
            int spawnedNavIdx = spawnedNav ? ReadSpawnedNavIndex(f, spawned) : 0;
            bool navDiffers = creatorNav && spawnedNav && creatorNavIdx > 0 && creatorNavIdx != spawnedNavIdx;
            long creatorTeam = ReadTeam(f, creator), spawnedTeam = ReadTeam(f, spawned);
            var fix = NecromancyPolicy.PlanSpawnedMinion(creatorRaised, spawnedRaised, _spawnedAlliesTeam,
                creatorTeam, spawnedTeam, creatorNav, spawnedNav, navDiffers);
            if (fix == NecromancyPolicy.SpawnedMinionFix.None) return;

            bool verified = f.IsVerified;
            string npc = verified ? MinionNpcText(f, spawned) : null;   // read before a possible kill

            string navResult = "";
            bool kill = (fix & NecromancyPolicy.SpawnedMinionFix.Kill) != 0;
            if ((fix & NecromancyPolicy.SpawnedMinionFix.Nav) != 0)
            {
                // Missing UseNavDataComponent must still end in Kill; if spawned already had one, keep it alive on error.
                try { navResult = CopyNavData(f, creator, spawned, out bool ok); if (!spawnedNav && !ok) kill = true; }
                catch (Exception e) { navResult = " nav=copy-ERROR " + e.GetType().Name; if (!spawnedNav) kill = true; }
            }

            string applied;
            if (kill)
            {
                // Same path as minion lifetime expiry; the creator's entity data sees an ordinary death.
                DamageAPI.Kill(f, spawned, default, default, PoiseLevel.None, true, DamageFlags.None, DamageVisualType.None);
                applied = "KILLED";
            }
            else
            {
                applied = (fix & NecromancyPolicy.SpawnedMinionFix.Nav) != 0 ? "nav" : "";
                if ((fix & NecromancyPolicy.SpawnedMinionFix.Team) != 0)
                {
                    var t = EntityRefExtensions.Get<TeamComponent>(spawned, f);
                    if (t != null)
                    {
                        t->Data = new AssetRefTeamData { Id = new AssetGuid { Value = creatorTeam } };
                        applied += (applied.Length > 0 ? "+" : "") + "team";
                    }
                }
                if ((fix & NecromancyPolicy.SpawnedMinionFix.Promote) != 0 && CopyRaisedMinionComponent(f, creator, spawned, verified))
                    applied += (applied.Length > 0 ? "+" : "") + "raised";
            }

            if (verified && Interlocked.Increment(ref _spawnedLogs) <= 100)
                Write("spawned-minion " + applied + " src=" + source + " entity=" + NecromancyPolicy.EntityLabel(spawned.Raw) +
                      " creator=" + NecromancyPolicy.EntityLabel(creator.Raw) +
                      " team " + NecromancyPolicy.TeamName(spawnedTeam) + (kill ? "" : "->" + NecromancyPolicy.TeamName(ReadTeam(f, spawned))) +
                      " creatorNav=" + creatorNav + " spawnedNav=" + spawnedNav + navResult + " npc=" + npc);
        }

        private static unsafe bool CopyRaisedMinionComponent(Frame f, EntityRef creator, EntityRef spawned, bool verified)
        {
            if (_raisedMinionCompIndex < 0) _raisedMinionCompIndex = ComponentTypeId.GetComponentIndex("RaisedMinionComponent");
            int idx = _raisedMinionCompIndex;
            if (idx <= 0 || !f.Has(creator, idx)) return false;
            var src = (RaisedMinionComponent*)f.GetPointer(creator, idx);
            if (src == null) return false;
            // Copy value before Set: adding a component can reallocate/move storage.
            var child = *src;
            child.ApplyTintOverlay = new QBoolean { Value = 1 };
            child.IsFollowing = default;
            child.StuckDuration = default;
            child.RaiseTime = f.TimeSinceStart;
            if (GetSimTransform(f, creator) is var creatorTf && creatorTf != null)
                child.LastCheckedPosition = creatorTf->RawPosition;
            f.Set(spawned, idx, &child);
            if (!EntityRefExtensions.Has<RaisedMinionComponent>(spawned, f)) return false;
            RememberRaisedDamageSource(f, spawned);
            if ((_minionNavDynamic || _bossNavDynamic) && !_bossNavFailed)
                EnsureNavDynamic(f, spawned, &child, verified);
            if (verified) RegisterRaisedMinionTracking(spawned, child.RaiseActionGuid);
            return true;
        }

        private static unsafe int ReadSpawnedNavIndex(Frame f, EntityRef entity)
        {
            if (_spawnedNavIndex < 0) _spawnedNavIndex = ComponentTypeId.GetComponentIndex("UseNavDataComponent");
            int idx = _spawnedNavIndex;
            if (idx <= 0 || !f.Has(entity, idx)) return 0;
            return *(int*)f.GetPointer(entity, idx);
        }

        // Own index lookup, independent of the process-local boss-nav failure flag, so every peer takes the same
        // decision from the frame alone. The index is checked against the generic Has<UseNavDataComponent> on the
        // creator (proven in play) before it is used.
        private static int _spawnedNavIndex = -1;

        private static unsafe string CopyNavData(Frame f, EntityRef creator, EntityRef spawned, out bool ok)
        {
            ok = false;
            if (_spawnedNavIndex < 0) _spawnedNavIndex = ComponentTypeId.GetComponentIndex("UseNavDataComponent");
            int idx = _spawnedNavIndex;
            if (idx <= 0 || !f.Has(creator, idx) || f.Has(spawned, idx) != EntityRefExtensions.Has<UseNavDataComponent>(spawned, f))
                return " nav=index-mismatch(" + idx + ")";
            // Copy the value first: Set can grow the component buffer and move the creator's copy.
            int navIndex = *(int*)f.GetPointer(creator, idx);
            f.Set(spawned, idx, &navIndex);
            ok = EntityRefExtensions.Has<UseNavDataComponent>(spawned, f);
            return " nav=" + navIndex + (ok ? " copied" : " copy-FAILED");
        }

        private static bool EnsureSpawnedComponentIndices()
        {
            if (_minionCompIndex < 0) _minionCompIndex = ComponentTypeId.GetComponentIndex("MinionComponent");
            if (_spawnerRefCompIndex < 0) _spawnerRefCompIndex = ComponentTypeId.GetComponentIndex("SpawnerRefComponent");
            if (_pawnCompIndex < 0) _pawnCompIndex = ComponentTypeId.GetComponentIndex("PawnComponent");
            if (_npcSpawnerCompIndex < 0) _npcSpawnerCompIndex = ComponentTypeId.GetComponentIndex("NpcSpawnerComponent");
            if (_instanceData16CompIndex < 0) _instanceData16CompIndex = ComponentTypeId.GetComponentIndex("EntityInstanceData16Component");
            return _minionCompIndex > 0;
        }

        // All component checks here use the non-generic index path so IL2CPP never instantiates an uncompiled generic
        // over PawnComponent / SpawnerRefComponent / MinionComponent / NpcSpawnerComponent / EntityInstanceData16Component.
        private static unsafe bool HasValidNpcSpawner(Frame f, EntityRef entity)
        {
            if (_spawnerRefCompIndex <= 0 || _npcSpawnerCompIndex <= 0) return false;
            if (!f.Has(entity, _spawnerRefCompIndex)) return false;
            var spawnerRef = (SpawnerRefComponent*)f.GetPointer(entity, _spawnerRefCompIndex);
            if (spawnerRef == null) return false;
            var spawner = spawnerRef->SpawnerEntityRef;
            return spawner.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(spawner, f) &&
                   f.Has(spawner, _npcSpawnerCompIndex);
        }

        private static unsafe void BeforeActionUpdateCustomEvents(Frame __0, EntityRef __1, int __2)
        {
            if (__2 != (int)ActionEventId.ExecutionerAttachShield || !_enabled || __0 == null || !__1.IsValid || IsHotSlimmed(__0)) return;
            try
            {
                FirstHit(ref _attachShieldHit, nameof(BeforeActionUpdateCustomEvents));
                if (!EnsureSpawnedComponentIndices()) return;
                bool raised = EntityRefExtensions.Has<RaisedMinionComponent>(__1, __0);
                if (!NecromancyPolicy.NeedsAttachShieldCleanup(raised, raised && HasValidNpcSpawner(__0, __1))) return;

                AttachShieldChildren.Clear();
                if (_instanceData16CompIndex > 0 && __0.Has(__1, _instanceData16CompIndex))
                {
                    var exec = (ExecutionerInstanceData*)__0.GetPointer(__1, _instanceData16CompIndex);
                    if (exec != null && exec->ShieldMinion.IsValid) AddUniqueChild(exec->ShieldMinion);
                }

                _spawnedEntityScan ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
                _spawnedEntityScan.Clear();
                __0.GetAllEntityRefs(_spawnedEntityScan);
                int count = _spawnedEntityScan.Count;
                for (int i = 0; i < count; ++i)
                {
                    var e = _spawnedEntityScan[i];
                    if (!e.IsValid || !__0.Has(e, _minionCompIndex)) continue;
                    var mc = (MinionComponent*)__0.GetPointer(e, _minionCompIndex);
                    if (mc != null && mc->Parent.Raw == __1.Raw) AddUniqueChild(e);
                }
                if (AttachShieldChildren.Count == 0) return;

                AttachShieldChildren.Sort(static (a, b) => a.Raw.CompareTo(b.Raw));
                int destroyed = 0;
                foreach (var child in AttachShieldChildren)
                {
                    if (!EntityRefExtensions.ExistsAndNotPendingDestruction(child, __0)) continue;
                    if (_pawnCompIndex > 0 && __0.Has(child, _pawnCompIndex))
                    {
                        var pawn = (PawnComponent*)__0.GetPointer(child, _pawnCompIndex);
                        if (pawn != null)
                        {
                            var ctrl = pawn->ControllerRef;
                            var interact = pawn->InteractionControllerRef;
                            if (ctrl.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(ctrl, __0)) __0.Destroy(ctrl);
                            if (interact.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(interact, __0)) __0.Destroy(interact);
                        }
                    }
                    __0.Destroy(child);
                    ++destroyed;
                }
                if (__0.IsVerified && destroyed > 0 && Interlocked.Increment(ref _attachShieldLogs) <= 100)
                    Write("spawned-minion attach-shield-cleanup entity=" + NecromancyPolicy.EntityLabel(__1.Raw) + " destroyed=" + destroyed);
            }
            catch (Exception e) { Error("attach-shield-cleanup", e); }
        }

        private static void AddUniqueChild(EntityRef child)
        {
            for (int i = 0; i < AttachShieldChildren.Count; ++i)
                if (AttachShieldChildren[i].Raw == child.Raw) return;
            AttachShieldChildren.Add(child);
        }

        private static bool BeforeDestroyAllSpawnedMinions(Frame __0, EntityRef __1)
        {
            if (!_enabled || __0 == null || IsHotSlimmed(__0)) return true;
            try
            {
                FirstHit(ref _destroyMinionsHit, nameof(BeforeDestroyAllSpawnedMinions));
                EnsureSpawnedComponentIndices();
                if (_npcSpawnerCompIndex <= 0) return true;
                if (!__1.IsValid || !__0.Has(__1, _npcSpawnerCompIndex))
                {
                    if (__0.IsVerified && Interlocked.Increment(ref _destroyMinionsLogs) <= 100)
                        Write("spawned-minion guard DestroyAllSpawnedMinions skipped spawner=" + NecromancyPolicy.EntityLabel(__1.Raw));
                    return false;
                }
                return true;
            }
            catch (Exception e) { Error("destroy-all-spawned-minions-guard", e); return true; }
        }

        private static unsafe bool IsExecutionerShieldDetached(Frame f, EntityRef parent)
        {
            if (f == null || !parent.IsValid) return false;
            EnsureSpawnedComponentIndices();
            if (_instanceData16CompIndex > 0 && f.Has(parent, _instanceData16CompIndex))
            {
                var exec = (ExecutionerInstanceData*)f.GetPointer(parent, _instanceData16CompIndex);
                if (exec != null && exec->ShieldDetached.Value != 0) return true;
            }
            return HasAliveChildMinion(f, parent);
        }

        private static unsafe bool HasAliveChildMinion(Frame f, EntityRef parent)
        {
            if (f == null || !parent.IsValid || !EnsureSpawnedComponentIndices()) return false;
            _spawnedEntityScan ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
            _spawnedEntityScan.Clear();
            f.GetAllEntityRefs(_spawnedEntityScan);
            int count = _spawnedEntityScan.Count;
            for (int i = 0; i < count; ++i)
            {
                var e = _spawnedEntityScan[i];
                if (!e.IsValid || !f.Has(e, _minionCompIndex)) continue;
                var mc = (MinionComponent*)f.GetPointer(e, _minionCompIndex);
                if (mc != null && mc->Parent.Raw == parent.Raw &&
                    EntityRefExtensions.ExistsAndNotPendingDestruction(e, f) && AiUtils.ExistsAlive(f, e))
                    return true;
            }
            return false;
        }

        private static unsafe bool IsSpawnedChildMinion(Frame f, EntityRef entity, EntityRef owner)
        {
            if (f == null || !entity.IsValid) return false;
            EnsureSpawnedComponentIndices();
            if (_minionCompIndex <= 0 || !f.Has(entity, _minionCompIndex)) return false;
            var mc = (MinionComponent*)f.GetPointer(entity, _minionCompIndex);
            return mc != null && mc->Parent.IsValid && mc->Parent.Raw != owner.Raw;
        }
    }
}
