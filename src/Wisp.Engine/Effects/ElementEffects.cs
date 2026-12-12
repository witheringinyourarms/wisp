using Vortice;
using RectangleF = System.Drawing.RectangleF;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.Mathematics;
using Wisp.Engine.Core;
using Wisp.Engine.Input;
using Wisp.Engine.Rendering;

namespace Wisp.Engine.Effects;

/// <summary>Fire: additive flame licks with heat turbulence, velocity-stretched sparks and smoke.</summary>
public sealed class FireEffect : EffectBase
{
    private const int Flame = 0, Spark = 1, SmokeK = 2;
    private readonly ParticlePool _pool = new(5000);
    private readonly PathEmitter _emit = new();
    private float _time;
    private static readonly ColorF SmokeColor = new(0.22f, 0.2f, 0.2f);

    public override bool IsEmpty => _pool.Count == 0;
    public override int ParticleCount => _pool.Count;
    public override float BloomRadius => 12f;

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time;
        float s = sim.Scale;
        if (!Retiring)
        {
            float k = P("count") * sim.Density * SpeedFactor(f, sim, 0.4f);
            _emit.Walk(f, 2.6f * s / MathF.Max(0.05f, k));
            foreach (var (pos, dir) in _emit.Points)
            {
                Spawn(Flame, pos, f.Velocity * 0.08f, sim);
                if (Rand.Chance(P("sparks") * 0.2f)) Spawn(Spark, pos, f.Velocity * 0.15f, sim);
                if (Rand.Chance(P("smoke") * 0.08f)) Spawn(SmokeK, pos, f.Velocity * 0.05f, sim);
            }
        }
        float rise = P("rise") * 520f * s, turb = P("turbulence") * 320f * s;
        foreach (ref var p in _pool.Span)
        {
            switch (p.Kind)
            {
                case Flame:
                    p.Vel *= MathX.Damp(1.6f, dt);
                    p.Vel.Y -= rise * 1.5f * dt;
                    p.Vel += Noise.Curl(p.Pos.X * 0.012f, p.Pos.Y * 0.012f, _time * 1.6f + p.Seed) * turb * dt * 3f;
                    break;
                case Spark:
                    p.Vel *= MathX.Damp(0.8f, dt);
                    p.Vel.Y += (p.Age > p.Life * 0.4f ? 380f * s : -rise * 0.4f) * dt;
                    p.Vel += Noise.Curl(p.Pos.X * 0.02f, p.Pos.Y * 0.02f, _time * 2f) * turb * dt * 1.5f;
                    break;
                default:
                    p.Vel *= MathX.Damp(1.2f, dt);
                    p.Vel.Y -= rise * 0.35f * dt;
                    p.Vel += Noise.Curl(p.Pos.X * 0.006f, p.Pos.Y * 0.006f, _time * 0.5f + p.Seed) * turb * 0.4f * dt * 3f;
                    p.Rot += p.Spin * dt;
                    break;
            }
            p.Pos += p.Vel * dt;
        }
        _pool.Age(dt);
    }

    private void Spawn(int kind, Vector2 pos, Vector2 inherit, SimContext sim)
    {
        ref var p = ref _pool.Spawn(sim.ParticleBudget);
        float s = sim.Scale, fade = P("fade"), size = P("size") * s;
        p.Kind = kind; p.Seed = Rand.Next() * 20f; p.Hue = Rand.Next();
        switch (kind)
        {
            case Flame:
                p.Pos = pos + Rand.InCircle() * size * 0.25f; p.Vel = inherit + Rand.InCircle() * 40f * s;
                p.Size = size * Rand.Range(0.6f, 1.2f); p.Life = fade * Rand.Range(0.45f, 1f);
                break;
            case Spark:
                p.Pos = pos; p.Vel = inherit + new Vector2(Rand.Signed() * 160f, -Rand.Range(140f, 420f)) * s;
                p.Size = Rand.Range(2.6f, 4.4f) * s; p.Life = Rand.Range(0.35f, 0.9f) * MathF.Max(0.6f, fade);
                break;
            default:
                p.Pos = pos + new Vector2(0, -size * 0.6f); p.Vel = inherit + Rand.InCircle() * 20f * s;
                p.Size = size * Rand.Range(1.2f, 2f); p.Life = fade * Rand.Range(1.6f, 2.6f); p.Rot = Rand.Next() * MathX.Tau; p.Spin = Rand.Signed() * 0.8f;
                break;
        }
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        int n = (int)(34 * s);
        for (int i = 0; i < n; i++)
        {
            var d = kind is BurstKind.WheelUp or BurstKind.WheelDown ? BurstDir(kind) : Rand.OnCircle();
            Spawn(i % 3 == 0 ? Flame : Spark, pos, d * Rand.Range(140f, 460f) * sim.Scale, sim);
        }
        for (int i = 0; i < 4 * s; i++) Spawn(SmokeK, pos, Rand.OnCircle() * 60f * sim.Scale, sim);
    }

    public override void Render(RenderContext rc)
    {
        float smoke = P("smoke");
        foreach (ref var p in _pool.Span)
        {
            if (p.Kind != SmokeK) continue;
            float t = p.T;
            float a = MathX.SmoothStep(0, 0.2f, t) * (1 - t) * 0.55f * smoke;
            rc.Sprite(Tex.Smoke, p.Pos, p.Size * (0.8f + t * 1.4f), rc.Paint(SmokeColor, a), p.Rot);
        }
        foreach (ref var p in _pool.Span)
        {
            float t = p.T;
            if (p.Kind == Flame)
            {
                // flames bloom quickly, then shrink as they cool through the palette
                float grow = MathX.SmoothStep(0, 0.18f, t);
                float size = p.Size * (0.5f + 0.7f * grow) * (1 - 0.65f * t);
                var c = Palette.Sample(MathF.Pow(t, 0.75f));
                float a = (1 - t) * (0.5f + 0.5f * grow);
                float flick = 0.85f + 0.15f * MathF.Sin(_time * 30f + p.Seed * 7f);
                // tongues: stretch each lick along its upward motion so the body reads as flame, not puffs
                float spd = p.Vel.Length();
                float ang = spd > 1 ? MathF.Atan2(p.Vel.Y, p.Vel.X) : -MathF.PI / 2;
                float stretch = 1.15f + MathF.Min(1.6f, spd / (160f * rc.Scale));
                // ragged lick: the noisy smoke texture, stretched along the rise and spun slowly,
                // gives each flame internal structure; a small soft core keeps the base hot
                rc.Sprite(Tex.Smoke, p.Pos, size * 2.2f, rc.Glow(c, a * 0.62f * flick, 0.75f), ang + p.Seed * 0.7f, stretch * 1.15f, true);
                if (t < 0.4f) rc.Sprite(Tex.Glow, p.Pos, size * 1.3f, rc.Glow(Palette.Sample(t * 0.4f).Whiten(0.45f * (1 - t * 2.5f)), a * 0.45f, 0.8f), ang, stretch * 0.8f, true);
            }
            else if (p.Kind == Spark)
            {
                float speed = p.Vel.Length();
                float ang = MathF.Atan2(p.Vel.Y, p.Vel.X);
                var c = Palette.Sample(0.15f + 0.5f * t);
                float blink = MathF.Sin(_time * 40f + p.Seed) > -0.6f ? 1 : 0.3f;
                rc.Sprite(Tex.Streak, p.Pos, p.Size * 2f, rc.Glow(c.Whiten(0.4f), (1 - t) * blink, 0.9f), ang, MathF.Min(7f, 1 + speed / (90f * rc.Scale)), true);
            }
        }
    }
}

/// <summary>Ice: a crisp frost line that grows fern-like branches, with falling shards, snow and glints.</summary>
public sealed class IceEffect : EffectBase
{
    private struct Fern { public Vector2 Origin; public float Angle, Length, Age, Life, Seed; }
    private const int ShardK = 0, Snow = 1, Glint = 2;
    private readonly TrailPath _path = new();
    private readonly List<TrailPoint> _pts = new(1024);
    private readonly List<Fern> _ferns = new();
    private readonly ParticlePool _pool = new(2500);
    private readonly PathEmitter _emit = new();
    private readonly PathEmitter _fernEmit = new();
    private float _time;

    public override bool IsEmpty => _pts.Count < 2 && _ferns.Count == 0 && _pool.Count == 0;
    public override int ParticleCount => _pool.Count + _ferns.Count;
    public override bool NeedsScratch => true;

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time;
        float s = sim.Scale, life = P("length");
        _path.Append(Retiring ? NoInput : f, f.Time, life);
        _path.Resample(_pts, Retiring ? (_path.Last ?? f.Head) : f.Head, f.Time, life, MathF.Max(0.75f, P("thickness") * s * 0.45f));
        if (Retiring && _path.Count <= 1) _pts.Clear();
        if (!Retiring)
        {
            float frost = P("frost");
            if (frost > 0)
            {
                _fernEmit.Walk(f, 30f * s / (0.3f + frost * sim.Density));
                foreach (var (pos, dir) in _fernEmit.Points)
                {
                    float side = Rand.Chance(0.5f) ? 1 : -1;
                    _ferns.Add(new Fern
                    {
                        Origin = pos, Angle = MathF.Atan2(dir.Y, dir.X) + side * Rand.Range(0.7f, 1.5f),
                        Length = Rand.Range(12f, 34f) * s * (0.6f + frost * 0.6f), Life = life * Rand.Range(0.8f, 1.1f), Seed = Rand.Next(),
                    });
                }
                if (_ferns.Count > 400) _ferns.RemoveRange(0, _ferns.Count - 400);
            }
            _emit.Walk(f, 16f * s / MathF.Max(0.05f, sim.Density));
            foreach (var (pos, dir) in _emit.Points)
            {
                if (Rand.Chance(P("shards") * 0.45f)) Spawn(ShardK, pos, sim);
                if (Rand.Chance(P("gravity") * 0.5f)) Spawn(Snow, pos, sim);
                if (Rand.Chance(P("sparkle") * 0.35f)) Spawn(Glint, pos, sim);
            }
        }
        for (int i = _ferns.Count - 1; i >= 0; i--)
        {
            var fe = _ferns[i]; fe.Age += dt;
            if (fe.Age >= fe.Life) _ferns.RemoveAt(i); else _ferns[i] = fe;
        }
        float grav = (40f + P("gravity") * 120f) * s;
        foreach (ref var p in _pool.Span)
        {
            p.Vel *= MathX.Damp(1.5f, dt);
            if (p.Kind != Glint) { p.Vel.Y += grav * dt; p.Vel.X += MathF.Sin(_time * 1.7f + p.Seed * 9) * 18f * s * dt; }
            p.Pos += p.Vel * dt; p.Rot += p.Spin * dt;
        }
        _pool.Age(dt);
    }

    private void Spawn(int kind, Vector2 pos, SimContext sim, Vector2 vel = default)
    {
        ref var p = ref _pool.Spawn(sim.ParticleBudget);
        float s = sim.Scale, size = P("size") * s;
        p.Kind = kind; p.Seed = Rand.Next(); p.Pos = pos + Rand.InCircle() * 6f * s;
        p.Vel = vel + Rand.InCircle() * 30f * s;
        p.Rot = Rand.Next() * MathX.Tau; p.Spin = Rand.Signed() * 2.2f;
        switch (kind)
        {
            case ShardK: p.Size = size * Rand.Range(0.6f, 1.3f); p.Life = P("length") * Rand.Range(0.5f, 0.9f); break;
            case Snow: p.Size = size * Rand.Range(0.5f, 0.9f); p.Life = P("length") * Rand.Range(0.7f, 1.2f); p.Spin *= 0.4f; break;
            default: p.Size = size * Rand.Range(1.2f, 2.2f); p.Life = Rand.Range(0.25f, 0.5f); p.Vel = Vector2.Zero; break;
        }
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float sc = BurstScale(sim, kind);
        int n = (int)(7 * sc);
        for (int i = 0; i < n; i++)
            _ferns.Add(new Fern { Origin = pos, Angle = i / (float)n * MathX.Tau + Rand.Signed() * 0.15f, Length = Rand.Range(26f, 50f) * sim.Scale * sc, Life = P("length"), Seed = Rand.Next() });
        for (int i = 0; i < 14 * sc; i++) Spawn(ShardK, pos, sim, (kind is BurstKind.WheelUp or BurstKind.WheelDown ? BurstDir(kind) : Rand.OnCircle()) * Rand.Range(80f, 260f) * sim.Scale);
        Spawn(Glint, pos, sim);
    }

    public override void Render(RenderContext rc)
    {
        float w = P("thickness") * rc.Scale;
        var bright = Palette.Sample(0f);
        // frost ferns
        foreach (var fe in _ferns)
        {
            float t = fe.Age / fe.Life;
            float grow = MathX.EaseOutCubic(MathX.Clamp01(fe.Age / 0.4f));
            float a = (1 - t) * 0.9f;
            var c = Palette.Sample(0.2f + 0.6f * t);
            var dir = MathX.FromAngle(fe.Angle);
            var tip = fe.Origin + dir * fe.Length * grow;
            float lw = MathF.Max(0.6f, w * 0.7f);
            rc.Line(fe.Origin, tip, lw, c, a);
            for (int b = 1; b <= 3; b++)
            {
                float frac = b * 0.24f;
                if (grow < frac) break;
                var bp = fe.Origin + dir * fe.Length * frac;
                float bl = fe.Length * (0.55f - frac * 0.45f) * MathX.Clamp01((grow - frac) / 0.3f);
                rc.Line(bp, bp + MathX.FromAngle(fe.Angle + 1.05f) * bl, lw * 0.8f, c, a * 0.85f);
                rc.Line(bp, bp + MathX.FromAngle(fe.Angle - 1.05f) * bl, lw * 0.8f, c, a * 0.85f);
            }
        }
        // the frost line itself
        int n = _pts.Count;
        for (int i = n - 1; i >= 0; i--)
        {
            var p = _pts[i];
            float t = p.T;
            var c = Palette.Sample(t * 0.8f);
            rc.Sprite(Tex.Disc, p.Pos, w * (1.2f - 0.6f * t), rc.Tint(c.Whiten(0.3f), 1 - t), 0, 1, Additive);
            if ((i % 6) == 0) rc.Sprite(Tex.Glow, p.Pos, w * 9f, rc.Tint(c, 0.08f * (1 - t)), 0, 1, Additive);
        }
        foreach (ref var p in _pool.Span)
        {
            float t = p.T;
            switch (p.Kind)
            {
                case ShardK:
                    float glint = MathF.Pow(MathF.Max(0, MathF.Sin(p.Rot * 2f)), 12f);
                    var sc = Palette.Sample(0.4f + 0.4f * p.Seed).Whiten(glint * 0.8f);
                    rc.Sprite(Tex.Shard, p.Pos, p.Size, rc.Tint(sc, (1 - t) * (0.65f + 0.35f * glint)), p.Rot, 1, Additive);
                    break;
                case Snow:
                    rc.Sprite(Tex.Snowflake, p.Pos, p.Size, rc.Tint(bright, (1 - t) * 0.9f), p.Rot, 1, Additive);
                    break;
                default:
                    float fl = MathF.Sin(MathF.PI * t);
                    rc.Sprite(Tex.Sparkle, p.Pos, p.Size * fl, rc.Tint(ColorF.White, fl), p.Rot * 0.1f, 1, true);
                    break;
            }
        }
    }
}

/// <summary>Smoke: textured vapour puffs that billow, curl and thin out.</summary>
public sealed class SmokeEffect : EffectBase
{
    private readonly ParticlePool _pool = new(1500);
    private readonly PathEmitter _emit = new();
    private float _time;

    public override bool IsEmpty => _pool.Count == 0;
    public override int ParticleCount => _pool.Count;

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time;
        float s = sim.Scale;
        if (!Retiring)
        {
            float size = P("size") * s;
            _emit.Walk(f, size * 0.18f / MathF.Max(0.05f, P("count") * sim.Density));
            foreach (var (pos, dir) in _emit.Points) Spawn(pos, f.Velocity * 0.22f + Rand.InCircle() * 20f * s, sim, 1);
        }
        float rise = P("rise") * 120f * s, turb = P("turbulence") * 120f * s;
        foreach (ref var p in _pool.Span)
        {
            p.Vel *= MathX.Damp(1.1f, dt);
            p.Vel.Y -= rise * dt;
            p.Vel += Noise.Curl(p.Pos.X * 0.004f, p.Pos.Y * 0.004f, _time * 0.25f + p.Seed) * turb * dt * 3f;
            p.Pos += p.Vel * dt;
            p.Rot += p.Spin * dt;
        }
        _pool.Age(dt);
    }

    private void Spawn(Vector2 pos, Vector2 vel, SimContext sim, float sizeK)
    {
        ref var p = ref _pool.Spawn(sim.ParticleBudget);
        p.Pos = pos + Rand.InCircle() * 4f * sim.Scale; p.Vel = vel;
        p.Size = P("size") * sim.Scale * Rand.Range(0.6f, 1.1f) * sizeK;
        p.Life = P("fade") * Rand.Range(0.6f, 1.15f);
        p.Rot = Rand.Next() * MathX.Tau; p.Spin = Rand.Signed() * 0.9f;
        p.Hue = Rand.Next(); p.Seed = Rand.Next() * 10f;
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        int n = (int)(14 * s);
        for (int i = 0; i < n; i++)
        {
            var d = kind is BurstKind.WheelUp or BurstKind.WheelDown ? BurstDir(kind) : MathX.FromAngle(i / (float)n * MathX.Tau);
            Spawn(pos, d * Rand.Range(90f, 200f) * sim.Scale, sim, 0.8f);
        }
    }

    public override void Render(RenderContext rc)
    {
        float op = P("opacity"), exp = P("expansion");
        foreach (ref var p in _pool.Span)
        {
            float t = p.T;
            float a = MathX.SmoothStep(0, 0.12f, t) * MathF.Pow(1 - t, 1.5f) * op;
            var c = PaletteColor(t, t, p.Hue, _time);
            rc.Sprite(Tex.Smoke, p.Pos, p.Size * (0.9f + exp * 1.4f * MathF.Sqrt(t)), Config.Blend == Model.LayerBlend.Luminous ? rc.Tint(c, a) : rc.Paint(c, a), p.Rot, 1, false);
        }
    }
}

/// <summary>Electricity: jagged bolts re-struck along the path, forked branches, arcs to the air, sparks.</summary>
public sealed class ElectricityEffect : EffectBase
{
    private sealed class Strike { public readonly List<(ID2D1PathGeometry geo, RectangleF bounds, float weight)> Bolts = new(); public float Age, Life; }
    private readonly TrailPath _path = new() { MinSpacing = 3f };
    private readonly List<TrailPoint> _pts = new(512);
    private readonly List<Strike> _strikes = new();
    private readonly ParticlePool _sparks = new(800);
    private readonly List<Vector2> _poly = new(256);
    private readonly List<Vector2> _tmp = new(256);
    private GpuContext? _gpu;
    private float _strikeTimer, _time, _scale = 1;

    public override bool IsEmpty => _strikes.Count == 0 && _sparks.Count == 0 && _pts.Count < 2;
    public override int ParticleCount => _sparks.Count;
    public override bool NeedsScratch => true;
    public override float BloomRadius => 8f;

    public override void CreateResources(GpuContext gpu) { _gpu = gpu; }

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time; _scale = sim.Scale;
        float life = P("length");
        _path.Append(Retiring ? NoInput : f, f.Time, life);
        _path.Resample(_pts, Retiring ? (_path.Last ?? f.Head) : f.Head, f.Time, life, 14f * sim.Scale, 200);
        if (Retiring && _path.Count <= 1) _pts.Clear();

        for (int i = _strikes.Count - 1; i >= 0; i--)
        {
            var st = _strikes[i]; st.Age += dt;
            if (st.Age >= st.Life) { foreach (var b in st.Bolts) b.geo.Dispose(); _strikes.RemoveAt(i); }
        }
        _strikeTimer -= dt;
        if (_strikeTimer <= 0 && _gpu != null && _pts.Count >= 2)
        {
            float rate = P("rate");
            _strikeTimer = 1f / MathF.Max(1, rate) * Rand.Range(0.7f, 1.3f);
            BuildStrike(f, sim, 1f);
        }
        foreach (ref var p in _sparks.Span)
        {
            p.Vel *= MathX.Damp(2.5f, dt);
            p.Vel.Y += 300f * sim.Scale * dt;
            p.Pos += p.Vel * dt;
        }
        _sparks.Age(dt);
    }

    private void BuildStrike(FrameInput f, SimContext sim, float power, Vector2? burstAt = null)
    {
        var st = new Strike { Life = MathF.Max(0.05f, 1.6f / MathF.Max(1, P("rate"))) + 0.03f };
        float chaos = P("chaos"), s = sim.Scale;
        if (burstAt is null)
        {
            // main bolt follows the remembered path from tail to head
            _poly.Clear();
            for (int i = _pts.Count - 1; i >= 0; i--) _poly.Add(_pts[i].Pos);
            AddJagged(st, _poly, chaos * 10f * s, 1f);
            // forks
            float branches = P("branches");
            for (int i = 1; i < _pts.Count - 1; i++)
            {
                if (!Rand.Chance(branches * 0.28f)) continue;
                var p = _pts[i];
                float ang = MathF.Atan2(-p.Dir.Y, -p.Dir.X) + (Rand.Chance(0.5f) ? 1 : -1) * Rand.Range(0.4f, 1.2f);
                AddBranch(st, p.Pos, ang, Rand.Range(14f, 46f) * s * (1 - p.T * 0.5f), chaos, 0.55f);
                if (Rand.Chance(0.5f * P("sparks"))) EmitSparks(p.Pos, 2, s);
            }
        }
        // arcs leap from the head into the air
        float reach = P("reach") * s * power;
        if (reach > 4)
        {
            var origin = burstAt ?? f.Head;
            int arcs = burstAt is null ? (Rand.Chance(0.6f) ? 1 : 2) : 7;
            for (int a = 0; a < arcs; a++)
            {
                float ang = burstAt is null ? Rand.Next() * MathX.Tau : a / (float)arcs * MathX.Tau + Rand.Signed() * 0.3f;
                AddBranch(st, origin, ang, reach * Rand.Range(0.5f, 1f), chaos, burstAt is null ? 0.6f : 0.85f);
            }
            if (burstAt is not null) EmitSparks(origin, 18, s);
        }
        if (st.Bolts.Count > 0) _strikes.Add(st);
    }

    private void AddBranch(Strike st, Vector2 from, float angle, float length, float chaos, float weight)
    {
        _poly.Clear();
        int steps = Math.Max(2, (int)(length / (8f * _scale)));
        var dir = MathX.FromAngle(angle);
        for (int i = 0; i <= steps; i++)
        {
            float u = i / (float)steps;
            var bend = MathX.Perp(dir) * MathF.Sin(u * MathF.PI) * length * 0.15f * Rand.Signed();
            _poly.Add(from + dir * length * u + bend * u);
        }
        AddJagged(st, _poly, chaos * 7f * _scale, weight);
    }

    /// <summary>Midpoint displacement: each pass splits segments and jitters the midpoint sideways.</summary>
    private void AddJagged(Strike st, List<Vector2> pts, float amplitude, float weight)
    {
        if (pts.Count < 2 || _gpu is null) return;
        for (int pass = 0; pass < 2; pass++)
        {
            _tmp.Clear();
            for (int i = 0; i < pts.Count - 1; i++)
            {
                var a = pts[i]; var b = pts[i + 1];
                var mid = (a + b) * 0.5f + MathX.Perp(MathX.SafeNormalize(b - a, Vector2.UnitX)) * Rand.Signed() * amplitude;
                _tmp.Add(a); _tmp.Add(mid);
            }
            _tmp.Add(pts[^1]);
            pts.Clear(); pts.AddRange(_tmp);
            amplitude *= 0.55f;
        }
        var geo = _gpu.D2DFactory.CreatePathGeometry();
        using (var sink = geo.Open())
        {
            sink.BeginFigure(pts[0], FigureBegin.Hollow);
            float x0 = pts[0].X, y0 = pts[0].Y, x1 = x0, y1 = y0;
            for (int i = 1; i < pts.Count; i++)
            {
                sink.AddLine(pts[i]);
                x0 = MathF.Min(x0, pts[i].X); y0 = MathF.Min(y0, pts[i].Y); x1 = MathF.Max(x1, pts[i].X); y1 = MathF.Max(y1, pts[i].Y);
            }
            sink.EndFigure(FigureEnd.Open);
            sink.Close();
            st.Bolts.Add((geo, new RectangleF(x0, y0, x1 - x0, y1 - y0), weight));
        }
    }

    private void EmitSparks(Vector2 at, int n, float s)
    {
        for (int i = 0; i < n; i++)
        {
            ref var p = ref _sparks.Spawn(800);
            p.Pos = at; p.Vel = Rand.OnCircle() * Rand.Range(120f, 420f) * s; p.Life = Rand.Range(0.15f, 0.4f); p.Size = Rand.Range(1.6f, 2.6f) * s;
        }
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        if (_gpu is null) return;
        BuildStrike(f, sim, 1.6f * BurstScale(sim, kind), pos);
    }

    public override void Render(RenderContext rc)
    {
        float w = P("thickness") * rc.Scale;
        var outer = Palette.Sample(0.85f);
        var mid = Palette.Sample(0.4f);
        var core = Palette.Sample(0f);
        foreach (var st in _strikes)
        {
            float t = st.Age / st.Life;
            float a = 1 - t * t;
            float flash = st.Age < 0.03f ? 1.3f : 1f;
            foreach (var (geo, bounds, weight) in st.Bolts)
            {
                rc.Geometry(geo, bounds, w * 5.5f * weight, outer, 0.16f * a);
                rc.Geometry(geo, bounds, w * 2.2f * weight, mid, 0.5f * a);
                rc.Geometry(geo, bounds, w * weight * flash, core.Whiten(0.6f), MathF.Min(1, a * 1.2f));
            }
        }
        foreach (ref var p in _sparks.Span)
        {
            float t = p.T;
            rc.Sprite(Tex.Streak, p.Pos, p.Size * 2.2f, rc.Tint(mid.Whiten(0.5f), 1 - t), MathF.Atan2(p.Vel.Y, p.Vel.X), MathF.Min(5, 1 + p.Vel.Length() / (100f * rc.Scale)), true);
        }
    }

    public override void Dispose()
    {
        foreach (var st in _strikes) foreach (var b in st.Bolts) b.geo.Dispose();
        _strikes.Clear();
    }
}

/// <summary>
/// Liquid: droplets are drawn as soft density blobs, then a threshold turns the summed field into
/// crisp merged shapes (metaballs) that are lit with diffuse shading and a specular highlight.
/// </summary>
public sealed class LiquidEffect : EffectBase
{
    private readonly ParticlePool _pool = new(2500);
    private readonly PathEmitter _emit = new();
    private TableTransfer? _threshold;
    private DistantDiffuse? _diffuse;
    private DistantSpecular? _specular;
    private ArithmeticComposite? _shade;
    private Composite? _specMask;
    private ColorMatrix? _specScale;
    private Composite? _sum;
    private float _time, _builtCohesion = -1;

    public override bool IsEmpty => _pool.Count == 0;
    public override int ParticleCount => _pool.Count;
    public override bool NeedsScratch => true;
    public override bool SupportsBloom => false;

    public override void CreateResources(GpuContext gpu)
    {
        var dc = gpu.DC;
        _threshold = new TableTransfer(dc) { RedDisable = true, GreenDisable = true, BlueDisable = true, ClampOutput = true };
        _diffuse = new DistantDiffuse(dc) { Azimuth = 225, Elevation = 50, DiffuseConstant = 1.0f, SurfaceScale = 4f };
        _specular = new DistantSpecular(dc) { Azimuth = 225, Elevation = 38, SpecularExponent = 24f, SpecularConstant = 0.9f, SurfaceScale = 5f };
        _shade = new ArithmeticComposite(dc) { ClampOutput = true };
        _specMask = new Composite(dc) { Mode = CompositeMode.SourceIn };
        _specScale = new ColorMatrix(dc) { AlphaMode = ColorMatrixAlphaMode.Straight };
        _sum = new Composite(dc) { Mode = CompositeMode.SourceOver };
        _builtCohesion = -1;
    }

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time;
        float s = sim.Scale;
        if (!Retiring)
        {
            float size = P("size") * s;
            _emit.Walk(f, size * 0.42f / MathF.Max(0.05f, P("count") * sim.Density));
            foreach (var (pos, dir) in _emit.Points) Spawn(pos, f.Velocity * 0.1f + Rand.InCircle() * 18f * s, size * Rand.Range(0.7f, 1.2f), sim);
        }
        float drip = P("gravity") * 320f * s, wobble = P("turbulence") * 60f * s;
        foreach (ref var p in _pool.Span)
        {
            p.Vel *= MathX.Damp(3f, dt);
            p.Vel.Y += drip * dt * MathX.SmoothStep(0.2f, 0.6f, p.T);
            if (wobble > 0) p.Vel += Noise.Curl(p.Pos.X * 0.01f, p.Pos.Y * 0.01f, _time * 0.8f + p.Seed) * wobble * dt * 3f;
            p.Pos += p.Vel * dt;
        }
        _pool.Age(dt);
    }

    private void Spawn(Vector2 pos, Vector2 vel, float size, SimContext sim)
    {
        ref var p = ref _pool.Spawn(sim.ParticleBudget);
        p.Pos = pos; p.Vel = vel; p.Size = size; p.Life = P("fade") * Rand.Range(0.75f, 1.2f); p.Hue = Rand.Next(); p.Seed = Rand.Next() * 10f;
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        int n = (int)(16 * s);
        for (int i = 0; i < n; i++)
            Spawn(pos, (kind is BurstKind.WheelUp or BurstKind.WheelDown ? BurstDir(kind) : Rand.OnCircle()) * Rand.Range(150f, 380f) * sim.Scale, P("size") * sim.Scale * Rand.Range(0.4f, 0.9f), sim);
        Spawn(pos, Vector2.Zero, P("size") * sim.Scale * 2.2f * s, sim);
    }

    public override void Render(RenderContext rc)
    {
        // density field: additive gaussian blobs. Colour/alpha ratio carries the palette colour.
        foreach (ref var p in _pool.Span)
        {
            float t = p.T;
            float grow = MathX.EaseOutCubic(MathX.Clamp01(p.Age / 0.15f));
            float size = p.Size * grow * (1 - MathX.SmoothStep(0.55f, 1f, t) * 0.85f);
            var c = PaletteColor(t, t, p.Hue, _time);
            rc.Sprite(Tex.Glow, p.Pos, size * 2.3f, new Color4(c.R, c.G, c.B, 0.75f), 0, 1, true);
        }
    }

    public override ID2D1Image? PostProcess(PostContext pc, ID2D1Image layer)
    {
        if (_threshold is null) return null;
        float cohesion = P("cohesion");
        if (MathF.Abs(cohesion - _builtCohesion) > 0.001f)
        {
            // steep alpha curve: below the iso level transparent, above it solid
            var table = new float[64];
            float iso = MathX.Lerp(0.55f, 0.25f, cohesion);
            for (int i = 0; i < table.Length; i++)
            {
                float x = i / (float)(table.Length - 1);
                table[i] = MathX.SmoothStep(iso - 0.04f, iso + 0.04f, x);
            }
            _threshold.AlphaTable = table;
            _builtCohesion = cohesion;
        }
        float metal = P("metallic");
        _threshold.SetInput(0, layer, true);
        _diffuse!.SurfaceScale = 4f * pc.Scale;
        _diffuse.SetInput(0, layer, true);
        _shade!.SetInput(0, _threshold.Out(), true);
        _shade.SetInput(1, _diffuse.Out(), true);
        // out = shape * (0.45 + 0.75*light)
        _shade.SetValue(0, new Vector4(0.75f * (0.4f + metal * 0.6f), 0.45f + (1 - metal) * 0.4f, 0, 0));
        _specular!.SurfaceScale = 5f * pc.Scale;
        _specular.SetInput(0, layer, true);
        _specMask!.SetInput(0, _threshold.Out(), true);
        _specMask.SetInput(1, _specular.Out(), true);
        float k = 0.35f + metal * 0.9f;
        _specScale!.Matrix = new Matrix5x4(k, 0, 0, 0, 0, k, 0, 0, 0, 0, k, 0, 0, 0, 0, k * 0.8f, 0, 0, 0, 0);
        _specScale.SetInput(0, _specMask.Out(), true);
        _sum!.SetInput(0, _shade.Out(), true);
        _sum.SetInput(1, _specScale.Out(), true);
        return _sum.Out();
    }

    public override void Dispose()
    {
        _threshold.DisposeWithOutput(); _diffuse.DisposeWithOutput(); _specular.DisposeWithOutput(); _shade.DisposeWithOutput();
        _specMask.DisposeWithOutput(); _specScale.DisposeWithOutput(); _sum.DisposeWithOutput();
    }
}

/// <summary>
/// Ink: pressure-sensitive brush stamps that spread while wet, displaced by a fixed noise field so
/// edges bleed organically like ink on paper, then fade as they dry.
/// </summary>
public sealed class InkEffect : EffectBase
{
    private const int Stroke = 0, Splat = 1;
    private readonly ParticlePool _pool = new(9000);
    private readonly PathEmitter _emit = new();
    private DisplacementMap? _disp;
    private Turbulence? _turb;
    private ID2D1Bitmap1? _noise;
    private int _noiseW, _noiseH;
    private GpuContext? _gpu;
    private float _time, _width;

    public override bool IsEmpty => _pool.Count == 0;
    public override int ParticleCount => _pool.Count;
    public override bool NeedsScratch => true;
    public override bool SupportsBloom => false;

    public override void CreateResources(GpuContext gpu)
    {
        _gpu = gpu;
        _disp = new DisplacementMap(gpu.DC) { XChannelSelect = ChannelSelector.R, YChannelSelect = ChannelSelector.G };
        _turb = new Turbulence(gpu.DC) { BaseFrequency = new Vector2(0.035f, 0.035f), NumOctaves = 3, Noise = TurbulenceNoise.FractalSum, Seed = 7 };
        _noise?.Dispose(); _noise = null;
    }

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time;
        float s = sim.Scale;
        float baseW = P("thickness") * s;
        float pressure = P("pressure");
        float target = baseW * (1 - pressure * 0.7f * MathX.Clamp01(f.SpeedNorm));
        _width = _width <= 0 ? target : MathX.Lerp(target, _width, MathX.Damp(14f, dt));
        if (!Retiring && f.Path.Count > 1)
        {
            _emit.Walk(f, MathF.Max(1.2f, _width * 0.22f), 2000);
            foreach (var (pos, dir) in _emit.Points)
            {
                ref var p = ref _pool.Spawn(sim.ParticleBudget * 3);
                p.Kind = Stroke; p.Pos = pos; p.Size = _width * Rand.Range(0.92f, 1.05f); p.Life = P("length") * Rand.Range(0.95f, 1.05f);
                p.Rot = MathF.Atan2(dir.Y, dir.X); p.Hue = Rand.Next() * 0.25f; p.Seed = Rand.Next();
                if (Rand.Chance(P("splatter") * 0.03f * (0.3f + f.SpeedNorm))) Splatter(pos + dir * _width, dir, 3, s);
            }
        }
        _pool.Age(dt);
    }

    private void Splatter(Vector2 at, Vector2 dir, int n, float s)
    {
        for (int i = 0; i < n; i++)
        {
            ref var p = ref _pool.Spawn(9000);
            p.Kind = Splat;
            p.Pos = at + (dir * Rand.Range(4f, 26f) + Rand.InCircle() * 14f) * s;
            p.Size = Rand.Range(2f, 7f) * s * (0.5f + P("thickness") / 20f);
            p.Life = P("length") * Rand.Range(0.8f, 1.1f);
            p.Rot = Rand.Next() * MathX.Tau; p.Hue = Rand.Next() * 0.5f; p.Seed = Rand.Next();
        }
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        ref var p = ref _pool.Spawn(9000);
        p.Kind = Splat; p.Pos = pos; p.Size = P("thickness") * sim.Scale * 2.6f * s; p.Life = P("length"); p.Rot = Rand.Next() * MathX.Tau;
        for (int i = 0; i < 6 * s; i++) Splatter(pos, Rand.OnCircle(), 2, sim.Scale);
    }

    public override void Render(RenderContext rc)
    {
        float spread = P("spread");
        foreach (ref var p in _pool.Span)
        {
            float t = p.T;
            // ink keeps spreading while wet, then dries and fades
            float wet = MathX.EaseOutCubic(MathX.Clamp01(p.Age / 0.7f));
            float size = p.Size * (1 + spread * 0.45f * wet);
            float a = 1 - MathX.SmoothStep(0.55f, 1f, t);
            var c = PaletteColor(p.Hue, t, p.Hue, _time);
            var tint = Config.Blend == Model.LayerBlend.Luminous ? rc.Tint(c, a * 0.9f) : rc.Paint(c, a * 0.9f);
            rc.Sprite(p.Kind == Stroke ? Tex.Disc : Tex.InkBlot, p.Pos, size, tint, p.Rot, 1, false);
        }
    }

    public override ID2D1Image? PostProcess(PostContext pc, ID2D1Image layer)
    {
        if (_disp is null || _gpu is null) return null;
        float bleed = P("bleed");
        if (bleed <= 0.01f) return null;
        var size = _gpu.DC.PixelSize;
        if (_noise is null || size.Width > _noiseW || size.Height > _noiseH)
        {
            // bake the paper noise once, at the largest target seen; smaller monitors reuse its
            // top-left region (re-baking per monitor size every frame was a measurable cost)
            _noise?.Dispose();
            _noiseW = Math.Max(_noiseW, size.Width); _noiseH = Math.Max(_noiseH, size.Height);
            _noise = _gpu.CreateTargetBitmap(_noiseW, _noiseH);
            var prev = _gpu.DC.Target;
            var prevXf = _gpu.DC.Transform;
            _gpu.DC.Target = _noise;
            _gpu.DC.Transform = Matrix3x2.Identity;
            _turb!.Size = new Vector2(_noiseW, _noiseH);
            _gpu.DC.Clear(new Color4(0.5f, 0.5f, 0.5f, 1));
            _gpu.DC.DrawImage(_turb.Out(), InterpolationMode.Linear, CompositeMode.SourceOver);
            _gpu.DC.Target = prev;
            _gpu.DC.Transform = prevXf;
            prev?.Dispose();
        }
        _disp.Scale = bleed * 16f * pc.Scale;
        _disp.SetInput(0, layer, true);
        _disp.SetInput(1, _noise, true);
        return _disp.Out();
    }

    public override void Dispose()
    {
        _disp.DisposeWithOutput(); _turb.DisposeWithOutput(); _noise?.Dispose();
    }
}
