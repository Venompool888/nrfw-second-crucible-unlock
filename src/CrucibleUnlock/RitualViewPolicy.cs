namespace CrucibleUnlock
{
    public static class RitualViewPolicy
    {
        public const long BowlDataGuid = 2951888897539463429L;
        public static bool ShouldCreate(long action, long bowlData, string bowl, bool missingView, bool bound, int templates, bool sameScene) =>
            action == TrialRepairPolicy.OfferingGuid && bowlData == BowlDataGuid &&
            bowl == "secondStatueBowlInteraction" && missingView && bound && templates == 1 && sameScene;
        public static bool ShouldCreateThird(long action, long bowlData, string bowl, bool missingView, bool bound,
            int templates, bool sameScene, bool thirdEnabled) => thirdEnabled &&
            action == TrialRepairPolicy.OfferingGuid && bowlData == BowlDataGuid &&
            bowl == "thirdStatueBowlInteraction" && missingView && bound && templates == 1 && sameScene;
        public static bool ShouldCreateFourth(long action, long bowlData, string bowl, bool missingView, bool bound,
            int templates, bool sameScene, bool fourthEnabled) => fourthEnabled &&
            action == TrialRepairPolicy.OfferingGuid && bowlData == BowlDataGuid &&
            bowl == FourthTrialPolicy.BowlName && missingView && bound && templates == 1 && sameScene;
        public static bool ShouldCreateFifth(long action, long bowlData, string bowl, bool missingView, bool bound,
            int templates, bool sameScene, bool fifthEnabled) => fifthEnabled &&
            action == TrialRepairPolicy.OfferingGuid && bowlData == BowlDataGuid &&
            bowl == "fifthStatueBowlInteraction" && missingView && bound && templates == 1 && sameScene;
    }
}
