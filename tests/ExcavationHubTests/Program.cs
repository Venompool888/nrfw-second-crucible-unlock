using System;
using System.Collections.Generic;
using System.Reflection;
using ExcavationHub;
using Nrfw.Ui;

// Synthetic test bridges in isolated namespaces (matching the locked ExcavationHubBridge contract).
namespace FakeSandboxPlugin
{
    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "sandbox_world";
        public static string TabId => "sandbox_tools";
        public static string TabTitle => "沙盒与景点";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 10;
        public static string LastAction = "";
        public static string LastArg = "";
        public static float LastDrawWidth = -1f;

        public static string GetStatusSummary() => "沙盒正常：12 景点就绪";
        public static void DrawHubContent(float contentWidth) => LastDrawWidth = contentWidth;
        public static bool TryExecuteAction(string actionId, string arg)
        {
            LastAction = actionId;
            LastArg = arg;
            if (actionId == "return_sacrament") return true;
            if (actionId == "teleport" && (arg == "phalen_church" || arg == "hills_cave_c")) return true;
            return false;
        }
    }
}

namespace FakeWillemPlugin
{
    public static class ExcavationHubBridge
    {
        public static bool HubControlled; // field variant (also supported by locked contract)
        public static string Category => "archaeology";
        public static string TabId => "willem_showcase";
        public static string TabTitle => "农民威廉展示";
        public static string StatusBadge => "ARCHIVE";
        public static int SortOrder => 20;
        public static int SummonCalls;

        public static string GetStatusSummary() => "安全非交互展示";
        public static bool TryExecuteAction(string actionId, string arg)
        {
            if (actionId == "summon_willem")
            {
                SummonCalls++;
                return true;
            }
            return false;
        }
    }
}

namespace FakeFaultyPlugin
{
    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "unknown_category_fallback";
        public static string TabId => "faulty_mod";
        public static string TabTitle => "异常隔离测试";
        public static string StatusBadge => "BAD_BADGE";
        public static int SortOrder => 5;

        public static string GetStatusSummary() => throw new InvalidOperationException("simulated summary crash");
        public static void DrawHubContent(float contentWidth) => throw new InvalidOperationException("simulated draw crash");
        public static bool TryExecuteAction(string actionId, string arg) => throw new InvalidOperationException("simulated action crash");
    }
}

namespace ExcavationHubTests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static void Check(bool cond, string label)
        {
            if (cond)
            {
                _passed++;
            }
            else
            {
                _failed++;
                Console.Error.WriteLine("FAIL: " + label);
            }
        }

        private static int Main()
        {
            TestBuildGate();
            TestCategoriesAndBadges();
            TestOwnership();
            TestHotkeyPolicyAndDetector();
            TestLayoutAndTextWrap();
            TestCodexIntegrityAndHygiene();
            TestCodexFiltering();
            TestBridgeDiscoveryAndIsolation();
            TestHookPlanDeclarations();
            TestUguiReflectionGuard();

            Console.WriteLine($"ExcavationHubTests: {_passed} passed, {_failed} failed.");
            return _failed == 0 ? 0 : 1;
        }

        private static void TestBuildGate()
        {
            Check(PublicBuildGate.TryParseSteamBuildId("\"AppState\" { \"buildid\" \"22928553\" }", out string bid) && bid == "22928553",
                "ParseSteamBuildId extracts 22928553");
            Check(!PublicBuildGate.TryParseSteamBuildId("", out _), "ParseSteamBuildId rejects empty");
            Check(PublicBuildGate.IsSupportedBuild("22928553", 217805824L, 31206504L), "IsSupportedBuild accepts public 22928553");
            Check(!PublicBuildGate.IsSupportedBuild("26053765", 217805824L, 31206504L), "IsSupportedBuild rejects non-public build");
            Check(!PublicBuildGate.IsSupportedBuild("22928553", 123L, 31206504L), "IsSupportedBuild rejects wrong GameAssembly size");
        }

        private static void TestCategoriesAndBadges()
        {
            Check(HubPolicy.Categories.Length == 8, "Exactly 8 Hub categories declared");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in HubPolicy.Categories)
            {
                Check(!string.IsNullOrWhiteSpace(c.Id) && !string.IsNullOrWhiteSpace(c.Title), "Category has non-empty id/title: " + c.Id);
                Check(seen.Add(c.Id), "Category ID unique: " + c.Id);
                Check(HubPolicy.IsValidCategory(c.Id), "IsValidCategory accepts " + c.Id);
            }
            Check(HubPolicy.NormalizeCategory("SANDBOX_WORLD") == HubPolicy.CatSandboxWorld, "NormalizeCategory is case-insensitive");
            Check(HubPolicy.NormalizeCategory("nonexistent") == HubPolicy.CatOverview, "NormalizeCategory falls back to overview");
            Check(HubPolicy.NormalizeBadge("exp") == HubPolicy.BadgeExp, "NormalizeBadge normalizes EXP");
            Check(HubPolicy.NormalizeBadge("ARCHIVE") == HubPolicy.BadgeArchive, "NormalizeBadge normalizes ARCHIVE");
            Check(HubPolicy.NormalizeBadge("invalid") == HubPolicy.BadgeLive, "NormalizeBadge falls back to LIVE");
            Check(HubPolicy.ShopDirectory.Length >= 4, "ShopDirectory lists core Sacrament vendors");
            Check(HubPolicy.SaveSafetyNotices.Length == 3, "SaveSafetyNotices covers Weapons/Exotics/Farming");
            Check(HubPolicy.HotkeyReferences.Length >= 5, "HotkeyReferences lists F2/F7/F8/F11/F6");
        }

        private static void TestOwnership()
        {
            foreach (ReleaseReason reason in Enum.GetValues<ReleaseReason>())
            foreach (bool ready in new[] { false, true })
            {
                var owner = new HubInputPolicy();
                Check(!owner.OwnsInput && !owner.CanvasReady(), "closed cannot capture");
                Check(owner.BeginOpen() && !owner.BeginOpen() && !owner.OwnsInput, "preparing is not modal");
                if (ready) Check(owner.CanvasReady() && owner.OwnsInput && !owner.BeginOpen(), "only ready owns input");
                owner.Release(reason);
                Check(!owner.OwnsInput && !owner.CanvasReady(), "release cancels late ready: " + reason);
                owner.Release(ReleaseReason.Close);
                bool canRetry = reason != ReleaseReason.Unload && reason != ReleaseReason.Fault;
                Check(owner.BeginOpen() == canRetry, "retry gate: " + reason);
                owner.Release(ReleaseReason.WorldChanged);
                Check(owner.BeginOpen() == (reason != ReleaseReason.Unload), "world retry: " + reason);
            }
        }

        private static void TestHotkeyPolicyAndDetector()
        {
            Check(HubPolicy.TryParseVirtualKey("F2", out string name, out int vk) && name == "F2" && vk == 0x71, "F2 parses to 0x71");
            Check(HubPolicy.TryParseVirtualKey("f11", out name, out vk) && name == "F11" && vk == 0x7A, "f11 parses to 0x7A");
            Check(HubPolicy.TryParseVirtualKey("0x72", out name, out vk) && name == "0x72" && vk == 0x72, "hex VK parses");
            Check(!HubPolicy.TryParseVirtualKey("INVALID_KEY", out _, out _), "invalid key rejected");

            var s = HubPolicy.NormalizeSettings(true, "garbage", false);
            Check(s.HotkeyName == "F2" && s.HotkeyVk == 0x71 && s.HotkeyUsedFallback, "NormalizeSettings falls back to F2");

            var det = new StrictHotkeyEdgeDetector(200);
            // Unfocused ignored
            Check(!det.Update(true, false, false, false, isFocused: false, nowTickMs: 1000), "unfocused press ignored");
            Check(!det.Update(false, false, false, false, isFocused: true, nowTickMs: 1050), "release does not trigger");
            // Modifier-held (Ctrl+F2, Alt+F2, Shift+F2) strictly blocked!
            Check(!det.Update(true, ctrlDown: true, false, false, isFocused: true, nowTickMs: 1100), "Ctrl+F2 blocked");
            Check(!det.Update(false, false, false, false, isFocused: true, nowTickMs: 1120), "release after Ctrl+F2");
            Check(!det.Update(true, false, altDown: true, false, isFocused: true, nowTickMs: 1150), "Alt+F2 blocked");
            Check(!det.Update(false, false, false, false, isFocused: true, nowTickMs: 1170), "release after Alt+F2");
            Check(!det.Update(true, false, false, shiftDown: true, isFocused: true, nowTickMs: 1200), "Shift+F2 blocked");
            Check(!det.Update(false, false, false, false, isFocused: true, nowTickMs: 1220), "release after Shift+F2");
            Check(!det.Update(false,false,false,false,false,1230) && !det.Update(true,false,false,false,true,1240), "refocus held key cannot open");
            Check(!det.Update(false,false,false,false,true,1250) && !det.Update(true,true,false,false,true,1260) && !det.Update(true,false,false,false,true,1270), "releasing Ctrl is not a new F2 edge");
            det.Update(false,false,false,false,true,1280);
            // Bare F2 rising edge triggers once
            Check(det.Update(true, false, false, false, isFocused: true, nowTickMs: 1300), "bare F2 rising edge triggers");
            Check(!det.Update(true, false, false, false, isFocused: true, nowTickMs: 1350), "holding F2 does not repeat");
            Check(!det.Update(false, false, false, false, isFocused: true, nowTickMs: 1360), "releasing F2 does not trigger");
            // Cooldown blocks rapid re-press within 200ms
            Check(!det.Update(true, false, false, false, isFocused: true, nowTickMs: 1450), "cooldown blocks rapid press");
            Check(!det.Update(false, false, false, false, isFocused: true, nowTickMs: 1460), "release after cooldown block");
            // After cooldown triggers again
            Check(det.Update(true, false, false, false, isFocused: true, nowTickMs: 1550), "bare F2 triggers after cooldown");
        }

        private static void TestLayoutAndTextWrap()
        {
            var r1080 = HubPolicy.ComputeHubRect(1920, 1080);
            Check(r1080.Width == 980f && r1080.Height == 660f, "1920x1080 clamps to 980x660");
            Check(MathF.Abs(r1080.X - 470f) < 1.1f && MathF.Abs(r1080.Y - 210f) < 1.1f, "1920x1080 centered");

            var r720 = HubPolicy.ComputeHubRect(1280, 720);
            Check(r720.Width == 980f && r720.Height == 660f, "1280x720 fits 980x660 with margin");

            var rSmall = HubPolicy.ComputeHubRect(800, 600);
            Check(rSmall.Width == 760f && rSmall.Height == 560f && rSmall.X == 20f && rSmall.Y == 20f, "800x600 clamps to screen-40");

            var toast = HubPolicy.ComputeWelcomeToastRect(1920, 1080);
            Check(toast.X + toast.Width <= 1920f && toast.Y + toast.Height <= 1080f && toast.X > 1400f && toast.Y > 900f,
                "Welcome toast sits cleanly in bottom-right");

            string wrapped = HubPolicy.WrapText("这是一段用于测试中文自动换行的长段落，包含<color=#D4A44A><b>富文本标签</b></color>与英文标识符 PublicBuild22928553。", 180f, 13);
            Check(wrapped.Contains('\n'), "WrapText inserts line breaks on long CJK text");
            Check(wrapped.Contains("<color=#D4A44A><b>") && wrapped.Contains("</b></color>"), "WrapText preserves Unity rich-text tags intact");
        }

        private static void TestCodexIntegrityAndHygiene()
        {
            Check(ArchaeologyCodexCatalog.All.Length == 24, "Codex contains exactly 24 fragments");
            Check(ArchaeologyCodexCatalog.CountByCategory(FragmentCategory.CutMaps) == 6, "6 CutMaps fragments");
            Check(ArchaeologyCodexCatalog.CountByCategory(FragmentCategory.DismantledSystems) == 6, "6 DismantledSystems fragments");
            Check(ArchaeologyCodexCatalog.CountByCategory(FragmentCategory.CutLoreAndNpcs) == 6, "6 CutLoreAndNpcs fragments");
            Check(ArchaeologyCodexCatalog.CountByCategory(FragmentCategory.ExcavationLeads) == 6, "6 ExcavationLeads fragments");

            string[] bannedBetaTokens = { "private_beta", "26053765", "34460", "inactive-scenes", "author-models" };
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var f in ArchaeologyCodexCatalog.All)
            {
                Check(!string.IsNullOrWhiteSpace(f.Id) && ids.Add(f.Id), "Unique fragment ID: " + f.Id);
                Check(Enum.IsDefined(typeof(FragmentCategory), f.Category), "Valid category on " + f.Id);
                Check(Enum.IsDefined(typeof(RestorationStatus), f.Status), "Valid status on " + f.Id);
                Check(!string.IsNullOrWhiteSpace(f.Title), "Non-empty title on " + f.Id);
                Check(!string.IsNullOrWhiteSpace(f.Subtitle), "Non-empty subtitle on " + f.Id);
                Check(f.VerifiedEvidence != null && f.VerifiedEvidence.Length > 0, "Has VerifiedEvidence on " + f.Id);
                Check(!string.IsNullOrWhiteSpace(f.StoryInference), "Non-empty StoryInference on " + f.Id);
                Check(!string.IsNullOrWhiteSpace(f.WhyCutOrPlaceholder), "Non-empty WhyCutOrPlaceholder on " + f.Id);

                string combined = string.Join("\n", f.Title, f.Subtitle, f.LinkedTicket, f.StoryInference, f.WhyCutOrPlaceholder, string.Join("\n", f.VerifiedEvidence));
                foreach (string banned in bannedBetaTokens)
                {
                    Check(combined.IndexOf(banned, StringComparison.OrdinalIgnoreCase) < 0,
                        $"ZERO private_beta reference '{banned}' in {f.Id}");
                }
            }
        }

        private static void TestCodexFiltering()
        {
            Check(ArchaeologyCodexCatalog.Filter(-1, "").Count == 24, "Unfiltered returns all 24");
            Check(ArchaeologyCodexCatalog.Filter((int)FragmentCategory.CutMaps, "").Count == 6, "Category filter returns 6");
            var willem = ArchaeologyCodexCatalog.Filter(-1, "威廉");
            Check(willem.Count >= 1 && willem.Exists(f => f.Id == "ARC-LOR-01"), "Search '威廉' finds ARC-LOR-01");
            var cave = ArchaeologyCodexCatalog.Filter((int)FragmentCategory.CutMaps, "hillsCaveC");
            Check(cave.Count == 1 && cave[0].Id == "ARC-MAP-03", "Search 'hillsCaveC' in CutMaps finds ARC-MAP-03");
            Check(ArchaeologyCodexCatalog.Filter(-1, "ZZZ_NO_MATCH_999").Count == 0, "Unmatched search returns 0");
        }

        private static void TestBridgeDiscoveryAndIsolation()
        {
            var logs = new List<string>();
            var reg = new HubBridgeRegistry();
            int added = reg.ScanAssemblies(new[] { Assembly.GetExecutingAssembly() }, logs.Add);
            Check(added == 3 && reg.Count == 3, "Discovered all 3 synthetic ExcavationHubBridge classes");
            // Idempotent re-scan
            Check(reg.ScanAssemblies(new[] { Assembly.GetExecutingAssembly() }, logs.Add) == 0, "Re-scan does not duplicate");

            // HubControlled was set true on both property and field bridges!
            Check(FakeSandboxPlugin.ExcavationHubBridge.HubControlled, "Property HubControlled set true");
            Check(FakeWillemPlugin.ExcavationHubBridge.HubControlled, "Field HubControlled set true");
            Check(FakeFaultyPlugin.ExcavationHubBridge.HubControlled, "Faulty bridge HubControlled set true");

            // Category normalization & lookup
            var sandbox = reg.FindByTabId("sandbox_tools");
            Check(sandbox != null && sandbox.Category == HubPolicy.CatSandboxWorld && sandbox.StatusBadge == HubPolicy.BadgeLive,
                "Sandbox bridge bound cleanly");
            var faulty = reg.FindByTabId("faulty_mod");
            Check(faulty != null && faulty.Category == HubPolicy.CatOverview && faulty.StatusBadge == HubPolicy.BadgeLive,
                "Unknown category & badge normalized safely");

            // Normal dispatch
            Check(reg.SafeGetStatusSummary(sandbox) == "沙盒正常：12 景点就绪", "SafeGetStatusSummary returns text");
            Check(reg.SafeDrawContent(sandbox, 640f) && FakeSandboxPlugin.ExcavationHubBridge.LastDrawWidth == 640f,
                "SafeDrawContent forwards contentWidth");
            Check(reg.TryExecuteActionAcrossAny("sandbox_tools", "return_sacrament", "", out string tabTitle) && tabTitle == "沙盒与景点",
                "Emergency return_sacrament dispatches cleanly");
            Check(reg.TryExecuteTeleport("nonexistent_alias|hills_cave_c", out string matchedSpot, out _) && matchedSpot == "hills_cave_c",
                "TryExecuteTeleport resolves alias list");
            Check(reg.TryExecuteActionAcrossAny("willem_showcase", "summon_willem", "", out _) && FakeWillemPlugin.ExcavationHubBridge.SummonCalls == 1,
                "summon_willem dispatches to Willem bridge");

            Check(!reg.TryExecuteActionAcrossAny("sandbox", "return_sacrament", "", out _), "partial tab ID never dispatches");
            Check(!reg.TryExecuteActionAcrossAny("sandbox_tools", "summon_willem", "", out _) && FakeWillemPlugin.ExcavationHubBridge.SummonCalls == 1, "rejected action not broadcast to other tab");
            // Faulty plugin isolation + one-shot logging!
            int logCountBefore = logs.Count;
            string errSummary1 = reg.SafeGetStatusSummary(faulty);
            string errSummary2 = reg.SafeGetStatusSummary(faulty);
            Check(errSummary1.Contains("simulated summary crash") && errSummary2.Contains("simulated summary crash"),
                "Faulty GetStatusSummary isolated without throwing");
            Check(logs.Count == logCountBefore + 1, "One-shot error logging prevents GetStatusSummary spam");

            Check(!reg.SafeDrawContent(faulty, 500f), "Faulty DrawHubContent isolated");
            Check(!reg.TryExecuteAction(faulty, "boom", ""), "Faulty TryExecuteAction isolated");

            // ReleaseAll restores HubControlled = false
            reg.ReleaseAll();
            Check(!FakeSandboxPlugin.ExcavationHubBridge.HubControlled && !FakeWillemPlugin.ExcavationHubBridge.HubControlled,
                "ReleaseAll resets HubControlled = false");
        }

        private static void TestHookPlanDeclarations()
        {
            Check(HubPolicy.Version == "0.1.0-combo.20261203-1", "T-101 release version");
            Check(HubPolicy.Hooks.Length == 11, "11 Harmony hooks declared in HubPolicy.Hooks");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var h in HubPolicy.Hooks)
            {
                string key = h.Type + "." + h.Method + "(" + string.Join(",", h.Args) + ")";
                Check(seen.Add(key), "Unique hook target declared: " + key);
                Check(h.Kind == "prefix" || h.Kind == "postfix", "Valid patch kind on " + h.Method);
            }
        }

        private class BaseProxy
        {
            public IntPtr Pointer { get; }
            public BaseProxy(IntPtr ptr) => Pointer = ptr;
        }

        private sealed class DerivedProxy : BaseProxy
        {
            public DerivedProxy(IntPtr ptr) : base(ptr) { }
            public int Mode { get; set; } = -1;
            public int FailingProp { get => 0; set => throw new InvalidOperationException("native setter failed"); }
        }

        private static void TestUguiReflectionGuard()
        {
            var ptr = new IntPtr(0xCAFE);
            var raw = new BaseProxy(ptr);
            var modeProp = typeof(DerivedProxy).GetProperty(nameof(DerivedProxy.Mode))!;
            var failProp = typeof(DerivedProxy).GetProperty(nameof(DerivedProxy.FailingProp))!;

            object wrapped = UguiReflectionGuard.WrapProxy(raw, raw.Pointer, typeof(DerivedProxy));
            Check(wrapped is DerivedProxy dp && dp.Pointer == ptr, "Hub UguiReflectionGuard.WrapProxy wraps BaseProxy pointer");

            UguiReflectionGuard.SetPropertyStrict(wrapped, modeProp, 2);
            Check(((DerivedProxy)wrapped).Mode == 2, "Hub SetPropertyStrict sets Mode after WrapProxy");

            string logged = null;
            Check(!UguiReflectionGuard.TrySetProperty(raw, modeProp, 1, s => logged = s, "Mode") && logged != null,
                "Hub TrySetProperty rejects mismatched BaseProxy cleanly");

            logged = null;
            Check(!UguiReflectionGuard.TrySetProperty(wrapped, failProp, 1, s => logged = s, "FailingProp") &&
                  logged != null && logged.Contains("native setter failed"),
                "Hub TrySetProperty unwraps TargetInvocationException cleanly");
        }
    }
}
