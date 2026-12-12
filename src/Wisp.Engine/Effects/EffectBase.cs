using System.Numerics;
using Vortice.Direct2D1;
using Wisp.Engine.Core;
using Wisp.Engine.Input;
using Wisp.Engine.Model;
using Wisp.Engine.Rendering;

namespace Wisp.Engine.Effects;

/// <summary>
/// Base for every effect family. Update() advances the simulation once per frame;
/// Render() may run several times per frame (once per monitor) and must not mutate state.
/// </summary>
public abstract class EffectBase : IDisposable
{
    private static uint _seedCounter = 0x51ED27u;
    protected readonly Rng Rand = new(unchecked(_seedCounter += 0x9E3779B9u));
    /// <summary>An empty frame, fed to trails that are fading out so they stop growing.</summary>
    protected static readonly FrameInput NoInput = new();

    /// <summary>Current settings snapshot. Replaced (never mutated) when the user edits the layer.</summary>
    public LayerConfig Config { get; set; } = null!;

    /// <summary>Set when the layer was removed or changed family; the effect stops emitting and fades out.</summary>
    public bool Retiring { get; set; }

    public abstract void Update(FrameInput f, SimContext sim);
    public abstract void Render(RenderContext rc);

    /// <summary>True when nothing remains to draw.</summary>
    public abstract bool IsEmpty { get; }
    public virtual int ParticleCount => 0;

    /// <summary>Reaction to clicks, wheel and direction accents.</summary>
    public virtual void Burst(BurstKind kind, Vector2 pos, FrameInput f, SimContext sim) { }

    /// <summary>Effects that draw lines or need a custom post chain render into an offscreen layer.</summary>
    public virtual bool NeedsScratch => false;
    /// <summary>Whether bloom from the "glow" parameter applies.</summary>
    public virtual bool SupportsBloom => Config.Values.ContainsKey("glow");
    /// <summary>Bloom blur radius in pixels at 100% scale.</summary>
    public virtual float BloomRadius => 9f;

    /// <summary>Custom image chain applied to this layer's offscreen image, or null for the default.</summary>
    public virtual ID2D1Image? PostProcess(PostContext pc, ID2D1Image layer) => null;

    /// <summary>Called on the render thread before first use and after device loss.</summary>
    public virtual void CreateResources(GpuContext gpu) { }
    public virtual void Dispose() { }

    // ---------- helpers ----------
    protected float P(string key) => Config.Get(key);
    protected bool On(string key) => Config.GetBool(key);
    protected Gradient Palette => Config.Palette;
    /// <summary>Luminous layers accumulate light additively; solid layers paint over.</summary>
    protected bool Additive => Config.Blend == LayerBlend.Luminous;

    /// <summary>Picks a palette color according to the layer's color mapping.</summary>
    protected ColorF PaletteColor(float trailT, float ageT, float randomHue, float time)
    {
        int mode = Config.Values.ContainsKey("colorMode") ? Config.GetChoice("colorMode") : 0;
        return mode switch
        {
            0 => Palette.Sample(trailT),
            1 => Palette.Sample(ageT),
            2 => Palette.Sample(randomHue),
            _ => Palette.SampleWrapped(time * P("cycleSpeed") * 0.35f + trailT * 0.5f),
        };
    }

    /// <summary>Emission rate multiplier from speed, honouring the global speed sensitivity.</summary>
    protected float SpeedFactor(FrameInput f, SimContext sim, float response)
    {
        float k = response * sim.Interactions.SpeedSensitivity;
        return MathX.Lerp(1f, 0.35f + 1.3f * MathF.Min(1.6f, f.SpeedNorm), MathX.Clamp01(k));
    }

    protected float BurstScale(SimContext sim, BurstKind kind) => sim.Interactions.BurstIntensity * kind switch
    {
        BurstKind.DoubleClick => 1.9f,
        BurstKind.RightClick => 1.2f,
        BurstKind.Accent => 0.45f,
        BurstKind.WheelUp or BurstKind.WheelDown => 0.5f,
        _ => 1f,
    };

    /// <summary>Direction for wheel reactions: up for WheelUp, down for WheelDown, random otherwise.</summary>
    protected Vector2 BurstDir(BurstKind kind) => kind switch
    {
        BurstKind.WheelUp => new Vector2(Rand.Signed() * 0.45f, -1),
        BurstKind.WheelDown => new Vector2(Rand.Signed() * 0.45f, 1),
        _ => Rand.OnCircle(),
    };
}

/// <summary>Resources available to an effect's custom post-processing chain.</summary>
public sealed class PostContext
{
    public required GpuContext Gpu { get; init; }
    public float Scale { get; set; }
    public float Time { get; set; }
    public float Opacity { get; set; }
    public bool LowQuality { get; set; }
    /// <summary>Scene-to-target offset (the target's origin in scene space).</summary>
    public Vector2 Origin { get; set; }
}
