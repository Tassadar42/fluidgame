using System;
using System.Collections;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// Autotest of the logistics tools (-logitest): things put over belts, the crossing, Ctrl+Z, troughs begun on troughs, the hook
/// letting go in a narrow place. Everything is done with clicks and strokes as a player would. What the numbers mean
/// and what they have to be is in README.md.
public partial class SandboxApp
{
    bool logiTest;
    string logiNote = "";
    readonly Stack<IEnumerator> logiRun = new Stack<IEnumerator>();
    bool logiStarted;

    /// One step a frame; an IEnumerator that is yielded runs to its end first.
    void LogiTest(float t)
    {
        if (t < 1f) return;
        if (!logiStarted) { logiStarted = true; logiRun.Push(LogiSteps()); }
        if (logiRun.Count == 0) return;
        if (!logiRun.Peek().MoveNext()) logiRun.Pop();
        else if (logiRun.Peek().Current is IEnumerator inner) logiRun.Push(inner);
    }

    static readonly Vector2Int LogiAt = new Vector2Int(590, 700);
    static Vector2 LogiMid(Vector2 q) => (q + LogiAt + new Vector2(0.5f, 0.5f)) * FluidSim.Cube;
    static Vector2Int L(int x, int y) => new Vector2Int(x, y);

    IEnumerator Pause(float seconds) { for (float end = Time.time + seconds; Time.time < end;) yield return null; }

    /// Drags the selected item from one cube to another like a mouse would, button down at the first.
    IEnumerator Drag(BuildCatalog.Item item, int mat, Vector2Int from, Vector2Int to, int rot = 0)
    {
        if (build.Selected != item) build.Select(item);
        build.Material = mat;
        build.Rotation = rot;
        for (int k = 0; k < 6; k++) { build.HandleWorld(LogiMid(from), false, false); yield return null; }
        for (int k = 0; k < 6; k++) { build.HandleWorld(LogiMid(Vector2.Lerp(from, to, k / 4f)), k == 0, true); yield return null; }
        build.HandleWorld(LogiMid(to), false, false);
        for (int k = 0; k < 6; k++) yield return null;
        build.Deselect();
    }

    IEnumerator Click(BuildCatalog.Item item, int mat, Vector2Int at, int rot = 0) => Drag(item, mat, at, at, rot);

    IEnumerator LookAt(RectInt r, Action<Func<int, int, (int m, uint f)>> got)
    {
        bool done = false;
        sim.ReadBlock(LogiAt.x + r.x, LogiAt.y + r.y, r.width, r.height, (m, f) =>
        {
            got((x, y) => ((int)m[(y - r.y) * r.width + x - r.x], f[(y - r.y) * r.width + x - r.x]));
            done = true;
        });
        while (!done) yield return null;
    }

    IEnumerator CountIn(RectInt r, Func<int, uint, bool> what, Action<int> got) => LookAt(r, at =>
    {
        int n = 0;
        foreach (var q in r.allPositionsWithin) { var (m, f) = at(q.x, q.y); if (m != 0 && what(m, f)) n++; }
        got(n);
    });

    IEnumerator LogiSteps()
    {
        const int C = FluidSim.Cube;
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((LogiAt.x + x) * C, (LogiAt.y + y) * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        void Tray(int x, int y, int w, int lip) { Fill(x, y, w, 1, Mat.Stone); Fill(lip, y + 1, 1, 3, Mat.Stone); }      // the lip keeps the pile from sliding back under the belt
        void Note(string s) => logiNote += (logiNote == "" ? "" : " ") + s;
        void See(int x, int y, float zoom) { ppc = zoom; camPos = new Vector2((LogiAt.x + x) * C, (LogiAt.y + y) * C); }
        var logi = BuildCatalog.Categories[6].items;
        BuildCatalog.Item belt = logi[0], slope = logi[1], valve = logi[2], filter = logi[3], trough = logi[4], troughDiag = logi[5], splitter = logi[6], crossing = logi[7];
        ulong onlySand = 1ul << Mat.Sand;
        int n = 0;

        // ---- a splitter and valves put over belts
        ClearMachines(); sim.Clear();
        build.Free = true; build.Snap = true;
        See(-4, -12, 4.6f);
        for (int k = 0; k < 3; k++) yield return Drag(belt, Mat.Metal, L(0, k * 20), L(40, k * 20));
        yield return Drag(slope, Mat.Metal, L(0, 60), L(24, 84));
        for (int k = 1; k < 4; k++) Tray(k == 3 ? 23 : 39, k * 20 + (k == 3 ? 16 : -5), 24, k == 3 ? 23 : 39);
        Fill(8, 30, 24, 1, Mat.Stone);
        yield return Click(splitter, Mat.Wood, L(20, 0));
        yield return Drag(belt, Mat.Metal, L(25, 3), L(40, 3));
        yield return Click(filter, Mat.Stone, L(20, 21), 3);
        yield return Click(filter, Mat.Stone, L(20, 40), 0);
        yield return Click(valve, Mat.Stone, L(12, 73), 3);
        var split = machines.List.Find(m => m.kind == MachineKind.Splitter);
        foreach (var v in valves.List) if (v.filter) valves.SetMask(v, onlySand);
        yield return Pause(0.3f);
        Fill(3, 1, 6, 2, Mat.Gravel);
        for (int k = 1; k < 3; k++) { Fill(10, k * 20 + 1, 8, 1, Mat.Sand); Fill(1, k * 20 + 1, 8, 1, Mat.Gravel); }
        Fill(3, 71, 7, 1, Mat.Gravel);
        yield return Pause(12f);
        Note($"splitter={(split != null ? $"{split.splitter.sent[0]}/{split.splitter.sent[1]}" : "none")}");
        int a = 0, b = 0;
        yield return CountIn(new RectInt(40, 16, 23, 6), (m, f) => m == Mat.Sand, x => a = x);
        yield return CountIn(new RectInt(40, 16, 23, 6), (m, f) => m == Mat.Gravel, x => b = x);
        Note($"across={a}/{b}");
        yield return CountIn(new RectInt(8, 31, 24, 7), (m, f) => m == Mat.Sand, x => a = x);
        yield return CountIn(new RectInt(40, 36, 23, 6), (m, f) => m == Mat.Gravel, x => b = x);
        Note($"hatch={a}/{b}/{(valves.List.Exists(v => v.belt == 1) ? "belt" : "wall")}");
        yield return CountIn(new RectInt(24, 77, 23, 6), (m, f) => m == Mat.Gravel, x => a = x);
        Note($"slope={a} valves={valves.List.Count}");

        // ---- crossings: four ways through, gravel on the line / and sand on the line \\. Slopes that meet in a cube (cross),
        // between two cubes (half), level belts (flat)
        ClearMachines(); sim.Clear();
        string[] rows = { "cross", "half", "flat" };
        const int Row = 62;
        var cross = new Machine[12];
        bool Up(int k) => k % 4 == 0 || k % 4 == 2;
        bool Down(int k) => k % 4 == 0 || k % 4 == 3;
        for (int k = 0; k < 12; k++)
        {
            int x = k % 4 * 60, y = (k / 4 + 1) % 3 * Row, w = k / 4 == 1 ? 25 : 24;
            See(k % 4 * 60 - 40, y - 12, 5f);
            bool up = Up(k), down = Down(k);
            if (k < 8)
            {
                Vector2Int bl = L(x, y), tr = L(x + 24, y + 24), tl = L(x, y + w), br = L(x + w, y);
                yield return Drag(slope, Mat.Metal, up ? bl : tr, up ? tr : bl);
                yield return Drag(slope, Mat.Metal, down ? tl : br, down ? br : tl);
                for (int s = 0; s < 2; s++) { int edge = s == 0 ? x + 1 : x + 23; Tray(edge - (s == 0 ? 15 : 0), y - 7, 16, edge); Tray(edge - (s == 0 ? 15 : 0), y + 17, 16, edge); }
            }
            else
                for (int s = 0; s < 4; s++)       // left low, left high, right low, right high
                {
                    bool right = (s == 0 || s == 3) ? up : down;
                    int x0 = x + (s < 2 ? 0 : 16), h = y + (s & 1) * 4;
                    yield return Drag(belt, Mat.Metal, L(right ? x0 : x0 + 11, h), L(right ? x0 + 11 : x0, h));
                }
            yield return Click(crossing, k % 2 == 0 ? Mat.Wood : Mat.Stone, k < 8 ? L(x + 12, y + 13) : L(x + 13, y + 3), k % 4);
            cross[k] = machines.List.Count > k ? machines.List[k] : null;
        }
        See(-16, -12, 1.6f);
        yield return Pause(0.5f);
        for (int k = 0; k < 12; k++)
        {
            int x = k % 4 * 60, y = (k / 4 + 1) % 3 * Row, w = k / 4 == 1 ? 1 : 0;
            if (k < 8)
            {
                Fill(x + (Up(k) ? 2 : 15), y + (Up(k) ? 11 : 24), 8, 1, Mat.Gravel);
                Fill(x + (Down(k) ? 2 : 15 + w), y + (Down(k) ? 24 + w : 11), 8, 1, Mat.Sand);
            }
            else
            {
                Fill(x + (Up(k) ? 2 : 18), y + (Up(k) ? 1 : 5), 8, 1, Mat.Gravel);
                Fill(x + (Down(k) ? 2 : 18), y + (Down(k) ? 5 : 1), 8, 1, Mat.Sand);
            }
        }
        yield return Pause(15f);
        for (int k = 0; k < 12; k++)
        {
            int x = k % 4 * 60, y = (k / 4 + 1) % 3 * Row;
            if (k >= 8 && cross[k] != null) { a = cross[k].splitter.sent[0]; b = cross[k].splitter.sent[1]; }     // no trays there
            else
            {
                yield return CountIn(new RectInt(x + (Up(k) ? 24 : -14), y + (Up(k) ? 18 : -6), 15, 5), (m, f) => m == Mat.Gravel, n => a = n);
                yield return CountIn(new RectInt(x + (Down(k) ? 24 : -14), y + (Down(k) ? -6 : 18), 15, 5), (m, f) => m == Mat.Sand, n => b = n);
                if (a + b < 16)         // where the rest got to
                {
                    string stray = null;
                    sim.ReadBlock(LogiAt.x + x - 30, LogiAt.y + y - 14, 84, 48, (m, f) =>
                    {
                        stray = "";
                        for (int i = 0; i < m.Length; i++) if (m[i] == Mat.Sand || m[i] == Mat.Gravel) stray += $" {MaterialDB.Names[(int)m[i]]}@{i % 84 - 30},{i / 84 - 14}";
                    });
                    while (stray == null) yield return null;
                    Debug.Log($"logi {rows[k / 4]}{k % 4}: held {cross[k]?.Total}, loose:{stray}");
                }
            }
            string at = cross[k] == null ? "/none" : k % 4 == 0 ? $"@{cross[k].origin.x - LogiAt.x - x},{cross[k].origin.y - LogiAt.y - y}" : "";
            Note($"{rows[k / 4]}{k % 4}={a}/{b}{at}");
        }

        // ---- outlets without belts. A splitter pours out of both, one with a wall at II sends all to I. Crossings with one
        // stream in use: belts at both ends; a belt only at the inlet (what falls must not be caught by the other stream).
        // Storages as they are built: no belt, a belt that runs away, a belt that comes
        ClearMachines(); sim.Clear();
        See(-6, -20, 4f);
        Fill(-10, -16, 220, 1, Mat.Stone);
        for (int k = 0; k < 2; k++)
        {
            yield return Drag(belt, Mat.Metal, L(k * 36, 0), L(k * 36 + 11, 0));
            yield return Click(splitter, Mat.Stone, L(k * 36 + 13, 1));
        }
        Fill(36 + 16, 3, 1, 1, Mat.Stone);
        yield return Drag(slope, Mat.Metal, L(80, 0), L(104, 24));
        yield return Click(crossing, Mat.Stone, L(92, 13), 0);
        yield return Drag(belt, Mat.Metal, L(120, 0), L(131, 0));
        build.PlaceMachine(LogiAt + L(132, 0), MachineKind.Crossing, 2, Mat.Stone);
        Tray(104, 17, 16, 104);
        var pour = machines.List.FindAll(m => m.splitter != null);
        var full = new Machine[3];
        for (int k = 0; k < 3; k++)
        {
            full[k] = build.PlaceMachine(LogiAt + L(150 + k * 60, 50), MachineKind.Storage, false, Mat.Stone);
            full[k].stock[Mat.Gravel] = 30; full[k].stock[Mat.Sand] = 30;
            if (k > 0) LayBelt(LogiAt.x + 150 + k * 60 + 24, LogiAt.y + 62, 12, k == 1 ? 1 : -1);
        }
        yield return Pause(0.5f);
        for (int k = 0; k < 2; k++) Fill(k * 36 + 1, 1, 8, 1, Mat.Gravel);
        Fill(82, 11, 8, 1, Mat.Gravel);
        Fill(121, 1, 8, 1, Mat.Sand);
        yield return Pause(12f);
        string Sent(int k) => k < pour.Count ? $"{pour[k].splitter.sent[0]}/{pour[k].splitter.sent[1]}" : "none";
        yield return CountIn(new RectInt(-10, -15, 36, 14), (m, f) => m == Mat.Gravel, x => a = x);
        Note($"pour={Sent(0)}:{a} walled={Sent(1)}");
        yield return CountIn(new RectInt(104, 18, 15, 5), (m, f) => m == Mat.Gravel, x => a = x);
        yield return CountIn(new RectInt(132, -15, 60, 14), (m, f) => m == Mat.Sand, x => b = x);
        Note($"single={Sent(2)}:{a} fall={Sent(3)}:{b}");
        Note($"stores={full[0].Total}/{(full[1].Total < 60 ? "out" : "stuck")}/{full[2].Total}");

        // ---- undo: paid from a storage
        ClearMachines(); sim.Clear();
        See(-4, -8, 6f);
        var store = build.PlaceMachine(LogiAt + L(0, 0), MachineKind.Storage, false, Mat.Stone);
        build.Free = false;
        foreach (var u in build.Ups.List) u.level = Mathf.Max(u.level, 1);      // clearing the machines locks them again
        store.stock[Mat.Gravel] = 50;
        string Stock() => $"{store.stock[Mat.Gravel]}";
        bool IsBelt(int m, uint f) => (f & BuildCatalog.FlagConveyor) != 0;
        bool IsRight(int m, uint f) => IsBelt(m, f) && (f & BuildCatalog.FlagLeft) == 0;
        var row = new RectInt(36, 9, 40, 12);
        IEnumerator Back(string name, Func<int, uint, bool> what)
        {
            yield return Pause(0.3f);
            string paid = Stock();
            yield return CountIn(row, what, x => a = x);
            build.Undo();
            yield return Pause(0.5f);
            yield return CountIn(row, what, x => b = x);
            Note($"{name}={a}->{b},{paid}->{Stock()}");
        }
        yield return Drag(belt, Mat.Stone, L(40, 10), L(59, 10));
        yield return Back("undoBelt", IsBelt);
        yield return Drag(belt, Mat.Wood, L(40, 10), L(59, 10));
        n = sites.List.Count;
        build.Undo();
        Note($"undoPlan={n}->{sites.List.Count}");
        yield return Drag(belt, Mat.Stone, L(40, 10), L(59, 10));
        yield return Click(splitter, Mat.Stone, L(50, 10));
        yield return Back("undoSplitter", (m, f) => (f & BuildCatalog.FlagBuilt) != 0);
        yield return Drag(belt, Mat.Stone, L(59, 10), L(40, 10));
        yield return Back("undoTurn", IsRight);
        yield return Click(filter, Mat.Stone, L(50, 10));
        yield return Back("undoValve", IsBelt);
        yield return Drag(slope, Mat.Stone, L(44, 4), L(58, 18));
        yield return Back("undoCross", (m, f) => IsRight(m, f) && (f & BuildCatalog.FlagSlope) == 0);
        if (build.Undo()) Note("SECOND UNDO");
        store.stock[Mat.Gravel] = 3;
        yield return Click(splitter, Mat.Stone, L(66, 14));
        yield return Back("undoLast", (m, f) => (f & BuildCatalog.FlagBuilt) != 0);
        yield return Click(splitter, Mat.Stone, L(66, 14));
        store.stock[Mat.Sand] = MachineSystem.StorageCapacity;
        Fill(50, 4, 40, 1, Mat.Dirt);
        build.Undo();
        yield return Pause(0.5f);
        yield return CountIn(new RectInt(50, 0, 40, 30), (m, f) => m == Mat.Gravel, x => a = x);
        Note($"undoFull={a},{Stock()}");

        // ---- troughs begun on troughs, no snapping: from the floor, 1..3 cubes up on the wall, beside the end
        ClearMachines(); sim.Clear();
        build.Free = true; build.Snap = false;
        See(-4, -10, 3.3f);
        for (int k = 0; k < 6; k++)
        {
            int y = k * 12, up = k < 4 ? k : k == 4 ? 0 : 1, side = k >= 4 ? 1 : 0;
            yield return Drag(trough, Mat.Wood, L(20, y), L(32, y));
            yield return Drag(trough, Mat.Stone, L(k == 3 ? 26 : 20 - side, y + up), L(6, y + up));
        }
        for (int k = 0; k < 6; k++)       // level ones from a slope's low end, middle and high end, to both sides
        {
            int x = 50 + (k % 3) * 44, y = k < 3 ? 0 : 36, at = (k % 3) * 8, rise = k < 3 ? 1 : -1;
            yield return Drag(troughDiag, Mat.Wood, L(x + 12, rise > 0 ? y : y + 16), L(x + 28, rise > 0 ? y + 16 : y));
            int h = rise > 0 ? y + at : y + 16 - at;
            yield return Drag(trough, Mat.Stone, L(x + 12 + at, h), L(rise > 0 ? x : x + 40, h));
        }
        yield return Pause(0.3f);
        int holes = 0, extra = 0;
        for (int k = 0; k < 6; k++)
            yield return LookAt(new RectInt(0, k * 12, 40, 8), at =>
            {
                for (int x = 6; x <= 32; x++) if ((at(x, k * 12).f & BuildCatalog.FlagTrough) == 0) holes++;
                for (int y = 1; y < 6; y++) for (int x = 0; x < 40; x++) if ((at(x, k * 12 + y).f & BuildCatalog.FlagTrough) != 0) extra++;
            });
        Note($"troughs={holes}/{extra}");
        holes = 0;
        for (int k = 0; k < 6; k++)
        {
            int x = 50 + (k % 3) * 44, y = k < 3 ? 0 : 36, at0 = (k % 3) * 8, rise = k < 3 ? 1 : -1, h = rise > 0 ? y + at0 : y + 16 - at0;
            yield return LookAt(new RectInt(x, h, 42, 1), at =>
            {
                for (int i = rise > 0 ? 0 : 12 + at0; i <= (rise > 0 ? 12 + at0 : 40); i++) if ((at(x + i, h).f & BuildCatalog.FlagTrough) == 0) holes++;
            });
        }
        Note($"branches={holes}");
        yield return Pause(2f);

        // ---- the hook lets go between two belts, in a closed box (gravel, then water) and in the open
        ClearMachines(); sim.Clear();
        See(-4, -14, 5f);
        yield return Drag(belt, Mat.Stone, L(0, 0), L(60, 0));
        yield return Drag(belt, Mat.Stone, L(0, 4), L(60, 4));
        for (int k = 0; k < 2; k++) { int x = 70 + k * 20; Fill(x, 0, 9, 2, Mat.Stone); Fill(x, 5, 9, 2, Mat.Stone); Fill(x, 2, 2, 3, Mat.Stone); Fill(x + 7, 2, 2, 3, Mat.Stone); }
        yield return Pause(0.3f);
        IEnumerator LetGo(string name, Vector2Int at, int mat, int count, RectInt inside)
        {
            tools.TestRelease(LogiMid(at), mat, count);
            for (int k = 0; k < 12; k++) yield return null;
            float unit = MaterialDB.IsLiquid(mat) ? FluidSim.PartPerCube : 1f;
            if (unit == 1f) yield return CountIn(inside, (m, f) => m == mat, x => a = x);
            else { a = -1; sim.CountLiquid(new RectInt(LogiAt + inside.position, inside.size), x => a = x); while (a < 0) yield return null; }
            Note($"{name}={a / unit:0.#}+{tools.Held / unit:0.#}");
            tools.Held = tools.HeldMat = 0;
        }
        yield return LetGo("tunnel", L(30, 2), Mat.Gravel, 90, new RectInt(-10, 1, 80, 3));
        yield return LetGo("box", L(74, 3), Mat.Gravel, 40, new RectInt(72, 2, 5, 3));
        yield return LetGo("tank", L(94, 3), Mat.Water, Mathf.RoundToInt(40 * FluidSim.PartPerCube), new RectInt(92, 2, 5, 3));
        yield return LetGo("open", L(30, 30), Mat.Sand, 40, new RectInt(20, 10, 20, 36));
        yield return Pause(1f);

        // ---- a full hook that nothing takes: a click on free ground lets go of it; without a click it holds on while the
        // mouse moves, unloads where the mouse stops or over a machine that takes it; out of solid rock too
        ClearMachines(); sim.Clear();
        See(-4, -4, 7f);
        Fill(-40, -2, 160, 2, Mat.Stone);
        var wrong = new List<Machine>();
        for (int k = 0; k < 2; k++) wrong.Add(machines.Add(k == 0 ? MachineKind.Nursery : MachineKind.Sawmill, LogiAt + L(k * 30, 0), 0, Mat.Wood));
        var bin = machines.Add(MachineKind.Storage, LogiAt + L(70, 0), 0, Mat.Wood);
        Fill(-30, 0, 16, 16, Mat.Stone);
        yield return Pause(0.5f);
        tools.Current = PlayerTools.Tool.Grab;
        int cap = tools.HandCapacity;
        IEnumerator Hover(Vector2 at, float seconds) { for (float end = Time.time + seconds; Time.time < end;) { tools.HandleWorld(at, false, false, false, false); yield return null; } }
        var stuck = new List<string>();
        foreach (var spot in new[] { wrong[0].Center, wrong[1].Center, LogiMid(L(-22, 8)) })
        {
            tools.TestRelease(spot, Mat.Gravel, cap);
            yield return Hover(spot, 0.8f);
            int kept = tools.Held;
            tools.TestClick(LogiMid(L(55, 20)));                             // a click with a full hand
            yield return Pause(0.6f);
            int clicked = tools.Held;
            tools.TestRelease(spot, Mat.Gravel, cap);
            yield return Hover(spot, 0.6f);
            for (int k = 0; k < 24; k++) { tools.HandleWorld(LogiMid(L(k % 2 * 8 + 30, 30 + k)), false, false, false, false); yield return null; }
            int way = tools.Held;
            yield return Hover(LogiMid(L(55, 20)), 1f);
            int rest = tools.Held, before = bin.Total;
            tools.TestRelease(spot, Mat.Gravel, cap);
            yield return Hover(spot, 0.6f);
            yield return Hover(bin.Center, 0.2f);
            stuck.Add($"{kept}>{clicked},{way}>{rest},{tools.Held}+{bin.Total - before}");
        }
        yield return CountIn(new RectInt(-40, 0, 160, 50), (m, f) => m == Mat.Gravel, x => a = x);
        Note($"hook={string.Join("/", stuck)} of {cap} sum={a}");
        tools.Current = PlayerTools.Tool.None;
        yield return Pause(1f);

        // ---- a wooden storage holds half of what a stone one does; the stone one is put in its place with the goods inside,
        // back to wood only when they fit
        ClearMachines(); sim.Clear();
        var barn = build.PlaceMachine(LogiAt, MachineKind.Storage, false, Mat.Wood);
        yield return Pause(0.5f);
        barn.stock[Mat.Gravel] = barn.Capacity - 4;
        tools.TestRelease(barn.Center, Mat.Gravel, 10);
        string barnLog = $"{barn.Total}/{barn.Capacity}";
        build.PlaceMachine(barn.origin, MachineKind.Storage, false, Mat.Stone);
        tools.TestRelease(barn.Center, Mat.Gravel, 10);
        barnLog += $" {barn.Total}/{barn.Capacity}";
        build.PlaceMachine(barn.origin, MachineKind.Storage, false, Mat.Wood);
        barnLog += $" {MaterialDB.Ids[barn.mat]}";
        barn.stock[Mat.Gravel] = 600;
        build.PlaceMachine(barn.origin, MachineKind.Storage, false, Mat.Wood);
        Note($"barn=[{barnLog} {MaterialDB.Ids[barn.mat]}]");
        build.PlaceMachine(LogiAt + L(30, 0), MachineKind.Storage, false, Mat.Stone).stock[Mat.Gravel] = 600;
        See(27, 8, 14f);
        build.OpenCategory = 4;
        build.Select(BuildCatalog.Categories[4].items[0]);
        yield return Pause(0.5f);
        ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "logi_barn.png"));
        yield return Pause(0.2f);
        build.Deselect();

        // for the screenshots: the ghost of a crossing over two belts that cross
        ClearMachines(); sim.Clear();
        See(-4, -4, 14f);
        build.Snap = true;
        yield return Drag(slope, Mat.Wood, L(0, 0), L(24, 24));
        yield return Drag(slope, Mat.Wood, L(24, 0), L(0, 24));
        yield return Drag(belt, Mat.Wood, L(30, 10), L(60, 10));
        yield return Click(filter, Mat.Stone, L(38, 10), 0);
        yield return Click(filter, Mat.Stone, L(46, 11), 3);
        yield return Click(splitter, Mat.Wood, L(54, 10));
        yield return Click(crossing, Mat.Stone, L(12, 13), 2);
        Fill(2, 9, 3, 2, Mat.Gravel); Fill(17, 9, 3, 2, Mat.Sand);
        Note("done");
        yield return Pause(5f);
        build.Undo();
        build.Select(crossing);
        build.Rotation = 1;
        build.FreezeHover(LogiMid(L(12, 13)));
    }
}
