#nullable enable
using System;
using System.Numerics;

namespace NRFWJadeStaff
{
    // Emit at fixed distances along the *rendered* staff, independent of render rate.
    // The time window clips each segment so a skipped frame never paints the whole recovery.
    internal sealed class JadeStaffTrail
    {
        internal const int Capacity = 384, Width = 32;
        private const float Spacing = .055f;

        internal readonly record struct Speck(Vector3 Position, Vector3 Velocity, float Life, float Age,
            float Size, byte Red, byte Green, byte Blue, byte Alpha)
        {
            internal float Weight => Math.Clamp(1 - Age / Life, 0, 1);
        }

        private readonly Speck[] _points = new Speck[Capacity];
        private bool _ready;
        private int _request, _serial;
        private JadeTone _first;
        private float _time, _frame, _carryA, _carryB;
        private Vector3 _a, _b;
        internal int Count { get; private set; }
        internal Speck this[int i] => _points[i];

        internal void Clear()
        {
            _ready = false;
            Count = _serial = 0;
            _carryA = _carryB = 0;
        }

        internal void Step(in JadeStaffBeats beats, int request, float frame, float now, Vector3 a, Vector3 b)
        {
            if (beats.Count == 0 || !float.IsFinite(frame + now + a.LengthSquared() + b.LengthSquared()))
            {
                Clear();
                return;
            }
            float dt = now - _time;
            if (!_ready || request != _request || beats[0].Tone != _first || frame < _frame || dt < 0 || dt > .15f ||
                Vector3.DistanceSquared(a + b, _a + _b) > 9 || Vector3.Dot(a - b, _a - _b) < -5.5f)
            {
                Clear();
            }
            if (_ready)
            {
                int live = 0;
                for (int i = 0; i < Count; i++)
                {
                    var p = _points[i];
                    if (p.Age + dt < p.Life)
                        _points[live++] = p with { Age = p.Age + dt, Position = p.Position + p.Velocity * dt };
                }
                Count = live;
                if (frame > _frame)
                {
                    for (int i = 0; i < beats.Count; ++i)
                    {
                        var beat = beats[i];
                        if (frame < beat.Cue || _frame >= beat.TrailEnd) continue;
                        if (_frame <= beat.Cue) _carryA = _carryB = 0;
                        float from = Math.Max(0, (beat.Cue - _frame) / (frame - _frame));
                        float to = Math.Min(1, (beat.TrailEnd - _frame) / (frame - _frame));
                        if (to <= from) continue;
                        // At high attack speeds keep only the last few pose frames, so a
                        // fast rotation cannot turn into a bright solid disc around the hero.
                        float life = Math.Clamp(dt / (frame - _frame) * (beat.Jab ? 4 : 5), .028f, beat.Jab ? .062f : .080f);
                        Stroke(_a, _b, a, b, from, to, beat, dt, life, ref _carryA);
                        if (!beat.Jab) Stroke(_b, _a, b, a, from, to, beat, dt, life, ref _carryB);
                    }
                }
            }
            _a = a;
            _b = b;
            _request = request;
            _first = beats[0].Tone;
            _frame = frame;
            _time = now;
            _ready = true;
        }

        private void Stroke(Vector3 start, Vector3 otherStart, Vector3 end, Vector3 otherEnd, float from, float to,
            JadeBeat beat, float dt, float life, ref float carry)
        {
            float distance = Vector3.Distance(start, end) * (to - from);
            if (distance < .0001f || distance > 4) return;
            float halfLength = (Vector3.Distance(start, otherStart) + Vector3.Distance(end, otherEnd)) * .25f;
            for (float d = Spacing - carry; d <= distance; d += Spacing)
            {
                float t = from + (to - from) * (d / distance);
                var p = Vector3.Lerp(start, end, t);
                var opposite = Vector3.Lerp(otherStart, otherEnd, t);
                var axis = p - opposite;
                // Restore the circular arc of a rotating pole instead of connecting the tips by a chord.
                if (axis.LengthSquared() > .001f)
                    p = (p + opposite) * .5f + Vector3.Normalize(axis) * halfLength;
                float age = dt * (1 - t);
                float size = beat.Jab ? .164f : beat.Tone == JadeTone.LowSweep ? .165f : .146f;
                Add(new(p, Vector3.Zero, life, age, size, 125, 255, 173, 230));
                ++_serial;
                if (_serial % 3 == 0)
                    Add(new(p, new(0, .28f, 0), life * 1.24f, age, size * 2.25f, 15, 222, 84, 94));
                if (_serial % (beat.Jab ? 3 : 5) == 0)
                {
                    float angle = _serial * 1.742f;
                    float scatter = MathF.Sin(_serial * .43f);
                    var drift = new Vector3(MathF.Cos(angle), .70f + scatter, MathF.Sin(angle)) * 1.6f;
                    Add(new(p + drift * (age + .034f), drift, life * (1.86f + scatter * .24f),
                        age, .092f + .024f * MathF.Cos(angle), 188, 255, 92, 250));
                }
            }
            carry = (carry + distance) % Spacing;
        }

        private void Add(Speck point)
        {
            if (Count < Capacity && point.Age < point.Life) _points[Count++] = point;
        }

        internal static byte[] Sprite()
        {
            var rgba = new byte[Width * Width * 4];
            for (int y = 0; y < Width; y++)
            for (int x = 0; x < Width; x++)
            {
                float u = (2f * x + 1) / Width - 1, v = (2f * y + 1) / Width - 1;
                float r = Math.Max(0, 1 - u * u - v * v);
                int i = (y * Width + x) * 4;
                rgba[i] = rgba[i + 1] = rgba[i + 2] = (byte)(255 * r);
                rgba[i + 3] = (byte)(255 * r * r);
            }
            return rgba;
        }
    }
}
