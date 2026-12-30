// The first ground radar: a column of ground open to the sight. Switched off, not removed: the author may come back to it.
// To get it: define OLD_RADAR and take out OreRadar.cs, OreRadarTest.cs and the list of ores in Hud.cs.
#if OLD_RADAR
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// Part of PlayerTools: the ground radar. A click sends an eye down from that place to the very bottom of the world; it opens
/// a column of ground to the sight (SightK, Scans) and touches nothing. The column stays open for a while, then it is dark
/// again. What it met goes into the log. The upgrade makes the column wider and the next one ready sooner.
public partial class PlayerTools
{
    public class Scan
    {
        public int x0, x1, top;         // cubes: columns x0..x1, the highest open cube
        public float low;               // where the eye is
        public float left = Keeps;      // s the column stays open once the eye is at the bottom
        public string found;            // null: not known yet
    }

    static readonly int[] Widths = { 0, 5, 9, 13, 19, 25 };      // cubes, by level
    public const int RadarLevels = 5;
    const float EyeSpeed = 45f, Keeps = 60f;                     // cubes a second; s
    public readonly List<Scan> Scans = new List<Scan>();
    float radarWait;                    // s of the world until the next one
    readonly Vector4[] openings = new Vector4[FluidSim.MaxScans];

    public static int RadarWidth(int level) => Widths[level];
    public static float RadarRest(int level) => Mathf.Max(10f, 70f - 10f * level);
    public int RadarLevel => Ups.Level("radar") > 0 ? Ups.Level("radar") : Free() ? RadarLevels : 0;
    /// Seconds until it is ready, and its share of the whole rest.
    public float RadarWait => radarWait;
    public float RadarShare => RadarLevel == 0 ? 0f : Mathf.Clamp01(radarWait / RadarRest(RadarLevel));

    (int x0, int x1) RadarColumns(Vector2 world)
    {
        int w = Widths[RadarLevel], x = Mathf.Clamp(Mathf.FloorToInt(world.x / Cube) - w / 2, 0, FluidSim.CubesW - w);
        return (x, x + w - 1);
    }

    void SendRadar(Vector2 world)
    {
        if (radarWait > 0f) { Flash($"Георадар ещё не готов: {Mathf.CeilToInt(radarWait)} с"); return; }
        var (x0, x1) = RadarColumns(world);
        // from the sky it would only lose time on its way to the ground
        int ground = 0;
        if (ScenePresets.World != null) for (int x = x0; x <= x1; x++) ground = Mathf.Max(ground, ScenePresets.World.top[x] + 8);
        int top = Mathf.Clamp(Mathf.FloorToInt(world.y / Cube), 1, FluidSim.CubesH - 1);
        if (ground > 0) top = Mathf.Min(top, ground);
        if (Scans.Count == FluidSim.MaxScans) Scans.RemoveAt(0);
        var s = new Scan { x0 = x0, x1 = x1, top = top, low = top };
        Scans.Add(s);
        radarWait = RadarRest(RadarLevel);
        audio.Play(GameAudio.Sfx.Radar, 0.8f);
        sim.ReadBlock(x0, 0, x1 - x0 + 1, top + 1, (mats, flags) => s.found = Finds(s, mats, flags), () => s.found = "");
    }

    /// Ores, rocks with a liquid and lava, each with how deep it begins.
    static string Finds(Scan s, uint[] mats, uint[] flags)
    {
        var cfg = WorldConfig.Current;
        var worth = new HashSet<int>(cfg.ores.Select(o => o.mat).Concat(cfg.deposits.Select(d => d.mat)));
        int w = s.x1 - s.x0 + 1;
        var first = new Dictionary<int, int>();
        for (int y = s.top; y >= 0; y--)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x, m = (int)mats[i];
                uint hot = ScenePresets.World?.hot[s.x0 + x] ?? 0u;
                if (m == 0 && hot != 0u && y >= (hot & 0xFFFFu) && y < hot >> 16 && (flags[i] & FluidSim.BlockWet) != 0) m = Mat.Lava;
                else if (!worth.Contains(m) || (flags[i] & 1u) != 0) continue;      // 1: built by the player
                if (!first.ContainsKey(m)) first[m] = (ScenePresets.World?.top[s.x0 + x] ?? s.top) - y;
            }
        // the log has two short lines for it
        string all = "";
        foreach (var f in first.OrderBy(f => f.Value))
        {
            string one = $"{MaterialDB.Names[f.Key].ToLowerInvariant()} {Mathf.Max(0, f.Value)}";
            if (all.Length + one.Length > 50) return all + " кубов вниз и другое";
            all += (all == "" ? "" : ", ") + one;
        }
        return all == "" ? "" : all + " кубов вниз";
    }

    public void TestRadarReady() => radarWait = 0f;

    void StepRadar(float dt)
    {
        radarWait = Mathf.Max(0f, radarWait - dt);
        bool moved = false;
        for (int i = Scans.Count - 1; i >= 0; i--)
        {
            var s = Scans[i];
            if (s.low > 0f) { s.low = Mathf.Max(0f, s.low - EyeSpeed * dt); moved = true; continue; }
            if (s.left == Keeps && s.found != null)
                Alerts.Tell(Alerts.Kind.Radar, Alerts.Level.White, s.found == "" ? "Георадар: ни руды, ни жидкостей" : $"Георадар: {s.found}",
                    new Rect(s.x0 * Cube, (s.top - 40) * Cube, (s.x1 - s.x0 + 1) * Cube, 40 * Cube), "radar", true);
            if (s.found != null) s.left -= dt;
            if (s.left <= 0f) { Scans.RemoveAt(i); moved = true; }
        }
        if (moved) ShowScans();
    }

    void ShowScans()
    {
        for (int i = 0; i < Scans.Count; i++) openings[i] = new Vector4(Scans[i].x0, Scans[i].x1 + 1, Scans[i].low, Scans[i].top + 1);
        sim.SetScans(openings, Scans.Count);
    }

    static readonly Color Ray = new Color(0.45f, 0.95f, 0.85f);

    void DrawRadar()
    {
        foreach (var s in Scans)
        {
            float fade = Mathf.Clamp01(s.left / 5f);
            var r = Gfx.WorldRect(s.x0 * Cube, s.low * Cube, (s.x1 + 1) * Cube, (s.top + 1) * Cube);
            Gfx.Fill(new Rect(r.x - 1f, r.y, 1f, r.height), new Color(Ray.r, Ray.g, Ray.b, 0.35f * fade));
            Gfx.Fill(new Rect(r.xMax, r.y, 1f, r.height), new Color(Ray.r, Ray.g, Ray.b, 0.35f * fade));
            if (s.low <= 0f) continue;
            // the eye, and its light on the ground it is just passing
            float t = Mathf.Max(2f, Gfx.Ppc * 0.6f), size = Mathf.Clamp(5f * Cube * Gfx.Ppc, 18f, 40f);
            for (int k = 0; k < 6; k++) Gfx.Fill(new Rect(r.x, r.yMax - (k + 1) * t * 2f, r.width, t * 2f), new Color(Ray.r, Ray.g, Ray.b, 0.30f - 0.05f * k));
            Gfx.Fill(new Rect(r.x, r.yMax - t, r.width, t), new Color(0.85f, 1f, 0.97f, 0.9f));
            GUI.DrawTexture(new Rect(r.center.x - size * 0.5f, r.yMax - size * 0.5f, size, size), ToolIcons.RadarEye);
        }
        if (overUI || Current != Tool.Radar) return;
        var (x0, x1) = RadarColumns(mouseWorld);
        bool ready = radarWait <= 0f;
        var c = ready ? Ray : new Color(0.75f, 0.75f, 0.75f);
        var at = Gfx.WorldRect(x0 * Cube, 0f, (x1 + 1) * Cube, mouseWorld.y);
        Gfx.Fill(at, new Color(c.r, c.g, c.b, ready ? 0.13f : 0.07f));
        Gfx.Fill(new Rect(at.x, at.y, 1.5f, at.height), new Color(c.r, c.g, c.b, 0.8f));
        Gfx.Fill(new Rect(at.xMax - 1.5f, at.y, 1.5f, at.height), new Color(c.r, c.g, c.b, 0.8f));
        Gfx.Fill(new Rect(at.x, at.y, at.width, 1.5f), new Color(c.r, c.g, c.b, 0.8f));
    }
}
#endif
