using System;
using UnityEngine;

/// State of a doser: which material each of its cells waits for. What has come in lies in the machine's stock, a batch
/// on its way out in its output.
public class Doser
{
    public const int Cells = 4;
    public readonly int[] want = new int[Cells];                 // 0: the cell is not used
    public bool open;                                            // a belt stands at the outlet (told by PortK)
    public float ride;                                           // the batch from the cells to the outlet, 0..1
    public int batches;

    public int Need(int mat) { int n = 0; foreach (int w in want) if (w == mat) n++; return n; }
    public bool Set => Array.Exists(want, w => w != 0);
}

/// The doser: 10 x 6 cubes, three inlets and one outlet. Each of its four cells is set to a material; when all are full
/// the four pieces leave as one batch and the cells fill again, so a mix always has the proportion seen in the cells.
/// It takes a second batch ahead, so that a belt need not wait for the other, and never more: belts of one material
/// each cannot jam one another.
public partial class MachineSystem
{
    public const int DoserW = 10, DoserH = 6;
    const int DoserAhead = 2;                      // batches it holds of every material
    static readonly (int x, int y, int dir, bool output)[] DoserPorts = { (0, 1, 1, false), (0, DoserH - 2, 1, false), (DoserW - 1, DoserH - 2, 3, false), (DoserW - 1, 1, 3, true) };

    /// Ready mixes for the buttons.
    static readonly (string name, int[] want)[] Mixes =
    {
        ("Бронза", new[] { Mat.CopperOre, Mat.CopperOre, Mat.CopperOre, Mat.TinOre }),
        ("Сталь", new[] { Mat.IronOre, Mat.IronOre, Mat.IronOre, Mat.CoalLump }),
    };

    static ulong DoserIntake(Machine m)
    {
        ulong mask = 0;
        foreach (int w in m.doser.want) if (w != 0 && m.stock[w] < m.doser.Need(w) * DoserAhead) mask |= 1ul << w;
        return mask;
    }

    static int OutputTotal(Machine m) { int n = 0; foreach (int k in m.output) n += k; return n; }

    /// What a batch still lacks, 0: nothing.
    static int DoserLacks(Machine m)
    {
        foreach (int w in m.doser.want) if (w != 0 && m.stock[w] < m.doser.Need(w)) return w;
        return 0;
    }

    void StepDoser(Machine m, float dt)
    {
        var d = m.doser;
        if (OutputTotal(m) > 0) { d.ride = Mathf.Min(1f, d.ride + dt * sim.MatTable[m.mat].beltSpeed / 0.6f); return; }
        if (!d.Set || DoserLacks(m) != 0) return;
        foreach (int w in d.want) if (w != 0) { m.stock[w]--; m.output[w]++; }
        d.ride = 0f;
        d.batches++;
    }

    /// The piece waiting at the outlet, 0 if there is none (the port then only asks whether a belt is there).
    static int DoserGive(Machine m)
    {
        if (m.doser.ride < 1f) return 0;
        for (int mat = 1; mat < Mat.Count; mat++) if (m.output[mat] > 0) { m.output[mat]--; return mat; }
        return 0;
    }

    static void DoserResult(Machine m, int mat, uint res)
    {
        m.doser.open = res != 2;
        if (mat != 0 && res != 1) m.output[mat]++;
    }

    /// Another material for a cell; what no cell waits for any more falls out on top.
    public void SetCell(Machine m, int cell, int mat)
    {
        int old = m.doser.want[cell];
        m.doser.want[cell] = mat;
        int extra = old == 0 ? 0 : m.stock[old] - m.doser.Need(old) * DoserAhead;
        if (extra <= 0) return;
        m.stock[old] -= extra;
        DropAt(m.Above, old, extra);
    }

    public static string DoserStatus(Machine m)
    {
        var d = m.doser;
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        if (!d.Set) return "<color=#ffb060>Ячейки не заданы</color>";
        if (!d.open) return "<color=#ffb060>Нет ленты у выхода</color>";
        int lacks = DoserLacks(m);
        return lacks != 0 ? $"Ждёт: <b>{MaterialDB.Names[lacks]}</b>" : "<color=#8fe08f>Работает</color>";
    }

    // ------------------------------------------------------------ drawing
    void DrawDoser(Machine m)
    {
        const float W = DoserW * Cube, Tray = 3.7f;
        float X0 = m.origin.x * Cube, Y0 = m.origin.y * Cube;
        float L(float u) => m.mirrored ? X0 + W - u : X0 + u;
        Gfx.Fill(Gfx.WorldRect(X0 + Cube, Y0 + Cube, X0 + W - Cube, Y0 + (DoserH - 1) * Cube), new Color(0.073f, 0.096f, 0.14f, 0.96f));
        var d = m.doser;
        for (int i = 0; i < Doser.Cells; i++)
        {
            float x = L(4f + i * 4f), y = Y0 + 5.9f;
            var r = Gfx.WorldRect(x - Tray * 0.5f, y, x + Tray * 0.5f, y + Tray);
            int want = d.want[i], before = 0;
            for (int k = 0; k < i; k++) if (d.want[k] == want) before++;
            bool full = want != 0 && m.stock[want] > before;
            Gfx.Fill(r, full ? new Color(0.20f, 0.26f, 0.34f) : new Color(0.12f, 0.15f, 0.20f));
            if (want != 0)
            {
                var old = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, full ? 1f : 0.28f);
                GUI.DrawTexture(r, ToolIcons.Item(want));
                GUI.color = old;
            }
            Gfx.Frame(r, full ? Gold : ClosedCol, Mathf.Max(1f, 0.25f * Gfx.Ppc));
        }
        // the batch rides out along the floor
        int n = OutputTotal(m), at = 0;
        float head = Mathf.Lerp(8f, W - Cube - 1f, d.ride);
        for (int mat = 1; mat < Mat.Count && at < n; mat++)
            for (int k = 0; k < m.output[mat]; k++, at++)
            {
                float u = L(head - at * 2f);
                var r = Gfx.WorldRect(u - 0.85f, Y0 + 2.05f, u + 0.85f, Y0 + 3.75f);
                Gfx.Fill(r, MatColor(mat));
                Gfx.Frame(r, new Color(0, 0, 0, 0.5f));
            }
    }

    int cellSel;

    void DoserPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        const float W = 400f, Box = 62f, Cell = 36f;
        const int PerRow = 10;
        int rows = (StorageItems.Length + PerRow) / PerRow;       // and one for "nothing"
        var r = PanelRect(m, W, 192f + rows * (Cell + 3f));
        var d = m.doser;
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Дозатор</b> · {MaterialDB.Names[m.mat]}", title);
        GUI.Label(new Rect(r.x + 10, r.y + 28, r.width - 20, 34), "Отдаёт партию, только когда полны все ячейки. Выберите ячейку, потом материал для неё.", small);
        cellSel = Mathf.Clamp(cellSel, 0, Doser.Cells - 1);
        float y = r.y + 66;
        var back = GUI.backgroundColor;
        for (int i = 0; i < Doser.Cells; i++)
        {
            var b = new Rect(r.x + 10 + i * (Box + 6), y, Box, Box);
            GUI.backgroundColor = i == cellSel ? new Color(1f, 0.8f, 0.35f) : new Color(0.55f, 0.55f, 0.58f);
            if (GUI.Button(b, d.want[i] == 0 ? "?" : "", number)) cellSel = i;
            if (d.want[i] != 0) GUI.DrawTexture(new Rect(b.x + 9, b.y + 9, Box - 18, Box - 18), ToolIcons.Item(d.want[i]));
        }
        GUI.backgroundColor = back;
        float bx = r.x + 10 + Doser.Cells * (Box + 6) + 4, bw = r.xMax - 10 - bx;
        for (int k = 0; k < Mixes.Length; k++)
            if (GUI.Button(new Rect(bx, y + k * 32, bw, 28), $"{Mixes[k].name} 3:1"))
                for (int i = 0; i < Doser.Cells; i++) SetCell(m, i, Mixes[k].want[i]);
        y += Box + 8;
        string over = d.want[cellSel] != 0 ? MaterialDB.Names[d.want[cellSel]] : "ячейка не занята";
        float y0 = y + 20;
        for (int k = 0; k <= StorageItems.Length; k++)
        {
            int mat = k == 0 ? 0 : StorageItems[k - 1];
            var b = new Rect(r.x + 10 + k % PerRow * (Cell + 2), y0 + k / PerRow * (Cell + 3), Cell, Cell);
            GUI.backgroundColor = d.want[cellSel] == mat ? new Color(1f, 0.8f, 0.35f) : new Color(0.55f, 0.55f, 0.58f);
            if (GUI.Button(b, mat == 0 ? "—" : "", number))
            {
                SetCell(m, cellSel, mat);
                if (mat != 0) cellSel = (cellSel + 1) % Doser.Cells;
            }
            if (mat != 0) GUI.DrawTexture(new Rect(b.x + 4, b.y + 4, Cell - 8, Cell - 8), ToolIcons.Item(mat));
            if (b.Contains(Event.current.mousePosition)) over = mat == 0 ? "не занимать" : MaterialDB.Names[mat];
        }
        GUI.backgroundColor = back;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Ячейка {cellSel + 1}: <b>{over}</b>", small);
        GUI.Label(new Rect(r.x + 10, r.yMax - 31, r.width - 130, 22), $"{DoserStatus(m)}   партий: {d.batches}", small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
