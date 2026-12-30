using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// -radartest (-autotest 120 -untildone -fast -showui -hidedebug): the ground radar. Without the upgrade it is not given; the
/// first level looks for copper only; the arrows point at the nearest vein and the nearest rich one that are still there; a vein
/// that was dug out or ore that lies about is not taken for one; it rests, never less than 10 s. Numbers: README.md.
public partial class SandboxApp
{
    bool radarTest;
    string radarLog = "";

    IEnumerator RadarRun()
    {
        const int C = FluidSim.Cube;
        void Say(string s) => radarLog += s + " ";
        IEnumerator Shot(string name) { yield return Ticks(0.2f); ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"radar_{name}.png")); yield return null; yield return null; }
        engine = false;
        NewWorld();
        yield return Ticks(4f);
        var world = ScenePresets.World;
        int x = FluidSim.CubesW / 2, top = world.top[x];
        var from = new Vector2(x, top + 12) * C;

        var free = tools.Free;
        tools.Free = () => false;
        var up = ups.Find("radar");
        up.level = 0;
        tools.Current = PlayerTools.Tool.None;
        tools.Select(PlayerTools.Tool.Radar);
        Say($"locked={(tools.Current == PlayerTools.Tool.Radar ? 0 : 1)}");
        up.level = 1;
        tools.Select(PlayerTools.Tool.Radar);
        void Click(Vector2 at) { tools.SetMouse(at, false); tools.TestPress(at, true, true, false); tools.TestPress(at, false, false, true); }
        LookAt(new Vector2(x, top - 40) * C, 3.2f);
        tools.PickedOre = 1;                             // iron: the second level
        Say($"iron={(tools.PickedOre == 0 ? "locked" : "open")}");
        yield return Shot("list");

        IEnumerator Ask(Vector2 at, int ore)
        {
            tools.TestRadarReady();
            tools.Readings.Clear();
            tools.PickedOre = ore;
            Click(at);
            while (tools.Readings.Count > 0 && tools.Readings[0].asked > 0) yield return null;
        }
        // the nearest one by the list of the world, and how far the line is off it, degrees
        float Off(Vector2? got, int mat, bool rich, Vector2 at, int skip = 0)
        {
            var best = world.Veins.Where(v => v.mat == mat && v.rich == rich).OrderBy(v => (((Vector2)v.at + Vector2.one * 0.5f) * C - at).sqrMagnitude).Skip(skip).First();
            return got == null ? 999f : Vector2.Angle(got.Value - at, ((Vector2)best.at + Vector2.one * 0.5f) * C - at);
        }
        yield return Ask(from, 0);
        var first = tools.Readings[0];
        Say($"copper={Off(first.near, Mat.Copper, false, from):0}/{Off(first.rich, Mat.Copper, true, from):0} wait={tools.RadarWait:0}");
        yield return Ticks(1f);
        yield return Shot("lines");
        Click(from);
        Say($"early={tools.Readings.Count}");
        yield return Ticks(7f);
        int still = tools.Readings.Count;
        yield return Ticks(3f);
        Say($"shown={still}/{tools.Readings.Count}");

        // from close by the arrow ends at the first cube of the vein: cubes to it by the radar and by the map of the world
        foreach (bool rich in new[] { false, true })
        {
            var v = world.Veins.Where(cube => cube.mat == Mat.Copper && cube.rich == rich && cube.depth > 20).OrderBy(cube => Mathf.Abs(cube.at.x - x)).First();
            var near = ((Vector2)v.at + new Vector2(14.5f, 24.5f)) * C;
            Vector2 way = (((Vector2)v.at + Vector2.one * 0.5f) * C - near).normalized;
            float map = 0f;
            for (; map < 60f; map += 0.1f)
            {
                var cube = Vector2Int.FloorToInt(near / C + way * map);
                int i = cube.y * FluidSim.CubesW + cube.x;
                if (world.mats[i] == Mat.Copper && (world.flags[i] & FluidSim.FlagRich) != 0 == rich) break;
            }
            LookAt(near - new Vector2(0f, 16f) * C, 5f);
            yield return Ask(near, 0);
            var r = tools.Readings[0];
            Say($"{(rich ? "richStop" : "stop")}={(rich ? r.richStop : r.nearStop) / C:0}/{map:0}");
            yield return Ticks(1f);
            yield return Shot(rich ? "rich" : "close");
        }
        LookAt(new Vector2(x, top - 40) * C, 3.2f);

        // the nearest vein is dug out; ore and a wall of copper right beside the click are not veins
        var v0 = world.Veins.Where(v => v.mat == Mat.Copper && !v.rich).OrderBy(v => (((Vector2)v.at + Vector2.one * 0.5f) * C - from).sqrMagnitude).First();
        sim.FillRect(new RectInt((v0.at.x - 40) * C, (v0.at.y - 40) * C, 80 * C, 80 * C), Mat.Stone);
        sim.FillRect(new RectInt((x - 12) * C, (top + 1) * C, 8 * C, 3 * C), Mat.CopperOre, true);
        sim.FillRect(new RectInt((x + 6) * C, (top + 1) * C, 6 * C, 6 * C), Mat.Copper);
        yield return Ticks(0.5f);
        yield return Ask(from, 0);
        float far = tools.Readings[0].near is Vector2 now ? Vector2.Distance(now, ((Vector2)v0.at + Vector2.one * 0.5f) * C) / C : -1f;
        Say($"dug={(far > 1f ? "next" : "same")} heap={(tools.Readings[0].near is Vector2 p && p.y < top * C ? "no" : "taken")}");

        // every level opens one more and rests less
        string all = "";
        for (int l = 2; l <= PlayerTools.RadarLevels; l++)
        {
            up.level = l;
            yield return Ask(from, l - 1);
            var r = tools.Readings[0];
            all += $"{(all == "" ? "" : ",")}{(tools.PickedOre == l - 1 ? "" : "!")}{(r.near != null ? "1" : "0")}{(r.hasRich ? r.rich != null ? "1" : "0" : "")}";
        }
        Say($"levels={PlayerTools.RadarLevels} found={all} rest={PlayerTools.RadarRest(1):0}..{PlayerTools.RadarRest(PlayerTools.RadarLevels):0}");
        yield return Ticks(1f);
        yield return Shot("last");
        // lava: the line has to end in a pool that is there
        yield return Ask(from, 4);
        var pool = world.LavaList.OrderBy(l => (new Vector2((l.x0 + l.x1 + 1) * 0.5f, (l.bed + l.level) * 0.5f) * C - from).sqrMagnitude).First();
        Say($"lava={(tools.Readings[0].near is Vector2 q ? Vector2.Angle(q - from, new Vector2((pool.x0 + pool.x1 + 1) * 0.5f, (pool.bed + pool.level) * 0.5f) * C - from) : 999f):0}");
        tools.Free = free;
        Say("done");
        yield return Ticks(1.2f);
        quitFrames = 3;
    }
}
