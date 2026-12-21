using System;
using System.Collections.Generic;
using UnityEngine;

/// Procedural pixel-art icons (tools, cursor, machines) and block crack overlays. Shapes are drawn as
/// signed distance fields on a small grid, then every material layer gets a pixel bevel (light from the
/// top left) and the whole icon a dark outline, in a blocky style a bit finer than classic 16 px art.
public static class ToolIcons
{
    public const int S = 24;   // icon grid

    public static Texture2D Pickaxe, Axe, Shovel, Hook, Wrench, Drill, Conveyor, ConveyorDiag, Torch, Valve, ValveFilter;
    public static Texture2D[] Cracks;   // stages of a breaking block, 32 x 32 over a 4 x 4 cube tile
    static bool ready;

    public static void Init()
    {
        if (ready) return;
        ready = true;
        Pickaxe = MakePickaxe();
        Axe = MakeAxe();
        Shovel = MakeShovel();
        Hook = MakeHook();
        Wrench = MakeWrench();
        Drill = MakeDrill();
        Conveyor = MakeConveyor(false);
        ConveyorDiag = MakeConveyor(true);
        Torch = MakeTorch();
        Valve = MakeValve(false);
        ValveFilter = MakeValve(true);
        Cracks = MakeCracks(5, 32, 1234);
    }

    // ------------------------------------------------------------ palette
    static readonly Color Wood = C(0.58f, 0.38f, 0.19f), WoodDark = C(0.40f, 0.25f, 0.12f);
    static readonly Color Steel = C(0.68f, 0.71f, 0.76f), SteelDark = C(0.42f, 0.45f, 0.50f), SteelEdge = C(0.90f, 0.93f, 0.97f);
    static readonly Color Rope = C(0.84f, 0.74f, 0.50f), Hazard = C(0.95f, 0.72f, 0.12f), Black = C(0.12f, 0.11f, 0.10f);
    static readonly Color Rubber = C(0.17f, 0.17f, 0.19f), Outline = new Color(0.07f, 0.06f, 0.05f, 1f);
    static readonly Color FlameOut = C(0.93f, 0.36f, 0.08f), FlameMid = C(0.99f, 0.62f, 0.14f), FlameCore = C(1f, 0.92f, 0.55f), Cloth = C(0.45f, 0.36f, 0.26f);
    static Color C(float r, float g, float b) => new Color(r, g, b, 1f);

    // ------------------------------------------------------------ canvas
    class Canvas
    {
        public readonly Color[] px = new Color[S * S];
        public readonly int[] layer = new int[S * S];   // 0 = empty
        int nextLayer = 1;

        /// sdf < 0 inside; color(p) picks the pixel colour. Each call is one bevelled layer.
        public void Shape(Func<Vector2, float> sdf, Func<Vector2, Color> color)
        {
            int l = nextLayer++;
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                if (sdf(p) >= 0) continue;
                px[y * S + x] = color(p);
                layer[y * S + x] = l;
            }
        }

        public void Shape(Func<Vector2, float> sdf, Color c) => Shape(sdf, _ => c);

        /// Cuts pixels out (holes, jaw openings).
        public void Cut(Func<Vector2, float> sdf)
        {
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
                if (sdf(new Vector2(x + 0.5f, y + 0.5f)) < 0) { layer[y * S + x] = 0; px[y * S + x] = Color.clear; }
        }

        int L(int x, int y) => x < 0 || y < 0 || x >= S || y >= S ? 0 : layer[y * S + x];

        public Texture2D Bake()
        {
            var o = new Color[S * S];
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                int i = y * S + x, l = layer[i];
                if (l == 0)
                {
                    bool edge = L(x - 1, y) != 0 || L(x + 1, y) != 0 || L(x, y - 1) != 0 || L(x, y + 1) != 0;
                    o[i] = edge ? Outline : Color.clear;
                    continue;
                }
                Color c = px[i];
                bool lit = L(x - 1, y) != l || L(x, y + 1) != l;          // light comes from the top left
                bool shade = L(x + 1, y) != l || L(x, y - 1) != l;
                if (lit && !shade) c = Color.Lerp(c, Color.white, 0.28f);
                else if (shade && !lit) c = Color.Lerp(c, Color.black, 0.3f);
                // separation line between two different layers
                if (L(x + 1, y) != l && L(x + 1, y) != 0 && L(x + 1, y) < l) c = Color.Lerp(c, Color.black, 0.15f);
                c.a = 1f;
                o[i] = c;
            }
            var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            t.SetPixels(o);
            t.Apply();
            return t;
        }
    }

    // ------------------------------------------------------------ geometry helpers (y up)
    static float Seg(Vector2 p, Vector2 a, Vector2 b, float hw)
    {
        var ab = b - a;
        float h = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
        return (p - a - ab * h).magnitude - hw;
    }

    static float Circle(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;

    static float Box(Vector2 p, float x0, float y0, float x1, float y1) =>
        Mathf.Max(Mathf.Max(x0 - p.x, p.x - x1), Mathf.Max(y0 - p.y, p.y - y1));

    /// Band along an arc (degrees, counter-clockwise from a0 to a1), half-width tapering to the tips.
    static float Arc(Vector2 p, Vector2 c, float r, float a0, float a1, float hw, float taper)
    {
        var d = p - c;
        float a = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
        float span = Mathf.Repeat(a1 - a0, 360f), rel = Mathf.Repeat(a - a0, 360f);
        if (rel > span) return 1f;
        float t = Mathf.Abs(rel / span * 2f - 1f);   // 0 middle, 1 tips
        return Mathf.Abs(d.magnitude - r) - hw * (1f - taper * t);
    }

    static float Poly(Vector2 p, Vector2[] v)
    {
        bool inside = false;
        for (int i = 0, j = v.Length - 1; i < v.Length; j = i++)
            if ((v[i].y > p.y) != (v[j].y > p.y) && p.x < (v[j].x - v[i].x) * (p.y - v[i].y) / (v[j].y - v[i].y) + v[i].x)
                inside = !inside;
        return inside ? -1f : 1f;
    }

    static Color Grain(Vector2 p, Vector2 a, Vector2 b)
    {
        // wood handle: a darker stripe along one side and small knots
        var dir = (b - a).normalized;
        float side = dir.x * (p.y - a.y) - dir.y * (p.x - a.x);
        float along = Vector2.Dot(p - a, dir);
        return side < -0.2f || Mathf.Repeat(along, 5f) < 0.7f ? WoodDark : Wood;
    }

    // ------------------------------------------------------------ tools
    static Texture2D MakePickaxe()
    {
        var c = new Canvas();
        Vector2 a = new Vector2(3.5f, 3.5f), b = new Vector2(16f, 16f);
        c.Shape(p => Seg(p, a, b, 1.25f), p => Grain(p, a, b));
        var cc = new Vector2(3.5f, 3.5f);
        c.Shape(p => Arc(p, cc, 17.2f, 10f, 80f, 2.1f, 0.6f),
            p => (p - cc).magnitude > 17.6f ? SteelEdge : (p - cc).magnitude < 16.4f ? SteelDark : Steel);
        return c.Bake();
    }

    static Texture2D MakeAxe()
    {
        var c = new Canvas();
        Vector2 a = new Vector2(6f, 2.5f), b = new Vector2(14.5f, 20f);
        c.Shape(p => Seg(p, a, b, 1.25f), p => Grain(p, a, b));
        c.Shape(p => Box(p, 9.3f, 15f, 12.2f, 19.5f), SteelDark);   // butt of the head
        var blade = new[] { new Vector2(12.2f, 14.6f), new Vector2(16f, 13.6f), new Vector2(20.2f, 11.2f), new Vector2(22.2f, 16.6f),
                            new Vector2(20.6f, 22.2f), new Vector2(16.2f, 19.8f), new Vector2(12.2f, 19.6f) };
        c.Shape(p => Poly(p, blade), p => p.x > 20f ? SteelEdge : p.x < 14.5f ? SteelDark : Steel);
        return c.Bake();
    }

    static Texture2D MakeShovel()
    {
        var c = new Canvas();
        Vector2 a = new Vector2(9f, 9f), b = new Vector2(19f, 19f);
        c.Shape(p => Seg(p, a, b, 1.1f), p => Grain(p, a, b));
        c.Shape(p => Seg(p, new Vector2(17.2f, 21.3f), new Vector2(21.3f, 17.2f), 1.05f), WoodDark);   // T-grip
        var ctr = new Vector2(6.4f, 6.4f);
        var du = new Vector2(0.7071f, 0.7071f);
        var dv = new Vector2(-0.7071f, 0.7071f);
        c.Shape(p =>
        {
            float u = Vector2.Dot(p - ctr, du), v = Vector2.Dot(p - ctr, dv);
            float w = 3.9f * (u < -2f ? Mathf.Clamp01(1f - (-2f - u) / 4.2f) : 1f);   // pointed tip
            return Mathf.Max(Mathf.Abs(v) - w, Mathf.Abs(u) - 5.4f);
        }, p => Vector2.Dot(p - ctr, dv) > 2.2f ? SteelEdge : Steel);
        c.Shape(p => Seg(p, new Vector2(9.5f, 9.5f), new Vector2(11.4f, 11.4f), 1.6f), SteelDark);   // socket
        return c.Bake();
    }

    static Texture2D MakeHook()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 6.5f, 16.5f, 17.5f, 22.5f), p => Mathf.Repeat((p.x + p.y) * 0.5f, 2f) < 1f ? Hazard : Black);   // pulley block
        c.Shape(p => Circle(p, new Vector2(12f, 19.5f), 1.3f), SteelDark);
        c.Shape(p => Seg(p, new Vector2(12f, 16.5f), new Vector2(12f, 12.8f), 0.6f), Rope);
        c.Shape(p => Mathf.Abs((p - new Vector2(12f, 12f)).magnitude - 1.4f) - 0.55f, Steel);   // ring
        c.Shape(p => Seg(p, new Vector2(12f, 10.6f), new Vector2(12f, 7.8f), 1.0f), Steel);    // shank
        var hc = new Vector2(9.3f, 7.4f);
        c.Shape(p => Arc(p, hc, 2.7f, 165f, 360f, 1.05f, 0.25f), p => p.y < 5.5f ? SteelDark : Steel);
        c.Shape(p => Seg(p, new Vector2(6.7f, 8.1f), new Vector2(7.4f, 10f), 0.7f), SteelEdge);   // barb
        return c.Bake();
    }

    static Texture2D MakeWrench()
    {
        var c = new Canvas();
        c.Shape(p => Seg(p, new Vector2(4f, 4f), new Vector2(14.5f, 14.5f), 1.5f), p => (p.x - p.y) > 0.6f ? SteelDark : Steel);
        var hc = new Vector2(16.6f, 16.6f);
        c.Shape(p => Circle(p, hc, 4.6f), p => p.x + p.y > 36f ? SteelEdge : Steel);
        var du = new Vector2(0.7071f, 0.7071f);
        var dv = new Vector2(-0.7071f, 0.7071f);
        c.Cut(p => { var d = p - hc; return Mathf.Max(0.3f - Vector2.Dot(d, du), Mathf.Abs(Vector2.Dot(d, dv)) - 1.7f); });   // jaw
        c.Cut(p => Circle(p, new Vector2(4.6f, 4.6f), 0.7f));
        return c.Bake();
    }

    /// Heat tool: a torch held at an angle, the flame at the top right.
    static Texture2D MakeTorch()
    {
        var c = new Canvas();
        Vector2 a = new Vector2(3.5f, 3.5f), b = new Vector2(12.5f, 12.5f);
        c.Shape(p => Seg(p, a, b, 1.35f), p => Grain(p, a, b));
        c.Shape(p => Seg(p, new Vector2(11f, 11f), new Vector2(14.2f, 14.2f), 2.1f), p => Mathf.Repeat(p.x + p.y, 2.2f) < 1.1f ? Cloth : WoodDark);   // wrapped head
        Func<Vector2, float> flame = p => Mathf.Min(Circle(p, new Vector2(16.4f, 16.2f), 4.4f),
            Poly(p, new[] { new Vector2(12.6f, 18.6f), new Vector2(18.8f, 12.4f), new Vector2(22.6f, 22.6f) }));
        c.Shape(flame, FlameOut);
        c.Shape(p => Mathf.Min(Circle(p, new Vector2(16.6f, 16.4f), 2.8f), Poly(p, new[] { new Vector2(14.6f, 18.2f), new Vector2(18.4f, 14.4f), new Vector2(20.8f, 20.8f) })), FlameMid);
        c.Shape(p => Circle(p, new Vector2(16.4f, 16.2f), 1.4f), FlameCore);
        return c.Bake();
    }

    // ------------------------------------------------------------ machines (build menu)
    /// Valve: a body across the flow with chevrons, an arrow through it; the filter version has a mesh.
    static Texture2D MakeValve(bool filter)
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 2.5f, 8.5f, 21.5f, 15.5f), p => filter && (Mathf.Repeat(p.x, 2f) < 1f || Mathf.Repeat(p.y, 2f) < 1f) ? SteelDark : Steel);
        c.Shape(p => Mathf.Min(Box(p, 2.5f, 8.5f, 4.5f, 15.5f), Box(p, 19.5f, 8.5f, 21.5f, 15.5f)), SteelDark);   // flanges
        c.Shape(p => Mathf.Min(Seg(p, new Vector2(12f, 22.5f), new Vector2(12f, 5f), 1.1f),
            Poly(p, new[] { new Vector2(7.5f, 6.5f), new Vector2(16.5f, 6.5f), new Vector2(12f, 1.2f) })), Hazard);
        return c.Bake();
    }

    static Texture2D MakeDrill()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Min(Seg(p, new Vector2(4.5f, 9f), new Vector2(11.5f, 22f), 0.8f), Seg(p, new Vector2(19.5f, 9f), new Vector2(12.5f, 22f), 0.8f)), Wood);
        c.Shape(p => Box(p, 2.5f, 8f, 21.5f, 10f), SteelDark);                                   // base
        c.Shape(p => Seg(p, new Vector2(12f, 21.5f), new Vector2(12f, 8f), 0.45f), Rope);           // cable
        c.Shape(p => Box(p, 8.5f, 3.5f, 15.5f, 8f), Hazard);                                       // head
        c.Shape(p => Poly(p, new[] { new Vector2(8.5f, 3.6f), new Vector2(15.5f, 3.6f), new Vector2(12f, 0.4f) }), p => Mathf.Repeat(p.x - p.y, 2.4f) < 1.2f ? Steel : SteelDark);
        return c.Bake();
    }

    static Texture2D MakeConveyor(bool diagonal)
    {
        var c = new Canvas();
        Vector2 a = diagonal ? new Vector2(5f, 5f) : new Vector2(4f, 11f), b = diagonal ? new Vector2(19f, 17f) : new Vector2(20f, 11f);
        c.Shape(p => Seg(p, a, b, 3.4f), Rubber);
        var dir = (b - a).normalized;
        for (int k = 0; k < 3; k++)
        {
            var rc = Vector2.Lerp(a, b, k / 2f);
            c.Shape(p => Circle(p, rc, 2.1f), p => Mathf.Repeat(Mathf.Atan2(p.y - rc.y, p.x - rc.x) * 2f / Mathf.PI, 2f) < 1f ? Steel : SteelDark);
        }
        var nrm = new Vector2(-dir.y, dir.x);
        for (int k = 0; k < 5; k++)   // cleats on top of the belt
        {
            var q = Vector2.Lerp(a, b, (k + 0.5f) / 5f) + nrm * 3.2f;
            c.Shape(p => Circle(p, q, 0.75f), Hazard);
        }
        var tip = (diagonal ? new Vector2(17f, 22f) : new Vector2(18f, 19f));
        var tail = tip - dir * 7f;
        c.Shape(p => Mathf.Min(Seg(p, tail, tip, 0.7f), Poly(p, new[] { tip + dir * 1.5f, tip - dir * 1.8f + nrm * 2f, tip - dir * 1.8f - nrm * 2f })), Hazard);
        return c.Bake();
    }

    // ------------------------------------------------------------ cracks
    /// Stages of a breaking block: a random crack network grows from a few seeds; stage k shows the first
    /// (k + 1) / stages of it.
    static Texture2D[] MakeCracks(int stages, int size, int seed)
    {
        var rng = new System.Random(seed);
        var order = new List<Vector2Int>();
        var used = new HashSet<int>();
        var walkers = new List<(Vector2 p, Vector2 d, int life)>();
        for (int k = 0; k < 3; k++)
        {
            var p = new Vector2(size * (0.3f + 0.4f * (float)rng.NextDouble()), size * (0.3f + 0.4f * (float)rng.NextDouble()));
            float a = (float)rng.NextDouble() * 6.283f;
            walkers.Add((p, new Vector2(Mathf.Cos(a), Mathf.Sin(a)), 14 + rng.Next(10)));
            walkers.Add((p, -new Vector2(Mathf.Cos(a), Mathf.Sin(a)), 14 + rng.Next(10)));
        }
        while (walkers.Count > 0 && order.Count < size * size / 3)
        {
            var w = walkers[0];
            walkers.RemoveAt(0);
            var ip = new Vector2Int(Mathf.FloorToInt(w.p.x), Mathf.FloorToInt(w.p.y));
            if (ip.x < 0 || ip.y < 0 || ip.x >= size || ip.y >= size || w.life <= 0) continue;
            if (used.Add(ip.y * size + ip.x)) order.Add(ip);
            float turn = ((float)rng.NextDouble() - 0.5f) * 0.9f;
            var d = new Vector2(w.d.x * Mathf.Cos(turn) - w.d.y * Mathf.Sin(turn), w.d.x * Mathf.Sin(turn) + w.d.y * Mathf.Cos(turn));
            walkers.Add((w.p + d, d, w.life - 1));
            if (rng.NextDouble() < 0.09)   // branch
            {
                float bt = (rng.NextDouble() < 0.5 ? 1f : -1f) * (0.6f + 0.5f * (float)rng.NextDouble());
                var bd = new Vector2(d.x * Mathf.Cos(bt) - d.y * Mathf.Sin(bt), d.x * Mathf.Sin(bt) + d.y * Mathf.Cos(bt));
                walkers.Add((w.p + bd, bd, w.life / 2 + 3));
            }
        }
        var tex = new Texture2D[stages];
        for (int s = 0; s < stages; s++)
        {
            int n = Mathf.RoundToInt(order.Count * (s + 1f) / stages);
            var px = new Color[size * size];
            for (int i = 0; i < n; i++)
            {
                var p = order[i];
                px[p.y * size + p.x] = new Color(0.03f, 0.02f, 0.02f, 0.85f);
                int hx = Mathf.Min(size - 1, p.x + 1), hy = Mathf.Max(0, p.y - 1);
                if (px[hy * size + hx].a < 0.1f) px[hy * size + hx] = new Color(1f, 1f, 1f, 0.18f);   // lit lip of the crack
            }
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            t.SetPixels(px);
            t.Apply();
            tex[s] = t;
        }
        return tex;
    }
}
