using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// -routetest (-autotest 90 -fast -showui -hidedebug): belts built by points (BeltRoute.cs). Every scene is clicked through as a
/// player would, then gravel is put on the new belt and, where there is another one, sand on that; both have to arrive.
/// A scene reads cubes/crossings/blocked>gravel+sand. What it has to be is in README.md.
public partial class SandboxApp
{
    bool routeTest;
    string routeLog = "";

    class RouteScene
    {
        public string name;
        public Vector2Int[] clicks;
        public bool confirm = true;             // by the right button; else it has to end by itself
        public Vector2Int feed, end;            // where gravel goes on, about where it arrives
        public Vector2Int? sand, sandEnd;
        public Action<int, int> build;          // what stands there before
        public Func<int> got;                   // instead of counting on the floor
        public int points, cubes, crossings, blocked;
        public bool open;
    }

    IEnumerator RouteRun()
    {
        const int C = FluidSim.Cube, W = 78, H = 76, X0 = 300, Y0 = 660;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;
        var logi = BuildCatalog.Categories[6].items;
        Vector2Int At(int s, Vector2Int q) => new Vector2Int(X0 + s % 7 * W, Y0 + s / 7 * H) + q;
        Vector2 Mid(Vector2Int q) => (q + new Vector2(0.5f, 0.5f)) * C;
        Vector2Int V(int x, int y) => new Vector2Int(x, y);
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt(x * C, y * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        void Belt(int x, int y, int len, int dx, int up = 0, int mat = Mat.Copper) =>
            build.PlaceRun(new Run { a = new Vector2Int(x, y), dx = dx, slope = up, len = len, flow = dx }, logi[up == 0 ? 0 : 1], mat);
        Machine from = null, to = null, back = null, source = null;
        // a splitter that lets everything out by its upper outlet, fed by a belt
        void Filter(int x, int y, int turn)
        {
            var m = machines.Add(MachineKind.Splitter, new Vector2Int(x, y), turn, Mat.Copper);
            m.ports[1].mask = 0;
            Belt(turn == 0 ? x - 10 : x + 13, y, 10, turn == 0 ? 1 : -1);
        }

        var scenes = new List<RouteScene>
        {
            new RouteScene { name = "level", clicks = new[] { V(10, 20), V(50, 20) }, feed = V(12, 21), end = V(51, 20) },
            new RouteScene { name = "down", clicks = new[] { V(10, 40), V(60, 14) }, feed = V(12, 41), end = V(61, 14) },
            new RouteScene { name = "up", clicks = new[] { V(10, 14), V(60, 40) }, feed = V(12, 15), end = V(61, 40) },
            new RouteScene { name = "steepDown", clicks = new[] { V(30, 50), V(40, 12) }, feed = V(30, 51), end = V(41, 12) },
            new RouteScene { name = "steepUp", clicks = new[] { V(30, 12), V(40, 44) }, feed = V(30, 13), end = V(41, 44) },
            new RouteScene { name = "around", clicks = new[] { V(8, 12), V(66, 12) }, feed = V(10, 13), end = V(67, 12), build = (x, y) => Fill(x + 34, y + 1, 6, 24, Mat.Stone) },
            new RouteScene { name = "via", clicks = new[] { V(8, 12), V(34, 34), V(66, 12) }, feed = V(10, 13), end = V(67, 12) },
            new RouteScene { name = "overUp", clicks = new[] { V(8, 8), V(66, 36) }, feed = V(10, 9), end = V(67, 36), sand = V(5, 21), sandEnd = V(70, 20), build = (x, y) => Belt(x + 4, y + 20, 66, 1) },
            new RouteScene { name = "overDown", clicks = new[] { V(8, 36), V(66, 8) }, feed = V(10, 37), end = V(67, 8), sand = V(68, 21), sandEnd = V(4, 20), build = (x, y) => Belt(x + 69, y + 20, 66, -1) },
            new RouteScene { name = "slopeUp", clicks = new[] { V(6, 10), V(68, 40) }, feed = V(8, 11), end = V(69, 40), sand = V(17, 47), sandEnd = V(56, 8), build = (x, y) => Belt(x + 17, y + 46, 40, 1, -1) },
            new RouteScene { name = "slopeDown", clicks = new[] { V(6, 40), V(68, 10) }, feed = V(8, 41), end = V(69, 10), sand = V(17, 9), sandEnd = V(66, 46), build = (x, y) => Belt(x + 17, y + 8, 40, 1, 1) },
            new RouteScene { name = "into", clicks = new[] { V(14, 40), V(40, 14) }, confirm = false, feed = V(16, 41), end = V(70, 14), build = (x, y) => Belt(x + 6, y + 14, 64, 1) },
            new RouteScene { name = "climbs", clicks = new[] { V(14, 6), V(40, 24) }, confirm = false, feed = V(16, 7), end = V(70, 24), build = (x, y) => Belt(x + 6, y + 24, 64, 1) },
            new RouteScene { name = "ports", clicks = new[] { V(14, 14), V(60, 36) }, confirm = false, build = (x, y) =>
                { from = machines.Add(MachineKind.Storage, V(x + 2, y + 6), 0, Mat.Stone); to = machines.Add(MachineKind.Storage, V(x + 48, y + 28), 0, Mat.Stone); Fill(x + 34, y + 1, 5, 20, Mat.Stone); from.stock[Mat.Gravel] = 60; }, got = () => to.stock[Mat.Gravel] },
            new RouteScene { name = "backwards", clicks = new[] { V(26, 29), V(60, 14) }, confirm = false, build = (x, y) =>
                { back = machines.Add(MachineKind.Storage, V(x + 2, y + 28), 0, Mat.Stone); source = machines.Add(MachineKind.Storage, V(x + 48, y + 6), 1, Mat.Stone); source.stock[Mat.Gravel] = 60; }, got = () => back.stock[Mat.Gravel] },
            // from an outlet back over the machine: the turn must leave the cube free where the outlet puts its load
            new RouteScene { name = "filterUp", clicks = new[] { V(34, 9), V(9, 11) }, feed = V(21, 7), end = V(8, 11), build = (x, y) => Filter(x + 30, y + 6, 0) },
            new RouteScene { name = "filterMirror", clicks = new[] { V(39, 9), V(66, 11) }, feed = V(52, 7), end = V(67, 11), build = (x, y) => Filter(x + 40, y + 6, 1) },
            new RouteScene { name = "filterDown", clicks = new[] { V(34, 33), V(9, 8) }, feed = V(21, 31), end = V(8, 8), build = (x, y) => Filter(x + 30, y + 30, 0) },
            new RouteScene { name = "fromShort", clicks = new[] { V(35, 9), V(9, 13) }, feed = V(21, 7), end = V(8, 13), build = (x, y) => { Filter(x + 30, y + 6, 0); Belt(x + 34, y + 9, 1, 1); } },
            // the turn right at the outlet, laid by hand: the outlet lifts its load onto it
            new RouteScene { name = "filterTight", clicks = new Vector2Int[0], feed = V(21, 7), end = V(8, 11), build = (x, y) => { Filter(x + 30, y + 6, 0); Belt(x + 34, y + 9, 1, 1); Belt(x + 35, y + 10, 2, -1, 1); Belt(x + 33, y + 11, 25, -1); } },
        };
        for (int k = 0; k < scenes.Count; k++)
        {
            var o = At(k, Vector2Int.zero);
            Fill(o.x, o.y, W, 1, Mat.Stone);
            Fill(o.x, o.y + 1, 1, 58, Mat.Stone);
            Fill(o.x + W - 1, o.y + 1, 1, 58, Mat.Stone);
            scenes[k].build?.Invoke(o.x, o.y);
        }
        // ways on paper only: from every outlet of these to places all around
        var sweeps = new List<Machine>();
        foreach (var (kind, turn) in new[] { (MachineKind.Splitter, 0), (MachineKind.Splitter, 1), (MachineKind.Sawmill, 0), (MachineKind.Sawmill, 1), (MachineKind.Storage, 0), (MachineKind.Forester, 0) })
        {
            var o = At(21 + sweeps.Count, Vector2Int.zero);
            Fill(o.x, o.y, W, 1, Mat.Stone);
            sweeps.Add(machines.Add(kind, o + V(30, 14), turn, Mat.Stone));
        }
        yield return Ticks(0.6f);
        ppc = 5f;
        for (int k = 0; k < scenes.Count; k++)
        {
            var s = scenes[k];
            camPos = Mid(At(k, V(W / 2, 28))) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
            build.Select(logi[0]);
            build.Material = Mat.Steel;
            for (int c = 0; c < s.clicks.Length; c++)
            {
                var w = Mid(At(k, s.clicks[c]));
                for (int f = 0; f < 14; f++) { build.HandleWorld(w, false, false); yield return null; }
                if (c == s.clicks.Length - 1)
                {
                    (s.cubes, s.crossings, s.blocked) = build.RouteNumbers;
                    build.FreezeHover(w);
                    yield return null; yield return null;
                    ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"plan_{s.name}.png"));
                    yield return null; yield return null;
                    build.Thaw();
                }
                build.HandleWorld(w, true, true);
                for (int f = 0; f < 8; f++) { yield return null; build.HandleWorld(w, false, false); }
            }
            s.points = build.RoutePoints;
            if (s.confirm) build.ConfirmRoute();
            s.open = build.Routing;
            for (int f = 0; f < 6; f++) yield return null;
            build.Deselect();
        }
        yield return Ticks(0.6f);
        build.Select(logi[0]);
        build.Material = Mat.Steel;
        var paper = new CubeView(sim);
        bool? read = null;
        paper.Read(Y0 + 3 * H - 60, Y0 + 4 * H + 60, ok => read = ok);
        while (read == null) yield return null;
        foreach (var m in sweeps)
        {
            var (found, stuck, first) = build.SweepRoutes(m, paper);
            routeLog += $"sweep{m.kind}{m.turn}={found}/{stuck}{first} ";
            yield return null;
        }
        build.Deselect();
        ppc = Screen.width / (7f * W * C) * 0.98f;
        camPos = new Vector2(X0 * C, (Y0 - 24) * C);
        var fed = new int[scenes.Count];
        for (float next = 0f, until = GameClock.Now + 6f; GameClock.Now < until;)
        {
            yield return null;
            if (GameClock.Now < next) continue;
            next = GameClock.Now + 0.5f;
            for (int k = 0; k < scenes.Count; k++)
            {
                if (fed[k] >= 12) continue;
                fed[k]++;
                var s = scenes[k];
                if (s.got == null) { var q = At(k, s.feed); Fill(q.x, q.y, 1, 1, Mat.Gravel); }
                if (s.sand is Vector2Int a) { var q = At(k, a); Fill(q.x, q.y, 1, 1, Mat.Sand); }
            }
        }
        yield return Ticks(3f);
        ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "routes.png"));
        yield return Ticks(24f);
        for (int k = 0; k < scenes.Count; k++)
        {
            var s = scenes[k];
            int gravel = 0, sand = 0, waiting = 0;
            void Count(Vector2Int e, int mat, Action<int> add)
            {
                var o = At(k, Vector2Int.zero);
                int x0 = Mathf.Max(1, e.x - 11), x1 = Mathf.Min(W - 1, e.x + 11);
                waiting++;
                sim.ReadBlock(o.x + x0, o.y + 1, x1 - x0, e.y, (m, _) => { waiting--; if (m != null) add(m.Count(v => v == mat)); });
            }
            if (s.got != null) gravel = s.got(); else Count(s.end, Mat.Gravel, n => gravel = n);
            if (s.sandEnd is Vector2Int z) Count(z, Mat.Sand, n => sand = n);
            while (waiting > 0) yield return null;
            routeLog += $"{s.name}={s.cubes}/{s.crossings}/{s.blocked}>{gravel}{(s.sand != null ? "+" + sand : "")}{(s.open ? " OPEN" : "")} ";
        }
        for (int row = 0; row < 3; row++)
        {
            ppc = 2.4f;
            camPos = Mid(At(row * 7 + 3, V(W / 2, 28))) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
            yield return null; yield return null;
            ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"after_{row}.png"));
            yield return null; yield return null;
        }
        routeLog += "done";
        yield return Ticks(1.2f);
        quitFrames = 3;
    }
}

public partial class BuildUI
{
    /// -routetest: ways from every outlet of a machine to places all around it, each with a load sent along it: how many
    /// there are, how many of them hold it up, and the first of those.
    public (int found, int stuck, string first) SweepRoutes(Machine m, CubeView v)
    {
        var was = view;
        view = v;
        int found = 0, stuck = 0;
        string first = "";
        var feet = new List<(Vector2Int cube, int side, bool output)>();
        MachineSystem.Feet(m.kind, m.origin, m.turn, false, feet);
        foreach (var f in feet)
            for (int y = -12; y <= 36; y += 3)
                for (int x = -34; f.output && x <= 34; x += 4)
                {
                    var to = f.cube + new Vector2Int(x, y);
                    if (to == f.cube || !Buildable(v.MatAt(to))) continue;
                    DropRoute();
                    nodes.Add(new RouteNode { cube = f.cube, dx = f.side, gives = true });
                    BeginSearch(new RouteNode { cube = to }, false);
                    search.Work(int.MaxValue);
                    if (search.Way == null) continue;
                    found++;
                    var p = PlanWays(new List<BeltWay> { search.Way }, v, Material);
                    if (p.crossings.Count == 0 && Rides(p, v, f.cube, to)) continue;
                    if (stuck++ == 0) first = $"(from {f.cube - m.origin} to {to - m.origin})";
                }
        DropRoute();
        view = was;
        return (found, stuck, first);
    }

    /// Whether a load put on the first cube of a planned belt gets to its last one, by the rules of PowderK and ConveyorK.
    static bool Rides(RoutePlan p, CubeView v, Vector2Int foot, Vector2Int end)
    {
        const int Climb = 3;            // BELT_CLIMB
        var laid = new Dictionary<Vector2Int, int>();
        foreach (var l in p.laid) laid.TryAdd(l.q, l.flags);
        int Belt(Vector2Int c)          // the way it runs, 0: none
        {
            bool mine = laid.TryGetValue(c, out int f);
            if (!mine && (Buildable(v.MatAt(c)) || ((f = (int)v.FlagsAt(c)) & BuildCatalog.FlagConveyor) == 0)) return 0;
            return (f & BuildCatalog.FlagLeft) != 0 ? -1 : 1;
        }
        bool Shut(Vector2Int c) => Belt(c) != 0 || !Buildable(v.MatAt(c));
        var q = foot + Vector2Int.up;
        if (Shut(q)) return false;
        for (int n = 0; n < 4000; n++)
        {
            if (q == end + Vector2Int.up) return true;
            int dir = Belt(q + Vector2Int.down);
            if (dir == 0)
            {
                if (Shut(q + Vector2Int.down)) return false;
                q.y--;
                continue;
            }
            var t = q + new Vector2Int(dir, 0);
            for (int k = 0; k < Climb && Belt(t) != 0; k++) t.y++;
            if (Shut(t)) return false;
            // another belt would put it right back
            var b = t;
            for (int k = 0; k < Climb && !Shut(b + Vector2Int.down); k++) b.y--;
            if (Belt(b + Vector2Int.down) == -dir)
            {
                b.x -= dir;
                for (int k = 0; k < Climb && b.y < q.y && Belt(b) != 0; k++) b.y++;
                if (b == q) return false;
            }
            q = t;
        }
        return false;
    }
}
