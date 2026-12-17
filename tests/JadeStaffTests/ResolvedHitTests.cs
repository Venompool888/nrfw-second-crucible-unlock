#nullable enable
using System;
using System.IO;
using System.Linq;
using NRFWJadeStaff;

internal static class ResolvedHitTests
{
    internal static void Run(JadeActionTimingSpec[] specs, Action<bool, string> check)
    {
        CheckRegistration(check);
        var ledger = new JadeResolvedHits();
        const ulong hero = 270;
        int req = 4, main = 223, tick = 250;
        bool Accept(int sub, JadeImpact sound, int variant, bool blocked = false, long amount = 65536)
        {
            return ledger.TryConfirm(hero, tick, main, sub, blocked, amount, out var cue) &&
                cue.Request == req && cue.Sound == sound && cue.Variant == variant;
        }
        bool Miss(ulong source, int t, int id, int sub, long amount) =>
            !ledger.TryConfirm(source, t, id, sub, false, amount, out _);
        void Mark(int stage) => ledger.Record(hero, tick, main, req, specs[stage].ActionGuid);
        check(Miss(hero, tick, main, 0, 900), "No contact for a different attack, even with HP loss");
        Mark(1);
        check(Miss(hero, tick + 1, main, 0, 10) && Miss(hero + 1, tick, main, 0, 10) &&
            Miss(hero, tick, main + 1, 0, 10) && Miss(hero, tick, main, 3, 10) &&
            Miss(hero, tick, main, -1, 10) && Miss(hero, tick, main, 0, 0) &&
            Miss(hero, tick, main, 0, -100) && Miss(0, tick, main, 0, 10),
            "Ignore wrong tick, owner, damage id, invalid sub-ID, absorption and zero damage");
        check(Accept(0, JadeImpact.Heavy, 0) && Miss(hero, tick, main, 0, 800),
            "Opening contact uses the heavy pool once even for multiple targets");
        tick += 6; Mark(1);
        check(Miss(hero, tick, main, 0, 65536) && Accept(1, JadeImpact.Crack, 1),
            "The second hit uses a short extra-heavy tail, without repeating the first");
        tick += 10; Mark(1);
        check(Accept(2, JadeImpact.Strong, 2), "The last hit uses a different extra-heavy variant with a full release");
        main++; req++; tick++; Mark(2);
        check(Accept(0, JadeImpact.Strong, 0) && Miss(hero, tick, main, 2, 5),
            "Horizontal swing has a confirmed staff accent and no kick");
        main++; req++; tick++; Mark(3);
        check(Accept(0, JadeImpact.Strong, 1) && Accept(1, JadeImpact.Boot, 0) && Accept(2, JadeImpact.Finish, 1),
            "Low sweep and both vault kicks resolve to separate sounds");
        main++; req++; tick++; Mark(1);
        check(Accept(0, JadeImpact.Guard, 1, true, 0) && Miss(hero, tick, main, 0, 65536) &&
            Accept(1, JadeImpact.Crack, 2) && Accept(2, JadeImpact.Strong, 0),
            "Block is separate from damage and variant rotation advances across executions");
        main++; req++; tick++; Mark(3);
        check(!ledger.TryConfirm(hero, tick, main, 1, true, 0, out _) && Accept(1, JadeImpact.Boot, 1),
            "A blocked foot stays native and cannot consume a later unblocked hit");
        int priorTick = tick, priorMain = main, priorReq = req;
        main++; req++; tick += 3; Mark(1);
        check(ledger.TryConfirm(hero, priorTick, priorMain, 2, false, 65536, out var late) &&
            late.Request == priorReq && late.Sound == JadeImpact.Finish,
            "The view can consume a confirmed event after the next action has begun");
        ledger.Clear();
        check(Miss(hero, tick, main, 0, 90), "World reset discards unconsumed damage IDs");
        ledger.Record(hero, tick, main, req, specs[0].ActionGuid);
        check(Miss(hero, tick, main, 0, 90), "Non-Studio opener cannot emit an impact");
        tick++; main++; req++; Mark(1);
        int older = tick;
        for (int i = 1; i < 80; ++i) { tick++; Mark(1); }
        check(Miss(hero, older, main, 0, 1) && Accept(1, JadeImpact.Crack, 1),
            "Old events expire and a missed first jab cannot renumber the second");
        bool rotating = true;
        for (int i = 0; i < 20; ++i)
        {
            req++; main++; tick++; Mark(1);
            rotating &= Accept(2, JadeImpact.Strong, i % 3);
        }
        check(rotating, "The trace log limit cannot silence later contacts");

        var empty = JadeStaffBank.Load(null);
        check(!empty.HasHits && empty.Motion(JadeTone.Jab3, 0).SequenceEqual(JadeStaffSound.Render(JadeTone.Jab3)) &&
            empty.Hit(JadeImpact.Strong, 1).Length == 0 && empty.Motion(JadeTone.Kick, 0).Length == 0,
            "Absent optional samples retain synthesized motion and native hit responses");
        var fmt = new byte[48];
        using (var w = new BinaryWriter(new MemoryStream(fmt)))
        {
            w.Write(0x46464952); w.Write(40); w.Write(0x45564157); w.Write(0x20746d66);
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(48000); w.Write(96000);
            w.Write((short)2); w.Write((short)16); w.Write(0x61746164); w.Write(4); w.Write((short)99); w.Write((short)-123);
        }
        check(JadeStaffBank.Decode(fmt).SequenceEqual(new short[] {99,-123}), "Read exact signed PCM without guessing the format");
        int[] fields = {0,4,8,12,16,20,22,24,28,32,34,36,40};
        check(fields.All(i => { var bad=(byte[])fmt.Clone(); bad[i]^=1; return JadeStaffBank.Decode(bad).Length==0; }) &&
              JadeStaffBank.Decode(fmt[..^1]).Length == 0 && JadeStaffBank.Decode(new byte[1000000]).Length == 0,
              "Invalid, truncated and oversized local samples are rejected");
        if (Environment.GetEnvironmentVariable("NRFW_TEST_JADE_STAFF_AUDIO") != "1") return;
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NRFW","JadeStaffAssets");
        var bank = JadeStaffBank.Load(dir);
        check(bank.Count == 36 && bank.HasHits && bank.Motion(JadeTone.LowSweep, 2).Length == 203 * 48,
            "All private motion, hit, guard and foot variants are readable");
        StaffMixTests.CheckLocal(bank, check);
        foreach (var s in Enum.GetValues<JadeImpact>().Where(k=>k != JadeImpact.None))
        {
            int variants = s is JadeImpact.Boot or JadeImpact.Finish ? 4 : 3;
            var buffers = Enumerable.Range(0, variants).Select(v=>bank.Hit(s,v)).ToArray();
            check(buffers.All(v=>v.Length is >= 2400 and <= 24000 && v[0] == 0 && v[^1] == 0 &&
                v.Max(x=>Math.Abs((int)x)) is > 5000 and < 29000) &&
                buffers.Select((v,i)=>buffers.Take(i).All(earlier=>!v.SequenceEqual(earlier))).All(unique=>unique) &&
                bank.Hit(s, variants) == buffers[0], $"Playable bounded local {s} variants and rotation");
        }
        check(bank.Hit(JadeImpact.Heavy,0).Length < bank.Hit(JadeImpact.Crack,1).Length &&
            bank.Hit(JadeImpact.Crack,1).Length < bank.Hit(JadeImpact.Strong,2).Length,
            "Three contacts leave progressively more space for decay");
    }

    private static unsafe void CheckRegistration(Action<bool, string> check)
    {
        long handle = 9;
        int id = 235, stage = 4;
        const long image = 0x180000000;
        long register = image + 0x5fee080, invoker = image + 0x563260;
        check(JadeDamageRegistration.Supports(0x060080a8, 0x18, register, invoker) &&
              !JadeDamageRegistration.Supports(0x060080a9, 0x18, register, invoker) &&
              !JadeDamageRegistration.Supports(0x060080a8, 0x0f, register, invoker) &&
              !JadeDamageRegistration.Supports(0x060080a8, 0x18, register, invoker + 8) &&
              !JadeDamageRegistration.Supports(0x060080a8, 0x18, 0, 0),
            "Only the audited native Register and direct-slot invoker pair can subscribe");
        nint method = 0x7310;
        var registration = new JadeDamageRegistration(0x6820, method);
        Span<nint> args = stackalloc nint[5];
        registration.Pack(args, (nint)(&handle), (nint)(&id), (nint)(&stage));
        check(args[0] == (nint)(&handle) && args[1] == (nint)(&id) && args[2] == registration.Listener &&
              args[3] == method && args[3] != (nint)(&method) && args[4] == (nint)(&stage),
            "Only value arguments use stack slots, the registered MethodInfo must outlive the call");
        check(registration.Matches(args[2], args[3], 235, 4) &&
              !registration.Matches(args[2], (nint)(&method), 235, 4) &&
              !registration.Matches(0, method, 235, 4) && !registration.Matches(args[2], method, 236, 4) &&
              !registration.Matches(args[2], method, 235, 1) && !default(JadeDamageRegistration).Matches(0, 0, 235, 4),
            "Reject stale handler addresses, foreign receivers and unexpected events or delivery stages");
    }
}
