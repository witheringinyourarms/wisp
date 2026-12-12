using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.DirectComposition;
using Vortice.Mathematics;
using Wisp.Engine.Input;
using Wisp.Engine.Model;
using Wisp.Engine.Native;
using Wisp.Engine.Rendering;

namespace Wisp.Engine.Overlay;

public readonly record struct EngineStats(
    float Fps, float FrameMs, int Particles, int Layers, QualityMode Quality,
    bool Enabled, bool Paused, string PauseReason, int Monitors, string Adapter, bool Idle);

/// <summary>
/// The desktop cursor-trail engine. Owns a dedicated render thread with its own GPU device,
/// one overlay window per monitor and the cursor tracker. All public members are thread-safe.
/// </summary>
public sealed unsafe class TrailEngine : IDisposable
{
    private readonly object _gate = new();
    private CompositionConfig? _pendingComposition;
    private EngineOptions? _pendingOptions;
    private bool? _pendingEnabled;
    private volatile bool _stop;
    private Thread? _thread;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private EngineStats _stats;

    public event Action<Exception>? Faulted;
    public static bool DebugLog = Environment.GetEnvironmentVariable("WISP_DEBUG") == "1";
    public EngineStats Stats { get { lock (_gate) return _stats; } }

    public void Start(CompositionConfig composition, EngineOptions options, bool enabled)
    {
        lock (_gate) { _pendingComposition = composition.Clone(); _pendingOptions = options.Clone(); _pendingEnabled = enabled; }
        _thread = new Thread(RenderThread) { IsBackground = true, Name = "Wisp render", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public void SetComposition(CompositionConfig composition) { lock (_gate) _pendingComposition = composition.Clone(); _wake.Set(); }
    public void SetOptions(EngineOptions options) { lock (_gate) _pendingOptions = options.Clone(); _wake.Set(); }
    public void SetEnabled(bool enabled) { lock (_gate) _pendingEnabled = enabled; _wake.Set(); }

    private double Now => _clock.Elapsed.TotalSeconds;

    // ---------------- render thread state ----------------
    private GpuContext? _gpu;
    private IDCompositionDevice? _dcomp;
    private EffectScene? _scene;
    private CursorImageCache? _cursorImages;
    private CursorTracker? _tracker;
    private readonly List<OverlayWindow> _windows = new();
    private List<MonitorInfo> _monitors = new();
    private CompositionConfig _composition = new();
    private EngineOptions _options = new();
    private bool _enabled;
    private bool _paused;
    private string _pauseReason = "";
    private bool _displayDirty;
    private double _displayDirtyAt;
    private bool _timerRaised;
    private long _frameNo;
    private bool _trimmed = true;
    private double _idleSince = -1;

    private void RenderThread()
    {
        Win32.SetThreadDpiAwarenessContext(Win32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        OverlayWindow.DisplayChanged += OnDisplayChanged;
        int failures = 0;
        while (!_stop)
        {
            try
            {
                CreateDevice();
                _tracker ??= new CursorTracker(() => Now, _wake);
                Loop();
                failures = 0;
            }
            catch (Exception ex)
            {
                failures++;
                try { Faulted?.Invoke(ex); } catch { }
                DestroyDevice();
                if (failures >= 3) { Thread.Sleep(3000); failures = 0; }
                else Thread.Sleep(250);
            }
        }
        DestroyDevice();
        _tracker?.Dispose();
        if (_timerRaised) Win32.timeEndPeriod(1);
        OverlayWindow.DisplayChanged -= OnDisplayChanged;
    }

    private void OnDisplayChanged() { _displayDirty = true; _displayDirtyAt = Now + 0.4; }

    private void CreateDevice()
    {
        _gpu = new GpuContext();
        _dcomp = DComp.DCompositionCreateDevice<IDCompositionDevice>(_gpu.Dxgi);
        _scene = new EffectScene(_gpu);
        _scene.SetOptions(_options);
        _scene.SetComposition(_composition);
        _cursorImages = new CursorImageCache(_gpu);
        if (_enabled) BuildWindows();
    }

    private void DestroyDevice()
    {
        foreach (var w in _windows) { try { w.Dispose(); } catch { } }
        _windows.Clear();
        try { _cursorImages?.Dispose(); } catch { }
        try { _scene?.Dispose(); } catch { }
        try { _dcomp?.Dispose(); } catch { }
        try { _gpu?.Dispose(); } catch { }
        _cursorImages = null; _scene = null; _dcomp = null; _gpu = null;
    }

    private static List<MonitorInfo> EnumerateMonitors()
    {
        var list = new List<MonitorInfo>();
        Win32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, r, _) =>
        {
            var info = new Win32.MONITORINFOEX { cbSize = Marshal.SizeOf<Win32.MONITORINFOEX>() };
            Win32.GetMonitorInfo(h, ref info);
            float scale = 1f;
            if (Win32.GetDpiForMonitor(h, 0, out uint dx, out _) == 0 && dx > 0) scale = dx / 96f;
            list.Add(new MonitorInfo(h, info.rcMonitor, scale, (info.dwFlags & 1) != 0, info.szDevice));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private void BuildWindows()
    {
        foreach (var w in _windows) w.Dispose();
        _windows.Clear();
        _monitors = EnumerateMonitors();
        foreach (var m in _monitors)
        {
            if (_options.Monitors == MonitorMode.PrimaryOnly && !m.Primary) continue;
            if (m.Bounds.Width <= 0 || m.Bounds.Height <= 0) continue;
            _windows.Add(new OverlayWindow(m, _gpu!, _dcomp!));
        }
    }

    private void ApplyPending()
    {
        CompositionConfig? comp; EngineOptions? opts; bool? en;
        lock (_gate)
        {
            comp = _pendingComposition; opts = _pendingOptions; en = _pendingEnabled;
            _pendingComposition = null; _pendingOptions = null; _pendingEnabled = null;
        }
        if (opts != null)
        {
            bool monitorsChanged = opts.Monitors != _options.Monitors;
            _options = opts;
            _scene!.SetOptions(opts);
            if (monitorsChanged && _enabled) BuildWindows();
            if (opts.FrameRateCap > 0 && !_timerRaised) { Win32.timeBeginPeriod(1); _timerRaised = true; }
        }
        if (comp != null) { _composition = comp; _scene!.SetComposition(comp); }
        if (en != null && en.Value != _enabled)
        {
            _enabled = en.Value;
            if (_enabled) BuildWindows();
            else
            {
                foreach (var w in _windows) w.Dispose();
                _windows.Clear();
                _scene!.ClearParticles();
            }
        }
    }

    private void Pump()
    {
        while (Win32.PeekMessage(out var msg, IntPtr.Zero, 0, 0, Win32.PM_REMOVE))
        {
            Win32.TranslateMessage(ref msg);
            Win32.DispatchMessage(ref msg);
        }
    }

    /// <summary>Waits for any of the handles or a window message. Returns the signalled index or -1.</summary>
    private static int Wait(IntPtr a, IntPtr b, uint timeoutMs)
    {
        IntPtr* hs = stackalloc IntPtr[2];
        uint n = 0;
        if (a != IntPtr.Zero) hs[n++] = a;
        if (b != IntPtr.Zero) hs[n++] = b;
        uint r = Win32.MsgWaitForMultipleObjectsEx(n, hs, timeoutMs, Win32.QS_ALLINPUT, Win32.MWMO_INPUTAVAILABLE);
        if (r < n) return hs[r] == a ? 0 : 1;
        return -1;
    }

    private void Loop()
    {
        var scene = _scene!;
        double lastStat = Now, lastTopmost = Now, lastFullscreenCheck = 0, lastFrame = Now;
        int frames = 0; double frameMsAcc = 0;
        Vector2 lastPolled = new(float.NaN, float.NaN);
        bool frameSlot = false;
        var cursorInfo = new Win32.CURSORINFO { cbSize = Marshal.SizeOf<Win32.CURSORINFO>() };
        var noSamples = new List<CursorSample>();
        var noEvents = new List<InputEvent>();

        while (!_stop)
        {
            Pump();
            ApplyPending();
            double now = Now;
            if (_displayDirty && now >= _displayDirtyAt)
            {
                _displayDirty = false;
                if (_enabled) BuildWindows();
            }

            // fullscreen games / presentations: step aside
            if (now - lastFullscreenCheck > 1.0)
            {
                lastFullscreenCheck = now;
                bool fs = _options.PauseInFullscreen && Win32.IsFullscreenAppActive();
                if (fs != _paused) { _paused = fs; _pauseReason = fs ? "Fullscreen app" : ""; if (fs) scene.ClearParticles(); }
            }
            if (now - lastTopmost > 2.0) { lastTopmost = now; foreach (var w in _windows) w.ReassertTopmost(); }

            var (samples, events) = _tracker!.Drain();
            if (DebugLog) Console.WriteLine($"[loop] s={samples.Count} e={events.Count} en={_enabled} p={_paused} w={_windows.Count} content={scene.HasContent} idleFrames={scene.WantsIdleFrames} slot={frameSlot}");
            bool active = _enabled && !_paused && _windows.Count > 0;
            if (!active)
            {
                ClearDirtyWindows();
                PublishStats(0, 0, now, idle: true);
                Wait(_wake.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 1000);
                continue;
            }

            // current cursor (also covers sessions where Raw Input is unavailable)
            Win32.GetCursorPos(out var pt);
            var cursor = new Vector2(pt.X, pt.Y);
            cursorInfo.cbSize = Marshal.SizeOf<Win32.CURSORINFO>();
            bool gotInfo = Win32.GetCursorInfo(ref cursorInfo);
            bool cursorVisible = !gotInfo || (cursorInfo.flags & Win32.CURSOR_SHOWING) != 0;

            bool moved = cursor != lastPolled;
            lastPolled = cursor;
            bool hasInput = samples.Count > 0 || events.Count > 0 || moved;
            bool idleAnimPossible = scene.WantsIdleFrames && cursorVisible;
            if (!hasInput && !scene.HasContent && !idleAnimPossible && !frameSlot)
            {
                // nothing to animate: sleep until the mouse moves
                ClearDirtyWindows();
                PublishStats(0, 0, now, idle: true);
                if (_idleSince < 0) _idleSince = now;
                if (!_trimmed && now - _idleSince > 4)
                {
                    // give back the large transient surfaces and driver caches while resting
                    scene.Trim();
                    _cursorImages!.Clear();
                    _gpu!.TrimMemory();
                    _trimmed = true;
                }
                Wait(_wake.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 1000);
                continue;
            }

            _idleSince = -1;
            _trimmed = false;

            // pace to the display: wait for the swap chain to accept a frame
            var primary = PrimaryWindow(cursor);
            if (!frameSlot)
            {
                int r = Wait(primary.FrameWaitable, IntPtr.Zero, 100);
                if (DebugLog) Console.WriteLine($"[wait] r={r}");
                if (r != 0) continue; // a message arrived or the wait timed out: pump and retry
                frameSlot = true;
            }

            // optional frame cap (and a gentle 60 fps while only the idle animation is running)
            int cap = _options.FrameRateCap;
            bool idleOnly = !hasInput;
            if (idleOnly && (cap == 0 || cap > 60)) cap = 60;
            if (cap > 0)
            {
                double wait = lastFrame + 1.0 / cap - Now;
                if (wait > 0.0015) { Thread.Sleep((int)(wait * 1000)); }
            }
            now = Now;
            double t0 = now;
            lastFrame = now;

            // simulation
            var mon = MonitorAt(cursor);
            scene.Scale = _options.Scaling == ScalingMode.FollowDisplayScaling ? mon.Scale : 1f;
            samples.Add(new CursorSample(cursor, now));
            scene.Update(now, samples, cursor, cursorVisible, events);

            // cursor image for afterimage effects
            Vortice.Direct2D1.ID2D1Bitmap1? cbmp = null; Vector2 hot = default, csize = default;
            if (gotInfo && cursorVisible && _cursorImages!.TryGet(cursorInfo.hCursor, out var bmp, out hot, out csize)) cbmp = bmp;
            if (DebugLog) Console.WriteLine($"[cursor] got={gotInfo} flags={cursorInfo.flags} h={cursorInfo.hCursor} visible={cursorVisible} bmp={(cbmp != null)} content={scene.HasContent}");

            // draw each monitor
            bool content = scene.HasContent;
            _frameNo++;
            foreach (var w in _windows)
            {
                // a monitor is drawn when the cursor is on it, it showed something last frame, or on a
                // periodic probe (particles drifting across); idle monitors cost nothing
                bool wanted = content && (w == primary || w.Dirty || _frameNo % 8 == 0);
                if (!wanted && !w.Dirty) continue;
                if (w != primary && Wait(w.FrameWaitable, IntPtr.Zero, 0) != 0) continue;
                RenderWindow(w, wanted, cbmp, hot, csize);
                // the primary's frame slot is spent only by an actual Present
                if (w == primary) frameSlot = false;
            }

            frames++;
            frameMsAcc += (Now - t0) * 1000;
            if (now - lastStat >= 0.5)
            {
                PublishStats((float)(frames / (now - lastStat)), (float)(frameMsAcc / Math.Max(1, frames)), now, idle: false);
                frames = 0; frameMsAcc = 0; lastStat = now;
            }
        }
    }

    private OverlayWindow PrimaryWindow(Vector2 cursor)
    {
        foreach (var w in _windows)
        {
            var b = w.Monitor.Bounds;
            if (cursor.X >= b.Left && cursor.X < b.Right && cursor.Y >= b.Top && cursor.Y < b.Bottom) return w;
        }
        return _windows[0];
    }

    private MonitorInfo MonitorAt(Vector2 cursor)
    {
        foreach (var m in _monitors)
        {
            var b = m.Bounds;
            if (cursor.X >= b.Left && cursor.X < b.Right && cursor.Y >= b.Top && cursor.Y < b.Bottom) return m;
        }
        return _monitors.Count > 0 ? _monitors[0] : new MonitorInfo(IntPtr.Zero, default, 1, true, "");
    }

    private void RenderWindow(OverlayWindow w, bool content, Vortice.Direct2D1.ID2D1Bitmap1? cbmp, Vector2 hot, Vector2 csize)
    {
        var dc = _gpu!.DC;
        dc.Target = w.Target;
        dc.BeginDraw();
        dc.Transform = Matrix3x2.Identity;
        dc.Clear(new Color4(0, 0, 0, 0));
        bool drew = false;
        if (content)
        {
            var b = w.Monitor.Bounds;
            drew = _scene!.Render(w.Target, new System.Drawing.RectangleF(b.Left, b.Top, b.Width, b.Height), cbmp, hot, csize);
        }
        var hr = dc.EndDraw(out _, out _);
        dc.Target = null;
        hr.CheckError();
        if (DumpPath != null && w.Monitor.Primary && ++_dumpFrame == 120) DumpTarget(w);
        var pr = w.SwapChain.Present(1, Vortice.DXGI.PresentFlags.None);
        if (pr.Code == unchecked((int)0x887A0005) || pr.Code == unchecked((int)0x887A0007))
            throw new InvalidOperationException("The graphics device was removed or reset; recreating it.");
        w.Dirty = drew;
    }

    public static string? DumpPath = Environment.GetEnvironmentVariable("WISP_DUMP");
    private int _dumpFrame;
    /// <summary>Debug aid: writes the raw premultiplied back buffer of a window to disk.</summary>
    private void DumpTarget(OverlayWindow w)
    {
        var px = w.Target.PixelSize;
        using var staging = _gpu!.DC.CreateBitmap(new SizeI(px.Width, px.Height), IntPtr.Zero, 0,
            new Vortice.Direct2D1.BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96,
                Vortice.Direct2D1.BitmapOptions.CpuRead | Vortice.Direct2D1.BitmapOptions.CannotDraw));
        staging.CopyFromBitmap(w.Target);
        var map = staging.Map(Vortice.Direct2D1.MapOptions.Read);
        var bytes = new byte[px.Width * px.Height * 4];
        for (int y = 0; y < px.Height; y++) Marshal.Copy(map.Bits + y * (int)map.Pitch, bytes, y * px.Width * 4, px.Width * 4);
        staging.Unmap();
        File.WriteAllBytes(DumpPath!, bytes);
        Console.WriteLine($"[dump] {px.Width}x{px.Height} -> {DumpPath}");
    }

    private void ClearDirtyWindows()
    {
        foreach (var w in _windows)
            if (w.Dirty) RenderWindow(w, false, null, default, default);
    }

    private void PublishStats(float fps, float ms, double now, bool idle)
    {
        var s = new EngineStats(fps, ms, _scene?.ParticleCount ?? 0, _scene?.ActiveLayers ?? 0, _options.Quality,
            _enabled, _paused, _pauseReason, _windows.Count, _gpu?.AdapterName ?? "", idle);
        lock (_gate) _stats = s;
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread?.Join(2000);
        _wake.Dispose();
    }
}
