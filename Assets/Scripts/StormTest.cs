using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// -stormtest: how often storms come, where lightning goes and what it does. Results: stormLog in shots/log.txt, "done" last.
public partial class SandboxApp
{
    bool stormTest;
    string stormLog;
    float stormAt = -1f;            // -storm <s>: from then on a thunderstorm comes in from the left edge of the view

    /// Share of 1000 leaders within 40 cubes of a mast in a forest that end in the mast.
    static float MastShare(int mast, bool metal, int seed)
    {
        var rng = new System.Random(seed);
        var tops = new int[400];
        for (int i = 0; i < tops.Length; i++) tops[i] = 700 + (i % 9 < 6 ? rng.Next(18, 25) : 0);         // crowns up to 24 with gaps
        for (int i = 196; i <= 204; i++) tops[i] = 700;
        tops[200] = 700 + mast | (metal ? 1 : 2) << 16;
        int hit = 0;
        var s = WorldConfig.Current.rain.storm;
        for (int i = 0; i < 1000; i++) if (Weather.Target(tops, rng.Next(160, 241), s.reach, s.metal, m => m == 1) == 200) hit++;
        return hit / 1000f;
    }

    IEnumerator StormRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(0.5f);

        // 1. how often, without pictures
        int early = 0, storms = 0, wrong = 0, rains = 0;
        for (int world = 0; world < 200; world++)
            for (int count = 1; count <= 50; count++)
            {
                int n = Weather.Roll(count);
                if (count <= 5) { if (n > 0) early++; continue; }
                rains++;
                if (n > 0) storms++;
                if (n != 0 && (n < 2 || n > 5)) wrong++;
            }
        weather.Begin(); weather.Reset();
        stormLog = $"early={early} share={100f * storms / rains:0.0}% wrong={wrong} reset={weather.Count}";
        stormLog += $" mast iron 10/20/30={MastShare(10, true, 1):0.00}/{MastShare(20, true, 2):0.00}/{MastShare(30, true, 3):0.00} stone 20/30/40={MastShare(20, false, 4):0.00}/{MastShare(30, false, 5):0.00}/{MastShare(40, false, 6):0.00}";
        Debug.Log("storm " + stormLog);

        // 2. one strike into each of a row of things, in the rain
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int cx, int cy, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, natural);
        void Tree(int cx, int seed) { foreach (var c in TreeGrowth.Shape(4, seed)) Fill(cx + c.Key.x, y + c.Key.y, 1, 1, c.Value, true); }
        Fill(x - 200, y - 40, 400, 40, Mat.Stone, true);
        Fill(x - 200, y - 6, 400, 6, Mat.Dirt, true);
        Tree(x - 100, 3);
        machines.Add(MachineKind.Sawmill, new Vector2Int(x - 80, y), 0, Mat.Wood);
        var blocks = new[] { Mat.Copper, Mat.Bronze, Mat.Tin, Mat.Metal, Mat.Steel, Mat.Stone, Mat.Basalt };
        for (int i = 0; i < blocks.Length; i++) Fill(x - 50 + 20 * i, y, 8, 8, blocks[i]);
        Fill(x + 95, y, 14, 1, Mat.Stone); Fill(x + 95, y, 1, 6, Mat.Stone); Fill(x + 108, y, 1, 6, Mat.Stone); Fill(x + 96, y + 1, 12, 5, Mat.Water);
        ppc = 3.4f; camPos = new Vector2(x * C, (y + 60) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
        weather.Begin(camPos.x + 900f, 1);
        yield return Ticks(6f);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "storm_row.png"));

        IEnumerator Built(RectInt r, int mat, System.Action<int> done)
        {
            int n = -1;
            sim.ReadBlock(r.x, r.y, r.width, r.height, (m, f) => n = m.Count(q => q == mat));
            while (n < 0) yield return null;
            done(n);
        }
        weather.Hit(x - 99, y + 16);                 // its crown
        yield return Ticks(1f);
        weather.Hit(x - 74, y + 3);
        stormLog += " melted:";
        for (int i = 0; i < blocks.Length; i++)
        {
            var r = new RectInt(x - 50 + 20 * i, y, 8, 8);
            weather.Hit(r.x + 4, r.yMax - 1);
            int least = 64;
            float hot = 0f;
            for (int k = 0; k < 12; k++)
            {
                yield return Ticks(0.25f);
                yield return Built(r, blocks[i], n => least = Mathf.Min(least, n));
                sim.ReadCellTemp((r.x + 4) * C, (r.yMax - 1) * C, t => hot = Mathf.Max(hot, t));
                if (k == 0 && i == 0) ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "storm_copper.png"));
            }
            float after = 0f;
            yield return Ticks(2f);
            sim.ReadCellTemp((r.x + 4) * C, (r.yMax - 1) * C, t => after = t);
            yield return Ticks(0.2f);
            stormLog += $" {MaterialDB.Names[blocks[i]]}={64 - least}({hot:0}>{after:0})";
        }
        int before = sim.MatCount[Mat.Water] + sim.MatCount[Mat.Steam];
        weather.Hit(x + 102, y);
        yield return Ticks(0.6f);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "storm_lake.png"));
        yield return Ticks(1f);
        stormLog += $" lake={weather.LastHit.y - y}h steam={sim.MatCount[Mat.Steam]}";
        yield return Ticks(75f);        // wood burns for 104 s
        int trunk = -1;
        yield return Built(new RectInt(x - 110, y, 22, 24), Mat.Wood, n => trunk = n);
        stormLog += $" tree={trunk} mill={(machines.List.Count == 0 ? "burnt" : machines.List[0].body.burning > 0 ? "burns" : "stands")}";
        Debug.Log("storm " + stormLog);

        // 3. ten trees in a row: one strike must not burn the forest down
        ForgetWorld(); sim.Clear(); weather.Reset();
        Fill(x - 200, y - 40, 400, 40, Mat.Stone, true);
        Fill(x - 200, y - 6, 400, 6, Mat.Dirt, true);
        for (int i = 0; i < 10; i++) Tree(x - 90 + 20 * i, 10 + i);
        yield return Ticks(0.5f);
        weather.Begin(camPos.x + 900f, 1);
        yield return Ticks(5f);
        weather.Hit(x - 90 + 20 * 5 + 1, y + 16);
        yield return Ticks(8f);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "storm_forest.png"));
        yield return Ticks(110f);
        int left = 0;
        for (int i = 0; i < 10; i++) yield return Built(new RectInt(x - 100 + 20 * i, y, 20, 24), Mat.Wood, n => { if (n > 10) left++; });
        stormLog += $" forest={left}/10";

        // 4. a whole storm over a house with a mast, as it comes in the game
        ForgetWorld(); sim.Clear(); weather.Reset();
        Fill(x - 200, y - 40, 400, 40, Mat.Stone, true);
        Tree(x - 60, 5); Tree(x - 40, 6);
        machines.Add(MachineKind.Storage, new Vector2Int(x, y), 0, Mat.Wood);
        Fill(x + 30, y, 1, 34, Mat.Metal);
        yield return Ticks(0.5f);
        int from = weather.Strikes;
        weather.Begin(camPos.x, 1, true);
        int planned = weather.Waiting;
        float dark = 0f;
        for (int k = 0; k < 120 && (weather.Raining && weather.Waiting > 0 || k < 4); k++)
        {
            int had = weather.Strikes;
            for (int f = 0; f < 60; f++)
            {
                yield return null;
                if (weather.Strikes == had) continue;
                had = weather.Strikes;
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, $"storm_bolt{had - from}.png"));
                Debug.Log($"storm bolt at {weather.LastHit.x - x},{weather.LastHit.y - y} t={dark}");
            }
            dark += 1f;
            if (k == 14) ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "storm_sky.png"));
        }
        yield return Ticks(2f);
        stormLog += $" storm={weather.Strikes - from}/{planned} house={(machines.List.Count > 0 ? "stands" : "burnt")} done";
        Debug.Log("storm " + stormLog);
    }
}
