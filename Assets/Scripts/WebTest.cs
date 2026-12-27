using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// -webtest: the whole web of upgrades: what is shut at the start, what everything costs, that nothing opens early, and that
/// the levels of pumps, wells, dynamos and drills do what they say. Results: webLog in shots/log.txt, "done" last.
public partial class SandboxApp
{
    bool webTest;
    string webLog = "";

    IEnumerator WebRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        var market = machines.Market;
        void Snap(string name) => ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, $"web_{name}.png"));
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int cx, int cy, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, natural);
        Fill(x - 120, y - 200, 260, 200, Mat.Stone, true);
        ppc = 3f; camPos = new Vector2(x * C, (y + 40) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;

        // 1. what is shut at the start, and that it opens in order
        build.Free = false;
        ups.Clear(); market.Clear();
        var items = BuildCatalog.Categories.SelectMany(c => c.items).ToList();
        int shut = items.Count(i => ups.Locked(i));
        ups.Find("drill").level = ups.Find("dynamo").level = 1;        // the wooden drill and the iron rotor only
        int makes = items.Sum(i => i.options.Count(o => !ups.Locked(i) && ups.Locked(i, o.mat)));
        ups.Clear();
        build.Select(items.Find(i => i.kind == BuildCatalog.Kind.Pump));
        webLog = $"shut={shut}+{makes} pump={(build.Selected == null ? "shut" : "open")}";
        web.TestView(new Vector2(560f, 120f), 0.72f);
        ToggleWeb();
        yield return Ticks(0.4f);
        Snap("start");
        yield return Ticks(0.3f);
        market.Coins = 1000000;
        int early = 0;
        foreach (var u in ups.List) if (u.parent != null && u.parent.level < u.needs && ups.Buy(u)) early++;
        int spent = market.Spent;
        foreach (var u in ups.List) if (u.max == 1) ups.Buy(u);
        web.ForceHover = ups.Find("bore");
        yield return Ticks(0.4f);
        Snap("houses");
        yield return Ticks(0.3f);
        while (ups.List.Exists(u => ups.Buy(u))) { }
        webLog += $" early={early} houses={items.Count(i => ups.Locked(i))} makes={items.Sum(i => i.options.Count(o => ups.Locked(i, o.mat)))} total={market.Spent}={1000000 - market.Coins} left={ups.List.Count(u => !u.Maxed)}"
            + $" goods={string.Join("/", market.Demands.Select(d => $"{(d.open ? d.perMinute : 0)}x{d.price}"))}";
        web.ForceHover = null;
        yield return Ticks(0.4f);
        Snap("all");
        yield return Ticks(0.3f);
        web.TestView(new Vector2(0f, 520f), 0.72f);     // and what is below the edge of the screen
        yield return Ticks(0.4f);
        Snap("low");
        yield return Ticks(0.3f);
        ToggleWeb();

        // 2. the levels at work, against the first level
        IEnumerator Run(bool best, System.Action<string> done)
        {
            ForgetWorld(); sim.Clear(); weather.Reset();
            build.Free = true;
            if (!best) { ups.Clear(); ups.OpenAll(); } else ups.MaxAll();
            Fill(x - 120, y - 200, 260, 200, Mat.Stone, true);
            // a tank up in the air that runs down a pipe
            Fill(x - 90, y + 40, 40, 1, Mat.Stone); Fill(x - 90, y + 40, 1, 14, Mat.Stone); Fill(x - 51, y + 40, 1, 14, Mat.Stone); Fill(x - 89, y + 41, 38, 12, Mat.Water);
            build.PlacePipe(new Vector2Int(x - 70, y + 43), new Vector2Int(x - 70, y + 2), Mat.Copper);
            var well = machines.Add(MachineKind.Well, new Vector2Int(x, y), 0, Mat.Steel);
            var cell = machines.Add(MachineKind.Accumulator, new Vector2Int(x + 20, y), 0, Mat.Metal);
            var gun = machines.Add(MachineKind.Launcher, new Vector2Int(x + 50, y), 0, Mat.Stone);
            var drill = build.PlaceDrill(new Vector2Int(x + 32, y), Mat.Metal);
            yield return Ticks(3f);
            float depth = well.well.depth, moved = pipes.Pipes[0].moved;
            yield return Ticks(1f);
            float bore = well.well.depth - depth, flow = 0f;
            for (int k = 0; k < 5; k++) { yield return Ticks(1f); flow += pipes.Pipes[0].moved / FluidSim.PartPerCube / 5f; }
            yield return Ticks(20f);
            if (best) { market.Coins = 8000; market.Spend(8000); gun.stock[Mat.SteelIngot] = 14; market.Of(Mat.SteelIngot).loaded = 14; machines.Selected = gun; yield return Ticks(0.3f); }
            Snap(best ? "best" : "first");
            done($"bore={bore:0.0} flow={flow:0.0} lift={PipeSystem.Lift} room={PowerSystem.Room / 1000f:0}kJ coil={ups.Coil:0.0} drill={drills.List[0].Pace:0.0}/{drills.List[0].Depth}");
        }
        yield return Run(false, s => webLog += " | first: " + s);
        yield return Run(true, s => webLog += " | best: " + s);
        yield return Ticks(0.5f);
        webLog += " done";
    }
}
