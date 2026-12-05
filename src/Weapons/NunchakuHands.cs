using System;
using System.Collections.Generic;
using Math = System.Math;
using Il2CppMoon.Forsaken;
using UnityEngine;

namespace NRFWWeapons;

public sealed partial class WeaponsMod
{
    private sealed class Grip
    {
        internal Transform Root, Rig;
        internal Vector3 Original, Last, Previous;
        internal Quaternion Rotation, LastRotation;
        internal float Pitch, Roll;

        internal void Restore()
        {
            if (Rig == null) return;
            if (Rig.localPosition == Last) Rig.localPosition = Original;
            if (Rig.localRotation == LastRotation) Rig.localRotation = Rotation;
            Rig = null;
        }
    }

    private sealed class Hands { internal Grip Left, Right; }
    private static readonly Dictionary<IntPtr, Hands> Grips = new();
    private static int _gripFaults;
    private static bool _loggedGripRetire;

    private static void BeforeHandCleanup(HeroWeaponView __instance)
    {
        try
        {
            var key = __instance.Pointer;
            if (!Grips.Remove(key, out var hands)) return;
            try { hands.Left?.Restore(); }
            finally { hands.Right?.Restore(); }
            if (!_loggedGripRetire)
            {
                _loggedGripRetire = true;
                Write("nunchaku grip retired view=" + key + " active=" + Grips.Count);
            }
        }
        catch (Exception e) { ReportError("nunchaku-retire", e); }
    }

    private static void AfterHandUpdate(HeroWeaponView __instance, float __0)
    {
        try
        {
            if (!_enabled || _gripFaults >= 3 || __instance == null) return;
            var key = __instance.Pointer;
            var session = _viewSession;
            if (session == null || session != _session || !session.Weapons.TryGetValue(__instance.WeaponData.Id.Value, out var w) || w.Spec.Family != WeaponFamily.Nunchaku)
            {
                BeforeHandCleanup(__instance);
                return;
            }
            if (!Grips.TryGetValue(key, out var hands)) Grips.Add(key, hands = new());
            BindHand(ref hands.Left, __instance.LeftHandWeapon?.Transform, "weaponRigLeft", __0);
            BindHand(ref hands.Right, __instance.RightHandWeapon?.Transform, "weaponRigRight", __0);
        }
        catch (Exception e) { ++_gripFaults; ReportError("nunchaku-hands", e); }
    }

    private static void BindHand(ref Grip hand, Transform root, string name, float dt)
    {
        if (hand != null && (hand.Root != root || hand.Rig == null)) { hand.Restore(); hand = null; }
        if (root == null) return;
        if (hand == null)
        {
            var rig = root.Find(name);
            if (rig == null) return; // Retry this hand, even if the other hand is already bound.
            hand = new Grip { Root = root, Rig = rig, Original = rig.localPosition, Rotation = rig.localRotation, Previous = root.position };
            Write("nunchaku hand bound rig=" + name + " root=" + root.Pointer);
        }
        var position = root.position;
        var velocity = dt > 0.0001f && dt < 0.2f ? root.InverseTransformDirection((position - hand.Previous) / dt) : Vector3.zero;
        hand.Previous = position;
        float blend = 1f - MathF.Exp(-18f * Math.Clamp(dt, 0f, 0.2f));
        hand.Pitch += blend * (Math.Clamp(-velocity.z * 4.2f, -22f, 22f) - hand.Pitch);
        hand.Roll += blend * (Math.Clamp(velocity.x * 4.2f, -22f, 22f) - hand.Roll);
        hand.LastRotation = Quaternion.Euler(hand.Pitch, 0f, hand.Roll);
        hand.Last = hand.LastRotation * new Vector3(0f, 0.49f, 0f);
        hand.Rig.localPosition = hand.Last;
        hand.Rig.localRotation = hand.LastRotation;
    }
}
