using System;
using System.Collections.Generic;
using UnityEngine;

/// Drills: a rig 6 cubes wide whose head digs the four columns between its legs (the big one: 14 and twelve), one 4 x 4
/// block (row; the big one: three blocks side by side) per trip (a row with a rich vein in it again and again, until its ore runs out): it goes down the shaft, drills the next tile out (all materials of the tile, mixed),
/// rides up with the load and tips it into the bowl on top. The bowl holds real loose cubes: the grab hook takes them,
/// and belts at the two outlets, left and right, are fed from its bottom row (PortK, bowl outputs). A full bowl stops
/// the drill. The deeper the shaft, the longer the trips. Digging is
/// 10x slower than the player: the head lands one hit every 2 s (the player up to 5 per second).
public partial class DrillSystem
{
    const int N = BuildCatalog.N, Cube = FluidSim.Cube;
    public const int BowlH = 5, Floor = N;       // cubes: inner height of the bowl, row of its floor
    public const int BigW = 3 * N;               // cubes: shaft of the big one; an ordinary one's is N
    public const int Height = Floor + 1 + BowlH;
    static int BodyCubes(int w) => 2 * Height + w;
    public static int ShaftW(bool big) => big ? BigW : N;
    public const int MaxDepth = 120;              // tiles below the rig: down to the hardest rock (WorldConfig.strata)
    public const int Reach = 2;                   // cubes the head goes further down when the top of the row is empty
    public const float HitsPerSecond = 0.5f;      // player: 1 / PlayerTools.HitInterval = 5
    public const float HeadSpeed = 16f;           // units/s along the shaft
    const float DumpTime = 0.7f;

    public enum State { Probe, WaitProbe, Down, Dig, WaitDig, Up, Dump, Blocked }

    public class Drill : IPowered
    {
        public float Power { get; set; } = 1f;     // share of the current it asks for (IPowered)
        public bool Electric => Price.watts > 0f;
        /// What it does without current it does slowly; nothing while it waits for something else.
        public float Wants => Electric && Runs && site == null && state != State.Blocked ? Price.watts : 0f;
        public Vector2Int pos;           // bottom-left cube of the shaft in the rig row; rows are blocks of N cubes, the rig is row 0
        public int mat;                  // what it is built from
        public int w = N;                // cubes: width of its shaft
        public bool Big => w > N;
        public string Name => Big ? "Большой бур" : "Бур";
        public RectInt Foot => Footprint(pos, w);
        public Rect WorldRect { get { var f = Foot; return new Rect((Vector2)f.position * Cube, (Vector2)f.size * Cube); } }
        public int cut;                  // blocks of the row dug out, and those whose count has come back
        public int counted;
        public bool running = true;
        public bool Off;                 // told to stand still by a signal (SignalSystem)
        public bool Runs => running && !Off;
        public State state = State.Probe;
        public float headY;              // world units, bottom of the head
        public float timer, need;
        public int target;               // row being drilled (negative: below the rig)
        public int lower;                // cubes the head stands below that row (Reach): it digs as many layers of the next one
        public readonly List<int> rich = new List<int>();   // cubes of a rich vein in that row (index in the world)
        public readonly List<int> seep = new List<int>();   // cubes of a deposit in it: their liquid runs out
        public int deepest;              // lowest row cleared so far
        public readonly int[] load = new int[Mat.Count];   // by loose material
        public MaterialDB.HitSound digSound;
        public Color digColor;
        public string status = "";
        public string Status => Wants <= 0f || Power > 0.98f ? status : status + (Power < PowerSystem.Dead ? " · без тока" : $" · тока {Power * 100f:0}%");
        public readonly Body body = new Body();
        public string stuck;             // why it cannot go on, for the log; null: it can
        public Site site;                // being rebuilt from another material: stands still until that is done
        public BuildCatalog.Option Price => PriceOf(w, mat);
        public float speed = 1f;         // of its material
        /// Of its own, with what has been bought and the current it gets.
        public float Pace => speed * Upgrades.Now.DrillSpeed * Price.Rate(Power);
        public float nextHit;

        public int ShaftX => pos.x;                         // first cube of the shaft
        public int RowY(int row) => pos.y + row * N;        // bottom cube of a row
        public int DigY => RowY(target) - lower;            // bottom cube of the block being drilled
        public float ParkY => RowY(0) * Cube;      // head parked between the legs, under the bowl
        public int dropping;                       // drops into the bowl whose result is not read yet
        public float CenterX => (ShaftX + w * 0.5f) * Cube;
        public int Depth => 1 - deepest;                    // blocks drilled
        public int LoadTotal { get { int s = 0; foreach (int v in load) s += v; return s; } }
        public Vector2 Apex => new Vector2(CenterX, (pos.y + Height + 1) * Cube);     // right above the bowl
    }

    public readonly List<Drill> List = new List<Drill>();
    public Drill Selected;
    public Deposits Deposits;
    readonly FluidSim sim;
    readonly GameAudio audio;

    public DrillSystem(FluidSim sim, GameAudio audio) { this.sim = sim; this.audio = audio; }

    public void Clear() { List.Clear(); Selected = null; richLeft.Clear(); }

    /// Ore left in the cubes of rich veins that have been drilled (index in the world); the others are untouched.
    readonly Dictionary<int, int> richLeft = new Dictionary<int, int>();
    int LeftIn(int cube) => richLeft.TryGetValue(cube, out int n) ? n : WorldConfig.Current.rich.yield;

    /// Ore left in the rich cubes the drill is working on.
    public int RichLeft(Drill d) { int s = 0; foreach (int q in d.rich) s += LeftIn(q); return s; }

    /// The material of a drill out of a save: the big one was sold in others before.
    public static int MakeNow(int w, int mat) => w > N && !System.Array.Exists(BuildCatalog.Find(BuildCatalog.Kind.BigDrill).options, o => o.mat == mat) ? Mat.Metal : mat;
    public static BuildCatalog.Option PriceOf(int w, int mat) => BuildCatalog.OptionOf(w > N ? BuildCatalog.Kind.BigDrill : BuildCatalog.Kind.Drill, mat);

    /// The rig's cubes: legs, shaft (w cubes wide) between them and the bowl.
    public static RectInt Footprint(Vector2Int pos, int w) => new RectInt(pos.x - 1, pos.y, w + 2, Height);
    public static Rect BodyRect(Drill d) { var r = d.Foot; return new Rect(r.x * Cube, r.y * Cube, r.width * Cube, r.height * Cube); }
    /// Its built cubes, local to the footprint.
    public static bool Body(int w, int x, int y) => x == 0 || x == w + 1 || y == Floor;
    public static RectInt Bowl(Vector2Int pos, int w) => new RectInt(pos.x, pos.y + Floor + 1, w, BowlH);
    /// Outlet on a side (-1 left, 1 right): the cube of the bowl's wall level with its bottom row...
    public static Vector2Int PortCube(Vector2Int pos, int w, int side) => new Vector2Int(side < 0 ? pos.x - 1 : pos.x + w, pos.y + Floor + 1);
    /// ...and the end of a belt that takes from it.
    public static Vector2Int BeltFoot(Vector2Int pos, int w, int side) => PortCube(pos, w, side) + new Vector2Int(side, -1);

    public bool Overlaps(RectInt cubes) => List.Exists(d => d.Foot.Overlaps(cubes));
    public bool Covers(Vector2Int cube) => List.Exists(d => d.Foot.Contains(cube));

    public Drill At(Vector2 world)
    {
        foreach (var d in List)
        {
            float x0 = (d.ShaftX - 1) * Cube, x1 = (d.ShaftX + d.w + 1) * Cube;
            float y0 = Mathf.Min(d.headY, d.pos.y * Cube), y1 = (d.pos.y + Height) * Cube;
            bool inRig = world.x >= x0 && world.x < x1 && world.y >= d.pos.y * Cube && world.y < y1;
            bool inShaft = world.x >= d.ShaftX * Cube && world.x < (d.ShaftX + d.w) * Cube && world.y >= y0 && world.y < y1;
            if (inRig || inShaft) return d;
        }
        return null;
    }

    /// Places a rig whose shaft starts at the cube `pos`: two legs next to the shaft and a bowl on them.
    /// `spill` takes the loose cubes that lay where it goes.
    public Drill Add(Vector2Int pos, int mat, Action<int[]> spill, int w = N)
    {
        var d = new Drill { pos = pos, mat = mat, w = w, deepest = 1 };
        d.speed = d.Price.speed;
        d.headY = d.ParkY;
        d.body.Rest(3f);        // the cubes are put up within a few frames
        List.Add(d);
        var r = d.Foot;
        sim.ClearLoose(r.x, r.y, r.width, r.height, ulong.MaxValue, spill, () => ForBody(pos, w, (cx, cy, mask) => BuildTile(d, cx, cy, mask)));
        return d;
    }

    /// The body can burn or melt: a rig that lost too much of it (Bodies.cs) is gone, its load falls out.
    void CheckBodies()
    {
        foreach (var rig in List)
        {
            if (GameClock.Now < rig.body.nextCheck) continue;
            var d = rig;
            if (!d.body.Look(sim, d.Foot, BodyCubes(d.w), d.mat, () => List.Contains(d), melted =>
            {
                bool fire = d.body.burning > 0 && !melted;
                Remove(d, melted);
                Gfx.Debris(d.Apex, sim.MatTable[d.mat].color, 12);
                Alerts.Tell(melted || fire ? Alerts.Kind.Fire : Alerts.Kind.Wreck, Alerts.Level.Red, d.Name + (melted ? " расплавился" : fire ? " сгорел" : " разрушен"), BodyRect(d));
            })) return;
        }
    }

    void BuildTile(Drill d, int cx, int cy, ulong mask) => sim.BuildShape(cx, cy, N, mask, d.mat, BuildCatalog.HousingFlags(d.Foot.min),
        BuildCatalog.PaidPerCube(sim.MatTable, d.Price, BodyCubes(d.w)));

    static void ForBody(Vector2Int pos, int w, Action<int, int, ulong> block)
    {
        for (int by = 0; by < Height; by += N)
        for (int bx = 0; bx < w + 2; bx += N)
        {
            ulong mask = 0;
            for (int i = 0; i < N * N; i++)
            {
                int x = bx + i % N, y = by + i / N;
                if (x < w + 2 && y < Height && Body(w, x, y)) mask |= 1ul << i;
            }
            block(pos.x - 1 + bx, pos.y + by, mask);
        }
    }

    /// The same rig from another material: depth, load and settings stay.
    public void Rebuild(Drill d, int mat)
    {
        d.mat = mat;
        d.speed = d.Price.speed;
        d.stuck = null;
        d.body.Rest(3f);
        ForBody(d.pos, d.w, (cx, cy, mask) => { sim.RemoveBuilt(cx, cy, N, mask); BuildTile(d, cx, cy, mask); });
    }

    /// Puts back the cubes its body has lost; `spill` takes what set or lies in their place.
    public void Mend(Drill d, Action<int[]> spill)
    {
        ForBody(d.pos, d.w, (cx, cy, mask) => sim.ClearPlace(cx, cy, N, mask, spill, () => { if (List.Contains(d)) BuildTile(d, cx, cy, mask); }));
        d.body.Rest(2f);
    }

    /// Takes the rig down (the caller gives its price back) or lets it melt; the load falls out.
    public void Remove(Drill d, bool melt = false)
    {
        List.Remove(d);
        if (Selected == d) Selected = null;
        ForBody(d.pos, d.w, (cx, cy, mask) => { if (melt) sim.MeltDown(cx, cy, N, mask, d.body.mean); else sim.RemoveBuilt(cx, cy, N, mask); });
        for (int m = 1; m < Mat.Count; m++)
            if (d.load[m] > 0) sim.Drop(new Vector2(d.CenterX, d.ParkY + Cube), m, d.load[m], 20f, _ => { });
    }

    // ------------------------------------------------------------ simulation
    public void Update(float dt, Rect viewWorld)
    {
        CheckBodies();
        for (int i = 0; i < List.Count; i++)
        {
            var d = List[i];
            if (d.site != null) { d.status = "Перестраивается"; continue; }
            if (d.stuck != null && d.Runs) Alerts.Trouble(Alerts.Kind.Drill, Alerts.Level.Yellow, d.stuck, BodyRect(d));
            Step(d, d.state == State.Blocked ? dt : dt * d.Pace, viewWorld);
        }
    }

    void Step(Drill d, float dt, Rect view)
    {
        switch (d.state)
        {
            case State.Probe:
                if (!d.Runs) { d.status = d.running ? "Остановлен сигналом" : "Остановлен"; return; }
                Probe(d);
                break;
            case State.Down:
                d.status = $"Спуск к блоку {1 - d.target}";
                d.headY -= HeadSpeed * dt;
                float stop = (d.DigY + N) * Cube;
                if (d.headY <= stop) { d.headY = stop; d.state = State.Dig; d.timer = 0; d.nextHit = 0; }
                break;
            case State.Dig:
                if (!d.Runs) { d.status = d.running ? "Остановлен сигналом" : "Остановлен"; return; }
                d.timer += dt;
                d.status = $"Бурит: {Mathf.FloorToInt(d.timer / d.need * 100f)}%" + (d.rich.Count > 0 ? $" · богатая жила, осталось {RichLeft(d)}" : "");
                if (d.timer >= d.nextHit)
                {
                    d.nextHit += 1f / HitsPerSecond;
                    var hitAt = new Vector2(d.CenterX + UnityEngine.Random.Range(-0.75f, 0.75f) * d.w, d.headY);
                    Gfx.Debris(hitAt, d.digColor, 5, 16f);
                    if (view.Contains(hitAt)) audio.PlayHit(d.digSound, 0.35f);
                }
                if (d.timer < d.need) break;
                while (d.cut * N < d.w && sim.DrillOut(d.ShaftX + d.cut * N, d.DigY, N, Spent(d, d.cut * N), counts => OnDug(d, counts))) d.cut++;
                if (d.cut * N >= d.w) d.state = State.WaitDig;
                break;
            case State.Up:
                d.status = d.LoadTotal > 0 ? $"Подъём с грузом ({d.LoadTotal})" : "Подъём";
                d.headY += HeadSpeed * dt;
                if (d.headY >= d.ParkY) { d.headY = d.ParkY; d.state = d.LoadTotal > 0 ? State.Dump : State.Probe; d.timer = 0; d.nextHit = 0; }
                break;
            case State.Dump:
                d.timer += dt;
                if (d.timer < DumpTime) d.status = "Выгрузка";
                else if (d.dropping > 0) break;
                else if (d.LoadTotal == 0) d.state = State.Probe;
                else if (d.timer >= d.nextHit) { Dump(d); d.nextHit = d.timer + 0.5f; }
                break;
            case State.Blocked:
                d.timer -= dt;
                if (d.timer <= 0) d.state = State.Probe;
                break;
        }
    }

    /// Finds the next tile to drill: the highest one in the shaft holding anything (loose material that slid
    /// back in is taken first), else the next tile below the deepest cleared one. When only the lower layers of that tile
    /// hold something, the head goes down through the empty ones, Reach at most, and digs as much of the tile below:
    /// a bump or a handful of earth does not cost a trip of its own. What it cannot dig there stops it, not the drill.
    void Probe(Drill d)
    {
        if (-d.deepest >= MaxDepth || d.RowY(d.deepest - 1) < N)
        {
            d.status = "Достигнута предельная глубина";
            d.stuck = "Бур закончил: глубже не достаёт";
            d.state = State.Blocked;
            d.timer = 5f;
            return;
        }
        d.state = State.WaitProbe;
        int r0 = d.deepest - 1;
        int under = r0 > -MaxDepth ? Mathf.Clamp(d.RowY(r0) - N, 0, Reach) : 0;      // layers read below the lowest row
        int y0 = d.RowY(r0) - under, w = d.w;
        sim.ReadBlock(d.ShaftX, y0, w, (1 - r0) * N + under, (mats, flags) =>
        {
            if (!List.Contains(d) || d.state != State.WaitProbe) return;
            bool Empty(int y) { for (int x = 0; x < w; x++) if (mats[y * w + x] != 0) return false; return true; }
            bool Built(int y) { for (int x = 0; x < w; x++) if (mats[y * w + x] != 0 && (flags[y * w + x] & 1u) != 0) return true; return false; }
            int Tough(int y)        // the hardest of what this drill does not take; 0: takes all
            {
                int tough = 0;
                for (int x = 0; x < w; x++)
                {
                    int m = (int)mats[y * w + x];
                    if (m != 0 && MaterialDB.Grade[m] > d.Price.grade && (tough == 0 || MaterialDB.Grade[m] > MaterialDB.Grade[tough])) tough = m;
                }
                return tough;
            }
            for (int r = 0; r >= r0; r--)
            {
                int row = d.RowY(r) - y0, free = 0;       // layers of what was read
                while (free < N && Empty(row + N - 1 - free)) free++;
                if (free == N) continue;
                int tough = 0;
                for (int y = row; y < row + N; y++)
                {
                    if (Built(y))
                    {
                        d.status = "Упёрся в постройку";
                        d.stuck = "Бур встал: под ним постройка";
                        d.state = State.Blocked;
                        d.timer = 2f;
                        return;
                    }
                    int m = Tough(y);
                    if (m != 0 && (tough == 0 || MaterialDB.Grade[m] > MaterialDB.Grade[tough])) tough = m;
                }
                if (tough != 0)
                {
                    d.status = $"<color=#ffc060>{MaterialDB.Names[tough]}</color>: {Needs(tough)}";
                    d.stuck = $"Бур встал. {MaterialDB.Names[tough]}: {Needs(tough)}";
                    d.state = State.Blocked;
                    d.timer = 2f;
                    return;
                }
                int lower = 0;
                while (lower < Mathf.Min(free, Reach) && lower < row && !Built(row - lower - 1) && Tough(row - lower - 1) == 0) lower++;
                int hits = 0, hardest = 0;
                d.rich.Clear();
                d.seep.Clear();
                for (int i = (row - lower) * w; i < (row - lower + N) * w; i++)
                {
                    int m = (int)mats[i];
                    if (m == 0) continue;
                    int cube = (y0 + i / w) * FluidSim.CubesW + d.ShaftX + i % w;
                    if (Deposits != null && Deposits.Holds(m)) d.seep.Add(cube);
                    if ((flags[i] & FluidSim.FlagRich) != 0) d.rich.Add(cube);
                    int h = Mathf.Max(1, MaterialDB.MineHits[m]);
                    if (h > hits) { hits = h; hardest = m; }
                }
                d.stuck = null;
                d.target = r;
                d.lower = lower;
                d.need = hits / HitsPerSecond;
                d.digSound = MaterialDB.Sound[hardest];
                d.digColor = sim.MatTable[hardest].color;
                d.state = d.headY > (d.DigY + N) * Cube ? State.Down : State.Dig;
                d.timer = 0; d.nextHit = 0; d.cut = d.counted = 0;
                return;
            }
            d.deepest = r0;          // nothing left in the shaft: the next tile down was empty (a cave), go on
            d.state = State.Probe;
        });
    }

    static readonly string[] Better = { "", "медный бур или лучше", "железный бур или лучше", "железный бур или лучше", "стальной бур" };
    /// Which drill takes a rock that is too hard for a wooden one.
    public static string Needs(int mat) => MaterialDB.Grade[mat] >= MaterialDB.NoDrill ? "не бурится" : "нужен " + Better[Mathf.Clamp(MaterialDB.Grade[mat], 0, Better.Length - 1)];

    /// The rich cubes of a block of the row (bit y * N + x; `from`: its first column) that give their last ore this time.
    ulong Spent(Drill d, int from)
    {
        ulong mask = 0;
        foreach (int q in d.rich)
        {
            int x = q % FluidSim.CubesW - d.ShaftX - from;
            if (x >= 0 && x < N && LeftIn(q) <= 1) mask |= 1ul << ((q / FluidSim.CubesW - d.DigY) * N + x);
        }
        return mask;
    }

    /// A block of the row is out; with the last one of them the head goes up.
    /// Every rich cube gives one cube of ore a trip and stays where it is until it has given all of it.
    void OnDug(Drill d, int[] counts)
    {
        for (int m = 1; m < Mat.Count; m++)
        {
            int n = counts[m] + counts[Mat.Count + m];
            if (n <= 0) continue;
            int loose = MaterialDB.LooseOf[m] != 0 ? MaterialDB.LooseOf[m] : MaterialDB.IsPowder(m) ? m : Mat.Gravel;
            d.load[loose] += n;
        }
        if (++d.counted * N < d.w) return;
        foreach (int q in d.rich)
        {
            int left = LeftIn(q) - 1;
            if (left > 0) richLeft[q] = left; else richLeft.Remove(q);
        }
        if (d.seep.Count > 0) Deposits.Dug(d.seep);
        d.seep.Clear();
        if (!List.Contains(d)) return;
        d.deepest = Mathf.Min(d.deepest, d.target);
        d.state = State.Up;
    }

    /// Tips the load into the bowl; what does not fit waits in the head and is tried again.
    void Dump(Drill d)
    {
        if (d.nextHit > 0f) d.status = $"Чаша полна, груз ждёт ({d.LoadTotal})";
        else audio.Play(GameAudio.Sfx.DropPile, 0.5f);
        for (int m = 1; m < Mat.Count; m++)
        {
            int n = d.load[m], mat = m;
            if (n <= 0) continue;
            d.dropping++;
            d.load[mat] = 0;
            void Back(int rest)
            {
                d.dropping--;
                if (List.Contains(d)) d.load[mat] += rest;
                else if (rest > 0) sim.Drop(d.Apex, mat, rest, 20f, _ => { });
            }
            if (!sim.DropIn(Bowl(d.pos, d.w), mat, n, 20f, placed => Back(n - placed))) Back(n);
        }
    }

    // ------------------------------------------------------------ drawing (OnGUI, after Gfx.SetView)


    public void Draw(FluidSim sim, Drill hover)
    {
        foreach (var d in List)
        {
            DrawRig(d, sim.MatTable[d.mat].color, d == hover || d == Selected, 1f);
            DrawPorts(d.pos, d.w, d.site == null, 1f);
        }
    }

    public static void DrawPorts(Vector2Int pos, int w, bool open, float alpha)
    {
        for (int side = -1; side <= 1; side += 2)
            MachineSystem.DrawPort(new Port { cube = PortCube(pos, w, side), dir = side < 0 ? 1 : 3, output = true }, open, alpha);
    }

    /// Pulley under the bowl, cable, head and load (the legs and the bowl are cubes of the world); also used (transparent) as the placement ghost.
    public static void DrawRig(Drill d, Color matColor, bool highlight, float alpha, bool blocked = false)
    {
        float c = Cube, mid = d.CenterX, floor = d.pos.y*c;
        float headTop = d.headY + 3*c;
        float x0 = mid-(d.w-.4f), x1 = mid+(d.w-.4f);
        var old = GUI.color;
        GUI.color = old * (blocked ? new Color(1,.45f,.38f,alpha) : new Color(1,1,1,alpha));
        if (headTop < floor+7)
        {
            Gfx.WorldLine(new Vector2(mid,floor+7),new Vector2(mid,headTop),.68f,new Color(.12f,.15f,.21f,alpha));
            Gfx.WorldLine(new Vector2(mid-.1f,floor+7),new Vector2(mid-.1f,headTop),.24f,new Color(.8f,.72f,.52f,alpha));
        }
        GUI.DrawTexture(Gfx.WorldRect(mid-d.w-2,floor,mid+d.w+2,floor+Height*c),
            WorkshopArt.DrillFrame(d.mat,matColor,d.w));
        int frame = d.state==State.Dig ? (int)(GameClock.Now*18)%6 : 0;
        for (int k = 0; k * N < d.w; k++)      // the big one: three bits in a row, out of step
            GUI.DrawTexture(Gfx.WorldRect(x0+k*(x1-x0)*N/d.w,d.headY,x0+(k+1)*(x1-x0)*N/d.w,headTop),WorkshopArt.DrillBit((frame+k*2)%6));
        GUI.color = old;
        // load riding on top of the head, striped by material
        int total = d.LoadTotal;
        if (total > 0 && alpha >= 1f)
        {
            float h = Mathf.Min(1f, total / (float)(N * d.w)) * c;
            float x = x0;
            for (int m = 1; m < Mat.Count; m++)
            {
                if (d.load[m] <= 0) continue;
                float w = (x1 - x0) * d.load[m] / total;
                Gfx.Fill(Gfx.WorldRect(x, headTop, x + w, headTop + h), MaterialColor(m));
                x += w;
            }
        }
        if (highlight)
        {
            var r = Gfx.WorldRect((d.ShaftX - 1) * c, d.pos.y * c, (d.ShaftX + d.w + 1) * c, (d.pos.y + Height) * c);
            Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.8f), 2f);
        }
    }

    public static Func<int, Color> MaterialColor = m => Color.gray;
}
