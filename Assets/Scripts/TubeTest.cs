using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// -tubetest (-autotest 120 -fast -showui -hidedebug): pneumatic tubes (Tubes.cs, Tubing.cs). How fast each metal carries,
/// laying by clicks between storages, from a belt onto a belt and into the open, what happens without current, with it and with
/// too little, what a piece on the move takes, undo, a mouth taken down, a blueprint. What it has to be is in README.md.
public partial class SandboxApp
{
    bool tubeTest;
    string tubeLog = "";

    IEnumerator TubeRun()
    {
        const int C = FluidSim.Cube, X = 400, Y = 660;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;
        var tube = BuildCatalog.Find(BuildCatalog.Kind.Tube);
        Vector2Int V(int x, int y) => new Vector2Int(X + x, Y + y);
        Vector2 Mid(Vector2Int q) => (q + new Vector2(0.5f, 0.5f)) * C;
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((X + x) * C, (Y + y) * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        void Say(string s) => tubeLog += s + " ";
        void Look(int x, int y, float zoom) { ppc = zoom; camPos = Mid(V(x, y)) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }
        IEnumerator Shot(string name)
        {
            yield return null; yield return null;
            ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, name + ".png"));
            yield return null; yield return null;
        }
        Machine Store(int x, int y, int gravel = 0) { var m = machines.Add(MachineKind.Storage, V(x, y), 0, Mat.Stone); m.stock[Mat.Gravel] = gravel; return m; }
        // the middle of a mouth that is docked to the lower port on one side of a storage
        Vector2Int Beside(Machine m, bool output, int side) { var p = m.ports.Where(q => q.output == output && (q.dir == 3 ? 1 : -1) == side).OrderBy(q => q.cube.y).First(); return p.cube + new Vector2Int(2 * side, 0); }
        IEnumerator Click(params Vector2Int[] at)
        {
            foreach (var q in at)
            {
                for (int f = 0; f < 10; f++) { build.HandleWorld(Mid(q), false, false); yield return null; }
                build.HandleWorld(Mid(q), true, true);
                for (int f = 0; f < 4; f++) { yield return null; build.HandleWorld(Mid(q), false, false); }
            }
        }

        // ---- a tube of every metal, side by side
        int[] mats = { Mat.Copper, Mat.Metal, Mat.Steel, Mat.Aluminium };
        var into = new Machine[mats.Length];
        Fill(-10, -1, 330, 1, Mat.Stone);
        for (int i = 0; i < mats.Length; i++)
        {
            var a = Store(0, i * 14, 1500);
            into[i] = Store(100, i * 14);
            build.PlaceTube(new[] { Beside(a, true, 1), Beside(into[i], false, -1) }, mats[i]);
        }
        Look(60, 35, 3.6f);
        yield return Ticks(12f);
        var was = into.Select(m => m.stock[Mat.Gravel]).ToArray();
        yield return Ticks(20f);
        yield return Shot("speeds");
        Say("speed=" + string.Join("/", into.Select((m, i) => ((m.stock[Mat.Gravel] - was[i]) / 20f).ToString("0.0"))) + " riding=" + string.Join("/", tubes.List.Select(t => t.riding)));

        // ---- by clicks: storage to storage over a wall, a belt's end to another belt's beginning, into the open
        Machine from = Store(140, 0, 80), to = Store(200, 30);
        Fill(172, 0, 5, 40, Mat.Stone);
        Fill(196, 29, 24, 1, Mat.Stone);
        var logi = BuildCatalog.Categories[6].items;
        build.PlaceRun(new Run { a = V(140, 60), dx = 1, len = 24, flow = 1 }, logi[0], Mat.Copper);
        build.PlaceRun(new Run { a = V(200, 80), dx = 1, len = 24, flow = 1 }, logi[0], Mat.Copper);
        Fill(224, 72, 1, 8, Mat.Stone); Fill(224, 72, 14, 1, Mat.Stone); Fill(238, 72, 1, 12, Mat.Stone);
        yield return Ticks(0.6f);
        Look(190, 44, 4.2f);
        build.Select(tube);
        build.Material = Mat.Steel;
        yield return Click(V(152, 6));
        for (int f = 0; f < 10; f++) { build.HandleWorld(Mid(V(203, 36)), false, false); yield return null; }
        build.FreezeHover(Mid(V(203, 36)));
        yield return Shot("plan");
        build.Thaw();
        yield return Click(V(203, 36));
        Say($"store={(build.Routing ? "OPEN" : tubes.List.Count - mats.Length + ":" + tubes.List.Last().points.Count)}");
        yield return Click(V(164, 61), V(180, 90), V(199, 81));
        Say($"belt={(build.Routing ? "OPEN" : tubes.List.Count - mats.Length + ":" + tubes.List.Last().points.Count)}");
        yield return Click(V(250, 60), V(280, 40));
        build.ConfirmRoute();
        yield return null; yield return null;
        Say($"open={(build.Routing ? "OPEN" : tubes.List.Count - mats.Length + ":" + tubes.List.Last().points.Count)}");
        build.Deselect();
        for (int i = 0; i < 20; i++) { Fill(142, 61, 1, 1, Mat.Sand); Fill(248, 60, 1, 1, Mat.Sand); yield return Ticks(0.4f); }
        yield return Shot("clicks");
        yield return Ticks(14f);
        int fell = 0, poured = 0, waiting = 2;
        sim.ReadBlock(X + 225, Y + 73, 13, 11, (m, _) => { waiting--; if (m != null) fell = m.Count(v => v == Mat.Sand); });
        sim.ReadBlock(X + 262, Y, 40, 58, (m, _) => { waiting--; if (m != null) poured = m.Count(v => v == Mat.Sand); });
        while (waiting > 0) yield return null;
        Say($"got={to.stock[Mat.Gravel]}+{fell}+{poured}");

        // ---- current: none, enough, too little
        build.Free = false;
        var left = from.stock[Mat.Gravel];
        from.stock[Mat.Gravel] = 400;
        to.stock[Mat.Gravel] = 0;
        var t0 = to.tube ?? tubes.List[mats.Length];
        yield return Ticks(8f);
        int before = to.stock[Mat.Gravel];
        yield return Ticks(3f);
        Say($"dead={to.stock[Mat.Gravel] - before} told={(Alerts.History.Exists(e => e.kind == Alerts.Kind.Tube && e.Shown) ? 1 : 0)}");
        yield return Shot("dead");
        var cell = machines.Add(MachineKind.Accumulator, V(180, 0), 0, Mat.Metal);
        cell.charge = PowerSystem.RoomOf(Mat.Metal);
        yield return null;
        var on = t0.Nearest(Mid(V(182, 30))).cube;
        Say($"wire={(power.AddWire(PowerSystem.ClampOf(cell).Value, Tube.Mid(on)) != null ? 1 : 0)}");
        yield return Ticks(10f);
        before = to.stock[Mat.Gravel];
        float charge = cell.charge, pieces = 0f;
        for (int i = 0; i < 20; i++) { yield return Ticks(0.5f); pieces += t0.riding / 20f; }
        Say($"live={(to.stock[Mat.Gravel] - before) / 10f:0.0} each={(charge - cell.charge) / 10f / Mathf.Max(1f, pieces):0.00}W of {pieces:0}");
        build.Select(BuildCatalog.Find(BuildCatalog.Kind.Wire));
        yield return Shot("wired");
        build.Deselect();
        machines.Selected = t0.from;
        yield return Shot("panel");
        machines.Selected = null;
        cell.charge = 0f;
        yield return Ticks(3f);
        before = to.stock[Mat.Gravel];
        yield return Ticks(3f);
        Say($"empty={to.stock[Mat.Gravel] - before}");

        // ---- paid, taken back, taken down
        var purse = Store(140, 100);
        purse.stock[Mat.CopperIngot] = 200;
        ups.Find("prints").level = 3; ups.Find("dynamo").level = 1;
        int Paid() => machines.InStorages(Mat.CopperIngot);
        int count = tubes.List.Count, mouths = machines.List.Count(m => TubeSystem.IsMouth(m.kind));
        build.Material = Mat.Copper;
        var way = new[] { V(170, 104), V(170, 120), V(210, 120), V(210, 104) };
        build.AsPlayer(() => build.PlaceTube(way, Mat.Copper));
        yield return Ticks(1f);
        Say($"paid={200 - Paid()}:{tubes.List.Count - count}");
        build.Undo();
        yield return Ticks(1f);
        Say($"undo={200 - Paid()}:{tubes.List.Count - count}:{machines.List.Count(m => TubeSystem.IsMouth(m.kind)) - mouths}");
        build.AsPlayer(() => build.PlaceTube(way, Mat.Copper));
        yield return Ticks(1f);
        build.AsPlayer(() => build.Capture(new RectInt(V(160, 98), new Vector2Int(60, 30))));
        yield return Ticks(1f);
        machines.Remove(tubes.List.Last().to);
        yield return Ticks(1.5f);
        Say($"down={200 - Paid()}:{tubes.List.Count - count}:{machines.List.Count(m => TubeSystem.IsMouth(m.kind)) - mouths}");
        Say($"print={build.Prints.Count}");
        if (build.Prints.Count > 0)
        {
            var b = build.Prints[build.Prints.Count - 1];
            var at = V(170, 130);
            build.PickPrint(b);
            build.FreezeHover(Mid(at + b.size / 2));
            for (int f = 0; f < 20; f++) { build.RefreshPrintHover(); yield return null; }
            build.AsPlayer(() => build.PlacePrint(b, build.StampAt));
            build.Deselect();
            build.Thaw();
            yield return Ticks(1.5f);
            Say($"stamp={200 - Paid()}:{tubes.List.Count - count}");
        }
        tubeLog += "done";
        yield return Ticks(1.2f);
        quitFrames = 3;
    }
}
