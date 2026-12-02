using System;
using System.Collections.Generic;
using Il2CppMoon.Forsaken;
using UnityEngine;

namespace UnityEngine {
    internal record struct Vector3(float x,float y,float z) { public static Vector3 zero=>default; public static Vector3 operator -(Vector3 a,Vector3 b)=>new(a.x-b.x,a.y-b.y,a.z-b.z); public static Vector3 operator /(Vector3 v,float n)=>new(v.x/n,v.y/n,v.z/n); }
    internal record struct Quaternion(float x,float y,float z) { public static Quaternion Euler(float x,float y,float z)=>new(x,y,z); public static Vector3 operator *(Quaternion q,Vector3 v)=>v; }
    internal class Transform { public Transform Child; public IntPtr Pointer => (IntPtr)1; public Vector3 position=>default; public Vector3 localPosition; public Quaternion localRotation; public Transform Trail; public Transform Find(string name)=>name.StartsWith("weaponRig") ? Child : name=="trailEnd" ? Trail : null; public Vector3 InverseTransformDirection(Vector3 v)=>v; }
}
namespace Il2CppMoon.Forsaken {
    internal class CharacterWeapon { public Transform Transform; }
    internal class HandWeaponRef { public HandWeaponRef Id => this; public long Value => 999; }
    internal class HeroWeaponView { public IntPtr Pointer = (IntPtr)42; public HandWeaponRef WeaponData=new(); public CharacterWeapon RightHandWeapon=new(), LeftHandWeapon=new(); }
}
namespace NRFWWeapons {
    public sealed partial class WeaponsMod {
        private sealed class Weapon { public Weapon Spec=>this; public WeaponFamily Family=>WeaponFamily.Nunchaku; }
        private sealed class Session { public Dictionary<long,Weapon> Weapons=new(){{999,new()}}; }
        private static Session _session=new(), _viewSession=_session; private static bool _enabled=true;
        private static void Write(string s) { }
        private static void ReportError(string s,Exception e)=>throw new Exception(s,e);
        internal static void CheckHands(Action<bool,string> check) {
            var v=new HeroWeaponView(); AfterHandUpdate(v,.016f);
            var pose=new Vector3(1,2,3); var right=new Transform{localPosition=pose}; var trail=new Transform{localPosition=pose}; v.RightHandWeapon.Transform=new(){Child=right,Trail=trail};
            AfterHandUpdate(v,.016f); check(right.localPosition.y==.49f,"right hand bound after late root"); check(trail.localPosition.y==1.21f,"trail follows bound hand");
            var left=new Transform{localPosition=pose}; v.LeftHandWeapon.Transform=new(); AfterHandUpdate(v,.016f);
            v.LeftHandWeapon.Transform.Child=left; AfterHandUpdate(v,.016f); check(left.localPosition.y==.49f,"left rig late after right was ready");
            _session=new(); AfterHandUpdate(v,.016f); check(right.localPosition==pose && left.localPosition==pose && trail.localPosition==pose && Grips.Count==0,"pooled pose restored on session switch");
            _viewSession = _session;
            for (int i = 1; i <= 1000; i++) {
                v.Pointer = (IntPtr)i;
                AfterHandUpdate(v,.016f);
                var external = new Vector3(i,7,9);
                left.localPosition = external; // An external pose write must survive retirement.
                BeforeHandCleanup(v);
                BeforeHandCleanup(v);
                if (Grips.Count != 0 || left.localPosition != external || right.localPosition != pose || trail.localPosition != pose)
                    throw new Exception("pool cleanup retained a view or overwrote its pose");
            }
            check(Grips.Count == 0,"distinct and reused views retired without another update");
        }

        internal static void CheckLateHandCleanup(Action<bool,string> check) {
            var v = new HeroWeaponView();
            var rig = new Transform();
            v.RightHandWeapon.Transform = new() { Child = rig };
            AfterHandUpdate(v,.016f);
            Nrfw.ProcessLifetime.BeginQuit();
            BeforeHandCleanup(v);
            check(Grips.ContainsKey(v.Pointer) && rig.localPosition.y == .49f, "late cleanup leaves grip and pose untouched");
        }
    }
}
