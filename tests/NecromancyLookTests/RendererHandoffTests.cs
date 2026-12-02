using System;

internal static class RendererHandoffTests
{
    internal static void Run(Action<bool, string> check)
    {
        const int equipment = 20, oldBody = 21;
        var oldView = new object();
        var newView = new object();
        var owners = new Necromancy.RendererLookOwnership<object, (int Renderer, string Color)>();
        var colors = new System.Collections.Generic.Dictionary<int, string> { [equipment] = "silver", [oldBody] = "gray" };
        void Paint(int id, object view, string color)
        {
            owners.Claim(id, view, () => (id, colors[id]));
            colors[id] = color;
        }
        void Restore((int Renderer, string Color) original) => colors[original.Renderer] = original.Color;

        Paint(oldBody, oldView, "old tint");
        Paint(equipment, oldView, "old tint");
        Paint(equipment, newView, "new tint");
        // The old view still has both renderers in its native cache when OnDisable arrives.
        foreach (var id in new[] { oldBody, equipment })
            if (owners.MayRemoveNative(id, oldView)) colors[id] = "native cleared";
        owners.Release(oldView, _ => true, Restore);
        check(colors[equipment] == "new tint" && colors[oldBody] == "gray",
            "late native and managed cleanup restore only the old body's renderer");
        check(!owners.MayRemoveNative(equipment, null), "late native cleanup stays fenced after old state was removed");
        Paint(equipment, newView, "new tint");
        owners.Release(newView, _ => true, Restore);
        check(colors[equipment] == "silver" && owners.OwnerOf(equipment) == null,
            "final departure after handoff and refresh restores the first uncolored baseline");

        Paint(equipment, oldView, "old tint");
        Paint(equipment, newView, "new tint");
        owners.Release(oldView, _ => true, Restore);
        if (owners.MayRemoveNative(equipment, null)) colors[equipment] = "native cleared";
        check(colors[equipment] == "new tint", "managed retirement before native OnDisable also preserves the new tint");
        try { owners.Release(newView, _ => true, _ => throw new InvalidOperationException()); }
        catch (InvalidOperationException) { }
        owners.Release(newView, _ => true, Restore);
        check(colors[equipment] == "silver", "a failed restore can retry the original pre-handoff baseline");
    }
}
