using UnityEngine;

/// Built-in world: generated terrain with the steam engine in the middle. Coordinates are cells, y points up.
public static class ScenePresets
{
    public const int SceneW = 512, SceneH = 288;          // the original sandbox area
    /// Bottom-left corner of the steam engine area inside the big world.
    public static readonly Vector2Int Origin = new Vector2Int((FluidSim.GridW - SceneW) / 2, (FluidSim.GridH - SceneH) / 2);
    public const int GroundLevel = 12;                      // ground top inside the scene area (scene coords)
    public static int BaseSurface => Origin.y + GroundLevel;

    static uint[] cachedMats;    // terrain generation takes a moment: reuse it on reset
    static int[] cachedSurface;

    /// Terrain + lava chamber (filled through a side basin) -> metal plate -> water boiler -> chimney -> paddle wheel.
    public static void SteamEngine(FluidSim sim)
    {
        const int W = FluidSim.GridW;
        sim.Clear();
        if (cachedMats == null) Generate(out cachedMats, out cachedSurface);
        var mats = (uint[])cachedMats.Clone();
        int ox = Origin.x, oy = Origin.y;

        void Rect(int x0, int y0, int x1, int y1, int m)
        {
            for (int y = Mathf.Max(0, y0 + oy); y < Mathf.Min(FluidSim.GridH, y1 + oy); y++)
            for (int x = Mathf.Max(0, x0 + ox); x < Mathf.Min(W, x1 + ox); x++)
                mats[y * W + x] = (uint)m;
        }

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
        sim.LoadCells(mats, cachedSurface);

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
        if (cachedMats == null) Generate(out cachedMats, out cachedSurface);
        sim.LoadCells((uint[])cachedMats.Clone(), cachedSurface);
        sim.FillRect(new RectInt(Origin.x + 266, Origin.y + 244, 22, 4), Mat.Stone);   // spout
        sim.Wheels.Add(new Vector2(256 + Origin.x, 120 + Origin.y), 40, 6);
    }
    public static Vector2 WaterWheelStream => new Vector2(Origin.x + 279, Origin.y + 240);

    // ------------------------------------------------------------ terrain
    static float N(float x, float y) => Mathf.PerlinNoise(x, y);

    static void Generate(out uint[] mats, out int[] surface)
    {
        const int W = FluidSim.GridW, H = FluidSim.GridH;
        mats = new uint[W * H];
        surface = new int[W];
        int ox = Origin.x, baseY = BaseSurface;

        // surface: flat around the engine, rolling hills further out
        for (int x = 0; x < W; x++)
        {
            float sx = x - ox;
            float outside = Mathf.Max(0f, Mathf.Max(-20f - sx, sx - (SceneW + 20)));
            float blend = Mathf.SmoothStep(0f, 1f, outside / 160f);
            float hills = (N(x * 0.003f, 3.1f) - 0.5f) * 220f + (N(x * 0.012f, 7.7f) - 0.5f) * 50f + (N(x * 0.05f, 1.3f) - 0.5f) * 8f;
            surface[x] = baseY + Mathf.RoundToInt(hills * blend);
        }

        for (int x = 0; x < W; x++)
        {
            int top = surface[x];
            float dirtDepth = 14f + N(x * 0.02f, 5.5f) * 16f;
            for (int y = 0; y < top; y++)
            {
                float d = top - y;
                uint m;
                if (d < dirtDepth)
                {
                    // topsoil: mostly dirt with a few rocks poking through
                    m = d > 3 && N(x * 0.07f + 11f, y * 0.07f + 40f) > 0.72f ? (uint)Mat.Stone : (uint)Mat.Dirt;
                }
                else
                {
                    float mixDepth = d - dirtDepth;
                    // dirt thins out with depth: stone and dirt interleave, then stone with dirt pockets
                    float dirtT = Mathf.Lerp(0.42f, 0.74f, Mathf.Clamp01(mixDepth / 60f));
                    m = N(x * 0.035f + 200f, y * 0.035f + 200f) > dirtT ? (uint)Mat.Dirt : (uint)Mat.Stone;
                    // basalt grows common with depth
                    float basaltT = Mathf.Lerp(0.72f, 0.42f, Mathf.Clamp01((d - 150f) / 700f));
                    if (d > 80 && N(x * 0.008f + 100f, y * 0.011f + 100f) > basaltT) m = Mat.Basalt;
                    // coal seams: flat lenses, shallower and more common than the ores
                    if (d > 20 && N(x * 0.018f + 800f, y * 0.07f + 800f) > 0.73f && N(x * 0.15f + 90f, y * 0.15f + 30f) > 0.35f) m = Mat.Coal;
                    // ore veins
                    if (d > 30 && N(x * 0.06f + 300f, y * 0.06f + 300f) > 0.76f && N(x * 0.2f, y * 0.2f + 50f) > 0.42f) m = Mat.Copper;
                    else if (d > 90 && N(x * 0.06f + 500f, y * 0.06f + 900f) > 0.78f && N(x * 0.2f + 70f, y * 0.2f) > 0.45f) m = Mat.Tin;
                    // caves: winding tunnels and a few caverns, never right under the surface
                    if (d > 90)
                    {
                        float tunnel = Mathf.Abs(N(x * 0.006f + 600f, y * 0.012f + 600f) - 0.5f);
                        float cavern = N(x * 0.012f + 700f, y * 0.016f + 700f);
                        if (tunnel < 0.03f || cavern > 0.78f) m = Mat.Empty;
                    }
                }
                mats[y * W + x] = m;
            }
        }

        // trees on the hills (not inside the engine area)
        var rng = new System.Random(1234);
        for (int x = 30; x < W - 30; x += rng.Next(26, 72))
        {
            float sx = x - ox;
            if (sx > -50 && sx < SceneW + 40) continue;
            Tree(mats, surface, x, rng);
        }
    }

    static void Tree(uint[] mats, int[] surface, int x, System.Random rng)
    {
        const int W = FluidSim.GridW, H = FluidSim.GridH;
        int lo = int.MaxValue, hi = int.MinValue;
        for (int dx = -2; dx <= 2; dx++) { lo = Mathf.Min(lo, surface[x + dx]); hi = Mathf.Max(hi, surface[x + dx]); }
        if (hi - lo > 4) return;              // too steep
        void Set(int cx, int cy, uint m, bool overwrite)
        {
            if (cx < 0 || cy < 0 || cx >= W || cy >= H) return;
            int i = cy * W + cx;
            if (overwrite || mats[i] == 0) mats[i] = m;
        }
        int h = rng.Next(26, 48);
        int y0 = lo;
        // trunk (3 wide, flared roots)
        for (int y = y0 - 3; y < y0 + h; y++)
        {
            int half = y < y0 + 2 ? 2 : 1;
            for (int dx = -half; dx <= half; dx++) Set(x + dx, y, Mat.Wood, y >= y0);
        }
        for (int dx = -2; dx <= 2; dx++)     // fill any gap down to the ground
            for (int y = surface[x + dx]; y < y0; y++) Set(x + dx, y, Mat.Wood, true);

        void Blob(float cx, float cy, float rx, float ry)
        {
            for (int y = Mathf.FloorToInt(cy - ry - 2); y <= cy + ry + 2; y++)
            for (int xx = Mathf.FloorToInt(cx - rx - 2); xx <= cx + rx + 2; xx++)
            {
                float u = (xx - cx) / rx, v = (y - cy) / ry;
                float rough = 1f - 0.3f * N(xx * 0.25f + x, y * 0.25f);
                if (u * u + v * v < rough) Set(xx, y, Mat.Leaves, false);
            }
        }
        // branches with small leaf clusters
        int branches = rng.Next(1, 3);
        for (int b = 0; b < branches; b++)
        {
            int side = (b % 2 == 0) == (rng.Next(2) == 0) ? 1 : -1;
            int by = y0 + Mathf.RoundToInt(h * (0.45f + 0.3f * (float)rng.NextDouble()));
            int len = rng.Next(5, 9);
            for (int k = 1; k <= len; k++)
            {
                Set(x + side * (1 + k), by + k / 2, Mat.Wood, true);
                Set(x + side * (1 + k), by + k / 2 + 1, Mat.Wood, true);
            }
            Blob(x + side * (len + 2), by + len / 2 + 2, 5 + rng.Next(3), 4 + rng.Next(2));
        }
        // crown
        float rx0 = 9 + rng.Next(5), ry0 = 7 + rng.Next(4);
        Blob(x, y0 + h + 1, rx0, ry0);
        for (int k = 0; k < 3; k++)
            Blob(x + rng.Next(-8, 9), y0 + h + rng.Next(-3, 6), 5 + rng.Next(4), 4 + rng.Next(3));
    }
}
