using System;
using System.Collections.Generic;
using UnityEngine;

/// Drills: a derrick 12 cubes wide (three build tiles) whose head digs the middle tile column, one 4 x 4
/// tile per trip: it goes down the shaft, drills the next tile out (all materials of the tile, mixed),
/// rides up with the load and throws it out on top - to both sides (spread) or pushed off one side, e.g.
/// onto a conveyor standing next to the rig. The deeper the shaft, the longer the trips. Digging is
/// 10x slower than the player: the head lands one hit every 2 s (the player up to 5 per second).
public class DrillSystem
{
    const int N = BuildCatalog.N, Cube = FluidSim.Cube;
    public const int Width = 12;                  // cubes: wings of 4 on both sides of the 4-wide shaft
    public const int Cost = 24;                   // head and derrick; the two posts are built cubes (4 each)
    public const int PostCubes = 2 * N;
    public const int MaxDepth = 60;               // tiles below the rig
    public const float HitsPerSecond = 0.5f;      // player: 1 / PlayerTools.HitInterval = 5
    public const float HeadSpeed = 16f;           // units/s along the shaft
    const float DumpTime = 0.7f;

    public enum State { Probe, WaitProbe, Down, Dig, WaitDig, Up, Dump, Blocked }
    public enum Throw { Left = -1, Spread = 0, Right = 1 }

    public class Drill
    {
        public Vector2Int tile;          // shaft tile in the rig row
        public int mat;                  // what it is built from
        public Throw mode = Throw.Spread;
        public bool running = true;
        public State state = State.Probe;
        public float headY;              // world units, bottom of the head
        public float timer, need;
        public int target;               // tile row being drilled
        public int deepest;              // lowest tile row cleared so far
        public readonly int[] load = new int[Mat.Count];   // by loose material
        public MaterialDB.HitSound digSound;
        public Color digColor;
        public string status = "";
        public float nextHit;

        public int ShaftX => tile.x * N;                    // first cube of the shaft
        public float ParkY => (tile.y + 1) * N * Cube;      // head parked on top of the rig row
        public float CenterX => (ShaftX + N * 0.5f) * Cube;
        public int Depth => tile.y + 1 - deepest;           // tiles drilled
        public int LoadTotal { get { int s = 0; foreach (int v in load) s += v; return s; } }
        public Vector2 Apex => new Vector2(CenterX, (tile.y + 2) * N * Cube + Cube);
    }

    public readonly List<Drill> List = new List<Drill>();
    public Drill Selected;
    readonly FluidSim sim;
    readonly GameAudio audio;

    public DrillSystem(FluidSim sim, GameAudio audio) { this.sim = sim; this.audio = audio; }

    public void Clear() { List.Clear(); Selected = null; }

    /// Rig footprint in tiles: the shaft tile and one tile on each side, the rig row and the derrick above.
    public bool Overlaps(Vector2Int tile) => List.Exists(d => Mathf.Abs(d.tile.x - tile.x) < 3 && Mathf.Abs(d.tile.y - tile.y) < 2);

    public Drill At(Vector2 world)
    {
        foreach (var d in List)
        {
            float x0 = (d.ShaftX - N) * Cube, x1 = (d.ShaftX + 2 * N) * Cube;
            float y0 = Mathf.Min(d.headY, d.tile.y * N * Cube), y1 = d.Apex.y + Cube;
            bool inRig = world.x >= x0 && world.x < x1 && world.y >= d.tile.y * N * Cube && world.y < y1;
            bool inShaft = world.x >= d.ShaftX * Cube && world.x < (d.ShaftX + N) * Cube && world.y >= y0 && world.y < y1;
            if (inRig || inShaft) return d;
        }
        return null;
    }

    static ulong ColumnMask(int x)
    {
        ulong m = 0;
        for (int y = 0; y < N; y++) m |= 1ul << (y * N + x);
        return m;
    }

    /// Places a rig whose shaft is `tile`: two posts of built cubes next to the shaft (they only fill empty cubes).
    public Drill Add(Vector2Int tile, int mat, bool spendPosts)
    {
        var d = new Drill { tile = tile, mat = mat, deepest = tile.y + 1 };
        d.headY = d.ParkY;
        List.Add(d);
        sim.BuildShape((tile.x - 1) * N, tile.y * N, N, ColumnMask(N - 1), mat, spendPosts, N);
        sim.BuildShape((tile.x + 1) * N, tile.y * N, N, ColumnMask(0), mat, spendPosts, N);
        return d;
    }

    /// Takes the rig down: posts are refunded as built cubes, returns the rest of its cost; the load falls out.
    public void Remove(Drill d, float[] inventory)
    {
        List.Remove(d);
        if (Selected == d) Selected = null;
        inventory[d.mat] += Cost;
        sim.Deconstruct((d.tile.x - 1) * N, d.tile.y * N, N, ColumnMask(N - 1));
        sim.Deconstruct((d.tile.x + 1) * N, d.tile.y * N, N, ColumnMask(0));
        for (int m = 1; m < Mat.Count; m++)
            if (d.load[m] > 0) sim.Drop(new Vector2(d.CenterX, d.ParkY + Cube), m, d.load[m], 20f, _ => { });
    }

    // ------------------------------------------------------------ simulation
    public void Update(float dt, Rect viewWorld)
    {
        for (int i = 0; i < List.Count; i++) Step(List[i], dt, viewWorld);
    }

    void Step(Drill d, float dt, Rect view)
    {
        switch (d.state)
        {
            case State.Probe:
                if (!d.running) { d.status = "Остановлен"; return; }
                if (d.LoadTotal > 3 * N * N) { d.state = State.Up; d.status = "Нет места для выгрузки"; return; }
                Probe(d);
                break;
            case State.Down:
                d.status = $"Спуск к блоку {d.tile.y - d.target + 1}";
                d.headY -= HeadSpeed * dt;
                float stop = (d.target + 1) * N * Cube;
                if (d.headY <= stop) { d.headY = stop; d.state = State.Dig; d.timer = 0; d.nextHit = 0; }
                break;
            case State.Dig:
                if (!d.running) { d.status = "Остановлен"; return; }
                d.timer += dt;
                d.status = $"Бурит: {Mathf.FloorToInt(d.timer / d.need * 100f)}%";
                if (d.timer >= d.nextHit)
                {
                    d.nextHit += 1f / HitsPerSecond;
                    var hitAt = new Vector2(d.CenterX + UnityEngine.Random.Range(-3f, 3f), d.headY);
                    Gfx.Debris(hitAt, d.digColor, 5, 16f);
                    if (view.Contains(hitAt)) audio.PlayHit(d.digSound, 0.35f);
                }
                if (d.timer >= d.need && sim.DrillOut(d.ShaftX, d.target * N, N, counts => OnDug(d, counts))) d.state = State.WaitDig;
                break;
            case State.Up:
                d.status = d.LoadTotal > 0 ? $"Подъём с грузом ({d.LoadTotal})" : "Подъём";
                d.headY += HeadSpeed * dt;
                if (d.headY >= d.ParkY) { d.headY = d.ParkY; d.state = d.LoadTotal > 0 ? State.Dump : State.Probe; d.timer = 0; }
                break;
            case State.Dump:
                d.status = "Выгрузка";
                d.timer += dt;
                if (d.timer >= DumpTime) { Dump(d); d.state = State.Probe; }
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
        if (d.tile.y - d.deepest >= MaxDepth || d.deepest <= 1)
        {
            d.status = "Достигнута предельная глубина";
            d.state = State.Blocked;
            d.timer = 5f;
            return;
        }
        d.state = State.WaitProbe;
        int r0 = d.deepest - 1, rows = (d.tile.y + 1 - r0) * N;
        sim.ReadRows(r0 * N, rows, (mats, flags) =>
        {
            if (!List.Contains(d) || d.state != State.WaitProbe) return;
            for (int r = d.tile.y; r >= r0; r--)
            {
                bool any = false, built = false;
                int hits = 0;
                int hardest = 0;
                for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int i = ((r - r0) * N + y) * FluidSim.CubesW + d.ShaftX + x;
                    int m = (int)mats[i];
                    if (m == 0) continue;
                    if ((flags[i] & 1u) != 0) { built = true; continue; }
                    any = true;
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
                d.state = d.headY > (r + 1) * N * Cube ? State.Down : State.Dig;
                d.timer = 0; d.nextHit = 0;
                return;
            }
            d.deepest = r0;          // nothing left in the shaft: the next tile down was empty (a cave), go on
            d.state = State.Probe;
        });
    }

    void OnDug(Drill d, int[] counts)
    {
        if (!List.Contains(d)) return;
        for (int m = 1; m < Mat.Count; m++)
        {
            if (counts[m] <= 0) continue;
            int loose = MaterialDB.LooseOf[m] != 0 ? MaterialDB.LooseOf[m] : MaterialDB.IsPowder(m) ? m : Mat.Gravel;
            d.load[loose] += counts[m];
        }
        d.deepest = Mathf.Min(d.deepest, d.target);
        d.state = State.Up;
    }

    /// Throws the load out on top: spread to both wings, or pushed off one side of the rig.
    void Dump(Drill d)
    {
        float y = (d.tile.y + 1) * N * Cube + Cube * 1.5f;
        float left = (d.ShaftX - N * 0.5f - 0.5f) * Cube, right = (d.ShaftX + N * 1.5f + 0.5f) * Cube;
        // pushed off one side: lands 3 cubes past the rig edge, on whatever stands next to it (a conveyor)
        if (d.mode == Throw.Left) left = (d.ShaftX - N - 3f) * Cube;
        if (d.mode == Throw.Right) right = (d.ShaftX + 2 * N + 3f) * Cube;
        bool any = false;
        for (int m = 1; m < Mat.Count; m++)
        {
            int c = d.load[m];
            if (c <= 0) continue;
            any = true;
            int mat = m;
            void Out(float x, int n)
            {
                if (n <= 0) return;
                d.load[mat] -= n;
                if (!sim.Drop(new Vector2(x, y), mat, n, 20f, placed => d.load[mat] += n - placed, 3f * Cube)) d.load[mat] += n;
            }
            if (d.mode == Throw.Spread) { Out(left, (c + 1) / 2); Out(right, c / 2); }
            else Out(d.mode == Throw.Left ? left : right, c);
        }
        if (any && Gfx.Ppc > 0) audio.Play(GameAudio.Sfx.DropPile, 0.5f);
    }

    // ------------------------------------------------------------ drawing (OnGUI, after Gfx.SetView)
    static readonly Color HeadCol = new Color(0.93f, 0.7f, 0.15f), Dark = new Color(0.12f, 0.11f, 0.1f), Cable = new Color(0.8f, 0.72f, 0.5f);

    public void Draw(FluidSim sim, Drill hover)
    {
        foreach (var d in List) DrawRig(d, sim.MatTable[d.mat].color, d == hover || d == Selected, 1f);
    }

    /// Derrick, cable, head and load; also used (transparent) as the placement ghost.
    public static void DrawRig(Drill d, Color matColor, bool highlight, float alpha)
    {
        float t = Time.time;
        Color frame = Gfx.Shade(matColor, 0.85f); frame.a = alpha;
        float c = Cube;
        float baseY = (d.tile.y + 1) * N * c;
        var apex = d.Apex;
        var lpost = new Vector2((d.ShaftX - 0.5f) * c, baseY);
        var rpost = new Vector2((d.ShaftX + N + 0.5f) * c, baseY);
        // derrick legs and braces
        Gfx.WorldLine(lpost, apex, 0.9f, frame);
        Gfx.WorldLine(rpost, apex, 0.9f, frame);
        for (int k = 1; k <= 2; k++)
        {
            float u = k / 3f;
            Gfx.WorldLine(Vector2.Lerp(lpost, apex, u), Vector2.Lerp(rpost, apex, u), 0.5f, frame);
        }
        // pulley
        var pr = Gfx.WorldRect(apex.x - c * 0.9f, apex.y - c * 0.9f, apex.x + c * 0.9f, apex.y + c * 0.9f);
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
            float h = Mathf.Min(1f, total / (float)(N * N)) * 2f * c;
            float x = x0;
            for (int m = 1; m < Mat.Count; m++)
            {
                if (d.load[m] <= 0) continue;
                float w = (x1 - x0) * d.load[m] / total;
                Gfx.Fill(Gfx.WorldRect(x, headTop, x + w, headTop + h), MaterialColor(m));
                x += w;
            }
        }
        // pusher sweeping the top while dumping
        if (d.state == State.Dump)
        {
            float u = Mathf.Clamp01(d.timer / DumpTime);
            int side = d.mode == Throw.Left ? -1 : 1;
            float px = d.CenterX + side * u * (N + 1) * c;
            Gfx.Fill(Gfx.WorldRect(px - 0.5f, headTop, px + 0.5f, headTop + 2.5f * c), new Color(0.4f, 0.42f, 0.46f, alpha));
            if (d.mode == Throw.Spread)
                Gfx.Fill(Gfx.WorldRect(2 * d.CenterX - px - 0.5f, headTop, 2 * d.CenterX - px + 0.5f, headTop + 2.5f * c), new Color(0.4f, 0.42f, 0.46f, alpha));
        }
        // direction marker
        if (alpha >= 1f && d.mode != Throw.Spread)
        {
            int side = (int)d.mode;
            var a = new Vector2(d.CenterX + side * (N + 1.5f) * c, apex.y - 2 * c);
            Gfx.WorldLine(a, a + new Vector2(side * 2.5f * c, 0), 0.5f, HeadCol);
            Gfx.WorldLine(a + new Vector2(side * 2.5f * c, 0), a + new Vector2(side * 1.6f * c, 0.9f * c), 0.5f, HeadCol);
            Gfx.WorldLine(a + new Vector2(side * 2.5f * c, 0), a + new Vector2(side * 1.6f * c, -0.9f * c), 0.5f, HeadCol);
        }
        if (highlight)
        {
            var r = Gfx.WorldRect((d.ShaftX - N) * c, d.tile.y * N * c, (d.ShaftX + 2 * N) * c, apex.y + c);
            Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.8f), 2f);
        }
    }

    public static Func<int, Color> MaterialColor = m => Color.gray;
}
