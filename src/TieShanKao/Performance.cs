#nullable enable
using System;
using System.Collections.Generic;
using Il2CppMoon.Forsaken;
using UnityEngine;
using Obj = UnityEngine.Object;
using NQ = System.Numerics.Quaternion;
using Math = System.Math;
using NV = System.Numerics.Vector3;

namespace TieShanKao;

// Only the local player's visible skin is animated.
internal sealed class Performance : IDisposable
{
    private readonly HeroView hero;
    private readonly ulong entity;
    private readonly IntPtr avatar, startAction, startBase;
    private readonly IntPtr leftItem, rightItem;
    private readonly Vector3 startPosition;
    private readonly Motion motion;
    private readonly Transform[] joints;
    private readonly Transform root;
    private readonly NQ[] pose;
    private readonly DisplayRig rig;
    private float clock;
    private GameObject? ball;
    private Material? material;
    private readonly Texture2D texture;

    internal static bool IsLocal(HeroView h) => h != null && h.gameObject.activeInHierarchy &&
        h.IsBoundToEntity && h.IsLocalPlayer && h.AvatarView != null && h.AvatarView.gameObject.activeInHierarchy;

    internal Performance(HeroView target, Motion dance, Texture2D leather, bool hideItems, Action<string> log)
    {
        if (!IsLocal(target) || target.IsDead || target.IsInteracting || target.IsUsedOnCinematic)
            throw new InvalidOperationException("Stand idle in the world before starting a gesture.");
        hero = target;
        entity = hero.EntityRef.Raw;
        var view = hero.AvatarView;
        avatar = view.Pointer;
        leftItem = hero.LeftHandItemView?.Pointer ?? IntPtr.Zero;
        rightItem = hero.RightHandItemView?.Pointer ?? IntPtr.Zero;
        startAction = hero.CurrentActionLayerActionView?.Pointer ?? IntPtr.Zero;
        startBase = hero.CurrentBaseActionLayerActionView?.Pointer ?? IntPtr.Zero;
        startPosition = hero.transform.position;
        motion = dance;
        texture = leather;
        int n = motion.Bones.Length;
        pose = new NQ[n];
        joints = new Transform[n];

        // Resolve without changing or parenting anything into the rig.
        var tree = view.SkeletonGroup;
        if (tree == null) tree = view.transform;
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (var node in tree.GetComponentsInChildren<Transform>(true))
            if (node != null) nodes.TryAdd(node.name,node);
        for (int i=0; i<n; i++)
        {
            string key = motion.Bones[i];
            if (!nodes.TryGetValue(key, out var joint)) joint = view.GetBoneByName(key);
            if (joint == null) throw new InvalidOperationException("Missing player bone " + key);
            joints[i] = joint;
        }
        root = joints[0].parent;
        if (root == null || root.name != "root_JNT")
            throw new InvalidOperationException("Unexpected pelvis parent. Pose skipped.");
        for (int i=1; i<n; i++)
            if (!joints[i].IsChildOf(root)) throw new InvalidOperationException("Mixed rig: "+motion.Bones[i]);
        rig = new DisplayRig(hero,root,joints,hideItems,log);
    }

    internal string? Interrupted()
    {
        if (!IsLocal(hero) || hero.EntityRef.Raw != entity || hero.AvatarView.Pointer != avatar || root == null)
            return "player changed";
        if (hero.IsDead || hero.IsInteracting || hero.IsUsedOnCinematic) return "player state";
        if ((hero.LeftHandItemView?.Pointer ?? IntPtr.Zero) != leftItem ||
            (hero.RightHandItemView?.Pointer ?? IntPtr.Zero) != rightItem) return "equipment changed";
        if ((hero.transform.position - startPosition).sqrMagnitude > .0144f) return "moving";
        var action = hero.CurrentActionLayerActionView;
        var baseAction = hero.CurrentBaseActionLayerActionView;
        if ((action != null && action.Pointer != startAction) || (baseAction != null && baseAction.Pointer != startBase))
            return "new action";
        return null;
    }

    private static Vector3 ToUnity(NV v) => new(v.X,v.Y,v.Z);
    private static Quaternion ToUnity(NQ q) => new(q.X,q.Y,q.Z,q.W);

    internal bool Draw(float delta)
    {
        if (clock >= motion.Duration) return false;
        var visible = motion.Sample(clock,pose,out var hip,out var center,out var spin);
        float weight = Mathf.SmoothStep(0,1,Math.Min(clock/.10f,(motion.Duration-clock)/.16f));
        rig.Apply(clock,weight,hip,pose);
        if (visible)
        {
            if (ball == null) CreateBall();
            var t = ball!.transform;
            t.SetPositionAndRotation(root.TransformPoint(ToUnity(center)),root.rotation*ToUnity(spin));
            t.localScale = Vector3.one*(2*motion.Radius*Math.Abs(root.lossyScale.y));
        }
        else if (ball != null) ReleaseBall();
        clock += delta;
        return true;
    }

    private void CreateBall()
    {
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
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap",texture);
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
        try { rig.Dispose(); }
        finally { ReleaseBall(); }
    }
}
