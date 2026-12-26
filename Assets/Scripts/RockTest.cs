using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// -rocktest (-autotest 60 -fast -showui -hidedebug): the rocks of the deep. Which drill and which pick takes which, how
/// they pass heat, and a picture of each: as it lies in the ground, as a wall and as rubble. Numbers: README.md.
public partial class SandboxApp
{
    bool rockTest;
    string rockLog = "";

    IEnumerator RockRun()
    {
        const int C = FluidSim.Cube, X0 = 400, Y0 = 700;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int[] rocks = { Mat.Stone, Mat.Slate, Mat.Basalt, Mat.Granite, Mat.Quartzite, Mat.Obsidian };
        int[] metals = { Mat.Wood, Mat.Copper, Mat.Bronze, Mat.Metal, Mat.Steel };
        void Fill(int x, int y, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt((X0 + x) * C, (Y0 + y) * C, w * C, h * C), mat, natural);
        Vector2 At(float x, float y) => new Vector2(X0 + x, Y0 + y) * C;

        // the picture
        for (int i = 0; i < rocks.Length; i++)
        {
            int x = i * 26;
            Fill(x, 0, 24, 22, rocks[i], true);
            Fill(x, 26, 24, 2, Mat.Stone);
            Fill(x, 28, 8, 8, rocks[i]);
            Fill(x + 10, 28, 12, 5, MaterialDB.LooseOf[rocks[i]], true);
        }
        LookAt(At(78, 18), 5f);
        yield return Ticks(1.5f);
        ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "rock_all.png"));
        yield return null;
        LookAt(At(90, 14), 12f);
        yield return Ticks(0.3f);
        ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "rock_near.png"));
        yield return null;

        // the pick: what has been learnt decides
        build.Free = false;
        tools.Select(PlayerTools.Tool.Mine);
        LookAt(At(78, 18), 5f);
        string pick = "";
        int spotAt = 2;
        foreach (string node in new[] { null, "bronze", "iron", "steel" })
        {
            if (node != null) ups.Find(node).level = 1;
            spotAt += 5;
            for (int i = 0; i < rocks.Length; i++)
            {
                var spot = At(i * 26 + spotAt, 21.5f);
                tools.TestClick(spot);
                yield return Ticks(0.25f);
                pick += tools.TestDamage(spot) > 0 ? "1" : "0";
            }
            pick += " ";
        }
        tools.Select(PlayerTools.Tool.None);
        build.Free = true;

        // drills: every one on every rock
        var rigs = new DrillSystem.Drill[rocks.Length, metals.Length];
        for (int i = 0; i < rocks.Length; i++)
            for (int k = 0; k < metals.Length; k++)
            {
                Fill(i * 60 + k * 11, 80, 9, 12, rocks[i], true);
                rigs[i, k] = drills.Add(new Vector2Int(X0 + i * 60 + k * 11 + 2, Y0 + 92), metals[k], _ => { });
            }
        // walls four cubes thick, one side kept at 1300 degrees; basalt melts at 1150, so nothing is asked of it
        for (int i = 0; i < rocks.Length; i++) { Fill(i * 40, 140, 6, 6, Mat.Steel); Fill(i * 40 + 6, 140, 4, 6, rocks[i]); }
        const float Seconds = 30f;
        for (double until = GameClock.Exact + Seconds; GameClock.Exact < until;)
        {
            for (int i = 0; i < rocks.Length; i++) sim.Ignite(At(i * 40 + 3, 143), 1.9f * C, rocks[i] == Mat.Basalt ? 1000f : 1300f, 20000f);
            yield return null;
        }
        var back = new float[rocks.Length];
        int left = rocks.Length;
        for (int i = 0; i < rocks.Length; i++) { int k = i; sim.ReadCellTemp((X0 + i * 40 + 9) * C, (Y0 + 143) * C, v => { back[k] = v; left--; }); }
        while (left > 0) yield return null;
        string dig = string.Join(" ", rocks.Select((m, i) => MaterialDB.Ids[m] + "=" + string.Concat(Enumerable.Range(0, metals.Length).Select(k => rigs[i, k].stuck == null ? "1" : "0"))));
        // lightning into a wall of each
        for (int i = 0; i < rocks.Length; i++) sim.Ignite(At(i * 26 + 4, 35), WorldConfig.Current.rain.storm.radius, WorldConfig.Current.rain.storm.degrees, WorldConfig.Current.rain.storm.heat);
        yield return Ticks(1f);
        var stands = new int[rocks.Length];
        left = rocks.Length;
        for (int i = 0; i < rocks.Length; i++) { int k = i; sim.ReadBlock(X0 + i * 26, Y0 + 28, 8, 8, (mats, _) => { stands[k] = mats.Count(m => m == rocks[k]); left--; }); }
        while (left > 0) yield return null;
        rockLog = $"drills=({dig}) pick=({pick.Trim()}) behind=({string.Join(" ", rocks.Select((m, i) => $"{MaterialDB.Ids[m]}:{back[i]:0}"))}) lightning=({string.Join("/", stands)}) needs=[{rigs[3, 1].stuck}] done";
        autotestSeconds = Mathf.Min(autotestSeconds, Time.timeSinceLevelLoad + 2f);
    }
}
