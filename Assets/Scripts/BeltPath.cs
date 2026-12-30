using System;
using System.Collections.Generic;
using UnityEngine;

/// A way for a belt, in the order its load rides: what BeltSearch finds and BuildUI lays (BeltRoute.cs).
public class BeltWay
{
    public struct Cube
    {
        public Vector2Int q;
        public int dx;              // the way the belt runs there: -1 left, 1 right
        public bool joint;          // nothing joins it to the cube before: the load falls onto it or comes out of a crossing
        public bool there;          // an old belt's cube that this one goes on from
    }

    /// A crossing where another belt was in the way.
    public class Cross
    {
        public Vector2Int origin;
        public int turn;            // MachineSystem.CrossName
        public bool level;          // that belt is level: it goes over or under by a short slope beside the crossing
        public int row;             // ...its height
        public int column, away;    // ...the first column of that slope and the way it leads from the crossing
        public int up;              // ...1 it goes over, -1 under
        public int flow;            // where that belt's load rides
    }

    public readonly List<Cube> cubes = new List<Cube>();
    public readonly List<Cross> crossings = new List<Cross>();
    public int inDx, inSlope, outDx, outSlope;      // of its first and its last step
}

/// Looks for the cheapest way of a belt over a copy of the world's cubes, a few thousand steps a frame (A*). A state is a cube and how
/// the belt came to it: left or right, level, up or down at 45 degrees. From there it goes on by a cube, turns back under
/// or over itself where it is steeper than 45 degrees (the geometry of BuildUI.TurnAt), or passes another belt through
/// a crossing. Costs, in level cubes: they are what makes the way look as a player would have drawn it.
public class BeltSearch
{
    public const int Hard = 1, Belt = 2, Under = 4, Slope = 8, RiseLeft = 16, Left = 32;
    public const int Lane = 64;             // the space over a belt: its load has to pass
    public const int Mouth = 128;           // right in front of a port: a belt that passes there would feed it or be fed
    public const int MaxW = 380, MaxH = 260;

    const float Tilted = 1.5f, Bend = 1.5f, Turning = 16f, Crossing = 24f, PastPort = 30f;
    const int MaxSteps = 260000;

    /// What is in the way, one entry per cube of `area`; filled by whoever starts the search.
    public RectInt area;
    public readonly byte[] code = new byte[MaxW * MaxH];

    readonly float[] cost = new float[MaxW * MaxH * 6];
    readonly int[] from = new int[MaxW * MaxH * 6];
    readonly byte[] move = new byte[MaxW * MaxH * 6];
    readonly int[] seen = new int[MaxW * MaxH * 6];
    int run;

    readonly Dictionary<int, (bool under, float extra)> goals = new Dictionary<int, (bool, float)>();
    Vector2Int target;
    float slack;
    bool fedStart, fedOn;           // the first cube, the old belt it goes on from: the load rides in from a belt cube behind
    float[] heapF = new float[4096];
    int[] heapS = new int[4096];
    int heap, steps;

    public bool Done { get; private set; }
    public BeltWay Way { get; private set; }

    // moves: 1..3 a step down, level, up; the rest as below; the crossings take two numbers each, for the way down and up
    const byte Began = 0, StepMid = 2, BackLevel = 4, BackDown = 5, BackUp = 6, OverLevel = 7, OnFrom = 8, Tilt = 10, Hump = 12, Dip = 14;

    public void Begin(Vector2Int target, float slack)
    {
        run++;
        this.target = target;
        this.slack = slack;
        fedStart = fedOn = false;
        goals.Clear();
        heap = steps = 0;
        Done = false;
        Way = null;
    }

    int State(int x, int y, int dx, int s) => ((y - area.y) * area.width + x - area.x) * 6 + (dx > 0 ? 0 : 3) + s + 1;

    public int CodeAt(int x, int y) => x < area.xMin || y < area.yMin || x >= area.xMax || y >= area.yMax ? Hard : code[(y - area.y) * area.width + x - area.x];
    public void Mark(int x, int y, int bits) { if (x >= area.xMin && y >= area.yMin && x < area.xMax && y < area.yMax) code[(y - area.y) * area.width + x - area.x] |= (byte)bits; }

    /// A load can pass there.
    public bool Free(int x, int y) => (CodeAt(x, y) & (Hard | Belt)) == 0;
    /// A belt can be laid there.
    public bool Room(int x, int y) => (CodeAt(x, y) & (Hard | Belt | Lane)) == 0;

    /// Where it may end. `under`: right below a belt it runs into.
    public void Goal(Vector2Int q, int dx, int s, bool under = false, float extra = 0f)
    {
        if (!area.Contains(q)) return;
        goals[State(q.x, q.y, dx, s)] = (under, extra);
    }

    /// `fed`: a piece of the way ends there already (else a port puts the load on that cube).
    public void Start(Vector2Int q, int dx, int s, bool fed = false) { fedStart = fed; if (area.Contains(q)) Relax(-1, q.x, q.y, dx, s, 0f, Began); }

    /// Goes on from the last cube of a belt that stands: along its slope, or back from its end.
    public void StartOn(Vector2Int q, int dx, int s)
    {
        if (!area.Contains(q)) return;
        int st = State(q.x, q.y, dx, s);
        for (int k = -1; k <= 1; k++) fedOn |= (CodeAt(q.x - dx, q.y + k) & (Hard | Belt)) == Belt;
        seen[st] = run; cost[st] = 0f; from[st] = -1; move[st] = OnFrom;
        if (s != 0) Step(st, q.x, q.y, dx, s, s, 0f);
        Back(st, q.x, q.y, dx, s, 0f);
    }

    float Ahead(int x, int y)
    {
        int ax = Mathf.Abs(x - target.x), ay = Mathf.Abs(y - target.y);
        float d = ay <= ax ? ax + (Tilted - 1f) * ay : Tilted * ay;
        return Mathf.Max(0f, d - slack);
    }

    void Relax(int prev, int x, int y, int dx, int s, float g, byte how)
    {
        int st = State(x, y, dx, s);
        if (seen[st] == run && cost[st] <= g) return;
        seen[st] = run;
        cost[st] = g;
        from[st] = prev;
        move[st] = how;
        Push(g + Ahead(x, y), st);
    }

    /// Goes on for so many steps; true: over (Way is null if there is none).
    public bool Work(int budget)
    {
        while (!Done && budget-- > 0)
        {
            if (heap == 0 || ++steps > MaxSteps) { Done = true; break; }
            float f = heapF[0];
            int st = Pop();
            int c = st / 6, h = st % 6, dx = h < 3 ? 1 : -1, s = h % 3 - 1;
            int x = c % area.width + area.x, y = c / area.width + area.y;
            float g = cost[st];
            if (f > g + Ahead(x, y) + 1e-3f && !goals.ContainsKey(st)) continue;      // an older, dearer way here
            if (goals.TryGetValue(st, out var goal))
            {
                if (goal.extra > 0f) { goals[st] = (goal.under, 0f); Push(g + goal.extra, st); continue; }      // looked at again when nothing is cheaper
                Way = Trace(st);
                Done = true;
                break;
            }
            for (int up = -1; up <= 1; up++) Step(st, x, y, dx, s, up, g);
            Back(st, x, y, dx, s, g);
            Cross(st, x, y, dx, s, g);
        }
        return Done;
    }

    void Step(int st, int x, int y, int dx, int s, int up, float g)
    {
        if (up < 0 && s > 0) return;            // the top of a hill takes a level cube
        int nx = x + dx, ny = y + up;
        if (!Room(nx, ny)) return;
        if (up > 0 && !Room(nx, y)) return;                                        // the cube under a slope
        if (up < 0 && (!Room(x, y - 1) || !Free(nx, y + 1))) return;
        if (!Free(nx, ny + 1) && !(goals.TryGetValue(State2(nx, ny, dx, up), out var goal) && goal.under)) return;
        g += (up == 0 ? 1f : Tilted) + (up != s ? Bend : 0f);
        if ((CodeAt(nx, ny + 1) & Mouth) != 0 && !goals.ContainsKey(State2(nx, ny, dx, up))) g += PastPort;
        Relax(st, nx, ny, dx, up, g, (byte)(StepMid + up));
    }

    int State2(int x, int y, int dx, int s) => x < area.xMin || y < area.yMin || x >= area.xMax || y >= area.yMax ? -1 : State(x, y, dx, s);

    /// Whether the load comes to this cube along a belt. A port, of a crossing too, puts it right onto the cube.
    bool Fed(int st, int s) => move[st] == Began ? fedStart : move[st] == OnFrom ? fedOn : move[st] < Tilt || s != 0;

    /// Turns back: the load falls off the end onto the next piece, or climbs onto it.
    void Back(int st, int x, int y, int dx, int s, float g)
    {
        // two turns close together lie in each other's way
        for (int k = 0, p = st; k < 5 && p >= 0; k++, p = from[p]) if (move[p] >= BackLevel && move[p] <= OverLevel) return;
        bool Lay(int cx, int cy) => Room(cx, cy) && Free(cx, cy + 1);
        if (s <= 0)
        {
            if (!Free(x + dx, y + 1) || !Free(x + dx, y) || !Free(x + dx, y - 1)) return;
            if (Lay(x + 3 * dx, y - 2) && Lay(x + 2 * dx, y - 2) && Lay(x + dx, y - 2)) Relax(st, x + dx, y - 2, -dx, 0, g + Turning + 3f, BackLevel);
            if (Lay(x + 3 * dx, y) && Room(x + 3 * dx, y - 1) && Lay(x + 2 * dx, y - 1) && Room(x + 2 * dx, y - 2) && Lay(x + dx, y - 2)) Relax(st, x + dx, y - 2, -dx, -1, g + Turning + 4.5f, BackDown);
        }
        // upwards the next piece closes the space over this cube: only what rides in from behind can climb it
        if (s >= 0 && Fed(st, s))
        {
            if (Lay(x + dx, y + 1) && Lay(x, y + 2) && Room(x, y + 1)) Relax(st, x, y + 2, -dx, 1, g + Turning + 2.5f, BackUp);
            if (s > 0 && Lay(x + dx, y + 1) && Lay(x, y + 1)) Relax(st, x, y + 1, -dx, 0, g + Turning + 2f, OverLevel);
        }
    }

    // ------------------------------------------------------------ crossings
    bool Main(int x, int y, int rise)
    {
        int c = CodeAt(x, y);
        return (c & (Hard | Belt | Under)) == Belt && (rise == 0 ? (c & Slope) == 0 : (c & Slope) != 0 && ((c & RiseLeft) != 0 ? -1 : 1) == rise);
    }

    void Cross(int st, int x, int y, int dx, int s, float g)
    {
        for (int v = -1; v <= 1; v += 2)
        {
            if (Main(x, v > 0 ? y + 4 : y - 5, -dx * v)) CrossSlope(st, x, y, dx, v, g);
            if (Main(x, v > 0 ? y + 3 : y - 4, 0)) CrossLevel(st, x, y, dx, s, v, true, g);
            if (Main(x, v > 0 ? y + 4 : y - 3, 0)) CrossLevel(st, x, y, dx, s, v, false, g);
        }
    }

    /// Through a slope of the other tilt: a crossing carries both on. One of its belts is a cube lower at the wall.
    void CrossSlope(int st, int x, int y, int dx, int v, float g)
    {
        int first = v > 0 ? y + 4 : y - 5, oy = v > 0 ? y : y - 4;
        for (int k = 0; k <= 5; k++) if (!Main(x + k * dx, first - v * k, -dx * v)) return;
        for (int k = 1; k <= 4; k++)
            for (int cy = oy; cy < oy + MachineSystem.CrossH; cy++)
            {
                int c = CodeAt(x + k * dx, cy), line = first - v * k;
                if ((c & Hard) != 0 || ((c & Belt) != 0 && cy != line && cy != line - 1)) return;
            }
        int ex = x + 5 * dx, ey = y + 4 * v;
        if (!Room(ex, ey) || !Free(ex, ey + 1)) return;
        Relax(st, ex, ey, dx, 0, g + Crossing + 5f, (byte)(Tilt + (v > 0 ? 1 : 0)));
    }

    /// Where a level belt goes to make room, seen from a state before the crossing (see BeltWay.Cross).
    static (int row, int column, int away, int up, int entry) Aside(int x, int y, int dx, int v, bool over)
    {
        bool before = over == (v > 0);                  // that slope is on the near side of the crossing
        int row = over ? (v > 0 ? y + 3 : y - 4) : (v > 0 ? y + 4 : y - 3);
        int entry = before ? x + 3 * dx : x;            // the last cube of this belt before the crossing
        return (row, before ? entry : entry + 5 * dx, before ? -dx : dx, over ? 1 : -1, entry);
    }

    /// Through a level belt: that goes over the crossing's far lane and comes down again (over), or dives under (else).
    void CrossLevel(int st, int x, int y, int dx, int s, int v, bool over, float g)
    {
        var (row, column, away, up, entry) = Aside(x, y, dx, v, over);
        bool before = away != dx;
        if (before && v < 0 && s > 0) return;
        int c0 = before ? x - dx : x, flow = CodeAt(x, row) & Left;
        for (int k = 0; k <= 9; k++) if (!Main(c0 + k * dx, row, 0) || (CodeAt(c0 + k * dx, row) & Left) != flow) return;
        // what the level belt leaves free there
        bool Gone(int cx, int cy) { int k = (cx - column) * away; return k >= 0 && k <= 3 && (cy == row || cy == row + 1); }
        bool Fr(int cx, int cy) => Gone(cx, cy) || Free(cx, cy);
        bool Rm(int cx, int cy) => Gone(cx, cy) || Room(cx, cy);
        for (int k = 0; k <= 4; k++)        // its slope
        {
            int cx = column + k * away, cy = row + up * (4 - k);
            if (k < 4 ? !Rm(cx, cy) || !Fr(cx, cy + 1) : !Fr(cx, cy + 1)) return;
            if (up > 0 ? k < 4 && !Rm(cx, cy - 1) : k > 0 && !Rm(cx, cy - 1)) return;
        }
        int ox = dx > 0 ? entry + 1 : entry - 4, oy = up > 0 ? row : row - 4;
        for (int cy = oy; cy < oy + MachineSystem.CrossH; cy++)
            for (int cx = ox; cx < ox + 4; cx++)
            {
                int c = CodeAt(cx, cy);
                if ((c & Hard) != 0 || ((c & Belt) != 0 && cy != row)) return;
            }
        // this belt: three cubes along its slope before or behind the crossing, so that the two do not meet
        int bx = before ? x : x + 5 * dx, by = before ? y : y + 4 * v;
        if (!before && (!Rm(bx, by) || !Fr(bx, by + 1))) return;
        for (int k = 1; k <= 3; k++)
        {
            int cx = bx + k * dx, cy = by + k * v;
            if (!Rm(cx, cy) || !Fr(cx, cy + 1)) return;
            if (v > 0 ? !Rm(cx, cy - 1) : !Rm(cx - dx, cy) || !Fr(cx, cy + 2)) return;
        }
        int ex = x + 8 * dx, ey = y + 7 * v;
        if (before && (!Room(ex, ey) || !Free(ex, ey + 1))) return;
        Relax(st, ex, ey, dx, before ? 0 : v, g + Crossing + 10f, (byte)((over ? Hump : Dip) + (v > 0 ? 1 : 0)));
    }

    /// Which way the streams go through a crossing: this belt's and the other's, which tilts the other way.
    static int TurnOf(int dx, int v, int other)
    {
        bool rises = dx * v > 0;                        // this belt runs along /
        int slash = rises ? dx : other, back = rises ? other : dx;
        return slash > 0 ? (back > 0 ? 0 : 2) : back > 0 ? 3 : 1;
    }

    // ------------------------------------------------------------ the way back from the goal
    BeltWay Trace(int st)
    {
        var chain = new List<int>();
        for (int k = st; k >= 0; k = from[k]) chain.Add(k);
        chain.Reverse();
        var w = new BeltWay();
        void Put(int x, int y, int dx, bool joint = false, bool there = false) => w.cubes.Add(new BeltWay.Cube { q = new Vector2Int(x, y), dx = dx, joint = joint, there = there });
        for (int i = 0; i < chain.Count; i++)
        {
            int n = chain[i], c = n / 6, h = n % 6, dx = h < 3 ? 1 : -1, x = c % area.width + area.x, y = c / area.width + area.y;
            byte how = move[n];
            if (how == Began || how == OnFrom) { Put(x, y, dx, true, how == OnFrom); continue; }
            int p = chain[i - 1] / 6, px = p % area.width + area.x, py = p / area.width + area.y, pdx = chain[i - 1] % 6 < 3 ? 1 : -1;
            if (how < BackLevel) { Put(x, y, dx); continue; }
            switch (how)
            {
                case BackLevel: Put(px + 3 * pdx, py - 2, dx, true); Put(px + 2 * pdx, py - 2, dx); Put(px + pdx, py - 2, dx); continue;
                case BackDown: Put(px + 3 * pdx, py, dx, true); Put(px + 2 * pdx, py - 1, dx); Put(px + pdx, py - 2, dx); continue;
                case BackUp: Put(px + pdx, py + 1, dx, true); Put(px, py + 2, dx); continue;
                case OverLevel: Put(px + pdx, py + 1, dx, true); Put(px, py + 1, dx); continue;
            }
            int v = (how & 1) == 1 ? 1 : -1;
            if (how < Hump)
            {
                int other = (CodeAt(px, v > 0 ? py + 4 : py - 5) & Left) != 0 ? -1 : 1;
                w.crossings.Add(new BeltWay.Cross { origin = new Vector2Int(dx > 0 ? px + 1 : px - 4, v > 0 ? py : py - 4), turn = TurnOf(dx, v, other), flow = other });
                Put(x, y, dx, true);
                continue;
            }
            var (row, column, away, up, entry) = Aside(px, py, dx, v, how < Dip);
            int flow = (CodeAt(px, row) & Left) != 0 ? -1 : 1;
            w.crossings.Add(new BeltWay.Cross { origin = new Vector2Int(dx > 0 ? entry + 1 : entry - 4, up > 0 ? row : row - 4), turn = TurnOf(dx, v, flow), level = true, row = row, column = column, away = away, up = up, flow = flow });
            bool before = away != dx;
            for (int k = 1; before && k <= 3; k++) Put(px + k * dx, py + k * v, dx);
            if (before) Put(x, y, dx, true);
            else for (int k = 0; k <= 3; k++) Put(px + (5 + k) * dx, py + (4 + k) * v, dx, k == 0);
        }
        if (Meets(w)) return null;
        var l = w.cubes;
        w.inDx = l[0].dx; w.outDx = l[l.Count - 1].dx;
        w.inSlope = l.Count > 1 && !l[1].joint ? l[1].q.y - l[0].q.y : 0;
        w.outSlope = l.Count > 1 && !l[l.Count - 1].joint ? l[l.Count - 1].q.y - l[l.Count - 2].q.y : 0;
        return w;
    }

    /// The search does not know what it has laid before: a way that runs through itself is none.
    static bool Meets(BeltWay w)
    {
        var at = new HashSet<Vector2Int>();
        foreach (var c in w.cubes) if (!at.Add(c.q)) return true;
        for (int i = 1; i < w.cubes.Count; i++)
        {
            var c = w.cubes[i];
            if (c.joint) continue;
            var p = w.cubes[i - 1];
            // the load rides there; a turn is the one place where the next piece closes it on purpose
            if (at.Contains(p.q + Vector2Int.up) && !(i < w.cubes.Count && Turns(w, i - 1))) return true;
        }
        return false;
    }

    static bool Turns(BeltWay w, int i)
    {
        for (int k = i; k < Mathf.Min(w.cubes.Count, i + 4); k++) if (w.cubes[k].joint) return true;
        return false;
    }

    // ------------------------------------------------------------ the heap
    void Push(float f, int s)
    {
        if (heap == heapF.Length) { Array.Resize(ref heapF, heap * 2); Array.Resize(ref heapS, heap * 2); }
        int i = heap++;
        while (i > 0)
        {
            int p = (i - 1) / 2;
            if (heapF[p] <= f) break;
            heapF[i] = heapF[p]; heapS[i] = heapS[p];
            i = p;
        }
        heapF[i] = f; heapS[i] = s;
    }

    int Pop()
    {
        int top = heapS[0];
        float f = heapF[--heap];
        int s = heapS[heap], i = 0;
        while (true)
        {
            int c = 2 * i + 1;
            if (c >= heap) break;
            if (c + 1 < heap && heapF[c + 1] < heapF[c]) c++;
            if (heapF[c] >= f) break;
            heapF[i] = heapF[c]; heapS[i] = heapS[c];
            i = c;
        }
        heapF[i] = f; heapS[i] = s;
        return top;
    }
}
