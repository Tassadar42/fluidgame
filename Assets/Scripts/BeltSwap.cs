using System.Collections.Generic;
using UnityEngine;

/// Belts of another material in place of those that stand: with a belt in hand, one of another material under the cursor lights up
/// from its beginning to its end, over switchbacks too, up to a machine or to where it pours onto another belt. A click takes it, the
/// right button or a second click replaces it all; a click further along it leaves only the piece between the two clicks.
public partial class BuildUI
{
    readonly List<Vector2Int> chain = new List<Vector2Int>();       // cubes the load rides on, from the first to the last
    CubeView chainView;
    Vector2Int swapAt;              // the cube of the belt under the cursor
    bool swapping;                  // it has been clicked
    int swapFirst, swapLast = -1;   // the two clicks, of `chain`; swapLast -1: only the first, all of it is meant
    int swapReach = 40, swapFrame, swapSeen = -9;       // swapSeen: the last frame with a belt to replace under the cursor
    bool swapReading, swapClick;

    public bool Swapping => swapping;
    /// Autotest: cubes the load rides on that would be replaced now.
    public int SwapCount { get { var (a, b) = SwapPart(-1); return chain.Count == 0 ? 0 : b - a + 1; } }

    bool BeltCube(CubeView v, Vector2Int q) { uint f = v.FlagsAt(q); return (f & BuildCatalog.FlagUnder) == 0 && SameLine(BeltThing, v.MatAt(q), f); }
    static int FlowAt(CubeView v, Vector2Int q) => (v.FlagsAt(q) & BuildCatalog.FlagLeft) != 0 ? -1 : 1;

    Vector2Int? BeltAfter(CubeView v, Vector2Int q)
    {
        int dx = FlowAt(v, q), rise = RiseOf(v.FlagsAt(q)) * dx;
        for (int k = 0; k < 4; k++)
        {
            var n = q + new Vector2Int(dx, k == 0 ? rise : k == 1 ? 0 : k == 2 ? 1 : -1);
            if (BeltCube(v, n) && FlowAt(v, n) == dx) return n;
        }
        return null;
    }

    Vector2Int? BeltBefore(CubeView v, Vector2Int q)
    {
        int dx = FlowAt(v, q);
        for (int k = 0; k < 3; k++)
        {
            var n = q + new Vector2Int(-dx, k == 0 ? 0 : k == 1 ? 1 : -1);
            if (BeltCube(v, n) && FlowAt(v, n) == dx && BeltAfter(v, n) == q) return n;
        }
        return null;
    }

    /// The belt that takes the load over at the end of another one: its first cube. Null: a machine, the ground, or the middle of
    /// a belt that comes from elsewhere.
    Vector2Int? BeltTurn(CubeView v, Vector2Int end)
    {
        const int Drop = 5, Behind = 3;
        int x = end.x + FlowAt(v, end);
        for (int y = end.y + 2; y >= end.y - Drop; y--)
        {
            var n = new Vector2Int(x, y);
            if (Taken(n) && y <= end.y + 1) return null;
            if (BeltCube(v, n))
            {
                for (int k = 0; k <= Behind; k++) { if (BeltBefore(v, n) is Vector2Int b) n = b; else return n; }
                return null;
            }
            if (y <= end.y + 1 && !Buildable(v.MatAt(n)) && !SameLine(BeltThing, v.MatAt(n), v.FlagsAt(n))) return null;
        }
        return null;
    }

    /// The end of the only belt that turns into the one beginning here.
    Vector2Int? BeltFeeding(CubeView v, Vector2Int start)
    {
        Vector2Int? found = null;
        for (int y = start.y - 3; y <= start.y + 7; y++)
            for (int x = start.x - 5; x <= start.x + 5; x++)
            {
                var e = new Vector2Int(x, y);
                if (!BeltCube(v, e) || BeltAfter(v, e) != null || BeltTurn(v, e) != start) continue;
                if (found != null) return null;
                found = e;
            }
        return found;
    }

    void TraceBelt(CubeView v, Vector2Int q)
    {
        const int Most = 4000;
        chain.Clear();
        if (!BeltCube(v, q)) return;
        var seen = new HashSet<Vector2Int> { q };
        var first = q;
        while (seen.Count < Most && (BeltBefore(v, first) ?? BeltFeeding(v, first)) is Vector2Int b && seen.Add(b)) first = b;
        seen.Clear();
        for (Vector2Int? n = first; n is Vector2Int c && chain.Count < Most && seen.Add(c); n = BeltAfter(v, c) ?? BeltTurn(v, c)) chain.Add(c);
    }

    /// Reads as much of the world as the belt is high.
    void ReadBelt()
    {
        if (swapReading) return;
        swapReading = true;
        int gen = Sites.Generation;
        var at = swapAt;
        chainView ??= new CubeView(sim);
        chainView.Read(at.y - swapReach, at.y + swapReach, ok =>
        {
            swapReading = false;
            if (!ok || gen != Sites.Generation || !BeltItem || swapping) return;
            TraceBelt(chainView, at);
            swapFrame = Time.frameCount;
            bool edge = false;
            foreach (var c in chain) edge |= Mathf.Abs(c.y - at.y) > swapReach - 8;
            if (edge && swapReach < 640) { swapReach *= 2; ReadBelt(); return; }
            swapReach = 40;
        });
    }

    /// A belt of another material right under the cursor.
    Vector2Int? OtherBelt(Vector2Int c)
    {
        for (int k = 0; k <= (Snap ? 1 : 0); k++)
            for (int s = -1; s <= 1; s += 2)
            {
                var q = c + new Vector2Int(0, s * k);
                if (BeltCube(view, q) && view.MatAt(q) != Material && !Sites.Covers(q)) return q;
            }
        return null;
    }

    int NearestOf(Vector2 world, float reach)
    {
        int best = -1;
        for (int i = 0; i < chain.Count; i++)
        {
            float d = Vector2.Distance(world / FluidSim.Cube, chain[i] + new Vector2(0.5f, 0.5f));
            if (d < reach) { reach = d; best = i; }
        }
        return best;
    }

    /// Every frame with a belt in hand and no point set; false: there is nothing to replace here.
    bool PlanSwap(Vector2 world, bool down)
    {
        if (swapping) { if (down) ClickSwap(world); return true; }
        var c = CubeAt(world);
        if (!view.Covers(c.y - 2, c.y + 2) || !(OtherBelt(c) is Vector2Int q)) { chain.Clear(); swapClick = false; return false; }
        swapAt = q;
        swapClick |= down;
        if (!chain.Contains(q) || Time.frameCount - swapFrame > 90) ReadBelt();
        if (!swapClick || !chain.Contains(q)) return true;
        swapClick = false;
        swapping = true;
        swapFirst = chain.IndexOf(q);
        swapLast = -1;
        return true;
    }

    void ClickSwap(Vector2 world)
    {
        int k = NearestOf(world, 5f);
        if (k < 0) { Flash("Кликните по этой же ленте: останется участок между кликами. ПКМ — заменить, Esc — отмена"); return; }
        if (Mathf.Abs(k - (swapLast < 0 ? swapFirst : swapLast)) <= 1) { ConfirmSwap(); return; }
        // the click moves the end of the piece that is nearer to it
        if (swapLast >= 0 && Mathf.Abs(k - swapFirst) < Mathf.Abs(k - swapLast)) swapFirst = swapLast;
        swapLast = k;
    }

    /// The part that is meant; `to`: were the next click there.
    (int from, int to) SwapPart(int to)
    {
        int a = swapFirst, b = to >= 0 ? to : swapLast;
        if (!swapping || b < 0) return (0, chain.Count - 1);
        if (to >= 0 && swapLast >= 0 && Mathf.Abs(to - swapFirst) < Mathf.Abs(to - swapLast)) a = swapLast;
        return (Mathf.Min(a, b), Mathf.Max(a, b));
    }

    /// Cubes from..to of the belt with those under its slopes, in pieces a site can hold.
    List<Step> SwapSteps(List<Vector2Int> of, int from, int to, CubeView v, int mat)
    {
        var steps = new List<Step>();
        int group = 0, inGroup = 0;
        for (int i = from; i <= to; i++)
        {
            if (inGroup == N || (i > from && Mathf.Abs(of[i].y - of[i - 1].y) > 1) || (i > from + 1 && of[i].x - of[i - 1].x != of[i - 1].x - of[i - 2].x)) { group++; inGroup = 0; }
            inGroup++;
            for (int k = 0; k <= 1; k++)
            {
                var q = of[i] + new Vector2Int(0, -k);
                uint f = v.FlagsAt(q);
                if (k == 1 && (f & BuildCatalog.FlagUnder) == 0 || !SameLine(BeltThing, v.MatAt(q), f)) continue;
                var act = Sites.Covers(q) || !Ours(q) ? Act.Blocked : v.MatAt(q) == mat ? Act.None : Act.Swap;
                steps.Add(new Step { q = q, index = group, act = act, flags = BuildCatalog.FlagBuilt | (int)(f & LookFlags) });
            }
        }
        return steps;
    }

    void ConfirmSwap()
    {
        var (from, to) = SwapPart(-1);
        if (chain.Count == 0) { DropRoute(); return; }
        var part = chain.GetRange(from, to - from + 1);
        int low = int.MaxValue, high = 0, mat = Material, gen = Sites.Generation;
        foreach (var c in part) { low = Mathf.Min(low, c.y); high = Mathf.Max(high, c.y); }
        var was = doing;
        if (was == null) doing = act = new Deed { free = Free, gen = Sites.Generation };
        bool free = Free;
        var deed = Reads(doing);
        doing = was;
        var v = new CubeView(sim);
        v.Read(low - 2, high + 2, ok =>
        {
            if (!HasRead(deed) || !ok || gen != Sites.Generation) return;
            var steps = SwapSteps(part, 0, part.Count - 1, v, mat);
            if (steps.Exists(s => s.act == Act.Blocked)) Flash("Часть ленты не заменить: там чужая земля или уже идёт стройка");
            for (int g = 0; steps.Count > 0 && g <= steps[steps.Count - 1].index; g++)
                OrderPiece(steps.FindAll(s => s.index == g && s.act == Act.Swap), BeltThing, mat, v, free, deed);
        });
        DropRoute();
    }

    /// Takes the place of the preview of a new belt; false: there is nothing to replace.
    bool DrawSwap(Color fill)
    {
        if (!swapping && (nodes.Count > 0 || !view.Covers(CubeAt(hoverWorld).y - 2, CubeAt(hoverWorld).y + 2) || OtherBelt(CubeAt(hoverWorld)) == null)) return false;
        swapSeen = Time.frameCount;
        if (chain.Count == 0) { DrawCursorLabel("ищу, где лента начинается…"); return true; }
        int k = swapping ? NearestOf(hoverWorld, 5f) : -1;
        bool same = k >= 0 && Mathf.Abs(k - (swapLast < 0 ? swapFirst : swapLast)) <= 1;
        var (a, b) = SwapPart(same ? -1 : k);
        int count = 0, setOff = 0, old = 0;
        foreach (var s in SwapSteps(chain, a, b, chainView, Material))
        {
            if (s.act == Act.None) continue;
            if (s.act == Act.Swap)
            {
                count++;
                old = (int)chainView.MatAt(s.q);
                if (BuildCatalog.PaidWith(old, chainView.FlagsAt(s.q)) == Option.item) setOff++;
            }
            Glow(s.q, s.act == Act.Blocked ? new Color(1f, 0.3f, 0.25f, 0.5f) : SwapCol(fill), 1f);
        }
        for (int i = 0; i < chain.Count; i++) if (i < a || i > b) Glow(chain[i], new Color(1f, 0.8f, 0.3f, 0.25f), 0f);       // the rest of the belt
        float pulse = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 5f);
        RoutePoint(new RouteNode { cube = chain[a] }, new Color(1f, 0.8f, 0.35f, pulse));
        RoutePoint(new RouteNode { cube = chain[b] }, new Color(1f, 0.8f, 0.35f, pulse));
        int cost = Machines.CubesCost(Option.item, count - setOff);
        string what = old == 0 ? "здесь уже такая" : $"{MaterialDB.Names[old]} → {MaterialDB.Names[Material]}, {DoserSystem.Full(sim.MatTable, old):0.#} → {DoserSystem.Full(sim.MatTable, Material):0.#} в секунду, длина {b - a + 1}   {CostText(cost)}";
        DrawCursorLabel(what + (!swapping ? "   ЛКМ — выбрать всю ленту" : same ? "   ЛКМ или ПКМ — заменить" : k >= 0 ? "   ЛКМ — только этот участок" : "   ПКМ — заменить"));
        return true;
    }

    void Glow(Vector2Int q, Color c, float grow)
    {
        var r = Gfx.CubeRect(q.x, q.y);
        if (r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height) return;
        Gfx.Fill(new Rect(r.x - grow, r.y - grow, r.width + 2f * grow, r.height + 2f * grow), c);
    }

    bool SwapOffered => !swapping && Time.frameCount - swapSeen < 3;
    string SwapStatus() => $"<b>Замена ленты</b> · {MaterialDB.Names[Material]}   <color=#aaa>" + (swapping ? "ПКМ — заменить, ЛКМ по ленте — только участок между кликами, Ctrl+Z — снова вся, Esc — отмена" : "ЛКМ — выбрать всю, от начала до конца") + "</color>";
}
