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
            var p = n.outs.Count > 0 ? n.outs[0] : n.ins[0];
            Color c = Casing(sim.MatTable[p.mat].color);
            float r = n.Inlet || n.Outlet ? 1.7f : 1.25f;           // a free end is a mouth of 2 x 2 cubes
            into.Add(new BackLine(at - new Vector2(r, 0f), at + new Vector2(r, 0f), 2f * r, Gfx.Shade(c, 0.8f), 9));
            into.Add(new BackLine(at - new Vector2(r * 0.6f, 0f), at + new Vector2(r * 0.6f, 0f), 1.2f * r, n.Inlet || n.Outlet ? Dark : Gfx.Shade(c, 1.25f), 10));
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
        bool n1(Pipe p) => p.from != null && p.from.Inlet;
        bool n2(Pipe p) => p.to != null && p.to.Outlet;
    }

    public Pump PumpAt(Vector2 world) => Pumps.Find(u => Mathf.Abs(world.x - u.at.x * C) < C && Mathf.Abs(world.y - u.at.y * C) < C);
    public static Vector2 Clamp(Vector2Int at) => ((Vector2)at + new Vector2(0f, 1.3f)) * C;

    /// `plan`: pipes are being laid, so ends and directions show.
    public void Draw(Pipe hover, bool plan)
    {
        if (Event.current.type != EventType.Repaint) return;
        foreach (var u in Pumps) DrawPump(u.at, u.pipe, u.busy ? u.Power : 0f, 1f);
        if (plan)
        {
            foreach (var p in Pipes)
            {
                if (p.Len < 3f) continue;
                Gfx.FlowArrow(Gfx.ToGui(p.At(p.Len * 0.5f)), new Vector2(p.Dir.x, -p.Dir.y), Mathf.Clamp(Gfx.Ppc * 5f, 12f, 26f), p.live ? new Color(1f, 1f, 1f, 0.85f) : new Color(1f, 0.45f, 0.35f, 0.9f));
            }
            foreach (var n in Nodes.Values) if (n.Inlet || n.Outlet) DrawEnd(n.at, n.Outlet, 1f);
            foreach (var m in machines.List) foreach (var f in m.fluids) DrawEnd(f.at, f.output, 1f);
        }
        foreach (var n in Nodes.Values) if (GameClock.Now - n.flare < 0.6f && n.flare > 0f) DrawFlare((Vector2)n.at * C);
        foreach (var p in new[] { hover, Selected })
            if (p != null) Gfx.WorldLine((Vector2)p.a * C, (Vector2)p.b * C, Width * 1.5f, new Color(1f, 0.8f, 0.35f, 0.35f));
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
    public static void DrawPump(Vector2Int at, Pipe p, float power, float alpha)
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
        Gfx.FlowArrow(Gfx.ToGui(c + p.Dir * 3.4f), new Vector2(p.Dir.x, -p.Dir.y), Mathf.Clamp(Gfx.Ppc * 2.2f, 8f, 16f), new Color(1f, 0.8f, 0.35f, alpha));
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
            + (p.moved > 0.5f ? $"\nИдёт {Fluid.Cubes(p.moved)} куб./с" : why == null ? "\nСтоит: в начале нет жидкости" : "") + (why != null ? $"\n<color=#ffc060>{why}</color>" : "");
    }

    public void DrawPanel(GUIStyle title, GUIStyle small)
    {
        var p = Selected;
        if (p == null || !Pipes.Contains(p) || p.from == null) { Selected = null; Panel = Rect.zero; return; }
        toggle ??= new GUIStyle(GUI.skin.button) { fontSize = 11, richText = true, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(18, 4, 2, 2) };
        bool inlet = p.from.Inlet;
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
            GUI.Label(new Rect(r.x + 10, y, 200, 20), "<b>Начало забирает:</b>", small);
            y += 22;
            ulong mask = Filters.TryGetValue(p.a, out ulong chosen) ? chosen : AllLiquids, now = mask;
            for (int k = 0; k < Liquids.Length; k++)
            {
                int m = Liquids[k];
                bool on = ((mask >> m) & 1) != 0;
                var b = new Rect(r.x + 10 + (k % 3) * 114, y + (k / 3) * 26, 110, 23);
                var prev = GUI.backgroundColor;
                GUI.backgroundColor = on ? new Color(1f, 0.8f, 0.35f) : Color.white;
                if (GUI.Button(b, MaterialDB.Names[m], toggle)) now ^= 1ul << m;
                GUI.backgroundColor = prev;
                Color c = sim.MatTable[m].color; c.a = 1f;
                Gfx.Fill(new Rect(b.x + 5, b.y + 7, 9, 9), c);
            }
            if (now != mask) { if (now == AllLiquids) Filters.Remove(p.a); else Filters[p.a] = now; }
        }
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }

    // ------------------------------------------------------------ saving
    public string Id => "pipes";
    public int Version => 1;

    public void Write(SaveWriter w)
    {
        w.Write(Pipes.Count);
        foreach (var p in Pipes)
        {
            w.Write(p.a); w.Write(p.b); w.WriteMat(p.mat); w.Write(p.paid);
            w.Write(p.slugs.Count);
            foreach (var s in p.slugs) { w.WriteMat(s.mat); w.Write(s.n); w.Write(s.temp); w.Write(s.head); }
        }
        w.Write(Pumps.Count);
        foreach (var u in Pumps) w.Write(u.at);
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
            for (int k = r.ReadInt32(); k > 0; k--) p.slugs.Add(new Slug { mat = r.ReadMat(), n = r.ReadInt32(), temp = r.ReadSingle(), head = r.ReadSingle() });
            p.slugs.RemoveAll(s => s.mat == 0);
            Pipes.Add(p);
        }
        for (int n = r.ReadInt32(); n > 0; n--) AddPump(r.ReadVector2Int());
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
