using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

/// Autotest of the dosers (-dosetest): what passes a doser of 4, 0.5, 1.5 cubes a second and one left as it was put, on a level belt and
/// on a slope; four of iron ore and one of coal on their way into one belt; a signal, another belt under it, no belt any more.
/// What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool doseTest;
    string doseLog = "";

    IEnumerator DoserRun()
    {
        const int C = FluidSim.Cube, Rows = 6, Step = 28;
        const float Run = 20f, Warm = 10f;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int cx, int cy, int w, int h, int mat) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        void Look(float cx, float cy, float zoom) { ppc = zoom; camPos = new Vector2(cx * C, cy * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }
        void Shoot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"dose_{name}.png"));
        string F(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);
        Fill(x - 90, y - 6, 220, 6, Mat.Stone);
        // a shaft of ore over the first cube of a belt: the belt takes as much as it can carry
        void Shaft(int cx, int cy) { Fill(cx - 1, cy, 1, 10, Mat.Stone); Fill(cx + 1, cy + 2, 1, 8, Mat.Stone); }
        void Pour(int cx, int cy, int mat) => Fill(cx, cy + 9, 1, 1, mat);
        yield return null;

        // rows of a belt with a doser each that end over a bin; the last two are sloped and of aluminium
        float[] rates = { 4f, 0.5f, 1.5f, 0f, 0f, 1f };
        var rows = new DoserSystem.Doser[Rows];
        int Y(int k) => y + 24 + k * Step;
        for (int k = 0; k < Rows; k++)
        {
            int mat = k == 4 ? Mat.Aluminium : k == 0 ? Mat.Steel : k == 2 ? Mat.Copper : Mat.Wood;
            LayBelt(x - 20, Y(k), 40, 1, mat);
            Shaft(x - 20, Y(k));
            if (k == 5)
            {
                Fill(x - 4, Y(k), 24, 1, 0);
                yield return Ticks(0.2f);
                build.PlaceRun(new Run { a = new Vector2Int(x - 4, Y(k)), dx = 1, slope = 1, len = 8, flow = 1 }, BuildCatalog.Categories[6].items[1], mat);
                LayBelt(x + 4, Y(k) + 7, 16, 1, mat);
            }
            Fill(x, Y(k) - 22, 44, 1, Mat.Stone); Fill(x, Y(k) - 22, 1, 20, Mat.Stone); Fill(x + 43, Y(k) - 22, 1, 20, Mat.Stone);        // deep and wide: a heap must not reach the belt
        }
        Look(x + 10, y + 90, 3.2f);
        yield return Ticks(1f);
        for (int k = 0; k < Rows; k++)
        {
            int at = k;
            var spot = new Vector2Int(k == 5 ? x : x - 4, Y(k) + (k == 5 ? 4 : 0));
            build.PlaceDoser(spot, rates[k], true, d => rows[at] = d);
        }
        rows[3].rate = DoserSystem.Full(sim.MatTable, Mat.Wood); rows[4].rate = DoserSystem.Full(sim.MatTable, Mat.Aluminium);
        yield return Ticks(1f);
        int[] before = new int[Rows], passed = new int[Rows];
        IEnumerator Count(int[] into) { for (int k = 0; k < Rows; k++) { int at = k; yield return CountIn(new RectInt(x + 1 - LogiAt.x, Y(k) - 21 - LogiAt.y, 42, 20), (c, f) => c == Mat.CopperOre, n => into[at] = n); } }
        float began = 0f;
        for (int i = 0; i < (Warm + Run) * 10f; i++)       // more than a belt can carry
        {
            for (int k = 0; k < Rows; k++) Pour(x - 20, Y(k), Mat.CopperOre);
            yield return Ticks(0.1f);
            if (i == (int)(Warm * 10f)) { began = GameClock.Now; yield return Count(before); }
            if (i == (int)((Warm + Run * 0.5f) * 10f)) Shoot("rows");
        }
        float took = GameClock.Now - began;
        yield return Count(passed);
        for (int k = 0; k < Rows; k++) doseLog += $"{(k > 0 ? " " : "")}r{DoserSystem.Num(rows[k].rate)}={F((passed[k] - before[k]) / took)}/{F(rows[k].flow)}";
        dosers.Selected = rows[2];
        Look(x + 4, Y(2) + 6, 12f);
        yield return Ticks(0.3f);
        Shoot("panel");
        yield return Ticks(0.2f);
        dosers.Selected = null;

        // a signal shuts it; another belt under it changes nothing; without a belt it goes
        rows[0].off = false; dosers.Switch(rows[0], false);
        yield return Ticks(2f);
        int one = 0, two = 0;
        var bin = new RectInt(x + 1 - LogiAt.x, Y(0) - 21 - LogiAt.y, 42, 20);
        yield return CountIn(bin, (c, f) => c == Mat.CopperOre, n => one = n);
        for (int i = 0; i < 60; i++) { Pour(x - 20, Y(0), Mat.CopperOre); yield return Ticks(0.1f); }
        yield return CountIn(bin, (c, f) => c == Mat.CopperOre, n => two = n);
        doseLog += $" shut={two - one}";
        dosers.Switch(rows[0], true);
        LayBelt(x - 20, Y(0), 40, 1, Mat.Aluminium);
        yield return Ticks(4f);
        doseLog += $" rebelted={(dosers.List.Contains(rows[0]) ? MaterialDB.Names[rows[0].belt] : "gone")}";
        Fill(x - 20, Y(1), 40, 1, 0);
        yield return Ticks(5f);
        doseLog += $" noBelt={(dosers.List.Contains(rows[1]) ? "stays" : "gone")}";

        // steel: iron ore through 4, coal through 1, both onto one belt
        dosers.Clear();
        Fill(x - 90, y, 220, 200, 0);
        LayBelt(x - 30, y + 32, 24, 1, Mat.Steel); LayBelt(x - 30, y + 44, 27, 1, Mat.Copper); LayBelt(x - 7, y + 26, 27, 1, Mat.Aluminium);
        Shaft(x - 30, y + 32); Shaft(x - 30, y + 44);
        Fill(x, y, 1, 22, Mat.Stone); Fill(x + 50, y, 1, 22, Mat.Stone);
        yield return Ticks(1f);
        build.PlaceDoser(new Vector2Int(x - 12, y + 32), 4f, true); build.PlaceDoser(new Vector2Int(x - 12, y + 44), 1f, true);
        Look(x, y + 28, 8f);
        for (int i = 0; i < 400; i++)
        {
            Pour(x - 30, y + 32, Mat.IronOre); Pour(x - 30, y + 44, Mat.CoalLump);
            yield return Ticks(0.1f);
            if (i == 250) Shoot("steel");
        }
        int iron = 0, coal = 0;
        var pile = new RectInt(x + 1 - LogiAt.x, y - LogiAt.y, 49, 24);
        yield return CountIn(pile, (c, f) => c == Mat.IronOre, n => iron = n);
        yield return CountIn(pile, (c, f) => c == Mat.CoalLump, n => coal = n);
        doseLog += $" mix={iron}:{coal}={F(iron / Mathf.Max(1f, coal))} done";
        yield return Ticks(1.2f);
        quitFrames = 3;
    }
}
