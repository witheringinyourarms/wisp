using System.Numerics;

namespace Wisp.Engine.Input;

/// <summary>One cursor position with its timestamp (seconds on the engine clock).</summary>
public readonly record struct CursorSample(Vector2 Position, double Time);

public enum BurstKind { Click, RightClick, DoubleClick, MiddleClick, WheelUp, WheelDown, Accent }

/// <summary>A discrete mouse event: button or wheel.</summary>
public readonly record struct InputEvent(BurstKind Kind, Vector2 Position, double Time);

/// <summary>
/// Everything an effect needs to know about the cursor for one simulation step.
/// Path holds every sampled position since the previous frame (oldest first, ending at Cursor),
/// so fast flicks produce continuous trails at any frame rate.
/// </summary>
public sealed class FrameInput
{
    public float Dt;
    public double Time;
    public Vector2 Cursor;
    /// <summary>Cursor nudged ahead by the velocity to hide compositor latency; ribbons attach here.</summary>
    public Vector2 Head;
    public Vector2 Velocity;
    public float Speed;
    /// <summary>Speed normalised to roughly 0..1+ (1 ≈ a brisk 1800 px/s flick at 100% scale).</summary>
    public float SpeedNorm;
    public float Acceleration;
    public float IdleTime;
    public bool CursorVisible = true;
    /// <summary>True while the idle animation is driving a virtual orbit around the cursor.</summary>
    public bool IdleOrbit;
    /// <summary>The cursor jumped (e.g. preview switched between pointer and demo path); trails should break, not connect.</summary>
    public bool Teleported;
    public readonly List<Vector2> Path = new();
    public float PathLength;
}
