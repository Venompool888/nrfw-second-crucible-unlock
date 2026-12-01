using System;
using System.Collections.Generic;
using Necromancy;

internal static class MaterialBaselineTests
{
    internal static void Run(Action<bool, string> check)
    {
        var values = new Dictionary<(int Material, int Property), string>
        {
            [(101, 1)] = "silver", [(101, 2)] = "dark",
            [(102, 1)] = "gold", [(202, 1)] = "red"
        };
        var baselines = new LookMaterialBaselines<(int Material, int Property, string Original)>();
        void Paint(int slot, int material, int shader, int property, string color)
        {
            baselines.Capture(slot, property, new LookMaterialIdentity(material, shader),
                () => (material, property, values[(material, property)]));
            values[(material, property)] = color;
        }
        void Restore((int Material, int Property, string Original) original) =>
            values[(original.Material, original.Property)] = original.Original;

        Paint(0, 101, 1, 1, "ghost");
        Paint(0, 101, 1, 2, "ghost dark");
        Paint(1, 102, 1, 1, "ghost gold");
        // A second view inheriting the same renderer must keep the first clean snapshot.
        Paint(0, 101, 1, 1, "successor ghost");
        baselines.Rebase(new[] { new LookMaterialIdentity(101, 1), new LookMaterialIdentity(102, 1) }, Restore);
        check(values[(101, 1)] == "successor ghost", "same material handoff keeps its first baseline pending");

        baselines.Rebase(new[] { new LookMaterialIdentity(202, 1), new LookMaterialIdentity(102, 1) }, Restore);
        check(values[(101, 1)] == "silver" && values[(101, 2)] == "dark" && values[(102, 1)] == "ghost gold",
            "slot replacement restores only the departed material and its authored properties");
        Paint(0, 202, 1, 1, "new ghost");
        baselines.Release(Restore);
        check(values[(202, 1)] == "red" && values[(102, 1)] == "gold",
            "final departure restores each material generation's own original color");

        var shaderBaselines = new LookMaterialBaselines<string>();
        shaderBaselines.Capture(0, 1, new LookMaterialIdentity(301, 1), () => "first shader");
        string restored = null;
        shaderBaselines.Rebase(new[] { new LookMaterialIdentity(301, 2) }, value => restored = value);
        check(restored == "first shader", "shader replacement on the same material retires its prior baseline");
        shaderBaselines.Capture(0, 1, new LookMaterialIdentity(301, 2), () => "second shader");
        shaderBaselines.Release(value => restored = value);
        check(restored == "second shader", "new shader generation captures an independent baseline");

        check(LookMaterialRestorePolicy.ShouldRestore(true, "ghost", "ghost") &&
              !LookMaterialRestorePolicy.ShouldRestore(true, "new shader color", "ghost"),
            "restore leaves a new shader's externally assigned color intact");
        check(LookMaterialRestorePolicy.ShouldRestore(false, "unwritten", "ghost"),
            "an interrupted write can still release its captured baseline");

        var detached = new LookMaterialBaselines<string>();
        detached.Capture(0, 1, new LookMaterialIdentity(401, 1), () => "private material baseline");
        string recovered = null;
        detached.Release(value => recovered = value);
        check(recovered == "private material baseline", "a destroyed renderer does not discard its private material baseline");
    }
}
