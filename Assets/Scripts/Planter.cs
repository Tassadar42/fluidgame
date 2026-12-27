using System;
using System.Collections.Generic;
using UnityEngine;

/// State of a planter ("Лесник"): what its winch is doing and the tree under it.
public class Planter
{
    public enum State { Scan, Plant, Rise, Grow, GoChop, Chop, Settle, Look, Reach, Lift, Unload }

    public State state = State.Scan;
    public bool waiting;                     // a read-back of the current step is on its way
    public float timer;                      // s until the current step goes on
    public Vector2 claw, target;             // bottom of the claw and where it goes, world units
    public bool sapling;                     // the claw carries a sapling down
    public readonly int[] load = new int[Mat.Count];
    public int unloading;                    // drops into the bowl whose result is not read yet
    public Vector2Int root;                  // the tree's lowest cube
    public int stage = -1, seed, hits, empty;
    public float age;
    public float fed;                        // seconds of growth the ash it has taken still lasts
    public string status = "";
    public int planted, felled;              // autotest
    public int LoadTotal { get { int n = 0; foreach (int v in load) n += v; return n; } }
}

/// The planter: 5 cubes wide, put up high over natural soil. Its winch lowers a sapling, waits until the tree has
/// grown (TreeGrowth), goes down to the foot of the trunk, chops it and carries what fell up, ClawLoad cubes a trip,
/// into the bowl on top. The bowl holds real loose cubes: the grab hook takes them, and a belt at the output port is
/// fed from its bottom row (PortK, bowl outputs). Saplings come in by either port on the other side or by the hook, and so
/// does ash, which makes the trees of the metal ones grow faster (Option.feed).
public partial class MachineSystem
{
    public const int PlanterW = 5, PlanterH = 9, PlanterBase = 4;    // cubes; the bowl's floor is the top row of the base
    public const int SaplingRoom = 10, ClawLoad = 5;
    public const int MaxDrop = 64;                                   // cubes the winch goes down
    const int ClawReach = 10;                                        // and to the sides
    const float ClawSpeed = 30f;                                     // units/s
    /// What the claw picks up: a felled tree and what a fire leaves of one.
    static readonly ulong ClawTakes = 1ul << Mat.Logs | 1ul << Mat.Litter | 1ul << Mat.Ash;

    public GameAudio Audio;
    public Rect View;                        // what the camera shows, world units (sounds)

    /// The inside of a planter's bowl, world cubes.
    public static RectInt PlanterBowl(Vector2Int origin) => new RectInt(origin.x + 1, origin.y + PlanterBase, PlanterW - 2, PlanterH - PlanterBase);

    static Vector2 ClawHome(Machine m) => new Vector2((m.origin.x + PlanterW * 0.5f) * Cube, (m.origin.y + 0.5f) * Cube);

    /// Whether a tree can be planted under a planter at origin: null and the place of the root, or what is wrong.
    /// `mat` and `flags` read the world, from MaxDrop cubes below the origin up to it.
    public static string GroundUnder(Vector2Int origin, Func<Vector2Int, uint> mat, Func<Vector2Int, uint> flags, out Vector2Int root)
    {
        int cx = origin.x + PlanterW / 2;
        root = new Vector2Int(cx, origin.y);
        for (int k = 1; k <= MaxDrop; k++)
        {
            var q = new Vector2Int(cx, origin.y - k);
            if (q.y < 0) break;
            int m = (int)mat(q);
            if (m == 0) continue;
            root = q + new Vector2Int(0, 1);
            bool built = (flags(q) & BuildCatalog.FlagBuilt) != 0;
            if (!built && (m == Mat.Wood || m == Mat.Leaves)) return "Внизу уже растёт дерево: срубите его (Q)";
            if (built || (m != Mat.Dirt && m != Mat.LooseDirt)) return $"Внизу не земля: {MaterialDB.Names[m]}";
            return k - 1 >= TreeGrowth.Height ? null : $"Слишком низко: до земли {k - 1}, дереву нужно {TreeGrowth.Height}";
        }
        return $"Под ним нет земли ближе {MaxDrop} кубов";
    }

    /// How many times faster its tree grows for the ash it has; takes the next piece of it when the last one is used up.
    static float Feed(Machine m)
    {
        var p = m.planter;
        var o = m.Price;
        if (o.feed <= 1f || p.stage < 0 || p.age >= TreeGrowth.StageSeconds * TreeGrowth.Stages) return 1f;
        if (p.fed <= 0f && m.stock[Mat.Ash] > 0) { m.stock[Mat.Ash]--; p.fed = TreeGrowth.StageSeconds / o.ash; }
        return p.fed > 0f ? o.feed : 1f;
    }

    /// What it takes in, by belt or by hand.
    static ulong PlanterTakes(Machine m) => 1ul << Mat.Sapling | (m.Price.feed > 1f ? 1ul << Mat.Ash : 0ul);
    static ulong PlanterIntake(Machine m) => PlanterTakes(m) & ((m.stock[Mat.Sapling] + m.asking < SaplingRoom ? 1ul << Mat.Sapling : 0ul) | (m.stock[Mat.Ash] + m.asking < SaplingRoom ? 1ul << Mat.Ash : 0ul));

    void StepPlanter(Machine m, float dt)
    {
        var p = m.planter;
        float pace = Upgrades.Now.Growth * Feed(m);       // a tree grows at its own pace, whatever the winch is made of
        if (p.stage >= 0) { p.age += dt * pace; p.fed = Mathf.Max(0f, p.fed - dt * pace); }
        p.timer -= dt;
        if (p.waiting) return;
        float step = ClawSpeed * m.Price.speed * dt;
        switch (p.state)
        {
            case Planter.State.Scan:
                p.target = ClawHome(m);
                if (MoveClaw(p, step) && p.timer <= 0f) Scan(m);
                break;
            case Planter.State.Plant:
                p.status = "Сажает";
                if (!MoveClaw(p, step)) break;
                p.sapling = false;
                p.planted++;
                p.seed = UnityEngine.Random.Range(0, 1 << 20);
                p.age = 0f;
                SetStage(p, 0);
                PlaySfx(p.claw, GameAudio.Sfx.Place);
                p.target = ClawHome(m);
                p.state = Planter.State.Rise;
                break;
            case Planter.State.Rise:
                if (MoveClaw(p, step)) { p.state = Planter.State.Grow; p.timer = 0f; }
                break;
            case Planter.State.Grow:
                float left = TreeGrowth.StageSeconds * (p.stage + 1) - p.age;
                p.status = $"Растёт: стадия {p.stage}/{TreeGrowth.Stages}, ещё {Mathf.CeilToInt(Mathf.Max(left, 0f) / pace)} с" + (p.fed > 0f ? $" · с золой ×{m.Price.feed:0}" : "");
                if (left <= 0f || p.timer <= 0f) CheckTree(m);
                break;
            case Planter.State.GoChop:
                p.status = "Спускается к дереву";
                if (MoveClaw(p, step)) { p.state = Planter.State.Chop; p.hits = 0; p.timer = 0f; }
                break;
            case Planter.State.Chop:
                p.status = "Рубит";
                if (p.timer > 0f) break;
                p.timer = 0.35f / m.Price.speed;
                Gfx.Debris(p.claw, sim.MatTable[Mat.Wood].color, 5);
                if (View.Contains(p.claw)) Audio?.PlayHit(MaterialDB.HitSound.Wood, 0.5f);
                if (++p.hits < MaterialDB.MineHits[Mat.Wood]) break;
                Fell(p);
                p.state = Planter.State.Settle;
                p.timer = 1.5f;
                break;
            case Planter.State.Settle:                       // what fell comes to rest
                if (p.timer <= 0f) { p.state = Planter.State.Look; p.empty = 0; }
                break;
            case Planter.State.Look:
                p.status = "Собирает";
                if (p.timer <= 0f) LookForLoad(m);
                break;
            case Planter.State.Reach:
                if (MoveClaw(p, step)) TakeLoad(m);
                break;
            case Planter.State.Lift:
                p.status = $"Поднимает груз ({p.LoadTotal})";
                if (MoveClaw(p, step)) { p.state = Planter.State.Unload; p.timer = 0f; }
                break;
            case Planter.State.Unload:
                if (p.unloading > 0) break;
                if (p.LoadTotal == 0) { p.state = Planter.State.Look; p.timer = 0f; }
                else if (p.timer <= 0f) Unload(m);
                break;
        }
    }

    static bool MoveClaw(Planter p, float step)
    {
        p.claw = Vector2.MoveTowards(p.claw, p.target, step);
        return p.claw == p.target;
    }

    void PlaySfx(Vector2 at, GameAudio.Sfx s) { if (View.Contains(at)) Audio?.Play(s, 0.5f); }

    /// The machine a read-back was asked for still stands in the same world.
    bool Alive(Machine m, int g) => g == gen && List.Contains(m);

    static Vector2 CubeMid(Vector2Int q) => new Vector2((q.x + 0.5f) * Cube, q.y * Cube);

    void Scan(Machine m)
    {
        var p = m.planter;
        int y0 = Mathf.Max(0, m.origin.y - MaxDrop), g = gen;
        if (m.origin.y - y0 < 1) { p.status = "Под ним нет земли"; p.timer = 5f; return; }
        p.waiting = true;
        sim.ReadRows(y0, m.origin.y - y0, (mats, flags) =>
        {
            if (!Alive(m, g)) return;
            p.waiting = false;
            p.timer = 2f;
            int I(Vector2Int q) => (q.y - y0) * FluidSim.CubesW + q.x;
            string wrong = GroundUnder(m.origin, q => mats[I(q)], q => flags[I(q)], out var root);
            p.root = root;
            var below = root - new Vector2Int(0, 1);
            if (wrong != null && below.y >= y0 && Has(ClawTakes, (int)mats[I(below)]) && (flags[I(below)] & BuildCatalog.FlagBuilt) == 0)
            {
                p.state = Planter.State.Look;                // remains of an older tree lie in the way
                p.empty = 0;
                return;
            }
            p.status = wrong ?? "Ждёт саженцы";
            if (wrong != null || m.stock[Mat.Sapling] == 0) return;
            m.stock[Mat.Sapling]--;
            p.sapling = true;
            p.target = CubeMid(root);
            p.state = Planter.State.Plant;
        });
    }

    /// Looks whether the trunk still stands; if it does and the time has come, the next stage grows.
    void CheckTree(Machine m)
    {
        var p = m.planter;
        int g = gen;
        p.waiting = true;
        sim.ReadCubes(p.root.x, p.root.y, 1, 1, (_, row) =>
        {
            if (!Alive(m, g)) return;
            p.waiting = false;
            p.timer = 2f;
            if (row[0] != Mat.Wood)                          // chopped by hand or burnt down
            {
                p.stage = -1;
                p.state = Planter.State.Settle;
                return;
            }
            if (p.age < TreeGrowth.StageSeconds * (p.stage + 1)) return;
            SetStage(p, p.stage + 1);
            if (p.stage < TreeGrowth.Stages) return;
            p.target = CubeMid(p.root);
            p.state = Planter.State.GoChop;
        });
    }

    static uint Entry(Vector2Int q, int mat) => (uint)(q.y * FluidSim.CubesW + q.x) | (uint)mat << 24;
    static bool InWorld(Vector2Int q) => q.x >= 0 && q.y >= 0 && q.x < FluidSim.CubesW && q.y < FluidSim.CubesH;

    /// The tree takes the shape of a stage; leaves of the last one that are not part of it go.
    void SetStage(Planter p, int stage)
    {
        var shape = TreeGrowth.Shape(stage, p.seed);
        var list = new List<uint>();
        foreach (var c in shape) if (InWorld(p.root + c.Key)) list.Add(Entry(p.root + c.Key, c.Value));
        if (p.stage >= 0)
            foreach (var c in TreeGrowth.Shape(p.stage, p.seed))
                if (!shape.ContainsKey(c.Key) && InWorld(p.root + c.Key)) list.Add(Entry(p.root + c.Key, 0));
        sim.Grow(list, 1ul | 1ul << Mat.Wood | 1ul << Mat.Leaves);
        p.stage = stage;
    }

    void Fell(Planter p)
    {
        var shape = TreeGrowth.Shape(p.stage, p.seed);
        foreach (int mat in new[] { Mat.Wood, Mat.Leaves })
        {
            var list = new List<uint>();
            foreach (var c in shape) if (c.Value == mat && InWorld(p.root + c.Key)) list.Add(Entry(p.root + c.Key, MaterialDB.LooseOf[mat]));
            sim.Grow(list, 1ul << mat);
        }
        p.stage = -1;
        p.felled++;
        PlaySfx(p.claw, GameAudio.Sfx.TreeFall);
    }

    /// Picks the next cube to fetch: the highest one that lies open to the winch. Goods on belts and buildings stay.
    void LookForLoad(Machine m)
    {
        var p = m.planter;
        int y0 = Mathf.Max(0, p.root.y - 8), y1 = Mathf.Min(m.origin.y, p.root.y + TreeGrowth.Height), g = gen;
        if (y1 <= y0) { p.state = Planter.State.Scan; return; }
        p.waiting = true;
        sim.ReadRows(y0, y1 - y0, (mats, flags) =>
        {
            if (!Alive(m, g)) return;
            p.waiting = false;
            Vector2Int? best = null;
            for (int x = Mathf.Max(0, p.root.x - ClawReach); x <= Mathf.Min(FluidSim.CubesW - 1, p.root.x + ClawReach); x++)
            {
                int I(int yy) => (yy - y0) * FluidSim.CubesW + x;
                int y = y1 - 1;
                while (y >= y0 && mats[I(y)] == 0) y--;
                if (y < y0 || !Has(ClawTakes, (int)mats[I(y)]) || (flags[I(y)] & BuildCatalog.FlagBuilt) != 0) continue;
                int b = y;
                while (b >= y0 && MaterialDB.IsPowder((int)mats[I(b)])) b--;
                if (b >= y0 && (flags[I(b)] & BuildCatalog.FlagBuilt) != 0) continue;
                if (best == null || y > best.Value.y || (y == best.Value.y && Mathf.Abs(x - p.root.x) < Mathf.Abs(best.Value.x - p.root.x))) best = new Vector2Int(x, y);
            }
            if (best == null)
            {
                p.timer = 0.7f;                              // something may still be falling: look twice
                if (++p.empty < 2) return;
                p.state = Planter.State.Scan;
                return;
            }
            p.empty = 0;
            p.target = CubeMid(best.Value);
            p.state = Planter.State.Reach;
        });
    }

    /// Takes up to ClawLoad cubes nearest to the claw.
    void TakeLoad(Machine m)
    {
        const int B = 8;
        var p = m.planter;
        var at = BuildUI.CubeAt(p.claw + new Vector2(0, 0.5f));
        var o = new Vector2Int(Mathf.Clamp(at.x - 3, 0, FluidSim.CubesW - B), Mathf.Clamp(at.y - 4, 0, FluidSim.CubesH - B));
        int g = gen;
        p.waiting = true;
        sim.ReadTile(o.x, o.y, B, (mats, flags) =>
        {
            if (!Alive(m, g)) return;
            var near = new List<(float d, int i)>();
            for (int i = 0; mats != null && i < B * B; i++)
            {
                float d = Vector2Int.Distance(o + new Vector2Int(i % B, i / B), at);
                if (d < 3.6f && Has(ClawTakes, (int)mats[i]) && (flags[i] & BuildCatalog.FlagBuilt) == 0) near.Add((d, i));
            }
            if (near.Count == 0) { p.waiting = false; p.state = Planter.State.Look; p.timer = 0.5f; return; }
            near.Sort((a, b) => a.d.CompareTo(b.d));
            ulong mask = 0;
            for (int k = 0; k < near.Count && k < ClawLoad; k++) mask |= 1ul << near[k].i;
            sim.ClearLoose(o.x, o.y, B, B, mask, counts =>
            {
                if (g != gen) return;
                if (!List.Contains(m)) { Spill(p.claw, counts); return; }
                p.waiting = false;
                for (int i = 1; i < Mat.Count; i++) p.load[i] += counts[i];
                p.target = ClawHome(m);
                p.state = p.LoadTotal > 0 ? Planter.State.Lift : Planter.State.Look;
                PlaySfx(p.claw, GameAudio.Sfx.Pickup);
            }, () => { });
        });
    }

    void Unload(Machine m)
    {
        var p = m.planter;
        p.status = $"Чаша полна, груз ждёт ({p.LoadTotal})";
        p.timer = 0.5f;
        int g = gen;
        for (int i = 1; i < Mat.Count; i++)
        {
            int n = p.load[i], mat = i;
            if (n == 0) continue;
            p.load[mat] = 0;
            p.unloading++;
            void Back(int rest)
            {
                p.unloading--;
                if (g != gen) return;
                if (List.Contains(m)) p.load[mat] += rest;
                else DropAt(m.Center, mat, rest);
            }
            if (!sim.DropIn(PlanterBowl(m.origin), mat, n, 20f, placed => Back(n - placed))) Back(n);
        }
    }

    /// What the winch holds goes back to the machine's stock, so it falls out with the rest.
    static void EmptyClaw(Machine m)
    {
        var p = m.planter;
        if (p == null) return;
        if (p.sapling) m.stock[Mat.Sapling]++;
        p.sapling = false;
        for (int i = 1; i < Mat.Count; i++) { m.stock[i] += p.load[i]; p.load[i] = 0; }
    }

    // ------------------------------------------------------------ drawing
    void DrawPlanter(Machine m)
    {
        const float C = Cube;
        var p = m.planter;
        float X0 = m.origin.x * C, Y0 = m.origin.y * C, mid = X0 + PlanterW * C * 0.5f;
        var hub = new Vector2(mid,Y0+4.55f);
        var c = p.claw;
        // Keep the jaws and their load clear of the drum, even when retracted.
        c.y = Mathf.Min(c.y,hub.y-5.55f);
        var end = c + Vector2.up*4.25f;
        if (end.y < hub.y)
        {
            Gfx.WorldLine(hub,end,0.54f,new Color(0.085f,0.105f,0.14f));
            Gfx.WorldLine(hub,end,0.22f,new Color(0.73f,0.59f,0.38f));
        }
        Gfx.Rotor(hub,3.8f,(end-hub).magnitude*32f,ToolIcons.Winch);
        bool full = p.LoadTotal > 0 || p.sapling;
        GUI.DrawTexture(Gfx.WorldRect(c.x-2.45f,c.y-0.38f,c.x+2.45f,c.y+4.52f),full ? ToolIcons.GrappleClosed : ToolIcons.GrappleOpen);
        if (p.sapling) GUI.DrawTexture(Gfx.WorldRect(c.x-1.6f,c.y-1.6f,c.x+1.6f,c.y+1.5f),ToolIcons.Sprout);
        int shown = 0;
        for (int i = 1; i < Mat.Count; i++)
            for (int k = 0; k < p.load[i]; k++, shown++)
            {
                float x = c.x + (shown < 3 ? shown - 1f : shown - 3.5f) * 1.5f, y = c.y + (shown < 3 ? -0.9f : 0.6f);
                var r = Gfx.WorldRect(x - 0.7f, y - 0.7f, x + 0.7f, y + 0.7f);
                GUI.DrawTexture(r, ToolIcons.Item(i));
                Gfx.Frame(r, new Color(0, 0, 0, 0.5f));
            }
        if (p.state == Planter.State.Chop)       // axe strokes at the foot of the trunk
        {
            float s = Mathf.Sin(GameClock.Now * 18f) * 1.2f;
            GUI.DrawTexture(Gfx.WorldRect(c.x-4+s,c.y-1,c.x+s,c.y+3),ToolIcons.Axe);
        }
        // growth over the bowl
        float top = Y0 + PlanterH * C + 1.2f;
        if (p.stage >= 0)
        {
            Gfx.Fill(Gfx.WorldRect(X0, top, X0 + PlanterW * C, top + 0.9f), new Color(0, 0, 0, 0.6f));
            float u = Mathf.Clamp01(p.age / (TreeGrowth.StageSeconds * TreeGrowth.Stages));
            Gfx.Fill(Gfx.WorldRect(X0, top, X0 + PlanterW * C * u, top + 0.9f), new Color(0.45f, 0.8f, 0.3f, 0.95f));
        }
        if (Gfx.Ppc < 2.5f) return;
        Caption(mid, top + 1.2f, $"{p.status}   ·   саженцев {m.stock[Mat.Sapling]}" + (m.stock[Mat.Ash] > 0 ? $", золы {m.stock[Mat.Ash]}" : ""));
    }

    /// One line of text on a dark strip whose bottom is at a height over the world.
    void Caption(float x, float y, string txt)
    {
        var g = Gfx.ToGui(new Vector2(x, y));
        float w = center.CalcSize(new GUIContent(txt)).x;
        Gfx.Fill(new Rect(g.x - w * 0.5f - 4, g.y - 17, w + 8, 16), new Color(0, 0, 0, 0.55f));
        GUI.Label(new Rect(g.x - w * 0.5f, g.y - 18, w, 18), txt, center);
    }

    void PlanterPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        const float W = 400f;
        var p = m.planter;
        var r = PanelRect(m, W, 218);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Лесник</b> · {MaterialDB.Names[m.mat]}, скорость {m.Price.speed * 100f:0}%", title);
        float y = r.y + 32;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 36), $"<b>{p.status}</b>", small);
        y += 36;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Саженцы: <b>{m.stock[Mat.Sapling]}</b> / {SaplingRoom}   ·   посажено {p.planted}, срублено {p.felled}", small);
        y += 22;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), m.Price.feed > 1f ? $"Зола: <b>{m.stock[Mat.Ash]}</b> / {SaplingRoom}   ·   с ней дерево растёт ×{m.Price.feed:0}, на дерево уходит {m.Price.ash * TreeGrowth.Stages}"
            : "<color=#aaa>Золу берут медный и железный: с ней дерево растёт быстрее</color>", small);
        y += 22;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 54), "Саженцы — с ленты на любой из двух входов или из захвата. Срубленное лежит в чаше: его берут захватом, а лента у выхода увозит сама. Без ленты выход закрыт.", small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
