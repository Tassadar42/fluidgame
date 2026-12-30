using System;
using System.Collections.Generic;
using UnityEngine;

/// Something that needs current to work.
public interface IPowered
{
    float Wants { get; }                // watts right now (0: idle)
    float Power { get; set; }           // the share of that which came, 0..1
}

/// Electricity. Dynamos sit on the axles of turbines and brake them, accumulators keep what is left over, wires join them
/// with what needs current. Every net of joined things is reckoned once a tick, all of it here on the CPU: there are tens
/// of nodes. This file: what there is and how it looks; voltage, current, losses and melting wires: PowerGrid.cs;
/// transformers: Transformers.cs. Wires, poles and switches have no cubes: they are drawn on the back layer (BackLineK).
public partial class PowerSystem
{
    const float C = FluidSim.Cube;
    public const int WireReach = 80, CubesPerIngot = 16;        // cubes: the longest wire, how far one ingot goes
    public const int PoleW = 2, PoleH = 6, SwitchW = 4;
    public const float CellRoom = 6000f;                         // joules in an accumulator
    /// Watts a unit of braking work gives: the steam engine of the test scene makes 60 W with an iron rotor (100 before steam got dearer).
    public static float Gain = 0.055f;
    public static float Room => Upgrades.Now.CellRoom;           // with what has been bought
    public const float SteelGain = 1.5f;
    /// The brake of a loaded dynamo, in frictions of the axle.
    public static float Brake = 20f;
    /// Faster than this (rad/s) a dynamo gives no more. Water flings a wheel round however little of it falls, so
    /// without a limit a trickle gave three times what the steam engine does; now the size of the wheel decides.
    public const float Rated = 0.5f;
    static float Part(WheelSystem.Wheel w) => Mathf.Abs(w.omega) <= Rated ? 1f : Rated / Mathf.Abs(w.omega);

    public const float Dead = 0.05f;                             // a smaller share counts as no current

    public class Pole
    {
        public Vector2Int pos;                                   // bottom left cube
        public Switch sw;                                        // a wider pole with two clamps and a lever between them
        public RectInt Rect => new RectInt(pos, new Vector2Int(sw != null ? SwitchW : PoleW, PoleH));
        public Vector2 Center => Rect.center * C;
    }

    /// Breaks a line: by hand, by a signal, or by itself above a current that is set.
    public class Switch
    {
        public readonly Pole pole;
        public readonly Terminal left, right;
        public bool on = true;                                   // by hand, or it went off by itself
        public bool off;                                         // told by a signal
        public bool tripped;
        public float limit;                                      // A, 0: never by itself
        public float amps, watts, over;                          // over: s above the limit
        public bool Closed => on && !off;
        public Switch(Pole pole) { this.pole = pole; left = new Terminal(this, 0); right = new Terminal(this, 1); }
    }

    public class Wire
    {
        public object a, b;                                      // what it is fixed to: a thing or a Terminal of one
        public Vector2 from, to;
        public int mat = Mat.Copper;
        public Net net;
        public float amps, watts, loss;                          // watts: from a to b
        public float heat;                                       // 1: melts
        public float lost;                                       // share of its metal that has run out
        public int dripped;                                      // particles of it
        public float Ohms => MetalOf(mat).ohm * Mathf.Max(1f, Length(from, to));
        public float Load => amps / MetalOf(mat).amps;
        public float Temp(float melts) => 20f + Mathf.Clamp01(heat) * (melts - 20f);
    }

    /// Things joined by wires.
    public class Net
    {
        public int level = -1;                                   // Volts, -1: nothing feeds it
        public Grid grid;
        public readonly List<Node> nodes = new List<Node>();
        public readonly List<Edge> edges = new List<Edge>();
        public readonly List<Switch> switches = new List<Switch>();
        public readonly List<WheelSystem.Wheel> dynamos = new List<WheelSystem.Wheel>();
        public readonly List<Machine> makers = new List<Machine>();       // wind turbines, photocells
        public readonly List<Machine> cells = new List<Machine>();
        public readonly List<IPowered> users = new List<IPowered>();
        public readonly List<Wire> wires = new List<Wire>();
        public float could, made, asked, used, lost, stored, room;     // W, J
    }

    public readonly List<Pole> Poles = new List<Pole>();
    public readonly List<Wire> Wires = new List<Wire>();
    public readonly List<Net> Nets = new List<Net>();
    public WheelSystem.Wheel Selected;
    public Switch SelectedSwitch;
    const float HoldDrag = 30f;                                  // of a turbine a signal holds: it stands within a moment
    const float LowCharge = 0.15f;                               // of all accumulators of a net: time to say so
    public Func<bool> Free = () => false;                        // everything runs without current
    public TubeSystem Tubes;                                     // a wire holds anywhere along them
    public PipeSystem Pipes;                                     // its pumps need current
    public double Made, Used;                                    // joules since the start (tests)

    readonly FluidSim sim;
    readonly MachineSystem machines;
    readonly DrillSystem drills;
    readonly Dictionary<object, Net> netOf = new Dictionary<object, Net>();
    bool dirty;
    int tick;

    public PowerSystem(FluidSim sim, MachineSystem machines, DrillSystem drills) { this.sim = sim; this.machines = machines; this.drills = drills; }

    public void Clear() { Poles.Clear(); Wires.Clear(); Selected = null; SelectedSwitch = null; dirty = true; Made = Used = Lost = 0; }

    // ------------------------------------------------------------ what wires are fixed to
    /// Radius of the ring around an axle.
    public static float RingOf(float hub) => Mathf.Max(6f, hub * 1.5f + 2f);

    public static Vector2 WheelClamp(Vector2 center, float radius) => center + new Vector2(0f, RingOf(WheelSystem.HubOf(radius)));
    public static Vector2 DrillClamp(Vector2Int pos, int w) => new Vector2(pos.x + w + 0.5f, pos.y + DrillSystem.Floor + 0.5f) * C;
    public static Vector2 MachineClamp(MachineKind kind, Vector2Int origin) { var s = MachineSystem.CubesOf(kind); return new Vector2(origin.x + s.x * 0.5f, origin.y + s.y) * C; }
    public static Vector2 PoleClamp(Vector2Int pos) => new Vector2(pos.x + PoleW * 0.5f, pos.y + PoleH - 0.2f) * C;
    public static Vector2 SwitchClamp(Vector2Int pos, int side) => new Vector2(pos.x + (side == 0 ? 0.4f : SwitchW - 0.4f), pos.y + PoleH - 0.2f) * C;
    public static bool Wired(MachineKind kind, int mat) => kind == MachineKind.Accumulator || kind == MachineKind.WindTurbine || MachineSystem.IsPhoto(kind) || MachineSystem.PriceOf(kind, mat).watts > 0f;

    /// Where a thing takes wires; null: it has nothing to do with current.
    public static Vector2? ClampOf(object o) => o switch
    {
        WheelSystem.Wheel w => w.dynamo != 0 ? WheelClamp(w.center, w.radius) : (Vector2?)null,
        Machine m => Wired(m.kind, m.mat) ? MachineClamp(m.kind, m.origin) : (Vector2?)null,
        DrillSystem.Drill d => d.Price.watts > 0f ? DrillClamp(d.pos, d.w) : (Vector2?)null,
        Pole p => p.sw == null ? PoleClamp(p.pos) : (Vector2?)null,
        Terminal { owner: Switch s } t => SwitchClamp(s.pole.pos, t.side),
        Terminal { owner: Machine m } t => TrafoClamp(m.origin, m.mirrored, t.side),
        PipeSystem.Pump u => PipeSystem.Clamp(u.at),
        Tube t => Tube.Mid(t.points[0]),
        _ => null,
    };

    bool Alive(object o) => ClampOf(o) != null && (o switch
    {
        WheelSystem.Wheel w => sim.Wheels.List.Contains(w),
        Machine m => machines.List.Contains(m),
        DrillSystem.Drill d => drills.List.Contains(d),
        Pole p => Poles.Contains(p),
        Terminal { owner: Switch s } => Poles.Contains(s.pole),
        Terminal { owner: Machine m } => machines.List.Contains(m),
        PipeSystem.Pump u => Pipes.Pumps.Contains(u),
        Tube t => Tubes.List.Contains(t),
        _ => false,
    });

    public IEnumerable<(object owner, Vector2 at)> Clamps()
    {
        foreach (var p in Poles)
        {
            if (p.sw == null) { yield return (p, PoleClamp(p.pos)); continue; }
            yield return (p.sw.left, SwitchClamp(p.pos, 0)); yield return (p.sw.right, SwitchClamp(p.pos, 1));
        }
        foreach (var w in sim.Wheels.List) if (ClampOf(w) is Vector2 v) yield return (w, v);
        foreach (var m in machines.List)
        {
            if (ClampOf(m) is Vector2 v) yield return (m, v);
            if (m.trafo == null) continue;
            yield return (m.trafo.low, ClampOf(m.trafo.low).Value); yield return (m.trafo.high, ClampOf(m.trafo.high).Value);
        }
        foreach (var d in drills.List) if (ClampOf(d) is Vector2 v) yield return (d, v);
        foreach (var u in Pipes.Pumps) yield return (u, PipeSystem.Clamp(u.at));
        foreach (var t in Tubes.List) foreach (var q in t.points) yield return (t, Tube.Mid(q));
    }

    /// What has its clamp exactly here.
    public object OwnerAt(Vector2 clamp)
    {
        foreach (var (o, at) in Clamps()) if ((at - clamp).sqrMagnitude < 0.5f) return o;
        return Tubes.List.Find(t => t.On(clamp));
    }

    /// The thing the cursor means: the one it is over, else the nearest clamp within a few cubes.
    public (object owner, Vector2 at)? Pick(Vector2 world)
    {
        (object, Vector2)? best = null;
        float least = 5f * C;
        foreach (var (o, at) in Clamps())
        {
            float d = Vector2.Distance(at, world);
            if (Over(o, world)) d *= 0.05f;
            if (d < least) { least = d; best = (o, at); }
        }
        foreach (var t in Tubes.List)
        {
            var (cube, far) = t.Nearest(world);
            float d = far < 1.6f ? 0.6f + 0.2f * far : far * C;        // over it; what hangs in front of it goes first
            if (d < least) { least = d; best = (t, Tube.Mid(cube)); }
        }
        return best;
    }

    bool Over(object o, Vector2 p) => o switch
    {
        WheelSystem.Wheel w => Vector2.Distance(w.center, p) < RingOf(w.hub),
        Machine m => m.Rect.Contains(BuildUI.CubeAt(p)),
        DrillSystem.Drill d => d.Foot.Contains(BuildUI.CubeAt(p)),
        Pole l => l.Rect.Contains(BuildUI.CubeAt(p)),
        Terminal { owner: Switch s } => s.pole.Rect.Contains(BuildUI.CubeAt(p)),
        Terminal { owner: Machine t } => t.Rect.Contains(BuildUI.CubeAt(p)),
        PipeSystem.Pump u => Pipes.PumpAt(p) == u,
        _ => false,
    };

    public Pole PoleAt(Vector2 world) { var q = BuildUI.CubeAt(world); return Poles.Find(p => p.Rect.Contains(q)); }
    public WheelSystem.Wheel DynamoAt(Vector2 world) => sim.Wheels.List.Find(w => w.dynamo != 0 && Vector2.Distance(w.center, world) < RingOf(w.hub));

    // ------------------------------------------------------------ putting up and taking down
    public Pole AddPole(Vector2Int pos, bool sw = false)
    {
        var p = new Pole { pos = pos };
        if (sw) p.sw = new Switch(p);
        Poles.Add(p);
        return p;
    }

    /// By hand: it also forgets why it went off.
    public void Throw(Switch s) { s.on = !s.on; s.tripped = false; s.over = 0f; dirty = true; }
    /// By a signal.
    public void Tell(Switch s, bool works) { if (s.off == !works) return; s.off = !works; dirty = true; }

    public void RemovePole(Pole p) { Poles.Remove(p); Check(); }

    public void SetDynamo(WheelSystem.Wheel w, int mat) { w.dynamo = mat; w.watts = w.drag = 0f; Check(); dirty = true; }

    public static float Length(Vector2 a, Vector2 b) => Vector2.Distance(a, b) / C;      // cubes
    public static int WirePrice(Vector2 a, Vector2 b) => Mathf.Max(1, Mathf.CeilToInt(Length(a, b) / CubesPerIngot - 0.01f));

    public Wire WireBetween(Vector2 a, Vector2 b) =>
        Wires.Find(w => (Near(w.from, a) && Near(w.to, b)) || (Near(w.from, b) && Near(w.to, a)));
    static bool Near(Vector2 a, Vector2 b) => (a - b).sqrMagnitude < 0.5f;

    public Wire AddWire(Vector2 a, Vector2 b, int mat = Mat.Copper)
    {
        object x = OwnerAt(a), y = OwnerAt(b);
        if (x == null || y == null) return null;
        var w = new Wire { a = x, b = y, from = a, to = b, mat = mat };
        Wires.Add(w);
        dirty = true;
        return w;
    }

    public void RemoveWire(Wire w, bool refund = true)
    {
        if (!Wires.Remove(w)) return;
        dirty = true;
        if (refund) machines.Refund(At(w, 0.5f), MaterialDB.ItemOf[w.mat], Kept(w));
    }

    /// Ingots that are still in it: what has dripped off is gone.
    public static int Kept(Wire w) => Mathf.FloorToInt(WirePrice(w.from, w.to) * (1f - w.lost) + 1e-3f);

    /// A tube laid anew: its wires hold on where it still runs.
    public void Rewire(Tube old, Tube now)
    {
        foreach (var w in Wires)
        {
            if (w.a == old && now.On(w.from)) w.a = now;
            if (w.b == old && now.On(w.to)) w.b = now;
        }
        dirty = true;
    }

    /// Wires whose thing is gone fall off, their metal comes back.
    void Check()
    {
        for (int i = Wires.Count - 1; i >= 0; i--)
            if (!Alive(Wires[i].a) || !Alive(Wires[i].b)) RemoveWire(Wires[i], !Free());
    }

    // ------------------------------------------------------------ the nets
    void Rebuild()
    {
        dirty = false;
        Nets.Clear();
        netOf.Clear();
        nodeOf.Clear();
        trafos.Clear();
        var links = new Dictionary<object, List<Wire>>();
        void Link(object o, Wire w) { if (!links.TryGetValue(o, out var l)) links[o] = l = new List<Wire>(); l.Add(w); }
        foreach (var w in Wires) { Link(w.a, w); Link(w.b, w); w.net = null; }
        var queue = new Queue<object>();
        foreach (var start in links.Keys)
        {
            if (netOf.ContainsKey(start)) continue;
            var net = new Net();
            Nets.Add(net);
            netOf[start] = net;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var o = queue.Dequeue();
                var node = nodeOf[o] = new Node { o = o, net = net };
                net.nodes.Add(node);
                if (o is Terminal { owner: Switch s } side)
                {
                    if (!net.switches.Contains(s)) net.switches.Add(s);
                    var across = side.side == 0 ? s.right : s.left;
                    if (s.Closed && links.ContainsKey(across) && !netOf.ContainsKey(across)) { netOf[across] = net; queue.Enqueue(across); }
                }
                else if (o is Terminal { owner: Machine f }) { if (!trafos.Contains(f.trafo)) trafos.Add(f.trafo); }
                else if (o is WheelSystem.Wheel w) net.dynamos.Add(w);
                else if (o is Machine t && t.Makes != null) net.makers.Add(t);
                else if (o is Machine m && m.kind == MachineKind.Accumulator) net.cells.Add(m);
                else if (o is IPowered u) net.users.Add(u);
                foreach (var l in links[o])
                {
                    if (l.net != net) { l.net = net; net.wires.Add(l); }
                    var next = l.a == o ? l.b : l.a;
                    if (netOf.ContainsKey(next)) continue;
                    netOf[next] = net;
                    queue.Enqueue(next);
                }
            }
            foreach (var l in net.wires) net.edges.Add(new Edge { a = nodeOf[l.a], b = nodeOf[l.b], wire = l });
            foreach (var s in net.switches) if (s.Closed && NodeOf(s.left)?.net == net && NodeOf(s.right)?.net == net) net.edges.Add(new Edge { a = nodeOf[s.left], b = nodeOf[s.right], sw = s });
        }
        foreach (var p in Poles) if (p.sw != null && !p.sw.Closed) p.sw.amps = p.sw.watts = 0f;
    }

    public Net NetOf(object o) => o switch
    {
        null => null,
        Machine { trafo: not null } m => NetOf(m.trafo.low) ?? NetOf(m.trafo.high),
        Pole { sw: not null } p => NetOf(p.sw.left) ?? NetOf(p.sw.right),
        _ => netOf.TryGetValue(o, out var n) ? n : null,
    };

    public void Update(float dt)
    {
        if (++tick % 15 == 0) Check();
        bool rebuilt = dirty;
        if (dirty) Rebuild();
        float alone = Free() ? 1f : 0f;
        foreach (var d in drills.List) d.Power = alone;
        foreach (var m in machines.List) { m.Power = alone; m.flow = 0f; if (m.Makes != null) m.Makes.watts = 0f; if (m.trafo != null) m.trafo.watts = m.trafo.loss = 0f; }
        foreach (var u in Pipes.Pumps) u.Power = alone;
        foreach (var t in Tubes.List) t.Power = alone;
        foreach (var w in sim.Wheels.List) { w.watts = w.could = 0f; w.drag = w.held ? HoldDrag : 0f; }
        SetLevels(rebuilt);
        foreach (var g in Grids)
        {
            Run(g, dt);
            if (alone <= 0f && g.room > 0f && g.stored < g.room * LowCharge && g.asked * g.draw > g.could * 1.02f)
                Alerts.Trouble(Alerts.Kind.Battery, Alerts.Level.Yellow, "Аккумуляторы садятся: сеть тратит больше, чем получает", Alerts.Spot(g.nets.Find(n => n.cells.Count > 0).cells[0].Center, 12f));
        }
        if (alone > 0f) foreach (var n in Nets) foreach (var u in n.users) u.Power = 1f;
        else Heat(dt);
    }

    /// Watts at this speed under full load. The brake is viscous: a loaded wheel turns slower and never stops.
    float CouldMake(WheelSystem.Wheel w) =>
        sim.Wheels.Friction * Brake * sim.Wheels.Inertia(w) * Mathf.Min(w.omega * w.omega, Rated * Rated) * Gain * Upgrades.Now.Coil * (w.dynamo == Mat.Steel ? SteelGain : 1f);

    // ------------------------------------------------------------ geometry of a wire
    public static float Sag(Vector2 a, Vector2 b) => 0.8f + Vector2.Distance(a, b) * 0.06f;
    public static Vector2 At(Vector2 a, Vector2 b, float t) => Vector2.Lerp(a, b, t) - new Vector2(0f, 4f * Sag(a, b) * t * (1f - t));
    public static Vector2 At(Wire w, float t) => At(w.from, w.to, t);

    /// `least`: how near, 0: as near as a mouse can point.
    public Wire WireAt(Vector2 world, float least = 0f)
    {
        Wire best = null;
        if (least <= 0f) least = Mathf.Max(1.2f, 5f / Gfx.Ppc);
        foreach (var w in Wires)
        {
            var r = Rect.MinMaxRect(Mathf.Min(w.from.x, w.to.x) - least, Mathf.Min(w.from.y, w.to.y) - least - Sag(w.from, w.to), Mathf.Max(w.from.x, w.to.x) + least, Mathf.Max(w.from.y, w.to.y) + least);
            if (!r.Contains(world)) continue;
            var p = w.from;
            for (int i = 1; i <= 16; i++)
            {
                var q = At(w, i / 16f);
                float t = Mathf.Clamp01(Vector2.Dot(world - p, q - p) / Mathf.Max(1e-3f, (q - p).sqrMagnitude)), d = Vector2.Distance(world, Vector2.Lerp(p, q, t));
                if (d < least) { least = d; best = w; }
                p = q;
            }
        }
        return best;
    }

    // ------------------------------------------------------------ the back layer
    static readonly Color Copper = new Color(0.66f, 0.42f, 0.28f, 0.6f), Post = new Color(0.36f, 0.25f, 0.18f, 0.92f), Glass = new Color(0.62f, 0.74f, 0.78f, 0.95f), Slate = new Color(0.24f, 0.28f, 0.35f, 0.95f);

    /// What the view of the current colours the wires by.
    public enum Show { Volts, Load, Loss }
    public Show Showing;
    public static readonly Color[] LevelColors = { new Color(1f, 0.82f, 0.3f), new Color(0.35f, 0.85f, 1f), new Color(0.86f, 0.55f, 1f) };
    static readonly Color Dead0 = new Color(0.55f, 0.57f, 0.62f), Bad = new Color(1f, 0.28f, 0.2f), Fine = new Color(0.45f, 0.95f, 0.45f), Warmish = new Color(1f, 0.85f, 0.3f);
    public static Color LevelColor(int level) => level < 0 ? Dead0 : LevelColors[level];

    /// Look of a wire of a metal: colour, width.
    public static (Color c, float width) LookOf(int mat) => mat == Mat.Gold ? (new Color(0.93f, 0.72f, 0.24f, 0.75f), 0.42f) : mat == Mat.Aluminium ? (new Color(0.76f, 0.81f, 0.87f, 0.7f), 0.56f) : (Copper, 0.36f);

    static Color LoadColor(float load) => load < 0.6f ? Color.Lerp(Fine, Warmish, load / 0.6f) : Color.Lerp(Warmish, Bad, (load - 0.6f) / 0.4f);

    Color ShownColor(Wire w)
    {
        if (w.net == null || w.net.level < 0) return Dead0;
        switch (Showing)
        {
            case Show.Load: return LoadColor(w.Load);
            case Show.Loss: return Color.Lerp(new Color(0.5f, 0.62f, 0.75f), Bad, Mathf.Sqrt(Mathf.Clamp01(w.loss / 15f)));
            default: return Color.Lerp(Bad, LevelColor(w.net.level), Mathf.InverseLerp(0.4f, 0.95f, Level(w)));
        }
    }

    /// Share of the voltage of its level half way along it.
    public float Level(Wire w) { Node a = NodeOf(w.a), b = NodeOf(w.b); return a == null || b == null ? 0f : 0.5f * (a.u + b.u); }

    public float VoltsOf(Wire w) => w.net == null || w.net.level < 0 ? 0f : Level(w) * Volts[w.net.level];

    /// Wires, poles and switches in view. `bright`: over everything, `nets`: in the colours of the view.
    public void ToBack(List<BackLine> into, Rect view, bool bright, bool nets)
    {
        foreach (var p in Poles)
        {
            var o = (Vector2)p.pos * C;
            if (!view.Overlaps(new Rect(o, (Vector2)p.Rect.size * C))) continue;
            float wide = p.Rect.width * C, mid = o.x + wide * 0.5f, top = o.y + (PoleH - 0.9f) * C;
            into.Add(new BackLine(new Vector2(mid, o.y), new Vector2(mid, o.y + PoleH * C), 0.95f, Post, 0));
            into.Add(new BackLine(new Vector2(o.x, top), new Vector2(o.x + wide, top), 0.75f, Post, 1));
            into.Add(new BackLine(new Vector2(o.x + 0.6f, top + 0.3f), new Vector2(o.x + 0.6f, top + 1.3f), 0.7f, Glass, 2));
            into.Add(new BackLine(new Vector2(o.x + wide - 0.6f, top + 0.3f), new Vector2(o.x + wide - 0.6f, top + 1.3f), 0.7f, Glass, 2));
            if (p.sw != null) SwitchToBack(into, p.sw, mid, o.y);
        }
        foreach (var w in Wires)
        {
            float sag = Sag(w.from, w.to);
            var r = Rect.MinMaxRect(Mathf.Min(w.from.x, w.to.x), Mathf.Min(w.from.y, w.to.y) - sag, Mathf.Max(w.from.x, w.to.x) + 0.1f, Mathf.Max(w.from.y, w.to.y) + 0.1f);
            if (!view.Overlaps(r)) continue;
            var (c, width) = LookOf(w.mat);
            float alpha = c.a;
            if (nets) { c = ShownColor(w); width = Mathf.Max(width, 0.5f); }
            else
            {
                if (bright) c = Color.Lerp(c, new Color(1f, 0.85f, 0.6f), 0.3f);
                if (w.heat > 0.45f) { c = Color.Lerp(c, new Color(1f, 0.45f + 0.4f * Mathf.InverseLerp(0.8f, 1f, w.heat), 0.15f), Mathf.InverseLerp(0.45f, 0.9f, w.heat)); alpha = Mathf.Lerp(alpha, 1f, w.heat); }
            }
            c.a = bright ? 1f : alpha;
            into.Add(new BackLine(w.from, w.to, width, c, 3, sag));
        }
    }

    /// The box on the pole and its lever: up it lets through, down (red) it does not.
    static void SwitchToBack(List<BackLine> into, Switch s, float mid, float y)
    {
        into.Add(new BackLine(new Vector2(mid, y + 3.2f), new Vector2(mid, y + 8.2f), 3.6f, Slate, 4));
        into.Add(new BackLine(new Vector2(mid - 0.7f, y + 5.7f), new Vector2(mid + 0.7f, y + 5.7f), 0.7f, new Color(0.62f, 0.68f, 0.76f, 1f), 5));
        var tip = s.Closed ? new Vector2(mid, y + 8f) : new Vector2(mid + 1.7f, y + 4.1f);
        into.Add(new BackLine(new Vector2(mid, y + 5.7f), tip, 0.75f, s.Closed ? new Color(0.42f, 0.90f, 0.45f, 1f) : new Color(0.95f, 0.30f, 0.22f, 1f), 6));
    }

    // ------------------------------------------------------------ drawing (OnGUI, after Gfx.SetView)
    public void Draw(WheelSystem.Wheel hover, bool clamps)
    {
        if (Event.current.type != EventType.Repaint) return;
        foreach (var w in sim.Wheels.List)
        {
            if (w.dynamo != 0) DrawDynamo(w.center, w.hub, w.angle, w.dynamo, w.could > 0f ? w.watts / Mathf.Max(20f, w.could) : 0f, 1f);
            if (w != hover && w != Selected) continue;
            var r = Gfx.WorldRect(w.center.x - w.radius, w.center.y - w.radius, w.center.x + w.radius, w.center.y + w.radius);
            Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.8f), 2f);
        }
        if (clamps) foreach (var (_, at) in Clamps()) DrawClamp(at, false);
        // a flash over what stands without current; in a pause it stays on
        if (!GameClock.Paused && Mathf.Repeat(Time.unscaledTime, 1.1f) > 0.75f) return;
        foreach (var d in drills.List) if (Starves(d, d.Price)) DrawBolt(DrillClamp(d.pos, d.w));
        foreach (var m in machines.List) if (Starves(m, m.Price)) DrawBolt(m.Center);
        foreach (var u in Pipes.Pumps) if (Starves(u, null)) DrawBolt((Vector2)u.at * C);
        foreach (var t in Tubes.List) if (t.stands) DrawBolt(t.At(t.Length * 0.5f));
    }

    /// What only gets faster from current is left in peace until somebody has wired it.
    bool Starves(IPowered u, BuildCatalog.Option o) => u.Wants > 0f && u.Power < Dead && (o == null || o.boost <= 1f || NetOf(u) != null);

    public static void DrawClamp(Vector2 at, bool hot)
    {
        var g = Gfx.ToGui(at);
        float s = Mathf.Clamp(Gfx.Ppc * 1.1f, 4f, 9f) * (hot ? 1.5f : 1f);
        Gfx.Fill(new Rect(g.x - s, g.y - s, 2f * s, 2f * s), new Color(0f, 0f, 0f, 0.65f));
        Gfx.Fill(new Rect(g.x - s + 2f, g.y - s + 2f, 2f * s - 4f, 2f * s - 4f), hot ? new Color(1f, 0.95f, 0.6f) : new Color(1f, 0.68f, 0.3f));
    }

    static void DrawBolt(Vector2 at)
    {
        var g = Gfx.ToGui(at);
        float s = Mathf.Clamp(Gfx.Ppc * 7f, 18f, 40f);
        var r = new Rect(g.x - s * 0.5f, g.y - s * 0.5f, s, s);
        if (r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height) return;
        GUI.DrawTexture(r, ToolIcons.NoPower);
    }

    /// The ring with its six coils stands, the two-coloured magnet turns with the wheel; a coil glows as a pole passes it.
    public static void DrawDynamo(Vector2 center, float hub, float angle, int mat, float load, float alpha)
    {
        float r = RingOf(hub);
        var box = Gfx.WorldRect(center.x - r, center.y - r, center.x + r, center.y + r);
        if (box.xMax < 0 || box.yMax < 0 || box.x > Screen.width || box.y > Screen.height) return;
        var was = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        GUI.DrawTexture(box, ToolIcons.DynamoRing);
        if (load > 0f)
            for (int k = 0; k < 6; k++)
            {
                float a = (k + 0.5f) * Mathf.PI / 3f, near = Mathf.Abs(Mathf.Cos(angle - a));
                float s = r * 0.34f;
                var at = center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r * 0.75f;
                GUI.color = new Color(1f, 0.85f, 0.35f, alpha * Mathf.Clamp01(0.25f + load) * near * near * near * near * 0.85f);
                GUI.DrawTexture(Gfx.WorldRect(at.x - s, at.y - s, at.x + s, at.y + s), ToolIcons.Glow);
            }
        GUI.color = new Color(1f, 1f, 1f, alpha);
        Gfx.Rotor(center, r * 1.16f, -angle * Mathf.Rad2Deg, mat == Mat.Steel ? ToolIcons.RotorSteel : ToolIcons.RotorIron);
        GUI.color = was;
    }

    static string F(float v, string format) => v.ToString(format, System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
    public static string Watts(float w) => $"{w:0} Вт";
    public static string Joules(float j) => j < 1000f ? $"{j:0} Дж" : F(j / 1000f, "0.0") + " кДж";

    /// One line about a net, with all it is joined to by transformers.
    public static string About(Net n)
    {
        if (n == null) return "не подключено";
        var g = n.grid;
        if (g == null || n.level < 0) return $"тока нет, нужно {Watts(n.asked)}";
        return $"{LevelText(n.level)}, " + (g.could >= 0.5f ? $"вырабатывает {Watts(g.made)} из {g.could:0}, " : "") + $"нужно {Watts(g.asked)}"
            + (g.lost >= 0.5f ? $", теряется {Watts(g.lost)}" : "") + (g.room > 0f ? $", в запасе {Joules(g.stored)}" : "");
    }

    /// How a wire is doing.
    public string About(Wire w)
    {
        var m = MetalOf(w.mat);
        return $"{VoltsText(VoltsOf(w))}, {Amps(w.amps)} из {Amps(m.amps)}" + (w.loss >= 0.05f ? $", теряет {F(w.loss, w.loss < 10f ? "0.0" : "0")} Вт" : "")
            + (w.heat > 0.02f ? $", нагрет до {w.Temp(sim.MatTable[w.mat].hotT):0} °C" : "") + (w.lost > 0f ? $"\n<color=#ff9070>Плавился: вытекло {w.lost * 100f:0} %, при {Body.Spare * 100f:0} % оборвётся</color>" : "");
    }

    public string About(Switch s) => (s.on ? s.off ? "<color=#ffc060>Разомкнут сигналом</color>" : "Замкнут" : s.tripped ? $"<color=#ff9a70>Сработал сам: ток был выше {Amps(s.limit)}</color>" : "<color=#ffc060>Разомкнут</color>")
        + $", идёт {Amps(s.amps)}" + (s.limit > 0f ? $", сам размыкает выше {Amps(s.limit)}" : "");

    /// Why something that needs current gets none though it is wired: null, nothing is wrong with the voltage.
    public string WrongLevel(IPowered u)
    {
        var n = NetOf(u);
        int need = LevelOf(u);
        return n == null || n.level < 0 || n.level == need ? null
            : n.level < need ? $"Мало напряжения: {LevelText(n.level)}, нужно {LevelText(need)}. Поставьте трансформатор" : $"Слишком высокое напряжение: {LevelText(n.level)} вместо {LevelText(need)}, плавится";
    }

    GUIStyle tag;
    static readonly List<Rect> tags = new List<Rect>();

    /// The view of the current: voltage, load or loss of every wire, what everything gives and takes.
    public void DrawNets(GUIStyle small)
    {
        if (Event.current.type != EventType.Repaint) return;
        tag ??= new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, wordWrap = false, fontStyle = FontStyle.Bold };
        tags.Clear();
        /// One that would lie over another moves down; `spare`: of a wire, is left out then.
        void Tag(Vector2 at, string text, Color c, float dy, bool spare = false)
        {
            var g = Gfx.ToGui(at);
            float w = tag.CalcSize(new GUIContent(text)).x + 12f;
            var r = new Rect(g.x - w * 0.5f, g.y - 9f + dy, w, 18f);
            if (r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height) return;
            for (int k = 0; k < 4 && tags.Exists(t => t.Overlaps(r)); k++) { if (spare) return; r.y += 19f; }
            tags.Add(r);
            Gfx.Fill(r, new Color(0.05f, 0.06f, 0.08f, 0.86f));
            Gfx.Frame(r, c);
            GUI.Label(r, text, tag);
        }
        Color none = new Color(1f, 0.4f, 0.3f), idle = new Color(0.6f, 0.62f, 0.66f);
        Color Of(object o) { var n = NetOf(o); return n == null ? none : n.level < 0 ? idle : LevelColor(n.level); }
        string At0(object o) => Showing == Show.Volts && NodeOf(o) != null ? $" · {VoltsText(VoltsAt(o))}" : "";
        string Takes(IPowered u, BuildCatalog.Option o)
        {
            var n = NetOf(u);
            if (o != null && o.boost > 1f && n == null) return $"с током ×{o.boost:0.#}";
            if (n != null && n.level >= 0 && n.level != LevelOf(u)) return $"{(n.level < LevelOf(u) ? "мало" : "много")}: {LevelText(n.level)}, нужно {LevelText(LevelOf(u))}";
            return $"−{Watts(u.Wants * u.Power)}" + (u.Wants > 0f && u.Power < 0.98f ? $" из {u.Wants:0}" : "") + At0(u);
        }
        foreach (var w in sim.Wheels.List) if (w.dynamo != 0) Tag(w.center, NetOf(w) == null ? "не подключено" : NetOf(w).level > 0 ? "сеть сильнее: ток не идёт" : "+" + Watts(w.watts) + At0(w), Of(w), 0f);
        foreach (var d in drills.List) if (d.Price.watts > 0f) Tag(DrillClamp(d.pos, d.w), Takes(d, d.Price), NetOf(d) == null && d.Price.boost > 1f ? idle : Of(d), 14f);
        foreach (var m in machines.List)
        {
            if (m.kind == MachineKind.Accumulator) Tag(m.Center, Joules(m.charge) + (Mathf.Abs(m.flow) >= 0.5f ? $" {(m.flow > 0f ? "+" : "−")}{Watts(Mathf.Abs(m.flow))}" : "") + At0(m), Of(m), 0f);
            else if (m.trafo != null) Tag(m.Center, m.trafo.why != Transformer.Why.None ? Transformer.Say(m.trafo.why) : $"{Watts(Mathf.Abs(m.trafo.watts))} из {WattsOf(m.mat):0}", m.trafo.why != Transformer.Why.None ? none : LoadColor(Mathf.Abs(m.trafo.watts) / WattsOf(m.mat)), 0f);
            else if (m.Makes != null) Tag(m.Center, NetOf(m) == null ? "не подключено" : $"+{Watts(m.Makes.watts)} из {m.Makes.could:0.#}" + At0(m), Of(m), 0f);
            else if (m.Price.watts > 0f) Tag(m.Center, Takes(m, m.Price), NetOf(m) == null && m.Price.boost > 1f ? idle : Of(m), 0f);
        }
        foreach (var u in Pipes.Pumps) Tag(PipeSystem.Clamp(u.at), Takes(u, null), Of(u), 14f);
        foreach (var t in Tubes.List) Tag(t.At(t.Length * 0.5f), Takes(t, null), Of(t), 14f);
        foreach (var p in Poles) if (p.sw != null) Tag(SwitchClamp(p.pos, 0) + new Vector2((SwitchW * 0.5f - 0.4f) * C, 0f), p.sw.Closed ? Amps(p.sw.amps) : p.sw.tripped ? "сработал" : "разомкнут", p.sw.Closed ? Fine : none, -14f);
        foreach (var w in Wires)
        {
            if (Length(w.from, w.to) * C * Gfx.Ppc < 90f || w.net == null || w.net.level < 0) continue;       // no room for words on it
            string text = Showing == Show.Volts ? VoltsText(VoltsOf(w)) : Showing == Show.Load ? $"{Amps(w.amps)} · {w.Load * 100f:0} %" : $"−{F(w.loss, w.loss < 10f ? "0.0" : "0")} Вт";
            Tag(At(w, 0.5f), text, ShownColor(w), 12f, true);
        }
    }

    static readonly string[] ShowNames = { "Напряжение", "Загрузка", "Потери" };

    public Rect Legend { get; private set; }

    /// Under the buttons of the views: what the colours mean, and the switch between them.
    public void DrawLegend(Rect r, GUIStyle small)
    {
        Legend = r;
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.88f));
        float w = (r.width - 16f) / 3f;
        for (int k = 0; k < 3; k++)
        {
            var was = GUI.backgroundColor;
            if ((int)Showing == k) GUI.backgroundColor = new Color(1f, 0.8f, 0.35f);
            if (GUI.Button(new Rect(r.x + 4f + k * (w + 4f), r.y + 4f, w, 22f), ShowNames[k])) Showing = (Show)k;
            GUI.backgroundColor = was;
        }
        void Key(int k, Color c, string text) { float x = r.x + 8f + k * (r.width - 8f) / 3f; Gfx.Fill(new Rect(x, r.y + 35f, 12f, 5f), c); GUI.Label(new Rect(x + 16f, r.y + 28f, 80f, 18f), text, small); }
        if (Showing == Show.Volts) for (int l = 0; l < 3; l++) Key(l, LevelColors[l], LevelText(l));
        else if (Showing == Show.Load) { Key(0, Fine, "свободно"); Key(1, Warmish, "60 %"); Key(2, Bad, "плавится"); }
        else { Key(0, new Color(0.5f, 0.62f, 0.75f), "мало"); Key(2, Bad, "от 15 Вт"); }
    }

    // ------------------------------------------------------------ panel of a turbine, of a switch
    public Rect Panel { get; private set; }
    public bool Open => Selected != null || SelectedSwitch != null;
    public void Close() { Selected = null; SelectedSwitch = null; }

    public void DrawPanel(GUIStyle title, GUIStyle small)
    {
        var w = Selected;
        if (w != null && !sim.Wheels.List.Contains(w)) w = Selected = null;
        if (SelectedSwitch != null && !Poles.Contains(SelectedSwitch.pole)) SelectedSwitch = null;
        if (w == null && SelectedSwitch != null) { SwitchPanel(title, small); return; }
        if (w == null) { Panel = Rect.zero; return; }
        bool on = w.dynamo != 0;
        var top = Ui.ToUi(w.center + new Vector2(0f, w.radius));
        var r = Panel = Ui.Clamp(new Rect(top.x - 180, top.y - (on ? 184 : 128), 360, on ? 174 : 118));
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.92f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.7f));
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Турбина</b> · {MaterialDB.Names[w.mat]}", title);
        string text = $"{F(Mathf.Abs(w.Rpm), "0.0")} об/мин";
        if (on)
        {
            var n = NetOf(w);
            float turn = Mathf.Abs(w.Rpm) > 0.05f ? w.watts * 60f / Mathf.Abs(w.Rpm) : 0f;
            text += $" · динамо, ротор: {(w.dynamo == Mat.Steel ? "стальной магнит" : "железный")}\nСейчас <b>{Watts(w.watts)}</b>, {Joules(turn)} за оборот, загружено на {w.dynamoLoad * 100f:0}%\n"
                + (n == null ? "<color=#ffc060>Не подключено: Электрика → Провод</color>" : n.level > 0 ? $"<color=#ffc060>В сети {LevelText(n.level)}: динамо даёт {LevelText(0)} и не может отдать ток. Нужен трансформатор</color>" : $"Сеть: {About(n)}")
                + (n != null && w.dynamoLoad < 0.02f && w.could > 1f ? "\n<color=#aaa>Ток никому не нужен: колесо крутится свободно</color>" : "");
        }
        else text += "\nЧтобы получать ток, поставьте на ось динамо: Электрика → Динамо";
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, r.height - 66), text, small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }

    static readonly float[] Limits = { 0f, 0.5f, 1f, 1.5f, 2f, 2.5f, 3f, 4f, 5f, 6f, 8f, 10f, 12f };

    void SwitchPanel(GUIStyle title, GUIStyle small)
    {
        var s = SelectedSwitch;
        var top = Ui.ToUi(s.pole.Center + new Vector2(0f, PoleH * C * 0.5f));
        var r = Panel = Ui.Clamp(new Rect(top.x - 180f, top.y - 178f, 360f, 168f));
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.92f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.7f));
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), "<b>Выключатель</b>", title);
        GUI.Label(new Rect(r.x + 10, r.y + 28, r.width - 20, 36), About(s), small);
        GUI.Label(new Rect(r.x + 10, r.y + 66, r.width - 20, 18), s.limit > 0f ? $"Размыкает сам, когда ток выше <b>{Amps(s.limit)}</b>" : "Сам не размыкает. Задайте предел, и он сбережёт провод", small);
        int at = Mathf.Max(0, Array.FindLastIndex(Limits, l => l <= s.limit + 0.01f));
        int now = Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(r.x + 12, r.y + 88, r.width - 24, 16), at, 0, Limits.Length - 1));
        if (now != at) { s.limit = Limits[now]; s.over = 0f; }
        GUI.Label(new Rect(r.x + 10, r.y + 104, r.width - 20, 20), $"<color=#aaa>Медь плавится от {Amps(Metals[0].amps)}, золото от {Amps(Metals[1].amps)}, алюминий от {Amps(Metals[2].amps)}</color>", small);
        if (GUI.Button(new Rect(r.x + 10, r.yMax - 34, 150, 26), s.on ? "Разомкнуть" : "Замкнуть")) Throw(s);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) SelectedSwitch = null;
    }
}

/// A line on the back layer: behind everything that has cubes, in front of the sky and the rock wall.
public struct BackLine
{
    public Vector4 ends, color, shape;          // shape: width, sag, layer (later ones lie over earlier ones), 0
    public BackLine(Vector2 a, Vector2 b, float width, Color c, int layer, float sag = 0f)
    {
        ends = new Vector4(a.x, a.y, b.x, b.y);
        color = c;
        shape = new Vector4(width, sag, layer, 0f);
    }
}
