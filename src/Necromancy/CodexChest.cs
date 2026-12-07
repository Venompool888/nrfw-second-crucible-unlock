using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Il2CppQuantum;

namespace Necromancy
{
    // T-030: the Necromancy Codex is found in the fourth trial's final reward chest (after the Broken Vow), with
    // Warrick and the Echo Knight already socketed. Once per character.
    //
    // Native flow, public 22928553:
    //  - the reward room (infiniteDungeonRewardA, shared with the second trial) has one statically placed chest,
    //    tier3SpecialChestViewPlayerHasTablet, with no spawn conditions and Loot.Sources =
    //    [crucibleFinalRewardLootSourceData]. The loot source asset is shared, so it is not edited: the second
    //    trial would drop the Codex too.
    //  - LinkedContainerData.Interact(f, hero, container) generates the chest loot if it is not there yet
    //    (LootSystem.GenerateLootContent -> InitializeLootContainer: InventoryAPI.Clear on the container entity,
    //    then SpawnAndTransferLootItems into it, then LootContainerComponent.Roll = 0), and the open action later
    //    shows the container's inventory on the loot screen.
    // So the Codex is added to the container's inventory right after Interact returns, the way Eleanor's shelves
    // are topped up (ItemsAPI.Create, then InventoryAPI.TransferCount with the container entity). The grant is
    // recorded only once the Codex has left the chest; a Codex left behind is offered again on the next clear.
    public sealed partial class NecromancyMod
    {
        private static bool _codexChest, _codexAutoGrant;
        private static int _codexChestSkipLogs;

        private sealed class ChestCodex
        {
            internal EntityRef Container, Item;
            internal string Character;
        }

        private static void AfterContainerInteract(LinkedContainerData __instance, Frame __0, EntityRef __1, EntityRef __2)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (!_enabled || !_bossEnabled || !_codexChest || __instance == null || __0 == null || !__0.IsVerified) return;
                var session = BossSessionFor(__0);
                if (session?.Codex == null || session.ChestCodex != null) return;
                if (!__1.IsValid || __1.Raw != unchecked((ulong)Interlocked.Read(ref _heroRaw))) return;
                if (!Nrfw.FrameWriteGate.Allows(__0)) return;
                if (CoopSkips(__0, CoopFeature.ChestCodex, "Codex in the fourth trial reward chest (decided by the local character and grant record)")) return;
                PlaceChestCodex(__0, __instance, __1, __2, session);
            }
            catch (Exception e) { BossError("codex chest", e); }
        }

        private static unsafe void PlaceChestCodex(Frame f, LinkedContainerData chest, EntityRef hero, EntityRef container, BossSession session)
        {
            var instance = chest.GetInstanceData(f, container);
            var sources = instance?.Loot?.Sources;
            var lootSources = new List<long>();
            if (sources != null) for (int i = 0; i < sources.Length; ++i) lootSources.Add(sources[i].Id.Value);
            if (!BossRunePolicy.IsFinalRewardChest(lootSources)) return;
            // Only now: this chest exists in the crucible reward room alone, so the dungeon state that
            // GetSourcePlaylist reads is there (it throws without one, e.g. for any chest in the open world).
            long playlist = InfiniteDungeonAPI.GetSourcePlaylist(f).Id.Value;
            if (!BossRunePolicy.IsFourthTrial(playlist))
            {
                if (Interlocked.Increment(ref _codexChestSkipLogs) <= 5)
                    Write("boss-runes CODEX chest skip: final reward chest of playlist " + playlist + ", not the fourth trial");
                return;
            }

            bool generated = EntityRefExtensions.Has<LootContainerComponent>(container, f) &&
                EntityRefExtensions.Get<LootContainerComponent>(container, f)->Roll == 0;
            string name = HeroName(f, hero);
            var runes = SelectCodexRunes(session);
            bool runesReady = runes.Length > 0 && runes.All(r => r.ViewReady);
            var decision = BossRunePolicy.ChestCodexDecision(generated, name, _bossGranted, session.Codex.ViewReady, runesReady);
            if (decision != BossRunePolicy.ChestCodexPlacement.Place)
            {
                if (Interlocked.Increment(ref _codexChestSkipLogs) <= 5)
                    Write("boss-runes CODEX chest skip: " + decision + " chest=" + container.Raw + " instance=" + instance.InstanceGuid +
                        " generated=" + generated + " codexView=" + session.Codex.ViewReady + " runes=" + runesReady);
                return;
            }

            var codexData = f.DynamicAssetDB.FindAsset(BossGuid(NecromancyPolicy.CodexItemGuid))?.TryCast<HeroItemData>() ??
                Asset<HeroItemData>(f, NecromancyPolicy.CodexItemGuid) ?? throw new InvalidOperationException("Codex data missing");
            var codexRef = new AssetRefHeroItemData { Id = BossGuid(NecromancyPolicy.CodexItemGuid) };
            var keys = runes.Select(r => r.Rule.Key).ToArray();
            var indices = runes.Select(r => ReadBossRune(f, r).m_index).ToArray();
            int before = InventoryAPI.GetItemMatchingCount(f, container, codexRef, false);
            var item = ItemsAPI.Create(f, codexData, 1, (ItemRarity)BossRunePolicy.GrantedBookRarity, NewInventoryItemSource.Loot);
            if (item.IsValid) InventoryAPI.TransferCount(f, container, item, 1, NewInventoryItemSource.Loot, true, false, false);
            int after = InventoryAPI.GetItemMatchingCount(f, container, codexRef, false);
            bool alive = item.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(item, f);
            Write("boss-runes CODEX chest: fourth trial final reward chest=" + container.Raw + " instance=" + instance.InstanceGuid +
                " for '" + name + "' item=" + item.Raw + " in chest " + before + " -> " + after + " alive=" + alive);
            if (after <= before || !alive) return;
            int placed = WriteTomeRunes(f, hero, item, keys, indices);
            Write("boss-runes CODEX chest '" + name + "' runes placed " + placed + "/" + runes.Length);
            session.ChestCodex = new ChestCodex { Container = container, Item = item, Character = name };
        }

        // Verified frames, from TickBossRunes. Only does anything between placing the Codex and its leaving the chest.
        private static void TickChestCodex(Frame f, BossSession session)
        {
            var pending = session.ChestCodex;
            if (pending == null) return;
            try
            {
                bool chestExists = EntityRefExtensions.ExistsAndNotPendingDestruction(pending.Container, f);
                int inChest = chestExists ? InventoryAPI.GetItemMatchingCount(f, pending.Container,
                    new AssetRefHeroItemData { Id = BossGuid(NecromancyPolicy.CodexItemGuid) }, false) : 0;
                var outcome = BossRunePolicy.ChestCodexState(chestExists, inChest);
                if (outcome == BossRunePolicy.ChestCodexOutcome.Waiting) return;
                session.ChestCodex = null;
                if (outcome == BossRunePolicy.ChestCodexOutcome.LeftBehind)
                {
                    Write("boss-runes CODEX chest: '" + pending.Character + "' left without the Codex; not recorded, the next fourth trial clear offers it again");
                    return;
                }
                _bossGranted = BossRunePolicy.AddGrant(_bossGranted, pending.Character, BossRunePolicy.CodexChestGrantKey);
                Interlocked.Exchange(ref _bossGrantDirty, 1);
                Write("boss-runes CODEX chest: taken by '" + pending.Character + "'; recorded " + BossRunePolicy.CodexChestGrantKey);
            }
            catch (Exception e)
            {
                session.ChestCodex = null;
                BossError("codex chest watch", e);
            }
        }
    }
}
