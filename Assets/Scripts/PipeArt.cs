using System;
using System.Collections.Generic;
using UnityEngine;

/// How pipes and pumps look, their panel and their part of a saved game.
public partial class PipeSystem : ISaved
{
    public const float Width = 1.9f;            // units
    static readonly Color Dark = new Color(0.07f, 0.09f, 0.13f, 0.96f);
    public static readonly Color InCol = MachineSystem.InCol, OutCol = MachineSystem.OutCol;

    static Color Casing(Color c) => new Color(Mathf.Lerp(c.r, 0.30f, 0.45f), Mathf.Lerp(c.g, 0.34f, 0.45f), Mathf.Lerp(c.b, 0.40f, 0.45f), 0.97f);

    /// On the back layer: the casing, a dark channel in it and what stands or runs there.
    public void ToBack(List<BackLine> into, Rect view)
    {
        foreach (var p in Pipes)
        {
            Vector2 a = (Vector2)p.a * C, b = (Vector2)p.b * C, dir = p.Dir;
            var box = Rect.MinMaxRect(Mathf.Min(a.x, b.x) - Width, Mathf.Min(a.y, b.y) - Width, Mathf.Max(a.x, b.x) + Width, Mathf.Max(a.y, b.y) + Width);
            if (!view.Overlaps(box)) continue;
            Color mc = sim.MatTable[p.mat].color;
            into.Add(new BackLine(a, b, Width, Casing(mc), 4));
            into.Add(new BackLine(a, b, Width * 0.56f, Dark, 6));
            foreach (var s in p.slugs)
            {
                if (s.n == 0) continue;
                float t0 = Mathf.Clamp(s.head - s.Length, 0f, p.Len), t1 = Mathf.Clamp(s.head, 0f, p.Len);
                if (t1 - t0 < 0.05f) continue;
                Color c = sim.MatTable[s.mat].color; c.a = 1f;
                into.Add(new BackLine(p.At(t0), p.At(t1), Width * 0.5f, c, 7));
                if (p.moved < 1f) continue;
                // light streaks run with it
                c = Color.Lerp(c, Color.white, 0.4f);
                float from = Mathf.Max(t0, Along(p, view, dir, false)), to = Mathf.Min(t1, Along(p, view, dir, true));
                for (float t = Mathf.Ceil((from - p.phase) / 3f) * 3f + p.phase; t < to - 0.8f; t += 3f) if (t > t0) into.Add(new BackLine(p.At(t), p.At(t + 0.8f), Width * 0.2f, c, 8));
            }
            // couplings
            for (float t = 4f; t < p.Len - 1f; t += 8f) into.Add(new BackLine(p.At(t - 0.2f), p.At(t + 0.2f), Width * 1.3f, Gfx.Shade(Casing(mc), 0.75f), 5));
        }
        foreach (var n in Nodes.Values)
        {
            Vector2 at = (Vector2)n.at * C;
            if (!view.Contains(at)) continue;
            if (n.arms.Count == 0) continue;
            var p = n.arms[0].p;
            Color c = Casing(sim.MatTable[p.mat].color);
            float r = n.Mouth ? 1.7f : 1.25f;           // a free end is a mouth of 2 x 2 cubes
            into.Add(new BackLine(at - new Vector2(r, 0f), at + new Vector2(r, 0f), 2f * r, Gfx.Shade(c, 0.8f), 9));
            into.Add(new BackLine(at - new Vector2(r * 0.6f, 0f), at + new Vector2(r * 0.6f, 0f), 1.2f * r, n.Mouth ? Dark : Gfx.Shade(c, 1.25f), 10));
        }
    }

    /// Where the view begins or ends along a pipe (cubes), a little wider.
    static float Along(Pipe p, Rect v, Vector2 dir, bool end)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (int k = 0; k < 4; k++)
        {
            float t = Vector2.Dot(new Vector2(k % 2 == 0 ? v.xMin : v.xMax, k / 2 == 0 ? v.yMin : v.yMax) / C - (Vector2)p.a, dir);
            lo = Mathf.Min(lo, t); hi = Mathf.Max(hi, t);
        }
        return end ? hi : lo;
    }

    // ------------------------------------------------------------ OnGUI
    public Pipe At(Vector2 world)
    {
        Pipe best = null;
        float least = Mathf.Max(Width * 0.75f, 5f / Gfx.Ppc);
        foreach (var p in Pipes)
        {
            Vector2 a = (Vector2)p.a * C, d = (Vector2)(p.b - p.a) * C;
            float t = Mathf.Clamp01(Vector2.Dot(world - a, d) / d.sqrMagnitude), r = Vector2.Distance(world, a + d * t);
            if ((n1(p) || n2(p)) && t is 0f or 1f) r -= 1.2f;
            if (r < least) { least = r; best = p; }
        }
        return best;
        bool n1(Pipe p) => p.from != null && p.from.Mouth;
        bool n2(Pipe p) => p.to != null && p.to.Mouth;
    }

    public Pump PumpAt(Vector2 world) => Pumps.Find(u => Mathf.Abs(world.x - u.at.x * C) < C && Mathf.Abs(world.y - u.at.y * C) < C);
    public Tap TapAt(Vector2 world) => Taps.Find(t => Mathf.Abs(world.x - t.at.x * C) < C && Mathf.Abs(world.y - t.at.y * C) < C * 1.5f);
    public static Vector2 Clamp(Vector2Int at) => ((Vector2)at + new Vector2(0f, 1.3f)) * C;

    /// `plan`: pipes are being laid, so ends and directions show.
    public void Draw(Pipe hover, bool plan)
    {
        if (Event.current.type != EventType.Repaint) return;
        foreach (var u in Pumps) DrawPump(u.at, u.pipe, u.busy && u.Runs ? u.Power : 0f, 1f, u.back);
        foreach (var t in Taps) DrawTap(t.at, t.Closed, t.mask != AllLiquids, 1f);
        if (plan)
        {
            foreach (var p in Pipes)
            {
                if (p.Len < 3f || !Moves(p)) continue;
                Gfx.FlowArrow(Gfx.ToGui(p.At(p.Len * 0.5f)), new Vector2(p.Dir.x, -p.Dir.y) * (p.way < 0 ? -1f : 1f), Mathf.Clamp(Gfx.Ppc * 5f, 12f, 26f), new Color(1f, 1f, 1f, 0.85f));
            }
            foreach (var n in Nodes.Values) if (n.Mouth) DrawEnd(n.at, n.outflow > 0.01f || !n.wet, 1f);
            foreach (var m in machines.List) foreach (var f in m.fluids) DrawEnd(f.at, f.output, 1f);
        }
        foreach (var n in Nodes.Values) if (GameClock.Now - n.flare < 0.6f && n.flare > 0f) DrawFlare((Vector2)n.at * C);
        foreach (var p in new[] { hover, Selected })
            if (p != null) Gfx.WorldLine((Vector2)p.a * C, (Vector2)p.b * C, Width * 1.5f, new Color(1f, 0.8f, 0.35f, 0.35f));
        var of = Selected ?? hover;
        if (of != null && of.from != null && of.Total > 0) DrawHead(of);
    }

    /// The height the liquid in a pipe would rise to by itself: the level of the communicating vessels.
    void DrawHead(Pipe p)
    {
        float y = Gfx.ToGui(new Vector2(0f, HeadAt(p) * C)).y, x0 = Gfx.ToGui(new Vector2(Mathf.Min(p.a.x, p.b.x) * C, 0f)).x - 70f, x1 = Gfx.ToGui(new Vector2(Mathf.Max(p.a.x, p.b.x) * C, 0f)).x + 70f;
        if (y < -4f || y > Screen.height + 4f) return;
        x0 = Mathf.Max(x0, -10f); x1 = Mathf.Min(x1, Screen.width + 10f);
        for (float x = x0; x < x1; x += 14f) Gfx.Fill(new Rect(x, y - 1f, 8f, 2f), new Color(0.5f, 0.85f, 1f, 0.9f));
        headLabel ??= new GUIStyle(GUI.skin.label) { fontSize = 12 };
        GUI.Label(new Rect(Mathf.Clamp(x1 - 150f, 4f, Screen.width - 160f), y - 20f, 200f, 20f), "напор: досюда поднимется", headLabel);
    }
    GUIStyle headLabel;

    /// A hand wheel over the pipe: level when open, upright when closed; a filter shows as a gold band.
    public static void DrawTap(Vector2Int at, bool closed, bool filter, float alpha)
    {
        var c = (Vector2)at * C;
        var r = Gfx.WorldRect(c.x - 2f, c.y - 2f, c.x + 2f, c.y + 2f);
        if (r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height) return;
        Color body = new Color(0.34f, 0.39f, 0.46f, alpha), wheel = closed ? new Color(0.90f, 0.24f, 0.18f, alpha) : new Color(0.35f, 0.78f, 0.40f, alpha);
        Gfx.Fill(Gfx.WorldRect(c.x - 1.5f, c.y - 1.5f, c.x + 1.5f, c.y + 1.5f), new Color(0.10f, 0.12f, 0.15f, alpha));
        Gfx.Fill(Gfx.WorldRect(c.x - 1.25f, c.y - 1.25f, c.x + 1.25f, c.y + 1.25f), body);
        if (filter) Gfx.Fill(Gfx.WorldRect(c.x - 1.25f, c.y - 1.25f, c.x + 1.25f, c.y - 0.75f), new Color(1f, 0.8f, 0.35f, alpha));
        Gfx.Fill(Gfx.WorldRect(c.x - 0.3f, c.y, c.x + 0.3f, c.y + 2.1f), new Color(0.62f, 0.68f, 0.75f, alpha));
        if (closed) Gfx.Fill(Gfx.WorldRect(c.x - 0.45f, c.y + 1.1f, c.x + 0.45f, c.y + 3.5f), wheel);
        else Gfx.Fill(Gfx.WorldRect(c.x - 1.6f, c.y + 1.9f, c.x + 1.6f, c.y + 2.7f), wheel);
    }

    public static void DrawEnd(Vector2Int at, bool output, float alpha)
    {
        var r = Gfx.WorldRect((at.x - 1) * C, (at.y - 1) * C, (at.x + 1) * C, (at.y + 1) * C);
        var c = output ? OutCol : InCol;
        Gfx.Fill(r, new Color(c.r, c.g, c.b, 0.30f * alpha));
        Gfx.Frame(r, new Color(c.r, c.g, c.b, alpha), 2f);
    }

    static void DrawFlare(Vector2 at)
    {
        for (int k = 0; k < 7; k++)
        {
            float a = Mathf.PerlinNoise(GameClock.Look * 7f, k * 3.1f), s = (2.6f - k * 0.28f) * (0.7f + 0.5f * a), y = 1f + k * 1.15f;
            float x = (a - 0.5f) * k * 0.7f;
            Gfx.Fill(Gfx.WorldRect(at.x + x - s * 0.5f, at.y + y - s * 0.5f, at.x + x + s * 0.5f, at.y + y + s * 0.5f), Color.Lerp(new Color(1f, 0.93f, 0.55f, 0.95f), new Color(1f, 0.35f, 0.08f, 0.6f), k / 6f));
        }
    }

    /// A drum on the pipe with an impeller that turns by the current it gets.
    public static void DrawPump(Vector2Int at, Pipe p, float power, float alpha, bool back = false)
    {
        var c = (Vector2)at * C;
        var r = Gfx.WorldRect(c.x - 2f, c.y - 2f, c.x + 2f, c.y + 2f);
        if (r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height) return;
        var was = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        GUI.DrawTexture(r, ToolIcons.PumpCase);
        Gfx.Rotor(c, 2.5f, power > 0f ? GameClock.Now * 420f * power : 20f, ToolIcons.Impeller);
        GUI.color = was;
        if (p == null || Gfx.Ppc < 3f) return;
        var dir = back ? -p.Dir : p.Dir;
        Gfx.FlowArrow(Gfx.ToGui(c + dir * 3.4f), new Vector2(dir.x, -dir.y), Mathf.Clamp(Gfx.Ppc * 2.2f, 8f, 16f), new Color(1f, 0.8f, 0.35f, alpha));
    }

    // ------------------------------------------------------------ panel
    public Rect Panel { get; private set; }
    GUIStyle toggle;

    /// What is in the piece and how it goes, for the panel and the card under the cursor.
    public string About(Pipe p)
    {
        var sum = new Dictionary<int, int>();
        float heat = 0f;
        foreach (var s in p.slugs) { sum.TryGetValue(s.mat, out int n); sum[s.mat] = n + s.n; heat += s.temp * s.n; }
        int all = p.Total;
        var parts = new List<string>();
        foreach (var kv in sum) parts.Add($"{MaterialDB.Names[kv.Key].ToLowerInvariant()} {Fluid.Cubes(kv.Value)}");
        string why = Why(p);
        return (all == 0 ? "Пусто" : $"Внутри {string.Join(", ", parts)} куб., {heat / all:0}°C")
            + (Moves(p) ? $"\nИдёт {Fluid.Cubes(p.moved)} куб./с" : "") + (all > 0 && why == null ? $", напора хватит ещё на {Mathf.Max(0f, HeadAt(p) - Mathf.Max(p.a.y, p.b.y)):0} куб. вверх" : "")
            + (why != null ? $"\n<color=#ffc060>{why}</color>" : "");
    }

    /// What a tap lets through and what goes through it now.
    public string About(Tap t)
    {
        float go = Through(t);
        var pass = new List<string>();
        foreach (int m in Liquids) if (((t.mask >> m) & 1) != 0) pass.Add(MaterialDB.Names[m].ToLowerInvariant());
        // open and dry: the pipes at it know why
        string why = null;
        if (!t.Closed && go <= 0.5f && Nodes.TryGetValue(t.at, out var node)) foreach (var (p, _) in node.arms) why ??= Why(p);
        return (t.Closed ? $"<color=#ff8060>Закрыт{(t.shut ? " сигналом" : "")}</color>" : go > 0.5f ? $"Открыт, идёт {Fluid.Cubes(go)} куб./с" : "Открыт")
            + (t.mask == AllLiquids ? "" : pass.Count == 0 ? "\n<color=#ffc060>Не пропускает ничего</color>" : $"\nПропускает: {string.Join(", ", pass)}")
            + (why == null ? "" : $"\n<color=#ffc060>{why}</color>");
    }

    /// Particles a second through a tap.
    public float Through(Tap t)
    {
        float most = 0f;
        if (Nodes.TryGetValue(t.at, out var n)) foreach (var (p, _) in n.arms) most = Mathf.Max(most, p.moved);
        return t.Closed ? 0f : most;
    }

    public void DrawPanel(GUIStyle title, GUIStyle small)
    {
        var p = Selected;
        if (p == null || !Pipes.Contains(p) || p.from == null) { Selected = null; Panel = Rect.zero; return; }
        toggle ??= new GUIStyle(GUI.skin.button) { fontSize = 11, richText = true, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(18, 4, 2, 2) };
        if (SelectedTap != null && Taps.Contains(SelectedTap)) { DrawTapPanel(SelectedTap, title, small); return; }
        bool inlet = p.from.Mouth || p.to.Mouth;
        var pumps = Pumps.FindAll(u => u.pipe == p);
        float h = inlet ? 226f : 142f;
        var top = Ui.ToUi(new Vector2((p.a.x + p.b.x) * 0.5f, Mathf.Max(p.a.y, p.b.y)) * C);
        var r = Panel = Ui.Clamp(new Rect(top.x - 180, top.y - h - 14, 360, h));
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.94f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.7f));
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Труба</b> · {MaterialDB.Names[p.mat]}, {p.Len:0} куб.", title);
        GUI.Label(new Rect(r.x + 10, r.y + 32, r.width - 20, 66), About(p), small);
        if (inlet)
        {
            float y = r.y + 96;
            GUI.Label(new Rect(r.x + 10, y, 200, 20), "<b>Свободный конец забирает:</b>", small);
            y += 22;
            ulong mask = Filters.TryGetValue(p.from.Mouth ? p.a : p.b, out ulong chosen) ? chosen : AllLiquids, now = Choose(r.x + 10, y, mask);
            if (now != mask)
                foreach (var n in new[] { p.from, p.to })
                    if (n.Mouth) { if (now == AllLiquids) Filters.Remove(n.at); else Filters[n.at] = now; }
        }
        if (pumps.Count > 0 && GUI.Button(new Rect(r.x + 10, r.yMax - 34, 170, 26), "Развернуть насос")) foreach (var u in pumps) u.back = !u.back;
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }

    static ulong Choice { get { ulong all = 0; foreach (int m in Liquids) all |= 1ul << m; return all; } }

    /// Buttons with the liquids; returns the mask after a click.
    ulong Choose(float x, float y, ulong mask)
    {
        ulong now = mask;
        ValveSystem.FuelButton(new Rect(x + 228, y - 24, 110, 20), ref now, Choice);
        for (int k = 0; k < Liquids.Length; k++)
        {
            int m = Liquids[k];
            bool on = ((mask >> m) & 1) != 0;
            var b = new Rect(x + (k % 3) * 114, y + (k / 3) * 26, 110, 23);
            var prev = GUI.backgroundColor;
            GUI.backgroundColor = on ? new Color(1f, 0.8f, 0.35f) : Color.white;
            if (GUI.Button(b, MaterialDB.Names[m], toggle)) now ^= 1ul << m;
            GUI.backgroundColor = prev;
            Color c = sim.MatTable[m].color; c.a = 1f;
            Gfx.Fill(new Rect(b.x + 5, b.y + 7, 9, 9), c);
        }
        return now;
    }

    void DrawTapPanel(Tap t, GUIStyle title, GUIStyle small)
    {
        const float H = 196f;
        var top = Ui.ToUi(new Vector2(t.at.x, t.at.y + 2) * C);
        var r = Panel = Ui.Clamp(new Rect(top.x - 180, top.y - H - 14, 360, H));
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.94f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.7f));
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), "<b>Вентиль</b>", title);
        GUI.Label(new Rect(r.x + 10, r.y + 32, r.width - 20, 40), About(t).Split('\n')[0], small);
        GUI.Label(new Rect(r.x + 10, r.y + 74, 200, 20), "<b>Пропускает:</b>", small);
        ulong now = Choose(r.x + 10, r.y + 96, t.mask);
        if (now != t.mask) { t.mask = now; Changed(); }
        if (GUI.Button(new Rect(r.x + 10, r.yMax - 34, 120, 26), t.hand ? "Открыть" : "Перекрыть")) t.hand = !t.hand;
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Готово")) Selected = null;
    }

    // ------------------------------------------------------------ saving
    public string Id => "pipes";
    public int Version => 2;       // 2: communicating vessels: taps, pumps that push back, liquid at the joints

    public void Write(SaveWriter w)
    {
        w.Write(Pipes.Count);
        foreach (var p in Pipes)
        {
            w.Write(p.a); w.Write(p.b); w.WriteMat(p.mat); w.Write(p.paid); w.Write(p.whole); w.Write((byte)p.low);
            w.Write(p.slugs.Count);
            foreach (var s in p.slugs) { w.WriteMat(s.mat); w.Write(s.n); w.Write(s.temp); w.Write(s.head); }
        }
        w.Write(Pumps.Count);
        foreach (var u in Pumps) { w.Write(u.at); w.Write(u.back); }
        w.Write(Taps.Count);
        foreach (var t in Taps) { w.Write(t.at); w.WriteMask(t.mask, AllLiquids); w.Write(t.hand); }
        w.Write(Nodes.Count);
        foreach (var n in Nodes.Values) { w.Write(n.at); w.Write(n.head); n.hold.Write(w); }
        w.Write(Filters.Count);
        foreach (var f in Filters) { w.Write(f.Key); w.WriteMask(f.Value, AllLiquids); }
        w.Write(loose.Count);
        foreach (var l in loose) { w.Write(l.cubes.position); w.Write(l.cubes.size); l.what.Write(w); }
        w.Write(Taken); w.Write(Given);
    }

    public void Read(SaveReader r)
    {
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var p = new Pipe { a = r.ReadVector2Int(), b = r.ReadVector2Int(), mat = r.ReadMat(), paid = r.ReadInt32() };
            if (r.Version >= 2) { p.whole = r.ReadBoolean(); p.low = r.ReadByte(); }
            for (int k = r.ReadInt32(); k > 0; k--) p.slugs.Add(new Slug { mat = r.ReadMat(), n = r.ReadInt32(), temp = r.ReadSingle(), head = r.ReadSingle() });
            p.slugs.RemoveAll(s => s.mat == 0);
            Pipes.Add(p);
        }
        for (int n = r.ReadInt32(); n > 0; n--) AddPump(r.ReadVector2Int(), r.Version >= 2 && r.ReadBoolean());
        for (int n = r.Version >= 2 ? r.ReadInt32() : 0; n > 0; n--) Taps.Add(new Tap { at = r.ReadVector2Int(), mask = r.ReadMask(AllLiquids), hand = r.ReadBoolean() });
        for (int n = r.Version >= 2 ? r.ReadInt32() : 0; n > 0; n--)
        {
            var at = r.ReadVector2Int();
            var node = Nodes[at] = new Node { at = at, level = at.y, head = r.ReadSingle() };       // Rebuild takes it over
            node.hold.Read(r);
        }
        for (int n = r.ReadInt32(); n > 0; n--) { var at = r.ReadVector2Int(); Filters[at] = r.ReadMask(AllLiquids); }
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var l = new Loose { cubes = new RectInt(r.ReadVector2Int(), r.ReadVector2Int()), what = new Fluid() };
            l.what.Read(r);
            loose.Add(l);
        }
        Taken = r.ReadInt64(); Given = r.ReadInt64();
        dirty = true;
    }
}
