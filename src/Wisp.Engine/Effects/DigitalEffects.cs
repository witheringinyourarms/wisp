using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.Mathematics;
using Wisp.Engine.Core;
using Wisp.Engine.Input;
using Wisp.Engine.Rendering;

namespace Wisp.Engine.Effects;

/// <summary>Digital: grid-snapped pixel fragments, flickering glitch bars and RGB channel split.</summary>
public sealed class DigitalEffect : EffectBase
{
    private const int Block = 0, Bar = 1;
    private readonly ParticlePool _pool = new(4000);
    private readonly PathEmitter _emit = new();
    private float _time, _glitchTimer;
    private Vector2 _glitchOffset;

    public override bool IsEmpty => _pool.Count == 0;
    public override int ParticleCount => _pool.Count;
    public override bool SupportsBloom => false;

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time;
        float s = sim.Scale, px = P("size") * s;
        if (!Retiring)
        {
            _emit.Walk(f, px * 0.9f / MathF.Max(0.05f, P("count") * sim.Density * SpeedFactor(f, sim, P("speedResponse"))));
            foreach (var (pos, dir) in _emit.Points)
            {
                // a cluster of 1–3 blocks around each step, like a corrupted brush
                int n = 1 + Rand.Int(3);
                for (int i = 0; i < n; i++) Spawn(Block, pos + Rand.InCircle() * px * 2.2f, Rand.InCircle() * 25f * s, sim);
                if (Rand.Chance(P("glitch") * 0.04f)) Spawn(Bar, pos, Vector2.Zero, sim);
            }
        }
        // the whole layer jumps now and then, like a dropped frame
        _glitchTimer -= dt;
        if (_glitchTimer <= 0)
        {
            float g = P("glitch");
            _glitchOffset = Rand.Chance(g * 0.6f) ? new Vector2(Rand.Signed() * px * 2f, 0) : Vector2.Zero;
            _glitchTimer = Rand.Range(0.04f, 0.18f);
        }
        foreach (ref var p in _pool.Span)
        {
            p.Vel *= MathX.Damp(4f, dt);
            p.Pos += p.Vel * dt;
            // blocks flicker between on and off states
            p.A -= dt;
            if (p.A <= 0) { p.B = Rand.Chance(0.75f + 0.2f * (1 - P("glitch"))) ? 1 : 0; p.A = Rand.Range(0.03f, 0.12f); }
        }
        _pool.Age(dt);
    }

    private void Spawn(int kind, Vector2 pos, Vector2 vel, SimContext sim)
    {
        ref var p = ref _pool.Spawn(sim.ParticleBudget);
        float px = P("size") * sim.Scale;
        p.Kind = kind; p.Pos = pos; p.Vel = vel; p.Hue = Rand.Next(); p.Seed = Rand.Next(); p.B = 1;
        if (kind == Block) { p.Size = px * (Rand.Chance(0.2f) ? 2 : 1); p.Life = P("fade") * Rand.Range(0.5f, 1.2f); }
        else { p.Size = px * Rand.Range(0.6f, 1.4f); p.A = 0; p.Life = Rand.Range(0.08f, 0.25f); p.Rot = Rand.Range(4f, 16f); }
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind), px = P("size") * sim.Scale;
        // a square of pixels that explodes outward in grid steps
        int r = (int)(3 * s) + 1;
        for (int y = -r; y <= r; y++)
            for (int x = -r; x <= r; x++)
            {
                if (x * x + y * y > r * r) continue;
                var off = new Vector2(x, y) * px;
                Spawn(Block, pos + off, MathX.SafeNormalize(off, Rand.OnCircle()) * Rand.Range(80f, 340f) * sim.Scale, sim);
            }
        for (int i = 0; i < 3; i++) Spawn(Bar, pos + new Vector2(0, Rand.Signed() * px * 4), Vector2.Zero, sim);
    }

    public override void Render(RenderContext rc)
    {
        float px = P("size") * rc.Scale;
        bool snap = On("snap");
        float split = P("rgbSplit") * rc.Scale;
        foreach (ref var p in _pool.Span)
        {
            if (p.B < 0.5f && p.Kind == Block) continue;
            float t = p.T;
            var pos = p.Pos + _glitchOffset;
            if (snap) pos = new Vector2(MathF.Round(pos.X / px) * px, MathF.Round(pos.Y / px) * px);
            var c = PaletteColor(t, t, p.Hue, _time);
            float a = 1 - t * t;
            if (p.Kind == Bar)
            {
                var bc = c.Whiten(0.3f);
                rc.Sprite(Tex.Pixel, pos, p.Size * 0.6f, rc.Tint(bc, 0.8f * (1 - t)), 0, p.Rot, true);
                continue;
            }
            float size = p.Size * (t > 0.7f ? 0.6f : 1f);
            if (split > 0.2f)
            {
                rc.Sprite(Tex.Pixel, pos + new Vector2(-split, 0), size, rc.Tint(new ColorF(c.R, 0, 0), a), 0, 1, true);
                rc.Sprite(Tex.Pixel, pos, size, rc.Tint(new ColorF(0, c.G, 0), a), 0, 1, true);
                rc.Sprite(Tex.Pixel, pos + new Vector2(split, 0), size, rc.Tint(new ColorF(0, 0, c.B), a), 0, 1, true);
            }
            else rc.Sprite(Tex.Pixel, pos, size, rc.Tint(c, a), 0, 1, Additive);
        }
    }
}

/// <summary>Matrix: glyph columns spawned where the cursor passes, falling with a bright leading glyph.</summary>
public sealed class MatrixEffect : EffectBase
{
    private sealed class Column { public Vector2 Head; public float Speed, Age, Life, Size; public int Length; public int[] Glyphs = new int[24]; public bool Mirror; }
    private readonly List<Column> _cols = new();
    private readonly Dictionary<int, double> _cooldown = new();
    private readonly PathEmitter _emit = new();
    private float _time;
    private double _now;

    public override bool IsEmpty => _cols.Count == 0;
    public override int ParticleCount => _cols.Count;

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time; _now = f.Time;
        float s = sim.Scale, size = P("size") * s;
        if (!Retiring)
        {
            _emit.Walk(f, size * 0.8f / MathF.Max(0.05f, P("count") * sim.Density));
            foreach (var (pos, dir) in _emit.Points)
            {
                int colIdx = (int)MathF.Floor(pos.X / size);
                if (_cooldown.TryGetValue(colIdx, out var until) && until > _now) continue;
                _cooldown[colIdx] = _now + 0.12 / MathF.Max(0.2f, P("count"));
                Spawn(new Vector2(colIdx * size + size * 0.5f, MathF.Round(pos.Y / size) * size), sim, 1f);
            }
            if (_cooldown.Count > 512) _cooldown.Clear();
        }
        float mutate = P("mutate");
        for (int i = _cols.Count - 1; i >= 0; i--)
        {
            var c = _cols[i];
            c.Age += dt;
            if (c.Age >= c.Life) { _cols.RemoveAt(i); continue; }
            c.Head.Y += c.Speed * dt;
            if (Rand.Chance(mutate * dt * 18f)) c.Glyphs[Rand.Int(c.Length)] = Rand.Int(64);
        }
    }

    private void Spawn(Vector2 at, SimContext sim, float speedK)
    {
        if (_cols.Count >= sim.ParticleBudget / 8) _cols.RemoveAt(0);
        var c = new Column
        {
            Head = at, Size = P("size") * sim.Scale, Speed = P("fall") * sim.Scale * Rand.Range(0.7f, 1.3f) * speedK,
            Life = P("fade") * Rand.Range(0.7f, 1.2f), Length = Math.Clamp((int)(P("columnLength") * Rand.Range(0.6f, 1.3f)), 2, 24),
            Mirror = On("mirror") && Rand.Chance(0.6f),
        };
        for (int i = 0; i < c.Glyphs.Length; i++) c.Glyphs[i] = Rand.Int(64);
        _cols.Add(c);
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind), size = P("size") * sim.Scale;
        int n = (int)(6 * s) + 2;
        for (int i = 0; i < n; i++)
        {
            float x = MathF.Round((pos.X + (i - n / 2f) * size) / size) * size + size * 0.5f;
            Spawn(new Vector2(x, pos.Y - Rand.Range(0, 3) * size), sim, kind == BurstKind.WheelUp ? -0.8f : 1.4f);
        }
    }

    public override void Render(RenderContext rc)
    {
        bool add = Additive;
        foreach (var c in _cols)
        {
            float t = c.Age / c.Life;
            float life = 1 - MathX.SmoothStep(0.6f, 1f, t);
            float step = c.Size * 1.05f;
            float dirSign = MathF.Sign(c.Speed);
            for (int i = 0; i < c.Length; i++)
            {
                var pos = new Vector2(c.Head.X, MathF.Round((c.Head.Y - dirSign * i * step) / step) * step);
                float k = i / (float)c.Length;
                var col = i == 0 ? Palette.Sample(0).Whiten(0.6f) : Palette.Sample(0.15f + 0.85f * k);
                float a = life * (i == 0 ? 1f : MathF.Pow(1 - k, 1.2f));
                rc.Glyph(c.Glyphs[i], pos, c.Size, rc.Tint(col, a), c.Mirror && i % 2 == 0);
                if (i == 0) rc.Sprite(Tex.Glow, pos, c.Size * 2.6f, rc.Tint(Palette.Sample(0.2f), 0.35f * life), 0, 1, add);
            }
        }
    }
}

/// <summary>Geometry: spinning wireframe polygons whose vertices connect into a plexus mesh.</summary>
public sealed class GeometryEffect : EffectBase
{
    private readonly ParticlePool _pool = new(400);
    private readonly PathEmitter _emit = new();
    private float _time;

    public override bool IsEmpty => _pool.Count == 0;
    public override int ParticleCount => _pool.Count;
    public override bool NeedsScratch => true;

    public override void Update(FrameInput f, SimContext sim)
    {
        float dt = f.Dt; _time = (float)f.Time;
        float s = sim.Scale;
        if (!Retiring)
        {
            _emit.Walk(f, 34f * s / MathF.Max(0.05f, P("count") * sim.Density));
            foreach (var (pos, dir) in _emit.Points) Spawn(pos, f.Velocity * 0.06f + Rand.InCircle() * P("dispersion") * 120f * s, sim);
        }
        foreach (ref var p in _pool.Span)
        {
            p.Vel *= MathX.Damp(1.4f, dt);
            p.Pos += p.Vel * dt;
            p.Rot += p.Spin * dt;
        }
        _pool.Age(dt);
    }

    private void Spawn(Vector2 pos, Vector2 vel, SimContext sim)
    {
        ref var p = ref _pool.Spawn(Math.Min(sim.ParticleBudget, 400));
        int shape = Config.GetChoice("shape");
        p.Kind = shape == 3 ? (Rand.Chance(0.4f) ? 3 : Rand.Chance(0.5f) ? 4 : 6) : shape switch { 0 => 3, 1 => 4, _ => 6 };
        p.Pos = pos; p.Vel = vel;
        p.Size = P("size") * sim.Scale * Rand.Range(0.6f, 1.3f);
        p.Life = P("fade") * Rand.Range(0.7f, 1.2f);
        p.Rot = Rand.Next() * MathX.Tau; p.Spin = Rand.Signed() * P("spin") * 4f;
        p.Hue = Rand.Next();
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        int n = (int)(10 * s);
        for (int i = 0; i < n; i++) Spawn(pos, (kind is BurstKind.WheelUp or BurstKind.WheelDown ? BurstDir(kind) : MathX.FromAngle(i / (float)n * MathX.Tau)) * Rand.Range(120f, 300f) * sim.Scale, sim);
    }

    public override void Render(RenderContext rc)
    {
        float lw = P("lineWidth") * rc.Scale, link = P("connect") * rc.Scale;
        var span = _pool.Span;
        // plexus links between nearby shape centres
        if (link > 1)
        {
            float link2 = link * link;
            int n = Math.Min(span.Length, 180);
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    float d2 = Vector2.DistanceSquared(span[i].Pos, span[j].Pos);
                    if (d2 > link2) continue;
                    float near = 1 - MathF.Sqrt(d2) / link;
                    float a = near * (1 - MathF.Max(span[i].T, span[j].T)) * 0.6f;
                    var c = ColorF.Lerp(PaletteColor(span[i].T, span[i].T, span[i].Hue, _time), PaletteColor(span[j].T, span[j].T, span[j].Hue, _time), 0.5f);
                    rc.Line(span[i].Pos, span[j].Pos, lw * 0.6f, c, a);
                }
        }
        foreach (ref var p in span)
        {
            float t = p.T;
            float appear = MathX.EaseOutBack(MathX.Clamp01(p.Age / 0.3f), 1.8f);
            float r = p.Size * 0.5f * appear;
            float a = 1 - MathX.SmoothStep(0.6f, 1f, t);
            var c = PaletteColor(t, t, p.Hue, _time);
            int sides = p.Kind;
            Vector2 prev = p.Pos + MathX.FromAngle(p.Rot) * r;
            for (int k = 1; k <= sides; k++)
            {
                var v = p.Pos + MathX.FromAngle(p.Rot + k * MathX.Tau / sides) * r;
                rc.Line(prev, v, lw, c, a);
                prev = v;
            }
            for (int k = 0; k < sides; k++)
                rc.Sprite(Tex.Disc, p.Pos + MathX.FromAngle(p.Rot + k * MathX.Tau / sides) * r, lw * 2.6f, rc.Tint(c.Whiten(0.5f), a), 0, 1, Additive);
        }
    }
}

/// <summary>Motion Blur: afterimages of the real cursor bitmap along recent motion, with directional blur.</summary>
public sealed class MotionBlurEffect : EffectBase
{
    private struct Sample { public Vector2 Pos; public double Time; }
    private readonly List<Sample> _history = new(512);
    private DirectionalBlur? _blur;
    private Vector2 _velocity, _cursor;
    private double _now;
    private float _activity;

    public override bool IsEmpty => _activity <= 0.002f;
    public override bool NeedsScratch => P("blur") > 0.01f;
    public override bool SupportsBloom => false;

    public override void CreateResources(GpuContext gpu)
    {
        _blur = new DirectionalBlur(gpu.DC) { Optimization = DirectionalBlurOptimization.Balanced, BorderMode = BorderMode.Soft };
    }

    public override void Update(FrameInput f, SimContext sim)
    {
        _now = f.Time; _cursor = f.Cursor;
        if (f.Teleported) _history.Clear();
        if (!Retiring)
            foreach (var p in f.Path) _history.Add(new Sample { Pos = p, Time = f.Time });
        _history.Add(new Sample { Pos = f.Cursor, Time = f.Time });
        double cutoff = f.Time - P("length") - 0.05;
        int remove = 0;
        while (remove < _history.Count - 1 && _history[remove].Time < cutoff) remove++;
        if (remove > 0) _history.RemoveRange(0, remove);
        if (_history.Count > 2000) _history.RemoveRange(0, _history.Count - 2000);
        _velocity = Vector2.Lerp(f.Velocity, _velocity, MathX.Damp(12f, f.Dt));
        // activity: how far the oldest remembered position is from the cursor
        float spread = _history.Count > 0 ? Vector2.Distance(_history[0].Pos, f.Cursor) : 0;
        float target = Retiring ? 0 : MathX.Clamp01(spread / (6f * sim.Scale));
        _activity = MathX.Lerp(target, _activity, MathX.Damp(target > _activity ? 30f : 8f, f.Dt));
    }

    private Vector2 PositionAt(double time)
    {
        if (_history.Count == 0) return _cursor;
        if (time <= _history[0].Time) return _history[0].Pos;
        for (int i = _history.Count - 1; i > 0; i--)
        {
            if (_history[i - 1].Time <= time)
            {
                var a = _history[i - 1]; var b = _history[i];
                double span = b.Time - a.Time;
                float u = span <= 1e-6 ? 1 : (float)((time - a.Time) / span);
                return Vector2.Lerp(a.Pos, b.Pos, u);
            }
        }
        return _history[0].Pos;
    }

    public override void Render(RenderContext rc)
    {
        if (rc.CursorBitmap is null || _activity <= 0.002f) return;
        int ghosts = Math.Clamp((int)MathF.Round(P("ghosts")), 2, 24);
        float len = P("length"), tintK = P("tint"), curve = P("fadeCurve");
        for (int i = ghosts; i >= 1; i--)
        {
            float u = i / (float)(ghosts + 1);
            var pos = PositionAt(_now - len * u);
            if (Vector2.DistanceSquared(pos, _cursor) < 4f) continue;
            float a = MathF.Pow(1 - u, curve) * 0.9f * _activity;
            var c = ColorF.Lerp(ColorF.White, Palette.Sample(u), tintK);
            rc.BitmapSprite(rc.CursorBitmap, pos - rc.CursorHotspot, rc.CursorSize, rc.Paint(c, a));
        }
    }

    public override ID2D1Image? PostProcess(PostContext pc, ID2D1Image layer)
    {
        if (_blur is null) return null;
        float speed = _velocity.Length();
        float sigma = P("blur") * MathF.Min(6f, speed / 500f) * pc.Scale;
        if (sigma < 0.3f) return null;
        _blur.StandardDeviation = sigma;
        _blur.Angle = -MathF.Atan2(_velocity.Y, _velocity.X) * 180f / MathF.PI;
        _blur.SetInput(0, layer, true);
        return _blur.Out();
    }

    public override void Dispose() => _blur.DisposeWithOutput();
}
