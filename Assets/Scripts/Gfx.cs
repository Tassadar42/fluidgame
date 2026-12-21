using System.Collections.Generic;
using UnityEngine;

/// Immediate-mode drawing helpers for OnGUI overlays in world space (y up) and screen space (GUI, y down),
/// plus small debris particles flying off hit blocks.
public static class Gfx
{
    public static Vector2 Cam;      // world position of the screen's bottom-left corner
    public static float Ppc = 1f;   // pixels per world unit

    public static void SetView(Vector2 camPos, float ppc) { Cam = camPos; Ppc = ppc; }

    public static Vector2 ToGui(Vector2 w) => new Vector2((w.x - Cam.x) * Ppc, Screen.height - (w.y - Cam.y) * Ppc);

    /// World rectangle (x0, y0 bottom-left) to a GUI rect.
    public static Rect WorldRect(float x0, float y0, float x1, float y1)
    {
        var a = ToGui(new Vector2(x0, y1));
        return new Rect(a.x, a.y, (x1 - x0) * Ppc, (y1 - y0) * Ppc);
    }

    public static Rect CubeRect(int cx, int cy, int n = 1) =>
        WorldRect(cx * FluidSim.Cube, cy * FluidSim.Cube, (cx + n) * FluidSim.Cube, (cy + n) * FluidSim.Cube);

    public static void Fill(Rect r, Color c)
    {
        var prev = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = prev;
    }

    public static void Frame(Rect r, Color c, float t = 1f)
    {
        Fill(new Rect(r.x, r.y, r.width, t), c);
        Fill(new Rect(r.x, r.yMax - t, r.width, t), c);
        Fill(new Rect(r.x, r.y, t, r.height), c);
        Fill(new Rect(r.xMax - t, r.y, t, r.height), c);
    }

    /// Line between two GUI points.
    public static void Line(Vector2 a, Vector2 b, float width, Color c)
    {
        var d = b - a;
        float len = d.magnitude;
        if (len < 0.01f) return;
        var m = GUI.matrix;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
        Fill(new Rect(a.x, a.y - width * 0.5f, len, width), c);
        GUI.matrix = m;
    }

    public static void WorldLine(Vector2 a, Vector2 b, float widthUnits, Color c) =>
        Line(ToGui(a), ToGui(b), Mathf.Max(1f, widthUnits * Ppc), c);

    public static Color Shade(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

    // ------------------------------------------------------------ debris
    struct Bit { public Vector2 p, v; public Color c; public float life, size; }
    static readonly List<Bit> bits = new List<Bit>();

    /// Chips flying off a hit point (world units).
    public static void Debris(Vector2 world, Color c, int n, float speed = 22f)
    {
        for (int i = 0; i < n && bits.Count < 400; i++)
        {
            float a = Random.Range(0.15f, 2.99f);
            float s = speed * Random.Range(0.4f, 1.1f);
            var col = Color.Lerp(c, Color.black, Random.Range(0f, 0.35f));
            col.a = 1f;
            bits.Add(new Bit { p = world, v = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * s, c = col, life = Random.Range(0.35f, 0.7f), size = Random.Range(0.4f, 0.9f) });
        }
    }

    public static void UpdateDebris(float dt)
    {
        for (int i = bits.Count - 1; i >= 0; i--)
        {
            var b = bits[i];
            b.life -= dt;
            if (b.life <= 0) { bits.RemoveAt(i); continue; }
            b.v.y -= 70f * dt;
            b.p += b.v * dt;
            bits[i] = b;
        }
    }

    public static void DrawDebris()
    {
        foreach (var b in bits)
        {
            var g = ToGui(b.p);
            float s = Mathf.Max(2f, b.size * Ppc);
            var c = b.c;
            c.a = Mathf.Clamp01(b.life * 4f);
            Fill(new Rect(g.x - s * 0.5f, g.y - s * 0.5f, s, s), c);
        }
    }
}
