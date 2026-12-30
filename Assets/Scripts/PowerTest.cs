using System.Collections;
using System.Linq;
using UnityEngine;

/// Autotest of electricity (-powertest): a falling stream turns a wheel, its dynamo feeds an accumulator and two iron
/// drills; shortage, a cut wire, a full accumulator, the balance of energy, building and taking down for a price; what a
/// copper sawmill and drill do without current and with it, and that a wooden drill stops at iron.
/// `-dynamo <id>` puts a dynamo with such a rotor on the steam engine of the usual test scene.
public partial class SandboxApp
{
    bool powerTest;
    int engineDynamo;
    string powerLog = "";
    bool jet;
    float jetFlow = 8f, jetWheel = 40f;        // cubes a second; radius

    /// The engine with accumulators that never get full: what it gives under full load.
    void Shoot(string name) => ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, $"{name}.png"));

    IEnumerator EngineRun()
    {
        yield return Ticks(2f);
        var w = sim.Wheels.List[0];
        if (bigWheel) { sim.Wheels.Remove(w); sim.Wheels.Add(w.center, w.radius, WheelSystem.BigBlades, w.mat, WheelSystem.BigRows); w = sim.Wheels.List[0]; }
        power.SetDynamo(w, engineDynamo);
        var at = Vector2Int.FloorToInt(w.center / FluidSim.Cube) + new Vector2Int(24, 14);
        var c = machines.Add(MachineKind.Accumulator, at, 0, Mat.Metal);
        power.AddWire(PowerSystem.ClampOf(w).Value, PowerSystem.ClampOf(c).Value, Mat.Aluminium);
        PowerSystem.CellK = 12f;         // it takes all that comes
        while (true)
        {
            c.charge = 1000f;
            powerLog = $"rpm={w.Rpm:0.0} watts={w.watts:0} load={w.dynamoLoad:0.00}";
            yield return Ticks(0.5f);
        }
    }

    /// Water falls on the right side of the wheel and is taken away under it.
    IEnumerator Jet(Vector2 center, float radius)
    {
        float due = 0f;
        var from = Vector2Int.RoundToInt(center + new Vector2(radius * 0.72f, radius + 14f));
        while (true)
        {
            due += jetFlow / 15f;
            int n = Mathf.FloorToInt(due);
            due -= n;
            if (jet && n > 0) sim.FillRect(new RectInt(from.x, from.y, 2, 2 * n), Mat.Water);
            sim.Collect(center + new Vector2(radius * 0.5f, -radius - 12f), 14f);
            sim.Collect(center + new Vector2(-radius * 0.5f, -radius - 12f), 14f);
            yield return Ticks(1f / 15f);
        }
    }

    IEnumerator PowerRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(0.5f);
        build.Free = false;
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int cx, int cy, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, natural);
        Fill(x - 90, y - 40, 220, 40, Mat.Stone, true);
        yield return null;
        ppc = 5f; camPos = new Vector2((x + 14) * C, (y + 14) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
        ups.OpenAll();
        // building it: paid from the storage, both things of a price
        var store = machines.Add(MachineKind.Storage, new Vector2Int(x + 70, y), 0, Mat.Stone);
        store.stock[Mat.IronIngot] = 40; store.stock[Mat.CopperIngot] = 60; store.stock[Mat.Logs] = 20;
        var hub = new Vector2((x - 24) * C, (y + 24) * C + jetWheel - 24f);
        sim.Wheels.Add(hub, jetWheel, 6, Mat.Metal);
        var wheel = sim.Wheels.List[0];
        int fe = 40, cu = 60;
        string Paid() { string s = $"{fe - store.stock[Mat.IronIngot]}+{cu - store.stock[Mat.CopperIngot]}"; fe = store.stock[Mat.IronIngot]; cu = store.stock[Mat.CopperIngot]; return s; }
        build.PlaceDynamo(hub, Mat.Metal); powerLog = $"dynamo={Paid()}";
        var cellAt = new Vector2Int(x + 2, y);
        build.PlaceMachine(cellAt, MachineKind.Accumulator, 0, Mat.Metal); powerLog += $" cell={Paid()}";
        build.PlacePole(new Vector2Int(x - 6, y + 14)); powerLog += $" pole={Paid()}";
        var cell = machines.List.Find(m => m.kind == MachineKind.Accumulator);
        Vector2 a = PowerSystem.ClampOf(wheel).Value, b = PowerSystem.PoleClamp(new Vector2Int(x - 6, y + 14)), c = PowerSystem.ClampOf(cell).Value;
        build.PlaceWire(a, b); build.PlaceWire(b, c); powerLog += $" wires={Paid()}";
        bool far = build.PlaceWire(a, new Vector2(a.x + 170f, a.y));
        yield return Ticks(0.2f);
        powerLog += $" far={(far ? "yes" : "no")} net={power.Nets.Count}";
        jet = true;
        StartCoroutine(Jet(hub, jetWheel));
        yield return Ticks(20f);
        // the accumulator takes all of it
        float q0 = cell.charge; double m0 = power.Made, u0 = power.Used + power.Lost;
        yield return Ticks(10f);
        float loaded = wheel.Rpm;
        powerLog += $" rpm={loaded:0.0} watts={wheel.watts:0} balance={(cell.charge - q0) / PowerSystem.CellKeeps(cell.mat) / System.Math.Max(1e-3, power.Made - m0 - (power.Used + power.Lost - u0)):0.000} lost={power.Nets[0].lost:0.0}";
        Shoot("power_run");
        // full: nobody needs current, the wheel turns freely
        cell.charge = PowerSystem.CellRoom;
        yield return Ticks(8f);
        float free = wheel.Rpm;
        powerLog += $" full={free:0.0} load={wheel.dynamoLoad:0.00}";
        // two iron drills live on the accumulator; when it is empty the dynamo does not make enough for both
        store.stock[Mat.IronIngot] += 40; fe += 40;
        build.PlaceDrill(new Vector2Int(x + 14, y), Mat.Metal); build.PlaceDrill(new Vector2Int(x + 26, y), Mat.Metal);
        powerLog += $" drills={Paid()}";
        var d1 = drills.List[0]; var d2 = drills.List[1];
        yield return Ticks(3f);
        powerLog += $" dark={d1.Power:0.00}/{d1.Pace:0.00}";
        Shoot("power_dark");
        build.PlaceWire(c, PowerSystem.ClampOf(d1).Value); build.PlaceWire(PowerSystem.ClampOf(d1).Value, PowerSystem.ClampOf(d2).Value);
        cell.charge = 2000f;
        yield return Ticks(10f);
        powerLog += $" fed={d1.Power:0.00}/{d2.Power:0.00}/{d1.Pace:0.00} charge={cell.charge:0}";
        float gain = PowerSystem.Gain;
        PowerSystem.Gain *= 0.06f;                    // so little current that not even two drills have enough
        cell.charge = 0f; m0 = power.Made; u0 = power.Used + power.Lost;
        yield return Ticks(15f);
        powerLog += $" short={d1.Power:0.00} asked={power.Nets[0].asked:0} made={power.Nets[0].made:0} balance={(power.Used + power.Lost - u0 + cell.charge) / System.Math.Max(1e-3, power.Made - m0):0.000} depth={d1.Depth - 1}/{d2.Depth - 1}";
        PowerSystem.Gain = gain;
        powerView = true;
        yield return Ticks(0.3f);
        Shoot("power_view");
        yield return Ticks(0.5f);
        powerView = false;
        power.Selected = wheel;
        yield return null;
        Shoot("power_panel");
        yield return Ticks(0.5f);
        power.Selected = null;
        // cut between the accumulator and the drills
        int before = store.stock[Mat.CopperIngot];
        power.RemoveWire(power.WireBetween(c, PowerSystem.ClampOf(d1).Value));
        yield return Ticks(1f);
        powerLog += $" cut={d1.Power:0.00}/{d2.Power:0.00} nets={power.Nets.Count} back={store.stock[Mat.CopperIngot] - before}";
        // a steel rotor: only the rotor is paid, the iron one comes back
        store.stock[Mat.SteelIngot] = 8; Paid();
        float could = 0f;
        IEnumerator Mean() { could = 0f; for (int i = 0; i < 60; i++) { could += wheel.could / Mathf.Clamp(wheel.omega * wheel.omega, 1e-3f, PowerSystem.Rated * PowerSystem.Rated) / 60f; yield return Ticks(0.2f); } }      // at the same speed: the jet is never quite even
        yield return Mean();
        float was = could;
        build.PlaceDynamo(hub, Mat.Steel);
        powerLog += $" steel={store.stock[Mat.SteelIngot]}+{Paid()}";
        yield return Mean();
        powerLog += $" more={could / Mathf.Max(0.1f, was):0.00}";
        // the accumulator goes: its wires fall
        machines.Remove(cell);
        yield return Ticks(1f);
        powerLog += $" left={power.Wires.Count} undo=";
        build.PlacePole(new Vector2Int(x + 40, y));
        Paid();
        yield return null;
        build.Undo();
        powerLog += $"{Paid()} poles={power.Poles.Count}";
        yield return Boosts(x, y, Fill);
        powerLog += " done";
        yield return Ticks(1f);
        quitFrames = 3;
    }

    /// Twenty seconds of a copper sawmill without current and with it; a wooden drill over iron, then a copper one there.
    IEnumerator Boosts(int x, int y, System.Action<int, int, int, int, int, bool> fill)
    {
        jet = false;
        ForgetWorld(); sim.Clear();
        fill(x - 90, y - 40, 220, 40, Mat.Stone, true);
        fill(x + 10, y - 20, 12, 20, Mat.IronVein, true);
        yield return Ticks(0.3f);
        var mill = machines.Add(MachineKind.Sawmill, new Vector2Int(x - 20, y), 0, Mat.Copper);
        var cell = machines.Add(MachineKind.Accumulator, new Vector2Int(x, y), 0, Mat.Metal);
        var drill = drills.Add(new Vector2Int(x + 14, y), Mat.Wood, _ => { });
        IEnumerator Saw() { mill.crafted = 0; for (int i = 0; i < 40; i++) { mill.stock[Mat.Logs] = 10; mill.output[Mat.Planks] = 0; yield return Ticks(0.5f); } }
        yield return Saw();
        powerLog += $" saw={mill.crafted}";
        cell.charge = 5000f;
        power.AddWire(PowerSystem.ClampOf(cell).Value, PowerSystem.ClampOf(mill).Value);
        yield return Ticks(0.2f);
        float was = cell.charge;
        yield return Saw();
        powerLog += $"->{mill.crafted} took={(was - cell.charge) / 20f:0.0}W wood={drill.Depth}[{drill.status}]";
        drills.Selected = drill;
        yield return Ticks(0.2f);
        Shoot("power_iron");
        yield return Ticks(0.3f);
        drills.Rebuild(drill, Mat.Copper);
        yield return Ticks(0.2f);
        power.AddWire(PowerSystem.ClampOf(cell).Value, PowerSystem.ClampOf(drill).Value);
        machines.Selected = mill; drills.Selected = null;
        yield return Ticks(1f);
        Shoot("power_mill");
        yield return Ticks(34f);
        powerLog += $" copper={drill.Depth}";
        machines.Selected = null;
    }
}
