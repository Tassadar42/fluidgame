using System;
using System.Collections.Generic;
using UnityEngine;

/// State of a crusher: the piece between its rotors. What waits for them lies in the machine's stock, what is done in its output.
public class Crusher
{
    public int now;                                  // the piece being torn, 0: none
    public float progress;                           // seconds of work on it
    public int next = 1;                             // round robin over the waiting materials
    public readonly int[] turn = new int[Mat.Count]; // the outlet the next piece of a material goes to: two belts get equal shares of each
    public float outAt;                              // when something was last put out
    public int side;                                 // the end of the hopper the next piece is looked for from
    public int crushed;
    public float spin;                               // looks only: the angle of the rotors, how fast they turn, 0..1
    public float speed;
    public float soundAt;
    public readonly Port[] mouth = new Port[2];      // reach into the hopper from the left and from the right (PortK, mode 128)
}

/// The crusher: 8 x 8 cubes. The upper half is a hopper open to the sky with two toothed rotors for a floor: whatever loose
/// lies in it is drawn in piece by piece, torn by its recipe (Recipes.Crusher) and put out onto the belts at the bottom, left
/// and right in turn. What has no recipe comes out as it was, so nothing can choke the hopper. As with a drill, an outlet
/// without a belt that runs away from it is shut; with both shut it fills up and stands.
public partial class MachineSystem
{
    static int OutputTotal(Machine m) { int n = 0; foreach (int k in m.output) n += k; return n; }

    public const int CrusherSide = 2 * N, CrusherFloor = N;      // cubes: outer size, solid rows under the hopper
    const int CrusherIn = 6, CrusherOut = 8;                     // pieces waiting for the rotors and for the outlets
    const float PassSeconds = 0.35f;                             // for a piece without a recipe
    static readonly (int x, int y, int dir, bool output)[] CrusherPorts = { (0, 1, 1, true), (CrusherSide - 1, 1, 3, true) };

    static bool CrusherBody(int x, int y) => x == 0 || x == CrusherSide - 1 || y < CrusherFloor;

    static Crusher NewCrusher(Vector2Int at)
    {
        var c = new Crusher();
        // an inlet looks from two cubes past its own on: these stand one cube outside the walls
        c.mouth[0] = new Port { cube = at + new Vector2Int(-1, CrusherFloor), dir = 3 };
        c.mouth[1] = new Port { cube = at + new Vector2Int(CrusherSide, CrusherFloor), dir = 1 };
        return c;
    }

    /// Whether a point is in the open hopper of a crusher: what the hook lets go there just falls in.
    public static bool InHopper(Machine m, Vector2 world) => m.crusher != null && world.y > (m.origin.y + CrusherFloor) * Cube;

    static int StockTotal(Machine m) { int n = 0; foreach (int k in m.stock) n += k; return n; }

    static Recipe CrushOf(int mat) => Array.Find(Recipes.Crusher, r => r.inMat[0] == mat);

    bool HopperPort(Machine m, out Port p, out uint mode)
    {
        var c = m.crusher;
        p = c.mouth[c.side];
        mode = (uint)p.dir | 128u | (uint)(CrusherSide - 2) << 8 | 1u << 12 | 2u << 16;
        if (StockTotal(m) + m.asking >= CrusherIn) return false;
        c.side = 1 - c.side;
        return true;
    }

    void StepCrusher(Machine m, float dt)
    {
        var c = m.crusher;
        if (c.now == 0)
            for (int k = 0; k < Mat.Count && c.now == 0; k++)
            {
                int mat = (c.next + k) % Mat.Count;
                if (m.stock[mat] <= 0) continue;
                var r = CrushOf(mat);
                int gives = 1;
                if (r != null) { gives = 0; foreach (int n in r.outCount) gives += n; }
                if (OutputTotal(m) + gives > CrusherOut) break;
                m.stock[mat]--;
                c.now = mat; c.next = mat + 1; c.progress = 0f;
            }
        bool runs = c.now != 0;
        c.speed = Mathf.MoveTowards(c.speed, runs ? 1f : 0f, dt * (runs ? 3f : 0.8f));       // heavy: they run down slowly
        c.spin = Mathf.Repeat(c.spin + dt * 150f * m.Pace * c.speed, 360f);
        if (!runs) return;
        c.progress += dt * m.Pace;
        CrusherSound(m);
        var recipe = CrushOf(c.now);
        if (c.progress < (recipe?.seconds ?? PassSeconds)) return;
        if (recipe == null) m.output[c.now]++;
        else { for (int i = 0; i < recipe.outMat.Length; i++) m.output[recipe.outMat[i]] += recipe.outCount[i]; c.crushed++; }
        c.now = 0;
    }

    void CrusherSound(Machine m)
    {
        if (GameClock.Now < m.crusher.soundAt || !View.Overlaps(m.WorldRect)) return;
        m.crusher.soundAt = GameClock.Now + 0.45f;
        Audio?.Play(GameAudio.Sfx.Crumble, 0.10f, 0.2f);
    }

    /// The next piece for an outlet. The last one of a material waits for the outlet whose turn it is, but not for long: that
    /// one may be stuck.
    static int CrusherGive(Machine m, Port p, ulong mask)
    {
        var c = m.crusher;
        int own = m.ports.IndexOf(p);
        bool share = m.ports[1 - own].belt && GameClock.Now - c.outAt < 1f;
        for (int mat = 1; mat < Mat.Count; mat++)
        {
            int left = m.output[mat] - m.flying[mat];
            if (left <= 0 || !Has(mask, mat) || (share && left == 1 && c.turn[mat] != own)) continue;
            c.turn[mat] = 1 - own;
            c.outAt = GameClock.Now;
            m.flying[mat]++;
            return mat;
        }
        return 0;
    }

    public static string CrusherStatus(Machine m)
    {
        var c = m.crusher;
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        if (!m.ports.Exists(p => p.belt)) return "<color=#ffb060>Нет ленты ни у одного выхода</color>";
        if (c.now != 0) return $"<color=#8fe08f>Работает:</color> {CrushText(c.now)}";
        return StockTotal(m) > 0 ? "<color=#ffb060>Выходы забиты: продукцию нужно увозить</color>" : "Ждёт: в бункере пусто";
    }

    static string CrushText(int mat)
    {
        var r = CrushOf(mat);
        return r == null ? $"{MaterialDB.Names[mat]} — проходит как есть" : $"{MaterialDB.Names[mat]} → {MaterialDB.Names[r.outMat[0]]}";
    }

    // ------------------------------------------------------------ drawing
    /// The rotors turn towards each other and bite into the lowest row of the hopper; crumbs fall through the window below.
    void DrawCrusher(Machine m)
    {
        const float W = CrusherSide * Cube, Axle = CrusherFloor * Cube - 1.3f, Size = 7f, Apart = 2.75f;
        float X0 = m.origin.x * Cube, Y0 = m.origin.y * Cube;
        var whole = Gfx.WorldRect(X0, Y0, X0 + W, Y0 + W);
        if (Event.current.type != EventType.Repaint || whole.xMax < 0 || whole.yMax < 0 || whole.x > Screen.width || whole.y > Screen.height) return;
        var c = m.crusher;
        var r = c.now != 0 ? CrushOf(c.now) : null;
        if (c.now != 0)
        {
            // crumbs of the piece, already of what it becomes
            Color piece = MatColor(c.now), crumb = MatColor(r != null ? r.outMat[0] : c.now);
            float part = Mathf.Clamp01(c.progress / (r?.seconds ?? PassSeconds));
            for (int k = 0; k < 7; k++)
            {
                float t = Mathf.Repeat(part + k * 0.37f, 1f), x = X0 + W * 0.5f + ((k * 5 % 7) / 6f - 0.5f) * 8f * (0.35f + 0.65f * t), y = Y0 + Mathf.Lerp(Axle - 0.5f, 2.2f, t * t);
                Gfx.Fill(Gfx.WorldRect(x - 0.35f, y, x + 0.35f, y + 0.7f), Gfx.Shade(crumb, k % 2 == 0 ? 1f : 0.8f));
            }
            // the piece itself goes down between the rotors
            float half = Mathf.Lerp(1f, 0.35f, part), top = Y0 + Mathf.Lerp(Axle + 3.6f, Axle + 0.6f, part);
            Gfx.Fill(Gfx.WorldRect(X0 + W * 0.5f - half, top - 1.6f, X0 + W * 0.5f + half, top), piece);
        }
        var gm = Ui.Matrix;
        float size = Size * Gfx.Ppc;
        for (int k = 0; k < 2; k++)
        {
            var at = Gfx.ToGui(new Vector2(X0 + W * 0.5f + (k == 0 ? -Apart : Apart), Y0 + Axle));
            Gfx.Rotate(k == 0 ? c.spin : 30f - c.spin, at);
            GUI.DrawTextureWithTexCoords(new Rect(at.x - size * 0.5f, at.y - size * 0.5f, size, size), ToolIcons.Shredder, k == 0 ? new Rect(0, 0, 1, 1) : new Rect(1, 0, -1, 1));
            Ui.Matrix = gm;
        }
        // what is ready lies at the bottom of the window
        int n = 0;
        for (int mat = 1; mat < Mat.Count; mat++)
            for (int k = 0; k < m.output[mat] && n < CrusherOut; k++, n++)
            {
                float x = X0 + W * 0.5f + (n % 2 == 0 ? 1f : -1f) * (0.7f + n / 2 * 1.35f);
                Gfx.Fill(Gfx.WorldRect(x - 0.6f, Y0 + 2.05f, x + 0.6f, Y0 + 3.1f), Gfx.Shade(MatColor(mat), n % 3 == 0 ? 0.85f : 1f));
            }
        // a lamp on the case: green while it works, amber when it cannot get rid of its goods
        bool stuck = c.now == 0 && StockTotal(m) > 0;
        Gfx.Fill(Gfx.WorldRect(X0 + 0.55f, Y0 + 6.7f, X0 + 1.45f, Y0 + 7.6f), c.now != 0 ? new Color(0.45f, 0.95f, 0.45f) : stuck ? new Color(1f, 0.65f, 0.2f) : new Color(0.2f, 0.25f, 0.25f));
    }

    void CrusherPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        const float W = 420f;
        var list = Recipes.Crusher;
        var r = PanelRect(m, W, 74f + list.Length * 22f + 88f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Дробилка</b> · {MaterialDB.Names[m.mat]}, скорость {m.Price.speed * 100f:0}%", title);
        GUI.Label(new Rect(r.x + 10, r.y + 28, r.width - 20, 38), "Втягивает всё сыпучее, что лежит в бункере. Чего нет в списке, выходит как было.", small);
        float y = r.y + 68;
        foreach (var rec in list)
        {
            int from = rec.inMat[0], to = rec.outMat[0];
            bool on = m.crusher.now == from;
            if (on) Gfx.Fill(new Rect(r.x + 8, y, r.width - 16, 21), new Color(1f, 0.8f, 0.35f, 0.18f));
            GUI.DrawTexture(new Rect(r.x + 12, y + 1, 19, 19), ToolIcons.Item(from));
            GUI.Label(new Rect(r.x + 36, y + 1, 170, 20), MaterialDB.Names[from], small);
            GUI.Label(new Rect(r.x + 208, y + 1, 20, 20), "→", small);
            GUI.DrawTexture(new Rect(r.x + 230, y + 1, 19, 19), ToolIcons.Item(to));
            GUI.Label(new Rect(r.x + 254, y + 1, 156, 20), (rec.outCount[0] > 1 ? $"{rec.outCount[0]} × " : "") + MaterialDB.Names[to], small);
            y += 22;
        }
        GUI.Label(new Rect(r.x + 10, y + 8, r.width - 20, 20), $"Состояние: {CrusherStatus(m)}", small);
        GUI.Label(new Rect(r.x + 10, y + 30, r.width - 20, 20), $"Ждут: <b>{StockTotal(m)}</b>/{CrusherIn}   готово: <b>{OutputTotal(m)}</b>/{CrusherOut}   раздроблено: {m.crusher.crushed}", small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
