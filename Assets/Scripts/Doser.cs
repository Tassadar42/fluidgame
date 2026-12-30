using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

/// Dosers: a box put on a belt that lets no more than so many cubes a second past. The belt cube under it carries the
/// doser's number (DOSE_BITS), and the belt kernel (ConveyorK) takes one off its allowance (DoseLeft) for every cube that goes over
/// it. DoseK gives a new allowance every second of the world and leaves as much of the last one, no more: goods that come in
/// bunches still make the rate on average, and a long wait does not end in a flood.
/// It has no cubes of its own: belts, goods and liquids pass under it.
public partial class DoserSystem
{
    public class Doser
    {
        public int id;                  // 1..Max, in the flags of the belt cube
        public Vector2Int at;           // that cube
        public float rate;              // cubes a second at most
        public bool off;                // stopped by a signal
        public int belt;                // material of the belt it stands on, 0: not known yet
        public float flow = -1f;        // what really passes, a second, evened out; below 0: not known
        public float credit;            // the part of a cube carried on to the next second
        public int wait, left = -1, missed;
        public bool fresh = true;       // nothing is left over from before
        public RectInt Rect => RectAt(at);
        public Vector2 Center => ((Vector2)at + new Vector2(0.5f, Height * 0.5f)) * Cube;
        public Vector2 Head => ((Vector2)at + new Vector2(0.5f, Height - 1.5f)) * Cube;
    }

    public const int Max = 127, Width = 3, Height = 6;       // cubes
    const int Second = 60;              // ticks
    const float Cube = FluidSim.Cube;
    public const float Least = 0.1f;

    public readonly List<Doser> List = new List<Doser>();
    public Doser Selected;
    public Rect Panel { get; private set; }
    readonly FluidSim sim;
    readonly MachineSystem machines;
    readonly ConstructionSystem sites;
    readonly List<Doser> asked = new List<Doser>();
    readonly List<Doser> gone = new List<Doser>();          // their numbers have to come off the belts
    readonly List<FluidSim.DoseGpu> doses = new List<FluidSim.DoseGpu>();
    int gen;

    public DoserSystem(FluidSim sim, MachineSystem machines, ConstructionSystem sites) { this.sim = sim; this.machines = machines; this.sites = sites; }

    public static RectInt RectAt(Vector2Int at) => new RectInt(at.x - 1, at.y, Width, Height);

    /// Cubes a second a belt of this material carries at most: every other cube of it is taken in a dense stream.
    public static float Full(MatProps[] mats, int belt) => Mathf.Round(30f / FluidSim.ConveyorEvery * mats[belt].beltSpeed * 10f) / 10f;

    public void Clear() { List.Clear(); gone.Clear(); Selected = null; gen++; sim.ResetDoses(); }

    public Doser At(Vector2 world) { var q = BuildUI.CubeAt(world); return List.Find(d => d.Rect.Contains(q)); }
    public Doser On(Vector2Int cube) => List.Find(d => d.at == cube);
    public bool Overlaps(RectInt r) => List.Exists(d => d.Rect.Overlaps(r));

    /// `id`: of a saved one, the belt has it already.
    public Doser Add(Vector2Int at, float rate, int id = 0)
    {
        for (int k = 1; id == 0 && k <= Max; k++) if (!List.Exists(d => d.id == k) && !gone.Exists(d => d.id == k)) id = k;
        if (id == 0) return null;
        var l = new Doser { id = id, at = at, rate = Mathf.Max(Least, rate) };
        List.Add(l);
        return l;
    }

    public void Remove(Doser d)
    {
        if (!List.Remove(d)) return;
        gone.Add(d);
        if (Selected == d) Selected = null;
    }

    public void Set(Doser d, float rate) { rate = Mathf.Clamp(rate, Least, 99f); if (rate == d.rate) return; d.rate = rate; Fresh(d); }
    /// By a signal.
    public void Switch(Doser d, bool on) { if (d.off == !on) return; d.off = !on; Fresh(d); }
    static void Fresh(Doser d) { d.wait = 0; d.credit = 0f; d.fresh = true; }

    /// Every tick of the world.
    public void Update()
    {
        doses.Clear(); asked.Clear();
        foreach (var d in gone) { doses.Add(new FluidSim.DoseGpu { x = d.at.x, y = d.at.y, id = d.id, grant = -2 }); asked.Add(null); }
        gone.Clear();
        foreach (var d in List)
        {
            if (--d.wait > 0) continue;
            d.wait = Second;
            int grant = 0;
            if (!d.off)
            {
                // half a cube a second is one in two seconds: until then the last allowance goes on
                d.credit += d.rate;
                grant = Mathf.FloorToInt(d.credit + 0.001f);
                d.credit -= grant;
                if (grant == 0) grant = -1;
            }
            doses.Add(new FluidSim.DoseGpu { x = d.at.x, y = d.at.y, id = d.id, grant = grant, keep = d.fresh || d.off ? 0 : Mathf.CeilToInt(d.rate) });
            d.fresh = false;
            asked.Add(d);
        }
        if (doses.Count == 0) return;
        var who = asked.ToArray();
        int was = gen;
        sim.RunDoses(doses, r =>
        {
            if (r == null || was != gen) return;
            for (int i = 0; i < who.Length; i++) if (who[i] != null && List.Contains(who[i])) Read(who[i], r[4 * i], r[4 * i + 1], r[4 * i + 2], r[4 * i + 3]);
        });
    }

    void Read(Doser d, int belt, int mat, int had, int has)
    {
        if (d.left >= 0)
        {
            float passed = Mathf.Max(0, d.left - had);
            d.flow = d.flow < 0f ? passed : Mathf.Lerp(d.flow, passed, 0.2f);
        }
        d.left = has;
        if (belt != 0) { d.belt = mat; d.missed = 0; return; }
        // a belt being replaced is gone for a few frames, one still to be built is an order
        if (sites.Covers(d.at) || ++d.missed < 3) return;
        Remove(d);
        machines.Refund(d.Center, BuildCatalog.OptionOf(BuildCatalog.Kind.Doser, Mat.Copper));
        Alerts.Tell(Alerts.Kind.Wreck, Alerts.Level.Yellow, "Дозатор снят: под ним больше нет ленты", Alerts.Spot(d.Center, 6f));
    }

    // ------------------------------------------------------------ drawing (OnGUI, after Gfx.SetView)
    public static string Num(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    public void Draw(Doser hover)
    {
        foreach (var d in List)
        {
            DrawAt(d.at, d.rate, d.off, d.flow, 1f);
            if (d == hover || d == Selected) Gfx.Frame(HeadRect(d.at), new Color(1f, 0.8f, 0.35f, 0.9f), 2f);
        }
    }

    static Rect HeadRect(Vector2Int at)
    {
        float x = (at.x + 0.5f) * Cube, y = at.y * Cube;
        return Gfx.WorldRect(x - 4.2f, y + 6.4f, x + 4.2f, y + Height * Cube);
    }

    static GUIStyle digits;

    /// Two legs at the sides of the belt and a box with a dial over the goods.
    public static void DrawAt(Vector2Int at, float rate, bool off, float flow, float alpha)
    {
        float x = (at.x + 0.5f) * Cube, y = at.y * Cube;
        var head = HeadRect(at);
        if (head.xMax < -40 || head.yMax < -40 || head.x > Screen.width + 40 || head.y > Screen.height + 40) return;
        Color C(float r, float g, float b, float a = 1f) => new Color(r, g, b, a * alpha);
        for (int side = -1; side <= 1; side += 2)
        {
            float u = x + side * 3.3f;
            Gfx.Fill(Gfx.WorldRect(u - 0.55f, y - 0.3f, u + 0.55f, y + 6.6f), C(0.30f, 0.33f, 0.38f));
            Gfx.Fill(Gfx.WorldRect(u - 0.55f, y - 0.3f, u - 0.2f, y + 6.6f), C(0.46f, 0.50f, 0.56f));
            Gfx.Fill(Gfx.WorldRect(u - 0.9f, y - 0.5f, u + 0.9f, y + 0.5f), C(0.72f, 0.42f, 0.24f));
        }
        // the flap that hangs over the goods: down while nothing may pass
        Gfx.Fill(Gfx.WorldRect(x - 0.35f, y + (off ? 2.1f : 4.6f), x + 0.35f, y + 6.6f), C(0.72f, 0.42f, 0.24f, 0.9f));
        Gfx.Fill(head, C(0.60f, 0.35f, 0.21f));
        float b = Mathf.Max(1f, 0.45f * Gfx.Ppc);
        var dial = new Rect(head.x + b, head.y + b, head.width - 2 * b, head.height - 2 * b);
        Gfx.Fill(dial, C(0.06f, 0.08f, 0.10f));
        var lamp = off ? C(1f, 0.32f, 0.26f) : flow > 0.05f ? C(0.45f, 0.95f, 0.5f) : C(0.5f, 0.45f, 0.3f);
        Gfx.Fill(new Rect(dial.x, dial.yMax - Mathf.Max(1f, 0.6f * Gfx.Ppc), dial.width, Mathf.Max(1f, 0.6f * Gfx.Ppc)), lamp);
        if (Gfx.Ppc < 1.6f) return;
        digits ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Overflow, padding = new RectOffset() };
        string s = Num(rate);
        digits.fontSize = Mathf.Clamp(Mathf.RoundToInt(Gfx.Ppc * (s.Length > 3 ? 2.6f : 3.4f)), 5, 60);
        digits.normal.textColor = off ? C(0.7f, 0.4f, 0.35f) : C(1f, 0.80f, 0.42f);
        GUI.Label(new Rect(dial.x, dial.y, dial.width, dial.height - 0.6f * Gfx.Ppc), s, digits);
    }

    // ------------------------------------------------------------ settings
    const string Field = "doser";
    string typed, focus;
    Doser shown;
    bool dropFocus;
    GUIStyle field;
    public bool Typing => Selected != null && focus == Field;
    public void StopTyping() => dropFocus = true;

    public string Status(Doser d) => d.off ? "<color=#ff8a70>Закрыт сигналом</color>" : d.belt == 0 ? "<color=#ffb060>Ждёт ленту</color>"
        : d.flow < 0f ? "Измеряет поток" : $"Сейчас проходит: <b>{d.flow.ToString("0.0", CultureInfo.InvariantCulture)}</b> в секунду";

    /// For the card under the cursor.
    public string About(Doser d, string good, string grey) =>
        $"<b><size=14>Дозатор</size></b>\nПропускает до {Num(d.rate)} куб. в секунду\n{Status(d)}\n<color={grey}>Клик — настройки</color>\n<color={good}>Можно разобрать (X)</color>";

    public void DrawPanel(GUIStyle title, GUIStyle small)
    {
        var d = Selected;
        focus = GUI.GetNameOfFocusedControl();
        if (dropFocus || shown != d) { if (Typing || dropFocus) GUI.FocusControl(null); dropFocus = false; shown = d; typed = null; }
        if (d == null) { Panel = Rect.zero; return; }
        field ??= new GUIStyle(GUI.skin.textField) { alignment = TextAnchor.MiddleCenter, fontSize = 15, fontStyle = FontStyle.Bold };
        const float W = 372f, H = 214f;
        var anchor = Ui.ToUi(d.Head + new Vector2(0f, 2f * Cube));
        var r = Panel = Ui.Clamp(new Rect(anchor.x - W * 0.5f, anchor.y - H - 10f, W, H));
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.94f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.7f));
        float full = d.belt != 0 ? Full(sim.MatTable, d.belt) : 0f, y = r.y + 6;
        GUI.Label(new Rect(r.x + 10, y, W - 20, 22), "<b>Дозатор</b>", title);
        y += 26;
        GUI.Label(new Rect(r.x + 10, y, W - 20, 18), "Не больше кубов в секунду" + (d.belt != 0 ? $" (вся лента, {MaterialDB.Names[d.belt].ToLowerInvariant()}, везёт до {Num(full)}):" : ":"), small);
        y += 22;
        float now = d.rate, x = r.x + 10;
        void Step(string name, float by) { if (GUI.Button(new Rect(x, y, 46, 28), name)) { now = Mathf.Round((now + by) * 100f) / 100f; typed = null; dropFocus = true; } x += 50; }
        Step("−1", -1f); Step("−0.1", -0.1f);
        GUI.SetNextControlName(Field);
        string shows = focus == Field && typed != null ? typed : Num(now), t = GUI.TextField(new Rect(x, y, 96, 28), shows, 6, field);
        x += 100;
        Step("+0.1", 0.1f); Step("+1", 1f);
        if (t != shows || (focus == Field && typed != null))
        {
            typed = t;
            if (float.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v >= Least) now = v;
        }
        if (focus != Field) typed = null;
        y += 34;
        x = r.x + 10;
        var ready = new List<(string, float)> { ("0.5", 0.5f), ("1", 1f), ("2", 2f), ("4", 4f) };
        if (full > 0f) ready.Add(($"вся лента: {Num(full)}", full));
        foreach (var (name, v) in ready)
        {
            float w = v == full ? 148f : 46f;
            var was = GUI.backgroundColor;
            if (Mathf.Abs(now - v) < 0.001f) GUI.backgroundColor = new Color(1f, 0.8f, 0.35f);
            if (GUI.Button(new Rect(x, y, w, 24), name)) { now = v; typed = null; dropFocus = true; }
            GUI.backgroundColor = was;
            x += w + 4;
        }
        if (now != d.rate) Set(d, now);
        y += 30;
        string every = d.rate < 0.999f ? $"Это 1 куб в {Num(1f / d.rate)} с. " : "";
        GUI.Label(new Rect(r.x + 10, y, W - 20, 48), every + "Счёт начинается заново каждую секунду. Для стали поставьте 4 на ленту с железом и 1 на ленту с углём и сведите их в одну.", small);
        GUI.Label(new Rect(r.x + 10, r.yMax - 31, W - 130, 22), Status(d), small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}

/// Putting dosers on belts.
public partial class BuildUI
{
    public DoserSystem Dosers;
    bool DoserItem => Selected != null && Selected.kind == BuildCatalog.Kind.Doser;
    static BuildCatalog.Option DoserPrice => BuildCatalog.OptionOf(BuildCatalog.Kind.Doser, Mat.Copper);

    /// A belt of the player's own, no part of a machine or a valve, that goods ride on: on a slope the upper cube of a step.
    bool DoserBelt(Vector2Int q)
    {
        uint f = view.FlagsAt(q);
        return Replaceable(q) && (f & BuildCatalog.FlagConveyor) != 0 && (f & BuildCatalog.FlagUnder) == 0;
    }

    /// The belt cube nearest to the cursor in its column.
    Vector2Int? DoserSpot(Vector2 world)
    {
        const int Near = 5;
        var q = CubeAt(world);
        if (!view.Covers(q.y - Near, q.y + Near)) return null;
        for (int k = 0; k <= Near; k++)
        {
            if (DoserBelt(q + Vector2Int.down * k)) return q + Vector2Int.down * k;
            if (DoserBelt(q + Vector2Int.up * k)) return q + Vector2Int.up * k;
        }
        return null;
    }

    string DoserBlocked(Vector2Int at)
    {
        var r = DoserSystem.RectAt(at);
        if (Dosers.Overlaps(r)) return "здесь уже стоит дозатор";
        if (Dosers.List.Count >= DoserSystem.Max) return $"не больше {DoserSystem.Max} дозаторов";
        if (Sites.List.Exists(s => s.behind && s.order == OrderKind.Doser && s.cubes.Overlaps(r))) return "здесь уже идёт стройка";
        return null;
    }

    /// `rate` 0: all that the belt carries. `planned`: the belt comes with it (a blueprint).
    public bool PlaceDoser(Vector2Int at, float rate = 0f, bool planned = false, Action<DoserSystem.Doser> ready = null)
    {
        var rect = DoserSystem.RectAt(at);
        if (OnForeign(rect)) return false;
        string why = paid != null ? null : !planned && !DoserBelt(at) ? "ставится только на ленту" : DoserBlocked(at);
        if (why != null) { Flash("Дозатор: " + why); return false; }
        if (rate <= 0f) rate = DoserSystem.Full(sim.MatTable, (int)view.MatAt(at));
        var site = new Site { name = "Дозатор", cubes = rect, cell = (x, y) => y > 0, behind = true };
        site.spill = site.Center;
        site.order = OrderKind.Doser;
        site.write = w => { w.Write(at); w.Write(rate); };
        site.sketch = c => DoserSystem.DrawAt(at, rate, false, -1f, 0.45f);
        bool free = Free;
        DoserSystem.Doser made = null;
        site.finish = () =>
        {
            if ((made = Dosers.Add(at, rate)) == null) { Sites.Return(site); return; }
            ready?.Invoke(made);
        };
        site.revert = () =>
        {
            if (made == null || !Dosers.List.Contains(made)) return;
            Dosers.Remove(made);
            GiveBack(site.Center, DoserPrice, true, free);
        };
        Order(site, DoserPrice, DoserPrice.count);
        return true;
    }

    void DrawDoserGhost(Color border)
    {
        var spot = DoserSpot(hoverWorld);
        var at = spot ?? CubeAt(hoverWorld);
        string why = spot == null ? "наведите на ленту: ровную или наклонную" : DoserBlocked(at);
        float full = spot == null ? 0f : DoserSystem.Full(sim.MatTable, (int)view.MatAt(at));
        DoserSystem.DrawAt(at, full, false, -1f, why == null ? 0.8f : 0.4f);
        Frame(MachineSystem.GuiRect(DoserSystem.RectAt(at)), why != null ? new Color(1f, 0.3f, 0.25f, 0.8f) : border, 1f);
        DrawCursorLabel(why != null ? $"<color=#ff7a6a>{why}</color>" : CostText(Option.count) + $"   лента везёт до {DoserSystem.Num(full)} куб. в секунду");
    }
}
