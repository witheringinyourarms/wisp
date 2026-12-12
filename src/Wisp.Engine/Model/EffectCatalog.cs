namespace Wisp.Engine.Model;

/// <summary>Static description of an effect family: name, category, parameters and defaults.</summary>
public sealed class EffectInfo
{
    public required EffectFamily Family { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string Category { get; init; }
    public required IReadOnlyList<ParamDef> Params { get; init; }
    public required Gradient DefaultPalette { get; init; }
    public LayerBlend DefaultBlend { get; init; } = LayerBlend.Luminous;
    /// <summary>True when the effect reads best over a light surface (dark ink, for example).</summary>
    public bool PrefersLightBackground { get; init; }

    public float DefaultOf(string key)
    {
        foreach (var p in Params) if (p.Key == key) return p.Default;
        return 0f;
    }

    public bool Has(string key) => Params.Any(p => p.Key == key);

    public LayerConfig CreateLayer() => new()
    {
        Family = Family,
        Blend = DefaultBlend,
        Palette = DefaultPalette.Clone(),
        Values = Params.ToDictionary(p => p.Key, p => p.Default),
    };
}

public static class EffectCatalog
{
    public const string Light = "Light", ParticlesCat = "Particles", Elements = "Elements", DigitalCat = "Digital";
    public static readonly string[] Categories = { Light, ParticlesCat, Elements, DigitalCat };

    private static Dictionary<EffectFamily, EffectInfo>? _infos;
    private static Dictionary<EffectFamily, EffectInfo> Infos => _infos ??= Build();
    public static IReadOnlyCollection<EffectInfo> All => Infos.Values;
    public static EffectInfo Get(EffectFamily f) => Infos[f];

    // ---- param builders ----
    private static ParamDef S(string key, string label, string group, float min, float max, float def, string unit = "", float step = 0.01f, string? hint = null) =>
        new() { Key = key, Label = label, Group = group, Min = min, Max = max, Default = def, Unit = unit, Step = step, Hint = hint };
    private static ParamDef T(string key, string label, string group, bool def, string? hint = null) =>
        new() { Key = key, Label = label, Group = group, Kind = ParamKind.Toggle, Min = 0, Max = 1, Default = def ? 1 : 0, Hint = hint };
    private static ParamDef C(string key, string label, string group, string[] choices, int def, string? hint = null) =>
        new() { Key = key, Label = label, Group = group, Kind = ParamKind.Choice, Min = 0, Max = choices.Length - 1, Default = def, Choices = choices, Step = 1, Hint = hint };

    private const string Shape = "Shape", Motion = "Motion", Look = "Look", Color = "Color";
    private static readonly string[] ColorModes = { "Along trail", "By age", "Random", "Cycle" };

    private static ParamDef Glow(float d) => S("glow", "Glow intensity", Look, 0, 1, d, "%", hint: "Bloom around bright areas");
    private static ParamDef ColorMode(int d) => C("colorMode", "Color mapping", Color, ColorModes, d, "How the palette maps onto the trail");
    private static ParamDef Cycle(float d) => S("cycleSpeed", "Cycle speed", Color, 0, 2, d, "x", hint: "Used by the Cycle mapping");
    private static ParamDef Speed(float d) => S("speedResponse", "Speed response", Motion, 0, 1, d, "%", hint: "How much faster movement changes the effect");

    private static Dictionary<EffectFamily, EffectInfo> Build()
    {
        var list = new List<EffectInfo>
        {
            new()
            {
                Family = EffectFamily.Neon, Name = "Neon", Category = Light,
                Description = "A glowing tube of light with a white-hot core and soft bloom.",
                DefaultPalette = new Gradient((0, "#7CF7FF"), (0.55f, "#4D7CFF"), (1, "#B04DFF")),
                Params = new[]
                {
                    S("length", "Trail length", Shape, 0.08f, 1.5f, 0.42f, "s"),
                    S("thickness", "Thickness", Shape, 1, 24, 6, "px", 0.5f),
                    S("taper", "Taper", Shape, 0, 1, 0.75f, "%"),
                    S("core", "Hot core", Look, 0, 1, 0.6f, "%", hint: "How white the centre of the tube burns"),
                    Glow(0.75f),
                    S("flicker", "Flicker", Look, 0, 1, 0.08f, "%"),
                    Speed(0.45f),
                    ColorMode(0), Cycle(0.5f),
                },
            },
            new()
            {
                Family = EffectFamily.Particles, Name = "Particles", Category = ParticlesCat,
                Description = "A stream of soft points that inherit your motion and drift apart.",
                DefaultPalette = new Gradient((0, "#FFFFFF"), (0.5f, "#9FD8FF"), (1, "#5B8CFF")),
                Params = new[]
                {
                    S("count", "Density", Shape, 0.1f, 3, 1, "x"),
                    S("size", "Particle size", Shape, 1, 14, 4, "px", 0.5f),
                    S("fade", "Fade duration", Motion, 0.2f, 3, 1.1f, "s"),
                    S("dispersion", "Dispersion", Motion, 0, 1, 0.45f, "%"),
                    Speed(0.6f),
                    S("gravity", "Gravity", Motion, -1, 1, 0, "", hint: "Negative values float upward"),
                    S("turbulence", "Turbulence", Motion, 0, 1, 0.25f, "%"),
                    S("drag", "Drag", Motion, 0, 1, 0.4f, "%"),
                    Glow(0.35f),
                    ColorMode(2), Cycle(0.4f),
                },
            },
            new()
            {
                Family = EffectFamily.Liquid, Name = "Liquid", Category = Elements,
                Description = "Droplets that merge into one fluid body, with metallic highlights.",
                DefaultBlend = LayerBlend.Solid,
                DefaultPalette = new Gradient((0, "#E9F1FF"), (0.5f, "#9AA8C2"), (1, "#4A5672")),
                Params = new[]
                {
                    S("size", "Droplet size", Shape, 6, 40, 15, "px", 0.5f),
                    S("count", "Density", Shape, 0.3f, 2, 1, "x"),
                    S("fade", "Lifetime", Motion, 0.2f, 2.5f, 0.8f, "s"),
                    S("cohesion", "Cohesion", Shape, 0, 1, 0.55f, "%", hint: "How readily droplets fuse together"),
                    S("metallic", "Metallic shine", Look, 0, 1, 0.65f, "%"),
                    S("gravity", "Drip", Motion, 0, 1, 0.15f, "%"),
                    S("turbulence", "Wobble", Motion, 0, 1, 0.3f, "%"),
                    ColorMode(1), Cycle(0.3f),
                },
            },
            new()
            {
                Family = EffectFamily.LightStreaks, Name = "Light Streaks", Category = Light,
                Description = "Long-exposure ribbons of light, like headlights through a night shutter.",
                DefaultPalette = new Gradient((0, "#FFF4E0"), (0.4f, "#FFB45C"), (1, "#FF3D6E")),
                Params = new[]
                {
                    S("length", "Exposure", Shape, 0.3f, 4, 1.6f, "s"),
                    S("thickness", "Thickness", Shape, 0.5f, 8, 2.4f, "px", 0.1f),
                    S("strands", "Strands", Shape, 1, 7, 3, "int", 1),
                    S("spread", "Strand spread", Shape, 2, 30, 7, "px", 0.5f),
                    S("taper", "Taper", Shape, 0, 1, 0.85f, "%"),
                    S("shimmer", "Shimmer", Look, 0, 1, 0.3f, "%"),
                    Glow(0.55f),
                    ColorMode(0), Cycle(0.5f),
                },
            },
            new()
            {
                Family = EffectFamily.Magic, Name = "Magic", Category = ParticlesCat,
                Description = "Twinkling four-point stars, glitter and drifting orbs of light.",
                DefaultPalette = new Gradient((0, "#FFF6C9"), (0.5f, "#FFD36B"), (1, "#FF8FD8")),
                Params = new[]
                {
                    S("count", "Density", Shape, 0.1f, 3, 1, "x"),
                    S("size", "Sparkle size", Shape, 4, 28, 11, "px", 0.5f),
                    S("fade", "Fade duration", Motion, 0.4f, 3, 1.2f, "s"),
                    S("twinkle", "Twinkle", Look, 0, 1, 0.8f, "%"),
                    S("orbs", "Orbs", Look, 0, 1, 0.35f, "%"),
                    S("gravity", "Gravity", Motion, -1, 1, 0.25f, ""),
                    S("dispersion", "Dispersion", Motion, 0, 1, 0.5f, "%"),
                    Glow(0.5f),
                    ColorMode(2), Cycle(0.5f),
                },
            },
            new()
            {
                Family = EffectFamily.Digital, Name = "Digital", Category = DigitalCat,
                Description = "Pixel fragments snapped to a grid, with glitch blocks and RGB split.",
                DefaultPalette = new Gradient((0, "#00FFC6"), (0.5f, "#00A3FF"), (1, "#8A2BFF")),
                Params = new[]
                {
                    S("size", "Pixel size", Shape, 3, 16, 7, "px", 1),
                    S("count", "Density", Shape, 0.2f, 3, 1, "x"),
                    S("fade", "Decay", Motion, 0.2f, 2, 0.65f, "s"),
                    S("glitch", "Glitch", Look, 0, 1, 0.5f, "%"),
                    S("rgbSplit", "RGB split", Look, 0, 10, 3, "px", 0.5f),
                    T("snap", "Snap to grid", Shape, true),
                    Speed(0.5f),
                    ColorMode(2), Cycle(0.6f),
                },
            },
            new()
            {
                Family = EffectFamily.Fire, Name = "Fire", Category = Elements,
                Description = "Flickering flame with rising embers, sparks and a wisp of smoke.",
                DefaultPalette = new Gradient((0, "#FFF7D6"), (0.25f, "#FFC53D"), (0.6f, "#FF5A1F"), (1, "#7A1010")),
                Params = new[]
                {
                    S("count", "Intensity", Shape, 0.2f, 3, 1, "x"),
                    S("size", "Flame size", Shape, 6, 44, 18, "px", 0.5f),
                    S("fade", "Burn time", Motion, 0.3f, 2.5f, 0.85f, "s"),
                    S("turbulence", "Heat turbulence", Motion, 0, 1, 0.6f, "%"),
                    S("rise", "Rise", Motion, 0, 1, 0.6f, "%"),
                    S("sparks", "Sparks", Look, 0, 1, 0.5f, "%"),
                    S("smoke", "Smoke", Look, 0, 1, 0.25f, "%"),
                    Glow(0.55f),
                },
            },
            new()
            {
                Family = EffectFamily.Ice, Name = "Ice", Category = Elements,
                Description = "Frost that crystallises along your path, with shards and snow.",
                DefaultPalette = new Gradient((0, "#FFFFFF"), (0.45f, "#BDEBFF"), (1, "#4FA9FF")),
                Params = new[]
                {
                    S("thickness", "Frost line", Shape, 0.5f, 6, 1.4f, "px", 0.1f),
                    S("length", "Frost duration", Motion, 0.5f, 4, 1.8f, "s"),
                    S("frost", "Frost ferns", Look, 0, 1, 0.6f, "%"),
                    S("shards", "Shards", Look, 0, 1, 0.55f, "%"),
                    S("size", "Crystal size", Shape, 4, 26, 11, "px", 0.5f),
                    S("sparkle", "Glints", Look, 0, 1, 0.5f, "%"),
                    S("gravity", "Snowfall", Motion, 0, 1, 0.3f, "%"),
                    Glow(0.4f),
                },
            },
            new()
            {
                Family = EffectFamily.Cosmic, Name = "Cosmic", Category = ParticlesCat,
                Description = "Nebula clouds and stardust, with motes caught in orbit around you.",
                DefaultPalette = new Gradient((0, "#FFE3FF"), (0.35f, "#B46BFF"), (0.7f, "#4B3BFF"), (1, "#00C2FF")),
                Params = new[]
                {
                    S("count", "Density", Shape, 0.2f, 3, 1, "x"),
                    S("size", "Dust size", Shape, 1, 8, 2.6f, "px", 0.1f),
                    S("fade", "Lifetime", Motion, 0.8f, 5, 2.4f, "s"),
                    S("nebula", "Nebula", Look, 0, 1, 0.6f, "%"),
                    S("orbit", "Orbit pull", Motion, 0, 1, 0.5f, "%"),
                    S("stars", "Stars", Look, 0, 1, 0.6f, "%"),
                    S("turbulence", "Drift", Motion, 0, 1, 0.3f, "%"),
                    Glow(0.6f),
                    ColorMode(2), Cycle(0.25f),
                },
            },
            new()
            {
                Family = EffectFamily.Smoke, Name = "Smoke", Category = Elements,
                Description = "Soft vapour that billows, curls and thins into the air.",
                DefaultBlend = LayerBlend.Solid,
                DefaultPalette = new Gradient((0, "#F4F6FA"), (1, "#8C93A3")),
                Params = new[]
                {
                    S("count", "Density", Shape, 0.2f, 2.5f, 1, "x"),
                    S("size", "Puff size", Shape, 10, 90, 36, "px", 1),
                    S("fade", "Linger", Motion, 0.8f, 5, 2.4f, "s"),
                    S("opacity", "Thickness", Look, 0.05f, 1, 0.3f, "%"),
                    S("expansion", "Expansion", Motion, 0, 3, 1.4f, "x"),
                    S("turbulence", "Curl", Motion, 0, 1, 0.55f, "%"),
                    S("rise", "Rise", Motion, 0, 1, 0.3f, "%"),
                    ColorMode(1), Cycle(0.2f),
                },
            },
            new()
            {
                Family = EffectFamily.Electricity, Name = "Electricity", Category = Elements,
                Description = "Forked lightning that re-strikes along your path and arcs outward.",
                DefaultPalette = new Gradient((0, "#FFFFFF"), (0.4f, "#9BE7FF"), (1, "#4F6BFF")),
                Params = new[]
                {
                    S("length", "Charge time", Shape, 0.05f, 0.7f, 0.26f, "s"),
                    S("thickness", "Bolt width", Shape, 0.5f, 5, 1.6f, "px", 0.1f),
                    S("chaos", "Chaos", Shape, 0, 1, 0.6f, "%"),
                    S("branches", "Branching", Shape, 0, 1, 0.5f, "%"),
                    S("rate", "Strike rate", Motion, 2, 45, 22, "int", 1, "Re-strikes per second"),
                    S("reach", "Arc reach", Shape, 0, 140, 46, "px", 1),
                    S("sparks", "Sparks", Look, 0, 1, 0.35f, "%"),
                    Glow(0.85f),
                },
            },
            new()
            {
                Family = EffectFamily.Holographic, Name = "Holographic", Category = Light,
                Description = "An iridescent band whose colours shift with its angle, like foil.",
                DefaultPalette = new Gradient((0, "#FF9DE2"), (0.25f, "#9DE8FF"), (0.5f, "#C8FFB0"), (0.75f, "#FFE59D"), (1, "#C49DFF")),
                Params = new[]
                {
                    S("length", "Trail length", Shape, 0.1f, 1.8f, 0.6f, "s"),
                    S("thickness", "Thickness", Shape, 2, 32, 11, "px", 0.5f),
                    S("bands", "Interference", Look, 1, 8, 3, "", 0.1f, "How many colour bands span the trail"),
                    S("shimmer", "Shimmer speed", Look, 0, 2, 0.8f, "x"),
                    S("chroma", "Chromatic split", Look, 0, 12, 2f, "px", 0.5f),
                    S("taper", "Taper", Shape, 0, 1, 0.6f, "%"),
                    Glow(0.35f),
                },
            },
            new()
            {
                Family = EffectFamily.Geometry, Name = "Geometry", Category = DigitalCat,
                Description = "Spinning wireframe polygons whose vertices link into a plexus.",
                DefaultPalette = new Gradient((0, "#FFFFFF"), (0.5f, "#7FD1FF"), (1, "#6E6BFF")),
                Params = new[]
                {
                    C("shape", "Shape", Shape, new[] { "Triangle", "Square", "Hexagon", "Mixed" }, 3),
                    S("count", "Density", Shape, 0.2f, 2.5f, 1, "x"),
                    S("size", "Shape size", Shape, 4, 44, 15, "px", 0.5f),
                    S("fade", "Lifetime", Motion, 0.4f, 3, 1.4f, "s"),
                    S("connect", "Link distance", Shape, 0, 220, 90, "px", 1),
                    S("lineWidth", "Line width", Look, 0.5f, 3, 1, "px", 0.1f),
                    S("spin", "Spin", Motion, 0, 1, 0.5f, "%"),
                    S("dispersion", "Dispersion", Motion, 0, 1, 0.35f, "%"),
                    Glow(0.3f),
                    ColorMode(1), Cycle(0.3f),
                },
            },
            new()
            {
                Family = EffectFamily.Shapes, Name = "Shapes", Category = ParticlesCat,
                Description = "Stars, hearts and symbols that pop out, spin and tumble away.",
                DefaultBlend = LayerBlend.Solid,
                DefaultPalette = new Gradient((0, "#FF5E8A"), (0.5f, "#FFC06B"), (1, "#7C6BFF")),
                Params = new[]
                {
                    C("shape", "Shape", Shape, new[] { "Star", "Heart", "Circle", "Square", "Triangle", "Diamond", "Hexagon", "Cross", "Moon", "Flower", "Mixed" }, 0),
                    S("count", "Density", Shape, 0.1f, 2.5f, 0.8f, "x"),
                    S("size", "Size", Shape, 6, 44, 15, "px", 0.5f),
                    S("fade", "Lifetime", Motion, 0.4f, 3, 1.2f, "s"),
                    S("pop", "Pop-in", Look, 0, 1, 0.8f, "%", hint: "Springy overshoot as each shape appears"),
                    S("spin", "Spin", Motion, 0, 1, 0.5f, "%"),
                    S("gravity", "Gravity", Motion, -1, 1, 0.45f, ""),
                    S("dispersion", "Dispersion", Motion, 0, 1, 0.5f, "%"),
                    ColorMode(2), Cycle(0.5f),
                },
            },
            new()
            {
                Family = EffectFamily.MotionBlur, Name = "Motion Blur", Category = DigitalCat,
                Description = "Afterimages of your real cursor, smeared along its velocity.",
                DefaultBlend = LayerBlend.Solid,
                DefaultPalette = new Gradient((0, "#FFFFFF"), (1, "#8FB8FF")),
                Params = new[]
                {
                    S("ghosts", "Afterimages", Shape, 2, 24, 9, "int", 1),
                    S("length", "Persistence", Motion, 0.05f, 0.7f, 0.22f, "s"),
                    S("blur", "Velocity blur", Look, 0, 1, 0.25f, "%"),
                    S("tint", "Tint", Color, 0, 1, 0.25f, "%", hint: "Blend afterimages toward the palette"),
                    S("fadeCurve", "Fade curve", Look, 0.3f, 3, 1.2f, "x"),
                    Speed(0.6f),
                },
            },
            new()
            {
                Family = EffectFamily.Ink, Name = "Ink", Category = Elements, PrefersLightBackground = true,
                Description = "Brushed ink that bleeds into the paper and dries away.",
                DefaultBlend = LayerBlend.Solid,
                DefaultPalette = new Gradient((0, "#14161C"), (1, "#2B3A67")),
                Params = new[]
                {
                    S("thickness", "Brush width", Shape, 2, 34, 11, "px", 0.5f),
                    S("length", "Drying time", Motion, 0.8f, 8, 2.8f, "s"),
                    S("pressure", "Pressure", Shape, 0, 1, 0.6f, "%", hint: "Fast strokes get thinner like a real brush"),
                    S("bleed", "Bleed", Look, 0, 1, 0.55f, "%"),
                    S("spread", "Spread", Motion, 0, 1, 0.45f, "%"),
                    S("splatter", "Splatter", Look, 0, 1, 0.35f, "%"),
                    ColorMode(1), Cycle(0.2f),
                },
            },
            new()
            {
                Family = EffectFamily.Matrix, Name = "Matrix", Category = DigitalCat,
                Description = "Columns of glyphs rain down from where your cursor passes.",
                DefaultPalette = new Gradient((0, "#E8FFE8"), (0.3f, "#5CFF7A"), (1, "#0B5A1E")),
                Params = new[]
                {
                    S("size", "Glyph size", Shape, 8, 30, 14, "px", 0.5f),
                    S("count", "Density", Shape, 0.2f, 3, 1, "x"),
                    S("fade", "Column life", Motion, 0.5f, 4, 1.6f, "s"),
                    S("fall", "Fall speed", Motion, 40, 800, 260, "int", 5),
                    S("columnLength", "Column length", Shape, 3, 22, 9, "int", 1),
                    S("mutate", "Glyph mutation", Look, 0, 1, 0.5f, "%"),
                    T("mirror", "Mirrored glyphs", Look, true),
                    Glow(0.45f),
                },
            },
            new()
            {
                Family = EffectFamily.Bubbles, Name = "Bubbles", Category = ParticlesCat,
                Description = "Translucent soap bubbles that wobble up, merge and pop.",
                DefaultBlend = LayerBlend.Solid,
                DefaultPalette = new Gradient((0, "#9EF0FF"), (0.5f, "#D6A6FF"), (1, "#FFB3DA")),
                Params = new[]
                {
                    S("count", "Density", Shape, 0.1f, 2, 0.6f, "x"),
                    S("size", "Bubble size", Shape, 6, 56, 20, "px", 0.5f),
                    S("fade", "Lifetime", Motion, 1, 7, 3, "s"),
                    S("rise", "Buoyancy", Motion, 0, 1, 0.5f, "%"),
                    S("wobble", "Wobble", Motion, 0, 1, 0.5f, "%"),
                    S("iridescence", "Iridescence", Look, 0, 1, 0.7f, "%"),
                    T("merge", "Merge on contact", Look, true),
                    T("pop", "Pop at end of life", Look, true),
                },
            },
            new()
            {
                Family = EffectFamily.Silk, Name = "Silk", Category = Light,
                Description = "Several fabric ribbons that lag, twist and catch the light.",
                DefaultPalette = new Gradient((0, "#FFB3CF"), (0.5f, "#E65C9C"), (1, "#7C4DFF")),
                Params = new[]
                {
                    S("ribbons", "Ribbons", Shape, 1, 6, 3, "int", 1),
                    S("thickness", "Width", Shape, 2, 32, 12, "px", 0.5f),
                    S("length", "Length", Shape, 0.3f, 2.5f, 1.1f, "s"),
                    S("flow", "Flow", Motion, 0, 1, 0.5f, "%", hint: "Lower is tighter to the cursor, higher is lazier"),
                    S("twist", "Twist", Look, 0, 1, 0.6f, "%"),
                    S("sheen", "Sheen", Look, 0, 1, 0.7f, "%"),
                    S("spread", "Spread", Shape, 0, 40, 14, "px", 0.5f),
                    Glow(0.25f),
                },
            },
            new()
            {
                Family = EffectFamily.Spectrum, Name = "Spectrum", Category = Light,
                Description = "Parallel rainbow bands rippling in a travelling wave.",
                DefaultPalette = new Gradient((0, "#FF3B3B"), (0.17f, "#FF9F1C"), (0.33f, "#FFE53B"), (0.5f, "#2BFF88"), (0.67f, "#2BD9FF"), (0.83f, "#5B5BFF"), (1, "#FF3BF2")),
                Params = new[]
                {
                    S("length", "Trail length", Shape, 0.2f, 2, 0.8f, "s"),
                    S("thickness", "Band width", Shape, 1, 16, 4, "px", 0.5f),
                    S("bands", "Bands", Shape, 1, 7, 5, "int", 1),
                    S("amplitude", "Wave height", Shape, 0, 32, 9, "px", 0.5f),
                    S("frequency", "Wave frequency", Shape, 0.5f, 6, 2.2f, "x"),
                    S("cycleSpeed", "Colour cycling", Color, 0, 2, 0.7f, "x"),
                    Glow(0.5f),
                },
            },
        };
        return list.ToDictionary(i => i.Family);
    }
}
