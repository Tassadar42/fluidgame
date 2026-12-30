using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// -seedtest <n> (with -autotest 5): what n worlds have for a player, one line for each into seeds.txt next to the
/// screenshots. All on the CPU, nothing of them is simulated. `bad` counts the lines a beginner would be stuck with.
public partial class SandboxApp
{
    void SeedTest(int count)
    {
        const int W = FluidSim.CubesW, C = FluidSim.Cube;
        int home = (ScenePresets.Origin.x + ScenePresets.SceneW / 2) / C;
        WorldConfig.Reload();
        var given = System.Environment.GetCommandLineArgs();
        string dir = given.Contains("-shotdir") ? given[System.Array.IndexOf(given, "-shotdir") + 1] : ".";
        var lines = new List<string>();
        int bad = 0;
        for (int k = 0; k < count; k++)
        {
            int seed = k == 0 ? ScenePresets.TestSeed : 7919 * k + 13;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var w = new WorldGen(true, seed);
            long ms = clock.ElapsedMilliseconds;
            // the nearest vein of each ore: how far to the side and how deep
            string Near(int mat, out int far, out int deep)
            {
                far = deep = 9999;
                foreach (var v in w.Veins)
                {
                    if (v.mat != mat) continue;
                    int d = Mathf.Abs(v.at.x - home), down = Mathf.Max(0, w.top[v.at.x] - v.at.y);
                    if (d + down < far + deep) { far = d; deep = down; }
                }
                return $"{far}/{deep}";
            }
            string ores = $"cu={Near(Mat.Copper, out int cuFar, out int cuDeep)} fe={Near(Mat.IronVein, out int feFar, out int feDeep)} coal={Near(Mat.Coal, out int coFar, out int coDeep)} al={Near(Mat.BauxiteVein, out int alFar, out _)}";
            int trees = 0;
            for (int x = home - 200; x < home + 200; x++) if (w.mats[(w.top[x] + 1) * W + x] == Mat.Wood) trees++;
            int lakes = w.LakeList.Count, lake = lakes == 0 ? 9999 : w.LakeList.Min(l => Mathf.Min(Mathf.Abs(l.x0 - home), Mathf.Abs(l.x1 - home)));
            // one of them has to be on the land the game begins with, clear of the flat ground in its middle
            var own = w.LakeList.Find(l => l.x0 > Land.HomeFrom && l.x1 < Land.HomeTo && (l.x1 < home - 130 || l.x0 > home + 130) && l.level - l.bed >= WorldConfig.Current.lakes.minDepth - 3);
            int oil = w.DepositList.Count(d => d.liquid == Mat.Oil), water = w.DepositList.Count(d => d.liquid == Mat.Water);
            string why = (cuFar > 150 || cuDeep > 60 ? " медь" : "") + (feFar > 400 ? " железо" : "") + (coFar > 400 ? " уголь" : "") + (alFar > 600 ? " боксит" : "") + (trees < 8 ? " деревья" : "")
                + (lakes < WorldConfig.Current.lakes.count ? " озёра" : "") + (own == null ? " своё озеро" : "") + (oil == 0 || water == 0 ? " залежи" : "") + (w.LavaList.Count < WorldConfig.Current.lava.count ? " лава" : "");
            if (why != "") bad++;
            lines.Add($"seed={seed} {ores} treeCubes={trees} lakes={lakes}@{lake} own={(own == null ? "-" : $"{own.x0 - home}..{own.x1 - home}x{own.level - own.bed}")} springs={w.SpringList.Count} oil={oil} water={water} lava={w.LavaList.Count} ms={ms}{(why == "" ? "" : " BAD:" + why)}");
        }
        lines.Add($"bad={bad} of {count}");
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "seeds.txt"), lines);
    }
}
