using System;
using System.Collections.Generic;
using UnityEngine;

/// Lamps light up caves (SightK, LampK) and warm what is around them a little (LampHeatK). A lamp hangs on the back wall: it
/// has no cubes, liquids, belts and goods pass in front of it. It burns the thing it was built from and takes the next piece
/// from the storages by itself; if they have none it goes out and turns into a building site that waits for one.
public partial class LampSystem
{
    /// What a lamp can burn: the body's material in the catalogue, how long a piece lasts, how far it shines (cubes of air).
    public class Fuel { public int mat, seconds; public float reach; public string on, none; }
    public static readonly Fuel[] Fuels =
    {
        new Fuel { mat = Mat.Wood, seconds = 3600, reach = 15f, on = "на бревне", none = "брёвен" },
        new Fuel { mat = Mat.Coal, seconds = 5 * 3600, reach = 22f, on = "на угле", none = "угля" },
    };
    public static Fuel FuelOf(int mat) => Array.Find(Fuels, f => f.mat == mat) ?? Fuels[0];

    public class Lamp
    {
        public Vector2Int pos;          // bottom left cube
        public int mat;
        public float left;              // seconds of the piece that burns
        public Site site;               // out: waits for fuel
        public bool off;                // switched off by a signal: keeps its fuel
        public bool Lit => site == null && !off;
        public Fuel Fuel => FuelOf(mat);
        public RectInt Rect => new RectInt(pos, new Vector2Int(Side, Side));
        public Vector2 Center => ((Vector2)pos + Vector2.one * (Side * 0.5f)) * FluidSim.Cube;
        public string Left => $"осталось {Span(left)}";
    }

    public const int Side = 2;          // cubes
    const int AsksPerTick = 10;         // lamps that look for fuel in one tick: a hundred may run dry at once
    public const float Heat = 60f, HeatCap = 90f;       // heat a second of a lamp, and the temperature it stops at: it dries things and boils nothing

    public readonly List<Lamp> List = new List<Lamp>();
    readonly FluidSim sim;
    readonly MachineSystem machines;
    readonly ConstructionSystem sites;
    readonly Vector4[] upload = new Vector4[FluidSim.MaxSpots];
    readonly List<Vector4> eyes = new List<Vector4>();
    int rods;
    public Func<bool> Free = () => false;
    public float Rate = 1f;             // tests: burns this many times faster
    int tick;

    public LampSystem(FluidSim sim, MachineSystem machines, ConstructionSystem sites) { this.sim = sim; this.machines = machines; this.sites = sites; }

    public void Clear() { List.Clear(); Changed(); }

    public Lamp At(Vector2 world) { var q = BuildUI.CubeAt(world); return List.Find(l => l.Rect.Contains(q)); }
    public bool Overlaps(RectInt r) => List.Exists(l => l.Rect.Overlaps(r));

    public Lamp Add(Vector2Int pos, int mat, float left = -1f)
    {
        if (List.Count >= FluidSim.MaxLamps) return null;
        var l = new Lamp { pos = pos, mat = mat };
        l.left = left < 0f ? l.Fuel.seconds : left;
        List.Add(l);
        Changed();
        return l;
    }

    public void Remove(Lamp l)
    {
        if (!List.Remove(l)) return;
        if (l.site != null) sites.List.Remove(l.site);
        Changed();
    }

    /// Burns something else from now on; what was burning is lost.
    public void Rebuild(Lamp l, int mat)
    {
        if (l.site != null) sites.List.Remove(l.site);
        l.site = null;
        l.mat = mat;
        l.left = l.Fuel.seconds;
        Changed();
    }

    public void Update(float dt)
    {
        if (rods != machines.RodsDown + 10000 * machines.FlamesLit) Changed(false);
        int asks = 0;
        bool report = ++tick % 30 == 0;
        for (int i = List.Count - 1; i >= 0; i--)
        {
            var l = List[i];
            if (l.site != null && report) Alerts.Trouble(Alerts.Kind.Lamp, Alerts.Level.Yellow, $"Лампа погасла: на складах нет {l.Fuel.none}", Alerts.Spot(l.Center, 6f));
            if (!l.Lit || (l.left -= dt * Rate) > 0f || asks >= AsksPerTick) continue;
            asks++;
            if (Free() || machines.TakeFromStorages(MaterialDB.ItemOf[l.mat], 1) > 0) l.left += l.Fuel.seconds;
            else GoOut(l);
        }
    }

    public void GoOut(Lamp l)
    {
        l.left = 0f;
        var s = new Site { name = "Лампа", item = MaterialDB.ItemOf[l.mat], need = 1, cubes = l.Rect, cell = (x, y) => true, behind = true, replaces = true, spill = l.Center };
        s.alive = () => l.site == s;
        s.finish = () => { l.site = null; l.left = l.Fuel.seconds; Changed(); };
        s.cancel = () => { if (List.Remove(l)) Changed(); };
        l.site = s;
        sites.List.Add(s);
        Changed();
    }

    /// By a signal.
    public void Switch(Lamp l, bool on) { if (l.off == !on) return; l.off = !on; Changed(); }

    void Changed(bool now = true)
    {
        int n = 0;
        foreach (var l in List) if (l.Lit) upload[n++] = new Vector4(l.pos.x, l.pos.y, l.Fuel.reach, Heat);
        rods = machines.RodsDown + 10000 * (machines.FlamesLit + 100 * machines.ArcsLit);
        eyes.Clear();
        if (rods > 0) { machines.FlameEyes(eyes); machines.RodEyes(eyes); }
        for (int i = 0; i < eyes.Count && n < upload.Length; i++) upload[n++] = eyes[i];
        sim.SetLamps(upload, n, now);
    }

    /// Hours and minutes, short.
    public static string Span(float seconds)
    {
        int m = Mathf.CeilToInt(seconds / 60f);
        return seconds < 60f ? $"{Mathf.CeilToInt(seconds)} с" : m < 60 ? $"{m} мин" : m % 60 == 0 ? $"{m / 60} ч" : $"{m / 60} ч {m % 60} мин";
    }

    // ------------------------------------------------------------ drawing (OnGUI, after Gfx.SetView)
    public static void DrawAt(Vector2Int pos, int mat, bool lit, float left, float alpha = 1f)
    {
        var r = Gfx.CubeRect(pos.x, pos.y, Side);
        if (r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height) return;
        var was = GUI.color;
        if (lit)
        {
            // the flame: two noises, so no two lamps flicker together
            float seed = pos.x * 0.37f + pos.y * 0.71f, a = Mathf.PerlinNoise(GameClock.Look * 5f, seed), b = Mathf.PerlinNoise(seed, GameClock.Look * 9f);
            var glow = FuelOf(mat).reach > 18f ? new Color(1f, 0.86f, 0.45f) : new Color(1f, 0.66f, 0.26f);
            float w = r.width * (0.30f + 0.08f * a), h = r.height * (0.40f + 0.16f * b);
            GUI.color = new Color(1f, 1f, 1f, alpha);
            Gfx.Fill(new Rect(r.x + r.width * 0.22f, r.y + r.height * 0.24f, r.width * 0.56f, r.height * 0.56f), new Color(glow.r, glow.g * 0.8f, glow.b * 0.6f, 0.55f * alpha));
            Gfx.Fill(new Rect(r.center.x - w * 0.5f, r.y + r.height * 0.78f - h, w, h), new Color(glow.r, glow.g, glow.b, alpha));
        }
        GUI.color = new Color(1f, 1f, 1f, alpha);
        GUI.DrawTexture(r, ToolIcons.LampFrame);
        GUI.color = was;
        if (!lit || Gfx.Ppc < 3f) return;
        float t = Mathf.Max(1f, Gfx.Ppc * 0.3f);
        Gfx.Fill(new Rect(r.x + r.width * 0.2f, r.yMax - t * 1.6f, r.width * 0.6f, t), new Color(0f, 0f, 0f, 0.7f * alpha));
        Gfx.Fill(new Rect(r.x + r.width * 0.2f, r.yMax - t * 1.6f, r.width * 0.6f * Mathf.Clamp01(left / FuelOf(mat).seconds), t), new Color(1f, 0.8f, 0.3f, alpha));
    }

    public void Draw(Lamp hover)
    {
        if (Event.current.type != EventType.Repaint) return;
        foreach (var l in List)
        {
            DrawAt(l.pos, l.mat, l.Lit, l.left);
            if (l == hover) Gfx.Frame(Gfx.CubeRect(l.pos.x, l.pos.y, Side), new Color(1f, 0.8f, 0.35f, 0.9f), 2f);
        }
    }
}
