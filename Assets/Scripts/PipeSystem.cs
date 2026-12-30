using System;
using System.Collections.Generic;
using UnityEngine;

/// Where a machine takes liquid from a pipe or gives it to one. Its tank is the machine's own.
public class FluidPort
{
    public Vector2Int at;           // the corner of cubes a pipe ends at
    public int dir;                 // the side it is on: 1 left, 3 right (as ValveSystem.DirOf)
    public bool output, spills;     // spills: without a pipe it pours into the world
    public ulong mask;              // input: what it takes
    public int cap;                 // particles its tank holds
    public float head;              // output: how high above itself the machine pushes the liquid (cubes)
    public string name;
    public string blocked;          // output: why a pipe does not take it (null: it does, or there is none)
    public readonly Fluid tank = new Fluid();
}

/// Pipes, pumps and taps. Pipes run behind everything on the back layer, level, upright or at 45 degrees; what is in them is
/// numbers on the CPU, the world sees only the free ends (Intakes, SpoutK).
/// - Communicating vessels: a pipe carries both ways, from where the liquid stands higher to where it is lower, and it never
///   climbs over that level by itself. Every pump on the way adds PumpLift cubes one way and lets nothing back.
///   How much flows where is worked out in Hydraulics.cs.
/// - A tap closes the point it sits on in both directions, by hand or by a signal, and lets through only the liquids ticked.
/// - Nothing is lost: particles in = particles out + what is in the pipes (Taken, Given).
public partial class PipeSystem
{
    const int C = FluidSim.Cube;
    public const float Rate = 6f * FluidSim.PartPerCube;      // particles a second through a pipe
    const float PerCube = 4f;                                 // particles in one cube of its length
    const float Speed = Rate / PerCube;                       // cubes a second
    public static int Lift => Upgrades.Now.PumpLift;              // of a pump, with what has been bought
    public const int PumpLift = 80, CubesPerIngot = 8;
    // Above it nothing is let out into the world. Well above what the rain fills the world up to (Weather.Limit), else after a
    // few rains no pipe in the world would run any more; the rest is left for steam and melts.
    public const int MaxParticles = FluidSim.Capacity * 15 / 16;
    public const float PumpWatts = 30f;
    const int SpoutEvery = 5, SpoutMost = 12, HoldMost = 24;

    public class Slug { public int mat, n; public float temp, head; public float Length => n / PerCube; public float Tail => head - Length; }     // head: its end nearer to b, cubes from a

    public class Pipe
    {
        public Vector2Int a, b;                 // corners of cubes; as it was drawn, it carries both ways
        public int mat, paid;                   // paid: ingots, what taking it down gives back
        public readonly List<Slug> slugs = new List<Slug>();       // the first is nearest to b
        public Node from, to;                   // at a and at b
        public bool whole;                      // full from end to end: one end pushes the other
        public int low = 1;                     // the end liquid runs to when it is not full: 0 a, 1 b
        public readonly float[] flow = new float[2], due = new float[2];     // particles a second into it at a and at b; those that are due
        public float moved;                     // smoothed particles a second, for people
        public int way;                         // where it goes now: 1 to b, -1 to a, 0 stands
        public float phase;                     // how far the streaks in it have run
        public float skinT, skinAt, skinTill;   // what it stands in: how hot, where (cubes from a), good until then
        public float cook;                      // s it has been too hot for it
        // of the pumps in it, from a to b
        public float lift, pace;                // cubes; share of their current
        public bool onlyToB, onlyToA;           // a pump lets nothing back
        public float Len => ((Vector2)(b - a)).magnitude;
        public Vector2 Dir => ((Vector2)(b - a)).normalized;
        public int Total { get { int s = 0; foreach (var k in slugs) s += k.n; return s; } }
        public int Cap => Mathf.Max(1, Mathf.FloorToInt(Len * PerCube + 1e-3f));
        public Node End(int e) => e == 0 ? from : to;
        public float HeightAt(float cubes) => a.y + (b.y - a.y) * cubes / Len;
        public bool On(Vector2Int p) => (b.x - a.x) * (p.y - a.y) == (b.y - a.y) * (p.x - a.x)
            && p.x >= Mathf.Min(a.x, b.x) && p.x <= Mathf.Max(a.x, b.x) && p.y >= Mathf.Min(a.y, b.y) && p.y <= Mathf.Max(a.y, b.y);
        public Vector2 At(float cubes) => ((Vector2)a + Dir * cubes) * C;
    }

    /// A point where pipes meet or end.
    public class Node
    {
        public Vector2Int at;
        public readonly List<(Pipe p, int e)> arms = new List<(Pipe, int)>();     // pipes that end here, with which end
        public FluidPort port;                  // of a machine
        public Tap tap;
        public readonly Fluid hold = new Fluid();       // on its way from one pipe to the next
        public float head;                      // how high the liquid would rise from here (world cubes)
        public float outflow, due;              // particles a second into the world or a machine (less than nothing: out of it)
        // a free end
        public bool known, wet, shutIn;         // looked at; stands in liquid or gas; no free cube around it
        public bool gas, sky;                   // it is gas; nothing over it up to the clouds
        public float level;                     // of the liquid it stands in
        public float give = 1f, take = 1f;      // what the world gives and takes of what was asked for
        public bool asked;                      // an intake is under way
        public float flare;                     // the time gas burnt here last
        public ulong[] accept = new ulong[0];   // per arm: what can go on through that pipe
        public bool Mouth => arms.Count == 1 && port == null;
        public bool Shut => tap != null && tap.Closed;
        public ulong Pass => tap != null ? tap.mask : ulong.MaxValue;
    }

    public class Pump : IPowered
    {
        public Vector2Int at;
        public Pipe pipe;
        public bool back;                       // pushes from b to a
        public bool busy;                       // there is something it could lift
        public bool Off;                        // told to stand still by a signal
        public float cook;                      // s it has had a voltage it is not made for
        /// The more it moves, the more it takes.
        public float Wants => busy && !Off ? PumpWatts * Mathf.Lerp(0.2f, 1f, pipe.moved / (Rate * Upgrades.Now.Flow)) : 0f;
        public float Power { get; set; }
        public bool Runs => !Off && Power >= PowerSystem.Dead;
        public Vector2 Dir => back ? -pipe.Dir : pipe.Dir;
    }

    public class Tap
    {
        public Vector2Int at;
        public ulong mask = AllFluids;         // what it lets through
        public bool hand, shut;                 // closed by the player, by a signal
        public bool Closed => hand || shut;
    }

    class Loose { public RectInt cubes; public Fluid what; }

    public readonly List<Pipe> Pipes = new List<Pipe>();
    public readonly List<Pump> Pumps = new List<Pump>();
    public readonly List<Tap> Taps = new List<Tap>();
    public readonly Dictionary<Vector2Int, Node> Nodes = new Dictionary<Vector2Int, Node>();
    /// What a free end lets in, if the player has chosen.
    public readonly Dictionary<Vector2Int, ulong> Filters = new Dictionary<Vector2Int, ulong>();
    readonly List<Loose> loose = new List<Loose>();
    Pipe selected;
    public Pipe Selected { get => selected; set { selected = value; SelectedTap = null; } }      // its panel is open
    public Tap SelectedTap;                     // ... or that of a tap on it
    public long Taken, Given;                   // particles through the free ends since the start (tests)

    /// Cold liquids: what a filter can choose from.
    public static readonly int[] Liquids = { Mat.Water, Mat.Clay, Mat.WetConcrete, Mat.Oil, Mat.Petrol, Mat.Diesel, Mat.LubeOil, Mat.Mazut, Mat.OilGas, Mat.Ethylene };     // to choose from
    /// Steam is not for pipes: it would have to turn into water in them.
    public const ulong Gases = 1ul << Mat.OilGas | 1ul << Mat.Ethylene;
    public static ulong AllFluids => AllLiquids | Gases;
    public static ulong AllLiquids { get { if (all == 0) for (int m = 1; m < Mat.Count; m++) if (MaterialDB.IsLiquid(m)) all |= 1ul << m; return all; } }
    static ulong all;

    readonly FluidSim sim;
    readonly MachineSystem machines;
    public ConstructionSystem Sites;
    readonly Intakes intakes;
    readonly FluidSim.SpoutGpu[] spouts = new FluidSim.SpoutGpu[FluidSim.MaxSpouts];
    readonly List<Action<int>> spoutDone = new List<Action<int>>();
    readonly List<Node> order = new List<Node>();      // neighbours stand next to each other where they can
    bool dirty = true, spouting, looking;
    int tick, gen, spoutTurn, portCount;

    public PipeSystem(FluidSim sim, MachineSystem machines, Intakes intakes) { this.sim = sim; this.machines = machines; this.intakes = intakes; intakes.Asking += () => { if (!dirty) foreach (var n in order) if (n.Mouth && !n.asked) Draw(n); }; }

    public void Clear()
    {
        Pipes.Clear(); Pumps.Clear(); Taps.Clear(); Nodes.Clear(); Filters.Clear(); loose.Clear(); order.Clear();
        Selected = null;
        Taken = Given = 0;
        Leaving = 0;
        dirty = true; spouting = looking = false;
        gen++;
    }

    public void Changed() => dirty = true;

    // ------------------------------------------------------------ putting up and taking down
    public static int Price(Vector2Int a, Vector2Int b) => Mathf.Max(1, Mathf.CeilToInt(((Vector2)(b - a)).magnitude / CubesPerIngot - 0.01f));

    public Pipe Between(Vector2Int a, Vector2Int b) => Pipes.Find(p => (p.a == a && p.b == b) || (p.a == b && p.b == a));

    /// The pieces it was made of: it is cut where a free end already lies on it, and cuts what it ends on.
    public List<Pipe> Add(Vector2Int a, Vector2Int b, int mat)
    {
        Cut(a); Cut(b);
        var cuts = new List<Vector2Int> { a };
        var way = new Pipe { a = a, b = b };
        foreach (var n in Ends()) if (n != a && n != b && way.On(n)) cuts.Add(n);
        cuts.Sort((p, q) => (p - a).sqrMagnitude.CompareTo((q - a).sqrMagnitude));
        cuts.Add(b);
        var made = new List<Pipe>();
        int left = Price(a, b);
        for (int i = 0; i + 1 < cuts.Count; i++)
        {
            var p = new Pipe { a = cuts[i], b = cuts[i + 1], mat = mat };
            p.paid = i + 2 == cuts.Count ? left : Mathf.Min(left, Price(p.a, p.b));
            left -= p.paid;
            made.Add(p);
            Pipes.Add(p);
        }
        dirty = true;
        return made;
    }

    /// Points where exactly one pipe begins or ends.
    IEnumerable<Vector2Int> Ends()
    {
        var count = new Dictionary<Vector2Int, int>();
        void One(Vector2Int p) { count.TryGetValue(p, out int k); count[p] = k + 1; }
        foreach (var p in Pipes) { One(p.a); One(p.b); }
        foreach (var kv in count) if (kv.Value == 1) yield return kv.Key;
    }

    void Cut(Vector2Int at)
    {
        for (int i = Pipes.Count - 1; i >= 0; i--)
        {
            var p = Pipes[i];
            if (p.a != at && p.b != at && p.On(at)) Split(i, at);
        }
        dirty = true;
    }

    /// Two pipes out of this one; what each has cost goes by its length. Those that only cross there stay whole.
    void Split(int i, Vector2Int at)
    {
        var p = Pipes[i];
        float mid = ((Vector2)(at - p.a)).magnitude;
        int beyond = Mathf.RoundToInt(p.paid * (1f - mid / p.Len));
        var second = new Pipe { a = at, b = p.b, mat = p.mat, paid = beyond, whole = p.whole, low = p.low };
        var first = new Pipe { a = p.a, b = at, mat = p.mat, paid = p.paid - beyond, whole = p.whole, low = p.low };
        foreach (var s in p.slugs)
        {
            // the part beyond the cut goes into the second piece
            int over = Mathf.Clamp(Mathf.RoundToInt((s.head - mid) * PerCube), 0, s.n);
            if (over > 0) second.slugs.Add(new Slug { mat = s.mat, n = over, temp = s.temp, head = s.head - mid });
            if (over < s.n) first.slugs.Add(new Slug { mat = s.mat, n = s.n - over, temp = s.temp, head = Mathf.Min(mid, s.head) });
        }
        Pipes[i] = first;
        Pipes.Add(second);
        foreach (var u in Pumps) if (u.pipe == p) u.pipe = first.On(u.at) ? first : second;
        if (Selected == p) Selected = null;
        dirty = true;
    }

    /// Takes a piece down; what was in it runs out there.
    public void Remove(Pipe p, bool refund = true)
    {
        if (!Pipes.Remove(p)) return;
        var mid = p.At(p.Len * 0.5f);
        var f = new Fluid();
        foreach (var s in p.slugs) f.Put(s.mat, s.n, s.temp);
        Pour(mid, f);
        for (int i = Pumps.Count - 1; i >= 0; i--) if (Pumps[i].pipe == p) RemovePump(Pumps[i], refund);
        for (int i = Taps.Count - 1; i >= 0; i--) if (PipeOver(Taps[i].at) == null) RemoveTap(Taps[i], refund);
        if (refund) machines.Refund(mid, MaterialDB.ItemOf[p.mat], p.paid);
        dirty = true;
    }

    public Pump AddPump(Vector2Int at, bool back = false)
    {
        var p = PipeOver(at);
        if (p == null || Pumps.Exists(x => x.at == at)) return null;
        var u = new Pump { at = at, pipe = p, back = back };
        Pumps.Add(u);
        dirty = true;
        return u;
    }

    public void RemovePump(Pump u, bool refund = true)
    {
        if (!Pumps.Remove(u)) return;
        if (refund) machines.Refund((Vector2)u.at * C, BuildCatalog.OptionOf(BuildCatalog.Kind.Pump, Mat.Metal));
        dirty = true;
    }

    /// A tap sits between two pieces: the pipe is cut there.
    public Tap AddTap(Vector2Int at)
    {
        if (PipeOver(at) == null || Taps.Exists(x => x.at == at)) return null;
        Cut(at);
        var t = new Tap { at = at };
        Taps.Add(t);
        dirty = true;
        return t;
    }

    public void RemoveTap(Tap t, bool refund = true)
    {
        if (!Taps.Remove(t)) return;
        if (SelectedTap == t) Selected = null;
        if (refund) machines.Refund((Vector2)t.at * C, BuildCatalog.OptionOf(BuildCatalog.Kind.Tap, Mat.Copper));
        dirty = true;
    }

    public Pipe PipeOver(Vector2Int at) => Pipes.Find(p => p.On(at));

    /// Liquid that has to go somewhere: out of a tank or a pipe that is gone, out of a dug deposit.
    public void Pour(Vector2 at, Fluid what)
    {
        if (what.Total == 0) return;
        var q = BuildUI.CubeAt(at);
        int r = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(what.Total / FluidSim.PartPerCube) * 0.5f), 1, 4);
        var f = new Fluid();
        foreach (var b in what.bits) f.Put(b.mat, b.n, b.temp);
        loose.Add(new Loose { cubes = new RectInt(q.x - r, q.y - r, 2 * r + 1, 2 * r + 3), what = f });
    }

    // ------------------------------------------------------------ the nets
    void Rebuild()
    {
        dirty = false;
        var old = new Dictionary<Vector2Int, Node>(Nodes);
        Nodes.Clear();
        Node Of(Vector2Int at)
        {
            if (Nodes.TryGetValue(at, out var n)) return n;
            n = Nodes[at] = new Node { at = at, head = at.y, level = at.y };
            if (!old.TryGetValue(at, out var was)) return n;
            foreach (var b in was.hold.bits) n.hold.Put(b.mat, b.n, b.temp);
            n.head = was.head; n.known = was.known; n.wet = was.wet; n.shutIn = was.shutIn; n.gas = was.gas; n.sky = was.sky; n.level = was.level; n.give = was.give; n.take = was.take; n.flare = was.flare; n.asked = was.asked;
            old.Remove(at);
            return n;
        }
        foreach (var p in Pipes) { p.from = Of(p.a); p.to = Of(p.b); p.from.arms.Add((p, 0)); p.to.arms.Add((p, 1)); }
        foreach (var kv in old) if (kv.Value.hold.Total > 0) Pour((Vector2)kv.Key * C, kv.Value.hold);
        foreach (var t in Taps) if (Nodes.TryGetValue(t.at, out var n)) n.tap = t;
        portCount = CountPorts();
        foreach (var m in machines.List)
            foreach (var f in m.fluids) { f.blocked = null; if (Nodes.TryGetValue(f.at, out var n)) n.port = f; }
        // a free end at a site that needs a liquid feeds it; at the machine that came of it the end is shut, else what still
        // comes would run out there
        foreach (var n in Nodes.Values)
        {
            if (!n.Mouth) continue;
            n.port = Sites.List.Find(s => !s.behind && s.Drinks(n.at))?.Tap;
            if (n.port == null && machines.List.Exists(m => MachineSystem.TakesLiquid(m.kind) && Site.Touches(m.Rect, n.at))) n.port = Plug;
        }
        // along the pipes, so that a change runs through the list in one go
        order.Clear();
        var seen = new HashSet<Node>();
        var queue = new Queue<Node>();
        foreach (var start in Nodes.Values)
        {
            if (!seen.Add(start)) continue;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var n = queue.Dequeue();
                order.Add(n);
                foreach (var (p, e) in n.arms) if (seen.Add(p.End(1 - e))) queue.Enqueue(p.End(1 - e));
            }
        }
        Accepts();
        Look();
        Solve();
    }

    /// What can go on through every pipe from each of its ends: a tap or a machine further on may take only some liquids, and
    /// what cannot pass there must not even start, it would stop the pipe up.
    void Accepts()
    {
        foreach (var n in order) { n.accept = new ulong[n.arms.Count]; for (int k = 0; k < n.arms.Count; k++) n.accept[k] = ulong.MaxValue; }
        for (int round = 0; round < 12; round++)
        {
            bool more = false;
            foreach (var n in order)
                for (int k = 0; k < n.arms.Count; k++)
                {
                    var (p, e) = n.arms[k];
                    var far = p.End(1 - e);
                    ulong on = 0ul;
                    if (far.port != null) on |= far.port.output ? 0ul : far.port.mask;
                    else if (far.Mouth) on = ulong.MaxValue;
                    for (int j = 0; j < far.arms.Count; j++) if (far.arms[j].p != p) on |= far.accept[j];
                    on &= far.Pass;
                    if (on != n.accept[k]) { n.accept[k] = on; more = true; }
                }
            if (!more) break;
        }
    }

    // ------------------------------------------------------------ every tick
    public void Update(float dt)
    {
        int ports = CountPorts();
        tick = (tick + 1) % 1000000;
        if (dirty || ports != portCount) Rebuild();
        else if (tick % 6 == 0) Solve();
        if (tick % 12 == 0) Look();
        foreach (var p in Pipes) Carry(p, dt);
        foreach (var n in order) Trade(n, dt);
        if (tick % SpoutEvery == 0 && !spouting) Spout();
        Melt(dt);
    }

    static readonly FluidPort Plug = new FluidPort { name = "Заглушка" };       // takes nothing

    /// Changes when a machine or a site that pipes may join comes or goes.
    int CountPorts()
    {
        int n = 0;
        foreach (var m in machines.List) { n += m.fluids.Count; if (MachineSystem.TakesLiquid(m.kind)) n += 1000 + 31 * m.origin.x + 7919 * m.origin.y; }
        foreach (var s in Sites.List) if (s.Wet) n += 500000 + 31 * s.cubes.x + 7919 * s.cubes.y;
        return n;
    }

    static RectInt End(Vector2Int at) => new RectInt(at.x - 1, at.y - 1, 2, 2);

    Vector2Int? scout;          // where the player is about to begin a pipe
    float scoutLevel, scoutAsked = -9f;
    bool scoutWet;

    /// How high the liquid stands at a point, for the ghost of a pipe; false: it is dry there, or not known yet.
    public bool Surface(Vector2Int at, out float level)
    {
        if (scout != at) { scout = at; scoutWet = false; scoutAsked = -9f; }
        if (Time.unscaledTime - scoutAsked > 0.2f && !looking) { scoutAsked = Time.unscaledTime; Look(); }      // on pause too
        level = scoutLevel;
        return scoutWet;
    }

    readonly List<Node> lookedAt = new List<Node>();
    readonly List<(Vector2Int at, ulong gases)> looks = new List<(Vector2Int, ulong)>();

    /// How high the liquid stands around every free end (LevelK).
    void Look()
    {
        if (looking) return;
        lookedAt.Clear(); looks.Clear();
        foreach (var n in order) if (n.Mouth && looks.Count < FluidSim.MaxLevels - 1) { lookedAt.Add(n); ulong gases = InletMask(n) & Gases; looks.Add((n.at, gases != 0ul ? gases : Gases)); }
        AskSkins();
        var asked = scout;
        if (asked != null && Time.unscaledTime - scoutAsked < 1f) looks.Add((asked.Value, 0ul)); else asked = null;
        if (looks.Count == 0) return;
        looking = true;
        int g = gen;
        sim.RunLevels(looks, r =>
        {
            if (g != gen) return;
            looking = false;
            if (r == null) return;
            if (asked != null && scout == asked) { scoutLevel = r[r.Length - 1].x; scoutWet = r[r.Length - 1].y > 0.5f; }
            for (int i = 0; i < lookedAt.Count; i++)
            {
                var n = lookedAt[i];
                // gas in a closed space presses into the pipe, or back out of it, as if it stood so high there
                float gas = r[i].w > 0.01f ? r[i].w : 0f;
                if (gas > 0f) r[i].x = n.at.y + GasRise * gas;
                bool wet = r[i].y > 0.5f || gas > 0f;
                n.sky = r[i].w < -0.5f;
                n.gas = gas > 0f;
                n.shutIn = r[i].y < -0.5f;
                n.level = !wet ? n.at.y : n.known && n.wet && Mathf.Abs(r[i].x - n.level) < 4f ? Mathf.Lerp(n.level, r[i].x, 0.35f) : r[i].x;
                n.wet = wet;
                n.known = true;
                if (n.arms.Count > 0) Skin(n.arms[0].p, n.arms[0].e == 0 ? 0f : n.arms[0].p.Len, r[i].z);
            }
            for (int i = 0; i < skins.Count; i++) Skin(skins[i].p, skins[i].at, r[lookedAt.Count + i].z);
        });
    }

    /// Out of the world.
    void Draw(Node n)
    {
        if (n.Shut || n.outflow >= -0.01f) return;
        var (p, _) = n.arms[0];
        int room = Mathf.Min(HoldMost - n.hold.Total, Mathf.FloorToInt(-n.due));
        if (room <= 0) return;
        ulong mask = InletMask(n);
        int g = gen, came = 0;
        var at = n.at;
        n.asked = intakes.Ask(End(at), mask, room, 1e9f, (mat, k, temp) =>
        {
            if (g != gen) return;
            Taken += k;
            came += k;
            if (Nodes.TryGetValue(at, out var now)) { now.hold.Put(mat, k, temp); now.due += k; return; }
            var back = new Fluid();             // the pipe was taken down meanwhile
            back.Put(mat, k, temp);
            Taken -= k;
            Pour((Vector2)at * C, back);
        }, () =>
        {
            n.asked = false;
            if (g != gen || !Nodes.TryGetValue(at, out var now)) return;
            now.asked = false;
            now.give = came * 2 < room && now.hold.Total <= came ? Mathf.Max(0.05f, now.give * 0.75f) : Mathf.Min(1f, now.give + 0.1f);
        });
    }

    /// What a free end takes out of the world: the player's choice and what the net has a use for.
    ulong InletMask(Node n) => (Filters.TryGetValue(n.at, out ulong chosen) ? chosen : AllFluids) & n.Pass & (n.accept.Length > 0 ? n.accept[0] : ulong.MaxValue);

    /// Into the world: free ends, machines without a pipe, what was spilt.
    void Spout()
    {
        int count = 0;
        bool full = sim.AliveParticles > MaxParticles;
        spoutDone.Clear();
        void Ask(RectInt c, int mat, float temp, int n, Action<int> done, Vector2 vel = default)
        {
            spouts[count++] = new FluidSim.SpoutGpu { x0 = c.xMin, y0 = c.yMin, x1 = c.xMax - 1, y1 = c.yMax - 1, mat = mat, count = (uint)n, temp = temp, full = MaterialDB.IsGas(mat) ? GasFull : SpoutFull, vx = vel.x, vy = vel.y };
            spoutDone.Add(done);
        }
        for (int i = loose.Count - 1; i >= 0 && count < FluidSim.MaxSpouts; i--)
        {
            var l = loose[i];
            if (l.what.Total == 0) { loose.RemoveAt(i); continue; }
            int n = l.what.Take(64, out int mat, out float temp);
            if (MaterialDB.IsGas(mat)) continue;                                // gone with the wind
            Ask(l.cubes, mat, temp, n, put => { l.what.Return(mat, n - put, temp); if (put == 0) l.cubes = new RectInt(l.cubes.x - 1, l.cubes.y - 1, Mathf.Min(24, l.cubes.width + 2), Mathf.Min(24, l.cubes.height + 2)); });
        }
        if (!full)
        {
            foreach (var m in machines.List)
                foreach (var f in m.fluids)
                {
                    if (!f.output || !f.spills || f.tank.Total == 0 || count >= FluidSim.MaxSpouts || (Nodes.TryGetValue(f.at, out var there) && there.port == f)) continue;
                    int n = f.tank.Take(SpoutMost, out int mat, out float temp);
                    Ask(new RectInt(f.at.x - (f.dir == 1 ? 2 : 0), f.at.y - 1, 2, 2), mat, temp, n, put => { f.tank.Return(mat, n - put, temp); Given += put; });
                }
            for (int i = 0; i < order.Count && count < FluidSim.MaxSpouts; i++)
            {
                var n = order[(i + spoutTurn) % order.Count];
                if (!n.Mouth || n.Shut || n.outflow < 0f || n.hold.Total == 0) continue;
                int k = n.hold.TakeOf(ulong.MaxValue, SpoutMost, out int mat, out float temp);
                if (MaterialDB.IsGas(mat) && n.sky) { n.flare = GameClock.Now; Given += k; Flare(n.at, k); continue; }
                Leaving += k;
                Ask(End(n.at), mat, temp, k, put =>
                {
                    Given += put;
                    Leaving -= k;
                    n.take = put * 2 < k ? Mathf.Max(0.05f, n.take * 0.75f) : Mathf.Min(1f, n.take + 0.1f);
                    if (put == k) return;
                    if (Nodes.TryGetValue(n.at, out var now)) { now.hold.Return(mat, k - put, temp); return; }
                    var back = new Fluid();
                    back.Put(mat, k - put, temp);
                    Pour((Vector2)n.at * C, back);
                }, Jet(n));
            }
            spoutTurn++;
        }
        if (count == 0) return;
        spouting = true;
        int g = gen;
        var done = spoutDone.ToArray();
        sim.RunSpouts(spouts, count, res =>
        {
            if (g != gen) return;
            spouting = false;
            for (int i = 0; i < done.Length; i++) done[i](res == null ? 0 : (int)res[i]);
        });
    }

    const float JetShare = 0.9f, SideJet = 6f;        // of the height the pressure is good for; units a second out of an end that does not look up

    /// How fast it leaves a free end (units a second). One that looks up is a fountain: the liquid tries to get as high as it
    /// stands in the tower. Out of any other it just runs, else a tank could not be filled from its rim.
    Vector2 Jet(Node n)
    {
        float over = n.head - n.at.y;
        if (over <= 0f || (n.wet && n.level - n.at.y > 1.5f)) return Vector2.zero;       // deep under water it only fills the tank
        var (p, e) = n.arms[0];
        var dir = e == 1 ? p.Dir : -p.Dir;
        float v = Mathf.Sqrt(2f * FluidSim.Gravity * over * C * JetShare);
        return dir * (dir.y > 0.3f ? v : Mathf.Min(v, SideJet));
    }

    /// How full a cube may be made (1: as liquid at rest). A little more, else a tank could not be filled from below.
    public static float SpoutFull = 1.15f;
    /// Gas comes with pressure and pushes its way in among the steam of a boiling tank.
    const float GasFull = 2.5f;

    /// Gas at an end under the open sky burns; under a roof it comes out as particles.
    void Flare(Vector2Int at, int n) => sim.Heat((Vector2)at * C + new Vector2(0f, 3f), 3f, 40f * n);

    /// On its way out of an end, not seen in the world yet.
    public int Leaving { get; private set; }
    public int InPipes { get { int s = 0; foreach (var p in Pipes) s += p.Total; foreach (var n in Nodes.Values) s += n.hold.Total; return s; } }
}
