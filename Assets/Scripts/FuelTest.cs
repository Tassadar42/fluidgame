using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// -fueltest (-autotest 520 -fast -showui -hidedebug): what is built of wood burns down, and gives no more heat than the logs
/// or planks it was paid with. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool fuelTest;
    string fuelLog = "";

    IEnumerator FuelRun()
    {
        const int C = FluidSim.Cube, X0 = 400, Y0 = 800;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;
        void Fill(int x, int y, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt((X0 + x) * C, (Y0 + y) * C, w * C, h * C), mat, natural);
        Vector2 At(float x, float y) => new Vector2((X0 + x) * C, (Y0 + y) * C);
        Vector2Int Q(int x, int y) => new Vector2Int(X0 + x, Y0 + y);
        void Snap(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"fuel_{name}.png"));
        void Look(float x, float y, float zoom) { ppc = zoom; camPos = At(x, y) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }
        void Belt(int x, int y, int tiles) { for (int k = 0; k < tiles; k++) sim.BuildShape(X0 + x + k * 4, Y0 + y, 4, 0xF, Mat.Wood, BuildCatalog.FlagBuilt | BuildCatalog.FlagConveyor, BuildCatalog.WallPaid(sim.MatTable, Mat.Wood, Mat.Planks)); }

        // 1. lit at a lower corner with the heat tool: when it is gone, or how much of it is left
        const int Step = 60;
        Fill(-20, -6, 12 * Step, 6, Mat.Stone, true);
        var cases = new List<(string name, int w, int h)>();
        void Machine(MachineKind k) { var s = MachineSystem.CubesOf(k); machines.Add(k, Q(cases.Count * Step, 0), 0, Mat.Wood); cases.Add((k.ToString(), s.x, s.y)); }
        Machine(MachineKind.Storage); Machine(MachineKind.Launcher); Machine(MachineKind.Sawmill); Machine(MachineKind.Nursery);
        Machine(MachineKind.Planter); Machine(MachineKind.Splitter); Machine(MachineKind.Doser);
        drills.Add(Q(cases.Count * Step + 1, 0), Mat.Wood, _ => { }).running = false; cases.Add(("Drill", 6, 10));
        Fill(cases.Count * Step, 0, 4, 12, Mat.Wood); cases.Add(("Wall", 4, 12));
        Fill(cases.Count * Step, 0, 1, 16, Mat.Wood); cases.Add(("Plate", 1, 16));
        Belt(cases.Count * Step, 0, 5); cases.Add(("Belt", 20, 1));
        for (int k = 0; k < 5; k++) Fill(cases.Count * Step + k * 6, 0, 1, 3, Mat.Stone);      // the same in the air, on posts
        Belt(cases.Count * Step, 3, 7); cases.Add(("Bridge", 28, 4));
        int n = cases.Count;
        Look(120, 14, 3.4f);

        // 2. meanwhile the same logs as they are and built up, in closed ovens under a slab of iron: how warm it gets
        const int W = 18, H = 9, Slab = 5, Gap = 30, Up = 80;
        string[] ovens = { "empty", "logs5", "sawmill", "logs4", "wall16", "planks4", "belt16" };
        for (int k = 0; k < ovens.Length; k++)
        {
            int x = k * Gap;
            Fill(x - 4, Up - 4, W + 8, H + Slab + 8, Mat.Obsidian, true);
            Fill(x, Up, W, H, 0);
            Fill(x, Up + H, W, Slab, Mat.Metal, true);
            switch (ovens[k])
            {
                case "logs5": Fill(x + 6, Up, 5, 1, Mat.Logs, true); break;
                case "sawmill": machines.Add(MachineKind.Sawmill, Q(x + 1, Up), 0, Mat.Wood); break;
                case "logs4": Fill(x + 7, Up, 4, 1, Mat.Logs, true); break;
                case "wall16": Fill(x + 1, Up, 16, 1, Mat.Wood); break;
                case "planks4": Fill(x + 7, Up, 4, 1, Mat.Planks, true); break;
                case "belt16": Belt(x + 1, Up, 4); break;
            }
        }
        yield return Ticks(4f);
        for (int hit = 0; hit < 20; hit++)
        {
            for (int k = 0; k < n; k++) sim.Ignite(At(k * Step + 1, k == n - 1 ? 4 : 1), PlayerTools.IgniteRadius, Upgrades.HeatCaps[2], Upgrades.HeatClicks[2]);
            for (int k = 0; k < ovens.Length; k++) for (int x = 2; x < W; x += 4) sim.Ignite(At(k * Gap + x, Up + 1), PlayerTools.IgniteRadius, Upgrades.HeatCaps[2], Upgrades.HeatClicks[2]);
            yield return Ticks(PlayerTools.IgniteInterval);
        }

        var whole = new int[n]; var left = new int[n]; var lit = new int[n]; var half = new float[n]; var gone = new float[n]; var most = new int[n];
        var warm = new float[ovens.Length];
        double from = GameClock.Exact;
        int shots = 0;
        for (float now = 0f; now < 480f && (now < 200f || gone.Any(g => g == 0f)); now = (float)(GameClock.Exact - from))
        {
            int wait = n;
            for (int i = 0; i < n; i++)
            {
                int k = i;
                sim.ReadBlock(X0 + k * Step, Y0, cases[k].w, cases[k].h, (mats, flags) =>
                {
                    wait--;
                    left[k] = Enumerable.Range(0, mats.Length).Count(c => mats[c] == Mat.Wood);
                    lit[k] = Enumerable.Range(0, mats.Length).Count(c => mats[c] == Mat.Wood && (flags[c] & 16) != 0);
                }, () => wait--);
            }
            for (int i = 0; i < ovens.Length; i++)
            {
                int k = i;
                sim.ReadCellTemp((X0 + k * Gap + W / 2) * C, (Y0 + Up + H + Slab / 2) * C, t => warm[k] = Mathf.Max(warm[k], t));
            }
            while (wait > 0) yield return null;
            for (int k = 0; k < n; k++)
            {
                if (whole[k] == 0) whole[k] = left[k];
                most[k] = Mathf.Max(most[k], lit[k]);
                if (half[k] == 0f && left[k] < 0.7f * whole[k]) half[k] = now;
                if (gone[k] == 0f && left[k] == 0) gone[k] = now;
            }
            if (shots == 0 && now > 50f) { shots++; Snap("fires"); yield return Ticks(1f); Look(100, Up + 8, 6f); }
            if (shots == 1 && now > 60f) { shots++; Snap("ovens"); }
            yield return Ticks(1f);
        }
        fuelLog = "fires=(" + string.Join(" ", cases.Select((c, k) => $"{c.name}:{whole[k]}@{half[k]:0}>{(gone[k] > 0f ? $"{gone[k]:0}s" : $"left{left[k]},lit{lit[k]}")}/most{most[k]}")) + ")";
        fuelLog += " slab=(" + string.Join(" ", ovens.Select((o, k) => $"{o}:{warm[k]:0}")) + ") done";
        autotestSeconds = Mathf.Min(autotestSeconds, Time.timeSinceLevelLoad + 2f);
    }
}
