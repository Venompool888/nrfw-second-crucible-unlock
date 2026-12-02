using System.Diagnostics;

var notices = new List<string>();
foreach (bool keyed in new[] { true, false })
{
    var budget = new CrucibleUnlock.DiagnosticBudget("fixture", notices.Add);
    int emitted = 0;
    for (int i = 0; i < 100000; i++)
    {
        string key = keyed ? i.ToString() : null;
        if (budget.Take(key)) emitted++;
        if (keyed && budget.Take(key)) throw new Exception("duplicate timeline emitted");
    }
    if (emitted != 6 || notices.Count != 1 || !notices[0].Contains("samples=6; limit=6")) throw new Exception("unbounded diagnostics");
    notices.Clear();
}
Console.WriteLine("Diagnostic budgets: 2 streams x 100000 events passed.");
var tests = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../.."));
var pluginProject = System.Xml.Linq.XDocument.Load(Path.Combine(tests,"..","src","CrucibleUnlock","CrucibleUnlock.csproj"));
if (pluginProject.Descendants("Version").Single().Value != "0.11.0-combo.20261203-1") throw new Exception("Wrong CrucibleUnlock version");
foreach (var suite in new[] { "AudioDiagnostics", "Views", "WeaponViews", "KeeperWeaponViews", "ReactionViews", "Runtime" })
{
    string name = "EnemyRestoration" + suite + "Tests";
    string dir = Path.Combine(tests, name);
    var exe = Path.Combine(dir, "bin", new DirectoryInfo(AppContext.BaseDirectory).Name, name + ".exe");
    using var child = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = false });
    child.WaitForExit();
    if (child.ExitCode != 0) return child.ExitCode;
}
return 0;
