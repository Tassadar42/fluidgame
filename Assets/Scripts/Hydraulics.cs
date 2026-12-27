using System.Collections.Generic;
using UnityEngine;

/// How much flows where in the pipes: communicating vessels.
/// - Every point of a net has a head: the height the liquid would rise to from there. A free end that stands in liquid has the
///   height of its surface, a machine's outlet pushes some cubes above itself, a pump adds its lift. Out of an end in the air
///   it runs once the head is above that end.
/// - A pipe that is full from end to end (`whole`) hands the pressure on; one that is not has a column standing at its lower
///   end, and what comes in at the upper one falls down to it. So water in a dead end stands as high as in the tower, and a
///   siphon runs over a hill once a pump has filled it.
/// - Solve finds the heads at which as much comes into every point as leaves it, ten times a second, starting from the last
///   ones. Carry and Trade then move whole particles at these rates.
public partial class PipeSystem
{
    const float LossLength = 100f, LossLeast = 0.12f;   // a pipe at full flow loses a cube of head in so many cubes, and a little anyway: detours hardly matter
    const float OverRate = 2000f;                       // cubes of head it takes to press twice as much through: nearly nothing gets past the rate
    const float StillLevel = 0.25f;                     // the surface of a tank is never quite still: this much is no difference
    const float MouthLoss = 0.4f;                       // a free end passes half of the full rate at this difference
    const float PipeWide = 1.1f;                        // a pipe carries a little more than its ends let out, else one that leads down would never fill up
    const float MouthWide = 1.6f;                       // what stands around an end feeds it faster than a pipe carries: the pressure is lost on the way, not there
    const float Siphon = 20f, GasRise = 40f;            // how far liquid can be sucked over a hill; gas climbs by itself

    /// Share of the full rate that a difference in height drives through a pipe with this loss.
    static float Share(float over, float loss)
    {
        float a = Mathf.Abs(over);
        return Mathf.Sign(over) * (a <= loss ? a / loss : 1f + (a - loss) / OverRate);
    }

    /// The same with pumps in it that push along: without current it still lets through what runs by itself.
    static float Pushed(float over, float loss, float lift, float pace)
    {
        float free = Share(over, loss);
        return lift > 0f && pace > 0f ? Mathf.Max(free, pace * Share(over + lift, loss)) : free;
    }

    // the liquid that stands at one end of a pipe
    static float Column(Pipe p, int e, out bool any)
    {
        // it leaves in handfuls: a gap that short is not the end of the column
        const float Gap = 3f;
        float edge = e == 1 ? p.Len : 0f, front = edge;
        any = false;
        if (e == 1) { foreach (var s in p.slugs) { if (s.head < edge - Gap) break; edge = s.Tail; front -= s.Length; any = true; } }
        else for (int i = p.slugs.Count - 1; i >= 0; i--) { var s = p.slugs[i]; if (s.Tail > edge + Gap) break; edge = s.head; front += s.Length; any = true; }
        return front;
    }

    // of a pipe that is not full, worked out once before the heads
    readonly Dictionary<Pipe, (float front, float loss, bool any)> columns = new Dictionary<Pipe, (float, float, bool)>();

    /// What goes into a pipe at its end `e` (share of the full rate) if the head there is `h`.
    float Into(Pipe p, int e, float h)
    {
        var here = p.End(e);
        var far = p.End(1 - e);
        if (here.Shut) return 0f;
        // as seen from this end: pumps that push away from it, and what they let nothing through against
        float lift = e == 0 ? p.lift : -p.lift;
        bool noIn = e == 0 ? p.onlyToA : p.onlyToB, noOut = e == 0 ? p.onlyToB : p.onlyToA;
        float x;
        if (p.whole)
        {
            if (far.Shut) return 0f;
            float loss = LossLeast + p.Len / LossLength, over = h - far.head;
            x = lift >= 0f ? Pushed(over, loss, lift, p.pace) : -Pushed(-over, loss, -lift, p.pace);
        }
        else if (e != p.low)
        {
            // the upper end is open: it falls in, nothing comes out
            x = Pushed(h - here.at.y, LossLeast, lift, p.pace);
            noOut = true;
        }
        else
        {
            var (front, loss, any) = columns[p];
            if (h + Mathf.Max(0f, lift) >= front || !any) { x = Pushed(h - front, loss, lift, p.pace); noOut = true; }
            else x = -Pushed(front - h, loss, -lift, p.pace);
        }
        return x > 0f && noIn || x < 0f && noOut ? 0f : x * PipeWide;
    }

    /// What leaves the net at this point (share of the full rate of a pipe): into the world, into a machine; less than nothing: out of it.
    float Outward(Node n, float h)
    {
        if (n.Shut) return 0f;
        if (n.port != null)
        {
            var t = n.port.tank;
            float fifth = Mathf.Max(1f, n.port.cap * 0.2f);
            if (!n.port.output)
                return h > n.at.y ? Share(h - n.at.y, 0.5f) * Mathf.Clamp01((n.port.cap - t.Total) / fifth) : 0f;
            if (t.Total == 0 || TooHot(n)) return 0f;
            float top = n.at.y + n.port.head + (t.First == Mat.OilGas ? GasRise : 0f);
            return h < top ? -Share(top - h, 0.5f) * n.arms.Count * Mathf.Clamp01(t.Total / fifth) : 0f;
        }
        if (!n.Mouth || n.shutIn) return 0f;
        float over = h - n.level;
        if (n.wet) over = Mathf.Sign(over) * Mathf.Max(0f, Mathf.Abs(over) - StillLevel);
        if (over > 0f) return over / (over + MouthLoss) * n.take;
        return n.wet && InletMask(n) != 0ul ? over / (MouthLoss - over) * n.give * MouthWide : 0f;
    }

    bool TooHot(Node n)
    {
        foreach (var (p, _) in n.arms) if (n.port.tank.bits[0].temp > HotShare * sim.MatTable[p.mat].hotT) return true;
        return false;
    }

    /// Air gets in here: the head never falls under this point.
    static bool Open(Node n, Dictionary<Pipe, (float front, float loss, bool any)> columns)
    {
        if (n.Mouth && !n.wet) return true;
        foreach (var (p, e) in n.arms) if (!p.whole && (e != p.low || !columns[p].any)) return true;
        return false;
    }

    float Leaves(Node n, float h)
    {
        float s = Outward(n, h);
        foreach (var (p, e) in n.arms) s += Into(p, e, h);
        return s;
    }

    void Solve()
    {
        foreach (var p in Pipes) { p.lift = 0f; p.pace = 0f; p.onlyToA = p.onlyToB = false; }
        foreach (var u in Pumps)
        {
            if (u.back) u.pipe.onlyToA = true; else u.pipe.onlyToB = true;
            if (!u.Runs) continue;
            u.pipe.lift += u.back ? -Lift : Lift;
            u.pipe.pace = u.pipe.pace > 0f ? Mathf.Min(u.pipe.pace, u.Power) : u.Power;
        }
        columns.Clear();
        foreach (var p in Pipes)
        {
            int all = p.Total, cap = p.Cap;
            if (all >= cap - Mathf.Min(2, cap / 4)) p.whole = true;
            else if (all < cap - Mathf.Max(3f, Mathf.Min(20f, cap * 0.35f))) p.whole = false;
            if (p.whole) continue;
            if (p.a.y != p.b.y) p.low = p.b.y < p.a.y ? 1 : 0;
            else if (p.onlyToB != p.onlyToA) p.low = p.onlyToB ? 1 : 0;
            else if (Mathf.Abs(p.from.head - p.to.head) > StillLevel) p.low = p.from.head > p.to.head ? 1 : 0;
            float front = Column(p, p.low, out bool any), high = p.HeightAt(front) + (any && p.a.y == p.b.y ? 0.5f : 0f);
            columns[p] = (high, LossLeast + (p.low == 1 ? p.Len - front : front) / LossLength, any);
        }

        int rounds = Mathf.Clamp(3000 / Mathf.Max(1, order.Count), 8, 80);
        for (int round = 0; round < rounds; round++)
        {
            float moved = 0f;
            for (int i = 0; i < order.Count; i++)
            {
                var n = order[round % 2 == 0 ? i : order.Count - 1 - i];
                float h = Level(n);
                moved = Mathf.Max(moved, Mathf.Abs(h - n.head));
                n.head = h;
            }
            if (moved < 0.01f) break;
        }

        float rate = Rate * Upgrades.Now.Flow;
        foreach (var p in Pipes)
            for (int e = 0; e < 2; e++) p.flow[e] = rate * Into(p, e, p.End(e).head);
        foreach (var n in order)
        {
            n.outflow = rate * Outward(n, n.head);
            if (n.port == null) continue;
            n.port.blocked = !n.port.output || n.port.tank.Total == 0 ? null
                : TooHot(n) ? $"{MaterialDB.Names[n.port.tank.First]} слишком горяча для трубы"
                : n.Shut ? "Труба перекрыта вентилем" : n.outflow > -0.5f ? "Труба не течёт: не хватает напора или дальше полно" : null;
        }
        foreach (var u in Pumps) u.busy = CouldLift(u);
    }

    /// The head at which as much comes in as goes out. Both only grow or fall with it, so halving finds it.
    float Level(Node n)
    {
        if (n.Shut) return n.at.y;
        float low = Open(n, columns) ? n.at.y : n.at.y - Siphon, high = low;
        if (n.port != null && n.port.output) high = Mathf.Max(high, n.at.y + n.port.head + GasRise);
        if (n.wet) high = Mathf.Max(high, n.level);
        foreach (var (p, e) in n.arms) high = Mathf.Max(high, (p.whole ? p.End(1 - e).head : Mathf.Max(p.HeightAt(0f), p.HeightAt(p.Len))) + Mathf.Abs(p.lift));
        high += 1f;
        const float None = 1e-4f;
        if (Leaves(n, low) > -None && Leaves(n, low + 0.01f) > None) return low;
        float now = Mathf.Clamp(n.head, low, high), f = Leaves(n, now);
        if (Mathf.Abs(f) <= None) return now;
        if (f > 0f) high = now; else low = now;
        for (int k = 0; k < 18 && high - low > 0.002f; k++)
        {
            float mid = (low + high) * 0.5f;
            if (Leaves(n, mid) > 0f) high = mid; else low = mid;
        }
        return (low + high) * 0.5f;
    }

    /// Would it move anything if it had current?
    bool CouldLift(Pump u)
    {
        if (u.Off) return false;
        var p = u.pipe;
        int e = u.back ? 1 : 0;
        Node from = p.End(e), to = p.End(1 - e);
        if (from.Shut || (p.whole && to.Shut)) return false;
        float over = from.head + Lift - (p.whole ? to.head : e == p.low ? columns[p].front : from.at.y);
        return over > 0.1f && Fed(u);
    }

    bool Fed(Pump u) => Supplied(u.pipe.End(u.back ? 1 : 0), u.pipe);

    /// Is there any liquid on this side of the pipe `but`: in the network, at its open ends or in a machine on it.
    bool Supplied(Node start, Pipe but, bool pastDeadPumps = true)
    {
        var seen = new HashSet<Node> { start };
        var queue = new Queue<Node>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            if (n.hold.Total > 0 || (n.Mouth && n.wet && !n.Shut && InletMask(n) != 0ul) || (n.port != null && n.port.output && n.port.tank.Total > 0)) return true;
            if (n.Shut) continue;
            foreach (var (p, e) in n.arms)
            {
                if (p == but || (!pastDeadPumps && Pumps.Exists(u => u.pipe == p && !u.Runs))) continue;
                if (p.slugs.Count > 0) return true;
                if (seen.Add(p.End(1 - e))) queue.Enqueue(p.End(1 - e));
            }
        }
        return false;
    }

    // ------------------------------------------------------------ moving it
    /// What is in a pipe slides on, and whole particles go in and out at its ends.
    void Carry(Pipe p, float dt)
    {
        if (p.from == null || p.to == null) return;
        int to = p.whole ? (p.flow[0] > 0.01f ? 1 : p.flow[0] < -0.01f ? 0 : -1) : p.low;
        if (to >= 0) Slide(p, to == 1, Speed * PipeWide * Upgrades.Now.Flow * dt);
        int went = 0;
        for (int e = 0; e < 2; e++)
        {
            float f = p.flow[e];
            if (f * p.due[e] < 0f || Mathf.Abs(f) < 0.01f) p.due[e] = 0f;
            p.due[e] = Mathf.Clamp(p.due[e] + f * dt, -16f, 16f);
            if (p.due[e] <= -1f)
            {
                var n = p.End(e);
                int k = Give(p, e, Mathf.Min((int)-p.due[e], HoldMost - n.hold.Total), n);
                p.due[e] += k;
                went += e == 1 ? k : -k;
            }
        }
        for (int e = 0; e < 2; e++)
        {
            if (p.due[e] < 1f) continue;
            var n = p.End(e);
            ulong mask = n.accept[n.arms.FindIndex(x => x.p == p && x.e == e)];
            int k = Mathf.Min((int)p.due[e], p.Cap - p.Total);
            if (k <= 0 || (k = n.hold.TakeOf(mask, k, out int mat, out float temp)) == 0) continue;
            Put(p, e, mat, k, temp);
            p.due[e] -= k;
            went += e == 0 ? k : -k;
        }
        float per = 1f / Mathf.Max(dt, 1e-4f) * 0.5f;      // what comes in and what goes out are the same liquid
        p.moved = Mathf.Lerp(p.moved, Mathf.Abs(went) * per, Mathf.Min(1f, dt * 1.5f));
        p.way = p.moved < 0.5f ? 0 : went != 0 ? (went > 0 ? 1 : -1) : p.way;
        if (p.moved > 1f) p.phase = Mathf.Repeat(p.phase + p.way * Speed * Mathf.Clamp(p.moved / Rate, 0.15f, 2f) * dt, 3f);
    }

    static void Slide(Pipe p, bool toB, float step)
    {
        if (toB)
        {
            float limit = p.Len;
            for (int i = 0; i < p.slugs.Count; i++)
            {
                var s = p.slugs[i];
                s.head = Mathf.Min(s.head + step, limit);
                limit = s.Tail;
                if (i > 0 && Touch(p.slugs[i - 1], s)) { Join(p.slugs[i - 1], s); p.slugs.RemoveAt(i--); }
            }
            return;
        }
        float edge = 0f;
        for (int i = p.slugs.Count - 1; i >= 0; i--)
        {
            var s = p.slugs[i];
            s.head = Mathf.Max(edge, s.Tail - step) + s.Length;
            edge = s.head;
            if (i + 1 < p.slugs.Count && Touch(s, p.slugs[i + 1])) { Join(s, p.slugs[i + 1]); p.slugs.RemoveAt(i + 1); }
        }
    }

    /// `front` lies nearer to b.
    static bool Touch(Slug front, Slug back) => front.mat == back.mat && front.Tail - back.head < 0.05f;

    static void Join(Slug front, Slug back)
    {
        front.temp = (front.temp * front.n + back.temp * back.n) / (front.n + back.n);
        front.n += back.n;
    }

    /// Up to `most` particles out of an end of a pipe into the point there; how many went.
    static int Give(Pipe p, int e, int most, Node n)
    {
        int put = 0;
        while (put < most && p.slugs.Count > 0)
        {
            var s = e == 1 ? p.slugs[0] : p.slugs[p.slugs.Count - 1];
            if (e == 1 ? s.head < p.Len - 0.3f : s.Tail > 0.3f) break;
            if (((n.Pass >> s.mat) & 1ul) == 0) break;
            int k = Mathf.Min(most - put, s.n);
            n.hold.Put(s.mat, k, s.temp);
            put += k;
            float tail = s.Tail;
            s.n -= k;
            if (e == 1) s.head = tail + s.Length;
            if (s.n == 0) p.slugs.Remove(s);
        }
        return put;
    }

    /// Particles into a pipe at one of its ends; what stands there is pushed on. There has to be room.
    static void Put(Pipe p, int e, int mat, int k, float temp)
    {
        var s = new Slug { mat = mat, n = k, temp = temp };
        if (e == 0)
        {
            s.head = s.Length;
            float edge = s.head;
            for (int i = p.slugs.Count - 1; i >= 0 && p.slugs[i].Tail < edge; i--) { p.slugs[i].head = edge + p.slugs[i].Length; edge = p.slugs[i].head; }
            p.slugs.Add(s);
            int last = p.slugs.Count - 1;
            if (last > 0 && Touch(p.slugs[last - 1], s)) { Join(p.slugs[last - 1], s); p.slugs.RemoveAt(last); }
        }
        else
        {
            s.head = p.Len;
            float edge = s.Tail;
            for (int i = 0; i < p.slugs.Count && p.slugs[i].head > edge; i++) { p.slugs[i].head = edge; edge = p.slugs[i].Tail; }
            p.slugs.Insert(0, s);
            if (p.slugs.Count > 1 && Touch(s, p.slugs[1])) { Join(s, p.slugs[1]); p.slugs.RemoveAt(1); }
        }
    }

    /// Between a point and the machine or the world there. The world itself is asked in Draw and Spout.
    void Trade(Node n, float dt)
    {
        if (n.outflow * n.due < 0f || Mathf.Abs(n.outflow) < 0.01f) n.due = 0f;
        n.due = Mathf.Clamp(n.due + n.outflow * dt, -HoldMost, HoldMost);
        if (n.port == null) { if (n.due > 0f) n.due = 0f; return; }
        if (n.due >= 1f)
        {
            int k = Mathf.Min((int)n.due, n.port.cap - n.port.tank.Total);
            if (k > 0 && (k = n.hold.TakeOf(n.port.mask, k, out int mat, out float temp)) > 0) { n.port.tank.Put(mat, k, temp); n.due -= k; }
        }
        else if (n.due <= -1f)
        {
            int k = Mathf.Min((int)-n.due, HoldMost - n.hold.Total);
            if (k > 0 && (k = n.port.tank.TakeOf(n.Pass, k, out int mat, out float temp)) > 0) { n.hold.Put(mat, k, temp); n.due += k; }
        }
    }

    // ------------------------------------------------------------ for people
    /// How high the liquid would rise from this point (world cubes), as things stand.
    public float HeadAt(Vector2Int at)
    {
        if (Nodes.TryGetValue(at, out var n)) return Mathf.Max(n.head, n.at.y);
        var p = PipeOver(at);
        if (p != null) return HeadAt(p);
        foreach (var m in machines.List) foreach (var f in m.fluids) if (f.at == at && f.output) return at.y + f.head;
        return at.y;
    }

    /// In a pipe: the higher of its ends if it is full, else what presses into it.
    public float HeadAt(Pipe p)
    {
        if (p.from == null) return p.a.y;
        // a column climbs from the lower end, with the pumps under it
        if (!p.whole) return Mathf.Max(p.HeightAt(0f) < p.HeightAt(p.Len) ? p.a.y : p.b.y, p.End(p.low).Shut ? float.MinValue : p.End(p.low).head + Mathf.Max(0f, p.low == 0 ? p.lift : -p.lift));
        return Mathf.Max(p.from.Shut ? float.MinValue : p.from.head, p.to.Shut ? float.MinValue : p.to.head, Mathf.Min(p.a.y, p.b.y));
    }

    public bool Moves(Pipe p) => p.moved > 0.5f;

    readonly Dictionary<Node, float> promised = new Dictionary<Node, float>();
    readonly HashSet<Node> settled = new HashSet<Node>();

    /// How high the liquid will rise at this point of a pipe once the net has filled: from the highest lake or tank it begins
    /// in, and with the pumps on the way as if they ran. False: there is nothing in the net that could rise.
    public bool Promise(Vector2Int at, out float head)
    {
        promised.Clear(); settled.Clear();
        foreach (var n in order)
            if (n.Mouth && n.wet) promised[n] = n.level;
            else if (n.port != null && n.port.output && n.port.tank.Total > 0) promised[n] = n.at.y + n.port.head;
        while (true)
        {
            Node top = null;
            foreach (var n in promised) if (!settled.Contains(n.Key) && (top == null || n.Value > promised[top])) top = n.Key;
            if (top == null) break;
            settled.Add(top);
            foreach (var (p, e) in top.arms)
            {
                float h = promised[top];
                bool against = false;
                foreach (var u in Pumps) if (u.pipe == p) { h += Lift; against |= u.back == (e == 0); }
                var far = p.End(1 - e);
                if (against || settled.Contains(far) || (promised.TryGetValue(far, out float was) && was >= h)) continue;
                promised[far] = h;
            }
        }
        head = float.MinValue;
        var over = PipeOver(at);
        if (Nodes.TryGetValue(at, out var here)) { if (promised.TryGetValue(here, out float h)) head = h; }
        else if (over != null && over.from != null)
            foreach (var n in new[] { over.from, over.to }) if (promised.TryGetValue(n, out float h)) head = Mathf.Max(head, h);
        return head > float.MinValue;
    }

    /// Why nothing moves in it; null: it does.
    public string Why(Pipe p)
    {
        if (Moves(p) || p.from == null) return null;
        if (p.from.Shut || p.to.Shut) return "Перекрыта вентилем";
        foreach (var n in new[] { p.from, p.to })
        {
            if (n.Mouth && n.shutIn) return "Конец замурован: вокруг него нет свободного места";
            if (n.hold.Total >= HoldMost && n.outflow > 0.5f) return "Дальше нет места: конец занят";
            if (n.tap != null && p.slugs.Count > 0)
            {
                var s = n == p.to ? p.slugs[0] : p.slugs[p.slugs.Count - 1];
                if (((n.Pass >> s.mat) & 1ul) == 0) return $"{MaterialDB.Names[s.mat]}: вентиль не пропускает";
            }
        }
        var pump = Pumps.Find(u => u.pipe == p);
        if (pump != null && pump.busy && !pump.Runs) return "Насосу нет тока";
        if (p.Total == 0)
        {
            if (!Supplied(p.from, p) && !Supplied(p.to, p)) return "Нечему течь: ни один забор не достаёт до жидкости";
            return Supplied(p.from, p, false) || Supplied(p.to, p, false) ? null : "Не пускает насос на этой линии: ему нет тока";
        }
        float top = Mathf.Max(p.a.y, p.b.y), head = HeadAt(p);
        if (!p.whole && top > head) return $"Напора хватает до пунктира: до верха трубы ещё {Mathf.CeilToInt(top - head)} куб. Поднимите бак или поставьте насос";
        return "Стоит: по обе стороны один уровень";
    }
}
