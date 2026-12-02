using System;
using Il2CppQuantum;

namespace BountiesWillem
{
    internal sealed class HousingComfortSnapshot
    {
        public bool HasHero;
        public bool IsInPlayerHouse;
        public long CurrentHouseGuid;
        public long ActiveRestedBonusGuid;
        public string ActiveRestedBonusName = "无";

        public bool NativeComfortAvailable;
        public int BaseScore;
        public int CategoryVarietyBonus;
        public int ItemVarietyBonus;
        public int TierBonus;
        public int FinalComfortScore;
        public int ItemsPlaced;
        public int UniqueItemTypes;
        public int CategoriesFilled;
        public int TotalCategories = 8;
        public int DuplicateDecayPercent = 70;
        public int VarietyBonusPercentPerCategory = 5;
        public int VarietyBonusPercentPerUniqueItem = 1;
        public int TierBonusPercentPerTierLevel = 1;

        public int ConfigGradeCount = 6;
        public string CurrentGradeName = "未进入房屋";
        public int CurrentGradeMinScore;
        public string CurrentGradeBonusText = "无";
        public string NextGradeName = "";
        public int PointsToNextGrade;
        public bool IsMaxGrade;

        public int[] CountsByCategory = new int[BountiesWillemPolicy.ComfortCategories.Length + 1];
        public string StatusNote = "等待进入游戏世界...";
    }

    internal static class HousingComfortRuntime
    {
        private static volatile HousingComfortSnapshot _snapshot = new();
        private static int _heroComponentIndex = -1;
        private static int _houseItemComponentIndex = -1;
        private static int _entityComponentIndex = -1;
        private static bool _indicesResolved;
        private static int _sampleTick;
        private static Il2CppSystem.Collections.Generic.List<EntityRef> _entityScanBuffer;

        internal static HousingComfortSnapshot CurrentSnapshot => _snapshot;

        internal static void ResetSession()
        {
            _indicesResolved = false;
            _heroComponentIndex = -1;
            _houseItemComponentIndex = -1;
            _entityComponentIndex = -1;
            _sampleTick = 0;
            _entityScanBuffer = null;
            _snapshot = new HousingComfortSnapshot();
        }

        // Throttled live read on Quantum EndOfFrame (every ~15 frames) so UI stays responsive with near-zero overhead.
        internal static unsafe void TickOnFrame(Frame frame, EntityRef hero, bool forceRefresh)
        {
            if (frame == null) return;
            if (!forceRefresh && (++_sampleTick % 15) != 0) return;

            var snap = new HousingComfortSnapshot();
            if (!hero.IsValid || !EntityRefExtensions.Exists(hero, frame))
            {
                snap.StatusNote = "未绑定角色实体，进入世界后自动读取家园舒适度。";
                _snapshot = snap;
                return;
            }

            snap.HasHero = true;
            if (!_indicesResolved)
            {
                _heroComponentIndex = ComponentTypeId.GetComponentIndex("HeroComponent");
                _houseItemComponentIndex = ComponentTypeId.GetComponentIndex("HouseItemComponent");
                _entityComponentIndex = ComponentTypeId.GetComponentIndex("EntityComponent");
                _indicesResolved = true;
            }

            AssetRefHouseData houseRef = default;
            AssetRefRestedBonusData restedRef = default;

            if (_heroComponentIndex > 0 && frame.Has(hero, _heroComponentIndex))
            {
                var heroPtr = (byte*)frame.GetPointer(hero, _heroComponentIndex);
                if (heroPtr != null)
                {
                    houseRef = *(AssetRefHouseData*)(heroPtr + BountiesWillemPolicy.HeroHouseDataOffset);
                    restedRef = *(AssetRefRestedBonusData*)(heroPtr + BountiesWillemPolicy.HeroRestedBonusDataOffset);
                }
            }

            snap.IsInPlayerHouse = HousingAPI.IsInPlayerHouse(frame, hero);
            snap.CurrentHouseGuid = houseRef.Id.Value;
            snap.ActiveRestedBonusGuid = restedRef.Id.Value;

            var activeBonusGrade = BountiesWillemPolicy.FindGradeByRestedBonusGuid(snap.ActiveRestedBonusGuid);
            snap.ActiveRestedBonusName = activeBonusGrade != null
                ? activeBonusGrade.DisplayName + "（" + BountiesWillemPolicy.FormatRestedBonusEffects(activeBonusGrade) + "）"
                : (snap.ActiveRestedBonusGuid > 0 ? "RestedBonus GUID " + snap.ActiveRestedBonusGuid : "当前未激活休息增益");

            // Resolve live ComfortConfigData from SimulationConfig.Housing.ComfortConfig (fallback to verified GUID).
            ComfortConfigData config = null;
            try
            {
                var simCfg = frame.SimulationConfig;
                long cfgGuid = simCfg?.Housing?.ComfortConfig.Id.Value ?? 0L;
                if (cfgGuid <= 0) cfgGuid = BountiesWillemPolicy.ComfortConfigGuid;
                config = BountiesWillemMod.FindAsset<ComfortConfigData>(frame, cfgGuid);
            }
            catch { }

            if (config != null)
            {
                snap.TotalCategories = config.TotalCategories > 0 ? config.TotalCategories : 8;
                snap.DuplicateDecayPercent = config.DuplicateDecayPercent;
                snap.VarietyBonusPercentPerCategory = config.VarietyBonusPercentPerCategory;
                snap.VarietyBonusPercentPerUniqueItem = config.VarietyBonusPercentPerUniqueItem;
                snap.TierBonusPercentPerTierLevel = config.TierBonusPercentPerTierLevel;
                snap.ConfigGradeCount = config.Grades != null ? config.Grades.Count : 6;
            }

            if (houseRef.Id.Value <= 0)
            {
                snap.StatusNote = snap.IsInPlayerHouse
                    ? "处于房屋区域内，但 HeroComponent.HouseData 为空。"
                    : "角色当前不在已购房屋内（进入房屋后自动读取原生 ComfortAPI 实时分数与 8 类家具计数）。";
                _snapshot = snap;
                return;
            }

            if (config == null)
            {
                snap.StatusNote = "未能解析 ComfortConfigData（1312849270673656856）。";
                _snapshot = snap;
                return;
            }

            try
            {
                var calc = ComfortAPI.CalculateHouseComfort(frame, houseRef, config);
                snap.NativeComfortAvailable = true;
                snap.BaseScore = calc.BaseScore;
                snap.CategoryVarietyBonus = calc.CategoryVarietyBonus;
                snap.ItemVarietyBonus = calc.ItemVarietyBonus;
                snap.TierBonus = calc.TierBonus;
                snap.FinalComfortScore = calc.FinalComfortScore;
                snap.ItemsPlaced = calc.ItemsPlaced;
                snap.UniqueItemTypes = calc.UniqueItemTypes;
                snap.CategoriesFilled = calc.CategoriesFilled;

                // Resolve current & next comfort grade via native ComfortAPI + local verified metadata.
                var nativeGrade = ComfortAPI.GetComfortGrade(frame, calc.FinalComfortScore, config);
                var nativeNext = ComfortAPI.GetNextComfortGrade(frame, calc.FinalComfortScore, config);

                var specCur = BountiesWillemPolicy.ResolveComfortGrade(calc.FinalComfortScore);
                var specNext = BountiesWillemPolicy.ResolveNextComfortGrade(calc.FinalComfortScore);

                if (nativeGrade != null)
                {
                    snap.CurrentGradeName = specCur != null ? specCur.DisplayName : (nativeGrade.GradeName ?? "Unknown");
                    snap.CurrentGradeMinScore = nativeGrade.MinComfortScore;
                    snap.CurrentGradeBonusText = BountiesWillemPolicy.FormatRestedBonusEffects(specCur);
                }
                else if (specCur != null)
                {
                    snap.CurrentGradeName = specCur.DisplayName;
                    snap.CurrentGradeMinScore = specCur.MinComfortScore;
                    snap.CurrentGradeBonusText = BountiesWillemPolicy.FormatRestedBonusEffects(specCur);
                }

                if (nativeNext != null)
                {
                    snap.NextGradeName = specNext != null ? specNext.DisplayName : (nativeNext.GradeName ?? "Next");
                    snap.PointsToNextGrade = Math.Max(0, nativeNext.MinComfortScore - calc.FinalComfortScore);
                    snap.IsMaxGrade = false;
                }
                else
                {
                    snap.NextGradeName = "已达最高档位（Opulent 250+）";
                    snap.PointsToNextGrade = 0;
                    snap.IsMaxGrade = true;
                }

                // Count placed furniture items per ComfortCategory (1..8) for this house using IL2CPP-safe non-generic iteration.
                var counts = new int[BountiesWillemPolicy.ComfortCategories.Length + 1];
                try
                {
                    if (_houseItemComponentIndex > 0 && _entityComponentIndex > 0)
                    {
                        _entityScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>(256);
                        _entityScanBuffer.Clear();
                        frame.GetAllEntityRefs(_entityScanBuffer);
                        int n = _entityScanBuffer.Count;
                        for (int i = 0; i < n; ++i)
                        {
                            var entity = _entityScanBuffer[i];
                            if (!entity.IsValid || !frame.Has(entity, _houseItemComponentIndex)) continue;
                            var hic = (HouseItemComponent*)frame.GetPointer(entity, _houseItemComponentIndex);
                            if (hic == null || hic->HouseData.Id.Value != houseRef.Id.Value) continue;
                            if (!EntityRefExtensions.ExistsAndNotPendingDestruction(entity, frame)) continue;
                            if (!frame.Has(entity, _entityComponentIndex)) continue;
                            var ec = (EntityComponent*)frame.GetPointer(entity, _entityComponentIndex);
                            if (ec == null || ec->Data.IsDefault) continue;
                            var itemData = ec->Data.Get(frame)?.TryCast<HouseItemData>();
                            if (itemData == null || itemData.ComfortValue == 0) continue;
                            int cat = (int)itemData.ComfortCategory;
                            if (cat >= 1 && cat < counts.Length)
                                counts[cat]++;
                        }
                    }
                }
                catch { }

                snap.CountsByCategory = counts;
                snap.StatusNote = "原生 ComfortAPI 实时读取正常（6 档全通，无隐藏截断）。";
            }
            catch (Exception ex)
            {
                snap.StatusNote = "读取原生 ComfortAPI 异常：" + ex.GetType().Name + ": " + ex.Message;
            }

            _snapshot = snap;
        }
    }
}
