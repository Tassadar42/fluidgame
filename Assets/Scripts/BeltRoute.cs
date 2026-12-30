using System;
using System.Collections.Generic;
using UnityEngine;

/// Belts are built by points: a click where the belt begins, more clicks where it has to pass, and the way between them
/// is found by itself (BeltSearch): level, at 45 degrees, back and forth where it is steeper, through a crossing where
/// another belt is in the way. Nothing is ordered until the way is confirmed: by the right button, by a second click on the last
/// point, or by reaching something that takes the load. The load rides from the first point to the last one, or the other
/// way if the first one takes it in (an input, a belt) or the player says so (R).
public partial class BuildUI
{
    /// A point of the way.
    struct RouteNode
    {
        public Vector2Int cube;         // of the belt there
        public int dx;                  // the way the load rides there, 0: any
        public bool gives, takes;       // it is joined to something: the load comes from there, goes in there
        public bool into;               // the load goes onto a belt in the middle: `cube` is a cube of that
        public bool line;               // right beside the end of a belt...
        public Vector2Int end;          // ...its last cube
        public int rise;                // ...and tilt
        public string what;             // for the caption
        public RouteNode[] any;         // a click on a machine, not on one of its ports: whichever serves the way best
        public bool Joined => gives || takes;
        public bool Same(RouteNode o) => cube == o.cube && dx == o.dx && gives == o.gives && takes == o.takes && into == o.into;
    }

    const int RouteMargin = 40, RouteBudget = 6000, RouteWide = 280, RouteHigh = 170;

    readonly List<RouteNode> nodes = new List<RouteNode>();
    readonly List<BeltWay> ways = new List<BeltWay>();      // ways[i] joins nodes i and i + 1, in the order the load rides
    bool routeFlip;                                         // R: the load rides from the last point to the first
    int routeStamp;                                         // changes with every fixed point

    readonly BeltSearch search = new BeltSearch();
    RouteNode aim;                      // where the cursor is
    bool aimBack, aimed;                // ...the way the load rides to it; a search for it has begun
    BeltWay tail;                       // the way from the last point to the cursor (null: none yet)
    int tailFrame;
    Vector2? clicked;                   // a click that waits until the world around it has been read
    bool confirmAsked;

    bool BeltItem => Selected != null && Selected.kind == BuildCatalog.Kind.Conveyor && !Straight;
    /// Autotests: belts are drawn straight by holding the button, as troughs and beams are.
    public bool Straight;
    /// A belt, a tube, a pipe or a wire is being laid: the right button and Esc are about it.
    public bool Routing => Tubing || (BeltItem && (nodes.Count > 0 || swapping)) || pipeNodes.Count > 0 || wireFrom != null || linkFrom != null;
    public int RoutePoints => TubeItem ? tubeNodes.Count : PipingItem ? pipeNodes.Count : nodes.Count;
    /// Autotest: how the way to the cursor looks.
    public (int cubes, int crossings, int blocked) RouteNumbers { get { var p = Planned(true); return tail == null ? (0, 0, 0) : (p.cubes.Count, p.crossings.Count, p.blocked); } }

    public void DropRoute()
    {
        nodes.Clear(); ways.Clear();
        tubeNodes.Clear(); tubeFlips.Clear(); tubeFlip = false;
        pipeNodes.Clear();
        chain.Clear(); swapping = swapClick = false; swapLast = -1;
        wireFrom = wireBack = null; linkFrom = linkBack = null;
        tail = null; clicked = null;
        aimed = confirmAsked = routeFlip = false;
        routeStamp++;
    }

    bool RouteBack(RouteNode to) => nodes.Count > 0 && nodes[0].Joined ? nodes[0].takes : routeFlip || (nodes.Count == 1 && to.gives);

    // ------------------------------------------------------------ what is under the cursor
    static BuildCatalog.Item beltThing;
    /// Tubes look for the same places as belts.
    static BuildCatalog.Item BeltThing => beltThing ??= BuildCatalog.Find(BuildCatalog.Kind.Conveyor);
    readonly List<(Vector2Int cube, int side, bool output)> routeFeet = new List<(Vector2Int, int, bool)>();

    /// `gives`, `takes`: what the point may be joined to.
    RouteNode RouteNodeAt(Vector2 world, bool gives, bool takes)
    {
        var c = CubeAt(world);
        Anchor? a = null;
        string what = null;
        bool Fits(Anchor k) => (k.flow == k.side ? gives : takes) && Buildable(view.MatAt(k.cube));
        // a machine: the port under the cursor, else any of those that are still without a belt
        float best = float.MaxValue;
        var ports = new List<RouteNode>();
        void Try(Vector2Int foot, int side, bool output, string name)
        {
            var k = new Anchor { cube = foot, side = side, flow = output ? side : -side };
            float d = Vector2Int.Distance(foot, c);
            if (!Fits(k)) return;
            string text = (output ? "от выхода: " : "ко входу: ") + name;
            ports.Add(new RouteNode { cube = foot, dx = k.flow, gives = output, takes = !output, what = text });
            if (d < best) { best = d; a = k; what = text; }
        }
        if (Machines.At(world) is Machine m)
        {
            MachineSystem.Feet(m.kind, m.origin, m.turn, false, routeFeet);
            foreach (var f in routeFeet) Try(f.cube, f.side, f.output, MachineSystem.NameOf(m.kind).ToLowerInvariant());
        }
        else if (Drills.At(world) is DrillSystem.Drill d)
            for (int side = -1; side <= 1; side += 2) Try(DrillSystem.BeltFoot(d.pos, d.w, side), side, true, "бур");
        if (ports.Count > 1 && best > 5f)
        {
            bool from = gives && ports.Exists(p => p.gives);        // where both would do it is a source
            ports.RemoveAll(p => p.gives != from);
            var first = ports[0];
            if (ports.Count > 1) first.any = ports.ToArray();
            return first;
        }
        a ??= FindAnchor(BeltThing, c, Snap ? SnapRadius : 1, Fits);
        if (a is Anchor k0)
            return new RouteNode
            {
                cube = k0.cube, dx = k0.flow, gives = k0.flow == k0.side, takes = k0.flow != k0.side, line = k0.line, end = k0.cube - new Vector2Int(k0.side, 0), rise = k0.rise,
                what = what ?? (k0.line ? k0.flow == k0.side ? "продолжить ленту" : "к началу ленты" : k0.flow == k0.side ? "от выхода" : "ко входу"),
            };
        for (int k = 0; takes && k <= (Snap ? 2 : 0); k++)
            for (int s = 1; s >= -1; s -= 2)
            {
                var q = c + new Vector2Int(0, s * k);
                uint f = view.FlagsAt(q);
                if (!Buildable(view.MatAt(q)) && SameLine(BeltThing, view.MatAt(q), f) && (f & BuildCatalog.FlagUnder) == 0) return new RouteNode { cube = q, takes = true, into = true, what = "вольётся в ленту" };
            }
        // on the ground: the belt lies on it
        for (int k = 1; k <= 3 && !Buildable(view.MatAt(c)); k++) if (Buildable(view.MatAt(c + new Vector2Int(0, k)))) c.y += k;
        return new RouteNode { cube = c };
    }

    // ------------------------------------------------------------ searching
    void BeginSearch(RouteNode to, bool back)
    {
        aim = to; aimBack = back; aimed = true;
        tailFrame = Time.frameCount;
        var last = nodes[nodes.Count - 1];
        var way = ways.Count > 0 ? ways[ways.Count - 1] : null;
        Vector2Int lo = Vector2Int.Min(last.cube, to.cube), hi = Vector2Int.Max(last.cube, to.cube);
        int x0 = Mathf.Max(0, lo.x - RouteMargin), x1 = Mathf.Min(FluidSim.CubesW, hi.x + RouteMargin + 1), y0 = Mathf.Max(0, lo.y - RouteMargin), y1 = Mathf.Min(FluidSim.CubesH, hi.y + RouteMargin + 1);
        var area = new RectInt(x0, y0, Mathf.Min(x1 - x0, BeltSearch.MaxW), Mathf.Min(y1 - y0, BeltSearch.MaxH));
        search.area = area;
        FillGrid(last.cube);
        var goal = back ? last : to;
        float slack = goal.into ? 7f : 0f;
        if (goal.any != null) foreach (var n in goal.any) slack = Mathf.Max(slack, 1.5f * (Mathf.Abs(n.cube.x - goal.cube.x) + Mathf.Abs(n.cube.y - goal.cube.y)));
        search.Begin(goal.cube, slack);
        if (back || way == null) Starts(back ? to : last);
        else search.Start(last.cube, way.outDx, way.outSlope, way.cubes.Count > 1 && !way.cubes[way.cubes.Count - 1].joint);
        if (!back || way == null) Goals(goal);
        else for (int s = -1; s <= (way.inSlope < 0 ? 0 : 1); s++) search.Goal(last.cube, way.inDx, s);
    }

    static bool At(RouteNode port, Vector2Int end) => port.cube.x == end.x && Mathf.Abs(port.cube.y - end.y) <= 1;

    /// Which of its ports the way has taken.
    static RouteNode Taken(RouteNode n, BeltWay way)
    {
        if (n.any == null || way == null) return n;
        foreach (var p in n.any) if (At(p, way.cubes[0].q) || At(p, way.cubes[way.cubes.Count - 1].q)) return p;
        return n;
    }

    void Starts(RouteNode n)
    {
        if (n.any != null) { foreach (var p in n.any) Starts(p); return; }
        if (n.line) search.StartOn(n.end, n.dx, n.rise * n.dx);
        if (!search.Room(n.cube.x, n.cube.y) || !search.Free(n.cube.x, n.cube.y + 1)) return;
        for (int dx = -1; dx <= 1; dx += 2) if (n.dx == 0 || n.dx == dx) search.Start(n.cube, dx, 0);
    }

    void Goals(RouteNode n)
    {
        if (n.any != null) { foreach (var p in n.any) Goals(p); return; }
        if (n.into) { GoalsInto(n.cube); return; }
        for (int dx = -1; dx <= 1; dx += 2)
            for (int s = -1; s <= 1; s++)
            {
                if (n.dx != 0 && n.dx != dx) continue;
                search.Goal(n.cube, dx, s);
                // an inlet also takes what comes a cube higher or lower
                for (int k = -1; n.takes && !n.line && k <= 1; k += 2) search.Goal(n.cube + new Vector2Int(0, k), dx, s, false, 1f);
            }
    }

    /// Onto a belt that goes on both ways: the load drops onto it from a cube over its lane, or climbs through it from
    /// right below. Either way that belt's own load passes.
    void GoalsInto(Vector2Int b)
    {
        const int Main = BeltSearch.Hard | BeltSearch.Belt | BeltSearch.Under;
        int? Top(int x)
        {
            for (int k = 0; k <= 4; k++)
                for (int s = 1; s >= -1; s -= 2) if ((search.CodeAt(x, b.y + s * k) & Main) == BeltSearch.Belt) return b.y + s * k;
            return null;
        }
        int flow = (search.CodeAt(b.x, b.y) & BeltSearch.Left) != 0 ? -1 : 1;
        for (int x = b.x - 2; x <= b.x + 2; x++)
            for (int dx = -1; dx <= 1; dx += 2)
            {
                float extra = (dx == flow ? 0f : 3f) + 0.3f * Mathf.Abs(x - b.x);
                int? own = Top(x), next = Top(x + dx);
                if (next is int ny)
                {
                    int y = own is int oy ? Mathf.Max(oy, ny) + 2 : ny + 1;
                    bool clear = true;
                    for (int k = ny + 1; k <= y + 1; k++) clear &= search.Free(x + dx, k);
                    for (int s = -1; clear && s <= 1; s++) search.Goal(new Vector2Int(x, y), dx, s, false, extra);
                }
                if (own is int o && search.Free(x, o + 1))
                    search.Goal(new Vector2Int(x, o - ((search.CodeAt(x, o - 1) & BeltSearch.Under) != 0 ? 2 : 1)), dx, 1, true, extra);
            }
    }

    /// What is in the way of a belt. `joint`: the last point, where the way goes on.
    void FillGrid(Vector2Int joint)
    {
        var r = search.area;
        var code = search.code;
        for (int y = r.yMin, i = 0; y < r.yMax; y++)
        for (int x = r.xMin; x < r.xMax; x++, i++)
        {
            var q = new Vector2Int(x, y);
            uint m = view.MatAt(q), f = view.FlagsAt(q);
            if (!Ours(q)) code[i] = BeltSearch.Hard;
            else if (Buildable(m)) code[i] = 0;
            else if ((f & BuildCatalog.FlagConveyor) == 0 || !SameLine(Selected, m, f)) code[i] = BeltSearch.Hard;
            else
                code[i] = (byte)(BeltSearch.Belt | ((f & BuildCatalog.FlagUnder) != 0 ? BeltSearch.Under : 0) | ((f & BuildCatalog.FlagSlope) != 0 ? BeltSearch.Slope : 0)
                    | ((f & BuildCatalog.FlagRiseLeft) != 0 ? BeltSearch.RiseLeft : 0) | ((f & BuildCatalog.FlagLeft) != 0 ? BeltSearch.Left : 0));
        }
        for (int y = r.yMin; y < r.yMax; y++)
        for (int x = r.xMin; x < r.xMax; x++)
        {
            int c = search.CodeAt(x, y);
            if ((c & (BeltSearch.Hard | BeltSearch.Belt | BeltSearch.Under)) != BeltSearch.Belt) continue;
            search.Mark(x, y + 1, BeltSearch.Lane);
            // the end of a slope without its second cube lies flat, whatever its flags say
            if ((c & BeltSearch.Slope) != 0 && (search.CodeAt(x, y - 1) & BeltSearch.Under) == 0) code[(y - r.yMin) * r.width + x - r.xMin] &= (byte)(255 ^ BeltSearch.Slope);
        }
        void Block(RectInt b)
        {
            for (int y = Mathf.Max(b.yMin, r.yMin); y < Mathf.Min(b.yMax, r.yMax); y++)
            for (int x = Mathf.Max(b.xMin, r.xMin); x < Mathf.Min(b.xMax, r.xMax); x++) search.Mark(x, y, BeltSearch.Hard);
        }
        void Mouth(Vector2Int port, int side) { for (int k = -1; k <= 1; k++) search.Mark(port.x + side, port.y + k, BeltSearch.Mouth); }
        foreach (var m in Machines.List)
        {
            foreach (var b in MachineSystem.Parts(m.kind, m.origin)) Block(b);
            if (m.gate != null) Block(MachineSystem.BoltOf(m));
            if (m.drive != null) Block(MachineSystem.ShaftOf(m));
            foreach (var p in m.ports) Mouth(p.cube, p.dir == 1 ? -1 : 1);
        }
        foreach (var d in Drills.List)
        {
            Block(d.Foot);
            Block(new RectInt(d.ShaftX, r.yMin, d.w, Mathf.Max(0, d.pos.y - r.yMin)));      // its shaft, now or later
            for (int side = -1; side <= 1; side += 2) Mouth(DrillSystem.PortCube(d.pos, d.w, side), side);
        }
        foreach (var s in Sites.List)
            if (!s.behind && !s.IsWheel && s.cubes.Overlaps(r))
                foreach (var q in s.cubes.allPositionsWithin) if (s.Has(q.x, q.y)) search.Mark(q.x, q.y, BeltSearch.Hard);
        foreach (var l in Lanes) Block(l);
        foreach (var w in sim.Wheels.List)
        {
            Vector2 mid = w.center / FluidSim.Cube;
            float rad = w.radius / FluidSim.Cube;
            for (int y = Mathf.FloorToInt(mid.y - rad); y <= mid.y + rad; y++)
            for (int x = Mathf.FloorToInt(mid.x - rad); x <= mid.x + rad; x++)
                if ((new Vector2(x + 0.5f, y + 0.5f) - mid).sqrMagnitude < rad * rad) search.Mark(x, y, BeltSearch.Hard);
        }
        // the way that is fixed already
        if (ways.Count == 0) return;
        foreach (var c in Planned(false).laid)
        {
            if (c.q == joint) continue;
            search.Mark(c.q.x, c.q.y, BeltSearch.Hard);
            if (!c.under && c.q + Vector2Int.down != joint) search.Mark(c.q.x, c.q.y + 1, BeltSearch.Lane);
        }
        foreach (var w in ways) foreach (var c in w.crossings) Block(new RectInt(c.origin, new Vector2Int(MachineSystem.CrossW, MachineSystem.CrossH)));
    }

    // ------------------------------------------------------------ what the way is made of
    /// The cubes of a way and what they do to the world.
    class RoutePlan
    {
        public struct Laid { public Vector2Int q; public bool under; public int group, mat, flags; }
        public readonly List<Laid> laid = new List<Laid>();
        public readonly List<(int group, int mat, Step step)> steps = new List<(int, int, Step)>();
        public readonly List<(BeltWay.Cross at, int mat)> crossings = new List<(BeltWay.Cross, int)>();
        public readonly List<BeltWay.Cube> cubes = new List<BeltWay.Cube>();
        public int groups, build, setOff, blocked;
    }

    /// All fixed pieces and the one to the cursor (`tail`).
    RoutePlan Planned(bool withTail)
    {
        var all = new List<BeltWay>(ways);
        if (withTail && tail != null) all.Add(tail);
        if (ways.Count > 0 ? routeBackFixed : aimBack) all.Reverse();
        return PlanWays(all, view, Material);
    }

    /// `all`: in the order the load rides.
    RoutePlan PlanWays(List<BeltWay> all, CubeView v, int mat)
    {
        var p = new RoutePlan();
        foreach (var w in all)
            for (int i = 0; i < w.cubes.Count; i++) if (i > 0 || p.cubes.Count == 0) p.cubes.Add(w.cubes[i]);
        Lay(p, p.cubes, mat);
        var gone = new List<(int group, int mat, Vector2Int q)>();
        foreach (var w in all)
            foreach (var c in w.crossings)
            {
                int other = 0;
                if (c.level)
                {
                    // the level belt's detour, of its own material
                    other = (int)v.MatAt(new Vector2Int(c.column + 4 * c.away, c.row));
                    var aside = new List<BeltWay.Cube>();
                    for (int k = 0; k <= 4; k++) aside.Add(new BeltWay.Cube { q = new Vector2Int(c.column + k * c.away, c.row + c.up * (4 - k)), dx = c.flow, there = k == 4 && c.up > 0 });
                    if (c.flow != c.away) aside.Reverse();
                    for (int k = 0; k <= 3; k++) gone.Add((p.groups, other, new Vector2Int(c.column + k * c.away, c.row)));
                    Lay(p, aside, other);
                }
                else
                {
                    var side = new Vector2Int(c.origin.x - 1, 0);
                    for (int y = c.origin.y + MachineSystem.CrossH; other == 0 && y >= c.origin.y - 2; y--)
                        if ((v.FlagsAt(new Vector2Int(side.x, y)) & BuildCatalog.FlagConveyor) != 0) other = (int)v.MatAt(new Vector2Int(side.x, y));
                }
                p.crossings.Add((c, CrossingOf(mat, other)));
            }
        var built = new HashSet<Vector2Int>();
        foreach (var l in p.laid)
        {
            if (!built.Add(l.q)) continue;
            var act = JudgeBelt(l.q, l.flags, l.mat, v);
            p.steps.Add((l.group, l.mat, new Step { q = l.q, index = l.group, act = act, flags = l.flags }));
            if (act == Act.Blocked) p.blocked++;
            else if (act != Act.None)
            {
                p.build++;
                if (act == Act.Swap && BuildCatalog.PaidWith((int)v.MatAt(l.q), v.FlagsAt(l.q)) == BuildCatalog.OptionOf(BuildCatalog.Kind.Conveyor, mat).item) p.setOff++;
            }
        }
        foreach (var g in gone)
            if (built.Add(g.q) && SameLine(BuildCatalog.Find(BuildCatalog.Kind.Conveyor), v, g.q)) p.steps.Add((g.group, g.mat, new Step { q = g.q, index = g.group, act = Act.Open }));
        return p;
    }

    bool routeBackFixed;        // how the load rides along the fixed pieces

    /// A crossing must not hold up the faster of its belts, nor burn on a stone one.
    int CrossingOf(int mat, int other)
    {
        bool Can(int m) => m != 0 && Array.Exists(BuildCatalog.Find(BuildCatalog.Kind.Crossing).options, o => o.mat == m) && (Free || !Ups.Locked(BuildCatalog.Find(BuildCatalog.Kind.Crossing), m));
        if (!Can(other) || other == mat) return mat;
        if (other == Mat.Wood || mat == Mat.Wood) return other == Mat.Wood ? mat : other;
        return sim.MatTable[other].beltSpeed > sim.MatTable[mat].beltSpeed ? other : mat;
    }

    /// Belt cubes in a row: where two are a step apart the upper one has a second cube under it, as PlaceRun lays slopes.
    static void Lay(RoutePlan p, List<BeltWay.Cube> l, int mat)
    {
        int inGroup = 0;
        for (int i = 0; i < l.Count; i++)
        {
            var c = l[i];
            if (c.joint || inGroup == 4 || i == 0) { p.groups++; inGroup = 0; }
            inGroup++;
            int before = i == 0 || c.joint ? 0 : c.q.y - l[i - 1].q.y, after = i + 1 >= l.Count || l[i + 1].joint ? 0 : l[i + 1].q.y - c.q.y;
            bool upper = before > 0 || after < 0;
            int rise = upper ? (before > 0 ? c.dx : -c.dx) : before < 0 ? -c.dx : after > 0 ? c.dx : 0;
            int flags = BuildCatalog.FlagBuilt | BuildCatalog.FlagConveyor | (c.dx < 0 ? BuildCatalog.FlagLeft : 0) | (rise == 0 ? 0 : BuildCatalog.FlagSlope | (rise < 0 ? BuildCatalog.FlagRiseLeft : 0));
            if (!c.there) p.laid.Add(new RoutePlan.Laid { q = c.q, group = p.groups, mat = mat, flags = flags });
            if (upper) p.laid.Add(new RoutePlan.Laid { q = c.q + Vector2Int.down, under = true, group = p.groups, mat = mat, flags = flags | BuildCatalog.FlagUnder });
        }
        p.groups++;
    }

    Act JudgeBelt(Vector2Int q, int flags, int mat, CubeView v)
    {
        if (q.x < 0 || q.y < 0 || q.x >= FluidSim.CubesW || q.y >= FluidSim.CubesH || Sites.Covers(q) || Taken(q) || !Ours(q)) return Act.Blocked;
        uint m = v.MatAt(q), f = v.FlagsAt(q);
        if (Buildable(m)) return OnShotLane(q) ? Act.Blocked : Act.Fill;
        if ((f & BuildCatalog.FlagConveyor) == 0 || (f & BuildCatalog.FlagBuilt) == 0 || (f & BuildCatalog.FlagValve) != 0) return Act.Blocked;
        return m == mat && (f & LookFlags) == ((uint)flags & LookFlags) ? Act.None : Act.Swap;
    }

    // ------------------------------------------------------------ the mouse and the keys
    /// Rows the way needs to see.
    (int low, int high) RouteRows(Vector2Int q)
    {
        if (nodes.Count == 0) return (q.y - 8, q.y + 8);
        var last = nodes[nodes.Count - 1].cube;
        return (Mathf.Min(q.y, last.y) - RouteMargin - 2, Mathf.Max(q.y, last.y) + RouteMargin + 2);
    }

    bool TooFar(Vector2Int q) => nodes.Count > 0 && (Mathf.Abs(q.x - nodes[nodes.Count - 1].cube.x) > RouteWide || Mathf.Abs(q.y - nodes[nodes.Count - 1].cube.y) > RouteHigh);

    bool RouteSeen(Vector2Int q) { var (low, high) = RouteRows(q); return view.Covers(low + 6, high - 6); }

    /// Every frame while a belt is on the cursor.
    void PlanBelt(Vector2 world, bool down)
    {
        if (nodes.Count == 0 && clicked == null && PlanSwap(world, down)) return;
        if (down) clicked = world;
        var at = clicked ?? world;
        var q = CubeAt(at);
        if (TooFar(q)) { tail = null; aimed = false; if (clicked != null) Flash("Так далеко сразу не провести: поставьте точку поближе"); clicked = null; confirmAsked = false; return; }
        if (!RouteSeen(q)) return;
        bool any = nodes.Count == 0 || (nodes.Count == 1 && !nodes[0].Joined && !routeFlip);
        bool back = nodes.Count > 0 && (nodes[0].Joined ? nodes[0].takes : routeFlip);
        var to = RouteNodeAt(at, any || back, any || !back);
        if (nodes.Count == 0) aim = to;
        else
        {
            back = RouteBack(to);
            bool stale = aimed && Time.frameCount - tailFrame > 30 && view.Stamp > tailFrame && (tail == null || Planned(true).blocked > 0);
            if (!aimed || !to.Same(aim) || back != aimBack || stale) BeginSearch(to, back);
            if (!search.Done) search.Work(clicked != null ? int.MaxValue : RouteBudget);
            if (search.Done) tail = search.Way;
        }
        if (clicked != null) { clicked = null; ClickRoute(to); }
        if (confirmAsked) { confirmAsked = false; ConfirmRoute(); }
    }

    void ClickRoute(RouteNode to)
    {
        if (nodes.Count == 0)
        {
            if (!to.into && !Buildable(view.MatAt(to.cube))) { Flash("Здесь ленту не начать: место занято"); return; }
            if (to.into) Flash("Лента вольётся в эту. Чтобы отвести от неё часть груза, поставьте на неё разделитель");
            nodes.Add(to);
            routeStamp++; aimed = false; tail = null;
            return;
        }
        if (to.cube == nodes[nodes.Count - 1].cube && !to.Joined) { if (ways.Count > 0) ConfirmRoute(); return; }
        if (tail == null) { Flash(NoWay(to)); return; }
        nodes[nodes.Count - 1] = Taken(nodes[nodes.Count - 1], tail);
        nodes.Add(Taken(to, tail));
        ways.Add(tail);
        routeBackFixed = aimBack;
        routeStamp++; aimed = false; tail = null;
        if (to.Joined) ConfirmRoute();
    }

    string NoWay(RouteNode to) => !Buildable(view.MatAt(to.cube)) && !to.Joined ? "Сюда ленту не провести: место занято" : "Сюда ленту не провести: мешают порода или постройки. Раскопайте путь или обойдите через другие точки";

    /// The right button: what the clicks have fixed is built; with only the first of them there is nothing to build.
    public void ConfirmRoute()
    {
        if (TubeItem) { ConfirmTube(); return; }
        if (pipeNodes.Count > 0) { ConfirmPipe(); return; }
        if (swapping) { ConfirmSwap(); return; }
        if (wireFrom != null || linkFrom != null) { wireFrom = wireBack = null; linkFrom = linkBack = null; return; }      // each wire has been ordered by its click
        if (clicked != null) { confirmAsked = true; return; }
        if (ways.Count > 0)
        {
            var was = doing;
            if (was == null) doing = act = new Deed { free = Free, gen = Sites.Generation };
            LayRoute();
            doing = was;
        }
        DropRoute();
    }

    /// Orders the way: the world is read once more, then crossings and every four cubes are a site of their own.
    void LayRoute()
    {
        var plan = new List<BeltWay>(ways);
        if (routeBackFixed) plan.Reverse();
        bool free = Free;
        int mat = Material, gen = Sites.Generation, low = int.MaxValue, high = 0;
        foreach (var w in plan) foreach (var c in w.cubes) { low = Mathf.Min(low, c.q.y); high = Mathf.Max(high, c.q.y); }
        var deed = Reads(doing);
        var v = new CubeView(sim);
        v.Read(low - 10, high + 12, ok =>
        {
            if (!HasRead(deed) || !ok || gen != Sites.Generation) return;
            var p = PlanWays(plan, v, mat);
            var (wasDoing, wasView) = (doing, view);
            (doing, view) = (deed, v);
            foreach (var c in p.crossings) PlaceMachine(c.at.origin, MachineKind.Crossing, c.at.turn, c.mat);
            (doing, view) = (wasDoing, wasView);
            if (p.steps.Exists(s => s.step.act == Act.Blocked && OnShotLane(s.step.q))) Flash(LaneText);
            var belt = BuildCatalog.Find(BuildCatalog.Kind.Conveyor);
            var groups = new SortedDictionary<int, (int mat, List<Step> steps)>();
            foreach (var s in p.steps)
            {
                if (s.step.act == Act.None || s.step.act == Act.Blocked) continue;
                if (!groups.TryGetValue(s.group, out var g)) groups[s.group] = g = (s.mat, new List<Step>());
                g.steps.Add(s.step);
            }
            foreach (var g in groups.Values) OrderPiece(g.steps, belt, g.mat, v, free, deed);
        });
    }

    /// R: the load rides the other way, unless an end of the way has settled that.
    void FlipRoute()
    {
        if (nodes.Count > 0 && nodes[0].Joined) { Flash("Направление задаёт начало пути: " + nodes[0].what); return; }
        routeFlip = !routeFlip;
        aimed = false; tail = null;
        if (ways.Count == 0) return;
        // every piece anew: a turn or a crossing for one way does not serve the other
        var all = nodes.ToArray();
        nodes.Clear(); ways.Clear();
        nodes.Add(all[0]);
        for (int i = 1; i < all.Length; i++)
        {
            BeginSearch(all[i], routeFlip);
            search.Work(int.MaxValue);
            if (search.Way == null) { Flash("Дальше в эту сторону не провести: " + (ways.Count == 0 ? "поставьте точки заново" : "последние точки сняты")); break; }
            nodes.Add(all[i]); ways.Add(search.Way);
            routeBackFixed = routeFlip;
        }
        aimed = false;
        routeStamp++;
    }

    /// Ctrl+Z while planning: the last point goes.
    bool UnpointRoute()
    {
        if (TubeItem) return UnpointTube();
        if (pipeNodes.Count > 0) { pipeNodes.RemoveAt(pipeNodes.Count - 1); return true; }
        if (swapping) { if (swapLast >= 0) swapLast = -1; else DropRoute(); return true; }
        if (wireBack != null) { wireFrom = wireBack; wireBack = null; return false; }          // the wire itself is undone as anything built is
        if (linkBack != null) { linkFrom = linkBack; linkBack = null; return false; }
        if (wireFrom != null || linkFrom != null) { wireFrom = null; linkFrom = null; return true; }
        if (nodes.Count == 0) return false;
        nodes.RemoveAt(nodes.Count - 1);
        if (ways.Count > 0) ways.RemoveAt(ways.Count - 1);
        aimed = false; tail = null; clicked = null;
        routeStamp++;
        return true;
    }

    // ------------------------------------------------------------ drawing
    RoutePlan drawnFixed, drawnTail;
    (int, int, int, bool) drawnKey;
    BeltWay drawnWay;

    void DrawRoutePreview(Color fill)
    {
        if (DrawSwap(fill)) return;
        float size = FluidSim.Cube * Gfx.Ppc;
        var key = (routeStamp, view.Stamp, Material, aimBack);
        if (drawnKey != key || drawnWay != tail || drawnFixed == null)
        {
            drawnKey = key; drawnWay = tail;
            drawnFixed = Planned(false);
            drawnTail = tail != null ? Planned(true) : null;
        }
        var far = CubeAt(hoverWorld);
        if (nodes.Count == 0)
        {
            if (!RouteSeen(far)) return;
            bool can = aim.into || Buildable(view.MatAt(aim.cube));
            RoutePoint(aim, can ? Gold : new Color(1f, 0.35f, 0.3f));
            DrawCursorLabel(!can ? "<color=#ff7a6a>здесь занято</color>" : aim.what != null ? $"<color=#ffd070>{aim.what}</color>   ЛКМ — начать" : "ЛКМ — начать ленту здесь");
            return;
        }
        if (drawnTail != null) DrawPlan(drawnTail, new Color(fill.r, fill.g, fill.b, 0.5f), size, drawnFixed.build + drawnFixed.blocked);
        if (ways.Count > 0) DrawPlan(drawnFixed, fill, size, 0);
        foreach (var n in nodes) RoutePoint(Taken(n, tail), Gold);
        if (TooFar(far)) { DrawCursorLabel("<color=#ff7a6a>далеко: поставьте точку поближе</color>"); return; }
        if (aimed) RoutePoint(Taken(aim, tail), tail != null ? Color.white : new Color(1f, 0.35f, 0.3f));
        var p = drawnTail ?? drawnFixed;
        bool here = aim.cube == nodes[nodes.Count - 1].cube && !aim.Joined;
        string end = ways.Count > 0 ? "ПКМ — построить" : "Esc — сбросить";
        if (here) { DrawCursorLabel(ways.Count == 0 ? "ведите курсор туда, куда везти" : $"{RouteCost(p)}   ЛКМ или ПКМ — построить"); return; }
        if (tail == null) { DrawCursorLabel(search.Done && aimed ? $"<color=#ff7a6a>сюда не провести: мешает порода или постройка</color>   {end}" : "ищу путь…"); return; }
        DrawCursorLabel($"{RouteCost(p)}   " + (aim.Joined ? $"<color=#ffd070>{aim.what}</color>, ЛКМ — построить" : $"ЛКМ — точка, {end}"));
    }

    string RouteCost(RoutePlan p)
    {
        int cost = Machines.CubesCost(Option.item, p.build - p.setOff);
        foreach (var c in p.crossings) { var o = BuildCatalog.OptionOf(BuildCatalog.Kind.Crossing, c.mat); if (o.item == Option.item) cost += o.count; }
        return CostText(cost) + $"   длина {p.cubes.Count}" + (p.crossings.Count > 0 ? $", перекрёстков {p.crossings.Count}" : "") + (p.blocked > 0 ? $"   <color=#ff7a6a>занято {p.blocked}</color>" : "");
    }

    void RoutePoint(RouteNode n, Color c)
    {
        var r = Gfx.CubeRect(n.cube.x, n.cube.y);
        float grow = Mathf.Max(3f, 9f - r.width * 0.5f) + (n.Joined ? 2f + 1.5f * Mathf.Sin(GameClock.Real * 6f) : 0f);
        Gfx.Frame(new Rect(r.x - grow, r.y - grow, r.width + 2 * grow, r.height + 2 * grow), c, 2f);
        if (!n.Joined) Gfx.Fill(new Rect(r.center.x - 2f, r.center.y - 2f, 4f, 4f), c);
    }

    void DrawPlan(RoutePlan p, Color fill, float size, int skip)
    {
        foreach (var (_, _, s) in p.steps)
        {
            if (s.act == Act.None) continue;
            var r = Gfx.CubeRect(s.q.x, s.q.y);
            if (r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height) continue;
            if (s.act == Act.Open) { Gfx.Frame(r, new Color(1f, 0.55f, 0.2f, 0.9f), Mathf.Max(1f, size * 0.15f)); continue; }
            Gfx.Fill(r, s.act == Act.Blocked ? new Color(1f, 0.3f, 0.25f, 0.5f) : s.act == Act.Swap ? SwapCol(fill) : fill);
            if (size >= 6f) Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, fill.a * 0.6f), 1f);
        }
        foreach (var (at, _) in p.crossings)
        {
            var r = MachineSystem.GuiRect(new RectInt(at.origin, new Vector2Int(MachineSystem.CrossW, MachineSystem.CrossH)));
            Gfx.Fill(r, SwapCol(fill));
            Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.9f), 2f);
            var ports = MachineSystem.LayoutPorts(MachineKind.Crossing, at.origin, at.turn);
            for (int i = 0; i < ports.Count; i += 2)
            {
                Vector2 a = Gfx.CubeRect(ports[i].cube.x, ports[i].cube.y).center, b = Gfx.CubeRect(ports[i + 1].cube.x, ports[i + 1].cube.y).center;
                Gfx.FlowArrow((a + b) * 0.5f, (b - a).normalized, (b - a).magnitude, DirectionColor);
            }
        }
        for (int i = 2; i < p.cubes.Count; i += 8)
        {
            var c = p.cubes[i];
            int k = c.joint ? i + 1 : i;
            if (k >= p.cubes.Count || p.cubes[k].joint) continue;
            var d = p.cubes[k].q - p.cubes[k - 1].q;
            Gfx.FlowArrow(Gfx.CubeRect(p.cubes[k].q.x, p.cubes[k].q.y).center + new Vector2(0, -1.6f * size), new Vector2(d.x, -d.y).normalized, Mathf.Max(14f, 2.6f * size), DirectionColor);
        }
    }

    string RouteStatus() => swapping || SwapOffered ? SwapStatus() : $"<b>{Selected.name}</b> · {MaterialDB.Names[Material]}   <color=#aaa>"
        + (nodes.Count == 0 ? "ЛКМ — откуда везти" : ways.Count == 0 ? "ЛКМ — через какие точки и куда, R — направление, Esc — сбросить"
            : "ЛКМ — следующая точка, ПКМ — построить, Ctrl+Z — снять точку, Esc — сбросить") + "</color>";
}
