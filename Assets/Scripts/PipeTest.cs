using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// Autotests of what flows through pipes. -pipetest: down by itself, up with pumps (80 cubes with one, 100 only with two),
/// a tee, a filter, filling a tank from below, paying and undoing; to the last particle in = out + in the pipes.
/// -welltest: a well over a spring and one over oil find them where the generator put them, a spring that ran dry gives
/// what flows in, no current - no work.
public partial class SandboxApp
{
    bool pipeTest, wellTest;
    string pipeLog = "";

    /// Counts the liquid particles of a block of cubes.
    IEnumerator Count(RectInt r, System.Action<int> done)
    {
        int n = -1;
        while (n < 0)
        {
            sim.CountLiquid(r, k => n = k);
            yield return Ticks(0.2f);
        }
        done(n);
    }

    IEnumerator PipeRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        ups.OpenAll();
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int cx, int cy, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, natural);
        void Tank(int cx, int cy, int w, int h) { Fill(cx, cy, w, 1, Mat.Stone); Fill(cx, cy, 1, h, Mat.Stone); Fill(cx + w - 1, cy, 1, h, Mat.Stone); }
        Vector2Int P(int px, int py) => new Vector2Int(x + px, y + py);
        Fill(x - 120, y - 40, 260, 40, Mat.Stone, true);
        ppc = 3.4f; camPos = new Vector2(x * C, (y + 52) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
        yield return null;

        // 1. from a high tank into a low one, by an elbow at 45 degrees
        Tank(x - 90, y + 30, 18, 14); Fill(x - 89, y + 31, 16, 8, Mat.Water);
        Tank(x - 50, y, 18, 16);
        build.PlacePipe(P(-74, 33), P(-60, 33), Mat.Copper);
        build.PlacePipe(P(-60, 33), P(-44, 17), Mat.Copper);
        build.PlacePipe(P(-44, 17), P(-44, 12), Mat.Metal);
        yield return Ticks(1f);
        int start = sim.AliveParticles;
        yield return Ticks(9f);
        float speed = pipes.Pipes[0].moved / FluidSim.PartPerCube;
        yield return Ticks(20f);
        int low = 0;
        yield return Count(new RectInt(x - 49, y + 1, 16, 14), n => low = n);
        pipeLog = $"down={low / FluidSim.PartPerCube:0}cubes speed={speed:0.0} taken={pipes.Taken}={pipes.Given}+{pipes.InPipes}+{pipes.Leaving} lost={start - sim.AliveParticles - pipes.InPipes}";
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "pipe_down.png"));
        yield return Ticks(0.2f);

        // 2. up 80 with one pump, up 100 with one and with two
        for (int k = 0; k < 2; k++)
        {
            int up = k == 0 ? 80 : 100, px = -20 + k * 40;
            Tank(x + px - 11, y, 22, 14); Fill(x + px - 10, y + 1, 20, 12, Mat.Water);
            build.PlacePipe(P(px, 3), P(px, 3 + up), Mat.Copper);
            build.PlacePipe(P(px, 3 + up), P(px + 10, 3 + up), Mat.Copper);
            Tank(x + px + 4, y + up - 8, 14, 10);
        }
        yield return Ticks(1f);
        string Go(PipeSystem.Pipe p) => (p.moved / FluidSim.PartPerCube).ToString("0.0");
        var one = pipes.Pipes.Find(p => p.a == P(-20, 3));
        var two = pipes.Pipes.Find(p => p.a == P(20, 3));
        yield return Ticks(3f);
        pipeLog += $" | none={Go(one)}/{Go(two)}";
        build.PlacePump(P(-20, 12)); build.PlacePump(P(20, 12));
        yield return Ticks(11f);
        pipeLog += $" one={Go(one)}/{Go(two)} why={pipes.Why(two)}";
        build.PlacePump(P(20, 40));
        yield return Ticks(4f);
        string both = $"{Go(one)}/{Go(two)}";
        yield return Ticks(12f);
        int g1 = 0, g2 = 0;
        yield return Count(new RectInt(x - 15, y + 73, 12, 9), n => g1 = n);
        yield return Count(new RectInt(x + 25, y + 93, 12, 9), n => g2 = n);
        pipeLog += $" two={both} up={g1 / FluidSim.PartPerCube:0}/{g2 / FluidSim.PartPerCube:0}cubes sum={pipes.Taken - pipes.Given - pipes.InPipes - pipes.Leaving}";
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "pipe_up.png"));
        yield return Ticks(0.2f);
        // without current they stand
        build.Free = false;
        yield return Ticks(3f);
        long was = pipes.Given;
        yield return Ticks(3f);
        pipeLog += $" dark={pipes.Given - was} wants={pipes.Pumps[0].Wants}";
        build.Free = true;

        // 3. a tee: one pipe into two tanks; it is cut into the middle of a pipe
        Tank(x + 60, y + 30, 18, 14); Fill(x + 61, y + 31, 16, 12, Mat.Water);
        Tank(x + 84, y, 12, 16); Tank(x + 104, y, 12, 16);
        build.PlacePipe(P(76, 33), P(110, 33), Mat.Copper);
        build.PlacePipe(P(110, 33), P(110, 10), Mat.Copper);
        int before = pipes.Pipes.Count;
        build.PlacePipe(P(90, 33), P(90, 10), Mat.Copper);
        yield return Ticks(1f);
        pipeLog += $" | tee={pipes.Pipes.Count - before}";
        yield return Ticks(20f);
        yield return Count(new RectInt(x + 85, y + 1, 10, 15), n => g1 = n);
        yield return Count(new RectInt(x + 105, y + 1, 10, 15), n => g2 = n);
        pipeLog += $" split={g1}/{g2}";

        // 4. a filter: oil from over the water; the end lies on the bottom of a tank and fills it up from below
        Tank(x - 118, y, 14, 20); Fill(x - 117, y + 1, 12, 5, Mat.Water); Fill(x - 117, y + 7, 12, 11, Mat.Oil);
        Tank(x - 84, y, 9, 20);
        yield return Ticks(3f);
        pipes.Filters[P(-111, 10)] = 1ul << Mat.Oil;
        build.PlacePipe(P(-111, 10), P(-111, 26), Mat.Copper);
        build.PlacePipe(P(-111, 26), P(-80, 26), Mat.Copper);
        build.PlacePipe(P(-80, 26), P(-80, 3), Mat.Copper);
        build.PlacePump(P(-111, 14));
        yield return Ticks(24f);
        int oil = 0, top = 0;
        yield return Count(new RectInt(x - 83, y + 1, 7, 18), n => oil = n);
        yield return Count(new RectInt(x - 83, y + 7, 7, 12), n => top = n);
        int water = pipes.Pipes.Sum(p => p.a.x < x - 79 && p.a.x > x - 112 && p.a.y < y + 27 ? p.slugs.Where(s => s.mat == Mat.Water).Sum(s => s.n) : 0);
        pipeLog += $" | oil={oil / FluidSim.PartPerCube:0}cubes above={top / FluidSim.PartPerCube:0} water={water} sum={pipes.Taken - pipes.Given - pipes.InPipes - pipes.Leaving}";
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "pipe_oil.png"));
        yield return Ticks(0.2f);

        // 5. paid, undone, taken down
        build.Free = false;
        var store = machines.Add(MachineKind.Storage, new Vector2Int(x + 112, y + 20), 0, Mat.Stone);
        store.stock[Mat.IronIngot] = 40; store.stock[Mat.CopperIngot] = 60;
        int fe = 40, cu = 60;
        string Paid() { string s = $"{fe - store.stock[Mat.IronIngot]}+{cu - store.stock[Mat.CopperIngot]}"; fe = store.stock[Mat.IronIngot]; cu = store.stock[Mat.CopperIngot]; return s; }
        build.HandleKeys();
        Order(() => build.PlacePipe(P(60, 60), P(100, 60), Mat.Copper));
        yield return Ticks(0.5f);
        pipeLog += $" | pipe40={Paid()}";
        build.Undo();
        yield return Ticks(0.5f);
        pipeLog += $" undo={Paid()}";
        build.PlacePipe(P(60, 60), P(100, 60), Mat.Copper);
        build.PlacePump(P(80, 60));
        testHover = new Vector2(x + 70, y + 60) * C;        // what hangs behind is taken only where the mouse sees no wall
        yield return Ticks(0.5f);
        pipeLog += $" pump={Paid()}";
        tools.Dismantle(new Vector2(x + 70, y + 60) * C, BuildUI.CubeAt(new Vector2(x + 70, y + 60) * C));
        yield return Ticks(0.5f);
        pipeLog += $" back={Paid()} left={pipes.Pumps.Count} done";
        testHover = null;
    }

    /// One thing the player does, so that it can be undone.
    void Order(System.Action what) => build.AsPlayer(what);

    IEnumerator WellRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(1f);
        build.Free = true;
        ups.OpenAll();
        int Ground(int cx) { int s = 0; for (int k = 0; k < C; k++) s = Mathf.Max(s, ScenePresets.World.surface[cx * C + k]); return s / C; }
        var log = new List<string>();
        foreach (int liquid in new[] { Mat.Water, Mat.Oil })
        {
            // the shallowest one, over its middle
            var d = deposits.List.Where(q => q.rock.liquid == liquid).OrderBy(q => Ground(q.rock.at.x) - q.rock.at.y).FirstOrDefault();
            if (d == null) { pipeLog += $" no {liquid}"; continue; }
            int cx = d.rock.at.x, top = 0;
            foreach (int q in d.rock.cubes) if (q % FluidSim.CubesW == cx) top = Mathf.Max(top, q / FluidSim.CubesW);
            int g = Ground(cx) + 1;
            for (int k = -3; k <= 3; k++) g = Mathf.Max(g, Ground(cx + k) + 1);
            sim.FillRect(new RectInt((cx - 5) * C, g * C, 40 * C, 40 * C), 0);
            var m = machines.Add(MachineKind.Well, new Vector2Int(cx - 3, g), 0, Mat.Steel);
            m.well.sources.Clear();
            ppc = 4f; camPos = new Vector2(cx * C, (g - 30) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
            machines.WellHaste = 20f;
            machines.Selected = m;
            for (int k = 0; k < 400 && m.well.sources.Find(s => s.deposit == d) == null; k++) { pipeLog = string.Join(" ", log) + $" depth={m.well.depth:0} {m.well.status}"; yield return Ticks(0.25f); }
            var found = m.well.sources.Find(s => s.deposit == d);
            log.Add($"{MaterialDB.Names[liquid]}: found={(found != null ? g - found.top : -1)}/{g - top} deep={g - d.rock.at.y}");
            yield return Ticks(1f);
            m.well.drilling = false;
            machines.WellHaste = 1f;
            foreach (var s in m.well.sources) s.on = s.deposit == d;
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, $"well_{liquid}.png"));
            // the liquid goes into a pipe with a tank at its end that swallows everything
            var port = m.fluids[0];
            double left = d.left;
            port.spills = false;
            int taken = 0;
            IEnumerator Drain(float seconds)
            {
                for (float t = 0f; t < seconds; t += 0.1f) { taken += port.tank.Total; port.tank.Clear(); yield return Ticks(0.1f); }
            }
            yield return Drain(1f);
            taken = 0;
            yield return Drain(20f);
            log.Add($"rate={taken / 20f / FluidSim.PartPerCube:0.00} left={left:0}->{d.left:0}");
            if (liquid == Mat.Water)
            {
                d.left = 0;
                yield return Drain(2f);
                taken = 0;
                yield return Drain(30f);
                log.Add($"dry={taken / 30f / FluidSim.PartPerCube:0.00}");
                // out onto the ground
                port.spills = true;
                machines.Selected = null;
                d.left = d.Max;
                yield return Ticks(8f);
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "well_spill.png"));
                build.Free = false;
                port.spills = false;
                yield return Ticks(1f);
                left = d.left;
                port.tank.Clear();
                yield return Ticks(4f);
                log.Add($"dark={port.tank.Total} {m.well.status.Replace("\n", " ")}");
                build.Free = true;
                // a second well on the same spring shares it
                d.left = 0;
                var m2 = machines.Add(MachineKind.Well, new Vector2Int(cx + 5, g), 0, Mat.Steel);
                m2.fluids[0].spills = false;
                m2.well.depth = m.well.depth; m2.well.rods = 99; m2.well.drilling = false;
                yield return Ticks(2f);
                taken = 0;
                for (float t = 0f; t < 20f; t += 0.1f) { taken += port.tank.Total + m2.fluids[0].tank.Total; port.tank.Clear(); m2.fluids[0].tank.Clear(); yield return Ticks(0.1f); }
                log.Add($"both={taken / 20f / FluidSim.PartPerCube:0.00}/{m2.well.sources.Count}");
            }
            else
            {
                // water comes with the oil, more of it towards the end
                for (int k = 0; k < 2; k++)
                {
                    d.left = d.Max * (k == 0 ? 1f : 0.05f);
                    int w = 0, all = 0;
                    port.tank.Clear();
                    for (float t = 0f; t < 10f; t += 0.1f) { w += port.tank.Of(Mat.Water); all += port.tank.Total; port.tank.Clear(); yield return Ticks(0.1f); }
                    log.Add($"water{(k == 0 ? "Full" : "Low")}={w / (float)Mathf.Max(1, all):0.00}");
                }
            }
            pipeLog = string.Join(" ", log);
        }
        pipeLog += " done";
    }
}
