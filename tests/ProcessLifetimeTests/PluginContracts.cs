using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// Walk the Release deinitializer's ordinary control flow twice, following the
// actual quit predicate. Other conditionals (nullable owner, dirty state, etc.)
// may take either arm. Inspect PE bytes only; never load a plugin into the CLR.
internal static class PluginContracts
{
    private static readonly Dictionary<short, OpCode> Ops = typeof(OpCodes).GetFields()
        .Select(f => (OpCode)f.GetValue(null)).ToDictionary(op => op.Value);

    internal static void CheckAll(Action<bool, string> check)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "verify-excavation.ps1"))) root = root.Parent;
        // A null marker means this branch has no hot-unregister override.
        var contracts = new Dictionary<string, string> {
            ["Allies"]="StopDamageProtection", ["Arsenal"]="Flush", ["BossRematch"]="ResetSession",
            ["BountiesWillem"]="StopRuntime", ["BowgunRepair"]="SweepSaved", ["Classes"]="ClosePanel",
            ["CrucibleUnlock"]=null, ["ExcavationHub"]="ReleaseAll", ["ExcavationMode"]="RevokePermission",
            ["Exotics"]="RetirePipeViews", ["Farming"]="RetirePlotViews", ["Necromancy"]="StopRaisedMinionDamageProtection",
            ["PvpArena"]="ResetFfaStateOnShutdown", ["SandboxTools"]="ResetTimeScaleSafe", ["Stealth"]=null,
            ["Survival"]="ResetSessionState", ["ThirdPerson"]="ExitOwnedCamera", ["TownEconomy"]="UnpatchSelf",
            ["Weapons"]="RetireWeaponViews", ["WorldEvents"]="Uninstall", ["WorldExtras"]="UnpatchSelf"
        };
        foreach (var (plugin, hotMarker) in contracts)
        {
            string dll = plugin switch { "CrucibleUnlock" => plugin, "BowgunRepair" => "NRFWBowgunAudioSync", _ => "NRFW" + plugin };
            using var fs = File.OpenRead(Path.Combine(root.FullName, "src", plugin, "bin", "Release", dll + ".dll"));
            using var pe = new PEReader(fs);
            var md = pe.GetMetadataReader();
            var entries = md.MethodDefinitions.Select(md.GetMethodDefinition)
                .Where(m => md.GetString(m.Name) is "OnApplicationQuit" or "OnDeinitializeMelon").ToDictionary(m => md.GetString(m.Name));
            byte[] Body(MethodDefinition method) => pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
            var quit = Body(entries["OnApplicationQuit"]);
            var begin = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.Handle(BitConverter.ToInt32(quit, 1)));
            check(quit[0] == OpCodes.Call.Value && md.GetString(begin.Name) == "BeginQuit" &&
                md.GetString(md.GetTypeDefinition(begin.GetDeclaringType()).Name) == "ProcessLifetime", plugin + " publishes quit first");
            if (hotMarker == null) { check(!entries.ContainsKey("OnDeinitializeMelon"), plugin + " uses loader default deinit"); continue; }
            var body = pe.GetMethodBody(entries["OnDeinitializeMelon"].RelativeVirtualAddress);
            var hot = ReachableCalls(md, body, false);
            var exit = ReachableCalls(md, body, true);
            check(hot.Contains(hotMarker), plugin + " hot path still reaches " + hotMarker);
            var allowed = new[] { "get_IsQuitting", "Flush", "Finish", "RetireStock", "RevokePermission", ".ctor" };
            check(!exit.Except(allowed).Any() && (hotMarker == "RevokePermission" || !exit.Contains(hotMarker)),
                plugin + " exit path: " + string.Join(",", exit));
        }
    }

    private static HashSet<string> ReachableCalls(MetadataReader md, MethodBodyBlock body, bool quitting)
    {
        var il = body.GetILBytes();
        var calls = new HashSet<string>();
        var seen = new HashSet<(int, bool)>();
        var work = new Stack<(int, bool)>();
        work.Push((0, false));
        while (work.TryPop(out var state))
        {
            if (!seen.Add(state)) continue;
            var (i, predicate) = state;
            foreach (var region in body.ExceptionRegions)
                if (i == region.TryOffset) work.Push((region.HandlerOffset, false));
            var op = Ops[il[i] == 0xfe ? unchecked((short)(0xfe00 | il[++i])) : il[i]];
            int arg = ++i;
            i += op.OperandType switch {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => throw new NotSupportedException("Unexpected switch in lifecycle callback"), _ => 4 };
            bool isQuery = false;
            if (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj)
            {
                var token = MetadataTokens.EntityHandle(BitConverter.ToInt32(il, arg));
                string name = md.GetString(token.Kind == HandleKind.MethodDefinition ? md.GetMethodDefinition((MethodDefinitionHandle)token).Name : md.GetMemberReference((MemberReferenceHandle)token).Name);
                calls.Add(name); isQuery = name == "get_IsQuitting";
            }
            if (op.OperandType is OperandType.InlineBrTarget or OperandType.ShortInlineBrTarget)
            {
                int target = i + (op.OperandType == OperandType.InlineBrTarget ? BitConverter.ToInt32(il,arg) : (sbyte)il[arg]);
                bool always = op.FlowControl == FlowControl.Branch;
                bool take = (op == OpCodes.Brtrue || op == OpCodes.Brtrue_S) == quitting;
                if (always || !predicate || take) work.Push((target, false));
                if (always || (predicate && take)) continue;
            }
            if (op.FlowControl is not (FlowControl.Return or FlowControl.Throw)) work.Push((i, isQuery));
        }
        return calls;
    }
}
