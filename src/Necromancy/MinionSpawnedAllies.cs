using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppQuantum;
using MelonLoader;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        // ---- T-139: entities spawned by a raised minion's own actions ----------------------
        // Broken Vow's shield phase spawns the shield as a separate NPC through ActionData.SpawnMinion. Spawned from a
        // raised minion it kept its prototype's enemy team, and it got no UseNavDataComponent (public 22928553:
        // SpawningAPI.SpawnEntity 0x5B46770 copies it only from the creator's identity scope or an active navmesh at
        // the spawn point). AiControl.UpdateHelper.UpdateTargetMem (0x5F9B3D0) resolves nav data for the AI entity
        // unconditionally, so the shield threw every tick until the native watchdog quit the game (2026-12-05 log).
        // AiControllerSystem.OnMinionSpawnedByAction runs in the same SpawnMinion call, after the creator's entity data
        // (ExecutionerData links the shield) and before any AI update, so the fix lands before the first throw.

        private static bool _spawnedAlliesTeam = true;
        private static int _spawnedHit, _spawnedLogs, _attachShieldHit, _attachShieldLogs;
        private static int _minionCompIndex = -1, _spawnerRefCompIndex = -1, _pawnCompIndex = -1, _npcSpawnerCompIndex = -1;
        private static Il2CppSystem.Collections.Generic.List<EntityRef> _spawnedEntityScan;
        private static readonly List<EntityRef> AttachShieldChildren = new();

        private static void InstallSpawnedMinionAllies(MelonPreferences_Category category)
        {
            _spawnedAlliesTeam = category.CreateEntry("minion_spawned_allies", true,
                description: "true = entities a raised minion's attacks spawn (Broken Vow's shield) join the minion's team; false = they keep their own team. Missing nav data is always repaired.").Value;
            var h = new HarmonyLib.Harmony("NRFW.Necromancy.SpawnedMinionAllies");
            try
            {
                Patch(h, typeof(AiControllerSystem), "OnMinionSpawnedByAction",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef), typeof(AssetRefActionData) }, nameof(AfterMinionSpawnedByAction));
                PatchPrefix(h, typeof(ExecutionerData), "AttachShield",
                    new[] { typeof(Frame), typeof(EntityRef) }, nameof(BeforeExecutionerAttachShield), typeof(void));
                Write("spawned-minion hook installed team=" + _spawnedAlliesTeam);
            }
            catch (Exception e) { h.UnpatchSelf(); Write("spawned-minion hook FAILED " + e.GetType().Name + ": " + e.Message); }
        }

        // __0 frame, __1 creator, __2 spawned entity. Runs on every simulated frame that performs the spawn (predicted
        // and verified) so the change is part of the deterministic frame state; only verified frames log.
        private static unsafe void AfterMinionSpawnedByAction(Frame __0, EntityRef __1, EntityRef __2)
        {
            if (!_enabled || __0 == null || !__1.IsValid || !__2.IsValid) return;
            try
            {
                FirstHit(ref _spawnedHit, nameof(AfterMinionSpawnedByAction));
                bool creatorRaised = EntityRefExtensions.Has<RaisedMinionComponent>(__1, __0);
                if (!creatorRaised) return;
                bool spawnedRaised = EntityRefExtensions.Has<RaisedMinionComponent>(__2, __0);
                bool creatorNav = EntityRefExtensions.Has<UseNavDataComponent>(__1, __0);
                bool spawnedNav = EntityRefExtensions.Has<UseNavDataComponent>(__2, __0);
                long creatorTeam = ReadTeam(__0, __1), spawnedTeam = ReadTeam(__0, __2);
                var fix = NecromancyPolicy.PlanSpawnedMinion(creatorRaised, spawnedRaised, _spawnedAlliesTeam,
                    creatorTeam, spawnedTeam, creatorNav, spawnedNav);
                if (fix == NecromancyPolicy.SpawnedMinionFix.None) return;
                bool verified = __0.IsVerified;
                string npc = verified ? MinionNpcText(__0, __2) : null;   // read before a possible kill

                string navResult = "";
                bool kill = (fix & NecromancyPolicy.SpawnedMinionFix.Kill) != 0;
                if ((fix & NecromancyPolicy.SpawnedMinionFix.Nav) != 0)
                {
                    // Any failure here must still end in the kill below, or the entity throws every tick again.
                    try { navResult = CopyNavData(__0, __1, __2, out bool ok); kill |= !ok; }
                    catch (Exception e) { navResult = " nav=copy-ERROR " + e.GetType().Name; kill = true; }
                }

                string applied;
                if (kill)
                {
                    // Same path as minion lifetime expiry; the creator's entity data sees an ordinary death.
                    DamageAPI.Kill(__0, __2, default, default, PoiseLevel.None, true, DamageFlags.None, DamageVisualType.None);
                    applied = "KILLED";
                }
                else
                {
                    applied = (fix & NecromancyPolicy.SpawnedMinionFix.Nav) != 0 ? "nav" : "";
                    if ((fix & NecromancyPolicy.SpawnedMinionFix.Team) != 0)
                    {
                        var t = EntityRefExtensions.Get<TeamComponent>(__2, __0);
                        if (t != null)
                        {
                            t->Data = new AssetRefTeamData { Id = new AssetGuid { Value = creatorTeam } };
                            applied += (applied.Length > 0 ? "+" : "") + "team";
                        }
                    }
                }

                if (verified && Interlocked.Increment(ref _spawnedLogs) <= 100)
                    Write("spawned-minion " + applied + " entity=" + NecromancyPolicy.EntityLabel(__2.Raw) + " creator=" + NecromancyPolicy.EntityLabel(__1.Raw) +
                          " team " + NecromancyPolicy.TeamName(spawnedTeam) + (kill ? "" : "->" + NecromancyPolicy.TeamName(ReadTeam(__0, __2))) +
                          " creatorNav=" + creatorNav + " spawnedNav=" + spawnedNav + navResult + " npc=" + npc);
            }
            catch (Exception e) { Error("spawned-minion", e); }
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
            return _minionCompIndex > 0;
        }

        // All four component checks use the non-generic index path so IL2CPP never instantiates an uncompiled generic
        // over PawnComponent / SpawnerRefComponent / MinionComponent / NpcSpawnerComponent.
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

        private static unsafe void BeforeExecutionerAttachShield(Frame __0, EntityRef __1)
        {
            if (!_enabled || __0 == null || !__1.IsValid) return;
            try
            {
                FirstHit(ref _attachShieldHit, nameof(BeforeExecutionerAttachShield));
                if (!EnsureSpawnedComponentIndices()) return;
                bool raised = EntityRefExtensions.Has<RaisedMinionComponent>(__1, __0);
                if (!NecromancyPolicy.NeedsAttachShieldCleanup(raised, raised && HasValidNpcSpawner(__0, __1))) return;

                _spawnedEntityScan ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
                _spawnedEntityScan.Clear();
                __0.GetAllEntityRefs(_spawnedEntityScan);

                AttachShieldChildren.Clear();
                int count = _spawnedEntityScan.Count;
                for (int i = 0; i < count; ++i)
                {
                    var e = _spawnedEntityScan[i];
                    if (!e.IsValid || !__0.Has(e, _minionCompIndex)) continue;
                    var mc = (MinionComponent*)__0.GetPointer(e, _minionCompIndex);
                    if (mc != null && mc->Parent.Raw == __1.Raw) AttachShieldChildren.Add(e);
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
    }
}
