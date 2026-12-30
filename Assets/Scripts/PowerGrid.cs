using System;
using System.Collections.Generic;
using UnityEngine;

/// One of the two clamps of a thing that stands between two pieces of a net: a transformer (0 low, 1 high), a switch (0 left, 1 right).
public class Terminal
{
    public readonly object owner;
    public readonly int side;
    public Terminal(object owner, int side) { this.owner = owner; this.side = side; }
}

/// Part of PowerSystem: how the current flows. A net is what wires join; it has one voltage level, given by what feeds it.
/// Transformers join nets of neighbouring levels into a grid, and a grid is reckoned as one circuit.
///
/// Everything is counted in shares of the voltage of its level ("per unit", as power engineers do): then a transformer is
/// nothing but one more resistance, works both ways by itself, and a wire of R ohms at U volts carries U²/R watts for a
/// full drop. What takes current is a resistance too (it gets u² of its watts), so the circuit is linear: one exact solution
/// a tick, no steps that swing. Sources push in the proportion they are wanted in, then all of it is scaled so that they stand
/// at full voltage, or at as much as they have power for.
///
/// Wires and transformers have a heat of their own, a number: only a wire that already melts is a danger to what is around.
public partial class PowerSystem
{
    public static readonly float[] Volts = { 100f, 500f, 2500f };
    public const float Step = 5f;

    /// What a wire can be made of. ohm: of a cube of its length; amps: what it melts from.
    public class Metal { public int mat; public float ohm, amps; }
    public static readonly Metal[] Metals =
    {
        new Metal { mat = Mat.Copper, ohm = 0.05f, amps = 3f },
        new Metal { mat = Mat.Gold, ohm = 0.02f, amps = 6f },            // the better copper
        new Metal { mat = Mat.Aluminium, ohm = 0.08f, amps = 12f },      // loses more, bears the most (a thick one, as on real lines)
    };
    public static Metal MetalOf(int mat) => Array.Find(Metals, m => m.mat == mat) ?? Metals[0];

    // accumulators: of iron and copper, of gold
    public static int CellLevel(int mat) => mat == Mat.Gold ? 1 : 0;
    public static float RoomOf(int mat) => Room * (mat == Mat.Gold ? 5f : 1f);
    public static float TakesOf(int mat) => (mat == Mat.Gold ? 400f : 100f) * CellK;
    public static float GivesOf(int mat) => (mat == Mat.Gold ? 400f : 60f) * CellK;
    /// The share of what an accumulator is charged with that it gives back: a detour the current only takes when it must.
    public static float CellKeeps(int mat) => mat == Mat.Gold ? 0.8f : 0.6f;
    public static float CellK = 1f;              // tests: a load or a source as strong as they need

    const float WireTau = 10f;                  // s: how slowly a wire warms and cools
    const float MeltSeconds = 6f;               // from the first drop until it snaps, just over its limit
    const float TrafoLoss = 0.03f;              // at full load
    public const float NearLimit = 0.85f;       // the log warns from this share of it
    const float Cooks = 60f;                     // W: what is made for less takes so much until it has melted
    const double Leak = 0.01;                   // W: keeps a circuit without any load solvable

    public class Node { public object o; public Net net; public int i; public double g, push, v; public float u; }
    public class Edge { public Node a, b; public double g; public Wire wire; public Switch sw; public Transformer t; public int slot; }

    /// Nets joined by transformers.
    public class Grid
    {
        public readonly List<Net> nets = new List<Net>();
        public Node[] nodes;
        public Edge[] edges;
        public int[] order;                     // the way the nodes are eliminated
        public int[][] near, slots, pairs;
        public double[] diag, off;
        public double draw = 1;                 // watts taken from the sources for a watt that is asked for
        public float could, made, asked, used, lost, stored, room;
    }

    public readonly List<Grid> Grids = new List<Grid>();
    public double Lost;                          // joules since the start (tests)
    readonly Dictionary<object, Node> nodeOf = new Dictionary<object, Node>();
    readonly List<Transformer> trafos = new List<Transformer>();
    readonly Queue<Net> queue = new Queue<Net>();
    int layout;

    public Node NodeOf(object o) => o != null && nodeOf.TryGetValue(o, out var n) ? n : null;
    /// Volts at a thing, 0 without current.
    public float VoltsAt(object o) { var n = NodeOf(o); return n == null || n.net.level < 0 ? 0f : n.u * Volts[n.net.level]; }

    // ------------------------------------------------------------ levels
    /// Sources give a net its level, transformers hand it on; one whose sides do not fit lets nothing through.
    void SetLevels(bool rebuilt)
    {
        foreach (var n in Nets)
        {
            n.level = n.dynamos.Count + n.makers.Count > 0 ? 0 : -1;
            foreach (var c in n.cells) { int l = CellLevel(c.mat); if (l == 0 || c.charge > 1f) n.level = Mathf.Max(n.level, l); }
        }
        queue.Clear();
        for (int l = Volts.Length - 1; l >= 0; l--) foreach (var n in Nets) if (n.level == l) queue.Enqueue(n);
        foreach (var t in trafos) t.why = t.m.site != null || t.m.Off ? Transformer.Why.Off : NetOf(t.low) == null || NetOf(t.high) == null ? Transformer.Why.Open : Transformer.Why.None;
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            foreach (var t in trafos)
            {
                if (t.why != Transformer.Why.None) continue;
                Net low = NetOf(t.low), high = NetOf(t.high);
                if (low != n && high != n) continue;
                if (low == high) { t.why = Transformer.Why.Short; continue; }
                int top = low == n ? n.level + 1 : n.level;
                if (top > TopOf(t.m.mat)) { t.why = Transformer.Why.TooHigh; continue; }
                if (top < 1) { t.why = Transformer.Why.Clash; continue; }           // 100 V on its high side: nothing to step down to
                var other = low == n ? high : low;
                int want = low == n ? top : top - 1;
                if (other.level < 0) { other.level = want; queue.Enqueue(other); }
                else if (other.level != want) t.why = Transformer.Why.Clash;
            }
        }
        int now = 17;
        foreach (var n in Nets) now = now * 31 + n.level;
        foreach (var t in trafos) now = now * 31 + (int)t.why;
        if (rebuilt || now != layout) { layout = now; BuildGrids(); }
    }

    void BuildGrids()
    {
        Grids.Clear();
        foreach (var n in Nets) n.grid = null;
        foreach (var first in Nets)
        {
            if (first.grid != null) continue;
            var g = new Grid();
            Grids.Add(g);
            first.grid = g; g.nets.Add(first);
            var edges = new List<Edge>();
            for (int k = 0; k < g.nets.Count; k++)
            {
                var n = g.nets[k];
                edges.AddRange(n.edges);
                foreach (var t in trafos)
                {
                    if (t.why != Transformer.Why.None) continue;
                    Net low = NetOf(t.low), high = NetOf(t.high);
                    var other = low == n ? high : high == n ? low : null;
                    if (other == null) continue;
                    if (low == n) edges.Add(new Edge { a = nodeOf[t.low], b = nodeOf[t.high], t = t });
                    if (other.grid == null) { other.grid = g; g.nets.Add(other); }
                }
            }
            var nodes = new List<Node>();
            foreach (var n in g.nets) nodes.AddRange(n.nodes);
            for (int i = 0; i < nodes.Count; i++) nodes[i].i = i;
            g.nodes = nodes.ToArray();
            g.edges = edges.ToArray();
            Arrange(g);
        }
    }

    /// The order to solve a circuit in: always the node with the fewest neighbours next. Nets are trees with a ring here and
    /// there, so hardly anything is added. All that depends on the shape only is worked out here, once.
    static void Arrange(Grid g)
    {
        int n = g.nodes.Length;
        var adj = new HashSet<int>[n];
        for (int i = 0; i < n; i++) adj[i] = new HashSet<int>();
        var slot = new Dictionary<long, int>();
        int Slot(int a, int b) { long key = a < b ? (long)a * n + b : (long)b * n + a; if (!slot.TryGetValue(key, out int s)) slot[key] = s = slot.Count; return s; }
        foreach (var e in g.edges) { adj[e.a.i].Add(e.b.i); adj[e.b.i].Add(e.a.i); e.slot = Slot(e.a.i, e.b.i); }
        g.order = new int[n]; g.near = new int[n][]; g.slots = new int[n][]; g.pairs = new int[n][];
        var gone = new bool[n];
        for (int step = 0; step < n; step++)
        {
            int k = -1;
            for (int i = 0; i < n; i++) if (!gone[i] && (k < 0 || adj[i].Count < adj[k].Count)) k = i;
            gone[k] = true;
            var near = new List<int>(adj[k]).ToArray();
            var pairs = new List<int>();
            for (int i = 0; i < near.Length; i++)
            {
                adj[near[i]].Remove(k);
                for (int j = i + 1; j < near.Length; j++) { adj[near[i]].Add(near[j]); adj[near[j]].Add(near[i]); pairs.Add(Slot(near[i], near[j])); }
            }
            g.order[step] = k; g.near[step] = near; g.pairs[step] = pairs.ToArray();
            g.slots[step] = Array.ConvertAll(near, i => Slot(k, i));
        }
        g.diag = new double[n];
        g.off = new double[slot.Count];
    }

    /// Voltages (Node.v) for what is pushed in (Node.push) and taken (Node.g).
    static void Solve(Grid g)
    {
        var d = g.diag; var off = g.off; var nodes = g.nodes;
        Array.Clear(off, 0, off.Length);
        for (int i = 0; i < d.Length; i++) { d[i] = nodes[i].g; nodes[i].v = nodes[i].push; }
        d[0] += Leak;
        foreach (var e in g.edges) { d[e.a.i] += e.g; d[e.b.i] += e.g; off[e.slot] -= e.g; }
        for (int s = 0; s < g.order.Length; s++)
        {
            int k = g.order[s];
            int[] near = g.near[s], slots = g.slots[s], pairs = g.pairs[s];
            for (int i = 0, p = 0; i < near.Length; i++)
            {
                double f = off[slots[i]] / d[k];
                d[near[i]] -= f * off[slots[i]];
                nodes[near[i]].v -= f * nodes[k].v;
                for (int j = i + 1; j < near.Length; j++) off[pairs[p++]] -= f * off[slots[j]];
            }
        }
        for (int s = g.order.Length - 1; s >= 0; s--)
        {
            int k = g.order[s];
            double x = nodes[k].v;
            for (int i = 0; i < g.near[s].Length; i++) x -= off[g.slots[s][i]] * nodes[g.near[s][i]].v;
            nodes[k].v = x / d[k];
        }
    }

    // ------------------------------------------------------------ a tick
    static float Give(Machine c, float dt) => c.Off ? 0f : Mathf.Min(GivesOf(c.mat), c.charge / dt);
    static float Take(Machine c, float dt) => c.Off ? 0f : Mathf.Min(TakesOf(c.mat), Mathf.Max(0f, RoomOf(c.mat) - c.charge) / CellKeeps(c.mat) / dt);

    /// Dynamos first, accumulators fill the gap or take the rest, each as fast as it can. A dynamo brakes its wheel only as
    /// hard as it is asked to.
    void Run(Grid g, float dt)
    {
        float could = 0f, asked = 0f, give = 0f, take = 0f;
        g.stored = g.room = 0f;
        foreach (var k in g.nodes) k.g = k.push = 0.0;
        foreach (var n in g.nets)
        {
            n.could = n.made = n.asked = n.used = n.lost = n.stored = n.room = 0f;
            foreach (var w in n.dynamos) { w.could = w.held ? 0f : CouldMake(w); if (n.level == 0) n.could += w.could; }
            foreach (var t in n.makers) if (n.level == 0) n.could += t.Makes.could;
            foreach (var u in n.users) if (LevelOf(u) <= n.level) { float want = LevelOf(u) < n.level ? Cooks : u.Wants; nodeOf[u].g = want; n.asked += want; }
            foreach (var c in n.cells)
            {
                if (c.Off) continue;                    // switched off by a signal it keeps what it has
                n.stored += c.charge; n.room += RoomOf(c.mat);
                if (CellLevel(c.mat) < n.level) { nodeOf[c].g = Cooks; n.asked += Cooks; }
                if (CellLevel(c.mat) != n.level) continue;
                give += Give(c, dt); take += Take(c, dt);
            }
            could += n.could; asked += n.asked; g.stored += n.stored; g.room += n.room;
        }
        float need = asked * (float)g.draw, spare = could / (float)g.draw - asked;
        bool charging = could >= need;
        float fill = charging && take > 0f ? Mathf.Min(1f, spare / take) : 0f, drain = !charging && give > 0f ? Mathf.Min(1f, (need - could) / give) : 0f;
        double push = 0.0;
        foreach (var n in g.nets)
        {
            if (n.level == 0)
            {
                foreach (var w in n.dynamos) push += nodeOf[w].push = w.could;
                foreach (var t in n.makers) push += nodeOf[t].push = t.Makes.could;
            }
            foreach (var c in n.cells)
            {
                if (CellLevel(c.mat) != n.level) continue;
                if (charging) nodeOf[c].g = Take(c, dt) * fill; else push += nodeOf[c].push = Give(c, dt) * drain;
            }
        }
        g.could = could; g.asked = asked; g.made = g.used = g.lost = 0f;
        if (push < 1e-4)
        {
            g.draw = 1.0;
            float idle = give > 0.5f ? 1f : 0f;         // nobody takes anything, the voltage is there
            foreach (var k in g.nodes) k.u = idle;
            foreach (var n in g.nets) foreach (var u in n.users) if (LevelOf(u) == n.level) u.Power = idle;
            foreach (var e in g.edges) Flow(e, 0f, 0f);
            return;
        }
        foreach (var e in g.edges) e.g = Lets(e);
        double loads = 0.0, sum = 0.0;
        foreach (var k in g.nodes) loads += k.g;
        var pushed = g.nodes;
        Solve(g);
        foreach (var k in pushed) sum += k.push * k.v;
        double mean = sum / push, full = push / mean;           // mean voltage of the sources; what they give when it is the full one
        float have = could + (charging ? 0f : give);
        double scale = Math.Sqrt(Math.Min(full, have) / sum);
        if (loads > 0.01) g.draw = Math.Min(4.0, Math.Max(0.05, full / loads));
        foreach (var k in g.nodes) k.u = (float)(k.v * scale);
        double Out(Node k) => k.push * k.v * scale * scale;

        foreach (var n in g.nets)
        {
            if (n.level == 0)
            {
                foreach (var w in n.dynamos)
                {
                    w.watts = (float)Out(nodeOf[w]);
                    n.made += w.watts;
                    float load = w.could > 0f ? Mathf.Clamp01(w.watts / w.could) : 0f, part = Part(w);
                    if (!w.held) w.drag = sim.Wheels.Friction * Brake * part * part * load / WheelSystem.MakeOf(w.mat).weight;
                    w.dynamoLoad = load;
                }
                foreach (var t in n.makers) n.made += t.Makes.watts = (float)Out(nodeOf[t]);
            }
            foreach (var u in n.users)
            {
                var k = nodeOf[u];
                if (LevelOf(u) == n.level) u.Power = Mathf.Min(1f, k.u * k.u);
                n.used += (float)k.g * k.u * k.u;
            }
            foreach (var c in n.cells)
            {
                var k = nodeOf[c];
                if (CellLevel(c.mat) != n.level) { n.used += (float)k.g * k.u * k.u; continue; }
                c.flow = (float)(k.g * k.u * k.u - Out(k));
                c.charge = Mathf.Clamp(c.charge + c.flow * (c.flow > 0f ? CellKeeps(c.mat) : 1f) * dt, 0f, Mathf.Max(c.charge, RoomOf(c.mat)));
            }
            g.made += n.made; g.used += n.used;
        }
        foreach (var e in g.edges)
        {
            float du = e.a.u - e.b.u, watts = (float)e.g * du;
            Flow(e, watts, Mathf.Abs(watts * du));
            e.a.net.lost += Mathf.Abs(watts * du);
            g.lost += Mathf.Abs(watts * du);
        }
        Made += g.made * dt;
        Used += g.used * dt;
        Lost += g.lost * dt;
    }

    /// Watts through it for the full voltage across it.
    static double Lets(Edge e)
    {
        if (e.t != null) return WattsOf(e.t.m.mat) / TrafoLoss;
        double u = Volts[Mathf.Max(0, e.a.net.level)];
        return u * u / (e.wire != null ? e.wire.Ohms : 0.02f);
    }

    static void Flow(Edge e, float watts, float loss)
    {
        float amps = Mathf.Abs(watts) / Volts[Mathf.Max(0, e.a.net.level)];
        if (e.wire != null) { e.wire.watts = e.a.o == e.wire.a ? watts : -watts; e.wire.amps = amps; e.wire.loss = loss; }
        else if (e.sw != null) { e.sw.amps = amps; e.sw.watts = watts; }
        else { e.t.watts = watts; e.t.loss = loss; }
    }

    /// The level something that takes current is made for.
    public static int LevelOf(IPowered u) => u is Machine m ? m.Price.level : 0;

    // ------------------------------------------------------------ too much of it
    static readonly System.Globalization.CultureInfo Ru = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
    public static string Amps(float a) => a.ToString(a < 9.95f ? "0.0" : "0", Ru) + " А";
    public static string VoltsText(float v) => $"{v:0} В";
    public static string LevelText(int level) => level < 0 ? "без тока" : VoltsText(Volts[level]);

    /// Heat, 0 as cold as the world, 1 melts: it follows the square of the current.
    static float Warm(float heat, float load, float dt) => heat + (load * load - heat) * (1f - Mathf.Exp(-dt / WireTau));

    void Heat(float dt)
    {
        bool tell = tick % 30 == 0;
        for (int i = Wires.Count - 1; i >= 0; i--)
        {
            var w = Wires[i];
            float load = w.Load;
            w.heat = Mathf.Min(1.05f, Warm(w.heat, load, dt));
            if (tell && load > NearLimit && w.heat < 1f)
                Alerts.Trouble(Alerts.Kind.Wire, Alerts.Level.Yellow, load > 1f ? "Провод перегружен и скоро расплавится" : "Провод на пределе", Alerts.Spot(At(w, 0.5f), 12f), "wire");
            if (w.heat < 1f) continue;
            Alerts.Melts("wire");
            if (tell) Alerts.Trouble(Alerts.Kind.Wire, Alerts.Level.Red, $"Плавится провод: {Amps(w.amps)} из {Amps(MetalOf(w.mat).amps)}", Alerts.Spot(At(w, 0.5f), 12f), "wiremelt");
            Melt(w, Mathf.Clamp(load * load, 1f, 4f) * dt / MeltSeconds * Body.Spare);
        }
        foreach (var t in trafos)
        {
            float load = Mathf.Abs(t.watts) / WattsOf(t.m.mat);
            t.heat = Mathf.Min(1.05f, Warm(t.heat, load, dt));
            if (tell && load > 1.02f) Alerts.Trouble(Alerts.Kind.Wire, t.heat < 1f ? Alerts.Level.Yellow : Alerts.Level.Red, t.heat < 1f ? "Трансформатор перегружен" : "Трансформатор плавится от перегрузки", t.m.WorldRect);
            if (t.heat >= 1f) Alerts.Melts("trafo");
            if (t.heat >= 1f) Scorch(t.m.Center, t.m.Size, t.m.mat);
        }
        foreach (var n in Nets) foreach (var s in n.switches) if (s.limit > 0f)
        {
            s.over = s.amps > s.limit ? s.over + dt : 0f;
            if (s.over < 0.2f) continue;
            s.on = false; s.tripped = true; s.over = 0f; dirty = true;
            Alerts.Tell(Alerts.Kind.Wire, Alerts.Level.Yellow, $"Выключатель разомкнул линию: {Amps(s.amps)} при пределе {Amps(s.limit)}", Alerts.Spot(s.pole.Center, 12f));
        }
        // made for less than what it is wired to
        foreach (var n in Nets)
        {
            if (n.level < 1) continue;
            foreach (var u in n.users) if (LevelOf(u) < n.level && nodeOf[u].u > 0.3f) Overvolt(u, n.level, LevelOf(u), tell, dt);
            foreach (var c in n.cells) if (CellLevel(c.mat) < n.level && !c.Off && nodeOf[c].u > 0.3f) Overvolt(c, n.level, CellLevel(c.mat), tell, dt);
        }
    }

    void Overvolt(object o, int level, int made, bool tell, float dt)
    {
        Rect where; string name;
        switch (o)
        {
            case Machine m: where = m.WorldRect; name = MachineSystem.NameOf(m.kind); Scorch(m.Center, m.Size, m.mat); break;
            case DrillSystem.Drill d: where = d.WorldRect; name = d.Name; Scorch(where.center, new Vector2Int((int)where.width, (int)where.height) / FluidSim.Cube, d.mat); break;
            case PipeSystem.Pump p:
                if (!Pipes.Pumps.Contains(p)) return;
                where = Alerts.Spot((Vector2)p.at * C, 6f); name = "Насос";
                p.cook += dt;
                if (p.cook > 5f) { Pipes.BurnPump(p, $"{LevelText(level)} вместо {LevelText(made)}"); return; }
                break;
            case Tube t:
                if (!Tubes.List.Contains(t)) return;
                where = t.from.WorldRect; name = "Пневмотруба";
                t.cook += dt;
                if (t.cook > 5f) { Tubes.Burn(t, $"{LevelText(level)} вместо {LevelText(made)}"); return; }
                break;
            default: return;
        }
        Alerts.Melts("volts");
        if (tell) Alerts.Trouble(Alerts.Kind.Wire, Alerts.Level.Red, $"{name}: {LevelText(level)} вместо {LevelText(made)}, плавится", where, "volts");
    }

    /// Heats the cubes of a thing until its body gives way by itself (Body): it glows, drips and can set what is near on fire.
    void Scorch(Vector2 at, Vector2Int size, int mat)
    {
        if (tick % 12 != 0) return;
        float r = Mathf.Max(size.x, size.y) * 0.5f * C, melts = sim.MatTable[mat].hotT;
        sim.Ignite(at, r, Mathf.Min(melts, 1600f) * 1.3f, 260f);
    }

    // ------------------------------------------------------------ a wire that melts
    /// `share`: of its metal. Past Body.Spare it snaps, and all that is left of it runs down.
    void Melt(Wire w, float share)
    {
        w.lost += share;
        float parts = WirePrice(w.from, w.to) * FluidSim.PartPerCube;
        if (w.lost < Body.Spare)
        {
            int due = Mathf.FloorToInt(w.lost * parts) - w.dripped;
            if (due > 0) { w.dripped += due; Drip(w, due, 1); }
            return;
        }
        Drip(w, Mathf.Max(1, Mathf.RoundToInt(parts) - w.dripped), 8);
        Gfx.Debris(At(w, 0.5f), sim.MatTable[w.mat].color, 6);
        RemoveWire(w, false);
        Alerts.Tell(Alerts.Kind.Wire, Alerts.Level.Red, "Провод расплавился и оборвался", Alerts.Spot(At(w, 0.5f), 12f));
    }

    static readonly FluidSim.SpoutGpu[] drops = new FluidSim.SpoutGpu[8];

    /// Lets `count` particles of melt fall in `places` places, one: from its middle; each from the free cube nearest to the wire there.
    void Drip(Wire w, int count, int places)
    {
        const int Around = 10;
        Vector2 from = w.from, to = w.to;
        places = Mathf.Min(places, count);
        Vector2Int lo = new Vector2Int(FluidSim.CubesW, FluidSim.CubesH), hi = Vector2Int.zero;
        var at = new Vector2Int[places];
        for (int k = 0; k < places; k++) { at[k] = BuildUI.CubeAt(At(from, to, (k + 0.5f) / places)); lo = Vector2Int.Min(lo, at[k]); hi = Vector2Int.Max(hi, at[k]); }
        lo = Vector2Int.Max(lo - Vector2Int.one * Around, Vector2Int.zero);
        hi = Vector2Int.Min(hi + Vector2Int.one * (Around + 1), new Vector2Int(FluidSim.CubesW, FluidSim.CubesH));
        int width = hi.x - lo.x, height = hi.y - lo.y, melt = sim.MatTable[w.mat].hotTo;
        if (width <= 0 || height <= 0 || melt == 0) return;
        float temp = sim.MatTable[melt].spawnTemp;
        sim.ReadBlock(lo.x, lo.y, width, height, (mats, flags) =>
        {
            int n = 0, left = count;
            for (int k = 0; k < places; k++)
            {
                Vector2Int? best = null;
                int least = int.MaxValue;
                for (int y = -Around; y <= Around; y++)
                for (int x = -Around; x <= Around; x++)
                {
                    var q = at[k] + new Vector2Int(x, y);
                    int d = x * x + y * y;
                    if (d >= least || q.x < lo.x || q.y < lo.y || q.x >= hi.x || q.y >= hi.y || mats[(q.y - lo.y) * width + q.x - lo.x] != 0u) continue;
                    least = d; best = q;
                }
                int part = left / (places - k);
                left -= part;
                if (best is Vector2Int c && part > 0)
                    drops[n++] = new FluidSim.SpoutGpu { x0 = c.x, y0 = Mathf.Max(0, c.y - 2), x1 = c.x, y1 = c.y, mat = melt, count = (uint)part, temp = temp, full = 1.5f };
            }
            if (n > 0) sim.RunSpouts(drops, n, _ => { });
        });
    }
}
