using System;
using System.Collections.Generic;
using UnityEngine;

/// State of a forester ("Лесник"): its winch, the tree inside, what lies in the hoppers and rides to the outlets.
public class Forester
{
    public enum State { Wait, Fetch, Plant, Rise, Grow, GoChop, Chop, Settle, Look, Reach, Lift, Swing, Drop }

    /// A sapling on its way under the ground: where it is (world cubes) and the origin.x of the forester it goes to.
    public class Ride { public float x; public int to; }

    public State state = State.Look;                 // what lies inside is cleared away first
    public bool waiting;                             // a read-back of the current step is on its way
    public float timer;                              // s until the current step goes on
    public Vector2 claw, target;                     // bottom of the claw and where it goes, world units
    public bool sapling;                             // the claw carries a sapling
    public readonly int[] load = new int[Mat.Count];
    public int bin;                                  // the hopper the claw goes to: 0 left, 1 right
    public int stage = -1, seed, hits, empty;
    public float age;
    public string status = "";
    public int planted, felled;                      // autotest
    /// The hoppers under the roof, column by column (the left one's first), the lowest piece first; t: how high it still is
    /// over its place, cubes.
    public readonly List<Splitter.Piece>[] heap = NewHeap();
    /// Pieces on the belt under the hoppers; t: where, world cubes.
    public readonly List<Splitter.Piece> belt = new List<Splitter.Piece>();
    public readonly List<Ride> saplings = new List<Ride>();
    // foresters side by side are one building: MachineSystem.FindRows
    public Machine left, right, first;
    public int count = 1;                            // of the first one: how many there are

    static List<Splitter.Piece>[] NewHeap()
    {
        var h = new List<Splitter.Piece>[MachineSystem.HeapColumns * 2];
        for (int i = 0; i < h.Length; i++) h[i] = new List<Splitter.Piece>();
        return h;
    }

    public int LoadTotal { get { int n = 0; foreach (int v in load) n += v; return n; } }
    public int HeapTotal { get { int n = 0; foreach (var c in heap) n += c.Count; return n; } }
    /// All that falls out when it is taken down, but for the stock.
    public int Total => LoadTotal + HeapTotal + belt.Count + saplings.Count + (sapling ? 1 : 0);
}

/// The forester: a box of wood, earth at the bottom, a tree on it, a winch under the roof. It plants a sapling, waits until
/// the tree has grown (TreeGrowth), chops it and carries what fell, ForesterLoad cubes a trip, into two hoppers beside the
/// shaft. Below them a belt takes it to the upper outlets while the winch fetches more. Saplings come in at the bottom.
/// Nothing jumps from place to place: a sapling rides under the earth to a hatch, the claw takes it from there.
/// Foresters standing right against each other are one building (FindRows): only the outer ports of the row are open, its
/// saplings are shared out among all of them, the belts run through.
/// It took the place of the planter (Planter.cs), which is out of the menu but still works in old worlds.
public partial class MachineSystem
{
    public const int ForesterW = 16, ForesterH = 36;                    // cubes
    public const int ForesterSoil = 6, ForesterTop = 27;                // the lowest row over the earth; the belt under the hoppers
    public const int ForesterRoom = 4;                                  // saplings of each one
    public const int HeapColumns = 4, HeapRows = 3;                     // a hopper, cubes
    const int ForesterLoad = 8, HatchX = 3, ForesterRoot = 7;
    const float ForesterClaw = 40f, RideSpeed = 9f, HeapFall = 14f;     // units/s, cubes/s, cubes/s
    const int HeapFloor = ForesterTop + 2;                              // the lowest row of the hoppers

    static readonly (int x, int y, int dir, bool output)[] ForesterPorts =
    {
        (0, 1, 1, false), (ForesterW - 1, 1, 3, false), (0, ForesterTop + 1, 1, true), (ForesterW - 1, ForesterTop + 1, 3, true),
    };

    static bool ForesterBody(int x, int y) => x == 0 || x == ForesterW - 1 || y < ForesterSoil || y == ForesterH - 1;
    /// Those of its cubes that are earth.
    static bool ForesterEarth(int x, int y) => y > 0 && y < ForesterSoil && x > 0 && x < ForesterW - 1;
    const int ForesterEarthCubes = (ForesterSoil - 1) * (ForesterW - 2);

    /// A place in it, local cubes, in world units.
    static Vector2 In(Machine m, float x, float y) => new Vector2((m.origin.x + x) * Cube, (m.origin.y + y) * Cube);
    static Vector2 ForesterHome(Machine m) => In(m, ForesterW * 0.5f, HeapFloor + HeapRows + 0.2f);
    static Vector2 ForesterFoot(Machine m) => In(m, ForesterRoot + 1f, ForesterSoil);
    static Vector2Int RootOf(Machine m) => m.origin + new Vector2Int(ForesterRoot, ForesterSoil);
    /// The middle of a column of the hoppers, local cubes.
    static float ColumnX(int c) => c < HeapColumns ? 1.5f + c : ForesterW - 1 - 2 * HeapColumns + c + 0.5f;

    // ------------------------------------------------------------ rows of them
    readonly List<Machine> row = new List<Machine>();

    /// Which of them stand right against each other.
    void FindRows()
    {
        row.Clear();
        foreach (var m in List) if (m.forester != null) row.Add(m);
        if (row.Count == 0) return;
        row.Sort((a, b) => a.origin.y != b.origin.y ? a.origin.y.CompareTo(b.origin.y) : a.origin.x.CompareTo(b.origin.x));
        for (int i = 0; i < row.Count; i++)
        {
            var (m, f) = (row[i], row[i].forester);
            var before = i > 0 && row[i - 1].origin.y == m.origin.y && row[i - 1].origin.x == m.origin.x - ForesterW ? row[i - 1] : null;
            f.left = before;
            f.right = null;
            foreach (var p in m.ports) if (p.output && Inner(m, p)) p.belt = false;
            f.first = before?.forester.first ?? m;
            f.count = 1;
            if (before == null) continue;
            before.forester.right = m;
            f.first.forester.count++;
        }
    }

    /// A port between two foresters of a row: the building goes on there.
    static bool Inner(Machine m, Port p) => m.forester != null && (p.dir == 1 ? m.forester.left : m.forester.right) != null;

    static Machine LastOf(Machine first)
    {
        while (first.forester.right != null) first = first.forester.right;
        return first;
    }

    static Port OutletOf(Machine m, int dir) => m.ports.Find(p => p.output && p.dir == dir);

    /// Saplings that are there for a forester or on their way to it.
    static int SaplingsFor(Machine first, Machine of)
    {
        int n = of.stock[Mat.Sapling];
        for (var m = first; m != null; m = m.forester.right) foreach (var r in m.forester.saplings) if (r.to == of.origin.x) n++;
        return n;
    }

    /// The one of the row that has the fewest, the nearest to x of those.
    static Machine Neediest(Machine first, float x, out int has)
    {
        Machine best = null;
        has = int.MaxValue;
        for (var m = first; m != null; m = m.forester.right)
        {
            int n = SaplingsFor(first, m);
            if (n > has || (n == has && Mathf.Abs(m.origin.x + HatchX - x) >= Mathf.Abs(best.origin.x + HatchX - x))) continue;
            has = n; best = m;
        }
        return best;
    }

    /// Room for a sapling anywhere in the row; those asked for at its ports count as taken.
    ulong ForesterIntake(Machine m)
    {
        int room = 0;
        var first = m.forester.first ?? m;
        for (var k = first; k != null; k = k.forester.right) room += ForesterRoom - k.stock[Mat.Sapling] - k.forester.saplings.Count - k.asking;
        return room > 0 ? 1ul << Mat.Sapling : 0ul;
    }

    void ForesterTake(Machine m, Port p, int mat)
    {
        if (mat != Mat.Sapling) { m.stock[mat]++; return; }
        float x = p.cube.x + 0.5f;
        m.forester.saplings.Add(new Forester.Ride { x = x, to = Neediest(m.forester.first ?? m, x, out _).origin.x });
    }

    /// What stands at an outlet; it stays there, marked, until Settle says whether it went.
    static int ForesterGive(Machine m, Port p, ulong mask, out Splitter.Piece piece)
    {
        piece = null;
        float x = p.cube.x + 0.5f;
        foreach (var q in m.forester.belt)
            if (!q.away && Mathf.Abs(q.t - x) < 0.01f && Has(mask, q.mat)) { q.away = true; piece = q; return q.mat; }
        return 0;
    }

    readonly List<(Splitter.Piece piece, Machine of)> lane = new List<(Splitter.Piece, Machine)>();

    /// The belts of a whole row, at the bottom and at the top.
    void StepRow(Machine first, float dt)
    {
        var last = LastOf(first);
        float go = RideSpeed * dt;
        // saplings
        for (var m = first; m != null; m = m.forester.right)
        {
            var rides = m.forester.saplings;
            for (int i = rides.Count - 1; i >= 0; i--)
            {
                var r = rides[i];
                var to = At(first, r.to + 1f) ?? m;                      // taken down meanwhile: it stays where it is
                float x = to.origin.x + HatchX;
                r.x = Mathf.MoveTowards(r.x, x, go);
                if (r.x == x) { rides.RemoveAt(i); to.stock[Mat.Sapling]++; continue; }
                var now = At(first, r.x) ?? m;
                if (now != m) { rides.RemoveAt(i); now.forester.saplings.Add(r); }
            }
        }
        if (first != last)
            for (var m = first; m != null; m = m.forester.right)
            {
                int have = m.stock[Mat.Sapling];
                if (have == 0) continue;
                var to = Neediest(first, m.origin.x + HatchX, out int low);
                if (to == m || (have < low + 2 && !(low == 0 && m.forester.state != Forester.State.Wait && to.forester.state == Forester.State.Wait))) continue;
                m.stock[Mat.Sapling]--;
                m.forester.saplings.Add(new Forester.Ride { x = m.origin.x + HatchX, to = to.origin.x });
            }
        // goods: to the nearer outlet if both are open
        float exitL = first.origin.x + 0.5f, exitR = last.origin.x + ForesterW - 0.5f, middle = (exitL + exitR) * 0.5f;
        bool openL = OutletOf(first, 1).belt, openR = OutletOf(last, 3).belt;
        int Way(float x) => openL && openR ? (x < middle ? -1 : 1) : openL ? -1 : openR ? 1 : 0;
        lane.Clear();
        for (var m = first; m != null; m = m.forester.right) foreach (var q in m.forester.belt) lane.Add((q, m));
        lane.Sort((a, b) => a.piece.t.CompareTo(b.piece.t));
        float end = exitL;
        for (int i = 0; i < lane.Count; i++)
        {
            var q = lane[i].piece;
            if (Way(q.t) != -1) continue;
            if (!q.away && q.t > end) q.t = Mathf.Max(end, q.t - go);
            end = q.t + 1f;
        }
        end = exitR;
        for (int i = lane.Count - 1; i >= 0; i--)
        {
            var q = lane[i].piece;
            if (Way(q.t) != 1) continue;
            if (!q.away && q.t < end) q.t = Mathf.Min(end, q.t + go);
            end = q.t - 1f;
        }
        foreach (var (q, of) in lane)
        {
            var now = At(first, q.t) ?? of;
            if (now == of || q.away) continue;
            of.forester.belt.Remove(q);
            now.forester.belt.Add(q);
        }
        for (var m = first; m != null; m = m.forester.right)
        {
            foreach (var column in m.forester.heap) foreach (var q in column) q.t = Mathf.Max(0f, q.t - HeapFall * dt);
            if (m.Off) continue;
            for (int side = 0; side < 2; side++)
            {
                // the highest column that has a gap below it
                int best = -1;
                for (int c = side * HeapColumns; c < (side + 1) * HeapColumns; c++)
                {
                    var column = m.forester.heap[c];
                    float x = m.origin.x + ColumnX(c);
                    if (column.Count == 0 || column[0].t > 0f || Way(x) == 0 || (best >= 0 && column.Count <= m.forester.heap[best].Count)) continue;
                    if (!lane.Exists(l => Mathf.Abs(l.piece.t - x) < 1f)) best = c;
                }
                if (best < 0) continue;
                var piece = m.forester.heap[best][0];
                m.forester.heap[best].RemoveAt(0);
                foreach (var q in m.forester.heap[best]) q.t += 1f;      // they come down after it
                piece.t = m.origin.x + ColumnX(best);
                m.forester.belt.Add(piece);
                lane.Add((piece, m));
            }
        }
    }

    /// The forester of a row that a world cube x lies in.
    static Machine At(Machine first, float x)
    {
        for (var m = first; m != null; m = m.forester.right) if (x >= m.origin.x && x < m.origin.x + ForesterW) return m;
        return null;
    }

    // ------------------------------------------------------------ the winch
    /// How many times faster than at first the tree in it grows: what it is built of times the upgrade.
    public static float TreePace(Machine m) => m.Price.speed * Upgrades.Now.Growth;

    void StepForester(Machine m, float dt)
    {
        var p = m.forester;
        float pace = TreePace(m);
        if (p.stage >= 0) p.age += dt * pace;
        p.timer -= dt;
        if (p.waiting) return;
        float step = ForesterClaw * m.Price.speed * dt;
        // from over a hopper first back to the shaft
        var home = ForesterHome(m);
        bool There()
        {
            bool aside = p.target.y < home.y && p.claw.y >= home.y - 0.01f && Mathf.Abs(p.claw.x - home.x) > 0.01f;
            p.claw = Vector2.MoveTowards(p.claw, aside ? home : p.target, step);
            return !aside && p.claw == p.target;
        }
        void Go(Forester.State s, Vector2 to) { p.state = s; p.target = to; }
        switch (p.state)
        {
            case Forester.State.Wait:
                p.status = "Ждёт саженцы";
                p.target = home;
                if (!There() || m.stock[Mat.Sapling] == 0) break;
                Go(Forester.State.Fetch, In(m, HatchX, ForesterSoil));
                break;
            case Forester.State.Fetch:
                p.status = "Берёт саженец";
                if (!There()) break;
                if (m.stock[Mat.Sapling] == 0) { p.state = Forester.State.Wait; break; }
                m.stock[Mat.Sapling]--;
                p.sapling = true;
                PlaySfx(p.claw, GameAudio.Sfx.Pickup);
                Go(Forester.State.Plant, ForesterFoot(m));
                break;
            case Forester.State.Plant:
                p.status = "Сажает";
                if (!There()) break;
                p.sapling = false;
                p.planted++;
                p.seed = UnityEngine.Random.Range(0, 1 << 20);
                p.age = 0f;
                GrowTree(m, 0);
                PlaySfx(p.claw, GameAudio.Sfx.Place);
                Go(Forester.State.Rise, home);
                break;
            case Forester.State.Rise:
                if (There()) { p.state = Forester.State.Grow; p.timer = 0f; }
                break;
            case Forester.State.Grow:
                float left = TreeGrowth.StageSeconds * TreeGrowth.Stages - p.age;
                p.status = $"Дерево растёт: ещё {Mathf.CeilToInt(Mathf.Max(left, 0f) / pace)} с";
                if (p.age >= TreeGrowth.StageSeconds * (p.stage + 1) || p.timer <= 0f) LookAtTrunk(m);
                break;
            case Forester.State.GoChop:
                p.status = "Спускается к дереву";
                if (There()) { p.state = Forester.State.Chop; p.hits = 0; p.timer = 0f; }
                break;
            case Forester.State.Chop:
                p.status = "Рубит";
                if (p.timer > 0f) break;
                p.timer = 0.35f / m.Price.speed;
                Gfx.Debris(p.claw, sim.MatTable[Mat.Wood].color, 5);
                if (View.Contains(p.claw)) Audio?.PlayHit(MaterialDB.HitSound.Wood, 0.5f);
                if (++p.hits < MaterialDB.MineHits[Mat.Wood]) break;
                p.felled++;
                PlaySfx(p.claw, GameAudio.Sfx.TreeFall);
                FellTree(m);
                break;
            case Forester.State.Settle:                       // what fell comes to rest
                if (p.timer <= 0f) { p.state = Forester.State.Look; p.empty = 0; }
                break;
            case Forester.State.Look:
                p.status = "Собирает";
                if (p.timer <= 0f) LookInside(m);
                break;
            case Forester.State.Reach:
                if (There()) TakeInside(m);
                break;
            case Forester.State.Lift:
                p.status = $"Поднимает груз ({p.LoadTotal})";
                if (There()) p.state = Forester.State.Swing;
                break;
            case Forester.State.Swing:
                int room0 = HeapRoom(p, 0), room1 = HeapRoom(p, 1);
                if (room0 + room1 == 0)
                {
                    p.status = StuckText(m, p.LoadTotal);
                    break;
                }
                p.status = "Высыпает в буфер";
                if (HeapRoom(p, p.bin) == 0 || (p.claw == p.target && p.claw == home)) p.bin = room1 == room0 ? 1 - p.bin : room1 > room0 ? 1 : 0;
                p.target = In(m, p.bin == 0 ? 1 + HeapColumns * 0.5f : ForesterW - 1 - HeapColumns * 0.5f, HeapFloor + HeapRows + 0.2f);
                if (There()) { p.state = Forester.State.Drop; p.timer = 0.15f; }
                break;
            case Forester.State.Drop:
                if (p.timer > 0f) break;
                for (int mat = 1; mat < Mat.Count; mat++)
                    while (p.load[mat] > 0 && HeapRoom(p, p.bin) > 0) { p.load[mat]--; IntoHeap(p, mat); }
                PlaySfx(p.claw, GameAudio.Sfx.DropPile);
                if (p.LoadTotal > 0) { p.state = Forester.State.Swing; break; }
                p.state = Forester.State.Look;
                p.timer = 0f;
                break;
        }
    }

    string StuckText(Machine m, int load)
    {
        var first = m.forester.first ?? m;
        bool open = OutletOf(first, 1).belt || OutletOf(LastOf(first), 3).belt;
        return (open ? "Буфер полон: лента не успевает" : "Буфер полон: нужна лента у верхнего выхода") + (load > 0 ? $", груз ждёт ({load})" : "");
    }

    static int HeapRoom(Forester p, int bin)
    {
        int n = HeapColumns * HeapRows;
        for (int c = 0; c < HeapColumns; c++) n -= p.heap[bin * HeapColumns + c].Count;
        return n;
    }

    /// Into the lowest column of the hopper the claw is over.
    static void IntoHeap(Forester p, int mat)
    {
        int best = p.bin * HeapColumns;
        for (int c = best + 1; c < (p.bin + 1) * HeapColumns; c++) if (p.heap[c].Count < p.heap[best].Count) best = c;
        var column = p.heap[best];
        float from = HeapRows - column.Count;
        if (column.Count > 0) from = Mathf.Max(from, column[column.Count - 1].t + 0.2f);
        column.Add(new Splitter.Piece { mat = mat, t = from });
    }

    static bool InForester(Machine m, Vector2Int q) =>
        q.x > m.origin.x && q.x < m.origin.x + ForesterW - 1 && q.y >= m.origin.y + ForesterSoil && q.y < m.origin.y + ForesterTop;

    /// The tree takes the shape of a stage; leaves of the last one that are not part of it go.
    void GrowTree(Machine m, int stage)
    {
        var p = m.forester;
        var root = RootOf(m);
        var shape = TreeGrowth.Shape(stage, p.seed);
        var list = new List<uint>();
        foreach (var c in shape) if (InForester(m, root + c.Key)) list.Add(Entry(root + c.Key, c.Value));
        if (p.stage >= 0)
            foreach (var c in TreeGrowth.Shape(p.stage, p.seed))
                if (!shape.ContainsKey(c.Key) && InForester(m, root + c.Key)) list.Add(Entry(root + c.Key, 0));
        sim.Grow(list, 1ul | 1ul << Mat.Wood | 1ul << Mat.Leaves);
        p.stage = stage;
    }

    /// All that is still there of the tree comes down.
    void FellTree(Machine m)
    {
        var p = m.forester;
        var root = RootOf(m);
        if (p.stage >= 0)
            foreach (int mat in new[] { Mat.Wood, Mat.Leaves })
            {
                var list = new List<uint>();
                foreach (var c in TreeGrowth.Shape(p.stage, p.seed)) if (c.Value == mat && InForester(m, root + c.Key)) list.Add(Entry(root + c.Key, MaterialDB.LooseOf[mat]));
                sim.Grow(list, 1ul << mat);
            }
        p.stage = -1;
        p.state = Forester.State.Settle;
        p.timer = 1.2f;
    }

    /// Looks whether the trunk still stands; if it does and the time has come, the next stage grows.
    void LookAtTrunk(Machine m)
    {
        var p = m.forester;
        var root = RootOf(m);
        int g = gen;
        p.waiting = true;
        sim.ReadCubes(root.x, root.y, 1, 1, (_, trunk) =>
        {
            if (!Alive(m, g)) return;
            p.waiting = false;
            p.timer = 2f;
            if (trunk[0] != Mat.Wood) { FellTree(m); return; }           // chopped by hand or burnt down
            if (p.age < TreeGrowth.StageSeconds * (p.stage + 1)) return;
            GrowTree(m, p.stage + 1);
            if (p.stage < TreeGrowth.Stages) return;
            p.target = ForesterFoot(m);
            p.state = Forester.State.GoChop;
        });
    }

    /// Picks the next cube to fetch: the highest one inside that is loose. Once nothing is left there is place for a new tree.
    void LookInside(Machine m)
    {
        const int W = ForesterW - 2, H = ForesterTop - ForesterSoil;
        var p = m.forester;
        int g = gen;
        p.waiting = true;
        sim.ReadBlock(m.origin.x + 1, m.origin.y + ForesterSoil, W, H, (mats, flags) =>
        {
            if (!Alive(m, g)) return;
            p.waiting = false;
            int best = -1, far = 0;
            for (int x = 0; x < W; x++)
            {
                int y = H - 1;
                while (y >= 0 && mats[y * W + x] == 0) y--;
                if (y < 0 || !Has(LooseMask, (int)mats[y * W + x])) continue;
                int off = Mathf.Abs(x + 1 - ForesterRoot);
                if (best >= 0 && (y < best / W || (y == best / W && off >= far))) continue;
                best = y * W + x; far = off;
            }
            if (best < 0)
            {
                p.timer = 0.6f;                              // something may still be falling: look twice
                if (++p.empty >= 2) p.state = Forester.State.Wait;
                return;
            }
            p.empty = 0;
            p.target = In(m, Mathf.Clamp(best % W + 1.5f, 2.4f, ForesterW - 2.4f), ForesterSoil + best / W);
            p.state = Forester.State.Reach;
        }, () => p.waiting = false);
    }

    /// Takes the loose cubes nearest to the claw.
    void TakeInside(Machine m)
    {
        const int B = 8;
        var p = m.forester;
        var at = BuildUI.CubeAt(p.claw + new Vector2(0, 0.5f));
        var o = new Vector2Int(Mathf.Clamp(at.x - 4, m.origin.x, m.origin.x + ForesterW - B), at.y - 4);
        int g = gen;
        p.waiting = true;
        sim.ReadTile(o.x, o.y, B, (mats, flags) =>
        {
            if (!Alive(m, g)) return;
            var near = new List<(float d, int i)>();
            for (int i = 0; mats != null && i < B * B; i++)
            {
                var q = o + new Vector2Int(i % B, i / B);
                float d = Vector2Int.Distance(q, at);
                if (d < 4.2f && InForester(m, q) && Has(LooseMask, (int)mats[i])) near.Add((d, i));
            }
            if (near.Count == 0) { p.waiting = false; p.state = Forester.State.Look; p.timer = 0.3f; return; }
            near.Sort((a, b) => a.d.CompareTo(b.d));
            ulong mask = 0;
            for (int k = 0; k < near.Count && k < ForesterLoad; k++) mask |= 1ul << near[k].i;
            sim.ClearLoose(o.x, o.y, B, B, mask, counts =>
            {
                if (g != gen) return;
                if (!List.Contains(m)) { Spill(p.claw, counts); return; }
                p.waiting = false;
                for (int i = 1; i < Mat.Count; i++) p.load[i] += counts[i];
                p.target = ForesterHome(m);
                p.state = p.LoadTotal > 0 ? Forester.State.Lift : Forester.State.Look;
                PlaySfx(p.claw, GameAudio.Sfx.Pickup);
            }, () => { });
        });
    }

    /// What is on the move in it goes to its stock, so it falls out with the rest. A piece handed to a port falls out if it comes back.
    static void EmptyForester(Machine m)
    {
        var p = m.forester;
        if (p == null) return;
        if (p.sapling) m.stock[Mat.Sapling]++;
        p.sapling = false;
        m.stock[Mat.Sapling] += p.saplings.Count;
        p.saplings.Clear();
        for (int i = 1; i < Mat.Count; i++) { m.stock[i] += p.load[i]; p.load[i] = 0; }
        foreach (var column in p.heap) { foreach (var q in column) m.stock[q.mat]++; column.Clear(); }
        foreach (var q in p.belt) if (!q.away) m.stock[q.mat]++;
        p.belt.Clear();
    }

    /// The column of the hoppers under a world point, -1: none.
    static int ColumnAt(Machine m, Vector2 world)
    {
        var q = BuildUI.CubeAt(world) - m.origin;
        if (q.y < HeapFloor || q.y >= HeapFloor + HeapRows) return -1;
        return q.x >= 1 && q.x < 1 + HeapColumns ? q.x - 1 : q.x >= ForesterW - 1 - HeapColumns && q.x < ForesterW - 1 ? q.x - (ForesterW - 1 - 2 * HeapColumns) : -1;
    }

    static int HeapAt(Machine m, Vector2 world)
    {
        int c = ColumnAt(m, world), y = BuildUI.CubeAt(world).y - m.origin.y - HeapFloor;
        return c < 0 || y >= m.forester.heap[c].Count ? 0 : m.forester.heap[c][y].mat;
    }

    /// The hook takes up to n pieces of a material out of the hoppers.
    static int TakeFromHeap(Machine m, int mat, int n)
    {
        int got = 0;
        foreach (var column in m.forester.heap)
            for (int i = column.Count - 1; i >= 0 && got < n; i--) if (column[i].mat == mat) { column.RemoveAt(i); got++; }
        return got;
    }

    /// Whether a forester put up there would join one that stands already.
    public bool JoinsRow(Vector2Int origin) => List.Exists(m => m.forester != null && m.origin.y == origin.y && Mathf.Abs(m.origin.x - origin.x) == ForesterW);

    // ------------------------------------------------------------ drawing
    static readonly Color FrameWood = new Color(0.36f, 0.22f, 0.13f, 1f), FrameSteel = new Color(0.33f, 0.40f, 0.42f, 1f), BeltPit = new Color(0.10f, 0.09f, 0.10f), BeltTop = new Color(0.30f, 0.31f, 0.36f), BeltRib = new Color(0.45f, 0.46f, 0.52f);

    /// The frame behind the tree: timber, thin steel in a glass one.
    static void ForesterToBack(List<BackLine> into, Rect view, Machine m)
    {
        if (!view.Overlaps(m.WorldRect)) return;
        var c = m.mat == Mat.Wood ? FrameWood : FrameSteel;
        const int Low = ForesterSoil, High = ForesterTop;
        for (int k = 1; k <= 2; k++) into.Add(new BackLine(In(m, ForesterW * k / 3f, Low), In(m, ForesterW * k / 3f, High), 1.2f, c, 4));
        into.Add(new BackLine(In(m, 1, (Low + High) * 0.5f), In(m, ForesterW - 1, (Low + High) * 0.5f), 1.2f, c, 4));
        into.Add(new BackLine(In(m, 1, High - 5), In(m, 5, High), 1f, c, 4));
        into.Add(new BackLine(In(m, ForesterW - 1, High - 5), In(m, ForesterW - 5, High), 1f, c, 4));
    }

    void DrawForester(Machine m, bool hot)
    {
        var p = m.forester;
        Rect R(float x0, float y0, float x1, float y1) => Gfx.WorldRect((m.origin.x + x0) * Cube, (m.origin.y + y0) * Cube, (m.origin.x + x1) * Cube, (m.origin.y + y1) * Cube);
        var whole = R(0, 0, ForesterW, ForesterH);
        if (Event.current.type != EventType.Repaint || whole.xMax < 0 || whole.yMax < 0 || whole.x > Screen.width || whole.y > Screen.height) return;
        // the belts run through where the building goes on
        void Belt(float x0, float x1, float y, float speed)
        {
            Gfx.Fill(R(x0, y, x1, y + 2f), BeltPit);
            Gfx.Fill(R(x0, y, x1, y + 0.55f), BeltTop);
            float shift = speed == 0f ? 0f : Mathf.Repeat(GameClock.Now * speed, 1f);
            for (float x = Mathf.Floor(x0) + shift; x < x1; x += 1f) if (x >= x0) Gfx.Fill(R(x, y + 0.36f, Mathf.Min(x + 0.18f, x1), y + 0.55f), BeltRib);
        }
        bool bottom = p.saplings.Count > 0;
        float top = 0f;
        foreach (var q in p.belt) { float d = q.t - m.origin.x - ForesterW * 0.5f; top = OpenWay(m, q.t); if (top != 0f) break; }
        float l = p.left != null ? 0f : 1f, r = p.right != null ? ForesterW : ForesterW - 1f;
        Belt(l, r, 0.5f, bottom ? 1.5f : 0f);
        Belt(l, r, ForesterTop - 0.5f, top * RideSpeed);
        foreach (var s in p.saplings) GUI.DrawTexture(R(s.x - m.origin.x - 0.6f, 1.05f, s.x - m.origin.x + 0.6f, 2.45f), ToolIcons.Sprout);
        for (int k = 0; k < Mathf.Min(m.stock[Mat.Sapling], ForesterRoom); k++)
            GUI.DrawTexture(R(HatchX - 1.25f + (k & 1) * 1.1f, 2.7f + (k >> 1) * 1.45f, HatchX + 0.05f + (k & 1) * 1.1f, 4.3f + (k >> 1) * 1.45f), ToolIcons.Sprout);
        void Goods(int mat, float x, float y)
        {
            var g = R(x - 0.48f, y + 0.02f, x + 0.48f, y + 0.98f);
            GUI.DrawTexture(g, ToolIcons.Item(mat));
            Gfx.Frame(g, new Color(0, 0, 0, 0.45f));
        }
        foreach (var q in p.belt) Goods(q.mat, q.t - m.origin.x, ForesterTop + 0.05f);
        for (int c = 0; c < p.heap.Length; c++)
            for (int k = 0; k < p.heap[c].Count; k++) Goods(p.heap[c][k].mat, ColumnX(c), HeapFloor + k + p.heap[c][k].t);
        // the winch: over the hoppers its trolley runs along the roof, down in the shaft the rope hangs from the middle
        var claw = p.claw;
        float home = ForesterHome(m).y;
        var hub = new Vector2(claw.y >= home - 0.01f ? claw.x : (m.origin.x + ForesterW * 0.5f) * Cube, (m.origin.y + ForesterH - 0.9f) * Cube);
        var end = claw + Vector2.up * 4.25f;
        if (end.y < hub.y)
        {
            Gfx.WorldLine(hub, end, 0.54f, new Color(0.085f, 0.105f, 0.14f));
            Gfx.WorldLine(hub, end, 0.22f, new Color(0.73f, 0.59f, 0.38f));
        }
        Gfx.Rotor(hub, 2.9f, ((end - hub).magnitude + hub.x) * 32f, ToolIcons.Winch);
        int load = p.LoadTotal;
        GUI.DrawTexture(Gfx.WorldRect(claw.x - 2.45f, claw.y - 0.38f, claw.x + 2.45f, claw.y + 4.52f), load > 0 || p.sapling ? ToolIcons.GrappleClosed : ToolIcons.GrappleOpen);
        if (p.sapling) GUI.DrawTexture(Gfx.WorldRect(claw.x - 1.6f, claw.y - 1.6f, claw.x + 1.6f, claw.y + 1.5f), ToolIcons.Sprout);
        int shown = 0;
        for (int i = 1; i < Mat.Count; i++)
            for (int k = 0; k < p.load[i]; k++, shown++)
            {
                float x = claw.x + (shown < 3 ? shown - 1f : shown < 7 ? shown - 4.5f : 0f) * 1.4f, y = claw.y + (shown < 3 ? -0.9f : shown < 7 ? 0.5f : 1.9f);
                var g = Gfx.WorldRect(x - 0.68f, y - 0.68f, x + 0.68f, y + 0.68f);
                GUI.DrawTexture(g, ToolIcons.Item(i));
                Gfx.Frame(g, new Color(0, 0, 0, 0.5f));
            }
        if (p.state == Forester.State.Chop)       // axe strokes at the foot of the trunk
        {
            float s = Mathf.Sin(GameClock.Now * 18f) * 1.2f;
            GUI.DrawTexture(Gfx.WorldRect(claw.x - 4 + s, claw.y - 1, claw.x + s, claw.y + 3), ToolIcons.Axe);
        }
        if (p.stage >= 0)
        {
            float u = Mathf.Clamp01(p.age / (TreeGrowth.StageSeconds * TreeGrowth.Stages));
            Gfx.Fill(R(1.2f, ForesterSoil - 0.75f, ForesterW - 1.2f, ForesterSoil - 0.35f), new Color(0, 0, 0, 0.55f));
            Gfx.Fill(R(1.2f, ForesterSoil - 0.75f, 1.2f + (ForesterW - 2.4f) * u, ForesterSoil - 0.35f), new Color(0.45f, 0.8f, 0.3f, 0.95f));
        }
        if (Gfx.Ppc < 2.5f || InfoMode) return;
        // in a row the lines would run into each other: only as wide as the building
        if (hot || center.CalcSize(new GUIContent(p.status)).x + 8 < whole.width) Caption((m.origin.x + ForesterW * 0.5f) * Cube, (m.origin.y + ForesterH) * Cube + 1f, p.status);
    }

    /// Which way the goods of its row go from there: -1, 1, 0: nowhere.
    static float OpenWay(Machine m, float x)
    {
        var first = m.forester.first ?? m;
        var last = LastOf(first);
        bool l = OutletOf(first, 1).belt, r = OutletOf(last, 3).belt;
        return l && r ? (x < (first.origin.x + last.origin.x + ForesterW) * 0.5f ? -1f : 1f) : l ? -1f : r ? 1f : 0f;
    }

    void ForesterPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        const float W = 400f;
        var p = m.forester;
        var first = p.first ?? m;
        int n = first.forester.count;
        var r = PanelRect(m, W, 226);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Лесник</b> · {MaterialDB.Names[m.mat]}, скорость {m.Price.speed * 100f:0}%" + (n > 1 ? $" · в ряду {n}" : ""), title);
        float y = r.y + 32;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 36), $"<b>{p.status}</b>", small);
        y += 36;
        int all = 0, buffer = 0;
        for (var k = first; k != null; k = k.forester.right) { all += k.stock[Mat.Sapling] + k.forester.saplings.Count; buffer += k.forester.HeapTotal + k.forester.belt.Count; }
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Саженцы: <b>{m.stock[Mat.Sapling]}</b> / {ForesterRoom}" + (n > 1 ? $", во всём ряду {all} / {ForesterRoom * n}" : "") + $"   ·   посажено {p.planted}, срублено {p.felled}", small);
        y += 22;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"В буфере: <b>{p.HeapTotal}</b> / {2 * HeapColumns * HeapRows}" + (n > 1 ? $", во всём ряду {buffer}" : "") + $"   ·   рост ×{TreePace(m):0.#}", small);
        y += 26;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 64), "Саженцы — в нижний вход слева или справа, лентой или крюком. Брёвна и ветки уходят из верхних выходов на ленту, из буфера их берёт и крюк (G). Лесники вплотную друг к другу — одно здание.", small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
