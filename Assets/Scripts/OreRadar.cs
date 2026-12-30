using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// Part of PlayerTools: the ground radar. The player picks an ore or a liquid from the list beside the tools (Hud) and clicks:
/// for a while two lines from that place point at the nearest vein of it and at the nearest rich one. Only what the world was
/// made with and what still lies in the ground counts, never ore on a belt or in a smelter. A line says where, not how far:
/// two of them from different places do. Every upgrade adds one thing to look for. The first radar is in Radar.cs, switched off.
public partial class PlayerTools
{
    /// Something to look for: the rock it is in, or the liquid itself (lava).
    public class Sought { public int mat; public string name, item; }

    /// In the order the upgrades open them, which is the order the game needs them in.
    public static readonly Sought[] Ores =
    {
        new Sought { mat = Mat.Copper, name = "Медь", item = "медная жила" },
        new Sought { mat = Mat.IronVein, name = "Железо", item = "железная жила" },
        new Sought { mat = Mat.Coal, name = "Уголь", item = "угольный пласт" },
        new Sought { mat = Mat.WaterSand, name = "Вода", item = "подземная вода" },
        new Sought { mat = Mat.GoldVein, name = "Золото", item = "золотая жила" },
        new Sought { mat = Mat.Lava, name = "Лава", item = "озеро лавы" },
        new Sought { mat = Mat.BauxiteVein, name = "Бокситы", item = "бокситовая жила" },
        new Sought { mat = Mat.OilRock, name = "Нефть", item = "нефтяной пласт" },
        new Sought { mat = Mat.UraniumVein, name = "Уран", item = "урановая жила" },
    };

    /// What one click has found: where the lines go (world units), null while it is looked for or if there is none.
    public class Reading
    {
        public Vector2 from;
        public Sought ore;
        public Vector2? near, rich;
        public int asked;               // searches still under way
        public float left = Keeps;
        public bool HasRich => ore.mat != Mat.Lava && ore.mat != Mat.WaterSand && ore.mat != Mat.OilRock;
    }

    const float Keeps = 10f, Fades = 1.5f;          // s the lines stay
    const float RayLong = 60f, RayFaint = 420f;     // cubes: the bright part of a line, all of it
    const int Around = 40, LeastLeft = 6;           // cubes: half of the block that is looked through around a vein; fewer left of it is nothing
    public readonly List<Reading> Readings = new List<Reading>();
    float radarWait;                                // s of the world until the next click
    int picked;                                     // of Ores

    public static int RadarLevels => Ores.Length;
    public static float RadarRest(int level) => Mathf.Max(10f, 66f - 6f * level);
    public int RadarLevel => Ups.Level("radar") > 0 ? Ups.Level("radar") : Free() ? RadarLevels : 0;
    public float RadarWait => radarWait;
    public float RadarShare => RadarLevel == 0 ? 0f : Mathf.Clamp01(radarWait / RadarRest(RadarLevel));
    public int PickedOre { get => Mathf.Clamp(picked, 0, Mathf.Max(0, RadarLevel - 1)); set { if (value < RadarLevel) picked = value; } }
    public void TestRadarReady() => radarWait = 0f;

    void SendRadar(Vector2 world)
    {
        if (radarWait > 0f) { Flash($"Георадар ещё не готов: {Mathf.CeilToInt(radarWait)} с"); return; }
        if (ScenePresets.World == null || sim.OriginMats == null) return;
        var r = new Reading { from = world, ore = Ores[PickedOre] };
        Readings.Add(r);
        radarWait = RadarRest(RadarLevel);
        audio.Play(GameAudio.Sfx.Radar, 0.8f);
        var all = Places(r.ore.mat).OrderBy(p => (p.at - world).sqrMagnitude).ToList();
        Search(r, all.Where(p => !p.rich).Select(p => p.at).ToList(), 0, at => r.near = at);
        if (r.HasRich) Search(r, all.Where(p => p.rich).Select(p => p.at).ToList(), 0, at => r.rich = at);
    }

    /// The middles of all deposits of it the world was made with, world units.
    static IEnumerable<(Vector2 at, bool rich)> Places(int mat)
    {
        var world = ScenePresets.World;
        if (mat == Mat.Lava)
        {
            // the pools are not in the saves, the columns the deep keeps hot are
            for (int x = 0; x < world.hot.Length; x++)
            {
                if (world.hot[x] == 0u) continue;
                int x0 = x;
                while (x + 1 < world.hot.Length && world.hot[x + 1] != 0u) x++;
                uint mid = world.hot[(x0 + x) / 2];
                yield return (new Vector2((x0 + x + 1) * 0.5f, ((mid & 0xFFFFu) + (mid >> 16)) * 0.5f) * Cube, false);
            }
            yield break;
        }
        foreach (var v in world.Veins) if (v.mat == mat) yield return (((Vector2)v.at + Vector2.one * 0.5f) * Cube, v.rich);
        foreach (var d in world.DepositList) if (d.mat == mat) yield return (((Vector2)d.at + Vector2.one * 0.5f) * Cube, false);
    }

    /// The first of them that has not been dug out: one block of cubes is read back after the other.
    void Search(Reading r, List<Vector2> places, int k, Action<Vector2> found)
    {
        if (k == 0) r.asked++;
        if (k >= places.Count) { r.asked--; return; }
        var at = places[k];
        int x0 = Mathf.Clamp(Mathf.FloorToInt(at.x / Cube) - Around, 0, FluidSim.CubesW - 2 * Around), y0 = Mathf.Clamp(Mathf.FloorToInt(at.y / Cube) - Around, 0, FluidSim.CubesH - 2 * Around);
        sim.ReadBlock(x0, y0, 2 * Around, 2 * Around, (mats, flags) =>
        {
            int left = 0;
            var sum = Vector2.zero;
            for (int i = 0; i < mats.Length; i++)
            {
                int x = x0 + i % (2 * Around), y = y0 + i / (2 * Around);
                uint hot = ScenePresets.World.hot[x];
                bool here = r.ore.mat == Mat.Lava
                    ? hot != 0u && y >= (hot & 0xFFFFu) && y < hot >> 16 && mats[i] == 0 && (flags[i] & FluidSim.BlockWet) != 0
                    : mats[i] == r.ore.mat && sim.OriginMats[y * FluidSim.CubesW + x] == mats[i] && (flags[i] & (uint)BuildCatalog.FlagBuilt) == 0;
                if (here) { left++; sum += new Vector2(x + 0.5f, y + 0.5f); }
            }
            if (left < LeastLeft) { Search(r, places, k + 1, found); return; }
            found(at);
            r.asked--;
        }, () => r.asked--);
    }

    void StepRadar(float dt)
    {
        radarWait = Mathf.Max(0f, radarWait - dt);
        for (int i = Readings.Count - 1; i >= 0; i--)
        {
            var r = Readings[i];
            if (r.asked > 0) continue;
            if (r.left == Keeps) Alerts.Tell(Alerts.Kind.Radar, Alerts.Level.White, Words(r), new Rect(r.from - Vector2.one * 20f, Vector2.one * 40f), "radar", true);
            r.left -= dt;
            if (r.left <= 0f) Readings.RemoveAt(i);
        }
    }

    static string Words(Reading r)
    {
        if (r.near == null && r.rich == null) return $"Георадар, {r.ore.name.ToLowerInvariant()}: в земле больше нет";
        string near = r.near == null ? "обычных нет" : Way(r.near.Value - r.from);
        if (!r.HasRich) return $"Георадар, {r.ore.item}: {near}";
        return $"Георадар, {r.ore.name.ToLowerInvariant()}: {near}; богатая жила — {(r.rich == null ? "нет" : Way(r.rich.Value - r.from))}";
    }

    static readonly string[] Ways = { "вправо", "вправо и вверх", "вверх", "влево и вверх", "влево", "влево и вниз", "вниз", "вправо и вниз" };
    static string Way(Vector2 d) => Ways[Mathf.RoundToInt(Mathf.Atan2(d.y, d.x) / (Mathf.PI / 4f) + 8f) % 8];

    static readonly Color RadarRay = new Color(0.45f, 0.95f, 0.85f), RichRay = new Color(1f, 0.78f, 0.22f);

    void DrawRadar()
    {
        foreach (var r in Readings)
        {
            float fade = Mathf.Clamp01(r.left / Fades), age = Keeps - r.left;
            if (r.near is Vector2 a) DrawRay(r.from, a, RadarRay, age, fade, r.HasRich ? "обычная" : r.ore.item);
            if (r.rich is Vector2 b) DrawRay(r.from, b, RichRay, age, fade, "богатая");
            for (int k = 0; k < 2; k++)
            {
                float t = Mathf.Repeat(GameClock.Look * 0.8f + k * 0.5f, 1f);
                Gfx.Ring(r.from, 1.5f + 7f * t, 0.5f, new Color(RadarRay.r, RadarRay.g, RadarRay.b, (1f - t) * 0.7f * (r.asked > 0 ? 1f : fade)));
            }
        }
    }

    static GUIStyle rayStyle;

    /// Always as long, whatever the way: how far it is, it does not tell.
    static void DrawRay(Vector2 from, Vector2 to, Color c, float age, float fade, string word)
    {
        var way = (to - from).normalized;
        float grown = Mathf.Clamp01(age / 0.6f), bright = RayLong * Cube * grown, px = Mathf.Max(3f, 1.2f * Gfx.Ppc);
        // dashes that get fainter beyond the bright part
        for (float s = RayLong; s < RayFaint * grown; s += 8f)
            Gfx.Line(Gfx.ToGui(from + way * s * Cube), Gfx.ToGui(from + way * (s + 4f) * Cube), Mathf.Max(1.5f, px * 0.4f), new Color(c.r, c.g, c.b, 0.55f * fade * (1f - s / RayFaint)));
        Vector2 a = Gfx.ToGui(from + way * 3f * Cube), b = Gfx.ToGui(from + way * bright);
        Gfx.Line(a, b, px + 3f, new Color(0f, 0f, 0f, 0.45f * fade));
        Gfx.Line(a, b, px, new Color(c.r, c.g, c.b, 0.95f * fade));
        var tip = Gfx.ToGui(from + way * bright);
        Vector2 dir = (b - a).normalized, side = new Vector2(-dir.y, dir.x);
        float size = Mathf.Max(12f, 6f * Gfx.Ppc);
        foreach (float k in new[] { 1f, -1f })
        {
            Gfx.Line(tip + dir * px * 0.4f, tip - dir * size + side * k * size * 0.6f, px + 3f, new Color(0f, 0f, 0f, 0.45f * fade));
            Gfx.Line(tip + dir * px * 0.4f, tip - dir * size + side * k * size * 0.6f, px, new Color(c.r, c.g, c.b, 0.95f * fade));
        }
        rayStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        var at = Vector2.Lerp(a, b, 0.55f);
        var box = new Rect(at.x - 52f, at.y - 10f, 104f, 20f);
        Gfx.Fill(new Rect(box.center.x - rayStyle.CalcSize(new GUIContent(word)).x * 0.5f - 4f, box.y, rayStyle.CalcSize(new GUIContent(word)).x + 8f, box.height), new Color(0.05f, 0.07f, 0.09f, 0.8f * fade));
        rayStyle.normal.textColor = new Color(c.r, c.g, c.b, fade);
        GUI.Label(box, word, rayStyle);
    }

    // ------------------------------------------------------------ the list
    public const float OreRowH = 28f, OreListW = 156f;
    public static float OreListH => Ores.Length * (OreRowH + 2f) + 32f;

    /// The things to look for, drawn by Hud beside the button of the radar. Returns the hover text of the row under the mouse.
    public string DrawOres(Rect r, GUIStyle caption)
    {
        string tip = null;
        Hud.Back(r);
        var text = new GUIStyle(caption) { alignment = TextAnchor.MiddleLeft, fontSize = 13 };
        GUI.Label(new Rect(r.x + 8f, r.y + 4f, r.width - 12f, 20f), "Что искать", text);
        for (int k = 0; k < Ores.Length; k++)
        {
            var o = Ores[k];
            var row = new Rect(r.x + 4f, r.y + 26f + k * (OreRowH + 2f), r.width - 8f, OreRowH);
            bool open = k < RadarLevel, on = open && k == PickedOre;
            var bg = GUI.backgroundColor;
            if (on) GUI.backgroundColor = new Color(1f, 0.8f, 0.35f);
            if (GUI.Button(row, GUIContent.none) && open) picked = k;
            GUI.backgroundColor = bg;
            if (on) Gfx.Frame(row, Ui.Gold, 2f);
            GUI.color = open ? Color.white : new Color(0.5f, 0.52f, 0.56f, 0.8f);
            GUI.DrawTexture(new Rect(row.x + 4f, row.y + 3f, 22f, 22f), ToolIcons.Item(o.mat));
            GUI.Label(new Rect(row.x + 32f, row.y, row.width - 56f, row.height), o.name, text);
            GUI.color = Color.white;
            if (!open) GUI.DrawTexture(new Rect(row.xMax - 22f, row.y + 6f, 16f, 16f), ToolIcons.Lock);
            if (row.Contains(Event.current.mousePosition))
                tip = open ? $"<b>{o.name}</b>\nКлик по миру покажет, в какой стороне ближайшая {o.item}{(o.mat == Mat.WaterSand || o.mat == Mat.Lava || o.mat == Mat.OilRock ? "" : " и ближайшая богатая")}. Линия видна {Keeps:0} с и не говорит, как далеко: кликните ещё раз из другого места, залежь там, где линии сходятся."
                    : $"<b>{o.name}</b>\n<color=#ffc060>Откроет {k + 1}-й уровень георадара в улучшениях (U).</color>";
        }
        return tip;
    }
}
