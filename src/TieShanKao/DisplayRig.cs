#nullable enable
using System;
using System.Collections.Generic;
using Il2CppMoon.Forsaken;
using UnityEngine;
using Obj = UnityEngine.Object;
using BoneArray = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.Transform>;

namespace TieShanKao;

// The native animator owns the transforms below root_JNT. Drive the actual
// skin matrices from a separate transform hierarchy, outside the animator.
// No mesh, material, animator, collider or other component is duplicated.
internal sealed class DisplayRig : IDisposable
{
    private readonly Transform anchor;
    private readonly GameObject pivot;
    private readonly Dictionary<IntPtr,Transform> copies = new();
    private readonly List<Skin> skins = new();
    private readonly HashSet<IntPtr> seen = new();
    private readonly Action<string> log;
    private readonly Transform[] source;
    private readonly Transform[] display;
    private readonly List<Renderer> hidden = new();
    private readonly HashSet<IntPtr> itemRenderers = new();
    private readonly bool hideItems;
    private readonly HeroView hero;
    private float nextCheck = .35f;
    private int reports;
    private bool disposed;

    internal DisplayRig(HeroView hero, Transform root, Transform[] joints, bool hideItems, Action<string> log)
    {
        this.hero = hero;
        this.hideItems = hideItems;
        this.log = log;
        source = joints;
        anchor = root;
        display = new Transform[joints.Length];
        pivot = new GameObject("TieShanKao.DisplayRig");
        try
        {
            pivot.hideFlags = HideFlags.HideAndDontSave;
            copies.Add(root.Pointer,pivot.transform);
            Align();
            for (int i=0; i<source.Length; i++) display[i] = Copy(source[i]);
            CollectItems();
            Collect(hero.AvatarView.transform);
            Collect(hero.transform);
            var models = hero.AvatarView.ModelGroup;
            if (models != null) Collect(models.transform);
            // Wearables can be parented outside the avatar. Only accept skins
            // whose bones belong to this very instance of the player's root.
            foreach (var mesh in Obj.FindObjectsOfType<SkinnedMeshRenderer>())
            {
                if (mesh == null || seen.Contains(mesh.Pointer)) continue;
                var origin = mesh.rootBone;
                if (origin != null && !origin.IsChildOf(anchor) && !anchor.IsChildOf(origin) &&
                    !origin.IsChildOf(hero.transform) && !origin.IsChildOf(hero.AvatarView.transform)) continue;
                Consider(mesh);
            }
            int mapped=0;
            foreach (var skin in skins) mapped += skin.Count;
            if (mapped < 3) throw new InvalidOperationException(
                $"No usable body skins under {root.name}, scanned {seen.Count} renderers, mapped {mapped} slots.");
            foreach (var skin in skins) skin.Bind();
            log($"Visual rig attached: {skins.Count} skins, {mapped} bone slots, {copies.Count} transforms, {hidden.Count} hidden renderers.");
        }
        catch { Dispose(); throw; }
    }

    private void Align()
    {
        var t = pivot.transform;
        t.SetPositionAndRotation(anchor.position,anchor.rotation);
        t.localScale = anchor.lossyScale;
    }

    private Transform Copy(Transform bone)
    {
        if (copies.TryGetValue(bone.Pointer,out var result)) return result;
        var parent = bone.parent;
        if (parent == null) throw new InvalidOperationException("Detached bone: "+bone.name);
        var proxyParent = Copy(parent);
        var go = new GameObject("TSK."+bone.name);
        try
        {
            go.hideFlags = HideFlags.HideAndDontSave;
            var t = go.transform;
            // The two-argument overload is a throwing stub in this IL2CPP build.
            t.SetParent(proxyParent,false,false);
            t.SetLocalPositionAndRotation(bone.localPosition,bone.localRotation);
            t.localScale = bone.localScale;
            copies.Add(bone.Pointer,t);
            return t;
        }
        catch
        {
            Obj.Destroy(go);
            throw;
        }
    }

    private void Collect(Transform group)
    {
        foreach (var mesh in group.GetComponentsInChildren<SkinnedMeshRenderer>(true)) Consider(mesh);
    }

    private void Consider(SkinnedMeshRenderer mesh)
    {
        if (mesh == null || !seen.Add(mesh.Pointer) || itemRenderers.Contains(mesh.Pointer)
            || !mesh.gameObject.activeInHierarchy || mesh.sharedMesh == null) return;
        var original = mesh.bones;
        if (original == null || original.Length == 0) return;
        BoneArray? targets = null;
        int mapped = 0;
        for (int i=0; i<original.Length; i++)
        {
            var bone = original[i];
            if (bone == null || !bone.IsChildOf(anchor)) continue;
            if (targets == null)
            {
                targets = new BoneArray(original.Length);
                for (int j=0; j<original.Length; j++) targets[j] = original[j];
            }
            targets[i] = Copy(bone);
            mapped++;
        }
        if (targets != null) skins.Add(new Skin(mesh,original,targets,mapped));
    }

    private void CollectItems()
    {
        Hand(hero.LeftHandItemView);
        Hand(hero.RightHandItemView);
        void Hand(HeroItemView item)
        {
            if (item == null) return;
            foreach (var r in item.GetComponentsInChildren<Renderer>(true)) Include(r);
            var held = item.TryCast<HeroWeaponView>();
            if (held == null) return;
            // Single handed and add-on views can omit one of the two links.
            try { Include(held.LeftWeaponRenderer); } catch (Exception e) { log("Left item: "+e.Message); }
            try { Include(held.RightWeaponRenderer); } catch (Exception e) { log("Right item: "+e.Message); }
        }
        void Include(Renderer r)
        {
            // Renderer.forceRenderingOff is stripped. Own only the renderers
            // that we actually disable, so pre-hidden parts stay hidden.
            if (r == null || !itemRenderers.Add(r.Pointer) || !hideItems || !r.enabled) return;
            hidden.Add(r);
            r.enabled = false;
        }
    }

    internal void Apply(float time, float weight, System.Numerics.Vector3 hip, System.Numerics.Quaternion[] pose)
    {
        Align();
        display[0].localPosition = Vector3.Lerp(source[0].localPosition,new Vector3(hip.X,hip.Y,hip.Z),weight);
        for (int i=0; i<display.Length; i++)
        {
            var q = pose[i];
            var target = new Quaternion(q.X,q.Y,q.Z,q.W);
            display[i].localRotation = weight >= 1 ? target : Quaternion.Slerp(source[i].localRotation,target,weight);
        }
        foreach (var r in hidden)
            if (r != null && r.enabled) r.enabled = false;
        if (time < nextCheck) return;
        nextCheck = time+.4f;
        int connected = 0;
        foreach (var skin in skins) connected += skin.Check();
        if (connected < 3) throw new InvalidOperationException("Player skin binding lost.");
        if (reports == 0 || (reports == 1 && time >= 5) || (reports == 2 && time >= 10))
        {
            reports++;
            log($"Pose {time:F2}s: {connected} live skin slots, pelvis Y={hip.Y:F3}, hidden={hidden.Count}.");
        }
    }

    private void Clear()
    {
        foreach (var skin in skins)
        {
            try { skin.Restore(); }
            catch (Exception e) { log("Restore skin: "+e.Message); }
        }
        foreach (var r in hidden)
        {
            try { if (r != null && !r.enabled) r.enabled = true; }
            catch (Exception e) { log("Restore held item: "+e.Message); }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { Clear(); }
        finally { if (pivot != null) Obj.Destroy(pivot); }
    }

    private sealed class Skin
    {
        private readonly SkinnedMeshRenderer mesh;
        private readonly BoneArray original, targets;
        internal readonly int Count;
        internal Skin(SkinnedMeshRenderer renderer,BoneArray old,BoneArray replacement,int count)
        {
            mesh = renderer;
            original = old;
            targets = replacement;
            Count = count;
        }

        internal void Bind() => mesh.bones = targets;

        internal int Check()
        {
            if (mesh == null) return 0;
            var current = mesh.bones;
            if (current.Length != original.Length) return 0;
            int live = 0;
            bool reset = true;
            for (int i=0; i<current.Length; i++)
            {
                if (current[i] != original[i]) reset = false;
                if (targets[i] != original[i] && current[i] == targets[i]) live++;
            }
            if (!reset) return live;
            // The game may re-apply the same mapping after a wardrobe refresh.
            // Never overwrite a new binding from a different rig or mod.
            Bind();
            return Count;
        }

        internal void Restore()
        {
            if (mesh == null) return;
            var current = mesh.bones;
            if (current.Length != original.Length) return;
            bool changed = false;
            for (int i=0; i<current.Length; i++)
            {
                if (targets[i] == original[i] || current[i] != targets[i]) continue;
                current[i] = original[i];
                changed = true;
            }
            if (changed) mesh.bones = current;
        }
    }
}
