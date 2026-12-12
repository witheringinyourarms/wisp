using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Wisp.Engine.Model;
using Wisp.Engine.Overlay;

/// <summary>Live test of the desktop overlay: drives the real cursor, screenshots, checks click-through.</summary>
static unsafe class OverlayTest
{
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bmi, uint u, out IntPtr bits, IntPtr s, uint o);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint rop);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32")] static extern int GetSystemMetrics(int i);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, a, b, c, d; }

    public static void Run(string outDir, EffectFamily family)
    {
        Win32Dpi();
        GetCursorPos(out var original);
        int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
        int cx = int.TryParse(Environment.GetEnvironmentVariable("OT_CX"), out var ocx) ? ocx : sw / 2, cy = int.TryParse(Environment.GetEnvironmentVariable("OT_CY"), out var ocy) ? ocy : sh / 2;
        var engine = new TrailEngine();
        Exception? fault = null;
        engine.Faulted += e => fault = e;
        var comp = new CompositionConfig { Layers = { EffectCatalog.Get(family).CreateLayer() } };
        engine.Start(comp, new EngineOptions { Quality = QualityMode.Quality }, true);
        Thread.Sleep(800);

        var sw2 = Stopwatch.StartNew();
        bool shot = false;
        float r = Math.Min(sw, sh) * 0.22f;
        while (sw2.Elapsed.TotalSeconds < 1.6)
        {
            double t = sw2.Elapsed.TotalSeconds * 2.6;
            int x = cx + (int)(r * 1.4 * Math.Sin(t * 1.3)), y = cy + (int)(r * Math.Sin(t * 2.6));
            SetCursorPos(x, y);
            if (!shot && sw2.Elapsed.TotalSeconds > 1.15)
            {
                shot = true;
                var p = new POINT { X = x, Y = y };
                var sb = new StringBuilder(128);
                GetClassName(WindowFromPoint(p), sb, 128);
                Console.WriteLine($"window under cursor: {sb} (overlay must NOT be reported)");
                Capture(Path.Combine(outDir, $"overlay-{family}.png"), cx - (int)(r * 1.7), cy - (int)(r * 1.4), (int)(r * 3.4), (int)(r * 2.8));
            }
            Thread.Sleep(1);
        }
        var st = engine.Stats;
        Console.WriteLine($"moving: fps={st.Fps:0} frame={st.FrameMs:0.00}ms particles={st.Particles} layers={st.Layers} monitors={st.Monitors} adapter={st.Adapter}");
        SetCursorPos(original.X, original.Y);
        Thread.Sleep(int.TryParse(Environment.GetEnvironmentVariable("OT_IDLE_WAIT"), out var iw) ? iw : 2500);
        var proc = Process.GetCurrentProcess();
        var cpu0 = proc.TotalProcessorTime; var w0 = Stopwatch.StartNew();
        Thread.Sleep(3000);
        proc.Refresh();
        double cpu = (proc.TotalProcessorTime - cpu0).TotalMilliseconds / w0.Elapsed.TotalMilliseconds * 100 / Environment.ProcessorCount;
        st = engine.Stats;
        Console.WriteLine($"idle: cpu={cpu:0.00}% idle={st.Idle} fps={st.Fps:0}");
        if (fault != null) Console.WriteLine("FAULT: " + fault);
        engine.Dispose();
    }

    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
    static void Win32Dpi() => SetThreadDpiAwarenessContext(new IntPtr(-4));

    static void Capture(string file, int x, int y, int w, int h)
    {
        var screen = GetDC(IntPtr.Zero);
        var mem = CreateCompatibleDC(screen);
        var bmi = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var dib = CreateDIBSection(mem, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        var old = SelectObject(mem, dib);
        BitBlt(mem, 0, 0, w, h, screen, x, y, 0x00CC0020 | 0x40000000);
        var px = new byte[w * h * 4];
        Marshal.Copy(bits, px, 0, px.Length);
        for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        SelectObject(mem, old); DeleteObject(dib); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen);
        Png.Write(file, px, w, h);
        Console.WriteLine("captured " + file);
    }
}
