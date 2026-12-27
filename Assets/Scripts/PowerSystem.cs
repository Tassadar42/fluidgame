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
/// of nodes. No voltages and no losses. Wires and poles have no cubes: they are drawn on the back layer (BackLineK).
public partial class PowerSystem
{
    const float C = FluidSim.Cube;
    public const int WireReach = 80, CubesPerIngot = 16;        // cubes: the longest wire, how far one ingot goes
    public const int PoleW = 2, PoleH = 6;
    public const float CellRoom = 6000f;                         // joules in an accumulator
    /// Watts a unit of braking work gives: the steam engine of the test scene makes 100 W with an iron rotor.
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
        public RectInt Rect => new RectInt(pos, new Vector2Int(PoleW, PoleH));
        public Vector2 Center => Rect.center * C;
    }

    public class Wire
    {
        public object a, b;                                      // what it is fixed to
        public Vector2 from, to;
        public Net net;
    }

    /// Things joined by wires.
    public class Net
    {
        public readonly List<WheelSystem.Wheel> dynamos = new List<WheelSystem.Wheel>();
        public readonly List<Machine> winds = new List<Machine>();
        public readonly List<Machine> cells = new List<Machine>();
        public readonly List<IPowered> users = new List<IPowered>();
        public readonly List<Wire> wires = new List<Wire>();
        public Color color;
        public float could, made, asked, used, stored, room;     // W, J
        public float Share => asked > 0f ? used / asked : 1f;
    }

    public readonly List<Pole> Poles = new List<Pole>();
    public readonly List<Wire> Wires = new List<Wire>();
    public readonly List<Net> Nets = new List<Net>();
    public WheelSystem.Wheel Selected;
    const float HoldDrag = 30f;                                  // of a turbine a signal holds: it stands within a moment
    const float LowCharge = 0.15f;                               // of all accumulators of a net: time to say so
    public Func<bool> Free = () => false;                        // everything runs without current
    public PipeSystem Pipes;                                     // its pumps need current
    public double Made, Used;                                    // joules since the start (tests)

    readonly FluidSim sim;
    readonly MachineSystem machines;
    readonly DrillSystem drills;
    readonly Dictionary<object, Net> netOf = new Dictionary<object, Net>();
    bool dirty;
    int tick;

    public PowerSystem(FluidSim sim, MachineSystem machines, DrillSystem drills) { this.sim = sim; this.machines = machines; this.drills = drills; }

    public void Clear() { Poles.Clear(); Wires.Clear(); Selected = null; dirty = true; Made = Used = 0; }

    // ------------------------------------------------------------ what wires are fixed to
    /// Radius of the ring around an axle.
    public static float RingOf(float hub) => Mathf.Max(6f, hub * 1.5f + 2f);

    public static Vector2 WheelClamp(Vector2 center, float radius) => center + new Vector2(0f, RingOf(WheelSystem.HubOf(radius)));
    public static Vector2 DrillClamp(Vector2Int pos, int w) => new Vector2(pos.x + w + 0.5f, pos.y + DrillSystem.Floor + 0.5f) * C;
    public static Vector2 MachineClamp(MachineKind kind, Vector2Int origin) { var s = MachineSystem.CubesOf(kind); return new Vector2(origin.x + s.x * 0.5f, origin.y + s.y) * C; }
    public static Vector2 PoleClamp(Vector2Int pos) => new Vector2(pos.x + PoleW * 0.5f, pos.y + PoleH - 0.2f) * C;
    public static bool Wired(MachineKind kind, int mat) => kind == MachineKind.Accumulator || kind == MachineKind.WindTurbine || MachineSystem.PriceOf(kind, mat).watts > 0f;

    /// Where a thing takes wires; null: it has nothing to do with current.
    public static Vector2? ClampOf(object o) => o switch
    {
        WheelSystem.Wheel w => w.dynamo != 0 ? WheelClamp(w.center, w.radius) : (Vector2?)null,
        Machine m => Wired(m.kind, m.mat) ? MachineClamp(m.kind, m.origin) : (Vector2?)null,
        DrillSystem.Drill d => d.Price.watts > 0f ? DrillClamp(d.pos, d.w) : (Vector2?)null,
        Pole p => PoleClamp(p.pos),
        PipeSystem.Pump u => PipeSystem.Clamp(u.at),
        _ => null,
    };

    bool Alive(object o) => ClampOf(o) != null && (o switch
    {
        WheelSystem.Wheel w => sim.Wheels.List.Contains(w),
        Machine m => machines.List.Contains(m),
        DrillSystem.Drill d => drills.List.Contains(d),
        Pole p => Poles.Contains(p),
        PipeSystem.Pump u => Pipes.Pumps.Contains(u),
        _ => false,
    });

    public IEnumerable<(object owner, Vector2 at)> Clamps()
    {
        foreach (var p in Poles) yield return (p, PoleClamp(p.pos));
        foreach (var w in sim.Wheels.List) if (ClampOf(w) is Vector2 v) yield return (w, v);
        foreach (var m in machines.List) if (ClampOf(m) is Vector2 v) yield return (m, v);
        foreach (var d in drills.List) if (ClampOf(d) is Vector2 v) yield return (d, v);
        foreach (var u in Pipes.Pumps) yield return (u, PipeSystem.Clamp(u.at));
    }

    /// What has its clamp exactly here.
    public object OwnerAt(Vector2 clamp)
    {
        foreach (var (o, at) in Clamps()) if ((at - clamp).sqrMagnitude < 0.5f) return o;
        return null;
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
        return best;
    }

    bool Over(object o, Vector2 p) => o switch
    {
        WheelSystem.Wheel w => Vector2.Distance(w.center, p) < RingOf(w.hub),
        Machine m => m.Rect.Contains(BuildUI.CubeAt(p)),
        DrillSystem.Drill d => d.Foot.Contains(BuildUI.CubeAt(p)),
        Pole l => l.Rect.Contains(BuildUI.CubeAt(p)),
        PipeSystem.Pump u => Pipes.PumpAt(p) == u,
        _ => false,
    };

    public Pole PoleAt(Vector2 world) { var q = BuildUI.CubeAt(world); return Poles.Find(p => p.Rect.Contains(q)); }
    public WheelSystem.Wheel DynamoAt(Vector2 world) => sim.Wheels.List.Find(w => w.dynamo != 0 && Vector2.Distance(w.center, world) < RingOf(w.hub));

    // ------------------------------------------------------------ putting up and taking down
    public Pole AddPole(Vector2Int pos) { var p = new Pole { pos = pos }; Poles.Add(p); return p; }

    public void RemovePole(Pole p) { Poles.Remove(p); Check(); }

    public void SetDynamo(WheelSystem.Wheel w, int mat) { w.dynamo = mat; w.watts = w.drag = 0f; Check(); dirty = true; }

    public static float Length(Vector2 a, Vector2 b) => Vector2.Distance(a, b) / C;      // cubes
    public static int WirePrice(Vector2 a, Vector2 b) => Mathf.Max(1, Mathf.CeilToInt(Length(a, b) / CubesPerIngot - 0.01f));

    public Wire WireBetween(Vector2 a, Vector2 b) =>
        Wires.Find(w => (Near(w.from, a) && Near(w.to, b)) || (Near(w.from, b) && Near(w.to, a)));
    static bool Near(Vector2 a, Vector2 b) => (a - b).sqrMagnitude < 0.5f;

    public Wire AddWire(Vector2 a, Vector2 b)
    {
        object x = OwnerAt(a), y = OwnerAt(b);
        if (x == null || y == null) return null;
        var w = new Wire { a = x, b = y, from = a, to = b };
        Wires.Add(w);
        dirty = true;
        return w;
    }

    public void RemoveWire(Wire w, bool refund = true)
    {
        if (!Wires.Remove(w)) return;
        dirty = true;
        if (refund) machines.Refund(At(w, 0.5f), Mat.CopperIngot, WirePrice(w.from, w.to));
    }

    /// Wires whose thing is gone fall off, their copper comes back.
    void Check()
    {
        for (int i = Wires.Count - 1; i >= 0; i--)
            if (!Alive(Wires[i].a) || !Alive(Wires[i].b)) RemoveWire(Wires[i], !Free());
    }

    // ------------------------------------------------------------ the nets
    static readonly Color[] Colors = { new Color(1f, 0.82f, 0.3f), new Color(0.35f, 0.85f, 1f), new Color(0.55f, 1f, 0.5f), new Color(1f, 0.5f, 0.75f), new Color(0.75f, 0.6f, 1f), new Color(1f, 0.6f, 0.3f) };

    void Rebuild()
    {
        dirty = false;
        Nets.Clear();
        netOf.Clear();
        var links = new Dictionary<object, List<Wire>>();
        void Link(object o, Wire w) { if (!links.TryGetValue(o, out var l)) links[o] = l = new List<Wire>(); l.Add(w); }
        foreach (var w in Wires) { Link(w.a, w); Link(w.b, w); }
        var queue = new Queue<object>();
        foreach (var start in links.Keys)
        {
            if (netOf.ContainsKey(start)) continue;
            var net = new Net { color = Colors[Nets.Count % Colors.Length] };
            Nets.Add(net);
            netOf[start] = net;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var o = queue.Dequeue();
                if (o is WheelSystem.Wheel w) net.dynamos.Add(w);
                else if (o is Machine t && t.wind != null) net.winds.Add(t);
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
        }
    }

    public Net NetOf(object o) => netOf.TryGetValue(o, out var n) ? n : null;

    public void Update(float dt)
    {
        if (++tick % 15 == 0) Check();
        if (dirty) Rebuild();
        float alone = Free() ? 1f : 0f;
        foreach (var d in drills.List) d.Power = alone;
        foreach (var m in machines.List) m.Power = alone;
        foreach (var m in machines.List) if (m.wind != null) m.wind.watts = 0f;
        foreach (var u in Pipes.Pumps) u.Power = alone;
        foreach (var w in sim.Wheels.List) { w.watts = w.could = 0f; w.drag = w.held ? HoldDrag : 0f; }
        foreach (var n in Nets)
        {
            Share(n, dt);
            if (alone <= 0f && n.room > 0f && n.stored < n.room * LowCharge && n.asked > n.made * 1.02f)
                Alerts.Trouble(Alerts.Kind.Battery, Alerts.Level.Yellow, "Аккумуляторы садятся: сеть тратит больше, чем получает", Alerts.Spot(n.cells[0].Center, 12f));
        }
        if (alone > 0f) foreach (var n in Nets) foreach (var u in n.users) u.Power = 1f;
    }

    /// Dynamos first, accumulators fill the gap or take the rest. A dynamo brakes its wheel only as hard as it is asked to.
    void Share(Net n, float dt)
    {
        n.could = n.asked = n.stored = 0f;
        foreach (var w in n.dynamos) { w.could = w.held ? 0f : CouldMake(w); n.could += w.could; }
        foreach (var t in n.winds) n.could += t.wind.could;
        foreach (var u in n.users) n.asked += u.Wants;
        int live = 0;
        foreach (var c in n.cells) if (!c.Off) { n.stored += c.charge; live++; }       // one switched off by a signal keeps what it has
        n.room = live * Room;
        float space = Mathf.Max(0f, n.room - n.stored), load = n.could > 0f ? Mathf.Min(1f, (n.asked + space / dt) / n.could) : 0f;
        n.made = n.could * load;
        foreach (var w in n.dynamos) if (!w.held) { { float part = Part(w); w.drag = sim.Wheels.Friction * Brake * part * part * load; } w.watts = w.could * load; w.dynamoLoad = load; }
        foreach (var t in n.winds) t.wind.watts = t.wind.could * load;
        n.used = Mathf.Min(n.asked, n.made + n.stored / dt);
        float share = n.Share, more = (n.made - n.used) * dt;
        foreach (var u in n.users) u.Power = share;
        foreach (var c in n.cells)
        {
            if (c.Off) continue;
            if (more > 0f && space > 0f) c.charge = Mathf.Min(Room, c.charge + more * Mathf.Max(0f, Room - c.charge) / space);
            else if (more < 0f && n.stored > 0f) c.charge = Mathf.Max(0f, c.charge * (1f + more / n.stored));
        }
        Made += n.made * dt;
        Used += n.used * dt;
    }

    /// Watts at this speed under full load. The brake is viscous: a loaded wheel turns slower and never stops.
    float CouldMake(WheelSystem.Wheel w) =>
        sim.Wheels.Friction * Brake * sim.Wheels.Inertia(w) * Mathf.Min(w.omega * w.omega, Rated * Rated) * Gain * Upgrades.Now.Coil * (w.dynamo == Mat.Steel ? SteelGain : 1f);

    // ------------------------------------------------------------ geometry of a wire
    public static float Sag(Vector2 a, Vector2 b) => 0.8f + Vector2.Distance(a, b) * 0.06f;
    public static Vector2 At(Vector2 a, Vector2 b, float t) => Vector2.Lerp(a, b, t) - new Vector2(0f, 4f * Sag(a, b) * t * (1f - t));
    public static Vector2 At(Wire w, float t) => At(w.from, w.to, t);

    public Wire WireAt(Vector2 world)
    {
        Wire best = null;
        float least = Mathf.Max(1.2f, 5f / Gfx.Ppc);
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
    static readonly Color Copper = new Color(0.66f, 0.42f, 0.28f, 0.6f), Post = new Color(0.36f, 0.25f, 0.18f, 0.92f), Glass = new Color(0.62f, 0.74f, 0.78f, 0.95f);

    /// Wires and poles in view. `bright`: over everything, `nets`: every net in its colour.
    public void ToBack(List<BackLine> into, Rect view, bool bright, bool nets)
    {
        foreach (var p in Poles)
        {
            var o = (Vector2)p.pos * C;
            if (!view.Overlaps(new Rect(o, new Vector2(PoleW, PoleH) * C))) continue;
            float mid = o.x + PoleW * C * 0.5f, top = o.y + (PoleH - 0.9f) * C;
            into.Add(new BackLine(new Vector2(mid, o.y), new Vector2(mid, o.y + PoleH * C), 0.95f, Post, 0));
            into.Add(new BackLine(new Vector2(o.x, top), new Vector2(o.x + PoleW * C, top), 0.75f, Post, 1));
            into.Add(new BackLine(new Vector2(o.x + 0.45f, top + 0.3f), new Vector2(o.x + 0.45f, top + 1.3f), 0.7f, Glass, 2));
            into.Add(new BackLine(new Vector2(o.x + PoleW * C - 0.45f, top + 0.3f), new Vector2(o.x + PoleW * C - 0.45f, top + 1.3f), 0.7f, Glass, 2));
        }
        foreach (var w in Wires)
        {
            float sag = Sag(w.from, w.to);
            var r = Rect.MinMaxRect(Mathf.Min(w.from.x, w.to.x), Mathf.Min(w.from.y, w.to.y) - sag, Mathf.Max(w.from.x, w.to.x) + 0.1f, Mathf.Max(w.from.y, w.to.y) + 0.1f);
            if (!view.Overlaps(r)) continue;
            var c = nets && w.net != null ? w.net.color : Copper;
            if (bright && !nets) c = new Color(1f, 0.68f, 0.4f);
            c.a = bright ? 1f : Copper.a;
            into.Add(new BackLine(w.from, w.to, 0.36f, c, 3, sag));
        }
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

    /// One line about a net.
    public static string About(Net n) => n == null ? "не подключено"
        : $"{Watts(n.made)} из {Watts(n.could)}, нужно {Watts(n.asked)}" + (n.room > 0f ? $", запас {Joules(n.stored)} из {Joules(n.room)}" : "");

    GUIStyle tag;

    /// The view of the current: what every net makes, needs and keeps.
    public void DrawNets(GUIStyle small)
    {
        if (Event.current.type != EventType.Repaint) return;
        tag ??= new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, wordWrap = false, fontStyle = FontStyle.Bold };
        void Tag(Vector2 at, string text, Color c, float dy)
        {
            var g = Gfx.ToGui(at);
            float w = tag.CalcSize(new GUIContent(text)).x + 12f;
            var r = new Rect(g.x - w * 0.5f, g.y - 9f + dy, w, 18f);
            if (r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height) return;
            Gfx.Fill(r, new Color(0.05f, 0.06f, 0.08f, 0.86f));
            Gfx.Frame(r, c);
            GUI.Label(r, text, tag);
        }
        Color none = new Color(1f, 0.4f, 0.3f), idle = new Color(0.6f, 0.62f, 0.66f);
        string Takes(IPowered u, BuildCatalog.Option o) => o.boost > 1f && NetOf(u) == null ? $"с током ×{o.boost:0.#}" : $"−{Watts(u.Wants * u.Power)}" + (u.Power < 0.98f ? $" из {u.Wants:0}" : "");
        foreach (var w in sim.Wheels.List) if (w.dynamo != 0) Tag(w.center, NetOf(w) == null ? "не подключено" : "+" + Watts(w.watts), NetOf(w)?.color ?? none, 0f);
        foreach (var d in drills.List) if (d.Price.watts > 0f) Tag(DrillClamp(d.pos, d.w), Takes(d, d.Price), NetOf(d)?.color ?? (d.Price.boost > 1f ? idle : none), 14f);
        foreach (var m in machines.List)
        {
            if (m.kind == MachineKind.Accumulator) Tag(m.Center, Joules(m.charge), NetOf(m)?.color ?? none, 0f);
            else if (m.wind != null) Tag(m.Center, NetOf(m) == null ? "не подключено" : $"+{Watts(m.wind.watts)} из {m.wind.could:0}", NetOf(m)?.color ?? none, 0f);
            else if (m.Price.watts > 0f) Tag(m.Center, Takes(m, m.Price), NetOf(m)?.color ?? (m.Price.boost > 1f ? idle : none), 0f);
        }
        foreach (var u in Pipes.Pumps) Tag(PipeSystem.Clamp(u.at), $"−{Watts(u.Wants * u.Power)}", NetOf(u)?.color ?? none, 14f);
        foreach (var n in Nets)
        {
            var longest = n.wires[0];
            foreach (var w in n.wires) if (Length(w.from, w.to) > Length(longest.from, longest.to)) longest = w;
            Tag(At(longest, 0.5f), $"{Watts(n.made)} / {Watts(n.asked)}" + (n.room > 0f ? $" · {Joules(n.stored)}" : ""), n.color, 14f);
        }
    }

    // ------------------------------------------------------------ panel of a turbine
    public Rect Panel { get; private set; }

    public void DrawPanel(GUIStyle title, GUIStyle small)
    {
        var w = Selected;
        if (w != null && !sim.Wheels.List.Contains(w)) w = Selected = null;
        if (w == null) { Panel = Rect.zero; return; }
        bool on = w.dynamo != 0;
        var top = Ui.ToUi(w.center + new Vector2(0f, w.radius));
        var r = Panel = Ui.Clamp(new Rect(top.x - 160, top.y - (on ? 168 : 128), 320, on ? 158 : 118));
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.92f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.7f));
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Турбина</b> · {MaterialDB.Names[w.mat]}", title);
        string text = $"{F(Mathf.Abs(w.Rpm), "0.0")} об/мин";
        if (on)
        {
            var n = NetOf(w);
            float turn = Mathf.Abs(w.Rpm) > 0.05f ? w.watts * 60f / Mathf.Abs(w.Rpm) : 0f;
            text += $" · динамо, ротор: {(w.dynamo == Mat.Steel ? "стальной магнит" : "железный")}\nСейчас <b>{Watts(w.watts)}</b>, {Joules(turn)} за оборот, загружено на {w.dynamoLoad * 100f:0}%\n"
                + (n == null ? "<color=#ffc060>Не подключено: Электрика → Провод</color>" : $"Сеть: {About(n)}")
                + (n != null && w.dynamoLoad < 0.02f && w.could > 1f ? "\n<color=#aaa>Ток никому не нужен: колесо крутится свободно</color>" : "");
        }
        else text += "\nЧтобы получать ток, поставьте на ось динамо: Электрика → Динамо";
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, r.height - 66), text, small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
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
