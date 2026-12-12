using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using Wisp.Engine.Core;

namespace Wisp.Engine.Rendering;

/// <summary>Sprite shapes generated procedurally at startup. All are white; sprites are tinted when drawn.</summary>
public enum Tex
{
    Glow, Soft, Disc, Ring, Sparkle, Star, Heart, Square, Triangle, Diamond, Hexagon, Cross, Moon, Flower,
    Snowflake, Shard, Smoke, InkBlot, Bubble, BubbleShine, Streak, HexOutline, Pixel, Bar,
}

/// <summary>A sprite texture with a small mip chain so tiny sprites do not shimmer.</summary>
public sealed class SpriteTexture : IDisposable
{
    public ID2D1Bitmap1[] Levels { get; }
    public int Size { get; }
    public SpriteTexture(ID2D1Bitmap1[] levels, int size) { Levels = levels; Size = size; }

    /// <summary>Picks the mip level whose resolution best matches the drawn size in pixels.</summary>
    public int LevelFor(float drawnPixels)
    {
        int lvl = 0; float s = Size;
        while (lvl < Levels.Length - 1 && drawnPixels < s * 0.36f) { lvl++; s *= 0.5f; }
        return lvl;
    }

    public void Dispose() { foreach (var l in Levels) l.Dispose(); }
}

public sealed class TextureLibrary : IDisposable
{
    private readonly SpriteTexture[] _textures;
    public ID2D1Bitmap1 GlyphAtlas { get; }
    public int GlyphCell { get; }
    public int GlyphCount { get; }
    public int GlyphColumns { get; }

    public SpriteTexture this[Tex t] => _textures[(int)t];

    public TextureLibrary(GpuContext gpu)
    {
        var dc = gpu.DC;
        _textures = new SpriteTexture[Enum.GetValues<Tex>().Length];
        Make(dc, Tex.Glow, 128, (x, y, _) => { float r2 = x * x + y * y; return (MathF.Exp(-r2 * 5.5f) * (1 - MathX.SmoothStep(0.85f, 1f, MathF.Sqrt(r2))), 1); });
        Make(dc, Tex.Soft, 64, (x, y, px) => { float r = MathF.Sqrt(x * x + y * y); return (1 - MathX.SmoothStep(0.35f, 1f, r), 1); });
        Make(dc, Tex.Disc, 64, (x, y, px) => (Cov(MathF.Sqrt(x * x + y * y) - 0.94f, px), 1));
        Make(dc, Tex.Ring, 64, (x, y, px) => { float r = MathF.Sqrt(x * x + y * y); return (Cov(MathF.Abs(r - 0.82f) - 0.11f, px), 1); });
        Make(dc, Tex.Sparkle, 128, Sparkle);
        Make(dc, Tex.Star, 64, (x, y, px) => (Cov(SdStar(x, -y, 0.95f, 5, 0.42f), px), 1));
        Make(dc, Tex.Heart, 64, (x, y, px) => (Cov(SdHeart(x * 1.08f, -y * 1.08f + 0.5f) / 1.08f, px), 1));
        Make(dc, Tex.Square, 64, (x, y, px) => (Cov(SdRoundBox(x, y, 0.72f, 0.16f), px), 1));
        Make(dc, Tex.Triangle, 64, (x, y, px) => (Cov(SdTriangle(x, y + 0.12f, 0.9f) - 0.04f, px), 1));
        Make(dc, Tex.Diamond, 64, (x, y, px) => (Cov((MathF.Abs(x) * 1.35f + MathF.Abs(y) - 0.95f) / 1.68f, px), 1));
        Make(dc, Tex.Hexagon, 64, (x, y, px) => (Cov(SdHex(x, y, 0.82f) - 0.04f, px), 1));
        Make(dc, Tex.HexOutline, 64, (x, y, px) => (Cov(MathF.Abs(SdHex(x, y, 0.8f)) - 0.07f, px), 1));
        Make(dc, Tex.Cross, 64, (x, y, px) => (Cov(MathF.Min(SdRoundBox(x, y, 0.92f, 0.12f, 0.26f), SdRoundBox(y, x, 0.92f, 0.12f, 0.26f)), px), 1));
        Make(dc, Tex.Moon, 64, (x, y, px) => (Cov(MathF.Max(MathF.Sqrt(x * x + y * y) - 0.92f, -(MathF.Sqrt((x - 0.38f) * (x - 0.38f) + (y + 0.2f) * (y + 0.2f)) - 0.72f)), px), 1));
        Make(dc, Tex.Flower, 64, Flower);
        Make(dc, Tex.Snowflake, 128, Snowflake);
        Make(dc, Tex.Shard, 64, Shard);
        Make(dc, Tex.Smoke, 128, Smoke);
        Make(dc, Tex.InkBlot, 128, InkBlot);
        Make(dc, Tex.Bubble, 128, Bubble);
        Make(dc, Tex.BubbleShine, 64, (x, y, px) =>
        {
            float a = MathF.Exp(-((x + 0.35f) * (x + 0.35f) * 9f + (y + 0.38f) * (y + 0.38f) * 16f));
            float b = 0.5f * MathF.Exp(-((x - 0.42f) * (x - 0.42f) * 40f + (y - 0.45f) * (y - 0.45f) * 40f));
            return (MathF.Min(1, a + b), 1);
        });
        Make(dc, Tex.Streak, 128, (x, y, px) => (MathF.Exp(-(y * y) * 18f) * MathF.Pow(MathF.Max(0, 1 - x * x), 1.5f), 1));
        Make(dc, Tex.Pixel, 16, (x, y, px) => (1, 1), levels: 1);
        Make(dc, Tex.Bar, 32, (x, y, px) => (Cov(MathF.Abs(y) - 0.86f, px), 1), levels: 2);

        (GlyphAtlas, GlyphCell, GlyphCount, GlyphColumns) = BuildGlyphAtlas(gpu);
    }

    // ---------- shape functions ----------
    private delegate (float alpha, float lum) Shader(float x, float y, float px);

    /// <summary>Coverage from a signed distance with a 1.4-pixel antialiased edge.</summary>
    private static float Cov(float d, float px) => 1 - MathX.SmoothStep(-px * 0.7f, px * 0.7f, d);

    private static float SdRoundBox(float x, float y, float half, float r, float halfY = -1)
    {
        if (halfY < 0) halfY = half;
        float qx = MathF.Abs(x) - half + r, qy = MathF.Abs(y) - halfY + r;
        return new Vector2(MathF.Max(qx, 0), MathF.Max(qy, 0)).Length() + MathF.Min(MathF.Max(qx, qy), 0) - r;
    }

    private static float SdHex(float x, float y, float r)
    {
        const float kx = -0.866025404f, ky = 0.5f, kz = 0.577350269f;
        x = MathF.Abs(x); y = MathF.Abs(y);
        float d = MathF.Min(kx * x + ky * y, 0) * 2;
        x -= d * kx; y -= d * ky;
        x -= Math.Clamp(x, -kz * r, kz * r); y -= r;
        return MathF.Sqrt(x * x + y * y) * MathF.Sign(y);
    }

    private static float SdTriangle(float x, float y, float r)
    {
        const float k = 1.7320508f;
        x = MathF.Abs(x) - r; y = -y + r / k;
        if (x + k * y > 0) { float nx = (x - k * y) / 2, ny = (-k * x - y) / 2; x = nx; y = ny; }
        x -= Math.Clamp(x, -2 * r, 0);
        return -MathF.Sqrt(x * x + y * y) * MathF.Sign(y);
    }

    /// <summary>Exact five-point star distance (Quilez). rf = inner radius factor.</summary>
    private static float SdStar(float x, float y, float r, int n, float rf)
    {
        var k1 = new Vector2(0.809016994f, -0.587785252f);
        var k2 = new Vector2(-k1.X, k1.Y);
        var p = new Vector2(MathF.Abs(x), y);
        p -= 2f * MathF.Max(Vector2.Dot(k1, p), 0f) * k1;
        p -= 2f * MathF.Max(Vector2.Dot(k2, p), 0f) * k2;
        p.X = MathF.Abs(p.X);
        p.Y -= r;
        var ba = rf * new Vector2(-k1.Y, k1.X) - new Vector2(0, 1);
        float h = Math.Clamp(Vector2.Dot(p, ba) / Vector2.Dot(ba, ba), 0f, r);
        return (p - ba * h).Length() * MathF.Sign(p.Y * ba.X - p.X * ba.Y);
    }

    private static float SdHeart(float x, float y)
    {
        x = MathF.Abs(x);
        if (y + x > 1) { float dx = x - 0.25f, dy = y - 0.75f; return MathF.Sqrt(dx * dx + dy * dy) - 0.3535534f; }
        float ax = x, ay = y - 1; float bx = x - 0.5f * MathF.Max(x + y, 0), by = y - 0.5f * MathF.Max(x + y, 0);
        return MathF.Sqrt(MathF.Min(ax * ax + ay * ay, bx * bx + by * by)) * MathF.Sign(x - y);
    }

    private static (float, float) Sparkle(float x, float y, float px)
    {
        float r = MathF.Sqrt(x * x + y * y);
        float core = MathF.Exp(-r * r * 60f);
        float arms = MathF.Exp(-MathF.Abs(x) * 30f) * MathF.Max(0, 1 - MathF.Abs(y)) + MathF.Exp(-MathF.Abs(y) * 30f) * MathF.Max(0, 1 - MathF.Abs(x));
        float diag = 0.35f * (MathF.Exp(-MathF.Abs(x - y) * 40f) + MathF.Exp(-MathF.Abs(x + y) * 40f)) * MathF.Max(0, 1 - r * 1.6f);
        float halo = 0.35f * MathF.Exp(-r * r * 9f);
        return (MathF.Min(1, core + arms * 0.9f + diag + halo), 1);
    }

    private static (float, float) Flower(float x, float y, float px)
    {
        float a = MathF.Atan2(y, x), r = MathF.Sqrt(x * x + y * y);
        float petal = 0.62f + 0.3f * MathF.Abs(MathF.Cos(a * 2.5f));
        float c = Cov(r - petal, px);
        float centre = Cov(r - 0.24f, px);
        return (c, 1 - 0.35f * centre);
    }

    private static (float, float) Snowflake(float x, float y, float px)
    {
        float a = MathF.Atan2(y, x), r = MathF.Sqrt(x * x + y * y);
        float seg = MathX.Tau / 6; float la = ((a % seg) + seg) % seg - seg / 2;
        float lx = MathF.Cos(la) * r, ly = MathF.Abs(MathF.Sin(la) * r);
        float d = MathF.Max(ly - 0.045f, lx - 0.9f); // arm
        for (int i = 1; i <= 3; i++) // branches at 60°
        {
            float bx = i * 0.24f, len = 0.26f - i * 0.05f;
            float ox = lx - bx, oy = ly;
            float u = ox * 0.5f + oy * 0.8660254f, v = -ox * 0.8660254f + oy * 0.5f;
            float db = MathF.Max(MathF.Abs(v) - 0.035f, MathF.Max(-u, u - len));
            d = MathF.Min(d, db);
        }
        d = MathF.Min(d, SdHex(x, y, 0.14f));
        return (Cov(d, px), 1);
    }

    private static (float, float) Shard(float x, float y, float px)
    {
        float d = (MathF.Abs(x) * 2.6f + MathF.Abs(y) - 0.95f) / 2.8f;
        float facet = 0.7f + 0.3f * MathF.Sign(x) * (y > 0 ? 1 : -1);
        return (Cov(d, px), facet);
    }

    private static (float, float) Smoke(float x, float y, float px)
    {
        float r = MathF.Sqrt(x * x + y * y);
        float n = 0.55f * Noise.Simplex(x * 2.2f, y * 2.2f, 3.1f) + 0.3f * Noise.Simplex(x * 4.8f, y * 4.8f, 7.7f) + 0.15f * Noise.Simplex(x * 9f, y * 9f, 1.3f);
        float falloff = MathF.Exp(-r * r * 4.2f);
        return (MathX.Clamp01(falloff * (0.75f + 0.4f * n)) * (1 - MathX.SmoothStep(0.6f, 1f, r)), 1);
    }

    private static (float, float) InkBlot(float x, float y, float px)
    {
        float a = MathF.Atan2(y, x), r = MathF.Sqrt(x * x + y * y);
        float edge = 0.7f + 0.12f * Noise.Simplex(MathF.Cos(a) * 1.8f, MathF.Sin(a) * 1.8f, 0.5f) + 0.05f * Noise.Simplex(MathF.Cos(a) * 6f, MathF.Sin(a) * 6f, 2.5f);
        float body = Cov(r - edge, px * 1.5f);
        float pigment = 0.78f + 0.22f * MathX.SmoothStep(edge - 0.18f, edge, r); // darker, pooled rim like real ink
        float grain = 0.92f + 0.08f * Noise.Simplex(x * 14f, y * 14f, 9f);
        return (body * pigment * grain, 1);
    }

    private static (float, float) Bubble(float x, float y, float px)
    {
        float r = MathF.Sqrt(x * x + y * y);
        float rim = MathF.Pow(MathX.Clamp01(r / 0.93f), 6f) * Cov(r - 0.93f, px);
        float body = 0.08f * Cov(r - 0.93f, px);
        float edge = Cov(MathF.Abs(r - 0.92f) - 0.018f, px) * 0.85f;
        return (MathX.Clamp01(rim * 0.75f + body + edge), 1);
    }

    private void Make(ID2D1DeviceContext3 dc, Tex id, int size, Shader shader, int levels = 3)
    {
        var bitmaps = new ID2D1Bitmap1[levels];
        for (int l = 0; l < levels; l++)
        {
            int s = Math.Max(4, size >> l);
            bitmaps[l] = Rasterize(dc, s, shader);
        }
        _textures[(int)id] = new SpriteTexture(bitmaps, size);
    }

    /// <summary>Rasterizes a shape with 3×3 supersampling into a premultiplied white bitmap.</summary>
    private static unsafe ID2D1Bitmap1 Rasterize(ID2D1DeviceContext3 dc, int size, Shader shader)
    {
        var px = new byte[size * size * 4];
        float pxSize = 2f / size;
        for (int j = 0; j < size; j++)
            for (int i = 0; i < size; i++)
            {
                float accA = 0, accL = 0;
                for (int sy = 0; sy < 3; sy++)
                    for (int sx = 0; sx < 3; sx++)
                    {
                        float x = ((i + (sx + 0.5f) / 3f) / size) * 2f - 1f;
                        float y = ((j + (sy + 0.5f) / 3f) / size) * 2f - 1f;
                        var (a, lum) = shader(x, y, pxSize);
                        a = MathX.Clamp01(a);
                        accA += a; accL += a * lum;
                    }
                accA /= 9f; accL /= 9f;
                byte A = (byte)MathF.Round(accA * 255), C = (byte)MathF.Round(MathX.Clamp01(accL) * 255);
                int o = (j * size + i) * 4;
                px[o] = C; px[o + 1] = C; px[o + 2] = C; px[o + 3] = A;
            }
        fixed (byte* p = px)
        {
            return dc.CreateBitmap(new SizeI(size, size), (IntPtr)p, (uint)(size * 4),
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.None));
        }
    }

    /// <summary>Renders katakana, digits and symbols with DirectWrite into a white glyph atlas.</summary>
    private static (ID2D1Bitmap1, int, int, int) BuildGlyphAtlas(GpuContext gpu)
    {
        const string glyphs = "ｱｲｳｴｵｶｷｸｹｺｻｼｽｾｿﾀﾁﾂﾃﾄﾅﾆﾇﾈﾉﾊﾋﾌﾍﾎﾏﾐﾑﾒﾓﾔﾕﾖﾗﾘﾙﾚﾛﾜﾝ0123456789Z:=*+-<>¦|";
        const int cell = 48, cols = 16;
        int rows = (glyphs.Length + cols - 1) / cols;
        var dc = gpu.DC;
        var atlas = dc.CreateBitmap(new SizeI(cell * cols, cell * rows), IntPtr.Zero, 0,
            new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target));
        using var format = gpu.DWrite.CreateTextFormat("MS Gothic", null, Vortice.DirectWrite.FontWeight.Bold,
            Vortice.DirectWrite.FontStyle.Normal, Vortice.DirectWrite.FontStretch.Normal, cell * 0.78f, "ja-jp");
        format.TextAlignment = Vortice.DirectWrite.TextAlignment.Center;
        format.ParagraphAlignment = Vortice.DirectWrite.ParagraphAlignment.Center;
        var prevTarget = dc.Target;
        dc.Target = atlas;
        dc.BeginDraw();
        dc.Clear(new Color4(0, 0, 0, 0));
        dc.TextAntialiasMode = TextAntialiasMode.Grayscale;
        gpu.Brush.Color = new Color4(1, 1, 1, 1);
        for (int i = 0; i < glyphs.Length; i++)
        {
            int cx = i % cols, cy = i / cols;
            dc.DrawText(glyphs[i].ToString(), format, new Rect(cx * cell, cy * cell, cell, cell), gpu.Brush);
        }
        dc.EndDraw();
        dc.Target = prevTarget;
        prevTarget?.Dispose();
        return (atlas, cell, glyphs.Length, cols);
    }

    public void Dispose()
    {
        foreach (var t in _textures) t?.Dispose();
        GlyphAtlas.Dispose();
    }
}
