using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest of voltage, current and losses (-gridtest): what a line loses at every distance and voltage, a copper wire
/// that melts and drips and an aluminium one that does not, a switch that goes off by itself and by a signal,
/// transformers both ways, what is made for less than it gets, the gold accumulator, building all of it, the view.
public partial class SandboxApp
{
    bool gridTest;
    string gridLog = "";

    IEnumerator GridRun()
    {
        yield return Ticks(0.3f);
        void Say(string s) { gridLog += (gridLog == "" ? "" : " ") + s; Debug.Log("grid " + s); }
        IEnumerator Shot(string name) { yield return null; yield return null; ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"grid_{name}.png")); yield return null; }
        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY;
        IEnumerator Fresh()
        {
            ForgetWorld(); sim.Clear(); weather.Reset();
            sim.FillRect(new RectInt((x - 260) * FluidSim.Cube, (y - 50) * FluidSim.Cube, 640 * FluidSim.Cube, 50 * FluidSim.Cube), Mat.Stone, true);
            build.Free = false;
            PowerSystem.CellK = 1f;
            yield return Ticks(0.2f);
        }
        Machine Cell(int cx, int mat = Mat.Metal, float full = 1f) { var m = machines.Add(MachineKind.Accumulator, new Vector2Int(cx, y), 0, mat); m.charge = PowerSystem.RoomOf(mat) * full; return m; }
        Machine Trafo(int cx, int mat = Mat.Metal, bool mirrored = false) => machines.Add(MachineKind.Transformer, new Vector2Int(cx, y), mirrored ? 1 : 0, mat);
        Machine Centrifuge(int cx) { var m = machines.Add(MachineKind.Enricher, new Vector2Int(cx, y), 0, Mat.Steel); m.stock[Mat.UraniumOre] = 40; return m; }
        DrillSystem.Drill Rig(int cx, int mat = Mat.Metal) => drills.Add(new Vector2Int(cx, y), mat, _ => { });
        Vector2 At(object o) => PowerSystem.ClampOf(o).Value;
        PowerSystem.Wire Join(object a, object b, int mat = Mat.Copper) => power.AddWire(At(a), At(b), mat);
        /// A line of poles from one thing to another.
        void Line(object a, object b, int poles, int mat = Mat.Copper)
        {
            Vector2 from = At(a), to = At(b);
            object last = a;
            for (int k = 1; k <= poles; k++)
            {
                var p = power.AddPole(new Vector2Int(Mathf.RoundToInt(Mathf.Lerp(from.x, to.x, k / (poles + 1f)) / FluidSim.Cube), y + 6));
                Join(last, p, mat); last = p;
            }
            Join(last, b, mat);
        }
        string F(float v) => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

        // ---- the first gear works as it always did: an accumulator, copper wires, two drills near by; then far away
        foreach (int far in new[] { 20, 80, 200, 320 })
        {
            yield return Fresh();
            var c = Cell(x - 60);
            Rig(x - 60 + far); Rig(x - 60 + far + 12);
            var d = drills.List.ToArray();
            Line(c, d[0], far / 70); Join(d[0], d[1]);
            yield return Ticks(2f);
            float asked = 0f, came = 0f, lost = 0f, volts = 100f;
            for (int k = 0; k < 40; k++) { yield return Ticks(0.1f); asked += d.Sum(i => i.Wants); came += d.Sum(i => i.Wants * i.Power); lost += power.Nets[0].lost / 40f; volts = Mathf.Min(volts, power.VoltsAt(d[1])); }
            Say($"d{far}={came / Mathf.Max(0.1f, asked) * 100f:0}%of{asked / 40f:0}W/{F(lost)}W/{F(volts)}V");
            if (far == 200) { DevSee(x + 40, y + 24, 3.4f); powerView = true; yield return Shot("volts"); power.Showing = PowerSystem.Show.Loss; yield return Shot("loss"); power.Showing = PowerSystem.Show.Volts; powerView = false; }
        }

        // ---- a heavy machine: a heap of accumulators is not enough, it wants 500 V; the same line at both voltages
        yield return Fresh();
        var heap = Enumerable.Range(0, 5).Select(k => Cell(x - 100 + 5 * k)).ToArray();
        for (int k = 1; k < 5; k++) Join(heap[k - 1], heap[k]);
        var eater = Centrifuge(x - 60);
        Join(heap[4], eater);
        yield return Ticks(2f);
        Say($"heap={eater.Power * 100f:0}%[{Plain(power.WrongLevel(eater) ?? "")}]");
        machines.Selected = eater; DevSee(x - 70, y + 12, 9f);
        yield return Shot("heap");
        machines.Selected = null;
        power.RemoveWire(power.Wires.Find(w => w.b == eater), false);
        var up = Trafo(x - 74);
        Join(heap[4], up.trafo.low); Join(up.trafo.high, eater);
        yield return Ticks(3f);
        Say($"step={eater.Power * 100f:0}%/{F(up.trafo.watts)}W/{F(up.trafo.loss)}W/{F(power.VoltsAt(eater))}V low={F(power.VoltsAt(heap[0]))}V");
        machines.Selected = up;
        yield return Shot("trafo");
        machines.Selected = null; powerView = true; power.Showing = PowerSystem.Show.Load;
        yield return Shot("load");
        powerView = false; power.Showing = PowerSystem.Show.Volts;
        // the same 150 W over 200 cubes: up, along the line, and down again for drills
        yield return Fresh();
        var first = Cell(x - 120); PowerSystem.CellK = 4f;
        up = Trafo(x - 110); var down = Trafo(x + 110, Mat.Metal, true);
        Join(first, up.trafo.low);
        Line(up.trafo.high, down.trafo.high, 3);
        for (int k = 0; k < 8; k++) Rig(x + 130 + 10 * k);
        Join(down.trafo.low, drills.List[0]);
        for (int k = 1; k < 8; k++) Join(drills.List[k - 1], drills.List[k]);
        yield return Ticks(3f);
        Say($"far500={drills.List.Average(d => d.Power) * 100f:0}%/{F(power.Grids[0].lost)}W/{F(down.trafo.watts)}W");
        foreach (var w in power.Wires.Where(w => w.net.level == 1).ToArray()) power.RemoveWire(w, false);
        machines.Remove(up, true); machines.Remove(down, true); foreach (var p in power.Poles.ToArray()) power.RemovePole(p);
        yield return Ticks(0.5f);
        Line(first, drills.List[0], 3);
        yield return Ticks(3f);
        Say($"far100={drills.List.Average(d => d.Power) * 100f:0}%/{F(power.Grids[0].lost)}W");

        // ---- too much for copper: it glows, drips, snaps; planks under it catch fire; aluminium bears the same
        yield return Fresh();
        PowerSystem.CellK = 12f;
        DevFill(x - 40, y, 30, 1, Mat.Planks);
        (Machine from, Machine to, PowerSystem.Wire wire) Heavy(int cx, int mat, int eaters)
        {
            var c = Cell(cx); var t = Trafo(cx + 44, Mat.Steel);
            object last = t.trafo.high;
            for (int k = 0; k < eaters; k++) { var e = Centrifuge(cx + 58 + 18 * k); Join(last, e, Mat.Aluminium); last = e; }
            return (c, t, Join(c, t.trafo.low, mat));
        }
        var hot = Heavy(x - 50, Mat.Copper, 3);
        var cold = Heavy(x + 80, Mat.Aluminium, 3);
        DevSee(x - 26, y + 8, 12f);
        yield return Ticks(1f);
        Say($"copper={F(hot.wire.amps)}A alu={F(cold.wire.amps)}A lost={F(hot.wire.loss)}/{F(cold.wire.loss)}W");
        float t0 = GameClock.Now, drop = -1f, snap = -1f, fire = -1f;
        int most = 0;
        for (int k = 0; k < 400 && (snap < 0f || k < 160); k++)
        {
            yield return Ticks(0.1f);
            float t = GameClock.Now - t0;
            most = Mathf.Max(most, sim.MatCount[Mat.MoltenCopper] + Mathf.RoundToInt(sim.MatCount[Mat.Copper] * FluidSim.PartPerCube));
            if (drop < 0f && hot.wire.dripped > 0) { drop = t; yield return Ticks(1.2f); yield return Shot("drip"); }
            if (snap < 0f && !power.Wires.Contains(hot.wire)) { snap = t; yield return Shot("snap"); }
            if (fire < 0f && sim.MatMaxT[Mat.Planks] > 300) fire = t;
        }
        Say($"drop={drop:0}s snap={snap:0}s metal={most}of{PowerSystem.WirePrice(At(hot.from), At(hot.to.trafo.low)) * FluidSim.PartPerCube} fire={fire:0}s alu={cold.wire.heat * 100f:0}% log={Alerts.History.Count(e => e.kind == Alerts.Kind.Wire)}");
        yield return Shot("after");

        // ---- a switch goes off before the wire melts; then a lever works it; a gauge reads the wire
        yield return Fresh();
        PowerSystem.CellK = 12f;
        var src = Cell(x - 60);
        var post = power.AddPole(new Vector2Int(x - 44, y + 8), true);
        var step = Trafo(x - 30, Mat.Steel);
        var load = Centrifuge(x - 16); var load2 = Centrifuge(x + 2);
        var lead = Join(src, post.sw.left); Join(post.sw.right, step.trafo.low); Join(step.trafo.high, load); Join(load, load2);
        yield return Ticks(1f);
        Say($"through={F(post.sw.amps)}A");
        post.sw.limit = 2f;
        yield return Ticks(1f);
        Say($"trip={post.sw.tripped}/{post.sw.Closed} power={load.Power * 100f:0}%");
        power.SelectedSwitch = post.sw; DevSee(x - 26, y + 12, 9f);
        yield return Shot("switch");
        power.SelectedSwitch = null;
        post.sw.limit = 0f; power.Throw(post.sw);
        yield return Ticks(1f);
        Say($"on={load.Power * 100f:0}%");
        var lever = signals.Add(new Vector2Int(x - 40, y + 2), DeviceKind.Lever, null);
        bool tied = signals.Connect(lever, post.Center) != null;
        yield return Ticks(1f);
        Say($"lever={tied}:{post.sw.Closed}/{load.Power * 100f:0}%");
        signals.Flip(lever);
        yield return Ticks(1f);
        Say($"back={post.sw.Closed}/{load.Power * 100f:0}%");
        var gauge = signals.Add(new Vector2Int(x - 54, y + 10), DeviceKind.Gauge, null);
        signals.Aiming = gauge;
        signals.ClickAim(PowerSystem.At(lead, 0.5f));
        string reads = "";
        for (int k = 0; k < 5; k++) { gauge.set.mode = k; yield return Ticks(0.4f); reads += (k > 0 ? "/" : "") + F(gauge.read); }
        gauge.set.mode = 0; gauge.set.at = 1f;
        Say($"gauge={SignalSystem.NameOf(gauge.seen)}:{reads}");
        yield return Shot("gauge");
        signals.Selected = null;
        // the other way round a loop: a transformer whose sides are one net
        var loop = Trafo(x - 100);
        Join(src, loop.trafo.low); Join(loop.trafo.low, loop.trafo.high);
        yield return Ticks(0.5f);
        Say($"loop={loop.trafo.why} good={load.Power * 100f:0}%");

        // ---- 500 V on what is made for 100
        yield return Fresh();
        var gold = Cell(x - 60, Mat.Gold);
        Rig(x - 40); var pack = Cell(x - 24, Mat.Metal, 0.5f);
        Join(gold, drills.List[0]); Join(drills.List[0], pack);
        DevSee(x - 36, y + 8, 12f);
        t0 = GameClock.Now; float rig = -1f, box = -1f;
        for (int k = 0; k < 300 && (rig < 0f || box < 0f); k++)
        {
            yield return Ticks(0.1f);
            if (k == 40) yield return Shot("burn");
            if (rig < 0f && drills.List.Count == 0) rig = GameClock.Now - t0;
            if (box < 0f && !machines.List.Contains(pack)) box = GameClock.Now - t0;
        }
        Say($"burnt={rig:0}s/{box:0}s gold={machines.List.Contains(gold)}");

        // ---- the gold accumulator: nothing at 100 V, full from a wind turbine behind a transformer; an arc needs steel and gold
        yield return Fresh();
        var mill = machines.Add(MachineKind.WindTurbine, new Vector2Int(x - 120, y), 0, Mat.Aluminium);
        gold = Cell(x - 90, Mat.Gold, 0f);
        Join(mill, gold);
        yield return Ticks(3f);
        Say($"goldAt100={F(gold.charge)}J[{Plain(machines.CellStatus(gold)).Split('\n').Last()}]");
        power.RemoveWire(power.Wires[0], false);
        up = Trafo(x - 104);
        Join(mill, up.trafo.low); Join(up.trafo.high, gold);
        yield return Ticks(5f);
        Say($"goldAt500={F(gold.charge)}J mill={F(mill.wind.watts)}W trafo={F(up.trafo.watts)}W");
        gold.charge = PowerSystem.RoomOf(Mat.Gold);
        var weak = Trafo(x - 80);
        Join(gold, weak.trafo.low);
        DevFill(x - 40, y + 10, 12, 2, Mat.Steel); DevFill(x - 22, y + 10, 12, 2, Mat.Steel);
        var knife = machines.Add(MachineKind.Knife, new Vector2Int(x - 30, y), 0, Mat.Copper);
        machines.Attach(knife, 0, new Vector2Int(x - 38, y + 10)); machines.Attach(knife, 1, new Vector2Int(x - 14, y + 10));
        Join(weak.trafo.high, knife);
        yield return Ticks(3f);
        machines.Throw(knife);
        yield return Ticks(1f);
        Say($"weak={weak.trafo.why}/{knife.Power * 100f:0}%");
        machines.Rebuild(weak, Mat.Steel);
        yield return Ticks(2f);
        Say($"strong={weak.trafo.why}/{knife.Power * 100f:0}%/{knife.knife.temp:0}C/{F(weak.trafo.watts)}W");
        DevSee(x - 60, y + 16, 7f);
        machines.Selected = gold;
        yield return Shot("arc");
        machines.Selected = null;

        // ---- building it: the price, another metal in place of a wire, Ctrl+Z, a blueprint
        yield return Fresh();
        ups.OpenAll(); ups.Find("prints").level = 1;
        var store = machines.Add(MachineKind.Storage, new Vector2Int(x + 60, y), 0, Mat.Stone);
        foreach (int m in new[] { Mat.IronIngot, Mat.CopperIngot, Mat.GoldIngot, Mat.SteelIngot, Mat.AluminiumIngot }) store.stock[m] = 60;
        var had = (int[])store.stock.Clone();
        string Paid() { string s = string.Join("+", new[] { Mat.IronIngot, Mat.CopperIngot, Mat.GoldIngot, Mat.SteelIngot }.Select(m => had[m] - store.stock[m])); had = (int[])store.stock.Clone(); return s; }
        build.PlaceMachine(new Vector2Int(x, y), MachineKind.Transformer, 0, Mat.Metal); Say($"price={Paid()}");
        build.PlaceMachine(new Vector2Int(x + 20, y), MachineKind.Transformer, 1, Mat.Steel); Say(Paid());
        build.PlaceMachine(new Vector2Int(x + 34, y), MachineKind.Accumulator, 0, Mat.Gold); Say(Paid());
        build.PlacePole(new Vector2Int(x + 10, y + 10), true, 3f); Say(Paid());
        var made = machines.List.Where(m => m.trafo != null).ToArray();
        var sw = power.Poles[0].sw;
        Vector2 a = At(made[0].trafo.high), b = At(sw.left);
        build.PlaceWire(a, b); Say(Paid());
        build.PlaceWire(At(sw.right), At(made[1].trafo.high)); Paid();
        build.AsPlayer(() => build.PlaceWire(a, b, Mat.Gold)); Say($"swap={Paid()}:{MaterialDB.Ids[power.WireBetween(a, b).mat]}");
        build.Undo(); Say($"undo={Paid()}:{MaterialDB.Ids[power.WireBetween(a, b).mat]}");
        yield return Ticks(0.5f);
        build.Capture(new RectInt(x - 2, y, 42, 20));
        yield return Ticks(1f);
        var print = build.Prints.LastOrDefault();
        if (print != null) build.PickPrint(print);
        build.FreezeHover(new Vector2(x - 60, y + 9) * FluidSim.Cube);
        for (int k = 0; k < 40; k++) { build.RefreshPrintHover(); yield return null; }
        bool stamped = print != null && build.PlacePrint(print, build.StampAt);
        build.Deselect();
        yield return Ticks(0.5f);
        Say($"print={stamped}:{print?.switches.Count}+{print?.wires.Count} now={power.Poles.Count(p => p.sw != null)}+{power.Wires.Count} limit={power.Poles.LastOrDefault()?.sw?.limit}");
        DevSee(x - 20, y + 14, 6f);
        build.OpenCategory = BuildCatalog.Categories.FindIndex(c => c.name == "Электрика");
        build.Select(BuildCatalog.Find(BuildCatalog.Kind.Transformer));
        build.FreezeHover(new Vector2(x - 30, y + 6) * FluidSim.Cube);
        yield return Shot("built");
        build.Deselect();

        // ---- a big net: how long a tick of it takes
        yield return Fresh();
        object prev = null; int links = 0;
        for (int k = 0; k < 300; k++)
        {
            var p = power.AddPole(new Vector2Int(x - 200 + k % 60 * 6, y + 10 + k / 60 * 12));
            if (prev != null) { Join(prev, p); links++; }
            if (k >= 60 && k % 12 == 0) { Join(power.Poles[k - 60], p); links++; }
            prev = p;
        }
        var big = Cell(x - 230); Join(big, power.Poles[0]); Rig(x + 200); Join(power.Poles[59], drills.List[0]);
        yield return Ticks(0.5f);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int k = 0; k < 200; k++) power.Update(1f / 60f);
        Say($"net={power.Nets[0].nodes.Count}nodes/{power.Nets[0].wires.Count}wires tick={watch.Elapsed.TotalMilliseconds / 200.0:0.000}ms power={drills.List[0].Power * 100f:0}% bad={sim.BadTemp}/{sim.BadAir}");
        Say("done");
    }
}
