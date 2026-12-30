using System;
using System.Collections.Generic;
using UnityEngine;

/// Laying pneumatic tubes by points, as belts are (BeltRoute): a click where goods go in, clicks where the tube turns, and
/// where they come out. It hangs behind everything, so there is no way to search for: pieces between two points run at right
/// angles, only the two mouths need room.
public partial class BuildUI
{
    public TubeSystem Tubes;
    struct TubeNode
    {
        public Vector2Int mid;          // of the mouth there, or the bend
        public bool gives, takes;       // joined: the load comes from there, goes in there
        public int side;                // ...the mouth stands on this side of what it serves
        public string what;
        public bool Joined => gives || takes;
    }

    readonly List<TubeNode> tubeNodes = new List<TubeNode>();
    bool tubeFlip;                      // R: the piece to the cursor turns the other way
    bool TubeItem => Selected != null && Selected.kind == BuildCatalog.Kind.Tube;
    public bool Tubing => TubeItem && tubeNodes.Count > 0;
    /// Tubes show which way they go while one is on the cursor.
    public bool ShowsTubes => TubeItem;

    TubeNode TubeNodeAt(Vector2 world, bool gives, bool takes)
    {
        var c = CubeAt(world);
        // a mouth that stands already: its tube is laid anew
        if (Machines.At(world) is Machine m && TubeSystem.IsMouth(m.kind) && (m.kind == MachineKind.TubeIn ? gives : takes))
            return new TubeNode { mid = TubeSystem.MidOf(m.origin), gives = m.kind == MachineKind.TubeIn, takes = m.kind == MachineKind.TubeOut, what = m.kind == MachineKind.TubeIn ? "от этого входа" : "к этому выходу" };
        var n = RouteNodeAt(world, gives, takes);
        if (n.any != null)
        {
            // the side of the machine the cursor is on, or that looks the other way
            var best = n.any[0];
            float least = float.MaxValue;
            foreach (var p in n.any)
            {
                var mid = p.cube + new Vector2Int(p.gives ? p.dx : -p.dx, 1);
                float d = Vector2Int.Distance(p.cube, c) + (MouthBlocked(mid, p.gives ? MachineKind.TubeIn : MachineKind.TubeOut) != null ? 1000f : 0f);
                if (d < least) { least = d; best = p; }
            }
            n = best;
        }
        if (n.Joined && !n.into)
        {
            int side = n.gives ? n.dx : -n.dx;
            return new TubeNode { mid = n.cube + new Vector2Int(side, 1), gives = n.gives, takes = n.takes, side = side, what = n.line ? n.gives ? "с этой ленты" : "на эту ленту" : n.what };
        }
        // a mouth put up here has to stand on the ground, not in it
        for (int k = 0; k <= 3; k++) if (MouthFits(c + new Vector2Int(0, k))) return new TubeNode { mid = c + new Vector2Int(0, k) };
        return new TubeNode { mid = c };
    }

    bool MouthFits(Vector2Int mid)
    {
        for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) if (!Buildable(view.MatAt(mid + new Vector2Int(x, y)))) return false;
        return true;
    }

    static RectInt MouthRect(Vector2Int mid) => new RectInt(TubeSystem.OriginOf(mid), new Vector2Int(TubeSystem.Mouth, TubeSystem.Mouth));

    /// Why no mouth can stand here, null if it can.
    string MouthBlocked(Vector2Int mid, MachineKind kind)
    {
        if (Tubes.MouthAt(mid, kind) != null) return null;
        var r = MouthRect(mid);
        if (r.xMin < 2 || r.yMin < 2 || r.xMax > FluidSim.CubesW - 2 || r.yMax > FluidSim.CubesH - 2) return "край мира";
        if (Sites.Overlaps(r)) return "здесь уже идёт стройка";
        if (MachineInTheWay(kind, r.min)) return "мешает другой механизм";
        if (Blocked(r, (x, y) => true) > 0) return "место занято";
        if (LaneHit(r, (x, y) => true)) return LaneText;
        return null;
    }

    /// The corner between two points: up first and down last, so it goes over what stands on the ground; from a machine
    /// rather not straight through that.
    Vector2Int? Corner(TubeNode a, TubeNode b)
    {
        if (a.mid.x == b.mid.x || a.mid.y == b.mid.y) return null;
        Vector2Int up = new Vector2Int(a.mid.x, b.mid.y), over = new Vector2Int(b.mid.x, a.mid.y);
        bool upFirst = b.mid.y > a.mid.y;
        int across = b.mid.x > a.mid.x ? 1 : -1;
        if (!upFirst && a.side == -across) upFirst = true;           // it would leave through its own machine
        else if (upFirst && b.side == across) upFirst = false;       // ...or come in through that
        return upFirst != tubeFlip ? up : over;
    }

    /// Its cubes from the inlet to the outlet: only ends and bends.
    List<Vector2Int> TubeWay(List<TubeNode> pts, bool flipLast)
    {
        var way = new List<Vector2Int>();
        bool was = tubeFlip;
        for (int i = 0; i < pts.Count; i++)
        {
            if (i > 0)
            {
                tubeFlip = i == pts.Count - 1 && flipLast ? was : tubeFlips.Contains(i);
                if (Corner(pts[i - 1], pts[i]) is Vector2Int c) way.Add(c);
            }
            way.Add(pts[i].mid);
        }
        tubeFlip = was;
        if (pts.Count > 1 && (pts[0].takes || pts[pts.Count - 1].gives)) way.Reverse();
        for (int i = way.Count - 2; i > 0; i--)
        {
            Vector2Int a = way[i] - way[i - 1], b = way[i + 1] - way[i];
            if (a == Vector2Int.zero || (a.x == 0 && b.x == 0 && a.y * b.y >= 0) || (a.y == 0 && b.y == 0 && a.x * b.x >= 0)) way.RemoveAt(i);
        }
        return way;
    }
    readonly HashSet<int> tubeFlips = new HashSet<int>();           // points whose piece was turned by R

    /// Every frame while a tube is on the cursor.
    void PlanTube(Vector2 world, bool down)
    {
        if (!down) return;
        var to = AimTube(world);
        if (tubeNodes.Count == 0)
        {
            string why = MouthBlocked(to.mid, to.takes ? MachineKind.TubeOut : MachineKind.TubeIn);
            if (why != null) { Flash("Пневмотруба: " + why); return; }
            tubeNodes.Add(to);
            return;
        }
        if (to.mid == tubeNodes[tubeNodes.Count - 1].mid) { if (tubeNodes.Count > 1) ConfirmTube(); return; }
        if (tubeFlip) tubeFlips.Add(tubeNodes.Count);
        tubeFlip = false;
        tubeNodes.Add(to);
        if (to.Joined && !ConfirmTube()) UnpointTube();
    }

    TubeNode AimTube(Vector2 world)
    {
        bool any = tubeNodes.Count == 0 || (tubeNodes.Count == 1 && !tubeNodes[0].Joined);
        bool back = tubeNodes.Count > 0 && tubeNodes[0].takes;
        var n = TubeNodeAt(world, any || back, any || !back);
        // level with the last point when it is nearly so
        if (tubeNodes.Count > 0 && !n.Joined && Snap)
        {
            var last = tubeNodes[tubeNodes.Count - 1].mid;
            var c = CubeAt(world);
            if (Mathf.Abs(c.x - last.x) <= 1 && Mathf.Abs(c.y - last.y) > 3) n.mid = new Vector2Int(last.x, c.y);
            else if (Mathf.Abs(c.y - last.y) <= 1 && Mathf.Abs(c.x - last.x) > 3) n.mid = new Vector2Int(c.x, last.y);
        }
        return n;
    }

    /// False: something is in the way, the points stay.
    bool ConfirmTube()
    {
        if (tubeNodes.Count < 2) { DropRoute(); return true; }
        var way = TubeWay(tubeNodes, false);
        string why = TubeBlocked(way);
        if (why != null) { Flash("Пневмотруба: " + why); return false; }
        var was = doing;
        if (was == null) doing = act = new Deed { free = Free, gen = Sites.Generation };
        PlaceTube(way, Material);
        doing = was;
        DropRoute();
        return true;
    }

    string TubeBlocked(List<Vector2Int> way)
    {
        Vector2Int a = way[0], b = way[way.Count - 1];
        if (MouthRect(a).Overlaps(MouthRect(b))) return "вход и выход слишком близко";
        for (int i = 1; !Free && i < way.Count; i++) if (Land.Foreign(Between(way[i - 1], way[i])) != null) return "дальше чужая земля, сначала купите её";
        if (MouthBlocked(a, MachineKind.TubeIn) is string x) return "вход: " + x;
        if (MouthBlocked(b, MachineKind.TubeOut) is string y) return "выход: " + y;
        return null;
    }

    /// Its mouths and the tube between them; each is a site of its own.
    public void PlaceTube(IList<Vector2Int> way, int mat)
    {
        foreach (var (mid, kind) in new[] { (way[0], MachineKind.TubeIn), (way[way.Count - 1], MachineKind.TubeOut) })
            if (Tubes.MouthAt(mid, kind)?.mat != mat) PlaceMachine(TubeSystem.OriginOf(mid), kind, 0, mat);
        OrderTube(way, mat);
    }

    public void OrderTube(IList<Vector2Int> points, int mat)
    {
        var way = new List<Vector2Int>(points);
        Vector2Int from = way[0], to = way[way.Count - 1];
        var o = BuildCatalog.OptionOf(BuildCatalog.Kind.Tube, mat);
        int price = TubeSystem.Price(way);
        var shape = new Tube();
        shape.Lay(way);
        var mid = shape.At(shape.Length * 0.5f);
        var site = new Site { name = "Пневмотруба", cubes = new RectInt(CubeAt(mid) - Vector2Int.one, new Vector2Int(3, 3)), cell = (x, y) => true, behind = true, spill = mid, ends = (from, to) };
        site.sketch = c => TubeSystem.Outline(way, new Color(c.r, c.g, c.b, 0.45f));
        site.order = OrderKind.Tube;
        site.write = w => { w.Write((byte)way.Count); foreach (var q in way) w.Write(q); w.WriteMat(mat); };
        Machine In() => Tubes.MouthAt(from, MachineKind.TubeIn);
        Machine Out() => Tubes.MouthAt(to, MachineKind.TubeOut);
        bool Coming(Vector2Int q, MachineKind k) => Tubes.MouthAt(q, k) != null || Sites.List.Exists(s => s.order == OrderKind.Machine && s.cubes.min == TubeSystem.OriginOf(q));
        site.ready = () => In() is Machine a && a.site == null && Out() is Machine b && b.site == null;
        site.alive = () => Coming(from, MachineKind.TubeIn) && Coming(to, MachineKind.TubeOut);
        bool free = Free;
        Tube made = null;
        site.finish = () =>
        {
            made = Tubes.Add(way, mat, price, !free);
            if (made == null) Sites.Return(site);
        };
        site.revert = () =>
        {
            if (made == null || !Tubes.List.Contains(made)) return;
            Tubes.Remove(made, false);
            GiveBack(mid, o.item, made.paid, true, free);
        };
        Order(site, o, price);
    }

    /// A tube that has been ordered ends in this cube.
    public bool TubeAwaited(Vector2Int mid) => Sites.List.Exists(s => s.order == OrderKind.Tube && s.behind && s.ends is (Vector2Int a, Vector2Int b) && (a == mid || b == mid));

    bool UnpointTube()
    {
        if (tubeNodes.Count == 0) return false;
        tubeNodes.RemoveAt(tubeNodes.Count - 1);
        tubeFlips.Remove(tubeNodes.Count);
        tubeFlip = false;
        return true;
    }

    // ------------------------------------------------------------ drawing
    void DrawTubeGhost()
    {
        var to = AimTube(hoverWorld);
        Color mc = sim.MatTable[Material].color, col = new Color(Mathf.Lerp(mc.r, 1f, 0.3f), Mathf.Lerp(mc.g, 1f, 0.3f), Mathf.Lerp(mc.b, 1f, 0.3f), 0.75f);
        void Mouth(Vector2Int mid, bool output, bool ok)
        {
            MachineSystem.DrawMouth(TubeSystem.OriginOf(mid), output, mc, 0.85f, false);
            if (!ok) Gfx.Fill(MachineSystem.GuiRect(MouthRect(mid)), new Color(1f, 0.3f, 0.25f, 0.5f));
        }
        if (tubeNodes.Count == 0)
        {
            string no = MouthBlocked(to.mid, to.takes ? MachineKind.TubeOut : MachineKind.TubeIn);
            Mouth(to.mid, to.takes, no == null);
            DrawCursorLabel(no != null ? $"<color=#ff7a6a>{no}</color>" : (to.what != null ? $"<color=#ffd070>{to.what}</color>   " : "") + (to.takes ? "ЛКМ — здесь будет выход" : "ЛКМ — здесь будет вход"));
            return;
        }
        var pts = new List<TubeNode>(tubeNodes);
        bool here = to.mid == tubeNodes[tubeNodes.Count - 1].mid;
        if (!here) pts.Add(to);
        if (pts.Count == 1) { Mouth(pts[0].mid, pts[0].takes, true); DrawCursorLabel("ведите курсор туда, куда везти"); return; }
        var way = TubeWay(pts, !here);
        string why = TubeBlocked(way);
        TubeSystem.Outline(way, why != null && to.Joined ? BadCol : col);
        TubeSystem.Arrows(way, Color.white);
        for (int i = 1; i < tubeNodes.Count; i++) RoutePoint(new RouteNode { cube = tubeNodes[i].mid }, Gold);
        Mouth(way[0], false, MouthBlocked(way[0], MachineKind.TubeIn) == null);
        Mouth(way[way.Count - 1], true, MouthBlocked(way[way.Count - 1], MachineKind.TubeOut) == null);
        int mouths = 0;
        foreach (var (q, k) in new[] { (way[0], MachineKind.TubeIn), (way[way.Count - 1], MachineKind.TubeOut) }) if (Tubes.MouthAt(q, k)?.mat != Material) mouths++;
        var shape = new Tube();
        shape.Lay(way);
        string cost = CostText(TubeSystem.Price(way) + mouths * TubeSystem.MouthPrice) + $"   длина {shape.Length:0}, скорость {TubeSystem.SpeedOf(Material) * 100f:0} %";
        DrawCursorLabel(here ? $"{cost}   ЛКМ или ПКМ — построить" : to.Joined ? why != null ? $"<color=#ff7a6a>{why}</color>" : $"{cost}   <color=#ffd070>{to.what}</color>, ЛКМ — построить"
            : $"{cost}   ЛКМ — точка" + (tubeNodes.Count > 1 ? ", ПКМ — построить до последней точки" : "") + (Corner(tubeNodes[tubeNodes.Count - 1], to) != null ? ", R — другой угол" : ""));
    }

    string TubeStatus() => $"<b>Пневмотруба</b> · {MaterialDB.Names[Material]}   <color=#aaa>"
        + (tubeNodes.Count == 0 ? "ЛКМ — где вход: у выхода механизма, в конце ленты или на свободном месте" : "ЛКМ — поворот или выход, R — другой угол, ПКМ — построить, Ctrl+Z — снять точку, Esc — сбросить") + "</color>";
}
