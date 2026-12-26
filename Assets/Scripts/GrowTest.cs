using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest of the makes of the nursery and the planter and of the big drill (-growtest). `nursery`: saplings in half a
/// minute without / with current, by make. `planter`: seconds a tree took and the ash it ate: none for wood, by the upper
/// belt for copper, by the lower one for iron, iron without ash. `drill`: cubes a second of the ordinary and of the big
/// steel one, and their current. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool growTest;
    string growLog = "";

    IEnumerator GrowRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        TreeGrowth.StageSeconds = 5f;
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int cx, int cy, int w, int h, int mat) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, true);
        void See(float cx, float cy, float zoom) { ppc = zoom; camPos = new Vector2(cx * C, cy * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"grow_{name}.png"));
        void Say(string s) { growLog += (growLog == "" ? "" : " ") + s; Debug.Log("grow " + s); }
        Fill(x - 200, y - 80, 400, 76, Mat.Stone); Fill(x - 200, y - 4, 400, 4, Mat.Dirt);
        yield return null;

        // nurseries in a row, first without current, then with it
        int[] makes = { Mat.Wood, Mat.Stone, Mat.Copper, Mat.Bronze, Mat.Metal, Mat.Steel };
        var beds = makes.Select((mat, k) => machines.Add(MachineKind.Nursery, new Vector2Int(x - 190 + k * 20, y), 0, mat)).ToArray();
        // planters: saplings by one belt, ash by the other
        (int mat, bool ash)[] ways = { (Mat.Wood, true), (Mat.Copper, true), (Mat.Metal, true), (Mat.Metal, false) };
        var woods = ways.Select((w, k) => machines.Add(MachineKind.Planter, new Vector2Int(x - 30 + k * 32, y + 24), 0, w.mat)).ToArray();
        var given = new int[woods.Length]; var born = new float[woods.Length]; var took = new float[woods.Length]; var ate = new int[woods.Length];
        for (int k = 0; k < woods.Length; k++)
        {
            var o = woods[k].origin;
            LayBelt(o.x - 12, o.y, 12, 1, Mat.Copper); LayBelt(o.x - 12, o.y + 2, 12, 1, Mat.Copper);
        }
        yield return Ticks(1f);
        for (int k = 0; k < woods.Length; k++)
        {
            var o = woods[k].origin;
            int low = k == 1 ? Mat.Sapling : Mat.Ash;      // the copper one gets its ash from above, the iron one from below
            if (!ways[k].ash || k == 0) low = Mat.Sapling;
            Fill(o.x - 10, o.y + 1, 2, 1, low);
            if (ways[k].ash && k != 0) { Fill(o.x - 11, o.y + 3, 10, 1, low == Mat.Ash ? Mat.Sapling : Mat.Ash); if (low == Mat.Ash) Fill(o.x - 11, o.y + 1, 10, 1, Mat.Ash); }
        }
        // the drills: what comes up is counted and taken away every second
        var rigs = new[] { drills.Add(new Vector2Int(x + 130, y), Mat.Steel, _ => { }), drills.Add(new Vector2Int(x + 150, y), Mat.Steel, _ => { }, DrillSystem.BigW) };
        var mined = new int[2];
        var after = new int[beds.Length]; var before = new int[beds.Length];
        See(x + 20, y + 12, 6f);
        for (int half = 0; half < 2; half++)
        {
            build.Free = half == 1;
            foreach (var b in beds) b.crafted = 0;
            for (int s = 0; s < 30; s++)
            {
                foreach (var b in beds) { b.stock[Mat.Litter] = 100; b.output[Mat.Sapling] = 0; }
                yield return Ticks(1f);
                for (int k = 0; k < woods.Length; k++)
                {
                    var p = woods[k].planter;
                    if (p.stage >= 0 && born[k] == 0f) born[k] = GameClock.Now;
                    if (p.age >= 0.999f * TreeGrowth.StageSeconds * TreeGrowth.Stages && took[k] == 0f) { took[k] = GameClock.Now - born[k]; ate[k] = woods[k].byBelt - woods[k].stock[Mat.Ash] - woods[k].stock[Mat.Sapling] - p.planted - (p.sapling ? 1 : 0); }
                }
                if (half == 1)
                    for (int k = 0; k < 2; k++)
                    {
                        int i = k; var r = DrillSystem.Bowl(rigs[k].pos, rigs[k].w);
                        sim.ClearLoose(r.x, r.y, r.width, r.height, ulong.MaxValue, counts => mined[i] += counts.Sum(), () => { });
                    }
                if (s == 12) Shot(half == 0 ? "plain" : "current");
            }
            for (int k = 0; k < beds.Length; k++) (half == 0 ? before : after)[k] = beds[k].crafted;
        }
        Say("nursery=" + string.Join(",", beds.Select((b, k) => $"{before[k]}/{after[k]}")));
        Say("planter=" + string.Join(",", woods.Select((w, k) => $"{took[k]:0}s-{ate[k]}")));
        Say($"drill={mined[0] / 30f:0.0}/{mined[1] / 30f:0.0} depth={rigs[0].Depth}/{rigs[1].Depth} watts={rigs[0].Price.watts:0}/{rigs[1].Price.watts:0}");

        // the bowl of the big one empties onto belts on both sides
        int left = 0, right = 0;
        for (int side = -1; side <= 1; side += 2) { var f = DrillSystem.BeltFoot(rigs[1].pos, rigs[1].w, side); LayBelt(side > 0 ? f.x : f.x - 7, f.y, 8, side, Mat.Copper); }
        See(x + 150, y + 4, 12f);
        yield return Ticks(6f);
        Shot("bowl");
        var foot = rigs[1].Foot;
        sim.ReadBlock(foot.xMax, y, 14, 12, (mats, flags) => right = mats.Count(q => MaterialDB.IsPowder((int)q)));
        sim.ReadBlock(foot.xMin - 14, y, 14, 12, (mats, flags) => left = mats.Count(q => MaterialDB.IsPowder((int)q)));
        yield return Ticks(0.5f);
        Say($"belts={left}/{right}");

        // a dynamo in hand: every axle without one shines
        sim.Wheels.Add(new Vector2((x + 100) * C, (y + 40) * C), 24f, 6, Mat.Metal); sim.Wheels.Add(new Vector2((x + 140) * C, (y + 40) * C), 16f, 6, Mat.Metal);
        build.PlaceDynamo(new Vector2((x + 140) * C, (y + 40) * C), Mat.Metal);
        build.Select(BuildCatalog.Categories.SelectMany(c => c.items).First(i => i.kind == BuildCatalog.Kind.Dynamo));
        build.FreezeHover(new Vector2((x + 118) * C, (y + 58) * C));
        See(x + 120, y + 36, 7f);
        yield return Ticks(1f);
        Shot("dynamo");
        yield return Ticks(0.3f);
        build.Select(BuildCatalog.Categories.SelectMany(c => c.items).First(i => i.kind == BuildCatalog.Kind.BigDrill));
        build.FreezeHover(new Vector2((x + 120) * C, (y + 2) * C));
        yield return Ticks(1f);
        Shot("ghost");
        yield return Ticks(0.3f);
        build.Deselect();
        Say("done");
    }
}
