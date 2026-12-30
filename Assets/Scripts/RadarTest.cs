// Of the first ground radar (Radar.cs).
#if OLD_RADAR
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// -radartest (-autotest 200 -untildone -fast -showui -hidedebug): the ground radar. Without the upgrade it is not given;
/// a click opens the column down to the bottom of the world and tells what is there; during the rest it refuses; the next
/// ones are wider and come sooner; the columns get dark again. Nothing in the world changes. Numbers: README.md.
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
        var pool = ScenePresets.World.LavaList.OrderBy(l => Mathf.Abs((l.x0 + l.x1) / 2 - FluidSim.CubesW / 2)).First();
        int x = (pool.x0 + pool.x1) / 2, top = ScenePresets.World.top[x];
        FluidSim.ParticleGpu[] parts = null;
        yield return Parts(p => parts = p);
        int before = parts.Count(p => p.mat != 0);

        var free = tools.Free;
        tools.Free = () => false;
        ups.Find("radar").level = 0;
        tools.Current = PlayerTools.Tool.None;
        tools.Select(PlayerTools.Tool.Radar);
        Say($"locked={(tools.Current == PlayerTools.Tool.Radar ? 0 : 1)}");
        ups.Find("radar").level = 1;
        tools.Select(PlayerTools.Tool.Radar);
        void Click(int cx) { var at = new Vector2(cx, top + 20) * C; tools.SetMouse(at, false); tools.TestPress(at, true, true, false); tools.TestPress(at, false, false, true); }
        LookAt(new Vector2(x, top - 10) * C, 5f);
        tools.SetMouse(new Vector2(x, top + 20) * C, false);
        yield return Shot("aim");
        Click(x);
        Say($"sent={tools.Scans.Count} wait={tools.RadarWait:0}");
        yield return Ticks(1.2f);
        Click(x + 30);
        Say($"early={tools.Scans.Count}");
        yield return Shot("way");
        float at0 = GameClock.Now;
        while (tools.Scans[0].low > 0f) yield return null;
        yield return Ticks(1f);
        Say($"down={GameClock.Now - at0 + 1.2f:0}s of {top} cubes");
        LookAt(new Vector2(x, top - 100) * C, 1.8f);
        yield return Shot("column");
        LookAt(new Vector2(x, (pool.level + pool.bed) / 2) * C, 7f);
        yield return Ticks(1f);
        yield return Shot("pool");
        // wider and sooner with every level
        for (int l = 2; l <= PlayerTools.RadarLevels; l++)
        {
            tools.TestRadarReady();
            ups.Find("radar").level = l;
            Click(x + 40 * (l - 1));
            var s = tools.Scans[tools.Scans.Count - 1];
            Say($"l{l}={s.x1 - s.x0 + 1}/{tools.RadarWait:0}");
        }
        yield return Ticks(20f);
        string file = Path.Combine(shotDir, "saves", "radar.fgs"), was = $"{tools.Scans.Count}/{tools.RadarWait:0}";
        yield return SaveAs(file);
        yield return LoadFrom(file);
        Say($"saved={was} loaded={tools.Scans.Count}/{tools.RadarWait:0}");
        LookAt(new Vector2(x + 80, top - 100) * C, 1.8f);
        yield return Shot("many");
        Say($"open={tools.Scans.Count}");
        yield return Ticks(70f);
        tools.Free = free;
        Say($"dark={tools.Scans.Count}");
        yield return Shot("dark");
        yield return Parts(p => parts = p);
        Say($"parts={before}>{parts.Count(p => p.mat != 0)}");
        Say("log=[" + string.Join("; ", Alerts.History.Where(e => e.kind == Alerts.Kind.Radar).Select(e => e.text)) + "] done");
    }
}
#endif
