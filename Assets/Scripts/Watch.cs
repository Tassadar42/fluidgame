using System;
using System.Collections.Generic;
using UnityEngine;

/// What the look over the whole world (FluidSim.RequestStats, once a second) says about the player's buildings:
/// - fire: a red entry in the log with a sound, everything that burns blinks, and at the start of a new fire the edges of
///   the screen too; a world that ran faster drops to x1;
/// - metal machines that are about to melt or do;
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
    readonly double[] firedAt = new double[FluidSim.ZonesW * FluidSim.ZonesH], floodedAt = new double[FluidSim.ZonesW * FluidSim.ZonesH];
    readonly List<Rect> areas = new List<Rect>();       // that burn, world units
    readonly List<Vector2Int> ids = new List<Vector2Int>();     // of theirs, for the log
    int read;
    float flickerTill = -1f;
    bool slowed;

    /// A new fire sets the speed to x1.
    public bool SlowDown;
    public Func<bool> Raining = () => false, CanHeat = () => true;
    public int Fires, Slowed;           // autotest: fires begun, times the speed was dropped

    public Watch(FluidSim sim, MachineSystem machines, DrillSystem drills, ValveSystem valves) { this.sim = sim; this.machines = machines; this.drills = drills; this.valves = valves; Clear(); }

    public void Clear()
    {
        for (int i = 0; i < firedAt.Length; i++) { firedAt[i] = -1e9; floodedAt[i] = -1; }
        areas.Clear();
        melting.Clear();
        read = sim.StatsRead + 1;       // one look is on its way from the world before
        flickerTill = -1f;
        slowed = false;
    }

    /// Every frame.
    public void Update()
    {
        if (sim.StatsRead > read) { read = sim.StatsRead; LookForFire(); LookForWater(); }
        if (Time.frameCount % Every == 0) { ReportFire(); ReportReactor(); ReportWater(); }
    }

    // ------------------------------------------------------------ fire
    void LookForFire()
    {
        double now = GameClock.Exact;
        bool fresh = false;
        foreach (var s in sim.Burning)
        {
            bool near = false;
            int x = s.zone % FluidSim.ZonesW, y = s.zone / FluidSim.ZonesW;
            for (int j = Mathf.Max(0, y - 1); j <= Mathf.Min(FluidSim.ZonesH - 1, y + 1); j++)
            for (int i = Mathf.Max(0, x - 1); i <= Mathf.Min(FluidSim.ZonesW - 1, x + 1); i++) near |= now - firedAt[j * FluidSim.ZonesW + i] < Again;
            fresh |= !near;
            // what burns there is told by name: machines are looked at now, not when their turn comes
            foreach (var m in machines.List) if (m.body.burning == 0 && m.Rect.Overlaps(s.box)) m.body.nextCheck = 0f;
            foreach (var d in drills.List) if (d.body.burning == 0 && d.Foot.Overlaps(s.box)) d.body.nextCheck = 0f;
        }
        foreach (var s in sim.Burning) firedAt[s.zone] = now;
        if (!fresh) return;
        Fires++;
        slowed = SlowDown && GameClock.Speed > 1;
        if (slowed) { GameClock.Speed = 1; Slowed++; }
        flickerTill = Time.time + FlickerFor;
    }

    readonly List<string> names = new List<string>();
    readonly List<Rect> melting = new List<Rect>();     // metal in danger, world units

    static Rect Valve(ValveSystem.Valve v) { var r = ValveSystem.Bounds(v); return new Rect(r.x * FluidSim.Cube, r.y * FluidSim.Cube, r.width * FluidSim.Cube, r.height * FluidSim.Cube); }

    /// Machines of metal that are about to melt (yellow) or do already (red).
    void ReportHeat()
    {
        void Hot(string name, bool she, Body b, Rect where)
        {
            if (!b.InDanger) return;
            melting.Add(where);
            var id = Vector2Int.FloorToInt(where.position);
            if (b.lost > 0) Alerts.Trouble(Alerts.Kind.Fire, Alerts.Level.Red, $"{name} плавится", where, "melts " + name, id);
            else Alerts.Trouble(Alerts.Kind.Fire, Alerts.Level.Yellow, $"{name} {(she ? "раскалена" : "раскалён")} и скоро начнёт плавиться", where, "hot " + name, id);
        }
        foreach (var m in machines.List) Hot(MachineSystem.NameOf(m.kind), MachineSystem.She(m.kind), m.body, m.WorldRect);
        foreach (var d in drills.List) Hot(d.Name, false, d.body, DrillSystem.BodyRect(d));
        foreach (var v in valves.List) Hot("Клапан", false, v.body, Valve(v));
    }

    void ReportFire()
    {
        areas.Clear();
        ids.Clear();
        names.Clear();
        melting.Clear();
        ReportHeat();
        if (sim.Burning.Count == 0) return;
        void Burns(string name, Rect where) { if (!names.Contains(name)) names.Add(name); areas.Add(where); ids.Add(Vector2Int.FloorToInt(where.position)); }
        foreach (var m in machines.List) if (m.body.burning > 0) Burns(MachineSystem.NameOf(m.kind).ToLowerInvariant(), m.WorldRect);
        foreach (var d in drills.List) if (d.body.burning > 0) Burns(d.Name.ToLowerInvariant(), DrillSystem.BodyRect(d));
        foreach (var v in valves.List) if (v.body.burning > 0) Burns("клапан", Valve(v));
        int bodies = areas.Count;
        foreach (var s in sim.Burning)
        {
            const float C = FluidSim.Cube, Out = 2f * C;
            var r = new Rect(s.box.x * C, s.box.y * C, s.box.width * C, s.box.height * C);
            bool known = false;
            for (int i = 0; i < bodies; i++)
            {
                var a = areas[i];
                known |= r.x >= a.x - Out && r.y >= a.y - Out && r.xMax <= a.xMax + Out && r.yMax <= a.yMax + Out;
            }
            // one wall may lie in several zones
            for (int i = bodies; i < areas.Count && !known; i++)
            {
                var a = areas[i];
                if (r.x > a.xMax + Out || r.y > a.yMax + Out || a.x > r.xMax + Out || a.y > r.yMax + Out) continue;
                areas[i] = Rect.MinMaxRect(Mathf.Min(a.x, r.x), Mathf.Min(a.y, r.y), Mathf.Max(a.xMax, r.xMax), Mathf.Max(a.yMax, r.yMax));
                known = true;
            }
            if (!known) { areas.Add(r); ids.Add(new Vector2Int(s.zone, -2)); }
        }
        if (areas.Count > bodies) names.Add(bodies > 0 ? "другие постройки" : "постройки");
        string text = "Пожар: " + (names.Count == 1 && names[0] != "постройки" ? "горит " : "горят ") + string.Join(", ", names) + (slowed ? ". Скорость ×1" : "");
        for (int i = 0; i < areas.Count; i++)
        {
            var e = Alerts.Trouble(Alerts.Kind.Fire, Alerts.Level.Red, text, areas[i], Alerts.FireKey, ids[i]);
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

    /// What burns blinks, whatever covers it. Pixels, after Gfx.SetView.
    public void Draw()
    {
        if (Event.current.type != EventType.Repaint) return;
        bool soft = GameSettings.Current.softFlashes;
        float on = soft || GameClock.Paused ? 0.7f : 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4f * Mathf.PI);
        areas.AddRange(melting);
        foreach (var a in areas)
        {
            var r = Gfx.WorldRect(a.x, a.y, a.xMax, a.yMax);
            float o = 3f * Ui.Scale;
            r = new Rect(r.x - o, r.y - o, r.width + 2f * o, r.height + 2f * o);
            if (!soft) Gfx.Fill(r, new Color(1f, 0.1f, 0.05f, 0.22f * on));
            Gfx.Frame(r, new Color(1f, 0.16f, 0.1f, 0.25f + 0.75f * on), 3f * Ui.Scale);
        }
        areas.RemoveRange(areas.Count - melting.Count, melting.Count);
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
