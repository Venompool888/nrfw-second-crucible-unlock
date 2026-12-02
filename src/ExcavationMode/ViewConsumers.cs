using System;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Forsaken.LearnedRecipes;
using Il2CppQuantum;
using MelonLoader;
using Visit = System.Action<Il2Cpp.HeroItemDataAsset,System.Action<System.Action,System.Func<bool>,System.Action>>;

namespace ExcavationMode;

public sealed partial class ExcavationModeMod
{
    // The four producers publish BCL delegates, not references to plugin-defined types.
    private static readonly string[] Producers = { "Weapons", "Exotics", "Farming", "Necromancy" };
    private static int _consumerErrors;
    private static object _seenRevision;
    private static CompendiumItemCollectionController _compendium;
    private static ResearchRecipesScreen _research;
    private static IntPtr _compendiumStorage, _researchStorage;

    private static IntPtr UiStorage()
    {
        var v = Il2CppMoon.TheLoop.ViewFrame.Active;
        var handle = v == null || v.IsDisposed ? null : v.SessionHandler?.Item1?.CurrentlyBoundHandle;
        return handle == null || handle.SessionHasManualDestructionInProgress() || !handle.GameStarted ? IntPtr.Zero :
            v.GetQtnVerified()?.InstanceDataStorage?.Pointer ?? IntPtr.Zero;
    }

    private static void RefreshLateCandidates()
    {
        var revision = AppDomain.CurrentDomain.GetData("NRFW.SessionViews.Changed");
        if (ReferenceEquals(revision, _seenRevision)) return;
        var storage = UiStorage();
        if (storage == IntPtr.Zero) return;
        _seenRevision = revision;
        if (_compendium != null && _compendiumStorage == storage) FillCompendium(_compendium);
        if (_research != null && _researchStorage == storage) FillResearch(_research);
    }

    private static void BeforeDestroy()
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        RevokePermission();
        _compendium = null;
        _research = null;
    }
    private void InstallViewConsumers()
    {
        void Hook(MethodInfo method, string callback, bool before)
        {
            var patch = new HarmonyMethod(typeof(ExcavationModeMod), callback);
            HarmonyInstance.Patch(method ?? throw new MissingMethodException(callback), before ? patch : null, before ? null : patch);
        }
        Hook(AccessTools.Method(typeof(Il2Cppframeworks.session.Session), "DestroyAsync", new[]{typeof(bool)}), nameof(BeforeDestroy), true);
        Hook(AccessTools.Method(typeof(HeroView), "UpdateEquipment", new[]{typeof(Frame),typeof(EntityRef),typeof(float)}), nameof(BeforeEquipment), true);
        Hook(AccessTools.Method(typeof(CompendiumItemCollectionController), "GenerateCollections", Type.EmptyTypes), nameof(AfterCompendium), false);
        Hook(AccessTools.Method(typeof(ResearchRecipesScreen), "InitAsyncRequests", Type.EmptyTypes), nameof(AfterResearch), false);
    }

    private static void VisitReady(Visit visit)
    {
        foreach (string name in Producers)
        {
            try { (AppDomain.CurrentDomain.GetData("NRFW.SessionViews." + name) as Action<Visit>)?.Invoke(visit); }
            catch (Exception e) { if (++_consumerErrors <= 10) MelonLogger.Warning("session views " + name + ": " + e.Message); }
        }
    }

    private static void AfterCompendium(CompendiumItemCollectionController __instance)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try { _compendiumStorage = UiStorage(); _compendium = __instance; FillCompendium(__instance); }
        catch (Exception e) { if (++_consumerErrors <= 10) MelonLogger.Warning("compendium: " + e.Message); }
    }

    private static void FillCompendium(CompendiumItemCollectionController controller) => VisitReady((wrapper, insert) =>
    {
        var data = wrapper.AssetObject?.TryCast<HeroItemData>();
        if (data == null) return;
        var cat = CompendiumItemCollectionController.GetItemCategory(data);
        if ((int)cat == 0) return;
        var collection = controller.GetOrAddCollection(cat);
        var guid = wrapper.AssetGuid;
        if (collection == null || collection.Entries.ContainsKey(guid)) return;
        var entries = collection.Entries;
        insert(() => collection.AddEntry(CompendiumGuid.FromItem(wrapper), wrapper),
            () => entries.TryGetValue(guid, out var w) && w?.Pointer == wrapper.Pointer, () => entries.Remove(guid));
    });

    private static void AfterResearch(ResearchRecipesScreen __instance)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try { _researchStorage = UiStorage(); _research = __instance; FillResearch(__instance); }
        catch (Exception e) { if (++_consumerErrors <= 10) MelonLogger.Warning("research recipes: " + e.Message); }
    }

    private static void FillResearch(ResearchRecipesScreen screen) => VisitReady((wrapper, insert) =>
    {
        var candidates = screen.m_heroItemDataAssets;
        if (candidates != null && !candidates.Contains(wrapper))
            insert(() => candidates.Add(wrapper), () => candidates.Contains(wrapper), () => candidates.Remove(wrapper));
    });

    private static void BeforeEquipment(HeroView __instance, Frame __0)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        VisitReady(null); // before even reading the cached equipment, including the first update
        try
        {
            // The native update short-circuits when the cached entity is unchanged, even if
            // its previous wrapper lookup returned null. Invalidate only a now-ready missing slot.
            long Missing(EntityRef entity, UnityEngine.Object view) => view == null && entity.IsValid ? ItemsAPI.GetOldData(__0, entity)?.Guid.Value ?? 0 : 0;
            long right = Missing(__instance.m_rightHandItem, __instance.m_rightHandItemView);
            long left = Missing(__instance.m_leftHandItem, __instance.m_leftHandItemView);
            var tools = __instance.m_toolItems;
            var views = __instance.m_toolItemViews;
            System.Collections.Generic.Dictionary<int,long> missingTools = null;
            for (int i = 0; tools != null && views != null && i < System.Math.Min(tools.Length, views.Length); ++i)
            {
                var id = Missing(tools[i], views[i]);
                if (id < 0) (missingTools ??= new())[i] = id;
            }
            if (right >= 0 && left >= 0 && missingTools == null) return;
            VisitReady((wrapper, _) =>
            {
                long id = wrapper.AssetGuid.Value;
                if (id == right) __instance.m_rightHandItem = default;
                if (id == left) __instance.m_leftHandItem = default;
                if (missingTools != null) foreach (var slot in missingTools) if (slot.Value == id) tools[slot.Key] = default;
            });
        }
        catch (Exception e) { if (++_consumerErrors <= 10) MelonLogger.Warning("equipment refresh: " + e.Message); }
    }
}
