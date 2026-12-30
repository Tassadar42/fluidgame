using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest -bigtest: a plain and a big turbine of one size under equal jets of water, from a trickle to a torrent, first
/// running free, then with a dynamo under full load; then a big one is bought, given another material and taken back.
/// -bigtest makes: turbines of every material side by side under equal jets, with dynamos. What the numbers have to be is in README.md. -bigwheel puts a big turbine into the steam engine (with -dynamo).
public partial class SandboxApp
{
    bool bigTest, bigWheel;
    string bigLog = "";

    IEnumerator MakesRun()
    {
        const int C = FluidSim.Cube, Apart = 60;
        const float R = 32f;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / C / 2 - 100, y = GroundY, n = WheelSystem.Makes.Length;
        DevFill(x - 30, y - 6, 60 * n + 20, 6, Mat.Slate);
        yield return null;
        var hubs = WheelSystem.Makes.Select((_, k) => new Vector2((x + Apart * k) * C, (y + 30) * C)).ToArray();
        for (int k = 0; k < n; k++) sim.Wheels.Add(hubs[k], R, 6, WheelSystem.Makes[k].mat);
        var cells = hubs.Select(h => machines.Add(MachineKind.Accumulator, new Vector2Int((int)h.x / C + 20, y), 0, Mat.Metal)).ToArray();
        for (int k = 0; k < n; k++)
        {
            power.SetDynamo(sim.Wheels.List[k], Mat.Metal);
            power.AddWire(PowerSystem.ClampOf(sim.Wheels.List[k]).Value, PowerSystem.ClampOf(cells[k]).Value, Mat.Aluminium);
        }
        PowerSystem.CellK = 12f;
        DevSee(x + Apart * (n - 1) / 2, y + 36, 3.8f);
        float due = 0f;
        foreach (float flow in new[] { 1f, 2f, 4f, 8f })
        {
            var watts = new float[n]; var rpm = new float[n];
            int seen = 0;
            for (int step = 0; step < 15 * 14; step++)
            {
                due += flow / 15f;
                int cubes = Mathf.FloorToInt(due);
                due -= cubes;
                foreach (var h in hubs)
                {
                    var from = Vector2Int.RoundToInt(h + new Vector2(R * 0.72f, R + 14f));
                    if (cubes > 0) sim.FillRect(new RectInt(from.x, from.y, 2, 2 * cubes), Mat.Water);
                    sim.Collect(h + new Vector2(R * 0.5f, -R - 12f), 14f); sim.Collect(h + new Vector2(-R * 0.5f, -R - 12f), 14f);
                }
                foreach (var c in cells) c.charge = 1000f;
                yield return Ticks(1f / 15f);
                if (step < 15 * 7) continue;
                seen++;
                for (int k = 0; k < n; k++) { watts[k] += sim.Wheels.List[k].watts; rpm[k] += Mathf.Abs(sim.Wheels.List[k].Rpm); }
            }
            bigLog += $"{(bigLog == "" ? "" : " ")}flow{flow:0}={string.Join("|", watts.Select(v => $"{v / seen:0}"))}W,{string.Join("|", rpm.Select(v => $"{v / seen:0.0}"))}rpm";
            if (flow == 4f) { yield return null; ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "makes.png")); yield return null; }
        }
        bigLog += " done";
    }

    IEnumerator BigRun()
    {
        const int C = FluidSim.Cube;
        const float R = 40f;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        DevFill(x - 90, y - 6, 220, 6, Mat.Stone);
        yield return null;
        var hubs = new[] { new Vector2((x - 30) * C, (y + 34) * C), new Vector2((x + 34) * C, (y + 34) * C) };
        for (int k = 0; k < 2; k++) sim.Wheels.Add(hubs[k], R, k == 0 ? 6 : WheelSystem.BigBlades, Mat.Metal, k == 0 ? 1 : WheelSystem.BigRows);
        var cells = hubs.Select((h, k) => machines.Add(MachineKind.Accumulator, new Vector2Int((int)h.x / C + 22, y), 0, Mat.Metal)).ToArray();
        PowerSystem.CellK = 12f;         // they take all that comes
        float flow = 0f, due = 0f;
        bool run = true;
        IEnumerator Water()
        {
            while (run)
            {
                due += flow / 15f;
                int n = Mathf.FloorToInt(due);
                due -= n;
                foreach (var h in hubs)
                {
                    var from = Vector2Int.RoundToInt(h + new Vector2(R * 0.72f, R + 14f));
                    if (n > 0) sim.FillRect(new RectInt(from.x, from.y, 2, 2 * n), Mat.Water);
                    sim.Collect(h + new Vector2(R * 0.5f, -R - 12f), 14f); sim.Collect(h + new Vector2(-R * 0.5f, -R - 12f), 14f);
                }
                yield return Ticks(1f / 15f);
            }
        }
        StartCoroutine(Water());
        DevSee(x + 4, y + 36, 5.5f);
        for (int load = 0; load < 2; load++)
        {
            if (load == 1)
                for (int k = 0; k < 2; k++)
                {
                    power.SetDynamo(sim.Wheels.List[k], Mat.Metal);
                    power.AddWire(PowerSystem.ClampOf(sim.Wheels.List[k]).Value, PowerSystem.ClampOf(cells[k]).Value, Mat.Aluminium);
                }
            foreach (float f in new[] { 1f, 3f, 8f, 20f })
            {
                flow = f;
                float t0 = GameClock.Now;
                float[] rpm = new float[2], watts = new float[2];
                int n = 0;
                while (GameClock.Now - t0 < 14f)
                {
                    foreach (var c in cells) c.charge = 1000f;
                    yield return Ticks(0.25f);
                    if (GameClock.Now - t0 < 7f) continue;
                    n++;
                    for (int k = 0; k < 2; k++) { rpm[k] += Mathf.Abs(sim.Wheels.List[k].Rpm); watts[k] += sim.Wheels.List[k].watts; }
                }
                bigLog += $"{(bigLog == "" ? "" : " ")}{(load == 0 ? "free" : "load")}{f:0}={rpm[0] / n:0.0}|{rpm[1] / n:0.0}rpm" + (load == 1 ? $",{watts[0] / n:0}|{watts[1] / n:0}W" : "");
                if (f == 8f) { yield return null; ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"big_{(load == 0 ? "free" : "load")}.png")); yield return null; }
            }
        }
        run = false;

        // bought, of another metal, taken back with Ctrl+Z
        build.Free = false;
        ups.OpenAll();
        var store = machines.Add(MachineKind.Storage, new Vector2Int(x + 80, y), 0, Mat.Stone);
        yield return Ticks(1f);
        store.stock[Mat.IronIngot] = 300; store.stock[Mat.SteelIngot] = 300;
        var at = new Vector2((x + 100) * C, (y + 60) * C);
        string Left() => $"{300 - store.stock[Mat.IronIngot]}+{300 - store.stock[Mat.SteelIngot]}";
        bool placed = false;
        void Buy(Vector2 p, int mat) => build.AsPlayer(() => placed = build.PlaceTurbine(p, 48f, mat, WheelSystem.BigRows));
        Buy(at, Mat.Metal);
        yield return Ticks(1f);
        bigLog += $" bought={placed}:{sim.Wheels.Count}:{Left()}";
        Buy(at, Mat.Steel);
        yield return Ticks(1f);
        bigLog += $" steel={placed}:{sim.Wheels.Count}:{Left()}";
        placed = build.PlaceTurbine(at, 48f, Mat.Metal);
        bigLog += $" plainOnIt={placed}";
        build.Undo(); yield return Ticks(1f);
        bigLog += $" undone={sim.Wheels.Count}:{Left()}";
        Buy(at + new Vector2(110f, 0f), Mat.Steel);
        yield return Ticks(1f);
        bigLog += $" third={sim.Wheels.Count}:{Left()}";
        build.Undo(); yield return Ticks(1f);
        bigLog += $" back={sim.Wheels.Count}:{Left()} done";
    }
}
