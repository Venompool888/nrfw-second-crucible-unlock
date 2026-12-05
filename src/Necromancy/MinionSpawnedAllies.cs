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

                string navResult = "";
                if ((fix & NecromancyPolicy.SpawnedMinionFix.Nav) != 0)
                {
                    if (_useNavComponentIndex < 0 && !_bossNavFailed) ResolveNavComponentIndices(__0, __1);
                    if (_useNavComponentIndex > 0 && !_bossNavFailed)
                    {
                        // Copy the value first: Set can grow the component buffer and move the creator's copy.
                        int navIndex = *(int*)__0.GetPointer(__1, _useNavComponentIndex);
                        __0.Set(__2, _useNavComponentIndex, &navIndex);
                        bool ok = EntityRefExtensions.Has<UseNavDataComponent>(__2, __0);
                        navResult = " nav=" + navIndex + (ok ? " copied" : " copy-FAILED");
                        if (!ok) fix |= NecromancyPolicy.SpawnedMinionFix.Kill;
                    }
                    else
                    {
                        navResult = " nav=index-unavailable";
                        fix |= NecromancyPolicy.SpawnedMinionFix.Kill;
                    }
                }

                if ((fix & NecromancyPolicy.SpawnedMinionFix.Kill) != 0)
                {
                    // Same path as minion lifetime expiry; the creator's entity data sees an ordinary death.
                    DamageAPI.Kill(__0, __2, default, default, PoiseLevel.None, true, DamageFlags.None, DamageVisualType.None);
                }
                else if ((fix & NecromancyPolicy.SpawnedMinionFix.Team) != 0)
                {
                    var t = EntityRefExtensions.Get<TeamComponent>(__2, __0);
                    t->Data = new AssetRefTeamData { Id = new AssetGuid { Value = creatorTeam } };
                }

                if (__0.IsVerified && Interlocked.Increment(ref _spawnedLogs) <= 100)
                    Write("spawned-minion " + fix + " entity=" + NecromancyPolicy.EntityLabel(__2.Raw) + " creator=" + NecromancyPolicy.EntityLabel(__1.Raw) +
                          " team " + NecromancyPolicy.TeamName(spawnedTeam) + "->" + NecromancyPolicy.TeamName(ReadTeam(__0, __2)) +
                          " creatorNav=" + creatorNav + " spawnedNav=" + spawnedNav + navResult + " npc=" + MinionNpcText(__0, __2));
            }
            catch (Exception e) { Error("spawned-minion", e); }
        }
    }
}
