using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotests of three machines: mirrors (-suntest), the cooler (-cooltest), the gate (-gatetest).
/// What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool sunTest, coolTest, gateTest;
    string sunLog = "", coolLog = "", gateLog = "";

    void DevFill(int cx, int cy, int w, int h, int mat) { const int C = FluidSim.Cube; sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, MaterialDB.IsPowder(mat)); }
    void DevSee(float cx, float cy, float zoom) { ppc = zoom; camPos = new Vector2(cx, cy) * FluidSim.Cube - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }
    static RectInt DevAt(int cx, int cy, int w, int h) => new RectInt(cx - LogiAt.x, cy - LogiAt.y, w, h);
    /// An open vessel with `deep` rows of water in it; x, y: its inside.
    void Tank(int x, int y, int w, int deep, int mat, int liquid = Mat.Water)
    {
        DevFill(x - 1, y - 1, w + 2, 1, mat); DevFill(x - 1, y, 1, deep + 3, mat); DevFill(x + w, y, 1, deep + 3, mat);
        DevFill(x, y, w, deep, liquid);
    }

    /// Mean temperature of the cubes of a block.
    IEnumerator MeanT(int cx, int cy, int w, int h, System.Action<float> done)
    {
        float sum = 0; int n = 0, asked = 0;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++) { asked++; sim.ReadCellTemp((cx + x) * FluidSim.Cube + 1, (cy + y) * FluidSim.Cube + 1, t => { sum += t; n++; }); }
        for (int k = 0; k < 60 && n < asked; k++) yield return null;
        done(sum / Mathf.Max(1, n));
    }

    IEnumerator WetIn(RectInt r, System.Action<int> got) => LookAt(r, at =>
    {
        int n = 0;
        foreach (var q in r.allPositionsWithin) if ((at(q.x, q.y).Item2 & FluidSim.BlockWet) != 0) n++;
        got(n);
    });

    IEnumerator SunRun()
    {
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY;
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"sun_{name}.png"));
        DevFill(x - 200, y - 6, 400, 6, Mat.Stone);
        yield return null;
        Machine Put(int cx, int cy, Vector2? aim) { var m = machines.Add(MachineKind.Mirrors, new Vector2Int(cx, cy), 0, Mat.Glass); if (aim != null) machines.AimAt(m, aim.Value); return m; }

        // four at a small boiler: stone with a copper bottom, a lid with a gap; and one at a wall
        { var g = System.Environment.GetCommandLineArgs(); int i = System.Array.IndexOf(g, "-mirrorheat"); if (i > 0) MachineSystem.MirrorHeat = float.Parse(g[i + 1], System.Globalization.CultureInfo.InvariantCulture); }
        Tank(x - 4, y + 20, 8, 5, Mat.Stone);
        DevFill(x - 4, y + 19, 8, 1, 0); DevFill(x - 4, y + 19, 8, 1, Mat.Copper); DevFill(x - 4, y + 28, 7, 1, Mat.Stone);
        var spot = new Vector2(x + 0.5f, y + 19.5f);
        var four = new Machine[4];
        int[] at = { -62, -34, 10, 38 };
        for (int k = 0; k < 4; k++) four[k] = Put(x + at[k], y, k == 0 ? spot : (Vector2?)null);       // the others copy the first
        DevFill(x + 120, y, 2, 20, Mat.Copper);
        var one = Put(x + 90, y, new Vector2(x + 120.5f, y + 14.5f));
        DevSee(x, y + 16, 5.5f);
        float water = 0;
        for (int k = 1; k <= 6; k++)
        {
            yield return Ticks(20f);
            yield return MeanT(x - 4, y + 20, 8, 5, t => water = t);
            sunLog += (k == 1 ? "water=" : "/") + $"{water:0}";
            float under = 0; int wet = 0;
            yield return MeanT(x - 1, y + 20, 3, 1, t => under = t);
            yield return WetIn(DevAt(x - 4, y + 20, 8, 5), n => wet = n);
            sunLog += $":{under:0}:{wet}";
            if (k == 2) { machines.Selected = four[1]; yield return null; yield return null; Shot("four"); yield return null; machines.Selected = null; }
        }
        sunLog += $" spot={four[0].mirrors.temp:0}<{four[0].mirrors.Limit:0} lit={four[0].mirrors.Lit} one={one.mirrors.temp:0}<{one.mirrors.Limit:0}";

        // shade: stone over a half, glass over all of it, an array over an array, something in the way of the light
        DevFill(x + 90, y + 12, 12, 1, Mat.Stone);
        yield return Ticks(1f);
        sunLog += $" half={one.mirrors.Lit}";
        DevFill(x + 90, y + 12, 12, 1, 0); DevFill(x + 88, y + 12, 30, 1, Mat.Glass);
        yield return Ticks(1f);
        sunLog += $" glass={one.mirrors.Lit}:{MaterialDB.Names[one.mirrors.mat]}";
        DevFill(x + 116, y, 1, 20, Mat.Stone); 
        yield return Ticks(1f);
        sunLog += $" way={MaterialDB.Names[one.mirrors.mat]}";
        var up = Put(x + 90, y + 20, new Vector2(x + 120.5f, y + 14.5f));
        yield return Ticks(1f);
        sunLog += $" under={one.mirrors.Lit} up={up.mirrors.Lit}";
        DevSee(x + 104, y + 14, 8f);
        yield return null; yield return null;
        Shot("shade");
        yield return null;
        machines.Shade = () => new Vector2((x - 100) * 2f, (x - 30) * 2f);
        yield return Ticks(1f);
        sunLog += $" cloud={four[0].mirrors.Lit}/{four[1].mirrors.Lit}/{four[2].mirrors.Lit} done";
    }

    /// -suntest boil [arrays] [wide] [deep]: a boiler the way a player builds it. The arrays stand higher and look through its
    /// glass wall and the water at the copper bottom; the lid has a chimney.
    IEnumerator SunBoil(int arrays, int wide, int deep, bool dries = true)
    {
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY;
        { var g = System.Environment.GetCommandLineArgs(); int i = System.Array.IndexOf(g, "-mirrorheat"); if (i > 0) MachineSystem.MirrorHeat = float.Parse(g[i + 1], System.Globalization.CultureInfo.InvariantCulture); }
        int tall = deep + 8;
        DevFill(x - 200, y - 6, 400, 5, Mat.Stone);
        DevFill(x - 2, y - 1, wide + 4, 1, Mat.Copper);
        DevFill(x - 2, y, 2, tall, Mat.Glass); DevFill(x + wide, y, 2, tall, Mat.Stone);
        DevFill(x - 2, y + tall, wide - 2, 2, Mat.Stone);                    // the lid: a gap of 4 at the right for the steam
        DevFill(x + wide - 5, y + tall + 2, 1, 14, Mat.Stone); DevFill(x + wide, y + tall, 1, 16, Mat.Stone);
        yield return null;
        DevFill(x, y, wide, deep, Mat.Water);
        var list = new List<Machine>();
        for (int k = 0; k < arrays; k++)
        {
            int mx = x - 34 - 26 * k, my = y + 14 + 3 * k;
            DevFill(mx, my - 2, 24, 2, Mat.Glass);                          // what holds them must not shade them
            var m = machines.Add(MachineKind.Mirrors, new Vector2Int(mx, my), 0, Mat.Glass);
            machines.AimAt(m, new Vector2(x + wide * 0.4f, y - 0.5f));
            list.Add(m);
        }
        DevSee(x - 40, y + 20, 4.2f);
        if (!dries) sim.SetMatField(Mat.Water, nameof(MatProps.evaporate), 0f);
        FluidSim.ParticleGpu[] now = null;
        int most = 0;
        sunLog = $"boil {arrays}x {wide}x{deep}:";
        for (int k = 0; k <= 20; k++)
        {
            yield return Parts(p => now = p);
            var water = now.Where(p => p.mat == Mat.Water && p.pos.y > y * FluidSim.Cube && p.pos.x > x * FluidSim.Cube && p.pos.x < (x + wide) * FluidSim.Cube).ToArray();
            int steam = now.Count(p => p.mat == Mat.Steam);
            most = Mathf.Max(most, steam);
            float under = 0;
            yield return MeanT(x, y - 1, wide, 1, t => under = t);
            sunLog += $" {(water.Length > 0 ? water.Average(p => p.temp) : 0f):0}/{under:0}:{water.Length / FluidSim.PartPerCube:0}+{steam}" + (now.Count(p => p.mat == Mat.Water) - water.Length is int o && o > 20 ? $"(out{o / FluidSim.PartPerCube:0})" : "");
            if (k == 6 || k == 12) ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"boil_{k}.png"));
            yield return Ticks(10f);
        }
        // where the light of each group ends, from the left end of the bottom
        sunLog += " hits=" + string.Join("|", list.Select(m => string.Join(",", m.mirrors.hit.Select(h => h < 0 ? "-" : $"{h % FluidSim.CubesW - x}:{h / FluidSim.CubesW - y + 1}"))));
        sunLog += $" spot={list[0].mirrors.temp:0}<{list[0].mirrors.Limit:0} lit={list.Sum(m => m.mirrors.Lit)} steam={most} done";
    }

    IEnumerator CoolRun()
    {
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY;
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"cool_{name}.png"));
        DevFill(x - 100, y - 6, 200, 6, Mat.Stone);
        yield return null;
        // a cooler stands between two vessels: iron, steel, and one without current
        build.Free = true;
        var list = new Machine[3];
        for (int k = 0; k < 3; k++)
        {
            int cx = x - 40 + k * 34;
            DevFill(cx - 10, y, 24, 2, Mat.Stone);
            // the case is the wall between them
            DevFill(cx - 9, y + 2, 1, 10, Mat.Stone); DevFill(cx + 12, y + 2, 1, 10, Mat.Stone);
            list[k] = machines.Add(MachineKind.CoolerSide, new Vector2Int(cx, y + 2), 0, k == 1 ? Mat.Steel : Mat.Metal);
            list[k].Off = k == 2;
            yield return Ticks(0.2f);
            DevFill(cx - 8, y + 2, 8, 8, Mat.Water); DevFill(cx + 4, y + 2, 8, 8, Mat.Water);
        }
        DevSee(x, y + 8, 9f);
        for (int s = 0; s < 3; s++)
        {
            yield return Ticks(15f);
            for (int k = 0; k < 3; k++)
            {
                float a = 0, b = 0;
                int cx = x - 40 + k * 34;
                yield return MeanT(cx - 8, y + 3, 8, 6, t => a = t);
                yield return MeanT(cx + 4, y + 3, 8, 6, t => b = t);
                coolLog += $"{(k == 0 ? s == 0 ? "" : " | " : ",")}{a:0}>{b:0}";
            }
            if (s == 1) { machines.Selected = list[0]; yield return null; yield return null; Shot("tanks"); yield return null; machines.Selected = null; }
        }
        coolLog += $" plates={list[0].cooler.cold:0}/{list[0].cooler.hot:0},{list[1].cooler.cold:0}/{list[1].cooler.hot:0} moved={list[0].cooler.moved:0}/{list[1].cooler.moved:0}";
        // lying, cold side down on a hot stone, and without anything to give its heat to but the air
        var lying = machines.Add(MachineKind.Cooler, new Vector2Int(x - 4, y + 30), 0, Mat.Metal);
        DevFill(x - 4, y + 28, 8, 2, Mat.Stone);
        yield return Ticks(20f);
        float rock = 0;
        yield return MeanT(x - 4, y + 28, 8, 2, t => rock = t);
        coolLog += $" stone={rock:0} air={lying.cooler.hot:0}";
        DevSee(x, y + 30, 20f);
        yield return null; yield return null;
        Shot("lying");
        yield return null;
        coolLog += " done";
    }

    IEnumerator GateRun()
    {
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY;
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"gate_{name}.png"));
        DevFill(x - 100, y - 6, 200, 6, Mat.Stone);
        yield return null;
        Machine Put(int cx, int cy, int dir, int len, int mat) => machines.Add(MachineKind.Gate, new Vector2Int(cx, cy), MachineSystem.GateTurn(dir, len), mat);
        int n = 0;

        // 1: a lid over a pit; sand poured on it lies there, then falls in
        DevFill(x - 60, y, 1, 14, Mat.Stone); DevFill(x - 49, y, 1, 10, Mat.Stone); 
        var lid = Put(x - 49, y + 10, 1, 10, Mat.Stone);
        // 2: against a wall: it stops
        var wall = Put(x - 30, y + 4, 3, 12, Mat.Copper);
        DevFill(x - 18, y, 1, 14, Mat.Stone);
        // 3: along the ground through a heap: shoves it on
        DevFill(x + 6, y, 6, 5, Mat.Gravel);
        var plough = Put(x, y - 1 + 1, 3, 16, Mat.Metal);
        // 4: down into a heap in a box, 5: up under a load
        DevFill(x + 38, y, 1, 8, Mat.Stone); DevFill(x + 49, y, 1, 8, Mat.Stone); DevFill(x + 39, y, 10, 4, Mat.Sand);
        var down = Put(x + 42, y + 12, 0, 11, Mat.Bronze);
        var lift = Put(x + 60, y, 2, 10, Mat.Steel);
        yield return Ticks(0.3f);
        DevFill(x + 60, y + 4, 1, 20, Mat.Stone); DevFill(x + 63, y + 4, 1, 20, Mat.Stone); DevFill(x + 61, y + 4, 2, 3, Mat.Gravel);
        // 6: a dam: water behind a bolt that closes the way out
        DevFill(x + 74, y, 1, 14, Mat.Stone); DevFill(x + 74, y + 13, 12, 1, Mat.Stone); DevFill(x + 85, y + 2, 1, 11, Mat.Stone);
        var dam = Put(x + 90, y, 1, 12, Mat.Stone);
        DevSee(x + 14, y + 12, 5.2f);
        foreach (var g in new[] { lid, wall, plough, down, lift }) g.gate.want = 24;
        dam.gate.want = 5;
        yield return Ticks(2f);
        DevFill(x + 75, y, 10, 8, Mat.Water);
        DevFill(x - 57, y + 13, 6, 4, Mat.Sand);
        yield return Ticks(2.5f);
        machines.Selected = plough;
        yield return null; yield return null;
        Shot("out");
        yield return null;
        machines.Selected = null;
        gateLog += $"ext={lid.gate.ext},{wall.gate.ext}{(wall.gate.stuck ? "!" : "")},{plough.gate.ext},{down.gate.ext}{(down.gate.stuck ? "!" : "")},{lift.gate.ext},{dam.gate.ext}";
        yield return CountIn(DevAt(x - 59, y, 10, 11), (c, f) => c == Mat.Sand, k => n = k); gateLog += $" pit={n}";
        yield return CountIn(DevAt(x - 59, y + 11, 10, 12), (c, f) => c == Mat.Sand, k => n = k); gateLog += $"/{n}";
        yield return CountIn(DevAt(x, y, 38, 12), (c, f) => c == Mat.Gravel, k => n = k); gateLog += $" heap={n}";
        yield return CountIn(DevAt(x + 39, y, 10, 14), (c, f) => c == Mat.Sand, k => n = k); gateLog += $" box={n}";
        yield return CountIn(DevAt(x + 55, y + 12, 14, 20), (c, f) => c == Mat.Gravel, k => n = k); gateLog += $" lifted={n}";
        yield return WetIn(DevAt(x + 75, y, 10, 12), k => n = k); gateLog += $" dam={n}";

        // back in: the sand falls through, the water runs out
        foreach (var g in new[] { lid, wall, plough, down, lift, dam }) g.gate.want = 0;
        yield return Ticks(4f);
        Shot("in");
        gateLog += $" back={lid.gate.ext + wall.gate.ext + plough.gate.ext + down.gate.ext + lift.gate.ext + dam.gate.ext}";
        yield return CountIn(DevAt(x - 59, y, 10, 11), (c, f) => c == Mat.Sand, k => n = k); gateLog += $" pit={n}";
        yield return WetIn(DevAt(x + 75, y, 10, 12), k => n = k); gateLog += $" dam={n}";
        // by the mouse, then taken down half way out: nothing of it is left
        machines.StartDrag(wall, new Vector2(x - 26, y + 6) * 2f);
        machines.Drag(new Vector2(x - 21.2f, y + 6) * 2f);
        bool click = machines.EndDrag();
        yield return Ticks(1.5f);
        gateLog += $" drag={wall.gate.ext}{(click ? "?" : "")}";
        machines.Remove(wall, true);
        yield return Ticks(0.3f);
        yield return CountIn(DevAt(x - 30, y + 3, 12, 6), (c, f) => c != 0, k => n = k);
        gateLog += $" left={n} done";
    }
}
