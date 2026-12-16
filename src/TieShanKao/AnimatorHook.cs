#nullable enable
using System;
using System.Reflection;
using HarmonyLib;
using Il2CppMoon;
using Il2CppMoon.AnimationControl;
using Il2CppMoon.TheLoop;
using UnityEngine;

namespace TieShanKao;

// Hooks MoonAnimator.OnAfterPlayableGraphEvaluated (primary) with an
// UpdateAnimations.Tick postfix fallback in case IL2CPP inlines the call.
// Both run after PlayableGraph evaluation and before RunPostprocessChain,
// MoonClothUpdate, and SkinnedMeshRenderer skinning.
internal sealed class AnimatorHook
{
    private readonly HarmonyLib.Harmony patches = new("rin2.tieshankao.nativeanimator");
    private static Performance? active;
    private static Action<Exception>? onError;

    internal bool Installed { get; private set; }

    internal void Install(Action<Exception> errorHandler)
    {
        if (Installed) return;
        onError = errorHandler;
        try
        {
            var afterEval = typeof(MoonAnimator).GetMethod(
                nameof(MoonAnimator.OnAfterPlayableGraphEvaluated),
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                new[] { typeof(float) },
                null) ?? throw new MissingMethodException(nameof(MoonAnimator), nameof(MoonAnimator.OnAfterPlayableGraphEvaluated));

            var tick = typeof(UpdateAnimations).GetMethod(
                nameof(UpdateAnimations.Tick),
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(ViewFrame) },
                null) ?? throw new MissingMethodException(nameof(UpdateAnimations), nameof(UpdateAnimations.Tick));

            patches.Patch(afterEval, prefix: new HarmonyMethod(typeof(AnimatorHook), nameof(OnAfterEvaluatedPrefix)));
            patches.Patch(tick, postfix: new HarmonyMethod(typeof(AnimatorHook), nameof(OnUpdateAnimationsPostfix)));
            Installed = true;
        }
        catch
        {
            Installed = false;
            onError = null;
            try { patches.UnpatchSelf(); } catch { }
            throw;
        }
    }

    internal void Attach(Performance perf)
    {
        active = perf;
    }

    internal void Detach(Performance perf)
    {
        if (ReferenceEquals(active, perf))
            active = null;
    }

    internal void Shutdown()
    {
        active = null;
        onError = null;
        Installed = false;
        try { patches.UnpatchSelf(); } catch { }
    }

    private static void OnAfterEvaluatedPrefix(MoonAnimator __instance, float __0)
    {
        var perf = active;
        if (perf == null) return;
        try
        {
            if (ReferenceEquals(__instance, null) || __instance.Pointer != perf.AnimatorPointer) return;
            perf.OnAnimatorEvaluated(__0, viaPrimary: true);
        }
        catch (Exception e)
        {
            onError?.Invoke(e);
        }
    }

    private static void OnUpdateAnimationsPostfix()
    {
        var perf = active;
        if (perf == null) return;
        try
        {
            int frame = Time.frameCount;
            if (!perf.AppliedThisFrame(frame))
                perf.OnAnimatorEvaluated(Time.deltaTime, viaPrimary: false);
        }
        catch (Exception e)
        {
            onError?.Invoke(e);
        }
    }
}
