using System;
using System.Collections.Generic;
using UnityEngine;

/// A straight line of cubes laid in one stroke: belts, troughs and beams, level or at 45 degrees. A slope has two
/// cubes per step: the upper one and one under it that closes the corner, so nothing leaks and the renderer can cut
/// the steps into a smooth band (CELL_SLOPE).
public struct Run
{
    public Vector2Int a;     // first cube
    public int dx;           // the way it goes from there: -1 left, 1 right
    public int slope;        // cubes up (1) or down (-1) per cube along, 0 level
    public int len;          // cubes along
    public int tail;         // level cubes added at the far end of a slope to reach a port or a belt
    public int flow;         // belts: where the load goes, -1 left, 1 right

    public int Count => len + tail;
    public bool Sloped => slope != 0 && len > 1;
    /// Slopes: 1 goes up to the right, -1 up to the left.
    public int Rise => dx * slope;
    public Vector2Int Main(int i) => new Vector2Int(a.x + i * dx, a.y + Mathf.Min(i, len - 1) * slope);
    public Vector2Int End => Main(Count - 1);
    public int Lowest => Mathf.Min(a.y, End.y);
    public int Highest => Mathf.Max(a.y, End.y);
    /// The lowest cube of a slope lies flat, all others have one under them.
    public bool HasUnder(int i) => Sloped && i < len && Main(i).y > Lowest;
}

/// A copy of some rows of the world's cubes, read back a few times a second around the cursor or once for an order.
public class CubeView
{
    const int W = FluidSim.CubesW;
    readonly FluidSim sim;
    uint[] mats, flags, matsNew, flagsNew;
    int y0, rows, frame = -10000, asked = -10000;
    bool busy;

    public CubeView(FluidSim sim) { this.sim = sim; }

    /// Changes with every new copy.
    public int Stamp => frame;

    public bool Covers(int low, int high) => rows > 0 && Time.frameCount - frame < 30
        && y0 <= Mathf.Clamp(low, 0, FluidSim.CubesH - 1) && y0 + rows > Mathf.Clamp(high, 0, FluidSim.CubesH - 1);

    public uint MatAt(Vector2Int q) => Inside(q) ? mats[(q.y - y0) * W + q.x] : (uint)Mat.Stone;    // beyond the world: a wall
    public uint FlagsAt(Vector2Int q) => Inside(q) ? flags[(q.y - y0) * W + q.x] : 0u;
    bool Inside(Vector2Int q) => q.x >= 0 && q.x < W && q.y >= y0 && q.y < y0 + rows;

    /// Reads the rows low..high; done(false) if that failed.
    public void Read(int low, int high, Action<bool> done = null)
    {
        low = Mathf.Clamp(low, 0, FluidSim.CubesH - 1);
        int n = Mathf.Clamp(high, low, FluidSim.CubesH - 1) - low + 1;
        if (matsNew == null || matsNew.Length < n * W) { matsNew = new uint[n * W]; flagsNew = new uint[n * W]; }
        busy = true;
        asked = Time.frameCount;
        sim.ReadRows(low, n, matsNew, flagsNew, ok =>
        {
            busy = false;
            if (ok)
            {
                (mats, matsNew) = (matsNew, mats);
                (flags, flagsNew) = (flagsNew, flags);
                y0 = low; rows = n; frame = Time.frameCount;
            }
            done?.Invoke(ok);
        });
    }

    /// Keeps a copy of the rows around the cursor fresh: at most every 4th frame, one read at a time.
    public void Follow(int low, int high)
    {
        if (!busy && (Time.frameCount - asked >= 4 || !Covers(low, high))) Read(low - 6, high + 6);
    }
}

/// Lines and snapping of the build menu.
/// - A line is drawn by holding the button: its first cube is where it was pressed, it stays exactly level or at
///   exactly 45 degrees whatever the mouse does and is ordered on release (a click lays a piece of N cubes).
/// - A slope stays whole where it crosses a level line of the same kind; the level one gives way: it loses the cubes
///   the slope needs, also those in the way of its load. So its load falls onto the slope and goes on with it.
/// - A belt drawn back from the end of another one is a switchback (TurnAt): it goes the way of the mouse.
/// - Snapping (Snap, key C) moves what is on the cursor a few cubes to where it fits: line ends to ports, to the ends of
///   lines and up to walls, shapes flush to what stands there, machines onto the ground, to belts at their ports and with
///   their ports against those of other machines and drills (Docks), turning them the right way for it (SnapTurned).
public partial class BuildUI
{
    public bool Snap = true;
    const int SnapRadius = 3, ShapeSnapRadius = 2, MaxRun = 160;

    CubeView view;

    const uint LineFlags = BuildCatalog.FlagConveyor | BuildCatalog.FlagTrough | BuildCatalog.FlagSlope;
    const uint LookFlags = LineFlags | BuildCatalog.FlagLeft | BuildCatalog.FlagUnder | BuildCatalog.FlagRiseLeft;

    // ------------------------------------------------------------ what a line does to the cubes it goes through
    enum Act { None, Fill, Swap, Open, Blocked }     // Swap: replaces a cube of an older line, Open: takes one out of the way

    struct Step { public Vector2Int q; public int index; public Act act; public int flags; }

    /// A cube of the same kind of line as the item.
    static bool SameLine(BuildCatalog.Item it, uint m, uint f)
    {
        if (Buildable(m) || (f & BuildCatalog.FlagBuilt) == 0 || (f & BuildCatalog.FlagValve) != 0) return false;
        uint kind = (uint)BuildCatalog.LineFlag(it);
        return kind != 0 ? (f & kind) != 0 : (f & LineFlags) == BuildCatalog.FlagSlope;
    }

    bool SameLine(BuildCatalog.Item it, CubeView v, Vector2Int q) => SameLine(it, v.MatAt(q), v.FlagsAt(q));

    static int RiseOf(uint f) => (f & BuildCatalog.FlagSlope) == 0 ? 0 : (f & BuildCatalog.FlagRiseLeft) != 0 ? -1 : 1;

    /// The upper cube of a slope of this rise.
    bool SlopeMain(BuildCatalog.Item it, CubeView v, Vector2Int q, int rise)
    {
        uint f = v.FlagsAt(q);
        return SameLine(it, v.MatAt(q), f) && RiseOf(f) == rise && (f & BuildCatalog.FlagUnder) == 0;
    }

    /// Cubes over a slope that a level line must leave free (one for loads on a belt, two in a trough).
    static int Lane(BuildCatalog.Item it) => it.kind == BuildCatalog.Kind.Conveyor ? 1 : it.trough ? 2 : 0;

    /// A slope below needs this cube free: it goes on above it.
    bool InLane(BuildCatalog.Item it, CubeView v, Vector2Int q)
    {
        for (int k = 1; k <= Lane(it); k++)
        {
            var b = q - new Vector2Int(0, k);
            int rise = RiseOf(v.FlagsAt(b));
            if (rise == 0 || !SlopeMain(it, v, b, rise)) continue;
            bool above = true;
            for (int n = 1; n <= k + 1; n++) above &= SlopeMain(it, v, b + new Vector2Int(rise * n, n), rise);
            if (above) return true;
        }
        return false;
    }

    bool Taken(Vector2Int q) => Machines.Covers(q) || Drills.Covers(q);

    List<Step> Plan(Run r, BuildCatalog.Item it, int mat, CubeView v)
    {
        var steps = new List<Step>();
        // a level trough that begins on a slope's own floor branches off it: closed right from there
        bool branch = it.trough && !r.Sloped && SameLine(it, v, r.a) && RiseOf(v.FlagsAt(r.a)) != 0;
        int kind = BuildCatalog.FlagBuilt | BuildCatalog.LineFlag(it);
        if (it.kind == BuildCatalog.Kind.Conveyor && r.flow < 0) kind |= BuildCatalog.FlagLeft;
        int tilt = BuildCatalog.FlagSlope | (r.Rise < 0 ? BuildCatalog.FlagRiseLeft : 0);
        for (int i = 0; i < r.Count; i++)
        {
            var q = r.Main(i);
            bool slope = r.Sloped && i < r.len;
            Add(q, i, slope ? kind | tilt : kind);
            if (!slope) continue;
            if (r.HasUnder(i)) Add(q - new Vector2Int(0, 1), i, kind | tilt | BuildCatalog.FlagUnder);
            for (int k = 1; k <= Lane(it) && q.y + k < r.Highest; k++)
            {
                var o = q + new Vector2Int(0, k);
                uint f = v.FlagsAt(o);
                if (SameLine(it, v.MatAt(o), f) && RiseOf(f) == 0 && !Taken(o) && !Sites.Covers(o)) steps.Add(new Step { q = o, index = i, act = Act.Open });
            }
        }
        return steps;

        void Add(Vector2Int q, int i, int flags) => steps.Add(new Step { q = q, index = i, flags = flags, act = Judge(q, i, flags) });

        Act Judge(Vector2Int q, int i, int flags)
        {
            if (q.x < 0 || q.y < 0 || q.x >= FluidSim.CubesW || q.y >= FluidSim.CubesH || Sites.Covers(q)) return Act.Blocked;
            uint m = v.MatAt(q), f = v.FlagsAt(q);
            bool slope = (flags & BuildCatalog.FlagSlope) != 0;
            if (!slope && InLane(it, v, q) && !(branch && i <= Lane(it))) return Act.None;
            if (Buildable(m)) return OnShotLane(q) ? Act.Blocked : Act.Fill;
            if (!SameLine(it, m, f) || Taken(q)) return Act.Blocked;
            bool same = m == mat && (f & LookFlags) == ((uint)flags & LookFlags);
            int old = RiseOf(f);
            if (old == 0)      // a level line: a slope that goes on through it takes over, one that ends in it does not
                return slope ? q.y > r.Lowest && q.y < r.Highest ? Act.Swap : Act.None : same ? Act.None : Act.Swap;
            bool under = (f & BuildCatalog.FlagUnder) != 0;
            if (slope) return old == r.Rise && under == ((flags & BuildCatalog.FlagUnder) != 0) && !same ? Act.Swap : Act.None;
            // a level line over a slope: the slope stays, but its end may have to run the other way
            bool end = !under && !(SlopeMain(it, v, q + new Vector2Int(old, 1), old) && SlopeMain(it, v, q - new Vector2Int(old, 1), old));
            return end && ((f ^ (uint)flags) & BuildCatalog.FlagLeft) != 0 ? Act.Swap : Act.None;
        }
    }

    /// Orders a line: the world is read once more, then every N cubes of it are a site of their own (it is paid and
    /// built piece by piece).
    public void PlaceRun(Run r, BuildCatalog.Item it, int mat)
    {
        if (OnForeign(Between(r.Main(0), r.Main(r.Count - 1)))) return;
        if (it.kind != BuildCatalog.Kind.Conveyor) r.flow = 0;
        int gen = Sites.Generation;
        bool free = Free;
        var deed = Reads(doing);
        var v = new CubeView(sim);
        v.Read(r.Lowest - 3, r.Highest + 4, ok =>
        {
            if (!HasRead(deed) || !ok || gen != Sites.Generation) return;
            var steps = Plan(r, it, mat, v);
            if (steps.Exists(s => s.act == Act.Blocked && OnShotLane(s.q))) Flash(LaneText);
            for (int from = 0; from < r.Count; from += N)
                OrderPiece(steps.FindAll(s => s.index >= from && s.index < from + N && s.act != Act.None && s.act != Act.Blocked), it, mat, v, free, deed);
        });
    }

    /// Orders cubes within a square of 8 x 8; false if they have to wait for material. `undo`: they put back what was there.
    bool OrderPiece(List<Step> steps, BuildCatalog.Item it, int mat, CubeView v, bool free, Deed deed, bool undo = false)
    {
        if (steps.Count == 0) return true;
        const int M = 8;                       // side of the masks: a piece of a slope is up to 4 wide and 7 high
        Vector2Int lo = steps[0].q, hi = lo;
        foreach (var s in steps) { lo = Vector2Int.Min(lo, s.q); hi = Vector2Int.Max(hi, s.q); }
        ulong remove = 0, build = 0;
        var looks = new Dictionary<int, ulong>();        // flags -> cubes
        int cubes = 0, setOff = 0, item = BuildCatalog.OptionOf(it, mat).item;
        var edits = new List<CubeEdit>();
        foreach (var s in steps)
        {
            edits.Add(CubeEdit.Of(s.q, v.MatAt(s.q), v.FlagsAt(s.q), s.act == Act.Open ? 0 : mat, s.flags));
            ulong bit = 1ul << ((s.q.y - lo.y) * M + s.q.x - lo.x);
            if (s.act != Act.Fill)
            {
                remove |= bit;
                if (BuildCatalog.PaidWith((int)v.MatAt(s.q), v.FlagsAt(s.q)) == item) setOff++;      // turning a belt round costs nothing
            }
            if (s.act == Act.Open) continue;
            build |= bit;
            cubes++;
            looks.TryGetValue(s.flags, out ulong had);
            looks[s.flags] = had | bit;
        }
        int net = cubes - setOff;
        int need = free ? 0 : Machines.BookCubes(item, net);
        var line = new Line { name = it.name, cubes = new RectInt(lo, hi - lo + Vector2Int.one), remove = remove, build = build, looks = looks, mat = mat, item = item, net = net, setOff = setOff, need = need, undo = undo };
        return OrderLine(line, edits, deed, free);
    }

    /// Cubes of a line within a square of 8 x 8: `remove` goes, `build` comes, looking as `looks` says (flags -> cubes).
    class Line
    {
        public string name;
        public RectInt cubes;
        public ulong remove, build;
        public Dictionary<int, ulong> looks = new Dictionary<int, ulong>();
        public int mat, item, net, setOff, need;      // net: cubes paid for, setOff: of `item`, that were there and pay for new ones
        public bool undo;
    }

    bool OrderLine(Line l, List<CubeEdit> edits, Deed deed, bool free)
    {
        const int M = 8;
        var lo = l.cubes.position;
        ulong plan = l.build != 0 ? l.build : l.remove;
        var site = new Site { name = l.name, item = l.item, need = l.need, cubes = l.cubes, replaces = l.build == l.remove, cell = (x, y) => ((plan >> (y * M + x)) & 1ul) != 0, edits = edits };
        site.order = OrderKind.Line;
        site.write = w =>
        {
            w.Write(l.name); w.Write(l.cubes.position); w.Write(l.cubes.size); w.Write(l.remove); w.Write(l.build); w.WriteMat(l.mat); w.Write(l.net); w.Write(l.setOff); w.Write(l.undo);
            w.Write((byte)l.looks.Count);
            foreach (var k in l.looks) { w.Write(k.Key); w.Write(k.Value); }
        };
        if (!free) site.cancel = () => Machines.UnbookCubes(l.item, l.net, l.need);
        // a wooden belt is paid with planks, not with logs as walls are
        float Paid(int flags) => (flags & BuildCatalog.FlagConveyor) != 0 ? BuildCatalog.WallPaid(sim.MatTable, l.mat, BuildCatalog.PaidWith(l.mat, (uint)flags)) : 0f;
        void Build() { foreach (var k in l.looks) sim.BuildShape(lo.x, lo.y, M, k.Value, l.mat, k.Key, Paid(k.Key)); }
        void Fill() { if (l.build != 0) sim.ClearLoose(lo.x, lo.y, M, M, l.build, counts => Machines.Spill(site.Above, counts), Build); }
        site.finish = () =>
        {
            if (l.remove == 0) Fill();
            else sim.Deconstruct(lo.x, lo.y, M, counts => { if (!l.undo || !free) Machines.RefundCubes(site.Above, counts, l.item, l.setOff); }, l.remove, Fill);
        };
        if (paid != null) { PutBack(site); return false; }
        Note(deed, site);
        Sites.Start(site, free);
        return site.done;
    }

    // ------------------------------------------------------------ where lines like to begin and end
    /// A place a line can be joined to: a port or the end of another line.
    struct Anchor
    {
        public Vector2Int cube;     // the cube of a line next to it
        public int side;            // away from it: -1 / 1
        public int flow;            // the way a belt there has to run (0: any)
        public int rise;            // end of a slope: which one (its end cube is cube - side)
        public bool line;           // the end of another line, not a port
    }

    readonly List<(Vector2Int cube, int side, bool output)> feet = new List<(Vector2Int, int, bool)>();

    /// The nearest anchor within r cubes that `fits` accepts.
    Anchor? FindAnchor(BuildCatalog.Item it, Vector2Int p, int r, Func<Anchor, bool> fits)
    {
        Anchor? best = null;
        float bestD = r + 0.5f;
        void Try(Anchor a)
        {
            float d = Vector2Int.Distance(a.cube, p);
            if (d < bestD && fits(a)) { bestD = d; best = a; }
        }
        bool belt = it.kind == BuildCatalog.Kind.Conveyor;
        if (belt || it.trough)
            foreach (var m in Machines.List)
            {
                if (m.Rect.xMin > p.x + r + 1 || m.Rect.xMax < p.x - r - 1) continue;
                MachineSystem.Feet(m.kind, m.origin, m.turn, it.trough, feet);
                foreach (var f in feet) Try(new Anchor { cube = f.cube, side = f.side, flow = !belt ? 0 : f.output ? f.side : -f.side });
            }
        if (belt)
            foreach (var d in Drills.List)
                for (int side = -1; side <= 1; side += 2) Try(new Anchor { cube = DrillSystem.BeltFoot(d.pos, d.w, side), side = side, flow = side });
        for (int y = p.y - r; y <= p.y + r; y++)
        for (int x = p.x - r - 1; x <= p.x + r + 1; x++)
        {
            var e = new Vector2Int(x, y);
            uint f = view.FlagsAt(e);
            if ((f & LineFlags) == 0 || (f & BuildCatalog.FlagUnder) != 0 || !SameLine(it, view.MatAt(e), f)) continue;
            for (int side = -1; side <= 1; side += 2)
            {
                var q = e + new Vector2Int(side, 0);
                if (!Buildable(view.MatAt(q)) || SameLine(it, view, q - new Vector2Int(0, 1))) continue;     // no end, or the space over a slope
                Try(new Anchor { cube = q, side = side, flow = !belt ? 0 : (f & BuildCatalog.FlagLeft) != 0 ? -1 : 1, rise = RiseOf(f), line = true });
            }
        }
        return best;
    }

    /// First cube of a run that goes away from an anchor: a slope that carries on another one starts on its last cube,
    /// else the corner between them would stay open.
    static Vector2Int StartAt(Anchor a, int dx, int slope) =>
        a.rise != 0 && a.rise == dx * slope && a.side == dx ? a.cube - new Vector2Int(a.side, 0) : a.cube;

    /// First cube of a belt that turns back at the end of another one and takes over its load (a switchback). The load
    /// falls off that end into the next column: the new belt has to pass there either so low that the load does not
    /// climb back onto the old one (ConveyorK lifts it through any belt cubes in its way), or, going up, right at the end,
    /// so that the load climbs onto the new belt. Drawn along the old belt itself it lies on it exactly and turns it round.
    static Vector2Int TurnAt(Anchor a, Vector2Int raw, int dx, int slope)
    {
        int past = (raw.x - a.cube.x) * a.side;                                  // columns from that one to the start
        int h = raw.y + slope * past - a.cube.y;                                 // the new belt's height there, over the old end
        bool rises = a.rise * a.side > 0, along = a.rise == dx * slope;
        int best = int.MaxValue;
        void Try(int y) { if (Mathf.Abs(y - h) < Mathf.Abs(best - h) || best == int.MaxValue) best = y; }
        if (along) Try(-slope);
        else if (slope > 0) { Try(0); Try(1); if (past > 0) Try(2); }
        else if (slope == 0 && rises) Try(1);
        if (slope <= 0) Try(Mathf.Min(h, rises ? -3 : -2));                      // a rising belt has a second cube under its end
        if (best == int.MaxValue || Mathf.Abs(best - h) > SnapRadius + 1) return raw;
        past = Mathf.Max(past, along || slope > 0 ? 0 : 2);                      // what lands on the very end would roll off it
        return a.cube + new Vector2Int(a.side * past, best - slope * past);
    }

    static int FlowOf(BuildCatalog.Item it, int rot) => BuildCatalog.ConveyorLeft(it, rot) ? -1 : 1;
    static int RiseOf(BuildCatalog.Item it, int rot) =>
        !it.diagonal ? 0 : it.kind == BuildCatalog.Kind.Conveyor ? ((rot & 3) < 2 ? 1 : -1) : (rot & 1) == 0 ? 1 : -1;

    static int RotationOf(BuildCatalog.Item it, Run r)
    {
        bool left = r.flow < 0;
        if (it.kind != BuildCatalog.Kind.Conveyor) return r.Rise < 0 ? 1 : 0;
        return !it.diagonal ? (left ? 1 : 0) : r.Rise > 0 ? (left ? 1 : 0) : left ? 2 : 3;
    }

    /// The piece of N cubes in a square whose bottom left cube is `pos`, turned by `rot` (scenes of the autotests).
    public static Run PieceIn(Vector2Int pos, BuildCatalog.Item it, int rot)
    {
        int rise = RiseOf(it, rot), dx = it.kind == BuildCatalog.Kind.Conveyor ? FlowOf(it, rot) : rise < 0 ? -1 : 1;
        var r = new Run { dx = dx, slope = rise * dx, len = N, flow = dx };
        r.a = pos + new Vector2Int(dx > 0 ? 0 : N - 1, r.slope < 0 ? N - 1 : 0);
        return r;
    }

    // ------------------------------------------------------------ the line under the cursor
    bool stroke;                    // the button is held: a line, or a wall painted on its own grid
    Vector2Int strokeFrom, strokeLast, strokePress;      // strokePress: the cube under the mouse then, the line may begin beside it
    Anchor? strokeAnchor;
    int strokeX, strokeY;           // the way the line goes, kept while the mouse is about level with its start
    bool strokeFlip;                // R during the stroke: the belt runs against it

    public bool Stroking => stroke;

    /// What a line begun at a cube joins (null: nothing), and that cube, moved to where it really begins. A trough is seen
    /// as high as its wall: one begun on that wall goes on from the floor under it, or it would hang in steps over the
    /// other. That and closing up to an end right beside are no snapping, so they work without it too.
    Anchor? Grip(BuildCatalog.Item it, ref Vector2Int cube)
    {
        var a = Snap ? FindAnchor(it, cube, SnapRadius, _ => true) : null;
        if (a != null || !it.trough) return a;
        for (int k = 0; k <= TroughWall; k++)
        {
            var q = cube - new Vector2Int(0, k);
            if (Buildable(view.MatAt(q))) continue;
            if (!SameLine(it, view, q)) break;
            cube = (view.FlagsAt(q) & BuildCatalog.FlagUnder) != 0 ? q + new Vector2Int(0, 1) : q;
            return null;
        }
        return Snap ? null : FindAnchor(it, cube, 1, _ => true);
    }
    const int TroughWall = 3;       // TROUGH_H in SimCommon.hlsl

    /// The line from the stroke's start to a cube (`moved`), or the piece a click would lay there.
    Run RunTo(BuildCatalog.Item it, Vector2Int cube, bool moved)
    {
        int rise = RiseOf(it, Rotation), flow = FlowOf(it, Rotation);
        bool belt = it.kind == BuildCatalog.Kind.Conveyor;
        var from = cube;
        var start = moved || stroke ? strokeAnchor : Grip(it, ref from);
        var r = new Run { a = stroke ? strokeFrom : from, len = N };
        // the end of a belt whose load comes out there: a line that goes back from it is not its continuation
        bool Turns(int dx) => belt && start is Anchor e && e.line && e.flow == e.side && e.side != dx;
        if (!moved)
        {
            r.dx = it.diagonal && Turns(flow) ? flow : start?.side ?? (belt ? flow : rise < 0 ? -1 : 1);
            r.slope = rise * r.dx;
        }
        else
        {
            var d = cube - strokePress;
            if (Mathf.Abs(d.x) > 1 || strokeX == 0) strokeX = d.x != 0 ? Math.Sign(d.x) : belt ? flow : 1;
            if (Mathf.Abs(d.y) > 1 || strokeY == 0) strokeY = d.y != 0 ? Math.Sign(d.y) : rise * strokeX;
            r.dx = strokeX;
            r.slope = it.diagonal ? strokeY : 0;
            int n = it.diagonal ? Mathf.RoundToInt((d.x * strokeX + d.y * strokeY) * 0.5f) : d.x * strokeX;
            r.len = Mathf.Clamp(n + 1, Snap ? N : 1, MaxRun);
            flow = r.dx;
        }
        bool turn = Turns(r.dx);
        if (turn)
        {
            var at = TurnAt(start.Value, r.a, r.dx, r.slope);
            if (moved) r.len = Mathf.Clamp(r.len + (r.a.x - at.x) * r.dx, N, MaxRun);         // the far end stays under the mouse
            r.a = at;
        }
        else if (belt && start?.side == -r.dx) { }          // away from a port or against the other line: just as it is drawn
        else if (start is Anchor s)
        {
            r.a = StartAt(s, r.dx, r.slope);
            if (r.a != s.cube) r.len++;          // the first cube is there already
        }
        int must = start is Anchor to && (!belt || to.side == r.dx) ? to.flow : 0;
        if (Snap && moved && (belt || start == null || start.Value.side == r.dx)) SnapEnd(it, ref r, start == null, ref must);
        r.flow = !belt ? 0 : (must != 0 ? must : flow) * (stroke && strokeFlip ? -1 : 1);
        return r;
    }

    /// Fits the far end of a line to a port or another line near it: by its length, by a few level cubes behind a
    /// slope or, if its start is free, by moving the whole line. Failing that it goes on up to a wall close ahead.
    void SnapEnd(BuildCatalog.Item it, ref Run r, bool movable, ref int flow)
    {
        Run raw = r, best = r;
        bool Fit(Anchor a, out Run f)
        {
            f = raw;
            if (a.side != -raw.dx || (strokeAnchor is Anchor own && own.cube == a.cube)) return false;
            var to = raw.slope != 0 && a.rise == raw.Rise ? a.cube - new Vector2Int(a.side, 0) : a.cube;
            int along = (to.x - raw.a.x) * raw.dx, up = to.y - raw.a.y;
            if (raw.slope == 0)
            {
                if (up != 0 && !movable) return false;
                f.a.y += up;
                f.len = along + 1;
                return f.len > 0;
            }
            int steps = up * raw.slope, rest = along - steps;
            if (steps < 1) return false;
            f.len = steps + 1;
            if (movable && Mathf.Abs(rest) <= SnapRadius) f.a.x += rest * raw.dx;
            else if (rest >= 0 && rest <= 2 * SnapRadius) f.tail = rest;
            else return false;
            return true;
        }
        if (FindAnchor(it, raw.End, SnapRadius, a => Fit(a, out _)) is Anchor hit && Fit(hit, out best))
        {
            r = best;
            if (flow == 0) flow = hit.flow;
            return;
        }
        for (int k = 1; k <= ShapeSnapRadius; k++)
        {
            var q = new Vector2Int(raw.End.x + k * raw.dx, raw.End.y + k * raw.slope);
            if (Buildable(view.MatAt(q))) continue;
            bool into = raw.slope != 0 && SameLine(it, view, q) && RiseOf(view.FlagsAt(q)) == 0;     // ends in a level line
            r.len += into ? k : k - 1;
            break;
        }
        for (int k = 1; movable && k <= ShapeSnapRadius; k++)
        {
            if (Buildable(view.MatAt(new Vector2Int(raw.a.x - k * raw.dx, raw.a.y - k * raw.slope)))) continue;
            r.a -= new Vector2Int(raw.dx, raw.slope) * (k - 1);
            r.len += k - 1;
            break;
        }
    }

    // ------------------------------------------------------------ snapping of shapes and machines
    /// The cubes of a thing and the cubes right around it (one entry for every side that touches).
    class Outline
    {
        public readonly List<Vector2Int> cubes = new List<Vector2Int>(), around = new List<Vector2Int>();

        public Outline(int w, int h, Func<int, int, bool> cell)
        {
            bool At(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && cell(x, y);
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (!cell(x, y)) continue;
                cubes.Add(new Vector2Int(x, y));
                if (!At(x - 1, y)) around.Add(new Vector2Int(x - 1, y));
                if (!At(x + 1, y)) around.Add(new Vector2Int(x + 1, y));
                if (!At(x, y - 1)) around.Add(new Vector2Int(x, y - 1));
                if (!At(x, y + 1)) around.Add(new Vector2Int(x, y + 1));
            }
        }
    }

    readonly Dictionary<(BuildCatalog.Item, int), Outline> outlines = new Dictionary<(BuildCatalog.Item, int), Outline>();
    readonly Dictionary<(BuildCatalog.Item, int, Vector2Int, int), (Vector2Int at, float links)> snapped = new Dictionary<(BuildCatalog.Item, int, Vector2Int, int), (Vector2Int, float)>();
    float snapScore;                // Links of the place found last
    int autoTurn = -1;              // the turn snapping has chosen for the ghost (-1: the player's)
    bool handTurn;                  // R was pressed since the item was picked: its turn is the player's own

    /// Where the ghost snaps to. Until the player turns it with R it may also turn by itself: to where goods can come in
    /// from what stands there, or go out into it.
    Vector2Int SnapTurned(BuildCatalog.Item it, int rot, Vector2Int raw)
    {
        var at = SnapPos(it, rot, raw);
        bool valve = it.kind == BuildCatalog.Kind.Valve;
        if (handTurn || stroke || !(valve || IsMachine(it)) || Loose(it)) return at;
        float own = snapScore, best = own;
        int turns = valve || it.kind == BuildCatalog.Kind.Crossing ? 4 : 2;
        for (int k = 1; k < turns; k++)
        {
            int other = (rot + k) % turns;
            var p = SnapPos(it, other, raw);
            if (snapScore < 40f || snapScore < best + 20f) continue;
            best = snapScore; at = p; autoTurn = other;
        }
        return at;
    }

    /// The best place within a few cubes of `raw`: touching as much as possible, overlapping nothing. Over a wall that
    /// would be replaced it lines up with it instead. Machines and drills move only to meet a port, a belt or a valve, else
    /// they stay under the cursor or come out of what is hard: loose ground is no obstacle to build in, so touching drew them down into it.
    Vector2Int SnapPos(BuildCatalog.Item it, int rot, Vector2Int raw)
    {
        var key = (it, rot, raw, view.Stamp);
        if (snapped.TryGetValue(key, out var was)) { snapScore = was.links; return was.at; }
        if (snapped.Count > 8) snapped.Clear();
        PortsNear(raw);
        bool machine = IsMachine(it), drill = IsDrill(it);
        if (!outlines.TryGetValue((it, rot), out var o))
        {
            if (machine) { var s = MachineSystem.CubesOf(KindOf(it)); o = new Outline(s.x, s.y, (x, y) => MachineSystem.Body(KindOf(it), (rot & 1) == 1, x, y)); }
            else if (drill) { int w = ShaftW(it); o = new Outline(w + 2, DrillSystem.Height, (x, y) => DrillSystem.Body(w, x, y)); }
            else { var c = BuildCatalog.CellsFor(it, rot); o = new Outline(N, N, (x, y) => c[y * N + x]); }
            outlines[(it, rot)] = o;
        }
        var shift = drill ? new Vector2Int(-1, 0) : Vector2Int.zero;       // a drill is placed by its shaft
        bool goesOver = GoesOver(it.kind);
        int Over(Vector2Int p) { int c = 0; foreach (var q in o.cubes) if (!Buildable(view.MatAt(p + shift + q)) && !(goesOver && Replaceable(p + q))) c++; return c; }
        bool heavy = machine || drill;
        int Buried(Vector2Int p) { int c = 0; foreach (var q in o.cubes) if (MaterialDB.IsGround((int)view.MatAt(p + shift + q))) c++; return c; }
        int buried = heavy ? Buried(raw) : 0, inTheWay = heavy ? Over(raw) : 0;
        bool replace = !machine && !drill && 2 * Over(raw) >= o.cubes.Count;
        int r = machine || drill ? SnapRadius : ShapeSnapRadius;
        float best = float.MinValue;
        snapScore = 0f;
        var at = raw;
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            var p = raw + new Vector2Int(dx, dy);
            int over = Over(p);
            float score = -0.6f * Mathf.Sqrt(dx * dx + dy * dy), links = 0f;
            if (replace) score += over;
            else
            {
                score -= (machine || drill ? 8f : 2f) * over;
                links = Links(it, rot, p, o) + Docks(it, rot, p);
                score += links;
                if (heavy)
                {
                    if (p == raw) { }
                    else if (links > 0f) { score -= 3f * Mathf.Max(0, Buried(p) - buried); if (score <= 0f) continue; }
                    else if (over >= inTheWay || Buried(p) > buried) continue;       // out of something hard it still gives way
                }
                else foreach (var q in o.around) if (!Buildable(view.MatAt(p + shift + q))) score += 1f;
            }
            if (score > best + 1e-3f) { best = score; at = p; snapScore = over > 0 ? 0f : links; }
        }
        snapped[key] = (at, snapScore);
        return at;
    }

    // ports of what stands near the ghost; m: null for the outlets of a drill
    readonly List<(Vector2Int cube, int side, bool output, Machine m, Port p)> nearPorts = new List<(Vector2Int, int, bool, Machine, Port)>();

    void PortsNear(Vector2Int at)
    {
        nearPorts.Clear();
        bool Near(Vector2Int q) => Mathf.Abs(q.x - at.x) < 40 && Mathf.Abs(q.y - at.y) < 40;
        foreach (var m in Machines.List)
            foreach (var p in m.ports) if (Near(p.cube)) nearPorts.Add((p.cube, p.dir == 1 ? -1 : 1, p.output, m, p));
        foreach (var d in Drills.List)
            for (int side = -1; side <= 1; side += 2)
                if (Near(d.pos)) nearPorts.Add((DrillSystem.PortCube(d.pos, d.w, side), side, true, null, null));
    }

    /// Outlets that would stand right in front of an inlet, of what is there or of the ghost, if goods could really go that
    /// way: what comes out of the one is taken by the other. A valve belongs to the port it leads to or from.
    float Docks(BuildCatalog.Item it, int rot, Vector2Int p)
    {
        float score = 0;
        if (it.kind == BuildCatalog.Kind.Valve)
        {
            int way = ValveSystem.DirOf(rot).x;
            if (way == 0) return 0f;
            var cells = BuildCatalog.CellsFor(it, rot);
            foreach (var w in nearPorts)
            {
                var q = w.cube + new Vector2Int(w.side, 0) - p;
                if (q.x < 0 || q.y < 0 || q.x >= N || q.y >= N || !cells[q.y * N + q.x] || way != (w.output ? w.side : -w.side)) continue;
                score += q.y > 0 && cells[(q.y - 1) * N + q.x] ? 41f : 40f;
            }
            return score;
        }
        bool drill = IsDrill(it);
        if (!drill && !IsMachine(it)) return 0f;
        var ghost = drill ? null : MachineSystem.Ghost(KindOf(it), rot);
        if (ghost?.forester != null && Machines.JoinsRow(p)) score += 60f;      // a row of foresters is one building
        void Port(Vector2Int cube, int side, bool output, Port own)
        {
            foreach (var w in nearPorts)
            {
                int up = w.cube.y - cube.y;
                if (w.output == output || w.side != -side || w.cube.x != cube.x + side || up < -1 || up > 1) continue;
                ulong gives = output ? Machines.Offers(ghost, own) : Machines.Offers(w.m, w.p), takes = output ? Machines.Accepts(w.m, w.p) : Machines.Accepts(ghost, own);
                if ((gives & takes) != 0) score += up == 0 ? 45f : 41f;
            }
            var v = Valves.AtCube(cube + new Vector2Int(side, 0));
            if (v != null && v.Dir.x == (output ? side : -side)) score += 40f;
        }
        if (drill) for (int side = -1; side <= 1; side += 2) Port(DrillSystem.PortCube(p, ShaftW(it), side), side, true, null);
        else foreach (var g in ghost.ports) Port(p + g.cube, g.dir == 1 ? -1 : 1, g.output, g);
        return score;
    }

    /// Belts and troughs that would meet a port of a machine or the side of a valve, or run on over it.
    float Links(BuildCatalog.Item it, int rot, Vector2Int p, Outline o)
    {
        float score = 0;
        var up = new Vector2Int(0, 1);
        if (IsMachine(it))
            for (int t = 0; t < 2; t++)
            {
                MachineSystem.Feet(KindOf(it), p, rot, t == 1, feet);
                foreach (var f in feet)
                {
                    uint l = view.FlagsAt(f.cube);
                    int off = 0;
                    if (KindOf(it) == MachineKind.Crossing)      // slopes that meet between cubes: one belt is a cube lower
                        for (; off > -1 && (l & BuildCatalog.FlagConveyor) == 0; off--) l = view.FlagsAt(f.cube - up);
                    if ((l & (t == 1 ? BuildCatalog.FlagTrough : BuildCatalog.FlagConveyor)) == 0 || !Buildable(view.MatAt(f.cube + up * (1 + off)))) continue;
                    // a belt has to run towards an input and away from an output
                    if (t == 1 || ((l & BuildCatalog.FlagLeft) != 0 ? -1 : 1) == (f.output ? f.side : -f.side)) score += off == 0 ? 40f : 36f;
                }
            }
        else if (IsDrill(it))
            for (int side = -1; side <= 1; side += 2)
            {
                var q = DrillSystem.BeltFoot(p, ShaftW(it), side);
                uint l = view.FlagsAt(q);
                if ((l & BuildCatalog.FlagConveyor) != 0 && ((l & BuildCatalog.FlagLeft) != 0 ? -1 : 1) == side && Buildable(view.MatAt(q + up))) score += 40f;
            }
        else if (it.kind == BuildCatalog.Kind.Valve && (rot & 1) == 0)
        {
            for (int x = 0; x < N; x++) if (LevelBelt(p + new Vector2Int(x, ValveTop)) != 0) score += 3f;       // into a belt: its top level with it
        }
        else if (it.kind == BuildCatalog.Kind.Valve)
            foreach (var q in o.around)      // a load on a belt has to come up to the valve's side
                if (Buildable(view.MatAt(p + q)) && (view.FlagsAt(p + q - up) & BuildCatalog.FlagConveyor) != 0 && (q.x < 1 || q.x > 2)) score += 3f;
        return score;
    }
}
