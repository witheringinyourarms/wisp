using System.Numerics;
using Wisp.Engine.Core;
using Wisp.Engine.Input;
using Wisp.Engine.Model;

namespace Wisp.Engine.Effects;

/// <summary>General-purpose particle. Effects use the fields they need.</summary>
public struct Particle
{
    public Vector2 Pos, Vel;
    public float Age, Life;
    public float Size, Rot, Spin;
    /// <summary>Position in the palette (0..1) or any per-particle scalar.</summary>
    public float Hue;
    public float Seed;
    public float A, B;
    public int Kind;
    public float T => Life <= 0 ? 1 : Age / Life;
}

/// <summary>
/// Fixed-capacity particle storage. Removal swaps with the last element, so updates are O(n)
/// with no allocation after construction.
/// </summary>
public sealed class ParticlePool
{
    private Particle[] _items;
    public int Count { get; private set; }
    public int Capacity => _items.Length;

    public ParticlePool(int capacity) { _items = new Particle[capacity]; }

    public Span<Particle> Span => _items.AsSpan(0, Count);
    public ref Particle this[int i] => ref _items[i];

    /// <summary>Adds a particle; when full, the oldest slot is recycled so effects never stall.</summary>
    public ref Particle Spawn(int budget)
    {
        int cap = Math.Min(budget, _items.Length);
        if (Count < cap) { _items[Count] = default; return ref _items[Count++]; }
        // recycle the particle closest to death
        int best = 0; float bestT = -1;
        int probe = Math.Min(Count, 16);
        for (int i = 0; i < probe; i++)
        {
            int idx = (int)((uint)(i * 2654435761u + (uint)Count) % (uint)Count);
            float t = _items[idx].T;
            if (t > bestT) { bestT = t; best = idx; }
        }
        _items[best] = default;
        return ref _items[best];
    }

    public void RemoveAt(int i) { _items[i] = _items[--Count]; }
    public void Clear() => Count = 0;

    /// <summary>Ages all particles and removes the dead. Returns live count.</summary>
    public int Age(float dt)
    {
        for (int i = Count - 1; i >= 0; i--)
        {
            ref var p = ref _items[i];
            p.Age += dt;
            if (p.Age >= p.Life) RemoveAt(i);
        }
        return Count;
    }
}

/// <summary>Per-frame simulation environment shared by all layers.</summary>
public sealed class SimContext
{
    public float Dt;
    public float Time;
    /// <summary>Display scale for sizes (1 at 100% DPI).</summary>
    public float Scale = 1f;
    public QualityMode Quality;
    public InteractionSettings Interactions = new();
    /// <summary>Maximum particles this layer may hold.</summary>
    public int ParticleBudget = 2000;
    /// <summary>0.4 in performance mode, 0.75 balanced, 1 quality: multiply spawn rates by this.</summary>
    public float Density = 1f;
}

/// <summary>A point on a resampled trail. T runs 0 at the head to 1 at the tail.</summary>
public struct TrailPoint
{
    public Vector2 Pos;
    public Vector2 Dir;
    public float T;
    public float Age;
    public float Speed;
    public float Dist;
}

/// <summary>
/// A time-limited polyline of recent cursor positions. Points older than the trail's lifetime
/// drop off the tail, so a resting cursor's trail smoothly retracts into it.
/// </summary>
public sealed class TrailPath
{
    private struct Node { public Vector2 Pos; public double Time; public float Speed; }
    private readonly List<Node> _nodes = new(512);
    private readonly List<Vector2> _tmp = new(512);
    public float MinSpacing = 1.5f;
    public int Count => _nodes.Count;
    /// <summary>Newest remembered position (used as the head once a layer is fading out).</summary>
    public Vector2? Last => _nodes.Count > 0 ? _nodes[^1].Pos : null;

    public void Clear() => _nodes.Clear();

    public void Append(FrameInput f, double now, float lifetime)
    {
        if (f.Teleported) _nodes.Clear();
        foreach (var p in f.Path)
        {
            if (_nodes.Count > 0 && Vector2.DistanceSquared(_nodes[^1].Pos, p) < MinSpacing * MinSpacing) continue;
            _nodes.Add(new Node { Pos = p, Time = now, Speed = f.Speed });
        }
        // time stamps: spread this frame's nodes across dt so the tail retracts smoothly
        double cutoff = now - lifetime;
        int remove = 0;
        while (remove < _nodes.Count - 1 && _nodes[remove].Time < cutoff) remove++;
        if (remove > 0) _nodes.RemoveRange(0, remove);
        if (_nodes.Count > 4000) _nodes.RemoveRange(0, _nodes.Count - 4000);
    }

    /// <summary>
    /// Produces evenly spaced, Catmull-Rom smoothed points from head (T=0) to tail (T=1).
    /// The tail end is trimmed continuously by age so it does not pop.
    /// </summary>
    public void Resample(List<TrailPoint> output, Vector2 head, double now, float lifetime, float spacing, int maxPoints = 1200)
    {
        output.Clear();
        if (_nodes.Count == 0) return;
        _tmp.Clear();
        for (int i = 0; i < _nodes.Count; i++) _tmp.Add(_nodes[i].Pos);
        if (Vector2.DistanceSquared(_tmp[^1], head) > 0.01f) _tmp.Add(head);
        if (_tmp.Count < 2) return;

        // walk from head backwards
        float acc = 0, dist = 0;
        int n = _tmp.Count;
        Vector2 prev = _tmp[n - 1];
        output.Add(new TrailPoint { Pos = prev, T = 0, Age = 0, Dist = 0 });
        for (int i = n - 1; i > 0 && output.Count < maxPoints; i--)
        {
            Vector2 p0 = _tmp[Math.Min(n - 1, i + 1)], p1 = _tmp[i], p2 = _tmp[i - 1], p3 = _tmp[Math.Max(0, i - 2)];
            float segLen = Vector2.Distance(p1, p2);
            if (segLen < 1e-3f) continue;
            int nodeIdx = Math.Min(_nodes.Count - 1, i - 1);
            float age = (float)(now - _nodes[nodeIdx].Time);
            int sub = Math.Max(1, (int)(segLen / Math.Max(0.5f, spacing * 0.5f)));
            for (int s = 1; s <= sub; s++)
            {
                var q = MathX.CatmullRom(p0, p1, p2, p3, s / (float)sub);
                float d = Vector2.Distance(prev, q);
                acc += d; dist += d;
                prev = q;
                if (acc >= spacing)
                {
                    acc = 0;
                    output.Add(new TrailPoint { Pos = q, Age = age, Dist = dist, Speed = _nodes[nodeIdx].Speed });
                }
            }
        }
        if (output.Count < 2) { output.Clear(); return; }
        // tail point exactly at the oldest node
        // normalise T by age (so old segments fade) blended with distance
        float maxAge = MathF.Max(1e-3f, lifetime);
        for (int i = 0; i < output.Count; i++)
        {
            var tp = output[i];
            float tAge = MathX.Clamp01(tp.Age / maxAge);
            tp.T = tAge;
            Vector2 a = output[Math.Max(0, i - 1)].Pos, b = output[Math.Min(output.Count - 1, i + 1)].Pos;
            tp.Dir = MathX.SafeNormalize(a - b, new Vector2(1, 0));
            output[i] = tp;
        }
        // make T monotonic from head to tail and stretch the final stretch to 1
        float last = 0;
        for (int i = 0; i < output.Count; i++)
        {
            var tp = output[i];
            if (tp.T < last) tp.T = last;
            last = tp.T;
            output[i] = tp;
        }
    }
}

/// <summary>Walks this frame's cursor path at fixed spacing, carrying the remainder between frames.</summary>
public sealed class PathEmitter
{
    private float _carry;
    public readonly List<(Vector2 pos, Vector2 dir)> Points = new(256);

    public void Walk(FrameInput f, float spacing, int max = 512)
    {
        Points.Clear();
        if (spacing <= 0.01f || f.Path.Count < 2) return;
        for (int i = 1; i < f.Path.Count && Points.Count < max; i++)
        {
            Vector2 a = f.Path[i - 1], b = f.Path[i];
            float len = Vector2.Distance(a, b);
            if (len < 1e-4f) continue;
            Vector2 dir = (b - a) / len;
            float pos = spacing - _carry;
            while (pos <= len && Points.Count < max)
            {
                Points.Add((a + dir * pos, dir));
                pos += spacing;
            }
            _carry = len - (pos - spacing);
        }
    }

    public void Reset() => _carry = 0;
}
