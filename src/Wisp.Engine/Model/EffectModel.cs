using System.Text.Json.Serialization;

namespace Wisp.Engine.Model;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EffectFamily
{
    Neon, Particles, Liquid, LightStreaks, Magic, Digital, Fire, Ice, Cosmic, Smoke,
    Electricity, Holographic, Geometry, Shapes, MotionBlur, Ink, Matrix, Bubbles, Silk, Spectrum,
}

/// <summary>How a layer is composited onto the desktop.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LayerBlend
{
    /// <summary>Adds light: glows brighten what is under them, stay visible on light backgrounds.</summary>
    Luminous,
    /// <summary>Ordinary painted look: covers what is under it.</summary>
    Solid,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum QualityMode { Quality, Balanced, Performance }

public enum ParamKind { Slider, Toggle, Choice }

/// <summary>Describes one tweakable parameter of an effect family. The UI builds its controls from these.</summary>
public sealed class ParamDef
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public string Group { get; init; } = "Shape";
    public ParamKind Kind { get; init; } = ParamKind.Slider;
    public float Min { get; init; }
    public float Max { get; init; } = 1;
    public float Default { get; init; }
    public float Step { get; init; } = 0.01f;
    /// <summary>Display format: "%" shows Min..Max as a percentage, "s" seconds, "px" pixels, "x" multiplier, "" plain, "deg" degrees.</summary>
    public string Unit { get; init; } = "";
    public string[]? Choices { get; init; }
    public string? Hint { get; init; }

    public string Format(float v) => Unit switch
    {
        "%" => $"{v * 100:0}%",
        "s" => $"{v:0.00} s",
        "px" => $"{v:0} px",
        "x" => $"{v:0.00}×",
        "deg" => $"{v:0}°",
        "int" => $"{v:0}",
        _ => $"{v:0.00}",
    };
}

/// <summary>One layer of a composition: an effect family plus its settings.</summary>
public sealed class LayerConfig
{
    public EffectFamily Family { get; set; }
    public bool Enabled { get; set; } = true;
    public float Opacity { get; set; } = 1f;
    public LayerBlend Blend { get; set; } = LayerBlend.Luminous;
    public Gradient Palette { get; set; } = Gradient.Solid("#FFFFFF");
    public Dictionary<string, float> Values { get; set; } = new();

    /// <summary>Stable id so the engine can keep a layer's live particles across edits.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    public float Get(string key)
    {
        if (Values.TryGetValue(key, out var v)) return v;
        return EffectCatalog.Get(Family).DefaultOf(key);
    }

    public bool GetBool(string key) => Get(key) >= 0.5f;
    public int GetChoice(string key) => (int)MathF.Round(Get(key));

    public LayerConfig Clone() => new()
    {
        Family = Family, Enabled = Enabled, Opacity = Opacity, Blend = Blend,
        Palette = Palette.Clone(), Values = new Dictionary<string, float>(Values), Id = Id,
    };
}

/// <summary>A stack of layers rendered together. Saved as a preset.</summary>
public sealed class CompositionConfig
{
    public List<LayerConfig> Layers { get; set; } = new();
    public CompositionConfig Clone() => new() { Layers = Layers.Select(l => l.Clone()).ToList() };
}

public sealed class InteractionSettings
{
    public bool ClickBursts { get; set; } = true;
    public bool RightClickReaction { get; set; } = true;
    public bool DoubleClickReaction { get; set; } = true;
    public bool WheelReaction { get; set; } = true;
    public bool IdleAnimation { get; set; } = true;
    public bool DirectionChangeAccents { get; set; } = false;
    /// <summary>How strongly speed and acceleration scale emission and intensity (0..2).</summary>
    public float SpeedSensitivity { get; set; } = 1f;
    /// <summary>Burst size multiplier (0.25..2).</summary>
    public float BurstIntensity { get; set; } = 1f;
    /// <summary>Seconds of stillness before the idle animation starts.</summary>
    public float IdleDelay { get; set; } = 1.2f;

    public InteractionSettings Clone() => (InteractionSettings)MemberwiseClone();
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MonitorMode { AllMonitors, PrimaryOnly }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ScalingMode { FollowDisplayScaling, FixedPixels }

/// <summary>Runtime engine options (a subset of the app settings).</summary>
public sealed class EngineOptions
{
    public QualityMode Quality { get; set; } = QualityMode.Balanced;
    public InteractionSettings Interactions { get; set; } = new();
    public MonitorMode Monitors { get; set; } = MonitorMode.AllMonitors;
    public ScalingMode Scaling { get; set; } = ScalingMode.FollowDisplayScaling;
    public bool HideWhenCursorHidden { get; set; } = true;
    public bool PauseInFullscreen { get; set; } = true;
    public bool LatencyCompensation { get; set; } = true;
    /// <summary>Adds a faint contact shadow under luminous layers so glows stay readable on light backgrounds.</summary>
    public bool ContrastOnLight { get; set; } = true;
    /// <summary>0 = unlimited (display rate).</summary>
    public int FrameRateCap { get; set; } = 0;

    public EngineOptions Clone()
    {
        var c = (EngineOptions)MemberwiseClone();
        c.Interactions = Interactions.Clone();
        return c;
    }
}
