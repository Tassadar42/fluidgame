using System;
using System.Collections.Generic;
using UnityEngine;

/// Procedural pixel-art icons (tools, cursor, machines) and block crack overlays. Shapes are drawn as
/// signed distance fields on a small grid, then every material layer gets a pixel bevel (light from the
/// top left) and the whole icon a dark outline, in a blocky style a bit finer than classic 16 px art.
public static class ToolIcons
{
    public const int S = 24;   // icon grid

    public static Texture2D Pickaxe, Axe, Shovel, Hook, Wrench, Drill, Conveyor, ConveyorDiag, Torch, Valve, ValveFilter, Crate, Workbench, Sawmill, SawBlade, Launcher, Coin, Lock, Bucket, Blueprint, Info, Caster, Trough, TroughDiag, Nursery, Planter, Splitter, Crossing;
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
        Crate = MakeCrate();
        Workbench = MakeWorkbench();
        Sawmill = MakeSawmill();
        SawBlade = MakeSawBlade();
        Launcher = MakeLauncher();
        Lock = MakeLock();
        Bucket = MakeBucket();
        Blueprint = MakeBlueprint();
        Info = MakeInfo();
        Caster = MakeCaster();
        Trough = MakeTrough(false);
        TroughDiag = MakeTrough(true);
        Nursery = MakeNursery();
        Planter = MakePlanter();
        Splitter = MakeSplitter();
        Crossing = MakeCrossing();
        Coin = MakeCoin();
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

    /// Storage: a plank crate with a steel frame and a cross brace.
    static Texture2D MakeCrate()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 3.5f, 3.5f, 20.5f, 20.5f), p => Mathf.Repeat(p.y - 3.5f, 4.25f) < 0.8f ? WoodDark : Wood);
        c.Shape(p => Mathf.Min(Seg(p, new Vector2(5f, 5f), new Vector2(19f, 19f), 1f), Seg(p, new Vector2(5f, 19f), new Vector2(19f, 5f), 1f)), WoodDark);
        c.Shape(p => Mathf.Max(Box(p, 2.5f, 2.5f, 21.5f, 21.5f), -Box(p, 4.5f, 4.5f, 19.5f, 19.5f)), Steel);
        return c.Bake();
    }

    /// Sawmill: a low conveyor with a log going into the saw and planks coming out.
    static Texture2D MakeSawmill()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 1f, 7.5f, 10.5f, 11.5f), p => p.x > 8.8f ? Rope : WoodDark);                                    // log
        c.Shape(p => Mathf.Min(Box(p, 11f, 7.5f, 23f, 9.1f), Box(p, 11f, 9.9f, 23f, 11.5f)), Rope);                         // planks
        c.Shape(p => Circle(p, new Vector2(11.5f, 14.5f), 6f + 0.7f * Mathf.Sign(Mathf.Sin(Mathf.Atan2(p.y - 14.5f, p.x - 11.5f) * 10f))), Steel);
        c.Shape(p => Circle(p, new Vector2(11.5f, 14.5f), 1.7f), Black);
        c.Shape(p => Box(p, 1f, 3.5f, 23f, 7f), p => Mathf.Repeat(p.x, 3f) < 1f ? Rubber : SteelDark);                      // belt
        return c.Bake();
    }

    /// A round saw seen flat, drawn turning on the sawmill.
    static Texture2D MakeSawBlade()
    {
        var c = new Canvas();
        var mid = new Vector2(12f, 12f);
        c.Shape(p => Circle(p, mid, 9.7f + 1.1f * (Mathf.Repeat(Mathf.Atan2(p.y - 12f, p.x - 12f) * 7f / Mathf.PI, 1f) * 2f - 1f)), p => (p - mid).magnitude > 8.4f ? SteelEdge : Steel);
        for (int k = 0; k < 4; k++)      // holes, so the turning is seen
        {
            var h = mid + new Vector2(Mathf.Cos(k * Mathf.PI / 2f), Mathf.Sin(k * Mathf.PI / 2f)) * 5.6f;
            c.Shape(p => Circle(p, h, 1.5f), SteelDark);
        }
        return c.Bake();
    }

    /// The hub of the upgrade web, a workbench: a worktop on two housings with a saw blade sticking out of it.
    static Texture2D MakeWorkbench()
    {
        var c = new Canvas();
        c.Shape(p => Circle(p, new Vector2(10f, 15.5f), 4.6f), p => Mathf.Repeat(Mathf.Atan2(p.y - 15.5f, p.x - 10f) * 8f / Mathf.PI, 2f) < 1f ? SteelEdge : Steel);
        c.Shape(p => Box(p, 1.5f, 11f, 22.5f, 14f), Wood);                                          // worktop
        c.Shape(p => Mathf.Min(Box(p, 2.5f, 2f, 6.5f, 11f), Box(p, 17.5f, 2f, 21.5f, 11f)), WoodDark); // housings
        c.Shape(p => Box(p, 18.5f, 14f, 21.5f, 17f), Hazard);                                        // finished stack
        return c.Bake();
    }

    /// Mass driver: a base with two rails and coils, a capsule leaving the muzzle.
    static Texture2D MakeLauncher()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 10.5f, 3f, 13.5f, 20f), Black);
        c.Shape(p => Mathf.Min(Box(p, 8f, 6f, 10.5f, 18f), Box(p, 13.5f, 6f, 16f, 18f)), Steel);
        for (int k = 0; k < 3; k++) { float y = 9.5f + k * 3f; c.Shape(p => Mathf.Min(Box(p, 7f, y, 10.5f, y + 1.6f), Box(p, 13.5f, y, 17f, y + 1.6f)), C(0.80f, 0.46f, 0.20f)); }
        c.Shape(p => Box(p, 3f, 1.5f, 21f, 8f), p => Mathf.Repeat(p.x, 5f) < 1f ? WoodDark : Wood);
        c.Shape(p => Box(p, 10f, 3f, 14f, 6f), Hazard);
        c.Shape(p => Mathf.Min(Box(p, 10.7f, 17f, 13.3f, 21f), Circle(p, new Vector2(12f, 21f), 1.3f)), C(0.62f, 0.90f, 1f));
        return c.Bake();
    }

    static Texture2D MakeLock()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Max(Mathf.Abs(Circle(p, new Vector2(12f, 13f), 4.6f)) - 1.2f, 12f - p.y), SteelEdge);
        c.Shape(p => Box(p, 5f, 3f, 19f, 13f), Hazard);
        c.Shape(p => Mathf.Min(Circle(p, new Vector2(12f, 8.8f), 1.5f), Box(p, 11.3f, 5.3f, 12.7f, 8.8f)), Black);
        return c.Bake();
    }

    static Texture2D MakeBucket()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Max(Mathf.Abs(Circle(p, new Vector2(12f, 14f), 7f)) - 0.8f, 14f - p.y), SteelDark);
        c.Shape(p => Box(p, 4.8f, 12.5f, 19.2f, 15.6f), C(0.25f, 0.58f, 0.95f));
        c.Shape(p => Poly(p, new[] { new Vector2(4f, 13.4f), new Vector2(20f, 13.4f), new Vector2(17.5f, 2f), new Vector2(6.5f, 2f) }), p => p.y > 9.5f && p.y < 11f ? SteelDark : p.x < 8f ? SteelEdge : Steel);
        return c.Bake();
    }

    static Texture2D MakeBlueprint()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 2.5f, 4f, 21.5f, 20f), p => Mathf.Repeat(p.x - 2.5f, 4f) < 0.9f || Mathf.Repeat(p.y - 4f, 4f) < 0.9f ? C(0.26f, 0.50f, 0.80f) : C(0.16f, 0.36f, 0.66f));
        c.Shape(p => Mathf.Max(Box(p, 6f, 7f, 18f, 14f), -Box(p, 7.5f, 8.5f, 16.5f, 12.5f)), C(0.92f, 0.96f, 1f));
        c.Shape(p => Box(p, 10f, 14f, 14f, 17.5f), C(0.92f, 0.96f, 1f));
        return c.Bake();
    }

    static Texture2D MakeInfo()
    {
        var c = new Canvas();
        c.Shape(p => Circle(p, new Vector2(12f, 12f), 9.6f), C(0.24f, 0.50f, 0.78f));
        c.Shape(p => Mathf.Min(Box(p, 10.4f, 6f, 13.6f, 13.6f), Circle(p, new Vector2(12f, 17f), 1.8f)), C(0.95f, 0.97f, 1f));
        return c.Bake();
    }

    // ------------------------------------------------------------ materials
    static readonly Texture2D[] items = new Texture2D[Mat.Count];
    static MatProps[] table;

    /// Icon of a material as goods or in a filter: the outline tells the kind (logs, planks, ingot, ore, heap, drop,
    /// cloud, block), the colour comes from the table. A material without a line of its own gets the shape of its class.
    public static Texture2D Item(int mat)
    {
        if (mat <= 0 || mat >= Mat.Count) return null;
        return items[mat] ??= MakeItem(mat);
    }

    static Texture2D MakeItem(int mat)
    {
        table ??= MaterialDB.Build();
        Color col = table[mat].color, dark = Gfx.Shade(col, 0.68f), light = Color.Lerp(col, Color.white, 0.3f);
        col.a = dark.a = light.a = 1f;
        int flags = table[mat].flags;
        var c = new Canvas();
        switch (mat)
        {
            case Mat.Logs:
                foreach (var q in new[] { new Vector2(7f, 7f), new Vector2(17f, 7f), new Vector2(12f, 15.5f) })
                    c.Shape(p => Circle(p, q, 4.7f), p => { float d = (p - q).magnitude; return d > 3.6f ? WoodDark : Mathf.Repeat(d, 1.8f) < 0.8f ? C(0.70f, 0.50f, 0.28f) : C(0.84f, 0.66f, 0.42f); });
                break;
            case Mat.Planks:
                for (int k = 0; k < 3; k++) { float y = 3.5f + k * 6f, x = k == 1 ? 1f : 0f; c.Shape(p => Box(p, 2.5f + x, y, 20.5f + x, y + 4.6f), p => p.x < 5f + x ? light : Mathf.Repeat(p.x + y, 7f) < 0.8f ? dark : col); }
                break;
            case Mat.Litter:
                c.Shape(p => Seg(p, new Vector2(4f, 4f), new Vector2(19f, 18f), 0.8f), WoodDark);
                foreach (var q in new[] { new Vector2(8f, 13f), new Vector2(15f, 20f), new Vector2(13f, 6.5f), new Vector2(20f, 12f) }) c.Shape(p => Circle(p, q, 3.1f), p => p.y > q.y ? LeafCol : LeafDark);
                break;
            case Mat.Sapling:
                c.Shape(p => Seg(p, new Vector2(12f, 2f), new Vector2(12f, 14f), 0.9f), WoodDark);
                c.Shape(p => Mathf.Min(Circle(p, new Vector2(8.2f, 13f), 3.3f), Mathf.Min(Circle(p, new Vector2(15.8f, 13f), 3.3f), Circle(p, new Vector2(12f, 18.5f), 3.6f))), LeafCol);
                break;
            case Mat.IronIngot: case Mat.CopperIngot: case Mat.TinIngot: case Mat.BronzeIngot:
                c.Shape(p => Poly(p, new[] { new Vector2(2f, 5f), new Vector2(22f, 5f), new Vector2(18.5f, 13f), new Vector2(5.5f, 13f) }), col);
                c.Shape(p => Poly(p, new[] { new Vector2(5.5f, 13f), new Vector2(18.5f, 13f), new Vector2(20f, 17.5f), new Vector2(8f, 17.5f) }), light);
                break;
            case Mat.BronzeScrap:       // broken pieces, all metal
                c.Shape(p => Poly(p, new[] { new Vector2(2f, 3f), new Vector2(11f, 3f), new Vector2(12.5f, 9f), new Vector2(6f, 12f) }), dark);
                c.Shape(p => Poly(p, new[] { new Vector2(12.5f, 3f), new Vector2(22f, 4f), new Vector2(20f, 11f), new Vector2(14f, 9.5f) }), col);
                c.Shape(p => Poly(p, new[] { new Vector2(7f, 12f), new Vector2(15f, 10.5f), new Vector2(17.5f, 17f), new Vector2(10f, 20f) }), light);
                break;
            case Mat.CopperOre: case Mat.TinOre: case Mat.IronOre:
                Color metal = Color.Lerp(table[mat == Mat.CopperOre ? Mat.CopperIngot : mat == Mat.TinOre ? Mat.TinIngot : Mat.IronVein].color, Color.white, 0.15f);      // the ores themselves are both grey
                metal.a = 1f;
                Lump(c, Rock, RockDark);
                foreach (var q in new[] { new Vector2(8f, 9f), new Vector2(14f, 14f), new Vector2(16.5f, 7.5f) }) c.Shape(p => Circle(p, q, 2.6f), metal);
                break;
            case Mat.CoalLump: case Mat.Coal:
                Lump(c, C(0.20f, 0.20f, 0.22f), C(0.11f, 0.11f, 0.12f));
                break;
            default:
                if ((flags & MaterialDB.Gas) != 0)
                    c.Shape(p => Mathf.Min(Circle(p, new Vector2(8f, 10f), 4.8f), Mathf.Min(Circle(p, new Vector2(14.5f, 13f), 5.8f), Mathf.Min(Circle(p, new Vector2(18f, 9f), 4f), Box(p, 6f, 5.4f, 19f, 9f)))), light);
                else if ((flags & (MaterialDB.Fluid | MaterialDB.Granular)) == MaterialDB.Fluid)
                    c.Shape(p => Mathf.Min(Circle(p, new Vector2(12f, 9f), 6.6f), Poly(p, new[] { new Vector2(6.1f, 12f), new Vector2(17.9f, 12f), new Vector2(12f, 22f) })), p => Circle(p, new Vector2(9.6f, 10f), 1.8f) < 0f ? light : col);
                else if ((flags & MaterialDB.Solid) != 0 && (flags & MaterialDB.Powder) == 0)
                    c.Shape(p => Box(p, 4f, 4f, 20f, 20f), p => Mathf.Repeat(p.x + 3f * Mathf.Floor(p.y / 4f), 8f) < 1f || Mathf.Repeat(p.y, 4f) < 0.9f ? dark : col);
                else        // a heap
                    c.Shape(p => Mathf.Max(Circle(p, new Vector2(12f, 2.5f), 11f) + 0.6f * Mathf.Sin(p.x * 1.9f), 3f - p.y), p => { float h = Mathf.Repeat(Mathf.Sin(Mathf.Floor(p.x) * 12.99f + Mathf.Floor(p.y) * 78.23f) * 43758.5f, 1f); return h < 0.2f ? dark : h > 0.82f ? light : col; });
                break;
        }
        return c.Bake();
    }

    static void Lump(Canvas c, Color col, Color dark) =>
        c.Shape(p => Poly(p, new[] { new Vector2(3f, 7f), new Vector2(8f, 3f), new Vector2(18f, 3f), new Vector2(21.5f, 9f), new Vector2(18.5f, 17f), new Vector2(11f, 20.5f), new Vector2(4.5f, 15.5f) }), p => p.x - p.y > 5f || p.y < 5f ? dark : col);

    static readonly Color LeafCol = C(0.42f, 0.70f, 0.25f), LeafDark = C(0.30f, 0.54f, 0.18f), Clay = C(0.72f, 0.40f, 0.25f);

    /// Nursery: two pots with sprouts on a worktop.
    static Texture2D MakeNursery()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Min(Box(p, 2.5f, 1.5f, 6f, 6f), Box(p, 18f, 1.5f, 21.5f, 6f)), WoodDark);
        c.Shape(p => Box(p, 1.5f, 5.5f, 22.5f, 8f), Wood);
        foreach (float x in new[] { 7f, 17f })
        {
            c.Shape(p => Seg(p, new Vector2(x, 12f), new Vector2(x, 19f), 0.7f), WoodDark);
            c.Shape(p => Mathf.Min(Circle(p, new Vector2(x - 2.2f, 17.5f), 2f), Mathf.Min(Circle(p, new Vector2(x + 2.2f, 18.5f), 2f), Circle(p, new Vector2(x, 21f), 1.8f))), LeafCol);
            c.Shape(p => Poly(p, new[] { new Vector2(x - 3.4f, 13f), new Vector2(x + 3.4f, 13f), new Vector2(x + 2.3f, 8f), new Vector2(x - 2.3f, 8f) }), Clay);
        }
        return c.Bake();
    }

    /// Planter: a bowl on legs whose rope reaches down to a tree.
    static Texture2D MakePlanter()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 8f, 17.5f, 16f, 21.5f), LeafDark);                                       // goods in the bowl
        c.Shape(p => Mathf.Min(Box(p, 6f, 11f, 8f, 23f), Mathf.Min(Box(p, 16f, 11f, 18f, 23f), Box(p, 6f, 15.5f, 18f, 17.5f))), Wood);
        c.Shape(p => Seg(p, new Vector2(12f, 15.5f), new Vector2(12f, 9f), 0.5f), Rope);
        c.Shape(p => Seg(p, new Vector2(12f, 1f), new Vector2(12f, 5f), 1f), WoodDark);
        c.Shape(p => Mathf.Min(Circle(p, new Vector2(12f, 7.2f), 3f), Mathf.Min(Circle(p, new Vector2(8.8f, 5.6f), 2.3f), Circle(p, new Vector2(15.2f, 5.6f), 2.3f))), LeafCol);
        c.Shape(p => Box(p, 10.2f, 10f, 13.8f, 12f), Hazard);
        return c.Bake();
    }

    /// Splitter: a belt that forks into a level and a rising one.
    static Texture2D MakeSplitter()
    {
        var c = new Canvas();
        Vector2 a = new Vector2(3f, 6f), low = new Vector2(20f, 6f), up = new Vector2(20f, 17f), knee = new Vector2(9f, 6f);
        var dir = (up - knee).normalized;
        c.Shape(p => Seg(p, knee, up, 2.3f), p => Mathf.Repeat(Vector2.Dot(p - knee, dir), 2.6f) < 0.8f ? WoodDark : Wood);
        c.Shape(p => Seg(p, a, low, 2.3f), p => Mathf.Repeat(p.x, 2.6f) < 0.8f ? WoodDark : Wood);
        c.Shape(p => Box(p, 3f, 9f, 7f, 13f), Steel);
        c.Shape(p => Box(p, 14f, 19.5f, 18f, 23f), LeafCol);
        c.Shape(p => Box(p, 17f, 8.5f, 21f, 12f), Hazard);
        return c.Bake();
    }

    /// Crossing: two belts from corner to corner, each with a load of its own.
    static Texture2D MakeCrossing()
    {
        var c = new Canvas();
        Vector2 a = new Vector2(3f, 4.5f), b = new Vector2(21f, 16.5f), e = new Vector2(3f, 16.5f), f = new Vector2(21f, 4.5f);
        void Belt(Vector2 from, Vector2 to)
        {
            var dir = (to - from).normalized;
            c.Shape(p => Seg(p, from, to, 2.2f), p => Mathf.Repeat(Vector2.Dot(p - from, dir), 2.6f) < 0.8f ? WoodDark : Wood);
        }
        Belt(e, f);
        Belt(a, b);
        c.Shape(p => Box(p, 2.5f, 7.5f, 6.5f, 11.5f), Hazard);
        c.Shape(p => Box(p, 16.5f, 18.5f, 20.5f, 22.5f), Hazard);
        c.Shape(p => Box(p, 2.5f, 18.5f, 6.5f, 22.5f), LeafCol);
        c.Shape(p => Box(p, 17f, 7.5f, 21f, 11.5f), LeafCol);
        return c.Bake();
    }

    static readonly Color Rock = new Color(0.50f, 0.47f, 0.43f), RockDark = new Color(0.33f, 0.31f, 0.29f), Melt = new Color(1f, 0.62f, 0.18f);

    /// Casting machine: a cup of melt pouring into moulds on a line.
    static Texture2D MakeCaster()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 1.5f, 2f, 22.5f, 7f), p => Mathf.Repeat(p.x, 5f) < 1f ? RockDark : Rock);
        c.Shape(p => Poly(p, new[] { new Vector2(1.5f, 20f), new Vector2(11.5f, 20f), new Vector2(9.5f, 12.5f), new Vector2(3.5f, 12.5f) }), RockDark);
        c.Shape(p => Box(p, 3f, 18f, 10f, 20.5f), Melt);
        c.Shape(p => Box(p, 7.4f, 9.5f, 9f, 13f), Melt);
        for (int k = 0; k < 3; k++) { float x = 5f + k * 6f; int i = k; c.Shape(p => Box(p, x, 7f, x + 5f, 10.5f), Steel); c.Shape(p => Box(p, x + 1f, 8.8f, x + 4f, 10.8f), i == 0 ? Melt : i == 1 ? C(0.9f, 0.35f, 0.1f) : C(0.75f, 0.43f, 0.26f)); }
        return c.Bake();
    }

    /// Trough: a tall-walled channel with liquid showing over the wall.
    static Texture2D MakeTrough(bool diag)
    {
        var c = new Canvas();
        float K(Vector2 p) => diag ? p.y - (p.x - 12f) * 0.75f : p.y;
        float Band(Vector2 p, float x0, float y0, float x1, float y1) { p.y = K(p); return Box(p, x0, y0, x1, y1); }
        c.Shape(p => Band(p, 1.5f, 12f, 22.5f, 16.5f), Melt);
        c.Shape(p => Band(p, 1f, 7f, 23f, 14f), p => Mathf.Repeat(p.x, 7f) < 1f ? RockDark : Rock);
        c.Shape(p => Band(p, 1f, 5f, 23f, 7f), RockDark);
        return c.Bake();
    }

    static Texture2D MakeCoin()
    {
        var c = new Canvas();
        c.Shape(p => Circle(p, new Vector2(12f, 12f), 9.5f), C(0.86f, 0.60f, 0.10f));
        c.Shape(p => Circle(p, new Vector2(12f, 12f), 7f), C(1f, 0.82f, 0.28f));
        c.Shape(p => Box(p, 10.6f, 7.5f, 13.4f, 16.5f), C(0.80f, 0.54f, 0.08f));
        return c.Bake();
    }

    static Texture2D MakeDrill()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 6f, 16f, 18f, 20f), RockDark);                                          // goods in the bowl
        c.Shape(p => Mathf.Min(Box(p, 4f, 3f, 6.5f, 23f), Mathf.Min(Box(p, 17.5f, 3f, 20f, 23f), Box(p, 4f, 13.5f, 20f, 16f))), Wood);   // legs and bowl
        c.Shape(p => Seg(p, new Vector2(12f, 13.5f), new Vector2(12f, 8f), 0.45f), Rope);          // cable
        c.Shape(p => Box(p, 8.5f, 3.5f, 15.5f, 8f), Hazard);                                       // head
        c.Shape(p => Poly(p, new[] { new Vector2(8.5f, 3.6f), new Vector2(15.5f, 3.6f), new Vector2(12f, 0.4f) }), p => Mathf.Repeat(p.x - p.y, 2.4f) < 1.2f ? Steel : SteelDark);
        return c.Bake();
    }

    static Texture2D MakeConveyor(bool diagonal)
    {
        var c = new Canvas();
        Vector2 a = diagonal ? new Vector2(5f, 5f) : new Vector2(4f, 11f), b = diagonal ? new Vector2(19f, 17f) : new Vector2(20f, 11f);
        var dir = (b - a).normalized;
        c.Shape(p => Seg(p, a, b, 3.4f), p => Mathf.Repeat(Vector2.Dot(p - a, dir), 2.6f) < 0.8f ? WoodDark : Wood);
        for (int k = 0; k < 3; k++)
        {
            var rc = Vector2.Lerp(a, b, k / 2f);
            c.Shape(p => Circle(p, rc, 2.1f), p => (p - rc).magnitude < 0.8f ? WoodDark : Rope);   // log ends
        }
        var nrm = new Vector2(-dir.y, dir.x);
        for (int k = 0; k < 5; k++)   // cleats on top of the belt
        {
            var q = Vector2.Lerp(a, b, (k + 0.5f) / 5f) + nrm * 3.2f;
            c.Shape(p => Circle(p, q, 0.75f), WoodDark);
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
