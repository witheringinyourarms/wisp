using System.Diagnostics;
using System.Runtime.InteropServices;
using Wisp.Engine.Model;
using Wisp.Engine.Overlay;

/// <summary>Long-running engine test: cycles every family while the cursor moves, watching memory and handles.</summary>
static class Soak
{
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] static extern int GetSystemMetrics(int i);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
    [DllImport("user32")] static extern uint GetGuiResources(IntPtr proc, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    public static void Run(int seconds)
    {
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        GetCursorPos(out var orig);
        int cx = GetSystemMetrics(0) / 2, cy = GetSystemMetrics(1) / 2;
        var engine = new TrailEngine();
        Exception? fault = null;
        engine.Faulted += e => fault ??= e;
        var only = Environment.GetEnvironmentVariable("SOAK_FAMILIES");
        var families = only == null ? Enum.GetValues<EffectFamily>() : only.Split(',').Select(Enum.Parse<EffectFamily>).ToArray();
        bool combos = only == null;
        var opts = new EngineOptions { Quality = QualityMode.Quality };
        opts.Interactions.IdleAnimation = Environment.GetEnvironmentVariable("SOAK_NOIDLE") != "1";
        engine.Start(new CompositionConfig { Layers = { EffectCatalog.Get(families[0]).CreateLayer() } }, opts, true);
        var proc = Process.GetCurrentProcess();
        var sw = Stopwatch.StartNew();
        int fi = 0; double nextSwitch = 2, nextSample = 0;
        float fpsSum = 0; int fpsN = 0; int maxParticles = 0;
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            double t = sw.Elapsed.TotalSeconds;
            bool resting = Environment.GetEnvironmentVariable("SOAK_REST") == "1" && (t % 8) > 2;
            if (!resting) SetCursorPos(cx + (int)(420 * Math.Sin(t * 2.3)), cy + (int)(260 * Math.Sin(t * 3.7 + 1)));
            if (t >= nextSwitch)
            {
                nextSwitch += 2;
                fi++;
                var comp = new CompositionConfig();
                comp.Layers.Add(EffectCatalog.Get(families[fi % families.Length]).CreateLayer());
                if (combos && fi % 3 == 0) comp.Layers.Add(EffectCatalog.Get(families[(fi * 7) % families.Length]).CreateLayer()); // combos too
                engine.SetComposition(comp);
            }
            if (t >= nextSample)
            {
                nextSample += 15;
                proc.Refresh();
                var st = engine.Stats;
                Console.WriteLine($"t={t,5:0}s  private={proc.PrivateMemorySize64 / 1048576.0,6:0.0} MB  managed={GC.GetTotalMemory(false) / 1048576.0,5:0.0} MB  handles={proc.HandleCount}  gdi={GetGuiResources(proc.Handle, 0)}  fps={st.Fps,4:0}  particles={st.Particles}  layers={st.Layers}");
                if (st.Fps > 0) { fpsSum += st.Fps; fpsN++; }
            }
            maxParticles = Math.Max(maxParticles, engine.Stats.Particles);
            Thread.Sleep(1);
        }
        SetCursorPos(orig.X, orig.Y);
        Console.WriteLine($"average fps while moving: {fpsSum / Math.Max(1, fpsN):0}   peak particles: {maxParticles}");
        Console.WriteLine(fault == null ? "no engine faults" : "FAULT: " + fault);
        engine.Dispose();
    }
}
