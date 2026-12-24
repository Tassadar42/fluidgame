using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

/// The generated world, one entry per cube: hills with lakes in their lowest places, dirt over stone over basalt, caves,
/// and ore veins by depth (WorldConfig). The same seed and settings give the same world.
public class WorldGen
{
    const int W = FluidSim.CubesW, H = FluidSim.CubesH, Cube = FluidSim.Cube;

    public class Vein { public int mat, size, depth; public bool rich; public Vector2Int at; }   // depth: of its highest cube
    public class Lake { public int x0, x1, bed, level; }     // cubes: columns x0..x1, water from the bed up to (not including) level

    public readonly uint[] mats, flags;
    public readonly int[] surface;     // units, per unit column
    public readonly int[] top = new int[W];                      // cubes: the lowest open cube of a column
    public readonly List<Vein> Veins = new List<Vein>();
    public readonly List<Lake> LakeList = new List<Lake>();
    /// Rock with a liquid in it: the list of its cubes never changes, what is left of the liquid the Deposits know.
    public class Deposit { public int mat, liquid, depth; public int[] cubes; public float perCube, refill; public Vector2Int at; }    // cubes: sorted indices in the world
    public readonly List<Deposit> DepositList = new List<Deposit>();

    readonly WorldConfig cfg = WorldConfig.Current;
    readonly System.Random rng;

    // the noise repeats every 256: the shift keeps coordinates positive (it is mirrored around 0)
    static float N(float x, float y) => Mathf.PerlinNoise(x + 256f, y + 256f);
    // terrain noise counts from where the left edge of the first, narrower world was, so its hills stay around the engine
    const int NoiseShift = (FluidSim.GridW - 2560) / 2;

    /// Terrain from a saved game.
    public WorldGen(uint[] mats, uint[] flags, int[] surface)
    {
        this.mats = mats; this.flags = flags; this.surface = surface;
        Tops();
    }

    void Tops() { for (int x = 0; x < W; x++) top[x] = Mathf.Clamp((surface[x * 2] + surface[x * 2 + 1] + 2) / 4, 1, H - 1); }

    /// `homeTrees`: a few at the edges of the flat ground too, for a world without the engine on it.
    public WorldGen(bool homeTrees = false)
    {
        mats = new uint[W * H]; flags = new uint[W * H];
        surface = new int[FluidSim.GridW];
        rng = new System.Random(cfg.seed);
        Hills();
        for (int k = 0; k < cfg.lakes.count; k++) Dig(k);
        Tops();
        Parallel.For(0, W, Column);
        foreach (var l in LakeList) Bed(l);
        foreach (var o in cfg.ores) Place(o);
        for (int x = 15; x < W - 15; x += rng.Next(13, 36))      // trees on the hills, not in the engine area nor in water
        {
            int sx = x * Cube - ScenePresets.Origin.x;
            if (sx > -50 && sx < ScenePresets.SceneW + 40) continue;
            if (LakeList.Exists(l => x > l.x0 - 4 && x < l.x1 + 4)) continue;
            Tree(x);
        }
        if (homeTrees)                                          // last, so the rest of the world is the same
        {
            int mid = (ScenePresets.Origin.x + ScenePresets.SceneW / 2) / Cube;
            foreach (int x in new[] { mid - 122, mid - 101, mid - 84, mid - 66, mid + 68, mid + 89, mid + 104, mid + 125 }) Tree(x);
        }
        foreach (var d in cfg.deposits) Fill(d);
    }

    // ------------------------------------------------------------ surface
    /// Flat around the engine, rolling hills further out.
    void Hills()
    {
        for (int i = 0; i < surface.Length; i++)
        {
            float x = i - NoiseShift, sx = i - ScenePresets.Origin.x;
            float outside = Mathf.Max(0f, Mathf.Max(-20f - sx, sx - (ScenePresets.SceneW + 20)));
            float blend = Mathf.SmoothStep(0f, 1f, outside / 160f);
            float hills = (N(x * 0.003f, 3.1f) - 0.5f) * 220f + (N(x * 0.012f, 7.7f) - 0.5f) * 50f + (N(x * 0.05f, 1.3f) - 0.5f) * 8f;
            surface[i] = ScenePresets.BaseSurface + Mathf.RoundToInt(hills * blend);
        }
    }

    /// Lake k of its count-th part of the world: a bowl in the lowest place, with the ground around sloping towards it, so
    /// what rain falls there runs into it.
    void Dig(int k)
    {
        const int Funnel = 300;                          // units on each side that are made to slope to the lake
        int count = cfg.lakes.count, W1 = FluidSim.GridW;
        int half = rng.Next(cfg.lakes.minWidth, cfg.lakes.maxWidth + 1) * Cube / 2, deep = rng.Next(cfg.lakes.minDepth, cfg.lakes.maxDepth + 1) * Cube;
        int from = Mathf.Max(half + 40, W1 / count * k + half), to = Mathf.Min(W1 - half - 40, W1 / count * (k + 1) - half);
        int keep = Funnel + half;                        // the flat ground of the engine stays as it is
        int best = -1;
        float low = float.MaxValue;
        for (int c = from; c < to; c += 8)
        {
            if (c > ScenePresets.Origin.x - keep && c < ScenePresets.Origin.x + ScenePresets.SceneW + keep) continue;
            float sum = 0; int n = 0;
            for (int x = c - half; x <= c + half; x += 8) { sum += surface[x]; n++; }
            if (sum / n < low) { low = sum / n; best = c; }
        }
        if (best < 0) return;
        int rim = int.MaxValue;
        for (int x = best - half; x <= best + half; x++) rim = Mathf.Min(rim, surface[x]);
        for (int x = Mathf.Max(0, best - half - Funnel); x <= Mathf.Min(W1 - 1, best + half + Funnel); x++)
        {
            float d = Mathf.Abs(x - best), o = d - half;
            float y = o <= 0 ? rim - deep * (1f - d * d / ((float)half * half)) : rim + o * 0.1f + o * o / 900f;
            surface[x] = o <= 0 ? Mathf.RoundToInt(y) : Mathf.Min(surface[x], Mathf.RoundToInt(y));
        }
        // it holds water up to the lower of the two banks
        int Bank(int dir)
        {
            int m = 0;
            for (int x = best; x >= 0 && x < W1 && Mathf.Abs(x - best) < half + 2 * Funnel; x += dir) m = Mathf.Max(m, surface[x]);
            return m;
        }
        int level = (Mathf.Min(rim, Mathf.Min(Bank(-1), Bank(1))) - 2) / Cube;
        int x0 = best / Cube, x1 = x0;
        while (x0 > 0 && surface[(x0 - 1) * Cube] < level * Cube) x0--;
        while (x1 < W - 1 && surface[(x1 + 1) * Cube] < level * Cube) x1++;
        LakeList.Add(new Lake { x0 = x0, x1 = x1, bed = (rim - deep) / Cube, level = level });
    }

    /// Sand on the bottom.
    void Bed(Lake l)
    {
        for (int x = l.x0; x <= l.x1; x++)
            for (int y = top[x] - 2; y < top[x]; y++) if (y >= 0) mats[y * W + x] = Mat.Sand;
    }

    // ------------------------------------------------------------ rock and caves
    void Column(int cx)
    {
        float x = cx * 2 + 0.5f - NoiseShift;
        float dirtDepth = 14f + N(x * 0.02f, 5.5f) * 16f;
        for (int cy = 0; cy < top[cx]; cy++)
        {
            float y = cy * 2 + 0.5f, d = top[cx] * 2 - y;         // units
            uint m;
            if (d < dirtDepth)
            {
                // topsoil: mostly dirt with a few rocks poking through
                m = d > 3 && N(x * 0.07f + 11f, y * 0.07f + 40f) > 0.72f ? (uint)Mat.Stone : (uint)Mat.Dirt;
            }
            else
            {
                // dirt thins out with depth: stone and dirt interleave, then stone with dirt pockets
                float dirtT = Mathf.Lerp(0.42f, 0.74f, Mathf.Clamp01((d - dirtDepth) / 60f));
                m = N(x * 0.035f + 200f, y * 0.035f + 200f) > dirtT ? (uint)Mat.Dirt : (uint)Mat.Stone;
                // basalt grows common with depth
                float basaltT = Mathf.Lerp(0.72f, 0.42f, Mathf.Clamp01((d - 150f) / 700f));
                if (d > 80 && N(x * 0.008f + 100f, y * 0.011f + 100f) > basaltT) m = Mat.Basalt;
                // caves: winding tunnels and a few caverns, never right under the surface
                if (d > 90)
                {
                    float tunnel = Mathf.Abs(N(x * 0.006f + 600f, y * 0.012f + 600f) - 0.5f);
                    float cavern = N(x * 0.012f + 700f, y * 0.016f + 700f);
                    if (tunnel < 0.03f || cavern > 0.78f) m = Mat.Empty;
                }
            }
            mats[cy * W + cx] = m;
        }
    }

    // ------------------------------------------------------------ ore veins
    /// Veins of one ore: evenly over the width of the world, their depth by chance (more of them near the upper limit).
    void Place(WorldConfig.Ore o)
    {
        long ground = 0;
        for (int x = 0; x < W; x++) ground += top[x];
        int count = Mathf.RoundToInt(o.perArea * ground / 10000f);
        int every = cfg.rich.every, firstRich = every > 0 ? rng.Next(every) : -1;
        for (int i = 0; i < count; i++)
        {
            bool rich = every > 0 && i % every == firstRich;
            int size = rng.Next(o.minSize, o.maxSize + 1);
            for (int tries = 0; tries < 30; tries++)
            {
                int x = Mathf.Clamp((int)((i + rng.NextDouble()) / count * W), 0, W - 1);
                int lowest = o.maxDepth > 0 ? Mathf.Min(o.maxDepth, top[x]) : top[x];
                int depth = o.minDepth + 4 + (int)((lowest - o.minDepth - 8) * Math.Pow(rng.NextDouble(), o.topBias));
                if (Grow(o, x, top[x] - depth, size, rich)) break;
            }
        }
    }

    /// Evenly over the width of the world, one somewhere in each of `count` equal parts.
    void Fill(WorldConfig.DepositKind o)
    {
        for (int i = 0; i < o.count; i++)
        {
            int size = rng.Next(o.minSize, o.maxSize + 1);
            for (int tries = 0; tries < 60; tries++)
            {
                int x = Mathf.Clamp((int)((i + 0.15 + 0.7 * rng.NextDouble()) / o.count * W), 0, W - 1);
                int lowest = Mathf.Min(o.maxDepth > 0 ? o.maxDepth : int.MaxValue, top[x]);
                int depth = o.minDepth + 4 + (int)((lowest - o.minDepth - 8) * Math.Pow(rng.NextDouble(), o.topBias));
                if (!Grow(o, x, top[x] - depth, size, false)) continue;
                DepositList.Add(new Deposit { mat = o.mat, liquid = o.fluid, depth = grownDepth, cubes = grown, perCube = o.perCube, refill = o.refill, at = new Vector2Int(x, top[x] - depth) });
                break;
            }
        }
    }
    int[] grown;            // cubes of the last vein, sorted
    int grownDepth;

    static bool Rock(uint m) => m == Mat.Stone || m == Mat.Dirt || m == Mat.Basalt;

    /// Grows one vein cube by cube from its middle, always the cheapest cube next to it (nearest to the middle, with noise
    /// for a ragged edge), so it is one piece of exactly `size` cubes. False if there is no room for all of it.
    bool Grow(WorldConfig.Ore o, int cx, int cy, int size, bool rich)
    {
        float stretch = Mathf.Sqrt(Mathf.Max(0.1f, o.flatness)), tilt = ((float)rng.NextDouble() - 0.5f) * 0.7f, salt = rng.Next(200);
        float cos = Mathf.Cos(tilt), sin = Mathf.Sin(tilt);
        bool OreAt(uint m) => Array.Exists(cfg.ores, r => r.mat == m) || Array.Exists(cfg.deposits, r => r.mat == m);
        var body = new List<Vector2Int>();
        var edge = new List<(float cost, Vector2Int q)>();
        var met = new HashSet<Vector2Int>();
        bool Ore(int x, int y) => x >= 0 && y >= 0 && x < W && y < H && OreAt(mats[y * W + x]);
        void Meet(Vector2Int q)
        {
            if (q.x < 0 || q.y < 1 || q.x >= W || q.y >= H || !met.Add(q)) return;
            int d = top[q.x] - q.y;
            if (d < o.minDepth || (o.maxDepth > 0 && d > o.maxDepth) || !Rock(mats[q.y * W + q.x])) return;
            if (Ore(q.x - 2, q.y) || Ore(q.x + 2, q.y) || Ore(q.x, q.y - 2) || Ore(q.x, q.y + 2)) return;    // veins do not merge
            float dx = q.x - cx, dy = q.y - cy, a = (dx * cos + dy * sin) / stretch, b = (dy * cos - dx * sin) * stretch;
            edge.Add(((a * a + b * b) * (0.5f + N(q.x * 0.23f + salt, q.y * 0.23f)), q));
        }
        Meet(new Vector2Int(cx, cy));
        while (body.Count < size)
        {
            if (edge.Count == 0) return false;
            int k = 0;
            for (int i = 1; i < edge.Count; i++) if (edge[i].cost < edge[k].cost) k = i;
            var q = edge[k].q;
            edge[k] = edge[edge.Count - 1];
            edge.RemoveAt(edge.Count - 1);
            body.Add(q);
            Meet(q + Vector2Int.left); Meet(q + Vector2Int.right); Meet(q + Vector2Int.up); Meet(q + Vector2Int.down);
        }
        int depth = int.MaxValue;
        foreach (var q in body)
        {
            mats[q.y * W + q.x] = (uint)o.mat;
            if (rich) flags[q.y * W + q.x] = FluidSim.FlagRich;
            depth = Mathf.Min(depth, top[q.x] - q.y);
        }
        if (o is WorldConfig.DepositKind)
        {
            grown = new int[body.Count];
            for (int i = 0; i < grown.Length; i++) grown[i] = body[i].y * W + body[i].x;
            Array.Sort(grown);
            grownDepth = depth;
        }
        else Veins.Add(new Vein { mat = o.mat, size = size, depth = depth, rich = rich, at = new Vector2Int(cx, cy) });
        return true;
    }

    /// One line per ore for the log.
    public string Summary()
    {
        var s = new System.Text.StringBuilder();
        foreach (var o in cfg.ores)
        {
            var v = Veins.FindAll(x => x.mat == o.mat);
            if (v.Count == 0) { s.Append($"{o.material}: none\n"); continue; }
            int lo = int.MaxValue, hi = 0, depth = int.MaxValue, near = 0;
            foreach (var x in v) { lo = Mathf.Min(lo, x.size); hi = Mathf.Max(hi, x.size); depth = Mathf.Min(depth, x.depth); if (x.depth < o.minDepth + 40) near++; }
            s.Append($"{o.material}: veins={v.Count} rich={v.FindAll(x => x.rich).Count} size={lo}..{hi} minDepth={depth} within40={near}\n");
        }
        foreach (var d in cfg.deposits)
        {
            var v = DepositList.FindAll(x => x.mat == d.mat);
            s.Append($"{d.material}: deposits={v.Count}");
            foreach (var x in v) s.Append($" {x.at.x}:{x.depth}m{x.cubes.Length}");
            s.Append("\n");
        }
        foreach (var l in LakeList) s.Append($"lake: x={l.x0}..{l.x1} depth={l.level - l.bed}\n");
        return s.ToString();
    }

    // ------------------------------------------------------------ trees
    void Tree(int x)
    {
        int lo = int.MaxValue, hi = int.MinValue;
        for (int dx = -1; dx <= 1; dx++) { lo = Mathf.Min(lo, top[x + dx]); hi = Mathf.Max(hi, top[x + dx]); }
        if (hi - lo > 2) return;              // too steep
        void Set(int cx, int cy, uint m, bool overwrite)
        {
            if (cx < 0 || cy < 0 || cx >= W || cy >= H) return;
            int i = cy * W + cx;
            if (overwrite || mats[i] == 0) mats[i] = m;
        }
        int h = rng.Next(13, 24);
        // trunk (2 wide, flared roots)
        for (int y = lo - 2; y < lo + h; y++)
            for (int dx = y < lo + 1 ? -1 : 0; dx <= (y < lo + 1 ? 2 : 1); dx++) Set(x + dx, y, Mat.Wood, y >= lo);

        void Blob(float cx, float cy, float rx, float ry)
        {
            for (int y = Mathf.FloorToInt(cy - ry - 1); y <= cy + ry + 1; y++)
            for (int xx = Mathf.FloorToInt(cx - rx - 1); xx <= cx + rx + 1; xx++)
            {
                float u = (xx - cx) / rx, v = (y - cy) / ry;
                if (u * u + v * v < 1f - 0.3f * N(xx * 0.5f + x * 2, y * 0.5f)) Set(xx, y, Mat.Leaves, false);
            }
        }
        // branches with small leaf clusters
        int branches = rng.Next(1, 3);
        for (int b = 0; b < branches; b++)
        {
            int side = (b % 2 == 0) == (rng.Next(2) == 0) ? 1 : -1;
            int by = lo + Mathf.RoundToInt(h * (0.45f + 0.3f * (float)rng.NextDouble())), len = rng.Next(3, 5);
            for (int k = 1; k <= len; k++) Set(x + (side > 0 ? 1 + k : -k), by + k / 2, Mat.Wood, true);
            Blob(x + 0.5f + side * (len + 1.5f), by + len / 2 + 1, 2.5f + rng.Next(2), 2f + rng.Next(2));
        }
        // crown
        Blob(x + 0.5f, lo + h, 4.5f + rng.Next(3), 3.5f + rng.Next(3));
        for (int k = 0; k < 3; k++)
            Blob(x + rng.Next(-4, 5), lo + h + rng.Next(-1, 3), 2.5f + rng.Next(3), 2f + rng.Next(2));
    }
}
