using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest of the automation (-signaltest): sensors, logic, wires and what they tell. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool signalTest;
    string signalLog = "";

    IEnumerator SignalRun()
    {
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;
        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY;
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"signal_{name}.png"));
        DevFill(x - 160, y - 30, 320, 30, Mat.Stone);
        yield return null;
        SignalSystem.Device Box(DeviceKind k, int cx, int cy, System.Action<SignalSystem.Setup> set = null) { var d = signals.Add(new Vector2Int(cx, cy), k, null); set?.Invoke(d.set); return d; }
        Vector2 At(float cx, float cy) => new Vector2(cx, cy) * FluidSim.Cube;
        string Bits(params SignalSystem.Device[] of) => string.Concat(of.Select(d => d.value > 0f ? "1" : "0"));

        // logic by itself: two levers through every kind of device
        SignalSystem.Device a = Box(DeviceKind.Lever, x - 40, y + 40), b = Box(DeviceKind.Lever, x - 40, y + 34);
        SignalSystem.Device and = Box(DeviceKind.Logic, x - 30, y + 46), or = Box(DeviceKind.Logic, x - 30, y + 42, s => s.mode = 1), xor = Box(DeviceKind.Logic, x - 30, y + 38, s => s.mode = 2), not = Box(DeviceKind.Not, x - 30, y + 34);
        SignalSystem.Device sum = Box(DeviceKind.Math, x - 22, y + 46), more = Box(DeviceKind.Compare, x - 14, y + 46, s => s.at = 1.5f), mem = Box(DeviceKind.Memory, x - 22, y + 38);
        foreach (var d in new[] { and, or, xor, sum }) { signals.Connect(a, d.Center); signals.Connect(b, d.Center); }
        signals.Connect(a, not.Center);
        signals.Connect(a, mem.Center); signals.Connect(b, mem.Center);
        signals.Connect(sum, more.Center);
        for (int k = 0; k < 5; k++)     // the last step is the first again: the memory keeps what it was told by B
        {
            a.set.on = k == 1 || k == 3; b.set.on = k == 2 || k == 3;
            yield return Ticks(0.7f);
            signalLog += (k == 0 ? "logic=" : ",") + Bits(and, or, xor, not, more, mem) + $":{sum.value:0}";
        }
        // timers: on after 1 s; held for 1 s; blinks half a second
        SignalSystem.Device wait = Box(DeviceKind.Timer, x - 14, y + 42, s => s.at = 1f), hold = Box(DeviceKind.Timer, x - 14, y + 38, s => { s.mode = 1; s.at = 1f; }), blink = Box(DeviceKind.Timer, x - 14, y + 34, s => { s.mode = 2; s.at = s.gap = 0.5f; });
        signals.Connect(a, wait.Center); signals.Connect(a, hold.Center);
        string beat = "";
        for (int k = 0; k < 12; k++) { a.set.on = k >= 1 && k < 6; yield return Ticks(0.3f); beat += (k % 4 == 0 && k > 0 ? "," : "") + (wait.value > 0 ? 1 : 0) + (hold.value > 0 ? 1 : 0); }
        int turns = 0; float was = blink.value;
        for (int k = 0; k < 30; k++) { yield return Ticks(0.1f); if (blink.value != was) { turns++; was = blink.value; } }
        signalLog += $" time={beat} blinks={turns}";

        // the thermostat: a burner under a vessel of water, lit below 50 degrees, out from 60 on
        var burner = machines.Add(MachineKind.Burner, new Vector2Int(x + 2, y), 0, Mat.Steel);
        int top = y + MachineSystem.CubesOf(MachineKind.Burner).y, bw = MachineSystem.CubesOf(MachineKind.Burner).x;
        burner.fluids[0].tank.Put(Mat.Diesel, burner.fluids[0].cap, 20f);
        Tank(x - 6, top + 3, bw + 16, 9, Mat.Copper);
        var therm = Box(DeviceKind.Heat, x + 18, y + 14, s => { s.less = true; s.at = 50f; s.gap = 10f; });
        therm.set.eye = new Vector2Int(x + 2 + bw / 2, top + 6) - therm.Mid;
        signals.Connect(therm, burner.Center);
        // sand up to the mark closes the gate it comes through
        DevFill(x - 60, y, 1, 24, Mat.Stone); DevFill(x - 49, y, 1, 18, Mat.Stone);
        var gate = machines.Add(MachineKind.Gate, new Vector2Int(x - 49, y + 18), MachineSystem.GateTurn(1, 10), Mat.Stone);
        var full = Box(DeviceKind.Matter, x - 44, y + 8, s => { s.mask = 1ul << Mat.Sand; s.side = 3; s.at = 6f; s.gap = 3f; });
        full.set.eye = new Vector2Int(x - 55, y + 8) - full.Mid;
        signals.Connect(full, gate.Center).off = true;
        // a lever for a drill, a lamp, a valve, a pump-less store and a turbine; a gauge at a store with an alarm
        var on = Box(DeviceKind.Lever, x + 40, y + 24);
        var rig = drills.Add(new Vector2Int(x + 30, y), Mat.Stone, _ => { });
        var lamp = lamps.Add(new Vector2Int(x + 40, y + 6), Mat.Wood);
        var valve = valves.Add(new Vector2Int(x + 46, y + 4), 0, Mat.Stone, false, 0x0ff0);
        valves.Build(valve);
        var store = machines.Add(MachineKind.Storage, new Vector2Int(x + 56, y), 0, Mat.Stone);
        store.stock[Mat.Logs] = 100;
        sim.Wheels.Add(At(x + 40, y + 44), 20f, 8);
        sim.Wheels.Add(At(x + 66, y + 44), 20f, 8);
        WheelSystem.Wheel held = sim.Wheels.List[0], free = sim.Wheels.List[1];
        held.omega = free.omega = 4f;
        foreach (var to in new[] { rig.Foot.center * FluidSim.Cube, lamp.Center, valve.Center, store.Center, held.center }) signals.Connect(on, to);
        var gauge = Box(DeviceKind.Gauge, x + 84, y + 8, s => { s.mode = 1; s.item = Mat.Logs; s.at = 50f; s.gap = 0f; s.less = true; });
        gauge.set.eye = new Vector2Int(x + 60, y + 8) - gauge.Mid;
        var bell = Box(DeviceKind.Siren, x + 90, y + 8, s => { s.text = "Брёвна кончаются"; s.mode = 1; });
        signals.Connect(gauge, bell.Center);
        DevSee(x + 10, y + 26, 4.6f);
        int wires = signals.Links.Count;
        yield return Ticks(1.5f);
        signalLog += $" wires={wires} off={(rig.Off ? 1 : 0)}{(lamp.off ? 1 : 0)}{(valve.shut ? 1 : 0)}{(store.Off ? 1 : 0)}{(held.held ? 1 : 0)} wheels={held.omega:0.0}/{free.omega:0.0}";
        signals.Flip(on);
        yield return Ticks(0.7f);
        signalLog += $" on={(rig.Off ? 1 : 0)}{(lamp.off ? 1 : 0)}{(valve.shut ? 1 : 0)}{(store.Off ? 1 : 0)}{(held.held ? 1 : 0)}";
        yield return Ticks(1f);
        signalLog += $":{held.omega:0.0}/{free.omega:0.0} gauge={gauge.read:0}:{Alerts.History.Count(e => e.text == "Брёвна кончаются")}";
        store.stock[Mat.Logs] = 20;
        yield return Ticks(1.2f);
        signalLog += $"/{gauge.read:0}:{Alerts.History.Count(e => e.text == "Брёвна кончаются")}";

        // sand comes down the shaft, the gate shuts at the mark
        int before = gate.gate.ext;
        for (int k = 0; k < 16; k++) { DevFill(x - 58, y + 21, 8, 1, Mat.Sand); yield return Ticks(0.35f); }
        yield return Ticks(2f);
        int in_ = 0;
        yield return CountIn(DevAt(x - 59, y, 10, 18), (c, f) => c == Mat.Sand, k => in_ = k);
        signalLog += $" gate={before}>{gate.gate.ext} sand={in_} seen={full.read:0}";
        // the water: between its marks, the burner has gone on and off
        float low = 999f, high = 0f; int flips = 0; bool lit = !burner.Off;
        for (int k = 0; k < 160; k++)
        {
            yield return Ticks(0.25f);
            if (burner.Off == lit) { flips++; lit = !lit; }
            if (flips > 0) { low = Mathf.Min(low, therm.read); high = Mathf.Max(high, therm.read); }
        }
        signalLog += $" water={low:0}..{high:0} flips={flips}";
        signals.Selected = therm;
        yield return null; yield return null; Shot("heat"); yield return null;
        signals.Selected = full;
        DevSee(x - 40, y + 20, 5f);
        yield return null; yield return null; Shot("matter"); yield return null;
        signals.Selected = gauge;
        DevSee(x + 70, y + 18, 6f);
        yield return null; yield return null; Shot("gauge"); yield return null;
        signals.Selected = more;
        DevSee(x - 20, y + 32, 9f);
        yield return null; yield return null; Shot("compare"); yield return null;
        signals.Selected = null;
        build.OpenCategory = BuildCatalog.Categories.FindIndex(c => c.name == "Автоматика");
        yield return null; yield return null; Shot("menu"); yield return null;

        // saved and read again it is the same
        byte[] Save() { var m = new MemoryStream(); using (var w = new SaveWriter(m)) signals.Write(w); return m.ToArray(); }
        var one = Save();
        int links = signals.Links.Count;
        signals.Clear();
        signals.Read(new SaveReader(one, signals.Version, Enumerable.Range(0, 256).ToArray()));
        bool same = Save().SequenceEqual(one);
        yield return Ticks(1f);
        signalLog += $" saved={(same ? 1 : 0)} links={links}/{signals.Links.Count} still={(burner.Off || !lit ? 1 : 0)}";

        // a blueprint of the logic, put up elsewhere by orders
        ups.Find("prints").level = 5;
        int had = build.Prints.Count, boxes = signals.List.Count;
        build.Capture(new RectInt(x - 42, y + 32, 34, 20));
        yield return Ticks(0.5f);
        signalLog += $" prints={build.Prints.Count - had}";
        build.Deselect();
        if (build.Prints.Count > had) build.PickPrint(build.Prints[build.Prints.Count - 1]);
        build.FreezeHover(At(x - 26, y + 70));
        for (int k = 0; k < 40; k++) { build.RefreshPrintHover(); yield return null; }
        if (build.Prints.Count > had) build.PlacePrint(build.Prints[build.Prints.Count - 1], build.StampAt);
        build.Deselect();
        yield return Ticks(1f);
        signalLog += $" print={signals.List.Count - boxes}:{signals.Links.Count - links}";
        // taken down: its wires go too, what it told goes on
        var l2 = signals.List.Find(d => d.kind == DeviceKind.Lever && d.pos.x == x + 40);
        signals.Flip(l2);
        yield return Ticks(0.5f);
        bool stood = rig.Off;
        tools.Dismantle(l2.Center, l2.pos);
        yield return Ticks(0.5f);
        signalLog += $" down={(stood ? 1 : 0)}{(rig.Off ? 1 : 0)}{(held.held ? 1 : 0)} left={signals.Links.Count}";
        DevSee(x - 10, y + 50, 4f);
        yield return null; yield return null; Shot("print"); yield return null;
        // the ghosts of the newest buildings, and mirrors being aimed
        DevSee(x + 10, y + 16, 7f);
        foreach (var (kind, turn) in new[] { (BuildCatalog.Kind.Mirrors, 0), (BuildCatalog.Kind.Cooler, 0), (BuildCatalog.Kind.Cooler, 1), (BuildCatalog.Kind.Gate, 1), (BuildCatalog.Kind.Signal, 0), (BuildCatalog.Kind.Device, 0) })
        {
            build.Select(kind == BuildCatalog.Kind.Device ? BuildCatalog.DeviceItem(DeviceKind.Heat) : BuildCatalog.Find(kind));
            build.Rotation = turn;
            build.FreezeHover(At(x - 20, y + 6));
            for (int k = 0; k < 8; k++) { build.RefreshHover(); yield return null; }
            Shot($"ghost_{kind}{turn}"); yield return null;
        }
        build.Deselect(); build.OpenCategory = -1;
        web.Toggle();
        yield return null; yield return null; Shot("web"); yield return null;
        web.Toggle();
        yield return Ticks(0.2f);
        signalLog += " done";
    }
}
