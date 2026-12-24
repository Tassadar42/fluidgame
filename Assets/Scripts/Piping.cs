using System.Collections.Generic;
using UnityEngine;

/// Laying pipes (drag: a straight piece, the way of the drag is the way it flows) and cutting pumps into them. The rules
/// of flow are in PipeSystem.
public partial class BuildUI
{
    public PipeSystem Pipes;
    Vector2Int? pipeFrom;

    bool PipingItem => Selected != null && (Selected.kind == BuildCatalog.Kind.Pipe || Selected.kind == BuildCatalog.Kind.Pump);
    /// The section or a thing of it is open: pipes shine through everything, their ends and ways show.
    public bool Piping => PipingItem || (OpenCategory >= 0 && OpenCategory != PrintsCategory && BuildCatalog.Categories[OpenCategory].items.Exists(i => i.kind == BuildCatalog.Kind.Pipe));

    static readonly Vector2Int[] Ways = { new Vector2Int(1, 0), new Vector2Int(1, 1), new Vector2Int(0, 1), new Vector2Int(-1, 1), new Vector2Int(-1, 0), new Vector2Int(-1, -1), new Vector2Int(0, -1), new Vector2Int(1, -1) };

    /// Where pipes can join something: ports of machines, ends of pipes, also those only ordered.
    IEnumerable<Vector2Int> Joints()
    {
        foreach (var m in Machines.List) foreach (var f in m.fluids) yield return f.at;
        foreach (var p in Pipes.Pipes) { yield return p.a; yield return p.b; }
        foreach (var s in Sites.List) if (s.order == OrderKind.Pipe && s.behind && s.ends is (Vector2Int a, Vector2Int b)) { yield return a; yield return b; }
    }

    Vector2Int PipeStart(Vector2 world)
    {
        if (Snap)
        {
            Vector2Int? best = null;
            float least = 2.6f;
            foreach (var j in Joints()) { float d = Vector2.Distance(world / FluidSim.Cube, j); if (d < least) { least = d; best = j; } }
            if (best != null) return best.Value;
            var on = PipePoint(world, 1.6f);
            if (on != null) return on.Value;
        }
        return Vector2Int.RoundToInt(world / FluidSim.Cube);
    }

    /// The nearest whole point of a pipe.
    Vector2Int? PipePoint(Vector2 world, float reach)
    {
        Vector2Int? best = null;
        foreach (var p in Pipes.Pipes)
        {
            var d = p.b - p.a;
            int n = Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y));
            int k = Mathf.Clamp(Mathf.RoundToInt(Vector2.Dot(world / FluidSim.Cube - p.a, d) / ((Vector2)d).sqrMagnitude * n), 0, n);
            var q = p.a + new Vector2Int(d.x / n * k, d.y / n * k);
            float r = Vector2.Distance(world / FluidSim.Cube, q);
            if (r < reach) { reach = r; best = q; }
        }
        return best;
    }

    Vector2Int PipeEnd(Vector2Int from, Vector2 world)
    {
        var d = world / FluidSim.Cube - from;
        var way = Ways[0];
        float most = -1f;
        foreach (var w in Ways) { float t = Vector2.Dot(d, ((Vector2)w).normalized); if (t > most) { most = t; way = w; } }
        int n = Mathf.RoundToInt(most / ((Vector2)way).magnitude);
        if (Snap)
        {
            // level with a joint near the cursor, so the next piece meets it
            int best = n;
            float least = 2.1f;
            foreach (var j in Joints())
            {
                if (Vector2.Distance(world / FluidSim.Cube, j) > 60f) continue;
                for (int axis = 0; axis < 2; axis++)
                {
                    if (way[axis] == 0) continue;
                    int k = (j[axis] - from[axis]) * way[axis];
                    var at = from + way * k;
                    bool onto = at == j;
                    float off = Mathf.Abs(k - n) + (onto ? 0f : 1f);
                    if (k > 0 && off < least) { least = off; best = k; }
                }
            }
            n = best;
        }
        return from + way * Mathf.Max(0, n);
    }

    void PlacePiping(Vector2 world, bool down, bool held)
    {
        if (Selected.kind == BuildCatalog.Kind.Pump)
        {
            if (!down) return;
            var at = PipePoint(world, 4f);
            if (at == null) Flash("Насос врезается в готовую трубу: наведите курсор на неё");
            else PlacePump(at.Value);
            return;
        }
        if (down) { pipeFrom = PipeStart(world); stroke = true; }
        if (!stroke || pipeFrom == null) return;
        if (held || down) return;
        stroke = false;
        var a = pipeFrom.Value;
        var b = PipeEnd(a, world);
        pipeFrom = null;
        if (a == b) { Flash("Зажмите ЛКМ и ведите: труба ляжет туда, куда ведёте, и туда же потечёт"); return; }
        PlacePipe(a, b, Material);
    }

    FluidPort PortAt(Vector2Int at)
    {
        foreach (var m in Machines.List) foreach (var f in m.fluids) if (f.at == at) return f;
        return null;
    }

    string PipeBlocked(Vector2Int a, Vector2Int b)
    {
        if (Mathf.Min(a.x, b.x) < 2 || Mathf.Min(a.y, b.y) < 2 || Mathf.Max(a.x, b.x) > FluidSim.CubesW - 2 || Mathf.Max(a.y, b.y) > FluidSim.CubesH - 2) return "край мира";
        var d = b - a;
        int n = Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y));
        var step = new Vector2Int(d.x / n, d.y / n);
        foreach (var p in Pipes.Pipes)
            for (int k = 0; k < n; k++) if (p.On(a + step * k) && p.On(a + step * (k + 1))) return "здесь уже лежит труба";
        if (paid == null)
            foreach (var s in Sites.List)
                if (s.order == OrderKind.Pipe && s.behind && s.ends is (Vector2Int x, Vector2Int y))
                {
                    var q = new PipeSystem.Pipe { a = x, b = y };
                    for (int k = 0; k < n; k++) if (q.On(a + step * k) && q.On(a + step * (k + 1))) return "здесь уже идёт стройка";
                }
        return null;
    }

    public bool PlacePipe(Vector2Int a, Vector2Int b, int mat)
    {
        // out of a machine's outlet and into its inlet, whichever way it was drawn
        if (PortAt(a) is FluidPort pa && !pa.output || PortAt(b) is FluidPort pb && pb.output) (a, b) = (b, a);
        string why = PipeBlocked(a, b);
        if (why != null) { Flash("Труба: " + why); return false; }
        var o = BuildCatalog.OptionOf(BuildCatalog.Kind.Pipe, mat);
        int price = PipeSystem.Price(a, b);
        var mid = (Vector2)(a + b) * 0.5f * FluidSim.Cube;
        var site = new Site { name = "Труба", cubes = new RectInt(BlockAt(mid, 2, 2), new Vector2Int(2, 2)), cell = (x, y) => true, behind = true, spill = mid, ends = (a, b) };
        site.sketch = c => Gfx.WorldLine((Vector2)a * FluidSim.Cube, (Vector2)b * FluidSim.Cube, PipeSystem.Width, new Color(c.r, c.g, c.b, 0.45f));
        site.order = OrderKind.Pipe;
        site.write = w => { w.Write(a); w.Write(b); w.WriteMat(mat); };
        bool free = Free;
        site.finish = () => Pipes.Add(a, b, mat);
        site.revert = () =>
        {
            var line = new PipeSystem.Pipe { a = a, b = b };
            int back = 0;
            foreach (var p in Pipes.Pipes.FindAll(p => line.On(p.a) && line.On(p.b))) { back += p.paid; Pipes.Remove(p, false); }
            GiveBack(mid, o.item, back, true, free);
        };
        Order(site, o, price);
        return true;
    }

    public bool PlacePump(Vector2Int at)
    {
        if (Pipes.Pumps.Exists(u => (u.at - at).sqrMagnitude < 4)) { Flash("Здесь уже стоит насос"); return false; }
        if (paid == null && Sites.List.Exists(s => s.order == OrderKind.Pump && s.behind && (s.Center - (Vector2)at * FluidSim.Cube).sqrMagnitude < 9f)) { Flash("Здесь уже идёт стройка"); return false; }
        var o = BuildCatalog.OptionOf(BuildCatalog.Kind.Pump, Mat.Metal);
        var site = new Site { name = "Насос", cubes = new RectInt(at.x - 1, at.y - 1, 2, 2), cell = (x, y) => true, behind = true, spill = (Vector2)at * FluidSim.Cube, clamp = PipeSystem.Clamp(at) };
        site.order = OrderKind.Pump;
        site.write = w => w.Write(at);
        site.ready = () => Pipes.PipeOver(at) != null;
        site.alive = () => Pipes.PipeOver(at) != null || Sites.List.Exists(s => s.order == OrderKind.Pipe && s.behind && s.ends is (Vector2Int a, Vector2Int b) && new PipeSystem.Pipe { a = a, b = b }.On(at));
        bool free = Free;
        PipeSystem.Pump made = null;
        site.finish = () => { made = Pipes.AddPump(at); if (made == null) Sites.Return(site); };
        site.revert = () =>
        {
            if (made == null || !Pipes.Pumps.Contains(made)) return;
            Pipes.RemovePump(made, false);
            GiveBack(site.Center, o, true, free);
        };
        Order(site, o, o.count);
        return true;
    }

    string PipingStatus() => Selected.kind == BuildCatalog.Kind.Pump
        ? "<b>Насос</b>   <color=#aaa>ЛКМ по трубе, линия — докуда поднимет, Esc — отмена</color>"
        : $"<b>Труба</b> · {MaterialDB.Names[Material]}   <color=#aaa>зажать ЛКМ и вести туда, куда должно течь; прямо, вверх, вниз или под 45°; Esc — отмена</color>";

    void DrawPipingGhost()
    {
        const float C = FluidSim.Cube;
        if (Selected.kind == BuildCatalog.Kind.Pump)
        {
            var on = PipePoint(hoverWorld, 4f);
            var at = on ?? Vector2Int.RoundToInt(hoverWorld / C);
            var pipe = on != null ? Pipes.PipeOver(at) : null;
            PipeSystem.DrawPump(at, pipe, 0f, pipe != null ? 0.75f : 0.35f);
            if (pipe == null) { DrawCursorLabel("<color=#ff7a6a>нужна труба</color>"); return; }
            float reach = Pipes.HeadAt(pipe) + PipeSystem.Lift;
            float y = Gfx.ToGui(new Vector2(0f, reach * C)).y, x = Gfx.ToGui((Vector2)at * C).x;
            for (int k = -14; k < 14; k++) Fill(new Rect(x + k * 14f, y - 1f, 8f, 2f), new Color(0.5f, 0.85f, 1f, 0.9f));
            GUI.Label(new Rect(x + 16f, y - 22f, 260, 20), "досюда поднимет", label);
            DrawCursorLabel(CostText(Option.count) + $"   +{PipeSystem.Lift} куб. вверх, {PipeSystem.PumpWatts:0} Вт");
            return;
        }
        var a = pipeFrom != null && stroke ? pipeFrom.Value : PipeStart(hoverWorld);
        if (!stroke || pipeFrom == null)
        {
            PipeSystem.DrawEnd(a, false, 0.8f);
            DrawCursorLabel(Pipes.PipeOver(a) != null || PortAt(a) != null ? "отсюда" : "<color=#aaa>начало: заберёт жидкость вокруг</color>");
            return;
        }
        var b = PipeEnd(a, hoverWorld);
        if (a == b) { PipeSystem.DrawEnd(a, false, 0.8f); return; }
        string no = PipeBlocked(a, b);
        Color mc = sim.MatTable[Material].color;
        Gfx.WorldLine((Vector2)a * C, (Vector2)b * C, PipeSystem.Width, no != null ? BadCol : new Color(Mathf.Lerp(mc.r, 1f, 0.3f), Mathf.Lerp(mc.g, 1f, 0.3f), Mathf.Lerp(mc.b, 1f, 0.3f), 0.8f));
        bool swap = PortAt(a) is FluidPort pa && !pa.output || PortAt(b) is FluidPort pb && pb.output;
        var dir = ((Vector2)(swap ? a - b : b - a)).normalized;
        Gfx.FlowArrow(Gfx.ToGui((Vector2)(a + b) * 0.5f * C), new Vector2(dir.x, -dir.y), Mathf.Clamp(Gfx.Ppc * 6f, 14f, 30f), Color.white);
        PipeSystem.DrawEnd(a, swap, 0.9f);
        PipeSystem.DrawEnd(b, !swap, 0.9f);
        int up = (swap ? a.y : b.y) - Mathf.FloorToInt(Pipes.HeadAt(swap ? b : a));
        DrawCursorLabel(no != null ? $"<color=#ff7a6a>{no}</color>" : $"{((Vector2)(b - a)).magnitude:0} куб.: {CostText(PipeSystem.Price(a, b))}"
            + (up > 0 ? $"   <color=#ffc060>вверх на {up}: насосов {Mathf.CeilToInt(up / (float)PipeSystem.Lift)}</color>" : "   <color=#9fe08a>потечёт сама</color>"));
    }
}
