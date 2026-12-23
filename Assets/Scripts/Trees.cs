using System.Collections.Generic;
using UnityEngine;

/// How a planted tree grows: a sapling and Stages stages, one every StageSeconds. A tree is ordinary natural cubes of
/// wood and leaves (it can be chopped and burnt like any other); every stage is a shape worked out from the seed.
public static class TreeGrowth
{
    public const int Stages = 4;
    /// Free cubes a grown tree needs over the ground, and how far its crown may reach from the trunk.
    public const int Height = 18, Reach = 6;
    public static float StageSeconds = 30f;

    /// Trunk height and half the size of the crown, cubes: the sapling, then each stage.
    static readonly (int trunk, float rx, float ry)[] Sizes = { (1, 1.5f, 1.2f), (3, 1.9f, 1.7f), (6, 2.7f, 2.3f), (9, 3.6f, 2.8f), (12, 4.5f, 3.2f) };

    /// Cubes of a tree relative to the root cube, the first one over the ground: material by place.
    public static Dictionary<Vector2Int, int> Shape(int stage, int seed)
    {
        var s = new Dictionary<Vector2Int, int>();
        var (trunk, rx, ry) = Sizes[stage];
        int w = stage >= 3 ? 2 : 1;
        for (int y = 0; y < trunk; y++)
        for (int x = 0; x < w; x++) s[new Vector2Int(x, y)] = Mat.Wood;
        if (stage >= 3)      // a wide trunk may stand on a step of the ground: roots fill it up
            for (int y = -2; y < 0; y++) s[new Vector2Int(1, y)] = Mat.Wood;

        void Crown(float cx, float cy, float ax, float ay)
        {
            for (int y = Mathf.FloorToInt(cy - ay); y <= cy + ay; y++)
            for (int x = Mathf.FloorToInt(cx - ax); x <= cx + ax; x++)
            {
                float u = (x + 0.5f - cx) / ax, v = (y + 0.5f - cy) / ay;
                float rough = 1.05f - 0.35f * Mathf.PerlinNoise(x * 0.6f + (seed & 1023) * 1.7f + 50f, y * 0.6f + 50f);
                var q = new Vector2Int(x, y);
                if (y >= 0 && y < Height && u * u + v * v < rough && !s.ContainsKey(q)) s[q] = Mat.Leaves;
            }
        }
        if (stage >= 3)
        {
            int side = (seed & 1) == 0 ? 1 : -1, by = trunk - 6, x0 = side > 0 ? w : -1;
            for (int k = 0; k < stage - 1; k++) s[new Vector2Int(x0 + side * k, by + k / 2)] = Mat.Wood;
            Crown(x0 + side * (stage - 1) + 0.5f, by + 2f, 1.8f, 1.6f);
        }
        Crown(w * 0.5f, trunk + ry * 0.45f, rx, ry);
        return s;
    }
}
