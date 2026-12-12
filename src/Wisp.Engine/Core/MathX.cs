using System.Numerics;
using System.Runtime.CompilerServices;

namespace Wisp.Engine.Core;

/// <summary>Small, allocation-free math helpers used by the simulation.</summary>
public static class MathX
{
    public const float Tau = MathF.PI * 2f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SmoothStep(float e0, float e1, float x)
    {
        float t = Clamp01((x - e0) / (e1 - e0));
        return t * t * (3 - 2 * t);
    }

    /// <summary>Frame-rate independent exponential approach: fraction kept after dt at rate.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Damp(float rate, float dt) => MathF.Exp(-rate * dt);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 Perp(Vector2 v) => new(-v.Y, v.X);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 SafeNormalize(Vector2 v, Vector2 fallback)
    {
        float l = v.Length();
        return l > 1e-5f ? v / l : fallback;
    }

    public static Vector2 FromAngle(float a) => new(MathF.Cos(a), MathF.Sin(a));

    /// <summary>Ease-out-back: overshoots then settles; used for pop-in animations.</summary>
    public static float EaseOutBack(float t, float s = 1.70158f)
    {
        t -= 1;
        return t * t * ((s + 1) * t + s) + 1;
    }

    public static float EaseOutCubic(float t) { t = 1 - t; return 1 - t * t * t; }

    /// <summary>Catmull-Rom interpolation between p1 and p2.</summary>
    public static Vector2 CatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }
}

/// <summary>Fast xorshift RNG; one per effect so simulations stay deterministic and lock-free.</summary>
public sealed class Rng
{
    private uint _s;
    public Rng(uint seed) { _s = seed == 0 ? 0x9E3779B9u : seed; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint NextU()
    {
        uint x = _s;
        x ^= x << 13; x ^= x >> 17; x ^= x << 5;
        return _s = x;
    }

    /// <summary>[0,1)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Next() => (NextU() >> 8) * (1f / 16777216f);

    public float Range(float a, float b) => a + (b - a) * Next();
    public float Signed() => Next() * 2f - 1f;
    public int Int(int max) => (int)(Next() * max);
    public bool Chance(float p) => Next() < p;
    public Vector2 InCircle()
    {
        float a = Next() * MathX.Tau, r = MathF.Sqrt(Next());
        return new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r);
    }
    public Vector2 OnCircle() { float a = Next() * MathX.Tau; return new Vector2(MathF.Cos(a), MathF.Sin(a)); }
}
