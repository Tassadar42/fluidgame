using System.Collections.Generic;
using UnityEngine;

/// Laying pipes by points, as belts are (BeltRoute): every click ends a straight piece and begins the next one, a joint, a port
/// or a pipe that is there ends the whole, and so does the right button. And cutting pumps and taps into them. The rules of flow are in PipeSystem.
public partial class BuildUI
{
    public PipeSystem Pipes;
    readonly List<Vector2Int> pipeNodes = new List<Vector2Int>();
    bool pumpBack;                      // R: the pump on the cursor pushes the other way

    bool PipingItem => Selected != null && (Selected.kind == BuildCatalog.Kind.Pipe || Selected.kind == BuildCatalog.Kind.Pump || Selected.kind == BuildCatalog.Kind.Tap);
    /// The section or a thing of it is open: pipes shine through everything, their ends and ways show.
    public bool Piping => PipingItem || (OpenCategory >= 0 && OpenCategory != PrintsCategory && BuildCatalog.Categories[OpenCategory].items.Exists(i => i.kind == BuildCatalog.Kind.Pipe));

    static readonly Vector2Int[] Ways = { new Vector2Int(1, 0), new Vector2Int(1, 1), new Vector2Int(0, 1), new Vector2Int(-1, 1), new Vector2Int(-1, 0), new Vector2Int(-1, -1), new Vector2Int(0, -1), new Vector2Int(1, -1) };

    /// Where pipes can join something: ports of machines, ends of pipes, also those only ordered.
    IEnumerable<Vector2Int> Joints()
    {
        foreach (var m in Machines.List) foreach (var f in m.fluids) yield return f.at;
        foreach (var p in Pipes.Pipes) { yield return p.a; yield return p.b; }
        foreach (var s in Sites.List) if (s.order == OrderKind.Pipe && s.behind && s.ends is (Vector2Int a, Vector2Int b)) { yield return a; yield return b; }
        foreach (var s in Sites.List) if (s.Wet) { yield return s.cubes.min + new Vector2Int(0, N / 2); yield return s.cubes.min + new Vector2Int(s.cubes.width, N / 2); }       // drinks at any point of it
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
            // or on a pipe it would nearly reach
            for (int k = 1; best == n && k <= 2; k++)
                for (int s = 1; best == n && s >= -1; s -= 2) if (n + s * k > 0 && PipeOrOrder(from + way * (n + s * k)) && !PipeOrOrder(from + way * n)) best = n + s * k;
            n = best;
        }
        return from + way * Mathf.Max(0, n);
    }

    void PlacePiping(Vector2 world, bool down)
    {
        if (Selected.kind == BuildCatalog.Kind.Pump)
        {
            if (!down) return;
            var at = PipePoint(world, 4f);
            if (at == null) Flash("Насос врезается в готовую трубу: наведите курсор на неё");
            else PlacePump(at.Value, PushesBack(Pipes.PipeOver(at.Value)));
            return;
        }
        if (Selected.kind == BuildCatalog.Kind.Tap)
        {
            if (!down) return;
            var at = PipePoint(world, 4f);
            if (at == null) Flash("Вентиль врезается в готовую трубу: наведите курсор на неё");
            else PlaceTap(at.Value);
            return;
        }
        PlanPipe(world, down);
    }

    void PlanPipe(Vector2 world, bool down)
    {
        if (!down) return;
        if (pipeNodes.Count == 0) { pipeNodes.Add(PipeStart(world)); return; }
        var last = pipeNodes[pipeNodes.Count - 1];
        var to = PipeEnd(last, world);
        if (to == last) { if (pipeNodes.Count > 1) ConfirmPipe(); return; }
        string why = PipeBlocked(last, to) ?? PipeCrossed(last, to);
        if (why != null) { Flash("Труба: " + why); return; }
        pipeNodes.Add(to);
        if (Joins(to)) ConfirmPipe();
    }

    /// Something that a pipe can be joined to is at this point.
    bool Joins(Vector2Int at)
    {
        if (PipeOrOrder(at)) return true;
        foreach (var j in Joints()) if (j == at) return true;
        return Sites.List.Exists(s => s.Drinks(at));
    }

    /// Why a piece cannot follow those that are planned already.
    string PipeCrossed(Vector2Int a, Vector2Int b)
    {
        if (!Free && Land.Foreign(Between(a, b)) != null) return "дальше чужая земля, сначала купите её";
        var step = StepOf(a, b);
        for (int i = 1; i < pipeNodes.Count; i++)
        {
            var q = new PipeSystem.Pipe { a = pipeNodes[i - 1], b = pipeNodes[i] };
            for (var at = a; at != b; at += step) if (q.On(at) && q.On(at + step)) return "здесь она уже пройдёт";
        }
        return null;
    }

    static Vector2Int StepOf(Vector2Int a, Vector2Int b)
    {
        var d = b - a;
        int n = Mathf.Max(1, Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y)));
        return new Vector2Int(d.x / n, d.y / n);
    }

    void ConfirmPipe()
    {
        var was = doing;
        if (was == null) doing = act = new Deed { free = Free, gen = Sites.Generation };
        for (int i = 1, from = 0; i < pipeNodes.Count; i++)
        {
            if (i + 1 < pipeNodes.Count && StepOf(pipeNodes[i - 1], pipeNodes[i]) == StepOf(pipeNodes[i], pipeNodes[i + 1])) continue;        // straight on: one piece
            PlacePipe(pipeNodes[from], pipeNodes[i], Material);
            from = i;
        }
        doing = was;
        pipeNodes.Clear();
    }

    /// Upwards, else the way the pipe was drawn; R turns it round.
    bool PushesBack(PipeSystem.Pipe p) => p != null && (p.b.y < p.a.y) != pumpBack;

    FluidPort PortAt(Vector2Int at)
    {
        foreach (var m in Machines.List) foreach (var f in m.fluids) if (f.at == at) return f;
        return Sites.List.Find(s => s.Drinks(at))?.Tap;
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
        if (OnForeign(Between(a, b))) return false;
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

    public bool PlacePump(Vector2Int at, bool back = false)
    {
        if (Pipes.Pumps.Exists(u => (u.at - at).sqrMagnitude < 4)) { Flash("Здесь уже стоит насос"); return false; }
        if (paid == null && Sites.List.Exists(s => s.order == OrderKind.Pump && s.behind && (s.Center - (Vector2)at * FluidSim.Cube).sqrMagnitude < 9f)) { Flash("Здесь уже идёт стройка"); return false; }
        var o = BuildCatalog.OptionOf(BuildCatalog.Kind.Pump, Mat.Metal);
        var site = new Site { name = "Насос", cubes = new RectInt(at.x - 1, at.y - 1, 2, 2), cell = (x, y) => true, behind = true, spill = (Vector2)at * FluidSim.Cube, clamp = PipeSystem.Clamp(at) };
        site.order = OrderKind.Pump;
        site.write = w => { w.Write(at); w.Write(back); };
        site.ready = () => Pipes.PipeOver(at) != null;
        site.alive = () => PipeOrOrder(at);
        bool free = Free;
        PipeSystem.Pump made = null;
        site.finish = () => { made = Pipes.AddPump(at, back); if (made == null) Sites.Return(site); };
        site.revert = () =>
        {
            if (made == null || !Pipes.Pumps.Contains(made)) return;
            Pipes.RemovePump(made, false);
            GiveBack(site.Center, o, true, free);
        };
        Order(site, o, o.count);
        return true;
    }

    bool PipeOrOrder(Vector2Int at) => Pipes.PipeOver(at) != null || Sites.List.Exists(s => s.order == OrderKind.Pipe && s.behind && s.ends is (Vector2Int a, Vector2Int b) && new PipeSystem.Pipe { a = a, b = b }.On(at));

    public bool PlaceTap(Vector2Int at, ulong mask = ulong.MaxValue, bool hand = false)
    {
        if (Pipes.Taps.Exists(t => t.at == at)) { Flash("Здесь уже стоит вентиль"); return false; }
        if (Pipes.Pumps.Exists(u => (u.at - at).sqrMagnitude < 4)) { Flash("Вентиль: здесь стоит насос"); return false; }
        if (paid == null && Sites.List.Exists(s => s.order == OrderKind.Tap && s.behind && (s.Center - (Vector2)at * FluidSim.Cube).sqrMagnitude < 1f)) { Flash("Здесь уже идёт стройка"); return false; }
        var o = BuildCatalog.OptionOf(BuildCatalog.Kind.Tap, Mat.Copper);
        mask &= PipeSystem.AllFluids;
        var site = new Site { name = "Вентиль", cubes = new RectInt(at.x - 1, at.y - 1, 2, 2), cell = (x, y) => true, behind = true, spill = (Vector2)at * FluidSim.Cube };
        site.order = OrderKind.Tap;
        site.write = w => { w.Write(at); w.WriteMask(mask, PipeSystem.AllFluids); w.Write(hand); };
        site.ready = () => Pipes.PipeOver(at) != null;
        site.alive = () => PipeOrOrder(at);
        bool free = Free;
        PipeSystem.Tap made = null;
        site.finish = () =>
        {
            made = Pipes.AddTap(at);
            if (made == null) { Sites.Return(site); return; }
            made.mask = mask;
            made.hand = hand;
        };
        site.revert = () =>
        {
            if (made == null || !Pipes.Taps.Contains(made)) return;
            Pipes.RemoveTap(made, false);
            GiveBack(site.Center, o, true, free);
        };
        Order(site, o, o.count);
        return true;
    }

    string PipingStatus() => Selected.kind == BuildCatalog.Kind.Pump
        ? "<b>Насос</b>   <color=#aaa>ЛКМ по трубе, R — в другую сторону, пунктир — докуда поднимет, Esc — отмена</color>"
        : Selected.kind == BuildCatalog.Kind.Tap
        ? "<b>Вентиль</b>   <color=#aaa>ЛКМ по трубе; открыть, закрыть и что пропускать — клик по готовому; Esc — отмена</color>"
        : $"<b>Труба</b> · {MaterialDB.Names[Material]}   <color=#aaa>" + (pipeNodes.Count == 0
            ? "ЛКМ — откуда вести; пунктир — докуда поднимется сама; Esc — отмена" : pipeNodes.Count == 1 ? "ЛКМ — следующая точка: прямо или под 45°, у стыка труба закончится сама; Esc — сбросить"
            : "ЛКМ — следующая точка, ПКМ — построить, Ctrl+Z — снять точку, Esc — сбросить") + "</color>";

    /// A dashed line at a height of the world.
    static void LevelLine(float cubes, float atX, string text, GUIStyle style)
    {
        float y = Gfx.ToGui(new Vector2(0f, cubes * FluidSim.Cube)).y, x = Gfx.ToGui(new Vector2(atX * FluidSim.Cube, 0f)).x;
        for (int k = -14; k < 14; k++) Fill(new Rect(x + k * 14f, y - 1f, 8f, 2f), new Color(0.5f, 0.85f, 1f, 0.9f));
        GUI.Label(new Rect(x + 16f, y - 22f, 320, 20), text, style);
    }

    /// How high liquid would rise in a pipe that begins here.
    float HeadFrom(Vector2Int at, out bool known)
    {
        if (Pipes.PipeOver(at) != null || PortAt(at) != null) return HeadIn(at, out known);
        known = Pipes.Surface(at, out float level);
        return known ? level : at.y;
    }

    /// The same at a point of what is built already. A pipe that is still empty counts by what it begins in.
    float HeadIn(Vector2Int at, out bool known)
    {
        float head = at.y;
        known = Pipes.PipeOver(at) != null && Pipes.Promise(at, out head);
        if (known) return head;
        var port = Pipes.PipeOver(at) == null ? PortAt(at) : null;
        known = port != null && port.output;
        return known ? Pipes.HeadAt(at) : at.y;
    }

    void DrawPipingGhost()
    {
        const float C = FluidSim.Cube;
        if (Selected.kind == BuildCatalog.Kind.Pump)
        {
            var on = PipePoint(hoverWorld, 4f);
            var at = on ?? Vector2Int.RoundToInt(hoverWorld / C);
            var pipe = on != null ? Pipes.PipeOver(at) : null;
            bool back = PushesBack(pipe);
            PipeSystem.DrawPump(at, pipe, 0f, pipe != null ? 0.75f : 0.35f, back);
            if (pipe == null) { DrawCursorLabel("<color=#ff7a6a>нужна труба</color>"); return; }
            LevelLine(Pipes.HeadAt(back ? pipe.b : pipe.a) + PipeSystem.Lift, at.x, "досюда поднимет", label);
            DrawCursorLabel(CostText(Option.count) + $"   +{PipeSystem.Lift} куб. вверх, до {PipeSystem.PumpWatts:0} Вт   <color=#aaa>R — в другую сторону</color>");
            return;
        }
        if (Selected.kind == BuildCatalog.Kind.Tap)
        {
            var on = PipePoint(hoverWorld, 4f);
            PipeSystem.DrawTap(on ?? Vector2Int.RoundToInt(hoverWorld / C), false, false, on != null ? 0.8f : 0.35f);
            DrawCursorLabel(on != null ? CostText(Option.count) : "<color=#ff7a6a>нужна труба</color>");
            return;
        }
        if (pipeNodes.Count == 0)
        {
            var at = PipeStart(hoverWorld);
            PipeSystem.DrawEnd(at, false, 0.8f);
            float from = HeadFrom(at, out bool wet);
            if (wet) LevelLine(from, at.x, "досюда поднимется сама", label);
            DrawCursorLabel((Pipes.PipeOver(at) != null || PortAt(at) != null ? "отсюда" : wet ? "отсюда: конец в жидкости" : "<color=#aaa>начало трубы: здесь сухо</color>") + "   ЛКМ — начать");
            return;
        }
        Color mc = sim.MatTable[Material].color, col = new Color(Mathf.Lerp(mc.r, 1f, 0.3f), Mathf.Lerp(mc.g, 1f, 0.3f), Mathf.Lerp(mc.b, 1f, 0.3f), 0.8f);
        Vector2Int a = pipeNodes[0], last = pipeNodes[pipeNodes.Count - 1], b = PipeEnd(last, hoverWorld);
        bool here = b == last;
        string no = here ? null : PipeBlocked(last, b) ?? PipeCrossed(last, b);
        float length = ((Vector2)(b - last)).magnitude;
        int price = here ? 0 : PipeSystem.Price(last, b);
        for (int i = 1; i < pipeNodes.Count; i++)
        {
            Gfx.WorldLine((Vector2)pipeNodes[i - 1] * C, (Vector2)pipeNodes[i] * C, PipeSystem.Width, col);
            if (i + 1 < pipeNodes.Count || !here) RoutePoint(new RouteNode { cube = pipeNodes[i] }, Gold);
            length += ((Vector2)(pipeNodes[i] - pipeNodes[i - 1])).magnitude;
            price += PipeSystem.Price(pipeNodes[i - 1], pipeNodes[i]);
        }
        if (here && pipeNodes.Count == 1) { PipeSystem.DrawEnd(a, false, 0.8f); DrawCursorLabel("ведите курсор туда, куда вести трубу"); return; }
        if (!here) Gfx.WorldLine((Vector2)last * C, (Vector2)b * C, PipeSystem.Width, no != null ? BadCol : col);
        float headA = HeadFrom(a, out bool knownA);
        float headB = HeadIn(b, out bool knownB);
        bool swap = knownB && (!knownA || headB > headA);           // it will run the other way
        Vector2Int tip = here ? pipeNodes[pipeNodes.Count - 2] : last;
        var dir = ((Vector2)(swap ? tip - b : b - tip)).normalized;
        if (knownA || knownB)
        {
            Gfx.FlowArrow(Gfx.ToGui((Vector2)(tip + b) * 0.5f * C), new Vector2(dir.x, -dir.y), Mathf.Clamp(Gfx.Ppc * 6f, 14f, 30f), Color.white);
            LevelLine(Mathf.Max(headA, headB), swap ? a.x : b.x, "досюда поднимется сама", label);
        }
        PipeSystem.DrawEnd(a, swap, 0.9f);
        PipeSystem.DrawEnd(b, !swap, 0.9f);
        int up = (swap ? a.y : b.y) - Mathf.FloorToInt(Mathf.Max(headA, headB));
        DrawCursorLabel(no != null ? $"<color=#ff7a6a>{no}</color>" : $"{length:0} куб.: {CostText(price)}   " + (here ? "ЛКМ или ПКМ — построить" : Joins(b) ? "<color=#ffd070>соединится</color>, ЛКМ — построить" : "ЛКМ — точка" + (pipeNodes.Count > 1 ? ", ПКМ — построить" : ""))
            + (!knownA && !knownB ? "" : up > 0 ? $"   <color=#ffc060>выше напора на {up}: насосов {Mathf.CeilToInt(up / (float)PipeSystem.Lift)}</color>" : "   <color=#9fe08a>потечёт сама</color>"));
    }
}
