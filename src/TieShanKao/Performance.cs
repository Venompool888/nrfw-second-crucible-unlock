#nullable enable
using System;
using System.Collections.Generic;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using UnityEngine;
using Obj = UnityEngine.Object;
using NQ = System.Numerics.Quaternion;
using Math = System.Math;
using NV = System.Numerics.Vector3;

namespace TieShanKao;

// Only the local player's visible rig is animated, inside MoonAnimator's
// native evaluation pass so clothing, postprocesses, and skinning follow.
internal sealed class Performance : IDisposable
{
    private readonly HeroView hero;
    private readonly ulong entity;
    private readonly IntPtr avatar, animatorPointer, startAction, startBase;
    private readonly IntPtr leftItem, rightItem;
    private readonly Vector3 startPosition;
    private readonly Motion motion;
    private readonly Transform[] joints;
    private readonly Transform root;
    private readonly NQ[] pose;
    private readonly NativeRig rig;
    private readonly Texture2D texture;
    private readonly SoundBank? soundBank;
    private readonly float audioVolume;
    private readonly Action<string> log;
    private readonly float startedAtRealtime;
    private readonly int startFrame;
    private float clock;
    private float nextCheck = 0.35f;
    private int reports;
    private string? hookSource;
    private CueMixer? mixer;
    private WinMmAudioOut? audioOut;
    private bool audioStarted, audioStopped;
    private GameObject? ball;
    private Material? material;
    private bool disposed;

    internal IntPtr AnimatorPointer => animatorPointer;
    internal string? PendingStopReason { get; private set; }

    private static IntPtr NativePtr(Obj? o) => o != null ? o.Pointer : IntPtr.Zero;

    internal static bool IsLocal(HeroView h) => h != null && h.gameObject.activeInHierarchy &&
        h.IsBoundToEntity && h.IsLocalPlayer && h.AvatarView != null && h.AvatarView.gameObject.activeInHierarchy;

    internal Performance(HeroView target, Motion dance, Texture2D leather, bool hideItems, SoundBank? soundBank, float audioVolume, Action<string> log)
    {
        if (!IsLocal(target) || target.IsDead || target.IsInteracting || target.IsUsedOnCinematic)
            throw new InvalidOperationException("Stand idle in the world before starting a gesture.");
        hero = target;
        this.soundBank = soundBank;
        this.audioVolume = audioVolume;
        this.log = log;
        entity = hero.EntityRef.Raw;
        var view = hero.AvatarView;
        avatar = view.Pointer;
        var animator = hero.Animator != null ? hero.Animator : view.Animator;
        if (animator == null || !animator.IsValid)
            throw new InvalidOperationException("Hero MoonAnimator unavailable.");
        animatorPointer = animator.Pointer;

        leftItem = NativePtr(hero.LeftHandItemView);
        rightItem = NativePtr(hero.RightHandItemView);
        startAction = NativePtr(hero.CurrentActionLayerActionView);
        startBase = NativePtr(hero.CurrentBaseActionLayerActionView);
        startPosition = hero.transform.position;
        motion = dance;
        texture = leather;
        int n = motion.Bones.Length;
        pose = new NQ[n];
        joints = new Transform[n];

        var tree = view.SkeletonGroup;
        if (tree == null) tree = view.transform;
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (var node in tree.GetComponentsInChildren<Transform>(true))
            if (node != null) nodes.TryAdd(node.name, node);
        for (int i = 0; i < n; i++)
        {
            string key = motion.Bones[i];
            if (!nodes.TryGetValue(key, out var joint)) joint = view.GetBoneByName(key);
            if (joint == null) throw new InvalidOperationException("Missing player bone " + key);
            joints[i] = joint;
        }
        root = joints[0].parent;
        if (root == null || root.name != "root_JNT")
            throw new InvalidOperationException("Unexpected pelvis parent. Pose skipped.");
        for (int i = 1; i < n; i++)
            if (!joints[i].IsChildOf(root)) throw new InvalidOperationException("Mixed rig: " + motion.Bones[i]);

        rig = new NativeRig(hero, root, joints, hideItems, log);
        startedAtRealtime = Time.realtimeSinceStartup;
        startFrame = Time.frameCount;
        LogDiagnostics(animator, view);
    }

    private void LogDiagnostics(MoonAnimator animator, CharacterViewAvatar view)
    {
        try
        {
            var chainNames = new List<string>();
            var chain = animator.PostprocessChain;
            int chainCount = chain?.Length ?? 0;
            if (chain != null)
            {
                int cap = Math.Min(chain.Length, 8);
                for (int i = 0; i < cap; i++)
                {
                    var pp = chain[i];
                    if (pp != null) chainNames.Add(pp.GetIl2CppType()?.Name ?? pp.GetType().Name);
                }
            }
            int meshClothCount = hero.GetComponentsInChildren<MoonMeshCloth>(true)?.Length ?? 0;
            int clothCompCount = hero.GetComponentsInChildren<MoonClothComponent>(true)?.Length ?? 0;
            var costume = view.GetComponent<HumanoidCostumeConsumer>();
            int attachableCount = costume != null && costume.AttachableRigItemsInstances != null ? costume.AttachableRigItemsInstances.Count : 0;
            string chainSummary = chainNames.Count > 0 ? $" [{string.Join(", ", chainNames)}]" : "";
            log($"Native pipeline: animator={animator.name}, postprocesses={chainCount}{chainSummary}, meshCloth={meshClothCount}, clothComp={clothCompCount}, attachables={attachableCount}.");
        }
        catch (Exception e)
        {
            log("Native diagnostics skipped: " + e.Message);
        }
    }

    internal string? Interrupted()
    {
        if (!IsLocal(hero) || hero.EntityRef.Raw != entity || hero.AvatarView.Pointer != avatar || root == null)
            return "player changed";
        if (hero.IsDead || hero.IsInteracting || hero.IsUsedOnCinematic) return "player state";
        if (NativePtr(hero.LeftHandItemView) != leftItem ||
            NativePtr(hero.RightHandItemView) != rightItem) return "equipment changed";
        if ((hero.transform.position - startPosition).sqrMagnitude > .0144f) return "moving";
        var action = hero.CurrentActionLayerActionView;
        var baseAction = hero.CurrentBaseActionLayerActionView;
        if ((action != null && action.Pointer != startAction) || (baseAction != null && baseAction.Pointer != startBase))
            return "new action";
        return null;
    }

    internal bool AppliedThisFrame(int frame) => rig.LastAppliedFrame == frame;

    internal bool CheckHookStalled(float currentRealtime) =>
        rig.AppliedFrames == 0 &&
        Time.frameCount - startFrame >= 10 &&
        currentRealtime - startedAtRealtime >= 0.5f &&
        Time.timeScale > 0f;

    private static Vector3 ToUnity(NV v) => new(v.X, v.Y, v.Z);
    private static Quaternion ToUnity(NQ q) => new(q.X, q.Y, q.Z, q.W);

    private void StartAudioIfNeeded()
    {
        if (audioStarted || audioStopped || soundBank == null || audioVolume <= 0f) return;
        audioStarted = true;
        try
        {
            mixer = new CueMixer(soundBank);
            mixer.Start(audioVolume);
            audioOut = new WinMmAudioOut(mixer, log);
            if (!audioOut.Start())
            {
                audioOut.Dispose();
                audioOut = null;
                mixer.Stop();
                mixer = null;
            }
        }
        catch (Exception e)
        {
            log("Audio startup skipped: " + e.Message);
            StopAudioImmediate();
        }
    }

    private void StopAudioImmediate()
    {
        if (audioStopped) return;
        audioStopped = true;
        try { audioOut?.Dispose(); } catch { }
        try { mixer?.Stop(); } catch { }
        audioOut = null;
    }

    internal void SyncPause(bool isPaused)
    {
        if (disposed || audioStopped) return;
        mixer?.SetPaused(isPaused);
        audioOut?.SetPaused(isPaused);
    }

    internal void OnAnimatorEvaluated(float delta, bool viaPrimary)
    {
        if (disposed || PendingStopReason != null) return;
        var cause = Interrupted();
        if (cause != null)
        {
            StopAudioImmediate();
            PendingStopReason = cause;
            return;
        }
        if (clock >= motion.Duration)
        {
            StopAudioImmediate();
            PendingStopReason = "complete";
            return;
        }
        if (hookSource == null)
        {
            hookSource = viaPrimary ? "OnAfterPlayableGraphEvaluated" : "UpdateAnimations.Tick-fallback";
            log("Native animator hook active: " + hookSource);
        }
        var visible = motion.Sample(clock, pose, out var hip, out var center, out var spin);
        float weight = Mathf.SmoothStep(0f, 1f, Math.Min(clock / 0.12f, (motion.Duration - clock) / 0.18f));
        bool advanced = rig.Apply(Time.frameCount, delta, weight, hip, pose);
        if (visible)
        {
            if (ball == null) CreateBall();
            var t = ball!.transform;
            t.SetPositionAndRotation(root.TransformPoint(ToUnity(center)), root.rotation * ToUnity(spin));
            t.localScale = Vector3.one * (2 * motion.Radius * Math.Abs(root.lossyScale.y));
        }
        else if (ball != null)
        {
            ReleaseBall();
        }
        if (!advanced || delta <= 0f)
        {
            if (delta <= 0f)
            {
                mixer?.SetPaused(true);
                audioOut?.SetPaused(true);
            }
            return;
        }

        StartAudioIfNeeded();
        mixer?.SetPaused(false);
        audioOut?.SetPaused(false);
        float prevClock = clock;
        clock += delta;
        mixer?.AdvanceTo(prevClock, clock);

        if (clock < nextCheck) return;
        nextCheck = clock + 0.4f;
        if (reports == 0 || (reports == 1 && clock >= 5f) || (reports == 2 && clock >= 10f))
        {
            reports++;
            float wall = Time.realtimeSinceStartup - startedAtRealtime;
            log($"Pose {clock:F2}s (wall {wall:F2}s): hook={hookSource}, pelvis Y={hip.Y:F3}, frames={rig.AppliedFrames}, hidden={rig.HiddenCount}, audioCues={mixer?.TriggeredCount ?? 0}.");
        }
    }

    private void CreateBall()
    {
        if (material != null) { Obj.Destroy(material); material = null; }
        // Use the engine's sphere UVs and a private material. The sphere never
        // participates in gameplay, shadows from its mesh are purely visual.
        ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ball.name = "TieShanKao.Basketball";
        var collider = ball.GetComponent<Collider>();
        if (collider != null) { collider.enabled = false; Obj.Destroy(collider); }
        ball.layer = hero.AvatarView.gameObject.layer;
        var renderer = ball.GetComponent<Renderer>();
        var shader = Shader.Find("Unlit/Texture") ?? Shader.Find("Universal Render Pipeline/Unlit") ??
                     Shader.Find("Sprites/Default");
        if (shader != null)
        {
            material = new Material(shader);
            renderer.sharedMaterial = material;
        }
        else material = renderer.material;
        if (material != null)
        {
            material.mainTexture = texture;
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_Color")) material.color = Color.white;
        }
    }

    private void ReleaseBall()
    {
        if (ball != null) { ball.SetActive(false); Obj.Destroy(ball); }
        if (material != null) Obj.Destroy(material);
        ball = null;
        material = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        StopAudioImmediate();
        try { rig.Dispose(); }
        finally
        {
            ReleaseBall();
            float wall = Time.realtimeSinceStartup - startedAtRealtime;
            log($"Cleaned up: clock={clock:F2}s, wall={wall:F2}s, frames={rig.AppliedFrames}, hook={hookSource ?? "none"}, restored={rig.RestoredCount}/{rig.HiddenCount} held renderers, audioCues={mixer?.TriggeredCount ?? 0}.");
        }
    }
}
