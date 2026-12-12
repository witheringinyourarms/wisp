using Wisp.Engine.Model;

namespace Wisp.Engine.Effects;

public static class EffectFactory
{
    public static EffectBase Create(EffectFamily family) => family switch
    {
        EffectFamily.Neon => new NeonEffect(),
        EffectFamily.Particles => new ParticlesEffect(),
        EffectFamily.Liquid => new LiquidEffect(),
        EffectFamily.LightStreaks => new LightStreaksEffect(),
        EffectFamily.Magic => new MagicEffect(),
        EffectFamily.Digital => new DigitalEffect(),
        EffectFamily.Fire => new FireEffect(),
        EffectFamily.Ice => new IceEffect(),
        EffectFamily.Cosmic => new CosmicEffect(),
        EffectFamily.Smoke => new SmokeEffect(),
        EffectFamily.Electricity => new ElectricityEffect(),
        EffectFamily.Holographic => new HolographicEffect(),
        EffectFamily.Geometry => new GeometryEffect(),
        EffectFamily.Shapes => new ShapesEffect(),
        EffectFamily.MotionBlur => new MotionBlurEffect(),
        EffectFamily.Ink => new InkEffect(),
        EffectFamily.Matrix => new MatrixEffect(),
        EffectFamily.Bubbles => new BubblesEffect(),
        EffectFamily.Silk => new SilkEffect(),
        EffectFamily.Spectrum => new SpectrumEffect(),
        _ => throw new ArgumentOutOfRangeException(nameof(family)),
    };
}
