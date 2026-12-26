using System;
using System.Collections.Generic;
using UnityEngine;

/// State of a cooler: its two plates at the last look (CoolK).
public class Cooler
{
    public float cold = 20f, hot = 20f, moved;      // °C, heat a second
    public float angle;                             // looks only: its fan
}

/// The cooler: 8 x 4 cubes, standing 4 x 8 (CoolerSide). A heat pump: with current it takes heat from whatever touches its cold
/// plate, one of the long sides, and gives it off, along with that of the current, on the other one. The bigger the difference
/// between the two, the less it moves, and at `span` degrees it moves nothing more. The plates conduct as plain walls do, the
/// case between them hardly at all.
public partial class MachineSystem
{
    public const int CoolerL = 2 * N, CoolerT = N;       // cubes: along the plates, from plate to plate
    public const float CoolerColdest = 2f;               // °C: below this it does not go
    const int CoolEvery = 4;
    public static bool IsCooler(MachineKind k) => k == MachineKind.Cooler || k == MachineKind.CoolerSide;

    /// Heat a second between equally warm plates, the difference at which it stops, the hottest its hot plate gets.
    public static (float rate, float span, float hottest) CoolerOf(int mat) => mat == Mat.Steel ? (3000f, 600f, 900f) : (1500f, 400f, 600f);

    /// A plate of it, cubes. Lying: the cold one below, mirrored above; standing: on the left, mirrored on the right.
    public static RectInt Plate(MachineKind k, Vector2Int at, bool mirrored, bool hot)
    {
        bool far = hot != mirrored;
        return k == MachineKind.Cooler ? new RectInt(at.x, at.y + (far ? CoolerT - 1 : 0), CoolerL, 1) : new RectInt(at.x + (far ? CoolerT - 1 : 0), at.y, 1, CoolerL);
    }

    static bool OnPlate(MachineKind k, int x, int y) => k == MachineKind.Cooler ? y == 0 || y == CoolerT - 1 : x == 0 || x == CoolerT - 1;

    readonly List<FluidSim.CoolGpu> coolers = new List<FluidSim.CoolGpu>();
    float coolersAsked = -9f;

    void RunCoolers(float dt)
    {
        if (frame % CoolEvery != 0) return;
        coolers.Clear();
        List<Machine> of = null;
        foreach (var m in List)
        {
            if (m.cooler == null || m.site != null || coolers.Count >= FluidSim.MaxCoolers) continue;
            var (rate, span, hottest) = CoolerOf(m.mat);
            RectInt c = Plate(m.kind, m.origin, m.mirrored, false), h = Plate(m.kind, m.origin, m.mirrored, true);
            float power = m.Wants > 0f ? m.Power : 0f, t = dt * CoolEvery;
            coolers.Add(new FluidSim.CoolGpu { cx0 = c.xMin, cy0 = c.yMin, cx1 = c.xMax - 1, cy1 = c.yMax - 1, hx0 = h.xMin, hy0 = h.yMin, hx1 = h.xMax - 1, hy1 = h.yMax - 1,
                heat = power < PowerSystem.Dead ? 0f : rate * power * t, own = m.Price.watts * power * t, span = span, coldest = CoolerColdest, hottest = hottest });
            (of ??= new List<Machine>()).Add(m);
        }
        if (of == null) return;
        bool ask = GameClock.Now >= coolersAsked;
        if (ask) coolersAsked = GameClock.Now + 2f;
        int was = gen;
        sim.RunCoolers(coolers, !ask ? null : (Action<Vector4[]>)(r =>
        {
            coolersAsked = -9f;
            if (r == null || was != gen) return;
            for (int i = 0; i < of.Count; i++) { var s = of[i].cooler; s.cold = r[i].x; s.hot = r[i].y; s.moved = Mathf.Lerp(s.moved, r[i].z / (dt * CoolEvery), 0.2f); }
        }));
    }

    static readonly Color ColdCol = new Color(0.36f, 0.66f, 0.92f), HotCol = new Color(0.95f, 0.46f, 0.26f);

    /// u runs along the plates, v from the cold one to the hot one; units.
    public static void DrawCoolerBody(MachineKind k, Vector2Int at, bool mirrored, Color metal, float angle, float work, float alpha)
    {
        const float L = CoolerL * Cube, T = CoolerT * Cube;
        float x = at.x * Cube, y = at.y * Cube;
        bool lying = k == MachineKind.Cooler;
        Vector2 P(float u, float v) { if (mirrored) v = T - v; return lying ? new Vector2(x + u, y + v) : new Vector2(x + v, y + u); }
        Rect R(float u0, float v0, float u1, float v1)
        {
            Vector2 a = P(u0, v0), b = P(u1, v1);
            return Gfx.WorldRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }
        Color A(Color c, float d = 1f) => new Color(c.r * d, c.g * d, c.b * d, alpha);
        var whole = R(0, 0, L, T);
        if (whole.xMax < 0 || whole.yMax < 0 || whole.x > Screen.width || whole.y > Screen.height) return;
        Gfx.Fill(whole, A(new Color(0.21f, 0.26f, 0.34f)));
        Gfx.Fill(R(0.5f, 2.2f, L - 0.5f, T - 2.2f), A(new Color(0.13f, 0.17f, 0.23f)));
        // the plates and their fins
        for (int side = 0; side < 2; side++)
        {
            var c = Color.Lerp(metal, side == 0 ? ColdCol : HotCol, 0.45f + 0.4f * work);
            float v0 = side == 0 ? 0f : T - 1.3f, v1 = side == 0 ? 1.3f : T;
            Gfx.Fill(R(0, v0, L, v1), A(c));
            for (float u = 0.8f; u < L; u += 1.6f) Gfx.Fill(R(u, side == 0 ? 1.3f : T - 2.2f, u + 0.7f, side == 0 ? 2.2f : T - 1.3f), A(c, 0.75f));
        }
        // the fan in the middle and the pipe that carries the heat across
        for (int s = 0; s < 2; s++)
        {
            float u = s == 0 ? 2.6f : L - 2.6f;
            Gfx.WorldLine(P(u, 1.5f), P(u, T * 0.5f), 0.7f, A(ColdCol));
            Gfx.WorldLine(P(u, T * 0.5f), P(u, T - 1.5f), 0.7f, A(HotCol));
        }
        var mid = P(L * 0.5f, T * 0.5f);
        for (int b = 0; b < 4; b++)
        {
            float a = angle + b * Mathf.PI * 0.5f;
            Gfx.WorldLine(mid, mid + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 1.7f, 0.75f, A(new Color(0.62f, 0.70f, 0.80f)));
        }
        Gfx.Ring(mid, 1.95f, 0.3f, A(metal));
        Gfx.Frame(whole, A(new Color(0.06f, 0.08f, 0.12f)), Mathf.Max(1f, 0.25f * Gfx.Ppc));
        // which way the heat goes
        var way = Gfx.ToGui(P(5f, T * 0.5f + 1f)) - Gfx.ToGui(P(5f, T * 0.5f - 1f));
        for (int s = 0; s < 2; s++) Gfx.FlowArrow(Gfx.ToGui(P(s == 0 ? 4.9f : L - 4.9f, T * 0.5f)), way.normalized, Mathf.Max(9f, 2.6f * Gfx.Ppc), A(Color.Lerp(new Color(0.5f, 0.5f, 0.5f), HotCol, 0.3f + 0.7f * work)));
    }

    void DrawCooler(Machine m)
    {
        var s = m.cooler;
        float work = Mathf.Clamp01(m.Wants > 0f ? m.Power : 0f);
        if (Event.current.type == EventType.Repaint) s.angle = Mathf.Repeat(s.angle - work * 9f * Time.deltaTime * (GameClock.Paused ? 0f : 1f), Mathf.PI * 2f);
        DrawCoolerBody(m.kind, m.origin, m.mirrored, MatColor(m.mat), s.angle, work, 1f);
    }

    public static string CoolerWay(MachineKind k, bool mirrored) => k == MachineKind.Cooler ? (mirrored ? "холод сверху, жар вниз" : "холод снизу, жар вверх") : mirrored ? "холод справа, жар влево" : "холод слева, жар вправо";

    public string CoolerStatus(Machine m)
    {
        var s = m.cooler;
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        if (m.Off) return "Выключен сигналом";
        if (m.Power < PowerSystem.Dead) return "Без тока";
        var (rate, span, hottest) = CoolerOf(m.mat);
        if (s.hot >= hottest - 1f) return $"Горячая сторона на пределе: {hottest:0} °C. Отведите от неё тепло";
        if (s.moved < 1f) return s.cold <= CoolerColdest + 0.5f ? "Холодная сторона уже остыла до предела" : $"Перепад {s.hot - s.cold:0} °C — больше не осилит";
        return $"Перекачивает {Mathf.Clamp01(s.moved / rate) * 100f:0} % от полной силы" + (m.Power < 0.98f ? $", тока {m.Power * 100f:0} %" : "");
    }

    void CoolerPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var s = m.cooler;
        var (_, span, _) = CoolerOf(m.mat);
        var r = PanelRect(m, 370f, 150f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Охладитель</b> · {MaterialDB.Names[m.mat]}", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 20), CoolerStatus(m), small);
        GUI.Label(new Rect(r.x + 10, r.y + 52, r.width - 20, 20), $"<color=#8cc8ff>Холодная сторона: <b>{s.cold:0} °C</b></color>     <color=#ff9a70>Горячая: <b>{s.hot:0} °C</b></color>", small);
        GUI.Label(new Rect(r.x + 10, r.y + 74, r.width - 20, 36), $"<color=#aaa>Чем больше разница, тем меньше тепла идёт, при {span:0} °C — ничего. Греется и от своего тока ({PowerSystem.Watts(m.Price.watts)}).</color>", small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 32, 100, 24), "Закрыть")) Selected = null;
    }
}
