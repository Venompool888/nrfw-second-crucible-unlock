namespace CrucibleUnlock
{
    // Values read once from a bound restored-enemy view (EnemyRestorationOwnerScope):
    // the InstanceDataStorage objects addressed by the native component's indices, and
    // the CURRENT Frame's dynamic assets with the same GUIDs.
    public sealed class EnemyOwnerProbe
    {
        public long ViewGuid, NpcGuid;
        public int ViewIndex, NpcIndex;
        public bool ViewMapped, NpcMapped;
        public int MappedViewIndex, MappedNpcIndex;
        public string ViewPath, NpcPath;
        public long NpcHost, NpcController, NpcTeam;
        public bool HasGenericViewOverride, HasHumanoidViewOverride;
        public long GenericViewOverride, HumanoidViewOverride;
        public bool FrameViewPresent, FrameNpcPresent;
        public long FrameViewGuid, FrameNpcGuid, FrameNpcHost, FrameNpcController;
    }

    public static class EnemyRestorationOwnerPolicy
    {
        // T-043: the Frame's dynamic copy is matched by GUID and content. Online every
        // Frame.Serialize and snapshot rebuilds those assets as new objects, so comparing
        // them with the OnInit storage objects by pointer would disable every restored
        // enemy view repair. The storage objects keep their exact Path checks.
        public static bool Matches(EnemyOwnerProbe probe, long viewGuid, long npcGuid, string viewPath, string npcPath,
            long hostGuid, long controllerGuid, long teamGuid, bool isGeneric)
        {
            if (probe == null) return false;
            if (probe.ViewGuid != viewGuid || probe.NpcGuid != npcGuid) return false;
            if (!probe.ViewMapped || probe.MappedViewIndex != probe.ViewIndex ||
                !probe.NpcMapped || probe.MappedNpcIndex != probe.NpcIndex)
                return false;
            if (!probe.FrameViewPresent || probe.FrameViewGuid != viewGuid) return false;
            if (!probe.FrameNpcPresent || probe.FrameNpcGuid != npcGuid ||
                probe.FrameNpcHost != hostGuid || probe.FrameNpcController != controllerGuid)
                return false;
            if (probe.ViewPath != viewPath || probe.NpcPath != npcPath) return false;
            if (probe.NpcHost != hostGuid || probe.NpcController != controllerGuid || probe.NpcTeam != teamGuid) return false;
            return isGeneric
                ? probe.HasGenericViewOverride && probe.GenericViewOverride == viewGuid
                : probe.HasHumanoidViewOverride && probe.HumanoidViewOverride == viewGuid;
        }
    }
}
