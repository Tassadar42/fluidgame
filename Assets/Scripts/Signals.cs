using System;
using System.Collections.Generic;
using UnityEngine;

/// What a device of the automation does. The numbers are in saved games: new ones go to the end.
public enum DeviceKind : byte { Lever, Heat, Matter, Gauge, Not, Siren, Logic, Compare, Math, Memory, Timer }

/// Sensors, logic and the wires between them (after Oxygen Not Included and Factorio, but one kind of wire and one signal).
/// - A signal is a number; more than nothing is "on". A wire leads one way, from a device to another one or to something that
///   works: a drill, a machine, a pump, a valve, a gate, a turbine, a lamp.
/// - Devices are worked out ten times a second of the game, all at once, each from what the others gave the time before: a
///   ring of them swings and never hangs.
/// - Devices have no cubes: they are boxes of stone in front of everything, nothing burns or melts them. A sensor looks at a
///   point up to EyeReach cubes away (SenseK).
/// Building: Signaling.cs, looks and panels: SignalArt.cs.
public partial class SignalSystem
{
    /// What the player has set.
    public class Setup
    {
        public int mode;                // logic, compare, math, timer: which one; siren: Alerts.Level; gauge: what it reads
        public bool on;                 // lever
        public bool less;               // sensor: on below `at` instead of from it
        public bool number;             // gives the number itself, not 1
        public float at, gap;           // where it switches and how far back it has to go; timer: the two times, s
        public Vector2Int eye;          // sensor: the point it looks at, cubes from its middle
        public ulong mask;              // matter: what it looks for...
        public bool solid;              // ...walls and rock too
        public int side = 1;            // ...in a square this many cubes wide
        public int item;                // gauge on a storage: what to count
        public string text = "";        // siren
        public Setup Copy() => (Setup)MemberwiseClone();

        public static Setup Of(DeviceKind kind)
        {
            switch (kind)
            {
                case DeviceKind.Heat: return new Setup { at = 100f, gap = 5f };
                case DeviceKind.Matter: return new Setup { at = 1f, mask = 1ul << Mat.Water };
                case DeviceKind.Gauge: return new Setup { at = 90f, gap = 10f };
                case DeviceKind.Siren: return new Setup { mode = 1, text = "Внимание: сработал датчик" };
                case DeviceKind.Timer: return new Setup { at = 5f, gap = 5f };
                default: return new Setup();
            }
        }
    }

    public class Device
    {
        public Vector2Int pos;          // bottom left cube
        public DeviceKind kind;
        public Setup set;
        public float value;             // what it gives
        public bool on;                 // past its mark (sensor), remembers (memory)
        public float since;             // timer, lever as a button: s
        public float read;              // sensor: the last reading
        public bool known;              // there is one
        public object seen;             // gauge: what it reads
        // worked out anew every time
        public float a, b, next;
        public int inA, inB, litA;
        public RectInt Rect => new RectInt(pos, new Vector2Int(Side, Side));
        public Vector2 Center => ((Vector2)pos + Vector2.one * (Side * 0.5f)) * Cube;
        public Vector2Int Mid => pos + Vector2Int.one * (Side / 2);
        public Vector2Int Eye => Mid + set.eye;
        public bool Senses => kind == DeviceKind.Heat || kind == DeviceKind.Matter || kind == DeviceKind.Gauge;
        public bool Takes => !Senses && kind != DeviceKind.Lever;
        public bool Gives => kind != DeviceKind.Siren;
        public bool TwoInputs => kind == DeviceKind.Compare || kind == DeviceKind.Math || kind == DeviceKind.Memory;
    }

    /// A wire: from a device to what it tells.
    public class Link
    {
        public Device from;
        public Vector2 to;              // where it is fixed to the target
        public object target;
        public int port;                // of a device with two inputs: 0 A, 1 B
        public bool off;                // the signal stops (closes, brakes) the thing instead of letting it go
    }

    public const int Side = 3, EyeReach = 16, WireReach = 60, CubesPerIngot = 10, Most = 256;
    const float Cube = FluidSim.Cube;
    const int Every = 6, SenseEvery = 12;       // ticks

    public readonly List<Device> List = new List<Device>();
    public readonly List<Link> Links = new List<Link>();
    public Device Selected;

    readonly FluidSim sim;
    readonly MachineSystem machines;
    readonly DrillSystem drills;
    readonly ValveSystem valves;
    readonly PipeSystem pipes;
    readonly LampSystem lamps;
    public DoserSystem Dosers;
    public PowerSystem Power;           // its switches can be told, its wires looked at
    int tick = Every * 5 - 1;           // the first time everything is looked up
    int gen;
    public System.Action<string> Say = _ => { };

    public SignalSystem(FluidSim sim, MachineSystem machines, DrillSystem drills, ValveSystem valves, PipeSystem pipes, LampSystem lamps)
    { this.sim = sim; this.machines = machines; this.drills = drills; this.valves = valves; this.pipes = pipes; this.lamps = lamps; }

    public void Clear()
    {
        List.Clear(); Links.Clear(); told.Clear(); before.Clear();
        Selected = Aiming = null;
        tick = Every * 5 - 1;
        gen++;
    }

    public static bool Golden(DeviceKind k) => k >= DeviceKind.Logic;
    public static BuildCatalog.Option PriceOf(DeviceKind k) => BuildCatalog.DeviceItem(k).options[0];
    public static string NameOf(DeviceKind k) => BuildCatalog.DeviceItem(k).name;
    public static int WirePrice(Vector2 a, Vector2 b) => Mathf.Max(1, Mathf.CeilToInt(Length(a, b) / CubesPerIngot));
    public static float Length(Vector2 a, Vector2 b) => Vector2.Distance(a, b) / Cube;

    // ------------------------------------------------------------ what there is
    public Device At(Vector2 world) { var q = BuildUI.CubeAt(world); return List.Find(d => d.Rect.Contains(q)); }
    public bool Overlaps(RectInt r) => List.Exists(d => d.Rect.Overlaps(r));

    public Device Add(Vector2Int pos, DeviceKind kind, Setup set)
    {
        if (List.Count >= Most) return null;
        var d = new Device { pos = pos, kind = kind, set = set ?? Setup.Of(kind) };
        List.Add(d);
        if (kind == DeviceKind.Gauge) { d.seen = SeenBy(d); if (d.seen == null) LookNear(d); }
        return d;
    }

    /// Its wires go with it.
    public int Remove(Device d)
    {
        if (!List.Remove(d)) return 0;
        int copper = 0;
        foreach (var l in Links) if (l.from == d || l.target == d) copper += WirePrice(l.from.Center, l.to);
        Links.RemoveAll(l => l.from == d || l.target == d);
        if (Selected == d) Selected = null;
        if (Aiming == d) Aiming = null;
        return copper;
    }

    /// What can be told something at a point of the world, null: nothing there. Devices come first: they are in front.
    public object ThingAt(Vector2 w)
    {
        var d = At(w);
        if (d != null) return d.Takes ? d : null;
        return Dosers?.At(w) ?? (object)pipes.PumpAt(w) ?? pipes.TapAt(w) ?? drills.At(w) ?? (object)machines.At(w) ?? valves.At(w) ?? (object)lamps.At(w)
            ?? (object)sim.Wheels.List.Find(o => Vector2.Distance(o.center, w) < o.radius) ?? Power?.PoleAt(w)?.sw;
    }

    /// What a gauge can look at: also poles and wires, which nobody can tell anything.
    object SightAt(Vector2 w, float near = 0f)
    {
        var o = ThingAt(w);
        return o is Device || At(w) != null ? null : o ?? Power?.PoleAt(w) ?? (object)Power?.WireAt(w, near);
    }

    bool Alive(object o) => o switch
    {
        Device d => List.Contains(d),
        Machine m => machines.List.Contains(m),
        DrillSystem.Drill d => drills.List.Contains(d),
        ValveSystem.Valve v => valves.List.Contains(v),
        PipeSystem.Pump p => pipes.Pumps.Contains(p),
        PipeSystem.Tap t => pipes.Taps.Contains(t),
        DoserSystem.Doser d => Dosers.List.Contains(d),
        LampSystem.Lamp l => lamps.List.Contains(l),
        WheelSystem.Wheel w => sim.Wheels.List.Contains(w),
        PowerSystem.Switch s => Power.Poles.Contains(s.pole),
        PowerSystem.Pole l => Power.Poles.Contains(l),
        PowerSystem.Wire l => Power.Wires.Contains(l),
        _ => false,
    };

    public static string NameOf(object o) => o switch
    {
        Device d => NameOf(d.kind),
        Machine m => MachineSystem.NameOf(m.kind),
        DrillSystem.Drill d => d.Name,
        ValveSystem.Valve v => v.filter ? "Клапан с фильтром" : "Клапан",
        PipeSystem.Pump _ => "Насос",
        PipeSystem.Tap _ => "Вентиль",
        DoserSystem.Doser _ => "Дозатор",
        LampSystem.Lamp _ => "Лампа",
        WheelSystem.Wheel big => big.Big ? "Большая турбина" : "Турбина",
        PowerSystem.Switch _ => "Выключатель",
        PowerSystem.Pole _ => "Сеть у опоры",
        PowerSystem.Wire _ => "Провод",
        _ => "ничего",
    };

    /// What a signal does to a thing.
    public static string Verb(object o, bool off) => o switch
    {
        ValveSystem.Valve _ => off ? "закрывает" : "открывает",
        PipeSystem.Tap _ => off ? "закрывает" : "открывает",
        DoserSystem.Doser _ => off ? "закрывает" : "открывает",
        Machine m when m.gate != null => off ? "закрывает" : "открывает",
        Machine m when m.drive != null => off ? "втягивает" : "выдвигает",
        WheelSystem.Wheel _ => off ? "тормозит" : "отпускает",
        PowerSystem.Switch _ => off ? "размыкает" : "замыкает",
        _ => off ? "выключает" : "включает",
    };

    /// Where a wire to a thing ends: a device's middle, a wheel's axle, else the spot that was clicked.
    public static Vector2 Fix(object o, Vector2 clicked) => o switch
    {
        Device d => d.Center,
        WheelSystem.Wheel w => w.center,
        PipeSystem.Pump p => (Vector2)p.at * Cube,
        PipeSystem.Tap t => (Vector2)t.at * Cube,
        ValveSystem.Valve v => v.Center,
        DoserSystem.Doser d => d.Head,
        LampSystem.Lamp l => l.Center,
        PowerSystem.Switch s => s.pole.Center,
        _ => clicked,
    };

    public Link Between(Device from, object target) => Links.Find(l => l.from == from && l.target == target);

    /// What a new wire does to a thing: a brake and a tap are there to stop something, all else to work.
    public static bool Stops(object o) => o is WheelSystem.Wheel || o is PipeSystem.Tap;

    public Link Connect(Device from, Vector2 to, int port = -1, bool? off = null)
    {
        var o = ThingAt(to);
        if (from == null || o == null || !from.Gives || o == from || Between(from, o) != null) return null;
        var l = new Link { from = from, target = o, to = Fix(o, to), off = off ?? Stops(o) };
        if (o is Device d && d.TwoInputs) l.port = port >= 0 ? port : Links.Exists(x => x.target == o && x.port == 0) ? 1 : 0;
        Links.Add(l);
        return l;
    }

    public void Disconnect(Link l) { Links.Remove(l); }

    // ------------------------------------------------------------ working
    public void Update(float dt)
    {
        tick++;
        if (tick % Every != 0) return;
        if (tick % (Every * 5) == 0) Check();
        if (List.Count == 0 && told.Count == 0) return;
        float step = dt * Every;
        foreach (var d in List) { d.a = d.b = 0f; d.inA = d.inB = d.litA = 0; }
        foreach (var l in Links)
        {
            if (!(l.target is Device d)) continue;
            float v = l.from.value;
            if (l.port == 1) { d.b = d.inB == 0 ? v : Mathf.Max(d.b, v); d.inB++; continue; }
            d.a = d.inA == 0 ? v : Mathf.Max(d.a, v);
            d.inA++;
            if (v > 0f) d.litA++;
        }
        foreach (var d in List) d.next = Work(d, step);
        foreach (var d in List)
        {
            d.value = float.IsNaN(d.next) || float.IsInfinity(d.next) ? 0f : d.next;
            if (d.kind == DeviceKind.Siren && d.value > 0f && tick % (Every * 5) == 0)
                Alerts.Trouble(Alerts.Kind.Signal, (Alerts.Level)Mathf.Clamp(d.set.mode, 0, 2), string.IsNullOrWhiteSpace(d.set.text) ? "Сигнал" : d.set.text, new Rect((Vector2)d.pos * Cube, Vector2.one * Side * Cube));
        }
        Order();
        if (tick % SenseEvery == 0) Sense();
    }

    static float One(bool on) => on ? 1f : 0f;

    float Work(Device d, float dt)
    {
        var s = d.set;
        switch (d.kind)
        {
            case DeviceKind.Lever:
                if (s.mode == 1 && s.on && (d.since += dt) > 1f) { s.on = false; d.since = 0f; }
                return One(s.on);
            case DeviceKind.Heat: case DeviceKind.Matter: case DeviceKind.Gauge:
                if (d.kind == DeviceKind.Gauge) { d.known = Gauge(d.seen, s, out d.read); }
                if (!d.known) { d.on = false; return 0f; }
                d.on = s.less ? d.read < s.at + (d.on ? s.gap : 0f) : d.read >= s.at - (d.on ? s.gap : 0f);
                return s.number ? d.read : One(d.on);
            case DeviceKind.Not: return One(d.a <= 0f);
            case DeviceKind.Siren: return One(d.a > 0f);
            case DeviceKind.Logic:
                return One(s.mode == 0 ? d.inA > 0 && d.litA == d.inA : s.mode == 1 ? d.litA > 0 : d.litA % 2 == 1);
            case DeviceKind.Compare:
            {
                float b = d.inB > 0 ? d.b : s.at, slack = d.on ? s.gap : 0f;
                d.on = d.inA > 0 && (s.mode == 0 ? d.a > b - slack : s.mode == 1 ? d.a < b + slack : (Mathf.Abs(d.a - b) <= Mathf.Max(s.gap, 0.001f)) == (s.mode == 2));
                return !d.on ? 0f : s.number ? d.a : 1f;
            }
            case DeviceKind.Math:
            {
                float b = d.inB > 0 ? d.b : s.at;
                return s.mode switch { 0 => d.a + b, 1 => d.a - b, 2 => d.a * b, 3 => b == 0f ? 0f : d.a / b, 4 => Mathf.Min(d.a, b), _ => Mathf.Max(d.a, b) };
            }
            case DeviceKind.Memory:
                if (d.b > 0f) d.on = false;
                else if (d.a > 0f) d.on = true;
                return One(d.on);
            default:
                if (s.mode == 0) { d.since = d.a > 0f ? d.since + dt : 0f; return One(d.a > 0f && d.since >= s.at); }
                if (s.mode == 1) { d.since = d.a > 0f ? s.at : Mathf.Max(0f, d.since - dt); return One(d.a > 0f || d.since > 0f); }
                if (d.inA > 0 && d.a <= 0f) { d.since = 0f; return 0f; }
                bool lit = d.since < s.at;
                d.since += dt;
                if (d.since >= s.at + s.gap) d.since = 0f;
                return One(lit);
        }
    }

    Dictionary<object, int> told = new Dictionary<object, int>(), before = new Dictionary<object, int>();

    /// Wires that let a thing go: one that is on will do. Wires that stop it: any of them does.
    void Order()
    {
        (told, before) = (before, told);
        told.Clear();
        pushed.Clear();
        foreach (var l in Links)
        {
            if (l.target == null || l.target is Device) continue;
            told.TryGetValue(l.target, out int bits);
            bool on = l.from.value > 0f;
            if (l.target is Machine { drive: not null } m) { Push(m, l); continue; }
            told[l.target] = bits | (l.off ? on ? 4 : 8 : on ? 3 : 1);
        }
        foreach (var kv in told) Tell(kv.Key, Goes(kv.Value));
        foreach (var o in before.Keys) if (!told.ContainsKey(o)) Tell(o, true, true);
    }

    readonly Dictionary<Machine, int> pushed = new Dictionary<Machine, int>();

    /// A drive takes numbers too: so many cubes out; 1 is all the way. Of several wires the one that wants most has its way.
    void Push(Machine m, Link l)
    {
        int length = MachineSystem.DriveLength(m.turn);
        float v = l.from.value;
        int n = v <= 0f ? 0 : v < 1.01f ? length : Mathf.Min(length, Mathf.RoundToInt(v));
        if (l.off) n = length - n;
        pushed.TryGetValue(m, out int most);
        pushed[m] = Mathf.Max(most, n);
        told[m] = pushed[m] > 0 ? 3 : 1;
    }

    static bool Goes(int bits) => (bits & 4) == 0 && ((bits & 1) == 0 || (bits & 2) != 0);

    /// Null: nobody tells it anything.
    public bool? Told(object o) => o != null && told.TryGetValue(o, out int bits) ? Goes(bits) : (bool?)null;

    void Tell(object o, bool works, bool free = false)
    {
        switch (o)
        {
            case Machine m when m.drive != null: if (!free) m.drive.want = pushed[m]; break;
            case Machine m when m.gate != null: if (!free) m.gate.want = works ? 0 : MachineSystem.GateLength(m.turn); break;
            case Machine m: m.Off = !works; break;
            case DrillSystem.Drill d: d.Off = !works; break;
            case PipeSystem.Pump p: p.Off = !works; break;
            case PipeSystem.Tap t: t.shut = !works; break;
            case ValveSystem.Valve v: valves.Shut(v, !works); break;
            case DoserSystem.Doser d: Dosers.Switch(d, works); break;
            case LampSystem.Lamp l: lamps.Switch(l, works); break;
            case WheelSystem.Wheel w: w.held = !works; break;
            case PowerSystem.Switch s: Power.Tell(s, works); break;
        }
    }

    /// What wires and gauges hang on may have gone, or something else of its kind stands there now.
    void Check()
    {
        for (int i = Links.Count - 1; i >= 0; i--)
        {
            var l = Links[i];
            if (l.target != null && Alive(l.target)) continue;
            var o = ThingAt(l.to);
            if (o != null && (l.target == null || o.GetType() == l.target.GetType()) && Between(l.from, o) == null) { l.target = o; continue; }
            Links.RemoveAt(i);
            machines.Refund(l.from.Center, Mat.CopperIngot, WirePrice(l.from.Center, l.to));
        }
        foreach (var d in List) if (d.kind == DeviceKind.Gauge && !Alive(d.seen)) d.seen = SeenBy(d);
    }

    // ------------------------------------------------------------ sensors
    readonly List<Device> asked = new List<Device>();
    readonly List<FluidSim.SenseGpu> senses = new List<FluidSim.SenseGpu>();
    bool sensing;

    void Sense()
    {
        if (sensing) return;
        asked.Clear(); senses.Clear();
        foreach (var d in List)
        {
            if ((d.kind != DeviceKind.Heat && d.kind != DeviceKind.Matter) || senses.Count >= FluidSim.MaxSenses) continue;
            var q = d.Eye;
            asked.Add(d);
            senses.Add(new FluidSim.SenseGpu { x = q.x, y = q.y, side = d.kind == DeviceKind.Matter ? d.set.side : 1, solid = d.set.solid ? 1u : 0u, mask0 = (uint)d.set.mask, mask1 = (uint)(d.set.mask >> 32) });
        }
        if (asked.Count == 0) return;
        sensing = true;
        int was = gen;
        sim.RunSenses(senses, r =>
        {
            sensing = false;
            if (r == null || was != gen) return;
            for (int i = 0; i < asked.Count; i++)
            {
                asked[i].read = asked[i].kind == DeviceKind.Heat ? r[i].x : r[i].y;
                asked[i].known = true;
            }
        });
    }

    object SeenBy(Device d)
    {
        return SightAt(((Vector2)d.Eye + Vector2.one * 0.5f) * Cube, 2f * Cube);
    }

    /// A gauge that looks at nothing takes the nearest thing around.
    void LookNear(Device d)
    {
        float best = float.MaxValue;
        for (int y = -EyeReach; y <= EyeReach; y++)
        for (int x = -EyeReach; x <= EyeReach; x++)
        {
            var eye = new Vector2Int(x, y);
            if (eye.sqrMagnitude >= best) continue;
            var o = ThingAt(((Vector2)(d.Mid + eye) + Vector2.one * 0.5f) * Cube);
            if (o == null || o is Device) continue;
            best = eye.sqrMagnitude; d.set.eye = eye; d.seen = o;
        }
    }

    /// What a gauge can read off a thing: how many readings there are, their names and units.
    public static string[] Readings(object o) => o switch
    {
        Machine m when m.kind == MachineKind.Storage => new[] { "заполнен, %", "лежит, шт." },
        Machine m when m.kind == MachineKind.Accumulator => new[] { "заряд, %", "заряжается, Вт", "отдаёт, Вт" },
        Machine m when m.trafo != null => new[] { "мощность, Вт", "загрузка, %", "нагрев, %" },
        Machine m when m.gate != null => new[] { "выдвинута, куб." },
        Machine m when m.drive != null => new[] { "выдвинут, куб.", "упёрся (1 — да)" },
        Machine m when m.wind != null => new[] { "ток, Вт", "ветер, %" },
        Machine m when m.photo != null => new[] { "ток, Вт", "температура, °C" },
        Machine m when m.emitter != null => new[] { "температура, °C" },
        Machine m when m.knife != null => new[] { "дуг", "под дугой, °C", "ток, %" },
        Machine m when m.electrode != null => new[] { "осталось куска, %" },
        Machine m when m.burner != null => new[] { "топливо, %", "пламя, %", "над ней, °C" },
        Machine m when m.fluids.Count > 0 => new[] { "баки, %", "ток, %" },
        Machine m when m.Price.watts > 0f => new[] { "внутри, шт.", "ток, %" },
        Machine _ => new[] { "внутри, шт." },
        DrillSystem.Drill _ => new[] { "стоит (1 — да)", "глубина, блоков", "ток, %" },
        PipeSystem.Pump _ => new[] { "качает (1 — да)", "ток, %" },
        PipeSystem.Tap _ => new[] { "течёт, куб./с", "открыт (1 — да)" },
        LampSystem.Lamp _ => new[] { "горит (1 — да)", "осталось, мин" },
        WheelSystem.Wheel _ => new[] { "об/мин", "ток, Вт" },
        PowerSystem.Wire _ => new[] { "ток, А", "загрузка, %", "нагрев, °C", "напряжение, В", "потери, Вт" },
        PowerSystem.Switch _ => new[] { "ток, А", "замкнут (1 — да)", "напряжение, В" },
        PowerSystem.Pole _ => new[] { "напряжение, В", "нужно, Вт", "могут дать, Вт", "запас, %", "потери, Вт" },
        _ => new string[0],
    };

    bool Gauge(object o, Setup s, out float v)
    {
        v = 0f;
        int k = s.mode;
        switch (o)
        {
            case Machine m when m.kind == MachineKind.Storage: v = k == 0 ? 100f * m.Total / Mathf.Max(1, m.Capacity) : s.item > 0 ? m.stock[s.item] : m.Total; return true;
            case Machine m when m.kind == MachineKind.Accumulator: v = k == 0 ? 100f * m.charge / PowerSystem.RoomOf(m.mat) : Mathf.Max(0f, k == 1 ? m.flow : -m.flow); return true;
            case Machine m when m.trafo != null: v = k == 0 ? Mathf.Abs(m.trafo.watts) : k == 1 ? 100f * Mathf.Abs(m.trafo.watts) / PowerSystem.WattsOf(m.mat) : 100f * m.trafo.heat; return true;
            case Machine m when m.gate != null: v = m.gate.ext; return true;
            case Machine m when m.drive != null: v = k == 0 ? m.drive.ext : One(m.drive.why != Drive.Why.None); return true;
            case Machine m when m.wind != null: v = k == 0 ? m.wind.watts : 100f * m.wind.force; return true;
            case Machine m when m.photo != null: v = k == 0 ? m.photo.watts : m.photo.temp; return true;
            case Machine m when m.emitter != null: v = m.emitter.temp; return true;
            case Machine m when m.knife != null: v = k == 0 ? (m.knife.temp > 21f ? m.knife.arcs.Count : 0) : k == 1 ? m.knife.temp : 100f * m.Power; return true;
            case Machine m when m.electrode != null: v = m.electrode.empty ? 0f : 100f * Mathf.Max(0f, 1f - m.electrode.worn); return true;
            case Machine m when m.burner != null && k > 0: v = k == 1 ? 100f * m.burner.level : m.burner.temp; return true;
            case Machine m when m.fluids.Count > 0 && k == 0:
            {
                float have = 0f, room = 0f;
                foreach (var f in m.fluids) { have += f.tank.Total; room += f.cap; }
                v = room > 0f ? 100f * have / room : 0f;
                return true;
            }
            case Machine m: v = k == 0 ? m.Total : 100f * m.Power; return true;
            case DrillSystem.Drill d: v = k == 0 ? One(d.stuck != null || !d.Runs) : k == 1 ? -d.deepest : 100f * d.Power; return true;
            case PipeSystem.Tap t: v = k == 0 ? pipes.Through(t) / FluidSim.PartPerCube : One(!t.Closed); return true;
            case PipeSystem.Pump p: v = k == 0 ? One(p.busy && !p.Off && p.Power >= PowerSystem.Dead) : 100f * p.Power; return true;
            case LampSystem.Lamp l: v = k == 0 ? One(l.Lit && !l.off) : l.left / 60f; return true;
            case WheelSystem.Wheel w: v = k == 0 ? Mathf.Abs(w.omega) * 60f / (2f * Mathf.PI) : w.watts; return true;
            case PowerSystem.Wire w: v = k switch { 0 => w.amps, 1 => 100f * w.Load, 2 => w.Temp(sim.MatTable[w.mat].hotT), 3 => Power.VoltsOf(w), _ => w.loss }; return true;
            case PowerSystem.Switch w: v = k == 0 ? w.amps : k == 1 ? One(w.Closed) : Mathf.Max(Power.VoltsAt(w.left), Power.VoltsAt(w.right)); return true;
            case PowerSystem.Pole p:
            {
                var g = Power.NetOf(p)?.grid;
                v = k == 0 ? Power.VoltsAt(p) : g == null ? 0f : k switch { 1 => g.asked, 2 => g.could, 3 => g.room > 0f ? 100f * g.stored / g.room : 0f, _ => g.lost };
                return true;
            }
            default: return false;
        }
    }

    // ------------------------------------------------------------ aiming a sensor
    public Device Aiming;

    public static bool Reaches(Device d, Vector2Int cube) { var e = cube - d.Mid; return e.x * e.x + e.y * e.y <= EyeReach * EyeReach; }

    public void ClickAim(Vector2 world)
    {
        var d = Aiming;
        var q = BuildUI.CubeAt(world);
        if (!Reaches(d, q)) { Say($"Датчик: слишком далеко, до точки не больше {EyeReach} кубов"); return; }
        if (d.kind == DeviceKind.Gauge)
        {
            var o = SightAt(world);
            if (o == null) { Say("Датчик механизма: наведите на склад, аккумулятор, турбину, провод или другой механизм"); return; }
            if (o != d.seen) { d.set.item = 0; Look(d, o, 0); }
        }
        d.set.eye = q - d.Mid;
        d.known = d.kind == DeviceKind.Gauge;
        Aiming = null;
        Selected = d;
    }

    /// Points a gauge at one reading of a thing. Amps are small numbers: they get marks of their own.
    static void Look(Device d, object seen, int mode)
    {
        bool Small(object o, int k) { var names = Readings(o); return k < names.Length && names[k].EndsWith(", А"); }
        bool was = Small(d.seen, d.set.mode), now = Small(seen, mode);
        d.seen = seen; d.set.mode = mode;
        if (was != now) { d.set.at = now ? 2.5f : 90f; d.set.gap = now ? 0.2f : 10f; }
    }

    /// A click on a lever moves it.
    public void Flip(Device d) { d.set.on = d.set.mode == 1 || !d.set.on; d.since = 0f; }
}
