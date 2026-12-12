// Headless visual test: renders effects through the real engine into PNG contact sheets.
// usage: Wisp.RenderTest <outDir> [dark|light] [seconds] [family...]
using System.IO.Compression;
using System.Runtime.InteropServices;
using Wisp.Engine.Core;
using Wisp.Engine.Model;
using Wisp.Engine.Preview;

string outDir = args.Length > 0 ? args[0] : "render-test";
if (args.Length > 2 && args[1] == "overlay") { Directory.CreateDirectory(outDir); OverlayTest.Run(outDir, Enum.Parse<EffectFamily>(args[2])); return; }
if (args.Length > 2 && args[1] == "repro") { Directory.CreateDirectory(outDir); Repro.Run(outDir, Enum.Parse<EffectFamily>(args[2]), 960, 540, float.Parse(args[3])); return; }
if (args.Length > 1 && args[1] == "soak") { Soak.Run(args.Length > 2 ? int.Parse(args[2]) : 60); return; }
if (args.Length > 1 && args[1] == "probe2") { Directory.CreateDirectory(outDir); Probe2.Run(outDir); return; }
if (args.Length > 1 && args[1] == "probe") { Directory.CreateDirectory(outDir); Probe.Run(outDir); return; }
string bg = args.Length > 1 ? args[1] : "dark";
double seconds = args.Length > 2 ? double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 2.0;
var families = args.Length > 3 ? args.Skip(3).Select(Enum.Parse<EffectFamily>).ToArray() : Enum.GetValues<EffectFamily>();
Directory.CreateDirectory(outDir);

int tw = int.Parse(Environment.GetEnvironmentVariable("TW") ?? "360"), th = tw * 2 / 3, cols = families.Length <= 4 ? families.Length : 5;
int rows = (families.Length + cols - 1) / cols;
var sheet = new byte[tw * cols * th * rows * 4];
using var r = new PreviewRenderer(tw, th) { Background = ColorF.Hex(bg == "light" ? "#F3F4F6" : "#101114"), DrawCursor = true };
var tile = new byte[tw * th * 4];
var sw = System.Diagnostics.Stopwatch.StartNew();
for (int i = 0; i < families.Length; i++)
{
    var info = EffectCatalog.Get(families[i]);
    var layer = info.CreateLayer();
    foreach (System.Collections.DictionaryEntry ev in Environment.GetEnvironmentVariables())
        if (ev.Key is string k && k.StartsWith("P_")) layer.Values[k[2..]] = float.Parse((string)ev.Value!, System.Globalization.CultureInfo.InvariantCulture);
    r.SetComposition(new CompositionConfig { Layers = { layer } });
    r.SetOptions(new EngineOptions { Quality = QualityMode.Quality });
    if (bg != "light") r.Background = ColorF.Hex(info.PrefersLightBackground ? "#ECEAE4" : "#101114");
    var t0 = sw.Elapsed.TotalMilliseconds;
    r.Prewarm(seconds);
    var h = GCHandle.Alloc(tile, GCHandleType.Pinned);
    r.RenderImmediate(h.AddrOfPinnedObject(), tw * 4);
    h.Free();
    Console.WriteLine($"{families[i],-14} particles={r.ParticleCount,5}  {sw.Elapsed.TotalMilliseconds - t0:0} ms");
    int cx = i % cols, cy = i / cols;
    for (int y = 0; y < th; y++)
        Buffer.BlockCopy(tile, y * tw * 4, sheet, ((cy * th + y) * tw * cols + cx * tw) * 4, tw * 4);
}
string file = Path.Combine(outDir, $"sheet-{bg}{Environment.GetEnvironmentVariable("TAG")}.png");
Png.Write(file, sheet, tw * cols, th * rows);
Console.WriteLine($"wrote {file}");

/// <summary>Minimal PNG writer (BGRA premultiplied in, RGBA out).</summary>
static class Png
{
    public static void Write(string path, byte[] bgra, int w, int h)
    {
        var raw = new byte[(w * 4 + 1) * h];
        for (int y = 0; y < h; y++)
        {
            raw[y * (w * 4 + 1)] = 0;
            for (int x = 0; x < w; x++)
            {
                int s = (y * w + x) * 4, d = y * (w * 4 + 1) + 1 + x * 4;
                byte a = bgra[s + 3];
                raw[d] = Unpm(bgra[s + 2], a); raw[d + 1] = Unpm(bgra[s + 1], a); raw[d + 2] = Unpm(bgra[s], a); raw[d + 3] = a;
            }
        }
        using var fs = File.Create(path);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 6;
        Chunk(fs, "IHDR", ihdr);
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true)) z.Write(raw);
        Chunk(fs, "IDAT", ms.ToArray());
        Chunk(fs, "IEND", Array.Empty<byte>());
    }
    static byte Unpm(byte c, byte a) => a == 0 ? (byte)0 : (byte)Math.Min(255, c * 255 / a);
    static void BE(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, (uint)data.Length); s.Write(len);
        var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(td);
        var crc = new byte[4]; BE(crc, 0, Crc(td)); s.Write(crc);
    }
    static uint Crc(byte[] d)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in d) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
        return ~c;
    }
}
