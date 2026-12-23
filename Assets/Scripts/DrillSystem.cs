using System;
using System.Collections.Generic;
using UnityEngine;

/// Drills: a rig 6 cubes wide whose head digs the four columns between its legs, one 4 x 4
/// block (row) per trip (a row with a rich vein in it again and again, until its ore runs out): it goes down the shaft, drills the next tile out (all materials of the tile, mixed),
/// rides up with the load and tips it into the bowl on top. The bowl holds real loose cubes: the grab hook takes them,
/// and belts at the two outlets, left and right, are fed from its bottom row (PortK, bowl outputs). A full bowl stops
/// the drill. The deeper the shaft, the longer the trips. Digging is
/// 10x slower than the player: the head lands one hit every 2 s (the player up to 5 per second).
public class DrillSystem
{
    const int N = BuildCatalog.N, Cube = FluidSim.Cube;
    public const int BowlW = N + 2, BowlH = 5, Floor = N;       // cubes: outer width, inner height, row of the bowl's floor
    public const int Height = Floor + 1 + BowlH;
    const int BodyCubes = 2 * Height + N;
    public const int MaxDepth = 60;               // tiles below the rig
    public const float HitsPerSecond = 0.5f;      // player: 1 / PlayerTools.HitInterval = 5
    public const float HeadSpeed = 16f;           // units/s along the shaft
    const float DumpTime = 0.7f;

    public enum State { Probe, WaitProbe, Down, Dig, WaitDig, Up, Dump, Blocked }

    public class Drill
    {
        public Vector2Int pos;           // bottom-left cube of the shaft in the rig row; rows are blocks of N cubes, the rig is row 0
        public int mat;                  // what it is built from
        public bool running = true;
        public State state = State.Probe;
        public float headY;              // world units, bottom of the head
        public float timer, need;
        public int target;               // row being drilled (negative: below the rig)
        public readonly List<int> rich = new List<int>();   // cubes of a rich vein in that row (index in the world)
        public int deepest;              // lowest row cleared so far
        public readonly int[] load = new int[Mat.Count];   // by loose material
        public MaterialDB.HitSound digSound;
        public Color digColor;
        public string status = "";
        public Site site;                // being rebuilt from another material: stands still until that is done
        public BuildCatalog.Option Price => BuildCatalog.OptionOf(BuildCatalog.Kind.Drill, mat);
        public float speed = 1f;         // of its material
        public float nextHit;
        public float nextCheck;          // when its body is looked at next

        public int ShaftX => pos.x;                         // first cube of the shaft
        public int RowY(int row) => pos.y + row * N;        // bottom cube of a row
        public float ParkY => RowY(0) * Cube;      // head parked between the legs, under the bowl
        public int dropping;                       // drops into the bowl whose result is not read yet
        public float CenterX => (ShaftX + N * 0.5f) * Cube;
        public int Depth => 1 - deepest;                    // blocks drilled
        public int LoadTotal { get { int s = 0; foreach (int v in load) s += v; return s; } }
        public Vector2 Apex => new Vector2(CenterX, (pos.y + Height + 1) * Cube);     // right above the bowl
    }

    public readonly List<Drill> List = new List<Drill>();
    public Drill Selected;
    readonly FluidSim sim;
    readonly GameAudio audio;

    public DrillSystem(FluidSim sim, GameAudio audio) { this.sim = sim; this.audio = audio; }

    public void Clear() { List.Clear(); Selected = null; richLeft.Clear(); }

    /// Ore left in the cubes of rich veins that have been drilled (index in the world); the others are untouched.
    readonly Dictionary<int, int> richLeft = new Dictionary<int, int>();
    int LeftIn(int cube) => richLeft.TryGetValue(cube, out int n) ? n : WorldConfig.Current.rich.yield;

    /// Ore left in the rich cubes the drill is working on.
    public int RichLeft(Drill d) { int s = 0; foreach (int q in d.rich) s += LeftIn(q); return s; }

    /// The rig's cubes: legs, shaft between them and the bowl.
    public static RectInt Footprint(Vector2Int pos) => new RectInt(pos.x - 1, pos.y, BowlW, Height);
    /// Its built cubes, local to the footprint.
    public static bool Body(int x, int y) => x == 0 || x == BowlW - 1 || y == Floor;
    public static RectInt Bowl(Vector2Int pos) => new RectInt(pos.x, pos.y + Floor + 1, N, BowlH);
    /// Outlet on a side (-1 left, 1 right): the cube of the bowl's wall level with its bottom row...
    public static Vector2Int PortCube(Vector2Int pos, int side) => new Vector2Int(side < 0 ? pos.x - 1 : pos.x + N, pos.y + Floor + 1);
    /// ...and the end of a belt that takes from it.
    public static Vector2Int Foot(Vector2Int pos, int side) => PortCube(pos, side) + new Vector2Int(side, -1);

    public bool Overlaps(RectInt cubes) => List.Exists(d => Footprint(d.pos).Overlaps(cubes));
    public bool Covers(Vector2Int cube) => List.Exists(d => Footprint(d.pos).Contains(cube));

    public Drill At(Vector2 world)
    {
        foreach (var d in List)
        {
            float x0 = (d.ShaftX - 1) * Cube, x1 = (d.ShaftX + N + 1) * Cube;
            float y0 = Mathf.Min(d.headY, d.pos.y * Cube), y1 = (d.pos.y + Height) * Cube;
            bool inRig = world.x >= x0 && world.x < x1 && world.y >= d.pos.y * Cube && world.y < y1;
            bool inShaft = world.x >= d.ShaftX * Cube && world.x < (d.ShaftX + N) * Cube && world.y >= y0 && world.y < y1;
            if (inRig || inShaft) return d;
        }
        return null;
    }

    /// Places a rig whose shaft starts at the cube `pos`: two legs next to the shaft and a bowl on them.
    /// `spill` takes the loose cubes that lay where it goes.
    public Drill Add(Vector2Int pos, int mat, Action<int[]> spill)
    {
        var d = new Drill { pos = pos, mat = mat, deepest = 1 };
        d.speed = d.Price.speed;
        d.headY = d.ParkY;
        d.nextCheck = Time.time + 3f;       // the body is put up within a few frames
        List.Add(d);
        var r = Footprint(pos);
        sim.ClearLoose(r.x, r.y, r.width, r.height, ulong.MaxValue, spill, () => ForBody(pos, (cx, cy, mask) => sim.BuildShape(cx, cy, N, mask, mat)));
        return d;
    }

    /// The body can burn or melt: a rig that lost a quarter of it collapses, its load falls out.
    void CheckBodies()
    {
        foreach (var rig in List)
        {
            if (Time.time < rig.nextCheck) continue;
            var d = rig;
            float asked = d.nextCheck = Time.time + 1f;
            if (!sim.CountBuilt(d.pos.x - 1, d.pos.y, BowlW, Height, counts =>
            {
                if (d.nextCheck != asked || !List.Contains(d)) return;
                int left = 0;
                for (int m = 1; m < Mat.Count; m++) left += counts[m];
                if (left >= BodyCubes * 3 / 4) return;
                Remove(d);
                Gfx.Debris(d.Apex, sim.MatTable[d.mat].color, 12);
                Notify("Бур разрушен");
            })) { d.nextCheck = 0f; return; }
        }
    }
    public Action<string> Notify = _ => { };

    static void ForBody(Vector2Int pos, Action<int, int, ulong> block)
    {
        for (int by = 0; by < Height; by += N)
        for (int bx = 0; bx < BowlW; bx += N)
        {
            ulong mask = 0;
            for (int i = 0; i < N * N; i++)
            {
                int x = bx + i % N, y = by + i / N;
                if (x < BowlW && y < Height && Body(x, y)) mask |= 1ul << i;
            }
            block(pos.x - 1 + bx, pos.y + by, mask);
        }
    }

    /// The same rig from another material: depth, load and settings stay.
    public void Rebuild(Drill d, int mat)
    {
        d.mat = mat;
        d.speed = d.Price.speed;
        d.nextCheck = Time.time + 3f;
        ForBody(d.pos, (cx, cy, mask) => { sim.RemoveBuilt(cx, cy, N, mask); sim.BuildShape(cx, cy, N, mask, mat); });
    }

    /// Takes the rig down (the caller gives its price back); the load falls out.
    public void Remove(Drill d)
    {
        List.Remove(d);
        if (Selected == d) Selected = null;
        ForBody(d.pos, (cx, cy, mask) => sim.RemoveBuilt(cx, cy, N, mask));
        for (int m = 1; m < Mat.Count; m++)
            if (d.load[m] > 0) sim.Drop(new Vector2(d.CenterX, d.ParkY + Cube), m, d.load[m], 20f, _ => { });
    }

    // ------------------------------------------------------------ simulation
    public void Update(float dt, Rect viewWorld)
    {
        CheckBodies();
        for (int i = 0; i < List.Count; i++)
            if (List[i].site == null) Step(List[i], dt * List[i].speed, viewWorld);
            else List[i].status = "Перестраивается";
    }

    void Step(Drill d, float dt, Rect view)
    {
        switch (d.state)
        {
            case State.Probe:
                if (!d.running) { d.status = "Остановлен"; return; }
                Probe(d);
                break;
            case State.Down:
                d.status = $"Спуск к блоку {1 - d.target}";
                d.headY -= HeadSpeed * dt;
                float stop = d.RowY(d.target + 1) * Cube;
                if (d.headY <= stop) { d.headY = stop; d.state = State.Dig; d.timer = 0; d.nextHit = 0; }
                break;
            case State.Dig:
                if (!d.running) { d.status = "Остановлен"; return; }
                d.timer += dt;
                d.status = $"Бурит: {Mathf.FloorToInt(d.timer / d.need * 100f)}%" + (d.rich.Count > 0 ? $" · богатая жила, осталось {RichLeft(d)}" : "");
                if (d.timer >= d.nextHit)
                {
                    d.nextHit += 1f / HitsPerSecond;
                    var hitAt = new Vector2(d.CenterX + UnityEngine.Random.Range(-3f, 3f), d.headY);
                    Gfx.Debris(hitAt, d.digColor, 5, 16f);
                    if (view.Contains(hitAt)) audio.PlayHit(d.digSound, 0.35f);
                }
                if (d.timer >= d.need && sim.DrillOut(d.ShaftX, d.RowY(d.target), N, Spent(d), counts => OnDug(d, counts))) d.state = State.WaitDig;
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
    /// back in is taken first), else the next tile below the deepest cleared one.
    void Probe(Drill d)
    {
        if (-d.deepest >= MaxDepth || d.RowY(d.deepest - 1) < N)
        {
            d.status = "Достигнута предельная глубина";
            d.state = State.Blocked;
            d.timer = 5f;
            return;
        }
        d.state = State.WaitProbe;
        int r0 = d.deepest - 1, rows = (1 - r0) * N;
        sim.ReadBlock(d.ShaftX, d.RowY(r0), N, rows, (mats, flags) =>
        {
            if (!List.Contains(d) || d.state != State.WaitProbe) return;
            for (int r = 0; r >= r0; r--)
            {
                bool any = false, built = false;
                int hits = 0;
                int hardest = 0;
                d.rich.Clear();
                for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int i = ((r - r0) * N + y) * N + x;
                    int m = (int)mats[i];
                    if (m == 0) continue;
                    if ((flags[i] & 1u) != 0) { built = true; continue; }
                    any = true;
                    if ((flags[i] & FluidSim.FlagRich) != 0) d.rich.Add((d.RowY(r) + y) * FluidSim.CubesW + d.ShaftX + x);
                    int h = Mathf.Max(1, MaterialDB.MineHits[m]);
                    if (h > hits) { hits = h; hardest = m; }
                }
                if (built)
                {
                    d.status = "Упёрся в постройку";
                    d.state = State.Blocked;
                    d.timer = 2f;
                    return;
                }
                if (!any) continue;
                d.target = r;
                d.need = hits / HitsPerSecond;
                d.digSound = MaterialDB.Sound[hardest];
                d.digColor = sim.MatTable[hardest].color;
                d.state = d.headY > d.RowY(r + 1) * Cube ? State.Down : State.Dig;
                d.timer = 0; d.nextHit = 0;
                return;
            }
            d.deepest = r0;          // nothing left in the shaft: the next tile down was empty (a cave), go on
            d.state = State.Probe;
        });
    }

    /// The rich cubes of the row (bit y * N + x) that give their last ore this time.
    ulong Spent(Drill d)
    {
        ulong mask = 0;
        foreach (int q in d.rich)
            if (LeftIn(q) <= 1) mask |= 1ul << ((q / FluidSim.CubesW - d.RowY(d.target)) * N + q % FluidSim.CubesW - d.ShaftX);
        return mask;
    }

    /// Every rich cube gives one cube of ore a trip and stays where it is until it has given all of it.
    void OnDug(Drill d, int[] counts)
    {
        foreach (int q in d.rich)
        {
            int left = LeftIn(q) - 1;
            if (left > 0) richLeft[q] = left; else richLeft.Remove(q);
        }
        if (!List.Contains(d)) return;
        for (int m = 1; m < Mat.Count; m++)
        {
            int n = counts[m] + counts[Mat.Count + m];
            if (n <= 0) continue;
            int loose = MaterialDB.LooseOf[m] != 0 ? MaterialDB.LooseOf[m] : MaterialDB.IsPowder(m) ? m : Mat.Gravel;
            d.load[loose] += n;
        }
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
            if (!sim.DropIn(Bowl(d.pos), mat, n, 20f, placed => Back(n - placed))) Back(n);
        }
    }

    // ------------------------------------------------------------ drawing (OnGUI, after Gfx.SetView)
    static readonly Color HeadCol = new Color(0.93f, 0.7f, 0.15f), Dark = new Color(0.12f, 0.11f, 0.1f), Cable = new Color(0.8f, 0.72f, 0.5f);

    public void Draw(FluidSim sim, Drill hover)
    {
        foreach (var d in List)
        {
            DrawRig(d, sim.MatTable[d.mat].color, d == hover || d == Selected, 1f);
            DrawPorts(d.pos, d.site == null, 1f);
        }
    }

    public static void DrawPorts(Vector2Int pos, bool open, float alpha)
    {
        for (int side = -1; side <= 1; side += 2)
            MachineSystem.DrawPort(new Port { cube = PortCube(pos, side), dir = side < 0 ? 1 : 3, output = true }, open, alpha);
    }

    /// Pulley under the bowl, cable, head and load (the legs and the bowl are cubes of the world); also used (transparent) as the placement ghost.
    public static void DrawRig(Drill d, Color matColor, bool highlight, float alpha)
    {
        float t = Time.time;
        float c = Cube;
        // steel ties and a pulley between the legs, right under the bowl
        float under = (d.pos.y + Floor) * c, mid = d.CenterX;
        Color tie = Color.Lerp(matColor, new Color(0.45f, 0.47f, 0.52f), 0.6f); tie.a = alpha;
        for (int side = -1; side <= 1; side += 2)
            Gfx.WorldLine(new Vector2(mid + side * N * 0.5f * c, under - 1.6f * c), new Vector2(mid + side * N * 0.2f * c, under - 0.2f), 0.6f, tie);
        var apex = new Vector2(mid, under - 0.6f);
        var pr = Gfx.WorldRect(apex.x - 1.1f, apex.y - 0.9f, apex.x + 1.1f, apex.y + 0.6f);
        Gfx.Fill(pr, new Color(0.35f, 0.36f, 0.4f, alpha));
        Gfx.Frame(pr, new Color(0, 0, 0, 0.6f * alpha));
        // cable to the head
        float headTop = d.headY + 3f * c;
        Gfx.WorldLine(new Vector2(apex.x, apex.y), new Vector2(apex.x, headTop), 0.35f, new Color(Cable.r, Cable.g, Cable.b, alpha));
        // head: body with hazard stripes, rotating teeth below
        float x0 = d.ShaftX * c + 0.4f, x1 = (d.ShaftX + N) * c - 0.4f;
        var body = Gfx.WorldRect(x0, d.headY + c, x1, headTop);
        Gfx.Fill(body, new Color(HeadCol.r, HeadCol.g, HeadCol.b, alpha));
        var band = Gfx.WorldRect(x0, d.headY + c * 1.6f, x1, d.headY + c * 2.2f);
        Gfx.Fill(band, new Color(Dark.r, Dark.g, Dark.b, 0.8f * alpha));
        Gfx.Frame(body, new Color(0, 0, 0, 0.7f * alpha), Mathf.Max(1f, Gfx.Ppc * 0.2f));
        bool spinning = d.state == State.Dig;
        float phase = spinning ? Mathf.Repeat(t * 6f, 1f) : 0f;
        int teeth = 4;
        for (int k = 0; k < teeth; k++)
        {
            float tx = x0 + (x1 - x0) * ((k + phase) / teeth);
            float tw = (x1 - x0) / teeth * 0.7f;
            float tx1 = Mathf.Min(tx + tw, x1);
            if (tx1 <= tx) continue;
            var tr = Gfx.WorldRect(tx, d.headY, tx1, d.headY + c);
            Gfx.Fill(tr, new Color(0.6f, 0.62f, 0.66f, alpha));
            Gfx.Frame(tr, new Color(0, 0, 0, 0.5f * alpha));
        }
        // load riding on top of the head, striped by material
        int total = d.LoadTotal;
        if (total > 0 && alpha >= 1f)
        {
            float h = Mathf.Min(1f, total / (float)(N * N)) * c;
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
            var r = Gfx.WorldRect((d.ShaftX - 1) * c, d.pos.y * c, (d.ShaftX + N + 1) * c, (d.pos.y + Height) * c);
            Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.8f), 2f);
        }
    }

    public static Func<int, Color> MaterialColor = m => Color.gray;
}
