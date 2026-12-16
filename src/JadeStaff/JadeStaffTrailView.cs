#nullable enable
using System;
using UnityEngine;
using V = System.Numerics.Vector3;

namespace NRFWJadeStaff
{
    internal readonly record struct JadeTrailPose(JadeStaffBeats Beats, int Request, float Frame);

    // World-space tip accents are separate from the local lights inside the glass.
    internal sealed class JadeStaffTrailView
    {
        private readonly JadeStaffTrail _trail = new();
        private readonly JadeParticles _layer = new();
        private bool _disabled;

        internal void Update(Transform staff, Vector3 tipA, Vector3 tipB, in JadeTrailPose pose)
        {
            if (_disabled) return;
            try
            {
                var a = staff.TransformPoint(tipA);
                var b = staff.TransformPoint(tipB);
                _trail.Step(pose.Beats, pose.Request, pose.Frame, Time.time, new V(a.x, a.y, a.z), new V(b.x, b.y, b.z));
                if (_trail.Count == 0)
                {
                    _layer.Clear();
                    return;
                }
                _layer.Ensure(staff, "NRFW_StaffTrail", JadeStaffTrail.Capacity, ParticleSystemSimulationSpace.World);
                for (int i = 0; i < _trail.Count; ++i)
                {
                    var p = _trail[i];
                    float fade = p.Weight;
                    _layer.Set(i, new Vector3(p.Position.X, p.Position.Y, p.Position.Z),
                        p.Size * (.42f + .58f * fade), new Color32(p.Red, p.Green, p.Blue, (byte)(p.Alpha * fade * fade)));
                }
                _layer.Draw(_trail.Count);
            }
            catch (Exception ex)
            {
                _disabled = true;
                Dispose();
                JadeStaffMod.Write("WARN Studio staff trail disabled for this view: " + ex.Message);
            }
        }

        internal void Clear()
        {
            _trail.Clear();
            _layer.Clear();
        }

        internal void Dispose()
        {
            _trail.Clear();
            _layer.Dispose();
        }
    }
}
