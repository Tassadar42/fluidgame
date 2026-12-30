using System.Collections;
using System.Linq;
using UnityEngine;

/// -alarmtest [melt]: what must not raise the fire alarm (that of melting) and what must. -floodtest: goods afloat over belts. Results: watchLog in
/// shots/log.txt, "done" last.
public partial class SandboxApp
{
    bool alarmTest, alarmMelt, floodTest;
    string watchLog = "";

    IEnumerator AlarmRun()
    {
        const int C = FluidSim.Cube, X0 = 700, Y0 = 700;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;
        var logi = BuildCatalog.Categories[6].items;
        void Say(string s) { watchLog += (watchLog == "" ? "" : " ") + s; Debug.Log("watch " + s); }
        void Fill(int x, int y, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt((X0 + x) * C, (Y0 + y) * C, w * C, h * C), mat, natural || MaterialDB.IsPowder(mat));
        Vector2 At(float x, float y) => new Vector2(X0 + x, Y0 + y) * C;
        void Burn(float x, float y, float r = 9f) { for (int k = 0; k < 14; k++) sim.Ignite(At(x, y), r); }
        Fill(-100, -10, 900, 10, Mat.Stone, true);

        if (alarmMelt) { yield return MeltAlarm(); yield break; }

        // 1. a stove full of coal, a burning tree, a burner under a block of iron
        Fill(0, 0, 20, 2, Mat.Stone); Fill(0, 2, 2, 12, Mat.Stone); Fill(18, 2, 2, 12, Mat.Stone);
        Fill(2, 2, 16, 4, Mat.CoalLump);
        foreach (var c in TreeGrowth.Shape(4, 3)) Fill(50 + c.Key.x, c.Key.y, 1, 1, c.Value, true);
        var burner = machines.Add(MachineKind.Burner, new Vector2Int(X0 + 100, Y0), 0, Mat.Stone);
        burner.fluids[0].tank.Put(Mat.Mazut, 60, 20f);
        Fill(98, MachineSystem.CubesOf(MachineKind.Burner).y + 3, 24, 3, Mat.Metal);
        LookAt(At(60, 25), 4f);
        yield return Ticks(2f);
        for (int k = 0; k < 14; k++) sim.Ignite(At(10, 6), 14f, 1100f, 500f);       // coal takes more than a torch
        Burn(50, 3, 14f);
        yield return Ticks(6f);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "alarm_quiet.png"));
        Say($"quiet={watch.Fires} coal={sim.MatMaxT[Mat.CoalLump]:0} tree={sim.MatMaxT[Mat.Wood]:0} burner={burner.burner.level:0.00} log={Alerts.History.Count(e => e.kind == Alerts.Kind.Fire)}");
        machines.Clear(); sim.Clear();
        Fill(-100, -10, 900, 10, Mat.Stone, true);

        // 2. a wall, a belt and a storage, far from each other and one after the other, at x3
        Fill(0, 0, 4, 16, Mat.Wood);
        build.PlaceRun(new Run { a = new Vector2Int(X0 + 250, Y0 + 5), dx = 1, slope = 0, len = 16, flow = 1 }, logi[0], Mat.Wood);
        machines.Add(MachineKind.Storage, new Vector2Int(X0 + 500, Y0), 0, Mat.Wood);
        yield return Ticks(11f);
        foreach (var (name, x, y) in new[] { ("wall", 1.5f, 2f), ("belt", 256f, 5.5f), ("storage", 501f, 2f) })
        {
            LookAt(At(x + (name == "belt" ? 400 : 12), 20), 4f);       // the belt burns out of sight
            GameClock.Speed = 3;
            yield return Ticks(1.5f);
            int fires = watch.Fires, slowed = watch.Slowed, sounds = Alerts.Sounds, frame = Time.frameCount;
            Burn(x, y);
            while (!Alerts.Live(Alerts.FireKey) && Time.frameCount - frame < 600) yield return null;
            float late = (Time.frameCount - frame) / 60f;
            int speed = GameClock.Speed;
            yield return Ticks(0.6f);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, $"alarm_{name}.png"));
            var e = Alerts.History.FindLast(q => q.key == Alerts.FireKey);
            GameClock.Speed = 3;
            yield return Ticks(8f);
            Say($"{name}: late={late:0.00} speed={speed}>{GameClock.Speed} fires={watch.Fires - fires} slowed={watch.Slowed - slowed} sound={(Alerts.Sounds > sounds ? 1 : 0)} \"{e?.Text}\"");
            Fill((int)x - 20, 0, 60, 60, 0);
            yield return Ticks(5f);
            Say($"out={(Alerts.Live(Alerts.FireKey) ? 0 : 1)}");
        }
        GameClock.Speed = 1;
        Say("done");
    }

    IEnumerator MeltAlarm()
    {
        const int C = FluidSim.Cube, X0 = 700, Y0 = 700;
        var logi = BuildCatalog.Categories[6].items;
        void Say(string s) { watchLog += (watchLog == "" ? "" : " ") + s; Debug.Log("watch " + s); }
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((X0 + x) * C, (Y0 + y) * C, w * C, h * C), mat, false);
        Vector2 At(float x, float y) => new Vector2(X0 + x, Y0 + y) * C;
        // the same as with fire, of metal; before it a wall that is hot, but far from melting
        Fill(0, 0, 4, 16, Mat.Metal);
        build.PlaceRun(new Run { a = new Vector2Int(X0 + 250, Y0 + 5), dx = 1, slope = 0, len = 16, flow = 1 }, logi[0], Mat.Copper);
        machines.Add(MachineKind.Storage, new Vector2Int(X0 + 500, Y0), 0, Mat.Copper);
        sim.Wheels.Add(At(620, 12), 16f, 6, Mat.Copper);
        yield return Ticks(1.5f);
        int early = watch.Melts;
        for (int k = 0; k < 14; k++) sim.Ignite(At(2, 4), 9f, 1200f, 500f);
        yield return Ticks(3f);
        Say($"warm={watch.Melts - early}:{sim.MatMaxT[Mat.Metal]:0}");
        foreach (var (name, x, y, temp) in new[] { ("wall", 1.5f, 6f, 2200f), ("belt", 256f, 5.5f, 1500f), ("storage", 501f, 4f, 1500f), ("wheel", 620f, 12f, 1700f) })
        {
            LookAt(At(x + (name == "belt" ? 400 : 12), 20), 4f);
            GameClock.Speed = 3;
            yield return Ticks(1.5f);
            int melts = watch.Melts, slowed = watch.Slowed, seen = Alerts.History.Count, frame = Time.frameCount;
            if (name == "wheel") Fill(608, 12, 24, 14, Mat.MoltenMetal);
            while (watch.Melts == melts && Time.frameCount - frame < 900) { sim.Ignite(At(x, y), name == "wheel" ? 16f : 9f, temp, 400f); yield return null; }
            float late = (Time.frameCount - frame) / 60f;
            int speed = GameClock.Speed;
            yield return Ticks(0.6f);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, $"melt_{name}.png"));
            string rows = string.Join("; ", Alerts.History.Skip(seen).Select(q => q.Text));
            GameClock.Speed = 3;
            yield return Ticks(4f);
            Say($"melt_{name}: late={late:0.0} speed={speed}>{GameClock.Speed} times={watch.Melts - melts} slowed={watch.Slowed - slowed} \"{rows}\"");
            Fill((int)x - 20, 0, 60, 60, 0);
            yield return Ticks(5f);
            Say($"over={(Alerts.Live("melts") ? 0 : 1)}");
        }
        GameClock.Speed = 1;
        Say("done");
    }

    IEnumerator FloodRun()
    {
        const int C = FluidSim.Cube, X0 = 700, Y0 = 700, Step = 140;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;
        var logi = BuildCatalog.Categories[6].items;
        void Say(string s) { watchLog += (watchLog == "" ? "" : " ") + s; Debug.Log("watch " + s); }
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((X0 + x) * C, (Y0 + y) * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        void Belt(int x, int y, int len, int up = 0) => build.PlaceRun(new Run { a = new Vector2Int(X0 + x, Y0 + y), dx = 1, slope = up, len = len, flow = 1 }, logi[up == 0 ? 0 : 1], Mat.Metal);
        // basins 24 wide with a belt for a floor: what is in them
        string[] names = { "logs", "planks", "litter", "water", "jam", "pond", "inlet" };
        for (int k = 0; k < names.Length; k++)
        {
            int x = k * Step;
            if (names[k] == "inlet")        // a slope down to the inlet of a storage that takes nothing
            {
                foreach (var p in machines.Add(MachineKind.Storage, new Vector2Int(X0 + x + 18, Y0 + 1), 0, Mat.Stone).ports) p.mask = 0;
                Belt(x + 3, 23, 11, -1); Belt(x + 14, 13, 4);
                continue;
            }
            Fill(x, 0, 24, 1, Mat.Stone); Fill(x, 1, 1, 9, Mat.Stone); Fill(x + 23, 1, 1, 9, Mat.Stone);
            if (names[k] == "pond") Fill(x + 1, 1, 22, 1, Mat.Stone); else Belt(x + 1, 1, 22);
        }
        yield return Ticks(1.5f);
        for (int k = 0; k < names.Length; k++)
        {
            int x = k * Step, goods = names[k] == "planks" ? Mat.Planks : names[k] == "litter" ? Mat.Litter : Mat.Logs;
            if (names[k] == "inlet") { Fill(x + 14, 14, 4, 4, Mat.Water); Fill(x + 14, 18, 4, 2, goods); continue; }
            if (names[k] != "jam") Fill(x + 1, 2, 22, 3, Mat.Water);
            if (names[k] != "water") Fill(x + 4, 6, 14, 1, goods);
        }
        LookAt(new Vector2(X0 + 12, Y0 + 20) * C, 6f);
        GameClock.Speed = 3;
        yield return Ticks(6f);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "flood_basin.png"));
        string Zones() => string.Join(",", names.Where((n, k) => sim.Afloat.Exists(s => s.box.xMax > X0 + k * Step && s.box.x < X0 + k * Step + 40)));
        Say($"afloat={Zones()}");
        LookAt(new Vector2(X0 + 6 * Step + 14, Y0 + 14) * C, 8f);
        yield return Ticks(0.5f);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "flood_inlet.png"));
        Fill(6 * Step, 0, 40, 60, 0);        // its own place would spoil the count
        machines.Clear();
        yield return Ticks(18f);
        Say($"early={(Alerts.Live("flood") ? 1 : 0)}");
        yield return Ticks(9f);
        var e = Alerts.History.FindLast(q => q.kind == Alerts.Kind.Flood);
        Say($"rows={Alerts.History.Count(q => q.kind == Alerts.Kind.Flood)} \"{e?.Text}\" zones={Zones()} sounds={Alerts.Sounds}");
        LookAt(new Vector2(X0 + 2 * Step + 12, Y0 + 20) * C, 4f);
        for (float till = Time.time + 1.3f; Time.time < till;) yield return null;
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "flood_frame.png"));
        yield return null;
        for (int k = 0; k < 3; k++) { Fill(k * Step, 2, 1, 8, 0); Fill(k * Step + 23, 2, 1, 8, 0); }     // the water runs out
        yield return Ticks(4f);
        LookAt(new Vector2(X0 + 12, Y0 + 20) * C, 6f);
        yield return Ticks(4f);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "flood_dry.png"));
        Say($"after8={Zones()}");
        yield return Ticks(20f);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "flood_dry2.png"));
        Say($"dry={(Alerts.Live("flood") ? 0 : 1)} zones={Zones()}");
        GameClock.Speed = 1;
        Say("done");
    }
}
