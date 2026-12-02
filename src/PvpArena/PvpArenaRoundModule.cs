using System;
using System.Collections.Generic;
using System.Globalization;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace PvpArena
{
    public sealed partial class PvpArenaMod
    {
        // Module C: Round-Based Arena, Matchmaking Bypass, Arena Master Armor Vendor Injection, NPC Summon & Local Test Match.
        private static volatile bool _arenaOverrideEnabled = true;
        private static volatile bool _arenaDirty = true;
        private static volatile bool _arenaResetRequested;
        private static volatile bool _unlockArenaMasterArmor = true;
        private static volatile bool _armorStockDirty = true;
        private static volatile bool _vendorRestockRequested;
        private static volatile bool _summonArenaMasterRequested;
        private static volatile bool _despawnArenaMasterRequested;
        private static volatile bool _startLocalArenaRequested;
        private static volatile bool _abortLocalArenaRequested;

        private static ArenaConfigValues _arenaConfig = ArenaConfigValues.Defaults;
        private static ArenaVendorTarget _armorVendorTarget = ArenaVendorTarget.Both;
        private static float _npcSummonDistance = PvpArenaPolicy.DefaultNpcSummonDistance;

        private static bool _arenaVanillaCaptured;
        private static ArenaConfigValues _arenaVanillaSnapshot = ArenaConfigValues.Defaults;

        private static readonly HashSet<long> LoggedBypassStrategies = new();
        private static int _injectedStockTableCount;
        private static ulong _spawnedArenaMasterEntityRaw;
        private static MatchmakingPVPDirector _localTestArenaDirector;
        private static int _localTestMatchIndex = -1;
        private static string _arenaLastStatus = "idle";

        internal static bool ArenaOverrideEnabled
        {
            get => _arenaOverrideEnabled;
            set { _arenaOverrideEnabled = value; _arenaDirty = true; }
        }

        internal static ArenaConfigValues ArenaConfig => _arenaConfig;
        internal static bool UnlockArenaMasterArmor => _unlockArenaMasterArmor;
        internal static ArenaVendorTarget ArmorVendorTarget => _armorVendorTarget;
        internal static float NpcSummonDistance => _npcSummonDistance;
        internal static int InjectedStockTableCount => _injectedStockTableCount;
        internal static ulong SpawnedArenaMasterEntityRaw => _spawnedArenaMasterEntityRaw;
        internal static int LocalTestMatchIndex => _localTestMatchIndex;
        internal static string ArenaLastStatus => _arenaLastStatus;

        internal static void SyncArenaConfigFromPrefs()
        {
            _arenaOverrideEnabled = PrefArenaOverrideEnabled?.Value ?? true;
            _arenaConfig = new ArenaConfigValues(
                bypassMatchmakingCheck: PrefBypassMatchmakingCheck?.Value ?? true,
                onlyRequireOneReadyRematch: PrefOnlyRequireOneReadyRematch?.Value ?? true,
                timeToStartFirstRound: PrefArenaFirstRoundSeconds?.Value ?? PvpArenaPolicy.DefaultArenaFirstRoundSeconds,
                timeToStartSubsequentRound: PrefArenaSubsequentRoundSeconds?.Value ?? PvpArenaPolicy.DefaultArenaSubsequentRoundSeconds,
                timeToStartRestart: PrefArenaRestartSeconds?.Value ?? PvpArenaPolicy.DefaultArenaRestartSeconds,
                timeToStartEnd: PrefArenaEndSeconds?.Value ?? PvpArenaPolicy.DefaultArenaEndSeconds,
                timeToAutoLeave: PrefArenaAutoLeaveSeconds?.Value ?? PvpArenaPolicy.DefaultArenaAutoLeaveSeconds,
                roundWinsNeeded: PrefArenaRoundWinsNeeded?.Value ?? PvpArenaPolicy.DefaultRoundWinsNeeded,
                minPlayersRequired: PrefArenaMinPlayers?.Value ?? PvpArenaPolicy.DefaultMinPlayers,
                teamDeathmatch: PrefArenaTeamDeathmatch?.Value ?? false);
            _unlockArenaMasterArmor = PrefUnlockArenaMasterArmor?.Value ?? true;
            _armorVendorTarget = PvpArenaPolicy.ParseVendorTarget(PrefArmorVendorTarget?.Value);
            _npcSummonDistance = PvpArenaPolicy.ClampNpcSummonDistance(PrefNpcSummonDistance?.Value ?? PvpArenaPolicy.DefaultNpcSummonDistance);
            _arenaDirty = true;
            _armorStockDirty = _unlockArenaMasterArmor;
        }

        internal static void UpdateArenaConfig(ArenaConfigValues next)
        {
            _arenaConfig = next;
            if (PrefArenaOverrideEnabled != null) PrefArenaOverrideEnabled.Value = _arenaOverrideEnabled;
            if (PrefBypassMatchmakingCheck != null) PrefBypassMatchmakingCheck.Value = next.BypassMatchmakingCheck;
            if (PrefOnlyRequireOneReadyRematch != null) PrefOnlyRequireOneReadyRematch.Value = next.OnlyRequireOneReadyRematch;
            if (PrefArenaFirstRoundSeconds != null) PrefArenaFirstRoundSeconds.Value = next.TimeToStartFirstRound;
            if (PrefArenaSubsequentRoundSeconds != null) PrefArenaSubsequentRoundSeconds.Value = next.TimeToStartSubsequentRound;
            if (PrefArenaRestartSeconds != null) PrefArenaRestartSeconds.Value = next.TimeToStartRestart;
            if (PrefArenaEndSeconds != null) PrefArenaEndSeconds.Value = next.TimeToStartEnd;
            if (PrefArenaAutoLeaveSeconds != null) PrefArenaAutoLeaveSeconds.Value = next.TimeToAutoLeave;
            if (PrefArenaRoundWinsNeeded != null) PrefArenaRoundWinsNeeded.Value = next.RoundWinsNeeded;
            if (PrefArenaMinPlayers != null) PrefArenaMinPlayers.Value = next.MinPlayersRequired;
            if (PrefArenaTeamDeathmatch != null) PrefArenaTeamDeathmatch.Value = next.TeamDeathmatch;
            _arenaDirty = true;
        }

        internal static void UpdateArmorVendorSettings(bool unlock, ArenaVendorTarget target, float summonDistance)
        {
            _unlockArenaMasterArmor = unlock;
            _armorVendorTarget = target;
            _npcSummonDistance = PvpArenaPolicy.ClampNpcSummonDistance(summonDistance);
            if (PrefUnlockArenaMasterArmor != null) PrefUnlockArenaMasterArmor.Value = unlock;
            if (PrefArmorVendorTarget != null) PrefArmorVendorTarget.Value = target.ToString();
            if (PrefNpcSummonDistance != null) PrefNpcSummonDistance.Value = _npcSummonDistance;
            if (unlock) _armorStockDirty = true;
        }

        internal static void RequestArenaResetToVanilla() => _arenaResetRequested = true;
        internal static void RequestVendorRestock() => _vendorRestockRequested = true;
        internal static void RequestSummonArenaMasterNpc() => _summonArenaMasterRequested = true;
        internal static void RequestDespawnArenaMasterNpc() => _despawnArenaMasterRequested = true;
        internal static void RequestStartLocalArenaMatch() => _startLocalArenaRequested = true;
        internal static void RequestAbortLocalArenaMatch() => _abortLocalArenaRequested = true;

        private static void ResetArenaStateOnReload()
        {
            _arenaVanillaCaptured = false;
            _arenaDirty = true;
            _arenaResetRequested = false;
            _armorStockDirty = _unlockArenaMasterArmor;
            _vendorRestockRequested = false;
            _summonArenaMasterRequested = false;
            _despawnArenaMasterRequested = false;
            _startLocalArenaRequested = false;
            _abortLocalArenaRequested = false;
            _spawnedArenaMasterEntityRaw = 0;
            _localTestArenaDirector = null;
            _localTestMatchIndex = -1;
            _injectedStockTableCount = 0;
            LoggedBypassStrategies.Clear();
            _arenaLastStatus = "idle";
        }

        private static void TickArenaModule(Frame f)
        {
            if (_arenaDirty || _arenaResetRequested)
                ApplySimulationArenaConfig(f);

            if (_unlockArenaMasterArmor && _armorStockDirty)
            {
                _armorStockDirty = false;
                EnsureArenaMasterArmorStocked(f, "frame-init");
            }

            if (_vendorRestockRequested)
            {
                _vendorRestockRequested = false;
                TriggerSacramentVendorRestock(f);
            }

            if (_despawnArenaMasterRequested)
            {
                _despawnArenaMasterRequested = false;
                DespawnArenaMasterNpc(f);
            }
            else if (_summonArenaMasterRequested)
            {
                _summonArenaMasterRequested = false;
                SummonArenaMasterNpc(f);
            }

            if (_abortLocalArenaRequested)
            {
                _abortLocalArenaRequested = false;
                AbortLocalTestArenaMatch(f);
            }
            else if (_startLocalArenaRequested)
            {
                _startLocalArenaRequested = false;
                StartLocalTestArenaMatch(f);
            }

            TickLocalTestArenaDirector(f);
        }

        private static void ApplySimulationArenaConfig(Frame f)
        {
            bool reset = _arenaResetRequested, waiting = false;
            SimulationConfig.ArenaConfig arena;
            try
            {
                arena = f._simulationConfig?.Arena;
                if (arena == null) { waiting = true; return; }
            }
            finally
            {
                if (!waiting) { _arenaDirty = false; _arenaResetRequested = false; }
            }

            if (!_arenaVanillaCaptured)
            {
                _arenaVanillaSnapshot = new ArenaConfigValues(
                    bypassMatchmakingCheck: false,
                    onlyRequireOneReadyRematch: false,
                    timeToStartFirstRound: FpToFloat(arena.TimeToStartFirstRound),
                    timeToStartSubsequentRound: FpToFloat(arena.TimeToStartSubsequentRound),
                    timeToStartRestart: FpToFloat(arena.TimeToStartRestart),
                    timeToStartEnd: FpToFloat(arena.TimeToStartEnd),
                    timeToAutoLeave: FpToFloat(arena.TimeToAutoLeave),
                    roundWinsNeeded: PvpArenaPolicy.DefaultRoundWinsNeeded,
                    minPlayersRequired: PvpArenaPolicy.DefaultMinPlayers,
                    teamDeathmatch: false);
                _arenaVanillaCaptured = true;
                int teamCount = arena.TeamsData != null ? arena.TeamsData.Length : 0;
                Write("[arena] captured vanilla SimulationConfig.Arena: firstRound=" +
                      _arenaVanillaSnapshot.TimeToStartFirstRound.ToString("0.##", CultureInfo.InvariantCulture) +
                      "; subsequent=" + _arenaVanillaSnapshot.TimeToStartSubsequentRound.ToString("0.##", CultureInfo.InvariantCulture) +
                      "; restart=" + _arenaVanillaSnapshot.TimeToStartRestart.ToString("0.##", CultureInfo.InvariantCulture) +
                      "; end=" + _arenaVanillaSnapshot.TimeToStartEnd.ToString("0.##", CultureInfo.InvariantCulture) +
                      "; autoLeave=" + _arenaVanillaSnapshot.TimeToAutoLeave.ToString("0.##", CultureInfo.InvariantCulture) +
                      "; teams=" + teamCount);
            }

            if (reset)
            {
                UpdateArenaConfig(_arenaVanillaSnapshot);
                _arenaDirty = false;
                WriteArenaConfig(arena, _arenaVanillaSnapshot, "reset-vanilla");
                return;
            }

            var cfg = _arenaOverrideEnabled ? _arenaConfig : _arenaVanillaSnapshot;
            WriteArenaConfig(arena, cfg, _arenaOverrideEnabled ? "override" : "vanilla");

            // Also keep dynamic local test strategy synchronized if already registered.
            var dynamicStrategy = FindAsset<MatchmakingPVPDirectorStrategyData>(f, PvpArenaPolicy.LocalTestMatchmakingStrategyGuid);
            if (dynamicStrategy != null)
                ApplyMatchmakingStrategyFields(dynamicStrategy, _arenaConfig);
        }

        private static void WriteArenaConfig(SimulationConfig.ArenaConfig arena, ArenaConfigValues cfg, string reason)
        {
            arena.TimeToStartFirstRound = SecondsToFp(cfg.TimeToStartFirstRound);
            arena.TimeToStartSubsequentRound = SecondsToFp(cfg.TimeToStartSubsequentRound);
            arena.TimeToStartRestart = SecondsToFp(cfg.TimeToStartRestart);
            arena.TimeToStartEnd = SecondsToFp(cfg.TimeToStartEnd);
            arena.TimeToAutoLeave = SecondsToFp(cfg.TimeToAutoLeave);
            Write("[arena] applied SimulationConfig.Arena(" + reason + "): firstRound=" +
                  cfg.TimeToStartFirstRound.ToString("0.##", CultureInfo.InvariantCulture) +
                  "; subRound=" + cfg.TimeToStartSubsequentRound.ToString("0.##", CultureInfo.InvariantCulture) +
                  "; restart=" + cfg.TimeToStartRestart.ToString("0.##", CultureInfo.InvariantCulture) +
                  "; end=" + cfg.TimeToStartEnd.ToString("0.##", CultureInfo.InvariantCulture) +
                  "; autoLeave=" + cfg.TimeToAutoLeave.ToString("0.##", CultureInfo.InvariantCulture) +
                  "; bypassMM=" + cfg.BypassMatchmakingCheck);
        }

        private static void EnsureArenaMasterArmorStocked(Frame f, string trigger)
        {
            if (!_unlockArenaMasterArmor || f == null) return;

            int unlockedItems = 0;
            foreach (long itemGuid in PvpArenaPolicy.ArenaMasterArmorPieceGuids)
            {
                var item = FindAsset<HeroItemData>(f, itemGuid);
                if (item == null)
                {
                    Write("[arena-armor] item GUID=" + itemGuid + " not resolved in QDB (trigger=" + trigger + ")");
                    continue;
                }

                item.ThomasApproved = true;
                item.CanBeSold = true;
                item.CanBeDropped = true;
                if (item.BaseItemValue <= 0)
                    item.BaseItemValue = PvpArenaPolicy.FallbackArmorBaseItemValue;
                unlockedItems++;
            }

            if (unlockedItems == 0)
            {
                _arenaLastStatus = "armor assets missing in QDB";
                return;
            }

            ConditionCollection unconditionalConditions;
            if (!TryResolveUnconditionalStockConditions(f, out unconditionalConditions, out string condError))
            {
                _arenaLastStatus = "armor stock skipped: " + condError;
                Write("[arena-armor] skipped stock injection (trigger=" + trigger + "): " + condError);
                return;
            }

            long[] targetTables = PvpArenaPolicy.ResolveVendorStockTables(_armorVendorTarget);
            int touchedTables = 0;
            int addedEntries = 0;

            foreach (long tableGuid in targetTables)
            {
                var table = FindAsset<RewardVendorTableData>(f, tableGuid);
                if (table == null) continue;

                var existing = table.Items;
                int existingLen = existing != null ? existing.Length : 0;
                var toAdd = new List<long>();

                foreach (long pieceGuid in PvpArenaPolicy.ArenaMasterArmorPieceGuids)
                {
                    bool alreadyPresent = false;
                    for (int i = 0; i < existingLen; i++)
                    {
                        var entry = existing[i];
                        if (entry != null && entry.Item != null && entry.Item.ItemData.Id.Value == pieceGuid)
                        {
                            alreadyPresent = true;
                            break;
                        }
                    }
                    if (!alreadyPresent)
                        toAdd.Add(pieceGuid);
                }

                if (toAdd.Count == 0)
                {
                    touchedTables++;
                    continue;
                }

                var expanded = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(existingLen + toAdd.Count);
                for (int i = 0; i < existingLen; i++)
                    expanded[i] = existing[i];

                for (int j = 0; j < toAdd.Count; j++)
                {
                    var persistent = new PersistentItemInstance
                    {
                        ItemData = new AssetRefHeroItemData { Id = new AssetGuid { Value = toAdd[j] } },
                        Rarity = ItemRarity.White,
                        Level = 1,
                        CreationLevel = 1,
                        Seed = 0,
                        Stack = new PersistentStackData { Count = 1 },
                        Durability = new PersistentDurabilityData { Durability = 100 }
                    };
                    expanded[existingLen + j] = new VendorTableData.VendorTableItem
                    {
                        Item = persistent,
                        Conditions = unconditionalConditions
                    };
                    addedEntries++;
                }

                table.Items = expanded;
                touchedTables++;
            }

            _injectedStockTableCount = touchedTables;
            if (addedEntries > 0 || trigger == "manual-restock")
            {
                _arenaLastStatus = "Armor stocked (" + _armorVendorTarget + ", tables=" + touchedTables + ")";
                Write("[arena-armor] trigger=" + trigger + "; setGuid=" + PvpArenaPolicy.HeroArenaMasterArmorSetGuid +
                      "; pieces=[Body:" + PvpArenaPolicy.ArenaMasterBodyArmorGuid + ", Pants:" + PvpArenaPolicy.ArenaMasterPantsArmorGuid +
                      "]; target=" + _armorVendorTarget + "; tablesReady=" + touchedTables + "; newlyAdded=" + addedEntries);
            }
        }

        // Reuse the shipped unconditional ConditionCollection from Ilaria L1 stock table (924711130397017698)
        // instead of leaving Conditions = null (which can trigger NullReferenceException in TryRestockVendor).
        private static bool TryResolveUnconditionalStockConditions(Frame f, out ConditionCollection conditions, out string error)
        {
            conditions = null;
            error = "";
            var templateTable = FindAsset<VendorTableData>(f, PvpArenaPolicy.UnconditionalStockTemplateTableGuid);
            var rows = templateTable?.Items;
            if (rows == null || rows.Length == 0 || rows[0] == null)
            {
                error = "unconditional template table " + PvpArenaPolicy.UnconditionalStockTemplateTableGuid + " missing or empty";
                return false;
            }

            var c = rows[0].Conditions;
            if (c == null)
            {
                error = "unconditional template row Conditions is null";
                return false;
            }

            static int ArrLen<T>(Il2CppReferenceArray<T> a) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase => a != null ? a.Length : 0;
            int used = ArrLen(c.WorldEvents) + ArrLen(c.Quests) + ArrLen(c.QuestSteps) + ArrLen(c.Activities) +
                       ArrLen(c.Boons) + ArrLen(c.HasItems) + ArrLen(c.HasModifiers) + ArrLen(c.TimesOfDay);
            int goldReq = c.HasGold != null ? c.HasGold.Gold : 0;
            if (used != 0 || goldReq != 0)
            {
                error = "unconditional template row unexpectedly conditional (count=" + used + ", gold=" + goldReq + ")";
                return false;
            }

            conditions = c;
            return true;
        }

        private static void TriggerSacramentVendorRestock(Frame f)
        {
            EnsureArenaMasterArmorStocked(f, "manual-restock");
            var directorSystem = f._DirectorSystem_k__BackingField;
            var directors = directorSystem?.Directors;
            if (directors == null)
            {
                _arenaLastStatus = "restock skipped: DirectorSystem unavailable";
                Write("[arena-armor] manual restock skipped: DirectorSystem.Directors is null");
                return;
            }

            int restocked = 0;
            for (int i = 0; i < directors.Count; i++)
            {
                var dir = directors[i].Get(f);
                var vendorDir = dir != null ? dir.TryCast<VendorInventoryRestockDirector>() : null;
                if (vendorDir == null) continue;
                try
                {
                    vendorDir.TryRestockVendor(f);
                    restocked++;
                }
                catch (Exception ex)
                {
                    HookFailed(nameof(TriggerSacramentVendorRestock), ex);
                }
            }

            _arenaLastStatus = "Restocked " + restocked + " vendor directors";
            Write("[arena-armor] manual vendor restock complete: directorsRestocked=" + restocked + "; target=" + _armorVendorTarget);
        }

        private static int _transformCompIdx = -1;

        private static EntityRef ResolveSpawnScopeEntity(Frame f, EntityRef hero)
        {
            if (f == null) return default;
            if (hero.IsValid && EntityRefExtensions.Exists(hero, f))
            {
                EntityRef chunkScope = StreamingAPI.FindScopeEntityForChunkContainingEntity(f, hero);
                if (chunkScope.IsValid && EntityRefExtensions.Exists(chunkScope, f))
                    return chunkScope;
            }
            EntityRef rootScope = IntegrationAPI.GetRootIntegrationGroup(f);
            if (rootScope.IsValid && EntityRefExtensions.Exists(rootScope, f))
                return rootScope;
            return default;
        }

        private static unsafe void SummonArenaMasterNpc(Frame f)
        {
            var hero = GetLocalHeroRef();
            if (_transformCompIdx <= 0)
                _transformCompIdx = ComponentTypeId.GetComponentIndex("TransformComponent");
            if (!hero.IsValid || _transformCompIdx <= 0 || !f.Has(hero, _transformCompIdx))
            {
                _arenaLastStatus = "summon failed: local hero transform unavailable";
                Write("[arena-npc] summon skipped: local hero invalid or missing TransformComponent");
                return;
            }

            var npcAsset = FindAsset<NpcData>(f, PvpArenaPolicy.NpcArenaMasterSacramentGuid);
            if (npcAsset == null)
            {
                _arenaLastStatus = "summon failed: npcArenaMasterSacrament missing";
                Write("[arena-npc] summon skipped: NpcData " + PvpArenaPolicy.NpcArenaMasterSacramentGuid + " not found");
                return;
            }

            EntityRef scopeEntity = ResolveSpawnScopeEntity(f, hero);
            if (!scopeEntity.IsValid || !EntityRefExtensions.Exists(scopeEntity, f))
            {
                _arenaLastStatus = "summon failed: no valid streaming scopeEntity";
                Write("[arena-npc] summon skipped: StreamingAPI/IntegrationAPI returned no valid scopeEntity");
                return;
            }

            var heroTf = (TransformComponent*)f.GetPointer(hero, _transformCompIdx);
            if (heroTf == null)
            {
                _arenaLastStatus = "summon failed: null TransformComponent";
                return;
            }

            FPVector3 heroPos = heroTf->RawPosition;
            FPVector3 fwd = heroTf->Forward;
            float fx = FpToFloat(fwd.X);
            float fz = FpToFloat(fwd.Z);
            float len = (float)System.Math.Sqrt(fx * fx + fz * fz);
            if (len < 0.001f)
            {
                fx = 0f;
                fz = 1f;
                len = 1f;
            }
            float dist = PvpArenaPolicy.ClampNpcSummonDistance(_npcSummonDistance);
            FPVector3 spawnPos = new FPVector3
            {
                X = SecondsToFp(FpToFloat(heroPos.X) + (fx / len) * dist),
                Y = heroPos.Y,
                Z = SecondsToFp(FpToFloat(heroPos.Z) + (fz / len) * dist)
            };

            // Face back toward the hero.
            FP rotation = heroTf->Rotation;
            var npcRef = new AssetRefNpcData { Id = new AssetGuid { Value = PvpArenaPolicy.NpcArenaMasterSacramentGuid } };
            EntityRef spawned = SpawningAPI.SpawnEntity(f, npcRef, spawnPos, rotation, scopeEntity, EnemyDifficulty.Normal);
            if (spawned.IsValid)
            {
                _spawnedArenaMasterEntityRaw = spawned.Raw;
                _arenaLastStatus = "Summoned Arena Master entity=" + spawned.Raw;
                Write("[arena-npc] SUMMONED npcArenaMasterSacrament (" + PvpArenaPolicy.NpcArenaMasterSacramentGuid +
                      ") entity=" + spawned.Raw +
                      "; pos=(" + FpToFloat(spawnPos.X).ToString("0.##", CultureInfo.InvariantCulture) + "," +
                      FpToFloat(spawnPos.Y).ToString("0.##", CultureInfo.InvariantCulture) + "," +
                      FpToFloat(spawnPos.Z).ToString("0.##", CultureInfo.InvariantCulture) + ")");
            }
            else
            {
                _arenaLastStatus = "summon returned invalid EntityRef";
                Write("[arena-npc] SpawningAPI.SpawnEntity returned invalid EntityRef for " + PvpArenaPolicy.NpcArenaMasterSacramentGuid);
            }
        }

        private static void DespawnArenaMasterNpc(Frame f)
        {
            if (_spawnedArenaMasterEntityRaw == 0)
            {
                _arenaLastStatus = "no spawned Arena Master to clear";
                return;
            }

            var entity = new EntityRef { Raw = _spawnedArenaMasterEntityRaw };
            _spawnedArenaMasterEntityRaw = 0;
            if (EntityRefExtensions.Exists(entity, f))
            {
                EntityRefExtensions.Destroy(entity, f);
                _arenaLastStatus = "Cleared Arena Master entity=" + entity.Raw;
                Write("[arena-npc] DESTROYED spawned Arena Master entity=" + entity.Raw);
            }
            else
            {
                _arenaLastStatus = "spawned Arena Master already gone";
                Write("[arena-npc] spawned Arena Master entity=" + entity.Raw + " no longer exists");
            }
        }

        private static void StartLocalTestArenaMatch(Frame f)
        {
            var strategyGuid = new AssetGuid { Value = PvpArenaPolicy.LocalTestMatchmakingStrategyGuid };
            var strategy = FindAsset<MatchmakingPVPDirectorStrategyData>(f, PvpArenaPolicy.LocalTestMatchmakingStrategyGuid);
            if (strategy == null)
            {
                if (f.DynamicAssetDB.FindAsset(strategyGuid) != null)
                {
                    _arenaLastStatus = "dynamic strategy GUID collision";
                    Write("[arena-test] GUID collision on " + strategyGuid.Value);
                    return;
                }

                strategy = new MatchmakingPVPDirectorStrategyData();
                ApplyMatchmakingStrategyFields(strategy, _arenaConfig);
                strategy.MapData = new ArenaMapData { MaxTeams = 4 };
                strategy.SetupData = new ArenaSetupData
                {
                    CreatingPlayerName = "LocalTestArena",
                    Type = _arenaConfig.TeamDeathmatch ? ArenaType.TeamDeathmatch : ArenaType.Deathmatch
                };
                f.AddAsset(strategy, strategyGuid);
                Write("[arena-test] registered dynamic MatchmakingPVPDirectorStrategyData guid=" + strategyGuid.Value +
                      "; bypassMM=" + strategy.BypassMatchmakingCheck +
                      "; minPlayers=" + strategy.MinPlayersRequiredForMatch +
                      "; winsNeeded=" + strategy.RoundWinsNeededForVictory);
            }
            else
            {
                ApplyMatchmakingStrategyFields(strategy, _arenaConfig);
                if (strategy.SetupData != null)
                    strategy.SetupData.Type = _arenaConfig.TeamDeathmatch ? ArenaType.TeamDeathmatch : ArenaType.Deathmatch;
            }

            CharacterMask involved = RuntimeCharacterDataAPI.FindAllActiveCharacters(f);
            if (!involved.HasAny())
            {
                var hero = GetLocalHeroRef();
                if (hero.IsValid && RuntimeCharacterDataAPI.TryGetCharacterRef(f, hero, out RuntimeCharacterReference charRef) && charRef.IsValid)
                    involved = involved + charRef;
            }

            if (!involved.HasAny())
            {
                _arenaLastStatus = "no active characters for local arena round";
                Write("[arena-test] start aborted: CharacterMask is empty");
                return;
            }

            _localTestArenaDirector ??= new MatchmakingPVPDirector(new AssetRefMatchmakingPVPDirectorStrategyData { Id = strategyGuid });
            _localTestArenaDirector.InitializeState(f);

            if (_localTestArenaDirector.HasActiveMatch(f) && _localTestMatchIndex >= 0)
            {
                try { _localTestArenaDirector.AbortMatch(f, _localTestMatchIndex); }
                catch (Exception ex) { HookFailed(nameof(StartLocalTestArenaMatch), ex); }
            }

            int matchIndex = _localTestArenaDirector.StartMatch(f, involved);
            _localTestMatchIndex = matchIndex;
            _arenaLastStatus = "LOCAL ARENA STARTED idx=" + matchIndex + " chars=" + involved.Count();
            Write("[arena-test] STARTED MatchmakingPVPDirector local round: matchIndex=" + matchIndex +
                  "; involvedCount=" + involved.Count() +
                  "; bypassMM=" + strategy.BypassMatchmakingCheck +
                  "; mode=" + (_arenaConfig.TeamDeathmatch ? "TeamDeathmatch" : "Deathmatch") +
                  "; roundWinsNeeded=" + _arenaConfig.RoundWinsNeeded);
        }

        private static void AbortLocalTestArenaMatch(Frame f)
        {
            if (_localTestArenaDirector == null)
            {
                _localTestMatchIndex = -1;
                _arenaLastStatus = "no active local test arena";
                return;
            }

            try
            {
                if (_localTestMatchIndex >= 0 && _localTestArenaDirector.HasActiveMatch(f))
                {
                    _localTestArenaDirector.AbortMatch(f, _localTestMatchIndex);
                    Write("[arena-test] ABORTED local arena matchIndex=" + _localTestMatchIndex);
                }
                else
                {
                    Write("[arena-test] local arena had no active match to abort");
                }
            }
            catch (Exception ex)
            {
                HookFailed(nameof(AbortLocalTestArenaMatch), ex);
            }

            _localTestMatchIndex = -1;
            _arenaLastStatus = "local arena aborted";
        }

        private static void TickLocalTestArenaDirector(Frame f)
        {
            if (_localTestArenaDirector == null || _localTestMatchIndex < 0) return;
            try
            {
                if (!_localTestArenaDirector.HasActiveMatch(f))
                {
                    Write("[arena-test] local test arena match completed/inactive (prevIdx=" + _localTestMatchIndex + ")");
                    _localTestMatchIndex = -1;
                    _arenaLastStatus = "local arena finished";
                    return;
                }
                _localTestArenaDirector.Update(f);
            }
            catch (Exception ex)
            {
                HookFailed(nameof(TickLocalTestArenaDirector), ex);
                _localTestMatchIndex = -1;
                _arenaLastStatus = "local arena stopped on error";
            }
        }

        private static void ApplyMatchmakingStrategyFields(MatchmakingPVPDirectorStrategyData strategy, ArenaConfigValues cfg)
        {
            strategy.BypassMatchmakingCheck = cfg.BypassMatchmakingCheck;
            strategy.OnlyRequireOneReadyRematch = cfg.OnlyRequireOneReadyRematch;
            strategy.MinPlayersRequiredForMatch = cfg.MinPlayersRequired;
            strategy.RoundWinsNeededForVictory = cfg.RoundWinsNeeded;
            strategy.HealOnRoundStart = true;
            strategy.RestoreFocusOnRoundStart = true;
            strategy.RespawnOnRoundStart = true;
            strategy.TimeForMatchStart = SecondsToFp(1.0f);
            strategy.TimeForRoundStart = SecondsToFp(1.0f);
            strategy.TimeForRoundEnd = SecondsToFp(2.0f);
            strategy.TimeForMatchEnd = SecondsToFp(3.0f);
            strategy.TimeForMatchAbort = SecondsToFp(1.0f);
        }

        // ---- Module C Harmony callbacks ----

        private static void BeforeTryRestockVendor(VendorInventoryRestockDirector __instance, Frame __0)
        {
            try
            {
                if (!_enabled || ArenaTick.Disabled || !_unlockArenaMasterArmor || __0 == null || !__0.IsVerified) return;
                EnsureArenaMasterArmorStocked(__0, "vendor-restock-hook");
            }
            catch (Exception ex) { HookFailed(nameof(BeforeTryRestockVendor), ex); }
        }

        private static void BeforeMatchmakingUpdateNoActiveMatch(MatchmakingPVPDirector __instance, Frame __0)
        {
            try
            {
                if (!_enabled || ArenaTick.Disabled || !_arenaOverrideEnabled || __instance == null || __0 == null) return;
                var strategy = FindAsset<MatchmakingPVPDirectorStrategyData>(__0, __instance.MatchmakingStrategy.Id.Value);
                if (strategy == null) return;
                if (strategy.BypassMatchmakingCheck != _arenaConfig.BypassMatchmakingCheck)
                    strategy.BypassMatchmakingCheck = _arenaConfig.BypassMatchmakingCheck;
                if (strategy.OnlyRequireOneReadyRematch != _arenaConfig.OnlyRequireOneReadyRematch)
                    strategy.OnlyRequireOneReadyRematch = _arenaConfig.OnlyRequireOneReadyRematch;

                long guid = strategy.Guid.Value;
                if (__0.IsVerified && LoggedBypassStrategies.Add(guid))
                {
                    Write("[arena] MatchmakingPVPDirector unlocked strategy guid=" + guid +
                          "; BypassMatchmakingCheck=" + strategy.BypassMatchmakingCheck +
                          "; OnlyRequireOneReadyRematch=" + strategy.OnlyRequireOneReadyRematch);
                }
            }
            catch (Exception ex) { HookFailed(nameof(BeforeMatchmakingUpdateNoActiveMatch), ex); }
        }

        private static void AfterMatchmakingResultsEnter(MatchmakingArenaResultsScreen __instance)
        {
            if (!_enabled) return;
            bool allowRematch = __instance != null && __instance.AllowRematch;
            _arenaLastStatus = "ResultsScreen entered (allowRematch=" + allowRematch + ")";
            Write("[arena-ui] MatchmakingArenaResultsScreen.OnEnterState allowRematch=" + allowRematch);
        }
    }
}
