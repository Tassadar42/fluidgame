using System;
using System.Collections.Generic;
using UnityEngine;

/// State of a knife switch: its lever, what its two cables are fixed to and the arcs that burn between the two.
public class Knife
{
    public enum Fault { None, NoCable, Lost, Short, Far }
    public bool on;
    public readonly Vector2Int?[] at = new Vector2Int?[2];      // cubes the cables are fixed to: +, -
    public readonly List<Arc> arcs = new List<Arc>();
    public Fault fault = Fault.NoCable;
    public int faulty;                   // the cable that is lost
    public float nextLook, pull;         // pull: where the lever is, 0 open .. 1 shut
    public float temp = 20f;             // the hottest its arcs touch
    public float spent;                  // tests: pieces its electrodes have used
}

public struct Arc { public Vector2Int a, b; public Machine rod; }      // from a cube that conducts to one that does

/// State of an electrode: how much of a piece it has used, and whether the storages had no next one.
public class Electrode { public float worn; public bool empty; }

/// Electric arcs. A knife switch is wired to a net and has two cables, + and -, that are fixed to any cubes that conduct
/// (metals and coal, MaterialDB.IsConductor): current goes through everything that touches them. Where the two pieces come as
/// near to one another as ArcReach cubes an arc strikes that heats what is in it and under it to ArcT. An electrode is a rod
/// of coke or graphite in a steel holder: every one that belongs to either piece has an arc of its own, from its nearest cube.
/// It wears off in the arc and takes the next piece from the storages by itself. An arc from an electrode also makes metal of
/// what it can (MatProps.arcTo): bauxite melts in any fire, but only this turns it into aluminium.
/// Losses and differences between metals are left out. Who is joined with whom is worked out here on the CPU from a block of
/// cubes that is read every second; ArcK does the heating.
public partial class MachineSystem
{
    public const int KnifeW = N, KnifeH = 2 * N, RodW = N, RodH = 4 * N, RodLong = 3 * N;     // cubes
    public const int ArcReach = 6, CableReach = 80;
    public const float ArcWatts = 160f, ArcHeat = 18000f, ArcT = 3000f, ArcLeast = 0.2f;       // for each arc; heat a second; below this share of its current it dies
    public const float ArcMelt = 0.02f, ArcRadius = 7f;                                      // aluminium: chance a second of each particle this near (cubes) to an arc
    const float LookEvery = 1f;
    const int LookMargin = 40;

    /// Seconds of an arc that a piece of the rod's stuff lasts.
    public static float RodLasts(int mat) => mat == Mat.GraphiteRod ? 60f : 20f;

    static bool RodBody(int x, int y) => y >= RodLong || x == 1 || x == 2;

    readonly List<FluidSim.ArcGpu> arcs = new List<FluidSim.ArcGpu>();
    readonly List<Machine> arcsOf = new List<Machine>();
    float arcsAsked = -9f;
    public int ArcsLit { get; private set; }

    public static float KnifeWants(Machine m) => m.knife.on && !m.Off ? ArcWatts * m.knife.arcs.Count : 0f;
    static bool Lit(Machine m) => m.knife.on && !m.Off && m.site == null && m.knife.arcs.Count > 0 && m.Power >= ArcLeast;

    void RunArcs(float dt)
    {
        arcs.Clear();
        arcsOf.Clear();
        foreach (var m in List)
        {
            var s = m.knife;
            if (s == null) continue;
            s.pull = Mathf.MoveTowards(s.pull, s.on && !m.Off ? 1f : 0f, dt * 5f);
            if (GameClock.Now >= s.nextLook && m.site == null) FindArcs(m);
            if (!Lit(m)) { s.temp = Mathf.MoveTowards(s.temp, 20f, dt * 300f); continue; }
            for (int i = 0; i < s.arcs.Count; i++)
            {
                var a = s.arcs[i];
                if (a.rod != null && !Feed(m, a.rod, dt)) continue;
                if (arcs.Count >= FluidSim.MaxArcs) break;
                arcs.Add(new FluidSim.ArcGpu { ax = a.a.x, ay = a.a.y, bx = a.b.x, by = a.b.y, heat = ArcHeat * m.Power * dt, limit = ArcT, melt = a.rod != null ? ArcMelt * m.Power : 0f, radius = ArcRadius * Cube });
                arcsOf.Add(m);
            }
        }
        ArcsLit = arcs.Count;
        bool ask = arcs.Count > 0 && GameClock.Now >= arcsAsked;
        if (ask) arcsAsked = GameClock.Now + 0.4f;
        var of = ask ? arcsOf.ToArray() : null;
        int was = gen;
        sim.RunArcs(arcs, !ask ? null : (Action<float[]>)(r =>
        {
            if (r == null || was != gen) return;
            foreach (var m in of) m.knife.temp = 0f;
            for (int i = 0; i < of.Length; i++) of[i].knife.temp = Mathf.Max(of[i].knife.temp, r[i]);
        }));
    }

    /// The arc eats the rod. False: it is used up and there is nothing to go on with.
    bool Feed(Machine knife, Machine rod, float dt)
    {
        var e = WearOf(rod);
        int stuff = StuffOf(rod), item = MaterialDB.ItemOf[stuff];
        if (e.empty)
        {
            if (Free() || TakeFromStorages(item, 1) > 0) e.empty = false;
            if (e.empty)
            {
                rod.lacks = $"Электрод сгорел: на складах нет {(stuff == Mat.GraphiteRod ? "графита" : "нефтяного кокса")}";
                return false;
            }
        }
        float used = dt * knife.Power / RodLasts(stuff);
        e.worn += used;
        knife.knife.spent += used;
        if (e.worn < 1f) return true;
        if (Free() || TakeFromStorages(item, 1) > 0) e.worn -= 1f;
        // the last pieces of a storage are on their way to its outlets every other moment: not to be had right now
        else if (e.worn > 1.3f || InStorages(item) == 0) { e.empty = true; e.worn = 0f; }
        return true;
    }

    // ------------------------------------------------------------ what is joined with what
    static readonly List<Vector2Int> near = Nearest();
    static List<Vector2Int> Nearest()
    {
        var l = new List<Vector2Int>();
        const int R = ArcReach + 1;                  // so many cubes from middle to middle leave ArcReach between them
        for (int y = -R; y <= R; y++) for (int x = -R; x <= R; x++) if ((x != 0 || y != 0) && x * x + y * y <= R * R) l.Add(new Vector2Int(x, y));
        l.Sort((a, b) => a.sqrMagnitude != b.sqrMagnitude ? a.sqrMagnitude.CompareTo(b.sqrMagnitude) : a.y.CompareTo(b.y));     // of two as near, down
        return l;
    }

    void FindArcs(Machine m)
    {
        var s = m.knife;
        s.nextLook = GameClock.Now + (s.on ? LookEvery : 3f * LookEvery) + 0.01f * (m.origin.x & 7);
        if (s.at[0] == null || s.at[1] == null) { s.fault = Knife.Fault.NoCable; s.arcs.Clear(); return; }
        Vector2Int p = s.at[0].Value, q = s.at[1].Value;
        int margin = LookMargin;
        RectInt r;
        do
        {
            var lo = Vector2Int.Max(Vector2Int.Min(p, q) - Vector2Int.one * margin, Vector2Int.zero);
            var hi = Vector2Int.Min(Vector2Int.Max(p, q) + Vector2Int.one * (margin + 1), new Vector2Int(FluidSim.CubesW, FluidSim.CubesH));
            r = new RectInt(lo, hi - lo);
            margin -= 4;
        }
        while (margin > 0 && r.width * r.height > FluidSim.ReadCubesMax);
        int was = gen;
        sim.ReadBlock(r.x, r.y, r.width, r.height, (mats, flags) =>
        {
            if (was == gen && s.at[0] == p && s.at[1] == q) Strike(s, r, mats, flags, p, q);
        });
    }

    /// 1 and 2: the cubes joined to + and to -.
    void Strike(Knife s, RectInt r, uint[] mats, uint[] flags, Vector2Int p, Vector2Int q)
    {
        int w = r.width, h = r.height;
        var rods = List.FindAll(m => m.electrode != null && m.site == null && r.Contains(m.origin) && r.Contains(m.Rect.max - Vector2Int.one));
        var side = new byte[w * h];
        int At(Vector2Int c) => (c.y - r.y) * w + c.x - r.x;
        // bodies of machines are insulated, but for the electrodes
        var rod = new bool[w * h];
        foreach (var m in rods) foreach (var c in m.Rect.allPositionsWithin) rod[At(c)] = true;
        var drives = List.FindAll(m => m.drive != null && m.site == null);
        foreach (var m in drives) foreach (var part in new[] { m.Rect, ShaftOf(m) }) foreach (var c in part.allPositionsWithin) if (r.Contains(c)) rod[At(c)] = true;
        bool Leads(int i) => MaterialDB.IsConductor((int)mats[i]) && ((flags[i] & (uint)BuildCatalog.FlagHousing) == 0u || rod[i]);

        var next = new Stack<int>();
        void Flood(int from, byte mark)
        {
            side[from] = mark;
            next.Push(from);
            while (next.Count > 0)
            {
                int i = next.Pop(), x = i % w, y = i / w;
                void Go(int j) { if (side[j] == 0 && Leads(j)) { side[j] = mark; next.Push(j); } }
                if (x > 0) Go(i - 1);
                if (x < w - 1) Go(i + 1);
                if (y > 0) Go(i - w);
                if (y < h - 1) Go(i + w);
            }
        }
        s.arcs.Clear();
        for (int k = 0; k < 2; k++) if (!Leads(At(k == 0 ? p : q))) { s.fault = Knife.Fault.Lost; s.faulty = k; return; }
        Flood(At(p), 1);
        if (side[At(q)] == 1) { s.fault = Knife.Fault.Short; return; }
        Flood(At(q), 2);

        // the nearest cube of the other piece that nothing built stands before; loose stuff the arc burns through
        bool Clear(Vector2Int a, Vector2Int b)
        {
            int n = Mathf.Max(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y));
            for (int k = 1; k < n; k++)
            {
                int m = (int)mats[At(new Vector2Int(Mathf.RoundToInt(Mathf.Lerp(a.x, b.x, k / (float)n)), Mathf.RoundToInt(Mathf.Lerp(a.y, b.y, k / (float)n))))];
                if (m != 0 && !MaterialDB.IsPowder(m) && sim.MatTable[m].arcTo == 0 && sim.MatTable[Mathf.Max(0, sim.MatTable[m].hotTo)].arcTo == 0) return false;     // not the crust of its own melt
            }
            return true;
        }
        bool Best(Vector2Int a, byte other, ref int least, ref Arc best)
        {
            bool found = false;
            foreach (var d in near)
            {
                if (d.sqrMagnitude >= least) break;
                var b = a + d;
                if (!r.Contains(b) || side[At(b)] != other || !Clear(a, b)) continue;
                least = d.sqrMagnitude; best.a = a; best.b = b; found = true;
                break;
            }
            return found;
        }
        void FromRod(Machine m, List<Vector2Int> cubes)
        {
            byte own = side[At(cubes[0])];
            if (own == 0) return;
            int least = int.MaxValue;
            var arc = new Arc { rod = m };
            bool any = false;
            foreach (var c in cubes) any |= Best(c, (byte)(3 - own), ref least, ref arc);
            if (any && !s.arcs.Exists(o => o.rod != null && cubes.Contains(o.b) && (o.rod.Rect.Contains(arc.b) || Carries(o.rod, arc.b)))) s.arcs.Add(arc);       // two rods share one
        }
        foreach (var m in rods)
        {
            var cubes = new List<Vector2Int>();
            for (int y = 0; y < RodLong; y++) for (int x = 1; x <= 2; x++) cubes.Add(m.origin + new Vector2Int(x, y));
            FromRod(m, cubes);
        }
        // coke or graphite carried by a drive is an electrode as well
        foreach (var m in drives)
        {
            var cubes = new List<Vector2Int>();
            for (int k = 0; k < DriveLanes; k++) foreach (var c in LoadOf(m, k).allPositionsWithin) if (r.Contains(c) && IsRod((int)mats[At(c)])) cubes.Add(c);
            m.drive.carbon = cubes.Count > 0 ? (int)mats[At(cubes[0])] : 0;
            if (cubes.Count > 0) FromRod(m, cubes);
        }
        if (s.arcs.Count == 0)
        {
            int least = int.MaxValue;
            var arc = new Arc();
            for (int i = 0; i < side.Length; i++)
            {
                if (side[i] != 1) continue;
                int x = i % w, y = i / w;
                if (x > 0 && x < w - 1 && y > 0 && y < h - 1 && side[i - 1] == 1 && side[i + 1] == 1 && side[i - w] == 1 && side[i + w] == 1) continue;     // inside
                Best(new Vector2Int(r.x + x, r.y + y), 2, ref least, ref arc);
            }
            if (least < int.MaxValue) s.arcs.Add(arc);
        }
        s.fault = s.arcs.Count > 0 ? Knife.Fault.None : Knife.Fault.Far;
    }

    // ------------------------------------------------------------ cables
    int aimCable;
    public string AimNote { get; private set; }        // why the last click took no hold

    public static Vector2 Terminal(Machine m, int k) => new Vector2(m.origin.x * Cube + (k == 0 ? 2f : 6f), m.origin.y * Cube + 0.8f);

    /// Fixes a cable to the cube that conducts nearest to the click.
    void Fasten(Machine m, int cable, Vector2 world)
    {
        const int R = 3, D = 2 * R + 1;
        var c = BuildUI.CubeAt(world);
        var lo = new Vector2Int(Mathf.Clamp(c.x - R, 0, FluidSim.CubesW - D), Mathf.Clamp(c.y - R, 0, FluidSim.CubesH - D));
        if (Vector2.Distance(world, Terminal(m, cable)) > CableReach * Cube) { AimNote = $"Слишком далеко: кабель достаёт на {CableReach} кубов"; return; }
        int was = gen;
        sim.ReadBlock(lo.x, lo.y, D, D, (mats, flags) =>
        {
            if (was != gen || Aiming != m) return;
            Vector2Int? best = null;
            float least = float.MaxValue;
            for (int i = 0; i < D * D; i++)
            {
                var q = lo + new Vector2Int(i % D, i / D);
                if (!MaterialDB.IsConductor((int)mats[i]) || ((flags[i] & (uint)BuildCatalog.FlagHousing) != 0u && !List.Exists(o => (o.electrode != null && o.Rect.Contains(q)) || (o.drive != null && (o.Rect.Contains(q) || ShaftOf(o).Contains(q)))))) continue;
                float d = Vector2.Distance((Vector2)q + Vector2.one * 0.5f, world / Cube);
                if (d < least) { least = d; best = q; }
            }
            if (best == null) { AimNote = "Здесь нечему проводить ток: нужен металл, кокс или графит"; return; }
            // what a drive carries goes away from under the cable: it is fixed to the case
            var drive = List.Find(o => Carries(o, best.Value));
            if (drive != null) best = drive.origin + Vector2Int.one;
            m.knife.at[cable] = best;
            m.knife.nextLook = 0f;
            AimNote = null;
            if (cable == 0 && m.knife.at[1] == null) aimCable = 1; else Aiming = null;
        });
    }

    /// While a cable is being fixed: the cable to the cursor and what it says.
    void DrawFastening(Vector2 world)
    {
        var from = Terminal(Aiming, aimCable);
        bool near = Vector2.Distance(world, from) <= CableReach * Cube;
        Gfx.WorldLine(from, world, 0.7f, near ? CableCol[aimCable] : new Color(1f, 0.3f, 0.25f, 0.7f));
        Gfx.Ring(world, 2f, 0.4f, CableCol[aimCable]);
        var g = Gfx.ToGui(world);
        string text = AimNote ?? $"Кабель «{(aimCable == 0 ? "+" : "−")}»: кликните по металлу, коксу или графиту";
        var size = center.CalcSize(new GUIContent(text));
        var r = new Rect(g.x + 16f, g.y - 34f, size.x + 14f, 22f);
        Gfx.Fill(r, new Color(0.05f, 0.06f, 0.08f, 0.88f));
        GUI.Label(r, AimNote != null ? $"<color=#ffb060>{text}</color>" : text, center);
    }

    public void Attach(Machine m, int cable, Vector2Int cube) { m.knife.at[cable] = cube; m.knife.nextLook = 0f; }

    void AimCable(Machine m, int cable) { Aiming = m; aimAll = false; aimCable = cable; AimNote = null; }

    public static readonly Color[] CableCol = { new Color(0.90f, 0.34f, 0.24f, 1f), new Color(0.30f, 0.52f, 0.90f, 1f) };

    static void CablesToBack(List<BackLine> into, Rect view, Machine m)
    {
        for (int k = 0; k < 2; k++)
        {
            if (m.knife.at[k] == null) continue;
            Vector2 a = Terminal(m, k), b = ((Vector2)m.knife.at[k].Value + Vector2.one * 0.5f) * Cube;
            float sag = PowerSystem.Sag(a, b);
            if (view.Overlaps(Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y) - sag, Mathf.Max(a.x, b.x) + 0.1f, Mathf.Max(a.y, b.y) + 0.1f))) into.Add(new BackLine(a, b, 0.8f, CableCol[k], 3, sag));
        }
    }

    // ------------------------------------------------------------ looks
    public static void DrawKnifeBody(Vector2Int o, float pull, bool live, float alpha)
    {
        float x = o.x * Cube, y = o.y * Cube;
        Rect R(float x0, float y0, float x1, float y1) => Gfx.WorldRect(x + x0, y + y0, x + x1, y + y1);
        var whole = R(0f, 0f, 8f, 16f);
        if (Event.current.type != EventType.Repaint || whole.xMax < 0 || whole.x > Screen.width || whole.yMax < 0 || whole.y > Screen.height) return;
        Color A(float r, float g, float b) => new Color(r, g, b, alpha);
        Gfx.Fill(whole, A(0.20f, 0.25f, 0.33f));
        Gfx.Fill(R(0.7f, 0.7f, 7.3f, 15.3f), A(0.86f, 0.84f, 0.78f));                  // a slab of porcelain
        Gfx.Fill(R(0.7f, 14.7f, 7.3f, 15.3f), A(0.97f, 0.96f, 0.92f));
        var copper = A(0.80f, 0.47f, 0.27f);
        for (int k = 0; k < 2; k++)
        {
            float u = k == 0 ? 2f : 6f;
            Gfx.Fill(R(u - 0.7f, 10.6f, u + 0.7f, 13.4f), copper);                     // the jaws
            Gfx.Fill(R(u - 0.25f, 11.4f, u + 0.25f, 13.4f), A(0.20f, 0.14f, 0.12f));
            Gfx.Fill(R(u - 0.7f, 3.4f, u + 0.7f, 5.4f), copper);                       // the hinge
            var c = CableCol[k]; c.a = alpha;
            Gfx.Fill(R(u - 0.8f, 0.7f, u + 0.8f, 2.1f), c);
        }
        // the two blades swing up into the jaws; seen from the front they only grow longer
        float open = Mathf.Cos((1f - pull) * 1.9f), top = 4.4f + 8f * open;
        for (int k = 0; k < 2; k++)
        {
            float u = k == 0 ? 2f : 6f;
            Gfx.WorldLine(new Vector2(x + u, y + 4.4f), new Vector2(x + u, y + top), 0.75f, live ? A(1f, 0.80f, 0.42f) : A(0.90f, 0.58f, 0.33f));
        }
        float grip = 4.4f + 6.2f * open;
        Gfx.WorldLine(new Vector2(x + 1.4f, y + grip), new Vector2(x + 6.6f, y + grip), 1f, A(0.16f, 0.17f, 0.20f));
        Gfx.WorldLine(new Vector2(x + 4f, y + grip), new Vector2(x + 4f, y + grip + (open >= 0f ? 2.4f : -2.4f)), 1.5f, A(0.72f, 0.16f, 0.12f));
        Gfx.Frame(whole, A(0.06f, 0.08f, 0.12f), Mathf.Max(1f, 0.25f * Gfx.Ppc));
    }

    public static void DrawRod(Vector2Int o, Color stuff, float hot, float alpha)
    {
        float x = o.x * Cube, y = o.y * Cube;
        Rect R(float x0, float y0, float x1, float y1) => Gfx.WorldRect(x + x0, y + y0, x + x1, y + y1);
        var whole = R(0f, 0f, RodW * Cube, RodH * Cube);
        if (Event.current.type != EventType.Repaint || whole.xMax < 0 || whole.x > Screen.width || whole.yMax < 0 || whole.y > Screen.height) return;
        Color A(Color c, float k = 1f) => new Color(c.r * k, c.g * k, c.b * k, alpha);
        const float L = RodLong * Cube;
        Gfx.Fill(R(2f, 0f, 6f, L), A(stuff));
        Gfx.Fill(R(2f, 0f, 2.8f, L), A(stuff, 1.35f));
        Gfx.Fill(R(5.2f, 0f, 6f, L), A(stuff, 0.7f));
        for (int k = 1; k < 4; k++) Gfx.Fill(R(2f, k * L / 4f, 6f, k * L / 4f + 0.3f), A(stuff, 0.55f));
        // its end glows in the arc
        for (int k = 0; k < 6 && hot > 0f; k++)
            Gfx.Fill(R(2f, k * 1.1f, 6f, (k + 1) * 1.1f), new Color(1f, 0.62f - 0.07f * k, 0.25f - 0.04f * k, alpha * hot * (0.95f - 0.15f * k)));
        var steel = new Color(0.45f, 0.52f, 0.62f);
        Gfx.Fill(R(0f, L, 8f, L + 8f), A(steel, 0.72f));
        Gfx.Fill(R(0.7f, L + 0.7f, 7.3f, L + 7.3f), A(steel));
        Gfx.Fill(R(0f, L + 2.8f, 8f, L + 5.2f), A(new Color(0.80f, 0.47f, 0.27f)));      // the clamp that brings the current
        Gfx.Fill(R(3.2f, L + 3.2f, 4.8f, L + 4.8f), A(new Color(0.16f, 0.19f, 0.25f)));
        Gfx.Frame(R(0f, L, 8f, L + 8f), A(new Color(0.06f, 0.08f, 0.12f)), Mathf.Max(1f, 0.25f * Gfx.Ppc));
    }

    void DrawKnife(Machine m, bool chosen)
    {
        var s = m.knife;
        bool live = Lit(m);
        DrawKnifeBody(m.origin, s.pull, live, 1f);
        if (!chosen || Event.current.type != EventType.Repaint) return;
        foreach (var a in s.arcs) if (!live) Gfx.WorldLine(((Vector2)a.a + Vector2.one * 0.5f) * Cube, ((Vector2)a.b + Vector2.one * 0.5f) * Cube, 0.4f, new Color(0.7f, 0.8f, 1f, 0.5f));
        for (int k = 0; k < 2; k++) if (s.at[k] != null) Gfx.Ring(((Vector2)s.at[k].Value + Vector2.one * 0.5f) * Cube, 1.6f, 0.4f, CableCol[k]);
    }

    void DrawElectrode(Machine m)
    {
        bool lit = List.Exists(k => k.knife != null && Lit(k) && k.knife.arcs.Exists(a => a.rod == m)) && !m.electrode.empty;
        DrawRod(m.origin, MatColor(m.mat), lit ? 0.85f + 0.15f * Mathf.PerlinNoise(GameClock.Look * 11f, m.origin.x) : 0f, 1f);
    }

    /// The arcs themselves: over everything, a new crooked line many times a second.
    void DrawArcs()
    {
        if (Event.current.type != EventType.Repaint) return;
        bool soft = GameSettings.Current.softFlashes;
        foreach (var m in List)
        {
            if (m.knife == null || !Lit(m)) continue;
            foreach (var arc in m.knife.arcs)
            {
                if (arc.rod != null && WearOf(arc.rod).empty) continue;
                Vector2 a = ((Vector2)arc.a + Vector2.one * 0.5f) * Cube, b = ((Vector2)arc.b + Vector2.one * 0.5f) * Cube;
                var g = Gfx.ToGui(b);
                float glow = 16f * Gfx.Ppc;
                if (g.x < -glow || g.y < -glow || g.x > Screen.width + glow || g.y > Screen.height + glow) continue;
                int beat = Mathf.FloorToInt(GameClock.Look * (soft ? 4f : 22f));
                var was = GUI.color;
                GUI.color = new Color(0.70f, 0.80f, 1f, 0.5f + 0.2f * Mathf.PerlinNoise(GameClock.Look * 9f, arc.a.x));
                GUI.DrawTexture(new Rect(g.x - glow, g.y - glow, 2f * glow, 2f * glow), ToolIcons.Glow);
                GUI.color = was;
                var side = new Vector2(b.y - a.y, a.x - b.x).normalized;
                for (int line = 0; line < 2; line++)
                {
                    var from = a;
                    const int Parts = 6;
                    float Off(int i) => i == 0 || i == Parts ? 0f : (Mathf.PerlinNoise(beat * 7.31f + i * 3.7f, arc.a.x * 0.37f + line * 9.1f) - 0.5f) * 5f;
                    for (int i = 1; i <= Parts; i++)
                    {
                        var to = Vector2.Lerp(a, b, i / (float)Parts) + side * Off(i);
                        Gfx.WorldLine(from, to, line == 0 ? 1.7f : 0.9f, new Color(0.55f, 0.68f, 1f, 0.45f));
                        Gfx.WorldLine(from, to, line == 0 ? 0.6f : 0.3f, new Color(1f, 1f, 1f, 0.95f));
                        from = to;
                    }
                }
            }
        }
    }

    /// Arcs light up what is around them, as lamps do.
    void ArcEyes(List<Vector4> into)
    {
        foreach (var m in List) if (m.knife != null && Lit(m)) foreach (var a in m.knife.arcs) if (a.rod == null || !WearOf(a.rod).empty) into.Add(new Vector4(a.a.x, a.a.y - 1, 30f, 0f));
    }

    // ------------------------------------------------------------ words and panels
    public string KnifeStatus(Machine m)
    {
        var s = m.knife;
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        const string Bad = "<color=#ffc060>";
        switch (s.fault)
        {
            case Knife.Fault.NoCable: return Bad + (s.at[0] == null && s.at[1] == null ? "Кабели не подключены" : $"Кабель «{(s.at[0] == null ? "+" : "−")}» не подключён") + "</color>";
            case Knife.Fault.Lost: return Bad + $"Кабель «{(s.faulty == 0 ? "+" : "−")}» висит: того, к чему он вёл, больше нет</color>";
            case Knife.Fault.Short: return "<color=#ff9a70>Короткое замыкание: «+» и «−» соединены металлом, дуге негде загореться</color>";
            case Knife.Fault.Far: return Bad + $"Дуге далеко: между кусками должно быть не больше {ArcReach} кубов</color>";
        }
        string arcs = $"{s.arcs.Count} {Plural(s.arcs.Count, "дуга", "дуги", "дуг")}";
        if (!s.on) return $"Разомкнут. Включите — {(s.arcs.Count == 1 ? "загорится" : "загорятся")} {arcs}";
        if (m.Off) return "Выключен сигналом";
        if (Current?.WrongLevel(m) is string volts) return Bad + volts + "</color>";
        if (m.Power < ArcLeast) return Bad + $"Мало тока: нужно {PowerSystem.Watts(KnifeWants(m))}, пришло {m.Power * 100f:0} %</color>";
        return $"{(s.arcs.Count == 1 ? "Горит" : "Горят")} {arcs}: самое горячее в дуге {s.temp:0} °C" + (m.Power < 0.98f ? $", тока {m.Power * 100f:0} %" : "");
    }

    static string Plural(int n, string one, string few, string many) => n % 10 == 1 && n % 100 != 11 ? one : n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 10 || n % 100 >= 20) ? few : many;

    void KnifePanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var s = m.knife;
        var r = PanelRect(m, 400f, 188f);
        var n = Current?.NetOf(m);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), "<b>Рубильник</b>", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 36), KnifeStatus(m), small);
        GUI.Label(new Rect(r.x + 10, r.y + 66, r.width - 20, 20), n == null ? "<color=#ffc060>Ток не подведён: Электрика → Провод</color>" : $"Сеть: {PowerSystem.About(n)}", small);
        GUI.Label(new Rect(r.x + 10, r.y + 86, r.width - 20, 20), $"<color=#aaa>Каждая дуга берёт {PowerSystem.Watts(ArcWatts)} при {PowerSystem.LevelText(2)}</color>", small);
        float w = (r.width - 28f) / 2f;
        for (int k = 0; k < 2; k++)
        {
            var was = GUI.backgroundColor;
            GUI.backgroundColor = Color.Lerp(Color.white, CableCol[k], 0.6f);
            if (GUI.Button(new Rect(r.x + 10 + k * (w + 8f), r.y + 112, w, 26), Aiming == m && aimCable == k ? "Кликните по металлу" : $"Кабель «{(k == 0 ? "+" : "−")}»: {(s.at[k] == null ? "подключить" : "перенести")}")) AimCable(m, k);
            GUI.backgroundColor = was;
        }
        if (GUI.Button(new Rect(r.x + 10, r.yMax - 34, 150, 26), s.on ? "<b>Разомкнуть</b>" : "<b>Замкнуть</b>", number)) Throw(m);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) { Selected = null; Aiming = null; }
    }

    public Action<Machine> Thrown = _ => { };
    public void Throw(Machine m) { m.knife.on = !m.knife.on; m.knife.nextLook = 0f; Thrown(m); }
    /// The lever is the upper part of a switch: a click on it throws it.
    public static bool OnLever(Machine m, Vector2 world) => m.knife != null && m.site == null && world.y > (m.origin.y + 1.5f) * Cube;

    public string ElectrodeStatus(Machine m)
    {
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        var e = m.electrode;
        string item = MaterialDB.Names[MaterialDB.ItemOf[m.mat]].ToLowerInvariant();
        if (e.empty) return $"<color=#ffc060>Сгорел: на складах нет: {item}</color>";
        bool lit = List.Exists(k => k.knife != null && Lit(k) && k.knife.arcs.Exists(a => a.rod == m));
        return (lit ? "Под ним горит дуга" : "Дуги нет") + $". Куска хватит на {Mathf.Max(0, Mathf.CeilToInt((1f - e.worn) * RodLasts(m.mat)))} с дуги, на складах ещё {InStorages(MaterialDB.ItemOf[m.mat])}";
    }

    void ElectrodePanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var r = PanelRect(m, 380f, 128f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Электрод</b> · {MaterialDB.Names[MaterialDB.ItemOf[m.mat]]}", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 36), ElectrodeStatus(m), small);
        GUI.Label(new Rect(r.x + 10, r.y + 66, r.width - 120, 50), "<color=#aaa>Ток приходит по металлу, который касается держателя, или кабелем рубильника</color>", small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
