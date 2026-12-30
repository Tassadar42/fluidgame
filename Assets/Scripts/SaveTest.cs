using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// Saved games (-savetest): a scene with every machine in the middle of its work and an unpaid order of every kind.
/// `twice`: saved, loaded and saved again both files say the same; `sites`: the loaded orders are paid and stand;
/// `twins`: the world goes on for a minute, then the loaded one does, both end up with the same; `bad`: files that are broken
/// in every way leave the game alone; `many`: 50 saves in a row take no more and more memory.
public partial class SandboxApp
{
    bool saveTest;
    string saveLog = "";

    static IEnumerator Ticks(float seconds)
    {
        double until = GameClock.Exact + seconds;
        while (GameClock.Exact < until) yield return null;
    }

    IEnumerator SaveAs(string path, string name = "проба")
    {
        bool done = false;
        saves.Save(path, null, SaveSystem.Kind.Named, name, ok => { done = true; if (!ok) saveLog += " SAVE-FAILED"; });
        while (!done) yield return null;
    }

    string loadWhy;
    IEnumerator LoadFrom(string path)
    {
        bool done = false;
        saves.Load(path, why => { done = true; loadWhy = why; });
        while (!done) yield return null;
    }

    /// The names of the chunks that differ (the order of tiles is up to the GPU, dead particles do not count).
    static string Differ(string a, string b)
    {
        var x = SaveFile.Read(a, out _);
        var y = SaveFile.Read(b, out _);
        var bad = new List<string>();
        foreach (var id in x.Keys.Union(y.Keys))
        {
            if (!x.ContainsKey(id) || !y.ContainsKey(id)) { bad.Add(id + "?"); continue; }
            byte[] p = x[id].Unpack(), q = y[id].Unpack();
            if (id == "tiles") { string t = TilesDiffer(SaveFile.Join(p, 1), SaveFile.Join(q, 1)); if (t != "") bad.Add(t); }
            else if (id == "fluid") { var f = Living(p); var g = Living(q); if (!f.SequenceEqual(g)) bad.Add($"fluid {f.Length / FluidSim.PartWords}/{g.Length / FluidSim.PartWords}"); }
            else if (id == "game") { for (int k = 12; k < 16; k++) p[k] = q[k]; if (!p.SequenceEqual(q)) bad.Add(id); }      // the step number goes on in a pause
            else if (!p.SequenceEqual(q)) { int at = 0; while (at < p.Length && at < q.Length && p[at] == q[at]) at++; bad.Add($"{id}@{at} {p.Length}/{q.Length}"); }
        }
        return bad.Count == 0 ? "same" : string.Join(",", bad);
    }

    static uint[] Living(byte[] d)
    {
        const int F = FluidSim.PartWords;
        var w = SaveFile.Join(d, F);
        var o = new List<uint>();
        for (int i = 0; i < w.Length; i += F) if (w[i + 5] != 0) for (int k = 0; k < F; k++) o.Add(w[i + k]);
        return o.ToArray();
    }

    static string TilesDiffer(uint[] a, uint[] b)
    {
        const int P = FluidSim.Tile * FluidSim.Tile;
        Dictionary<int, int> Where(uint[] w) { var d = new Dictionary<int, int>(); for (int i = 0; i < w.Length; i += 1 + (int)(w[i] >> 24) * P) d[(int)(w[i] & 0xFFFFFF)] = i; return d; }
        var x = Where(a);
        var y = Where(b);
        int only = 0, mats = 0, flags = 0, air = 0;
        foreach (int t in x.Keys.Union(y.Keys))
        {
            if (!x.TryGetValue(t, out int i) || !y.TryGetValue(t, out int j)) { only++; continue; }
            int planes = Mathf.Min((int)(a[i] >> 24), (int)(b[j] >> 24));
            for (int k = 1; k <= planes * P; k++)
                if (a[i + k] != b[j + k]) { if (k <= P) mats++; else if (k <= 2 * P) flags++; else air++; }
        }
        return only + mats + flags + air == 0 ? "" : $"tiles only={only} mats={mats} flags={flags} air={air}";
    }

    // ------------------------------------------------------------ the scene
    const int SaveX = 1700, SaveY = 700;        // cubes

    Vector2Int At(int x, int y) => new Vector2Int(SaveX + x, SaveY + y);
    void SaveBox(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((SaveX + x) * 2, (SaveY + y) * 2, w * 2, h * 2), mat);
    void SaveBelt(int x, int y, int len, int dir) => build.PlaceRun(new Run { a = At(x, y), dx = 1, slope = 0, len = len, flow = dir }, BuildCatalog.Categories[6].items[0], Mat.Stone);

    IEnumerator SaveScene()
    {
        ClearMachines(); sim.Clear();
        build.Free = true;
        TreeGrowth.StageSeconds = 1.5f;
        SaveBox(-10, -30, 330, 24, Mat.Stone);
        SaveBox(-10, -6, 420, 6, Mat.Dirt);
        sim.BuildShape(SaveX + 24, SaveY - 12, 4, 0xFFFF, Mat.Copper, (int)FluidSim.FlagRich);
        yield return Ticks(0.3f);
        // storage -> splitter -> crossing, sawmill, launcher
        var store = machines.Add(MachineKind.Storage, At(0, 0), 0, Mat.Wood);
        store.stock[Mat.Logs] = 200; store.stock[Mat.Gravel] = 40; store.stock[Mat.CopperIngot] = 60;
        foreach (var p in store.ports) if (p.output) p.mask = 1ul << Mat.Logs;
        drills.Add(At(24, 0), Mat.Metal, _ => { });
        var saw = machines.Add(MachineKind.Sawmill, At(40, 0), 0, Mat.Wood);
        saw.stock[Mat.Logs] = 8;
        SaveBelt(56, 0, 30, 1);
        var gun = machines.Add(MachineKind.Launcher, At(90, 0), 0, Mat.Stone);
        gun.stock[Mat.Planks] = 25;
        machines.Market.Demands[0].loaded = 25;
        machines.Market.Coins = 123;
        machines.Market.Left = 4.2f;                 // the shell is in flight when the game is saved
        var cast = machines.Add(MachineKind.Caster, At(120, 0), 0, Mat.Stone);
        cast.stock[Mat.MoltenCopper] = 5; cast.melts[Mat.MoltenCopper] = 0.4f; cast.melts[Mat.MoltenGlass] = 0.3f; cast.stock[Mat.MoltenGlass] = 2;
        var nursery = machines.Add(MachineKind.Nursery, At(150, 0), 0, Mat.Wood);
        nursery.stock[Mat.Litter] = 40;
        // two foresters side by side: a tree growing, one waiting for a sapling that rides, goods in the hoppers and on the belt
        var plant = machines.Add(MachineKind.Forester, At(730, 0), 0, Mat.Wood);
        plant.stock[Mat.Sapling] = 4;
        var beside = machines.Add(MachineKind.Forester, At(730 + MachineSystem.ForesterW, 0), 0, Mat.Wood).forester;
        for (int k = 0; k < 9; k++) beside.heap[k % 8].Add(new Splitter.Piece { mat = k < 4 ? Mat.Logs : Mat.Litter });
        // a tube without current, full of planks
        var send = machines.Add(MachineKind.Storage, At(780, 0), 0, Mat.Wood);
        send.stock[Mat.Planks] = 100;
        build.PlaceTube(new[] { send.ports.Find(p => p.output && p.dir == 3).cube + new Vector2Int(2, 0), At(830, 13), At(830, 30) }, Mat.Steel);
        LayBelt(LogiAt.x + 290, LogiAt.y, 10);
        dosers.Add(At(294, 0), 1.5f).credit = 0.5f;
        // two belts short of an outlet: it stands full and must come back so
        var crush = machines.Add(MachineKind.Crusher, At(350, 0), 0, Mat.Metal);
        crush.stock[Mat.Gravel] = 4; crush.output[Mat.Sand] = 7; crush.crusher.crushed = 21;
        // no current: it stands with a craft begun
        var rich = machines.Add(MachineKind.Enricher, At(350, 20), 1, Mat.Steel);
        rich.stock[Mat.UraniumOre] = 14; rich.output[Mat.Uranium] = 3; rich.output[Mat.Gravel] = 9; rich.crafted = 3;
        // clay half made, water and clay in the tanks; wet concrete that sets and raw bricks half fired go with the ground
        var mix = machines.Add(MachineKind.Mixer, At(860, 0), 0, Mat.Metal);
        machines.SetRecipe(mix, Recipes.Mixer[2]);
        mix.stock[Mat.LooseDirt] = 9; mix.output[Mat.Sand] = 5; mix.crafted = 4;
        mix.fluids[0].tank.Put(Mat.Water, 70, 20f); mix.fluids[1].tank.Put(Mat.Clay, 150, 20f);
        SaveBox(860, 14, 1, 6, Mat.Stone); SaveBox(869, 14, 1, 6, Mat.Stone); SaveBox(860, 13, 10, 1, Mat.Stone);
        SaveBox(861, 14, 8, 2, Mat.WetConcrete); SaveBox(872, 14, 4, 4, Mat.RawBrick);
        // a belt of logs through a splitter and a crossing
        var source = machines.Add(MachineKind.Storage, At(190, 10), 0, Mat.Wood);
        source.stock[Mat.Logs] = 300; source.stock[Mat.Planks] = 300;
        foreach (var p in source.ports) if (p.output) p.mask = 1ul << Mat.Logs | 1ul << Mat.Planks;
        var foot = source.ports.Find(p => p.output && p.dir == 3).cube;
        SaveBelt(foot.x + 1 - SaveX, foot.y - 1 - SaveY, 12, 1);
        var split = machines.Add(MachineKind.Splitter, new Vector2Int(foot.x + 13, foot.y - 1), 0, Mat.Wood);
        split.ports[1].mask = 1ul << Mat.Logs;
        SaveBelt(foot.x + 17 - SaveX, foot.y - 1 - SaveY, 8, 1);
        SaveBelt(foot.x + 17 - SaveX, foot.y + 2 - SaveY, 8, 1);
        machines.Add(MachineKind.Crossing, At(270, 0), 2, Mat.Wood).splitter.lanes[1].Add(new Splitter.Piece { mat = Mat.Planks, t = 0.4f });
        // water, lava, a fire, a wheel, lamps, a filter
        SaveBox(130, 14, 1, 10, Mat.Stone); SaveBox(145, 14, 1, 10, Mat.Stone); SaveBox(130, 13, 16, 1, Mat.Stone);
        SaveBox(131, 14, 14, 6, Mat.Water);
        SaveBox(60, 14, 1, 6, Mat.Stone); SaveBox(75, 14, 1, 6, Mat.Stone); SaveBox(60, 13, 16, 1, Mat.Stone);
        SaveBox(61, 14, 14, 3, Mat.Lava);
        SaveBox(20, 24, 12, 6, Mat.Wood);
        sim.Heat(new Vector2(SaveX + 26, SaveY + 24) * 2f, 8f, 900f);
        sim.Wheels.Add(new Vector2(SaveX + 100, SaveY + 60) * 2f, 24f, 6, Mat.Copper);
        sim.Wheels.List[0].omega = 3f;
        lamps.Add(At(70, 24), Mat.Coal, 5000f);
        // electricity: a dynamo, a pole, a full accumulator that feeds the drill
        power.SetDynamo(sim.Wheels.List[0], Mat.Steel);
        var cell = machines.Add(MachineKind.Accumulator, At(30, 0), 0, Mat.Metal);
        cell.charge = 5000f;
        power.AddPole(At(66, 34));
        Vector2 axle = PowerSystem.ClampOf(sim.Wheels.List[0]).Value, post = PowerSystem.PoleClamp(At(66, 34)), box = PowerSystem.ClampOf(cell).Value;
        power.AddWire(axle, post); power.AddWire(post, box); power.AddWire(box, PowerSystem.ClampOf(drills.List[0]).Value);
        lamps.Add(At(76, 24), Mat.Wood, 40f);
        // a second net: a gold accumulator behind a transformer, a switch that has tripped, wires of other metals, one half melted
        var step = machines.Add(MachineKind.Transformer, At(660, 0), 1, Mat.Steel);
        var gold = machines.Add(MachineKind.Accumulator, At(676, 0), 0, Mat.Gold);
        gold.charge = 21000f;
        var sw = power.AddPole(At(690, 8), true).sw;
        sw.limit = 2.5f; sw.on = false; sw.tripped = true;
        power.AddWire(PowerSystem.ClampOf(step.trafo.high).Value, PowerSystem.ClampOf(gold).Value, Mat.Gold);
        var worn = power.AddWire(PowerSystem.ClampOf(gold).Value, PowerSystem.ClampOf(sw.left).Value, Mat.Aluminium);
        worn.heat = 0.6f; worn.lost = 0.12f; worn.dripped = 3;
        // a pump lifts the water of the box into a pipe with a filter; a well with something in its tank; a spring half empty
        build.PlacePipe(At(138, 16), At(138, 44), Mat.Copper);
        build.PlacePipe(At(138, 44), At(120, 44), Mat.Metal);
        build.PlacePump(At(138, 24));
        build.PlaceTap(At(130, 44), 1ul << Mat.Water, false);
        pipes.Filters[At(138, 16)] = 1ul << Mat.Water | 1ul << Mat.Oil;
        var well = machines.Add(MachineKind.Well, At(320, 0), 0, Mat.Steel);
        well.well.depth = 47f; well.well.rods = 3; well.well.drilling = false;
        well.fluids[0].spills = false;
        well.fluids[0].tank.Put(Mat.Oil, 40, 55f);
        if (deposits.List.Count > 0) deposits.List[0].left *= 0.5;
        var column = machines.Add(MachineKind.Column, At(380, 4), 0, Mat.Steel);
        for (int k = 0; k < 3; k++) column.column.at[k] = 430f;
        column.column.made = 777;
        column.fluids[0].tank.Put(Mat.Oil, 90, 60f);
        for (int k = 1; k < column.fluids.Count; k++) column.fluids[k].spills = false;
        machines.Add(MachineKind.Burner, At(382, 0), 0, Mat.Metal).fluids[0].tank.Put(Mat.Diesel, 25, 20f);
        // wind, a switch that is on with an arc under a worn rod, fuel oil in a second column, ethylene in a box
        machines.Add(MachineKind.WindTurbine, At(470, 0), 0, Mat.Aluminium);
        SaveBox(490, 0, 12, 2, Mat.GraphiteRod); SaveBox(488, 21, 16, 2, Mat.Steel);
        var rod = machines.Add(MachineKind.Electrode, At(494, 5), 0, Mat.GraphiteRod);
        rod.electrode.worn = 0.25f;
        var knife = machines.Add(MachineKind.Knife, At(476, 0), 0, Mat.Copper);
        machines.Attach(knife, 0, At(489, 21)); machines.Attach(knife, 1, At(491, 0));
        machines.Throw(knife);
        var again = machines.Add(MachineKind.Column, At(520, 4), 0, Mat.Steel);
        again.fluids[0].tank.Put(Mat.Mazut, 50, 60f); again.column.Feed = Mat.Mazut; again.column.coke = 3f; again.output[Mat.Coke] = 9;
        SaveBox(540, 0, 14, 1, Mat.Stone); SaveBox(540, 11, 14, 1, Mat.Stone); SaveBox(540, 1, 1, 10, Mat.Stone); SaveBox(553, 1, 1, 10, Mat.Stone);
        SaveBox(541, 1, 12, 10, Mat.Ethylene); SaveBox(541, 1, 4, 2, Mat.Plastic);
        // a small reactor in graphite, a rod on a drive, a big turbine that turns
        SaveBox(570, 0, 18, 16, Mat.GraphiteRod); SaveBox(574, 4, 10, 8, Mat.Uranium);
        SaveBox(600, 14, 4, 8, Mat.GraphiteRod);
        machines.Add(MachineKind.Drive, At(600, 22), MachineSystem.DriveTurn(0, 9), Mat.Steel).drive.want = 5;
        sim.Wheels.Add(new Vector2(SaveX + 640, SaveY + 40) * 2f, 40f, WheelSystem.BigBlades, Mat.Steel, WheelSystem.BigRows);
        sim.Wheels.List[1].omega = 2f;
        // a gate half out, told by a lever; mirrors that look at something, a cooler
        var gate = machines.Add(MachineKind.Gate, At(404, 6), MachineSystem.GateTurn(1, 10), Mat.Metal);
        machines.AimAt(machines.Add(MachineKind.Mirrors, At(412, 0), 0, Mat.Glass), At(406, 8));
        machines.Add(MachineKind.Cooler, At(440, 0), 0, Mat.Steel);
        // an emitter and a photocell that look at each other, upright and lying
        machines.Add(MachineKind.EmitterSide, At(900, 0), 1, Mat.GraphiteRod); machines.Add(MachineKind.PhotoSide, At(884, 0), 1, Mat.Gold);
        machines.Add(MachineKind.Emitter, At(910, 0), 0, Mat.Carbide); machines.Add(MachineKind.Photo, At(910, 10), 0, Mat.Copper);
        var lever = signals.Add(At(400, 20), DeviceKind.Lever, null);
        var timer = signals.Add(At(408, 20), DeviceKind.Timer, new SignalSystem.Setup { mode = 1, at = 40f });
        signals.Connect(lever, timer.Center);
        signals.Connect(timer, gate.WorldRect.center).off = true;
        var pass = valves.Add(At(140, 30), 3, Mat.Stone, true, BuildCatalog.Mask(BuildCatalog.CellsFor(BuildCatalog.Categories[6].items[3], 3)));
        valves.SetMask(pass, 1ul << Mat.Sand | 1ul << Mat.Water);
        valves.Build(pass);
        WorldConfig.Current.rain.everyMinutes = 3f;
        weather.Reset();
        WorldConfig.Current.rain.storm.heat = 0f;      // lightning comes, but sets nothing on fire
        weather.Begin(SaveX * 2 + 400, 1, true);
        ups.Find("mine").level = 2;
        ups.Find("prints").level = 1;
        yield return Ticks(3f);
        build.Capture(new RectInt(At(118, 14), new Vector2Int(24, 34)));
        build.Capture(new RectInt(At(38, 0), new Vector2Int(60, 8)));
        // orders nobody can pay for yet: tin and bronze are in no storage
        build.Free = false;
        build.PlaceDrill(At(308, 0), Mat.Metal);
        build.PlaceMachine(At(230, 20), MachineKind.Sawmill, 1, Mat.Copper);
        build.PlaceMachine(source.origin, MachineKind.Storage, 0, Mat.Metal);          // instead of the wooden one
        build.PlaceShape(At(240, 30), BuildCatalog.Categories[0].items[0], 0, Mat.Copper);
        build.PlaceRun(new Run { a = At(250, 30), dx = 1, slope = 1, len = 12, flow = 1 }, BuildCatalog.Categories[6].items[1], Mat.Copper);
        build.PlaceValve(At(270, 30), BuildCatalog.Categories[6].items[3], 1, Mat.Copper, null, 0, 1ul << Mat.Sand);
        build.PlaceLamp(At(280, 30), Mat.Coal);
        build.PlaceTurbine(new Vector2(SaveX + 150, SaveY + 60) * 2f, 20f, Mat.Aluminium);
        build.PlaceTurbine(new Vector2(SaveX + 700, SaveY + 40) * 2f, 48f, Mat.Metal, WheelSystem.BigRows);
        build.PlaceDynamo(new Vector2(SaveX + 150, SaveY + 60) * 2f, Mat.Steel, 20f);
        build.PlacePole(At(710, 8), true, 4f); build.PlaceWire(PowerSystem.ClampOf(sw.right).Value, PowerSystem.SwitchClamp(At(710, 8), 0), Mat.Gold);
        build.PlacePole(At(40, 40)); build.PlaceWire(post, PowerSystem.PoleClamp(At(40, 40)));
        build.PlaceTube(new[] { At(780, 40), At(800, 40), At(800, 50) }, Mat.Aluminium);
        build.PlacePipe(At(340, 10), At(370, 10), Mat.Copper); build.PlacePump(At(138, 34)); build.PlaceTap(At(126, 44));
        yield return Ticks(1.5f);
        foreach (var s in sites.List.ToArray()) if (s.need > 1) sites.Deliver(s, s.item, 1);
        yield return Ticks(1.2f);
        tools.HeldMat = Mat.Sand; tools.Held = 7;
    }

    /// Everything two worlds are compared by. The first line has to agree, the second within 2 %.
    (string exact, Dictionary<string, float> about) Sum()
    {
        var a = new Dictionary<string, float>();
        string s = $"coins={machines.Market.Coins} rains={weather.Count} storm={weather.Thunder}{weather.Waiting} lamps={string.Join("/", lamps.List.Select(l => l.Lit ? "lit" : "out"))}"
            + $" valves={valves.List.Count} sites={sites.List.Count} machines={machines.List.Count} prints={build.Prints.Count} wires={power.Wires.Count} poles={power.Poles.Count} nets={power.Nets.Count} pipes={pipes.Pipes.Count}+{pipes.Pumps.Count}+{string.Join("/", pipes.Taps.Select(t => $"{t.at.x}:{t.mask}:{t.hand}"))} filters={pipes.Filters.Count} printed={string.Join("/", build.Prints.Select(p => p.pipes.Count + p.pumps.Count + p.taps.Count))} dynamo={sim.Wheels.List.Find(l => l.dynamo != 0)?.dynamo}"
            + $" power={string.Join("/", power.Wires.Select(w => $"{MaterialDB.Ids[w.mat]}{w.dripped}"))}+{string.Join("/", power.Poles.Where(p => p.sw != null).Select(p => $"{p.sw.on}{p.sw.tripped}{p.sw.limit}"))}+{string.Join("/", machines.List.Where(m => m.trafo != null).Select(m => $"{m.turn}{m.trafo.why}"))}"
            + $" wheels={string.Join("/", sim.Wheels.List.Select(l => $"{l.radius:0}x{l.rows}"))}"
            + string.Concat(machines.List.Select(m => m.drive != null ? $" drive={m.drive.ext}:{m.drive.want}:{m.drive.why}" : m.knife != null ? $" knife={m.knife.on}:{m.knife.at[0]}:{m.knife.at[1]}:{m.knife.arcs.Count}" : m.column != null ? $" feed={m.column.Feed}+{m.output[Mat.Coke]}" : ""));
        a["left"] = 1000f + machines.Market.Left;        // a second more or less is within reason
        for (int i = 0; i < machines.List.Count; i++)
        {
            var m = machines.List[i];
            if (m.Crafts) s += $" {m.kind}={m.crafted}";
            a[$"{m.kind}{i}"] = m.kind == MachineKind.Accumulator ? m.charge : m.Total;
            if (m.electrode != null) a["worn"] = m.electrode.worn * 100f;
            if (m.forester != null) a[$"planted{i}"] = m.forester.planted * 50;      // a tree more or less is within reason
        }
        foreach (var d in drills.List) a["depth"] = d.Depth;
        for (int i = 0; i < lamps.List.Count; i++) a[$"lamp{i}"] = lamps.List[i].left;
        foreach (var m in machines.List) if (m.well != null) { a["well"] = m.well.depth * 10f; a["tank"] = m.fluids[0].tank.Total; }
        foreach (var m in machines.List) if (m.column != null && m.column.made > 0) { a["made"] = m.column.made; a["distilled"] = m.fluids.Sum(f => f.tank.Total); }
        foreach (var m in machines.List) if (m.burner != null) a["burner"] = (float)m.burner.used * FluidSim.PartPerCube;     // not its flame: that goes up and down all the time
        foreach (var w in power.Wires) if (w.lost > 0f) { a["wireheat"] = w.heat * 100f; a["wirelost"] = w.lost * 1000f; }
        for (int i = 0; i < tubes.List.Count; i++) { var t = tubes.List[i]; s += $" tube={MaterialDB.Ids[t.mat]}:{t.points.Count}"; a[$"tube{i}"] = t.items.Count; }
        a["fission"] = sim.Fission * 10f;
        a["piped"] = pipes.InPipes; a["pumped"] = pipes.Taken;
        if (deposits.List.Count > 0) a["spring"] = (float)deposits.List[0].left;
        // not the steam: it comes in puffs, any number up to 800 is right
        for (int m = 1; m < Mat.Count; m++) if (m != Mat.Steam && sim.MatCount[m] > 300) a[MaterialDB.Ids[m]] = sim.MatCount[m];
        return (s, a);
    }

    static string Compare((string exact, Dictionary<string, float> about) x, (string exact, Dictionary<string, float> about) y)
    {
        string s = x.exact == y.exact ? "" : $" [{x.exact}] / [{y.exact}]";
        foreach (var k in x.about.Keys.Union(y.about.Keys))
        {
            x.about.TryGetValue(k, out float p);
            y.about.TryGetValue(k, out float q);
            if (Mathf.Abs(p - q) > Mathf.Max(4f, 0.02f * Mathf.Max(p, q))) s += $" {k}:{p:0}/{q:0}";
        }
        return s == "" ? "same" : s;
    }

    /// What a wall, a belt, a crusher (cannot be of wood) and then a valve would be built of.
    string PickedNow()
    {
        string s = "";
        foreach (var it in new[] { BuildCatalog.Categories[0].Shown[0], BuildCatalog.Find(BuildCatalog.Kind.Conveyor), BuildCatalog.Find(BuildCatalog.Kind.Crusher), BuildCatalog.Find(BuildCatalog.Kind.Valve) })
        {
            build.Select(it);
            s += (s == "" ? "" : "/") + MaterialDB.Ids[build.Material];
        }
        build.Deselect();
        return s;
    }

    IEnumerator SaveTestRun()
    {
        string dir = Path.Combine(Path.GetFullPath(shotDir ?? "shots"), "saves");
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
        SaveSystem.Folder = dir;
        string A = Path.Combine(dir, "a.fgs"), B = Path.Combine(dir, "b.fgs");
        yield return Ticks(1f);
        yield return SaveScene();
        LookAt(new Vector2(SaveX + 150, SaveY + 20) * 2f, 2.4f);
        string fresh = PickedNow();
        build.Select(BuildCatalog.Categories[0].Shown[0]); build.PickMaterial(Mat.Limestone);
        build.Select(BuildCatalog.Find(BuildCatalog.Kind.Conveyor)); build.PickMaterial(Mat.Stone);
        string chosen = PickedNow();

        // ---- saved, loaded, saved again: nothing moves meanwhile
        yield return SaveAs(A);
        saveLog += $" took={saves.Took:0.00}s size={saves.Size / 1024}K";
        paused = true;
        yield return SaveAs(A);
        yield return LoadFrom(A);
        saveLog += $" load={saves.Took:0.00}s{(loadWhy != null ? " " + loadWhy : "")}";
        yield return null;
        yield return SaveAs(B);
        saveLog += $" twice={Differ(A, B)}";
        paused = false;

        // ---- the materials picked for building: of the world, not of the game
        string back = PickedNow();
        build.Forget();
        string anew = PickedNow();
        // an order for a turbine is longer since version 9, for a pole or a wire and any blueprint since 10
        foreach (var s in sites.List.Where(s => s.order == BuildUI.OrderKind.Tube || s.name.Contains("урбина") || s.name == "Опора" || s.name == "Выключатель" || s.name == "Провод").ToArray()) sites.Cancel(s);
        build.Prints.Clear();
        yield return SaveAs(B);
        var older = SaveFile.Read(B, out var about);
        older["build"].version = 7;                 // had no materials: the tail is not read
        SaveFile.Write(B, about, about.picture, older.Values.ToList());
        yield return LoadFrom(B);
        saveLog += $" picked=[new {fresh}, chosen {chosen}, loaded {back}, forgotten {anew}, v7 {PickedNow()}{(loadWhy != null ? " " + loadWhy : "")}]";
        yield return LoadFrom(A);

        // ---- twins: this world is the loaded one, its twin is loaded from the same file again
        yield return Ticks(60f);
        sim.RequestStats();
        yield return new WaitForSecondsRealtime(0.3f);
        var one = Sum();
        yield return LoadFrom(A);
        yield return Ticks(60f);
        sim.RequestStats();
        yield return new WaitForSecondsRealtime(0.3f);
        var two = Sum();
        saveLog += $" twins={Compare(one, two)}";
        File.WriteAllText(Path.Combine(dir, "twins.txt"), $"{one.exact}\n{string.Join(" ", one.about)}\n{two.exact}\n{string.Join(" ", two.about)}\n");

        // ---- the orders are paid
        yield return LoadFrom(A);
        int wasV = valves.List.Count, wasM = machines.List.Count, wasL = lamps.List.Count, wasD = drills.List.Count, wasW = sim.Wheels.Count;
        string list = string.Join("+", sites.List.Select(s => $"{s.name} {s.have}/{s.need}"));
        foreach (var s in sites.List.ToArray()) if (sites.List.Contains(s)) sites.Deliver(s, s.item, s.need);
        yield return Ticks(1f);
        var v = valves.List[valves.List.Count - 1];
        saveLog += $" sites=[{list} -> {sites.List.Count} left, valves+{valves.List.Count - wasV} machines+{machines.List.Count - wasM} lamps+{lamps.List.Count - wasL} drills+{drills.List.Count - wasD} wheels+{sim.Wheels.Count - wasW}, filter {(v.mask == 1ul << Mat.Sand ? "kept" : "LOST")}, store {MaterialDB.Ids[machines.List[6].mat]}]";
        saveLog += $" hand={tools.Held}×{MaterialDB.Ids[tools.HeldMat]}";
        yield return TakePicture(Path.Combine(dir, "orders.png"));

        // ---- broken files
        var good = File.ReadAllBytes(A);
        int still = machines.List.Count;
        var broken = new Dictionary<string, byte[]> { ["cut"] = good.Take(good.Length / 2).ToArray(), ["flip"] = good.ToArray(), ["newer"] = good.ToArray(), ["text"] = System.Text.Encoding.UTF8.GetBytes("hello, this is no saved game at all, really"), ["empty"] = new byte[0] };
        broken["flip"][good.Length * 2 / 3] ^= 0x40;
        broken["newer"][4] = 99;
        foreach (var kv in broken)
        {
            string p = Path.Combine(dir, kv.Key + ".fgs");
            File.WriteAllBytes(p, kv.Value);
            yield return LoadFrom(p);
            saveLog += $" {kv.Key}={(loadWhy == null ? "LOADED" : machines.List.Count == still ? "refused" : "HARMED")}";
        }
        // a chunk of a later version of the game, and one that is missing
        var chunks = SaveFile.Read(A, out var info);
        chunks.Remove("lamps");
        chunks["future"] = SaveFile.Chunk.Of("future", 7, good, 1000);
        SaveFile.Write(B, info, info.picture, chunks.Values.ToList());
        yield return LoadFrom(B);
        saveLog += $" future={(loadWhy == null && machines.List.Count > 5 && lamps.List.Count == 0 ? "fine" : "BAD " + loadWhy)}";
        // from before the materials were upgrades: an electric drill and a stone sawmill
        yield return LoadFrom(A);
        machines.List.Find(m => m.kind == MachineKind.Sawmill).mat = Mat.Stone;
        yield return SaveAs(B);
        chunks = SaveFile.Read(B, out info);
        var was = new MemoryStream();
        using (var w = new SaveWriter(was)) { w.Write(3); foreach (string id in new[] { "turbine", "electroDrill", "mine" }) { w.Write(id); w.Write(1); } }
        chunks["upgrades"] = SaveFile.Chunk.Of("upgrades", 1, was.ToArray(), (int)was.Length);
        SaveFile.Write(B, info, info.picture, chunks.Values.ToList());
        yield return LoadFrom(B);
        string got = string.Join("+", ups.List.Where(u => u.level > 0).Select(u => u.id));
        saveLog += $" old={(loadWhy == null && got == "mine+copper+iron+dynamo" && machines.List.Find(m => m.kind == MachineKind.Sawmill).mat == Mat.Copper ? "fine" : $"BAD {loadWhy} {got}")}";

        // ---- the quick save keeps the one before it, the automatic ones take turns
        for (int i = 0; i < 2; i++) { saves.Quick(); while (saves.Saving) yield return null; }
        for (int i = 0; i < 4; i++) { saves.Auto(); while (saves.Saving) yield return null; }
        saves.QuickLoad();
        while (saves.Loading) yield return null;
        saveLog += $" files={string.Join("+", Directory.GetFiles(dir, "*o*.fgs").Concat(Directory.GetFiles(dir, "quick*.fgs")).Select(Path.GetFileNameWithoutExtension).Distinct().OrderBy(n => n))}";

        // ---- many saves in a row
        yield return LoadFrom(A);
        long Memory() { GC.Collect(); return (GC.GetTotalMemory(true) + UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()) >> 20; }
        for (int i = 0; i < 10; i++) yield return SaveAs(B);
        long before = Memory();
        for (int i = 0; i < 40; i++) yield return SaveAs(B);
        saveLog += $" many={before}->{Memory()}MB done";
        yield return new WaitForSecondsRealtime(1.2f);
        quitFrames = 3;
    }

    IEnumerator TakePicture(string path)
    {
        ScreenCapture.CaptureScreenshot(path);
        yield return null;
        yield return null;
    }
}
