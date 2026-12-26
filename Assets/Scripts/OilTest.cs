using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// Autotest of oil (-oiltest): a well gives oil with water, a tank lets them settle, the column stands cold until a wood fire
/// warms it, then lives on its own fuel oil for five minutes; shares of the fractions to the particle, a full outlet, too
/// much heat.
public partial class SandboxApp
{
    bool oilTest, firebox = true, burnerOnly;
    int startFuel = Mat.Logs;       // not blocks of wood: a wall holds only the heat of the few logs it was built of
    string oilLog = "";
    bool columnTest;
    string columnLog = "";

    /// The whole chain; cx: the column's left side. Returns the column and its burner.
    (Machine column, Machine burner) Refinery(int cx, int y, bool whole = true)
    {
        const int C = FluidSim.Cube;
        void Fill(int x, int cy, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt(x * C, cy * C, w * C, h * C), mat, natural);
        void Tank(int x, int cy, int w, int h) { Fill(x, cy, w, 1, Mat.Stone); Fill(x, cy, 1, h, Mat.Stone); Fill(x + w - 1, cy, 1, h, Mat.Stone); }
        void Lay(int mat, params (int x, int y)[] at)
        {
            for (int k = 1; k < at.Length; k++) build.PlacePipe(new Vector2Int(cx + at[k - 1].x, y + at[k - 1].y), new Vector2Int(cx + at[k].x, y + at[k].y), mat);
        }
        if (whole)
        {
        // oil in the ground and a well over it
        var cubes = new List<int>();
        for (int cy = y - 24; cy < y - 14; cy++) for (int x = cx - 60; x < cx - 14; x++) cubes.Add(cy * FluidSim.CubesW + x);
        Fill(cx - 60, y - 24, 46, 10, Mat.OilRock, true);
        deposits.List.Add(new Deposits.Deposit { rock = new WorldGen.Deposit { mat = Mat.OilRock, liquid = Mat.Oil, perCube = 20f, cubes = cubes.ToArray(), depth = 14, at = new Vector2Int(cx - 37, y - 19) }, left = cubes.Count * 20 });
        var well = machines.Add(MachineKind.Well, new Vector2Int(cx - 42, y), 0, Mat.Steel);
        Lay(Mat.Copper, (-36, 2), (-36, 21), (-18, 21), (-18, 18));      // its end hangs in the tank: full, it stands
        // here water goes down
        Tank(cx - 24, y + 6, 18, 14);
        Lay(Mat.Copper, (-8, 16), (-1, 9), (0, 9));
        pipes.Filters[new Vector2Int(cx - 8, y + 16)] = 1ul << Mat.Oil;
        Lay(Mat.Copper, (-21, 8), (-21, 3), (-28, 3));
        pipes.Filters[new Vector2Int(cx - 21, y + 8)] = 1ul << Mat.Water;
        }
        var column = machines.Add(MachineKind.Column, new Vector2Int(cx, y + 4), 0, Mat.Steel);
        var burner = machines.Add(MachineKind.Burner, new Vector2Int(cx + 2, y), 1, Mat.Metal);
        // a firebox: the column stands on its walls
        if (firebox) { Fill(cx - 1, y, 1, 4, Mat.Stone); Fill(cx + 8, y, 1, 4, Mat.Stone); }
        // fuel oil: to the burner first, what is too much into a tank
        Lay(Mat.Copper, (8, 8), (12, 8), (12, 1), (6, 1));
        Lay(Mat.Copper, (12, 8), (24, 8));
        Tank(cx + 18, y, 14, 7);
        Lay(Mat.Copper, (8, 16), (40, 16));
        Tank(cx + 34, y, 14, 15);
        Lay(Mat.Copper, (8, 24), (56, 24));
        Tank(cx + 50, y, 14, 15);
        Lay(Mat.Copper, (8, 32), (14, 32), (14, 37));
        return (column, burner);
    }

    /// For the film: the column is hot and gets its oil out of nowhere.
    System.Action<float> Refined(int cx) => t =>
    {
        var m = machines.List.Find(q => q.column != null);
        var b = machines.List.Find(q => q.burner != null);
        if (m == null || b == null) return;
        for (int k = 0; k < 3; k++) m.column.at[k] = Mathf.Max(m.column.at[k], 430f);
        if (t < -8f) sim.Heat(new Vector2(cx + 4, GroundY + 5) * FluidSim.Cube, 8f, 60f);
        m.fluids[0].tank.Put(Mat.Oil, Mathf.Max(0, 50 - m.fluids[0].tank.Total), 20f);
        if (b.fluids[0].tank.Total < 10) b.fluids[0].tank.Put(Mat.Mazut, 10, 60f);
    };

    /// Columns side by side (-columntest), each over a fire of its own fuel lit with the torch: what warms one up and what does not.
    IEnumerator ColumnRun()
    {
        const int C = FluidSim.Cube, Step = 26;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int y = GroundY;
        void Fill(int x, int cy, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt(x * C, cy * C, w * C, h * C), mat, natural || MaterialDB.IsPowder(mat));
        // rows of fuel; box: the column stands on walls, as over a burner
        var fires = new (string name, int mat, int rows, bool box)[] { ("torch", 0, 0, true), ("wood", Mat.Wood, 1, true), ("logs", Mat.Logs, 1, true), ("logs2", Mat.Logs, 2, true),
            ("planks", Mat.Planks, 1, true), ("coal", Mat.CoalLump, 1, true), ("open", Mat.Logs, 1, false) };
        int n = fires.Length, x0 = EngineX(0) + ScenePresets.SceneW / C / 2 - n * Step / 2;
        Fill(x0 - 30, y - 20, n * Step + 60, 20, Mat.Stone, true);
        var towers = new Machine[n];
        var warm = new float[n]; var peak = new float[n]; var held = new float[n];
        for (int i = 0; i < n; i++)
        {
            int x = x0 + i * Step;
            towers[i] = machines.Add(MachineKind.Column, new Vector2Int(x, y + 4), 0, Mat.Steel);
            Fill(x, y, 8, 2, Mat.Stone);                                                    // as high as a burner
            if (fires[i].box) { Fill(x - 1, y, 1, 4, Mat.Stone); Fill(x + 8, y, 1, 4, Mat.Stone); }
            if (fires[i].rows > 0) Fill(x, y + 2, 8, fires[i].rows, fires[i].mat);
        }
        ppc = 8f; camPos = new Vector2((x0 + n * Step / 2) * C, (y + 14) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
        yield return Ticks(1f);
        float t0 = GameClock.Now;
        for (int t = 0; t < 240; t++)
        {
            // only the fuel: a torch as wide as the player's warms the bottom of the column by itself
            for (int i = 0; i < n; i++) sim.Ignite(new Vector2(x0 + i * Step + 0.5f + t % 8, y + 2.5f) * C, 0.8f, fires[i].mat == Mat.CoalLump ? 560f : FluidSim.IgniteCap, 20000f);     // coal: the torch of level 3
            yield return null;
        }
        bool shot = false;
        while (GameClock.Now - t0 < 150f)
        {
            for (int i = 0; i < n; i++)
            {
                float at = towers[i].column.temp;
                peak[i] = Mathf.Max(peak[i], at);
                if (warm[i] == 0f && at >= MachineSystem.ColumnWarm) warm[i] = GameClock.Now - t0;
                if (at >= MachineSystem.ColumnWarm) held[i] += 0.5f;
            }
            if (!shot && GameClock.Now - t0 > 12f) { shot = true; ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "column_fires.png")); }
            yield return Ticks(0.5f);
        }
        columnLog = string.Join(" ", Enumerable.Range(0, n).Select(i => $"{fires[i].name}:{(warm[i] > 0f ? $"{warm[i]:0}s+{held[i]:0}" : "no")}/{peak[i]:0}")) + " done";
        yield return Ticks(1.2f);
        quitFrames = 3;
    }

    IEnumerator OilRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        deposits.Clear();
        ups.OpenAll();
        int cx = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int x, int cy, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt(x * C, cy * C, w * C, h * C), mat, natural);
        Fill(cx - 120, y - 40, 240, 40, Mat.Stone, true);
        ppc = 6f; camPos = new Vector2((cx + 6) * C, (y + 14) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
        yield return null;
        machines.WellHaste = 4f;
        var (tower, fire) = Refinery(cx, y);
        var c = tower.column;
        void Shot(string name) => ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, name));
        // liquids only, the walls stay
        void Drain(int x, int cy, int w, int h) => intakes.Ask(new RectInt(cx + x, y + cy, w, h), PipeSystem.AllLiquids, 100000, 1e9f, (mat, n, temp) => { }, () => { });
        void Drop() => Drain(-60, 0, 35, 8);         // the water that was let out
        void Empty() { Drain(18, 0, 14, 8); Drain(34, 0, 14, 16); Drain(50, 0, 14, 16); }
        var drop = StartCoroutine(Every(0.25f, Drop));

        if (burnerOnly)
        {
            pipes.Clear();
            fire.burner.limit = MachineSystem.LimitNone;
            for (int k = 0; k < 160; k++)
            {
                if (k == 40) fire.burner.on = false;
                fire.fluids[0].tank.Put(Mat.Mazut, 30 - fire.fluids[0].tank.Total, 20f);
                string col = "";
                for (int d = -1; d < 7; d++) { int dd = d; sim.ReadCellTemp((cx + 4) * C, (y + d) * C, q => col += $"{dd}:{q:0} "); }
                yield return Ticks(1f);
                Debug.Log($"oil burner {k} T={c.temp:0} level={fire.burner.level:0.00} fuel={fire.burner.used:0.0} {col}");
                if (k == 20) Shot("burner.png");
                if (k % 20 == 0) sim.ReadBlock(cx - 2, y - 2, 12, 8, (mats, flags) => { for (int r = 7; r >= 0; r--) { string row = "oil map "; for (int q = 0; q < 12; q++) row += $"{mats[r * 12 + q]}{((flags[r * 12 + q] & 16) != 0 ? "*" : "")} "; Debug.Log(row); } });
            }
            oilLog = "done";
            yield break;
        }

        // 1. cold, with oil at hand: nothing
        for (int k = 0; k < 90 && tower.fluids[0].tank.Total < 50; k++) yield return Ticks(1f);
        yield return Ticks(5f);
        oilLog = $"cold={c.made} oil={tower.fluids[0].tank.Total} water={tower.fluids[0].tank.Of(Mat.Water)}";
        Shot("oil_cold.png");
        yield return Ticks(0.2f);

        // 2. a layer of firewood on the burner, as wide as the column
        Fill(cx, y + 2, 8, 1, startFuel, MaterialDB.IsPowder(startFuel));
        float t0 = GameClock.Now, top = 0f;
        for (int t = 0; t < 240; t++) { sim.Ignite(new Vector2(cx + 1 + 3 * (t % 3), y + 2.5f) * C, 4f); yield return null; }      // with the player's torch
        yield return Ticks(6f);
        Shot("oil_fire.png");
        for (int k = 0; c.temp < MachineSystem.ColumnWarm && GameClock.Now - t0 < 60f; k++) { if (k % 20 == 0) Debug.Log($"oil fire {k / 4} T={c.temp:0}"); top = Mathf.Max(top, c.temp); yield return Ticks(0.25f); }
        oilLog += $" | warmIn={GameClock.Now - t0:0}s/{Mathf.Max(top, c.temp):0}";
        while (c.made == 0 && GameClock.Now - t0 < 90f) yield return Ticks(0.25f);
        oilLog += $" firstIn={GameClock.Now - t0:0}s";
        yield return Ticks(20f);
        Shot("oil_start.png");
        yield return Ticks(40f);

        // 3. shares: everything that came of the oil is somewhere
        int Count(int mat) => sim.MatCount[mat] + pipes.Pipes.Sum(p => p.slugs.Where(s => s.mat == mat).Sum(s => s.n)) + machines.List.Sum(m => m.fluids.Sum(f => f.tank.Of(mat)));
        sim.RequestStats();
        yield return Ticks(0.5f);
        int mazut = Count(Mat.Mazut) + Mathf.RoundToInt((float)fire.burner.used * FluidSim.PartPerCube), diesel = Count(Mat.Diesel), petrol = Count(Mat.Petrol);
        float made = Mathf.Max(1, c.made);
        oilLog += $" | made={made / FluidSim.PartPerCube:0} shares={mazut / made:0.00}/{diesel / made:0.00}/{petrol / made:0.00} rate={c.rate:0.0} T={c.temp:0} fuel={fire.burner.used:0.0} level={fire.burner.level:0.00}";
        Shot("oil_run.png");
        machines.Selected = tower;
        yield return Ticks(0.3f);
        Shot("oil_panel.png");
        yield return Ticks(0.2f);
        machines.Selected = fire;
        yield return Ticks(0.3f);
        Shot("oil_burner.png");
        yield return Ticks(0.2f);
        machines.Selected = null;

        // 4. five minutes on its own fuel, the tanks are emptied now and then; ash of the first fire lies on the nozzles
        sim.FillRect(new RectInt((cx + 2) * C, (y + 2) * C, 4 * C, C), Mat.Ash, true);
        float low = 9999f, high = 0f;
        int was = c.made;
        for (int k = 0; k < 300; k++)
        {
            if (k % 10 == 0) Empty();
            low = Mathf.Min(low, c.temp); high = Mathf.Max(high, c.temp);
            if (k % 20 == 0) Debug.Log($"oil {k} T={c.temp:0} level={fire.burner.level:0.00} rate={c.rate:0.0} {c.status}");
            if (k % 20 == 0)
            {
                string at = "";
                for (int d = -12; d < 8; d++) { int dd = d; sim.ReadCellTemp((cx + 4) * C, (y + d) * C, q => at += $"{dd}:{q:0} "); }
                sim.ReadBlock(cx - 2, y - 1, 12, 6, (mats, flags) => { for (int r = 5; r >= 0; r--) { string row = "oil map "; for (int q = 0; q < 12; q++) row += $"{mats[r * 12 + q]}{((flags[r * 12 + q] & 64) != 0 ? "*" : "")} "; Debug.Log(row); } });
                string low1 = "";
                for (int q = -2; q < 10; q++) { int qq = q; sim.ReadCellTemp((cx + q) * C, y * C, v => low1 += $"{qq}:{v:0} "); }
                yield return Ticks(0.3f);
                Debug.Log("oil col " + at + "\noil row0 " + low1);
            }
            yield return Ticks(1f);
        }
        oilLog += $" | alone={(c.made - was) / FluidSim.PartPerCube / 300f:0.00}/s T={low:0}..{high:0} fuel={fire.burner.used:0.0} [{c.status}]";

        // 5. the petrol pipe is gone: its outlet fills and all stands
        pipes.Remove(pipes.Pipes.Find(p => p.a == new Vector2Int(cx + 8, y + 24)), true);
        yield return Ticks(30f);
        was = c.made;
        yield return Ticks(5f);
        oilLog += $" | full={c.made - was} [{c.status}] T={c.temp:0}";

        // 6. no limit: too hot, half of the light ones is lost
        build.PlacePipe(new Vector2Int(cx + 8, y + 24), new Vector2Int(cx + 56, y + 24), Mat.Copper);
        fire.burner.limit = MachineSystem.LimitNone;
        for (int k = 0; k < 40 && !c.over; k++) yield return Ticks(0.5f);
        yield return Ticks(8f);
        Empty();
        yield return Ticks(12f);
        sim.RequestStats();
        yield return Ticks(0.5f);
        oilLog += $" | over T={c.temp:0} petrol/mazut={Count(Mat.Petrol)}/{Count(Mat.Mazut)} [{c.status}]";
        Shot("oil_over.png");
        yield return Ticks(1f);
        oilLog += " done";
        StopCoroutine(drop);
    }

    IEnumerator Every(float seconds, System.Action what)
    {
        while (true) { what(); yield return Ticks(seconds); }
    }
}
