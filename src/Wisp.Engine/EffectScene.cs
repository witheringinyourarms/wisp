using Vortice;
using RectangleF = System.Drawing.RectangleF;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Wisp.Engine.Core;
using Wisp.Engine.Effects;
using Wisp.Engine.Input;
using Wisp.Engine.Model;
using Wisp.Engine.Rendering;

namespace Wisp.Engine;

/// <summary>
/// The composition of live effect layers plus the cursor model that feeds them.
/// Used by both the desktop overlay and the in-app previews; thread-confined to its GpuContext.
/// </summary>
public sealed class EffectScene : IDisposable
{
    public const int MaxLayers = 5;
    /// <summary>Jumps longer than this (px at 100% scale) between two samples are treated as teleports.</summary>
    public const float TeleportDistance = 300f;
    /// <summary>The idle animation stops after this many seconds so a resting cursor costs nothing.</summary>
    public const float IdleOrbitDuration = 15f;

    private sealed class Live { public required EffectBase Effect; public required LayerConfig Config; }

    private readonly GpuContext _gpu;
    private readonly RenderContext _rc;
    private readonly PostContext _pc;
    private readonly LayerCompositor _compositor;
    private readonly List<Live> _layers = new();
    private readonly List<EffectBase> _retiring = new();
    private readonly FrameInput _input = new();
    private readonly SimContext _sim = new();
    private readonly List<(Vector2 pos, double t)> _velHistory = new(64);

    private EngineOptions _options = new();
    private double _lastTime = -1;
    private Vector2 _lastCursor, _lastVirtual, _prevVelDir;
    private bool _hasCursor;
    private float _orbitAmp, _orbitAngle, _accentCooldown;
    private float _smoothSpeed;
    private bool _teleport;

    /// <summary>Moves the cursor model without drawing a connecting trail.</summary>
    public void Teleport() => _teleport = true;

    public int ParticleCount { get; private set; }
    public int ActiveLayers => _layers.Count;
    public float Scale { get; set; } = 1f;
    public EngineOptions Options => _options;
    /// <summary>Seconds the cursor has been still.</summary>
    public float IdleTime => _input.IdleTime;
    /// <summary>True while the idle animation is running or about to start.</summary>
    public bool WantsIdleFrames => _options.Interactions.IdleAnimation && _input.IdleTime < _options.Interactions.IdleDelay + IdleOrbitDuration + 0.5f;

    public EffectScene(GpuContext gpu)
    {
        _gpu = gpu;
        _rc = new RenderContext(gpu);
        _pc = new PostContext { Gpu = gpu };
        _compositor = new LayerCompositor(gpu);
    }

    public bool HasContent
    {
        get
        {
            foreach (var l in _layers) if (!l.Effect.IsEmpty) return true;
            return _retiring.Count > 0;
        }
    }

    public void SetOptions(EngineOptions options) => _options = options;

    /// <summary>Applies a new composition. Layers keep their particles when only settings change.</summary>
    public void SetComposition(CompositionConfig config)
    {
        var next = new List<Live>();
        foreach (var cfg in config.Layers.Where(l => l.Enabled).Take(MaxLayers))
        {
            var existing = _layers.FirstOrDefault(l => l.Config.Id == cfg.Id && l.Config.Family == cfg.Family);
            if (existing != null)
            {
                existing.Config = cfg;
                existing.Effect.Config = cfg;
                next.Add(existing);
            }
            else
            {
                var fx = EffectFactory.Create(cfg.Family);
                fx.Config = cfg;
                fx.CreateResources(_gpu);
                next.Add(new Live { Effect = fx, Config = cfg });
            }
        }
        foreach (var old in _layers)
            if (!next.Contains(old)) { old.Effect.Retiring = true; _retiring.Add(old.Effect); }
        _layers.Clear();
        _layers.AddRange(next);
        // keep transitions bounded
        while (_retiring.Count > 6) { _retiring[0].Dispose(); _retiring.RemoveAt(0); }
    }

    /// <summary>Removes everything immediately (used when disabling).</summary>
    public void ClearParticles()
    {
        var configs = _layers.Select(l => l.Config).ToList();
        foreach (var l in _layers) l.Effect.Dispose();
        foreach (var r in _retiring) r.Dispose();
        _layers.Clear(); _retiring.Clear();
        SetComposition(new CompositionConfig { Layers = configs });
        _hasCursor = false; _lastTime = -1;
    }

    /// <summary>Advances the simulation to time <paramref name="now"/>.</summary>
    /// <param name="samples">Cursor positions sampled since the previous call (oldest first).</param>
    public void Update(double now, IReadOnlyList<CursorSample> samples, Vector2 cursor, bool cursorVisible, IReadOnlyList<InputEvent> events)
    {
        float dt = _lastTime < 0 ? 1 / 60f : (float)Math.Clamp(now - _lastTime, 0, 0.05);
        _lastTime = now;
        var f = _input;
        f.Dt = dt; f.Time = now; f.CursorVisible = cursorVisible;
        f.Path.Clear();
        f.Teleported = _teleport;
        if (!_hasCursor || _teleport) { _lastCursor = cursor; _lastVirtual = cursor; _hasCursor = true; _velHistory.Clear(); }
        _teleport = false;

        // ----- real path -----
        Vector2 prev = _lastCursor;
        float realLen = 0;
        var realPath = f.Path;
        realPath.Add(prev);
        // A real mouse reports many small steps. A single huge jump is a teleport (touch or pen
        // tap, remote desktop, an app warping the pointer): break the trail instead of streaking.
        float jump = TeleportDistance * Scale;
        foreach (var s in samples)
        {
            if (Vector2.DistanceSquared(s.Position, realPath[^1]) < 0.01f) continue;
            if (Vector2.DistanceSquared(s.Position, realPath[^1]) > jump * jump) { BreakPath(f, s.Position); realLen = 0; continue; }
            realLen += Vector2.Distance(s.Position, realPath[^1]);
            realPath.Add(s.Position);
            _velHistory.Add((s.Position, s.Time));
        }
        if (Vector2.DistanceSquared(cursor, realPath[^1]) > jump * jump) { BreakPath(f, cursor); realLen = 0; }
        else if (Vector2.DistanceSquared(cursor, realPath[^1]) >= 0.01f) { realLen += Vector2.Distance(cursor, realPath[^1]); realPath.Add(cursor); }
        _velHistory.Add((cursor, now));
        while (_velHistory.Count > 2 && now - _velHistory[0].t > 0.06) _velHistory.RemoveAt(0);
        if (_velHistory.Count > 48) _velHistory.RemoveRange(0, _velHistory.Count - 48);

        // ----- velocity, speed, acceleration -----
        Vector2 vel = Vector2.Zero;
        if (_velHistory.Count >= 2)
        {
            var (p0, t0) = _velHistory[0];
            double span = now - t0;
            if (span > 0.004) vel = (cursor - p0) / (float)span;
        }
        float speed = vel.Length();
        float prevSpeed = _smoothSpeed;
        _smoothSpeed = MathX.Lerp(speed, _smoothSpeed, MathX.Damp(speed > _smoothSpeed ? 30f : 10f, dt));
        f.Velocity = vel;
        f.Speed = _smoothSpeed;
        f.SpeedNorm = _smoothSpeed / (1800f * Scale);
        f.Acceleration = dt > 0 ? (_smoothSpeed - prevSpeed) / dt : 0;
        f.Cursor = cursor;
        f.IdleTime = realLen < 0.5f ? f.IdleTime + dt : 0;

        if (!cursorVisible && _options.HideWhenCursorHidden)
        {
            // keep the head on the cursor but stop laying down new trail
            realPath.Clear(); realPath.Add(cursor);
            realLen = 0;
        }

        // ----- idle orbit -----
        var inter = _options.Interactions;
        bool idleOn = inter.IdleAnimation && f.IdleTime > inter.IdleDelay && f.IdleTime < inter.IdleDelay + IdleOrbitDuration && cursorVisible;
        _orbitAmp = MathX.Lerp(idleOn ? 1f : 0f, _orbitAmp, MathX.Damp(idleOn ? 2.5f : 25f, dt));
        f.IdleOrbit = _orbitAmp > 0.02f;
        if (f.IdleOrbit)
        {
            _orbitAngle += dt * 3.4f;
            float r = 18f * Scale * _orbitAmp * (1f + 0.15f * MathF.Sin(_orbitAngle * 0.37f));
            var virt = cursor + new Vector2(MathF.Cos(_orbitAngle), MathF.Sin(_orbitAngle)) * r;
            realPath.Clear();
            realPath.Add(_lastVirtual);
            realPath.Add(virt);
            realLen = Vector2.Distance(_lastVirtual, virt);
            f.Head = virt;
            _lastVirtual = virt;
            f.Speed = MathF.Max(f.Speed, 3.4f * r);
            f.Velocity = (virt - cursor) * 3.4f;
            f.SpeedNorm = f.Speed / (1800f * Scale);
        }
        else
        {
            _lastVirtual = cursor;
            // nudge the ribbon head ahead to hide the compositor's frame of latency
            var lead = _options.LatencyCompensation ? vel * 0.007f : Vector2.Zero;
            float maxLead = 18f * Scale;
            if (lead.LengthSquared() > maxLead * maxLead) lead = Vector2.Normalize(lead) * maxLead;
            f.Head = cursor + lead;
        }
        f.PathLength = realLen;
        _lastCursor = cursor;

        // ----- simulation environment -----
        _sim.Dt = dt; _sim.Time = (float)now; _sim.Scale = Scale;
        _sim.Quality = _options.Quality; _sim.Interactions = inter;
        int total = _options.Quality switch { QualityMode.Quality => 7000, QualityMode.Balanced => 4000, _ => 1600 };
        _sim.Density = _options.Quality switch { QualityMode.Quality => 1f, QualityMode.Balanced => 0.8f, _ => 0.55f };
        _sim.ParticleBudget = Math.Max(150, total / Math.Max(1, _layers.Count));

        // ----- discrete events -----
        _accentCooldown -= dt;
        if (inter.DirectionChangeAccents && _accentCooldown <= 0 && speed > 500f * Scale)
        {
            var dir = Vector2.Normalize(vel);
            if (_prevVelDir != Vector2.Zero && Vector2.Dot(dir, _prevVelDir) < -0.35f)
            {
                Burst(BurstKind.Accent, cursor);
                _accentCooldown = 0.15f;
            }
        }
        if (speed > 120f * Scale) _prevVelDir = Vector2.Normalize(vel);
        foreach (var e in events)
        {
            bool allowed = e.Kind switch
            {
                BurstKind.Click or BurstKind.MiddleClick => inter.ClickBursts,
                BurstKind.RightClick => inter.RightClickReaction,
                BurstKind.DoubleClick => inter.DoubleClickReaction,
                BurstKind.WheelUp or BurstKind.WheelDown => inter.WheelReaction,
                _ => true,
            };
            if (allowed) Burst(e.Kind, e.Position);
        }

        // ----- step layers -----
        int particles = 0;
        foreach (var l in _layers) { l.Effect.Update(f, _sim); particles += l.Effect.ParticleCount; }
        for (int i = _retiring.Count - 1; i >= 0; i--)
        {
            var r = _retiring[i];
            r.Update(f, _sim);
            particles += r.ParticleCount;
            if (r.IsEmpty) { r.Dispose(); _retiring.RemoveAt(i); }
        }
        ParticleCount = particles;
    }

    private void Burst(BurstKind kind, Vector2 pos)
    {
        foreach (var l in _layers) l.Effect.Burst(kind, pos, _input, _sim);
    }

    private void BreakPath(FrameInput f, Vector2 at)
    {
        f.Path.Clear();
        f.Path.Add(at);
        f.Teleported = true;
        _velHistory.Clear();
        _lastVirtual = at;
    }

    /// <summary>Lets the host inject a burst (used by the preview autopilot).</summary>
    public void InjectBurst(BurstKind kind, Vector2 pos) => Burst(kind, pos);

    /// <summary>Renders all layers onto the current device-context target, which covers <paramref name="view"/>.</summary>
    /// <returns>True when anything was drawn on this target.</returns>
    public bool Render(ID2D1Bitmap1 target, RectangleF view, ID2D1Bitmap1? cursorBitmap, Vector2 hotspot, Vector2 cursorSize)
    {
        _rc.BeginTarget(view);
        _rc.Scale = Scale;
        _rc.Time = (float)_lastTime;
        _rc.LowQuality = _options.Quality == QualityMode.Performance;
        _rc.CursorBitmap = cursorBitmap; _rc.CursorHotspot = hotspot; _rc.CursorSize = cursorSize;
        _pc.Scale = Scale; _pc.Time = (float)_lastTime; _pc.LowQuality = _rc.LowQuality;
        bool drew = false;
        foreach (var r in _retiring) drew |= _compositor.Draw(r, _rc, _pc, target, view, _options);
        foreach (var l in _layers) drew |= _compositor.Draw(l.Effect, _rc, _pc, target, view, _options);
        _gpu.DC.Transform = Matrix3x2.Identity;
        return drew;
    }

    /// <summary>Releases large transient surfaces while the scene is idle.</summary>
    public void Trim() => _compositor.Trim();

    public void Dispose()
    {
        foreach (var l in _layers) l.Effect.Dispose();
        foreach (var r in _retiring) r.Dispose();
        _layers.Clear(); _retiring.Clear();
        _compositor.Dispose();
    }
}
