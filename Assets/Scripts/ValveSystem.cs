using System.Collections.Generic;
using UnityEngine;

/// Valves (Logistics): a body of 4 x 2 built cubes across the middle of a 4 x 4 square that lets things through
/// one way only: liquids, steam, grains and loose cubes that enter it from the input side, moving along its
/// direction, come out right away on the other side (if there is room). From any other side it is a wall, and
/// as a wall it conducts heat like the material it is built from; air does not pass.
/// The filter valve lets through only the materials ticked in its settings (none at first).
/// It can be put over a belt or a wall and takes the place of those cubes. Lying across a belt it cuts it: the load is
/// pushed through. Standing up or down with its top level with a belt it stays a belt on top (`belt`): what it lets
/// through falls out below, the rest rides on.
/// The GPU side is in FluidSim.compute (ValveExit): every valve cube carries the valve's direction and id in its
/// flags, ValveMasks[id] holds the materials it lets through.
public partial class ValveSystem
{
    const int N = BuildCatalog.N, Cube = FluidSim.Cube;
    public const ulong All = ~1ul;   // every material (bit 0 = empty)

    public class Valve
    {
        public int id;
        public Vector2Int pos;           // bottom-left cube of its N x N square
        public int rot;                  // 0 down, 1 left, 2 up, 3 right (R turns clockwise)
        public int mat;
        public bool filter;
        public ulong mask;
        public bool shut;                // by a signal
        public readonly Body body = new Body();
        public Site site;                // being rebuilt from another material
        public ulong cells;              // build mask of its cubes in that square
        public int belt;                 // up or down, put into a level belt: its top still runs, -1 left, 1 right (0: no belt)
        public Vector2Int Dir => DirOf(rot);
        public Vector2 Center => new Vector2((pos.x + N * 0.5f) * Cube, (pos.y + N * 0.5f) * Cube);
        public bool Has(Vector2Int cube)
        {
            int x = cube.x - pos.x, y = cube.y - pos.y;
            return x >= 0 && y >= 0 && x < N && y < N && ((cells >> (y * N + x)) & 1ul) != 0;
        }
        public bool Passes(int m) => m < 64 && ((mask >> m) & 1ul) != 0;
        public bool PassesLiquid => System.Array.Exists(Liquids, Passes);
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
    int looked;                 // whose turn it is

    public ValveSystem(FluidSim sim) { this.sim = sim; }

    public int Flags(Valve v) =>
        BuildCatalog.FlagBuilt | BuildCatalog.FlagValve | (v.filter ? BuildCatalog.FlagFilter : 0) | ((v.rot & 3) << 5) | (v.id << 16);

    /// Build mask of the cubes that carry on the belt the valve was put into: its top row.
    public static ulong BeltCells(Valve v)
    {
        if (v.belt == 0) return 0ul;
        ulong top = 0;
        for (int y = N - 1; y >= 0 && top == 0; y--) top = v.cells & (((1ul << N) - 1) << (y * N));
        return top;
    }

    /// Puts the valve's cubes up.
    public void Build(Valve v)
    {
        v.body.Rest(3f);
        ulong belt = BeltCells(v);
        if (belt != 0) sim.BuildShape(v.pos.x, v.pos.y, N, belt, v.mat, Flags(v) | BuildCatalog.FlagConveyor | (v.belt < 0 ? BuildCatalog.FlagLeft : 0));
        sim.BuildShape(v.pos.x, v.pos.y, N, v.cells & ~belt, v.mat, Flags(v));
    }

    public Valve AtPos(Vector2Int pos) => List.Find(v => v.pos == pos);
    public Valve AtCube(Vector2Int cube) => List.Find(v => v.Has(cube));

    /// The valve whose cubes are under a world point.
    public Valve At(Vector2 world) => AtCube(BuildUI.CubeAt(world));

    /// A new valve (null when all ids are taken). The caller has its cubes built (Build).
    public Valve Add(Vector2Int pos, int rot, int mat, bool filter, ulong cells, int belt = 0)
    {
        int id = 1;
        while (id < FluidSim.MaxValves && List.Exists(v => v.id == id)) id++;
        if (id >= FluidSim.MaxValves) return null;
        var valve = new Valve { id = id, pos = pos, rot = rot & 3, mat = mat, filter = filter, mask = filter ? 0ul : All, cells = cells, belt = belt };
        valve.body.Rest(10f);       // until Build
        List.Add(valve);
        sim.SetValveMask(id, valve.mask);
        return valve;
    }

    public void SetMask(Valve v, ulong mask) { v.mask = mask; if (!v.shut) sim.SetValveMask(v.id, mask); }
    /// Closed by a signal (SignalSystem): lets nothing through, keeps its filter.
    public void Shut(Valve v, bool shut) { if (v.shut == shut) return; v.shut = shut; sim.SetValveMask(v.id, shut ? 0 : v.mask); }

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

    /// Valves burn and melt like machines (Bodies.cs). There may be hundreds: two of them are looked at in a frame.
    public void Update()
    {
        for (int k = 0; k < 2 && List.Count > 0; k++)
        {
            looked = (looked + 1) % List.Count;
            var v = List[looked];
            int cubes = 0;
            for (ulong c = v.cells; c != 0; c &= c - 1) cubes++;
            v.body.Look(sim, new RectInt(v.pos, new Vector2Int(N, N)), cubes, v.mat, () => List.Contains(v), melted =>
            {
                bool fire = v.body.burning > 0 && !melted;
                if (melted) sim.MeltDown(v.pos.x, v.pos.y, N, v.cells, v.body.mean); else sim.RemoveBuilt(v.pos.x, v.pos.y, N, v.cells);
                Remove(v);
                var r = Bounds(v);
                Alerts.Tell(melted || fire ? Alerts.Kind.Fire : Alerts.Kind.Wreck, Alerts.Level.Red, melted ? "Клапан расплавился" : fire ? "Клапан сгорел" : "Клапан разрушен", new Rect(r.x * Cube, r.y * Cube, r.width * Cube, r.height * Cube));
            }, v.cells);
        }
    }

    /// Puts back the cubes it has lost; `spill` takes what set or lies in their place.
    public void Mend(Valve v, System.Action<int[]> spill)
    {
        sim.ClearPlace(v.pos.x, v.pos.y, N, v.cells, spill, () => { if (List.Contains(v)) Build(v); });
        v.body.Rest(2f);
    }

    // ------------------------------------------------------------ drawing
    public Rect GuiRect(Valve v)
    {
        var r = Bounds(v);
        return Gfx.WorldRect(r.xMin * Cube, r.yMin * Cube, r.xMax * Cube, r.yMax * Cube);
    }

    /// Two cubes deep in front of the side where things come out, world cubes.
    public static RectInt Outlet(Valve v)
    {
        var r = Bounds(v);
        var d = v.Dir;
        return d.x != 0 ? new RectInt(d.x > 0 ? r.xMax : r.xMin - 2, r.yMin, 2, r.height)
            : new RectInt(r.xMin, d.y > 0 ? r.yMax : r.yMin - 2, r.width, 2);
    }

    /// The valve's body, world cubes.
    public static RectInt Bounds(Valve v)
    {
        int x0 = N, y0 = N, x1 = -1, y1 = -1;
        for (int i = 0; i < N * N; i++)
        {
            if (((v.cells >> i) & 1ul) == 0) continue;
            x0 = Mathf.Min(x0, i % N); x1 = Mathf.Max(x1, i % N);
            y0 = Mathf.Min(y0, i / N); y1 = Mathf.Max(y1, i / N);
        }
        return new RectInt(v.pos.x + x0, v.pos.y + y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    /// Frames the hovered and the selected valve.
    public void Draw(Valve hover)
    {
        foreach (var v in List)
            if (v == hover || v == Selected) Gfx.Frame(GuiRect(v), new Color(1f, 0.8f, 0.35f, 0.9f), 2f);
    }

    // materials a filter can let through, by group
    public static readonly int[] Loose = { Mat.Sand, Mat.LooseDirt, Mat.Gravel, Mat.BasaltGravel, Mat.SlateRubble, Mat.LimestoneRubble, Mat.QuartziteRubble, Mat.ObsidianRubble, Mat.CleanSand, Mat.GlassMix, Mat.PressedClay, Mat.RawBrick, Mat.Brick, Mat.Logs, Mat.Planks, Mat.Litter, Mat.CoalLump, Mat.Charcoal, Mat.Coke, Mat.Graphite, Mat.CopperOre, Mat.IronOre, Mat.GoldOre, Mat.Bauxite, Mat.UraniumOre, Mat.CleanOre, Mat.Uranium, Mat.SpentFuel, Mat.SteelScrap, Mat.IronIngot, Mat.CopperIngot, Mat.SteelIngot, Mat.GoldIngot, Mat.AluminiumIngot, Mat.GlassIngot, Mat.Plastic, Mat.Ash, Mat.Slag, Mat.Sapling };
    public static readonly int[] Liquids = { Mat.Water, Mat.Clay, Mat.WetConcrete, Mat.Oil, Mat.Petrol, Mat.Diesel, Mat.Mazut, Mat.LubeOil, Mat.Lava, Mat.MoltenCopper, Mat.MoltenMetal, Mat.MoltenSteel, Mat.MoltenGold, Mat.MoltenAluminium, Mat.MoltenBauxite, Mat.MoltenGlass };
    public static readonly int[] Gases = { Mat.Steam, Mat.OilGas, Mat.Ethylene };

    public static readonly int[] Filterable = Everything();

    static int[] Everything() { var l = new List<int>(Loose); l.AddRange(Liquids); l.AddRange(Gases); return l.ToArray(); }

    static ulong all;
    public static ulong Listed { get { if (all == 0) foreach (int m in Filterable) all |= 1ul << m; return all; } }

    /// Every filter has it: ticks all that burns among `from`, a second click takes it out again.
    public static void FuelButton(Rect b, ref ulong mask, ulong from)
    {
        ulong fuels = MaterialDB.Fuels & from;
        bool on = (mask & fuels) == fuels;
        var prev = GUI.backgroundColor;
        GUI.backgroundColor = on ? new Color(1f, 0.8f, 0.35f) : Color.white;
        if (GUI.Button(b, "Всё горючее")) mask = on ? mask & ~fuels : mask | fuels;
        GUI.backgroundColor = prev;
    }

    GUIStyle toggle;

    /// Settings of the selected valve next to it; returns false when closed.
    public void DrawPanel(GUIStyle title, GUIStyle small, Color[] matColors)
    {
        var v = Selected;
        if (v == null) { Panel = Rect.zero; return; }
        if (toggle == null) toggle = new GUIStyle(GUI.skin.button) { fontSize = 11, richText = true, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(18, 4, 2, 2) };
        float W = 420f, h = v.filter ? 184f + ListHeight(W) : 120f;
        if (h > Ui.H - 16f) { W = 720f; h = 184f + ListHeight(W); }            // a small screen: wider, not taller
        var anchor = Ui.ToUi(v.Center + new Vector2(0, N * Cube * 0.5f));
        var r = Ui.Clamp(new Rect(anchor.x - W * 0.5f, anchor.y - h - 10f, W, h));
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
            ulong mask = v.mask;
            FuelButton(new Rect(r.x + 10, y, 120, 20), ref mask, Listed);
            y += 26;
            y = Group("Сыпучие", Loose, ref mask, r, y, small, matColors);
            y = Group("Жидкие", Liquids, ref mask, r, y, small, matColors);
            y = Group("Газообразные", Gases, ref mask, r, y, small, matColors);
            if (mask != v.mask) SetMask(v, mask);
        }
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }

    static int Columns(float width) => width > 950f ? 7 : width > 850f ? 6 : width > 650f ? 5 : width > 500f ? 4 : 3;
    /// Of the buttons of all three groups in a panel so wide.
    static float ListHeight(float width)
    {
        int cols = Columns(width);
        return 24f * ((Loose.Length + cols - 1) / cols + (Liquids.Length + cols - 1) / cols + (Gases.Length + cols - 1) / cols);
    }

    public float Group(string name, int[] mats, ref ulong mask, Rect r, float y, GUIStyle small, Color[] matColors)
    {
        if (toggle == null) toggle = new GUIStyle(GUI.skin.button) { fontSize = 11, richText = true, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(18, 4, 2, 2) };
        int cols = Columns(r.width);
        GUI.Label(new Rect(r.x + 10, y, 150, 20), $"<b>{name}</b>", small);
        ulong all = 0;
        foreach (int m in mats) all |= 1ul << m;
        if (GUI.Button(new Rect(r.xMax - 140, y, 62, 18), "Все")) mask |= all;
        if (GUI.Button(new Rect(r.xMax - 74, y, 64, 18), "Ничего")) mask &= ~all;
        y += 22;
        float bw = (r.width - 20 - 4 * (cols - 1)) / cols;
        for (int k = 0; k < mats.Length; k++)
        {
            int m = mats[k];
            var b = new Rect(r.x + 10 + (k % cols) * (bw + 4), y + (k / cols) * 24f, bw, 22);
            bool on = ((mask >> m) & 1ul) != 0;
            var prev = GUI.backgroundColor;
            GUI.backgroundColor = on ? new Color(1f, 0.8f, 0.35f) : new Color(0.55f, 0.55f, 0.58f);
            if (GUI.Button(b, on ? $"<b>{MaterialDB.Names[m]}</b>" : $"<color=#ccc>{MaterialDB.Names[m]}</color>", toggle)) mask ^= 1ul << m;
            GUI.backgroundColor = prev;
            var c = matColors[m];
            var sw = new Rect(b.x + 5, b.y + 6, 10, 10);
            Gfx.Fill(sw, new Color(c.r, c.g, c.b, 1f));
            Gfx.Frame(sw, new Color(0, 0, 0, 0.6f));
        }
        return y + ((mats.Length + cols - 1) / cols) * 24f + 6f;
    }
}
