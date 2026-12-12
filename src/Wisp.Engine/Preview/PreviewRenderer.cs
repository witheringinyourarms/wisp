using Vortice;
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using Wisp.Engine.Core;
using Wisp.Engine.Input;
using Wisp.Engine.Model;
using Wisp.Engine.Native;
using Wisp.Engine.Rendering;

namespace Wisp.Engine.Preview;

/// <summary>
/// Renders the real effect engine offscreen for in-app previews and thumbnails, then reads the
/// pixels back (double-buffered, so the CPU never waits on the frame the GPU is still drawing).
/// Must be used from a single thread; previews on that thread share one GPU device.
/// </summary>
public sealed unsafe class PreviewRenderer : IDisposable
{
    [ThreadStatic] private static GpuContext? _threadGpu;
    [ThreadStatic] private static int _threadRefs;

    private readonly GpuContext _gpu;
    private readonly EffectScene _scene;
    private readonly CursorImageCache _cursors;
    private ID2D1Bitmap1? _target;
    private readonly ID2D1Bitmap1?[] _staging = new ID2D1Bitmap1?[2];
    private int _frame;
    private bool _hasPending;
    private readonly List<CursorSample> _samples = new(64);
    private readonly List<InputEvent> _events = new(8);
    private Vector2 _pointer;
    private bool _pointerVisible;
    private double _autoBurstAt = 2.2;
    private bool _wasPointer;

    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>Background the preview is drawn over (the effect composites onto it like on a desktop).</summary>
    public ColorF Background { get; set; } = ColorF.Hex("#101114");
    /// <summary>When the pointer is not over the preview, a scripted path demonstrates the effect.</summary>
    public bool Autopilot { get; set; } = true;
    public bool AutoBursts { get; set; } = true;
    public bool DrawCursor { get; set; } = true;
    public float Scale { get => _scene.Scale; set => _scene.Scale = value; }
    public int ParticleCount => _scene.ParticleCount;
    public string AdapterName => _gpu.AdapterName;

    public PreviewRenderer(int width, int height)
    {
        _gpu = _threadGpu ??= new GpuContext();
        _threadRefs++;
        _scene = new EffectScene(_gpu);
        _cursors = new CursorImageCache(_gpu);
        Resize(width, height);
    }

    public void Resize(int width, int height)
    {
        width = Math.Max(8, width); height = Math.Max(8, height);
        if (width == Width && height == Height && _target != null) return;
        Width = width; Height = height;
        _target?.Dispose();
        foreach (var s in _staging) s?.Dispose();
        _target = _gpu.CreateTargetBitmap(width, height);
        for (int i = 0; i < 2; i++)
            _staging[i] = _gpu.DC.CreateBitmap(new SizeI(width, height), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96,
                    BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
        _hasPending = false;
    }

    public void SetComposition(CompositionConfig config) => _scene.SetComposition(config.Clone());
    public void SetOptions(EngineOptions options) => _scene.SetOptions(options.Clone());

    /// <summary>Pointer in preview pixels; pass visible=false when it leaves the preview.</summary>
    public void SetPointer(Vector2 pos, bool visible, double time)
    {
        if (visible) _samples.Add(new CursorSample(pos, time));
        _pointer = pos; _pointerVisible = visible;
    }

    public void PointerBurst(BurstKind kind, Vector2 pos, double time) => _events.Add(new InputEvent(kind, pos, time));

    /// <summary>The scripted demo path: a looping figure with natural changes of speed.</summary>
    public Vector2 AutopilotAt(double time)
    {
        // a looping figure-eight with natural speed changes, roughly 600-1400 px/s at 360 px wide
        float t = (float)time * AutopilotSpeed;
        float w = Width, h = Height;
        float x = w * 0.5f + w * 0.36f * MathF.Sin(t * 1.25f) + w * 0.05f * MathF.Sin(t * 3.1f);
        float y = h * 0.5f + h * 0.3f * MathF.Sin(t * 2.5f + 0.6f) + h * 0.04f * MathF.Cos(t * 4.3f);
        return new Vector2(x, y);
    }

    /// <summary>Speed multiplier for the scripted demo path.</summary>
    public float AutopilotSpeed { get; set; } = 2.4f;

    /// <summary>Advances the simulation to <paramref name="time"/> (seconds).</summary>
    public void Step(double time)
    {
        Vector2 cursor;
        bool pointerMode = _pointerVisible || !Autopilot;
        if (pointerMode != _wasPointer) { _scene.Teleport(); _wasPointer = pointerMode; if (!pointerMode) _samples.Clear(); }
        if (pointerMode)
        {
            cursor = _pointer;
        }
        else
        {
            // sub-sample the scripted path so fast sections stay continuous
            const int sub = 6;
            for (int i = 1; i <= sub; i++) _samples.Add(new CursorSample(AutopilotAt(time - (sub - i) * 0.0025), time - (sub - i) * 0.0025));
            cursor = AutopilotAt(time);
            if (AutoBursts && time >= _autoBurstAt)
            {
                _events.Add(new InputEvent(BurstKind.Click, cursor, time));
                _autoBurstAt = time + 3.4;
            }
        }
        _scene.Update(time, _samples, cursor, true, _events);
        _samples.Clear(); _events.Clear();
        _pointer = cursor;
    }

    /// <summary>Draws the current state. Returns false when no finished frame is available yet.</summary>
    public bool Render(IntPtr destination, int destStride)
    {
        if (_target is null) return false;
        var dc = _gpu.DC;
        var prevTarget = dc.Target;
        dc.Target = _target;
        dc.BeginDraw();
        dc.Transform = Matrix3x2.Identity;
        var bg = Background;
        dc.Clear(new Color4(bg.R, bg.G, bg.B, 1));
        ID2D1Bitmap1? cursorBmp = null; Vector2 hot = default, size = default;
        {
            // the arrow is also what Motion Blur smears in previews
            var arrow = Win32.LoadCursor(IntPtr.Zero, 32512 /*IDC_ARROW*/);
            _cursors.TryGet(arrow, out cursorBmp!, out hot, out size);
        }
        _scene.Render(_target, new System.Drawing.RectangleF(0, 0, Width, Height), cursorBmp, hot, size);
        if (DrawCursor && !_pointerVisible && cursorBmp != null)
        {
            dc.Transform = Matrix3x2.Identity;
            dc.DrawBitmap(cursorBmp, new RawRectF(_pointer.X - hot.X, _pointer.Y - hot.Y, _pointer.X - hot.X + size.X, _pointer.Y - hot.Y + size.Y), 1f, Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
        }
        dc.EndDraw();
        dc.Target = prevTarget;
        prevTarget?.Dispose();

        int cur = _frame & 1, prev = cur ^ 1;
        _staging[cur]!.CopyFromBitmap(_target);
        bool wrote = false;
        if (_hasPending && destination != IntPtr.Zero) { CopyOut(_staging[prev]!, destination, destStride); wrote = true; }
        _hasPending = true;
        _frame++;
        return wrote;
    }

    /// <summary>Synchronous render for stills and tests: returns the current frame's pixels.</summary>
    public void RenderImmediate(IntPtr destination, int destStride)
    {
        Render(IntPtr.Zero, 0);
        CopyOut(_staging[(_frame - 1) & 1]!, destination, destStride);
    }

    private void CopyOut(ID2D1Bitmap1 staging, IntPtr destination, int destStride)
    {
        var map = staging.Map(MapOptions.Read);
        try
        {
            int rowBytes = Width * 4;
            for (int y = 0; y < Height; y++)
                Buffer.MemoryCopy((byte*)map.Bits + y * map.Pitch, (byte*)destination + y * destStride, destStride, rowBytes);
        }
        finally { staging.Unmap(); }
    }

    /// <summary>Simulates a fresh scene along the autopilot path for a while, for still thumbnails.</summary>
    public void Prewarm(double seconds, double fps = 60)
    {
        _scene.ClearParticles();
        double t = 0.0;
        _autoBurstAt = seconds * 0.55;
        for (; t < seconds; t += 1.0 / fps) Step(t);
    }

    public void Dispose()
    {
        _scene.Dispose();
        _cursors.Dispose();
        _target?.Dispose();
        foreach (var s in _staging) s?.Dispose();
        if (--_threadRefs == 0) { _threadGpu?.Dispose(); _threadGpu = null; }
    }
}
