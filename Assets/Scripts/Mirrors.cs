using System;
using System.Collections.Generic;
using UnityEngine;

/// State of an array of mirrors: where it looks and what came of it at the last look (SunK).
public class Mirrors
{
    public bool aimed;
    public Vector2 aim;                  // cubes
    public readonly int[] lit = new int[MachineSystem.MirrorGroups], hit = { -1, -1, -1, -1 };     // by group: its columns in the sun, the cube its light ends on
    public readonly float[] limit = { 45f, 45f, 45f, 45f };                                        // ... and how hot that may get
    public int mat;                      // what they warm, 0: the light goes past everything
    public float temp = 20f;
    public bool cloud;                   // the rain cloud is over it
    public int Lit { get { int n = 0; foreach (int k in lit) n += k; return n; } }
    public float Limit => Mathf.Max(Mathf.Max(limit[0], limit[1]), Mathf.Max(limit[2], limit[3]));
}

/// Arrays of mirrors: 24 x 6 cubes, only the lowest row is solid. The sun stands right overhead: whatever lies over a mirror
/// shades it, but for glass, and so does the rain cloud. What light there is goes at once in a straight line to the point the
/// array is aimed at and on to the first thing that is not glass, and warms that one. How hot it can get depends on how many
/// arrays shine on the same spot: 45 °C from one, 120 °C from four; how fast, on MirrorHeat.
public partial class MachineSystem
{
    public const int MirrorsW = 24, MirrorsH = 6, MirrorGroups = 4;
    public static float MirrorHeat = 120f;           // heat a second of a whole array in the sun (-mirrorheat)
    public const float MirrorStep = 25f;            // °C each one adds to the most a spot gets to
    const int MirrorEvery = 4, SpotSize = 2;                     // ticks between looks; cubes: hits this near to one another are one spot
    const float CopyReach = 80f;                                 // a new array looks where the nearest one within this many cubes does

    /// The cloud that hides the sun, from - to in units; from > to: none.
    public Func<Vector2> Shade = () => new Vector2(1f, -1f);
    readonly List<FluidSim.RayGpu> rays = new List<FluidSim.RayGpu>();
    float raysAsked = -9f;

    void RunMirrors(float dt)
    {
        if (frame % MirrorEvery != 0) return;
        rays.Clear();
        List<Machine> of = null;
        var shade = Shade();
        foreach (var m in List)
        {
            var s = m.mirrors;
            if (s == null || m.site != null || rays.Count + MirrorGroups > FluidSim.MaxRays) continue;
            if (!s.aimed && Neighbour(m) is Machine n) { s.aimed = true; s.aim = n.mirrors.aim; }
            s.cloud = m.WorldRect.center.x > shade.x && m.WorldRect.center.x < shade.y;
            (of ??= new List<Machine>()).Add(m);
            const int W = MirrorsW / MirrorGroups;
            for (int g = 0; g < MirrorGroups; g++)
                rays.Add(new FluidSim.RayGpu { x0 = m.origin.x + g * W, x1 = m.origin.x + g * W + W - 1, y = m.origin.y, to = s.aim,
                    heat = m.Off ? 0f : MirrorHeat / MirrorGroups * dt * MirrorEvery, limit = s.aimed && !m.Off ? s.limit[g] : 0f });
        }
        if (of == null) return;
        bool ask = GameClock.Now >= raysAsked;
        if (ask) raysAsked = GameClock.Now + 2f;     // cleared by the answer
        int was = gen;
        sim.RunRays(rays, shade, !ask ? null : (Action<Vector2Int[]>)(r =>
        {
            raysAsked = -9f;
            if (r == null || was != gen) return;
            for (int i = 0; i < of.Count; i++)
                for (int g = 0; g < MirrorGroups; g++)
                {
                    var a = r[i * MirrorGroups + g];
                    var s = of[i].mirrors;
                    s.lit[g] = a.y & 255;
                    s.hit[g] = a.x - 1;
                    if (g == 1 || a.x > 0) { s.mat = a.x > 0 ? (a.y >> 8) & 255 : 0; s.temp = (a.y >> 16) & 0xFFFF; }
                }
            // light adds up where it falls together
            foreach (var m in of)
                for (int g = 0; g < MirrorGroups; g++)
                {
                    int at = m.mirrors.hit[g], sum = 0;
                    if (at < 0) { m.mirrors.limit[g] = AmbientOf + MirrorStep; continue; }
                    foreach (var o in of)
                        for (int k = 0; k < MirrorGroups; k++)
                            if (o.mirrors.hit[k] >= 0 && Near(at, o.mirrors.hit[k])) sum += o.mirrors.lit[k];
                    m.mirrors.limit[g] = AmbientOf + MirrorStep * sum / MirrorsW;
                }
        }));
    }

    const float AmbientOf = FluidSim.AmbientT;
    static bool Near(int a, int b) =>
        Mathf.Abs(a % FluidSim.CubesW - b % FluidSim.CubesW) <= SpotSize && Mathf.Abs(a / FluidSim.CubesW - b / FluidSim.CubesW) <= SpotSize;

    Machine Neighbour(Machine m)
    {
        Machine best = null;
        foreach (var o in List)
            if (o != m && o.mirrors != null && o.mirrors.aimed && (o.Rect.center - m.Rect.center).magnitude < (best == null ? CopyReach : (best.Rect.center - m.Rect.center).magnitude)) best = o;
        return best;
    }

    // ------------------------------------------------------------ aiming: a click in the world after the button in the panel
    public Machine Aiming;
    bool aimAll;

    /// Points of other arrays draw the cursor in, so that several can be brought together.
    public Vector2 AimPoint(Vector2 world)
    {
        var q = world / Cube;
        foreach (var o in List)
            if (o != Aiming && o.mirrors != null && o.mirrors.aimed && (o.mirrors.aim - q).magnitude < 2.5f) return o.mirrors.aim;
        return new Vector2(Mathf.Floor(q.x) + 0.5f, Mathf.Floor(q.y) + 0.5f);
    }

    public void AimAt(Machine m, Vector2 cubes, bool all = false)
    {
        var from = m.mirrors.aim;
        bool had = m.mirrors.aimed;
        foreach (var o in List)
            if (o == m || (all && o.mirrors != null && (!o.mirrors.aimed || (had && o.mirrors.aim == from)))) { o.mirrors.aim = cubes; o.mirrors.aimed = true; }
    }

    public void ClickAim(Vector2 world)
    {
        if (Aiming?.knife != null) { if (List.Contains(Aiming)) Fasten(Aiming, aimCable, world); else Aiming = null; return; }
        if (List.Contains(Aiming)) AimAt(Aiming, AimPoint(world), aimAll);
        Aiming = null;
    }

    // ------------------------------------------------------------ looks
    static readonly Color Pane = new Color(0.66f, 0.85f, 0.89f), PaneBack = new Color(0.20f, 0.27f, 0.36f), Ray = new Color(1f, 0.93f, 0.66f);

    /// Two rows of small mirrors on stalks, each turned so that it throws the light from above to the point; aim: cubes.
    public static void DrawMirrorField(Vector2Int origin, Vector2? aim, float lit, float alpha)
    {
        float x0 = origin.x * Cube, y0 = origin.y * Cube;
        var bed = Gfx.WorldRect(x0, y0, x0 + MirrorsW * Cube, y0 + MirrorsH * Cube);
        if (bed.xMax < 0 || bed.x > Screen.width || bed.yMax < 0 || bed.y > Screen.height) return;
        Color A(Color c, float k = 1f) => new Color(c.r * k, c.g * k, c.b * k, alpha);
        Gfx.Fill(Gfx.WorldRect(x0, y0, x0 + MirrorsW * Cube, y0 + Cube), A(new Color(0.23f, 0.29f, 0.38f)));
        Gfx.Fill(Gfx.WorldRect(x0, y0 + Cube - 0.45f, x0 + MirrorsW * Cube, y0 + Cube), A(new Color(0.50f, 0.58f, 0.68f)));
        int step = Gfx.Ppc < 1.5f ? 2 : 1;
        for (int k = 0; k < MirrorsW; k += step)
        {
            bool back = (k & 1) == 1;
            var p = new Vector2(x0 + (k + 0.5f) * Cube, y0 + (back ? 9.4f : 5.6f));
            var to = aim.HasValue ? (aim.Value * Cube - p).normalized : Vector2.up;
            var n = to + Vector2.up;
            n = n.sqrMagnitude < 0.01f ? new Vector2(to.x < 0f ? -1f : 1f, 0f) : n.normalized;
            var along = new Vector2(n.y, -n.x) * 1.7f;
            Gfx.WorldLine(new Vector2(p.x, y0 + Cube), p, 0.45f, A(PaneBack, back ? 0.9f : 1.3f));
            Gfx.WorldLine(p - along - n * 0.35f, p + along - n * 0.35f, 0.5f, A(PaneBack));
            Gfx.WorldLine(p - along, p + along, 0.55f, A(Color.Lerp(Pane, Color.white, 0.75f * lit), back ? 0.85f : 1f));
        }
    }

    void DrawMirrors(Machine m, bool chosen)
    {
        var s = m.mirrors;
        float lit = m.Off ? 0f : s.Lit / (float)MirrorsW;
        DrawMirrorField(m.origin, s.aimed ? s.aim : (Vector2?)null, lit, 1f);
        if (Event.current.type != EventType.Repaint || !s.aimed) return;
        const int W = MirrorsW / MirrorGroups;
        float show = chosen || Aiming == m ? 0.42f : 0.13f;
        for (int g = 0; g < MirrorGroups; g++)
        {
            if (s.hit[g] < 0 || (s.lit[g] == 0 && !chosen) || m.Off) continue;
            var from = new Vector2(m.origin.x + (g + 0.5f) * W, m.origin.y + 3f) * Cube;
            var to = new Vector2(s.hit[g] % FluidSim.CubesW + 0.5f, s.hit[g] / FluidSim.CubesW + 0.5f) * Cube;
            float k = s.lit[g] / (float)W;
            Gfx.WorldLine(from, to, 1.4f, new Color(Ray.r, Ray.g, Ray.b, show * (0.25f + 0.75f * k)));
            if (g != 1 || k <= 0f) continue;
            var c = Gfx.ToGui(to);
            float r = 7f * Gfx.Ppc;
            var was = GUI.color;
            GUI.color = new Color(1f, 0.9f, 0.55f, 0.35f * k);
            GUI.DrawTexture(new Rect(c.x - r, c.y - r, 2 * r, 2 * r), ToolIcons.Glow);
            GUI.color = was;
        }
        if (chosen) Gfx.Ring(s.aim * Cube, 1.6f, 0.35f, new Color(1f, 0.85f, 0.4f, 0.9f));
    }

    /// While a point is being chosen: the way of the light to the cursor.
    public void DrawAiming(Vector2 world)
    {
        if (Aiming == null || Event.current.type != EventType.Repaint) return;
        if (Aiming.knife != null) { DrawFastening(world); return; }
        var to = AimPoint(world) * Cube;
        var from = new Vector2(Aiming.Rect.center.x, Aiming.origin.y + 3f) * Cube;
        Gfx.WorldLine(from, to, 0.6f, new Color(1f, 0.9f, 0.5f, 0.8f));
        Gfx.Ring(to, 2.2f, 0.45f, new Color(1f, 0.85f, 0.4f, 1f));
    }

    public string MirrorStatus(Machine m)
    {
        var s = m.mirrors;
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        if (m.Off) return "Выключен сигналом";
        if (!s.aimed) return "Не наведён";
        if (s.cloud) return "Туча закрыла солнце";
        int lit = s.Lit;
        if (lit == 0) return "В тени: солнце светит строго сверху, над зеркалами может быть только стекло";
        string shade = lit < MirrorsW ? $", в тени {100 - lit * 100 / MirrorsW} % зеркал" : "";
        if (s.mat == 0) return "Луч ни во что не упирается" + shade;
        return $"Греет: {MaterialDB.Names[s.mat]}, {s.temp:0} °C, не выше {s.Limit:0} °C" + shade;
    }

    void MirrorsPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var s = m.mirrors;
        var r = PanelRect(m, 400f, 158f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), "<b>Массив зеркал</b>", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 36), MirrorStatus(m), small);
        int same = List.FindAll(o => o.mirrors != null && o.mirrors.aimed && s.aimed && (o.mirrors.aim - s.aim).magnitude <= SpotSize).Count;
        GUI.Label(new Rect(r.x + 10, r.y + 66, r.width - 20, 36), $"<color=#aaa>{(same > 1 ? $"В эту точку светят {same}: чем их больше, тем горячее (4 — до 120 °C)" : "Один греет до 45 °C, четыре в одну точку — до 120 °C")}</color>", small);
        float w = (r.width - 28f) / 2f;
        if (GUI.Button(new Rect(r.x + 10, r.y + 98, w, 24), Aiming == m && !aimAll ? "Кликните, куда светить" : "Навести")) { Aiming = m; aimAll = false; }
        if (GUI.Button(new Rect(r.x + 18 + w, r.y + 98, w, 24), Aiming == m && aimAll ? "Кликните, куда светить" : "Навести всю группу")) { Aiming = m; aimAll = true; }
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 32, 100, 24), "Закрыть")) { Selected = null; Aiming = null; }
    }
}
