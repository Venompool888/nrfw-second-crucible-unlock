#nullable enable
using System.Collections.Generic;
using UnityEngine;
using Q = System.Numerics.Quaternion;
using V = System.Numerics.Vector3;

namespace NRFWJadeStaff
{
    // Bound once in the same root_JNT subtree as the action tracks. No graph lookups per frame.
    internal sealed class JadeCarryRig
    {
        private readonly Transform _root, _left, _leftElbow, _leftHand, _right, _rightElbow, _rightHand;
        private readonly Transform? _leftFoot, _rightFoot;
        private readonly float _upper, _lower;
        private readonly List<(Transform Joint, Quaternion Target)> _fingers = new();

        internal static JadeCarryRig? Bind(Transform root, Dictionary<string, Transform> joints)
        {
            if (!joints.TryGetValue("armL1_mainJoint1_JNT", out var l) ||
                !joints.TryGetValue("armL1_mainJoint2_JNT", out var le) ||
                !joints.TryGetValue("armL1_mainJoint3_JNT", out var lh) ||
                !joints.TryGetValue("armR1_mainJoint1_JNT", out var r) ||
                !joints.TryGetValue("armR1_mainJoint2_JNT", out var re) ||
                !joints.TryGetValue("armR1_mainJoint3_JNT", out var rh) ||
                le.parent != l || lh.parent != le || re.parent != r || rh.parent != re)
                return null;
            return new JadeCarryRig(root, joints, l, le, lh, r, re, rh);
        }

        private JadeCarryRig(Transform root, Dictionary<string, Transform> joints,
            Transform l, Transform le, Transform lh, Transform r, Transform re, Transform rh)
        {
            _root = root;
            _left = l;
            _leftElbow = le;
            _leftHand = lh;
            _right = r;
            _rightElbow = re;
            _rightHand = rh;
            _upper = re.localPosition.x;
            _lower = rh.localPosition.x;
            joints.TryGetValue("legL1_mainJoint3_JNT", out _leftFoot);
            joints.TryGetValue("legR1_mainJoint3_JNT", out _rightFoot);

            // Release the template's second grip. Fan the lead hand, with a little more curl
            // in the outer fingers. Keep the right hand closed even in a sheathed native pose.
            void Finger(string name, float spread, float first, float second, float third, float twist = 0)
            {
                void Joint(int index, Quaternion rotation)
                {
                    if (joints.TryGetValue(name + "1_base" + index + "_SKN", out var t))
                        _fingers.Add((t, rotation));
                }
                Joint(1, Quaternion.Euler(twist, spread, first));
                Joint(2, Quaternion.Euler(0, 0, second));
                Joint(3, Quaternion.Euler(0, 0, third));
            }
            Finger("indexL", 7, 8, 10, 5, 12);
            Finger("middleL", 0, 10, 13, 7);
            Finger("ringL", -4, 16, 20, 9);
            Finger("pinkyL", -10, 20, 26, 13);
            Finger("thumbL", 30, -8, 20, 12, 65);
            Finger("indexR", 0, 57, 79, 51);
            Finger("middleR", 0, 61, 83, 51);
            Finger("ringR", 0, 65, 85, 54);
            Finger("pinkyR", 0, 69, 83, 56);
            Finger("thumbR", 13, 16, 44, 29, 76);
        }

        private V Position(Transform bone)
        {
            var p = _root.InverseTransformPoint(bone.position);
            return new(p.x, p.y, p.z);
        }

        internal WeaponPose6DoF? Write(ref JadeCarryMotion motion, float dt, float speed, float weight)
        {
            if (_root == null || _left == null || _leftElbow == null || _leftHand == null ||
                _right == null || _rightElbow == null || _rightHand == null)
                return null;

            float stride = _leftFoot != null && _rightFoot != null ? Position(_leftFoot).Z - Position(_rightFoot).Z : 0;
            motion.Advance(dt, speed, stride);
            if (!motion.TrySample(Position(_left), Position(_right), _upper, _lower, out var pose)) return null;

            var root = _root.rotation;
            Quaternion World(Q q) => root * new Quaternion(q.X, q.Y, q.Z, q.W);
            // Parent first. WriteBody subsequently mixes in the action at its own weight.
            _left.rotation = World(pose.Left.Upper);
            _leftElbow.rotation = World(pose.Left.Forearm);
            _leftHand.rotation = World(pose.Left.Hand);
            _right.rotation = World(pose.Right.Upper);
            _rightElbow.rotation = World(pose.Right.Forearm);
            _rightHand.rotation = World(pose.Right.Hand);
            foreach (var (joint, target) in _fingers)
            {
                if (joint != null)
                    joint.localRotation = weight >= 0.999f ? target : Quaternion.Slerp(joint.localRotation, target, weight);
            }
            return pose.Staff;
        }
    }
}
