using System;
using System.Collections.Generic;
using UnityEngine;

/// Player tools of the bottom bar: heat tool, grab hook and mining on the left of the build menu,
/// deconstruction on its right.
/// - The heat tool (a torch) comes with an upgrade. It heats a small spot under the cursor with every strike, but never
///   above the cap of its level (Upgrades.HeatCaps): branches and leaves light first, then planks and logs, then coal.
/// - Mining works on a spot of cubes around the cursor (MineShape, 3 x 3 at first, upgrades make it grow): every strike
///   is a hit on all natural cubes there of the material clicked. Damage belongs to the cube: after its material's number of hits
///   it crumbles into a loose material that falls. A felled tree: every tree cube no longer connected to the ground
///   crumbles too. Damage heals after a minute without hits.
/// - Both strike again and again while the button is held, 5 and 7 times a second by the clock of the world: at a higher
///   speed they are as much faster as everything they work on. One click made during the cooldown is kept and lands as
///   soon as it ends, further clicks are ignored.
/// - The grab hook takes loose cubes while the button is held, HandCapacity at most, all of the material it took first
///   (others it passes over stay where they are), and drops them where it is released; released over a machine it puts
///   them inside, over a building site it pays with them (the surplus falls down). With the upgrade for it, it carries
///   liquids too: they are counted in particles, PartPerCube to a cube, so none is lost on the way. Pressed with an
///   empty hand on goods in a storage, it takes them from there.
/// - Deconstruction removes what the player built: a building site (gives back what was brought), a machine
///   under the cursor (only the machine), else the built cubes of a square around the cursor (DeconSide, Ctrl + wheel). The price goes back to a storage that
///   keeps that material, else onto the ground. A storage with goods inside is refused.
/// - Repair: Repair.cs. Ground radar: Radar.cs.
public partial class PlayerTools
{
    public enum Tool { None, Grab, Mine, Deconstruct, Ignite, Repair, Radar }

    public const float HitInterval = 0.2f;     // 5 hits per second of the game
    public const float DamageForget = 60f;     // seconds without hits before a cube heals
    public const float GrabRadius = 1.5f * FluidSim.Cube;        // world units: little enough to take a few pieces off a heap
    public const float IgniteInterval = 0.15f; // heat tool: ~7 strikes per second of the game
    public const float IgniteRadius = 3f;      // world units: about 3 x 3 cubes

    const int N = BuildCatalog.N, Cube = FluidSim.Cube;

    public Tool Current;
    readonly FluidSim sim;
    readonly GameAudio audio;
    readonly DrillSystem drills;
    public ValveSystem Valves;
    public MachineSystem Machines;
    public ConstructionSystem Sites;
    public LampSystem Lamps;
    public DoserSystem Dosers;
    public SignalSystem Signals;
    public PipeSystem Pipes;
    public TubeSystem Tubes;
    public Deposits Deposits;
    public PowerSystem Net;
    public Upgrades Ups;
    public Action<string> Flash = _ => { };
    public Func<bool> Free = () => false;            // debug: everything is open without upgrades

    /// 0: the player has no heat tool yet.
    public int HeatLevel => Ups.Level("heat") > 0 ? Ups.Level("heat") : Free() ? Upgrades.HeatCaps.Length - 1 : 0;

    /// The hardest rock the pick takes (MaterialDB.Grade).
    public int PickGrade => Free() ? 4 : Ups.PickGrade;
    public int HandCapacity => Ups.HandCapacity;     // cubes

    public PlayerTools(FluidSim sim, GameAudio audio, DrillSystem drills)
    {
        this.sim = sim; this.audio = audio; this.drills = drills;
    }

    /// The square the deconstruction tool works on, cubes along its side.
    public const int DeconMost = 8;
    public int DeconSide { get; private set; } = 2;
    float deconShown = -10f;        // when it was changed last
    Vector2Int BlockAt(Vector2 world) => BuildUI.BlockAt(world, DeconSide, DeconSide);

    /// Ctrl + wheel.
    public void Resize(float scroll)
    {
        DeconSide = Mathf.Clamp(DeconSide + (scroll > 0f ? 1 : -1), 1, DeconMost);
        lastDecon = BlockAt(mouseWorld);
        deconShown = Time.unscaledTime;
    }

    /// How far around the cursor the picked tool works, world units.
    public float SpotRadius => Current == Tool.Mine ? (MineShape.Reach(Ups.MineCells) + 1) * Cube
        : Current == Tool.Deconstruct ? DeconSide * Cube * 0.5f : Current == Tool.Grab ? GrabRadius : Current == Tool.Ignite ? IgniteRadius : 0f;

    /// Where the popup and the label of the load were drawn last (empty: not there), for others to keep clear of them.
    public Rect HintRect { get; private set; }
    public Rect HeldRect { get; private set; }

    // ------------------------------------------------------------ input
    Vector2 mouseWorld;
    bool overUI;

    /// Where the mouse is, also while no tool is picked (hints over building sites).
    public void SetMouse(Vector2 world, bool overUI) { mouseWorld = world; this.overUI = overUI; }
    public bool Bare;               // a film: a large hand without texts
    public bool Quiet;              // no hints: a build item is on the cursor with its own label

    /// Called every frame from the sandbox while the mouse is in the world (or a stroke started there).
    public void HandleWorld(Vector2 world, bool overUI, bool down, bool held, bool up)
    {
        mouseWorld = world;
        this.overUI = overUI;
        switch (Current)
        {
            case Tool.Mine:
            case Tool.Ignite:
                if (down) refusal = null;
                if (overUI || !(down || held)) break;
                if (Ready) Strike(world);
                else if (down) buffered = true;      // one early click waits for the cooldown, more are dropped
                break;
            case Tool.Grab:
                if (down && !overUI) GrabStart(world);
                if (held && grabbing) GrabStep(world);
                // the button may have come up while the mouse was not ours (another window, a build item)
                if (grabbing && (up || !held)) GrabEnd(world);
                else if (!held) Linger(world);
                break;
            case Tool.Repair:
                if ((down || held) && !overUI) Repair(world, down);
                break;
            case Tool.Radar:
                if (down && !overUI) SendRadar(world);
                break;
            case Tool.Deconstruct:
                var block = BlockAt(world);
                if (down && !overUI) { deconStroke = true; Dismantle(world, block); lastDecon = block; }
                if (!held) deconStroke = false;
                if (!deconStroke || block == lastDecon) break;
                // a fast mouse skips cubes: walk the way in steps of half a block
                var way = block - lastDecon;
                int n = Mathf.CeilToInt(Mathf.Max(Mathf.Abs(way.x), Mathf.Abs(way.y)) / Mathf.Max(1f, DeconSide * 0.5f));
                swept.Clear();
                for (int k = 1; k <= n; k++)
                {
                    var back = (Vector2)way * (1f - k / (float)n);
                    if (!DismantleThing(world - back * Cube, true)) Sweep(block - Vector2Int.RoundToInt(back));
                }
                DismantleCubes(world);
                lastDecon = block;
                break;
        }
    }

    // the clock of the strikes: the world's, so that heat has as long to spread between two of them at any speed; in a
    // pause it goes on by itself
    double clock, nextHit;
    float step;

    bool Ready => clock >= nextHit - 1e-4;

    /// One strike of the picked tool, several of the torch if a slow frame was longer than its cooldown.
    void Strike(Vector2 world)
    {
        buffered = false;
        if (Current == Tool.Mine) { Cool(HitInterval); Hit(world); return; }
        for (int k = 0; k < 3 && Ready; k++) { Cool(IgniteInterval); Ignite(world); }
    }

    /// While the button is held the next strike is counted from when this one was due, not from the frame it fell on.
    void Cool(float interval) => nextHit = (clock - nextHit < step ? nextHit : clock) + interval;

    /// Timers that run whatever the mouse does (buffered hit, healing of damaged cubes, effects).
    public void Update(float dt)
    {
        step = GameClock.Paused ? dt : GameClock.TicksThisFrame * GameClock.Dt;
        clock += step;
        if ((Current == Tool.Ignite && HeatLevel == 0) || (Current == Tool.Repair && !CanRepair) || (Current == Tool.Radar && RadarLevel == 0)) Current = Tool.None;       // a new game
        if (Current != Tool.Mine && Current != Tool.Ignite) buffered = false;
        if (buffered && Ready) Strike(mouseWorld);
        if (Current != Tool.Grab && grabbing) GrabEnd(mouseWorld);
        StepRadar(step);
        swing = Mathf.Max(0f, swing - step / 0.2f);
        healList.Clear();
        foreach (var kv in damage) if (Time.time - kv.Value.last > DamageForget) healList.Add(kv.Key);
        foreach (var k in healList) damage.Remove(k);
        Gfx.UpdateDebris(dt);
    }

    public void Select(Tool t)
    {
        if (Current == Tool.Grab && grabbing) GrabEnd(mouseWorld);
        if (t == Tool.Ignite && HeatLevel == 0)
        {
            Flash($"Нагрев: откройте в улучшениях (U), до него {Ups.Find("heat").PathCost} мон.");
            t = Tool.None;
        }
        if (t == Tool.Repair && !CanRepair)
        {
            Flash($"Ремонт: откройте в улучшениях (U), до него {Ups.Find("repair").PathCost} мон.");
            t = Tool.None;
        }
        if (t == Tool.Radar && RadarLevel == 0)
        {
            Flash($"Георадар: откройте в улучшениях (U), до него {Ups.Find("radar").PathCost} мон.");
            t = Tool.None;
        }
        Current = Current == t ? Tool.None : t;
    }

    // ------------------------------------------------------------ heat tool
    public int IgniteClicks, Hits;   // autotest: strikes made

    void Ignite(Vector2 world)
    {
        swing = 1f;
        IgniteClicks++;
        sim.Ignite(world, IgniteRadius, Upgrades.HeatCaps[HeatLevel], Upgrades.HeatClicks[HeatLevel]);
        audio.Play(GameAudio.Sfx.Ignite, 0.7f, 0.12f);
        Gfx.Debris(world, new Color(1f, 0.75f, 0.2f), 4, 18f);
        Gfx.Debris(world, new Color(1f, 0.35f, 0.05f), 3, 12f);
    }

    // ------------------------------------------------------------ mining
    class Damage
    {
        public int mat, hits;
        public float last;
    }

    readonly Dictionary<Vector2Int, Damage> damage = new Dictionary<Vector2Int, Damage>();     // by cube
    readonly List<Vector2Int> healList = new List<Vector2Int>();
    float swing;
    bool buffered;
    string refusal;          // why the last strike did nothing: told once while the button is held

    /// The hit did nothing: says why, unless this press of the button has already been told so.
    void Refuse(string why, int mat, float volume)
    {
        if (why == refusal) return;
        refusal = why;
        if (why != "") Flash(why);
        audio.PlayHit(MaterialDB.Sound[mat], volume);
    }

    float darkTold = -99f;

    /// The same words for rock, ore and empty space: else a blind strike would find ore.
    void TooDark(Vector2 world)
    {
        Refuse("Слишком темно: поставьте лампу", 0, 0f);
        if (Time.time - darkTold < 60f) return;
        darkTold = Time.time;
        Alerts.Tell(Alerts.Kind.Dark, Alerts.Level.Yellow, "Слишком темно: поставьте лампу", Alerts.Spot(world), "dark").glow = false;      // the player is looking there
    }

    /// The hook takes nothing the player cannot see. What the last look at the cursor's cube said: it may be a few frames old.
    bool Dark(Vector2 world) => (sim.ProbeAt - world).sqrMagnitude < 1600f && sim.ProbeData[5] < FluidSim.SeenLeast;

    void Hit(Vector2 world)
    {
        Hits++;
        swing = 1f;
        var q = BuildUI.CubeAt(world);
        var cells = Ups.MineCells;
        int r = MineShape.Reach(cells), y0 = Mathf.Max(0, q.y - r);
        bool seen = false;       // what is hidden deep in the ground cannot be dug (nor told by its sound)
        sim.ReadSeen(q.x, q.y, ok => { seen = ok; if (!ok) TooDark(world); });
        sim.ReadRows(y0, q.y + r - y0 + 1, (mats, flags) => { if (seen) OnHit(q, cells, r, world, y0, mats, flags); });
    }

    void OnHit(Vector2Int q, Vector2Int[] cells, int r, Vector2 world, int y0, uint[] mats, uint[] flags)
    {
        const int W = FluidSim.CubesW;
        int Mat_(Vector2Int c) { int i = (c.y - y0) * W + c.x; return c.x < 0 || c.x >= W || c.y < y0 || i >= mats.Length ? 0 : (int)mats[i]; }
        bool Built(Vector2Int c) => (flags[(c.y - y0) * W + c.x] & 1u) != 0;
        bool Rich(Vector2Int c) => (flags[(c.y - y0) * W + c.x] & FluidSim.FlagRich) != 0;
        bool Minable(Vector2Int c) { int m = Mat_(c); return m != 0 && !Built(c) && !Rich(c) && MaterialDB.MineHits[m] > 0 && MaterialDB.Grade[m] <= PickGrade; }

        if (Mat_(q) != 0 && Rich(q))      // not the rock around it either: the player means the vein
        {
            Refuse("Богатая жила: киркой не взять, ставьте над ней бур", Mat_(q), 1f);
            return;
        }
        // the material under the cursor, else what is being dug here already, else the most common one around
        int target = Minable(q) ? Mat_(q) : 0;
        if (target == 0)
        {
            var count = new int[Mat.Count];
            foreach (var d0 in cells)
            {
                var c = q + d0;
                if (Minable(c)) count[Mat_(c)] += damage.TryGetValue(c, out var d) && d.mat == Mat_(c) ? 1000 : 1;
            }
            for (int m = 1; m < Mat.Count; m++) if (count[m] > count[target]) target = m;
        }
        if (target == 0)
        {
            int cm = Mat_(q);
            if (cm != 0) Refuse(!Built(q) && cm != Mat.Spring && MaterialDB.Grade[cm] > PickGrade ? $"{MaterialDB.Names[cm]}: слишком твёрдый, {Ups.PickNeeds(cm)}" : Built(q) ? "Это постройка: её убирает «Разбор» (X)" : MaterialDB.IsPowder(cm) ? "Сыпучее не копают — его носят захватом (G)" : cm == Mat.Spring ? "Родник киркой не взять" : "", cm, 0.4f);
            return;
        }
        refusal = null;
        audio.PlayHit(MaterialDB.Sound[target]);
        Color col = sim.MatTable[target].color;
        Gfx.Debris(world, col, 5);
        var broken = new HashSet<Vector2Int>();
        foreach (var d0 in cells)
        {
            var c = q + d0;
            if (!Minable(c) || Mat_(c) != target) continue;
            if (!damage.TryGetValue(c, out var d) || d.mat != target) damage[c] = d = new Damage { mat = target };
            d.last = Time.time;
            if (++d.hits < MaterialDB.MineHits[target]) continue;
            damage.Remove(c);
            broken.Add(c);
            Gfx.Debris(((Vector2)c + Vector2.one * 0.5f) * Cube, col, 2, 14f);
        }
        if (broken.Count == 0) return;

        // they crumble into the loose form of the material; the mask of one pass covers 8 x 8 cubes
        const int M = 8;
        for (int by = q.y - r; by <= q.y + r; by += M)
        for (int bx = q.x - r; bx <= q.x + r; bx += M)
        {
            ulong mask = 0;
            for (int i = 0; i < M * M; i++) if (broken.Contains(new Vector2Int(bx + i % M, by + i / M))) mask |= 1ul << i;
            if (mask != 0) sim.Crumble(bx, by, M, mask, target, MaterialDB.LooseOf[target]);
        }
        if (Deposits != null && Deposits.Holds(target)) Deposits.Dug(System.Linq.Enumerable.Select(broken, c => c.y * W + c.x));
        audio.Play(GameAudio.Sfx.Crumble, 0.7f);
        if (target == Mat.Wood || target == Mat.Leaves) Fell(q, r);
    }

    /// Tree cubes (natural wood and leaves) that lost their connection to the ground crumble as well.
    /// The read-back is queued after the crumble, so the cut already reads as loose.
    void Fell(Vector2Int cut, int r)
    {
        const int Side = 32, Up = 72;
        int y0 = Mathf.Max(0, cut.y - r - 2);
        int x0 = Mathf.Max(0, cut.x - r - Side), x1 = Mathf.Min(FluidSim.CubesW, cut.x + r + 1 + Side);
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
                return m != 0 && !Tree(x, y) && (!MaterialDB.IsPowder(m) || MaterialDB.IsGround(m));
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

    public int LastInserted;   // autotest: cubes the hook has put into machines

    /// Autotest: the hook holding `count` cubes of `mat` is released at a world point.
    public void TestRelease(Vector2 world, int mat, int count)
    {
        HeldMat = mat; Held = count;
        Release(world);
    }

    /// Autotest: a mouse click at a world point with the current tool.
    public void TestPress(Vector2 world, bool down, bool held, bool up) => HandleWorld(world, false, down, held, up);
    public void TestClick(Vector2 world) { HandleWorld(world, false, true, true, false); HandleWorld(world, false, false, false, true); }

    /// Autotest: hits landed on the cube under a world point (0 if undamaged).
    public int TestDamage(Vector2 world) => damage.TryGetValue(BuildUI.CubeAt(world), out var d) ? d.hits : 0;

    // ------------------------------------------------------------ grab hook
    public int HeldMat, Held;       // Held: cubes, of a liquid particles
    bool Liquid => MaterialDB.IsLiquid(HeldMat);
    /// What the hand holds when full, counted as Held.
    int HandRoom => Liquid ? Mathf.RoundToInt(HandCapacity * FluidSim.PartPerCube) : HandCapacity;
    public string HeldText => (Liquid ? (Held / FluidSim.PartPerCube).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) : Held.ToString()) + $"/{HandCapacity}";
    float heldTemp = 20f;
    bool grabbing, dropping;
    bool releasing;                 // button is up, but read-backs of cubes already taken are still on their way
    Vector2 releaseAt;
    int grabBase, grabsInFlight;
    float lastPickupSfx;

    void GrabStart(Vector2 world)
    {
        if (dropping || releasing) return;
        refusal = null;
        if (Held == 0 && !Dark(world)) FromStorage(world);
        grabbing = true;       // with a full hand too: letting go of the button is what unloads it
        toldLiquid = false;
        grabBase = Held;
        sim.GrabBegin(Mathf.Max(0, HandRoom - Held));
    }

    /// The goods under the cursor, as many as the hand holds. With something in the hand a press unloads it there.
    void FromStorage(Vector2 world)
    {
        var m = Machines?.At(world);
        int mat = Machines?.GoodsAt(m, world) ?? 0;
        if (mat == 0) return;
        if (m.site != null) { Flash($"{MachineSystem.NameOf(m.kind)} перестраивается: {m.site.Progress}"); return; }
        if (MaterialDB.IsLiquid(mat) && !Ups.Liquids) { Flash("Жидкости крюк пока не держит: откройте «Захват жидкостей» в улучшениях (U)"); return; }
        HeldMat = mat;
        Held = Machines.TakeOut(m, mat, HandRoom);
        heldTemp = 20f;
        audio.Play(GameAudio.Sfx.Pickup, 0.6f);
        Gfx.Debris(world, sim.MatTable[mat].color, 3, 10f);
    }

    void GrabStep(Vector2 world)
    {
        if (Held >= HandRoom || dropping || sim.Hold) return;
        if (Dark(world))
        {
            if (Held == 0) TooDark(world);       // with a load a press is there to put it down
            return;
        }
        if (HeldMat == 0)     // the first loose material touched is the only one until the hand is empty again
        {
            int m = (int)sim.ProbeData[0];
            if (m == 0 && sim.ProbeData[2] > 0f) m = (int)sim.ProbeData[3];
            if (MaterialDB.IsLiquid(m) && !Ups.Liquids)
            {
                if (!toldLiquid) Flash("Жидкости крюк пока не держит: откройте «Захват жидкостей» в улучшениях (U)");
                toldLiquid = true;
                return;
            }
            if (MaterialDB.IsLiquid(m) && !Ups.HotLiquids && (sim.MatTable[m].coldT > HotFrom || ((int)sim.ProbeData[6] == m && sim.ProbeData[7] > HotFrom)))
            {
                if (!toldLiquid) Flash($"{MaterialDB.Names[m]} горячее {HotFrom:0}°C: откройте «Захват горячего» в улучшениях (U)");
                toldLiquid = true;
                return;
            }
            if (!MaterialDB.IsPowder(m) && !MaterialDB.IsLiquid(m)) return;
            HeldMat = m;
            sim.GrabBegin(HandRoom);     // the room depends on what it is
        }
        int baseCount = grabBase;
        grabsInFlight++;
        float baseTemp = heldTemp * baseCount;
        sim.GrabHot = Ups.HotLiquids ? 1e9f : HotFrom;
        sim.Grab(world, GrabRadius, HeldMat, (count, tempSum) =>
        {
            grabsInFlight--;
            if (count >= 0)
            {
                int now = baseCount + count;
                if (now > Held && Time.time - lastPickupSfx > 0.12f) { audio.Play(GameAudio.Sfx.Pickup, 0.6f); lastPickupSfx = Time.time; }
                if (now > Held) Gfx.Debris(mouseWorld, sim.MatTable[HeldMat].color, 2, 10f);
                Held = Mathf.Max(Held, now);
                if (now > 0) heldTemp = (baseTemp + tempSum) / now;
            }
            if (releasing && grabsInFlight == 0) { releasing = false; Release(releaseAt); }
        });
    }

    bool toldLiquid;
    public const float HotFrom = 100f;      // a liquid hotter than this burns the hook without the upgrade for it

    /// Lets go of what is being carried: the mouse goes elsewhere (the upgrades screen).
    public void EndStroke() { if (grabbing) GrabEnd(mouseWorld); deconStroke = false; buffered = false; }

    void GrabEnd(Vector2 world)
    {
        grabbing = false;
        if (grabsInFlight == 0) { Release(world); return; }
        releasing = true;      // what the last frames took is still being counted: let go when it is all here
        releaseAt = world;
    }

    /// The bowl on top of a planter is open: whatever the planter does not take is simply dropped there. So is the hopper of a crusher.
    bool IntoBowl(Machine m, Vector2 world) => (m.kind == MachineKind.Planter && HeldMat != Mat.Sapling && !(HeldMat == Mat.Ash && m.Price.feed > 1f)) || (!Liquid && MachineSystem.InHopper(m, world));

    // a load nobody carries: the button is up, but where it came up there was no place for it
    const float LingerRest = 0.25f, LingerRetry = 1f;      // s: the mouse has come to rest; the same place is tried again
    const float LingerMove = 3f * FluidSim.Cube;           // less than that is not a move
    Vector2 lingerAt;
    float lingerSince, lingerTry;

    /// The rest of a load unloads by itself: into a machine or a building site as soon as the mouse is over one that takes
    /// it, on free ground where the mouse stops (on its way it does not spill). Without messages: they were given on release.
    void Linger(Vector2 world)
    {
        if (Vector2.Distance(world, lingerAt) > LingerMove) { lingerAt = world; lingerSince = Time.time; lingerTry = 0f; }
        if (Held <= 0 || dropping || releasing || overUI || sim.Hold || Time.time < lingerTry) return;
        var machine = Machines?.At(world);
        bool goesIn = (machine != null && !IntoBowl(machine, world)) || (Sites?.At(world)?.Takes(HeldMat) ?? false);
        if (!goesIn && Time.time - lingerSince < LingerRest) return;
        lingerTry = Time.time + LingerRetry;
        Release(world, true);
    }

    void Release(Vector2 world, bool quiet = false)
    {
        if (Held <= 0) { if (Held == 0) HeldMat = 0; return; }
        var site = Sites?.At(world);
        var machine = Machines?.At(world);
        if (machine != null && IntoBowl(machine, world)) machine = null;
        if (Liquid) { ReleaseLiquid(world, machine, quiet); return; }
        if (site != null && site.Takes(HeldMat))
        {
            int used = Sites.Deliver(site, HeldMat, Held);
            audio.Play(GameAudio.Sfx.DropPile, 0.6f);
            Gfx.Debris(world, sim.MatTable[HeldMat].color, 4, 10f);
            LastDelivered += used;
            Held -= used;
            // the site's place may be solid by now: the surplus goes on top of it
            if (Held > 0) Machines.DropAt(site.Above, HeldMat, Held);
            Held = 0;
            HeldMat = 0;
            return;
        }
        if (site != null && machine == null && !quiet) Flash($"Стройке «{site.name}» нужно другое: {site.Progress}");
        if (machine != null)
        {
            // released over a machine: the load goes inside, what does not fit stays in the hand
            int taken = Machines.Insert(machine, HeldMat, Held, out string why);
            if (taken > 0)
            {
                audio.Play(GameAudio.Sfx.DropPile, 0.6f);
                Gfx.Debris(world, sim.MatTable[HeldMat].color, 4, 10f);
                LastInserted += taken;
            }
            Held -= taken;
            if (Held == 0) HeldMat = 0;
            if (why != null && !quiet) Flash(why);
            return;
        }
        if (!quiet) audio.Play(GameAudio.Sfx.DropPile, 0.7f);
        dropping = true;
        LetGo(world, 3, quiet);
    }

    readonly uint[] reachMask = new uint[(Reach.W * Reach.H + 31) / 32];

    /// The load falls into the free space around the cursor and never through a wall or a belt (Reach); what finds no
    /// room there stays in the hand. The cubes looked at are a few frames old when it lands: what was taken in the
    /// meantime is tried again.
    void LetGo(Vector2 at, int tries, bool quiet)
    {
        var block = Reach.Block(at);
        void NoRoom() { dropping = false; if (!quiet) Flash("Здесь не хватает места — остальное в захвате: отведите мышь туда, где свободно"); }
        sim.ReadBlock(block.x, block.y, block.width, block.height, (mats, flags) =>
        {
            // a poured cube takes a little more or less than PartPerCube particles: some cubes to spare
            int want = Liquid ? Mathf.CeilToInt(Held / FluidSim.PartPerCube * 1.1f) + 1 : Held;
            int found = Reach.Find(block, mats, flags, at, want, reachMask);
            if (found == 0) { NoRoom(); return; }
            bool ok = sim.DropInto(block, reachMask, HeldMat, Held, heldTemp, placed =>
            {
                if (quiet && placed > 0) audio.Play(GameAudio.Sfx.DropPile, 0.7f);
                Held = Mathf.Max(0, Held - placed);
                if (Held == 0) { HeldMat = 0; dropping = false; }
                else if (tries > 1 && found >= want) LetGo(at, tries - 1, quiet);
                else NoRoom();
            }, () => dropping = false);
            if (!ok) dropping = false;
        }, () => dropping = false);
    }

    /// A liquid goes into the cup of a casting machine, the tank of a mixer or a site that needs it, else where the hook lets go of it.
    void ReleaseLiquid(Vector2 world, Machine machine, bool quiet)
    {
        var site = Sites?.At(world);
        if (site != null && site.Takes(HeldMat))
        {
            int used = Sites.Pour(site, Held);
            if (used > 0) { audio.Play(GameAudio.Sfx.DropPile, 0.5f); LastDelivered += used; }
            Held -= used;
            if (Held == 0) HeldMat = 0;
            else if (!quiet) Flash($"«{site.name}»: {MaterialDB.Names[HeldMat].ToLowerInvariant()} больше не нужен — остальное в захвате");
            return;
        }
        if (machine != null)
        {
            int taken = Machines.PourIn(machine, HeldMat, Held, out string why);
            if (taken > 0) { audio.Play(GameAudio.Sfx.DropPile, 0.5f); LastInserted += taken; }
            Held -= taken;
            if (Held == 0) HeldMat = 0;
            if (why != null && !quiet) Flash(why);
            return;
        }
        if (!quiet) audio.Play(GameAudio.Sfx.DropPile, 0.5f);
        dropping = true;
        LetGo(world, 3, quiet);
    }

    public int LastDelivered;   // autotest: cubes the hook has brought to building sites

    // ------------------------------------------------------------ deconstruction
    Vector2Int lastDecon = new Vector2Int(int.MinValue, 0);
    bool deconStroke;

    WheelSystem.Wheel WheelAt(Vector2 world) => sim.Wheels.List.Find(w => Vector2.Distance(w.center, world) < w.radius);

    public int Refused;   // autotest: deconstructions refused (storage not empty)

    /// No cube under the cursor (as it was a frame ago).
    bool OpenAt => sim.ProbeData[0] <= 0f;

    public void Dismantle(Vector2 world, Vector2Int block)
    {
        if (DismantleThing(world, false)) return;
        swept.Clear();
        Sweep(block);
        DismantleCubes(world);
    }

    readonly HashSet<Vector2Int> swept = new HashSet<Vector2Int>();         // cubes the square has been over since the last frame

    void Sweep(Vector2Int block) { for (int i = 0; i < DeconSide * DeconSide; i++) swept.Add(block + new Vector2Int(i % DeconSide, i / DeconSide)); }

    /// Walls and lines; the bodies of machines, rigs and valves the square touches stay whole. However far the mouse has gone
    /// in a frame, it takes one order per 8 x 8 cubes.
    void DismantleCubes(Vector2 world)
    {
        const int M = 8;
        var parts = new Dictionary<Vector2Int, ulong>();
        foreach (var q in swept)
        {
            if (q.x < 0 || q.y < 0 || Machines.Covers(q) || drills.Covers(q) || Valves?.AtCube(q) != null) continue;
            var at = new Vector2Int(q.x / M, q.y / M);
            parts.TryGetValue(at, out ulong had);
            parts[at] = had | 1ul << (q.y % M * M + q.x % M);
        }
        foreach (var part in parts)
        {
            var mid = ((Vector2)part.Key + Vector2.one * 0.5f) * (M * Cube);
            if (parts.Count <= 4) mid = world;
            sim.Deconstruct(part.Key.x * M, part.Key.y * M, M, counts => Machines.RefundCubes(mid, counts), part.Value);
        }
        if (parts.Count > 0) audio.Play(GameAudio.Sfx.Dismantle, 0.6f);
    }

    /// Takes down what is under the cursor if it is a thing of its own; false: there are only cubes.
    bool DismantleThing(Vector2 world, bool sweep)
    {
        var st = Sites?.At(world);
        if (st != null)
        {
            Sites.Cancel(st);
            audio.Play(GameAudio.Sfx.Dismantle, 0.6f);
            return true;
        }
        var box = Signals?.At(world);
        if (box != null)
        {
            Machines.Refund(box.Center, Mat.CopperIngot, Signals.Remove(box));
            Machines.Refund(box.Center, SignalSystem.PriceOf(box.kind));
            audio.Play(GameAudio.Sfx.Dismantle, 0.6f);
            Gfx.Debris(box.Center, sim.MatTable[Mat.Stone].color, 5);
            return true;
        }
        var dose = Dosers?.At(world);
        if (dose != null)
        {
            Dosers.Remove(dose);
            Machines.Refund(dose.Center, BuildCatalog.OptionOf(BuildCatalog.Kind.Doser, Mat.Copper));
            audio.Play(GameAudio.Sfx.Dismantle, 0.6f);
            Gfx.Debris(dose.Head, sim.MatTable[Mat.Copper].color, 5);
            return true;
        }
        var mc = Machines?.At(world);
        if (mc != null)
        {
            if (mc.kind == MachineKind.Storage && mc.Total > 0)
            {
                Refused++;
                Flash($"Склад не пуст: внутри {mc.Total} — сначала вывезите всё лентой или захватом (G)");
                audio.PlayHit(MaterialDB.HitSound.Stone, 0.4f);
                return true;
            }
            Machines.Remove(mc);
            audio.Play(GameAudio.Sfx.Dismantle);
            Gfx.Debris(world, sim.MatTable[mc.mat].color, 10);
            return true;
        }
        var d = drills.At(world);
        if (d != null)
        {
            drills.Remove(d);
            Machines.Refund(d.Apex, d.body.Kept(d.Price));
            audio.Play(GameAudio.Sfx.Dismantle);
            Gfx.Debris(world, sim.MatTable[d.mat].color, 8);
            return true;
        }
        var v = Valves?.At(world);
        if (v != null)
        {
            sim.RemoveBuilt(v.pos.x, v.pos.y, N, v.cells);
            Valves.Remove(v);
            Machines.Refund(v.Center, MaterialDB.ItemOf[v.mat], v.body.Kept(BuildUI.ValvePrice));
            audio.Play(GameAudio.Sfx.Dismantle);
            Gfx.Debris(world, sim.MatTable[v.mat].color, 6);
            return true;
        }
        var dyn = Net?.DynamoAt(world);
        if (dyn != null)          // the dynamo first, a click elsewhere on the wheel takes both
        {
            Machines.Refund(dyn.center, BuildCatalog.OptionOf(BuildCatalog.Kind.Dynamo, dyn.dynamo));
            Net.SetDynamo(dyn, 0);
            audio.Play(GameAudio.Sfx.Dismantle);
            Gfx.Debris(dyn.center, sim.MatTable[Mat.Copper].color, 6);
            return true;
        }
        var w = WheelAt(world);
        if (w != null)
        {
            if (w.dynamo != 0) Machines.Refund(w.center, BuildCatalog.OptionOf(BuildCatalog.Kind.Dynamo, w.dynamo));
            sim.Wheels.Remove(w);
            Machines.Refund(w.center, MaterialDB.ItemOf[w.mat], BuildCatalog.CubePrice(w.Area / (Cube * Cube)));
            audio.Play(GameAudio.Sfx.Dismantle);
            Gfx.Debris(w.center, sim.MatTable[w.mat].color, 8);
            return true;
        }
        var lamp = Lamps?.At(world);
        if (lamp != null)
        {
            Lamps.Remove(lamp);
            if (lamp.left > lamp.Fuel.seconds - BuildUI.LampFresh) Machines.Refund(lamp.Center, MaterialDB.ItemOf[lamp.mat], 1);
            audio.Play(GameAudio.Sfx.Dismantle, 0.6f);
            Gfx.Debris(lamp.Center, sim.MatTable[Mat.Metal].color, 4);
            return true;
        }
        // poles and wires hang behind: only where nothing is in front, wires not while the mouse sweeps over walls
        if (Net != null && OpenAt)
        {
            var pole = Net.PoleAt(world);
            if (pole != null)
            {
                Net.RemovePole(pole);
                Machines.Refund(pole.Center, BuildUI.PolePrice(pole.sw != null));
                audio.Play(GameAudio.Sfx.Dismantle, 0.6f);
                Gfx.Debris(pole.Center, sim.MatTable[Mat.Wood].color, 5);
                return true;
            }
            var pump = Pipes?.PumpAt(world);
            if (pump != null)
            {
                Pipes.RemovePump(pump);
                audio.Play(GameAudio.Sfx.Dismantle, 0.6f);
                Gfx.Debris(world, sim.MatTable[Mat.Metal].color, 5);
                return true;
            }
            var tap = Pipes?.TapAt(world);
            if (tap != null)
            {
                Pipes.RemoveTap(tap);
                audio.Play(GameAudio.Sfx.Dismantle, 0.6f);
                Gfx.Debris(world, sim.MatTable[Mat.Copper].color, 5);
                return true;
            }
            var tube = sweep ? null : Tubes?.At(world);
            if (tube != null)
            {
                Tubes.TakeDown(tube);
                audio.Play(GameAudio.Sfx.Dismantle, 0.7f);
                Gfx.Debris(world, sim.MatTable[tube.mat].color, 7);
                return true;
            }
            var pipe = sweep ? null : Pipes?.At(world);
            if (pipe != null)
            {
                Pipes.Remove(pipe);
                audio.Play(GameAudio.Sfx.Dismantle, 0.6f);
                Gfx.Debris(world, sim.MatTable[pipe.mat].color, 5);
                return true;
            }
            var link = sweep ? null : Signals.LinkAt(world);
            if (link != null)
            {
                Signals.Disconnect(link);
                Machines.Refund(world, Mat.CopperIngot, SignalSystem.WirePrice(link.from.Center, link.to));
                audio.Play(GameAudio.Sfx.Dismantle, 0.5f);
                return true;
            }
            var wire = sweep ? null : Net.WireAt(world);
            if (wire != null)
            {
                Net.RemoveWire(wire);
                audio.Play(GameAudio.Sfx.Dismantle, 0.5f);
                return true;
            }
        }
        return false;
    }

    // ------------------------------------------------------------ drawing
    /// World overlays: cracks of damaged cubes, the cubes under the cursor, debris. Call after Gfx.SetView.
    public void DrawWorld()
    {
        HintRect = Rect.zero;
        DrawRadar();
        var cracks = ToolIcons.Cracks;
        foreach (var kv in damage)
        {
            var d = kv.Value;
            int need = MaterialDB.MineHits[d.mat];
            int stage = Mathf.Clamp(Mathf.CeilToInt(d.hits / (float)need * cracks.Length) - 1, 0, cracks.Length - 1);
            var r = Gfx.CubeRect(kv.Key.x, kv.Key.y);
            if (Time.time - d.last < 0.12f)      // a short shake on every hit, all cubes together
                r.position += new Vector2(Mathf.Sin(Time.time * 190f), Mathf.Cos(Time.time * 230f)) * (1f - (Time.time - d.last) / 0.12f) * 1.5f;
            Gfx.Fill(r, new Color(0, 0, 0, 0.06f + 0.22f * d.hits / need));
            GUI.DrawTextureWithTexCoords(r, cracks[stage], new Rect((kv.Key.x & 3) / 4f, (kv.Key.y & 3) / 4f, 0.25f, 0.25f));
        }
        if (!overUI && Current == Tool.Ignite)
        {
            var g = Gfx.ToGui(mouseWorld);
            float rr = IgniteRadius * Gfx.Ppc;
            Gfx.Frame(new Rect(g.x - rr, g.y - rr, rr * 2f, rr * 2f), new Color(1f, 0.6f, 0.2f, 0.45f), 1f);
        }
        if (Current == Tool.Repair) DrawDamaged();
        if (!overUI && Current == Tool.Mine)
        {
            var q = BuildUI.CubeAt(mouseWorld);
            DrawSpot(q, Ups.MineCells, new Color(1f, 1f, 1f, 0.55f), Mathf.Max(1f, Gfx.Ppc * 0.25f));
        }
        var hs = !overUI ? Sites?.At(mouseWorld) : null;
        var hm = !overUI ? Machines?.At(mouseWorld) : null;
        if (hs != null && Current == Tool.Deconstruct) Hint($"Отменить стройку «{hs.name}»" + (hs.Have > 0 ? $": принесённое ({hs.Have}) вернётся" : ""), false);
        else if (hs != null && !Quiet && (Current == Tool.None || Current == Tool.Grab))
        {
            bool fits = Held > 0 && hs.Takes(HeldMat);
            Hint($"<b>{(hs.replaces ? "Замена" : "Стройка")}: {hs.name}</b>\n{hs.Progress}\n" + (fits ? "Отпустите — отдать на стройку" : "Возьмётся со складов само, когда появится, или принесите захватом (G)"
                + (hs.Room > 0 ? $"\n{MaterialDB.Names[hs.also]}: только захватом или трубой — доведите её конец до стройки" : "")), false);
        }
        else if (hm != null && Current == Tool.Grab && Held > 0 && !IntoBowl(hm, mouseWorld))
        {
            foreach (var p in MachineSystem.Parts(hm.kind, hm.origin)) Gfx.Frame(MachineSystem.GuiRect(p), new Color(0.4f, 1f, 0.5f, 0.9f), 2f);
            Hint(Liquid ? (hm.kind == MachineKind.Caster ? "Отпустите — вылить в чашу" : hm.kind == MachineKind.Mixer ? MachineSystem.Pours(hm, HeldMat) ? "Отпустите — налить в смеситель" : "В смеситель наливают только воду" : "Жидкость сюда не нальёшь")
                : hm.kind == MachineKind.Storage ? "Отпустите — положить на склад" : hm.kind == MachineKind.Launcher ? "Отпустите — погрузить: улетит со следующим выстрелом" : hm.kind == MachineKind.Caster ? "Литейная машина принимает только расплав"
                : hm.kind == MachineKind.Accumulator ? "Аккумулятор хранит только заряд" : hm.well != null ? "Скважина берёт слитки со складов сама" : hm.electrode != null ? "Электрод берёт куски со складов сам" : hm.mirrors != null || hm.cooler != null || hm.gate != null || hm.wind != null || hm.knife != null || hm.trafo != null || hm.emitter != null || hm.photo != null ? "Сюда класть нечего" : hm.column != null || hm.burner != null ? "Сюда — только трубой" : hm.kind == MachineKind.Splitter || hm.kind == MachineKind.Crossing ? $"{MachineSystem.NameOf(hm.kind)} берёт груз только с ленты" : $"Отпустите — положить: {MachineSystem.NameOf(hm.kind).ToLowerInvariant()}", false);
        }
        if (hs == null && !overUI && Current == Tool.Deconstruct)
        {
            var dr = hm == null ? drills.At(mouseWorld) : null;
            var vv = dr == null && hm == null ? Valves?.At(mouseWorld) : null;
            var w = dr == null && vv == null && hm == null ? WheelAt(mouseWorld) : null;
            if (Signals.At(mouseWorld) is SignalSystem.Device box) Gfx.Frame(Gfx.CubeRect(box.pos.x, box.pos.y, SignalSystem.Side), new Color(1f, 0.35f, 0.3f, 0.9f), 2f);
            else if (Dosers?.At(mouseWorld) is DoserSystem.Doser dose) Gfx.Frame(MachineSystem.GuiRect(dose.Rect), new Color(1f, 0.35f, 0.3f, 0.9f), 2f);
            else if (hm != null)
            {
                bool locked = hm.kind == MachineKind.Storage && hm.Total > 0;
                foreach (var p in MachineSystem.Parts(hm.kind, hm.origin)) Gfx.Frame(MachineSystem.GuiRect(p), locked ? new Color(0.6f, 0.6f, 0.62f, 0.9f) : new Color(1f, 0.35f, 0.3f, 0.9f), 2f);
                if (locked) Hint($"Склад не пуст: внутри {hm.Total}.\nРазобрать нельзя — сначала вывезите всё лентой или захватом (G)", true);
                else Hint(hm.Total > 0 ? $"Разобрать: содержимое ({hm.Total}) высыплется" : $"Разобрать {MachineSystem.ObjectOf(hm.kind)}", false);
            }
            else if (dr != null)
                Gfx.Frame(Gfx.WorldRect((dr.ShaftX - 1) * Cube, dr.pos.y * Cube, (dr.ShaftX + dr.w + 1) * Cube, (dr.pos.y + DrillSystem.Height) * Cube), new Color(1f, 0.35f, 0.3f, 0.9f), 2f);
            else if (vv != null) Gfx.Frame(Valves.GuiRect(vv), new Color(1f, 0.35f, 0.3f, 0.9f), 2f);
            else if (w == null && Lamps?.At(mouseWorld) is LampSystem.Lamp lamp) Gfx.Frame(Gfx.CubeRect(lamp.pos.x, lamp.pos.y, LampSystem.Side), new Color(1f, 0.35f, 0.3f, 0.9f), 2f);
            else if (w != null && Net?.DynamoAt(mouseWorld) == w)
            {
                float ring = PowerSystem.RingOf(w.hub);
                Gfx.Frame(Gfx.WorldRect(w.center.x - ring, w.center.y - ring, w.center.x + ring, w.center.y + ring), new Color(1f, 0.35f, 0.3f, 0.9f), 2f);
            }
            else if (w == null && OpenAt && Net?.PoleAt(mouseWorld) is PowerSystem.Pole pole)
                Gfx.Frame(MachineSystem.GuiRect(pole.Rect), new Color(1f, 0.35f, 0.3f, 0.9f), 2f);
            else if (w == null && OpenAt && Net?.WireAt(mouseWorld) is PowerSystem.Wire wire)
                for (int i = 0; i < 16; i++) Gfx.WorldLine(PowerSystem.At(wire, i / 16f), PowerSystem.At(wire, (i + 1) / 16f), 0.8f, new Color(1f, 0.35f, 0.3f, 0.9f));
            else if (w != null)
            {
                var r = Gfx.WorldRect(w.center.x - w.radius, w.center.y - w.radius, w.center.x + w.radius, w.center.y + w.radius);
                Gfx.Frame(r, new Color(1f, 0.35f, 0.3f, 0.9f), 2f);
            }
            else
            {
                var b = BlockAt(mouseWorld);
                var r = Gfx.CubeRect(b.x, b.y, DeconSide);
                Gfx.Fill(r, new Color(1f, 0.3f, 0.25f, 0.18f));
                Gfx.Frame(r, new Color(1f, 0.35f, 0.3f, 0.8f), Mathf.Max(1f, Gfx.Ppc * 0.25f));
            }
            if (Time.unscaledTime - deconShown < 1.5f) Hint($"Разбор: {DeconSide}×{DeconSide} кубов", false);
        }
        Gfx.DrawDebris();
    }

    /// Outline of a spot of cubes.
    static void DrawSpot(Vector2Int q, Vector2Int[] cells, Color c, float w)
    {
        if (spotOf != cells) { spotOf = cells; spot = new HashSet<Vector2Int>(cells); }
        foreach (var d in cells)
        {
            var r = Gfx.CubeRect(q.x + d.x, q.y + d.y);
            if (!spot.Contains(d + Vector2Int.left)) Gfx.Fill(new Rect(r.x, r.y, w, r.height), c);
            if (!spot.Contains(d + Vector2Int.right)) Gfx.Fill(new Rect(r.xMax - w, r.y, w, r.height), c);
            if (!spot.Contains(d + Vector2Int.up)) Gfx.Fill(new Rect(r.x, r.y, r.width, w), c);
            if (!spot.Contains(d + Vector2Int.down)) Gfx.Fill(new Rect(r.x, r.yMax - w, r.width, w), c);
        }
    }
    static Vector2Int[] spotOf;
    static HashSet<Vector2Int> spot;

    GUIStyle hintStyle;

    /// Popup next to the cursor (what the tool would do to the machine under it).
    void Hint(string text, bool warn)
    {
        if (hintStyle == null)
        {
            hintStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, richText = true, wordWrap = true, padding = new RectOffset(8, 8, 5, 5) };
            hintStyle.normal.textColor = new Color(0.94f, 0.94f, 0.92f);
        }
        var g = Gfx.ToGui(mouseWorld);
        const float w = 300f;
        float h = hintStyle.CalcHeight(new GUIContent(text), w);
        var r = new Rect(Mathf.Min(g.x + 22, Screen.width - w - 4), Mathf.Max(4, g.y - h - 12), w, h);
        HintRect = r;
        Gfx.Fill(r, warn ? new Color(0.35f, 0.06f, 0.04f, 0.92f) : new Color(0.08f, 0.08f, 0.1f, 0.9f));
        Gfx.Frame(r, warn ? new Color(1f, 0.45f, 0.35f, 0.9f) : new Color(1f, 0.8f, 0.35f, 0.6f));
        GUI.Label(r, text, hintStyle);
    }

    /// The tool icon replaces the system cursor while a tool is picked and the mouse is over the world.
    public bool CursorShown => Current != Tool.None && !overUI;

    public void DrawCursor(Vector2 mouseGui, GUIStyle label)
    {
        HeldRect = Rect.zero;
        if (!CursorShown) return;
        Texture2D icon;
        Vector2 hot, pivot;   // hotspot and swing pivot in icon fractions (GUI, y down)
        switch (Current)
        {
            case Tool.Grab: icon = ToolIcons.Hook; hot = new Vector2(0.39f, 0.8f); pivot = new Vector2(0.5f, 0.1f); break;
            case Tool.Deconstruct: icon = ToolIcons.Wrench; hot = new Vector2(0.7f, 0.3f); pivot = new Vector2(0.17f, 0.83f); break;
            case Tool.Repair: icon = ToolIcons.Hammer; hot = new Vector2(0.80f, 0.42f); pivot = new Vector2(0.2f, 0.85f); break;
            case Tool.Ignite: icon = ToolIcons.Torch; hot = new Vector2(.50f,.29f); pivot = new Vector2(.375f,.91f); break;
            case Tool.Radar: icon = ToolIcons.Radar; hot = new Vector2(0.5f, 0.45f); pivot = new Vector2(0.5f, 0.5f); break;
            default:
                int m = (int)sim.ProbeData[0];
                if (m == Mat.Wood || m == Mat.Leaves || m == Mat.Logs || m == Mat.Litter) { icon = ToolIcons.Axe; hot = new Vector2(.81f,.39f); pivot = new Vector2(.21f,.89f); }
                else if (m == Mat.Dirt || m == Mat.LooseDirt || m == Mat.Sand) { icon = ToolIcons.Shovel; hot = new Vector2(0.12f, 0.88f); pivot = new Vector2(0.83f, 0.17f); }
                else { icon = ToolIcons.Pickaxe; hot = new Vector2(0.67f, 0.33f); pivot = new Vector2(0.15f, 0.85f); }
                break;
        }
        float size = Bare ? Screen.width / 14f : 44f;
        var r = new Rect(mouseGui.x - hot.x * size, mouseGui.y - hot.y * size, size, size);
        // swing: a quick strike forward, then back
        float s = swing;
        float ang = s > 0.75f ? Mathf.Lerp(0f, 32f, (1f - s) / 0.25f) : Mathf.Lerp(0f, 32f, s / 0.75f);
        if (Current == Tool.Mine && icon == ToolIcons.Shovel) ang = -ang;
        var m0 = Ui.Matrix;
        if (Mathf.Abs(ang) > 0.01f)
            Gfx.Rotate(ang, new Vector2(r.x + pivot.x * size, r.y + pivot.y * size));
        GUI.DrawTexture(r, icon);
        Ui.Matrix = m0;

        if (Current == Tool.Grab && Held > 0)
        {
            var sw = Bare ? new Rect(mouseGui.x + size * 0.35f, mouseGui.y + size * 0.1f, size * 0.6f, size * 0.6f) : new Rect(mouseGui.x + 14, mouseGui.y + 7, 20, 20);
            GUI.DrawTexture(sw, ToolIcons.Item(HeldMat));
            if (Bare) return;
            string txt = $"{MaterialDB.Names[HeldMat]} {HeldText}";
            var lr = new Rect(sw.xMax + 4, sw.y, 220, 20);
            Gfx.Fill(new Rect(lr.x - 2, lr.y + 1, label.CalcSize(new GUIContent(txt)).x + 6, 18), new Color(0, 0, 0, 0.55f));
            GUI.Label(lr, txt, label);
            HeldRect = new Rect(sw.x, sw.y, lr.x - sw.x + label.CalcSize(new GUIContent(txt)).x + 4, 20);
        }
    }

    // ------------------------------------------------------------ buttons (Hud places them)

    /// Draws a tool button; returns the hover text if the mouse is over it.
    public string DrawButton(Rect r, Tool t, Texture2D icon, string name, string key, string hint, GUIStyle caption, bool locked = false)
    {
        bool on = Current == t;
        var prev = GUI.backgroundColor;
        GUI.backgroundColor = on ? new Color(1f, 0.8f, 0.35f) : Color.white;
        if (GUI.Button(r, GUIContent.none)) Select(t);
        GUI.backgroundColor = prev;
        if (on) Gfx.Frame(r, new Color(1f, 0.78f, 0.3f), 2f);
        if (locked) GUI.color = new Color(0.45f, 0.47f, 0.52f, 0.9f);
        float s = r.height - 22f;
        GUI.DrawTexture(new Rect(r.center.x - s * 0.5f, r.y + 3, s, s), icon);
        GUI.color = Color.white;
        if (t == Tool.Radar && radarWait > 0f && !locked)       // the rest left: a shade that sinks, and the seconds
        {
            float left = (r.height - 4f) * RadarShare;
            Gfx.Fill(new Rect(r.x + 2f, r.yMax - 2f - left, r.width - 4f, left), new Color(0.05f, 0.09f, 0.12f, 0.62f));
            GUI.Label(new Rect(r.x, r.y + s * 0.5f - 6f, r.width, 20f), $"<b><color=#fff>{Mathf.CeilToInt(radarWait)} с</color></b>", caption);
        }
        if (locked) GUI.DrawTexture(new Rect(r.center.x + s * 0.25f, r.y + s - 14, 18, 18), ToolIcons.Lock);
        GUI.Label(new Rect(r.x, r.yMax - 19, r.width, 18), $"{name} <color=#888>{key}</color>", caption);
        return r.Contains(Event.current.mousePosition) ? $"<b>{name}</b>  <color=#aaa>{key}</color>\n{hint}" : null;
    }
}
