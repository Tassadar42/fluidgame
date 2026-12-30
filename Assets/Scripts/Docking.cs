using System.Collections.Generic;
using UnityEngine;

/// Ports of machines: what an inlet takes, what an outlet gives, and docks: an outlet right in front of another
/// machine's inlet (level with it or a cube off, as belts may be) hands its goods over without a belt between them.
/// - Between machines that happens here, a piece on every pass of the ports. The bowls of drills and planters lie in the
///   world: there the inlet reaches into the bowl (PortK, mode 128).
/// - A lane of a splitter that ends in a dock takes in only what the neighbour can use: the rest goes the other way.
/// - A valve between the two (it must lead the right way) is no obstacle, its filter counts.
/// - Two storages side by side would hand the same goods round and round: what one could send straight back stays.
public partial class MachineSystem
{
    const int MaxFlight = 3;            // passes of one machine whose results may be on the way at once (needed at x3 speed only)

    readonly Dictionary<int, (Machine m, Port p)> inlets = new Dictionary<int, (Machine, Port)>();

    static int CubeKey(Vector2Int q) => q.y * FluidSim.CubesW + q.x;

    public ValveSystem Valves;
    readonly Dictionary<int, ValveSystem.Valve> gates = new Dictionary<int, ValveSystem.Valve>();       // cubes of the valves that lead sideways

    /// What stands in front of an outlet: the inlet its goods go into, how much higher that lies, a valve on the way.
    struct Facing { public Machine m; public Port p; public int off; public ValveSystem.Valve gate; }

    bool InletAt(Vector2Int cube, int side, out Facing to)
    {
        to = default;
        var next = cube + new Vector2Int(side, 0);
        for (int thick = 0; thick < N && gates.TryGetValue(CubeKey(next), out var v) && v.Dir.x == side; thick++) { to.gate = v; next.x += side; }
        for (int k = 0; k < 3; k++)
        {
            int off = k == 2 ? -1 : k;
            if (!inlets.TryGetValue(CubeKey(next + new Vector2Int(0, off)), out var at) || at.p.dir != (side < 0 ? 3 : 1)) continue;
            to.m = at.m; to.p = at.p; to.off = off;
            return true;
        }
        return false;
    }

    static int SideOf(Port p) => p.dir == 1 ? -1 : 1;

    /// Which ports stand against one another; machines come and go, so this is found anew on every pass.
    void FindDocks()
    {
        inlets.Clear();
        gates.Clear();
        foreach (var m in List)
            foreach (var p in m.ports)
            {
                p.dock = null; p.dockPort = null; p.gate = null; p.bowl = 0u;
                if (!p.output) inlets[CubeKey(p.cube)] = (m, p);
            }
        if (Valves != null)
            foreach (var v in Valves.List)
                if (v.Dir.x != 0 && v.site == null)
                    for (int i = 0; i < N * N; i++) if ((v.cells >> i & 1ul) != 0) gates[CubeKey(v.pos + new Vector2Int(i % N, i / N))] = v;
        foreach (var m in List)
            foreach (var p in m.ports)
            {
                if (!p.output || !InletAt(p.cube, SideOf(p), out var to)) continue;
                p.dock = to.m; p.dockPort = to.p; p.gate = to.gate;
                if (m.kind == MachineKind.Planter) Reach(to, PlanterW - 2, PlanterH - PlanterBase);
                else { to.p.dock = m; to.p.dockPort = p; }
            }
        if (Drills == null) return;
        foreach (var d in Drills.List)
            for (int side = -1; side <= 1; side += 2)
                if (d.site == null && InletAt(DrillSystem.PortCube(d.pos, d.w, side), side, out var to)) Reach(to, d.w, DrillSystem.BowlH);
    }

    /// Mode bits of an inlet that reaches into a bowl, sizes in cubes.
    static void Reach(Facing to, int width, int height)
    {
        to.p.gate = to.gate;
        to.p.bowl = 128u | (uint)width << 8 | (uint)(1 + to.off) << 12 | (uint)height << 16 | (to.gate != null ? 1u << 14 : 0u);
    }

    /// Whether a drill's bowl empties into a machine on that side.
    public bool TakesFrom(Vector2Int port, int side) => InletAt(port, side, out _);

    /// What an inlet may ever take, however full its machine is.
    public ulong Accepts(Machine m, Port p) =>
        m.kind == MachineKind.Storage ? p.mask & ItemsMask : m.kind == MachineKind.Crossing || m.kind == MachineKind.TubeIn ? LooseMask : m.kind == MachineKind.Launcher ? Market.Open
        : m.kind == MachineKind.Splitter ? (LaneMask(m, 0) | LaneMask(m, 1)) & ItemsMask : m.kind == MachineKind.Planter ? PlanterTakes(m)
        : m.kind == MachineKind.Forester ? 1ul << Mat.Sapling
        : m.kind == MachineKind.Enricher ? MaskOf(Recipes.Enricher[0].inMat) | MaskOf(Recipes.Enricher[1].inMat)
        : m.recipe != null && m.kind != MachineKind.Caster ? MaskOf(m.recipe.inMat) : 0ul;

    /// What may come out of an outlet (a drill's: m is null).
    public ulong Offers(Machine m, Port p) =>
        m == null || m.kind == MachineKind.Planter || m.kind == MachineKind.Forester || m.kind == MachineKind.Crossing || m.kind == MachineKind.TubeOut || m.crusher != null ? LooseMask
        : m.kind == MachineKind.Caster ? IngotMask : m.recipe != null ? MaskOf(m.recipe.outMat) : p.mask;

    static readonly Dictionary<(MachineKind, int), Machine> ghosts = new Dictionary<(MachineKind, int), Machine>();

    /// A machine as it would be right after it was built, at (0, 0) and not in the world: for the ghosts of the build menu.
    public static Machine Ghost(MachineKind kind, int turn)
    {
        if (!ghosts.TryGetValue((kind, turn), out var m)) ghosts[(kind, turn)] = m = Blank(kind, Vector2Int.zero, turn, Mat.Stone);
        return m;
    }

    /// What a lane of a splitter lets out where it ends now.
    ulong LaneTakes(Machine m, int lane)
    {
        var p = m.ports[1 + lane];
        return p.dock != null ? p.mask & Accepts(p.dock, p.dockPort) & (p.gate?.mask ?? ulong.MaxValue) : p.mask;
    }

    /// What an inlet takes now; pieces asked for by passes still under way count as taken. A launcher's share of the
    /// limits is held until Market.Release.
    ulong Intake(Machine m, Port p)
    {
        if (m.site != null) return 0;
        switch (m.kind)
        {
            case MachineKind.Launcher: return Market.Reserve();
            case MachineKind.Storage: return m.Total + m.asking < m.Capacity ? p.mask & ItemsMask : 0ul;
            case MachineKind.Splitter: return SplitterIntake(m);
            case MachineKind.Crossing: return LaneFree(m, LaneOf(m, p), m.asking) ? LooseMask : 0ul;
            case MachineKind.Planter: return PlanterIntake(m);
            case MachineKind.Forester: return ForesterIntake(m);
            case MachineKind.TubeIn: return MouthIntake(m);
            default: return BenchIntake(m);
        }
    }

    void Take(Machine m, Port p, int mat)
    {
        m.byBelt++;
        if (m.kind == MachineKind.Launcher) Load(m, mat, 1);
        else if (m.kind == MachineKind.Splitter) SplitterTake(m, mat);
        else if (m.forester != null) ForesterTake(m, p, mat);
        else if (m.kind == MachineKind.Crossing) m.splitter.lanes[LaneOf(m, p)].Add(new Splitter.Piece { mat = mat });
        else m.stock[mat]++;
    }

    /// The next thing out of `mask` an outlet gives, 0: nothing. It stays in the machine, marked, until Settle says whether
    /// it went: a piece handed over in vain would leave and come back, and the numbers with it.
    static int Give(Machine m, Port p, ulong mask, out Splitter.Piece piece)
    {
        piece = null;
        if (m.splitter != null)
        {
            foreach (var q in m.splitter.lanes[OutLane(m, p)])
                if (q.t >= 1f && !q.away && Has(mask, q.mat)) { piece = q; q.away = true; return q.mat; }
            return 0;
        }
        if (m.kind != MachineKind.Storage)
        {
            if (m.crusher != null) return CrusherGive(m, p, mask);
            if (m.forester != null) return p.belt ? ForesterGive(m, p, mask, out piece) : 0;
            if (Sorts(m)) mask &= SortedLets(m, p);
            for (int mat = 1; mat < Mat.Count; mat++) if (m.output[mat] > m.flying[mat] && Has(mask, mat)) { m.flying[mat]++; return mat; }
            return 0;
        }
        mask &= p.mask;
        for (int k = 0; k < Mat.Count; k++)   // storage: materials in turn, so a mixed filter sends a mixed stream
        {
            int mat = (p.next + k) % Mat.Count;
            if (mat == 0 || m.stock[mat] <= m.flying[mat] || !Has(mask, mat)) continue;
            m.flying[mat]++;
            p.next = mat + 1;
            return mat;
        }
        return 0;
    }

    static void Settle(Machine m, int mat, Splitter.Piece piece, bool gone)
    {
        if (piece != null)
        {
            piece.away = false;
            if (m.forester != null) { if (gone) m.forester.belt.Remove(piece); return; }
            if (gone) for (int l = 0; l < 2; l++) if (m.splitter.lanes[l].Remove(piece)) m.splitter.sent[l]++;
            return;
        }
        m.flying[mat]--;
        if (!gone) return;
        var from = m.kind == MachineKind.Storage ? m.stock : m.output;
        from[mat] = Mathf.Max(0, from[mat] - 1);
    }

    static int OutLane(Machine m, Port p) => m.kind == MachineKind.Crossing ? LaneOf(m, p) : m.ports.IndexOf(p) - 1;

    /// One piece through a dock; into a fast tube more of them.
    void HandOver(Machine m, Port p)
    {
        if (p.dock.kind != MachineKind.TubeIn || m.kind == MachineKind.TubeOut) { HandOne(m, p); return; }
        for (p.dock.credit = Mathf.Min(p.dock.credit + TubeSystem.SpeedOf(p.dock.mat), 4f); p.dock.credit >= 1f; p.dock.credit -= 1f) HandOne(m, p);
    }

    void HandOne(Machine m, Port p)
    {
        var to = p.dock;
        p.belt = true;
        if (m.splitter != null) m.splitter.open[OutLane(m, p)] = true;
        ulong held = Intake(to, p.dockPort), mask = held & (p.gate?.mask ?? ulong.MaxValue);
        if (m.kind == MachineKind.Storage && to.kind == MachineKind.Storage)
            foreach (var q in to.ports) if (q.output && q.dock == m) mask &= ~(q.mask & q.dockPort.mask);
        if (mask != 0)
        {
            int mat = Give(m, p, mask, out var piece);
            if (mat != 0) { Settle(m, mat, piece, true); Take(to, p.dockPort, mat); }
        }
        if (to.kind == MachineKind.Launcher) Market.Release(held);
        if (m.kind == MachineKind.Splitter) Reroute(m, OutLane(m, p));
    }

    /// For the panels: where the goods of an outlet go.
    static string DockText(Port p) => p.dock == null ? null : $"<color=#8fe08f>прямо в {ObjectOf(p.dock.kind)}</color>";
}
