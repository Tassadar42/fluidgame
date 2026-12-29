using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// -drilltest (-autotest 300 -untildone -fast -showui -hidedebug): drills on uneven ground. The head goes down past the
/// empty top of a row, two cubes at most, and digs as much of the next one. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool drillTest;
    string drillLog = "";

    IEnumerator DrillRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;                  // as if there were current
        int yieldWas = WorldConfig.Current.rich.yield;
        WorldConfig.Current.rich.yield = 3;
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int cx, int cy, int w, int h, int mat, bool natural = true) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, natural);
        void Rich(int cx, int cy, int w, int h)
        {
            for (int j = 0; j < h; j += 4)
            for (int i = 0; i < w; i += 4)
            {
                ulong mask = 0;
                for (int k = 0; k < 16; k++) if (i + k % 4 < w && j + k / 4 < h) mask |= 1ul << k;
                sim.BuildShape(cx + i, cy + j, 4, mask, Mat.Copper, (int)FluidSim.FlagRich);
            }
        }
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"drill_{name}.png"));

        // every rig stands over a pit four cubes deep; what sticks out of its floor is one cube high unless said otherwise
        var rigs = new List<(string name, DrillSystem.Drill d)>();
        void Rig(string name, int cx, int mat, int w = 4) => rigs.Add((name, drills.Add(new Vector2Int(cx, y), mat, _ => { }, w)));
        Fill(x - 80, y - 24, 160, 20, Mat.Stone);
        yield return null;
        int vein = x - 60;                                          // as on the author's picture: two cubes stick out of a rich vein
        sim.FillRect(new RectInt((vein - 2) * C, (y - 12) * C, 16 * C, 8 * C), Mat.Empty);
        yield return null;
        Rich(vein, y - 12, 12, 8); Rich(vein + 3, y - 4, 2, 1);
        Fill(vein - 2, y - 12, 2, 8, Mat.Stone); Fill(vein + 12, y - 12, 2, 8, Mat.Stone);
        Fill(x - 30, y - 4, 2, 1, Mat.Stone);                       // bump
        Fill(x - 18, y - 4, 1, 2, Mat.Stone);                       // two high
        Fill(x - 6, y - 4, 1, 3, Mat.Stone);                        // three high
        Fill(x + 6, y - 4, 4, 4, Mat.Stone);                        // a full row
        Fill(x + 18, y - 4, 1, 1, Mat.Stone);                       // something built two cubes down
        Fill(x + 30, y - 4, 1, 1, Mat.Stone);                       // iron right under it: too hard for wood
        Fill(x + 42, y - 4, 2, 1, Mat.Sand);                        // a little sand has run in
        sim.FillRect(new RectInt((x + 18) * C, (y - 6) * C, 4 * C, C), Mat.Empty);
        sim.FillRect(new RectInt((x + 30) * C, (y - 5) * C, 4 * C, C), Mat.Empty);
        yield return null;
        Fill(x + 18, y - 6, 4, 1, Mat.Stone, false);
        Fill(x + 30, y - 5, 4, 1, Mat.Metal);
        yield return Ticks(0.3f);
        Rig("vein", vein, Mat.Steel, DrillSystem.BigW);
        Rig("bump", x - 30, Mat.Steel); Rig("two", x - 18, Mat.Steel); Rig("three", x - 6, Mat.Steel); Rig("full", x + 6, Mat.Steel);
        Rig("built", x + 18, Mat.Steel); Rig("hard", x + 30, Mat.Wood); Rig("sand", x + 42, Mat.Steel);

        // the first loads of each, and all the ore of the vein: 98 cubes, three from each
        var loads = rigs.Select(_ => new List<int>()).ToArray();
        var had = new int[rigs.Count];
        int ore = 0, shot = 0;
        float from = GameClock.Now, next = 0f, dry = 0f;
        ppc = 7f; camPos = new Vector2((x - 8) * C, (y - 2) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
        while (GameClock.Now - from < 240f && dry == 0f)
        {
            yield return null;
            for (int k = 0; k < rigs.Count; k++)
            {
                int now = rigs[k].d.LoadTotal;
                if (now > 0 && had[k] == 0 && (rigs[k].d.state == DrillSystem.State.Up || rigs[k].d.state == DrillSystem.State.Dump)) { loads[k].Add(now); had[k] = 1; }
                if (now == 0) had[k] = 0;
            }
            var big = rigs[0].d;
            if (shot == 0 && big.state == DrillSystem.State.Dig) { shot = 1; Shot("first"); }
            if (shot == 1 && loads[0].Count > 3) { shot = 2; Shot("later"); }
            if (loads[0].Count > 0 && big.state == DrillSystem.State.Dig && big.rich.Count == 0) dry = GameClock.Now - from;
            if (GameClock.Now < next) continue;
            next = GameClock.Now + 0.5f;
            foreach (var (name, d) in rigs)
            {
                var b = DrillSystem.Bowl(d.pos, d.w);
                bool first = d == big;
                sim.ClearLoose(b.x, b.y, b.width, b.height, ulong.MaxValue, c => { if (first) ore += c[MaterialDB.LooseOf[Mat.Copper]]; }, () => { });
            }
        }
        yield return Ticks(1f);
        for (int k = 0; k < rigs.Count; k++) drillLog += $"{rigs[k].name}={string.Join(",", loads[k].Take(k == 0 ? 12 : 3))}{(rigs[k].d.stuck != null ? "/stuck" : "")} ";
        drillLog += $"ore={ore} dry={dry:0}s";
        WorldConfig.Current.rich.yield = yieldWas;
        Shot("end");
        yield return Ticks(0.5f);
        drillLog += " done";
    }
}
