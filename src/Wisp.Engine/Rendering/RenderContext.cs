using Vortice;
using RectangleF = System.Drawing.RectangleF;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using System.Runtime.InteropServices;
using Wisp.Engine.Core;

namespace Wisp.Engine.Rendering;

/// <summary>
/// Drawing API handed to effects. Sprites are deferred into per-texture batches and drawn with
/// one DrawSpriteBatch call each; lines are drawn immediately. Coordinates are scene pixels.
/// Colors passed in are straight alpha; the context premultiplies them and applies the layer's
/// luminance (how much the layer adds light instead of covering).
/// </summary>
public sealed class RenderContext
{
    private readonly GpuContext _gpu;
    private readonly ID2D1SpriteBatch _batch;
    private readonly List<SpriteList> _order = new();
    private readonly Dictionary<int, SpriteList> _lists = new();
    private readonly SpriteList _glyphs;

    public ID2D1DeviceContext3 DC => _gpu.DC;
    public GpuContext Gpu => _gpu;
    public TextureLibrary Textures => _gpu.Textures;

    /// <summary>Scene-space rectangle that is visible on the current target (for culling).</summary>
    public RectangleF View { get; private set; }
    /// <summary>Display scale factor applied to effect sizes.</summary>
    public float Scale { get; set; } = 1f;
    public float Time { get; set; }
    /// <summary>Multiplies every color's alpha (layer opacity when drawing directly).</summary>
    public float Opacity { get; set; } = 1f;
    /// <summary>0 = covers like paint, 1 = pure added light.</summary>
    public float Luminance { get; set; }
    public bool LowQuality { get; set; }

    // Bounds of everything drawn since ResetBounds, in scene space.
    private float _bx0, _by0, _bx1, _by1;
    public bool HasBounds => _bx1 > _bx0;
    public RectangleF Bounds => new(_bx0, _by0, _bx1 - _bx0, _by1 - _by0);

    public RenderContext(GpuContext gpu)
    {
        _gpu = gpu;
        _batch = gpu.DC.CreateSpriteBatch();
        _glyphs = new SpriteList(-1, false, true);
    }

    public void BeginTarget(RectangleF view) { View = view; ResetBounds(); }

    public void ResetBounds() { _bx0 = _by0 = float.MaxValue; _bx1 = _by1 = float.MinValue; }

    private void Grow(float x, float y, float r)
    {
        if (x - r < _bx0) _bx0 = x - r;
        if (y - r < _by0) _by0 = y - r;
        if (x + r > _bx1) _bx1 = x + r;
        if (y + r > _by1) _by1 = y + r;
    }

    public bool IsVisible(Vector2 p, float radius) =>
        p.X + radius >= View.X && p.Y + radius >= View.Y && p.X - radius <= View.Right && p.Y - radius <= View.Bottom;

    // NOTE: ID2D1SpriteBatch colours are straight (non-premultiplied); Direct2D premultiplies them.
    // Verified with a probe: passing premultiplied values squares every alpha. Adding light is done
    // with additive blending per sprite, or by the layer composite (luminous colour matrix).

    /// <summary>Sprite tint for a straight-alpha colour at the given opacity.</summary>
    public Color4 Tint(in ColorF c, float alpha)
    {
        float a = MathX.Clamp01(alpha * c.A) * Opacity;
        return new Color4(c.R, c.G, c.B, a);
    }

    /// <summary>Sprite tint for light-emitting sprites (sparks, cores); draw them with additive=true.</summary>
    public Color4 Glow(in ColorF c, float alpha, float additive) => Tint(c, alpha);

    /// <summary>Tint for matter that covers like paint (smoke, ink).</summary>
    public Color4 Paint(in ColorF c, float alpha) => Tint(c, alpha);

    /// <summary>The live system cursor image, set by the host each frame (used by Motion Blur).</summary>
    public ID2D1Bitmap1? CursorBitmap { get; set; }
    public Vector2 CursorHotspot { get; set; }
    public Vector2 CursorSize { get; set; }

    /// <summary>Queues a sprite centred on pos. stretch elongates along the rotation axis.</summary>
    public void Sprite(Tex tex, Vector2 pos, float size, in Color4 tint, float rotation = 0, float stretch = 1, bool additive = false)
    {
        if (size <= 0.05f || tint.A <= 0.0005f && tint.R + tint.G + tint.B <= 0.0015f) return;
        float half = size * 0.5f * MathF.Max(1, stretch);
        if (!IsVisible(pos, half)) return;
        Grow(pos.X, pos.Y, half);
        var t = _gpu.Textures[tex];
        int level = t.LevelFor(size);
        int key = ((int)tex << 4) | (level << 1) | (additive ? 1 : 0);
        if (!_lists.TryGetValue(key, out var list))
        {
            list = new SpriteList(key, additive, false) { Texture = t.Levels[level] };
            _lists[key] = list;
        }
        if (list.Count == 0) _order.Add(list);
        list.Add(pos, size * stretch, size, rotation, tint);
    }

    private readonly Dictionary<ID2D1Bitmap, SpriteList> _bitmapLists = new();

    /// <summary>Queues an arbitrary bitmap (e.g. the live cursor image) as a tinted sprite. pos is its top-left.</summary>
    public void BitmapSprite(ID2D1Bitmap bmp, Vector2 topLeft, Vector2 size, in Color4 tint)
    {
        var centre = topLeft + size * 0.5f;
        if (!IsVisible(centre, MathF.Max(size.X, size.Y))) return;
        Grow(topLeft.X, topLeft.Y, 0); Grow(topLeft.X + size.X, topLeft.Y + size.Y, 0);
        if (!_bitmapLists.TryGetValue(bmp, out var list))
        {
            if (_bitmapLists.Count > 16) _bitmapLists.Clear();
            list = new SpriteList(-2, false, false) { Texture = bmp };
            _bitmapLists[bmp] = list;
        }
        if (list.Count == 0) _order.Add(list);
        list.Add(centre, size.X, size.Y, 0, tint);
    }

    /// <summary>Queues a glyph from the Matrix atlas.</summary>
    public void Glyph(int index, Vector2 pos, float size, in Color4 tint, bool mirror = false)
    {
        if (!IsVisible(pos, size)) return;
        Grow(pos.X, pos.Y, size * 0.6f);
        int cell = Textures.GlyphCell, cols = Textures.GlyphColumns;
        index = ((index % Textures.GlyphCount) + Textures.GlyphCount) % Textures.GlyphCount;
        int cx = index % cols, cy = index / cols;
        if (_glyphs.Count == 0) { _order.Add(_glyphs); }
        _glyphs.Texture = Textures.GlyphAtlas;
        _glyphs.AddGlyph(pos, mirror ? -size : size, size, tint, new RawRect(cx * cell, cy * cell, cx * cell + cell, cy * cell + cell));
    }

    /// <summary>Draws a round-capped line immediately (after flushing queued sprites so order is kept).</summary>
    public void Line(Vector2 a, Vector2 b, float width, in ColorF c, float alpha)
    {
        float al = MathX.Clamp01(alpha * c.A) * Opacity;
        if (al <= 0.002f || width <= 0.05f) return;
        float minX = MathF.Min(a.X, b.X), maxX = MathF.Max(a.X, b.X), minY = MathF.Min(a.Y, b.Y), maxY = MathF.Max(a.Y, b.Y);
        if (maxX + width < View.X || maxY + width < View.Y || minX - width > View.Right || minY - width > View.Bottom) return;
        if (_order.Count > 0) Flush();
        Grow(minX, minY, width); Grow(maxX, maxY, width);
        _gpu.Brush.Color = new Color4(c.R, c.G, c.B, al);
        DC.DrawLine(a, b, _gpu.Brush, width, _gpu.RoundStroke);
    }

    public void Geometry(ID2D1Geometry geo, RectangleF bounds, float width, in ColorF c, float alpha, bool fill = false)
    {
        float al = MathX.Clamp01(alpha * c.A) * Opacity;
        if (al <= 0.002f) return;
        if (_order.Count > 0) Flush();
        Grow(bounds.X, bounds.Y, width); Grow(bounds.Right, bounds.Bottom, width);
        _gpu.Brush.Color = new Color4(c.R, c.G, c.B, al);
        if (fill) DC.FillGeometry(geo, _gpu.Brush);
        else DC.DrawGeometry(geo, _gpu.Brush, width, _gpu.RoundStroke);
    }

    /// <summary>Draws all queued sprites in the order their batches were first used.</summary>
    public void Flush()
    {
        if (_order.Count == 0) return;
        var dc = DC;
        var prevAa = dc.AntialiasMode;
        dc.AntialiasMode = AntialiasMode.Aliased;
        foreach (var list in _order)
        {
            if (list.Count == 0) continue;
            dc.PrimitiveBlend = list.Additive ? PrimitiveBlend.Add : PrimitiveBlend.SourceOver;
            list.Draw(dc, _batch);
            list.Count = 0;
        }
        dc.PrimitiveBlend = PrimitiveBlend.SourceOver;
        dc.AntialiasMode = prevAa;
        _order.Clear();
    }

    /// <summary>A growable struct-of-arrays sprite list for one texture/level/blend.</summary>
    private sealed class SpriteList
    {
        public readonly int Key;
        public readonly bool Additive;
        public readonly bool HasSource;
        public ID2D1Bitmap? Texture;
        public int Count;
        private RawRectF[] _dest = new RawRectF[256];
        private RawRect[] _src = new RawRect[256];
        private Color4[] _col = new Color4[256];
        private Matrix3x2[] _xf = new Matrix3x2[256];

        public SpriteList(int key, bool additive, bool hasSource) { Key = key; Additive = additive; HasSource = hasSource; }

        private void Ensure()
        {
            if (Count < _dest.Length) return;
            int n = _dest.Length * 2;
            Array.Resize(ref _dest, n); Array.Resize(ref _col, n); Array.Resize(ref _xf, n);
            if (HasSource) Array.Resize(ref _src, n);
        }

        public void Add(Vector2 pos, float w, float h, float rot, in Color4 c)
        {
            Ensure();
            _dest[Count] = new RawRectF(-w * 0.5f, -h * 0.5f, w * 0.5f, h * 0.5f);
            _col[Count] = c;
            if (rot == 0) _xf[Count] = new Matrix3x2(1, 0, 0, 1, pos.X, pos.Y);
            else
            {
                float cs = MathF.Cos(rot), sn = MathF.Sin(rot);
                _xf[Count] = new Matrix3x2(cs, sn, -sn, cs, pos.X, pos.Y);
            }
            Count++;
        }

        public void AddGlyph(Vector2 pos, float w, float h, in Color4 c, RawRect src)
        {
            Ensure();
            float aw = MathF.Abs(w);
            _dest[Count] = new RawRectF(-aw * 0.5f, -h * 0.5f, aw * 0.5f, h * 0.5f);
            _src[Count] = src;
            _col[Count] = c;
            _xf[Count] = new Matrix3x2(w < 0 ? -1 : 1, 0, 0, 1, pos.X, pos.Y);
            Count++;
        }

        public void Draw(ID2D1DeviceContext3 dc, ID2D1SpriteBatch batch)
        {
            batch.Clear();
            batch.AddSprites((uint)Count, _dest, HasSource ? _src : null!, _col, _xf,
                (uint)Marshal.SizeOf<RawRectF>(), HasSource ? (uint)Marshal.SizeOf<RawRect>() : 0u,
                (uint)Marshal.SizeOf<Color4>(), (uint)Marshal.SizeOf<Matrix3x2>());
            dc.DrawSpriteBatch(batch, 0, (uint)Count, Texture, BitmapInterpolationMode.Linear, SpriteOptions.None);
        }
    }
}
