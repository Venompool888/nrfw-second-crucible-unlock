using System;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace NRFWJadeStaff
{
    internal sealed class JadeParticleBuffer
    {
        internal readonly ParticleSystem.Particle[] Particles;

        internal unsafe JadeParticleBuffer(int capacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            IntPtr type = Il2CppClassPointerStore<ParticleSystem.Particle>.NativeClassPtr;
            uint alignment = 0;
            if (type == IntPtr.Zero || sizeof(ParticleSystem.Particle) != 132 ||
                IL2CPP.il2cpp_class_value_size(type, ref alignment) != sizeof(ParticleSystem.Particle) ||
                alignment != 4)
                throw new InvalidOperationException("Unsupported particle layout");
            Particles = new ParticleSystem.Particle[capacity];
        }

        internal unsafe void Upload(ParticleSystem system)
        {
            // Build 22928553: generated SetParticles overloads write back through a
            // by-value array argument, corrupting the wrapper. Unity copies this
            // entire buffer synchronously. The pointer must never escape the call.
            fixed (ParticleSystem.Particle* data = Particles)
                system.SetParticlesWithNativeArray((IntPtr)data, Particles.Length, Particles.Length, 0);
        }
    }
}
