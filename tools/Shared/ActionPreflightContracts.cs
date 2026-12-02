using System;

// PE-only contracts, shared by the two consumers of ActionPreflight.
internal static class ActionPreflightContracts
{
    internal const string Q = "Il2CppQuantum.";
    internal static void Require(bool sandbox, Action<string, string, string, string[]> call, Action<string, string, string, int> field)
    {
        const string list = "Il2CppSystem.Collections.Generic.List`1";
        const string array = "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1";
        void Getter(string owner, string name, string result) => call(Q + owner, "get_" + name, result, Array.Empty<string>());
        void Ref(string type) => field(Q + "AssetRef" + type, "Id", Q + "AssetGuid", 0);
        Getter("Frame", "Context", Q + "FrameContextUser");
        Getter("Core.FrameContext", "ResourceManager", Q + "IResourceManager");
        call(Q + "IResourceManager", "GetAsset", Q + "AssetObject", new[] { Q + "AssetGuid" });
        Getter("AssetGuid", "IsDynamic", "System.Boolean");
        Getter("ActionData", "TimelineData", Q + "TimelineActionData");
        Getter("CommonActionData", "States", list + "<Il2CppQuantum.TimelineActionData>");
        Getter("TimelineActionData", "SpawnEntityEvents", list + "<Il2CppQuantum.ActionSpawnEntityEvent>");
        Getter("TimelineActionData", "ProjectileEvents", list + "<Il2CppQuantum.ActionProjectileEvent>");
        Getter("TimelineActionData", "WeaponColliders", list + "<Il2CppQuantum.QuantumWeaponCollider>");
        Getter("ActionSpawnEntityEvent", "entityToSpawn", Q + "AssetRefEntityData");
        Getter("ActionProjectileEvent", "OverrideProjectile", Q + "AssetRefProjectileData");
        foreach (string type in new[] { "RangedAttackData", "PhaseTransitioningProjectileAttackData", "GrenadeThrowActionData" })
            Getter(type, "ProjectileData", Q + "AssetRefProjectileData");
        foreach (string type in new[] { "BowAttackData", "BowMultishotAttackData" })
            Getter(type, "OverrideProjectile", Q + "AssetRefProjectileData");
        Getter("PairedActionData", "Baked", Q + "PairedActionData+BakedData");
        foreach (string name in new[] { "AttackerData", "AttackerMissedData", "VictimData" })
            Getter("PairedActionData+BakedData", name, Q + "PairedActionData+ActorBakedData");
        Getter("PairedActionData+BakedData", "AttackerAlternateEndingsData", array + "<Il2CppQuantum.PairedActionData+ActorBakedData>");
        Getter("PairedActionData+BakedData", "WeaponColliders", list + "<Il2CppQuantum.QuantumWeaponCollider>");
        Getter("PairedActionData+ActorBakedData", "TimelineData", Q + "TimelineActionData");
        call(list, "get_Count", "System.Int32", Array.Empty<string>());
        call(list, "get_Item", "!0", new[] { "System.Int32" });
        field(Q + "AssetGuid", "Value", "System.Int64", 0);
        Ref("EntityData"); Ref("ProjectileData");
        if (sandbox)
        {
            Getter("Core.FrameBase", "DynamicAssetDB", Q + "DynamicAssetDB");
            call(Q + "DynamicAssetDB", "FindAsset", Q + "AssetObject", new[] { Q + "AssetGuid" });
            Getter("Frame", "InstanceDataStorage", Q + "InstanceDataStorageSystem");
            Getter("InstanceDataStorageSystem", "m_storageEntityData", Q + "InstanceDataStorageSystem+Storage`1<Il2CppQuantum.EntityData>");
            Getter("InstanceDataStorageSystem+Storage`1", "m_lookup", "Il2CppSystem.Collections.Generic.Dictionary`2<System.Int64,System.Int32>");
            Getter("InstanceDataStorageSystem+Storage`1", "m_storage", list + "<!0>");
            call("Il2CppSystem.Collections.Generic.Dictionary`2", "TryGetValue", "System.Boolean", new[] { "!0", "!1&" });
            Getter("NpcData", "EntityDataAssetRef", Q + "AssetRefEntityData");
            Getter("NpcData", "ControllerDataAssetRef", Q + "AssetRefAiControllerData");
            foreach (string type in new[] { "AiControllerData", "EnemyWeaponData" })
            {
                Getter(type, "ActionList", Q + "AiControl.ActionListContainer");
                Getter(type, "UnlockActions", Q + "AiControl.UnlockActionListContainer");
            }
            Getter("HumanoidEnemyAiControllerData", "Weapon", Q + "AssetRefEnemyWeaponData");
            Getter("HumanoidEnemyAiControllerData", "OffHandItem", Q + "AssetRefEnemyWeaponData");
            Getter("AiControl.ActionListContainer", "ActionGroups", array + "<Il2CppQuantum.AiControl.ActionSelectionGroup>");
            Getter("AiControl.ActionSelectionGroup", "Actions", array + "<Il2CppQuantum.AiControl.ActionSelection>");
            Getter("AiControl.UnlockActionListContainer", "Actions", array + "<Il2CppQuantum.AiControl.UnlockActionSelection>");
            Getter("AiControl.UnlockActionSelection", "Action", Q + "AiControl.ActionSelection");
            Getter("AiControl.ActionSelection", "Data", Q + "AssetRefCommonActionData");
            Getter("AiControl.ActionSelection", "ComboParams", array + "<Il2CppQuantum.AiControl.ComboParams>");
            Getter("AiControl.ComboParams", "Action", Q + "AssetRefCommonActionData");
            Ref("AiControllerData"); Ref("EnemyWeaponData"); Ref("CommonActionData");
        }
        else
        {
            Getter("EnemyWeaponData", "WeaponCollider", Q + "AssetRefWeaponColliderData");
            Getter("NpcEntityData", "ColliderData", Q + "AssetRefWeaponColliderData");
            Getter("QuantumWeaponCollider", "ColliderIdRef", Q + "AssetRefWeaponColliderID");
            Getter("QuantumWeaponCollider", "IsOptional", "System.Boolean");
            call(Q + "WeaponColliderData", "GetCollider", Q + "WeaponColliderData+WeaponCollider", new[] { Q + "AssetRefWeaponColliderID" });
            Ref("WeaponColliderData"); Ref("WeaponColliderID");
        }
    }
}
