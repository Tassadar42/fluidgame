using UnityEngine;

/// The crossing: 4 x 7 cubes that two streams of loose cubes ride through from corner to corner without mixing, no
/// filters. Its lanes rise 4 cubes over 4, so they carry on two 45 degree belts that cross, and between two level belts 4
/// cubes apart: at both sides its belts are level with its bottom and 4 cubes higher. Belts may also cross between cubes:
/// then one of them is a cube lower at the wall, ports reach it (PortK) and the lanes are drawn to it (FitCrossing). R picks one of four ways through (CrossPorts).
/// Each stream works by itself, the other may be left unused: then it is a piece of an inclined belt. An outlet needs no
/// belt, things fall out of it; a stream stands still only while its outlet is jammed or walled up.
public partial class MachineSystem
{
    public const int CrossW = 4, CrossH = 7;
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

    /// An inlet under an outlet that things fall from: it must not catch what falls past it, or the two streams would
    /// hand the same goods round and round.
    static bool UnderPour(Machine m, Port inlet)
    {
        foreach (var p in m.ports) if (p.output && p.dir == inlet.dir && p.cube.y > inlet.cube.y && !p.belt) return true;
        return false;
    }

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
        if (m.gate != null) DropBolt(m);
        if (m.drive != null && GateDir(m.turn) != GateDir(turn)) DropShaft(m);       // a new length alone changes nothing
        m.turn = turn;
        if (m.splitter == null) return;       // a gate, a drive, a cooler
        m.ports.Clear();
        m.ports.AddRange(LayoutPorts(m.kind, m.origin, turn));
        m.splitter.open[0] = m.splitter.open[1] = false;       // the ports will tell
    }

    void DrawCrossing(Machine m)
    {
        const float W = CrossW * Cube, H = CrossH * Cube;
        FitCrossing(m);
        float X0 = m.origin.x * Cube, Y0 = m.origin.y * Cube;
        Gfx.Fill(Gfx.WorldRect(X0,Y0,X0+W,Y0+H),new Color(0.075f,0.105f,0.155f,0.94f));
        int turn = m.turn;
        var ports = CrossPorts[turn & 3];
        for (int lane = 1; lane >= 0; lane--)          // the first stream passes in front
        {
            var from = ports[lane * 2];
            bool right = from.dir == 1;
            float h0 = m.fit[lane * 2], h1 = m.fit[lane * 2 + 1];
            Vector2 P(float u) => new Vector2(X0 + (right ? u : W - u), Y0 + Mathf.Lerp(h0, h1, u / W));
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

    /// Where the lanes meet the walls: the surface of the belt right behind each port, units over the bottom.
    void FitCrossing(Machine m)
    {
        if (m.fit == null || m.fitTurn != m.turn)
        {
            m.fit = new float[4];
            for (int k = 0; k < 4; k++) m.fit[k] = (m.ports[k].cube.y - m.origin.y) * Cube;
            m.fitTurn = m.turn;
            m.fitAt = 0f;
        }
        if (Time.unscaledTime < m.fitAt) return;
        m.fitAt = Time.unscaledTime + 0.5f;
        int w = CrossW + 2, y0 = m.origin.y - 3, turn = m.turn;
        sim.ReadBlock(m.origin.x - 1, y0, w, CrossH + 5, (mats, flags) =>
        {
            if (turn != m.turn) return;
            for (int k = 0; k < 4; k++)
            {
                var p = m.ports[k];
                bool left = p.dir == 1;
                int col = left ? 0 : w - 1;
                m.fit[k] = (p.cube.y - m.origin.y) * Cube;
                for (int y = p.cube.y + 1 - y0; y >= p.cube.y - 2 - y0; y--)
                {
                    uint f = flags[y * w + col], below = flags[(y - 1) * w + col];
                    if (mats[y * w + col] == 0 || (f & BuildCatalog.FlagConveyor) == 0 || (f & BuildCatalog.FlagUnder) != 0) continue;
                    bool slope = (f & BuildCatalog.FlagSlope) != 0 && (below & BuildCatalog.FlagUnder) != 0;
                    bool highHere = left == ((f & BuildCatalog.FlagRiseLeft) == 0);       // the slope's upper corner is at the wall
                    m.fit[k] = ((slope && !highHere ? y : y + 1) + y0 - m.origin.y) * Cube;
                    break;
                }
            }
        });
    }

    void CrossingPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var r = PanelRect(m, 380f, 172f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Перекрёсток</b> · {MaterialDB.Names[m.mat]}", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 36), "Два потока проходят крест-накрест и не смешиваются. Можно занять и один. Без ленты у выхода груз сыплется вниз.", small);
        float y = r.y + 68;
        for (int lane = 0; lane < 2; lane++, y += 20)
            GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"<b>{m.ports[lane * 2].name}</b> → {m.ports[lane * 2 + 1].name.ToLowerInvariant()}: "
                + $"{OutletText(m.splitter, lane, m.ports[lane * 2 + 1])}, прошло {m.splitter.sent[lane]}", small);
        if (GUI.Button(new Rect(r.x + 10, r.yMax - 34, 240, 26), $"Повернуть: {CrossName(m.turn + 1)}")) Turn(m, (m.turn + 1) & 3);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
