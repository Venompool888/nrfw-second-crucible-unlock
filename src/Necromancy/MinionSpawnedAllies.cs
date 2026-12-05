using System;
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
        private static int _spawnedHit, _spawnedLogs;

        private static void InstallSpawnedMinionAllies(MelonPreferences_Category category)
        {
            _spawnedAlliesTeam = category.CreateEntry("minion_spawned_allies", true,
                description: "true = entities a raised minion's attacks spawn (Broken Vow's shield) join the minion's team; false = they keep their own team. Missing nav data is always repaired.").Value;
            var h = new HarmonyLib.Harmony("NRFW.Necromancy.SpawnedMinionAllies");
            try
            {
                Patch(h, typeof(AiControllerSystem), "OnMinionSpawnedByAction",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef), typeof(AssetRefActionData) }, nameof(AfterMinionSpawnedByAction));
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
    }
}
