using System.Security.Cryptography;
using System.Text;
using Wisp.Engine.Model;
using F = Wisp.Engine.Model.EffectFamily;

namespace Wisp.Data;

/// <summary>
/// The built-in preset collection. Each family's first preset is its "signature" look shown on
/// Explore. Ids are derived from names so favourites and recents survive app updates.
/// </summary>
public static class PresetLibrary
{
    public static IReadOnlyList<Preset> BuiltIns { get; } = Build();

    public static Preset Signature(F family) => BuiltIns.First(p => p.SignatureOf == family);

    private static Guid StableId(string name) => new(MD5.HashData(Encoding.UTF8.GetBytes("wisp.builtin." + name)));

    private static Gradient G(params string[] hex)
    {
        var g = new Gradient();
        for (int i = 0; i < hex.Length; i++) g.Stops.Add(new GradientStop(hex.Length == 1 ? 0 : i / (float)(hex.Length - 1), hex[i]));
        if (hex.Length == 1) g.Stops.Add(new GradientStop(1, hex[0]));
        return g;
    }

    private static LayerConfig L(F family, Gradient? palette = null, LayerBlend? blend = null, float opacity = 1f, params (string key, float value)[] values)
    {
        var layer = EffectCatalog.Get(family).CreateLayer();
        if (palette != null) layer.Palette = palette;
        if (blend != null) layer.Blend = blend.Value;
        layer.Opacity = opacity;
        foreach (var (k, v) in values) layer.Values[k] = v;
        return layer;
    }

    private static Preset P(string name, string description, params LayerConfig[] layers)
    {
        var p = new Preset { Id = StableId(name), Name = name, Description = description, IsBuiltIn = true, CreatedUtc = new DateTime(2026, 1, 1) };
        // stable layer ids too, so switching between built-ins never mixes particle state
        int i = 0;
        foreach (var l in layers) { l.Id = new Guid(MD5.HashData(Encoding.UTF8.GetBytes($"wisp.layer.{name}.{i++}"))); p.Composition.Layers.Add(l); }
        return p;
    }

    private static Preset Sig(F family, string name, string description, params LayerConfig[] layers)
    {
        var p = P(name, description, layers);
        p.SignatureOf = family;
        return p;
    }

    private static List<Preset> Build()
    {
        var list = new List<Preset>
        {
            // ---------------- Neon ----------------
            Sig(F.Neon, "Electric Violet", "A violet neon tube with a white-hot core.",
                L(F.Neon, G("#F0E4FF", "#A35CFF", "#5B2BFF"), values: new[] { ("thickness", 7f), ("glow", 0.85f) })),
            P("Arctic Pulse", "Icy cyan neon that flickers like a cold tube light.",
                L(F.Neon, G("#E9FDFF", "#5CE1FF", "#2E7BFF"), values: new[] { ("flicker", 0.3f), ("length", 0.6f), ("thickness", 5f) })),
            P("Miami Night", "Warm sunset neon cycling through coral and magenta.",
                L(F.Neon, G("#FFE3A8", "#FF7A59", "#FF2E88", "#9B3DFF"), values: new[] { ("thickness", 9f), ("taper", 0.5f), ("colorMode", 3f), ("cycleSpeed", 0.8f) })),
            P("Afterglow", "A long, soft neon that lingers well after you stop.",
                L(F.Neon, G("#FFB86B", "#FF5E7E", "#7A4DFF"), values: new[] { ("length", 1.25f), ("thickness", 4f), ("glow", 1f), ("core", 0.2f), ("taper", 0.9f) })),

            // ---------------- Particles ----------------
            Sig(F.Particles, "Comet Dust", "Fine blue-white dust thrown off by every movement.",
                L(F.Particles, G("#FFFFFF", "#9FD8FF", "#5B8CFF"), values: new[] { ("speedResponse", 0.9f), ("dispersion", 0.25f), ("drag", 0.25f), ("fade", 0.8f) })),
            P("Firefly Field", "Lazy green-gold lights that wander off on the breeze.",
                L(F.Particles, G("#FFF7A1", "#B6FF5C", "#3CFF9E"), values: new[] { ("size", 5f), ("turbulence", 0.75f), ("gravity", -0.12f), ("fade", 2.2f), ("count", 0.5f), ("drag", 0.7f) })),
            P("Pollen Drift", "Warm motes that float upward and scatter.",
                L(F.Particles, G("#FFF1C9", "#FFC56B", "#FF8A3D"), values: new[] { ("gravity", -0.3f), ("turbulence", 0.5f), ("dispersion", 0.7f), ("size", 3f), ("count", 1.4f) })),

            // ---------------- Liquid ----------------
            Sig(F.Liquid, "Liquid Chrome", "Mirror-bright metal droplets that fuse as they flow.",
                L(F.Liquid)),
            P("Molten Gold", "Heavy gold that drips under its own weight.",
                L(F.Liquid, G("#FFF3C4", "#F2B33D", "#8A5A12"), values: new[] { ("metallic", 0.85f), ("gravity", 0.45f), ("size", 17f) })),
            P("Plasma Gel", "Glassy cyan-violet goo with a soft sheen.",
                L(F.Liquid, G("#9DFFF0", "#3DD6FF", "#7A5CFF"), values: new[] { ("metallic", 0.35f), ("cohesion", 0.72f), ("turbulence", 0.6f), ("colorMode", 0f) })),

            // ---------------- Light Streaks ----------------
            Sig(F.LightStreaks, "Long Exposure", "Three warm strands, like headlights through a slow shutter.",
                L(F.LightStreaks)),
            P("Neon Highway", "Five tight pink and cyan lanes that stretch far behind you.",
                L(F.LightStreaks, G("#FF4FD8", "#B84FFF", "#4FD8FF"), values: new[] { ("strands", 5f), ("spread", 4.5f), ("length", 2.4f), ("thickness", 1.6f), ("colorMode", 2f) })),
            P("Aurora", "Wide, shimmering curtains of green and violet light.",
                L(F.LightStreaks, G("#B8FFD0", "#3DFFC5", "#3D9BFF", "#9A6BFF"), values: new[] { ("strands", 4f), ("spread", 12f), ("shimmer", 0.85f), ("thickness", 3.2f), ("glow", 0.8f) })),

            // ---------------- Magic ----------------
            Sig(F.Magic, "Stardust", "Golden sparkles and glitter that twinkle as they fall.",
                L(F.Magic)),
            P("Fairy Dust", "Pink and lilac glitter with constant twinkle.",
                L(F.Magic, G("#FFFFFF", "#FFB3E6", "#C9A3FF"), values: new[] { ("gravity", 0.45f), ("twinkle", 1f), ("orbs", 0.15f), ("count", 1.4f) })),
            P("Arcane", "Floating violet orbs and rising star sparks.",
                L(F.Magic, G("#B9F3FF", "#7A7CFF", "#C44DFF"), values: new[] { ("orbs", 0.85f), ("gravity", -0.35f), ("size", 13f), ("glow", 0.7f) })),

            // ---------------- Digital ----------------
            Sig(F.Digital, "Glitch Core", "Grid-locked pixels with RGB split and dropped frames.",
                L(F.Digital)),
            P("Ghost Protocol", "Monochrome corrupted pixels with heavy glitching.",
                L(F.Digital, G("#FFFFFF", "#C8CED9", "#7C8595"), values: new[] { ("rgbSplit", 0f), ("glitch", 0.85f), ("size", 5f), ("fade", 0.45f) })),
            P("Vaporwave", "Chunky pastel pixels in pink, cyan and purple.",
                L(F.Digital, G("#FF71CE", "#01CDFE", "#B967FF"), values: new[] { ("size", 10f), ("rgbSplit", 5f), ("glitch", 0.3f), ("fade", 0.9f) })),

            // ---------------- Fire ----------------
            Sig(F.Fire, "Emberfall", "A trail of flame shedding glowing embers.",
                L(F.Fire)),
            P("Solar Flare", "Blinding white-gold fire with showers of sparks.",
                L(F.Fire, G("#FFFFFF", "#FFE36E", "#FF9D2E", "#FF4A1C"), values: new[] { ("size", 26f), ("sparks", 0.85f), ("count", 1.3f), ("smoke", 0f) })),
            P("Blue Flame", "Clean, hot blue flame with no smoke.",
                L(F.Fire, G("#F2FBFF", "#8FD3FF", "#2F6BFF", "#1A1466"), values: new[] { ("smoke", 0f), ("sparks", 0.3f), ("turbulence", 0.45f) })),

            // ---------------- Ice ----------------
            Sig(F.Ice, "Frostbite", "Frost that crystallises along your path.",
                L(F.Ice)),
            P("Glacier", "Deep blue ice shards breaking off a frozen line.",
                L(F.Ice, G("#E6F7FF", "#62B8FF", "#1F5BD6"), values: new[] { ("shards", 0.95f), ("frost", 0.3f), ("size", 14f), ("glow", 0.55f) })),
            P("Snowfall", "Gentle snowflakes drifting down from your cursor.",
                L(F.Ice, G("#FFFFFF", "#E8F4FF", "#B8D8FF"), values: new[] { ("frost", 0.15f), ("gravity", 1f), ("shards", 0.15f), ("sparkle", 0.3f), ("length", 3f), ("thickness", 0.8f) })),

            // ---------------- Cosmic ----------------
            Sig(F.Cosmic, "Nebula Drift", "Stardust and violet nebula clouds in slow orbit.",
                L(F.Cosmic)),
            P("Event Horizon", "Embers of light spiralling into the cursor.",
                L(F.Cosmic, G("#FFE3B8", "#FF7A3D", "#C2185B", "#2B0A3D"), values: new[] { ("orbit", 0.95f), ("nebula", 0.35f), ("turbulence", 0.15f) })),
            P("Galaxy", "Bright stars and pink-blue nebulae.",
                L(F.Cosmic, G("#FFFFFF", "#9EC5FF", "#6A4CFF", "#FF6AD5"), values: new[] { ("stars", 1f), ("nebula", 0.85f), ("count", 1.3f) })),

            // ---------------- Smoke ----------------
            Sig(F.Smoke, "Vapor", "Soft white vapour that billows and thins.",
                L(F.Smoke)),
            P("Incense", "A thin, curling ribbon of warm smoke rising upward.",
                L(F.Smoke, G("#EDE3D6", "#A8957F"), values: new[] { ("rise", 0.75f), ("turbulence", 0.85f), ("size", 22f), ("expansion", 2f), ("count", 0.8f) })),
            P("Dry Ice", "Heavy, low fog that spreads out and lingers.",
                L(F.Smoke, G("#FFFFFF", "#CFE8FF"), values: new[] { ("expansion", 2.6f), ("rise", 0f), ("turbulence", 0.3f), ("fade", 3.6f), ("size", 46f), ("opacity", 0.28f) })),

            // ---------------- Electricity ----------------
            Sig(F.Electricity, "Tesla Coil", "Forked lightning that keeps re-striking your path.",
                L(F.Electricity)),
            P("Violet Storm", "Purple lightning with long arcs into the air.",
                L(F.Electricity, G("#FFFFFF", "#D7A8FF", "#7A2BFF"), values: new[] { ("reach", 95f), ("branches", 0.7f), ("thickness", 2f) })),
            P("Static", "A thin, crackling charge that never sits still.",
                L(F.Electricity, G("#FFFFFF", "#CFF4FF", "#7FD1FF"), values: new[] { ("chaos", 0.95f), ("branches", 0.2f), ("reach", 18f), ("rate", 40f), ("thickness", 1f), ("length", 0.15f) })),

            // ---------------- Holographic ----------------
            Sig(F.Holographic, "Chromatic Flow", "An iridescent band that shifts colour as it turns.",
                L(F.Holographic)),
            P("Prism Foil", "A wide foil strip with fast-moving glints.",
                L(F.Holographic, values: new[] { ("thickness", 18f), ("bands", 5f), ("shimmer", 1.5f), ("chroma", 3f) })),
            P("Opal", "Milky opal with soft pastel fire.",
                L(F.Holographic, G("#FFFFFF", "#BFF4FF", "#FFD1F2", "#E3FFD1", "#FFFFFF"), values: new[] { ("chroma", 0f), ("bands", 1.5f), ("thickness", 9f), ("shimmer", 0.5f) })),

            // ---------------- Geometry ----------------
            Sig(F.Geometry, "Wireframe", "Spinning wireframe shapes linked into a mesh.",
                L(F.Geometry)),
            P("Constellation", "Tiny points joined by long, faint lines.",
                L(F.Geometry, G("#FFFFFF", "#C9DCFF"), values: new[] { ("size", 6f), ("connect", 150f), ("spin", 0.15f), ("lineWidth", 0.7f), ("count", 1.4f), ("fade", 2.2f) })),
            P("Hex Grid", "Mint and cyan hexagons in a tight lattice.",
                L(F.Geometry, G("#7CFFB2", "#29C6FF"), values: new[] { ("shape", 2f), ("connect", 60f), ("size", 18f), ("spin", 0.3f) })),

            // ---------------- Shapes ----------------
            Sig(F.Shapes, "Starfall", "Golden stars that pop out and tumble down.",
                L(F.Shapes, G("#FFF3B0", "#FFC94D", "#FF8A3D"), values: new[] { ("shape", 0f), ("gravity", 0.75f) })),
            P("Love Letters", "Pink hearts that bounce out of every movement.",
                L(F.Shapes, G("#FFC2D6", "#FF5E8A", "#E0245E"), values: new[] { ("shape", 1f), ("gravity", -0.2f), ("spin", 0.2f) })),
            P("Confetti", "Every shape, every colour, flung everywhere.",
                L(F.Shapes, G("#FF5E5E", "#FFC94D", "#5EFF9B", "#5EC8FF", "#B05EFF"), values: new[] { ("shape", 10f), ("dispersion", 0.95f), ("spin", 1f), ("size", 11f), ("count", 1.4f) })),

            // ---------------- Motion Blur ----------------
            Sig(F.MotionBlur, "Afterimage", "Fading copies of your real cursor along its path.",
                L(F.MotionBlur)),
            P("Velvet Motion", "Long, violet-tinted ghosting.",
                L(F.MotionBlur, G("#E4D9FF", "#9A7BFF"), values: new[] { ("ghosts", 16f), ("length", 0.42f), ("tint", 0.55f), ("blur", 0.35f) })),
            P("Ghost Trail", "A few crisp, quickly fading echoes.",
                L(F.MotionBlur, values: new[] { ("ghosts", 5f), ("length", 0.14f), ("blur", 0f), ("fadeCurve", 2f) })),

            // ---------------- Ink ----------------
            Sig(F.Ink, "Sumi", "Black brush ink that bleeds into the page.",
                L(F.Ink, G("#0E0E10", "#2A2A30"))),
            P("Indigo Wash", "Watery indigo that spreads and feathers.",
                L(F.Ink, G("#1B2A6B", "#3E5BD6"), values: new[] { ("bleed", 0.85f), ("spread", 0.75f), ("thickness", 14f) })),
            P("Gold Leaf", "Gilded ink that reads on dark backgrounds too.",
                L(F.Ink, G("#FFE7A3", "#D4A017"), values: new[] { ("bleed", 0.4f), ("splatter", 0.6f), ("thickness", 9f) })),

            // ---------------- Matrix ----------------
            Sig(F.Matrix, "Digital Rain", "Green glyph rain falling from wherever you point.",
                L(F.Matrix)),
            P("Amber Terminal", "Old-monitor amber code streams.",
                L(F.Matrix, G("#FFF6DA", "#FFB000", "#6B3A00"), values: new[] { ("fall", 180f), ("columnLength", 12f) })),
            P("Cyber Blue", "Fast, dense blue data streams.",
                L(F.Matrix, G("#E6FBFF", "#2BD9FF", "#073B5A"), values: new[] { ("fall", 420f), ("count", 1.6f), ("size", 12f) })),

            // ---------------- Bubbles ----------------
            Sig(F.Bubbles, "Soap Bubbles", "Iridescent bubbles that merge and pop.",
                L(F.Bubbles)),
            P("Champagne", "Tiny golden bubbles rising fast.",
                L(F.Bubbles, G("#FFF6D8", "#F5D27A", "#E3A93B"), values: new[] { ("size", 8f), ("count", 1.4f), ("rise", 0.95f), ("wobble", 0.3f), ("iridescence", 0.2f) })),
            P("Deep Sea", "Big, slow, wobbling bubbles in ocean blues.",
                L(F.Bubbles, G("#7FFFD4", "#2EC4F1", "#2B59C3"), values: new[] { ("size", 32f), ("wobble", 0.85f), ("rise", 0.3f), ("count", 0.4f) })),

            // ---------------- Silk ----------------
            Sig(F.Silk, "Phantom Silk", "Pale ribbons that flow and twist behind you.",
                L(F.Silk, G("#E6E9FF", "#9AA3FF", "#6B4CFF"), values: new[] { ("ribbons", 4f), ("twist", 0.8f) })),
            P("Velvet Ribbon", "Two deep crimson ribbons with a rich sheen.",
                L(F.Silk, G("#FF9EB5", "#C2185B", "#5E0B3B"), values: new[] { ("ribbons", 2f), ("thickness", 18f), ("sheen", 0.9f) })),
            P("Golden Thread", "Five fine golden threads.",
                L(F.Silk, G("#FFF3C4", "#E8B04B", "#9C6A12"), values: new[] { ("ribbons", 5f), ("thickness", 5f), ("spread", 20f), ("twist", 0.4f) })),

            // ---------------- Spectrum ----------------
            Sig(F.Spectrum, "Rainbow Road", "Five rainbow bands riding a travelling wave.",
                L(F.Spectrum)),
            P("Pastel Wave", "Soft pastel bands with a big, slow wave.",
                L(F.Spectrum, G("#FFB3BA", "#FFDFBA", "#FFFFBA", "#BAFFC9", "#BAE1FF", "#D7BAFF"), values: new[] { ("amplitude", 15f), ("frequency", 1.3f), ("thickness", 5f) })),
            P("Psychedelic", "Seven fast-cycling bands in a tight ripple.",
                L(F.Spectrum, values: new[] { ("bands", 7f), ("cycleSpeed", 2f), ("frequency", 4.2f), ("thickness", 3f), ("amplitude", 6f) })),

            // ---------------- Combinations ----------------
            P("Thunder Neon", "A violet neon tube wrapped in live lightning.",
                L(F.Neon, G("#F0E4FF", "#A35CFF", "#5B2BFF"), values: new[] { ("thickness", 6f) }),
                L(F.Electricity, G("#FFFFFF", "#D7A8FF", "#7A2BFF"), opacity: 0.85f, values: new[] { ("reach", 40f), ("rate", 26f) })),
            P("Hellfire", "Roaring flame over a bed of dark smoke.",
                L(F.Smoke, G("#5A4A48", "#1E1818"), blend: LayerBlend.Solid, values: new[] { ("rise", 0.8f), ("size", 30f), ("opacity", 0.35f) }),
                L(F.Fire, values: new[] { ("count", 1.3f), ("size", 22f) })),
            P("Astral", "Nebula clouds sprinkled with twinkling magic.",
                L(F.Cosmic, values: new[] { ("count", 0.8f) }),
                L(F.Magic, G("#FFFFFF", "#D6C8FF", "#8FD3FF"), values: new[] { ("count", 0.7f), ("orbs", 0.2f) })),
            P("Holo Liquid", "Chrome droplets ringed by an iridescent band.",
                L(F.Liquid, values: new[] { ("size", 12f) }),
                L(F.Holographic, opacity: 0.8f, values: new[] { ("thickness", 6f), ("length", 0.4f) })),
            P("Silk & Shadow", "Pale silk ribbons with ghosted cursor echoes.",
                L(F.MotionBlur, values: new[] { ("ghosts", 7f), ("tint", 0.4f) }),
                L(F.Silk, G("#E6E9FF", "#9AA3FF", "#6B4CFF"), values: new[] { ("ribbons", 3f) })),
            P("Plexus Storm", "Linked wireframes in a cloud of particles.",
                L(F.Particles, G("#FFFFFF", "#9FD8FF"), values: new[] { ("count", 1.5f), ("size", 3f) }),
                L(F.Geometry, G("#FFFFFF", "#7FD1FF"), values: new[] { ("connect", 120f) })),
            P("Winter Spirit", "Frost and white sparkles together.",
                L(F.Ice, values: new[] { ("frost", 0.5f) }),
                L(F.Magic, G("#FFFFFF", "#DFF3FF", "#A8DCFF"), values: new[] { ("gravity", 0.3f), ("orbs", 0.1f) })),
            P("Synthwave", "Rainbow waves over a bed of glitching pixels.",
                L(F.Digital, G("#FF71CE", "#B967FF", "#01CDFE"), values: new[] { ("size", 6f), ("count", 0.7f) }),
                L(F.Spectrum, G("#FF71CE", "#B967FF", "#01CDFE", "#FF71CE"), values: new[] { ("bands", 3f), ("thickness", 3f) })),
        };
        return list;
    }
}
