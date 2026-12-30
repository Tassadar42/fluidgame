using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// -pointtest (-autotest 120 -fast -showui -hidedebug): everything that is laid by clicks ends the same way (Piping.cs, Wiring.cs), a
/// belt of another material takes the place of one that stands (BeltSwap.cs), the size of the deconstruction tool.
/// What it has to be is in README.md.
public partial class SandboxApp
{
    bool pointTest;
    string pointLog = "";

    IEnumerator PointRun()
    {
        const int C = FluidSim.Cube, X = 400, Y = 660;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;
        Vector2Int V(int x, int y) => new Vector2Int(X + x, Y + y);
        Vector2 Mid(Vector2Int q) => (q + new Vector2(0.5f, 0.5f)) * C;
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((X + x) * C, (Y + y) * C, w * C, h * C), mat, false);
        void Say(string s) => pointLog += s + " ";
        void Look(int x, int y, float zoom) { ppc = zoom; camPos = Mid(V(x, y)) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }
        IEnumerator Shot(string name, Vector2Int? hover = null)
        {
            if (hover is Vector2Int h) { for (int f = 0; f < 12; f++) { build.HandleWorld(Mid(h), false, false); yield return null; } build.FreezeHover(Mid(h)); }
            yield return null; yield return null;
            ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, name + ".png"));
            yield return null; yield return null;
            build.Thaw();
        }
        IEnumerator ClickAt(Vector2 w)
        {
            for (int f = 0; f < 10; f++) { build.HandleWorld(w, false, false); yield return null; }
            build.HandleWorld(w, true, true);
            for (int f = 0; f < 4; f++) { yield return null; build.HandleWorld(w, false, false); }
        }
        string Open() => build.Routing ? "open" : "shut";
        IEnumerator Count(int x, int y, int w, int h, Action<uint[]> done)
        {
            bool got = false;
            sim.ReadBlock(X + x, Y + y, w, h, (m, _) => { got = true; done(m); });
            while (!got) yield return null;
        }

        // ---- pipes: three points and the right button, onto a pipe that is there, the last point taken back
        Fill(-20, -2, 260, 1, Mat.Stone);
        Look(30, 20, 7f);
        build.Select(BuildCatalog.Find(BuildCatalog.Kind.Pipe));
        build.Material = Mat.Copper;
        foreach (var q in new[] { V(0, 0), V(0, 20), V(20, 20), V(30, 30) }) yield return ClickAt((Vector2)q * C);
        Say($"pipe={build.RoutePoints}:{Open()}:{pipes.Pipes.Count}");
        yield return Shot("pipe", V(44, 30));
        build.Undo();
        Say($"back={build.RoutePoints}");
        build.ConfirmRoute();
        yield return Ticks(0.3f);
        Say($"built={Open()}:{pipes.Pipes.Count}");
        foreach (var q in new[] { V(50, 6), V(30, 6), V(0, 6) }) yield return ClickAt((Vector2)q * C);
        yield return Ticks(0.3f);
        Say($"onto={Open()}:{pipes.Pipes.Count}");           // the old one is cut where it is met: 2 + 1 + 1

        // ---- wires: on from pole to pole, the end at a machine, else the right button
        build.PlacePole(V(80, 0)); build.PlacePole(V(100, 0)); build.PlacePole(V(120, 0));
        var cell = machines.Add(MachineKind.Accumulator, V(136, -1), 0, Mat.Metal);
        var cell2 = machines.Add(MachineKind.Accumulator, V(66, -1), 0, Mat.Metal);
        yield return Ticks(0.3f);
        Look(100, 10, 7f);
        build.Select(BuildCatalog.Find(BuildCatalog.Kind.Wire));
        build.Material = Mat.Copper;
        yield return ClickAt(cell2.Center);
        yield return ClickAt(PowerSystem.PoleClamp(V(80, 0)));
        yield return ClickAt(PowerSystem.PoleClamp(V(100, 0)));
        yield return Ticks(0.2f);
        Say($"wire={Open()}:{power.Wires.Count}");
        yield return Shot("wire", V(118, 12));
        build.ConfirmRoute();
        Say($"let={Open()}:{power.Wires.Count}");
        yield return ClickAt(PowerSystem.PoleClamp(V(100, 0)));
        yield return ClickAt(PowerSystem.PoleClamp(V(120, 0)));
        yield return ClickAt(cell.Center);
        yield return Ticks(0.2f);
        Say($"at={Open()}:{power.Wires.Count}");
        yield return ClickAt(PowerSystem.PoleClamp(V(80, 0)));
        yield return ClickAt(PowerSystem.PoleClamp(V(120, 0)));
        yield return Ticks(0.2f);
        build.Undo();
        yield return Ticks(0.2f);
        Say($"undo={Open()}:{power.Wires.Count}");
        build.Deselect();

        // ---- a belt: level, zigzag up, level, into a storage; behind the storage another one
        var logi = BuildCatalog.Categories[6].items;
        var to = machines.Add(MachineKind.Storage, V(60, 88), 0, Mat.Stone);
        var inlet = to.ports.Where(p => !p.output && p.dir == 1).OrderBy(p => p.cube.y).First().cube;
        Look(36, 74, 7f);
        build.Select(logi[0]);
        build.Material = Mat.Copper;
        yield return ClickAt(Mid(V(0, 50)));
        yield return ClickAt(Mid(V(30, 50)));
        yield return ClickAt(Mid(V(36, 78)));
        for (int f = 0; f < 14; f++) { build.HandleWorld(Mid(inlet), false, false); yield return null; }
        int cubes = build.RouteNumbers.cubes;
        yield return ClickAt(Mid(inlet));
        yield return Ticks(0.6f);
        int Of(uint[] m, int mat) => m.Count(v => v == mat);
        int copper = 0, steel = 0, alu = 0;
        yield return Count(-4, 44, 64, 60, m => copper = Of(m, Mat.Copper));
        build.Material = Mat.Steel;
        for (int f = 0; f < 30; f++) { build.HandleWorld(Mid(V(12, 50)), false, false); yield return null; }
        Say($"belt={Open()}:{cubes}:{copper} whole={build.SwapCount}");
        yield return Shot("swap_hover", V(12, 50));
        yield return ClickAt(Mid(V(12, 50)));
        yield return Shot("swap_part", V(24, 50));
        Say($"clicked={(build.Swapping ? 1 : 0)}");
        build.ConfirmRoute();
        yield return Ticks(0.6f);
        yield return Count(-4, 44, 64, 60, m => { copper = Of(m, Mat.Copper); steel = Of(m, Mat.Steel); });
        Say($"swapped={copper}/{steel}");
        for (int i = 0; i < 12; i++) { Fill(2, 51, 1, 1, Mat.Gravel); yield return Ticks(0.4f); }
        build.Material = Mat.Aluminium;
        yield return ClickAt(Mid(V(5, 50)));
        yield return ClickAt(Mid(V(14, 50)));
        yield return Shot("swap_section", V(14, 50));
        yield return ClickAt(Mid(V(14, 50)));
        yield return Ticks(0.6f);
        yield return Count(-4, 44, 64, 60, m => { steel = Of(m, Mat.Steel); alu = Of(m, Mat.Aluminium); });
        Say($"part={steel}/{alu}");
        build.Undo();
        yield return Ticks(0.6f);
        yield return Count(-4, 44, 64, 60, m => { steel = Of(m, Mat.Steel); alu = Of(m, Mat.Aluminium); });
        Say($"undone={steel}/{alu}");
        build.Deselect();
        for (float till = GameClock.Now + 30f; GameClock.Now < till && to.stock[Mat.Gravel] < 12;) yield return null;
        Say($"rode={to.stock[Mat.Gravel]}");

        // ---- the size of the deconstruction tool
        sim.BuildShape(X + 150, Y + 40, 8, ulong.MaxValue, Mat.Stone, BuildCatalog.FlagBuilt, 0f);
        sim.BuildShape(X + 158, Y + 40, 8, ulong.MaxValue, Mat.Stone, BuildCatalog.FlagBuilt, 0f);
        yield return Ticks(0.2f);
        Look(158, 44, 12f);
        tools.Select(PlayerTools.Tool.Deconstruct);
        int left = 128;
        foreach (var (size, at) in new[] { (2, V(152, 42)), (1, V(156, 41)), (4, V(161, 45)) })
        {
            while (tools.DeconSide != size) tools.Resize(size > tools.DeconSide ? 1f : -1f);
            tools.TestClick(((Vector2)at + (size % 2 == 0 ? Vector2.zero : Vector2.one * 0.5f)) * C);
            yield return Ticks(0.3f);
            int now = 0;
            yield return Count(150, 40, 16, 8, m => now = Of(m, Mat.Stone));
            Say($"cut{size}={left - now}");
            left = now;
        }
        for (int i = 0; i < 9; i++) tools.Resize(1f);
        Say($"most={tools.DeconSide}");
        tools.SetMouse(Mid(V(154, 44)), false);
        yield return Shot("decon");
        for (int i = 0; i < 9; i++) tools.Resize(-1f);
        Say($"least={tools.DeconSide}");
        tools.TestPress(Mid(V(150, 47)), true, true, false);
        tools.TestPress(Mid(V(165, 47)), false, true, false);
        tools.TestPress(Mid(V(165, 47)), false, false, true);
        yield return Ticks(0.3f);
        yield return Count(150, 40, 16, 8, m => { int now = Of(m, Mat.Stone); Say($"swept={left - now}"); });
        tools.Select(PlayerTools.Tool.None);

        // ---- a copy: everything with its settings, nothing inside
        foreach (var u in ups.List) if (u.id == "prints") u.level = 0;
        build.StartCopy();
        Say($"copy0={(build.PrintMode ? 1 : 0)}");
        foreach (var u in ups.List) if (u.id == "prints") u.level = 1;
        Fill(200, 40, 60, 1, Mat.Stone);
        var box = machines.Add(MachineKind.Storage, V(204, 41), 0, Mat.Stone);
        foreach (var q in box.ports) if (!q.output) q.mask = 1ul << Mat.Gravel;
        box.stock[Mat.Gravel] = 50;
        var full = machines.Add(MachineKind.Accumulator, V(232, 41), 0, Mat.Copper);
        full.charge = 5000f;
        var line = new Run { a = V(204, 60), dx = 1, slope = 0, len = 40, flow = 1 };
        build.PlaceRun(line, logi[0], Mat.Metal);
        yield return Ticks(0.4f);
        build.PlaceDoser(V(214, 60), 1.5f, true);
        var filter = build.PlaceValve(V(248, 60), logi[3], 0, Mat.Copper, null, -1, 1ul << Mat.Sand);
        var sense = new SignalSystem.Setup { at = 321f };
        build.PlaceDevice(V(230, 66), DeviceKind.Heat, sense);
        yield return Ticks(0.5f);
        build.PlaceLink(V(230, 66), dosers.List[0].Center, -1, false);
        yield return Ticks(0.3f);
        Look(230, 80, 5f);
        int prints = build.Prints.Count;
        build.StartCopy();
        build.HandlePrint(Mid(V(199, 72)), true, true);
        build.HandlePrint(Mid(V(258, 41)), false, true);
        yield return Shot("copy_frame");
        build.HandlePrint(Mid(V(258, 41)), false, false);
        for (int f = 0; f < 20; f++) yield return null;
        for (int f = 0; f < 20; f++) { build.HandlePrint(Mid(V(228, 110)), false, false); yield return null; }
        yield return Shot("copy_ghost");
        for (int n = 0; n < 2; n++)
        {
            for (int f = 0; f < 20; f++) { build.HandlePrint(Mid(V(228, 100 + 50 * n)), false, false); yield return null; }
            build.HandlePrint(Mid(V(228, 100 + 50 * n)), true, true);
            yield return Ticks(1f);
        }
        build.EndPrint();
        Look(230, 105, 3.6f);
        yield return Shot("copy_done");
        string Of3<T>(IEnumerable<T> all, Func<T, string> say) => string.Join("/", all.Select(say));
        Say($"copied={build.Prints.Count - prints} stores={Of3(machines.List.Where(m => m.kind == MachineKind.Storage && m.origin.y > Y + 60), m => $"{(m.ports.Exists(q => !q.output && q.mask == 1ul << Mat.Gravel) ? 1 : 0)}:{m.Total}")}"
            + $" cells={Of3(machines.List.Where(m => m.kind == MachineKind.Accumulator && m.origin.y > Y + 60), m => $"{m.charge:0}")} rates={Of3(dosers.List, d => $"{d.rate:0.0}")}"
            + $" filters={valves.List.Count(v => v.mask == 1ul << Mat.Sand)} heat={Of3(signals.List, d => $"{d.set.at:0}")} links={signals.Links.Count}");
        pointLog += "done";
        yield return Ticks(1.2f);
        quitFrames = 3;
    }
}
