using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using NRFWJadeStaff;
using UnityEngine;

internal static class ParticleBufferTests
{
    internal static void Run(Action<bool, string> check, Action<Action, string> badLayout,
        Action<Action, string> badCapacity)
    {
        badCapacity(() => new JadeParticleBuffer(0), "Empty particle arrays must not reach Unity");
        badCapacity(() => new JadeParticleBuffer(-1), "Negative particle capacity rejected");
        Il2CppClassPointerStore<ParticleSystem.Particle>.NativeClassPtr = IntPtr.Zero;
        badLayout(() => new JadeParticleBuffer(164), "Reject unknown native particle type");
        Il2CppClassPointerStore<ParticleSystem.Particle>.NativeClassPtr = new IntPtr(1);
        IL2CPP.Alignment = 8;
        badLayout(() => new JadeParticleBuffer(164), "Reject unsupported particle alignment");
        IL2CPP.Alignment = 4;
        foreach (int stride in new[] { 0, 128, 136 })
        {
            IL2CPP.Stride = stride;
            badLayout(() => new JadeParticleBuffer(164), $"Reject native particle stride {stride}");
        }
        IL2CPP.Stride = 132;
        foreach (int count in new[] { 144, 164 })
        {
            var buffer = new JadeParticleBuffer(count);
            var system = new ParticleSystem(count);
            for (uint frame = 1; frame <= 3; frame++)
            {
                buffer.Particles[0].Seed = frame;
                buffer.Particles[count - 1].Seed = frame + 900;
                buffer.Upload(system);
                check(system.Received == (count, count, 0, frame, frame + 900),
                    $"Upload all {count} particles from offset zero with current first and last seeds");
            }
        }
    }
}

// Compile the production upload against only the supported pointer entry point.
// No game assembly or generated array wrapper is loaded by this test.
namespace UnityEngine
{
    internal sealed class ParticleSystem
    {
        [StructLayout(LayoutKind.Explicit, Size = 132)]
        internal struct Particle { [FieldOffset(100)] public uint Seed; }
        private readonly int _capacity;
        internal ParticleSystem(int capacity) => _capacity = capacity;
        internal (int, int, int, uint, uint) Received;

        internal void SetParticlesWithNativeArray(IntPtr particles, int particlesLength, int size, int offset)
        {
            if (particles == IntPtr.Zero || particlesLength != _capacity)
                throw new InvalidOperationException("Invalid particle span");
            GC.Collect(0, GCCollectionMode.Forced, blocking: true, compacting: true);
            Received = (particlesLength, size, offset, (uint)Marshal.ReadInt32(particles, 100),
                (uint)Marshal.ReadInt32(particles, (particlesLength - 1) * 132 + 100));
        }
    }
}

namespace Il2CppInterop.Runtime
{
    internal static class Il2CppClassPointerStore<T> { internal static IntPtr NativeClassPtr = new(1); }
    internal static class IL2CPP
    {
        internal static int Stride = 132;
        internal static uint Alignment = 4;
        internal static int il2cpp_class_value_size(IntPtr type, ref uint alignment)
        {
            alignment = Alignment;
            return Stride;
        }
    }
}
