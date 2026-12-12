using System.Globalization;
using System.Runtime.CompilerServices;

namespace Wisp.Engine.Core;

/// <summary>Straight-alpha RGBA color in 0..1.</summary>
public readonly record struct ColorF(float R, float G, float B, float A = 1f)
{
    public static readonly ColorF White = new(1, 1, 1);
    public static readonly ColorF Black = new(0, 0, 0);
    public static readonly ColorF Transparent = new(0, 0, 0, 0);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ColorF Lerp(in ColorF a, in ColorF b, float t) =>
        new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);

    public ColorF WithAlpha(float a) => new(R, G, B, a);
    public ColorF Scale(float k) => new(R * k, G * k, B * k, A);

    /// <summary>Moves toward white by t (used for hot cores).</summary>
    public ColorF Whiten(float t) => new(R + (1 - R) * t, G + (1 - G) * t, B + (1 - B) * t, A);

    public static ColorF FromHsv(float h, float s, float v, float a = 1f)
    {
        h = ((h % 1f) + 1f) % 1f * 6f;
        int i = (int)h; float f = h - i;
        float p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f));
        return i switch
        {
            0 => new(v, t, p, a), 1 => new(q, v, p, a), 2 => new(p, v, t, a),
            3 => new(p, q, v, a), 4 => new(t, p, v, a), _ => new(v, p, q, a),
        };
    }

    public void ToHsv(out float h, out float s, out float v)
    {
        float max = MathF.Max(R, MathF.Max(G, B)), min = MathF.Min(R, MathF.Min(G, B));
        v = max; float d = max - min; s = max <= 0 ? 0 : d / max;
        if (d <= 1e-6f) { h = 0; return; }
        if (max == R) h = ((G - B) / d) % 6f;
        else if (max == G) h = (B - R) / d + 2f;
        else h = (R - G) / d + 4f;
        h /= 6f; if (h < 0) h += 1;
    }

    public string ToHex() =>
        $"#{(int)MathF.Round(MathX.Clamp01(R) * 255):X2}{(int)MathF.Round(MathX.Clamp01(G) * 255):X2}{(int)MathF.Round(MathX.Clamp01(B) * 255):X2}";

    public static bool TryParseHex(string? s, out ColorF c)
    {
        c = White;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim().TrimStart('#');
        if (s.Length == 3) s = string.Concat(s[0], s[0], s[1], s[1], s[2], s[2]);
        if (s.Length != 6 && s.Length != 8) return false;
        if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return false;
        float a = 1f;
        if (s.Length == 8) { a = (v & 0xFF) / 255f; v >>= 8; }
        c = new ColorF(((v >> 16) & 0xFF) / 255f, ((v >> 8) & 0xFF) / 255f, (v & 0xFF) / 255f, a);
        return true;
    }

    public static ColorF Hex(string s) => TryParseHex(s, out var c) ? c : White;
}
