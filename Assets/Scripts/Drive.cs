using System;
using System.Collections.Generic;
using UnityEngine;

/// State of a drive: how far it is out and shall go, cubes, and what it pushes.
public class Drive
{
    public enum Why { None, Solid, Full }
    public int ext, want;
    public readonly int[] load = new int[MachineSystem.DriveLanes];      // cubes of each lane that go along
    public int lanes = 15;                   // those the shaft fills, bits
    public Why why;                          // it does not get on
    public bool busy;                        // a step or a look is with the GPU
    public float nextAt, lookAt;
    public int room;                         // steps into liquid that it may take before the next look for a way out
    public int carbon;                       // coke or graphite at the end of its load: an electrode (Arcs.cs). 0: none
    public readonly Electrode tip = new Electrode();

    public int Load { get { int n = 0; foreach (int k in load) n += k; return n; } }
}

/// The drive: a 4 x 4 case that pushes a shaft as wide as itself out, up to the length chosen, one cube at a time and a block a
/// second (DriveK). What stands right before it goes along both ways: in each of its four lanes the unbroken run of plain
/// built cubes. So one mechanism makes a gate, a rod of a reactor, an anode of an arc furnace. It stops at anything firm;
/// loose stuff and liquids go aside, and where they cannot it stops as well. Only at rest inside its case does it look what it
/// carries, or it would tear off the wall it has come up against.
/// Moved by the mouse, its panel or a signal: 1 all the way out, 0 in, a larger number so many cubes.
/// `turn`: the way it pushes (ValveSystem.DirOf) + 4 x its length.
public partial class MachineSystem
{
    public const int DriveMin = 1, DriveMax = 8 * N, DriveLanes = N, DriveLoad = 32;       // LANES, LOAD_MAX in FluidSim.compute
    const float DriveStep = 1f / N;             // s a cube
    const int RoomLook = 36, RoomSteps = 4;     // cubes around the end of its load where liquid looks for a way out; steps ahead
    const uint AnyLoad = 32u | 32u << 6 | 32u << 12 | 32u << 18;

    public static int DriveTurn(int dir, int length) => (dir & 3) | Mathf.Clamp(length, DriveMin, DriveMax) << 2;
    public static int DriveLength(int turn) => Mathf.Clamp(turn >> 2, DriveMin, DriveMax);

    /// The cube `off` cubes before the case in lane k.
    static Vector2Int LaneCube(Vector2Int o, int turn, int k, int off)
    {
        var d = GateDir(turn);
        return d.x > 0 ? new Vector2Int(o.x + N + off, o.y + k) : d.x < 0 ? new Vector2Int(o.x - 1 - off, o.y + k)
            : d.y > 0 ? new Vector2Int(o.x + k, o.y + N + off) : new Vector2Int(o.x + k, o.y - 1 - off);
    }

    /// The cubes of lanes lo..hi from `a` cubes before the case to `b`.
    static RectInt LaneRect(Vector2Int o, int turn, int lo, int hi, int a, int b)
    {
        Vector2Int p = LaneCube(o, turn, lo, a), q = LaneCube(o, turn, hi, b - 1);
        var least = Vector2Int.Min(p, q);
        return b <= a ? new RectInt(p, Vector2Int.zero) : new RectInt(least, Vector2Int.Max(p, q) - least + Vector2Int.one);
    }
    public static RectInt DriveWay(Vector2Int o, int turn) => LaneRect(o, turn, 0, DriveLanes - 1, 0, DriveLength(turn));

    static (int lo, int hi) Lanes(Drive d)
    {
        int lo = 0, hi = DriveLanes - 1;
        while (lo < hi && (d.lanes >> lo & 1) == 0) lo++;
        while (hi > lo && (d.lanes >> hi & 1) == 0) hi--;
        return (lo, hi);
    }

    public static RectInt ShaftOf(Machine m) { var (lo, hi) = Lanes(m.drive); return LaneRect(m.origin, m.turn, lo, hi, 0, m.drive.ext); }

    static RectInt LoadOf(Machine m, int k) => LaneRect(m.origin, m.turn, k, k, m.drive.ext, m.drive.ext + m.drive.load[k]);

    /// Whether a cube goes along with it.
    static bool Carries(Machine m, Vector2Int q)
    {
        if (m.drive == null) return false;
        for (int k = 0; k < DriveLanes; k++) if (LoadOf(m, k).Contains(q)) return true;
        return ShaftOf(m).Contains(q);
    }

    readonly List<FluidSim.DriveGpu> driveSteps = new List<FluidSim.DriveGpu>();

    static FluidSim.DriveGpu StepOf(Machine m, int mode)
    {
        var d = m.drive;
        Vector2Int at = LaneCube(m.origin, m.turn, 0, 0), dir = GateDir(m.turn);
        uint load = 0;
        for (int k = 0; k < DriveLanes; k++) load |= (uint)d.load[k] << (6 * k);
        return new FluidSim.DriveGpu { x = at.x, y = at.y, dx = dir.x, dy = dir.y, ext = d.ext, mode = mode, mat = m.mat, flags = BuildCatalog.HousingFlags(m.origin),
                                       lanes = (uint)d.lanes, load = d.ext == 0 ? AnyLoad : load, wet = d.room > 0 ? 1u : 0u };
    }

    void RunDrives()
    {
        driveSteps.Clear();
        List<Machine> of = null;
        foreach (var m in List)
        {
            var d = m.drive;
            if (d == null || m.site != null || d.busy || driveSteps.Count >= FluidSim.MaxDrives) continue;
            d.want = Mathf.Clamp(d.want, 0, DriveLength(m.turn));
            int mode = Math.Sign(d.want - d.ext);
            if (mode == 0)
            {
                d.why = Drive.Why.None;
                if (d.ext > 0 || GameClock.Now < d.lookAt) continue;
                d.lookAt = GameClock.Now + 1f;
            }
            else if (GameClock.Now < d.nextAt) continue;
            else d.nextAt = GameClock.Now + DriveStep;
            driveSteps.Add(StepOf(m, mode));
            d.busy = true;
            (of ??= new List<Machine>()).Add(m);
        }
        if (of == null) return;
        int was = gen;
        var steps = driveSteps.ToArray();
        sim.RunDrives(driveSteps, r =>
        {
            for (int i = 0; i < of.Count; i++)
            {
                of[i].drive.busy = false;
                if (was == gen && r != null) Stepped(of[i], steps[i], r[i]);
            }
        });
    }

    void Stepped(Machine m, FluidSim.DriveGpu step, uint r)
    {
        var d = m.drive;
        for (int k = 0; k < DriveLanes; k++) d.load[k] = (int)(r >> (4 + 6 * k) & 63u);
        if (step.ext == 0)
        {
            d.lanes = 0;
            for (int k = 0; k < DriveLanes; k++) if (d.load[k] > 0) d.lanes |= 1 << k;
            if (d.lanes == 0) d.lanes = 15;
        }
        if (step.mode == 0) return;
        if ((r & 1u) != 0)
        {
            d.ext += step.mode;
            d.why = Drive.Why.None;
            if (d.room > 0) d.room--;
            return;
        }
        uint why = r >> 1 & 3u;
        if (why == 3u) { LookForRoom(m); return; }
        d.why = why == 1u ? Drive.Why.Solid : Drive.Why.Full;
        d.nextAt = GameClock.Now + 0.5f;
    }

    /// Its load stands before liquid: whether that has somewhere to go.
    void LookForRoom(Machine m)
    {
        var d = m.drive;
        var ends = new List<Vector2Int>();
        for (int k = 0; k < DriveLanes; k++) if ((d.lanes >> k & 1) != 0) ends.Add(LaneCube(m.origin, m.turn, k, d.ext + d.load[k]));
        Vector2Int lo = ends[0], hi = ends[0];
        foreach (var q in ends) { lo = Vector2Int.Min(lo, q); hi = Vector2Int.Max(hi, q); }
        lo = Vector2Int.Max(lo - Vector2Int.one * RoomLook, Vector2Int.zero);
        hi = Vector2Int.Min(hi + Vector2Int.one * (RoomLook + 1), new Vector2Int(FluidSim.CubesW, FluidSim.CubesH));
        var r = new RectInt(lo, hi - lo);
        int was = gen;
        d.busy = true;
        sim.ReadBlock(r.x, r.y, r.width, r.height, (mats, flags) =>
        {
            d.busy = false;
            if (was != gen) return;
            d.room = Mathf.Min(RoomSteps, HasRoom(r, mats, flags, ends) / ends.Count);
            d.nextAt = GameClock.Now + (d.room > 0 ? 0f : 0.5f);
            d.why = d.room > 0 ? Drive.Why.None : Drive.Why.Full;
        }, () => d.busy = false);
    }

    /// Free cubes that the liquid before `ends` can get to: dry ones or full of gas. The edge of the block counts as open.
    static int HasRoom(RectInt r, uint[] mats, uint[] flags, List<Vector2Int> ends)
    {
        int w = r.width, h = r.height, free = 0, enough = RoomSteps * ends.Count;
        var seen = new bool[w * h];
        var next = new Queue<int>();
        foreach (var q in ends) { int i = (q.y - r.y) * w + q.x - r.x; seen[i] = true; next.Enqueue(i); }
        while (next.Count > 0 && free < enough)
        {
            int i = next.Dequeue(), x = i % w, y = i / w;
            if (x == 0 || y == 0 || x == w - 1 || y == h - 1) return enough;
            foreach (int j in new[] { i - 1, i + 1, i - w, i + w })
            {
                if (seen[j] || (mats[j] != 0 && (flags[j] & (uint)BuildCatalog.FlagValve) == 0u)) continue;
                seen[j] = true;
                next.Enqueue(j);
                if (mats[j] == 0 && (flags[j] & (FluidSim.BlockWet | FluidSim.BlockGas)) != FluidSim.BlockWet) free++;
            }
        }
        return free;
    }

    /// Its shaft is gone, along with a step that may still be under way. The load stays where it is.
    void DropShaft(Machine m)
    {
        sim.RunDrives(new List<FluidSim.DriveGpu> { StepOf(m, 2) }, null);
        m.drive.ext = m.drive.room = 0;
        m.drive.lookAt = 0f;
        m.drive.why = Drive.Why.None;
    }

    // ------------------------------------------------------------ as an electrode (Arcs.cs)
    static Electrode WearOf(Machine rod) => rod.electrode ?? rod.drive.tip;
    static int StuffOf(Machine rod) => rod.electrode != null ? rod.mat : rod.drive.carbon;
    static bool IsRod(int mat) => mat == Mat.CokeRod || mat == Mat.GraphiteRod;

    // ------------------------------------------------------------ looks
    /// The case: a cylinder with a plate that carries the load.
    public static void DrawDriveBody(Vector2Int o, int turn, float ext, Color metal, Drive.Why why, float alpha)
    {
        float x = o.x * Cube, y = o.y * Cube;
        const float S = N * Cube;
        var whole = Gfx.WorldRect(x, y, x + S, y + S);
        Color A(Color c, float k = 1f) => new Color(c.r * k, c.g * k, c.b * k, alpha);
        Vector2 d = GateDir(turn), side = new Vector2(-d.y, d.x), mid = new Vector2(x + S * 0.5f, y + S * 0.5f);
        void Bar(float from, float to, float off, float wide, Color c) => Gfx.WorldLine(mid + d * from + side * off, mid + d * to + side * off, wide, c);
        Gfx.Fill(whole, A(new Color(0.20f, 0.24f, 0.31f)));
        Gfx.Fill(Gfx.WorldRect(x + 0.6f, y + 0.6f, x + S - 0.6f, y + S - 0.6f), A(Color.Lerp(metal, new Color(0.3f, 0.36f, 0.45f), 0.45f)));
        // the cylinder, lit along its middle
        Bar(-3f, 2.6f, 0f, 4.6f, A(new Color(0.09f, 0.11f, 0.15f)));
        Bar(-2.7f, 2.6f, 0f, 3.8f, A(metal, 0.72f));
        Bar(-2.7f, 2.6f, 0.6f, 1.2f, A(Color.Lerp(metal, Color.white, 0.35f)));
        foreach (float at in new[] { -2.2f, 0f, 2.2f }) Gfx.WorldLine(mid + d * at - side * 2.3f, mid + d * at + side * 2.3f, 0.7f, A(new Color(0.12f, 0.15f, 0.20f)));
        // which way it pushes
        var tip = mid + d * 1.5f;
        foreach (int k in new[] { -1, 1 }) Gfx.WorldLine(tip, tip - d * 1.5f + side * k * 1.3f, 0.6f, A(new Color(0.95f, 0.72f, 0.38f)));
        // the plate
        Bar(S * 0.5f - 1.1f, S * 0.5f, 0f, S, A(new Color(0.80f, 0.53f, 0.25f)));
        Bar(S * 0.5f - 1.1f, S * 0.5f - 0.7f, 0f, S, A(new Color(0.98f, 0.76f, 0.42f)));
        if (ext > 0f) Bar(S * 0.5f + ext * Cube - 0.8f, S * 0.5f + ext * Cube, 0f, S, A(new Color(0.80f, 0.53f, 0.25f)));
        Gfx.Frame(whole, A(why != Drive.Why.None ? new Color(1f, 0.4f, 0.3f) : new Color(0.06f, 0.08f, 0.12f)), Mathf.Max(1f, (why != Drive.Why.None ? 0.5f : 0.25f) * Gfx.Ppc));
    }

    static readonly Color CarriedCol = new Color(0.45f, 0.85f, 1f);

    void DrawDrive(Machine m, bool chosen)
    {
        var d = m.drive;
        var (lo, hi) = Lanes(d);
        DrawDriveBody(m.origin, m.turn, lo == 0 && hi == DriveLanes - 1 ? d.ext : 0f, MatColor(m.mat), d.why, 1f);
        if ((!chosen && Dragged != m) || Event.current.type != EventType.Repaint) return;
        int length = DriveLength(m.turn);
        for (int k = 0; k < DriveLanes; k++)
        {
            if (d.load[k] == 0) continue;
            // the lanes together look like one piece: only its outline
            var r = GuiRect(LoadOf(m, k));
            Gfx.Fill(r, new Color(CarriedCol.r, CarriedCol.g, CarriedCol.b, 0.22f));
            Gfx.Fill(GuiRect(LaneRect(m.origin, m.turn, k, k, d.ext + d.load[k] - 1, d.ext + d.load[k])), new Color(CarriedCol.r, CarriedCol.g, CarriedCol.b, 0.25f));
        }
        int far = d.load[lo];
        for (int k = lo; k <= hi; k++) far = Mathf.Max(far, d.load[k]);
        var way = GuiRect(LaneRect(m.origin, m.turn, lo, hi, far, far + length));
        Gfx.Frame(way, new Color(1f, 0.8f, 0.35f, 0.55f), 1f);
        if (d.want != d.ext) Gfx.Fill(GuiRect(LaneRect(m.origin, m.turn, lo, hi, far + Mathf.Min(d.ext, d.want), far + Mathf.Max(d.ext, d.want))), new Color(1f, 0.8f, 0.35f, 0.22f));
    }

    public static string DriveStatus(Machine m)
    {
        var d = m.drive;
        int l = DriveLength(m.turn);
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        string at = d.ext == 0 ? "Втянут" : d.ext == l ? "Выдвинут полностью" : $"Выдвинут на {d.ext} из {l} куб.";
        return d.why == Drive.Why.Solid ? $"<color=#ff9a70>{at}, упёрся в твёрдое</color>"
            : d.why == Drive.Why.Full ? $"<color=#ff9a70>{at}: тому, что на пути, некуда деться</color>"
            : at + (d.ext != d.want ? ", движется" : "");
    }

    public static string DriveLoadText(Machine m)
    {
        int n = m.drive.Load;
        return n > 0 ? $"Везёт с собой: {n} куб. блоков" + (m.drive.carbon != 0 ? ", проводит ток" : "")
            : m.drive.ext > 0 ? "Груза нет" : "Груза нет: поставьте блоки вплотную перед плитой";
    }

    void DrivePanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var d = m.drive;
        int length = DriveLength(m.turn);
        var r = PanelRect(m, 380f, 196f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Привод</b> · {MaterialDB.Names[m.mat]}, толкает {ValveSystem.DirName(m.turn & 3)}", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 20), DriveStatus(m), small);
        GUI.Label(new Rect(r.x + 10, r.y + 50, r.width - 20, 20), DriveLoadText(m), small);
        GUI.Label(new Rect(r.x + 10, r.y + 76, 150, 22), $"Ход: <b>{length}</b> куб. = {length / (float)N:0.##} бл.", small);
        float x = r.x + 164f;
        foreach (int by in new[] { -4, -1, 1, 4 })
        {
            if (GUI.Button(new Rect(x, r.y + 74, 48, 24), by > 0 ? $"+{by}" : $"−{-by}")) m.turn = DriveTurn(m.turn & 3, length + by);
            x += 51f;
        }
        float w = (r.width - 28f) / 2f;
        if (GUI.Button(new Rect(r.x + 10, r.y + 106, w, 26), "Выдвинуть")) d.want = length;
        if (GUI.Button(new Rect(r.x + 18 + w, r.y + 106, w, 26), "Втянуть")) d.want = 0;
        GUI.Label(new Rect(r.x + 10, r.y + 138, r.width - 130, 50), "<color=#aaa>Без инструмента тянется мышью. По проводу: 1 — выдвинуть, 0 — втянуть, число больше — на столько кубов</color>", small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
