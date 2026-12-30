using System;
using System.Collections.Generic;
using UnityEngine;

/// What the look over the whole world (FluidSim.RequestStats, once a second) says about the player's buildings:
/// - fire: a red entry in the log with a sound, everything that burns blinks, and at the start of a new fire the edges of
///   the screen too; a world that ran faster drops to x1;
/// - melting: the same. Machines of metal that are only about to melt are a yellow entry, and so are turbines;
/// - fuel of a reactor that is nearly too hot for the graphite around it;
/// - goods that swim in water over a belt instead of riding on it: one yellow entry for all the places.
public class Watch
{
    const float Again = 10f;            // s without fire around after which it is a new one
    const float FlickerFor = 3f, FloodAfter = 30f, FloodAfterRain = 60f;
    const int Every = 15;               // frames between reports

    readonly FluidSim sim;
    readonly MachineSystem machines;
    readonly DrillSystem drills;
    readonly ValveSystem valves;
    readonly double[] firedAt = new double[FluidSim.ZonesW * FluidSim.ZonesH], floodedAt = new double[FluidSim.ZonesW * FluidSim.ZonesH], meltedAt = new double[FluidSim.ZonesW * FluidSim.ZonesH];
    readonly Dictionary<string, double> gaveWay = new Dictionary<string, double>();      // wires, pipes and the like: when they were last said to melt
    /// What one of the two disasters has got hold of: places in world units with an id each for the log, and what it is.
    class Hold
    {
        public readonly List<Rect> areas = new List<Rect>();
        public readonly List<Vector2Int> ids = new List<Vector2Int>();
        public readonly List<string> names = new List<string>();
        public bool slowed;
        public void Clear() { areas.Clear(); ids.Clear(); names.Clear(); }
        public void Add(string name, Rect where) { if (!names.Contains(name)) names.Add(name); areas.Add(where); ids.Add(Vector2Int.FloorToInt(where.position)); }
    }
    readonly Hold fire = new Hold(), melt = new Hold();
    readonly List<Rect> hot = new List<Rect>();         // about to melt
    int read;
    float flickerTill = -1f;

    /// A new fire, or something new that melts, sets the speed to x1.
    public bool SlowDown;
    public Func<bool> Raining = () => false, CanHeat = () => true;
    public int Fires, Melts, Slowed;    // autotest: fires begun, times something began to melt, times the speed was dropped

    public Watch(FluidSim sim, MachineSystem machines, DrillSystem drills, ValveSystem valves) { this.sim = sim; this.machines = machines; this.drills = drills; this.valves = valves; Clear(); Alerts.Melts = GivesWay; sim.WheelMelted = WheelGone; }

    public void Clear()
    {
        for (int i = 0; i < firedAt.Length; i++) { firedAt[i] = meltedAt[i] = -1e9; floodedAt[i] = -1; }
        gaveWay.Clear();
        fire.Clear(); melt.Clear(); hot.Clear();
        read = sim.StatsRead + 1;       // one look is on its way from the world before
        flickerTill = -1f;
        fire.slowed = melt.slowed = false;
    }

    /// Every frame.
    public void Update()
    {
        if (sim.StatsRead > read) { read = sim.StatsRead; LookForFire(); LookForMelt(); LookForWater(); }
        if (Time.frameCount % Every == 0) { ReportFire(); ReportMelt(); ReportReactor(); ReportWater(); }
    }

    // ------------------------------------------------------------ fire
    /// True if some of these zones have had nothing of the kind for a while.
    bool Fresh(List<FluidSim.Spot> spots, double[] seen)
    {
        double now = GameClock.Exact;
        bool fresh = false;
        foreach (var s in spots)
        {
            bool near = false;
            int x = s.zone % FluidSim.ZonesW, y = s.zone / FluidSim.ZonesW;
            for (int j = Mathf.Max(0, y - 1); j <= Mathf.Min(FluidSim.ZonesH - 1, y + 1); j++)
            for (int i = Mathf.Max(0, x - 1); i <= Mathf.Min(FluidSim.ZonesW - 1, x + 1); i++) near |= now - seen[j * FluidSim.ZonesW + i] < Again;
            fresh |= !near;
        }
        foreach (var s in spots) seen[s.zone] = now;
        return fresh;
    }

    /// Hands the player the time to do something: the speed, the edges of the screen.
    void Alarm(Hold h)
    {
        h.slowed = SlowDown && GameClock.Speed > 1;
        if (h.slowed) { GameClock.Speed = 1; Slowed++; }
        flickerTill = Time.time + FlickerFor;
    }

    void LookForFire()
    {
        // what burns there is told by name: machines are looked at now, not when their turn comes
        foreach (var s in sim.Burning)
        {
            foreach (var m in machines.List) if (m.body.burning == 0 && m.Rect.Overlaps(s.box)) m.body.nextCheck = 0f;
            foreach (var d in drills.List) if (d.body.burning == 0 && d.Foot.Overlaps(s.box)) d.body.nextCheck = 0f;
        }
        if (Fresh(sim.Burning, firedAt)) { Fires++; Alarm(fire); }
    }

    void LookForMelt()
    {
        foreach (var s in sim.Melting)
        {
            foreach (var m in machines.List) if (!Runs(m.body) && m.Rect.Overlaps(s.box)) m.body.nextCheck = 0f;
            foreach (var d in drills.List) if (!Runs(d.body) && d.Foot.Overlaps(s.box)) d.body.nextCheck = 0f;
        }
        if (Fresh(sim.Melting, meltedAt)) { Melts++; Alarm(melt); }
    }

    /// Said by those who know it themselves (Alerts.Melts): they put their own rows into the log.
    void GivesWay(string what)
    {
        double now = GameClock.Exact;
        bool fresh = !gaveWay.TryGetValue(what, out double was) || now - was >= Again || now < was;
        gaveWay[what] = now;
        if (fresh) { Melts++; Alarm(new Hold()); }
    }

    void WheelGone(WheelSystem.Wheel w)
    {
        GivesWay("wheel");
        Alerts.Tell(Alerts.Kind.Fire, Alerts.Level.Red, "Турбина расплавилась", WheelRect(w));
    }

    static Rect WheelRect(WheelSystem.Wheel w) => new Rect(w.center - Vector2.one * w.radius, 2f * w.radius * Vector2.one);

    const float MeltsFrom = 0.98f;      // share of the melting point: what is in its cubes comes and goes a little
    static bool Runs(Body b) => b.InDanger && (b.lost > 0 || b.hot >= MeltsFrom * b.meltsAt);

    static Rect Valve(ValveSystem.Valve v) { var r = ValveSystem.Bounds(v); return new Rect(r.x * FluidSim.Cube, r.y * FluidSim.Cube, r.width * FluidSim.Cube, r.height * FluidSim.Cube); }

    void ReportFire()
    {
        fire.Clear();
        if (sim.Burning.Count == 0) return;
        foreach (var m in machines.List) if (m.body.burning > 0) fire.Add(MachineSystem.NameOf(m.kind).ToLowerInvariant(), m.WorldRect);
        foreach (var d in drills.List) if (d.body.burning > 0) fire.Add(d.Name.ToLowerInvariant(), DrillSystem.BodyRect(d));
        foreach (var v in valves.List) if (v.body.burning > 0) fire.Add("клапан", Valve(v));
        Others(fire, sim.Burning, -2);
        Report(fire, "Пожар: " + (fire.names.Count == 1 && fire.names[0] != "постройки" ? "горит " : "горят "), Alerts.FireKey);
    }

    /// What melts already is one red entry like a fire, each machine of metal that is about to a yellow one of its own.
    void ReportMelt()
    {
        melt.Clear();
        hot.Clear();
        void Look(string name, bool she, Body b, Rect where)
        {
            if (!b.InDanger) return;
            if (Runs(b)) { melt.Add(name.ToLowerInvariant(), where); return; }
            hot.Add(where);
            Alerts.Trouble(Alerts.Kind.Fire, Alerts.Level.Yellow, $"{name} {(she ? "раскалена" : "раскалён")} и скоро начнёт плавиться", where, "hot " + name, Vector2Int.FloorToInt(where.position));
        }
        foreach (var m in machines.List) Look(MachineSystem.NameOf(m.kind), MachineSystem.She(m.kind), m.body, m.WorldRect);
        foreach (var d in drills.List) Look(d.Name, false, d.body, DrillSystem.BodyRect(d));
        foreach (var v in valves.List) Look("Клапан", false, v.body, Valve(v));
        foreach (var w in sim.Wheels.List)
        {
            var p = sim.MatTable[w.mat];
            if (p.hotTo == 0 || MaterialDB.Burns(p) || w.MaxTemp < 0.9f * p.hotT) continue;
            hot.Add(WheelRect(w));
            Alerts.Trouble(Alerts.Kind.Fire, Alerts.Level.Yellow, "Турбина раскалена и скоро расплавится", WheelRect(w), "hot wheel", Vector2Int.FloorToInt(w.center));
        }
        Others(melt, sim.Melting, -4);
        if (melt.areas.Count > 0) Report(melt, melt.names.Count == 1 && melt.names[0] == "постройки" ? "Плавятся " : "Плавится: ", "melts");
    }

    /// Adds the zones in which something else than machines is hit. `tag` keeps their ids apart from those of other alerts.
    static void Others(Hold h, List<FluidSim.Spot> spots, int tag)
    {
        int bodies = h.areas.Count;
        foreach (var s in spots)
        {
            const float C = FluidSim.Cube, Out = 2f * C;
            var r = new Rect(s.box.x * C, s.box.y * C, s.box.width * C, s.box.height * C);
            bool known = false;
            for (int i = 0; i < bodies; i++)
            {
                var a = h.areas[i];
                known |= r.x >= a.x - Out && r.y >= a.y - Out && r.xMax <= a.xMax + Out && r.yMax <= a.yMax + Out;
            }
            // one wall may lie in several zones
            for (int i = bodies; i < h.areas.Count && !known; i++)
            {
                var a = h.areas[i];
                if (r.x > a.xMax + Out || r.y > a.yMax + Out || a.x > r.xMax + Out || a.y > r.yMax + Out) continue;
                h.areas[i] = Rect.MinMaxRect(Mathf.Min(a.x, r.x), Mathf.Min(a.y, r.y), Mathf.Max(a.xMax, r.xMax), Mathf.Max(a.yMax, r.yMax));
                known = true;
            }
            if (!known) { h.areas.Add(r); h.ids.Add(new Vector2Int(s.zone, tag)); }
        }
        if (h.areas.Count > bodies) h.names.Add(bodies > 0 ? "другие постройки" : "постройки");
    }

    static void Report(Hold h, string how, string key)
    {
        string text = how + string.Join(", ", h.names) + (h.slowed ? ". Скорость ×1" : "");
        for (int i = 0; i < h.areas.Count; i++)
        {
            var e = Alerts.Trouble(Alerts.Kind.Fire, Alerts.Level.Red, text, h.areas[i], key, h.ids[i]);
            e.counts = false;
            if (e.kind == Alerts.Kind.Fire) e.text = text;
            if (e.glow) Alerts.Ring(Alerts.Level.Red);      // until the player has seen it
        }
    }

    void ReportReactor()
    {
        foreach (var s in sim.HotFuel)
        {
            const float C = FluidSim.Cube;
            string text = $"Топливо раскалено до {sim.MatMaxT[Mat.Uranium]} °C. С {sim.MatTable[Mat.GraphiteRod].igniteT:0} °C на воздухе горит графит: выньте стержни или добавьте воды";
            var e = Alerts.Trouble(Alerts.Kind.Reactor, Alerts.Level.Yellow, text, new Rect(s.box.x * C, s.box.y * C, s.box.width * C, s.box.height * C), "reactor", new Vector2Int(s.zone, -3));
            if (e == null) continue;
            e.counts = false;
            e.text = text;
        }
    }

    static Texture2D edges;

    /// What burns or melts blinks, whatever covers it. Pixels, after Gfx.SetView.
    public void Draw()
    {
        if (Event.current.type != EventType.Repaint) return;
        bool soft = GameSettings.Current.softFlashes;
        float on = soft || GameClock.Paused ? 0.7f : 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4f * Mathf.PI);
        void Blink(Rect a)
        {
            var r = Gfx.WorldRect(a.x, a.y, a.xMax, a.yMax);
            float o = 3f * Ui.Scale;
            r = new Rect(r.x - o, r.y - o, r.width + 2f * o, r.height + 2f * o);
            if (!soft) Gfx.Fill(r, new Color(1f, 0.1f, 0.05f, 0.22f * on));
            Gfx.Frame(r, new Color(1f, 0.16f, 0.1f, 0.25f + 0.75f * on), 3f * Ui.Scale);
        }
        fire.areas.ForEach(Blink);
        melt.areas.ForEach(Blink);
        hot.ForEach(Blink);
        float left = flickerTill - Time.time;
        if (left <= 0f) return;
        if (edges == null) edges = Edges();
        var was = GUI.color;
        GUI.color = new Color(1f, 0.08f, 0.04f, Mathf.Clamp01(left * 2f) * (soft ? 0.5f : 0.75f * on));
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), edges);
        GUI.color = was;
    }

    static Texture2D Edges()
    {
        const int S = 64;
        var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < S; y++)
        for (int x = 0; x < S; x++)
        {
            float d = Mathf.Max(Mathf.Abs(x - 31.5f), Mathf.Abs(y - 31.5f)) / 31.5f;
            t.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Pow(Mathf.InverseLerp(0.72f, 1f, d), 2f)));
        }
        t.Apply();
        return t;
    }

    // ------------------------------------------------------------ water on belts
    void LookForWater()
    {
        double now = GameClock.Exact;
        for (int z = 0; z < floodedAt.Length; z++)
        {
            bool still = false;
            foreach (var s in sim.Afloat) still |= s.zone == z;
            if (!still) floodedAt[z] = -1;
            else if (floodedAt[z] < 0) floodedAt[z] = now;
        }
    }

    readonly List<FluidSim.Spot> stand = new List<FluidSim.Spot>();

    void ReportWater()
    {
        stand.Clear();
        // the rain takes a part of it away itself once it is over
        float after = Raining() ? FloodAfterRain : FloodAfter;
        foreach (var s in sim.Afloat) if (floodedAt[s.zone] >= 0 && GameClock.Exact - floodedAt[s.zone] >= after) stand.Add(s);
        if (stand.Count == 0) return;
        string text = $"Вода мешает лентам: {Alerts.Count(stand.Count, "место", "места", "мест")}. Накройте крышей" + (CanHeat() ? " или выпарите нагревом (E)" : "");
        foreach (var s in stand)
        {
            const float C = FluidSim.Cube, Out = 3f;
            var r = new Rect((s.box.x - Out) * C, (s.box.y - Out - 2f) * C, (s.box.width + 2f * Out) * C, (s.box.height + 2f * Out + 2f) * C);
            var e = Alerts.Trouble(Alerts.Kind.Flood, Alerts.Level.Yellow, text, r, "flood", new Vector2Int(s.zone, -1));
            if (e == null) continue;
            e.counts = false;
            e.text = text;
        }
    }
}
