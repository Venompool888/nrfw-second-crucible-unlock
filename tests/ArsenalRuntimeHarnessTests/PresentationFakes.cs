using Arsenal;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using UnityEngine;

namespace UnityEngine
{
    internal class Object
    {
        public bool Destroyed;
        public static void Destroy(Object obj) => obj.Destroyed = true;
        public static LocalizedMessage Instantiate(LocalizedMessage source) => new();
    }
    internal class GameObject : Object { public bool activeSelf = true; public void SetActive(bool active) => activeSelf = active; }
    internal class MeshRenderer { public bool enabled; }
    internal struct Quaternion { public static Quaternion identity => default; }
    internal enum HideFlags { DontSave }
}
namespace Il2CppMoon.Forsaken
{
    internal class HeroShieldView { internal GameObject Shield = new(); }
    internal class LocalizedMessage : UnityEngine.Object
    {
        public HideFlags hideFlags;
        public string Id, English, SimplifiedChinese, TraditionalChinese, French, Italian, German, Spanish, BrazilianPortuguese, Korean, Russian, Japanese, Polish;
    }
    internal static class Core
    {
        internal static bool Fail;
        internal static RuntimeAssetResolutionContext Context;
        public static RuntimeAssetResolutionContext AssetCtx => Fail ? throw new Exception("bad asset context") : Context;
    }
    internal class OrderMap : Dictionary<AssetRefHeroItemData, int> { public IntPtr Pointer => (IntPtr)11; }
    internal static class InventoryHelper { public static OrderMap s_hierarchicalItemTypeMap => null; }
}
namespace Il2Cpp
{
    internal class HeroItemDataAsset : AssetObject
    {
        public bool Fail; public AssetGuid AssetGuid => Fail ? throw new Exception("bad wrapper") : Guid;
        public LocalizedMessage ItemNameMsg; public string name;
    }
    internal class RuntimeAssetResolutionContext : AssetObject
    {
        public Dictionary<long, HeroItemDataAsset> m_loadedWrappers = new(); public int Queries;
        public bool TryFindWrapperImpl(AssetGuid id, out HeroItemDataAsset a, bool load) { ++Queries; return m_loadedWrappers.TryGetValue(id.Value, out a); }
    }
}
namespace Arsenal
{
    public abstract class TestMod { public abstract void OnUpdate(); public abstract void OnDeinitializeMelon(); public virtual void OnApplicationQuit() { } }
    public sealed partial class ArsenalMod : TestMod
    {
        private sealed class Owner { public int Count = 1; public void UnpatchSelf() => --Count; }
        private static Owner _simHarmony, _menuHarmony;
        private static bool _menuHooksInstalled, _menuHookSkipLogged;
        private static void Flush(int limit = 64) { }
        private static void CaptureHero() { }
        private static void TryInstallMenuHooks() { }
        private static AssetGuid Guid(long id) => new() { Value = id };
        internal static void TestPresentation()
        {
            _nameTargets = ArsenalPolicy.GetAllNameMsgTargets(_config);
            var mod = new ArsenalMod(); Core.Fail = true; mod.OnUpdate();
            Program.Check(Logs.Count(l => l.StartsWith("ERROR[name-msg]")) == 1, "bad context was caught");
            Core.Fail = false; var ctx = Core.Context = new();
            ctx.m_loadedWrappers[ArsenalCatalog.LocalizedMsgTemplateItemGuid] = new() { ItemNameMsg = new() };
            foreach (var item in _nameTargets) ctx.m_loadedWrappers[item.ItemGuid] = new();
            var borrowed = new LocalizedMessage { Id = "nrfw.arsenal." + _nameTargets[0].Key + ".Name" };
            var first = ctx.m_loadedWrappers[_nameTargets[0].ItemGuid]; first.ItemNameMsg = borrowed;
            Start(); mod.OnUpdate();
            Program.Check(PatchedNameMsgs.Count == _nameTargets.Count, "generation reset recovered after failing context");
            int queries = ctx.Queries;
            for (int i = 0; i < 120; ++i) mod.OnUpdate();
            Program.Check(ctx.Queries == queries, "ready wrappers not resolved again");
            var second = ctx.m_loadedWrappers[_nameTargets[1].ItemGuid]; var owned = second.ItemNameMsg;
            var third = ctx.m_loadedWrappers[_nameTargets[2].ItemGuid]; var displaced = third.ItemNameMsg;
            third.ItemNameMsg = borrowed;
            Core.Context = new(); Start(); mod.OnUpdate();
            Program.Check(owned.Destroyed && displaced.Destroyed && second.ItemNameMsg == null && first.ItemNameMsg == borrowed && third.ItemNameMsg == borrowed && !borrowed.Destroyed, "retire only owned clones; preserve takeover and borrowed text");
            var wrapper = new HeroItemDataAsset { Fail = true }; string text = "original";
            for (int i = 0; i < 120; ++i) { AfterItemGetName(wrapper, ref text); AfterItemGetDescription(wrapper, ref text); }
            Program.Check(text == "original" && Logs.Count(l => l.StartsWith("ERROR[GetName]")) == 1, "broken wrapper preserves original text and log budget");
        }
        private static bool _quitting;
        private static IntPtr _bucklerViewFailedCtxPtr;
        internal static bool BucklerViewRetired;
        private static void FinishBucklerViewsPipeline() => RetireBucklerProjectileView();
        private static void PumpBucklerProjectileView() { }
        internal static void RetireBucklerProjectileView() => BucklerViewRetired = true;
        internal static void TestUnload()
        {
            for (int i = 0; i < 2; ++i)
            {
                var w = new World(); w.Init(); var sim = _simHarmony = new(); var menu = _menuHarmony = new(); _menuHooksInstalled = true;
                var restored = ArsenalBucklerRepair.FlightInProgress();
                new ArsenalMod().OnDeinitializeMelon();
                Program.Check(sim.Count == 0 && menu.Count == 0 && !_menuHooksInstalled && !_menuHookSkipLogged && !_worldSimSeen && !_enabled, "both owners released");
                Program.Check(w.Events.Count == 0 && restored(), "release pool resources, show hand and revoke readiness");
                _enabled = true; // mock loader re-registers both owners on next pass
            }
        }
    }
    internal static partial class ArsenalBucklerRepair
    {
        internal static Func<bool> FlightInProgress()
        {
            _hooksInstalled = true;
            var hand = new HeroShieldView(); hand.Shield.SetActive(false);
            var host = new GameObject(); var axe = new MeshRenderer();
            var state = new BoomerangVisualState { OwnerRaw = 7, VisualBuilt = true, SpinAngleDeg = 180, CountedHandShield = true, VisualHost = host };
            state.HiddenPhysicalRenderers.Add(axe); ActiveBoomerangViews.Add((IntPtr)9, state);
            ActiveFlyingCountByOwner.Add(7,1); EquippedShieldByOwner.Add(7,hand); HiddenDeadlineByOwner.Add(7,1);
            return () => host.Destroyed && axe.enabled && hand.Shield.activeSelf && ActiveBoomerangViews.Count == 0 && !_hooksInstalled;
        }
    }
}
