using System.Collections.Generic;
using UnityEngine;

/// Where a load let go at a point can get to without going through anything solid: the free cubes nearest to it along the
/// way through free space, not as the crow flies. In the open that is a disc, between two belts a strip along them;
/// what is behind a wall is never reached.
public static class Reach
{
    public const int W = 129, H = 61;                  // the block looked at, W * H <= FluidSim.BlockCubes
    const int Side = 10, Corner = 14;                  // cost of a step
    const int Through = 2;                             // steps through loose cubes and liquids cost more: air first
    const int Start = 3;                               // a cursor on something solid: the nearest free cube this close, cubes

    static readonly int[] cost = new int[W * H];
    static readonly List<int>[] buckets = NewBuckets();
    const int Ring = Corner * Through + 1;             // a queue by cost: no step is dearer than that

    static List<int>[] NewBuckets()
    {
        var b = new List<int>[Ring];
        for (int i = 0; i < Ring; i++) b[i] = new List<int>();
        return b;
    }

    /// The block of cubes around a point, inside the world.
    public static RectInt Block(Vector2 world)
    {
        var q = BuildUI.CubeAt(world);
        return new RectInt(Mathf.Clamp(q.x - W / 2, 0, FluidSim.CubesW - W), Mathf.Clamp(q.y - H / 2, 0, FluidSim.CubesH - H), W, H);
    }

    /// Up to `count` cubes of the block to fill, as bits in `mask`; returns how many were found.
    public static int Find(RectInt block, uint[] mats, uint[] flags, Vector2 world, int count, uint[] mask)
    {
        System.Array.Clear(mask, 0, mask.Length);
        for (int i = 0; i < cost.Length; i++) cost[i] = int.MaxValue;
        foreach (var b in buckets) b.Clear();
        bool Solid(int i) => mats[i] != 0 && !MaterialDB.IsPowder((int)mats[i]);
        bool Wet(int i) => (flags[i] & FluidSim.BlockWet) != 0;

        // the cube under the cursor, or the free one nearest to the very point
        var p = world / FluidSim.Cube - (Vector2)block.min;
        int from = -1, px = Mathf.FloorToInt(p.x), py = Mathf.FloorToInt(p.y);
        float best = Start;
        for (int y = Mathf.Max(0, py - Start); y <= Mathf.Min(H - 1, py + Start); y++)
        for (int x = Mathf.Max(0, px - Start); x <= Mathf.Min(W - 1, px + Start); x++)
        {
            if (Solid(y * W + x)) continue;
            float d = x == px && y == py ? 0f : Vector2.Distance(p, new Vector2(x + 0.5f, y + 0.5f));
            if (d < best) { best = d; from = y * W + x; }
        }
        if (from < 0) return 0;

        int found = 0, waiting = 1;
        cost[from] = 0;
        buckets[0].Add(from);
        int far = (count + 8) * Side;                  // even a passage one cube high is full by then
        for (int c = 0; waiting > 0 && found < count && c <= far; c++)
        {
            var now = buckets[c % Ring];
            for (int k = 0; k < now.Count && found < count; k++)
            {
                int i = now[k];
                waiting--;
                if (cost[i] != c) continue;            // a cheaper way was found since
                if (mats[i] == 0 && !Wet(i)) { mask[i >> 5] |= 1u << (i & 31); found++; }
                int x = i % W, y = i / W, step = mats[i] != 0 || Wet(i) ? Through : 1;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy, n = ny * W + nx;
                    if ((dx == 0 && dy == 0) || nx < 0 || ny < 0 || nx >= W || ny >= H || Solid(n)) continue;
                    bool corner = dx != 0 && dy != 0;
                    if (corner && (Solid(y * W + nx) || Solid(ny * W + x))) continue;      // not past the corner of a wall
                    int to = c + (corner ? Corner : Side) * step;
                    if (to >= cost[n]) continue;
                    cost[n] = to;
                    buckets[to % Ring].Add(n);
                    waiting++;
                }
            }
            now.Clear();
        }
        return found;
    }
}
