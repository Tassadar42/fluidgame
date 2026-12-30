using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// -foresttest (-autotest 150 -fast -showui -hidedebug): the forester (Forester.cs). `one`: trees planted / felled and what a
/// storage got from one with a belt on either side; `row`: the same of five side by side with one belt of saplings on the
/// left and one for the goods on the right, by forester; `stuck`: pieces in the hoppers of one without a belt; `hook`: what
/// the grab hook took from there; `hand`: a tree chopped by hand is gathered; `snap`: a new one goes right against it;
/// `split`: the middle one of a row taken down; `spill`: loose pieces in the world before / after one is taken down, and
/// what was inside; `pace`: how fast a tree grows in a wooden / a glass one, without the upgrade, then with two levels of it. What it has to be is in README.md.
public partial class SandboxApp
{
    bool forestTest;
    string forestLog = "";

    IEnumerator ForestRun()
    {
        const int C = FluidSim.Cube, X = 400, Y = 700, W = MachineSystem.ForesterW, H = MachineSystem.ForesterH, Top = MachineSystem.ForesterTop;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        TreeGrowth.StageSeconds = 4f;
        Vector2Int V(int x, int y) => new Vector2Int(X + x, Y + y);
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((X + x) * C, (Y + y) * C, w * C, h * C), mat, true);
        void Say(string s) => forestLog += s + " ";
        void Look(float x, float y, float zoom) { ppc = zoom; camPos = new Vector2(X + x, Y + y) * C - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }
        IEnumerator Shot(string name)
        {
            yield return null; yield return null;
            ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, name + ".png"));
            yield return null; yield return null;
        }
        // a storage whose upper inlet on that side takes from a belt ending at x, y
        Machine Store(int x, int y, int side)
        {
            var feet = new List<(Vector2Int cube, int side, bool output)>();
            MachineSystem.Feet(MachineKind.Storage, Vector2Int.zero, side < 0 ? 0 : 1, false, feet);
            var f = feet.First(q => !q.output && q.side == side && q.cube.y > 4);
            return machines.Add(MachineKind.Storage, V(x, y) - f.cube, side < 0 ? 0 : 1, Mat.Stone);
        }
        Machine New(int x, int y) => machines.Add(MachineKind.Forester, V(x, y), 0, Mat.Wood);

        Fill(-80, -12, 460, 8, Mat.Stone); Fill(-80, -4, 460, 4, Mat.Dirt);
        // ---- one, belts on both sides
        var one = New(0, 0);
        LayBelt(X - 14, Y, 14, 1, Mat.Copper);
        Fill(-12, 1, 3, 1, Mat.Sapling);
        LayBelt(X - 8, Y + Top, 8, -1, Mat.Copper); LayBelt(X + W, Y + Top, 8, 1, Mat.Copper);
        var oneL = Store(-8, Top, 1); var oneR = Store(W + 7, Top, -1);
        // ---- five in a row: saplings from the left, goods to the right
        var row = new Machine[5];
        for (int i = 0; i < 5; i++) row[i] = New(100 + i * W, 0);
        LayBelt(X + 60, Y, 40, 1, Mat.Copper);
        Fill(62, 1, 30, 1, Mat.Sapling);
        LayBelt(X + 100 + 5 * W, Y + Top, 8, 1, Mat.Steel);
        var rowStore = Store(100 + 5 * W + 7, Top, -1);
        // ---- one that nobody takes anything from
        var stuck = New(270, 0);
        stuck.stock[Mat.Sapling] = 2;
        // ---- and one whose tree is chopped by hand
        var hand = New(310, 0);
        hand.stock[Mat.Sapling] = 1;
        LayBelt(X + 310 + W, Y + Top, 8, 1, Mat.Copper);
        var handStore = Store(310 + W + 7, Top, -1);
        Look(8, 18, 9f);
        yield return Ticks(3f);
        yield return Shot("plant");
        yield return Ticks(8f);
        yield return Shot("grow");
        // by hand: the trunk goes, the leaves stay
        sim.ConvertCubes(TreeGrowth.Shape(Mathf.Max(0, hand.forester.stage), hand.forester.seed).Where(c => c.Value == Mat.Wood)
            .Select(c => (uint)((Y + MachineSystem.ForesterSoil + c.Key.y) * FluidSim.CubesW + X + 310 + 7 + c.Key.x) | (uint)Mat.Logs << 24).ToList());
        Look(140, 18, 5.2f);
        yield return Ticks(12f);
        yield return Shot("row_fell");
        yield return Ticks(14f);
        yield return Shot("row_carry");
        Look(8, 18, 9f);
        yield return Ticks(0.2f);
        yield return Shot("carry");
        Look(278, 18, 9f);
        yield return Ticks(14f);
        machines.Selected = stuck;
        yield return Shot("stuck");
        machines.Selected = null;
        Say($"stuck={stuck.forester.HeapTotal}+{stuck.forester.LoadTotal}");
        // the hook takes from a hopper
        int logs = stuck.forester.heap.Sum(c => c.Count(q => q.mat == Mat.Logs)), litter = stuck.forester.heap.Sum(c => c.Count(q => q.mat == Mat.Litter));
        var spot = new Vector2(X + 270 + 1.5f, Y + Top + 2.5f) * C;
        tools.Select(PlayerTools.Tool.Grab);
        tools.HandleWorld(spot, false, true, true, false);
        Say($"hook={tools.Held}:{logs}/{litter}");
        tools.HandleWorld(new Vector2(X + 262, Y + 30) * C, false, false, false, true);
        tools.Select(PlayerTools.Tool.None);
        Say($"hand={hand.forester.felled}:{handStore.Total}");
        // the ghost of a second one jumps right against it
        build.Select(BuildCatalog.Find(BuildCatalog.Kind.Forester));
        build.FreezeHover(new Vector2(X + 270 + W * 1.5f + 2, Y + 3) * C);
        Look(286, 18, 6f);
        for (int f = 0; f < 20; f++) { build.RefreshHover(); yield return null; }
        yield return Shot("ghost");
        Say($"snap={(build.GhostAt == V(270 + W, 0) ? 1 : 0)}:{build.GhostAt.x - X},{build.GhostAt.y - Y}");
        build.Thaw(); build.Deselect();
        Look(140, 18, 5.2f);
        float until = GameClock.Now + 60f;
        while (GameClock.Now < until && row.Sum(m => m.forester.felled) < 10) yield return Ticks(1f);
        yield return Ticks(30f);
        Say($"one={one.forester.planted}/{one.forester.felled}:{oneL.Total}+{oneR.Total}");
        Say($"row={string.Join("/", row.Select(m => m.forester.felled))}:{rowStore.Total} saplings={row.Sum(m => m.stock[Mat.Sapling] + m.forester.saplings.Count)}");
        // the middle one goes: two rows of two are left
        int before = -1, after = -1;
        void Count(Action<int> done) => sim.ReadBlock(X + 94, Y, 92, 60, (mats, _) => done(rowStore.Total + mats.Count(q => q == Mat.Logs || q == Mat.Litter || q == Mat.Sapling)));     // the belts go on
        Count(n => before = n);
        yield return Ticks(0.3f);
        int inside = row[2].Total;
        machines.Remove(row[2], true);
        yield return Ticks(1.5f);
        Count(n => after = n);
        yield return Ticks(0.3f);
        Say($"split={row[0].forester.first.forester.count}+{row[3].forester.first.forester.count} spill={before}/{after}:{inside}");
        yield return Shot("split");
        // of glass: twice as fast, and the upgrade multiplies that
        var u = ups.Find("growth");
        TreeGrowth.StageSeconds = 60f;
        var pair = new[] { New(-60, 0), machines.Add(MachineKind.Forester, V(-36, 0), 0, Mat.Glass) };
        foreach (var m in pair) m.stock[Mat.Sapling] = 1;
        until = GameClock.Now + 30f;
        while (GameClock.Now < until && pair.Any(m => m.forester.stage < 0)) yield return Ticks(0.2f);
        string pace = "";
        foreach (int level in new[] { 0, 2 })
        {
            u.level = level;
            float from = GameClock.Now;
            var ages = pair.Select(m => m.forester.age).ToArray();
            yield return Ticks(5f);
            pace += (pace == "" ? "" : ",") + string.Join("/", pair.Select((m, i) => $"{(m.forester.age - ages[i]) / (GameClock.Now - from):0.0}"));
        }
        Look(-34, 18, 9f);
        machines.Selected = pair[1];
        yield return Shot("glass");
        machines.Selected = null;
        Say($"pace={pace}");
        Say("growth=" + string.Join("/", Enumerable.Range(0, u.max + 1).Select(l => { u.level = l; return $"{ups.Growth:0.#}"; })) + ":" + string.Join("/", Enumerable.Range(0, u.max).Select(l => { u.level = l; return u.Price; })));
        u.level = 0;
        var o = MachineSystem.PriceOf(MachineKind.Forester, Mat.Wood);
        Say($"price={o.count} {MaterialDB.Names[o.item]} + {o.alsoCount} {MaterialDB.Names[o.also]}");
        Say("done");
    }
}
