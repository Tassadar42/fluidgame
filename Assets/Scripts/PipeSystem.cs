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

/// Pipes and pumps. Pipes run behind everything on the back layer, level, upright or at 45 degrees, and carry liquid from their
/// beginning to their end; what is in them is numbers on the CPU, the world sees only the free ends (Intakes, SpoutK).
/// - Pipes that meet are one net: where several leave a point the flow splits evenly.
/// - It flows by itself if the way out is lower than the way in; every pump on the way adds PumpLift cubes.
/// - Nothing is lost: particles in = particles out + what is in the pipes (Taken, Given).
public partial class PipeSystem
{
    const int C = FluidSim.Cube;
    public const float Rate = 6f * FluidSim.PartPerCube;      // particles a second through a pipe
    const float PerCube = 4f;                                 // particles in one cube of its length
    const float Speed = Rate / PerCube;                       // cubes a second
    public static int Lift => Upgrades.Now.PumpLift;              // of a pump, with what has been bought
    public const int PumpLift = 80, CubesPerIngot = 8, MaxParticles = 200000;
    public const float PumpWatts = 30f, HotShare = 0.6f;      // takes nothing hotter than this share of its own melting point
    const int SpoutEvery = 5, SpoutMost = 12;

    public class Slug { public int mat, n; public float temp, head; public float Length => n / PerCube; }     // head: how far its front has come

    public class Pipe
    {
        public Vector2Int a, b;                 // corners of cubes; flows from a to b
        public int mat, paid;                   // paid: ingots, what taking it down gives back
        public readonly List<Slug> slugs = new List<Slug>();       // the first is nearest to b
        public Node from, to;
        public bool live;                       // the net has a way out for what is in it
        public float speed = 1f, budget;
        public float moved;                     // smoothed particles a second, for people
        public float phase;                     // how far the streaks in it have run
        public float Len => ((Vector2)(b - a)).magnitude;
        public Vector2 Dir => ((Vector2)(b - a)).normalized;
        public int Total { get { int s = 0; foreach (var k in slugs) s += k.n; return s; } }
        /// Particles that fit in at its beginning.
        public int Room
        {
            get
            {
                float tail = Len;
                if (slugs.Count > 0) { var l = slugs[slugs.Count - 1]; tail = l.head - l.Length; }
                return Mathf.Max(0, Mathf.FloorToInt(tail * PerCube + 1e-3f));
            }
        }
        public bool On(Vector2Int p) => (b.x - a.x) * (p.y - a.y) == (b.y - a.y) * (p.x - a.x)
            && p.x >= Mathf.Min(a.x, b.x) && p.x <= Mathf.Max(a.x, b.x) && p.y >= Mathf.Min(a.y, b.y) && p.y <= Mathf.Max(a.y, b.y);
        public Vector2 At(float cubes) => ((Vector2)a + Dir * cubes) * C;
    }

    public class Node
    {
        public Vector2Int at;
        public readonly List<Pipe> ins = new List<Pipe>(), outs = new List<Pipe>();
        public FluidPort port;                  // of a machine
        public int turn;
        public float head;
        public bool asked;                      // an intake is under way
        public float flare;                     // the time gas burnt here last
        public bool Inlet => ins.Count == 0 && port == null;
        public bool Outlet => outs.Count == 0 && port == null;
    }

    public class Pump : IPowered
    {
        public Vector2Int at;
        public Pipe pipe;
        public bool busy;                       // there is something it could lift
        public bool Off;                        // told to stand still by a signal
        public float Wants => busy && !Off ? PumpWatts : 0f;
        public float Power { get; set; }
    }

    class Loose { public RectInt cubes; public Fluid what; }

    public readonly List<Pipe> Pipes = new List<Pipe>();
    public readonly List<Pump> Pumps = new List<Pump>();
    public readonly Dictionary<Vector2Int, Node> Nodes = new Dictionary<Vector2Int, Node>();
    /// What an inlet lets in, if the player has chosen.
    public readonly Dictionary<Vector2Int, ulong> Filters = new Dictionary<Vector2Int, ulong>();
    readonly List<Loose> loose = new List<Loose>();
    public Pipe Selected;                       // its panel is open
    public long Taken, Given;                   // particles through the free ends since the start (tests)

    /// Cold liquids: what a filter can choose from.
    public static readonly int[] Liquids = { Mat.Water, Mat.Oil, Mat.Petrol, Mat.Diesel, Mat.Mazut };
    public static ulong AllLiquids { get { if (all == 0) for (int m = 1; m < Mat.Count; m++) if (MaterialDB.IsLiquid(m)) all |= 1ul << m; return all; } }
    static ulong all;

    readonly FluidSim sim;
    readonly MachineSystem machines;
    readonly Intakes intakes;
    readonly FluidSim.SpoutGpu[] spouts = new FluidSim.SpoutGpu[FluidSim.MaxSpouts];
    readonly List<Action<int>> spoutDone = new List<Action<int>>();
    bool dirty = true, spouting;
    int tick, gen, spoutTurn, portCount;

    public PipeSystem(FluidSim sim, MachineSystem machines, Intakes intakes) { this.sim = sim; this.machines = machines; this.intakes = intakes; intakes.Asking += () => { if (!dirty) foreach (var n in Nodes.Values) if (n.Inlet && !n.asked) Draw(n); }; }

    public void Clear()
    {
        Pipes.Clear(); Pumps.Clear(); Nodes.Clear(); Filters.Clear(); loose.Clear();
        Selected = null;
        Taken = Given = 0;
        Leaving = 0;
        dirty = true; spouting = false;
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
            if (p.a == at || p.b == at || !p.On(at)) continue;
            float mid = ((Vector2)(at - p.a)).magnitude;
            var second = new Pipe { a = at, b = p.b, mat = p.mat, paid = p.paid / 2 };
            var first = new Pipe { a = p.a, b = at, mat = p.mat, paid = p.paid - p.paid / 2 };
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
        }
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
        if (refund) machines.Refund(mid, MaterialDB.ItemOf[p.mat], p.paid);
        dirty = true;
    }

    public Pump AddPump(Vector2Int at)
    {
        var p = PipeOver(at);
        if (p == null || Pumps.Exists(x => x.at == at)) return null;
        var u = new Pump { at = at, pipe = p };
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
            n = Nodes[at] = new Node { at = at };
            if (old.TryGetValue(at, out var was)) { n.turn = was.turn; n.flare = was.flare; }
            return n;
        }
        foreach (var p in Pipes) { p.from = Of(p.a); p.to = Of(p.b); p.from.outs.Add(p); p.to.ins.Add(p); }
        portCount = 0;
        foreach (var m in machines.List)
            foreach (var f in m.fluids) { portCount++; if (Nodes.TryGetValue(f.at, out var n) && (f.output ? n.ins.Count == 0 : n.outs.Count == 0)) n.port = f; }
        Pressure();
    }

    /// How high the liquid gets everywhere, and which pipes lead to an end it reaches.
    void Pressure()
    {
        Reach(u => 0f);
        var free = new HashSet<Pipe>();
        foreach (var p in Pipes) if (p.live) free.Add(p);
        Reach(u => Lift);
        foreach (var u in Pumps) u.busy = u.pipe.live && (u.pipe.slugs.Count > 0 || Fed(u.pipe));
        Reach(u => !u.Off && u.Power >= PowerSystem.Dead ? Lift : 0f);
        float flow = Upgrades.Now.Flow;
        foreach (var p in Pipes) p.speed = flow;
        // a weak pump: everything behind and before it goes at its pace
        for (int round = 0; round < 24; round++)
        {
            bool more = false;
            foreach (var p in Pipes)
            {
                if (!p.live || free.Contains(p)) continue;
                float s = p.speed;
                foreach (var u in Pumps) if (u.pipe == p && !u.Off && u.Power >= PowerSystem.Dead) s = Mathf.Min(s, u.Power * flow);
                foreach (var q in p.to.outs) if (q.live) s = Mathf.Min(s, Mathf.Max(q.speed, 0.05f));
                foreach (var q in p.from.ins) if (q.live) s = Mathf.Min(s, Mathf.Max(q.speed, 0.05f));
                if (s < p.speed - 1e-4f) { p.speed = s; more = true; }
            }
            if (!more) break;
        }
    }

    /// How high the liquid would get from this point or in this pipe, as things stand (with the pumps there are).
    public float HeadAt(Vector2Int at)
    {
        if (Nodes.TryGetValue(at, out var n) && n.head > float.MinValue) return n.head;
        var p = PipeOver(at);
        if (p != null) return HeadAt(p);
        foreach (var m in machines.List) foreach (var f in m.fluids) if (f.at == at && f.output) return at.y + f.head;
        return at.y;
    }

    public float HeadAt(Pipe p)
    {
        float h = p.from != null && p.from.head > float.MinValue ? p.from.head : p.a.y;
        foreach (var u in Pumps) if (u.pipe == p) h += Lift;
        return h;
    }

    bool Fed(Pipe p)
    {
        // something may come from before it
        var seen = new HashSet<Pipe> { p };
        var queue = new Queue<Pipe>();
        queue.Enqueue(p);
        while (queue.Count > 0)
        {
            var q = queue.Dequeue();
            if (q.slugs.Count > 0 || (q.from.port != null ? q.from.port.tank.Total > 0 : q.from.asked)) return true;
            foreach (var b in q.from.ins) if (seen.Add(b)) queue.Enqueue(b);
        }
        return false;
    }

    void Reach(Func<Pump, float> lift)
    {
        foreach (var n in Nodes.Values) n.head = n.ins.Count == 0 ? n.at.y + (n.port?.head ?? 0f) : float.MinValue;
        for (int round = 0; round < Pipes.Count + 1; round++)
        {
            bool more = false;
            foreach (var p in Pipes)
            {
                if (p.from.head == float.MinValue) continue;
                float h = p.from.head;
                foreach (var u in Pumps) if (u.pipe == p) h += lift(u);
                if (h > p.to.head + 0.01f && h < 1e5f) { p.to.head = h; more = true; }
            }
            if (!more) break;
        }
        foreach (var p in Pipes) p.live = p.to.outs.Count == 0 && p.to.head >= p.to.at.y;
        for (int round = 0; round < Pipes.Count + 1; round++)
        {
            bool more = false;
            foreach (var p in Pipes) if (!p.live && p.to.outs.Exists(q => q.live)) { p.live = true; more = true; }
            if (!more) break;
        }
    }

    /// Why nothing moves in it; null: it does, or could.
    public string Why(Pipe p)
    {
        if (p.live) return p.slugs.Count > 0 && p.moved < 0.5f ? "Дальше нет места: конец занят" : null;
        float best = float.MinValue, low = float.MaxValue;
        var seen = new HashSet<Pipe>();
        void Go(Pipe q) { if (!seen.Add(q)) return; if (q.to.outs.Count == 0) { low = Mathf.Min(low, q.to.at.y); best = Mathf.Max(best, q.to.head); } foreach (var o in q.to.outs) Go(o); }
        Go(p);
        if (low == float.MaxValue) return "У трубы нет конца";
        return $"Не хватает напора: нужно поднять ещё на {Mathf.CeilToInt(low - best)} куб." + (Pumps.Exists(u => u.busy && u.Power < PowerSystem.Dead) ? " Насосу нет тока" : " Поставьте насос");
    }

    // ------------------------------------------------------------ flow
    public void Update(float dt)
    {
        int ports = 0;
        foreach (var m in machines.List) ports += m.fluids.Count;
        if (dirty || ports != portCount) Rebuild();
        else if (++tick % 10 == 0) Pressure();
        foreach (var p in Pipes)
        {
            p.moved = Mathf.Lerp(p.moved, 0f, dt);
            if (!p.live) continue;
            if (p.moved > 1f) p.phase = Mathf.Repeat(p.phase + Speed * p.speed * dt, 3f);
            p.budget = Mathf.Min(p.budget + Rate * p.speed * dt, 16f);
            float limit = p.Len;
            for (int i = 0; i < p.slugs.Count; i++)
            {
                var s = p.slugs[i];
                s.head = Mathf.Min(s.head + Speed * p.speed * dt, limit);
                limit = s.head - s.Length;
                if (i == 0 || p.slugs[i - 1].mat != s.mat || p.slugs[i - 1].head - p.slugs[i - 1].Length > s.head + 0.05f) continue;
                Join(p.slugs[i - 1], s);           // caught up with the same
                p.slugs.RemoveAt(i--);
            }
        }
        foreach (var n in Nodes.Values)
        {
            if (n.port != null && n.port.output) Fill(n);
            foreach (var p in n.ins)
            {
                if (n.outs.Count > 0)
                    while (Arrived(p) is int k && k > 0 && Push(n, p.slugs[0].mat, Mathf.Min(k, 4), p.slugs[0].temp) is int put && put > 0) TakeFront(p, put);
                else if (n.port != null && !n.port.output && Arrived(p) is int k && k > 0 && ((n.port.mask >> p.slugs[0].mat) & 1) != 0)
                {
                    int put = Mathf.Min(k, n.port.cap - n.port.tank.Total);
                    if (put <= 0) continue;
                    n.port.tank.Put(p.slugs[0].mat, put, p.slugs[0].temp);
                    TakeFront(p, put);
                }
            }
        }
        if (tick % SpoutEvery == 0 && !spouting) Spout();
        if (dirty) return;
        tick = tick % 1000000;
    }

    static void Join(Slug front, Slug back)
    {
        front.temp = (front.temp * front.n + back.temp * back.n) / (front.n + back.n);
        front.n += back.n;
    }

    /// Particles that may leave it now.
    static int Arrived(Pipe p) => p.live && p.slugs.Count > 0 && p.slugs[0].head >= p.Len - 0.02f ? Mathf.Min(p.slugs[0].n, (int)p.budget) : 0;

    static void TakeFront(Pipe p, int n)
    {
        p.budget -= n;
        p.moved += n * 1f;
        var s = p.slugs[0];
        if ((s.n -= n) <= 0) p.slugs.RemoveAt(0);
    }

    static int Enter(Pipe p, int mat, int n, float temp)
    {
        n = Mathf.Min(n, p.Room);
        if (n <= 0) return 0;
        var last = p.slugs.Count > 0 ? p.slugs[p.slugs.Count - 1] : null;
        var s = new Slug { mat = mat, n = n, temp = temp, head = n / PerCube };
        if (last != null && last.mat == mat && last.head - last.Length <= s.head + 0.6f)
        {
            Join(last, s);
            last.head = Mathf.Max(last.head, last.Length);
        }
        else p.slugs.Add(s);
        return n;
    }

    /// Into the pipes that leave this point, turn by turn; returns how many found room.
    static int Push(Node n, int mat, int count, float temp)
    {
        int put = 0;
        for (int tries = 0; tries < n.outs.Count && put < count; tries++)
        {
            var p = n.outs[n.turn++ % n.outs.Count];
            if (p.live) put += Enter(p, mat, count - put, temp);
        }
        return put;
    }

    /// Out of a machine's tank.
    void Fill(Node n)
    {
        n.port.blocked = null;
        for (int k = 0; k < 4 && n.port.tank.Total > 0; k++)
        {
            foreach (var p in n.outs)
                if (n.port.tank.bits[0].temp > HotShare * sim.MatTable[p.mat].hotT) { n.port.blocked = $"{MaterialDB.Names[n.port.tank.First]} слишком горяча для трубы"; return; }
            if (!n.outs.Exists(p => p.live)) { n.port.blocked = "Труба не течёт: не хватает напора"; return; }
            int got = n.port.tank.Take(4, out int mat, out float temp), put = Push(n, mat, got, temp);
            n.port.tank.Return(mat, got - put, temp);
            if (put < got) return;
        }
    }

    static RectInt End(Vector2Int at) => new RectInt(at.x - 1, at.y - 1, 2, 2);

    /// Out of the world.
    void Draw(Node n)
    {
        int room = 0;
        float hot = 1e9f;
        foreach (var p in n.outs) { if (p.live) room += p.Room; hot = Mathf.Min(hot, HotShare * sim.MatTable[p.mat].hotT); }
        if (room <= 0) return;
        ulong mask = Filters.TryGetValue(n.at, out ulong chosen) ? chosen : AllLiquids;
        int g = gen;
        var at = n.at;
        n.asked = intakes.Ask(End(at), mask, Mathf.Min(room, 24), hot, (mat, k, temp) =>
        {
            if (g != gen) return;
            Taken += k;
            int put = Nodes.TryGetValue(at, out var now) && now.Inlet ? Push(now, mat, k, temp) : 0;
            if (put == k) return;
            var back = new Fluid();             // the pipe was taken down meanwhile
            back.Put(mat, k - put, temp);
            Taken -= k - put;
            Pour((Vector2)at * C, back);
        }, () => { n.asked = false; });
    }

    /// Into the world: free ends, machines without a pipe, what was spilt.
    void Spout()
    {
        int count = 0;
        bool full = sim.AliveParticles > MaxParticles;
        spoutDone.Clear();
        void Ask(RectInt c, int mat, float temp, int n, Action<int> done)
        {
            spouts[count++] = new FluidSim.SpoutGpu { x0 = c.xMin, y0 = c.yMin, x1 = c.xMax - 1, y1 = c.yMax - 1, mat = mat, count = (uint)n, temp = temp, full = SpoutFull };
            spoutDone.Add(done);
        }
        for (int i = loose.Count - 1; i >= 0 && count < FluidSim.MaxSpouts; i--)
        {
            var l = loose[i];
            if (l.what.Total == 0) { loose.RemoveAt(i); continue; }
            int n = l.what.Take(64, out int mat, out float temp);
            if (mat == Mat.OilGas) continue;                                // gone with the wind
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
            var ends = new List<Pipe>();
            foreach (var n in Nodes.Values) if (n.Outlet) ends.AddRange(n.ins);
            for (int i = 0; i < ends.Count && count < FluidSim.MaxSpouts; i++)
            {
                var p = ends[(i + spoutTurn) % ends.Count];
                int k = Mathf.Min(SpoutMost, Arrived(p));
                if (k <= 0) continue;
                int mat = p.slugs[0].mat;
                float temp = p.slugs[0].temp;
                TakeFront(p, k);
                if (mat != Mat.OilGas) Leaving += k;
                if (mat == Mat.OilGas) { p.to.flare = GameClock.Now; Given += k; Flare(p.to.at, k); continue; }
                Ask(End(p.b), mat, temp, k, put =>
                {
                    Given += put;
                    Leaving -= k;
                    p.moved -= k - put;
                    if (put < k) p.slugs.Insert(0, new Slug { mat = mat, n = k - put, temp = temp, head = p.Len });
                });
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

    /// How full a cube may be made (1: as liquid at rest). A little more, else a tank could not be filled from below.
    public static float SpoutFull = 1.15f;

    /// Gas has no particles: at an open end it burns.
    void Flare(Vector2Int at, int n) => sim.Heat((Vector2)at * C + new Vector2(0f, 3f), 3f, 40f * n);

    /// On its way out of an end, not seen in the world yet.
    public int Leaving { get; private set; }
    public int InPipes { get { int s = 0; foreach (var p in Pipes) s += p.Total; return s; } }
}
