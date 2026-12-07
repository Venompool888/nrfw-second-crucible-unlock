using System;
using Necromancy;

int passed = 0;
void Check(bool ok) { if (!ok) throw new Exception("case " + (passed + 1)); ++passed; }
Check(RuntimePolicy.Distribute(true, true));
Check(!RuntimePolicy.Distribute(false, true));
Check(!RuntimePolicy.Distribute(true, false));
var faults = new RuntimeFaults();
for (int i = 0; i < 5; i++) Check(!faults.Off("a") && faults.Fail("a") == (i == 0 || i == 4));
Check(faults.Off("a") && !faults.Off("b"));
faults.Clear(); Check(!faults.Off("a"));
NecromancyMod.Simulate((ok, name) => { if (!ok) throw new Exception(name); ++passed; });
NecromancyMod.ResourceChecks((ok, name) => { if (!ok) throw new Exception(name); ++passed; });
Console.WriteLine($"PASS {passed} policy and lifetime checks");
