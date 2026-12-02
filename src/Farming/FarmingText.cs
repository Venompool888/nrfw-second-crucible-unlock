using System;
using Il2Cpp;

namespace Farming;

public sealed partial class FarmingMod
{
    private static void AfterItemGetName(HeroItemDataAsset __instance, ref string __result)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try { ReadToolText(__instance, ref __result, true); }
        catch (Exception e) { Error("item-name", e); }
    }

    private static void AfterItemGetDescription(HeroItemDataAsset __instance, ref string __result)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try { ReadToolText(__instance, ref __result, false); }
        catch (Exception e) { Error("item-description", e); }
    }

    private static void ReadToolText(HeroItemDataAsset wrapper, ref string result, bool name)
    {
        if (!_enabled || Blocked(name ? "item-name" : "item-description") || wrapper == null) return;
        var spec = FarmingPolicy.FindCustomTool(wrapper.AssetGuid.Value);
        if (spec != null) result = name ? (_useEnglish ? spec.NameEn : spec.NameZh) : (_useEnglish ? spec.DescEn : spec.DescZh);
    }
}
