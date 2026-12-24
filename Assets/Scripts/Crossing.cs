using UnityEngine;

/// The crossing: 3 x 7 cubes that two streams of loose cubes ride through from corner to corner without mixing, no
/// filters. It fits into the middle of two 45 degree belts that cross, and between two level belts 4 cubes apart: at
/// both sides its belts are level with its bottom and 4 cubes higher. R picks one of four ways through (CrossPorts).
/// A stream without a belt at its outlet stands still, the other one goes on.
public partial class MachineSystem
{
    public const int CrossW = 3, CrossH = 7;
    const int CrossRoom = 4;                       // pieces of one stream inside, enough for a belt at full speed
    const int CrossLow = 1, CrossHigh = 5;         // rows of the ports, one over their belts

    static readonly string[] CrossNames = { "оба потока вправо", "оба потока влево", "навстречу, оба вверх", "навстречу, оба вниз" };
    public static string CrossName(int turn) => CrossNames[turn & 3];

    static (int x, int y, int dir, bool output)[] Cross(bool right0, bool up0, bool right1, bool up1)
    {
        (int, int, int, bool) End(bool right, bool up, bool output)
        {
            bool atRight = right == output, high = up == output;
            return (atRight ? CrossW - 1 : 0, high ? CrossHigh : CrossLow, atRight ? 3 : 1, output);
        }
        return new[] { End(right0, up0, false), End(right0, up0, true), End(right1, up1, false), End(right1, up1, true) };
    }

    /// By turn: the inlet and the outlet of the first stream, then those of the second.
    static readonly (int x, int y, int dir, bool output)[][] CrossPorts =
    {
        Cross(true, true, true, false), Cross(false, true, false, false), Cross(true, true, false, true), Cross(true, false, false, false),
    };

    static int LaneOf(Machine m, Port p) => m.ports.IndexOf(p) / 2;

    static ulong looseMask;
    /// Everything a belt can carry.
    static ulong LooseMask
    {
        get
        {
            if (looseMask == 0) for (int i = 1; i < Mat.Count; i++) if (MaterialDB.IsPowder(i)) looseMask |= 1ul << i;
            return looseMask;
        }
    }

    /// The streams go another way: the ports move, what is inside rides on to the new outlets.
    public void Turn(Machine m, int turn)
    {
        m.turn = turn;
        m.ports.Clear();
        m.ports.AddRange(LayoutPorts(m.kind, m.origin, turn));
        m.splitter.open[0] = m.splitter.open[1] = false;       // the ports will tell
    }

    void DrawCrossing(Machine m)
    {
        const float W = CrossW * Cube, H = CrossH * Cube, Low = CrossLow * Cube, High = CrossHigh * Cube;
        float X0 = m.origin.x * Cube, Y0 = m.origin.y * Cube;
        Gfx.Fill(Gfx.WorldRect(X0,Y0,X0+W,Y0+H),new Color(0.075f,0.105f,0.155f,0.94f));
        int turn = m.turn;
        var ports = CrossPorts[turn & 3];
        for (int lane = 1; lane >= 0; lane--)          // the first stream passes in front
        {
            var from = ports[lane * 2];
            bool right = from.dir == 1, up = from.y == CrossLow;
            Vector2 P(float u) => new Vector2(X0 + (right ? u : W - u), Y0 + (up ? Mathf.Lerp(Low, High, u / W) : Mathf.Lerp(High, Low, u / W)));
            DrawLane(P(0),P(W),m.mat,MatColor(m.mat),sim.MatTable[m.mat].beltSpeed);
            foreach (var p in m.splitter.lanes[lane])
            {
                var c = P(0.4f + p.t * (W - 0.8f)) + new Vector2(0f, 0.9f);
                var r = Gfx.WorldRect(c.x - 0.85f, c.y - 0.85f, c.x + 0.85f, c.y + 0.85f);
                Gfx.Fill(r, MatColor(p.mat));
                Gfx.Frame(r, new Color(0, 0, 0, 0.5f));
            }
        }
    }

    void CrossingPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var r = PanelRect(m, 380f, 172f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Перекрёсток</b> · {MaterialDB.Names[m.mat]}", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 36), "Два потока проходят крест-накрест и не смешиваются. Без ленты у выхода поток ждёт.", small);
        float y = r.y + 68;
        for (int lane = 0; lane < 2; lane++, y += 20)
            GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"<b>{m.ports[lane * 2].name}</b> → {m.ports[lane * 2 + 1].name.ToLowerInvariant()}: "
                + (m.splitter.open[lane] ? $"<color=#8fe08f>прошло {m.splitter.sent[lane]}</color>" : "<color=#ffb060>нет ленты у выхода</color>"), small);
        if (GUI.Button(new Rect(r.x + 10, r.yMax - 34, 240, 26), $"Повернуть: {CrossName(m.turn + 1)}")) Turn(m, (m.turn + 1) & 3);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
