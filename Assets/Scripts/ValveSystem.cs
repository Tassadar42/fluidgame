using System.Collections.Generic;
using UnityEngine;

/// Valves (Logistics): a body of 4 x 2 built cubes across the middle of a build tile that lets things through
/// one way only: liquids, steam, grains and loose cubes that enter it from the input side, moving along its
/// direction, come out right away on the other side (if there is room). From any other side it is a wall, and
/// as a wall it conducts heat like the material it is built from; air does not pass.
/// The filter valve lets through only the materials ticked in its settings (none at first).
/// The GPU side is in FluidSim.compute (ValveExit): every valve cube carries the valve's direction and id in its
/// flags, ValveMasks[id] holds the materials it lets through.
public class ValveSystem
{
    const int N = BuildCatalog.N, Cube = FluidSim.Cube;
    public const uint All = 0xFFFFFFFEu;   // every material (bit 0 = empty)

    public class Valve
    {
        public int id;
        public Vector2Int tile;
        public int rot;                  // 0 down, 1 left, 2 up, 3 right (R turns clockwise)
        public int mat;
        public bool filter;
        public uint mask;
        public ulong cells;              // build mask of its cubes in the tile
        public Vector2Int Dir => DirOf(rot);
        public Vector2 Center => new Vector2((tile.x + 0.5f) * N * Cube, (tile.y + 0.5f) * N * Cube);
        public bool Passes(int m) => ((mask >> m) & 1u) != 0;
    }

    public static Vector2Int DirOf(int rot)
    {
        switch (rot & 3)
        {
            case 0: return new Vector2Int(0, -1);
            case 1: return new Vector2Int(-1, 0);
            case 2: return new Vector2Int(0, 1);
            default: return new Vector2Int(1, 0);
        }
    }

    public static string DirName(int rot) => (rot & 3) == 0 ? "вниз" : (rot & 3) == 1 ? "влево" : (rot & 3) == 2 ? "вверх" : "вправо";

    public readonly List<Valve> List = new List<Valve>();
    public Valve Selected;
    public Rect Panel;
    readonly FluidSim sim;
    float nextCheck;

    public ValveSystem(FluidSim sim) { this.sim = sim; }

    public int Flags(Valve v) =>
        BuildCatalog.FlagBuilt | BuildCatalog.FlagValve | (v.filter ? BuildCatalog.FlagFilter : 0) | ((v.rot & 3) << 5) | (v.id << 16);

    public Valve AtTile(Vector2Int tile) => List.Find(v => v.tile == tile);

    /// The valve whose cubes are under a world point.
    public Valve At(Vector2 world)
    {
        var tile = BuildUI.TileAt(world);
        var v = AtTile(tile);
        if (v == null) return null;
        int x = Mathf.FloorToInt(world.x / Cube) - tile.x * N, y = Mathf.FloorToInt(world.y / Cube) - tile.y * N;
        return x >= 0 && y >= 0 && x < N && y < N && ((v.cells >> (y * N + x)) & 1ul) != 0 ? v : null;
    }

    /// A new valve (null when all ids are taken). The caller builds its cubes with Flags(valve).
    public Valve Add(Vector2Int tile, int rot, int mat, bool filter, ulong cells)
    {
        int id = 1;
        while (id < FluidSim.MaxValves && List.Exists(v => v.id == id)) id++;
        if (id >= FluidSim.MaxValves) return null;
        var valve = new Valve { id = id, tile = tile, rot = rot & 3, mat = mat, filter = filter, mask = filter ? 0u : All, cells = cells };
        List.Add(valve);
        sim.SetValveMask(id, valve.mask);
        return valve;
    }

    public void SetMask(Valve v, uint mask) { v.mask = mask; sim.SetValveMask(v.id, mask); }

    public void Remove(Valve v)
    {
        List.Remove(v);
        sim.SetValveMask(v.id, 0);
        if (Selected == v) Selected = null;
    }

    public void Clear()
    {
        foreach (var v in List) sim.SetValveMask(v.id, 0);
        List.Clear();
        Selected = null;
    }

    /// Valves whose cubes are gone (burnt, melted, erased with a brush) are forgotten.
    public void Update()
    {
        if (Time.unscaledTime < nextCheck || List.Count == 0) return;
        nextCheck = Time.unscaledTime + 2f;
        foreach (var v in List.ToArray())
        {
            int bit = 0;
            while (bit < N * N && ((v.cells >> bit) & 1ul) == 0) bit++;
            var valve = v;
            sim.ReadFlags(v.tile.x * N + bit % N, v.tile.y * N + bit / N, f =>
            {
                bool ok = (f & BuildCatalog.FlagValve) != 0 && (int)(f >> 16 & 255u) == valve.id;
                if (!ok && List.Contains(valve)) Remove(valve);
            });
        }
    }

    // ------------------------------------------------------------ drawing
    public Rect GuiRect(Valve v)
    {
        int x0 = N, y0 = N, x1 = -1, y1 = -1;
        for (int i = 0; i < N * N; i++)
        {
            if (((v.cells >> i) & 1ul) == 0) continue;
            x0 = Mathf.Min(x0, i % N); x1 = Mathf.Max(x1, i % N);
            y0 = Mathf.Min(y0, i / N); y1 = Mathf.Max(y1, i / N);
        }
        int cx = v.tile.x * N, cy = v.tile.y * N;
        return Gfx.WorldRect((cx + x0) * Cube, (cy + y0) * Cube, (cx + x1 + 1) * Cube, (cy + y1 + 1) * Cube);
    }

    /// Frames the hovered and the selected valve.
    public void Draw(Valve hover)
    {
        foreach (var v in List)
            if (v == hover || v == Selected) Gfx.Frame(GuiRect(v), new Color(1f, 0.8f, 0.35f, 0.9f), 2f);
    }

    // materials a filter can let through, by group
    static readonly int[] Loose = { Mat.Sand, Mat.LooseDirt, Mat.Gravel, Mat.BasaltGravel, Mat.Logs, Mat.Litter, Mat.CoalLump, Mat.CopperOre, Mat.TinOre, Mat.Slag };
    static readonly int[] Liquids = { Mat.Water, Mat.Oil, Mat.Lava, Mat.MoltenCopper, Mat.MoltenTin, Mat.MoltenBronze, Mat.MoltenMetal };
    static readonly int[] Gases = { Mat.Steam };

    GUIStyle toggle;

    /// Settings of the selected valve next to it; returns false when closed.
    public void DrawPanel(GUIStyle title, GUIStyle small, Color[] matColors)
    {
        var v = Selected;
        if (v == null) { Panel = Rect.zero; return; }
        if (toggle == null) toggle = new GUIStyle(GUI.skin.button) { fontSize = 11, richText = true, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(18, 4, 2, 2) };
        const float W = 420f, Row = 24f;
        int rows = v.filter ? (Loose.Length + 2) / 3 + (Liquids.Length + 2) / 3 + (Gases.Length + 2) / 3 : 0;
        float h = v.filter ? 158f + rows * Row : 120f;
        var anchor = Gfx.ToGui(v.Center + new Vector2(0, N * Cube * 0.5f));
        var r = new Rect(anchor.x - W * 0.5f, anchor.y - h - 10f, W, h);
        r.x = Mathf.Clamp(r.x, 4, Screen.width - r.width - 4);
        r.y = Mathf.Clamp(r.y, 4, Screen.height - r.height - 4);
        Panel = r;
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.92f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.7f));
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>{(v.filter ? "Клапан с фильтром" : "Клапан")}</b> · {MaterialDB.Names[v.mat]}", title);
        float y = r.y + 30;
        if (!v.filter)
        {
            GUI.Label(new Rect(r.x + 10, y, r.width - 20, 50),
                $"Пропускает всё {DirName(v.rot)} (по стрелке): жидкости, пар, сыпучее. В обратную сторону и сбоку — стена.", small);
        }
        else
        {
            GUI.Label(new Rect(r.x + 10, y, r.width - 20, 34), $"Пропускает {DirName(v.rot)} (по стрелке) только отмеченное, остальное держит как стена.", small);
            y += 36;
            uint mask = v.mask;
            y = Group("Сыпучие", Loose, ref mask, r, y, small, matColors);
            y = Group("Жидкие", Liquids, ref mask, r, y, small, matColors);
            y = Group("Газообразные", Gases, ref mask, r, y, small, matColors);
            if (mask != v.mask) SetMask(v, mask);
        }
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }

    float Group(string name, int[] mats, ref uint mask, Rect r, float y, GUIStyle small, Color[] matColors)
    {
        GUI.Label(new Rect(r.x + 10, y, 150, 20), $"<b>{name}</b>", small);
        uint all = 0;
        foreach (int m in mats) all |= 1u << m;
        if (GUI.Button(new Rect(r.xMax - 140, y, 62, 18), "Все")) mask |= all;
        if (GUI.Button(new Rect(r.xMax - 74, y, 64, 18), "Ничего")) mask &= ~all;
        y += 22;
        float bw = (r.width - 20 - 8) / 3f;
        for (int k = 0; k < mats.Length; k++)
        {
            int m = mats[k];
            var b = new Rect(r.x + 10 + (k % 3) * (bw + 4), y + (k / 3) * 24f, bw, 22);
            bool on = ((mask >> m) & 1u) != 0;
            var prev = GUI.backgroundColor;
            GUI.backgroundColor = on ? new Color(1f, 0.8f, 0.35f) : new Color(0.55f, 0.55f, 0.58f);
            if (GUI.Button(b, on ? $"<b>{MaterialDB.Names[m]}</b>" : $"<color=#ccc>{MaterialDB.Names[m]}</color>", toggle)) mask ^= 1u << m;
            GUI.backgroundColor = prev;
            var c = matColors[m];
            var sw = new Rect(b.x + 5, b.y + 6, 10, 10);
            Gfx.Fill(sw, new Color(c.r, c.g, c.b, 1f));
            Gfx.Frame(sw, new Color(0, 0, 0, 0.6f));
        }
        return y + ((mats.Length + 2) / 3) * 24f + 6f;
    }
}
