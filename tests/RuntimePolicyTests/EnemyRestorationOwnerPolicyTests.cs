using System;
using CrucibleUnlock;

// T-043: restored-enemy owner proof matches the Frame's dynamic copy by GUID/content.
internal static class EnemyRestorationOwnerPolicyTests
{
    private static int _checks;
    private const long View = -4611686018427387000L, Npc = -4611686018427386999L, Host = 11, Controller = 12, Team = 13;
    private const string ViewPath = "enemy-restoration/test/view", NpcPath = "enemy-restoration/test/npc";

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        _checks++;
    }

    // Storage objects (OnInit originals) and the Frame's dynamic copies are different
    // objects online; the probe carries only their values.
    private static EnemyOwnerProbe Probe() => new EnemyOwnerProbe
    {
        ViewGuid = View, NpcGuid = Npc, ViewIndex = 263, NpcIndex = 264,
        ViewMapped = true, MappedViewIndex = 263, NpcMapped = true, MappedNpcIndex = 264,
        ViewPath = ViewPath, NpcPath = NpcPath, NpcHost = Host, NpcController = Controller, NpcTeam = Team,
        HasHumanoidViewOverride = true, HumanoidViewOverride = View,
        FrameViewPresent = true, FrameViewGuid = View,
        FrameNpcPresent = true, FrameNpcGuid = Npc, FrameNpcHost = Host, FrameNpcController = Controller
    };

    private static bool Match(EnemyOwnerProbe p, bool generic = false) =>
        EnemyRestorationOwnerPolicy.Matches(p, View, Npc, ViewPath, NpcPath, Host, Controller, Team, generic);

    private static void Reject(string name, Action<EnemyOwnerProbe> change)
    {
        var p = Probe();
        change(p);
        Check(!Match(p), name);
    }

    internal static void Run()
    {
        Check(Match(Probe()), "storage object and rebuilt Frame copy with equal GUID/content match");
        Check(!Match(null), "missing probe rejected");
        Reject("other view GUID", p => p.ViewGuid = 1);
        Reject("other NPC GUID", p => p.NpcGuid = 1);
        Reject("view index not mapped", p => p.ViewMapped = false);
        Reject("NPC index remapped", p => p.MappedNpcIndex = 5);
        Reject("Frame has no view copy", p => p.FrameViewPresent = false);
        Reject("Frame view copy has another GUID", p => p.FrameViewGuid = 1);
        Reject("Frame has no NPC copy", p => p.FrameNpcPresent = false);
        Reject("Frame NPC copy points at another host", p => p.FrameNpcHost = 1);
        Reject("Frame NPC copy points at another controller", p => p.FrameNpcController = 1);
        Reject("storage view path", p => p.ViewPath = "x");
        Reject("storage NPC path", p => p.NpcPath = "x");
        Reject("storage NPC team", p => p.NpcTeam = 1);
        Reject("humanoid override missing", p => p.HasHumanoidViewOverride = false);
        Reject("humanoid override other view", p => p.HumanoidViewOverride = 1);
        var generic = Probe();
        generic.HasHumanoidViewOverride = false; generic.HasGenericViewOverride = true; generic.GenericViewOverride = View;
        Check(Match(generic, true) && !Match(generic, false) && !Match(Probe(), true), "generic/humanoid override chosen by profile");
        Console.WriteLine("PASS: " + _checks + " restored-enemy owner policy checks (GUID/content, no pointers).");
    }
}
