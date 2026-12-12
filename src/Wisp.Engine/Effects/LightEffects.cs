using System.Numerics;
using Wisp.Engine.Core;
using Wisp.Engine.Input;
using Wisp.Engine.Rendering;

namespace Wisp.Engine.Effects;

/// <summary>Shared expanding-ring bursts used by ribbon effects for click reactions.</summary>
internal sealed class RingBursts
{
    private struct Ring { public Vector2 Pos; public float Age, Life, Radius, Hue; }
    private readonly List<Ring> _rings = new();
    public int Count => _rings.Count;

    public void Add(Vector2 pos, float radius, float life, float hue) => _rings.Add(new Ring { Pos = pos, Radius = radius, Life = life, Hue = hue });

    public void Update(float dt)
    {
        for (int i = _rings.Count - 1; i >= 0; i--)
        {
            var r = _rings[i]; r.Age += dt;
            if (r.Age >= r.Life) _rings.RemoveAt(i); else _rings[i] = r;
        }
    }

    public void Render(RenderContext rc, Core.ColorF color, bool additive, Model.Gradient? palette = null)
    {
        foreach (var r in _rings)
        {
            float t = r.Age / r.Life;
            float e = MathX.EaseOutCubic(t);
            var c = palette?.Sample(r.Hue) ?? color;
            rc.Sprite(Tex.Ring, r.Pos, r.Radius * 2 * (0.2f + e), rc.Tint(c, (1 - t) * (1 - t)), 0, 1, additive);
            rc.Sprite(Tex.Glow, r.Pos, r.Radius * 1.6f * (0.3f + e), rc.Tint(c, 0.35f * (1 - t)), 0, 1, additive);
        }
    }
}

/// <summary>Neon: a glowing tube with a hot white core, outer halo and optional flicker.</summary>
public sealed class NeonEffect : EffectBase
{
    private readonly TrailPath _path = new();
    private readonly List<TrailPoint> _pts = new(1024);
    private readonly RingBursts _rings = new();
    private float _flicker = 1f, _speedWidth = 1f;
    private float _time;

    public override bool IsEmpty => _pts.Count < 2 && _rings.Count == 0;
    public override bool NeedsScratch => true;
    public override bool SupportsBloom => true;
    public override float BloomRadius => 10f;

    public override void Update(FrameInput f, SimContext sim)
    {
        _time = (float)f.Time;
        float life = P("length");
        _path.Append(Retiring ? NoInput : f, f.Time, life);
        float w = P("thickness") * sim.Scale;
        _path.Resample(_pts, Retiring ? (_path.Last ?? f.Head) : f.Head, f.Time, life, MathF.Max(0.8f, w * 0.2f));
        if (Retiring && _path.Count <= 1) _pts.Clear();
        float target = 1f + P("speedResponse") * sim.Interactions.SpeedSensitivity * MathF.Min(1.2f, f.SpeedNorm) * 0.8f;
        _speedWidth = MathX.Lerp(target, _speedWidth, MathX.Damp(10f, f.Dt));
        float fl = P("flicker");
        _flicker = fl > 0 ? 1f - fl * 0.55f * (Rand.Next() < 0.25f ? Rand.Next() : Rand.Next() * 0.2f) : 1f;
        _rings.Update(f.Dt);
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        _rings.Add(pos, 26 * sim.Scale * s, 0.45f + 0.15f * s, Rand.Next());
        if (kind == BurstKind.DoubleClick) _rings.Add(pos, 46 * sim.Scale * s, 0.7f, Rand.Next());
    }

    public override void Render(RenderContext rc)
    {
        bool add = Additive;
        float w = P("thickness") * rc.Scale * _speedWidth;
        float taper = P("taper"), core = P("core");
        int n = _pts.Count;
        for (int i = n - 1; i >= 0; i--)
        {
            var p = _pts[i];
            float t = p.T;
            float fade = 1 - t;
            float width = w * MathF.Pow(1 - taper * t, 1.2f);
            var c = PaletteColor(t, t, 0.5f, _time);
            float a = fade * _flicker;
            // body and halo build coverage (not light) so the tube keeps its colour; the layer
            // composite and bloom add the light. Only the thin core is allowed to burn white.
            if ((i & 3) == 0) rc.Sprite(Tex.Glow, p.Pos, width * 7f, rc.Tint(c, 0.16f * a), 0, 1, false);
            rc.Sprite(Tex.Soft, p.Pos, width * 2.2f, rc.Tint(c, 0.75f * a), 0, 1, false);
            rc.Sprite(Tex.Disc, p.Pos, width * 0.42f, rc.Tint(c.Whiten(core), MathF.Min(1, a * 1.2f)), 0, 1, false);
        }
        _rings.Render(rc, Palette.Sample(0.3f), add, Palette);
    }
}

/// <summary>Light Streaks: parallel long-exposure strands that taper and shimmer.</summary>
public sealed class LightStreaksEffect : EffectBase
{
    private readonly TrailPath _path = new() { MinSpacing = 2f };
    private readonly List<TrailPoint> _pts = new(2048);
    private readonly RingBursts _rings = new();
    private float _time;

    public override bool IsEmpty => _pts.Count < 2 && _rings.Count == 0;
    public override bool NeedsScratch => true;
    public override bool SupportsBloom => true;

    public override void Update(FrameInput f, SimContext sim)
    {
        _time = (float)f.Time;
        float life = P("length");
        _path.Append(Retiring ? NoInput : f, f.Time, life);
        _path.Resample(_pts, Retiring ? (_path.Last ?? f.Head) : f.Head, f.Time, life, MathF.Max(0.75f, P("thickness") * sim.Scale * 0.45f), 2400);
        if (Retiring && _path.Count <= 1) _pts.Clear();
        _rings.Update(f.Dt);
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        _rings.Add(pos, 34 * sim.Scale * s, 0.6f, 0.2f);
    }

    public override void Render(RenderContext rc)
    {
        bool add = Additive;
        int strands = Math.Max(1, (int)MathF.Round(P("strands")));
        float spread = P("spread") * rc.Scale, w = P("thickness") * rc.Scale, taper = P("taper"), shimmer = P("shimmer");
        int n = _pts.Count;
        for (int s = 0; s < strands; s++)
        {
            float off = (s - (strands - 1) * 0.5f) * spread;
            float strandBright = 1f - 0.25f * MathF.Abs(off) / MathF.Max(1, spread * strands * 0.5f);
            for (int i = n - 1; i >= 0; i--)
            {
                var p = _pts[i];
                float t = p.T;
                // strands converge toward the head like light through a lens
                float conv = MathX.SmoothStep(0f, 0.12f, t);
                var pos = p.Pos + MathX.Perp(p.Dir) * off * conv;
                float width = w * (1 - taper * t);
                float sh = 1 - shimmer * 0.5f * (0.5f + 0.5f * MathF.Sin(p.Dist * 0.045f - _time * 7f + s * 1.7f));
                var c = PaletteColor(t, t, s / (float)Math.Max(1, strands - 1), _time);
                float a = (1 - t) * (1 - t * 0.3f) * sh * strandBright;
                rc.Sprite(Tex.Disc, pos, width, rc.Tint(c.Whiten(0.25f * (1 - t) * (1 - t)), MathF.Min(1, a * 1.25f)), 0, 1, false);
                if ((i % 4) == 0) rc.Sprite(Tex.Glow, pos, width * 8f, rc.Tint(c, 0.16f * a), 0, 1, add);
            }
        }
        _rings.Render(rc, Palette.Sample(0.2f), add);
    }
}

/// <summary>Holographic: iridescent band whose hue depends on its direction, with chromatic split.</summary>
public sealed class HolographicEffect : EffectBase
{
    private readonly TrailPath _path = new();
    private readonly List<TrailPoint> _pts = new(1024);
    private readonly RingBursts _rings = new();
    private float _time;

    public override bool IsEmpty => _pts.Count < 2 && _rings.Count == 0;
    public override bool NeedsScratch => true;
    public override bool SupportsBloom => true;

    public override void Update(FrameInput f, SimContext sim)
    {
        _time = (float)f.Time;
        float life = P("length");
        _path.Append(Retiring ? NoInput : f, f.Time, life);
        _path.Resample(_pts, Retiring ? (_path.Last ?? f.Head) : f.Head, f.Time, life, MathF.Max(0.8f, P("thickness") * sim.Scale * 0.2f));
        if (Retiring && _path.Count <= 1) _pts.Clear();
        _rings.Update(f.Dt);
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim) =>
        _rings.Add(pos, 30 * sim.Scale * BurstScale(sim, kind), 0.55f, Rand.Next());

    public override void Render(RenderContext rc)
    {
        float w = P("thickness") * rc.Scale, taper = P("taper"), bands = P("bands"), shimmer = P("shimmer"), chroma = P("chroma") * rc.Scale;
        bool add = Additive;
        int n = _pts.Count;
        // Thin-film look: hue depends on the band's orientation and position, so turning the
        // cursor sweeps colours across it like tilting foil. Fringes sit only at the edges.
        for (int i = n - 1; i >= 0; i--)
        {
            var p = _pts[i];
            float t = p.T;
            float width = w * (1 - taper * t) * MathX.SmoothStep(0, 0.06f, t + 0.01f);
            float angle = MathF.Atan2(p.Dir.Y, p.Dir.X);
            float phase = bands * 0.5f * (MathF.Sin(angle) * 0.6f + t * 0.8f) + _time * shimmer * 0.25f;
            var c = Palette.SampleWrapped(phase);
            float a = 1 - t;
            var nrm = MathX.Perp(p.Dir);
            if (chroma > 0.2f)
            {
                rc.Sprite(Tex.Soft, p.Pos + nrm * chroma, width * 1.2f, rc.Tint(Palette.SampleWrapped(phase + 0.33f), 0.5f * a), 0, 1, false);
                rc.Sprite(Tex.Soft, p.Pos - nrm * chroma, width * 1.2f, rc.Tint(Palette.SampleWrapped(phase - 0.33f), 0.5f * a), 0, 1, false);
            }
            rc.Sprite(Tex.Disc, p.Pos, width, rc.Tint(c, 0.9f * a), 0, 1, false);
            // travelling specular glints
            float glint = MathF.Pow(MathF.Max(0, MathF.Sin(p.Dist * 0.02f - _time * (2f + shimmer * 4f))), 18f);
            float sheen = MathF.Pow(MathF.Abs(MathF.Cos(angle * 1.5f + _time * shimmer)), 10f);
            float spec = MathF.Max(glint, sheen * 0.6f);
            if (spec > 0.02f) rc.Sprite(Tex.Soft, p.Pos - nrm * width * 0.15f, width * 0.45f, rc.Tint(ColorF.White, spec * a * 0.55f), 0, 1, false);
        }
        _rings.Render(rc, ColorF.White, true, Palette);
    }
}

/// <summary>Silk: several verlet ribbons that trail behind the cursor, twist and catch light.</summary>
public sealed class SilkEffect : EffectBase
{
    private const int Segments = 44;
    private sealed class Ribbon { public Vector2[] P = new Vector2[Segments]; public Vector2[] Prev = new Vector2[Segments]; public float Phase; public bool Init; }
    private readonly List<Ribbon> _ribbons = new();
    private float _alpha, _time, _scale = 1;
    private Vector2 _lastHead;
    private readonly RingBursts _rings = new();

    public override bool IsEmpty => _alpha <= 0.003f && _rings.Count == 0;
    public override bool NeedsScratch => true;
    public override bool SupportsBloom => true;

    public override void Update(FrameInput f, SimContext sim)
    {
        _time = (float)f.Time; _scale = sim.Scale;
        int count = Math.Clamp((int)MathF.Round(P("ribbons")), 1, 6);
        while (_ribbons.Count < count) _ribbons.Add(new Ribbon { Phase = Rand.Next() * MathX.Tau });
        while (_ribbons.Count > count) _ribbons.RemoveAt(_ribbons.Count - 1);

        bool moving = f.Speed > 30 * sim.Scale || f.IdleOrbit;
        float targetAlpha = Retiring ? 0 : moving ? 1 : (f.IdleTime < 0.6f ? 1 : 0);
        _alpha = MathX.Lerp(targetAlpha, _alpha, MathX.Damp(targetAlpha > _alpha ? 10f : 1.4f, f.Dt));

        float total = P("length") * 260f * sim.Scale;
        float seg = total / Segments;
        float flow = P("flow");
        float damping = MathX.Lerp(0.88f, 0.985f, flow);
        float spread = P("spread") * sim.Scale;
        var dir = MathX.SafeNormalize(f.Velocity, new Vector2(1, 0));
        var perp = MathX.Perp(dir);
        float dt = MathF.Min(f.Dt, 1 / 30f);
        float stepScale = dt * 60f;
        for (int k = 0; k < _ribbons.Count; k++)
        {
            var r = _ribbons[k];
            float lane = (k - (_ribbons.Count - 1) * 0.5f);
            var anchor = f.Head + perp * lane * spread * 0.35f;
            if (!r.Init || f.Teleported)
            {
                for (int i = 0; i < Segments; i++) { r.P[i] = anchor; r.Prev[i] = anchor; }
                r.Init = true;
            }
            r.P[0] = anchor; r.Prev[0] = anchor;
            for (int i = 1; i < Segments; i++)
            {
                var vel = (r.P[i] - r.Prev[i]) * MathF.Pow(damping, stepScale);
                r.Prev[i] = r.P[i];
                // gentle flutter so ribbons never look rigid
                var flutter = Noise.Curl(r.P[i].X * 0.006f + k * 3.1f, r.P[i].Y * 0.006f, _time * 0.6f) * (0.6f * sim.Scale * stepScale);
                r.P[i] += vel + flutter + new Vector2(0, 0.06f * sim.Scale * stepScale * stepScale);
            }
            // rigid links (both stretch and compression) so slack ribbons swing out like fabric
            // instead of bunching into knots when the cursor slows or reverses
            float limit = seg * (1 + lane * 0.04f);
            for (int it = 0; it < 4; it++)
                for (int i = 1; i < Segments; i++)
                {
                    var d = r.P[i] - r.P[i - 1];
                    float len = d.Length();
                    if (len < 1e-4f) { r.P[i] = r.P[i - 1] + new Vector2(0, limit); continue; }
                    float stiff = len > limit ? 1f : 0.35f; // compression is resisted more softly
                    r.P[i] = r.P[i - 1] + d / len * MathX.Lerp(len, limit, stiff);
                }
        }
        _lastHead = f.Head;
        _rings.Update(f.Dt);
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        _rings.Add(pos, 28 * sim.Scale * BurstScale(sim, kind), 0.6f, Rand.Next());
        // fling the ribbons outward
        foreach (var r in _ribbons)
            for (int i = 1; i < Segments; i++)
                r.Prev[i] -= Rand.OnCircle() * 6f * sim.Scale * BurstScale(sim, kind) * (i / (float)Segments);
    }

    public override void Render(RenderContext rc)
    {
        if (_alpha <= 0.003f) { _rings.Render(rc, Palette.Sample(0.5f), Additive, Palette); return; }
        float w = P("thickness") * rc.Scale, twist = P("twist"), sheen = P("sheen");
        bool add = Additive;
        for (int k = 0; k < _ribbons.Count; k++)
        {
            var r = _ribbons[k];
            for (int i = 0; i < Segments - 1; i++)
            {
                Vector2 p0 = r.P[Math.Max(0, i - 1)], p1 = r.P[i], p2 = r.P[i + 1], p3 = r.P[Math.Min(Segments - 1, i + 2)];
                float segLen = Vector2.Distance(p1, p2);
                int sub = Math.Clamp((int)(segLen / MathF.Max(1f, w * 0.18f)), 1, 24);
                for (int s = 0; s < sub; s++)
                {
                    float u = (i + s / (float)sub) / (Segments - 1);
                    var a = MathX.CatmullRom(p0, p1, p2, p3, s / (float)sub);
                    var b = MathX.CatmullRom(p0, p1, p2, p3, (s + 1) / (float)sub);
                    var d = b - a;
                    float len = d.Length();
                    if (len < 0.01f) continue;
                    float ang = MathF.Atan2(d.Y, d.X);
                    float phase = twist * u * 9f + _time * 1.3f + r.Phase;
                    float face = MathF.Abs(MathF.Cos(phase));
                    float widthNow = w * (0.18f + 0.82f * face) * MathF.Pow(1 - u, 0.6f) * MathX.SmoothStep(0f, 0.16f, u);
                    float light = 0.62f + 0.38f * face + sheen * MathF.Pow(face, 16f) * 0.25f;
                    var c = Palette.Sample(MathX.Clamp01(u * 0.85f + k * 0.08f));
                    c = new ColorF(MathF.Min(1, c.R * light), MathF.Min(1, c.G * light), MathF.Min(1, c.B * light)).Whiten(sheen * MathF.Pow(face, 30f) * 0.22f);
                    float alpha = _alpha * MathX.SmoothStep(1f, 0.6f, u) * (0.75f + 0.25f * face);
                    rc.Sprite(Tex.Bar, (a + b) * 0.5f, widthNow, rc.Tint(c, alpha), ang, MathF.Max(1, (len + 0.8f) / MathF.Max(0.5f, widthNow)), false);
                }
            }
        }
        _rings.Render(rc, Palette.Sample(0.5f), add, Palette);
    }
}

/// <summary>Spectrum: parallel rainbow bands carrying a travelling sine wave.</summary>
public sealed class SpectrumEffect : EffectBase
{
    private readonly TrailPath _path = new();
    private readonly List<TrailPoint> _pts = new(1024);
    private readonly RingBursts _rings = new();
    private float _time;

    public override bool IsEmpty => _pts.Count < 2 && _rings.Count == 0;
    public override bool NeedsScratch => true;
    public override bool SupportsBloom => true;

    public override void Update(FrameInput f, SimContext sim)
    {
        _time = (float)f.Time;
        float life = P("length");
        _path.Append(Retiring ? NoInput : f, f.Time, life);
        _path.Resample(_pts, Retiring ? (_path.Last ?? f.Head) : f.Head, f.Time, life, MathF.Max(0.8f, P("thickness") * sim.Scale * 0.35f), 1800);
        if (Retiring && _path.Count <= 1) _pts.Clear();
        _rings.Update(f.Dt);
    }

    public override void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim)
    {
        float s = BurstScale(sim, kind);
        for (int i = 0; i < 3; i++) _rings.Add(pos, (18 + i * 10) * sim.Scale * s, 0.5f + i * 0.12f, i / 3f + Rand.Next() * 0.1f);
    }

    public override void Render(RenderContext rc)
    {
        bool add = Additive;
        int bands = Math.Clamp((int)MathF.Round(P("bands")), 1, 7);
        float w = P("thickness") * rc.Scale, amp = P("amplitude") * rc.Scale, freq = P("frequency"), cyc = P("cycleSpeed");
        int n = _pts.Count;
        for (int b = 0; b < bands; b++)
        {
            float lane = (b - (bands - 1) * 0.5f) * w * 1.05f;
            for (int i = n - 1; i >= 0; i--)
            {
                var p = _pts[i];
                float t = p.T;
                float env = MathX.SmoothStep(0f, 0.15f, t) * (1 - t);
                float wave = MathF.Sin(p.Dist * 0.018f * freq - _time * 6f + b * 0.35f) * amp * env;
                var pos = p.Pos + MathX.Perp(p.Dir) * (lane * (0.35f + 0.65f * MathX.SmoothStep(0, 0.1f, t)) + wave);
                var c = Palette.SampleWrapped(b / (float)bands + _time * cyc * 0.25f + p.Dist * 0.0008f);
                float a = (1 - t);
                rc.Sprite(Tex.Disc, pos, w * (1 - 0.6f * t), rc.Tint(c, a), 0, 1, false);
                if ((i & 7) == 0) rc.Sprite(Tex.Glow, pos, w * 5f, rc.Tint(c, 0.08f * a), 0, 1, add);
            }
        }
        _rings.Render(rc, ColorF.White, add, Palette);
    }
}
