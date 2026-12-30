using System;
using System.Collections.Generic;
using UnityEngine;

/// What is seen inside of a storage (part of MachineSystem): its goods as the loose cubes they are in the world, one for
/// every few pieces, any rest of a material a cube of its own, so that even a single log can be seen and taken. One
/// layout serves the picture, the hook and the card under the cursor.
public partial class MachineSystem
{
    const int ShelfW = (StorageW - 2) * N, ShelfH = (StorageH - 2) * N, ShelfCubes = ShelfW * ShelfH, Texels = 16;

    class Shelves
    {
        public readonly int[] cubes = new int[ShelfCubes];                 // materials, the bottom row first, from the left
        public readonly int[] count = new int[StorageItems.Length];        // cubes of each of them
        public Texture2D tex;
        public bool stale = true;
    }

    readonly Dictionary<Machine, Shelves> shelves = new Dictionary<Machine, Shelves>();
    readonly int[] want = new int[StorageItems.Length];

    /// How the goods lie there now. The cubes are laid out anew only when their numbers have changed.
    Shelves ShelvesOf(Machine m)
    {
        if (!shelves.TryGetValue(m, out var s)) shelves[m] = s = new Shelves();
        int per = m.Capacity / ShelfCubes, sum = 0;
        for (int i = 0; i < want.Length; i++) sum += want[i] = (m.stock[StorageItems[i]] + per - 1) / per;
        for (; sum > ShelfCubes; sum--)       // the rests make it more than there is room for: the largest heap gives way
        {
            int most = 0;
            for (int i = 1; i < want.Length; i++) if (want[i] > want[most]) most = i;
            want[most]--;
        }
        if (want.AsSpan().SequenceEqual(s.count)) return s;
        want.CopyTo(s.count, 0);
        s.stale = true;
        int at = 0;
        for (int i = 0; i < want.Length; i++) for (int k = 0; k < want[i]; k++) s.cubes[at++] = StorageItems[i];
        Array.Clear(s.cubes, at, ShelfCubes - at);
        return s;
    }

    /// The material of the cube drawn in a storage at a world point, 0: none there. Of a mixer: what is ready there.
    public int GoodsAt(Machine m, Vector2 world)
    {
        if (m?.forester != null) return HeapAt(m, world);
        if (m?.kind == MachineKind.Mixer) return MixedAt(m, world);
        if (m == null || m.kind != MachineKind.Storage) return 0;
        var q = BuildUI.CubeAt(world) - m.origin - new Vector2Int(N, N);
        return q.x < 0 || q.y < 0 || q.x >= ShelfW || q.y >= ShelfH ? 0 : ShelvesOf(m).cubes[q.y * ShelfW + q.x];
    }

    /// The hook takes up to n pieces, of a liquid particles, out of one storage or mixer.
    public int TakeOut(Machine m, int mat, int n)
    {
        if (m.forester != null) return TakeFromHeap(m, mat, n);
        if (m.kind == MachineKind.Mixer) return TakeMixed(m, mat, n);
        int take = Mathf.Min(n, m.Ready(mat));
        m.stock[mat] -= take;
        return take;
    }

    void DrawGoods(Machine m, Rect inside)
    {
        var s = ShelvesOf(m);
        if (s.stale) Paint(s);
        GUI.DrawTexture(inside, s.tex);
        if (shelves.Count <= List.Count) return;
        foreach (var gone in new List<Machine>(shelves.Keys))
            if (!List.Contains(gone)) { UnityEngine.Object.Destroy(shelves[gone].tex); shelves.Remove(gone); }
    }

    static Color32[] shelfPixels;

    void Paint(Shelves s)
    {
        const int W = ShelfW * Texels, H = ShelfH * Texels;
        if (s.tex == null) s.tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        shelfPixels ??= new Color32[W * H];
        for (int k = 0; k < ShelfCubes; k++)
        {
            int cx = k % ShelfW, cy = k / ShelfW, mat = s.cubes[k];
            float tone = 0.92f + 0.05f * ((k * 7 + cy * 5) % 4);
            for (int y = 0; y < Texels; y++)
            for (int x = 0; x < Texels; x++)
            {
                int at = (cy * Texels + y) * W + cx * Texels + x;
                if (mat == 0) { shelfPixels[at] = default; continue; }
                bool seam = x == 0 || y == 0, lit = y == Texels - 1;
                var c = BlockArt.Texel(sim.MatTable[mat], mat, cx * Texels + x, cy * Texels + y) * (seam ? 0.45f : lit ? 1.12f * tone : tone);
                c.a = 1f;
                shelfPixels[at] = c;
            }
        }
        s.tex.SetPixels32(shelfPixels);
        s.tex.Apply(true);
        s.stale = false;
    }
}
