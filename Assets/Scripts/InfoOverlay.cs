using System;
using System.Collections.Generic;
using UnityEngine;

/// Info mode (Tab): a card of icons over every building that has something to tell: what a filter lets through, what a
/// recipe takes and makes and how much of it lies in the buffers, what a storage holds. A new kind of building says what
/// it has to say in Describe with the few words of Card, the layout and drawing are common.
public class InfoOverlay
{
    /// Rows of icons with short texts.
    class Card
    {
        public struct Cell { public Texture2D icon; public string text; public float size; public bool struck, shut; }
        public readonly List<List<Cell>> rows = new List<List<Cell>>();
        List<Cell> Last { get { if (rows.Count == 0) Row(); return rows[rows.Count - 1]; } }

        public Card Row() { rows.Add(new List<Cell>()); return this; }
        public Card Text(string s) { Last.Add(new Cell { text = s, size = 1f }); return this; }
        /// size: 1 = a usual icon.
        public Card Icon(int mat, string text = null, float size = 1f, bool struck = false) { Last.Add(new Cell { icon = ToolIcons.Item(mat), text = text, size = size, struck = struck }); return this; }
        /// A red cross: nothing gets through.
        public Card Shut() { Last.Add(new Cell { shut = true, size = 1f }); return this; }

        /// What a filter lets through, as short as possible.
        public Card Filter(ulong mask, int[] of)
        {
            bool On(int m) => ((mask >> m) & 1ul) != 0;
            var on = Array.FindAll(of, On);
            var off = Array.FindAll(of, m => !On(m));
            if (on.Length == 0) return Shut();
            if (off.Length == 0) return Text("всё");
            if (off.Length <= 3 && on.Length > 4)
            {
                Text("всё, кроме");
                foreach (int m in off) Icon(m, null, 1f, true);
                return this;
            }
            int show = on.Length <= 4 ? on.Length : 3;
            for (int i = 0; i < show; i++) Icon(on[i]);
            return show < on.Length ? Text($"+{on.Length - show}") : this;
        }
    }

    public bool On;
    readonly FluidSim sim;
    readonly MachineSystem machines;
    readonly ValveSystem valves;
    readonly DrillSystem drills;
    readonly LampSystem lamps;
    readonly SignalSystem signals;
    GUIStyle style;

    public InfoOverlay(FluidSim sim, MachineSystem machines, ValveSystem valves, DrillSystem drills, LampSystem lamps, SignalSystem signals)
    {
        this.sim = sim; this.machines = machines; this.valves = valves; this.drills = drills; this.lamps = lamps; this.signals = signals;
    }

    // ------------------------------------------------------------ what there is to tell
    public void Draw(GUIStyle small)
    {
        machines.InfoMode = On;
        if (!On || Event.current.type != EventType.Repaint) return;
        if (style == null) style = new GUIStyle(small) { alignment = TextAnchor.MiddleLeft, wordWrap = false, padding = new RectOffset(), margin = new RectOffset() };
        foreach (var v in valves.List)
            if (v.filter) Put(new Card().Filter(v.mask, ValveSystem.Filterable), valves.GuiRect(v), 0, 0);
        foreach (var m in machines.List) if (m.site == null) Describe(m);
        foreach (var d in drills.List)
        {
            if (d.LoadTotal == 0) continue;
            var c = new Card();
            for (int i = 1; i < Mat.Count; i++) if (d.load[i] > 0) c.Icon(i, Short(d.load[i]));
            Put(c, MachineSystem.GuiRect(d.Foot), 0, 0);
        }
        if (Gfx.Ppc >= 2f) foreach (var l in lamps.List) if (l.Lit) Put(new Card().Text(LampSystem.Span(l.left)), Gfx.CubeRect(l.pos.x, l.pos.y, LampSystem.Side), 0, 1);
        if (Gfx.Ppc >= 2f) foreach (var d in signals.List) if (d.Gives && d.kind != DeviceKind.Lever) Put(new Card().Text(SignalSystem.Shows(d)), Gfx.CubeRect(d.pos.x, d.pos.y, SignalSystem.Side), 0, 1);
        foreach (var w in sim.Wheels.List)
            Put(w.dynamo != 0 ? new Card().Text($"{w.Rpm:0.0} об/мин").Row().Text($"<color=#ffd070>{PowerSystem.Watts(w.watts)}</color>") : new Card().Text($"{w.Rpm:0.0} об/мин"), Gfx.WorldRect(w.center.x, w.center.y, w.center.x, w.center.y), 0, 0);
    }

    void Describe(Machine m)
    {
        var whole = MachineSystem.GuiRect(MachineSystem.Parts(m.kind, m.origin)[0]);
        if (whole.xMax < -200 || whole.yMax < -200 || whole.x > Screen.width + 200 || whole.y > Screen.height + 200) return;
        if (m.Crafts)
        {
            // what it makes stands out, so two machines of a kind can be told apart from afar
            var c = new Card();
            var r = m.recipe;
            if (m.kind == MachineKind.Caster && m.crafted == 0 && !m.crafting && m.stock[r.inMat[0]] == 0) { Put(c.Text("<color=#aaa>ждёт расплав</color>"), whole, 0, 0); return; }
            for (int i = 0; i < r.inMat.Length; i++) c.Icon(r.inMat[i], $"{m.stock[r.inMat[i]]}/{m.InCap(r.inMat[i])}");
            if (r.wetIn != 0) c.Icon(r.wetIn, Fluid.Cubes(m.fluids[0].tank.Total));
            c.Text("→");
            for (int i = 0; i < r.outMat.Length; i++) c.Icon(r.outMat[i], $"{m.output[r.outMat[i]]}/{m.OutCap(r.outMat[i])}", 1.6f);
            if (r.wetOut != 0) c.Icon(r.wetOut, Fluid.Cubes(m.fluids[1].tank.Total), 1.6f);
            Put(c, whole, 0, 0);
        }
        else if (m.kind == MachineKind.Storage)
        {
            Put(Contents(m, whole), whole, 0, 0);
            foreach (var p in m.ports)
            {
                ulong mask = p.mask & MachineSystem.ItemsMask;
                if (mask == MachineSystem.ItemsMask) continue;       // as it was built: the arrow says enough
                Beside(new Card().Filter(mask, MachineSystem.StorageItems), p, 0);
            }
        }
        else if (m.kind == MachineKind.Splitter)
            for (int l = 0; l < 2; l++) Beside(new Card().Text(l == 0 ? "I" : "II").Filter(m.ports[1 + l].mask & MachineSystem.ItemsMask, MachineSystem.StorageItems), m.ports[1 + l], l == 0 ? 1 : -1);
        else if (m.crusher != null)
        {
            // what it is at now, or what lies ready
            int now = m.crusher.now;
            var r = System.Array.Find(Recipes.Crusher, x => x.inMat[0] == now);
            if (now != 0) Put(r != null ? new Card().Icon(now, "").Text("→").Icon(r.outMat[0], "", 1.6f) : new Card().Icon(now, ""), whole, 0, 1);
        }
        else if (m.trafo != null) Put(new Card().Text(m.trafo.why != Transformer.Why.None ? $"<color=#ffc060>{Transformer.Say(m.trafo.why)}</color>" : $"<color=#ffd070>{PowerSystem.Watts(Mathf.Abs(m.trafo.watts))}</color> из {PowerSystem.WattsOf(m.mat):0}"), whole, 0, 0);
        else if (m.kind == MachineKind.Accumulator) Put(new Card().Text($"<color=#ffd070>{PowerSystem.Joules(m.charge)}</color>"), whole, 0, 0);
        else if (m.mirrors != null) { if (m.mirrors.mat != 0 && m.mirrors.Lit > 0) Put(new Card().Icon(m.mirrors.mat, $"{m.mirrors.temp:0} °C"), whole, 0, 1); }
        else if (m.cooler != null) Put(new Card().Text($"<color=#8cc8ff>{m.cooler.cold:0}</color> → <color=#ff9a70>{m.cooler.hot:0} °C</color>"), whole, 0, 0);
        else if (m.wind != null) Put(new Card().Text($"<color=#ffd070>{PowerSystem.Watts(m.wind.watts)}</color> из {m.wind.could:0}"), whole, 0, 0);
        else if (m.photo != null) Put(new Card().Text($"<color=#ffd070>{PowerSystem.Watts(m.photo.watts)}</color> из {m.photo.could:0.#}, {(m.photo.temp >= MachineSystem.CellDead ? "<color=#ff8060>" : m.photo.temp > MachineSystem.CellFull ? "<color=#ffc060>" : "<color=#8cc8ff>")}{m.photo.temp:0} °C</color>"), whole, 0, 0);
        else if (m.emitter != null) Put(new Card().Text($"<color=#ff9a70>{m.emitter.temp:0} °C</color>"), whole, 0, 0);
        else if (m.knife != null) Put(new Card().Text(m.knife.fault != Knife.Fault.None ? "<color=#ffc060>нет дуги</color>" : m.knife.on ? $"<color=#ffd070>{m.knife.temp:0} °C</color>" : "<color=#aaa>выкл.</color>"), whole, 0, 0);
        else if (m.electrode != null) Put(m.electrode.empty ? new Card().Icon(MaterialDB.ItemOf[m.mat], "<color=#ffc060>нет</color>") : new Card().Icon(MaterialDB.ItemOf[m.mat], $"{Mathf.Max(0f, 1f - m.electrode.worn) * 100f:0} %"), whole, 0, 0);
        else if (m.well != null) Put(m.fluids[0].tank.First != 0 ? new Card().Icon(m.fluids[0].tank.First, $"{Fluid.Cubes(m.well.flow)}/с") : new Card().Text($"{m.well.depth:0} куб."), whole, 0, 0);
        else if (m.column != null) Put(new Card().Text($"{(m.column.over ? "<color=#ff8060>" : m.column.temp >= MachineSystem.BoilOf(m.column.Feed).warm ? "<color=#8f8>" : "<color=#aaa>")}{m.column.temp:0} °C</color>").Icon(m.column.Feed, $"{m.column.rate:0.0}/с"), whole, 0, 0);
        else if (m.burner != null) Put(m.burner.heat > 0f || m.fluids[0].tank.First != 0 ? new Card().Icon(m.fluids[0].tank.First != 0 ? m.fluids[0].tank.First : m.burner.fuel, $"{m.burner.level * 100f:0}%") : new Card().Text("<color=#ffc060>нет топлива</color>"), whole, 0, 1);
        else if (m.kind == MachineKind.Launcher)
        {
            var c = new Card();
            foreach (var d in machines.Market.Demands) if (d.open) c.Row().Icon(d.mat, $"{m.stock[d.mat]}  <color=#aaa>({d.loaded}/{d.perMinute})</color>");
            c.Row().Text($"выстрел: {machines.Market.Timer}");
            Put(c, whole, 0, 0);
        }
        else if (m.forester != null) { var c = new Card().Icon(Mat.Sapling, $"{m.stock[Mat.Sapling]}/{MachineSystem.ForesterRoom}"); if (m.forester.HeapTotal > 0) c.Icon(Mat.Logs, $"{m.forester.HeapTotal}"); Put(c, whole, 0, 1); }
        else if (m.kind == MachineKind.Planter) { var c = new Card().Icon(Mat.Sapling, $"{m.stock[Mat.Sapling]}/{MachineSystem.SaplingRoom}"); if (m.Price.feed > 1f) c.Icon(Mat.Ash, $"{m.stock[Mat.Ash]}/{MachineSystem.SaplingRoom}"); Put(c, whole, 0, 1); }
    }

    /// Everything a storage holds, the most first, in a grid about as wide as the storage.
    Card Contents(Machine m, Rect r)
    {
        var have = new List<int>();
        for (int i = 1; i < Mat.Count; i++) if (m.stock[i] > 0) have.Add(i);
        have.Sort((a, b) => m.stock[b].CompareTo(m.stock[a]));
        var c = new Card();
        if (have.Count == 0) return c.Text("<color=#aaa>пусто</color>");
        float cell = IconSize * 2.5f;
        int cols = Mathf.Clamp(Mathf.FloorToInt(r.width / cell), 2, 5);
        while (cols < 6 && have.Count > cols * 4) cols++;
        for (int k = 0; k < have.Count; k++)
        {
            if (k % cols == 0) c.Row();
            c.Icon(have[k], Short(m.stock[have[k]]));
        }
        return c;
    }

    static string Short(int n) => n < 1000 ? n.ToString() : (n / 1000f).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "к";

    // ------------------------------------------------------------ layout and drawing
    static float IconSize => Mathf.Clamp(Gfx.Ppc * 5.5f, 14f, 32f);

    /// Outside of a port, clear of its arrow. dy: -1 grows upwards from it, 1 downwards, 0 centred.
    void Beside(Card c, Port p, int dy)
    {
        float s = FluidSim.Cube * Gfx.Ppc;
        var r = Gfx.CubeRect(p.cube.x, p.cube.y);
        r = p.dir == 1 ? new Rect(r.x - 2.5f * s, r.y, 0, r.height) : new Rect(r.xMax + 2.5f * s, r.y, 0, r.height);
        Put(c, r, p.dir == 1 ? -1 : 1, dy);
    }

    /// dx, dy: which way the card grows from the middle of `at` (0: centred on it).
    void Put(Card c, Rect at, int dx, int dy)
    {
        const float Pad = 3f, Gap = 3f;
        float s = IconSize, w = 0f, h = 2f * Pad;
        style.fontSize = Mathf.Clamp(Mathf.RoundToInt(s * 0.62f), 10, 16);
        float TextW(string t) => t == null ? 0f : style.CalcSize(new GUIContent(t)).x + 2f;
        float CellW(Card.Cell k) => (k.icon != null || k.shut ? s * k.size : 0f) + TextW(k.text);
        float RowH(List<Card.Cell> row) { float m = 0f; foreach (var k in row) m = Mathf.Max(m, s * k.size); return m; }
        foreach (var row in c.rows)
        {
            float rw = 0f;
            foreach (var k in row) rw += CellW(k) + Gap;
            w = Mathf.Max(w, rw - Gap);
            h += RowH(row);
        }
        w += 2f * Pad + 2f;
        var r = new Rect(at.center.x + (dx - 1) * 0.5f * w, at.center.y + (dy - 1) * 0.5f * h, w, h);
        if (r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height) return;
        Gfx.Fill(r, new Color(0.05f, 0.06f, 0.08f, 0.82f));
        Gfx.Frame(r, new Color(0.45f, 0.75f, 1f, 0.55f), 1f);
        // the cells of a grid stand under each other
        bool grid = c.rows.Count > 1 && c.rows[0].Count > 1;
        float cw = 0f;
        if (grid) foreach (var row in c.rows) foreach (var k in row) cw = Mathf.Max(cw, CellW(k) + Gap);
        if (grid && cw * c.rows[0].Count > w) cw = 0f;
        float y = r.y + Pad;
        foreach (var row in c.rows)
        {
            float x = r.x + Pad + 1f, rh = RowH(row);
            foreach (var k in row)
            {
                float x0 = x, i = s * k.size;
                var ir = new Rect(x, y + (rh - i) * 0.5f, i, i);
                if (k.icon != null) { GUI.DrawTexture(ir, k.icon); x += i; }
                if (k.shut || k.struck)
                {
                    float t = Mathf.Max(2f, i * 0.12f), q = i * 0.18f;
                    var red = new Color(1f, 0.28f, 0.22f, 0.95f);
                    Gfx.Line(new Vector2(ir.x + q, ir.yMax - q), new Vector2(ir.xMax - q, ir.y + q), t, red);
                    if (k.shut) { Gfx.Line(new Vector2(ir.x + q, ir.y + q), new Vector2(ir.xMax - q, ir.yMax - q), t, red); x += i; }
                }
                if (k.text != null) GUI.Label(new Rect(x + 1f, y, TextW(k.text) + 4f, rh), k.text, style);
                x = cw > 0f ? x0 + cw : x + TextW(k.text) + Gap;
            }
            y += rh;
        }
    }
}
