using UnityEngine;

/// Built-in worlds: the generated terrain, and the same with the steam engine in the middle (tests). Coordinates are cells, y points up.
public static class ScenePresets
{
    public const int SceneW = 512, SceneH = 288;          // the original sandbox area
    /// Bottom-left corner of the steam engine area inside the big world.
    public static readonly Vector2Int Origin = new Vector2Int((FluidSim.GridW - SceneW) / 2, (FluidSim.GridH - SceneH) / 2);
    public const int GroundLevel = 12;                      // ground top inside the scene area (scene coords)
    public static int BaseSurface => Origin.y + GroundLevel;

    /// The generated terrain: takes a moment, so a reset of a fixed one uses it again unless world.json has changed.
    public static WorldGen World { get; private set; }
    static WorldGen generated;
    /// Tests, films and -seed: always this world, whatever world.json says. 0: as it says.
    public static int Seed;
    public const int TestSeed = 1234;
    static bool withTrees;

    /// The terrain of a loaded game.
    public static void Use(WorldGen world) => World = world;

    /// The next world is made anew, not the last one over again.
    public static void Renew() => generated = null;

    static void LoadWorld(bool homeTrees = false)
    {
        bool changed = WorldConfig.Reload();
        int seed = Seed != 0 ? Seed : WorldConfig.Current.seed;
        if (seed == 0) { seed = Random.Range(1, int.MaxValue); changed = true; }
        if (changed || generated == null || withTrees != homeTrees) { generated = new WorldGen(withTrees = homeTrees, seed); Debug.Log("World\n" + generated.Summary()); }
        World = generated;
    }

    static void FillLakes(FluidSim sim)
    {
        const int C = FluidSim.Cube;
        foreach (var l in World.LakeList) sim.FillRect(new RectInt(l.x0 * C, l.bed * C, (l.x1 - l.x0 + 1) * C, (l.level - l.bed) * C), Mat.Water);
        foreach (var l in World.LavaList) sim.FillRect(new RectInt(l.x0 * C, l.bed * C, (l.x1 - l.x0 + 1) * C, (l.level - l.bed) * C), Mat.Lava, false, FluidSim.AmbientT);
    }

    /// What a player starts with: flat ground for the first base, trees at its edges.
    public static void Landscape(FluidSim sim)
    {
        sim.Clear();
        LoadWorld(true);
        sim.LoadCells(World.mats, World.flags, World.surface, null, World.hot);
        FillLakes(sim);
    }

    /// Terrain + lava chamber (filled through a side basin) -> metal plate -> water boiler -> chimney -> paddle wheel.
    public static void SteamEngine(FluidSim sim)
    {
        sim.Clear();
        LoadWorld();
        // the engine is drawn in units over its part of the terrain, which is then put back in cubes
        const int C = FluidSim.Cube, CW = FluidSim.CubesW;
        var cubes = (uint[])World.mats.Clone();
        var units = new uint[SceneW * SceneH];
        int ox = Origin.x, oy = Origin.y;

        void Rect(int x0, int y0, int x1, int y1, int m)
        {
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                units[y * SceneW + x] = (uint)m;
        }
        for (int y = 0; y < SceneH; y++)
        for (int x = 0; x < SceneW; x++)
            units[y * SceneW + x] = cubes[(y + oy) / C * CW + (x + ox) / C];

        Rect(112, 12, 120, 100, Mat.Stone);      // basin outer wall
        Rect(112, 12, 344, 16, Mat.Stone);       // basin + chamber floor
        Rect(168, 24, 176, 126, Mat.Stone);      // baffle / boiler left wall (lava passes below, y 16..24)
        Rect(336, 12, 344, 126, Mat.Stone);      // right wall
        Rect(172, 44, 340, 48, Mat.Metal);       // heat-exchanger plate between lava and water
        // boiler roof: two slopes rising towards the chimney so buoyant steam collects into one stream
        for (int x = 168; x < 344; x++)
        {
            float t = x < 297 ? (x - 168) / (290f - 168f) : (344 - 1 - x) / (344f - 1 - 304f);
            int yb = Mathf.RoundToInt(Mathf.Lerp(108f, 120f, Mathf.Clamp01(t)));
            Rect(x, yb, x + 1, yb + 6, Mat.Stone);
        }
        Rect(290, 108, 304, 126, Mat.Empty);     // steam outlet
        Rect(286, 126, 290, 134, Mat.Stone);     // chimney
        Rect(304, 126, 308, 134, Mat.Stone);
        // overflow standpipe: lava leaves the chamber low on the right, rises in a channel and spills
        // into a pit. Fresh lava poured into the basin flows through and washes slag out; the pipe height
        // keeps the chamber pressurised against the plate.
        Rect(336, 28, 344, 44, Mat.Empty);      // opening high in the right wall (hot lava gathers there)
        Rect(344, 12, 362, 16, Mat.Stone);      // channel floor (channel bottom below the opening traps slag)
        Rect(356, 16, 362, 66, Mat.Stone);      // channel outer wall (spill edge at y 66)
        Rect(392, 12, 396, 40, Mat.Stone);      // pit right wall
        Rect(362, 8, 396, 12, Mat.Stone);       // pit floor: loose earth would float up in the lava
        for (int y = 0; y < SceneH; y += C)
        for (int x = 0; x < SceneW; x += C)
            cubes[(y + oy) / C * CW + (x + ox) / C] = Vote(units[y * SceneW + x], units[y * SceneW + x + 1], units[(y + 1) * SceneW + x], units[(y + 1) * SceneW + x + 1]);
        sim.LoadCells(cubes, World.flags, World.surface, null, World.hot);
        FillLakes(sim);

        RectInt R(int x, int y, int w, int h) => new RectInt(x + ox, y + oy, w, h);
        sim.FillRect(R(176, 16, 160, 28), Mat.Lava);   // chamber
        sim.FillRect(R(168, 16, 8, 8), Mat.Lava);      // passage under the baffle
        sim.FillRect(R(336, 16, 20, 48), Mat.Lava);    // opening + standpipe
        sim.FillRect(R(120, 16, 48, 50), Mat.Lava);    // basin
        sim.FillRect(R(176, 48, 160, 32), Mat.Water);  // boiler

        sim.Wheels.Add(new Vector2(262 + ox, 175 + oy), 40, 6);   // chimney jet hits the outer half of the right-hand blades
    }

    /// Video demo: the same terrain without the engine, a free paddle wheel and a stone spout above its right-hand blades.
    public static void WaterWheel(FluidSim sim)
    {
        sim.Clear();
        LoadWorld();
        sim.LoadCells(World.mats, World.flags, World.surface, null, World.hot);
        FillLakes(sim);
        sim.FillRect(new RectInt(Origin.x + 266, Origin.y + 244, 22, 4), Mat.Stone);   // spout
        sim.Wheels.Add(new Vector2(256 + Origin.x, 120 + Origin.y), 40, 6);
    }
    public static Vector2 WaterWheelStream => new Vector2(Origin.x + 279, Origin.y + 240);

    /// The most common material of a cube's four units, empty if fewer than two are filled.
    static uint Vote(uint a, uint b, uint c, uint d)
    {
        int Count(uint m) => (a == m ? 1 : 0) + (b == m ? 1 : 0) + (c == m ? 1 : 0) + (d == m ? 1 : 0);
        if (Count(0) > 2) return 0;
        uint best = 0; int n = 0;
        foreach (uint m in new[] { a, b, c, d }) if (m != 0 && Count(m) > n) { n = Count(m); best = m; }
        return best;
    }
}
