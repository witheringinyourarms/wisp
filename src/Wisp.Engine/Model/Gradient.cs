using System.Text.Json.Serialization;
using Wisp.Engine.Core;

namespace Wisp.Engine.Model;

public sealed class GradientStop
{
    public float Position { get; set; }
    public string Color { get; set; } = "#FFFFFF";

    public GradientStop() { }
    public GradientStop(float position, string color) { Position = position; Color = color; }
}

/// <summary>
/// Multi-stop color gradient. The engine samples it through a 256-entry lookup table,
/// so effects can query colors per particle without cost.
/// </summary>
public sealed class Gradient
{
    public List<GradientStop> Stops { get; set; } = new();

    [JsonIgnore] private ColorF[]? _lut;

    public Gradient() { }
    public Gradient(params (float pos, string hex)[] stops)
    {
        foreach (var (p, h) in stops) Stops.Add(new GradientStop(p, h));
    }

    public static Gradient Solid(string hex) => new((0f, hex), (1f, hex));

    public Gradient Clone() => new() { Stops = Stops.Select(s => new GradientStop(s.Position, s.Color)).ToList() };

    /// <summary>Call after mutating stops so the lookup table is rebuilt.</summary>
    public void Invalidate() => _lut = null;

    public ColorF Sample(float t)
    {
        var lut = _lut ??= BuildLut();
        int i = (int)(MathX.Clamp01(t) * 255f + 0.5f);
        return lut[i];
    }

    /// <summary>Samples treating the gradient as cyclic (for hue-cycling modes).</summary>
    public ColorF SampleWrapped(float t) => Sample(t - MathF.Floor(t));

    private ColorF[] BuildLut()
    {
        var lut = new ColorF[256];
        var stops = Stops.Count == 0
            ? new List<(float p, ColorF c)> { (0, ColorF.White), (1, ColorF.White) }
            : Stops.OrderBy(s => s.Position).Select(s => (p: MathX.Clamp01(s.Position), c: ColorF.Hex(s.Color))).ToList();
        for (int i = 0; i < 256; i++)
        {
            float t = i / 255f;
            if (t <= stops[0].p) { lut[i] = stops[0].c; continue; }
            if (t >= stops[^1].p) { lut[i] = stops[^1].c; continue; }
            for (int s = 0; s < stops.Count - 1; s++)
            {
                if (t >= stops[s].p && t <= stops[s + 1].p)
                {
                    float span = stops[s + 1].p - stops[s].p;
                    float f = span <= 1e-6f ? 0 : (t - stops[s].p) / span;
                    lut[i] = ColorF.Lerp(stops[s].c, stops[s + 1].c, f);
                    break;
                }
            }
        }
        return lut;
    }
}
