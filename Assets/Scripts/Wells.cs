using System;
using System.Collections.Generic;
using UnityEngine;

/// What a well knows about the column under it and what it takes out of it.
public class Well
{
    /// Something liquid on the way down.
    public class Source
    {
        public int top, bottom;                 // world cubes, both of them in it
        public Deposits.Deposit deposit;        // null: a flooded cave
        public int mat;                         // the liquid (0: not looked at yet)
        public bool on = true;
        public int seen;                        // cave: particles around the rod
        public float look;                      // cave: when to look again
        public bool asked;
        public bool Any => deposit != null ? deposit.left * FluidSim.PartPerCube >= 1.0 : seen > 0;
    }

    public struct Layer { public int top, bottom, mat; }

    public float depth;                         // cubes the rod has gone down
    public bool drilling = true;
    public int rods, paid;                      // lengths of rod put in, and ingots given for them
    public readonly List<Source> sources = new List<Source>();
    public readonly List<Layer> layers = new List<Layer>();     // of what has been drilled, from the top
    public uint[] mats, flags;                  // the column, by world y up to the base
    public float readAt;
    public bool reading, busy;                  // busy: it has work, so it needs current
    public float budget, wet, flow;             // particles to pump now; water that comes with oil; smoothed particles a second
    public int turn;
    public string status = "";
    public Vector2 scroll;
}

/// Wells: a derrick over a rod one cube wide that goes down behind everything, a cube a second, an iron ingot for every
/// RodCubes. It finds deposits (Deposits) and flooded caves on its way and pumps from those the player ticks, in turn,
/// into its outlet at the side: a pipe, or without one the open world.
public partial class MachineSystem
{
    public const int WellW = 6, WellH = 10, RodCubes = 20;
    public const float WellRate = 5f * FluidSim.PartPerCube, WellHead = 20f;      // particles a second; how high above the outlet it pushes
    const int WellBatch = 6, WellTank = 90;
    /// The motor does as much work from any depth: down to WellFull cubes at the full rate, from deeper in proportion less.
    /// Pumps do better: 30 W lift 6 cubes a second by 80 cubes, 16 cubes a second by a cube for a watt, a well makes 12.
    public const float WellFull = 144f;
    public static float WellPace(float lift) => Mathf.Min(1f, WellFull / Mathf.Max(1f, lift));
    const float WaterFirst = 0.2f, WaterLast = 0.6f;        // share of water in what an oil deposit gives, full and nearly empty

    public Deposits Deposits;
    public Func<bool> Free = () => false;
    /// Tests: drills this many times faster.
    public float WellHaste = 1f;

    static int WellX(Machine m) => m.origin.x + WellW / 2;

    static bool WellBody(int x, int y) => y == 0 || y == WellH - 1 && x > 0 && x < WellW - 1 || (y <= 3 ? x == 0 || x == WellW - 1 || y == 3 : x == 1 || x == WellW - 2);

    /// Ports for liquids, by machine: the corner a pipe ends at.
    static void LayoutFluids(Machine m)
    {
        LayoutRefinery(m);
        LayoutMixer(m);
        if (m.kind == MachineKind.Well)
            m.fluids.Add(new FluidPort { at = new Vector2Int(m.origin.x + (m.mirrored ? 0 : WellW), m.origin.y + 2), dir = m.mirrored ? 1 : 3, output = true, spills = true, cap = WellTank, head = WellHead, name = "Выход" });
    }

    void UpdateWell(Machine m, float dt)
    {
        var w = m.well;
        w.busy = false;
        w.flow = Mathf.Lerp(w.flow, 0f, dt);
        if (m.site != null) { w.status = "Перестраивается"; return; }
        if (w.mats == null || GameClock.Now >= w.readAt) ReadColumn(m);
        if (w.mats == null) return;
        w.status = "Стоит";
        int base0 = m.origin.y;
        if (w.drilling)
        {
            if (base0 - w.depth <= 4f) { w.drilling = false; w.status = "Дошла до самого дна мира"; }
            else
            {
                bool rod = w.depth < w.rods * RodCubes;
                if (!rod)
                {
                    if (Free()) { w.rods++; rod = true; }
                    else if (TakeFromStorages(Mat.IronIngot, 1) > 0) { w.rods++; w.paid++; rod = true; }
                }
                if (!rod) m.lacks = "Скважина стоит: на складах нет железных слитков";
                if (!rod) w.status = $"<color=#ffc060>Нужен железный слиток</color> на складе: один на {RodCubes} кубов";
                else
                {
                    w.busy = true;
                    int was = Mathf.FloorToInt(w.depth);
                    w.depth += dt * m.Power * WellHaste * Upgrades.Now.BoreSpeed;
                    int now = Mathf.FloorToInt(w.depth);
                    w.status = $"Бурит: {now} куб.";
                    if (now > was) Drilled(m, was, now);
                }
            }
        }
        Pump(m, dt);
        if (w.busy && m.Power < PowerSystem.Dead)
        {
            w.status = "<color=#ffc060>Нет тока</color>: нужен провод (Электрика)";
            m.lacks = "Скважина стоит: нет тока";
        }
        else if (w.busy && m.Power < 0.98f) w.status += $" · тока {m.Power * 100f:0}%";
    }

    void ReadColumn(Machine m)
    {
        var w = m.well;
        if (w.reading) return;
        w.reading = true;
        w.readAt = GameClock.Now + (m == Selected || w.drilling ? 6f : 20f);
        int g = gen;
        sim.ReadBlock(WellX(m), 0, 1, m.origin.y, (mats, flags) =>
        {
            w.reading = false;
            if (g != gen) return;
            w.mats = mats; w.flags = flags;
            Scan(m, false);
        }, () => w.reading = false);
    }

    /// The rod went through these: a look around only where there may be something.
    void Drilled(Machine m, int was, int now)
    {
        var w = m.well;
        bool more = now / 3 != was / 3;         // the picture of the layers
        for (int d = was; d < now; d++)
        {
            int y = m.origin.y - 1 - d;
            if (y >= 0 && (w.mats[y] == 0 || Deposits?.At(y * FluidSim.CubesW + WellX(m)) != null)) { Scan(m, true); return; }
        }
        if (more) Layers(m);
    }

    void Layers(Machine m)
    {
        var w = m.well;
        w.layers.Clear();
        int low = Mathf.Max(0, m.origin.y - Mathf.FloorToInt(w.depth));
        for (int y = m.origin.y - 1; y >= low; y--)
        {
            int mat = (int)w.mats[y];
            if (w.layers.Count > 0)
            {
                var l = w.layers[w.layers.Count - 1];
                bool thin = y > low && w.mats[y - 1] != w.mats[y];         // single odd cubes are not worth a layer
                if (l.mat == mat || thin) { l.bottom = y; w.layers[w.layers.Count - 1] = l; continue; }
            }
            w.layers.Add(new Well.Layer { top = y, bottom = y, mat = mat });
        }
    }

    void Scan(Machine m, bool tell)
    {
        var w = m.well;
        Layers(m);
        int x = WellX(m), low = Mathf.Max(0, m.origin.y - Mathf.FloorToInt(w.depth));
        var now = new List<Well.Source>();
        for (int y = m.origin.y - 1; y >= low; y--)
        {
            var d = Deposits?.At(y * FluidSim.CubesW + x);
            if (d != null)
            {
                var s = now.Find(q => q.deposit == d);
                if (s == null) now.Add(new Well.Source { top = y, bottom = y, deposit = d, mat = d.rock.liquid });
                else s.bottom = y;
                continue;
            }
            if (w.mats[y] != 0) continue;
            int end = y, wetTop = -1, wetLow = 0;
            for (; end >= low && w.mats[end] == 0; end--) if ((w.flags[end] & FluidSim.BlockWet) != 0) { if (wetTop < 0) wetTop = end; wetLow = end; }
            if (wetTop >= 0) now.Add(new Well.Source { top = wetTop, bottom = wetLow });
            y = end + 1;
        }
        foreach (var s in now)
        {
            var old = w.sources.Find(q => q.deposit == s.deposit && (s.deposit != null || (q.top >= s.bottom - 2 && q.bottom <= s.top + 2)));
            if (old != null) { s.on = old.on; s.mat = old.mat; s.seen = old.seen; s.look = old.look; }
            else if (tell && s.deposit != null) Alerts.Tell(Alerts.Kind.Well, Alerts.Level.White, $"Скважина нашла: {MaterialDB.Names[s.deposit.rock.mat].ToLowerInvariant()}, {m.origin.y - s.top} куб. вниз", m.WorldRect);
        }
        // a cave that is dry just now stays in the list: the player's tick is not lost while water comes back
        foreach (var q in w.sources)
            if (q.deposit == null && !now.Exists(s => s.deposit == null && q.top >= s.bottom - 2 && q.bottom <= s.top + 2) && w.mats[Mathf.Clamp(q.bottom, 0, w.mats.Length - 1)] == 0) { q.seen = 0; now.Add(q); }
        now.Sort((a, b) => b.top.CompareTo(a.top));
        w.sources.Clear();
        w.sources.AddRange(now);
    }

    static RectInt Around(Machine m, Well.Source s) => new RectInt(WellX(m) - 2, s.bottom, 5, s.top - s.bottom + 1);

    void Pump(Machine m, float dt)
    {
        var w = m.well;
        var tank = m.fluids[0].tank;
        int room = m.fluids[0].cap - tank.Total, ready = 0;
        float deepest = 0f;
        foreach (var s in w.sources)
        {
            if (s.on && s.Any) { ready++; deepest = Mathf.Max(deepest, m.origin.y - s.top); }
            if (s.deposit != null || GameClock.Now < s.look || !Intakes.Ready) continue;
            // what stands in the cave now
            s.look = GameClock.Now + 2f;
            var at = s;
            int most = 0, sum = 0, what = 0;
            float hot = 0f;
            Intakes.Look(Around(m, s), PipeSystem.AllLiquids, (mat, n, t) => { sum += n; hot = Mathf.Max(hot, t); if (n > most) { most = n; what = mat; } }, () =>
            {
                at.seen = sum;
                if (what != 0) at.mat = what;
                if (hot > PipeSystem.Holds(Mat.Metal)) MeltRods(m, at, hot);
            });
        }
        if (ready == 0) { if (!w.drilling && w.sources.Count > 0) w.status = w.sources.Exists(s => s.on) ? "Источник пуст" : "Насос выключен: отметьте слой"; return; }
        if (room < WellBatch) { if (!w.drilling) w.status = m.fluids[0].blocked ?? "Выход полон: жидкость некуда девать"; return; }
        w.busy = true;
        if (!w.drilling) w.status = $"Качает {Fluid.Cubes(w.flow)} куб./с" + (deepest > WellFull ? $" <color=#aaa>с глубины {deepest:0}: чем глубже, тем медленнее</color>" : "");
        w.budget = Mathf.Min(w.budget + WellRate * WellPace(deepest) * Upgrades.Now.Flow * m.Power * dt, 24f);
        for (int k = 0; k < w.sources.Count && w.budget >= WellBatch && room >= WellBatch; k++)
        {
            var s = w.sources[w.turn++ % w.sources.Count];
            if (!s.on || !s.Any) continue;
            if (s.deposit == null) { PumpCave(m, s, Mathf.Min((int)w.budget, room)); continue; }
            var d = s.deposit;
            int n = WellBatch, water = 0;
            float temp = sim.GroundTemp(m.origin.y - s.top);
            if (d.rock.liquid != Mat.Water)
            {
                w.wet += n * Mathf.Lerp(WaterLast, WaterFirst, d.Share);
                water = Mathf.Min(n, (int)w.wet);
                w.wet -= water;
            }
            int got = Deposits.Take(d, n - water);
            if (got == 0 && water == 0) continue;
            tank.Put(Mat.Water, water, temp);
            tank.Put(d.rock.liquid, got, temp);
            w.budget -= got + water;
            w.flow += got + water;
            room -= got + water;
        }
    }

    /// Rods are thin iron: from where they hang in something that hot they are gone, and drilling stops above it.
    void MeltRods(Machine m, Well.Source s, float t)
    {
        var w = m.well;
        if (w.depth < m.origin.y - s.top) return;
        w.sources.RemoveAll(q => q.top <= s.top);
        w.depth = Mathf.Min(w.depth, Mathf.Max(0f, m.origin.y - s.top - 3f));
        w.rods = Mathf.Min(w.rods, Mathf.CeilToInt(w.depth / RodCubes));
        w.paid = Mathf.Min(w.paid, w.rods);
        w.drilling = false;
        Layers(m);
        Alerts.Melts("rod");
        Alerts.Tell(Alerts.Kind.Fire, Alerts.Level.Red, $"Штанга скважины расплавилась: на глубине {m.origin.y - s.top} — {MaterialDB.Names[s.mat].ToLowerInvariant()}, {t:0}°C", m.WorldRect);
    }

    void PumpCave(Machine m, Well.Source s, int most)
    {
        if (s.asked || !Intakes.Ready) return;
        var w = m.well;
        var port = m.fluids[0];
        s.asked = Intakes.Ask(Around(m, s), PipeSystem.AllLiquids, most, 1e9f, (mat, n, t) =>
        {
            port.tank.Put(mat, n, t);
            w.budget -= n; w.flow += n; s.seen = Mathf.Max(0, s.seen - n);
        }, () => s.asked = false);
    }

    /// Where rods lighten the ground around them.
    public void RodEyes(List<Vector4> into)
    {
        foreach (var m in List)
            if (m.well != null)
                for (int d = 2; d < m.well.depth; d += 3) into.Add(new Vector4(WellX(m) - 1, m.origin.y - d - 1, 8f, 0f));
    }

    public int RodsDown { get { int s = 0; foreach (var m in List) if (m.well != null) s += 1 + (int)m.well.depth / 3; return s; } }

    // ------------------------------------------------------------ drawing
    static readonly Color RodCol = new Color(0.36f, 0.42f, 0.50f), RodLight = new Color(0.62f, 0.70f, 0.78f);

    void DrawWell(Machine m, bool ruler)
    {
        if (Event.current.type != EventType.Repaint) return;
        var w = m.well;
        float x = (m.origin.x + WellW * 0.5f) * Cube, y = m.origin.y * Cube, end = y - w.depth * Cube;
        float spin = w.drilling && w.busy ? GameClock.Now * Mathf.Max(0.1f, m.Power) * 4f : 0f;
        // the rod: through everything, it hangs behind the world but has to be seen
        var a = Gfx.ToGui(new Vector2(x, y + 1f));
        var b = Gfx.ToGui(new Vector2(x, end));
        if (a.x > -40 && a.x < Screen.width + 40 && b.y > 0 && a.y < Screen.height)
        {
            float t = Mathf.Max(1.5f, 0.9f * Gfx.Ppc), y0 = Mathf.Max(a.y, -10f), y1 = Mathf.Min(b.y, Screen.height + 10f);
            var liquid = w.flow > 1f && !w.drilling && m.fluids[0].tank.First is int f && f != 0 ? MatColor(f) : RodCol;
            Gfx.Fill(new Rect(a.x - t * 0.5f, y0, t, y1 - y0), new Color(0.08f, 0.10f, 0.14f, 0.85f));
            Gfx.Fill(new Rect(a.x - t * 0.28f, y0, t * 0.5f, y1 - y0), new Color(liquid.r, liquid.g, liquid.b, 0.95f));
            Gfx.Fill(new Rect(a.x - t * 0.28f, y0, Mathf.Max(1f, t * 0.14f), y1 - y0), new Color(RodLight.r, RodLight.g, RodLight.b, 0.8f));
            float step = 5f * Cube * Gfx.Ppc, off = w.drilling ? Mathf.Repeat(w.depth, 5f) * Cube * Gfx.Ppc : 0f;
            if (step > 8f)
                for (float gy = a.y + off; gy < y1; gy += step) if (gy > -10f) Gfx.Fill(new Rect(a.x - t * 0.75f, gy, t * 1.5f, Mathf.Max(1.5f, 0.5f * Gfx.Ppc)), RodCol);
            // the bit
            if (b.y < Screen.height + 20f && b.y > -20f)
                for (int k = 0; k < 3; k++)
                {
                    float h = Mathf.Max(2f, 0.55f * Gfx.Ppc), ww = t * (1.9f - 0.5f * k);
                    Gfx.Fill(new Rect(b.x - ww * 0.5f + (w.drilling && w.busy ? Mathf.Sin(spin * 5f + k) * t * 0.12f : 0f), b.y + (k - 1) * h, ww, h - 1f), k == 1 ? RodLight : new Color(0.92f, 0.65f, 0.25f));
                }
        }
        // the wheel on top turns while it works, the beam nods while it pumps
        if (Gfx.Ppc > 1.2f)
        {
            float turn = w.busy ? GameClock.Now * 90f * Mathf.Max(0.1f, m.Power) : 0f;
            Gfx.Rotor(new Vector2(x, y + (WellH - 1.7f) * Cube), 3.4f, turn, ToolIcons.Winch);
        }
        if (ruler) DrawRuler(m, x);
    }

    void DrawRuler(Machine m, float x)
    {
        var w = m.well;
        float px = Gfx.ToGui(new Vector2(x, 0f)).x + 14f;
        int step = Gfx.Ppc > 2.5f ? 10 : Gfx.Ppc > 1f ? 20 : 50;
        for (int d = 0; d <= w.depth; d += step)
        {
            float gy = Gfx.ToGui(new Vector2(0f, (m.origin.y - d) * Cube)).y;
            if (gy < -20 || gy > Screen.height + 20) continue;
            Gfx.Fill(new Rect(px - 10f, gy - 1f, 10f, 2f), new Color(1f, 0.8f, 0.35f, 0.9f));
            GUI.Label(new Rect(px + 2f, gy - 9f, 60, 18), $"<b>{d}</b>", center);
        }
        foreach (var s in w.sources)
        {
            var r0 = Gfx.ToGui(new Vector2(0f, (s.top + 1) * Cube));
            var r1 = Gfx.ToGui(new Vector2(0f, s.bottom * Cube));
            var c = s.mat != 0 ? MatColor(s.mat) : Color.gray;
            Gfx.Fill(new Rect(px - 26f, r0.y, 8f, Mathf.Max(3f, r1.y - r0.y)), new Color(c.r, c.g, c.b, s.on ? 0.95f : 0.45f));
            if (r0.y > -20 && r0.y < Screen.height) GUI.Label(new Rect(px + 40f, r0.y - 9f, 200, 18), SourceName(s), new GUIStyle(center) { alignment = TextAnchor.MiddleLeft });
        }
    }

    static string SourceName(Well.Source s) => s.deposit != null ? MaterialDB.Names[s.deposit.rock.mat] : s.mat != 0 ? $"{MaterialDB.Names[s.mat]} в пещере" : "Пещера с жидкостью";
    static string SourceLeft(Well.Source s) => s.deposit == null ? (s.seen > 0 ? $"у штанги {Fluid.Cubes(s.seen)} куб." : "сейчас сухо")
        : $"{s.deposit.left:0} из {s.deposit.Max:0} куб." + (s.deposit.rock.refill > 0f ? $", прибывает {s.deposit.rock.refill:0.#}/с" : "");

    // ------------------------------------------------------------ the panel: a cut through the ground
    static readonly Color DeepCol = new Color(0.10f, 0.11f, 0.14f);

    void WellPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var w = m.well;
        const float H = 392f, BarH = 268f;
        var r = PanelRect(m, 430f, H);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Скважина</b> · {w.depth:0} куб. вглубь", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 20), w.status, small);
        var bar = new Rect(r.x + 44, r.y + 62, 46, BarH);
        float shown = Mathf.Max(60f, w.depth * 1.12f), k = BarH / shown;
        Gfx.Fill(bar, DeepCol);
        float Y(float worldY) => bar.y + (m.origin.y - worldY) * k;
        float free = -99f;
        foreach (var l in w.layers)
        {
            float y0 = Y(l.top + 1), y1 = Mathf.Min(Y(l.bottom), bar.yMax);
            var c = l.mat == 0 ? new Color(0.17f, 0.20f, 0.26f) : MatColor(l.mat);
            Gfx.Fill(new Rect(bar.x, y0, bar.width, Mathf.Max(1f, y1 - y0)), c);
            Gfx.Fill(new Rect(bar.x, y0, bar.width, 1f), new Color(0f, 0f, 0f, 0.4f));
            float mid = (y0 + y1) * 0.5f;
            if (mid - free < 15f || y1 - y0 < 5f) continue;
            free = mid;
            GUI.Label(new Rect(bar.xMax + 6, mid - 9, 118, 18), $"<color=#aaa>{(l.mat == 0 ? "пусто" : MaterialDB.Names[l.mat].ToLowerInvariant())}</color>", small);
        }
        int step = shown > 300 ? 100 : shown > 120 ? 50 : 20;
        for (int d = 0; d <= shown; d += step)
        {
            float gy = bar.y + d * k;
            Gfx.Fill(new Rect(bar.x - 5, gy, 5, 1f), new Color(1f, 1f, 1f, 0.5f));
            GUI.Label(new Rect(r.x + 6, gy - 9, 32, 18), d.ToString(), RightLabel(small));
        }
        foreach (var s in w.sources)
        {
            var c = s.mat != 0 ? MatColor(s.mat) : Color.gray;
            var at = new Rect(bar.x - 1, Y(s.top + 1), bar.width + 2, Mathf.Max(4f, (s.top + 1 - s.bottom) * k));
            Gfx.Fill(new Rect(at.x, at.y, 9f, at.height), c);
            Gfx.Frame(at, s.on ? new Color(1f, 0.8f, 0.35f) : new Color(1f, 1f, 1f, 0.45f));
        }
        float tip = Y(m.origin.y - w.depth);
        Gfx.Fill(new Rect(bar.center.x - 2, bar.y, 4, tip - bar.y), new Color(0.06f, 0.07f, 0.1f, 0.9f));
        Gfx.Fill(new Rect(bar.center.x - 6, tip - 2, 12, 5), new Color(0.92f, 0.65f, 0.25f));
        Gfx.Frame(bar, new Color(0f, 0f, 0f, 0.8f));

        // what can be pumped
        float x = bar.xMax + 128, y = r.y + 58, ww = r.xMax - 10 - x;
        GUI.Label(new Rect(x, y, ww, 18), w.sources.Count == 0 ? "<color=#aaa>Жидкости пока не нашлось</color>" : "<b>Качать:</b>", small);
        y += 20;
        foreach (var s in w.sources)
        {
            if (y > r.yMax - 76) break;
            var b = new Rect(x, y, ww, 36);
            var prev = GUI.backgroundColor;
            GUI.backgroundColor = s.on ? new Color(1f, 0.8f, 0.35f) : Color.white;
            if (GUI.Button(b, $"<b>{SourceName(s)}</b>, {m.origin.y - s.top} вниз\n<size=10>{SourceLeft(s)}</size>", toggle)) s.on = !s.on;
            GUI.backgroundColor = prev;
            Swatch(b, s.mat != 0 ? MatColor(s.mat) : Color.gray);
            y += 40;
        }
        var tank = m.fluids[0].tank;
        GUI.Label(new Rect(x, r.yMax - 74, ww, 32), $"<color=#aaa>В баке {Fluid.Cubes(tank.Total)} куб.{(tank.First != 0 ? ", " + MaterialDB.Names[tank.First].ToLowerInvariant() : "")}\nВыход {(m.mirrored ? "слева" : "справа")}, можно в трубу</color>", small);
        if (GUI.Button(new Rect(r.x + 10, r.yMax - 34, 150, 26), w.drilling ? "Стоп" : "Бурить дальше")) w.drilling = !w.drilling;
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }

    GUIStyle rightLabel;
    GUIStyle RightLabel(GUIStyle small) => rightLabel ??= new GUIStyle(small) { alignment = TextAnchor.MiddleRight, wordWrap = false };
}
