using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using Stealth;
using Target = Stealth.StealthPolicy.Target;

return StealthMod.Test();

namespace Stealth
{
    public sealed partial class StealthMod : MelonLoader.MelonMod
    {
        static MelonLoader.Entry _grantedCharactersEntry = new();
        static bool FlushChecked() => true;
        static bool _enabled = true, _invisibilityEnabled = true, _spectreInShop, _riposteAllMeleeEnabled = true;
        static float _groupAlertRadiusMeters = 8; static StealthCoopMode _coopMode = StealthCoopMode.Auto;
        static string _grantReceipt, _targetCharacter = "测试角色 A"; static bool _grantRequested; static int _desiredFlags;
        static readonly List<string> Logs = new(); static void Write(string s) => Logs.Add(s);
        static T Asset<T>(Frame f, long id) where T : AssetObject => f.Assets.GetValueOrDefault(id) as T;
        static int scenarios, failed;
        static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
        static void Scenario(string name, Action test)
        {
            ++scenarios;
            try { test(); Console.WriteLine("PASS " + name); }
            catch (Exception e) { ++failed; Console.WriteLine("FAIL " + name + " " + e); }
        }
        static Frame World(bool attachment = true, int action = 100)
        {
            var systems = new Il2CppReferenceArray<SystemBase>(0);
            AfterCreateSystems(ref systems);
            var f = new Frame(); Logs.Clear(); _grantReceipt = null; _grantRequested = false; _spectreInShop = false;
            Check(systems.Length == 1 && !_ready && _binding.Hero == 0 && _probeAttempts == 0, "reset");
            var rune = new HeroRuneData { Id = StealthPolicy.SpectreRuneGuid, Actions = new[] { new AssetRefActionData { Id = new() { Value = StealthPolicy.SpectreActionGuid } } } };
            f.Assets[rune.Id] = rune;
            if (attachment) f.InstanceDataStorage.m_storageItemAttachments.m_lookup[rune.Id] = 193;
            foreach (long id in StealthPolicy.RequiredRiposteActionGuids) f.Assets[id] = new FinisherPairedActionData();
            f.Assets[StealthPolicy.HumanoidRiposteConfigGuid] = Config(action);
            Core.AssetCtx.m_allAssets.Clear(); Core.AssetCtx.m_allAssets.Add(new AiControllerData { Id = 1, PerceptionData = new() { HearingRadius = new() { RawValue = 1 } } });
            ItemsAPI.Fail = false; ItemsAPI.Creates = InventoryAPI.Count = 0; InventoryAPI.Bag = InventoryAPI.Added = InventoryAPI.PutInBag = true;
            ViewFrame.Active = new(); ViewFrame.Active.Bound.Frame = f; CaptureHero();
            AfterInitializeContent(f); AfterEndOfFrame(f);
            return f;
        }
        static FinisherWeaponConfig Config(int action) => new() { Id = StealthPolicy.HumanoidRiposteConfigGuid, FinisherPairs = new(StealthPolicy.VanillaRiposteWeaponClasses.Select(c => new FinisherWeaponConfig.WeaponFinisherPair { Class = (WeaponClass)c, PairedAction = new() { Id = new() { Value = action } } }).ToArray()) };
        static void Frames(Frame f, int n) { for (int i = 0; i < n; ++i) AfterEndOfFrame(f); }
        internal static unsafe int Test()
        {
            Scenario("1800 ticks: getter faults, independent hooks, epoch change and delayed UI publish", () =>
            {
                Frame f = World(); var data = new InvisibilityActionData { ThrowGuid = true }; var hit = new Damage { ThrowHit = true };
                Target stale = null; int disableLines = 0;
                for (int i = 0; i < 1800; i++)
                {
                    if (i == 600) { Check(QueueGrant(), "queue A"); stale = _request; f.ThrowVerified = true; }
                    if (i == 1200)
                    {
                        disableLines = Logs.Count(x => x.StartsWith("DISABLED"));
                        Check(disableLines == 3 && Logs.Count(x => x.Contains(" ERROR ")) == 3 && Logs.Count < 35 && Active("wall-tap"), "bounded independent faults");
                        Check(Logs.Any(x => x.Contains("at Il2CppQuantum.Frame.get_IsVerified")), "first stack missing");
                        long epoch = _binding.Epoch; f = World(); Check(_binding.Epoch > epoch && Active("execute"), "breaker not rearmed");
                        _request = stale with { Game = f.Game.Pointer }; // address/raw/character reuse; only epoch differs
                        data.ThrowGuid = hit.ThrowHit = false;
                    }
                    AfterInvisibilityActionExecute(data, f, default, true); AfterInvisibilityDamageResolved(f, hit, null);
                    AfterInvisibilityPlayerDied(f, default, null, null, 0); AfterEndOfFrame(f);
                }
                Check(ItemsAPI.Creates == 0 && Logs.Any(x => x.Contains("reason=epoch/character")) && _invisExecLogs == 20, "wrong-world grant or diagnostics did not recover");
            });
            Scenario("missing attachment on second entry does not suppress AI/riposte", () =>
            {
                var a = World(); var old = Asset<FinisherWeaponConfig>(a, StealthPolicy.HumanoidRiposteConfigGuid); int calls = RunesAPI.Calls;
                var b = World(false, 200); _grantRequested = true; Frames(b, 1800);
                Check(!_ready && _probeAttempts == 3 && ItemsAPI.Creates == 0 && RunesAPI.Calls == calls && _grantReceipt == null, "unsafe creation/resolve");
                var current = Asset<FinisherWeaponConfig>(b, old.Id);
                Check(old.FinisherPairs.Length == 8 && current.FinisherPairs.Length == 29 && current.FinisherPairs[0].PairedAction.Id.Value == 200, "old baseline reused");
                Check(((AiControllerData)Core.AssetCtx.m_allAssets[0]).PerceptionData.GroupAlertRadius.RawValue == 8L << 16 && Logs.Count(x => x.StartsWith("ai-group-alert init scan")) == 1, "AI skipped");
            });
            Scenario("late attachment becomes ready on bounded retry", () =>
            {
                var f = World(false); f.InstanceDataStorage.m_storageItemAttachments.m_lookup[StealthPolicy.SpectreRuneGuid] = 1; Frames(f, 60);
                Check(_ready && _probeAttempts == 2, "late slot not recovered");
            });
            Scenario("Hub rechecks live character, offline and verified", () =>
            {
                var f = World(); Check(QueueGrant(), "queue"); f.Character++; AfterEndOfFrame(f); Check(ItemsAPI.Creates == 0, "character mismatch");
                CaptureHero(); Check(QueueGrant(), "queue active controller"); f.CurrentHero++; AfterEndOfFrame(f); Check(ItemsAPI.Creates == 0, "stale but still valid hero"); f.CurrentHero--;
                CaptureHero(); Check(QueueGrant(), "requeue"); f.Verified = false; AfterEndOfFrame(f); Check(ItemsAPI.Creates == 0 && _request == null, "predicted");
                f.Verified = true; AfterEndOfFrame(f); Check(QueueGrant(), "queue before coop"); f.Game.Offline = false; AfterEndOfFrame(f); Check(!QueueGrant(), "online");
                f.Game.Offline = true; f.Game.ThrowOffline = true; Frames(f, 5); Check(ItemsAPI.Creates == 0 && !Active("local-context") && !QueueGrant(), "unknown");
            });
            Scenario("A queues with no inventory then world B reuses entity", () =>
            {
                var f = World(); InventoryAPI.Bag = false; Check(QueueGrant(), "queue A"); var b = World(); Frames(b, 300); Check(ItemsAPI.Creates == 0 && _request == null, "leaked request");
                Check(QueueGrant(), "queue B"); AfterEndOfFrame(b); Check(InventoryAPI.Count == 1, "valid request not granted");
                Check(QueueGrant(), "queue B again"); AfterEndOfFrame(b); Check(ItemsAPI.Creates == 1, "duplicate");
            });
            foreach (var mode in new[] { "create", "add", "bag", "held", "success" })
                Scenario("configured grant " + mode, () =>
                {
                    var f = World(); _grantRequested = true; ItemsAPI.Fail = mode == "create"; InventoryAPI.Added = mode != "add"; InventoryAPI.PutInBag = mode != "bag"; InventoryAPI.Count = mode == "held" ? 1 : 0;
                    Frames(f, 1800); bool ok = mode == "held" || mode == "success";
                    Check((_grantReceipt == _targetCharacter) == ok && ItemsAPI.Creates == (mode == "held" ? 0 : ok ? 1 : 3), "false receipt or unbounded attempts");
                });
            Scenario("controller hot-enable and release only owned bits", () =>
            {
                var f = World(); PlayerControllerComponent component = default; f.Controller = (IntPtr)(&component); var hero = f.GetPlayerController(new PlayerRef { _index = 1 });
                component.PluginInstanceData.DebugFlags = (PluginInstanceDebugFlags)0x81;
                foreach (int flags in new[] { 0, 0x41, 0 }) { _desiredFlags = flags; BeforePlayerControllerUpdate(f, default, hero); Check((int)component.PluginInstanceData.DebugFlags == (0x81 | flags), "lost external or retained owned bit"); }
                _desiredFlags = 0x40; BeforePlayerControllerUpdate(f, default, new() { Raw = 999 }); Check((int)component.PluginInstanceData.DebugFlags == 0x81, "non-local entity");
            });
            Scenario("late perception, distinct same-GUID config and shared restoration", () =>
            {
                var f = World(); var ai = new AiControllerData { Id = 1 }; BeforeAiCreateBehaviorTree(ai, null); ai.PerceptionData = new() { VisionRadius = new() { RawValue = 4 } }; BeforeAiCreateBehaviorTree(ai, null);
                var config = Config(500); var original = config.FinisherPairs; config.FinisherPairs = null; BeforeFinisherGetAction(config, 0); config.FinisherPairs = original; BeforeFinisherGetAction(config, 0);
                Check(ai.PerceptionData.GroupAlertRadius.RawValue > 0 && config.FinisherPairs.Length == 29 && config.FinisherPairs[0].PairedAction.Id.Value == 500, "late object ignored");
                BeforeGameDestroy(); Check(ai.PerceptionData.GroupAlertRadius.RawValue == 0 && config.FinisherPairs == original && !Asset<HeroRuneData>(f, StealthPolicy.SpectreRuneGuid).CanBeDropped, "restore");
            });
            Scenario("OnUpdate Save failure is bounded and receipt survives session reset", () =>
            {
                var mod = new StealthMod(); var f = World(); _grantRequested = true; Frames(f, 305);
                Check(_grantReceipt == _targetCharacter, "missing receipt");
                MelonLoader.MelonPreferences.Fail = true;
                for (int i=0;i<1800;i++) mod.OnUpdate();
                Check(MelonLoader.MelonPreferences.Calls == 3 && !Active("save-receipt") && _grantReceipt != null, "save storm/lost receipt");
                BeforeGameDestroy(); MelonLoader.MelonPreferences.Fail = false; mod.OnUpdate();
                Check(_grantReceipt == null && !_grantRequested && _grantedCharactersEntry.Value == _targetCharacter, "save recovery");
            });
            Scenario("offline vendor row released without undoing another writer", () =>
            {
                var f = World(); _spectreInShop = true; var row = new VendorTableData.VendorTableItem { Conditions = new() };
                f.Assets[StealthPolicy.IlariaLevel1StockTable] = new VendorTableData { Items = new(new[] { row }) };
                var table = new VendorTableData { Items = new(new[] { row }) }; f.Assets[StealthPolicy.EleanorStockTables[0].Item2] = table;
                AfterEndOfFrame(f); Check(table.Items.Length == 2, "shop row");
                var other = new VendorTableData.VendorTableItem(); table.Items[0] = other; f.Game.Offline = false; AfterEndOfFrame(f);
                Check(table.Items.Length == 1 && table.Items[0] == other, "other writer overwritten");
            });
            Scenario("Players failure clears binding, does not freeze simulation", () =>
            {
                var f = World(); ViewFrame.Active.ThrowPlayers = true; for (int i=0;i<1800;i++) CaptureHero();
                Check(_binding.Hero == 0 && !Active("capture-hero") && !QueueGrant() && Active("end-of-frame"), "stale binding");
            });
            Console.WriteLine($"StealthRuntimeTests: {scenarios-failed}/{scenarios} passed"); return failed == 0 ? 0 : 1;
        }
    }
}
