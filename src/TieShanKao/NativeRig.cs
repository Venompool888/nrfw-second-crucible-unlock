using System;
using System.Collections.Generic;
using Il2CppMoon.Forsaken;
using UnityEngine;

namespace TieShanKao;

// Drive the hero's real native skeleton transforms inside MoonAnimator's
// evaluation window (after PlayableGraph.Evaluate, before RunPostprocessChain
// and MoonClothUpdate) so all stitched armor and cloth physics follow natively.
internal sealed class NativeRig : IDisposable
{
    private readonly HeroView hero;
    private readonly Transform root;
    private readonly Transform[] joints;
    private readonly List<Renderer> hidden = new();
    private readonly HashSet<IntPtr> itemRenderers = new();
    private readonly bool hideItems;
    private readonly Action<string> log;
    private bool disposed;

    internal int AppliedFrames { get; private set; }
    internal int LastAppliedFrame { get; private set; } = -1;
    internal int HiddenCount => hidden.Count;
    internal int RestoredCount { get; private set; }

    internal NativeRig(HeroView hero, Transform root, Transform[] joints, bool hideItems, Action<string> log)
    {
        this.hero = hero;
        this.root = root;
        this.joints = joints;
        this.hideItems = hideItems;
        this.log = log;
        try
        {
            CollectItems();
            log($"Native rig attached: root={root.name}, {joints.Length} joints, {hidden.Count} hidden held renderers.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void CollectItems()
    {
        Hand(hero.LeftHandItemView);
        Hand(hero.RightHandItemView);

        void Hand(HeroItemView? item)
        {
            if (item == null) return;
            foreach (var r in item.GetComponentsInChildren<Renderer>(true)) Include(r);
            var held = item.TryCast<HeroWeaponView>();
            if (held == null) return;
            // Single handed and add-on views can omit one of the two links.
            try { Include(held.LeftWeaponRenderer); } catch (Exception e) { log("Left item: " + e.Message); }
            try { Include(held.RightWeaponRenderer); } catch (Exception e) { log("Right item: " + e.Message); }
        }

        void Include(Renderer? r)
        {
            // Renderer.forceRenderingOff is stripped. Own only the renderers
            // that we actually disable, so pre-hidden parts stay hidden.
            if (r == null || !itemRenderers.Add(r.Pointer) || !hideItems || !r.enabled) return;
            hidden.Add(r);
            r.enabled = false;
        }
    }

    private void EnforceHiddenItems()
    {
        foreach (var r in hidden)
            if (r != null && r.enabled) r.enabled = false;
    }

    internal bool Apply(int frame, float delta, float weight, System.Numerics.Vector3 hip, System.Numerics.Quaternion[] pose)
    {
        if (disposed) return false;
        if (frame == LastAppliedFrame) return false;
        LastAppliedFrame = frame;
        EnforceHiddenItems();
        if (delta <= 0f && AppliedFrames > 0) return false;

        joints[0].localPosition = Vector3.Lerp(joints[0].localPosition, new Vector3(hip.X, hip.Y, hip.Z), weight);
        for (int i = 0; i < joints.Length; i++)
        {
            var q = pose[i];
            var target = new Quaternion(q.X, q.Y, q.Z, q.W);
            joints[i].localRotation = weight >= 1f ? target : Quaternion.Slerp(joints[i].localRotation, target, weight);
        }
        AppliedFrames++;
        return true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var r in hidden)
        {
            try
            {
                if (r != null && !r.enabled)
                {
                    r.enabled = true;
                    RestoredCount++;
                }
            }
            catch (Exception e)
            {
                log("Restore held item: " + e.Message);
            }
        }
    }
}
