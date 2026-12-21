using System;
using System.Collections.Generic;
using UnityEngine;

/// Player tools of the bottom bar: heat tool, grab hook and mining on the left of the build menu,
/// deconstruction on its right.
/// - The heat tool (a torch) heats a small spot under the cursor with every click, but never above
///   FluidSim.IgniteCap: enough to light wood and leaves, not coal, and far too little to run a boiler.
/// - Mining works on the build grid (4 x 4 cube tiles): every click is a hit on the material clicked;
///   after its number of hits the natural cubes of that material in the tile crumble into a loose material
///   that falls. A felled tree: every tree cube no longer connected to the ground crumbles too. Damage
///   heals after a minute without hits. At most 5 hits per second; one click made during the cooldown is
///   kept and lands as soon as it ends, further clicks are ignored.
/// - The grab hook takes up to 16 loose cubes of one material while the button is held, and drops them
///   where it is released.
/// - Deconstruction removes what the player built: a machine under the cursor (only the machine), else the
///   built cubes of the tile; everything goes back to the inventory 1:1.
public class PlayerTools
{
    public enum Tool { None, Grab, Mine, Deconstruct, Ignite }

    public const float HitInterval = 0.2f;     // 5 hits per second
    public const float DamageForget = 60f;     // seconds without hits before a tile heals
    public const int HandCapacity = 16;        // cubes: one build tile
    public const float GrabRadius = 5f;        // world units
    public const float IgniteInterval = 0.15f; // heat tool: clicks per second at most ~7
    public const float IgniteRadius = 3f;      // world units: about 3 x 3 cubes

    const int N = BuildCatalog.N, Cube = FluidSim.Cube;

    public Tool Current;
    readonly FluidSim sim;
    readonly GameAudio audio;
    readonly DrillSystem drills;
    readonly float[] inventory;
    public ValveSystem Valves;
    public Action<string> Flash = _ => { };

    public PlayerTools(FluidSim sim, GameAudio audio, DrillSystem drills, float[] inventory)
    {
        this.sim = sim; this.audio = audio; this.drills = drills; this.inventory = inventory;
    }

    public static Vector2Int TileAt(Vector2 world) => BuildUI.TileAt(world);

    // ------------------------------------------------------------ input
    Vector2 mouseWorld;
    bool overUI;

    /// Called every frame from the sandbox while the mouse is in the world (or a stroke started there).
    public void HandleWorld(Vector2 world, bool overUI, bool down, bool held, bool up)
    {
        mouseWorld = world;
        this.overUI = overUI;
        switch (Current)
        {
            case Tool.Mine:
                if (down && !overUI)
                {
                    if (Time.time >= nextHit) Hit(world);
                    else buffered = true;      // one early click waits for the cooldown, more are dropped
                }
                break;
            case Tool.Ignite:
                if (down && !overUI)
                {
                    if (Time.time >= nextHit) Ignite(world);
                    else buffered = true;
                }
                break;
            case Tool.Grab:
                if (down && !overUI) GrabStart();
                if (held && grabbing) GrabStep(world);
                if (up && grabbing) GrabEnd(world);
                break;
            case Tool.Deconstruct:
                var tile = TileAt(world);
                if (down && !overUI) { lastDecon = new Vector2Int(int.MinValue, 0); deconStroke = true; }
                if (!held) deconStroke = false;
                if (deconStroke && held && tile != lastDecon) { Dismantle(world, tile); lastDecon = tile; }
                break;
        }
    }

    /// Timers that run whatever the mouse does (buffered hit, healing of damaged tiles, effects).
    public void Update(float dt)
    {
        if (Current == Tool.Mine && buffered && Time.time >= nextHit) { buffered = false; Hit(mouseWorld); }
        if (Current == Tool.Ignite && buffered && Time.time >= nextHit) { buffered = false; Ignite(mouseWorld); }
        if (Current != Tool.Mine && Current != Tool.Ignite) buffered = false;
        if (Current != Tool.Grab && grabbing) GrabEnd(mouseWorld);
        swing = Mathf.Max(0f, swing - dt / 0.2f);
        healList.Clear();
        foreach (var kv in damage) if (Time.time - kv.Value.last > DamageForget) healList.Add(kv.Key);
        foreach (var k in healList) damage.Remove(k);
        Gfx.UpdateDebris(dt);
    }

    public void Select(Tool t)
    {
        if (Current == Tool.Grab && grabbing) GrabEnd(mouseWorld);
        Current = Current == t ? Tool.None : t;
    }

    // ------------------------------------------------------------ heat tool
    public int IgniteClicks;   // autotest

    void Ignite(Vector2 world)
    {
        nextHit = Time.time + IgniteInterval;
        swing = 1f;
        IgniteClicks++;
        sim.Ignite(world, IgniteRadius);
        audio.Play(GameAudio.Sfx.Ignite, 0.7f, 0.12f);
        Gfx.Debris(world, new Color(1f, 0.75f, 0.2f), 4, 18f);
        Gfx.Debris(world, new Color(1f, 0.35f, 0.05f), 3, 12f);
    }

    // ------------------------------------------------------------ mining
    class Damage
    {
        public int mat, hits, need;
        public float last;
        public bool[] cubes = new bool[N * N];   // cubes of the tile made of the target material (crack overlay)
    }

    readonly Dictionary<Vector2Int, Damage> damage = new Dictionary<Vector2Int, Damage>();
    readonly List<Vector2Int> healList = new List<Vector2Int>();
    float nextHit, swing;
    bool buffered;

    void Hit(Vector2 world)
    {
        nextHit = Time.time + HitInterval;
        swing = 1f;
        var tile = TileAt(world);
        var q = new Vector2Int(Mathf.FloorToInt(world.x / Cube), Mathf.FloorToInt(world.y / Cube));
        sim.ReadRows(tile.y * N, N, (mats, flags) => OnHit(tile, q, world, mats, flags));
    }

    void OnHit(Vector2Int tile, Vector2Int q, Vector2 world, uint[] mats, uint[] flags)
    {
        int cx0 = tile.x * N;
        int Mat_(int x, int y) => (int)mats[y * FluidSim.CubesW + cx0 + x];
        bool Built(int x, int y) => (flags[y * FluidSim.CubesW + cx0 + x] & 1u) != 0;
        bool Minable(int x, int y) { int m = Mat_(x, y); return m != 0 && !Built(x, y) && MaterialDB.MineHits[m] > 0; }

        int lx = q.x - cx0, ly = q.y - tile.y * N;
        int target = 0;
        if (lx >= 0 && ly >= 0 && lx < N && ly < N && Minable(lx, ly)) target = Mat_(lx, ly);
        damage.TryGetValue(tile, out var dmg);
        if (target == 0 && dmg != null)
            for (int i = 0; i < N * N && target == 0; i++) if (Minable(i % N, i / N) && Mat_(i % N, i / N) == dmg.mat) target = dmg.mat;
        if (target == 0)
        {
            // the most common minable material of the tile
            var count = new int[Mat.Count];
            for (int i = 0; i < N * N; i++) if (Minable(i % N, i / N)) count[Mat_(i % N, i / N)]++;
            int best = 0;
            for (int m = 1; m < Mat.Count; m++) if (count[m] > count[best]) best = m;
            target = count[best] > 0 ? best : 0;
        }
        if (target == 0)
        {
            int cm = lx >= 0 && ly >= 0 && lx < N && ly < N ? Mat_(lx, ly) : 0;
            if (cm != 0 && Built(lx, ly)) Flash("Это постройка: её убирает «Разбор» (X)");
            else if (MaterialDB.IsPowder(cm)) Flash("Сыпучее не копают — его носят захватом (G)");
            if (cm != 0) audio.PlayHit(MaterialDB.Sound[cm], 0.4f);
            return;
        }
        if (dmg == null || dmg.mat != target)
        {
            dmg = new Damage { mat = target, need = MaterialDB.MineHits[target] };
            damage[tile] = dmg;
        }
        dmg.hits++;
        dmg.last = Time.time;
        for (int i = 0; i < N * N; i++) dmg.cubes[i] = Minable(i % N, i / N) && Mat_(i % N, i / N) == target;
        audio.PlayHit(MaterialDB.Sound[target]);
        Color col = sim.MatTable[target].color;
        Gfx.Debris(world, col, 5);
        if (dmg.hits < dmg.need) return;

        // broken: the material crumbles into its loose form
        damage.Remove(tile);
        sim.Crumble(cx0, tile.y * N, N, target, MaterialDB.LooseOf[target]);
        audio.Play(GameAudio.Sfx.Crumble, 0.7f);
        for (int i = 0; i < N * N; i++)
            if (dmg.cubes[i]) Gfx.Debris(new Vector2((cx0 + i % N + 0.5f) * Cube, (tile.y * N + i / N + 0.5f) * Cube), col, 2, 14f);
        if (target == Mat.Wood || target == Mat.Leaves) Fell(tile);
    }

    /// Tree cubes (natural wood and leaves) that lost their connection to the ground crumble as well.
    /// The read-back is queued after the crumble, so the cut tile already reads as loose.
    void Fell(Vector2Int tile)
    {
        const int Side = 32, Up = 72;
        int y0 = Mathf.Max(0, tile.y * N - 2);
        int x0 = Mathf.Max(0, tile.x * N - Side), x1 = Mathf.Min(FluidSim.CubesW, tile.x * N + N + Side);
        sim.ReadRows(y0, Up, (mats, flags) =>
        {
            int rows = mats.Length / FluidSim.CubesW, w = x1 - x0;
            bool Tree(int x, int y)
            {
                int i = y * FluidSim.CubesW + x;
                int m = (int)mats[i];
                return (m == Mat.Wood || m == Mat.Leaves) && (flags[i] & 1u) == 0;
            }
            bool Support(int x, int y)
            {
                if (x < x0 || x >= x1 || y < 0 || y >= rows) return false;
                int m = (int)mats[y * FluidSim.CubesW + x];
                return m != 0 && !Tree(x, y) && !MaterialDB.IsPowder(m);
            }
            var seen = new bool[w * rows];
            var queue = new Queue<Vector2Int>();
            for (int y = 0; y < rows; y++)
            for (int x = x0; x < x1; x++)
            {
                if (!Tree(x, y)) continue;
                bool edge = y == 0 || y == rows - 1 || x == x0 || x == x1 - 1;   // beyond the read area: assume held
                if (edge || Support(x - 1, y) || Support(x + 1, y) || Support(x, y - 1) || Support(x, y + 1))
                {
                    seen[y * w + x - x0] = true;
                    queue.Enqueue(new Vector2Int(x, y));
                }
            }
            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = p.x + dx, ny = p.y + dy;
                    if (nx < x0 || nx >= x1 || ny < 0 || ny >= rows) continue;
                    int k = ny * w + nx - x0;
                    if (seen[k] || !Tree(nx, ny)) continue;
                    seen[k] = true;
                    queue.Enqueue(new Vector2Int(nx, ny));
                }
            }
            var list = new List<uint>();
            for (int y = 0; y < rows; y++)
            for (int x = x0; x < x1; x++)
            {
                if (!Tree(x, y) || seen[y * w + x - x0]) continue;
                int m = (int)mats[y * FluidSim.CubesW + x];
                list.Add((uint)((y0 + y) * FluidSim.CubesW + x) | ((uint)MaterialDB.LooseOf[m] << 24));
            }
            if (list.Count == 0) return;
            sim.ConvertCubes(list);
            audio.Play(list.Count > 24 ? GameAudio.Sfx.TreeFall : GameAudio.Sfx.Crumble, 0.9f, 0.05f);
            LastFelled = list.Count;
        });
    }

    public int LastFelled;   // autotest: cubes of the last felled tree

    /// Autotest: a mouse click at a world point with the current tool.
    public void TestClick(Vector2 world) { HandleWorld(world, false, true, true, false); HandleWorld(world, false, false, false, true); }

    /// Autotest: hits landed on the tile under a world point (0 if undamaged).
    public int TestDamage(Vector2 world) => damage.TryGetValue(TileAt(world), out var d) ? d.hits : 0;

    // ------------------------------------------------------------ grab hook
    public int HeldMat, Held;
    float heldTemp = 20f;
    bool grabbing, dropping;
    int grabBase, grabSession;
    float lastPickupSfx;

    void GrabStart()
    {
        if (dropping || Held >= HandCapacity) return;
        grabbing = true;
        grabBase = Held;
        grabSession++;
        sim.GrabBegin(HandCapacity - Held);
    }

    void GrabStep(Vector2 world)
    {
        if (Held >= HandCapacity || dropping) return;
        if (HeldMat == 0)
        {
            int m = (int)sim.ProbeData[0];
            if (!MaterialDB.IsPowder(m)) return;
            HeldMat = m;
        }
        int session = grabSession, baseCount = grabBase;
        float baseTemp = heldTemp * baseCount;
        sim.Grab(world, GrabRadius, HeldMat, (count, tempSum) =>
        {
            if (session != grabSession) return;   // a read-back of an earlier grab
            int now = baseCount + count;
            if (now > Held && Time.time - lastPickupSfx > 0.12f) { audio.Play(GameAudio.Sfx.Pickup, 0.6f); lastPickupSfx = Time.time; }
            if (now > Held) Gfx.Debris(mouseWorld, sim.MatTable[HeldMat].color, 2, 10f);
            Held = now;
            if (now > 0) heldTemp = (baseTemp + tempSum) / now;
        });
    }

    void GrabEnd(Vector2 world)
    {
        grabbing = false;
        grabSession++;
        if (Held <= 0) { if (Held == 0) HeldMat = 0; return; }
        dropping = true;
        int mat = HeldMat, count = Held;
        bool ok = sim.Drop(world, mat, count, heldTemp, placed =>
        {
            dropping = false;
            Held = Mathf.Max(0, Held - placed);
            if (Held == 0) HeldMat = 0;
            else Flash("Здесь не хватает места — часть осталась в захвате");
        });
        if (!ok) dropping = false;
        else audio.Play(GameAudio.Sfx.DropPile, 0.7f);
    }

    // ------------------------------------------------------------ deconstruction
    Vector2Int lastDecon = new Vector2Int(int.MinValue, 0);
    bool deconStroke;

    WheelSystem.Wheel WheelAt(Vector2 world) => sim.Wheels.List.Find(w => Vector2.Distance(w.center, world) < w.radius);

    void Dismantle(Vector2 world, Vector2Int tile)
    {
        var d = drills.At(world);
        if (d != null)
        {
            drills.Remove(d, inventory);
            audio.Play(GameAudio.Sfx.Dismantle);
            Gfx.Debris(world, sim.MatTable[d.mat].color, 8);
            return;
        }
        var v = Valves?.At(world);
        if (v != null)
        {
            sim.Deconstruct(v.tile.x * N, v.tile.y * N, N, v.cells);
            Valves.Remove(v);
            audio.Play(GameAudio.Sfx.Dismantle);
            Gfx.Debris(world, sim.MatTable[v.mat].color, 6);
            return;
        }
        var w = WheelAt(world);
        if (w != null)
        {
            sim.Wheels.Remove(w);
            inventory[w.mat] += w.Area / (Cube * Cube);
            audio.Play(GameAudio.Sfx.Dismantle);
            Gfx.Debris(w.center, sim.MatTable[w.mat].color, 8);
            return;
        }
        sim.Deconstruct(tile.x * N, tile.y * N, N);
        audio.Play(GameAudio.Sfx.Dismantle, 0.6f);
    }

    // ------------------------------------------------------------ drawing
    /// World overlays: cracks of damaged tiles, the tile under the cursor, debris. Call after Gfx.SetView.
    public void DrawWorld()
    {
        var cracks = ToolIcons.Cracks;
        foreach (var kv in damage)
        {
            var d = kv.Value;
            int stage = Mathf.Clamp(Mathf.CeilToInt(d.hits / (float)d.need * cracks.Length) - 1, 0, cracks.Length - 1);
            float fresh = Mathf.Clamp01(1f - (Time.time - d.last) / 0.12f);   // a short shake on every hit
            var jitter = fresh > 0 ? new Vector2(UnityEngine.Random.Range(-1f, 1f), UnityEngine.Random.Range(-1f, 1f)) * fresh * 1.5f : Vector2.zero;
            for (int i = 0; i < N * N; i++)
            {
                if (!d.cubes[i]) continue;
                var r = Gfx.CubeRect(kv.Key.x * N + i % N, kv.Key.y * N + i / N);
                r.position += jitter;
                Gfx.Fill(r, new Color(0, 0, 0, 0.06f + 0.22f * d.hits / d.need));
                GUI.DrawTextureWithTexCoords(r, cracks[stage], new Rect((i % N) / (float)N, (i / N) / (float)N, 1f / N, 1f / N));
            }
        }
        if (!overUI && Current == Tool.Ignite)
        {
            var g = Gfx.ToGui(mouseWorld);
            float rr = IgniteRadius * Gfx.Ppc;
            Gfx.Frame(new Rect(g.x - rr, g.y - rr, rr * 2f, rr * 2f), new Color(1f, 0.6f, 0.2f, 0.45f), 1f);
        }
        if (!overUI && Current == Tool.Mine)
        {
            var t = TileAt(mouseWorld);
            Gfx.Frame(Gfx.CubeRect(t.x * N, t.y * N, N), new Color(1f, 1f, 1f, 0.55f), Mathf.Max(1f, Gfx.Ppc * 0.25f));
        }
        if (!overUI && Current == Tool.Deconstruct)
        {
            var dr = drills.At(mouseWorld);
            var vv = dr == null ? Valves?.At(mouseWorld) : null;
            var w = dr == null && vv == null ? WheelAt(mouseWorld) : null;
            if (dr != null)
                Gfx.Frame(Gfx.WorldRect((dr.ShaftX - N) * Cube, dr.tile.y * N * Cube, (dr.ShaftX + 2 * N) * Cube, dr.Apex.y + Cube), new Color(1f, 0.35f, 0.3f, 0.9f), 2f);
            else if (vv != null) Gfx.Frame(Valves.GuiRect(vv), new Color(1f, 0.35f, 0.3f, 0.9f), 2f);
            else if (w != null)
            {
                var r = Gfx.WorldRect(w.center.x - w.radius, w.center.y - w.radius, w.center.x + w.radius, w.center.y + w.radius);
                Gfx.Frame(r, new Color(1f, 0.35f, 0.3f, 0.9f), 2f);
            }
            else
            {
                var t = TileAt(mouseWorld);
                var r = Gfx.CubeRect(t.x * N, t.y * N, N);
                Gfx.Fill(r, new Color(1f, 0.3f, 0.25f, 0.18f));
                Gfx.Frame(r, new Color(1f, 0.35f, 0.3f, 0.8f), Mathf.Max(1f, Gfx.Ppc * 0.25f));
            }
        }
        Gfx.DrawDebris();
    }

    /// The tool icon replaces the system cursor while a tool is picked and the mouse is over the world.
    public bool CursorShown => Current != Tool.None && !overUI;

    public void DrawCursor(Vector2 mouseGui, GUIStyle label)
    {
        if (!CursorShown) return;
        Texture2D icon;
        Vector2 hot, pivot;   // hotspot and swing pivot in icon fractions (GUI, y down)
        switch (Current)
        {
            case Tool.Grab: icon = ToolIcons.Hook; hot = new Vector2(0.39f, 0.8f); pivot = new Vector2(0.5f, 0.1f); break;
            case Tool.Deconstruct: icon = ToolIcons.Wrench; hot = new Vector2(0.7f, 0.3f); pivot = new Vector2(0.17f, 0.83f); break;
            case Tool.Ignite: icon = ToolIcons.Torch; hot = new Vector2(0.68f, 0.33f); pivot = new Vector2(0.15f, 0.85f); break;
            default:
                int m = (int)sim.ProbeData[0];
                if (m == Mat.Wood || m == Mat.Leaves || m == Mat.Logs || m == Mat.Litter) { icon = ToolIcons.Axe; hot = new Vector2(0.72f, 0.3f); pivot = new Vector2(0.25f, 0.88f); }
                else if (m == Mat.Dirt || m == Mat.LooseDirt || m == Mat.Sand) { icon = ToolIcons.Shovel; hot = new Vector2(0.12f, 0.88f); pivot = new Vector2(0.83f, 0.17f); }
                else { icon = ToolIcons.Pickaxe; hot = new Vector2(0.67f, 0.33f); pivot = new Vector2(0.15f, 0.85f); }
                break;
        }
        const float size = 44f;
        var r = new Rect(mouseGui.x - hot.x * size, mouseGui.y - hot.y * size, size, size);
        // swing: a quick strike forward, then back
        float s = swing;
        float ang = s > 0.75f ? Mathf.Lerp(0f, 32f, (1f - s) / 0.25f) : Mathf.Lerp(0f, 32f, s / 0.75f);
        if (Current == Tool.Mine && icon == ToolIcons.Shovel) ang = -ang;
        var m0 = GUI.matrix;
        if (Mathf.Abs(ang) > 0.01f)
            GUIUtility.RotateAroundPivot(ang, new Vector2(r.x + pivot.x * size, r.y + pivot.y * size));
        GUI.DrawTexture(r, icon);
        GUI.matrix = m0;

        if (Current == Tool.Grab && Held > 0)
        {
            var sw = new Rect(mouseGui.x + 16, mouseGui.y + 10, 14, 14);
            Color c = sim.MatTable[HeldMat].color;
            Gfx.Fill(sw, new Color(c.r, c.g, c.b, 1f));
            Gfx.Frame(sw, new Color(0, 0, 0, 0.7f));
            string txt = $"{MaterialDB.Names[HeldMat]} {Held}/{HandCapacity}";
            var lr = new Rect(sw.xMax + 4, sw.y - 3, 220, 20);
            Gfx.Fill(new Rect(lr.x - 2, lr.y + 1, label.CalcSize(new GUIContent(txt)).x + 6, 18), new Color(0, 0, 0, 0.55f));
            GUI.Label(lr, txt, label);
        }
    }

    // ------------------------------------------------------------ buttons in the bottom bar
    public const float ButtonW = 64f;

    /// Draws a tool button; returns the hover text if the mouse is over it.
    public string DrawButton(Rect r, Tool t, Texture2D icon, string name, string key, string hint, GUIStyle caption)
    {
        bool on = Current == t;
        var prev = GUI.backgroundColor;
        GUI.backgroundColor = on ? new Color(1f, 0.8f, 0.35f) : Color.white;
        if (GUI.Button(r, GUIContent.none)) Select(t);
        GUI.backgroundColor = prev;
        if (on) Gfx.Frame(r, new Color(1f, 0.78f, 0.3f), 2f);
        GUI.DrawTexture(new Rect(r.center.x - 13, r.y + 2, 26, 26), icon);
        GUI.Label(new Rect(r.x, r.y + 26, r.width, 16), $"{name} <color=#888>{key}</color>", caption);
        return r.Contains(Event.current.mousePosition) ? $"<b>{name}</b>  <color=#aaa>{key}</color>\n{hint}" : null;
    }
}
