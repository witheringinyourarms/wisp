using Vortice;
using RectangleF = System.Drawing.RectangleF;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.Mathematics;
using Wisp.Engine.Effects;
using Wisp.Engine.Model;

namespace Wisp.Engine.Rendering;

/// <summary>
/// Draws one effect layer onto a target. Simple sprite layers draw straight to the target;
/// layers that need bloom, lines or a custom post chain draw into a scratch bitmap first,
/// which is then composited with the layer's opacity and luminance (and bloom) — only over
/// the region the layer actually touched.
/// </summary>
public sealed class LayerCompositor : IDisposable
{
    /// <summary>How much a Luminous layer adds light instead of covering (alpha is scaled by 1-k).</summary>
    public const float LuminousK = 0.3f;

    private readonly GpuContext _gpu;
    private ID2D1Bitmap1? _scratch;
    private int _sw, _sh;
    private readonly ColorMatrix _main, _bloomMatrix;
    private readonly GaussianBlur _blur;
    private readonly Composite _plus;
    private readonly Shadow _shadow;
    private readonly ColorMatrix _shadowMatrix;
    private readonly Composite _over;

    public LayerCompositor(GpuContext gpu)
    {
        _gpu = gpu;
        var dc = gpu.DC;
        _main = new ColorMatrix(dc) { AlphaMode = ColorMatrixAlphaMode.Straight };
        _bloomMatrix = new ColorMatrix(dc) { AlphaMode = ColorMatrixAlphaMode.Straight };
        _blur = new GaussianBlur(dc) { BorderMode = BorderMode.Soft, Optimization = GaussianBlurOptimization.Balanced };
        _plus = new Composite(dc) { Mode = CompositeMode.Plus };
        _shadow = new Shadow(dc) { Optimization = ShadowOptimization.Balanced };
        _shadowMatrix = new ColorMatrix(dc) { AlphaMode = ColorMatrixAlphaMode.Straight };
        _over = new Composite(dc) { Mode = CompositeMode.SourceOver };
    }

    private void EnsureScratch(int w, int h)
    {
        if (_scratch != null && _sw >= w && _sh >= h) return;
        _scratch?.Dispose();
        _sw = Math.Max(_sw, w); _sh = Math.Max(_sh, h);
        _scratch = _gpu.CreateTargetBitmap(_sw, _sh);
    }

    /// <param name="target">The bitmap currently set as the device context target.</param>
    /// <param name="view">Scene-space rectangle covered by the target.</param>
    /// <returns>True when the layer drew anything on this target.</returns>
    public bool Draw(EffectBase effect, RenderContext rc, PostContext pc, ID2D1Bitmap1 target, RectangleF view, EngineOptions options)
    {
        var cfg = effect.Config;
        var dc = _gpu.DC;
        float glow = cfg.Values.TryGetValue("glow", out var g) ? g : 0;
        var quality = options.Quality;
        bool bloom = quality != QualityMode.Performance && effect.SupportsBloom && glow > 0.01f;
        bool contrast = options.ContrastOnLight && cfg.Blend == LayerBlend.Luminous;
        bool scratch = effect.NeedsScratch || bloom || contrast;
        float k = cfg.Blend == LayerBlend.Luminous ? LuminousK : 0f;
        var toLocal = Matrix3x2.CreateTranslation(-view.X, -view.Y);

        if (!scratch)
        {
            dc.Transform = toLocal;
            rc.Opacity = cfg.Opacity; rc.Luminance = k;
            rc.ResetBounds();
            effect.Render(rc);
            rc.Flush();
            return rc.HasBounds;
        }

        var px = target.PixelSize;
        EnsureScratch(px.Width, px.Height);
        dc.Target = _scratch;
        dc.Transform = toLocal;
        dc.Clear(new Color4(0, 0, 0, 0));
        rc.Opacity = 1; rc.Luminance = 0;
        rc.ResetBounds();
        effect.Render(rc);
        rc.Flush();
        bool any = rc.HasBounds;
        var b = rc.Bounds;
        dc.Target = target;
        dc.Transform = Matrix3x2.Identity;
        if (!any) return false;

        pc.Opacity = cfg.Opacity;
        pc.Origin = new Vector2(view.X, view.Y);
        ID2D1Image image = effect.PostProcess(pc, _scratch!) ?? _scratch!;

        float op = cfg.Opacity;
        _main.Matrix = Diag(op, op * (1 - k));
        _main.SetInput(0, image, true);
        ID2D1Image output = _main.Out();
        float sigma = 0;
        if (bloom)
        {
            sigma = effect.BloomRadius * rc.Scale * (quality == QualityMode.Quality ? 1f : 0.85f);
            _blur.StandardDeviation = sigma;
            _blur.Optimization = quality == QualityMode.Quality ? GaussianBlurOptimization.Balanced : GaussianBlurOptimization.Speed;
            _blur.SetInput(0, image, true);
            float gb = glow * 1.6f * op;
            _bloomMatrix.Matrix = Diag(gb, gb * (1 - MathF.Max(k, 0.7f)));
            _bloomMatrix.SetInput(0, _blur.Out(), true);
            _plus.SetInput(0, _main.Out(), true);
            _plus.SetInput(1, _bloomMatrix.Out(), true);
            output = _plus.Out();
        }
        if (contrast)
        {
            // a soft dark contact shadow built from the layer's own coverage: invisible on dark
            // desktops, it gives glows an edge on white pages where added light alone would vanish
            float shadowSigma = 2.4f * rc.Scale;
            _shadow.BlurStandardDeviation = shadowSigma;
            _shadow.SetInput(0, image, true);
            _shadowMatrix.Matrix = Diag(0, 0.5f * op);
            _shadowMatrix.SetInput(0, _shadow.Out(), true);
            _over.SetInput(0, _shadowMatrix.Out(), true);
            _over.SetInput(1, output, true);
            output = _over.Out();
            sigma = MathF.Max(sigma, shadowSigma);
        }
        float pad = sigma * 3f + 24f * rc.Scale + 4f;
        var local = new RawRectF(
            MathF.Max(0, b.X - view.X - pad), MathF.Max(0, b.Y - view.Y - pad),
            MathF.Min(px.Width, b.Right - view.X + pad), MathF.Min(px.Height, b.Bottom - view.Y + pad));
        if (local.Right <= local.Left || local.Bottom <= local.Top) return false;
        // the image rectangle is drawn at targetOffset, so offset it back to where it came from
        dc.DrawImage(output, new Vector2(local.Left, local.Top), local, InterpolationMode.Linear, CompositeMode.SourceOver);
        return true;
    }

    private static Matrix5x4 Diag(float rgb, float a) => new(rgb, 0, 0, 0, 0, rgb, 0, 0, 0, 0, rgb, 0, 0, 0, 0, a, 0, 0, 0, 0);

    /// <summary>Frees the offscreen layer surface; it is recreated on the next frame that needs it.</summary>
    public void Trim()
    {
        _scratch?.Dispose(); _scratch = null; _sw = _sh = 0;
    }

    public void Dispose()
    {
        _main.DisposeWithOutput(); _bloomMatrix.DisposeWithOutput(); _blur.DisposeWithOutput(); _plus.DisposeWithOutput();
        _shadow.DisposeWithOutput(); _shadowMatrix.DisposeWithOutput(); _over.DisposeWithOutput();
        _scratch?.Dispose();
    }
}
