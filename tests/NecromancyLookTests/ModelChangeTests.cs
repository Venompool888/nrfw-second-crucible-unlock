using System;
using Necromancy;

internal static class ModelChangeTests
{
    internal static void Run(Action<bool, string> check)
    {
        CheckExecutableRepair(check);
        static MinionLookRendererModel Model(long renderer, params long[] materials) =>
            new(renderer, Array.ConvertAll(materials, material => new MinionLookMaterialModel(material, 0)));
        static MinionLookRendererModel ShaderModel(long renderer, long material, long shader) =>
            new(renderer, new[] { new MinionLookMaterialModel(material, shader) });
        var tracker = new MinionLookModelTracker();
        var original = new[] { Model(11, 101), Model(12, 102, 103) };
        check(tracker.NeedsApply(original), "first live model needs tint even with timed refresh disabled");
        tracker.Accept(original);
        check(!tracker.NeedsApply(original), "unchanged model does not rewrite its tint");
        check(!tracker.NeedsApply(new[] { Model(12, 102, 103), Model(11, 101) }),
            "hierarchy enumeration order alone does not rewrite tint");

        var replacement = new[] { Model(21, 201), Model(22, 202, 203) };
        check(tracker.NeedsApply(replacement), "same-count renderer replacement needs tint");
        check(tracker.NeedsApply(replacement), "failed tint leaves model replacement pending for retry");
        tracker.Accept(replacement);
        check(!tracker.NeedsApply(replacement), "successful model replacement is accepted only once");
        check(tracker.NeedsApply(new[] { Model(21, 201), Model(22, 202, 204) }),
            "material replacement on retained renderer needs tint");
        check(tracker.NeedsApply(new[] { Model(21, 201), Model(22, 203, 202) }),
            "material slot order change needs tint");
        check(tracker.NeedsApply(new[] { Model(21, 201), Model(22, 202) }),
            "material slot removal needs cleanup");
        check(tracker.NeedsApply(new[] { Model(21, 201) }), "renderer removal needs cleanup");
        tracker.Accept(Array.Empty<MinionLookRendererModel>());
        check(!tracker.NeedsApply(Array.Empty<MinionLookRendererModel>()), "empty model settles without repeated writes");
        check(tracker.NeedsApply(original), "renderers returning after removal need tint");

        var unloaded = new[] { Model(31) };
        tracker.Accept(unloaded);
        check(tracker.NeedsApply(new[] { Model(31, 301) }), "late-loaded material is retried on the same renderer");
        MinionLookMaterialModel[] mutableMaterials = { new(401, 0) };
        tracker.Accept(new[] { new MinionLookRendererModel(41, mutableMaterials) });
        mutableMaterials[0] = new(402, 0);
        check(tracker.NeedsApply(new[] { Model(41, 402) }), "accepted material snapshot is independent of source mutation");
        tracker.Accept(new[] { ShaderModel(51, 501, 0) });
        check(tracker.NeedsApply(new[] { ShaderModel(51, 501, 601) }),
            "late-loaded shader on the same material needs tint");
        tracker.Accept(new[] { ShaderModel(51, 501, 601) });
        check(!tracker.NeedsApply(new[] { ShaderModel(51, 501, 601) }),
            "unchanged material and shader settle without repeated writes");
        check(tracker.NeedsApply(new[] { ShaderModel(51, 501, 602) }),
            "shader replacement on the same material needs tint");
    }

    private sealed class TestRenderer
    {
        internal TestRenderer(long id, string color) { Id = id; Color = color; }
        internal long Id;
        internal string Color;
    }

    private sealed class TestView
    {
        internal TestView(TestRenderer renderer) { Renderer = renderer; }
        internal TestRenderer Renderer;
    }

    private static void CheckExecutableRepair(Action<bool, string> check)
    {
        var config = MinionLookPolicy.Parse("refresh_seconds=0").Config;
        var tracker = new MinionLookModelTracker();
        var view = new TestView(new TestRenderer(701, "ghost"));
        int writes = 0;
        bool failNext = false;
        MinionLookRendererModel[] Snapshot() => view.Renderer == null ? Array.Empty<MinionLookRendererModel>() :
            new[] { new MinionLookRendererModel(view.Renderer.Id, Array.Empty<MinionLookMaterialModel>()) };
        bool Tick(bool refreshDue = false) => tracker.ApplyIfNeeded(Snapshot(), refreshDue ||
            MinionLookModelTracker.RefreshDue(config.RefreshSeconds, 50000, 1000), () =>
            {
                ++writes;
                if (failNext) { failNext = false; return false; }
                if (view.Renderer != null) view.Renderer.Color = "ghost";
                return true;
            });

        tracker.Accept(Snapshot()); // the initial stock application already colored renderer R1
        Tick();
        check(writes == 0, "refresh_seconds=0 leaves an unchanged live view untouched");
        view.Renderer = new TestRenderer(702, "original"); // same view, same renderer count, R1 -> R2
        Tick();
        check(view.Renderer.Color == "ghost" && writes == 1,
            "refresh_seconds=0 same-view renderer replacement actually writes the target color");
        Tick();
        check(writes == 1, "repeated unchanged model ticks perform no further color writes");
        view.Renderer = new TestRenderer(703, "original");
        failNext = true;
        Tick();
        check(view.Renderer.Color == "original" && writes == 2 && tracker.NeedsApply(Snapshot()),
            "failed color callback leaves replacement pending and does not accept its model");
        Tick();
        check(view.Renderer.Color == "ghost" && writes == 3 && !tracker.NeedsApply(Snapshot()),
            "next tick retries the failed replacement and accepts only after the color write succeeds");
        Tick();
        check(writes == 3, "successful retry stops later model-only writes");
        Tick(refreshDue: true);
        check(writes == 4, "a due periodic refresh still writes an unchanged living model");
        view.Renderer = null;
        Tick();
        int afterRemoval = writes;
        Tick();
        check(writes == afterRemoval && !tracker.NeedsApply(Snapshot()),
            "empty model cleanup settles after one successful callback");
        view.Renderer = new TestRenderer(704, "original");
        Tick();
        check(view.Renderer.Color == "ghost", "model returning to the same view after an empty scan receives color");
        check(!MinionLookModelTracker.RefreshDue(0, 50000, 1000) &&
              !MinionLookModelTracker.RefreshDue(5, 900, 1000) &&
              MinionLookModelTracker.RefreshDue(5, 1000, 1000),
            "refresh interval zero disables only the timer and positive intervals retain their due boundary");
    }
}
