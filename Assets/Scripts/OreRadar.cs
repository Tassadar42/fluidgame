using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// Part of PlayerTools: the ground radar. The player picks an ore or a liquid from the list beside the tools (Hud) and clicks:
/// for a while two arrows from that place point at the nearest vein of it and at the nearest rich one. Only what the world was
/// made with and what still lies in the ground counts, never ore on a belt or in a smelter. An arrow is short and says where,
/// not how far, unless the vein is so near that it stops the arrow. Every upgrade adds one thing to look for. The first radar is in Radar.cs, switched off.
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
        public float nearStop, richStop;        // world units from the click to the first cube of it on that way
        public int asked;               // searches still under way
        public float left = Keeps;
        public bool hasRich;            // the world was made with rich veins of it (old worlds have rich coal, new ones do not)
    }

    const float Keeps = 10f, Fades = 1.5f;          // s the lines stay
    const float RayFull = 45f, RaySolid = RayFull * 0.5f, RayEnd = 0.25f;      // cubes: the longest arrow, its solid part; how much of it is seen at its tip
    const int Around = 40, AroundOil = 64, LeastLeft = 6;           // cubes: half of the block that is looked through around a vein; fewer left of it is nothing
    public readonly List<Reading> Readings = new List<Reading>();
    float radarWait;                                // s of the world until the next click
    int picked;                                     // of Ores

    public static int RadarLevels => Ores.Length;
    public static float RadarRest(int level) => Mathf.Max(10f, 67f - 7f * level);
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
        r.hasRich = HasRich(r.ore.mat);
        Search(r, all.Where(p => !p.rich).Select(p => p.at).ToList(), false, 0, (at, stop) => { r.near = at; r.nearStop = stop; });
        if (r.hasRich) Search(r, all.Where(p => p.rich).Select(p => p.at).ToList(), true, 0, (at, stop) => { r.rich = at; r.richStop = stop; });
    }

    static bool HasRich(int mat) => ScenePresets.World != null && ScenePresets.World.Veins.Exists(v => v.mat == mat && v.rich);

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
    /// `found` gets where to aim (its middle, or the nearest cube to that if there is no ore left on the way) and how far its first cube is.
    void Search(Reading r, List<Vector2> places, bool rich, int k, Action<Vector2, float> found)
    {
        if (k >= places.Count) return;
        r.asked++;
        var at = places[k];
        int side = 2 * (r.ore.mat == Mat.OilRock ? AroundOil : Around);
        int x0 = Mathf.Clamp(Mathf.FloorToInt(at.x / Cube) - side / 2, 0, FluidSim.CubesW - side), y0 = Mathf.Clamp(Mathf.FloorToInt(at.y / Cube) - side / 2, 0, FluidSim.CubesH - side);
        sim.ReadBlock(x0, y0, side, side, (mats, flags) =>
        {
            int left = 0;
            float stop = float.MaxValue, off = float.MaxValue;
            Vector2 way = (at - r.from).normalized, spare = at;
            for (int i = 0; i < mats.Length; i++)
            {
                int x = x0 + i % side, y = y0 + i / side;
                uint hot = ScenePresets.World.hot[x];
                bool here = r.ore.mat == Mat.Lava
                    ? hot != 0u && y >= (hot & 0xFFFFu) && y < hot >> 16 && mats[i] == 0 && (flags[i] & FluidSim.BlockWet) != 0
                    : mats[i] == r.ore.mat && sim.OriginMats[y * FluidSim.CubesW + x] == mats[i] && (flags[i] & (uint)BuildCatalog.FlagBuilt) == 0 && (flags[i] & FluidSim.FlagRich) != 0 == rich;
                if (!here) continue;
                left++;
                Vector2 q = new Vector2(x + 0.5f, y + 0.5f) * Cube, d = q - r.from;
                float along = Vector2.Dot(d, way);
                if (along > -Cube && Mathf.Abs(d.x * way.y - d.y * way.x) < 0.75f * Cube) stop = Mathf.Min(stop, Mathf.Max(0f, along - 0.5f * Cube));
                if ((q - at).sqrMagnitude < off) { off = (q - at).sqrMagnitude; spare = q; }
            }
            if (left < (rich ? 1 : LeastLeft)) { r.asked--; Search(r, places, rich, k + 1, found); return; }       // a rich vein is small and its last cube is still worth a drill
            if (stop == float.MaxValue) { at = spare; stop = Vector2.Distance(at, r.from); }
            found(at, stop);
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
        if (!r.hasRich) return $"Георадар, {r.ore.item}: {near}";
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
            if (r.near is Vector2 a) DrawRay(r.from, a, r.nearStop, RadarRay, age, fade, r.hasRich ? "обычная" : r.ore.item, r.rich);
            if (r.rich is Vector2 b) DrawRay(r.from, b, r.richStop, RichRay, age, fade, "богатая", r.near);
            for (int k = 0; k < 2; k++)
            {
                float t = Mathf.Repeat(GameClock.Look * 0.8f + k * 0.5f, 1f);
                Gfx.Ring(r.from, 1.5f + 7f * t, 0.5f, new Color(RadarRay.r, RadarRay.g, RadarRay.b, (1f - t) * 0.7f * (r.asked > 0 ? 1f : fade)));
            }
        }
    }

    static GUIStyle rayStyle;

    /// A dashed arrow, RayFull long at most: that far it only tells the way. A vein that is nearer stops it (`stop`, world units).
    /// The first half is solid, the rest gets fainter. `other`: the other arrow of this click, the word goes to the far side of it.
    static void DrawRay(Vector2 from, Vector2 to, float stop, Color c, float age, float fade, string word, Vector2? other)
    {
        const float Dash = 3.5f, Gap = 2.5f, Start = 3f;         // cubes
        var way = (to - from).normalized;
        float cube = Cube * Gfx.Ppc, px = Mathf.Max(3f, 1.2f * Gfx.Ppc), end = Mathf.Min(RayFull * Mathf.Clamp01(age / 0.6f), stop / Cube);
        if (stop < Start * Cube) { Gfx.Ring(from + way * stop, 2.5f * Cube, 0.8f, new Color(c.r, c.g, c.b, fade)); end = Start; }       // the click is on it
        float head = Mathf.Min(Mathf.Max(12f, 6f * Gfx.Ppc) / cube, end * 0.6f);
        float Alpha(float s) => fade * Mathf.Lerp(1f, RayEnd, (s - RaySolid) / (RayFull - RaySolid));
        void Stroke(Vector2 a, Vector2 b, float alpha)
        {
            Gfx.Line(a, b, px + 3f, new Color(0f, 0f, 0f, 0.45f * alpha));
            Gfx.Line(a, b, px, new Color(c.r, c.g, c.b, alpha));
        }
        Vector2 At(float s) => Gfx.ToGui(from + way * s * Cube);
        Vector2 dir = new Vector2(way.x, -way.y), side = new Vector2(-dir.y, dir.x);
        if (stop >= Start * Cube)
        {
            for (float s = Start; s < end - head * 0.6f; s += Dash + Gap) Stroke(At(s), At(Mathf.Min(s + Dash, end - head * 0.3f)), Alpha(s + Dash * 0.5f));
            foreach (float k in new[] { 1f, -1f }) Stroke(At(end), At(end) - (dir - side * k * 0.6f) * head * cube, Alpha(end));
        }

        rayStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        float half = rayStyle.CalcSize(new GUIContent(word)).x * 0.5f + 4f;
        if (other is Vector2 o ? Vector2.Dot(side, new Vector2(o.x - from.x, from.y - o.y)) > 0f : side.y > 0f) side = -side;
        var at = At(end * 0.5f) + side * (Mathf.Abs(side.x) * half + Mathf.Abs(side.y) * 10f + px + 5f);
        var box = new Rect(at.x - half, at.y - 10f, 2f * half, 20f);
        Gfx.Fill(box, new Color(0.05f, 0.07f, 0.09f, 0.8f * fade));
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
                tip = open ? $"<b>{o.name}</b>\nКлик по миру покажет, в какой стороне ближайшая {o.item}{(HasRich(o.mat) ? " и ближайшая богатая" : "")}. Стрелка видна {Keeps:0} с и не длиннее {RayFull:0} кубов: она останавливается на залежи, а если не достала — кликните ещё раз ближе."
                    : $"<b>{o.name}</b>\n<color=#ffc060>Откроет {k + 1}-й уровень георадара в улучшениях (U).</color>";
        }
        return tip;
    }
}
