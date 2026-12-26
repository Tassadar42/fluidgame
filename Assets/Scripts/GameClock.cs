using UnityEngine;

/// The time of the world. It goes in ticks of 1/60 s: one tick is one FluidSim.Step together with one update of everything
/// that lives in the world (weather, drills, machines, sites), so machines and physics can never drift apart, however
/// slow the picture is. At a higher speed a frame has several ticks. What belongs to the player (cards, panels)
/// goes by Unity's time instead; only the strikes of the pick and the torch keep the pace of the world (PlayerTools).
/// In a pause the picture of the world stands still, so nothing drawn in the world may move by Unity's time.
public static class GameClock
{
    public const float Dt = 1f / 60f;
    public const int MaxSpeed = 3;

    static double now;

    /// Seconds of play since the world began.
    public static float Now => (float)now;
    /// The same for looks only (flames, belts, haze). Starts over every hour: after ten hours of play a float is too
    /// coarse for a pattern that runs 150 units a second.
    public static float Look => (float)(now % 3600);
    /// Seconds of real time without the pauses: what keeps its pace at any speed but stops with the world (lightning).
    public static float Real { get; private set; }
    /// Call once a frame with its real length, before anything is drawn.
    public static void Frame(float dt) { if (!Paused) Real += dt; }
    public static bool Paused;
    /// Ticks a frame while the world is not paused.
    public static int Speed = 1;

    public static int TicksThisFrame => Paused ? 0 : Speed;
    public static void Tick() => now += Dt;
    /// A new world begins at 0, a loaded one where it was saved.
    public static void Set(double t) => now = t;
    public static double Exact => now;

    // a computer that cannot keep up at a higher speed is given the next lower one
    const float SlowFps = 50f, SlowFor = 2f;
    static float slow;

    /// Call once a frame with its real length; true when the speed was just lowered.
    public static bool KeepUp(float frameTime)
    {
        if (Paused || Speed <= 1 || frameTime * SlowFps <= 1f) { slow = Mathf.Max(0f, slow - frameTime); return false; }
        slow += frameTime;
        if (slow < SlowFor) return false;
        slow = 0f;
        Speed--;
        return true;
    }
}
