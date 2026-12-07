using HarmonyLib;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using WorldExtras;
using W = WorldExtras.WhisperUpgradesModule;
using Upgrades = Il2CppQuantum.SimulationConfig.WhisperUpgradesConfig;
using static WorldExtrasRuntimeTests.Inject;

namespace WorldExtrasRuntimeTests;
internal static unsafe class Program
{
    static int passed;
    static readonly WorldExtrasMod Mod = new();
    static readonly List<string> Lines = new();
    static readonly string Dir = MelonLoader.Utils.MelonEnvironment.UserDataDirectory;
    static string LogPath => Path.Combine(Dir, "NRFWWorldExtras.log");
    static void Require(bool condition, string what) { if (!condition) throw new Exception(what); }
    static void Scenario(string name, Action run) { run(); Console.WriteLine("PASS " + name); ++passed; }
    static Frame Begin()
    {
        var f = new Frame();
        var original = f.SimulationConfig.WhisperUpgrades;
        original.GlobalItemValueMultiplier = new FP { RawValue = 123456 };
        var tier = new Upgrades.WhisperFeatureTier { AvailableAtWhisperLevel = 1, FeaturesAvailableInTier = new(1) };
        tier.FeaturesAvailableInTier[0] = (WhisperFeatureUpgrades)2;
        original.FeatureTiers.Add(tier);
        W.BeforeGameStart(f.Game);
        return f;
    }
    static Frame Ready() { var f = Begin(); W.AfterContentInit(f); Require(W.ConfigPatched, "offline init not ready"); return f; }
    static bool Contribute(Frame f, ref CerimWhisperInstanceData d)
    { fixed (CerimWhisperInstanceData* p = &d) return W.BeforeAddContributedItem(f, default, p, new() { Count = 1, Item = new() { Id = new() { Value = 123 } } }); }
    static void Ui(Frame f) { ViewFrame.Active = new() { Frame = f }; W.BeforeWhisperUpgradeScreenOnEnable(new()); }
    static void LogSink(Action<string> sink)
    {
        var h = new Harmony("diagnostic observer"); W.Install(h, sink); ItemCompendiumModule.Install(h, sink); h.UnpatchSelf();
    }
    static void Gating()
    {
        var f = Begin(); var orig = f.SimulationConfig.WhisperUpgrades;
        f.GameValue = null; W.AfterContentInit(f); Ui(f);
        f.GameValue = new() { IsOffline = false }; W.AfterContentInit(f);
        f.Verified = false; f.GameValue.IsOffline = true; W.AfterContentInit(f);
        f.Verified = true; f.FailGame = true; W.AfterContentInit(f);
        Require(f.SimulationConfig.Publishes == 0 && f.SimulationConfig.WhisperUpgrades == orig && !W.ConfigPatched, "unknown/online/predicted/throw wrote config");
    }
    static void ConsumerGuards()
    {
        var f = Ready(); var game = f.Game; var data = new CerimWhisperData.EcsPersistentData();
        CerimWhisperInstanceData d = default;
        void Reject()
        {
            W.BeforeLoadPersistentData(f, default, data);
            Require(Contribute(f, ref d) && d.Level == 0 && data.Level == 0, "consumer used stale authorization");
        }
        f.GameValue = null; Reject(); f.GameValue = game; game.IsOffline = false; Reject();
        game.IsOffline = true; f.Verified = false; Reject(); f.Verified = true;
        f.GameValue = new(); Reject(); f.GameValue = game;
        W.BeforeLoadPersistentData(f, default, data);
        Require(!Contribute(f, ref d) && d.Level == 1 && data.Level == 1, "eligible verified consumer blocked");
    }
    static void Publication()
    {
        var f = Begin(); var cfg = f.SimulationConfig; var old = cfg.WhisperUpgrades;
        W.AfterContentInit(f); W.AfterContentInit(f); var p = cfg.WhisperUpgrades;
        Require(cfg.Publishes == 1 && p != old && p.RestEffects == old.RestEffects && p.GlobalItemValueMultiplier.RawValue == 123456, "incomplete publication");
        Require(p.FeatureTiers.Count == 4 && p.ItemValueExpPerLevel.Length == 6 && old.FeatureTiers.Count == 1 && old.ItemValueExpPerLevel.Length == 1, "original changed");
        int writes = Writes; Ui(f); Require(Writes == writes && cfg.Publishes == 1, "ready UI wrote");
        W.AfterDestroy(new()); Require(W.ConfigPatched, "foreign destroy reset current game");
        W.AfterDestroy(f.Game); Require(cfg.WhisperUpgrades == old && !W.ConfigPatched && cfg.Publishes == 2, "menu did not restore");
        W.AfterDestroy(f.Game); Require(cfg.Publishes == 2, "double restore");
    }
    static void AtomicFailures()
    {
        var f = Begin(); Steps = 0; W.AfterContentInit(f); int stages = Steps;
        Require(stages > 25 && W.ConfigPatched, "detached build fault coverage missing");
        for (int i = 1; i <= stages; ++i)
        {
            f = Begin(); var cfg = f.SimulationConfig; var orig = cfg.WhisperUpgrades; var list = orig.FeatureTiers; var xp = orig.ItemValueExpPerLevel;
            Steps = 0; ThrowAt = i; W.AfterContentInit(f); ThrowAt = 0;
            Require(cfg.Publishes == 0 && !W.ConfigPatched && cfg.WhisperUpgrades == orig && list == orig.FeatureTiers && list.Count == 1 && xp == orig.ItemValueExpPerLevel && xp[0].RawValue == 32L << 16, "partial build at stage " + i);
            int writes = Writes; Ui(f); Require(cfg.Publishes == 0 && Writes == writes, "UI repaired after build fault");
        }
        Console.WriteLine("  injected stages=" + stages);
    }
    static void SetterRollback()
    {
        var f = Begin(); var cfg = f.SimulationConfig; var old = cfg.WhisperUpgrades;
        cfg.ThrowAfterStore = true; W.AfterContentInit(f);
        Require(cfg.WhisperUpgrades == old && !W.ConfigPatched, "post-store exception lost original");
        W.AfterContentInit(f); Require(W.ConfigPatched, "clean init retry failed");
    }
    static void LateOwner()
    {
        var a = Ready(); var b = Begin(); b.SimulationConfig = a.SimulationConfig;
        W.AfterDestroy(a.Game); W.AfterContentInit(a); Require(!W.ConfigPatched, "late A init claimed B generation");
        W.AfterContentInit(b); Require(W.ConfigPatched, "late A destroy invalidated B init");
        CerimWhisperInstanceData d = default;
        Require(Contribute(a, ref d) && !Contribute(b, ref d), "same config is not a session identity");
    }
    static void DecodeFallback()
    {
        var f = Ready(); CerimWhisperInstanceData d = new() { CurrentLevelExp = new() { RawValue = 7 } };
        f.Context.ResourceManager.Asset = new Native(); Lines.Clear();
        int originalCalls = 0; if (Contribute(f, ref d)) ++originalCalls;
        Require(originalCalls == 1 && d.Level == 0 && d.CurrentLevelExp.RawValue == 7 && Lines.Any(x => x.Contains("item=123; vanilla fallback")), "decode failure swallowed/committed");
        f.Context.ResourceManager.Asset = new HeroItemData();
        LogSink(message => { if (message.Contains("contributed")) throw new IOException("after commit"); });
        if (Contribute(f, ref d)) ++originalCalls;
        Require(originalCalls == 1 && d.Level == 1 && d.CurrentLevelExp.RawValue == 7 && W.ContributedCount == 1, "log exception replayed contribution");
        LogSink(Lines.Add);
    }
    static void Storm()
    {
        var a = Ready(); var frame = a; var savedA = new ViewFrame { Frame = a };
        var data = new CerimWhisperData.EcsPersistentData(); CerimWhisperInstanceData d = default; Lines.Clear();
        int applied = 0;
        for (int i = 0; i < 1800; ++i)
        {
            if (i == 900)
            {
                Require(a.GameFailures == 8 && W.ContributedCount == 0 && W.LoadSyncedCount == 1, "contribution-only fuse");
                frame = Ready(); Require(W.ContributedCount == 0 && W.LoadSyncedCount == 0, "session counters not reset");
                ViewFrame.Active = savedA;
                int writes = Writes; W.BeforeWhisperUpgradeScreenOnEnable(new());
                Require(Writes == writes && Lines.Last().Contains("readOnly=True ready=False"), "late A screen accepted by B");
                Require(Contribute(a, ref d), "late A simulation consumed in B");
            }
            if (i < 900) frame.FailGame = true;
            if (i >= 910) frame.FailVerified = true;
            if (!Contribute(frame, ref d)) ++applied;
            frame.FailGame = frame.FailVerified = false;
            W.BeforeLoadPersistentData(frame, default, data);
            Mod.OnUpdate();
        }
        Require(applied == 10 && W.ContributedCount == 10 && frame.VerifiedFailures == 8, "fuse or recovery incorrect");
        Require(Lines.Count(l => l.Contains("contribute DISABLED") && l.Contains("suppressed=7")) == 2 &&
            Lines.Count(l => l.Contains("contribute ERROR") && l.Contains(" at ")) == 2 && Lines.Count < 25, "noisy/missing fault stacks: " + Lines.Count);
    }
    static CompendiumCollectionViewData NewRuneView()
    {
        var v = new CompendiumCollectionViewData
        {
            Title = new LocalizedMessage(),
            Description = new LocalizedMessage(),
            ExecuteEntryButtonLabel = new LocalizedMessage(),
            Icon = new UnityEngine.Sprite(),
            Background = new UnityEngine.Sprite(),
            SortOrder = 71,
            Layout = CollectionLayout.Grid,
            LayoutFlags = CollectionLayoutFlags.IncludeUnknown,
        };
        v.SyncBoxedMemory();
        return v;
    }
    static void ActiveItems()
    {
        var f = Begin(); var container = new CompendiumCategoriesContainer(); var ctrl = new CompendiumItemCollectionController();
        var runeView = NewRuneView();
        ctrl.CollectionViewData.SeedClean(CompendiumItemCategory.Rune, runeView);
        var btn = new CompendiumCategoryButton { Category = CompendiumCategory.Items, CollectionController = ctrl };
        btn.gameObject.activeSelf = true; container.gameObject.Children = new[] { btn };
        ItemCompendiumModule.BeforeCategoriesInitialize(container); ItemCompendiumModule.BeforeCategoriesInitialize(container);
        var copied = ctrl.CollectionViewData[CompendiumItemCategory.UtilityRune];
        Require(ctrl.CollectionViewData.ProxyAddCalls == 0, "must not call buggy Il2CppInterop Dictionary.Add proxy");
        Require(copied.Title.RawPtr == runeView.Title.RawPtr && copied.Title.RawPtr != Il2CppInterop.Runtime.IL2CPP.ViewClassPtr, "Title corrupted by boxed header");
        Require(copied.Description.RawPtr == runeView.Description.RawPtr &&
            copied.ExecuteEntryButtonLabel.RawPtr == runeView.ExecuteEntryButtonLabel.RawPtr &&
            copied.Icon == runeView.Icon && copied.Background == runeView.Background &&
            copied.SortOrder == 71 && copied.Layout == CollectionLayout.Grid &&
            copied.LayoutFlags == CollectionLayoutFlags.IncludeUnknown, "view payload fields did not match");
        Require(ItemCompendiumModule.ActivatedItemsCount == 0, "already active needs view but not activation");
        btn.gameObject.activeSelf = false; ItemCompendiumModule.BeforeCategoriesInitialize(container); container.m_categoryButtons.Add(btn.Category, btn);
        ItemCompendiumModule.AfterCompendiumShow(new() { CategoriesContainer = container });
        Require(btn.gameObject.activeSelf && ItemCompendiumModule.VerifiedHasItemsTab && ItemCompendiumModule.ActivatedItemsCount == 1, "new tab not verified");
        W.BeforeGameStart(f.Game);
        Require(!ItemCompendiumModule.VerifiedHasItemsTab && ItemCompendiumModule.ActivatedItemsCount == 0, "stale compendium");
    }
    static void CompendiumRollback()
    {
        Begin(); Lines.Clear();
        var container = new CompendiumCategoriesContainer(); var ctrl = new CompendiumItemCollectionController();
        ctrl.CollectionViewData.SeedClean(CompendiumItemCategory.Rune, NewRuneView());
        var btn = new CompendiumCategoryButton { Category = CompendiumCategory.Items, CollectionController = ctrl };
        container.gameObject.Children = new[] { btn };

        Inject.CorruptInvoke = true;
        try { ItemCompendiumModule.BeforeCategoriesInitialize(container); }
        finally { Inject.CorruptInvoke = false; }
        Require(!ctrl.CollectionViewData.ContainsKey(CompendiumItemCategory.UtilityRune), "boxed-header leak was not rolled back");
        Require(Lines.Any(l => l.Contains("[compendium] copy view ERROR")), "missing copy view error log");

        Begin(); Lines.Clear();
        Inject.MismatchInvoke = true;
        try { ItemCompendiumModule.BeforeCategoriesInitialize(container); }
        finally { Inject.MismatchInvoke = false; }
        Require(!ctrl.CollectionViewData.ContainsKey(CompendiumItemCategory.UtilityRune), "field-mismatch write was not rolled back");
        Require(Lines.Any(l => l.Contains("[compendium] copy view ERROR")), "missing mismatch error log");
    }
    static void NonOwned()
    {
        var f = Ready(); var shared = f.SimulationConfig.WhisperUpgrades;
        var foreign = new Upgrades(); f.SimulationConfig.WhisperUpgrades = foreign; W.AfterDestroy(f.Game);
        Require(f.SimulationConfig.WhisperUpgrades == foreign, "overwrote external replacement");
        f.SimulationConfig.WhisperUpgrades = shared; int writes = f.SimulationConfig.Publishes;
        W.BeforeGameStart(f.Game); W.AfterContentInit(f); Require(W.ConfigPatched, "already matching plan not recognized"); W.AfterDestroy(f.Game);
        Require(writes == f.SimulationConfig.Publishes, "claimed ownership for matching tables");
    }
    static void PredictedUiReadiness()
    {
        var f = Ready();
        var predicted = new Frame { GameValue = f.GameValue, SimulationConfig = f.SimulationConfig, Verified = false };
        ViewFrame.Active = new() { Frame = predicted };
        Lines.Clear();
        int writes = Writes;
        W.BeforeWhisperUpgradeScreenOnEnable(new());
        Require(Writes == writes && Lines.Last().Contains("UI readOnly=True ready=True; extended"), "predicted ViewFrame should report ready=True");

        // Re-check online/wrong-generation frames still report ready=False
        W.BeforeGameStart(new());
        W.AfterContentInit(Ready());
        predicted.GameValue = new() { IsOffline = false };
        Lines.Clear();
        W.BeforeWhisperUpgradeScreenOnEnable(new());
        Require(Lines.Last().Contains("UI readOnly=True ready=False; vanilla fallback"), "online frame must stay ready=False");
    }
    static void FlushFailures()
    {
        Begin(); File.Delete(LogPath); Directory.CreateDirectory(LogPath);
        for (int i = 0; i < 1800; ++i) { WorldExtrasMod.Write("sink unavailable"); Mod.OnUpdate(); }
        Require(Mod.LoggerInstance.Warnings.Count == 2 && Mod.LoggerInstance.Warnings.Last().Contains("DISABLED"), "flush exception storm");
        Directory.Delete(LogPath); Begin(); Mod.OnUpdate(); string text = File.ReadAllText(LogPath);
        Require(text.Contains("queue full; suppressed=1536") && File.ReadAllLines(LogPath).Length == 257, "log backlog not bounded or not drained");
    }
    static void Lifecycle()
    {
        Require(Harmony.Hooks == 8, "initial hook count"); Mod.OnInitializeMelon(); Require(Harmony.Hooks == 8, "duplicate install");
        var f = Begin(); var cfg = f.SimulationConfig; var orig = cfg.WhisperUpgrades; W.AfterContentInit(f);
        Mod.OnDeinitializeMelon(); Mod.OnDeinitializeMelon();
        Require(Harmony.Hooks == 0 && !W.ConfigPatched && cfg.WhisperUpgrades == orig && !WorldExtrasMod.CompendiumHookActive && !WorldExtrasMod.WhisperHookActive, "unload leak");
        Mod.OnInitializeMelon(); Require(Harmony.Hooks == 8 && !W.ConfigPatched, "reinstall stale");
        Mod.OnDeinitializeMelon();
    }
    // T-116: must run last. Process exit is one-way for the whole AppDomain.
    static void ProcessExit()
    {
        Mod.OnInitializeMelon(); Require(Harmony.Hooks == 8, "reinstall before exit");
        var f = Ready(); var cfg = f.SimulationConfig; var ready = cfg.WhisperUpgrades; int publishes = cfg.Publishes;
        var next = new Frame(); var nextOriginal = next.SimulationConfig.WhisperUpgrades;
        Mod.OnApplicationQuit();
        Require(Nrfw.ProcessLifetime.IsQuitting, "quit published");
        int writes = Writes; Steps = 0;
        W.AfterDestroy(f.Game); W.BeforeGameStart(next.Game); W.AfterContentInit(next); Ui(f);
        CerimWhisperInstanceData d = default;
        Require(Contribute(f, ref d) && d.Level == 0, "late contribution must fall through to vanilla");
        Mod.OnDeinitializeMelon(); Mod.OnApplicationQuit(); Mod.OnDeinitializeMelon(); Mod.OnUpdate();
        Require(Writes == writes && Steps == 0 && cfg.WhisperUpgrades == ready && cfg.Publishes == publishes &&
                next.SimulationConfig.WhisperUpgrades == nextOriginal && next.SimulationConfig.Publishes == 0,
            "exit path restored or read Il2Cpp config");
        Require(Harmony.Hooks == 8 && WorldExtrasMod.WhisperHookActive, "exit path must not unpatch (loader tears down)");
    }
    static int Main()
    {
        Directory.CreateDirectory(Dir);
        try
        {
            Mod.OnInitializeMelon(); LogSink(Lines.Add);
            Scenario("unknown -> online, predicted and throwing getter: zero writes", Gating);
            Scenario("published config is not authorization for a later load or contribution", ConsumerGuards);
            Scenario("complete single publish, read-only UI and menu restore", Publication);
            Scenario("fault at every staged array/list/copy/readback/publish operation", AtomicFailures);
            Scenario("publish setter threw after writing reference", SetterRollback);
            Scenario("late destroy and init from previous game sharing config", LateOwner);
            Scenario("decode fallback vs post-commit sink failure", DecodeFallback);
            Scenario("1800 frames, per-site native faults, generation change, delayed UI and simulation calls", Storm);
            Scenario("active Items repaired via unboxed invoke, no duplicate, diagnostics reset", ActiveItems);
            Scenario("corrupted or mismatched view read-back rolls back UtilityRune cleanly", CompendiumRollback);
            Scenario("conditional restoration and preexisting valid table", NonOwned);
            Scenario("predicted ViewFrame reports Whisper UI ready=True without writes", PredictedUiReadiness);
            Scenario("1800 host updates with unavailable sink and bounded backlog", FlushFailures);
            Scenario("repeated initialization, unload, reinstall with real hook registrations", Lifecycle);
            Scenario("process exit: late destroy/start/init/UI/contribution and deinit touch no config (T-116)", ProcessExit);
            Console.WriteLine($"WorldExtrasRuntimeTests: {passed}/{passed} scenarios passed"); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { Directory.Delete(Dir, true); }
    }
}
