using System;
using System.Collections.Generic;
using UnityEngine;

/// State of a splitter: loose cubes riding through it, one queue for each outlet (0 lower, 1 upper). A crossing has the
/// same, a queue for each of its two streams.
public class Splitter
{
    public class Piece { public int mat; public float t; }       // t: 0 just in .. 1 at the outlet

    public int room = 3;                                         // pieces on the way to one outlet
    public readonly List<Piece>[] lanes = { new List<Piece>(), new List<Piece>() };
    public readonly bool[] open = new bool[2];                   // a belt stands at the outlet (told by PortK)
    public readonly int[] turn = new int[Mat.Count];             // the outlet the next piece of a material goes to
    public readonly int[] sent = new int[2];
    public int Total => lanes[0].Count + lanes[1].Count;
}

/// The splitter with a filter: 4 x 4 cubes, belts of its own inside. What a belt brings to its input leaves by the
/// lower outlet (I, level with the input) or the upper one (II, 3 cubes higher). Each outlet has a filter, everything
/// ticked at first. A material allowed at both goes to them in turn, half and half; while one is jammed or has no
/// belt, all of it goes to the other. What is allowed at neither waits on the belt.
public partial class MachineSystem
{
    public const int SplitterSide = 4;
    static readonly string[] LaneName = { "I", "II" };

    static ulong LaneMask(Machine m, int lane) => m.ports[1 + lane].mask;

    /// Whether an outlet takes one more piece of any kind.
    static bool LaneFree(Splitter s, int lane) => s.open[lane] && s.lanes[lane].Count < s.room;

    static ulong SplitterIntake(Machine m)
    {
        ulong mask = 0;
        for (int l = 0; l < 2; l++) if (LaneFree(m.splitter, l)) mask |= LaneMask(m, l) & ItemsMask;
        return mask;
    }

    static void SplitterTake(Machine m, int mat)
    {
        var s = m.splitter;
        int l = s.turn[mat];
        if (!LaneFree(s, l) || !Has(LaneMask(m, l), mat)) l = 1 - l;
        // both may have closed since the port was asked: the piece waits inside then
        if (!Has(LaneMask(m, l), mat) && Has(LaneMask(m, 1 - l), mat)) l = 1 - l;
        s.turn[mat] = 1 - l;
        s.lanes[l].Add(new Splitter.Piece { mat = mat });
    }

    /// The piece waiting at an outlet, 0 if there is none (the port then only asks whether a belt is there).
    static int SplitterGive(Machine m, int lane)
    {
        var q = m.splitter.lanes[lane];
        if (q.Count == 0 || q[0].t < 1f) return 0;
        int mat = q[0].mat;
        q.RemoveAt(0);
        return mat;
    }

    /// Result of an outlet's port: 1 put out, 0 no room on the belt, 2 no belt.
    static void SplitterResult(Machine m, int lane, int mat, uint res)
    {
        var s = m.splitter;
        s.open[lane] = res != 2;
        if (mat != 0 && res == 1) s.sent[lane]++;
        else if (mat != 0) s.lanes[lane].Insert(0, new Splitter.Piece { mat = mat, t = 1f });
        if (res != 2 || m.kind == MachineKind.Crossing) return;       // the streams of a crossing never mix
        // the belt is gone: what waited for it turns to the other outlet
        for (int k = s.lanes[lane].Count - 1; k >= 0; k--)
        {
            var p = s.lanes[lane][k];
            if (!LaneFree(s, 1 - lane) || !Has(LaneMask(m, 1 - lane), p.mat)) continue;
            s.lanes[lane].RemoveAt(k);
            s.lanes[1 - lane].Add(p);
        }
    }

    void StepSplitter(Machine m, float dt)
    {
        float step = dt * sim.MatTable[m.mat].beltSpeed / 0.6f;
        foreach (var q in m.splitter.lanes) foreach (var p in q) p.t = Mathf.Min(1f, p.t + step);
    }

    /// Pieces on the way go to the machine's stock, so they fall out with the rest.
    static void EmptySplitter(Machine m)
    {
        if (m.splitter == null) return;
        foreach (var q in m.splitter.lanes) { foreach (var p in q) m.stock[p.mat]++; q.Clear(); }
    }

    // ------------------------------------------------------------ drawing
    /// Top of the inner belts over the splitter's bottom, `u` along it from the input, in world units.
    static float LaneTop(int lane, float u) => lane == 0 ? 2f : Mathf.Lerp(2f, 8f, Mathf.InverseLerp(1.2f, 6.8f, u));

    void DrawSplitter(Machine m) => DrawSplitterLooks(m.origin, m.mirrored, sim.MatTable[m.mat].color, sim.MatTable[m.mat].beltSpeed, m);

    void DrawSplitterLooks(Vector2Int origin, bool mirrored, Color body, float speed, Machine m)
    {
        const float S = SplitterSide * Cube;
        float X0 = origin.x * Cube, Y0 = origin.y * Cube;
        float L(float u) => mirrored ? X0 + S - u : X0 + u;
        Vector2 P(float u, float v) => new Vector2(L(u), Y0 + v);
        body.a = 1f;
        Color slat = Color.Lerp(body, Color.white, 0.22f), gap = Gfx.Shade(body, 0.25f);
        Gfx.Fill(Gfx.WorldRect(X0 + 0.5f, Y0 + 2f, X0 + S - 0.5f, Y0 + S - 0.5f), new Color(0.09f, 0.085f, 0.08f, 0.95f));
        // both belts of the fork: slats running over a dark band
        float run = Mathf.Repeat(Time.time * FluidSim.BeltSpeed * speed * 0.6f, 1.25f);
        for (int lane = 1; lane >= 0; lane--)
        {
            const float step = 0.25f;
            for (float u = 0f; u < S - 0.01f; u += step)
            {
                float a = LaneTop(lane, u), b = LaneTop(lane, u + step), way = lane == 0 ? u : u * 1.46f;
                Gfx.WorldLine(P(u, a - 0.4f), P(u + step, b - 0.4f), 0.8f, Mathf.Repeat(way - run, 1.25f) < 0.3f ? gap : slat);
            }
        }
        if (m != null)
            for (int lane = 0; lane < 2; lane++)
                foreach (var p in m.splitter.lanes[lane])
                {
                    float u = 0.4f + p.t * (S - 0.8f), v = LaneTop(lane, u) + 0.9f;
                    var r = Gfx.WorldRect(L(u) - 0.85f, Y0 + v - 0.85f, L(u) + 0.85f, Y0 + v + 0.85f);
                    Gfx.Fill(r, MatColor(p.mat));
                    Gfx.Frame(r, new Color(0, 0, 0, 0.5f));
                }
        // outlets by number: orange while something may leave there, grey when closed or without a belt
        for (int lane = 0; lane < 2; lane++)
        {
            var col = m == null || (m.splitter.open[lane] && LaneMask(m, lane) != 0) ? OutCol : ClosedCol;
            float v = lane == 0 ? 4.4f : 6.3f, u = lane == 0 ? 6.4f : 3.5f;
            for (int k = 0; k <= lane; k++)
                Gfx.WorldLine(P(u, v) + new Vector2(k * 0.8f - lane * 0.4f, -0.8f), P(u, v) + new Vector2(k * 0.8f - lane * 0.4f, 0.8f), 0.35f, col);
        }
    }

    void SplitterPanel(Machine m, GUIStyle title, GUIStyle small, Color[] matColors)
    {
        const float W = 480f, Row = 24f, Tog = 28f;
        int rows = (StorageItems.Length + 1) / 2;
        var r = PanelRect(m, W, 142 + rows * Row + 44);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Разделитель с фильтром</b> · {MaterialDB.Names[m.mat]}", title);
        float y = r.y + 30;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 54), "<b>I</b> — нижний выход, <b>II</b> — верхний выход.\nОтмечено в обоих — делит поровну, в одном — идёт только туда, ни в одном — ждёт на ленте. Полный выход уступает другому.", small);
        y += 54;
        for (int l = 0; l < 2; l++)
        {
            float x = r.x + 10 + l * (W - 20) * 0.5f;
            ulong mask = LaneMask(m, l);
            GUI.Label(new Rect(x, y, 100, 20), $"<b>{LaneName[l]}</b> {(m.splitter.open[l] ? "<color=#8fe08f>лента есть</color>" : "<color=#ffb060>нет ленты</color>")}", small);
            if (GUI.Button(new Rect(x + 104, y, 48, 18), "Все")) mask |= ItemsMask;
            if (GUI.Button(new Rect(x + 156, y, 64, 18), "Ничего")) mask &= ~ItemsMask;
            m.ports[1 + l].mask = mask;
        }
        y += 26;
        float cw = (W - 28) / 2f;
        for (int k = 0; k < StorageItems.Length; k++)
        {
            int mat = StorageItems[k];
            float x = r.x + 10 + (k % 2) * (cw + 8), yy = y + (k / 2) * Row;
            var prev = GUI.backgroundColor;
            bool any = false;
            for (int l = 0; l < 2; l++)
            {
                bool on = Has(LaneMask(m, l), mat);
                any |= on;
                GUI.backgroundColor = on ? new Color(1f, 0.8f, 0.35f) : new Color(0.55f, 0.55f, 0.58f);
                if (GUI.Button(new Rect(x + l * (Tog + 2), yy, Tog, 22), on ? $"<b>{LaneName[l]}</b>" : $"<color=#ccc>{LaneName[l]}</color>", number)) m.ports[1 + l].mask ^= 1ul << mat;
            }
            GUI.backgroundColor = prev;
            var b = new Rect(x + 2 * (Tog + 2), yy, cw - 2 * (Tog + 2), 22);
            Swatch(b, matColors[mat]);
            GUI.Label(new Rect(b.x + 20, b.y + 2, b.width - 20, 20), any ? MaterialDB.Names[mat] : $"<color=#999>{MaterialDB.Names[mat]} — ждёт</color>", small);
        }
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
