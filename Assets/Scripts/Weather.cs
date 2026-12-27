using UnityEngine;

/// Rain: every so often a cloud crosses the world from one side to the other with a wall of rain under it. The water is
/// real (particles of FluidSim.Rain): it runs downhill, fills the lakes and dries up in small puddles. Only the
/// strip under the cloud gets any, so rain costs the same however wide the world is. Settings: WorldConfig.rain.
/// Thunderstorms: Thunder.cs.
public partial class Weather
{
    public const float CloudBase = 500f;     // units above the start area's ground
    const float Fall = 100f;                 // drops become real this high above what they fall on
    const float Slant = 0.12f;               // sideways per unit of fall, the way the cloud goes
    const int Limit = FluidSim.Capacity * 7 / 10;  // particles in the world above which it only looks like rain; see PipeSystem.MaxParticles

    readonly FluidSim sim;
    float wait, x, speed, dose, drops;
    int dir;

    public bool Raining { get; private set; }
    public int Count { get; private set; }         // rains so far
    /// For the renderer: middle, half width, strength 0..1, slant (its sign: which way it goes).
    public Vector4 Storm => Raining ? new Vector4(x, Half, 1f, dir * Slant) : Vector4.zero;

    static WorldConfig.Rain Cfg => WorldConfig.Current.rain;
    static float Half => Cfg.width * FluidSim.Cube * 0.5f;

    public Weather(FluidSim sim) { this.sim = sim; }

    /// New world: clear sky, the first rain is a full pause away.
    public void Reset()
    {
        Raining = false;
        Count = 0;
        ClearStorm();
        wait = Cfg.everyMinutes * 60f;
        var e = WorldConfig.Current.evaporation;
        sim.SetEvaporation(e.puddleMinutes, e.fromDegrees, e.shallowCubes);
    }

    /// Lets it rain now; `at` puts the front edge of the rain at that x instead of the edge of the world, `storm` makes it
    /// a thunderstorm (tests, debug panel).
    public void Begin(float at = -1f, int way = 0, bool storm = false)
    {
        dir = way != 0 ? way : Random.value < 0.5f ? 1 : -1;
        float seconds = Mathf.Max(1f, Random.Range(Cfg.minSeconds, Cfg.maxSeconds));     // over one place
        speed = 2f * Half / seconds;
        dose = Cfg.depth * FluidSim.PartPerCube / FluidSim.Cube / seconds;               // drops per unit of width and second
        x = (at >= 0 ? at : dir > 0 ? 0f : FluidSim.GridW) - dir * Half;
        drops = 0;
        Raining = true;
        Count++;
        int n = Roll(Count);
        PlanStrikes(storm && n == 0 ? StormCfg.strikesMax : n);
        wait += Cfg.everyMinutes * 60f;
    }

    public void Update(float dt)
    {
        if (Cfg.everyMinutes > 0) wait -= dt;
        if (!Raining)
        {
            if (Cfg.everyMinutes > 0 && wait <= 0) Begin();
            return;
        }
        x += dir * speed * dt;
        if (dir > 0 ? x - Half > FluidSim.GridW : x + Half < 0) { Raining = false; Thunder = false; strikes.Clear(); return; }
        UpdateStorm(dt);
        drops += dose * 2f * Half * dt;
        int n = (int)drops;
        drops -= n;
        sim.Rain(x, Half, dir * Slant * 70f, Fall, n, Limit);
    }
}
