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
        internal readonly List<(Transform Node, Vector3 Original, float Y, bool Rotate)> Markers = new();
        internal void Track(string name, float y, bool rotate)
        {
            var node = Root.Find(name);
            if (node != null) Markers.Add((node,node.localPosition,y,rotate));
        }
        private static Vector3 Offset(float y, bool rotate, Quaternion pose) => rotate ? pose * new Vector3(0,y,0) : new Vector3(0,y,0);
        internal void ApplyMarkers() { foreach (var m in Markers) if (m.Node != null) m.Node.localPosition = Offset(m.Y,m.Rotate,LastRotation); }

        internal void Restore()
        {
            foreach (var m in Markers)
                if (m.Node != null && m.Node.localPosition == Offset(m.Y,m.Rotate,LastRotation)) m.Node.localPosition = m.Original;
            Markers.Clear();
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
        if (Nrfw.ProcessLifetime.IsQuitting) return;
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

    private static void AfterWeaponViewEquip(HeroWeaponView __instance) => AfterHandUpdate(__instance, 0f);

    private static void AfterHandUpdate(HeroWeaponView __instance, float __0)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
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
            if (name == "weaponRigRight") hand.Track("locatorBlockHit", WeaponsPolicy.NunchakuGripOffsetY, false);
            hand.Track("trailStart",.75f,true); hand.Track("trailEnd",1.21f,true); hand.Track("heatTrailEnd",1.21f,true);
            hand.Track("surfaceCollisionStart",.25f,false);
            Write("nunchaku hand bound rig=" + name + " root=" + root.Pointer);
        }
        var position = root.position;
        var velocity = dt > 0.0001f && dt < 0.2f ? root.InverseTransformDirection((position - hand.Previous) / dt) : Vector3.zero;
        hand.Previous = position;
        float pitch = (float)WeaponsPolicy.ClampWhipAngle(-velocity.z * WeaponsPolicy.NunchakuWhipVelocityGain);
        float roll = (float)WeaponsPolicy.ClampWhipAngle(velocity.x * WeaponsPolicy.NunchakuWhipVelocityGain);
        float rate = Math.Abs(pitch) + Math.Abs(roll) > 1f ? WeaponsPolicy.NunchakuWhipFollowRate : WeaponsPolicy.NunchakuWhipReturnRate;
        float blend = 1f - MathF.Exp(-rate * Math.Clamp(dt, 0f, 0.2f));
        hand.Pitch += blend * (pitch - hand.Pitch);
        hand.Roll += blend * (roll - hand.Roll);
        hand.LastRotation = Quaternion.Euler(hand.Pitch, 0f, hand.Roll);
        hand.Last = hand.LastRotation * new Vector3(0f, WeaponsPolicy.NunchakuGripOffsetY, 0f);
        hand.Rig.localPosition = hand.Last;
        hand.Rig.localRotation = hand.LastRotation;
        hand.ApplyMarkers();
    }
}
