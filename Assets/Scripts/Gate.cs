using System;
using System.Collections.Generic;
using UnityEngine;

/// State of a gate: how far its bolt is out and how far it shall go, cubes.
public class Gate
{
    public int ext, want;
    public bool stuck;               // something fixed is in its way
    public bool busy;                // a step is with the GPU
    public float nextAt;
}

/// The gate: a 4 x 4 case with a bolt two cubes thick that slides out of it, up to the length chosen when it was placed. The
/// bolt is of real cubes: it holds what lies on it, dams liquids and keeps the air out. It moves a cube at a time (GateK),
/// shoves loose cubes on or out of its way and stops at anything fixed. It is dragged by the mouse without a tool, or told by
/// its panel or by a signal. `turn`: the way it slides (ValveSystem.DirOf) + 4 x its length.
public partial class MachineSystem
{
    public const int GateMin = 2, GateMax = 24;
    const float GateStep = 1f / 14f;            // s a cube
    public static int GateTurn(int dir, int length) => (dir & 3) | Mathf.Clamp(length, GateMin, GateMax) << 2;
    public static int GateLength(int turn) => Mathf.Clamp(turn >> 2, GateMin, GateMax);
    public static Vector2Int GateDir(int turn) => ValveSystem.DirOf(turn & 3);

    /// The cubes of the bolt from `a` cubes out of the case to `b`.
    public static RectInt BoltRect(Vector2Int o, int turn, int a, int b)
    {
        var d = GateDir(turn);
        if (d.x != 0) return new RectInt(d.x > 0 ? o.x + N + a : o.x - b, o.y + 1, b - a, 2);
        return new RectInt(o.x + 1, d.y > 0 ? o.y + N + a : o.y - b, 2, b - a);
    }
    public static RectInt BoltOf(Machine m) => BoltRect(m.origin, m.turn, 0, m.gate.ext);

    readonly List<FluidSim.BoltGpu> bolts = new List<FluidSim.BoltGpu>();

    void RunGates()
    {
        bolts.Clear();
        List<Machine> of = null;
        foreach (var m in List)
        {
            var g = m.gate;
            if (g == null || m.site != null || g.busy) continue;
            g.want = Mathf.Clamp(g.want, 0, GateLength(m.turn));
            if (g.want == g.ext) { g.stuck = false; continue; }
            if (GameClock.Now < g.nextAt || bolts.Count >= FluidSim.MaxBolts) continue;
            bool go = g.want > g.ext;
            var at = BoltRect(m.origin, m.turn, go ? g.ext : g.ext - 1, go ? g.ext + 1 : g.ext).position;
            var d = GateDir(m.turn);
            bolts.Add(new FluidSim.BoltGpu { x = at.x, y = at.y, dx = d.x, dy = d.y, mode = go ? 1 : -1, mat = m.mat, flags = BuildCatalog.HousingFlags(m.origin) });
            g.busy = true;
            g.nextAt = GameClock.Now + GateStep;
            (of ??= new List<Machine>()).Add(m);
        }
        if (of == null) return;
        int was = gen;
        var steps = bolts.ToArray();
        sim.RunBolts(bolts, r =>
        {
            for (int i = 0; i < of.Count; i++)
            {
                var m = of[i];
                m.gate.busy = false;
                if (was != gen || r == null) continue;
                if (r[i] != 0) { m.gate.ext += steps[i].mode; m.gate.stuck = false; }
                else { m.gate.stuck = true; m.gate.nextAt = GameClock.Now + 0.25f; }
            }
        });
    }

    /// Its bolt is gone, along with a step that may still be under way.
    void DropBolt(Machine m)
    {
        int n = Mathf.Min(m.gate.ext + (m.gate.busy ? 1 : 0), GateLength(m.turn));
        for (int k = 0; k < n; k += 2)
        {
            var r = BoltRect(m.origin, m.turn, k, k + 2);
            sim.RemoveBuilt(r.x, r.y, 2, k + 2 > n ? ((GateDir(m.turn).x != 0 ? 0x5ul : 0x3ul) << (GateDir(m.turn).x < 0 ? 1 : GateDir(m.turn).y < 0 ? 2 : 0)) : 0xFul);
        }
        m.gate.ext = 0;
        m.gate.stuck = false;
    }

    // ------------------------------------------------------------ dragging
    public Machine Dragged { get; private set; }
    Vector2 dragFrom;
    int dragExt;
    bool dragMoved;

    /// Whether it is pulled by the mouse: a gate, a drive.
    public static bool Slides(Machine m) => m.gate != null || m.drive != null;
    static void Want(Machine m, int cubes)
    {
        if (m.gate != null) m.gate.want = Mathf.Clamp(cubes, 0, GateLength(m.turn));
        else m.drive.want = Mathf.Clamp(cubes, 0, DriveLength(m.turn));
    }

    public void StartDrag(Machine m, Vector2 world) { Dragged = m; dragFrom = world; dragExt = m.gate?.ext ?? m.drive.ext; dragMoved = false; }

    public void Drag(Vector2 world)
    {
        if (Dragged == null) return;
        float along = Vector2.Dot(world - dragFrom, GateDir(Dragged.turn)) / Cube;
        if (Mathf.Abs(along) > 0.6f) dragMoved = true;
        if (dragMoved) Want(Dragged, dragExt + Mathf.RoundToInt(along));
    }

    /// Let go; true if it was only a click.
    public bool EndDrag()
    {
        bool click = Dragged != null && !dragMoved;
        Dragged = null;
        return click;
    }

    // ------------------------------------------------------------ looks
    /// The case, its slot, and a handle at the end of the bolt.
    public static void DrawGateBody(Vector2Int o, int turn, float ext, Color metal, bool stuck, float alpha)
    {
        float x = o.x * Cube, y = o.y * Cube;
        const float S = N * Cube;
        var whole = Gfx.WorldRect(x, y, x + S, y + S);
        Color A(Color c, float d = 1f) => new Color(c.r * d, c.g * d, c.b * d, alpha);
        var d = GateDir(turn);
        var mid = new Vector2(x + S * 0.5f, y + S * 0.5f);
        var side = new Vector2(-d.y, d.x);
        Gfx.Fill(whole, A(new Color(0.22f, 0.27f, 0.35f)));
        Gfx.Fill(Gfx.WorldRect(x + 0.6f, y + 0.6f, x + S - 0.6f, y + S - 0.6f), A(Color.Lerp(metal, new Color(0.3f, 0.36f, 0.45f), 0.35f)));
        // the way through which it comes
        Gfx.WorldLine(mid - (Vector2)d * 2.6f, mid + (Vector2)d * S * 0.5f, 4f, A(new Color(0.07f, 0.09f, 0.13f)));
        Gfx.WorldLine(mid - (Vector2)d * 2.2f, mid + (Vector2)d * S * 0.5f, 3f, A(metal, 0.8f));
        for (int k = 0; k < 4; k++) Gfx.WorldLine(mid + (Vector2)d * (k * 1.5f - 1.8f) - side * 1.4f, mid + (Vector2)d * (k * 1.5f - 1.8f) + side * 1.4f, 0.35f, A(new Color(0.07f, 0.09f, 0.13f)));
        foreach (int k in new[] { -1, 1 })
            Gfx.WorldLine(mid + side * k * 3f - (Vector2)d * 2.8f, mid + side * k * 3f + (Vector2)d * 2.8f, 0.6f, A(new Color(0.55f, 0.63f, 0.74f)));
        Gfx.Frame(whole, A(stuck ? new Color(1f, 0.4f, 0.3f) : new Color(0.06f, 0.08f, 0.12f)), Mathf.Max(1f, (stuck ? 0.5f : 0.25f) * Gfx.Ppc));
        // the end of the bolt: a plate with a grip to pull it by
        var tip = mid + (Vector2)d * (S * 0.5f + ext * Cube);
        Gfx.WorldLine(tip - side * 2f - (Vector2)d * 0.45f, tip + side * 2f - (Vector2)d * 0.45f, 0.9f, A(new Color(0.86f, 0.58f, 0.27f)));
        Gfx.WorldLine(tip - side * 0.9f - (Vector2)d * 1.5f, tip + side * 0.9f - (Vector2)d * 1.5f, 0.6f, A(new Color(0.95f, 0.72f, 0.38f)));
    }

    void DrawGate(Machine m, bool chosen)
    {
        var g = m.gate;
        DrawGateBody(m.origin, m.turn, g.ext, MatColor(m.mat), g.stuck, 1f);
        if (!chosen && Dragged != m) return;
        var lane = GuiRect(BoltRect(m.origin, m.turn, 0, GateLength(m.turn)));
        Gfx.Fill(lane, new Color(1f, 0.8f, 0.35f, 0.08f));
        Gfx.Frame(lane, new Color(1f, 0.8f, 0.35f, 0.55f), 1f);
        if (g.want > g.ext) Gfx.Fill(GuiRect(BoltRect(m.origin, m.turn, g.ext, g.want)), new Color(1f, 0.8f, 0.35f, 0.22f));
    }

    public static string GateStatus(Machine m)
    {
        var g = m.gate;
        int l = GateLength(m.turn);
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        return (g.stuck ? $"<color=#ff9a70>Упёрлась, выдвинута на {g.ext} из {l}</color>" : g.ext == 0 ? "Убрана" : g.ext == l ? "Выдвинута полностью" : $"Выдвинута на {g.ext} из {l}")
            + (g.ext != g.want && !g.stuck ? ", движется" : "");
    }

    void GatePanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var r = PanelRect(m, 340f, 128f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Заслонка</b> · {MaterialDB.Names[m.mat]}, {GateLength(m.turn)} куб.", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 20), GateStatus(m), small);
        GUI.Label(new Rect(r.x + 10, r.y + 50, r.width - 20, 20), "<color=#aaa>Без инструмента её можно тянуть мышью</color>", small);
        float w = (r.width - 28f) / 2f;
        if (GUI.Button(new Rect(r.x + 10, r.y + 72, w, 24), "Выдвинуть")) m.gate.want = GateLength(m.turn);
        if (GUI.Button(new Rect(r.x + 18 + w, r.y + 72, w, 24), "Убрать")) m.gate.want = 0;
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 30, 100, 22), "Закрыть")) Selected = null;
    }
}
