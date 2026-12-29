using System;
using System.Collections.Generic;
using UnityEngine;

/// Thunderstorms: about one rain in ten, never one of the first ones of a world. The cloud is darker and lightning comes
/// down from it a few times. It looks for what is tall and what is metal: a leader starts at some column under the cloud and
/// goes to whatever comes within its reach first, as a ball rolled over the roofs would touch it (that is how lightning
/// rods are planned). The strike is a lot of heat in one point: what burns catches fire, copper melts a little, iron and
/// steel hold. Settings: WorldConfig.rain.storm. Strikes go by the clock of the world, light and sound by
/// the real one, which stops in a pause too (GameClock.Real).
public partial class Weather
{
    const float NoCube = -1f, Apart = 4f, BoltLife = 0.25f;
    const int LookW = 17, LookH = 40;               // the block read around the target, cubes

    struct Strike { public float at, cube; }        // second of the storm; about which column, NoCube: anywhere under the cloud
    class Bolt { public Vector2[] main; public readonly List<Vector2[]> forks = new List<Vector2[]>(); public Vector2 hit; public float born; }
    class Mark { public Func<Vector2> at; public float until; }
    struct Noise { public float at, volume; public GameAudio.Sfx what; }

    readonly List<Strike> strikes = new List<Strike>();
    readonly List<Bolt> bolts = new List<Bolt>();
    readonly List<Mark> marks = new List<Mark>();
    readonly List<Noise> noises = new List<Noise>();
    readonly System.Random art = new System.Random(5);      // looks only: must not touch the random numbers of the world
    float since, glimmer, glimmerAt = -9f, glimmerX;

    public bool Thunder { get; private set; }
    public int Strikes { get; private set; }                // lightnings that came down since the start (tests)
    public Vector2Int LastHit { get; private set; }         // cube
    public int Waiting => strikes.Count;

    public Action<GameAudio.Sfx, float> Play = (_, __) => { };
    /// Columns of cubes where the player's buildings stand.
    public Func<List<int>> Homes = () => new List<int>();
    /// What the player has built at that place, null if nothing.
    public Func<Vector2, string> BuiltAt = _ => null;
    /// Middle of the screen and half its width, world units.
    public Vector2 Eye;
    public float EyeHalf;

    static WorldConfig.Storm StormCfg => Cfg.storm;
    static float Cloud => ScenePresets.BaseSurface + CloudBase;

    /// Strikes of the rain number `count`: 0 is an ordinary one.
    public static int Roll(int count)
    {
        var s = StormCfg;
        return count > s.skipFirst && UnityEngine.Random.value < s.chance ? UnityEngine.Random.Range(s.strikesMin, s.strikesMax + 1) : 0;
    }

    /// The storm that has just begun gets its strikes: one over a building of the player, the others anywhere on its way.
    void PlanStrikes(int n)
    {
        Thunder = n > 0;
        since = 0f;
        strikes.Clear();
        if (!Thunder) return;
        float t0 = Mathf.Max(1f, (dir > 0 ? -x : x - FluidSim.GridW) / speed), t1 = Mathf.Max(t0 + 1f, (dir > 0 ? FluidSim.GridW - x : x) / speed);
        var homes = Homes();
        if (homes.Count > 0)
        {
            int home = homes[UnityEngine.Random.Range(0, homes.Count)];
            float t = (home * FluidSim.Cube - x) * dir / speed;
            if (t > 1f) strikes.Add(new Strike { at = t, cube = home });
        }
        for (int tries = 0; strikes.Count < n && tries < 200; tries++)
        {
            float t = UnityEngine.Random.Range(t0, t1);
            if (strikes.Exists(s => Mathf.Abs(s.at - t) < Apart)) continue;
            strikes.Add(new Strike { at = t, cube = NoCube });
        }
        strikes.Sort((a, b) => a.at.CompareTo(b.at));
        glimmer = 1f;
        Alerts.Tell(Alerts.Kind.Storm, Alerts.Level.White, "Идёт гроза. Молния бьёт в высокое и металл", key: "storm");
        marks.Add(new Mark { at = () => new Vector2(x, Cloud), until = GameClock.Real + 8f });
    }

    void UpdateStorm(float dt)
    {
        if (!Thunder) return;
        since += dt;
        while (strikes.Count > 0 && strikes[0].at <= since)
        {
            var s = strikes[0];
            strikes.RemoveAt(0);
            float at = s.cube != NoCube ? s.cube + UnityEngine.Random.Range(-0.5f, 0.5f) * StormCfg.reach
                : (x + UnityEngine.Random.Range(-0.85f, 0.85f) * Half) / FluidSim.Cube;
            StrikeNear(Mathf.Clamp((int)at, 0, FluidSim.CubesW - 1));
        }
        glimmer -= dt;
        if (glimmer > 0f) return;
        // light inside the cloud and thunder from afar: heard long before the storm is here
        glimmer = 4f + 5f * (float)art.NextDouble();
        glimmerAt = GameClock.Real;
        glimmerX = x + ((float)art.NextDouble() * 1.6f - 0.8f) * Half;
        Rumble(GameAudio.Sfx.Rumble, new Vector2(glimmerX, Cloud), 0.7f);
    }

    /// A leader comes down at that column of cubes.
    public void StrikeNear(int column) => sim.ReadHardTop(tops =>
    {
        if (tops == null) return;
        int c = Target(tops, column, StormCfg.reach, StormCfg.metal, m => sim.MatTable[m].conductivity >= 15f);
        if (c >= 0) Hit(c, FluidSim.TopOf(tops[c]));
    });

    /// Which column takes a leader that comes down at `from`: the one a ball of radius `reach` touches first. Metal
    /// counts as if it stood `metal` cubes higher.
    public static int Target(int[] tops, int from, float reach, float metal, Func<int, bool> conducts)
    {
        int best = -1, r = Mathf.FloorToInt(reach);
        float most = float.MinValue;
        for (int dx = -r; dx <= r; dx++)
        {
            int c = from + dx;
            if (c < 0 || c >= tops.Length || tops[c] < 0) continue;
            float score = FluidSim.TopOf(tops[c]) + (conducts(FluidSim.TopMat(tops[c])) ? metal : 0f) + Mathf.Sqrt(reach * reach - dx * dx);
            if (score > most) { most = score; best = c; }
        }
        return best;
    }

    /// Lightning into column c, whose highest solid cube is `top`: up through a heap or a lake on it, then the heat, and
    /// down along what burns, so that a tree goes up whole and not only its crown.
    public void Hit(int c, int top)
    {
        int x0 = Mathf.Clamp(c - LookW / 2, 0, FluidSim.CubesW - LookW), y0 = Mathf.Clamp(top - 21, 0, FluidSim.CubesH - LookH);
        sim.ReadBlock(x0, y0, LookW, LookH, (mats, flags) =>
        {
            int Mats(int cx, int cy) => cx < x0 || cx >= x0 + LookW || cy < y0 || cy >= y0 + LookH ? 0 : (int)mats[(cy - y0) * LookW + cx - x0];
            bool Wet(int cy) => cy < y0 + LookH && (flags[(cy - y0) * LookW + c - x0] & FluidSim.BlockWet) != 0;
            int y = Mathf.Clamp(top, y0, y0 + LookH - 1);
            while (y > y0 && Mats(c, y) == 0 && !Wet(y)) y--;           // it is gone by now: into what is left
            while (Mats(c, y + 1) != 0) y++;
            int lake = y;
            while (Wet(lake + 1) || Mats(c, lake + 1) != 0) lake++;
            if (lake - y > 2) y = lake;                                 // a lake, not the wet roof of a house in the rain

            Burn(c, y);
            var m = sim.MatTable[Mats(c, y)];
            bool burns = MaterialDB.IsFuel(m);
            int px = c, py = y;
            for (int step = 1, points = 1; burns && points < 5; step++)
            {
                int next = -1;
                float heat = 0f;
                foreach (int nx in new[] { px, px - 1, px + 1 })
                {
                    int n = Mats(nx, py - 1);
                    if (n != 0 && MaterialDB.IsFuel(sim.MatTable[n]) && sim.MatTable[n].burnHeat > heat) { heat = sim.MatTable[n].burnHeat; next = nx; }
                }
                if (next < 0) break;
                px = next; py--;
                if (step % 4 == 0) { Burn(px, py); points++; }
            }
            Struck(new Vector2Int(c, y), burns, y < y0 + LookH && (flags[(y - y0) * LookW + c - x0] & 1u) != 0);
        });
    }

    static Vector2 Mid(int cx, int cy) => new Vector2(cx + 0.5f, cy + 0.5f) * FluidSim.Cube;
    void Burn(int cx, int cy) => sim.Ignite(Mid(cx, cy), StormCfg.radius, StormCfg.degrees, StormCfg.heat);

    void Struck(Vector2Int cube, bool burns, bool built)
    {
        Strikes++;
        LastHit = cube;
        var hit = Mid(cube.x, cube.y);
        bolts.Add(MakeBolt(hit));
        Rumble(GameAudio.Sfx.Thunder, hit, 1f);
        marks.Add(new Mark { at = () => hit, until = GameClock.Real + 3f });
        if (!burns) return;
        string what = BuiltAt(hit) ?? (built ? "постройка" : null);
        if (what != null) Alerts.Tell(Alerts.Kind.Lightning, Alerts.Level.Red, $"Молния попала: {what} горит", Alerts.Spot(hit), Alerts.FireKey);
        else Alerts.Tell(Alerts.Kind.Lightning, Alerts.Level.Yellow, "Молния подожгла деревья", Alerts.Spot(hit, 16f));
    }

    void Rumble(GameAudio.Sfx what, Vector2 at, float loud)
    {
        float far = Mathf.Max(0f, Vector2.Distance(at, Eye) - EyeHalf);
        noises.Add(new Noise { what = what, at = GameClock.Real + Mathf.Min(2f, far / 900f), volume = loud * Mathf.Lerp(1f, 0.18f, far / 2500f) });
    }

    void ClearStorm()
    {
        Thunder = false;
        strikes.Clear(); bolts.Clear(); marks.Clear(); noises.Clear();
    }

    // ------------------------------------------------------------ how it looks
    /// 0..1, how bright the sky is lit up now: two flashes, less the farther away the lightning is.
    public float Flash
    {
        get
        {
            if (GameSettings.Current.softFlashes) return 0f;
            float f = 0f;
            foreach (var b in bolts)
            {
                float t = GameClock.Real - b.born, far = Mathf.Max(0f, Mathf.Abs(b.hit.x - Eye.x) - EyeHalf);
                f = Mathf.Max(f, (t < 0.1f ? 1f : t > 0.15f && t < BoltLife ? 0.5f : 0f) * Mathf.Clamp01(1f - far / 1500f));
            }
            return f;
        }
    }

    /// For the renderer: thunderstorm or not, light inside the cloud, where, flash of the sky.
    public Vector4 Look
    {
        get
        {
            float t = GameClock.Real - glimmerAt;
            float glow = !Thunder || t > 0.6f || GameSettings.Current.softFlashes ? 0f : (1f - t / 0.6f) * (0.6f + 0.4f * Mathf.Sin(t * 47f));
            return new Vector4(Raining && Thunder ? 1f : 0f, glow, glimmerX, Flash);
        }
    }

    float Any(float a, float b) => a + (b - a) * (float)art.NextDouble();

    Vector2[] Crooked(Vector2 from, Vector2 to, int parts, float bend)
    {
        var p = new Vector2[parts + 1];
        var side = new Vector2(to.y - from.y, from.x - to.x).normalized;
        for (int i = 0; i <= parts; i++)
            p[i] = Vector2.Lerp(from, to, i / (float)parts) + (i == 0 || i == parts ? Vector2.zero : side * Any(-bend, bend));
        return p;
    }

    Bolt MakeBolt(Vector2 hit)
    {
        var from = new Vector2(hit.x + Any(-70f, 70f), Mathf.Max(Cloud + 25f, hit.y + 120f));
        var b = new Bolt { hit = hit, born = GameClock.Real, main = Crooked(from, hit, art.Next(12, 19), 9f) };
        for (int k = art.Next(2, 5); k > 0; k--)
        {
            int i = art.Next(2, b.main.Length - 3);
            var a = b.main[i];
            float len = Any(40f, 110f);
            b.forks.Add(Crooked(a, a + new Vector2(Any(-0.8f, 0.8f), -1f).normalized * len, art.Next(4, 7), 6f));
        }
        return b;
    }

    /// Every frame. In a pause lightning stands still.
    public void Frame()
    {
        float now = GameClock.Real;
        bolts.RemoveAll(b => now - b.born > BoltLife);
        marks.RemoveAll(m => now > m.until);
        for (int i = noises.Count - 1; i >= 0; i--)
            if (now >= noises[i].at) { Play(noises[i].what, noises[i].volume); noises.RemoveAt(i); }
    }

    /// Lightning and the arrows to what is out of sight. Pixels; after Gfx.SetView.
    public void Draw()
    {
        foreach (var b in bolts)
        {
            float t = (GameClock.Real - b.born) / BoltLife, a = Mathf.Clamp01(1.2f - t);
            Path(b.main, 1f, a);
            foreach (var f in b.forks) Path(f, 0.55f, a * 0.8f);
        }
        foreach (var m in marks) Arrow(m.at());
    }

    static void Path(Vector2[] p, float w, float a)
    {
        float k = Mathf.Max(1f, Gfx.Ppc * 0.35f) * w;
        for (int pass = 0; pass < 3; pass++)
        {
            var c = pass == 0 ? new Color(0.45f, 0.55f, 1f, 0.16f * a) : pass == 1 ? new Color(0.65f, 0.75f, 1f, 0.4f * a) : new Color(1f, 1f, 1f, a);
            float width = (pass == 0 ? 9f : pass == 1 ? 4f : 1.6f) * k;
            for (int i = 1; i < p.Length; i++) Gfx.Line(Gfx.ToGui(p[i - 1]), Gfx.ToGui(p[i]), width, c);
        }
    }

    void Arrow(Vector2 to)
    {
        var p = Gfx.ToGui(to);
        float k = Ui.Scale, m = 60f * k, size = 34f * k;
        if (p.x > 0 && p.x < Screen.width) return;
        var at = new Vector2(p.x <= 0 ? m + 78f * k : Screen.width - m, Mathf.Clamp(p.y, 130f * k, Screen.height * 0.5f));
        var box = new Rect(at.x - size * 0.5f, at.y - size * 0.5f, size, size);
        Gfx.Fill(new Rect(box.x - 5f * k, box.y - 5f * k, size + 10f * k, size + 10f * k), new Color(0.06f, 0.07f, 0.1f, 0.8f));
        GUI.DrawTexture(box, ToolIcons.Current);
        // the side it is on
        float tip = p.x <= 0 ? box.x - 16f * k : box.xMax + 16f * k, root = p.x <= 0 ? box.x - 8f * k : box.xMax + 8f * k, wing = 9f * k;
        Gfx.Line(new Vector2(root, at.y - wing), new Vector2(tip, at.y), 3f * k, new Color(1f, 0.86f, 0.45f));
        Gfx.Line(new Vector2(root, at.y + wing), new Vector2(tip, at.y), 3f * k, new Color(1f, 0.86f, 0.45f));
    }
}
