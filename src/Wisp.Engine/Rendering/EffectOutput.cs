using System.Runtime.CompilerServices;
using Vortice.Direct2D1;

namespace Wisp.Engine.Rendering;

/// <summary>
/// ID2D1Effect.Output returns a new AddRef'd image wrapper on every access. Reading it per frame
/// leaked a reference each time, which kept whole effect graphs (and their bitmaps) alive forever.
/// Out() fetches it once per effect; DisposeWithOutput() releases both.
/// </summary>
public static class EffectOutput
{
    private static readonly ConditionalWeakTable<ID2D1Effect, ID2D1Image> Cache = new();

    public static ID2D1Image Out(this ID2D1Effect effect) => Cache.GetValue(effect, e => e.Output);

    public static void DisposeWithOutput(this ID2D1Effect? effect)
    {
        if (effect == null) return;
        if (Cache.TryGetValue(effect, out var img)) { Cache.Remove(effect); img.Dispose(); }
        effect.Dispose();
    }
}
