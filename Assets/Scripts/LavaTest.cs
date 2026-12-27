using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// -lavatest (-autotest 200 -untildone -fast -showui -hidedebug): lava and what is hot. The pools of a new world stay liquid,
/// stay where they are and sleep; the hook takes no liquid hotter than 100 C without its upgrade; pipes, pumps, taps and the
/// rods of a well melt in lava, while hot oil does them no harm. Numbers: README.md.
public partial class SandboxApp
{
    bool lavaTest;
    string lavaLog = "";

    IEnumerator LavaRun()
    {
        const int C = FluidSim.Cube;
        void Say(string s) => lavaLog += s + " ";
        IEnumerator Shot(string name) { yield return Ticks(0.2f); ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"lava_{name}.png")); yield return null; yield return null; }
        engine = false;
        NewWorld();
        yield return Ticks(4f);
        // the pools of the world
        var pools = ScenePresets.World.LavaList;
        FluidSim.ParticleGpu[] parts = null;
        string Pools()
        {
            var lava = parts.Where(p => p.mat == Mat.Lava).ToArray();
            int outside = lava.Count(p => !pools.Exists(l => p.pos.x >= l.x0 * C && p.pos.x < (l.x1 + 1) * C && p.pos.y >= l.bed * C && p.pos.y < (l.level + 12) * C));
            return $"{lava.Length}+{parts.Count(p => p.mat == Mat.Slag)},{(lava.Length > 0 ? lava.Average(p => p.temp) : 0f):0},out{outside}";
        }
        yield return Parts(p => parts = p);
        string first = Pools();
        yield return Ticks(20f);
        yield return Parts(p => parts = p);
        Say($"pools={pools.Count} {first}>{Pools()} tiles={sim.ActiveTileCount} alive={parts.Count(p => p.mat != 0)}");
        // a loaded world keeps them hot as well
        string file = Path.Combine(shotDir, "saves", "lava.fgs");
        yield return SaveAs(file);
        yield return LoadFrom(file);
        yield return Ticks(15f);
        yield return Parts(p => parts = p);
        Say($"loaded={Pools()} tiles={sim.ActiveTileCount}");
        var pool = pools[pools.Count / 2];
        build.Free = true;
        // a shaft down to it, to see it
        int px = (pool.x0 + pool.x1) / 2;
        LookAt(new Vector2(px, pool.level) * C, 7f);
        sim.FillRect(new RectInt((px - 2) * C, pool.level * C, 4 * C, 60 * C), 0);
        yield return Ticks(1f);
        yield return Shot("pool");

        // a bench: a basin with lava, one with hot oil
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int cx, int cy, int w, int h, int mat, float? temp = null) => sim.FillRect(new RectInt((x + cx) * C, (y + cy) * C, w * C, h * C), mat, false, temp);
        Fill(-140, -10, 280, 10, Mat.Stone);
        void Basin(int cx, int liquid, float? temp = null) { Fill(cx, 0, 2, 20, Mat.Stone); Fill(cx + 26, 0, 2, 20, Mat.Stone); Fill(cx + 2, 0, 24, 12, liquid, temp); }
        Basin(-100, Mat.Lava); Basin(-50, Mat.Lava); Basin(0, Mat.Oil, 300f); Basin(60, Mat.Lava);
        DevSee(x - 10, y + 16, 3f);
        yield return Ticks(1f);
        // the hook
        ups.OpenAll();
        ups.Find("hot").level = 0;
        IEnumerator Hook(string name, int cx, int cy)
        {
            var at = new Vector2(x + cx, y + cy) * C;
            tools.Current = PlayerTools.Tool.Grab;
            filming = true;              // the probe goes where the test wants it, and the real mouse is not listened to
            filmMouse = at;
            yield return Ticks(0.3f);
            tools.TestPress(at, true, true, false);
            for (int k = 0; k < 20; k++) { tools.TestPress(at, false, true, false); yield return null; }
            Say($"{name}={(tools.Held > 0 ? 1 : 0)}");
            tools.TestPress(at, false, false, true);
            filming = false;
            yield return Ticks(1f);
        }
        yield return Hook("lavaNo", 74, 6);
        yield return Hook("oilNo", 14, 6);
        ups.Find("hot").level = 1;
        yield return Hook("lavaYes", 74, 6);
        filmMouse = null;
        // pipes: a copper one with a pump out of the lava, an iron one through it, a copper one in the hot oil
        PipeSystem.Pipe Way(int ax, int ay, int bx, int by, int mat) => build.PlacePipe(new Vector2Int(x + ax, y + ay), new Vector2Int(x + bx, y + by), mat) is var p ? pipes.PipeOver(new Vector2Int(x + ax, y + ay)) : null;
        Way(-87, 4, -87, 44, Mat.Copper);
        build.PlacePump(new Vector2Int(x - 87, y + 8));
        Way(-54, 6, -20, 6, Mat.Metal);
        Way(14, 4, 14, 44, Mat.Copper);
        build.PlacePump(new Vector2Int(x + 14, y + 24));
        float Length() => pipes.Pipes.Sum(p => p.Len);
        float all = Length();
        yield return Ticks(1.2f);
        yield return Shot("pipes");
        yield return Ticks(8f);
        Say($"pipes={all:0}>{Length():0} pumps=2>{pipes.Pumps.Count} melted={pipes.Melted} left={string.Join("/", pipes.Pipes.Select(p => $"{MaterialDB.Names[p.mat]}{p.Len:0}"))}");
        yield return Shot("melted");
        // a well over the last basin
        var well = machines.Add(MachineKind.Well, new Vector2Int(x + 71, y + 22), 0, Mat.Steel);
        machines.WellHaste = 20f;
        for (int k = 0; k < 40 && well.well.drilling; k++) yield return Ticks(0.25f);
        machines.WellHaste = 1f;
        yield return Shot("well");
        Say($"well={well.well.depth:0} drilling={(well.well.drilling ? 1 : 0)}");
        Say("log=[" + string.Join("; ", Alerts.History.Select(e => e.text + (e.times > 1 ? $" ×{e.times}" : ""))) + "] done");
    }
}
