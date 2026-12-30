using System;
using System.Collections.Generic;
using UnityEngine;

/// A pneumatic tube: goods ride in it from its inlet to its outlet.
public class Tube : IPowered
{
    public struct Item { public int mat; public float at; }         // cubes from the inlet

    public Machine from, to;                                        // its mouths
    public int mat, paid;
    public readonly List<Vector2Int> points = new List<Vector2Int>();   // cubes: the middle of the inlet, every bend, the middle of the outlet
    public readonly List<float> along = new List<float>();              // how far each of them is from the inlet
    public float Length => along[along.Count - 1];
    public readonly List<Item> items = new List<Item>();            // the one nearest to the outlet first
    public int riding, next, sent;                                  // of them on the move; where the inlet goes on over the materials; came out
    public float lackSince = -1f, cook;
    public bool stands;                                             // there is something to carry, but no current

    /// Paid by the piece: only what is on the move takes current.
    public float Wants => riding * TubeSystem.ItemWatts;
    public float Power { get; set; }

    public static Vector2 Mid(Vector2Int q) => (q + new Vector2(0.5f, 0.5f)) * FluidSim.Cube;

    public void Lay(IEnumerable<Vector2Int> way)
    {
        points.Clear(); along.Clear();
        points.AddRange(way);
        float s = 0f;
        for (int i = 0; i < points.Count; i++) { if (i > 0) s += Mathf.Abs(points[i].x - points[i - 1].x) + Mathf.Abs(points[i].y - points[i - 1].y); along.Add(s); }
    }

    public Vector2 At(float t)
    {
        int i = 1;
        while (i < points.Count - 1 && along[i] < t) i++;
        return Vector2.Lerp(Mid(points[i - 1]), Mid(points[i]), Mathf.InverseLerp(along[i - 1], along[i], t));
    }

    /// The nearest cube of it and how far that is (cubes).
    public (Vector2Int cube, float far) Nearest(Vector2 world)
    {
        var p = world / FluidSim.Cube - new Vector2(0.5f, 0.5f);
        var best = (points[0], float.MaxValue);
        for (int i = 1; i < points.Count; i++)
        {
            Vector2Int a = Vector2Int.Min(points[i - 1], points[i]), b = Vector2Int.Max(points[i - 1], points[i]);
            var q = new Vector2Int(Mathf.Clamp(Mathf.RoundToInt(p.x), a.x, b.x), Mathf.Clamp(Mathf.RoundToInt(p.y), a.y, b.y));
            float d = Vector2.Distance(p, q);
            if (d < best.Item2) best = (q, d);
        }
        return best;
    }

    public bool On(Vector2 world) => Nearest(world).far < 0.3f;
}

/// Pneumatic tubes: conveyors that need current. The tube itself hangs behind everything and stands in nobody's way; only its
/// two mouths have cubes: they are machines (MachineKind.TubeIn, TubeOut), so belts, docks, the hook and fire treat them as any
/// other. The inlet takes loose goods from both sides, the outlet gives them to the belts and machines at its sides, without
/// any it pours them out. What rides is kept here, on the CPU: a list for every tube.
/// - Speed by the metal (Speeds), 1 is a copper belt. The ports work as often as that needs (MachineSystem.Tick).
/// - Current: ItemWatts for every piece on the move, wires can be fixed anywhere along the tube. Too little of it: all goes
///   slower by the same share; none: it stands and tells the log.
public class TubeSystem : ISaved
{
    public const int Mouth = 3;                         // side of an inlet, cubes
    public const int CubesPerIngot = 4, MouthPrice = 4;
    const float C = FluidSim.Cube;
    const float CubesPerSecond = 60f / FluidSim.ConveyorEvery;
    public static float ItemWatts = 0.25f;              // for a piece on the move: the test scene's steam engine keeps 240 of them going
    public const int MouthRoom = 6;                     // pieces that wait in a mouth
    const float LackFor = 2f;                           // s before the log hears of it

    static readonly Dictionary<int, float> Speeds = new Dictionary<int, float> { [Mat.Copper] = 1f, [Mat.Metal] = 1.5f, [Mat.Steel] = 2f, [Mat.Aluminium] = 3f };
    public static float SpeedOf(int mat) => Speeds.TryGetValue(mat, out float k) ? k : 1f;

    public readonly List<Tube> List = new List<Tube>();
    readonly MachineSystem machines;
    readonly FluidSim sim;
    public Func<Vector2Int, bool> Awaited = _ => false;         // a tube is still to be built onto this mouth
    public Func<bool> Free = () => false;
    public Action<Tube, Tube> Replaced = (_, __) => { };        // old, new
    int tick;

    public TubeSystem(FluidSim sim, MachineSystem machines) { this.sim = sim; this.machines = machines; }

    public void Clear() => List.Clear();

    public static bool IsMouth(MachineKind k) => k == MachineKind.TubeIn || k == MachineKind.TubeOut;
    public static int Price(IList<Vector2Int> way) { int n = 0; for (int i = 1; i < way.Count; i++) n += Mathf.Abs(way[i].x - way[i - 1].x) + Mathf.Abs(way[i].y - way[i - 1].y); return Mathf.Max(1, Mathf.CeilToInt(n / (float)CubesPerIngot)); }

    /// The middle of a mouth.
    public static Vector2Int MidOf(Vector2Int origin) => origin + Vector2Int.one;
    public static Vector2Int OriginOf(Vector2Int mid) => mid - Vector2Int.one;

    public Machine MouthAt(Vector2Int mid, MachineKind kind) => machines.List.Find(m => m.kind == kind && MidOf(m.origin) == mid);
    public Tube Of(Machine mouth) => mouth?.tube;

    /// Both mouths have to stand. A tube that used one of them goes, what rode in it goes on in the new one.
    public Tube Add(IList<Vector2Int> way, int mat, int paid, bool refund = true)
    {
        Machine a = MouthAt(way[0], MachineKind.TubeIn), b = MouthAt(way[way.Count - 1], MachineKind.TubeOut);
        if (a == null || b == null) return null;
        var t = new Tube { from = a, to = b, mat = mat, paid = paid };
        t.Lay(way);
        foreach (var old in List.FindAll(o => o.from == a || o.to == b))
        {
            foreach (var i in old.items)
                if (t.items.Count == 0 || t.items[t.items.Count - 1].at >= 1f) t.items.Add(new Tube.Item { mat = i.mat, at = Mathf.Min(i.at, t.items.Count == 0 ? t.Length : t.items[t.items.Count - 1].at - 1f) });
                else machines.DropAt(a.Above, i.mat, 1);
            old.items.Clear();
            Replaced(old, t);
            Remove(old, refund);
        }
        a.tube = b.tube = t;
        List.Add(t);
        return t;
    }

    /// Takes the tube down, its mouths stay (Check removes those nobody needs). What rode in it falls out along the way.
    public void Remove(Tube t, bool refund = true)
    {
        if (!List.Remove(t)) return;
        foreach (var i in t.items) machines.DropAt(t.At(i.at), i.mat, 1);
        t.items.Clear();
        if (t.from.tube == t) t.from.tube = null;
        if (t.to.tube == t) t.to.tube = null;
        if (refund) machines.Refund(t.At(t.Length * 0.5f), MaterialDB.ItemOf[t.mat], t.paid);
    }

    /// Too high a voltage: nothing is left of it but its mouths, and those Check gives back.
    public void Burn(Tube t, string why)
    {
        Alerts.Tell(Alerts.Kind.Wreck, Alerts.Level.Red, "Пневмотруба сгорела: " + why, t.from.WorldRect);
        Remove(t, false);
    }

    /// The whole of it, mouths too.
    public void TakeDown(Tube t)
    {
        Remove(t);
        foreach (var m in new[] { t.from, t.to }) if (machines.List.Contains(m)) machines.Remove(m);
    }

    public Tube At(Vector2 world)
    {
        Tube best = null;
        float least = Mathf.Max(1.4f, 4f / Gfx.Ppc / C);
        foreach (var t in List) { float d = t.Nearest(world).far; if (d < least) { least = d; best = t; } }
        return best;
    }

    /// A mouth that has burnt or was taken down takes the tube with it, and the other one.
    void Check()
    {
        foreach (var t in List.FindAll(t => !machines.List.Contains(t.from) || !machines.List.Contains(t.to))) Remove(t, !Free());
        foreach (var m in machines.List.FindAll(m => IsMouth(m.kind) && m.tube == null && !Awaited(MidOf(m.origin)))) machines.Remove(m, Free());
    }

    public void Update(float dt)
    {
        if (++tick % 15 == 0) Check();
        foreach (var t in List) Step(t, dt);
    }

    void Step(Tube t, float dt)
    {
        float rate = t.Power < PowerSystem.Dead ? 0f : Mathf.Min(1f, t.Power), go = SpeedOf(t.mat) * CubesPerSecond * rate * dt;
        t.riding = 0;
        // past the end if it can go out: stopped there it would cost the ones behind it a part of their step
        bool room = Sum(t.to.output) < MouthRoom;
        float limit = room ? t.Length + go : t.Length;
        for (int i = 0; i < t.items.Count; i++)
        {
            var it = t.items[i];
            if (it.at < limit - 0.01f) t.riding++;
            it.at = Mathf.Min(limit, it.at + go);
            t.items[i] = it;
            limit = it.at - 1f;
        }
        if (t.items.Count > 0 && t.items[0].at >= t.Length - 0.01f && room)
        {
            t.to.output[t.items[0].mat]++;
            t.items.RemoveAt(0);
            t.sent++;
        }
        bool waits = false;
        if (t.items.Count == 0 || t.items[t.items.Count - 1].at >= 1f)
            for (int k = 0; k < Mat.Count; k++)
            {
                int mat = (t.next + k) % Mat.Count;
                if (t.from.stock[mat] <= 0) continue;
                waits = true;
                if (rate <= 0f) break;
                t.from.stock[mat]--;
                t.next = mat + 1;
                // where it would be had it gone in the moment there was room
                t.items.Add(new Tube.Item { mat = mat, at = t.items.Count == 0 ? 0f : Mathf.Min(t.items[t.items.Count - 1].at - 1f, go) });
                t.riding++;
                break;
            }
        // too little current for what there is to carry
        bool lacks = t.Power < 0.7f && (t.riding > 0 || waits);
        t.stands = lacks && rate <= 0f;
        if (!lacks) { t.lackSince = -1f; return; }
        if (t.lackSince < 0f) t.lackSince = GameClock.Now;
        else if (GameClock.Now - t.lackSince > LackFor)
            Alerts.Trouble(Alerts.Kind.Tube, Alerts.Level.Yellow, rate <= 0f ? "Пневмотруба стоит: нет тока" : "Пневмотруба едет медленно: не хватает тока", t.from.WorldRect, rate <= 0f ? "tubeDead" : "tubeSlow");
    }

    static int Sum(int[] n) { int s = 0; foreach (int k in n) s += k; return s; }

    // ------------------------------------------------------------ saving
    public string Id => "tubes";
    public int Version => 1;

    public void Write(SaveWriter w)
    {
        w.Write(List.Count);
        foreach (var t in List)
        {
            w.Write((byte)t.points.Count);
            foreach (var q in t.points) w.Write(q);
            w.WriteMat(t.mat); w.Write(t.paid); w.Write(t.next); w.Write(t.sent);
            w.Write(t.items.Count);
            foreach (var i in t.items) { w.WriteMat(i.mat); w.Write(i.at); }
        }
    }

    /// After the machines: the mouths are there already.
    public void Read(SaveReader r)
    {
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var way = new Vector2Int[r.ReadByte()];
            for (int i = 0; i < way.Length; i++) way[i] = r.ReadVector2Int();
            int mat = r.ReadMat(), paid = r.ReadInt32(), next = r.ReadInt32(), sent = r.ReadInt32();
            var t = Add(way, mat, paid);
            for (int k = r.ReadInt32(); k > 0; k--)
            {
                var i = new Tube.Item { mat = r.ReadMat(), at = r.ReadSingle() };
                if (i.mat != 0) t?.items.Add(i);
            }
            if (t != null) { t.next = next; t.sent = sent; }
        }
    }

    // ------------------------------------------------------------ looks
    public const float Width = 2f * C;
    static Color Casing(Color c) => new Color(Mathf.Lerp(c.r, 0.30f, 0.3f), Mathf.Lerp(c.g, 0.34f, 0.3f), Mathf.Lerp(c.b, 0.40f, 0.3f), 0.97f);
    static readonly Color Inside = new Color(0.13f, 0.18f, 0.24f, 0.93f);

    /// On the back layer: a glass channel between two rails, rings, a corner at every bend, and what rides.
    public void ToBack(List<BackLine> into, Rect view)
    {
        foreach (var t in List)
        {
            Color rail = Casing(sim.MatTable[t.mat].color);
            for (int i = 1; i < t.points.Count; i++)
            {
                Vector2 a = Tube.Mid(t.points[i - 1]), b = Tube.Mid(t.points[i]), d = (b - a).normalized;
                if (!view.Overlaps(Rect.MinMaxRect(Mathf.Min(a.x, b.x) - Width, Mathf.Min(a.y, b.y) - Width, Mathf.Max(a.x, b.x) + Width, Mathf.Max(a.y, b.y) + Width))) continue;
                into.Add(new BackLine(a, b, Width, rail, 11));
                into.Add(new BackLine(a, b, Width * 0.66f, Inside, 13));
                float len = (b - a).magnitude;
                for (float s = 4f * C; s < len - 3f * C; s += 6f * C) into.Add(new BackLine(a + d * (s - 0.45f), a + d * (s + 0.45f), Width * 1.2f, Gfx.Shade(rail, 0.8f), 12));
            }
            for (int i = 1; i < t.points.Count - 1; i++)
            {
                var p = Tube.Mid(t.points[i]);
                if (!view.Contains(p)) continue;
                var r = new Vector2(Width * 0.62f, 0f);
                into.Add(new BackLine(p - r, p + r, Width * 1.24f, Gfx.Shade(rail, 0.85f), 14));
                into.Add(new BackLine(p - r * 0.55f, p + r * 0.55f, Width * 0.7f, Inside, 15));
            }
            foreach (var it in t.items)
            {
                var p = t.At(it.at);
                if (!view.Contains(p)) continue;
                Color c = sim.MatTable[it.mat].color; c.a = 1f;
                into.Add(new BackLine(p - new Vector2(0.85f, 0f), p + new Vector2(0.85f, 0f), 1.7f, c, 16));
            }
        }
    }

    /// OnGUI, after Gfx.SetView: the one the mouse is over or that is open; `plan`: which way they all go.
    public void Draw(Tube hover, bool plan)
    {
        if (Event.current.type != EventType.Repaint) return;
        foreach (var t in List)
        {
            if (t == hover) Outline(t.points, new Color(1f, 0.8f, 0.35f, 0.35f));
            if (plan || t == hover) Arrows(t.points, new Color(1f, 1f, 1f, 0.85f));
        }
    }

    public static void Outline(IList<Vector2Int> way, Color c)
    {
        for (int i = 1; i < way.Count; i++) Gfx.WorldLine(Tube.Mid(way[i - 1]), Tube.Mid(way[i]), Width, c);
    }

    public static void Arrows(IList<Vector2Int> way, Color c)
    {
        for (int i = 1; i < way.Count; i++)
        {
            Vector2 a = Tube.Mid(way[i - 1]), b = Tube.Mid(way[i]), d = b - a;
            float len = d.magnitude;
            if (len < 5f * C) continue;
            d /= len;
            int n = Mathf.Max(1, Mathf.FloorToInt(len / (24f * C)));
            for (int k = 0; k < n; k++) Gfx.FlowArrow(Gfx.ToGui(a + d * (len * (k + 0.5f) / n)), new Vector2(d.x, -d.y), Mathf.Clamp(Gfx.Ppc * 6f, 12f, 28f), c);
        }
    }

    /// How it is doing, for its panel and the card at the cursor.
    public string About(Tube t, PowerSystem power)
    {
        string load = $"Едет {t.items.Count}, до {60f * SpeedOf(t.mat) * CubesPerSecond:0} в минуту. Длина {t.Length:0} кубов, скорость {SpeedOf(t.mat) * 100f:0} %";
        string watts = $"Ток: {PowerSystem.Watts(t.Wants)}, по {ItemWatts.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"))} Вт на каждый груз в пути";
        string state = Free() ? "" : power.WrongLevel(t) is string wrong ? $"\n<color=#ff9a70>{wrong}</color>"
            : t.Power < PowerSystem.Dead ? $"\n<color=#ff9a70>{(power.NetOf(t) == null ? "Тока нет: подведите провод к любому месту трубы" : "В сети нет тока")}</color>"
            : t.Power < 0.98f ? $"\n<color=#ffc060>Тока не хватает: везёт на {t.Power * 100f:0} % скорости</color>" : "";
        return load + "\n" + watts + state;
    }
}

/// Mouths of tubes as machines.
public partial class MachineSystem
{
    public TubeSystem Tubes;
    static readonly (int x, int y, int dir, bool output)[] TubeInPorts = { (0, 1, 1, false), (TubeSystem.Mouth - 1, 1, 3, false) }, TubeOutPorts = { (0, 1, 1, true), (TubeSystem.Mouth - 1, 1, 3, true) };

    /// The outlet that pours when there is no belt and no machine on either side: on the side the goods come out by themselves.
    static bool Pours(Machine m, Port p)
    {
        if (m.tube == null || m.looked < 3 || m.ports.Exists(q => q.belt || q.dock != null)) return false;
        int side = 1;
        var w = m.tube.points;
        for (int i = 1; i < w.Count; i++) if (w[i].x != w[i - 1].x) side = w[i].x > w[i - 1].x ? 1 : -1;
        return SideOf(p) == side;
    }

    ulong MouthIntake(Machine m) => m.tube != null && m.Total + m.asking < TubeSystem.MouthRoom ? LooseMask : 0ul;

    /// Mouths work as often as their metal is fast; true: one of them is due now.
    bool WindMouths(float dt)
    {
        bool any = false;
        foreach (var m in List)
        {
            if (!TubeSystem.IsMouth(m.kind)) continue;
            m.due = Mathf.Min(m.due + dt * 60f / FluidSim.ConveyorEvery * TubeSystem.SpeedOf(m.mat), 2f);
            m.now = m.due >= 1f;
            if (m.now) { m.due -= 1f; any = true; }
        }
        return any;
    }

    /// The whole tube, opened from either of its mouths.
    void TubePanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var t = m.tube;
        var r = PanelRect(m, 420f, 146f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Пневмотруба</b> · {MaterialDB.Names[m.mat]}", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 76), t == null ? "Труба ещё строится" : Tubes.About(t, Current) + (m.kind == MachineKind.TubeOut && Total(m.output) > 0 && t.items.Count > 0 && t.riding == 0 ? "\n<color=#ffc060>На выходе некуда класть груз</color>" : ""), small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }

    static int Total(int[] n) { int s = 0; foreach (int k in n) s += k; return s; }

    void DrawMouth(Machine m) => DrawMouth(m.origin, m.kind == MachineKind.TubeOut, MatColor(m.mat), 1f, m.tube != null && m.tube.riding > 0 && m.tube.Power >= PowerSystem.Dead);

    /// A round flange with a dark throat; the ring glows green at an inlet, orange at an outlet.
    public static void DrawMouth(Vector2Int origin, bool output, Color metal, float alpha, bool runs)
    {
        var r = GuiRect(new RectInt(origin, new Vector2Int(TubeSystem.Mouth, TubeSystem.Mouth)));
        if (r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height) return;
        Color dark = new Color(0.07f, 0.09f, 0.13f, alpha), body = new Color(metal.r, metal.g, metal.b, alpha), lit = output ? OutCol : InCol;
        lit.a = alpha * (runs ? 0.75f + 0.25f * Mathf.Sin(GameClock.Real * 7f) : 0.55f);
        float u = r.width / 12f;
        Rect In(float d) => new Rect(r.x + d * u, r.y + d * u, r.width - 2f * d * u, r.height - 2f * d * u);
        Gfx.Fill(r, dark);
        Gfx.Fill(In(0.6f), body);
        Gfx.Fill(new Rect(r.x + 0.6f * u, r.y + 0.6f * u, r.width - 1.2f * u, 1.1f * u), Gfx.Shade(body, 1.3f));
        Gfx.Fill(new Rect(r.x + 0.6f * u, r.yMax - 1.7f * u, r.width - 1.2f * u, 1.1f * u), Gfx.Shade(body, 0.65f));
        Gfx.Fill(In(2.3f), dark);
        Gfx.Fill(In(3f), lit);
        Gfx.Fill(In(4.1f), dark);
    }
}
