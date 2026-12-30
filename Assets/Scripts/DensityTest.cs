using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest of weight and flow (-densitytest): how melt and water leave a tank through a valve, what sinks and what floats
/// in which liquid, how liquids lie in layers. `-densitytest valve|pool|layers` runs one part: they do not need each other
/// and can go side by side. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool densityTest;
    string densityLog = "";

    IEnumerator DensityRun()
    {
        const int C = FluidSim.Cube, X = 600, Y = 700;
        Vector2 At(float x, float y) => new Vector2(X + x, Y + y) * C;
        void Fill(int x, int y, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt((X + x) * C, (Y + y) * C, w * C, h * C), mat, natural);
        void Floor() { ClearMachines(); sim.Clear(); Fill(-20, -10, 200, 10, Mat.Stone); }
        void Note(string s) => densityLog += (densityLog == "" ? "" : " ") + s;
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"density_{name}.png"));
        var valve = BuildCatalog.Categories[6].items[2];
        var args = System.Environment.GetCommandLineArgs();
        int arg = System.Array.IndexOf(args, "-densitytest") + 1;
        string part = arg < args.Length && !args[arg].StartsWith("-") ? args[arg] : "";
        bool Part(string name) => part == "" || part == name;
        yield return new WaitForSeconds(1f);

        // ---- a tank empties through a valve: how fast it leaves, how far and how high it flies (cubes from the valve's far
        // side). "side": onto an open floor; "cup": down into a small full cup, so there is no room behind the valve
        if (Part("valve")) foreach (var (mat, name) in new[] { (Mat.MoltenCopper, "Cu"), (Mat.MoltenMetal, "Fe"), (Mat.MoltenSteel, "steel"), (Mat.Water, "water") })
            foreach (var (kind, deep) in new[] { ("side", 1), ("side", 3), ("side", 12), ("cup", 8) })
            {
                Floor();
                bool side = kind == "side";
                int up = side ? 0 : 14;                 // the tank's floor
                if (side) { Fill(-4, 0, 4, 20, Mat.Stone); Fill(12, 4, 4, 16, Mat.Stone); Fill(110, 0, 4, 20, Mat.Stone); }
                else
                {
                    Fill(-4, 10, 4, 24, Mat.Stone); Fill(12, 10, 4, 24, Mat.Stone); Fill(0, 10, 4, 4, Mat.Stone); Fill(8, 10, 4, 4, Mat.Stone);
                    Fill(2, 0, 2, 9, Mat.Stone); Fill(8, 0, 2, 9, Mat.Stone);
                }
                LookAt(side ? At(40, 12) : At(20, 14), side ? 7f : 10f);
                yield return new WaitForSeconds(0.3f);
                var at = new Vector2Int(X + (side ? 12 : 4), Y + (side ? 0 : 10));
                build.PlaceValve(at, valve, side ? 3 : 0, Mat.Stone);
                yield return new WaitForSeconds(0.3f);
                Fill(0, up, 12, deep, mat);
                float vMax = 0, far = 0, high = 0; int n0 = 0, n1 = 0, fast = 0;
                for (float end = Time.time + 8f, shot = Time.time + 1.5f; Time.time < end;)
                {
                    if (shot > 0 && Time.time > shot) { shot = 0; Shot($"{kind}{deep}_{name}"); }
                    bool got = false;
                    sim.ReadParticles(d =>
                    {
                        got = true;
                        n1 = d.Length;
                        if (n0 == 0) n0 = n1;
                        foreach (var p in d)
                        {
                            float x = p.pos.x / C - X, y = p.pos.y / C - Y;
                            bool passed = side ? x > 16 : y < 12 || x < -4 || x > 16;
                            if (!passed) continue;
                            float v = p.vel.magnitude / C;
                            vMax = Mathf.Max(vMax, v);
                            if (v > 25f) fast++;
                            far = Mathf.Max(far, side ? x - 16 : Mathf.Abs(x - 6));
                            high = Mathf.Max(high, side ? y : y - 9);
                        }
                    });
                    for (int k = 0; k < 6; k++) yield return null;
                    while (!got) yield return null;
                }
                Note($"{name}.{kind}{deep}=v{vMax:0}/far{far:0}/high{high:0}/fast{fast}/lost{n0 - n1}");
            }

        // ---- loose goods dropped into a pool ten cubes deep, and the same let go at its bottom. Height of their middle over the
        // pool's floor: 0..1 lies on the bottom, about 10 floats
        var goods = new[] { Mat.LooseDirt, Mat.Sand, Mat.Gravel, Mat.CopperOre, Mat.CopperIngot, Mat.GoldIngot, Mat.CoalLump, Mat.Logs, Mat.Ash, Mat.Litter };
        if (Part("pool")) foreach (var (mat, name) in new[] { (Mat.Water, "water"), (Mat.Oil, "oil"), (Mat.MoltenAluminium, "Al") })
            foreach (bool above in new[] { true, false })
            {
                Floor();
                LookAt(At(65, 10), 5.5f);
                for (int i = 0; i <= goods.Length; i++) Fill(i * 13 - 3, 0, 3, 18, Mat.Stone);
                yield return new WaitForSeconds(0.3f);
                if (!above) for (int i = 0; i < goods.Length; i++) Fill(i * 13 + 3, 0, 4, 2, goods[i], true);
                yield return null;
                for (int i = 0; i < goods.Length; i++) Fill(i * 13, 0, 10, 10, mat);
                int n0 = 0, n1 = 0;
                yield return new WaitForSeconds(0.5f);
                sim.ReadParticles(d => n0 = d.Length);
                yield return new WaitForSeconds(0.5f);
                if (above) for (int i = 0; i < goods.Length; i++) Fill(i * 13 + 3, 13, 4, 2, goods[i], true);
                yield return new WaitForSeconds(0.3f);
                int[] was = goods.Select(g => sim.MatCount[g]).ToArray();
                float vMax = 0;
                for (float end = Time.time + 9f, shot = Time.time + 1.5f; Time.time < end;)
                {
                    if (shot > 0 && Time.time > shot) { shot = 0; Shot($"{(above ? "drop" : "rise")}_{name}_a"); }
                    sim.ReadParticles(d => { n1 = d.Length; foreach (var p in d) vMax = Mathf.Max(vMax, p.vel.magnitude / C); });
                    for (int k = 0; k < 6; k++) yield return null;
                }
                Shot($"{(above ? "drop" : "rise")}_{name}_b");
                var sum = new float[goods.Length]; var num = new int[goods.Length];
                int rows = 0;
                sim.ReadCubes(X, Y, 13 * goods.Length, 24, (r, row) =>
                {
                    rows++;
                    for (int x = 0; x < row.Length; x++)
                    {
                        int k = System.Array.IndexOf(goods, (int)row[x]);
                        if (k >= 0) { sum[k] += r; num[k]++; }
                    }
                });
                while (rows < 24) yield return null;
                Note($"{name}.{(above ? "drop" : "rise")}=" + string.Join(",", goods.Select((g, i) => $"{MaterialDB.Ids[g]}:{(num[i] > 0 ? sum[i] / num[i] : -1):0.0}x{num[i]}")) + $"/v{vMax:0}/lost{n0 - n1}");
            }

        // ---- the heavy liquid poured on top of the light one: mean height of each after 5, 15 and 30 s, upside down at first. "calm":
        // water under oil, stays so
        if (Part("layers"))
        {
            var pairs = new[] { (Mat.Oil, Mat.Water, "oil/water"), (Mat.Petrol, Mat.Mazut, "petrol/mazut"), (Mat.Water, Mat.Oil, "calm"), (0, 0, "-"), (0, 0, "-"), (Mat.MoltenCopper, Mat.MoltenGold, "Cu/Au") };     // the hot one far from the others: it would boil the water
            Floor();
            LookAt(At(43, 8), 9f);
            for (int i = 0; i <= pairs.Length; i++) Fill(i * 15 - 3, 0, 3, 20, Mat.Stone);
            for (int i = 0; i < pairs.Length; i++) if (pairs[i].Item1 != 0) { Fill(i * 15, 0, 12, 5, pairs[i].Item1); Fill(i * 15, 5, 12, 5, pairs[i].Item2); }
            foreach (int wait in new[] { 5, 10, 15 })
            {
                yield return new WaitForSeconds(wait);
                Shot("layers_" + wait);
                bool got = false;
                sim.ReadParticles(d =>
                {
                    float Mean(int i, int mat) => d.Where(p => p.mat == mat && Mathf.FloorToInt((p.pos.x / C - X) / 15f) == i).Select(p => p.pos.y / C - Y).DefaultIfEmpty(-1).Average();
                    Note(string.Join(" ", pairs.Select((q, i) => q.Item1 == 0 ? "-" : $"{q.Item3}={Mean(i, q.Item1):0.0}/{Mean(i, q.Item2):0.0}")) + " |");
                    got = true;
                });
                while (!got) yield return null;
            }
        }
        Note("done");
        autotestSeconds = Mathf.Min(autotestSeconds, Time.timeSinceLevelLoad + 2f);
    }
}
