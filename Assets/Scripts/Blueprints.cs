using System;
using System.Collections.Generic;
using UnityEngine;

/// A saved piece of the player's own buildings. Positions are cubes from its bottom left corner.
public class Blueprint
{
    public struct CubeAt { public Vector2Int at; public int mat, flags; }
    public class MachineAt { public Vector2Int at; public MachineKind kind; public int turn, mat; public Recipe recipe; public ulong[] masks; public float[] set; }      // set: MachineSystem.SettingsOf
    public struct DrillAt { public Vector2Int at; public int mat, w; }
    public class ValveAt { public Vector2Int at; public int rot, mat, belt; public bool filter; public ulong mask, cells; }
    public struct WheelAt { public Vector2 center; public float radius; public int mat, dynamo, rows; }
    public struct WireAt { public Vector2 from, to; public int mat; }
    public struct SwitchAt { public Vector2Int at; public float limit; }
    public struct PipeAt { public Vector2Int a, b; public int mat; public ulong mask; }     // mask: what its free beginning lets in

    public string name;
    public Vector2Int size;
    public readonly List<CubeAt> cubes = new List<CubeAt>();
    public readonly List<MachineAt> machines = new List<MachineAt>();
    public readonly List<DrillAt> drills = new List<DrillAt>();
    public readonly List<ValveAt> valves = new List<ValveAt>();
    public struct LampAt { public Vector2Int at; public int mat; }
    public readonly List<LampAt> lamps = new List<LampAt>();
    public readonly List<WheelAt> wheels = new List<WheelAt>();
    public readonly List<Vector2Int> poles = new List<Vector2Int>();
    public readonly List<SwitchAt> switches = new List<SwitchAt>();
    public readonly List<WireAt> wires = new List<WireAt>();        // both ends are in it
    public readonly List<PipeAt> pipes = new List<PipeAt>();
    public struct TubeAt { public Vector2Int[] way; public int mat; }       // its mouths are among the machines
    public readonly List<TubeAt> tubes = new List<TubeAt>();
    public struct DoserAt { public Vector2Int at; public float rate; }      // at: the belt cube it stands on
    public readonly List<DoserAt> dosers = new List<DoserAt>();
    public struct PumpAt { public Vector2Int at; public bool back; }
    public struct TapAt { public Vector2Int at; public ulong mask; public bool hand; }
    public readonly List<PumpAt> pumps = new List<PumpAt>();
    public readonly List<TapAt> taps = new List<TapAt>();
    public struct DeviceAt { public Vector2Int at; public DeviceKind kind; public SignalSystem.Setup set; }
    public struct LinkAt { public Vector2Int from; public Vector2 to; public int port; public bool off; }
    public readonly List<DeviceAt> devices = new List<DeviceAt>();
    public readonly List<LinkAt> links = new List<LinkAt>();        // both ends are in it
    public readonly SortedDictionary<int, int> price = new SortedDictionary<int, int>();    // item -> pieces, about
    public Texture2D picture;                                                              // one pixel per cube
    public bool Empty => cubes.Count + machines.Count + drills.Count + valves.Count + wheels.Count + lamps.Count + poles.Count + switches.Count + pipes.Count + devices.Count == 0;
}

/// Blueprints: a frame dragged over buildings saves what the player built there, a click puts all of it up elsewhere.
/// - Saved are walls and lines with their looks, and the machines, drills, valves and turbines wholly inside the frame
///   with their recipes and filters; natural ground, goods and liquids are not.
/// - Placing is all or nothing: every cube has to be free. It makes ordinary orders (Site), paid like any other.
/// - How many can be kept is an upgrade.
/// - A copy (Ctrl+C) is framed the same way, but goes straight to the cursor and takes no slot. Any level of the upgrade will do.
public partial class BuildUI
{
    public const int MaxPrintSide = 200;
    const int PrintsPerPage = 7;
    public static int PrintsCategory => BuildCatalog.Categories.Count - 1;

    public readonly List<Blueprint> Prints = new List<Blueprint>();
    public Upgrades Ups;
    Blueprint stamp;                // the one on the cursor
    bool capturing, framing, copying;       // copying: what is framed goes to the cursor
    Blueprint copied;               // the last copy
    Vector2Int frameFrom, frameTo;
    int printNo, printPage;

    public bool PrintMode => capturing || stamp != null;

    public bool Copying => copying && capturing || stamp != null && stamp == copied;

    public void EndPrint() { capturing = framing = copying = false; stamp = null; }

    public void StartCapture()
    {
        if (Ups.BlueprintSlots == 0) { Flash("Сначала откройте «Чертежи» в улучшениях (U)"); return; }
        if (Prints.Count >= Ups.BlueprintSlots) { Flash($"Все места заняты ({Prints.Count}): удалите ненужный чертёж или улучшите «Чертежи» (U)"); return; }
        Deselect();
        capturing = true;
        Picked?.Invoke();
    }

    /// Frame first, then place what was in it: everything of it, with all its settings and nothing inside.
    public void StartCopy()
    {
        if (Ups.BlueprintSlots == 0) { Flash("Копирование откроется вместе с «Чертежами» в улучшениях (U)"); return; }
        Deselect();
        capturing = copying = true;
        Picked?.Invoke();
    }

    public void PickPrint(Blueprint b)
    {
        Deselect();
        stamp = b;
        Picked?.Invoke();
    }

    /// Mouse in the world while framing or placing.
    public void HandlePrint(Vector2 world, bool down, bool held)
    {
        if (!frozenHover) hoverWorld = world;
        if (stamp != null)
        {
            RefreshPrintHover();
            if (!down) return;
            if (!Free && Land.Foreign(new RectInt(StampAt, stamp.size)) is Vector2Int far) { Land.Ask(far); return; }
            doing = act = new Deed { free = Free, gen = Sites.Generation };
            PlacePrint(stamp, StampAt);
            doing = null;
            return;
        }
        var q = CubeAt(world);
        if (down) { frameFrom = q; framing = true; }
        if (!framing) return;
        frameTo = new Vector2Int(Mathf.Clamp(q.x, frameFrom.x - MaxPrintSide + 1, frameFrom.x + MaxPrintSide - 1), Mathf.Clamp(q.y, frameFrom.y - MaxPrintSide + 1, frameFrom.y + MaxPrintSide - 1));
        if (held) return;
        framing = false;
        Capture(Framed, copying);
    }

    RectInt Framed { get { var lo = Vector2Int.Min(frameFrom, frameTo); return new RectInt(lo, Vector2Int.Max(frameFrom, frameTo) - lo + Vector2Int.one); } }

    public void RefreshPrintHover() { if (stamp != null) view.Follow(StampAt.y - 1, StampAt.y + stamp.size.y + 1); }

    public Vector2Int StampAt => BlockAt(hoverWorld, stamp.size.x, stamp.size.y);

    static bool Inside(RectInt r, RectInt o) => o.xMin >= r.xMin && o.yMin >= r.yMin && o.xMax <= r.xMax && o.yMax <= r.yMax;

    // ------------------------------------------------------------ saving
    public void Capture(RectInt r, bool copy = false)
    {
        int gen = Sites.Generation;
        var v = new CubeView(sim);
        v.Read(r.yMin, r.yMax - 1, ok =>
        {
            if (!ok || gen != Sites.Generation || (copy ? !(copying && capturing) || framing : Prints.Count >= Ups.BlueprintSlots)) return;
            var b = new Blueprint();
            bool cutOff = false;
            Vector2Int lo = r.max, hi = r.min;
            void Grow(RectInt o) { lo = Vector2Int.Min(lo, o.min); hi = Vector2Int.Max(hi, o.max); }
            bool Take(RectInt o)
            {
                if (Inside(r, o)) { Grow(o); return true; }
                cutOff |= r.Overlaps(o);
                return false;
            }
            foreach (var m in Machines.List)
                if (!TubeSystem.IsMouth(m.kind) && Take(m.Rect)) b.machines.Add(new Blueprint.MachineAt { at = m.origin, kind = m.kind, turn = m.turn, mat = m.mat, recipe = m.recipe, masks = m.ports.ConvertAll(p => p.mask).ToArray(), set = MachineSystem.SettingsOf(m) });
            foreach (var t in Tubes.List)
            {
                Vector2Int a = t.points[0], z = a;
                foreach (var q in t.points) { a = Vector2Int.Min(a, q); z = Vector2Int.Max(z, q); }
                if (!Take(new RectInt(a - Vector2Int.one, z - a + 3 * Vector2Int.one))) continue;
                b.tubes.Add(new Blueprint.TubeAt { way = t.points.ToArray(), mat = t.mat });
                foreach (var m in new[] { t.from, t.to }) b.machines.Add(new Blueprint.MachineAt { at = m.origin, kind = m.kind, turn = m.turn, mat = m.mat, masks = new ulong[0] });
            }
            foreach (var d in Drills.List) if (Take(d.Foot)) b.drills.Add(new Blueprint.DrillAt { at = d.pos, mat = d.mat, w = d.w });
            foreach (var l in Valves.List)
                if (Take(ValveSystem.Bounds(l))) b.valves.Add(new Blueprint.ValveAt { at = l.pos, rot = l.rot, mat = l.mat, filter = l.filter, mask = l.mask, cells = l.cells, belt = l.belt });
            foreach (var w in sim.Wheels.List)
            {
                const float C = FluidSim.Cube;
                var a = new Vector2Int(Mathf.FloorToInt((w.center.x - w.radius) / C), Mathf.FloorToInt((w.center.y - w.radius) / C));
                var z = new Vector2Int(Mathf.CeilToInt((w.center.x + w.radius) / C), Mathf.CeilToInt((w.center.y + w.radius) / C));
                if (Take(new RectInt(a, z - a))) b.wheels.Add(new Blueprint.WheelAt { center = w.center, radius = w.radius, mat = w.mat, dynamo = w.dynamo, rows = w.rows });
            }
            foreach (var p in Current.Poles) if (Take(p.Rect)) { if (p.sw == null) b.poles.Add(p.pos); else b.switches.Add(new Blueprint.SwitchAt { at = p.pos, limit = p.sw.limit }); }
            foreach (var p in Pipes.Pipes)
            {
                var from = Vector2Int.Min(p.a, p.b) - Vector2Int.one;
                if (Take(new RectInt(from, Vector2Int.Max(p.a, p.b) + Vector2Int.one - from))) b.pipes.Add(new Blueprint.PipeAt { a = p.a, b = p.b, mat = p.mat, mask = Pipes.Filters.TryGetValue(p.a, out ulong mask) || Pipes.Filters.TryGetValue(p.b, out mask) ? mask : PipeSystem.AllFluids });
            }
            foreach (var u in Pipes.Pumps) if (b.pipes.Exists(p => p.a == u.pipe.a && p.b == u.pipe.b)) b.pumps.Add(new Blueprint.PumpAt { at = u.at, back = u.back });
            foreach (var t in Pipes.Taps) if (b.pipes.Exists(p => p.a == t.at || p.b == t.at)) b.taps.Add(new Blueprint.TapAt { at = t.at, mask = t.mask, hand = t.hand });
            bool Has(object end) => end switch
            {
                PowerSystem.Pole p => b.poles.Contains(p.pos),
                PowerSystem.Switch s => b.switches.Exists(x => x.at == s.pole.pos),
                Terminal side => Has(side.owner),
                Machine m => b.machines.Exists(x => x.at == m.origin && x.kind == m.kind),
                Tube t2 => b.tubes.Exists(x => x.way[0] == t2.points[0]),
                DrillSystem.Drill d => b.drills.Exists(x => x.at == d.pos),
                WheelSystem.Wheel w => b.wheels.Exists(x => x.center == w.center),
                PipeSystem.Pump u => b.pumps.Exists(x => x.at == u.at),
                PipeSystem.Tap t1 => b.taps.Exists(x => x.at == t1.at),
                ValveSystem.Valve v1 => b.valves.Exists(x => x.at == v1.pos),
                DoserSystem.Doser d2 => b.dosers.Exists(x => x.at == d2.at),
                LampSystem.Lamp l1 => b.lamps.Exists(x => x.at == l1.pos),
                SignalSystem.Device d1 => b.devices.Exists(x => x.at == d1.pos),
                _ => false,
            };
            foreach (var l in Current.Wires) if (Has(l.a) && Has(l.b)) b.wires.Add(new Blueprint.WireAt { from = l.from, to = l.to, mat = l.mat });
            foreach (var l in Lamps.List) if (Take(l.Rect)) b.lamps.Add(new Blueprint.LampAt { at = l.pos, mat = l.mat });
            foreach (var d in Dosers.List) if (Take(d.Rect)) b.dosers.Add(new Blueprint.DoserAt { at = d.at, rate = d.rate });
            foreach (var d in Signals.List) if (Take(d.Rect)) b.devices.Add(new Blueprint.DeviceAt { at = d.pos, kind = d.kind, set = d.set.Copy() });
            foreach (var l in Signals.Links) if (Has(l.from) && Has(l.target)) b.links.Add(new Blueprint.LinkAt { from = l.from.pos, to = l.to, port = l.port, off = l.off });
            for (int y = Mathf.Max(0, r.yMin); y < Mathf.Min(r.yMax, FluidSim.CubesH); y++)
            for (int x = Mathf.Max(0, r.xMin); x < Mathf.Min(r.xMax, FluidSim.CubesW); x++)
            {
                var q = new Vector2Int(x, y);
                uint m = v.MatAt(q), f = v.FlagsAt(q);
                if (Buildable(m) || (f & BuildCatalog.FlagBuilt) == 0 || (f & BuildCatalog.FlagValve) != 0 || Taken(q)) continue;
                b.cubes.Add(new Blueprint.CubeAt { at = q, mat = (int)m, flags = (int)(f & (LookFlags | BuildCatalog.FlagBuilt)) });
                Grow(new RectInt(q, Vector2Int.one));
            }
            if (b.Empty) { Flash("В рамке нет ничего построенного"); return; }
            // from here on everything counts from the corner
            b.size = hi - lo;
            for (int i = 0; i < b.cubes.Count; i++) { var c = b.cubes[i]; c.at -= lo; b.cubes[i] = c; }
            foreach (var m in b.machines) m.at -= lo;
            for (int i = 0; i < b.drills.Count; i++) { var d = b.drills[i]; d.at -= lo; b.drills[i] = d; }
            foreach (var l in b.valves) l.at -= lo;
            for (int i = 0; i < b.lamps.Count; i++) { var l = b.lamps[i]; l.at -= lo; b.lamps[i] = l; }
            for (int i = 0; i < b.wheels.Count; i++) { var w = b.wheels[i]; w.center -= (Vector2)lo * FluidSim.Cube; b.wheels[i] = w; }
            for (int i = 0; i < b.poles.Count; i++) b.poles[i] -= lo;
            for (int i = 0; i < b.switches.Count; i++) { var s = b.switches[i]; s.at -= lo; b.switches[i] = s; }
            for (int i = 0; i < b.pipes.Count; i++) { var p = b.pipes[i]; p.a -= lo; p.b -= lo; b.pipes[i] = p; }
            foreach (var t in b.tubes) for (int i = 0; i < t.way.Length; i++) t.way[i] -= lo;
            for (int i = 0; i < b.pumps.Count; i++) { var p = b.pumps[i]; p.at -= lo; b.pumps[i] = p; }
            for (int i = 0; i < b.taps.Count; i++) { var t = b.taps[i]; t.at -= lo; b.taps[i] = t; }
            for (int i = 0; i < b.dosers.Count; i++) { var d = b.dosers[i]; d.at -= lo; b.dosers[i] = d; }
            for (int i = 0; i < b.devices.Count; i++) { var d = b.devices[i]; d.at -= lo; b.devices[i] = d; }
            for (int i = 0; i < b.links.Count; i++) { var l = b.links[i]; l.from -= lo; l.to -= (Vector2)lo * FluidSim.Cube; b.links[i] = l; }
            for (int i = 0; i < b.wires.Count; i++) { var w = b.wires[i]; w.from -= (Vector2)lo * FluidSim.Cube; w.to -= (Vector2)lo * FluidSim.Cube; b.wires[i] = w; }
            Reckon(b);
            b.picture = Paint(b);
            string partly = cutOff ? "Механизмы, которые попали в рамку не целиком, " + (copy ? "не скопированы" : "в чертёж не вошли") : null;
            if (copy)
            {
                if (copied != null) UnityEngine.Object.Destroy(copied.picture);
                b.name = "Копия";
                PickPrint(copied = b);
                if (partly != null) Flash(partly);
                return;
            }
            b.name = $"Чертёж {++printNo}";
            Prints.Add(b);
            printPage = (Prints.Count - 1) / PrintsPerPage;
            OpenCategory = PrintsCategory;
            capturing = false;
            if (partly != null) Flash(partly);
        });
    }

    static void Reckon(Blueprint b)
    {
        void Pay(int item, int n) { b.price.TryGetValue(item, out int had); b.price[item] = had + n; }
        void PayAll(BuildCatalog.Option o) { Pay(o.item, o.count); if (o.alsoCount > 0) Pay(o.also, o.alsoCount); }
        var byItem = new Dictionary<int, int>();
        foreach (var c in b.cubes) { int item = BuildCatalog.PaidWith(c.mat, (uint)c.flags); byItem.TryGetValue(item, out int had); byItem[item] = had + 1; }
        foreach (var kv in byItem) Pay(kv.Key, BuildCatalog.CubePrice(kv.Value));
        foreach (var m in b.machines) PayAll(MachineSystem.PriceOf(m.kind, m.mat));
        foreach (var d in b.drills) PayAll(DrillSystem.PriceOf(d.w, d.mat));
        foreach (var l in b.valves) Pay(MaterialDB.ItemOf[l.mat], ValvePrice);
        foreach (var l in b.lamps) { var o = BuildCatalog.OptionOf(BuildCatalog.Kind.Lamp, l.mat); Pay(o.item, o.count); }
        foreach (var w in b.wheels)
        {
            Pay(MaterialDB.ItemOf[w.mat], TurbinePrice(w.radius, w.rows));
            if (w.dynamo != 0) PayAll(BuildCatalog.OptionOf(BuildCatalog.Kind.Dynamo, w.dynamo));
        }
        foreach (var _ in b.poles) PayAll(PolePrice(false));
        foreach (var _ in b.switches) PayAll(PolePrice(true));
        foreach (var l in b.wires) Pay(MaterialDB.ItemOf[l.mat], PowerSystem.WirePrice(l.from, l.to));
        foreach (var p in b.pipes) Pay(MaterialDB.ItemOf[p.mat], PipeSystem.Price(p.a, p.b));
        foreach (var tube in b.tubes) Pay(MaterialDB.ItemOf[tube.mat], TubeSystem.Price(tube.way));
        foreach (var _ in b.pumps) PayAll(BuildCatalog.OptionOf(BuildCatalog.Kind.Pump, Mat.Metal));
        foreach (var _ in b.taps) PayAll(BuildCatalog.OptionOf(BuildCatalog.Kind.Tap, Mat.Copper));
        foreach (var _ in b.dosers) PayAll(DoserPrice);
        foreach (var d in b.devices) PayAll(SignalSystem.PriceOf(d.kind));
        foreach (var l in b.links) Pay(Mat.CopperIngot, SignalSystem.WirePrice(DeviceMid(l.from), l.to));
    }

    Texture2D Paint(Blueprint b)
    {
        int w = b.size.x, h = b.size.y;
        var px = new Color[w * h];
        void Dot(int x, int y, Color c) { if (x >= 0 && y >= 0 && x < w && y < h) { c.a = 1f; px[y * w + x] = c; } }
        Color Col(int mat) => sim.MatTable[mat].color;
        foreach (var l in b.wires)
            for (int i = 0; i <= 80; i++) { var q = CubeAt(PowerSystem.At(l.from, l.to, i / 80f)); Dot(q.x, q.y, PowerSystem.LookOf(l.mat).c); }
        foreach (var p in b.pipes)
            for (int i = 0; i <= 160; i++) { var q = Vector2.Lerp(p.a, p.b, i / 160f); Dot((int)q.x, (int)q.y, Color.Lerp(Col(p.mat), Color.gray, 0.4f)); }
        foreach (var tube in b.tubes)
            for (int k = 1; k < tube.way.Length; k++)
                for (int i = 0; i <= 160; i++) { var q = Vector2.Lerp(tube.way[k - 1], tube.way[k], i / 160f); Dot(Mathf.RoundToInt(q.x), Mathf.RoundToInt(q.y), Color.Lerp(Col(tube.mat), Color.white, 0.3f)); }
        foreach (var d in b.devices) for (int i = 0; i < 9; i++) Dot(d.at.x + i % 3, d.at.y + i / 3, i == 4 ? new Color(0.4f, 0.9f, 0.5f) : new Color(0.5f, 0.5f, 0.54f));
        foreach (var p in b.pumps) for (int i = 0; i < 4; i++) Dot(p.at.x - 1 + (i & 1), p.at.y - 1 + (i >> 1), new Color(0.45f, 0.62f, 0.75f));
        foreach (var tap in b.taps) Dot(tap.at.x, tap.at.y, new Color(0.86f, 0.24f, 0.20f));
        foreach (var p in b.poles)
            for (int y = 0; y < PowerSystem.PoleH; y++)
            for (int x = 0; x < PowerSystem.PoleW; x++) if (x == 0 || y == PowerSystem.PoleH - 1) Dot(p.x + x, p.y + y, new Color(0.45f, 0.3f, 0.2f));
        foreach (var s in b.switches)
            for (int y = 0; y < PowerSystem.PoleH; y++)
            for (int x = 0; x < PowerSystem.SwitchW; x++) if (y == PowerSystem.PoleH - 1 || x == 1 || x == 2) Dot(s.at.x + x, s.at.y + y, y == PowerSystem.PoleH - 1 || y == 0 ? new Color(0.45f, 0.3f, 0.2f) : new Color(0.4f, 0.46f, 0.55f));
        foreach (var l in b.wheels)
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var d = new Vector2(x + 0.5f, y + 0.5f) * FluidSim.Cube - l.center;
                float r = d.magnitude, a = Mathf.Atan2(d.y, d.x);
                if (r < Mathf.Max(4f, l.radius * 0.15f) || (r < l.radius && Mathf.Abs(Mathf.Repeat(a, Mathf.PI / 3f) - Mathf.PI / 6f) * r < 1.6f)) Dot(x, y, Col(l.mat));
            }
        foreach (var c in b.cubes) Dot(c.at.x, c.at.y, (c.flags & BuildCatalog.FlagConveyor) != 0 && ((c.at.x + c.at.y) & 1) == 0 ? Gfx.Shade(Col(c.mat), 0.6f) : Col(c.mat));
        foreach (var m in b.machines)
        {
            var s = MachineSystem.CubesOf(m.kind);
            for (int y = 0; y < s.y; y++)
            for (int x = 0; x < s.x; x++) if (MachineSystem.Body(m.kind, (m.turn & 1) == 1, x, y)) Dot(m.at.x + x, m.at.y + y, Color.Lerp(Col(m.mat), Color.white, 0.15f));
            foreach (var p in MachineSystem.LayoutPorts(m.kind, m.at, m.turn)) Dot(p.cube.x, p.cube.y, p.output ? MachineSystem.OutCol : MachineSystem.InCol);
        }
        foreach (var d in b.drills)
        {
            var f = DrillSystem.Footprint(d.at, d.w);
            for (int y = 0; y < f.height; y++)
            for (int x = 0; x < f.width; x++) if (DrillSystem.Body(d.w, x, y)) Dot(f.x + x, f.y + y, Col(d.mat));
        }
        foreach (var l in b.valves)
            for (int i = 0; i < N * N; i++) if (((l.cells >> i) & 1ul) != 0) Dot(l.at.x + i % N, l.at.y + i / N, Color.Lerp(Col(l.mat), new Color(1f, 0.8f, 0.3f), 0.35f));
        foreach (var d in b.dosers)
            for (int y = 0; y < DoserSystem.Height; y++)
            for (int x = -1; x <= 1; x++) if (x != 0 && y > 0 || y > 2) Dot(d.at.x + x, d.at.y + y, new Color(0.82f, 0.47f, 0.27f));
        foreach (var l in b.lamps) for (int i = 0; i < 4; i++) Dot(l.at.x + (i & 1), l.at.y + (i >> 1), new Color(1f, 0.75f, 0.35f));
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        t.SetPixels(px);
        t.Apply();
        return t;
    }

    void DeletePrint(Blueprint b)
    {
        if (stamp == b) stamp = null;
        Prints.Remove(b);
        UnityEngine.Object.Destroy(b.picture);
        printPage = Mathf.Clamp(printPage, 0, Mathf.Max(0, (Prints.Count - 1) / PrintsPerPage));
    }

    // ------------------------------------------------------------ placing
    static BuildCatalog.Item ItemOf(BuildCatalog.Kind kind, bool filter = false)
    {
        foreach (var c in BuildCatalog.Categories) { var it = c.items.Find(i => i.kind == kind && i.filter == filter); if (it != null) return it; }
        return null;
    }

    /// What cubes with these flags are ordered as.
    static BuildCatalog.Item ItemOf(int flags)
    {
        List<BuildCatalog.Item> plat = BuildCatalog.Categories[0].items, logi = BuildCatalog.Categories[6].items;
        return (flags & BuildCatalog.FlagConveyor) != 0 ? logi[0] : (flags & BuildCatalog.FlagTrough) != 0 ? logi[4]
            : (flags & BuildCatalog.FlagSlope) != 0 ? plat[plat.Count - 1] : plat[0];
    }

    /// The first upgrade that is still missing for it, by name.
    string LockedIn(Blueprint b)
    {
        string Shut(BuildCatalog.Item it, int mat = 0) => it == null ? null : Ups.Locked(it) ? Ups.For(it).name : Ups.Locked(it, mat) ? Ups.For(it, mat).name : null;
        string none = null;
        foreach (var d in b.drills) none ??= Shut(ItemOf(d.w > N ? BuildCatalog.Kind.BigDrill : BuildCatalog.Kind.Drill), d.mat);
        foreach (var w in b.wheels)
        {
            none ??= Shut(ItemOf(w.rows > 1 ? BuildCatalog.Kind.BigTurbine : BuildCatalog.Kind.Turbine), w.mat);
            if (w.dynamo != 0) none ??= Shut(ItemOf(BuildCatalog.Kind.Dynamo), w.dynamo);
        }
        if (b.poles.Count > 0) none ??= Shut(ItemOf(BuildCatalog.Kind.Pole));
        if (b.switches.Count > 0) none ??= Shut(ItemOf(BuildCatalog.Kind.Switch));
        foreach (var l in b.wires) none ??= Shut(ItemOf(BuildCatalog.Kind.Wire), l.mat);
        foreach (var p in b.pipes) none ??= Shut(ItemOf(BuildCatalog.Kind.Pipe), p.mat);
        foreach (var tube in b.tubes) none ??= Shut(ItemOf(BuildCatalog.Kind.Tube), tube.mat);
        if (b.pumps.Count > 0) none ??= Shut(ItemOf(BuildCatalog.Kind.Pump));
        if (b.dosers.Count > 0) none ??= Shut(ItemOf(BuildCatalog.Kind.Doser));
        foreach (var d in b.devices) none ??= Shut(BuildCatalog.DeviceItem(d.kind));
        foreach (var l in b.valves) none ??= Shut(ItemOf(BuildCatalog.Kind.Valve, l.filter), l.mat);
        foreach (var m in b.machines) none ??= Shut(ItemOf(MachineSystem.CatalogKind(m.kind)), m.mat);
        int last = 0;
        foreach (var c in b.cubes) if (c.mat != last) none ??= Shut(ItemOf(c.flags), last = c.mat);
        return none;
    }

    /// Why it cannot stand at `o` (its bottom left corner), null if it can. `bad` gets the cubes in the way.
    string PrintBlocked(Blueprint b, Vector2Int o, List<Vector2Int> bad)
    {
        bad?.Clear();
        if (!Free && LockedIn(b) is string shut) return $"для него нужно улучшение «{shut}» (U)";
        if (o.x < 1 || o.y < 1 || o.x + b.size.x >= FluidSim.CubesW || o.y + b.size.y >= FluidSim.CubesH) return "край мира";
        if (!Free && Land.Foreign(new RectInt(o, b.size)) != null) return "часть земли чужая, сначала купите её";
        if (!view.Covers(o.y, o.y + b.size.y - 1)) return "";         // not read yet
        int taken = 0;
        bool lane = false, clash = false;
        void Test(Vector2Int q)
        {
            bool inLane = OnShotLane(q);
            lane |= inLane;
            if (!inLane && Buildable(view.MatAt(q)) && !Sites.Covers(q)) return;
            taken++;
            bad?.Add(q);
        }
        void Body(RectInt r, Func<int, int, bool> cell)
        {
            for (int y = 0; y < r.height; y++)
            for (int x = 0; x < r.width; x++) if (cell(x, y)) Test(r.min + new Vector2Int(x, y));
        }
        foreach (var c in b.cubes) Test(o + c.at);
        string sky = null, why = null;
        foreach (var m in b.machines)
        {
            Body(new RectInt(o + m.at, MachineSystem.CubesOf(m.kind)), (x, y) => MachineSystem.Body(m.kind, (m.turn & 1) == 1, x, y));
            foreach (var p in MachineSystem.Parts(m.kind, o + m.at)) clash |= Machines.Overlaps(p) || Drills.Overlaps(p) || Sites.Overlaps(p);
            if (m.kind == MachineKind.Launcher) sky ??= SkyBlocked(o + m.at);
        }
        foreach (var d in b.drills)
        {
            var f = DrillSystem.Footprint(o + d.at, d.w);
            Body(f, (x, y) => DrillSystem.Body(d.w, x, y));
            clash |= Machines.Overlaps(f) || Drills.Overlaps(f) || Sites.Overlaps(f);
        }
        foreach (var l in b.valves) Body(new RectInt(o + l.at, new Vector2Int(N, N)), (x, y) => ((l.cells >> (y * N + x)) & 1ul) != 0);
        foreach (var w in b.wheels) lane |= LaneHit((Vector2)o * FluidSim.Cube + w.center, w.radius);
        foreach (var l in b.lamps) { why ??= LampBlocked(o + l.at) is string s ? "лампа: " + s : null; }
        foreach (var d in b.devices) { why ??= DeviceBlocked(o + d.at) is string s ? "прибор: " + s : null; }
        foreach (var p in b.poles) { why ??= PoleBlocked(o + p) is string s ? "опора: " + s : null; }
        foreach (var p in b.switches) { why ??= PoleBlocked(o + p.at, true) is string s ? "выключатель: " + s : null; }
        foreach (var p in b.pipes) { why ??= PipeBlocked(o + p.a, o + p.b) is string s ? "труба: " + s : null; }
        if (lane) return "здесь пролетает снаряд пушки доставки";
        if (sky != null) return sky;
        if (clash) return "мешает другой механизм или стройка";
        if (taken > 0) return $"занято {taken} куб.";
        if (why != null) return why;
        if (b.valves.Count > 0 && Valves.List.Count + b.valves.Count >= FluidSim.MaxValves) return "слишком много клапанов";
        if (b.wheels.Count > 0 && sim.Wheels.Count + b.wheels.Count > WheelSystem.Max) return "слишком много турбин";
        return null;
    }

    public bool PlacePrint(Blueprint b, Vector2Int o)
    {
        string why = PrintBlocked(b, o, null);
        if (why != null) { if (why != "") Flash($"{b.name}: {why}"); return false; }
        foreach (var m in b.machines)
            PlaceMachine(o + m.at, m.kind, m.turn, m.mat, null, m);
        foreach (var d in b.drills) PlaceDrill(o + d.at, d.mat, d.w);
        foreach (var l in b.valves) PlaceValve(o + l.at, ItemOf(BuildCatalog.Kind.Valve, l.filter), l.rot, l.mat, null, l.belt, l.mask);
        var off = (Vector2)o * FluidSim.Cube;
        foreach (var w in b.wheels)
        {
            PlaceTurbine(off + w.center, w.radius, w.mat, w.rows);
            if (w.dynamo != 0) PlaceDynamo(off + w.center, w.dynamo, w.radius);
        }
        foreach (var l in b.lamps) PlaceLamp(o + l.at, l.mat);
        foreach (var p in b.poles) PlacePole(o + p);
        foreach (var p in b.switches) PlacePole(o + p.at, true, p.limit);
        foreach (var p in b.pipes)
        {
            PlacePipe(o + p.a, o + p.b, p.mat);
            if (p.mask != PipeSystem.AllFluids) Pipes.Filters[o + p.a] = Pipes.Filters[o + p.b] = p.mask;
        }
        foreach (var t in b.tubes) OrderTube(Array.ConvertAll(t.way, q => o + q), t.mat);
        foreach (var p in b.pumps) PlacePump(o + p.at, p.back);
        foreach (var t in b.taps) PlaceTap(o + t.at, t.mask, t.hand);
        foreach (var l in b.wires) PlaceWire(off + l.from, off + l.to, l.mat);
        foreach (var d in b.dosers) PlaceDoser(o + d.at, d.rate, true);
        foreach (var d in b.devices) PlaceDevice(o + d.at, d.kind, d.set);
        foreach (var l in b.links) PlaceLink(o + l.from, off + l.to, l.port, l.off);
        // cubes: a site for every 8 x 8 square of one material and kind
        var pieces = new Dictionary<(int, int, int, BuildCatalog.Item), List<Step>>();
        foreach (var c in b.cubes)
        {
            var it = ItemOf(c.flags);
            var key = (c.at.x / 8, c.at.y / 8, c.mat, it);
            if (!pieces.TryGetValue(key, out var list)) pieces[key] = list = new List<Step>();
            list.Add(new Step { q = o + c.at, act = Act.Fill, flags = c.flags });
        }
        foreach (var p in pieces) OrderPiece(p.Value, p.Key.Item4, p.Key.Item3, view, Free, doing);
        return true;
    }

    // ------------------------------------------------------------ drawing
    readonly List<Vector2Int> badCubes = new List<Vector2Int>();
    (Blueprint, Vector2Int, int, int, int, bool, int, int) printKey;
    string printWhy;

    void DrawPrintPreview(bool mouseOverUI)
    {
        if (capturing)
        {
            var c = new Color(0.45f, 0.75f, 1f);
            if (framing)
            {
                var f = Framed;
                var r = MachineSystem.GuiRect(f);
                Gfx.Fill(r, new Color(c.r, c.g, c.b, 0.14f));
                Gfx.Frame(r, c, 2f);
                DrawCursorLabel($"{f.width}×{f.height} куб." + (f.width >= MaxPrintSide || f.height >= MaxPrintSide ? " (больше нельзя)" : ""));
            }
            else if (!mouseOverUI) DrawCursorLabel((copying ? "Что скопировать: " : "Обведите постройки рамкой: ") + "зажмите ЛКМ и ведите");
            return;
        }
        DrawLanes(null);
        if (mouseOverUI && !frozenHover) return;
        var o = StampAt;
        // thousands of cubes: looked at again only when something may have changed
        var key = (stamp, o, view.Stamp, Sites.List.Count, Machines.List.Count, Free, hardFrame, Land.Bought);
        if (!key.Equals(printKey) || printWhy == "") { printKey = key; printWhy = PrintBlocked(stamp, o, badCubes); }
        if (stamp.machines.Exists(m => m.kind == MachineKind.Launcher)) FollowSky();
        var box = MachineSystem.GuiRect(new RectInt(o, stamp.size));
        bool bad = !string.IsNullOrEmpty(printWhy);
        var prev = GUI.color;
        GUI.color = bad ? new Color(1f, 0.6f, 0.55f, 0.55f) : new Color(1f, 1f, 1f, 0.7f);
        GUI.DrawTexture(box, stamp.picture);
        GUI.color = prev;
        for (int i = 0; i < badCubes.Count && i < 600; i++) Gfx.Fill(Gfx.CubeRect(badCubes[i].x, badCubes[i].y), new Color(1f, 0.25f, 0.2f, 0.6f));
        Gfx.Frame(box, bad ? new Color(1f, 0.3f, 0.25f, 0.8f) : new Color(0.45f, 0.75f, 1f, 0.8f), 1f);
        DrawCursorLabel(bad ? $"<color=#ff7a6a>{printWhy}</color>" : Free ? $"{stamp.name}: бесплатно" : $"{stamp.name}: {PrintPrice(stamp, ", ")}");
    }

    string PrintPrice(Blueprint b, string sep)
    {
        var s = new List<string>();
        foreach (var kv in b.price)
        {
            int have = Machines.InStorages(kv.Key);
            s.Add($"<color={(have >= kv.Value ? "#8fe08f" : "#ffd070")}>{kv.Value} × {MaterialDB.Names[kv.Key]}</color>");
        }
        return string.Join(sep, s);
    }

    int PrintSlotsShown => Mathf.Max(6, 1 + Mathf.Clamp(Prints.Count - printPage * PrintsPerPage, 0, PrintsPerPage));     // 6: room for the heading

    /// The section of the build menu: the button that saves, then the saved ones.
    void DrawPrints(Vector2 mouse, ref string hoverText, ref Rect hoverAnchor)
    {
        int slots = Ups.BlueprintSlots;
        var first = new Rect(itemsRect.x + 8, itemsRect.y + 26, itemW, ItemH);
        var prev = GUI.backgroundColor;
        GUI.backgroundColor = capturing && !copying ? new Color(1f, 0.8f, 0.35f) : slots == 0 ? new Color(0.5f, 0.5f, 0.52f) : Color.white;
        if (GUI.Button(first, GUIContent.none, itemButton)) { if (capturing && !copying) EndPrint(); else StartCapture(); }
        GUI.backgroundColor = prev;
        if (capturing && !copying) Frame(first, Gold, 2f);
        GUI.DrawTexture(new Rect(first.center.x - 20, first.y + 6, 40, 40), ToolIcons.Blueprint);
        if (slots == 0) GUI.DrawTexture(new Rect(first.center.x + 6, first.y + 26, 22, 22), ToolIcons.Lock);
        DrawSlotKey(first, 0);
        GUI.Label(new Rect(first.x + 2, first.y + 48, first.width - 4, 34), "Сохранить чертёж", labelCenter);
        if (first.Contains(mouse))
        {
            hoverText = "<b>Сохранить чертёж</b>\nОбведите рамкой свои постройки: стены, ленты, желоба и механизмы целиком вместе с рецептами и фильтрами. " +
                (slots == 0 ? "\n<color=#ffb060>Откройте «Чертежи» в улучшениях (U)</color>" : $"\nЗанято мест: <b>{Prints.Count} из {slots}</b>\n<color=#aaa>Скопировать сразу, без чертежа — Ctrl+C.</color>");
            hoverAnchor = first;
        }
        for (int k = 0; k < PrintsPerPage && printPage * PrintsPerPage + k < Prints.Count; k++)
        {
            var b = Prints[printPage * PrintsPerPage + k];
            var r = new Rect(itemsRect.x + 8 + (k + 1) * (itemW + 4), itemsRect.y + 26, itemW, ItemH);
            var del = new Rect(r.xMax - 18, r.y + 2, 16, 16);
            if (GUI.Button(del, "×", labelCenter)) { DeletePrint(b); return; }      // before the big button: it is on top of it
            GUI.backgroundColor = stamp == b ? new Color(1f, 0.8f, 0.35f) : Color.white;
            if (GUI.Button(r, GUIContent.none, itemButton)) { if (stamp == b) EndPrint(); else PickPrint(b); }
            GUI.backgroundColor = prev;
            if (stamp == b) Frame(r, Gold, 2f);
            float s = Mathf.Min((r.width - 14f) / b.size.x, 44f / b.size.y);
            GUI.DrawTexture(new Rect(r.center.x - b.size.x * s * 0.5f, r.y + 27 - b.size.y * s * 0.5f, b.size.x * s, b.size.y * s), b.picture);
            GUI.Label(new Rect(r.x + 2, r.y + 54, r.width - 4, 28), b.name, labelCenter);
            DrawSlotKey(r, k + 1);
            Fill(del, new Color(0.35f, 0.1f, 0.08f, del.Contains(mouse) ? 1f : 0.7f));
            GUI.Label(new Rect(del.x, del.y - 1, del.width, 18), "×", labelCenter);
            if (r.Contains(mouse))
            {
                hoverText = del.Contains(mouse) ? $"Удалить «{b.name}»" : $"<b>{b.name}</b>  <color=#aaa>{b.size.x}×{b.size.y} кубов</color>\n<b>Цена:</b>\n{PrintPrice(b, "\n")}\n<color=#aaa>Клик — взять, потом ЛКМ в мире — поставить целиком</color>";
                hoverAnchor = r;
            }
        }
        int pages = (Prints.Count + PrintsPerPage - 1) / PrintsPerPage;
        if (pages < 2) return;
        var pr = new Rect(itemsRect.xMax - 96, itemsRect.y + 4, 88, 20);
        if (GUI.Button(new Rect(pr.x, pr.y, 22, 20), "<")) printPage = Mathf.Max(0, printPage - 1);
        GUI.Label(new Rect(pr.x + 22, pr.y + 2, 44, 18), $"{printPage + 1}/{pages}", labelCenter);
        if (GUI.Button(new Rect(pr.x + 66, pr.y, 22, 20), ">")) printPage = Mathf.Min(pages - 1, printPage + 1);
    }
}
