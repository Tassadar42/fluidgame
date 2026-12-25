using UnityEngine;

/// The time of the world. It goes in ticks of 1/60 s: one tick is one FluidSim.Step together with one update of everything
/// that lives in the world (weather, drills, machines, sites), so machines and physics can never drift apart, however
/// slow the picture is. At a higher speed a frame has several ticks. What belongs to the player (cards, panels)
/// goes by Unity's time instead; only the strikes of the pick and the torch keep the pace of the world (PlayerTools).
public static class GameClock
{
    public const float Dt = 1f / 60f;
    public const int MaxSpeed = 3;

    static double now;

    /// Seconds of play since the world began.
    public static float Now => (float)now;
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
