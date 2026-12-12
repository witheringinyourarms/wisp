using System.Numerics;
using Wisp.Engine.Core;
using Wisp.Engine.Input;
using Wisp.Engine.Rendering;

namespace Wisp.Engine.Effects;

/// <summary>Particles: soft points that inherit motion, disperse, drift on turbulence and fade.</summary>
public sealed class ParticlesEffect : EffectBase
{
    private readonly ParticlePool _pool = new(6000);
    private readonly PathEmitter _emit = new();
    private float _time;

    public override bool IsEmpty => _pool.Count == 0;
    public override int ParticleCount => _pool.Count;

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time;
        float scale = sim.Scale;
        if (!Retiring)
        {
            float spacing = 3.6f * scale / MathF.Max(0.05f, P("count") * sim.Density * SpeedFactor(f, sim, P("speedResponse")));
            _emit.Walk(f, spacing);
            foreach (var (pos, dir) in _emit.Points) Spawn(pos, dir, f, sim, 1f);
        }
        float drag = P("drag") * 3.2f, grav = P("gravity") * 520f * scale, turb = P("turbulence") * 190f * scale;
        float keep = MathX.Damp(drag, dt);
        var span = _pool.Span;
        for (int i = 0; i < span.Length; i++)
        {
            ref var p = ref span[i];
            p.Vel *= keep;
            p.Vel.Y += grav * dt;
            if (turb > 0) p.Vel += Noise.Curl(p.Pos.X * 0.004f, p.Pos.Y * 0.004f, _time * 0.35f + p.Seed) * turb * dt * 4f;
            p.Pos += p.Vel * dt;
        }
        _pool.Age(dt);
    }

    private void Spawn(Vector2 pos, Vector2 dir, FrameInput f, SimContext sim, float energy)
    {
        ref var p = ref _pool.Spawn(sim.ParticleBudget);
        float disp = P("dispersion");
        p.Pos = pos + Rand.InCircle() * 3f * sim.Scale;
        p.Vel = f.Velocity * (0.32f * P("speedResponse")) + Rand.InCircle() * (20f + disp * 190f) * sim.Scale * energy;
        p.Life = P("fade") * Rand.Range(0.55f, 1.15f);
        p.Size = P("size") * sim.Scale * Rand.Range(0.55f, 1.25f);
        p.Hue = Rand.Next();
        p.Seed = Rand.Next() * 10f;
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        int n = (int)(46 * s * MathF.Max(0.4f, sim.Density));
        for (int i = 0; i < n; i++)
        {
            ref var p = ref _pool.Spawn(sim.ParticleBudget);
            var d = kind is BurstKind.WheelUp or BurstKind.WheelDown ? BurstDir(kind) : Rand.OnCircle();
            p.Pos = pos;
            p.Vel = d * Rand.Range(120f, 520f) * sim.Scale * (kind == BurstKind.DoubleClick ? 1.3f : 1f);
            p.Life = P("fade") * Rand.Range(0.5f, 1.1f);
            p.Size = P("size") * sim.Scale * Rand.Range(0.6f, 1.4f);
            p.Hue = kind == BurstKind.RightClick ? 1 - Rand.Next() * 0.3f : Rand.Next();
            p.Seed = Rand.Next() * 10f;
        }
    }

    public override void Render(RenderContext rc)
    {
        bool add = Additive;
        foreach (ref var p in _pool.Span)
        {
            float t = p.T;
            var c = PaletteColor(t, t, p.Hue, _time + p.Seed);
            float a = MathF.Pow(1 - t, 1.3f) * MathX.SmoothStep(0, 0.06f, t + 0.02f);
            float size = p.Size * (1 - 0.55f * t);
            rc.Sprite(Tex.Glow, p.Pos, size * 4f, rc.Tint(c, a * 0.22f), 0, 1, add);
            rc.Sprite(Tex.Soft, p.Pos, size * 1.7f, rc.Tint(c, a), 0, 1, add);
            rc.Sprite(Tex.Disc, p.Pos, size * 0.6f, rc.Tint(c.Whiten(0.5f), a), 0, 1, add);
        }
    }
}

/// <summary>Magic: twinkling 4-point stars, flickering glitter and soft orbs.</summary>
public sealed class MagicEffect : EffectBase
{
    private const int Star = 0, Glitter = 1, Orb = 2;
    private readonly ParticlePool _pool = new(4000);
    private readonly PathEmitter _emit = new();
    private float _time;

    public override bool IsEmpty => _pool.Count == 0;
    public override int ParticleCount => _pool.Count;

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time;
        if (!Retiring)
        {
            float spacing = 5f * sim.Scale / MathF.Max(0.05f, P("count") * sim.Density * SpeedFactor(f, sim, 0.5f));
            _emit.Walk(f, spacing);
            foreach (var (pos, dir) in _emit.Points)
            {
                float r = Rand.Next();
                float orbs = P("orbs");
                int kind = r < 0.38f ? Star : r < 0.38f + 0.5f * (1 - orbs * 0.5f) ? Glitter : (Rand.Chance(orbs) ? Orb : Glitter);
                Spawn(kind, pos, f.Velocity * 0.12f, sim, 1);
            }
        }
        float grav = P("gravity") * 260f * sim.Scale;
        float keep = MathX.Damp(1.6f, dt);
        foreach (ref var p in _pool.Span)
        {
            p.Vel *= keep;
            p.Vel.Y += grav * dt * (p.Kind == Orb ? 0.25f : 1f);
            if (p.Kind == Orb) p.Vel += Noise.Curl(p.Pos.X * 0.005f, p.Pos.Y * 0.005f, _time * 0.3f) * 60f * sim.Scale * dt;
            p.Pos += p.Vel * dt;
            p.Rot += p.Spin * dt;
        }
        _pool.Age(dt);
    }

    private void Spawn(int kind, Vector2 pos, Vector2 inherit, SimContext sim, float energy)
    {
        ref var p = ref _pool.Spawn(sim.ParticleBudget);
        float disp = P("dispersion");
        p.Kind = kind;
        p.Pos = pos + Rand.InCircle() * (4f + disp * 16f) * sim.Scale;
        p.Vel = inherit + Rand.InCircle() * (15f + disp * 110f) * sim.Scale * energy;
        float size = P("size") * sim.Scale;
        p.Size = kind switch { Star => size * Rand.Range(0.6f, 1.3f), Glitter => size * Rand.Range(0.22f, 0.42f), _ => size * Rand.Range(0.9f, 1.8f) };
        p.Life = P("fade") * Rand.Range(0.6f, 1.2f) * (kind == Orb ? 1.4f : 1f);
        p.Hue = Rand.Next();
        p.Seed = Rand.Next() * 100f;
        p.A = Rand.Range(5f, 14f); // twinkle frequency
        p.Rot = Rand.Next() * 0.5f;
        p.Spin = Rand.Signed() * 1.2f;
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        int n = (int)(28 * s);
        for (int i = 0; i < n; i++)
        {
            var d = kind is BurstKind.WheelUp or BurstKind.WheelDown ? BurstDir(kind) : Rand.OnCircle();
            Spawn(i % 3 == 0 ? Star : i % 3 == 1 ? Glitter : Orb, pos, d * Rand.Range(80f, 340f) * sim.Scale, sim, 0.4f);
        }
        ref var big = ref _pool.Spawn(sim.ParticleBudget);
        big.Kind = Star; big.Pos = pos; big.Size = P("size") * sim.Scale * 3.2f * s; big.Life = 0.45f; big.Hue = 0.1f; big.A = 0; big.Seed = 0;
    }

    public override void Render(RenderContext rc)
    {
        bool add = Additive;
        float twinkle = P("twinkle");
        foreach (ref var p in _pool.Span)
        {
            float t = p.T;
            var c = PaletteColor(t, t, p.Hue, _time);
            float life = MathF.Pow(1 - t, 1.1f) * MathX.SmoothStep(0, 0.08f, t + 0.01f);
            float tw = 1 - twinkle * (0.5f + 0.5f * MathF.Sin(_time * p.A + p.Seed));
            switch (p.Kind)
            {
                case Star:
                    float sz = p.Size * (0.55f + 0.45f * tw) * (1 - 0.4f * t);
                    rc.Sprite(Tex.Sparkle, p.Pos, sz * 2.6f, rc.Tint(c.Whiten(0.35f), life * (0.55f + 0.45f * tw)), p.Rot, 1, add);
                    break;
                case Glitter:
                    float on = MathF.Sin(_time * p.A * 2.3f + p.Seed) > (twinkle - 0.5f) ? 1 : 0.15f;
                    rc.Sprite(Tex.Disc, p.Pos, p.Size, rc.Tint(c.Whiten(0.6f), life * on), 0, 1, add);
                    rc.Sprite(Tex.Glow, p.Pos, p.Size * 5f, rc.Tint(c, life * on * 0.4f), 0, 1, add);
                    break;
                default:
                    rc.Sprite(Tex.Glow, p.Pos, p.Size * 3f, rc.Tint(c, life * 0.7f), 0, 1, add);
                    rc.Sprite(Tex.Soft, p.Pos, p.Size * 0.7f, rc.Tint(c.Whiten(0.4f), life * 0.55f), 0, 1, add);
                    break;
            }
        }
    }
}

/// <summary>Shapes: stars, hearts and symbols that pop in with a spring, spin and tumble.</summary>
public sealed class ShapesEffect : EffectBase
{
    private static readonly Tex[] ShapeTex = { Tex.Star, Tex.Heart, Tex.Disc, Tex.Square, Tex.Triangle, Tex.Diamond, Tex.Hexagon, Tex.Cross, Tex.Moon, Tex.Flower };
    private readonly ParticlePool _pool = new(3000);
    private readonly PathEmitter _emit = new();
    private float _time;

    public override bool IsEmpty => _pool.Count == 0;
    public override int ParticleCount => _pool.Count;

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time;
        if (!Retiring)
        {
            float spacing = 15f * sim.Scale / MathF.Max(0.05f, P("count") * sim.Density * SpeedFactor(f, sim, 0.5f));
            _emit.Walk(f, spacing);
            foreach (var (pos, dir) in _emit.Points) Spawn(pos, f.Velocity * 0.15f + Rand.InCircle() * P("dispersion") * 160f * sim.Scale, sim);
        }
        float grav = P("gravity") * 620f * sim.Scale;
        float keep = MathX.Damp(1.2f, dt);
        foreach (ref var p in _pool.Span)
        {
            p.Vel *= keep;
            p.Vel.Y += grav * dt;
            p.Pos += p.Vel * dt;
            p.Rot += p.Spin * dt;
        }
        _pool.Age(dt);
    }

    private void Spawn(Vector2 pos, Vector2 vel, SimContext sim)
    {
        ref var p = ref _pool.Spawn(sim.ParticleBudget);
        int choice = Config.GetChoice("shape");
        p.Kind = choice >= ShapeTex.Length ? Rand.Int(ShapeTex.Length) : choice;
        p.Pos = pos;
        p.Vel = vel;
        p.Size = P("size") * sim.Scale * Rand.Range(0.6f, 1.25f);
        p.Life = P("fade") * Rand.Range(0.7f, 1.2f);
        p.Hue = Rand.Next();
        p.Rot = Rand.Signed() * 0.6f;
        p.Spin = Rand.Signed() * P("spin") * 7f;
        p.Seed = Rand.Next();
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        int n = (int)(16 * s);
        for (int i = 0; i < n; i++)
        {
            var d = kind is BurstKind.WheelUp or BurstKind.WheelDown ? BurstDir(kind) : MathX.FromAngle(i / (float)n * MathX.Tau + Rand.Signed() * 0.2f);
            Spawn(pos, d * Rand.Range(200f, 480f) * sim.Scale - new Vector2(0, 120f * sim.Scale), sim);
        }
    }

    public override void Render(RenderContext rc)
    {
        float pop = P("pop");
        bool add = Additive;
        foreach (ref var p in _pool.Span)
        {
            float t = p.T;
            float appear = MathX.Clamp01(p.Age / 0.28f);
            float sc = pop > 0 ? MathX.Lerp(MathX.EaseOutCubic(appear), MathX.EaseOutBack(appear, 2.6f), pop) : 1;
            float shrink = 1 - MathX.SmoothStep(0.65f, 1f, t);
            var c = PaletteColor(t, t, p.Hue, _time);
            float a = MathX.SmoothStep(1f, 0.7f, t);
            var tex = ShapeTex[p.Kind];
            float size = p.Size * sc * shrink;
            rc.Sprite(Tex.Glow, p.Pos, size * 2.2f, rc.Glow(c, a * 0.18f, 0.8f), 0, 1, true);
            rc.Sprite(tex, p.Pos, size, rc.Tint(c, a), p.Rot, 1, add);
        }
    }
}

/// <summary>Bubbles: iridescent soap bubbles that wobble upward, merge on contact and pop.</summary>
public sealed class BubblesEffect : EffectBase
{
    private const int Bubble = 0, PopRing = 1, Droplet = 2;
    private readonly ParticlePool _pool = new(1600);
    private readonly PathEmitter _emit = new();
    private float _time;

    public override bool IsEmpty => _pool.Count == 0;
    public override int ParticleCount => _pool.Count;

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time;
        if (!Retiring)
        {
            float spacing = 30f * sim.Scale / MathF.Max(0.05f, P("count") * sim.Density * SpeedFactor(f, sim, 0.4f));
            _emit.Walk(f, spacing);
            foreach (var (pos, dir) in _emit.Points) SpawnBubble(pos, f.Velocity * 0.1f + Rand.InCircle() * 30f * sim.Scale, P("size") * sim.Scale * Rand.Range(0.45f, 1.3f), sim);
        }
        float rise = P("rise") * 140f * sim.Scale, wob = P("wobble");
        float keep = MathX.Damp(1.4f, dt);
        var span = _pool.Span;
        for (int i = 0; i < span.Length; i++)
        {
            ref var p = ref span[i];
            if (p.Kind == Bubble)
            {
                p.Vel *= keep;
                p.Vel.Y -= rise * dt * (1.3f - MathF.Min(1, p.Size / (60f * sim.Scale)));
                p.Vel.X += MathF.Sin(_time * 2.2f + p.Seed * 6f) * wob * 60f * sim.Scale * dt;
            }
            else if (p.Kind == Droplet) p.Vel.Y += 600f * sim.Scale * dt;
            p.Pos += p.Vel * dt;
        }
        if (On("merge")) Merge(span, sim);
        // pop: bubbles that reach the end of life burst into a ring and droplets
        bool pop = On("pop");
        for (int i = _pool.Count - 1; i >= 0; i--)
        {
            ref var p = ref _pool[i];
            p.Age += dt;
            if (p.Age < p.Life) continue;
            if (p.Kind == Bubble && pop) { var pos = p.Pos; float size = p.Size; float hue = p.Hue; _pool.RemoveAt(i); Pop(pos, size, hue, sim); }
            else _pool.RemoveAt(i);
        }
    }

    private void Merge(Span<Particle> span, SimContext sim)
    {
        int n = Math.Min(span.Length, 260);
        for (int i = 0; i < n; i++)
        {
            ref var a = ref span[i];
            if (a.Kind != Bubble || a.Age < 0.15f || a.Life <= 0) continue;
            for (int j = i + 1; j < n; j++)
            {
                ref var b = ref span[j];
                if (b.Kind != Bubble || b.Age < 0.15f || b.Life <= 0) continue;
                float ra = a.Size * 0.5f, rb = b.Size * 0.5f;
                float d2 = Vector2.DistanceSquared(a.Pos, b.Pos);
                float lim = (ra + rb) * 0.62f;
                if (d2 > lim * lim) continue;
                // conserve area; the merged bubble takes the larger one's identity
                float area = ra * ra + rb * rb;
                float wa = ra * ra / area;
                a.Pos = a.Pos * wa + b.Pos * (1 - wa);
                a.Vel = a.Vel * wa + b.Vel * (1 - wa);
                a.Size = MathF.Min(MathF.Sqrt(area) * 2f, 110f * sim.Scale);
                a.Life = MathF.Max(a.Life, a.Age + (b.Life - b.Age)) + 0.2f;
                a.B = 1f; // jiggle from the merge
                b.Kind = -1; b.Life = 0; b.Age = 1; // dies this frame without popping
            }
        }
    }

    private void SpawnBubble(Vector2 pos, Vector2 vel, float size, SimContext sim)
    {
        ref var p = ref _pool.Spawn(sim.ParticleBudget);
        p.Kind = Bubble; p.Pos = pos; p.Vel = vel; p.Size = size;
        p.Life = P("fade") * Rand.Range(0.6f, 1.25f);
        p.Hue = Rand.Next(); p.Seed = Rand.Next(); p.Rot = Rand.Next() * MathX.Tau;
    }

    private void Pop(Vector2 pos, float size, float hue, SimContext sim)
    {
        ref var r = ref _pool.Spawn(sim.ParticleBudget);
        r.Kind = PopRing; r.Pos = pos; r.Size = size; r.Life = 0.28f; r.Hue = hue;
        int n = 5 + (int)(size / (8f * sim.Scale));
        for (int k = 0; k < n; k++)
        {
            ref var d = ref _pool.Spawn(sim.ParticleBudget);
            d.Kind = Droplet; d.Pos = pos + Rand.OnCircle() * size * 0.45f; d.Vel = Rand.OnCircle() * Rand.Range(60f, 220f) * sim.Scale;
            d.Size = Rand.Range(1.5f, 3.2f) * sim.Scale; d.Life = Rand.Range(0.25f, 0.5f); d.Hue = hue;
        }
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        // pop nearby bubbles first, then release a fresh cluster
        for (int i = _pool.Count - 1; i >= 0; i--)
        {
            ref var p = ref _pool[i];
            if (p.Kind == Bubble && Vector2.Distance(p.Pos, pos) < 70f * sim.Scale * s) { p.Age = p.Life; }
        }
        int n = (int)(8 * s);
        for (int i = 0; i < n; i++)
            SpawnBubble(pos + Rand.InCircle() * 10f * sim.Scale, (kind is BurstKind.WheelUp or BurstKind.WheelDown ? BurstDir(kind) : Rand.OnCircle()) * Rand.Range(60f, 220f) * sim.Scale,
                P("size") * sim.Scale * Rand.Range(0.4f, 1.1f), sim);
    }

    public override void Render(RenderContext rc)
    {
        float irid = P("iridescence");
        foreach (ref var p in _pool.Span)
        {
            float t = p.T;
            switch (p.Kind)
            {
                case Bubble:
                {
                    float appear = MathX.EaseOutBack(MathX.Clamp01(p.Age / 0.3f), 2f);
                    float jiggle = 1 + 0.07f * MathF.Sin(_time * 9f + p.Seed * 20f) + 0.12f * p.B * MathF.Sin(p.Age * 30f) * MathF.Exp(-p.Age * 4f);
                    float size = p.Size * appear;
                    var baseC = Palette.Sample(p.Hue);
                    var iriC = Palette.SampleWrapped(p.Hue + _time * 0.15f + MathF.Sin(p.Seed * 10 + _time) * 0.2f);
                    var c = ColorF.Lerp(baseC, iriC, irid);
                    float a = MathX.SmoothStep(1f, 0.85f, t) * 0.9f;
                    rc.Sprite(Tex.Glow, p.Pos, size * 1.25f, rc.Glow(c, a * 0.14f, 0.8f), 0, 1, true);
                    rc.Sprite(Tex.Bubble, p.Pos, size, rc.Glow(c, a * 1.15f, 0.45f), _time * 0.4f + p.Rot, jiggle);
                    rc.Sprite(Tex.BubbleShine, p.Pos, size * 0.92f, rc.Glow(ColorF.White, a * 0.85f, 0.6f), 0, 1);
                    break;
                }
                case PopRing:
                    rc.Sprite(Tex.Ring, p.Pos, p.Size * (1 + t * 0.8f), rc.Glow(Palette.Sample(p.Hue).Whiten(0.5f), (1 - t) * 0.8f, 0.6f));
                    break;
                default:
                    rc.Sprite(Tex.Disc, p.Pos, p.Size, rc.Glow(Palette.Sample(p.Hue).Whiten(0.4f), 1 - t, 0.5f));
                    break;
            }
        }
    }
}

/// <summary>Cosmic: stardust, nebula clouds and motes pulled into orbit around the cursor.</summary>
public sealed class CosmicEffect : EffectBase
{
    private const int Dust = 0, Nebula = 1, StarK = 2, Orbiter = 3;
    private readonly ParticlePool _pool = new(5000);
    private readonly PathEmitter _emit = new();
    private Vector2 _cursor;
    private float _time, _nebulaCarry;

    public override bool IsEmpty => _pool.Count == 0;
    public override int ParticleCount => _pool.Count;
    public override float BloomRadius => 12f;

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time; _cursor = f.Cursor;
        float scale = sim.Scale;
        if (!Retiring)
        {
            float k = P("count") * sim.Density * SpeedFactor(f, sim, 0.5f);
            _emit.Walk(f, 3.5f * scale / MathF.Max(0.05f, k));
            foreach (var (pos, dir) in _emit.Points)
            {
                float r = Rand.Next();
                int kind = r < 0.62f ? Dust : r < 0.62f + 0.25f * P("orbit") ? Orbiter : r < 0.95f ? Dust : (Rand.Chance(P("stars")) ? StarK : Dust);
                Spawn(kind, pos, f.Velocity * 0.1f, sim);
            }
            _nebulaCarry += f.PathLength * P("nebula") * k / (26f * scale);
            while (_nebulaCarry >= 1f) { _nebulaCarry -= 1f; Spawn(Nebula, f.Cursor + Rand.InCircle() * 10f * scale, f.Velocity * 0.05f, sim); }
        }
        float orbit = P("orbit") * 2400f * scale, turb = P("turbulence") * 90f * scale;
        foreach (ref var p in _pool.Span)
        {
            if (p.Kind == Orbiter && orbit > 0)
            {
                var d = _cursor - p.Pos;
                float dist = MathF.Max(12f * scale, d.Length());
                // inverse-distance pull plus damping keeps motes circling instead of escaping
                p.Vel += d / dist * (orbit * dt) * MathF.Min(1, 140f * scale / dist);
                p.Vel *= MathX.Damp(0.9f, dt);
            }
            else p.Vel *= MathX.Damp(p.Kind == Nebula ? 0.8f : 1.3f, dt);
            if (turb > 0) p.Vel += Noise.Curl(p.Pos.X * 0.003f, p.Pos.Y * 0.003f, _time * 0.2f + p.Seed) * turb * dt * 3f;
            p.Pos += p.Vel * dt;
            p.Rot += p.Spin * dt;
        }
        _pool.Age(dt);
    }

    private void Spawn(int kind, Vector2 pos, Vector2 inherit, SimContext sim)
    {
        ref var p = ref _pool.Spawn(sim.ParticleBudget);
        float s = sim.Scale;
        p.Kind = kind;
        p.Pos = pos + Rand.InCircle() * (kind == Nebula ? 18f : 10f) * s;
        p.Hue = Rand.Next();
        p.Seed = Rand.Next() * 50f;
        float fade = P("fade");
        switch (kind)
        {
            case Dust: p.Vel = inherit + Rand.InCircle() * 40f * s; p.Size = P("size") * s * Rand.Range(0.5f, 1.4f); p.Life = fade * Rand.Range(0.5f, 1.2f); p.A = Rand.Range(3f, 9f); break;
            case Nebula: p.Vel = inherit + Rand.InCircle() * 12f * s; p.Size = Rand.Range(60f, 140f) * s; p.Life = fade * Rand.Range(0.9f, 1.4f); p.Rot = Rand.Next() * MathX.Tau; p.Spin = Rand.Signed() * 0.3f; break;
            case StarK: p.Vel = inherit * 0.5f + Rand.InCircle() * 20f * s; p.Size = Rand.Range(10f, 22f) * s; p.Life = fade * Rand.Range(0.4f, 0.8f); p.Rot = Rand.Signed() * 0.4f; p.Spin = Rand.Signed() * 0.6f; break;
            default:
                var tangent = MathX.Perp(MathX.SafeNormalize(pos - _cursor, Rand.OnCircle()));
                p.Vel = inherit + tangent * Rand.Range(120f, 260f) * s * (Rand.Chance(0.5f) ? 1 : -1);
                p.Size = P("size") * s * Rand.Range(0.7f, 1.5f); p.Life = fade * Rand.Range(0.7f, 1.3f); p.A = Rand.Range(3f, 9f);
                break;
        }
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        int n = (int)(36 * s);
        for (int i = 0; i < n; i++)
        {
            Spawn(i % 4 == 0 ? Orbiter : Dust, pos, Rand.OnCircle() * Rand.Range(150f, 420f) * sim.Scale, sim);
        }
        Spawn(Nebula, pos, Vector2.Zero, sim);
        Spawn(StarK, pos, Vector2.Zero, sim);
    }

    public override void Render(RenderContext rc)
    {
        bool add = Additive;
        float stars = P("stars");
        // nebula first so dust sits on top
        foreach (ref var p in _pool.Span)
        {
            if (p.Kind != Nebula) continue;
            float t = p.T;
            float a = MathX.SmoothStep(0, 0.25f, t) * (1 - t) * 0.15f;
            var c = PaletteColor(t, t, p.Hue, _time);
            rc.Sprite(Tex.Glow, p.Pos, p.Size * (0.8f + 0.7f * t), rc.Tint(c, a), p.Rot, 1, add);
        }
        foreach (ref var p in _pool.Span)
        {
            if (p.Kind == Nebula) continue;
            float t = p.T;
            var c = PaletteColor(t, t, p.Hue, _time);
            float life = (1 - t) * MathX.SmoothStep(0, 0.1f, t + 0.02f);
            if (p.Kind == StarK)
            {
                float flash = MathF.Sin(MathF.PI * MathX.Clamp01(t * 1.2f));
                rc.Sprite(Tex.Sparkle, p.Pos, p.Size * (0.6f + 0.6f * flash) * (0.6f + 0.4f * stars), rc.Tint(c.Whiten(0.6f), flash), p.Rot, 1, add);
                continue;
            }
            float tw = 0.65f + 0.35f * MathF.Sin(_time * p.A + p.Seed);
            rc.Sprite(Tex.Disc, p.Pos, p.Size, rc.Tint(c.Whiten(0.55f), life * tw), 0, 1, add);
            rc.Sprite(Tex.Glow, p.Pos, p.Size * 6f, rc.Tint(c, life * 0.45f * tw), 0, 1, add);
        }
    }
}
