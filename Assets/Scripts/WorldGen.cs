using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

/// The generated world, one entry per cube: hills with lakes in their lowest places, dirt over stone over the strata, caves,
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
    /// Springs, the bottom left cube of each (Springs.cs).
    public readonly List<Vector2Int> SpringList = new List<Vector2Int>();
    /// Rock with a liquid in it: the list of its cubes never changes, what is left of the liquid the Deposits know.
    public class Deposit { public int mat, liquid, depth; public int[] cubes; public float perCube, refill; public Vector2Int at; }    // cubes: sorted indices in the world
    public readonly List<Deposit> DepositList = new List<Deposit>();

    /// Pools of lava: columns x0..x1, lava from the bed up to (not including) level.
    public readonly List<Lake> LavaList = new List<Lake>();
    public readonly uint[] hot = new uint[W];            // per column: what the deep keeps hot (FluidSim.HotGround)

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
        for (int i = 0; i < mats.Length; i++)
            if (mats[i] == Mat.Spring && (i % W == 0 || mats[i - 1] != Mat.Spring) && mats[i - W] != Mat.Spring) SpringList.Add(new Vector2Int(i % W, i / W));
    }

    void Tops() { for (int x = 0; x < W; x++) top[x] = Mathf.Clamp((surface[x * 2] + surface[x * 2 + 1] + 2) / 4, 1, H - 1); }

    public readonly int Seed;                            // 0: unknown, a loaded world
    /// `homeTrees`: a few at the edges of the flat ground too, for a world without the engine on it.
    public WorldGen(bool homeTrees, int seed)
    {
        Seed = seed;
        mats = new uint[W * H]; flags = new uint[W * H];
        surface = new int[FluidSim.GridW];
        rng = new System.Random(seed);
        Hills();
        for (int k = 0; k < cfg.lakes.count; k++) Dig(k);
        foreach (var b in bowls) Level(b);
        Tops();
        for (int x = 0; x < surface.Length; x++) surface[x] = top[x / Cube] * Cube;     // exactly the edge of the cubes: grass is drawn by it
        rock[Mat.Stone] = rock[Mat.Dirt] = rock[Mat.Basalt] = true;
        foreach (var s in cfg.strata) rock[s.mat] = true;
        Parallel.For(0, W, Column);
        foreach (var l in LakeList) { Bed(l); Spout(l); }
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
        foreach (var p in cfg.pockets) Fill(p);
        for (int k = 0; k < cfg.lava.count; k++) Magma(k);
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

    const int Funnel = 300;                              // units on each side that are made to slope to a lake
    const int Apart = 120;                               // units between two lakes, at least
    class Bowl { public int x, half, deep, rim; }        // units
    readonly List<Bowl> bowls = new List<Bowl>();

    /// Lake k of its count-th part of the world without the flat ground of the start: a bowl in the lowest place, with the
    /// ground around sloping towards it, so what rain falls there runs into it.
    void Dig(int k)
    {
        int count = cfg.lakes.count, W1 = FluidSim.GridW;
        int half = rng.Next(cfg.lakes.minWidth, cfg.lakes.maxWidth + 1) * Cube / 2, deep = rng.Next(cfg.lakes.minDepth, cfg.lakes.maxDepth + 1) * Cube;
        if (k == count / 2) { DigHome(half, deep); return; }
        int most = Funnel + cfg.lakes.maxWidth * Cube / 2, gapFrom = ScenePresets.Origin.x - most, gap = ScenePresets.SceneW + 2 * most, room = (W1 - gap) / count;
        int Real(int x) => x <= gapFrom ? x : x + gap;
        int from = Mathf.Max(half + 40, Real(room * k) + half + Apart / 2), to = Mathf.Min(W1 - half - 40, Real(room * (k + 1)) - half - Apart / 2);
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
        bowls.Add(new Bowl { x = best, half = half, deep = deep, rim = rim });
    }

    /// The middle one of the lakes lies on the land the player starts with (Land), left or right of the flat ground: without
    /// water near by there is no steam. The hills around it are not chosen but shaped, so it always holds water.
    void DigHome(int half, int deep)
    {
        const int Gap = 30, Bank = 4;                    // units: from the flat ground and from the border at least, and what the banks stand over the water
        int flat0 = ScenePresets.Origin.x - 20, flat1 = ScenePresets.Origin.x + ScenePresets.SceneW + 20, from = Land.HomeFrom * Cube, to = Land.HomeTo * Cube;
        bool left = rng.Next(2) == 0;
        half = Mathf.Min(half, ((left ? flat0 - from : to - flat1) - 2 * Gap) / 2);
        int lo = (left ? from : flat1) + Gap + half, hi = (left ? flat0 : to) - Gap - half, mid = lo + rng.Next(Mathf.Max(1, hi - lo + 1));
        float Slope(float o) => o * 0.1f + o * o / 900f;
        int rim = ScenePresets.BaseSurface - Bank;
        for (int x = mid - half; x <= mid + half; x++) rim = Mathf.Min(rim, surface[x]);
        rim = Mathf.Max(rim, ScenePresets.BaseSurface - (int)Slope((left ? flat0 - mid : mid - flat1) - half));       // the flat ground is not cut
        for (int x = mid - half - Funnel; x <= mid + half + Funnel; x++)
        {
            float d = Mathf.Abs(x - mid), o = d - half;
            if (o <= 0) { surface[x] = Mathf.RoundToInt(rim - deep * (1f - d * d / ((float)half * half))); continue; }
            float shore = rim + Bank * Mathf.Min(1f, o / 20f), y = Mathf.Min(surface[x], shore + Slope(o));      // not a step: earth slides off a steep one
            surface[x] = Mathf.RoundToInt(Mathf.Max(y, Mathf.Lerp(shore, y, Mathf.SmoothStep(0f, 1f, (o - 40f) / (Funnel - 40f)))));
        }
        bowls.Add(new Bowl { x = mid, half = half, deep = deep, rim = rim });
    }

    /// Fills a bowl up to the lower of its two banks, once all of them are dug: a neighbour may have cut into one.
    void Level(Bowl b)
    {
        int Bank(int dir)
        {
            int m = 0;
            for (int x = b.x; x >= 0 && x < surface.Length && Mathf.Abs(x - b.x) < b.half + 2 * Funnel; x += dir)
            {
                if (bowls.Exists(o => o != b && Mathf.Abs(o.x - x) < o.half)) break;
                m = Mathf.Max(m, surface[x]);
            }
            return m;
        }
        int level = (Mathf.Min(b.rim, Mathf.Min(Bank(-1), Bank(1))) - 2) / Cube;
        int x0 = b.x / Cube, x1 = x0;
        while (x0 > 0 && surface[(x0 - 1) * Cube] < level * Cube) x0--;
        while (x1 < W - 1 && surface[(x1 + 1) * Cube] < level * Cube) x1++;
        LakeList.Add(new Lake { x0 = x0, x1 = x1, bed = (b.rim - b.deep) / Cube, level = level });
    }

    /// The spring: a boulder in the middle of the bed with the mouth on top of it. It stands on the ground under the sand:
    /// it has to hang on to that when the sand is dug away.
    void Spout(Lake l)
    {
        int x = (l.x0 + l.x1) / 4 * 2, y = 0;
        for (int dx = -3; dx <= 4; dx++) y = Mathf.Max(y, top[x + dx]);
        y = (y + 2) / 2 * 2;                             // even: the renderer draws it over 2 x 2 cubes
        if (y + 4 > l.level) return;
        for (int dx = -4; dx <= 5; dx++)
            for (int cy = top[x + dx] - SandAt(l, x + dx) - 1; cy < y + (dx < -2 || dx > 3 ? -1 : dx < 0 || dx > 1 ? 1 : 0); cy++) mats[cy * W + x + dx] = Mat.Stone;
        for (int k = 0; k < 4; k++) mats[(y + k / 2) * W + x + k % 2] = Mat.Spring;
        SpringList.Add(new Vector2Int(x, y));
    }

    const int Beach = 4;                                 // cubes of sand on each bank
    /// How thick the sand lies in a column of a lake: a lens, thin at the banks, with a wavy lower side.
    int SandAt(Lake l, int x)
    {
        float u = (x - (l.x0 + l.x1) * 0.5f) / ((l.x1 - l.x0) * 0.5f + 1f);
        return x < l.x0 || x > l.x1 ? 1 : 2 + Mathf.RoundToInt((cfg.lakes.sand - 2) * (1f - u * u) * (0.65f + 0.7f * N(x * 0.06f, 210f)));
    }

    /// Sand on the bottom and a little of it on the banks.
    void Bed(Lake l)
    {
        for (int x = Mathf.Max(0, l.x0 - Beach); x <= Mathf.Min(W - 1, l.x1 + Beach); x++)
            for (int y = Mathf.Max(0, top[x] - SandAt(l, x)); y < top[x]; y++) mats[y * W + x] = Mat.Sand;
    }

    // ------------------------------------------------------------ rock and caves
    /// How deep the top of stratum k lies in a column, units: long waves with a ragged edge.
    float StratumTop(int k, float x)
    {
        var s = cfg.strata[k];
        return (s.depth + s.wave * 2f * (N(x * 0.0045f + 30f, k * 17.3f + 60f) - 0.5f) + 5f * (N(x * 0.05f + 30f, k * 17.3f + 90f) - 0.5f)) * Cube;
    }

    /// The crust of a stratum: a cave goes through it only in the few places left open.
    bool Sealed(int k, float x)
    {
        // Mathf.PerlinNoise is above 0.65 on a tenth of a line, above 0.75 on a thirtieth
        float open = cfg.caves.gaps <= 0f ? 2f : 0.65f - Mathf.Log(cfg.caves.gaps / 0.1f) * 0.09f;
        return N(x * 0.011f + 40f, k * 23.7f + 120f) < open;
    }

    void Column(int cx)
    {
        float x = cx * 2 + 0.5f - NoiseShift;
        float dirtDepth = 14f + N(x * 0.02f, 5.5f) * 16f;
        var tops = new float[cfg.strata.Length];
        for (int k = 0; k < tops.Length; k++) tops[k] = Mathf.Max(StratumTop(k, x), k > 0 ? tops[k - 1] + 20f : dirtDepth);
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
                int k = tops.Length - 1;
                while (k >= 0 && d < tops[k]) k--;
                if (k >= 0) m = (uint)cfg.strata[k].mat;
                // caves: winding tunnels and a few caverns, never right under the surface
                if (d > 90 && !(k >= 0 && d < tops[k] + cfg.caves.crust * Cube && Sealed(k, x)))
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
        double every = cfg.rich.every, due = rng.NextDouble() * every;   // due: which vein is the next rich one
        bool never = Array.IndexOf(cfg.rich.exceptMats, o.mat) >= 0;
        for (int i = 0; i < count; i++)
        {
            bool rich = every > 0 && i >= Math.Floor(due);
            if (rich) due += every;
            rich &= !never;
            int size = rng.Next(o.minSize, o.maxSize + 1);
            if (rich) size = Mathf.Max(1, Mathf.RoundToInt(size * cfg.rich.size));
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
    void Fill(WorldConfig.Pocket o)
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
                if (o is WorldConfig.DepositKind d) DepositList.Add(new Deposit { mat = d.mat, liquid = d.fluid, depth = grownDepth, cubes = grown, perCube = d.perCube, refill = d.refill, at = new Vector2Int(x, top[x] - depth) });
                break;
            }
        }
    }
    const int Crust = 4;                                 // cubes of basalt around a pool
    /// Lava pool k: a hollow with a flat top of lava in it, only where there is nothing but rock.
    void Magma(int k)
    {
        var o = cfg.lava;
        for (int tries = 0; tries < 3000; tries++)
        {
            int half = rng.Next(o.minWidth, o.maxWidth + 1) / 2, tall = Mathf.RoundToInt(half * Mathf.Lerp(0.3f, 0.45f, (float)rng.NextDouble())), edge = half + Crust + 1;
            int cx = Mathf.Clamp((int)((k + 0.1 + 0.8 * rng.NextDouble()) / o.count * W), edge, W - 1 - edge), cy = top[cx] - rng.Next(o.minDepth, o.maxDepth + 1);
            if (cy < tall + Crust + 8 || !Free(cx - edge, cy - tall - Crust, cx + edge, cy + tall + Crust)) continue;
            float salt = rng.Next(200);
            int level = cy + tall / 4;
            var low = new int[2 * half + 1]; var high = new int[2 * half + 1];
            for (int i = 0; i <= 2 * half; i++)
            {
                float u = (i - half) / (half + 0.5f), h = tall * Mathf.Sqrt(1f - u * u);
                low[i] = cy - Mathf.RoundToInt(h * (0.7f + 0.3f * N(i * 0.11f + salt, 300f)));
                high[i] = Mathf.Max(low[i] + 1, cy + Mathf.RoundToInt(h * (0.5f + 0.5f * N(i * 0.13f + salt, 340f))));
            }
            for (int x = cx - edge; x <= cx + edge; x++)
            for (int y = cy - tall - Crust; y <= cy + tall + Crust; y++)
            {
                float far = float.MaxValue;              // to the hollow, squared
                for (int i = Mathf.Max(0, x - Crust - cx + half); i <= Mathf.Min(2 * half, x + Crust - cx + half); i++)
                {
                    int dx = cx - half + i - x, dy = y < low[i] ? low[i] - y : y >= high[i] ? y - high[i] + 1 : 0;
                    far = Mathf.Min(far, dx * dx + dy * dy);
                }
                if (far <= Crust * Crust) mats[y * W + x] = far == 0f ? 0u : (uint)Mat.Basalt;
            }
            for (int i = 0; i <= 2 * half; i++) hot[cx - half + i] = (uint)(low[i] - 1) | (uint)(high[i] + 1) << 16;
            LavaList.Add(new Lake { x0 = cx - half, x1 = cx + half, bed = cy - tall, level = level });
            return;
        }
        bool Free(int x0, int y0, int x1, int y1)
        {
            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++) if (y >= top[x] || !rock[mats[y * W + x]]) return false;
            return true;
        }
    }

    int[] grown;            // cubes of the last vein, sorted
    int grownDepth;

    /// What veins grow in.
    readonly bool[] rock = new bool[Mat.Count];
    bool Rock(uint m) => rock[m];

    /// Grows one vein cube by cube from its middle, always the cheapest cube next to it (nearest to the middle, with noise
    /// for a ragged edge), so it is one piece of exactly `size` cubes. False if there is no room for all of it.
    bool Grow(WorldConfig.Ore o, int cx, int cy, int size, bool rich)
    {
        float stretch = Mathf.Sqrt(Mathf.Max(0.1f, o.flatness)), tilt = ((float)rng.NextDouble() - 0.5f) * 0.7f, salt = rng.Next(200);
        float cos = Mathf.Cos(tilt), sin = Mathf.Sin(tilt);
        bool loose = MaterialDB.IsPowder(o.mat);         // it would run out into a cave next to it
        bool OreAt(uint m) => Array.Exists(cfg.ores, r => r.mat == m) || Array.Exists(cfg.deposits, r => r.mat == m) || (loose && m == o.mat);
        bool Open(int x, int y) => x >= 0 && y >= 0 && x < W && mats[y * W + x] == 0;
        var body = new List<Vector2Int>();
        var edge = new List<(float cost, Vector2Int q)>();
        var met = new HashSet<Vector2Int>();
        bool Ore(int x, int y) => x >= 0 && y >= 0 && x < W && y < H && OreAt(mats[y * W + x]);
        void Meet(Vector2Int q)
        {
            if (q.x < 0 || q.y < 1 || q.x >= W || q.y >= H || !met.Add(q)) return;
            int d = top[q.x] - q.y;
            if (d < o.minDepth || (o.maxDepth > 0 && d > o.maxDepth) || !Rock(mats[q.y * W + q.x])) return;
            if (loose && (Open(q.x - 1, q.y) || Open(q.x + 1, q.y) || Open(q.x, q.y - 1))) return;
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
        var s = new System.Text.StringBuilder($"seed={Seed}\n");
        foreach (var o in cfg.ores.Concat(cfg.pockets))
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
        for (int k = 0; k < cfg.strata.Length; k++)
        {
            int m = cfg.strata[k].mat, cubes = 0, lo = int.MaxValue, hi = 0, open = 0;
            foreach (uint c in mats) if (c == m) cubes++;
            for (int x = 0; x < W; x++)
            {
                int d = Mathf.RoundToInt(StratumTop(k, x * 2 + 0.5f - NoiseShift) / Cube), y = top[x] - d, hole = 0;
                lo = Mathf.Min(lo, d); hi = Mathf.Max(hi, d);
                for (int i = 2; i < cfg.caves.crust && y - i >= 0; i++) if (mats[(y - i) * W + x] == 0) hole++;
                if (hole > cfg.caves.crust / 2) open++;
            }
            s.Append($"{cfg.strata[k].material}: top={lo}..{hi} share={100f * cubes / mats.Length:0}% open={100f * open / W:0.0}%\n");
        }
        int water = 0;
        foreach (var l in LakeList)
        {
            int n = 0;
            for (int x = l.x0; x <= l.x1; x++) for (int y = Mathf.Max(l.bed, top[x]); y < l.level; y++) if (mats[y * W + x] == 0) n++;
            water += n;
            s.Append($"lake: x={l.x0}..{l.x1} depth={l.level - l.bed} cubes={n}\n");
        }
        s.Append($"water: cubes={water} springs={SpringList.Count}\n");
        foreach (var l in LavaList)
        {
            int n = 0;
            for (int x = l.x0; x <= l.x1; x++) for (int y = l.bed; y < l.level; y++) if (mats[y * W + x] == 0) n++;
            s.Append($"lava: x={l.x0}..{l.x1} depth={top[(l.x0 + l.x1) / 2] - l.level} cubes={n}\n");
        }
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
