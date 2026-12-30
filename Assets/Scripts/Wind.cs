using System;
using System.Collections.Generic;
using UnityEngine;

/// State of a wind turbine.
public class WindTurbine
{
    public float open = -1f;             // how free the air around its rotor is, 0..1; under 0: not looked at yet
    public bool roofed;                  // something solid over it, however high
    public float force;                  // share of WindWatts it could give now, 0..WindMost
    public float could, watts, load;     // W
    public float angle, turn;            // of the rotor, rad and rad/s
    public float nextLook;
}

/// Wind turbines: a base with cubes, a mast and a rotor on the back layer that nothing runs into. The wind is one for the
/// whole world, moves no air of the simulation and wanders by itself: mostly about 70 %, seldom under 30. Rain brings twice
/// as much. What a turbine gets of it depends on how high its hub is and on how far there is nothing solid around it: rays
/// from the hub look for that every few seconds.
public partial class MachineSystem
{
    public const int WindW = 12, WindH = 4, HubH = 48, BladeR = 21;     // cubes
    public const float WindWatts = 80f, WindMost = 1.5f, RainWind = 2f;
    const int WindSight = 60;                                           // cubes: farther off nothing takes the wind away
    const float WindEvery = 6f, GustSeconds = 8f, UnderRoof = 0.1f;

    public Func<bool> Raining = () => false;
    float windSeed, gust = 1f;           // gust: goes to RainWind while the cloud crosses the world

    /// The wind of a dry day, 0.1..1: noise of two paces, near enough to a bell curve around 0.7.
    public float WindNow => WindAt(GameClock.Now);
    public float WindAt(float t)
    {
        float n = 0.62f * Mathf.PerlinNoise(t / 47f, windSeed) + 0.38f * Mathf.PerlinNoise(windSeed, t / 13f);
        return Mathf.Clamp(0.7f + (n - 0.48f) * 1.5f, 0.1f, 1f);
    }

    public static Vector2Int HubOf(Vector2Int origin) => new Vector2Int(origin.x + WindW / 2, origin.y + HubH);
    /// More wind up high: at the hub's height over the plain, cubes.
    public static float HeightShare(int hubY) => Mathf.Clamp(0.85f + 0.15f * (hubY - ScenePresets.BaseSurface / 2) / 100f, 0.5f, 1.15f);

    // rays from the hub: degrees, weight
    static readonly (float a, float w)[] WindRays = { (0f, 3f), (180f, 3f), (20f, 2f), (160f, 2f), (-15f, 1f), (195f, 1f), (45f, 1f), (135f, 1f), (90f, 1f) };

    void UpdateWind(float dt)
    {
        gust = Mathf.MoveTowards(gust, Raining() ? RainWind : 1f, dt * (RainWind - 1f) / GustSeconds);
        float now = WindNow;
        foreach (var m in List)
        {
            var w = m.wind;
            if (w == null) continue;
            if (GameClock.Now >= w.nextLook) LookAround(m);
            w.force = m.site != null || m.Off || w.open < 0f ? 0f : Mathf.Min(Mathf.Clamp01(now * HeightShare(HubOf(m.origin).y) * w.open) * gust, WindMost);
            w.could = WindWatts * w.force;
            w.turn = Mathf.Lerp(w.turn, w.force <= 0.02f ? 0f : 0.35f + 1.5f * w.force, 1f - Mathf.Exp(-dt / 2f));
            w.angle = Mathf.Repeat(w.angle - w.turn * dt, 2f * Mathf.PI);
        }
    }

    void LookAround(Machine m)
    {
        var w = m.wind;
        w.nextLook = GameClock.Now + WindEvery + 0.13f * (m.origin.x & 15);
        var hub = HubOf(m.origin);
        var r = new RectInt(hub.x - WindSight, hub.y - 20, 2 * WindSight + 1, 20 + WindSight + 1);
        r.SetMinMax(Vector2Int.Max(r.min, Vector2Int.zero), Vector2Int.Min(r.max, new Vector2Int(FluidSim.CubesW, FluidSim.CubesH)));
        int was = gen;
        if (r.width <= 0 || r.height <= 0) { w.open = 0f; return; }
        sim.ReadBlock(r.x, r.y, r.width, r.height, (mats, _) =>
        {
            if (was != gen) return;
            float sum = 0f, all = 0f;
            foreach (var (a, k) in WindRays)
            {
                var d = new Vector2(Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad));
                float free = WindSight;
                for (int s = 0; s <= WindSight; s++)
                {
                    int x = Mathf.RoundToInt(hub.x + d.x * s) - r.x, y = Mathf.RoundToInt(hub.y + d.y * s) - r.y;
                    if (x < 0 || y < 0 || x >= r.width || y >= r.height) break;
                    if (mats[y * r.width + x] != 0) { free = s; break; }
                }
                sum += k * Mathf.Clamp01((free - BladeR * 0.5f) / (WindSight - BladeR * 0.5f));
                all += k;
            }
            w.open = sum / all * (w.roofed ? UnderRoof : 1f);
        });
        // a cave can be as wide as the sky
        int up = FluidSim.CubesH - hub.y;
        if (up > 0) sim.ReadBlock(hub.x, hub.y, 1, up, (mats, _) => { if (was == gen) w.roofed = Array.Exists(mats, q => q != 0); });
    }

    // ------------------------------------------------------------ looks
    static readonly Color Mast = new Color(0.80f, 0.85f, 0.90f, 1f), Blade = new Color(0.93f, 0.95f, 0.97f, 1f), Hub = new Color(0.55f, 0.62f, 0.72f, 1f);

    /// What of the machines stands on the back layer: masts and rotors.
    public void ToBack(List<BackLine> into, Rect view)
    {
        foreach (var m in List)
        {
            if (m.wind != null) WindToBack(into, view, m);
            if (m.forester != null) ForesterToBack(into, view, m);
            if (m.knife != null) CablesToBack(into, view, m);
        }
    }

    static void WindToBack(List<BackLine> into, Rect view, Machine m)
    {
        var foot = new Vector2(m.origin.x + WindW * 0.5f, m.origin.y + WindH - 1) * Cube;
        var hub = (Vector2)HubOf(m.origin) * Cube;
        float r = BladeR * Cube;
        if (!view.Overlaps(Rect.MinMaxRect(hub.x - r, foot.y, hub.x + r, hub.y + r))) return;
        const int Parts = 5;                // narrower and narrower
        for (int k = 0; k < Parts; k++) into.Add(new BackLine(Vector2.Lerp(foot, hub, k / (float)Parts), Vector2.Lerp(foot, hub, (k + 1f) / Parts), 4.6f - 0.45f * k, Mast, 4));
        for (int k = 0; k < 3; k++)
        {
            float a = m.wind.angle + k * 2f * Mathf.PI / 3f;
            var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            into.Add(new BackLine(hub, hub + d * r * 0.45f, 2.6f, Blade, 5));
            into.Add(new BackLine(hub + d * r * 0.4f, hub + d * r * 0.78f, 1.9f, Blade, 5));
            into.Add(new BackLine(hub + d * r * 0.74f, hub + d * r, 1.1f, Blade, 5));
        }
        into.Add(new BackLine(hub - new Vector2(1.6f, 0f), hub + new Vector2(1.6f, 0f), 3.4f, Hub, 6));
    }

    /// The base; `mast`: a ghost, which has nothing on the back layer.
    public static void DrawWindBase(Vector2Int origin, Color metal, float alpha, bool mast)
    {
        float x = origin.x * Cube, y = origin.y * Cube;
        Rect R(float x0, float y0, float x1, float y1) => Gfx.WorldRect(x + x0, y + y0, x + x1, y + y1);
        Color A(Color c, float k = 1f) => new Color(c.r * k, c.g * k, c.b * k, alpha);
        if (mast)
        {
            var foot = new Vector2(origin.x + WindW * 0.5f, origin.y + WindH) * Cube;
            var hub = (Vector2)HubOf(origin) * Cube;
            Gfx.WorldLine(foot, hub, 3f, new Color(Mast.r, Mast.g, Mast.b, alpha * 0.5f));
            for (int k = 0; k < 3; k++)
            {
                float a = Mathf.PI * (0.5f + k * 2f / 3f);
                Gfx.WorldLine(hub, hub + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * BladeR * Cube, 1.8f, new Color(Blade.r, Blade.g, Blade.b, alpha * 0.5f));
            }
        }
        const float W = WindW * Cube;
        Gfx.Fill(R(0f, 0f, W, 4f), A(new Color(0.42f, 0.48f, 0.56f)));
        Gfx.Fill(R(0f, 3.3f, W, 4f), A(new Color(0.66f, 0.72f, 0.80f)));
        Gfx.Fill(R(6f, 4f, W - 6f, 8f), A(metal));
        Gfx.Fill(R(6f, 7.3f, W - 6f, 8f), A(metal, 1.18f));
        Gfx.Fill(R(10.4f, 4f, 13.6f, 8f), A(metal, 0.8f));
        foreach (float b in new[] { 1.6f, 4f, W - 4.6f, W - 2.2f }) Gfx.Fill(R(b, 1.2f, b + 0.7f, 1.9f), A(new Color(0.16f, 0.19f, 0.25f)));
        Gfx.Fill(R(7f, 4.9f, 9.4f, 6.6f), A(new Color(0.10f, 0.13f, 0.19f)));
    }

    void DrawWind(Machine m)
    {
        var all = Gfx.WorldRect(m.origin.x * Cube, m.origin.y * Cube, (m.origin.x + WindW) * Cube, (m.origin.y + WindH) * Cube);
        if (Event.current.type != EventType.Repaint || all.xMax < 0 || all.x > Screen.width || all.yMax < 0 || all.y > Screen.height) return;
        DrawWindBase(m.origin, MatColor(m.mat), 1f, false);
        // the lamp glows as the current it gives
        float x = m.origin.x * Cube, y = m.origin.y * Cube, on = Mathf.Clamp01(m.wind.watts / WindWatts);
        Gfx.Fill(Gfx.WorldRect(x + 7.3f, y + 5.2f, x + 7.3f + 1.8f * Mathf.Clamp01(m.wind.force), y + 6.3f), Color.Lerp(new Color(0.36f, 0.72f, 0.95f), new Color(1f, 0.83f, 0.3f), on));
    }

    public string WindStatus(Machine m)
    {
        var w = m.wind;
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        if (m.Off) return "Остановлен сигналом";
        if (w.open < 0f) return "Раскручивается";
        string s = $"Ветер {WindNow * 100f:0} %{(gust > 1.05f ? $", в дождь ×{gust:0.0}" : "")}: может дать {PowerSystem.Watts(w.could)}";
        if (w.roofed) return s + "\n<color=#ffc060>Над ним крыша или порода: ветра почти нет</color>";
        return s + (w.open < 0.7f ? $"\n<color=#ffc060>Ветер заслоняют стены или холмы: доходит {w.open * 100f:0} %</color>" : "\n<color=#aaa>Вокруг просторно</color>");
    }

    void WindPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var r = PanelRect(m, 380f, 150f);
        var n = Current?.NetOf(m);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), "<b>Ветряк</b>", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 38), WindStatus(m), small);
        GUI.Label(new Rect(r.x + 10, r.y + 68, r.width - 20, 38), $"Сейчас отдаёт <b>{PowerSystem.Watts(m.wind.watts)}</b>, на этой высоте ветер ×{HeightShare(HubOf(m.origin).y):0.00}\n"
            + (n == null ? "<color=#ffc060>Не подключён: Электрика → Провод</color>" : $"Сеть: {PowerSystem.About(n)}"), small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
