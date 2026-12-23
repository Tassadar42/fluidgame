using System;
using System.Collections.Generic;
using UnityEngine;

/// A crafting recipe: inputs are taken when a craft starts, outputs appear when it ends.
public class Recipe
{
    public string name;
    public int[] inMat, inCount, outMat, outCount;
    public float seconds;

    public bool Uses(int m) => Array.IndexOf(inMat, m) >= 0;

    public string Text()
    {
        string Side(int[] mats, int[] counts)
        {
            var parts = new string[mats.Length];
            for (int i = 0; i < mats.Length; i++) parts[i] = $"{counts[i]} × {MaterialDB.Names[mats[i]]}";
            return string.Join(" + ", parts);
        }
        return $"{Side(inMat, inCount)} → {Side(outMat, outCount)}";
    }
}

public static class Recipes
{
    /// Sawmill recipes: a new recipe is a new line here, the machine needs no code for it.
    public static readonly Recipe[] Sawmill =
    {
        new Recipe { name = "Доски", inMat = new[] { Mat.Logs }, inCount = new[] { 1 }, outMat = new[] { Mat.Planks }, outCount = new[] { 2 }, seconds = 1.5f },
    };

    public static readonly Recipe[] Nursery =
    {
        new Recipe { name = "Саженцы", inMat = new[] { Mat.Litter }, inCount = new[] { 10 }, outMat = new[] { Mat.Sapling }, outCount = new[] { 1 }, seconds = 5f },
    };

    /// Casting machine: one cube of melt gives one ingot (what one cube of ore melts into).
    public static readonly Recipe[] Caster =
    {
        Cast("Медь", Mat.MoltenCopper, Mat.CopperIngot), Cast("Олово", Mat.MoltenTin, Mat.TinIngot),
        Cast("Бронза", Mat.MoltenBronze, Mat.BronzeIngot), Cast("Железо", Mat.MoltenMetal, Mat.IronIngot),
    };

    static Recipe Cast(string name, int melt, int ingot) =>
        new Recipe { name = name, inMat = new[] { melt }, inCount = new[] { 1 }, outMat = new[] { ingot }, outCount = new[] { 1 }, seconds = 1f };

    public static Recipe[] Of(MachineKind k) => k == MachineKind.Sawmill ? Sawmill : k == MachineKind.Nursery ? Nursery : k == MachineKind.Caster ? Caster : null;
}

public enum MachineKind { Storage, Sawmill, Launcher, Caster, Nursery, Planter, Splitter, Crossing }

/// A port is one cube of a machine's wall. An input takes loose cubes lying right outside it (a belt brings
/// them there), an output puts cubes there one by one (a belt carries them off). See PortK in FluidSim.compute.
public class Port
{
    public Vector2Int cube;     // world cube of the port
    public int dir;             // outward, as ValveSystem.DirOf: 1 left, 3 right
    public bool output;
    public ulong mask;          // storage: what an input takes / what an output pushes out (bit m = material m); splitter: what an outlet lets out
    public string name;
    public int next = 1;        // storage output: round-robin position over the materials
}

public class Machine
{
    public MachineKind kind;
    public Vector2Int origin;                            // bottom-left cube
    public int turn;                                     // R at placement: 1 left and right swapped; a crossing: 0..3, which way its streams go
    public bool mirrored => (turn & 1) == 1;
    public int mat;                                      // what its body is built from
    public readonly List<Port> ports = new List<Port>();
    public readonly int[] stock = new int[Mat.Count];    // storage: contents; sawmill: input buffer
    public readonly int[] output = new int[Mat.Count];   // sawmill: finished goods waiting for the output
    public Recipe recipe;
    public bool crafting;                                // sawmill: the inputs of one craft are taken
    public float progress;
    public int crafted;
    public float melt;                                   // casting machine: taken in liquid short of a whole cube
    public float nextCheck;                              // when its body is looked at next (see CheckBodies)
    public int pending;                                  // port passes in flight (their results not read yet)
    public Planter planter;                              // planter: its winch and tree
    public Splitter splitter;                            // splitter, crossing: what rides through it
    public Site site;                                    // being rebuilt from another material: stands still, keeps everything

    public bool Crafts => Recipes.Of(kind) != null;      // sawmill, nursery, casting machine
    public BuildCatalog.Option Price => MachineSystem.PriceOf(kind, mat);
    public Vector2Int Size => MachineSystem.CubesOf(kind);
    public RectInt Rect => new RectInt(origin, Size);   // cubes
    public int Total { get { int s = 0; for (int i = 0; i < Mat.Count; i++) s += stock[i] + output[i]; return s + (planter != null ? planter.LoadTotal + (planter.sapling ? 1 : 0) : 0) + (splitter?.Total ?? 0); } }
    public Vector2 Above => MachineSystem.SpillAt(kind, origin);
    /// A cube of the machine: the space beside a launcher's rails is free.
    public bool Holds(Vector2Int q) => Array.Exists(MachineSystem.Parts(kind, origin), p => p.Contains(q));
    public Vector2 Center => Rect.center * FluidSim.Cube;

    int Index(int[] mats, int m) => recipe == null ? -1 : Array.IndexOf(mats, m);
    /// Crafting machines' buffers hold MachineSystem.Pack crafts' worth of every input and output.
    public int InCap(int m) { int i = Index(recipe?.inMat, m); return i < 0 ? 0 : recipe.inCount[i] * MachineSystem.Pack; }
    public int OutCap(int m) { int i = Index(recipe?.outMat, m); return i < 0 ? 0 : recipe.outCount[i] * MachineSystem.Pack; }
}

/// Storages, sawmills and launchers: machines with contents on the CPU and ports in their walls.
/// - Storage: 6 x 4 build tiles (twice the drill each way), its wall a ring one tile thick around a hollow.
///   It packs goods 10x denser than its inside would hold loose. Ports only in the side walls: outputs bottom
///   left and top right, inputs top left and bottom right; R at placement mirrors left and right (top stays
///   top). Every port has a filter: inputs take everything at first, outputs push out nothing at first.
///   It cannot be taken down while anything is inside.
/// - Sawmill: 4 x 1 tiles, a belt under a roof with saws in it, input on the left, output on the right (R mirrors
///   it). It sucks in what its recipe
///   needs, up to 10 crafts' worth, crafts one at a time and keeps up to 10 crafts' output for the belt.
///   Taken down, it drops everything it holds where it stood. Its material sets the crafting speed.
/// - Casting machine: 6 x 2 tiles, its input is a cup open at the top and towards the input side that
///   takes in liquid metal (FluidSim.RunSinks); its ingots come out hot (HotShare of their melting point).
/// - Nursery: 6 x 2 tiles, works like the sawmill, but grows saplings from branches. Planter: Planter.cs. Splitter and crossing: Splitter.cs, Crossing.cs.
/// - Launcher: Launcher.cs.
/// A machine whose body lost more than a quarter of its cubes (burnt, melted) falls apart as a whole: it leaves a
/// heap of what is left of it and of its contents, which burns if the machine burnt and the goods can burn.
/// The grab hook released over any of them puts its load inside.
/// All storages together are the player's stock: buildings are paid from them (TakeFromStorages) and what is
/// taken down goes back to a storage that already keeps that material, else onto the ground (Refund).
/// Ports work every conveyor step (FluidSim.ConveyorEvery frames): one PortK pass for all of them, results
/// read back asynchronously. A machine whose previous pass is still in flight sits the next one out, so its
/// counts never run ahead of the GPU.
public partial class MachineSystem
{
    const int N = BuildCatalog.N, Cube = FluidSim.Cube;
    public const int StorageW = 6, StorageH = 4, BenchW = 6, BenchH = 2, SawW = 4, SawH = 1;   // build tiles
    public const int Pack = 10;
    public const float TileUnits = N * Cube;
    public static int StorageCapacity => (StorageW - 2) * (StorageH - 2) * N * N * Pack;

    /// What a storage keeps: loose cubes (what belts carry and the hook holds).
    public static readonly int[] StorageItems = { Mat.Sand, Mat.LooseDirt, Mat.Gravel, Mat.BasaltGravel, Mat.Logs, Mat.Planks, Mat.Litter, Mat.CoalLump, Mat.CopperOre, Mat.TinOre, Mat.IronOre, Mat.BronzeScrap, Mat.IronIngot, Mat.CopperIngot, Mat.TinIngot, Mat.BronzeIngot, Mat.Ash, Mat.Sapling };
    public static readonly ulong ItemsMask = MaskOf(StorageItems);

    static ulong MaskOf(int[] mats) { ulong m = 0; foreach (int i in mats) m |= 1ul << i; return m; }
    static bool Has(ulong mask, int m) => ((mask >> m) & 1ul) != 0;

    static bool IsBench(MachineKind k) => k == MachineKind.Caster || k == MachineKind.Nursery;

    static readonly string[] KindNames = { "Склад", "Лесопилка", "Масс-драйвер", "Литейная машина", "Питомник", "Лесник", "Разделитель", "Перекрёсток" };
    public static string NameOf(MachineKind k) => KindNames[(int)k];
    // Russian endings: the name as an object, and whether it is feminine
    public static string ObjectOf(MachineKind k) => k == MachineKind.Sawmill ? "лесопилку" : k == MachineKind.Caster ? "литейную машину" : NameOf(k).ToLowerInvariant();
    static bool She(MachineKind k) => k == MachineKind.Sawmill || k == MachineKind.Caster;
    static string Full(MachineKind k) => NameOf(k) + (She(k) ? " полна" : " полон");

    /// Size in cubes.
    public static Vector2Int CubesOf(MachineKind k) =>
        k == MachineKind.Planter ? new Vector2Int(PlanterW, PlanterH) : k == MachineKind.Splitter ? new Vector2Int(SplitterSide, SplitterSide) : k == MachineKind.Crossing ? new Vector2Int(CrossW, CrossH)
        : k == MachineKind.Launcher ? new Vector2Int(StorageW * N, LauncherH) : k == MachineKind.Sawmill ? new Vector2Int(SawW, SawH) * N : IsBench(k) ? new Vector2Int(BenchW, BenchH) * N : new Vector2Int(StorageW, StorageH) * N;

    // by MachineKind
    static readonly BuildCatalog.Kind[] CatalogKinds = { BuildCatalog.Kind.Storage, BuildCatalog.Kind.Sawmill, BuildCatalog.Kind.Launcher, BuildCatalog.Kind.Caster, BuildCatalog.Kind.Nursery, BuildCatalog.Kind.Planter, BuildCatalog.Kind.Splitter, BuildCatalog.Kind.Crossing };
    public static BuildCatalog.Kind CatalogKind(MachineKind k) => CatalogKinds[(int)k];
    public static bool IsMachine(BuildCatalog.Kind k) => Array.IndexOf(CatalogKinds, k) >= 0;
    public static MachineKind KindOf(BuildCatalog.Kind k) => (MachineKind)Array.IndexOf(CatalogKinds, k);

    public static BuildCatalog.Option PriceOf(MachineKind k, int mat) => BuildCatalog.OptionOf(CatalogKind(k), mat);

    /// Body cubes in local cube coordinates ((0, 0) bottom left). Storage: a ring of build tiles around the hollow
    /// inside; launcher: the same with two rails on top. Nursery: housings one tile wide at both ends and a worktop of two cubes on top, hollow
    /// underneath. Sawmill, splitter and crossing: a ring one cube thick. All symmetric, so mirroring moves only the ports and the looks. Casting machine: a bed with the
    /// cup at the input end (its lip is level with the floor of a trough in the neighbouring upper tile).
    public static bool Body(MachineKind k, bool mirrored, int x, int y)
    {
        if (k == MachineKind.Caster)
        {
            if (mirrored) x = BenchW * N - 1 - x;
            if (y < N) return x < 2 * N || x >= (BenchW - 1) * N || y >= N - 2;
            return (x == 0 && y == N) || x == 6 || x == 7 || x >= (BenchW - 1) * N;
        }
        if (k == MachineKind.Planter) return x == 0 || x == PlanterW - 1 || y == PlanterBase - 1;       // open below for the winch, a bowl on top
        if (k == MachineKind.Splitter) return x == 0 || y == 0 || x == SplitterSide - 1 || y == SplitterSide - 1;
        if (k == MachineKind.Crossing) return x == 0 || y == 0 || x == CrossW - 1 || y == CrossH - 1;
        if (k == MachineKind.Sawmill) return x == 0 || y == 0 || x == SawW * N - 1 || y == SawH * N - 1;
        if (k == MachineKind.Launcher && y >= StorageH * N) return OnRail(x);
        if (!IsBench(k))
        {
            int tx = x / N, ty = y / N;
            return tx == 0 || ty == 0 || tx == StorageW - 1 || ty == StorageH - 1;
        }
        return x < N || x >= (BenchW - 1) * N || y >= BenchH * N - 2;
    }

    /// Build mask of one tile of the body (bit y * N + x).
    public static ulong TileMask(MachineKind k, bool mirrored, int tx, int ty)
    {
        ulong mask = 0;
        var s = CubesOf(k);
        for (int y = 0; y < N && ty * N + y < s.y; y++)
        for (int x = 0; x < N && tx * N + x < s.x; x++)
            if (Body(k, mirrored, tx * N + x, ty * N + y)) mask |= 1ul << (y * N + x);
        return mask;
    }

    /// Ports of the unmirrored layout: local cube, outward direction, output. A belt that serves one ends right below it
    /// (Foot), so its load comes to the port. The upper outlet of a splitter is level with its belt.
    static readonly (int x, int y, int dir, bool output)[] StoragePorts =
    {
        (0, 1, 1, true), (0, (StorageH - 1) * N + 1, 1, false),
        (StorageW * N - 1, 1, 3, false), (StorageW * N - 1, (StorageH - 1) * N + 1, 3, true),
    };
    static readonly (int x, int y, int dir, bool output)[] BenchPorts = { (0, 1, 1, false), (BenchW * N - 1, 1, 3, true) };
    static readonly (int x, int y, int dir, bool output)[] SawPorts = { (0, 1, 1, false), (SawW * N - 1, 1, 3, true) };
    static readonly (int x, int y, int dir, bool output)[] CasterPorts = { (BenchW * N - 1, 1, 3, true) };
    static readonly (int x, int y, int dir, bool output)[] PlanterPorts = { (0, 1, 1, false), (PlanterW - 1, PlanterBase, 3, true) };
    static readonly (int x, int y, int dir, bool output)[] SplitterPorts = { (0, 1, 1, false), (SplitterSide - 1, 1, 3, true), (SplitterSide - 1, SplitterSide - 1, 3, true) };

    static (int x, int y, int dir, bool output)[] PortsOf(MachineKind k, int turn) =>
        k == MachineKind.Crossing ? CrossPorts[turn & 3] : k == MachineKind.Sawmill ? SawPorts : k == MachineKind.Nursery ? BenchPorts : k == MachineKind.Caster ? CasterPorts
        : k == MachineKind.Planter ? PlanterPorts : k == MachineKind.Splitter ? SplitterPorts : StoragePorts;

    /// Height of the belt that serves a port, local cubes.
    static int Foot(MachineKind k, int y) => k == MachineKind.Splitter && y > 1 ? y : y - 1;

    /// The inside of a casting machine's cup, world cubes.
    public static RectInt Cup(Vector2Int origin, bool mirrored) =>
        new RectInt(origin.x + (mirrored ? BenchW * N - 6 : 1), origin.y + N, 5, N);

    /// Ingots leave the casting machine at this share of their melting point (C): copper ~810, tin ~170.
    public const float HotShare = 0.75f;

    /// A crossing's ports are listed for each of its turns, all others are mirrored.
    static bool Flips(MachineKind k, int turn) => k != MachineKind.Crossing && (turn & 1) == 1;

    public static List<Port> LayoutPorts(MachineKind k, Vector2Int origin, int turn)
    {
        var list = new List<Port>();
        int w = CubesOf(k).x;
        bool mirrored = Flips(k, turn);
        foreach (var p in PortsOf(k, turn))
        {
            bool output = p.output && k != MachineKind.Launcher;   // it only takes in
            int x = mirrored ? w - 1 - p.x : p.x;
            int dir = mirrored ? 4 - p.dir : p.dir;   // left <-> right
            string side = dir == 1 ? "слева" : "справа";
            string level = k == MachineKind.Storage || k == MachineKind.Launcher || k == MachineKind.Crossing ? (p.y < N ? " снизу" : " сверху") : "";
            list.Add(new Port { cube = new Vector2Int(origin.x + x, origin.y + p.y), dir = dir, output = output, name = $"{(output ? "Выход" : "Вход")} {side}{level}" });
        }
        return list;
    }

    public readonly List<Machine> List = new List<Machine>();
    public Machine Selected;
    public Rect Panel;
    public readonly Market Market = new Market();
    public Action<string> Notify = _ => { };
    public DrillSystem Drills;
    public int Destroyed;      // autotest: machines that fell apart
    readonly FluidSim sim;
    int frame, gen;

    public MachineSystem(FluidSim sim) { this.sim = sim; }

    /// Puts a machine up; loose cubes lying where it goes are moved on top of it.
    public Machine Add(MachineKind kind, Vector2Int origin, int turn, int mat)
    {
        var m = new Machine { kind = kind, origin = origin, turn = turn, mat = mat };
        m.ports.AddRange(LayoutPorts(kind, origin, turn));
        foreach (var p in m.ports) p.mask = (kind == MachineKind.Storage && !p.output) || (kind == MachineKind.Splitter && p.output) ? ItemsMask : 0ul;
        if (kind == MachineKind.Planter) { m.planter = new Planter { claw = ClawHome(m) }; m.planter.target = m.planter.claw; }
        if (kind == MachineKind.Splitter) m.splitter = new Splitter();
        if (kind == MachineKind.Crossing) m.splitter = new Splitter { room = CrossRoom };
        m.recipe = Recipes.Of(kind)?[0];
        m.nextCheck = Time.time + 3f;       // its body is put up within a few frames
        List.Add(m);
        var s = m.Size;
        sim.ClearLoose(origin.x, origin.y, s.x, s.y, ulong.MaxValue, counts => Spill(m.Above, counts), () => BuildBody(m));
        return m;
    }

    void ForBody(Machine m, Action<int, int, ulong> tile)
    {
        var size = m.Size;
        for (int ty = 0; ty * N < size.y; ty++)
        for (int tx = 0; tx * N < size.x; tx++)
        {
            ulong mask = TileMask(m.kind, m.mirrored, tx, ty);
            if (mask != 0) tile(m.origin.x + tx * N, m.origin.y + ty * N, mask);
        }
    }

    /// The bottom of a splitter and of a sawmill is a running belt, all else plain cubes.
    void BuildBody(Machine m) => ForBody(m, (cx, cy, mask) =>
    {
        ulong belt = (m.kind == MachineKind.Splitter || m.kind == MachineKind.Sawmill) && cy == m.origin.y ? mask & ((1ul << N) - 1) : 0ul;
        if (belt != 0) sim.BuildShape(cx, cy, N, belt, m.mat, BuildCatalog.FlagBuilt | BuildCatalog.FlagConveyor | (m.mirrored ? BuildCatalog.FlagLeft : 0));
        sim.BuildShape(cx, cy, N, mask & ~belt, m.mat);
    });

    /// The same machine from another material: contents, recipe, a craft under way and port settings stay.
    public void Rebuild(Machine m, int mat)
    {
        ForBody(m, (cx, cy, mask) => sim.RemoveBuilt(cx, cy, N, mask));
        m.mat = mat;
        BuildBody(m);
        m.nextCheck = Time.time + 3f;
    }

    // ------------------------------------------------------------ the stock in all storages
    public int InStorages(int mat)
    {
        int n = 0;
        foreach (var m in List) if (m.kind == MachineKind.Storage) n += m.stock[mat];
        return n;
    }

    /// Takes up to n pieces out of the storages, returns how many there were.
    public int TakeFromStorages(int mat, int n)
    {
        int left = n;
        foreach (var m in List)
        {
            if (left <= 0) break;
            if (m.kind != MachineKind.Storage) continue;
            int take = Mathf.Min(left, m.stock[mat]);
            m.stock[mat] -= take;
            left -= take;
        }
        return n - left;
    }

    /// Gives material back: into storages that already keep it, as far as they have room, the rest falls out at pos.
    /// `any`: into the other storages too (undoing: the last piece of it may have been taken out for this very building).
    public void Refund(Vector2 pos, int mat, int n, bool any = false)
    {
        if (n <= 0 || mat <= 0) return;
        for (int pass = 0; pass < (any ? 2 : 1); pass++)
            foreach (var m in List)
            {
                if (m.kind != MachineKind.Storage || (pass == 0 && m.stock[mat] <= 0)) continue;
                int put = Mathf.Clamp(StorageCapacity - m.Total, 0, n);
                m.stock[mat] += put;
                n -= put;
                if (n == 0) return;
            }
        DropAt(pos, mat, n);
    }

    // ---- walls, belts and troughs cost one piece for every CubesPerItem cubes. They can be placed and taken down cube by
    // cube, so what is paid beyond whole pieces is remembered here: nothing is lost or gained by cutting things up.
    readonly int[] spare = new int[Mat.Count];     // cubes paid for but not built, by the item they are paid with

    static int Pieces(int cubes, int spare) => Mathf.Max(0, BuildCatalog.CubePrice(cubes - spare));

    /// What `cubes` more cubes would cost now.
    public int CubesCost(int item, int cubes) => Pieces(cubes, spare[item]);

    /// Books them and returns the price; Unbook takes that back (a cancelled site).
    public int BookCubes(int item, int cubes)
    {
        int n = Pieces(cubes, spare[item]);
        spare[item] += n * BuildCatalog.CubesPerItem - cubes;
        return n;
    }

    public void UnbookCubes(int item, int cubes, int pieces) => spare[item] += cubes - pieces * BuildCatalog.CubesPerItem;

    /// Gives back the price of the cubes counted by FluidSim.Deconstruct, less those already set off against a new
    /// building in their place (`setOff` cubes paid with `setOffItem`).
    public void RefundCubes(Vector2 pos, int[] counts, int setOffItem = 0, int setOff = 0, bool any = false)
    {
        spare[setOffItem] -= setOff;
        for (int mat = 1; mat < Mat.Count; mat++)
        {
            int n = counts[mat] + counts[Mat.Count + mat];
            if (n <= 0) continue;
            if (MaterialDB.IsPowder(mat)) Refund(pos, MaterialDB.ItemOf[mat], n, any);
            else spare[MaterialDB.ItemOf[mat]] += n;
        }
        for (int item = 1; item < Mat.Count; item++)
        {
            int pieces = spare[item] / BuildCatalog.CubesPerItem;
            if (pieces <= 0) continue;
            spare[item] -= pieces * BuildCatalog.CubesPerItem;
            Refund(pos, item, pieces, any);
        }
    }

    /// Loose cubes moved out of the way of a building fall down at pos.
    public void Spill(Vector2 pos, int[] counts)
    {
        for (int mat = 1; mat < Mat.Count; mat++) DropAt(pos, mat, counts[mat]);
    }

    public Machine At(Vector2 world)
    {
        var q = BuildUI.CubeAt(world);
        return List.Find(m => m.Holds(q));
    }

    public bool Overlaps(RectInt cubes) => List.Exists(m => Array.Exists(Parts(m.kind, m.origin), p => p.Overlaps(cubes)));
    public bool Covers(Vector2Int cube) => List.Exists(m => m.Holds(cube));

    /// Where the last cube of a belt (trough: of a trough's floor) that serves a machine has to be, one entry for
    /// every port: `side` points away from the machine, `output`: things come out there.
    public static void Feet(MachineKind k, Vector2Int origin, int turn, bool trough, List<(Vector2Int cube, int side, bool output)> into)
    {
        into.Clear();
        bool mirrored = Flips(k, turn);
        if (trough)     // the cup of a casting machine is open towards its input side
        {
            if (k != MachineKind.Caster) return;
            into.Add((new Vector2Int(origin.x + (mirrored ? BenchW * N : -1), origin.y + N), mirrored ? 1 : -1, false));
            return;
        }
        foreach (var p in PortsOf(k, turn))
        {
            int side = (p.dir == 1) != mirrored ? -1 : 1;
            int x = mirrored ? CubesOf(k).x - 1 - p.x : p.x;
            into.Add((new Vector2Int(origin.x + x + side, origin.y + Foot(k, p.y)), side, p.output && k != MachineKind.Launcher));
        }
    }

    /// Takes the machine down: its price is given back (unless `free`), everything it holds falls out where it stood.
    public void Remove(Machine m, bool free = false, bool any = false)
    {
        List.Remove(m);
        if (Selected == m) Selected = null;
        ForBody(m, (cx, cy, mask) => sim.RemoveBuilt(cx, cy, N, mask));
        ReturnCraft(m);
        if (!free) Refund(m.Center, m.Price.item, m.Price.count, any);
        Empty(m, false);                   // queued after the deconstruct: the body's cubes are free by then
    }

    /// Everything a machine that is gone held falls out; in a fire what can burn comes out alight.
    void Empty(Machine m, bool fire)
    {
        EmptyClaw(m);
        EmptySplitter(m);
        if (m.kind == MachineKind.Launcher) DropCargo(m);
        for (int mat = 1; mat < Mat.Count; mat++)
        {
            int n = m.stock[mat] + m.output[mat];
            if (n == 0) continue;
            m.stock[mat] = m.output[mat] = 0;
            int loose = mat;
            if (!MaterialDB.IsPowder(mat)) loose = m.recipe.outMat[0];   // melt in the cup sets into ingots
            DropAt(m.Center, loose, n, 0f, 8, DebrisTemp(loose, fire));
        }
    }

    float DebrisTemp(int mat, bool fire)
    {
        var p = sim.MatTable[mat];
        return !fire ? 20f : MaterialDB.Burns(p) ? p.igniteT + 150f : 100f;
    }

    // ------------------------------------------------------------ integrity
    const float CheckEvery = 1f, Broken = 0.75f;   // s between looks at one body; share of its cubes it stands with

    static int BodyCubes(Machine m)
    {
        int n = 0;
        var s = m.Size;
        for (int y = 0; y < s.y; y++)
        for (int x = 0; x < s.x; x++) if (Body(m.kind, m.mirrored, x, y)) n++;
        return n;
    }

    /// Bodies are ordinary cubes that can burn or melt, and only the GPU knows: count what is left of each one.
    void CheckBodies()
    {
        foreach (var mc in List)
        {
            if (Time.time < mc.nextCheck) continue;
            var m = mc;
            var s = m.Size;
            float asked = m.nextCheck = Time.time + CheckEvery;
            if (!sim.CountBuilt(m.origin.x, m.origin.y, s.x, s.y, counts =>
            {
                if (m.nextCheck != asked || !List.Contains(m)) return;     // rebuilt or checked again since
                int left = 0, burning = 0;
                for (int i = 1; i < Mat.Count; i++) { left += counts[i]; burning += counts[Mat.Count + i]; }
                float share = left / (float)BodyCubes(m);
                if (share < Broken) Destroy(m, share, burning > 0);
            })) { m.nextCheck = 0f; return; }      // no result slot free: next frame
        }
    }

    void Destroy(Machine m, float share, bool fire)
    {
        Destroyed++;
        List.Remove(m);
        if (Selected == m) Selected = null;
        ForBody(m, (cx, cy, mask) => sim.RemoveBuilt(cx, cy, N, mask));
        ReturnCraft(m);
        DropAt(m.Center, m.Price.item, Mathf.FloorToInt(m.Price.count * share), 0f, 8, DebrisTemp(m.Price.item, fire));
        Empty(m, fire);
        for (int k = 0; k < 12; k++) Gfx.Debris(m.Center + new Vector2((k % 4 - 1.5f) * 8f, (k / 4 - 1) * 6f), sim.MatTable[m.mat].color, 3);
        Notify($"{NameOf(m.kind)} {(fire ? "сгорел" : "разрушен")}{(She(m.kind) ? "а" : "")}");
    }

    public void Clear()
    {
        List.Clear();
        Selected = null;
        drops.Clear();
        shots.Clear();
        floaters.Clear();
        Market.Clear();
        Array.Clear(spare, 0, spare.Length);
        gen++;   // results of port passes still in flight belong to the old world
    }

    /// The grab hook puts `count` cubes of `mat` in; returns how many were taken, `why` explains the rest.
    public int Insert(Machine m, int mat, int count, out string why)
    {
        why = null;
        if (count <= 0) return 0;
        int room;
        if (m.kind == MachineKind.Launcher)
        {
            var d = Market.Of(mat);
            if (d == null) { why = $"Масс-драйвер отправляет только: {Market.Names()}"; return 0; }
            int put = Mathf.Min(count, d.Room);
            Load(m, mat, put);
            if (put < count) why = $"Лимит {d.perMinute} в минуту выбран, следующий выстрел через {Market.Timer}" + (put > 0 ? " — часть осталась в захвате" : "");
            return put;
        }
        if (m.kind == MachineKind.Storage)
        {
            room = !Has(ItemsMask, mat) ? 0 : StorageCapacity - m.Total;
            if (room <= 0) { why = !Has(ItemsMask, mat) ? "Склад хранит только сыпучие кубы" : "Склад полон"; return 0; }
        }
        else
        {
            if (m.kind == MachineKind.Caster) { why = "Литейная машина принимает только расплав: из жёлоба или сверху в чашу"; return 0; }
            if (m.splitter != null) { why = $"{NameOf(m.kind)} берёт груз только с ленты"; return 0; }
            if (m.kind == MachineKind.Planter)
            {
                if (mat != Mat.Sapling) { why = "Лесник принимает только саженцы: их выращивает питомник"; return 0; }
            }
            else if (m.recipe == null) { why = "Сначала выберите рецепт: клик по машине"; return 0; }
            else if (!m.recipe.Uses(mat)) { why = $"{NameOf(m.kind)} делает «{m.recipe.name}» и принимает только: {InputNames(m.recipe)}"; return 0; }
            int cap = m.kind == MachineKind.Planter ? SaplingRoom : m.InCap(mat);
            room = cap - m.stock[mat];
            if (room <= 0) { why = $"{Full(m.kind)}: {MaterialDB.Names[mat]} {m.stock[mat]}/{cap}"; return 0; }
        }
        int take = Mathf.Min(count, room);
        m.stock[mat] += take;
        if (take < count) why = Full(m.kind) + " — часть осталась в захвате";
        return take;
    }

    /// The hook pours `parts` particles of a liquid in; returns how many were taken.
    public int PourIn(Machine m, int mat, int parts, out string why)
    {
        why = null;
        if (m.kind != MachineKind.Caster) { why = $"{NameOf(m.kind)}: жидкость сюда не нальёшь"; return 0; }
        if (!m.recipe.Uses(mat)) { why = $"Литейная машина настроена на «{m.recipe.name}» и берёт только: {InputNames(m.recipe)}"; return 0; }
        int room = Mathf.FloorToInt((m.InCap(mat) - m.stock[mat] - m.melt) * FluidSim.PartPerCube), take = Mathf.Clamp(room, 0, parts);
        AddMelt(m, mat, take);
        if (take < parts) why = "Чаша полна — часть осталась в захвате";
        return take;
    }

    static void AddMelt(Machine m, int mat, int parts)
    {
        m.melt += parts / FluidSim.PartPerCube;
        int whole = Mathf.FloorToInt(m.melt + 1e-3f);
        m.stock[mat] += whole;
        m.melt = Mathf.Max(0f, m.melt - whole);
    }

    static string InputNames(Recipe r)
    {
        var names = new string[r.inMat.Length];
        for (int i = 0; i < names.Length; i++) names[i] = MaterialDB.Names[r.inMat[i]];
        return string.Join(", ", names);
    }

    /// New recipe: a craft under way gives its inputs back, inputs the new recipe does not use fall out on top.
    public void SetRecipe(Machine m, Recipe r)
    {
        if (m.recipe == r) return;
        ReturnCraft(m);
        var old = m.recipe;
        m.recipe = r;
        m.melt = 0f;
        for (int mat = 1; mat < Mat.Count; mat++)
            if (m.stock[mat] > 0 && (r == null || !r.Uses(mat))) { DropAt(m.Above, MaterialDB.IsPowder(mat) ? mat : old.outMat[0], m.stock[mat]); m.stock[mat] = 0; }
    }

    static void ReturnCraft(Machine m)
    {
        if (m.crafting && m.recipe != null)
            for (int i = 0; i < m.recipe.inMat.Length; i++) m.stock[m.recipe.inMat[i]] += m.recipe.inCount[i];
        m.crafting = false;
        m.progress = 0f;
    }

    // ------------------------------------------------------------ simulation
    public void Update(float dt)
    {
        if (Market.Tick(dt)) Fire();
        StepShots(dt);
        foreach (var m in List)
        {
            if (m.site != null) continue;
            if (m.Crafts) Craft(m, dt * m.Price.speed);
            else if (m.kind == MachineKind.Planter) StepPlanter(m, dt);
            else if (m.splitter != null) StepSplitter(m, dt);
        }
        if (drops.Count > 0)
        {
            var list = drops.ToArray();
            drops.Clear();
            foreach (var d in list) DropAt(d.pos, d.mat, d.n, d.radius, d.tries, d.temp);
        }
        CheckBodies();
        if (++frame % FluidSim.ConveyorEvery == 0) { Tick(); TakeMelt(); }
    }

    // ------------------------------------------------------------ casting machines: melt from the cup
    readonly FluidSim.SinkGpu[] sinks = new FluidSim.SinkGpu[FluidSim.MaxSinks];
    readonly List<Machine> casters = new List<Machine>();
    bool sinksBusy;

    void TakeMelt()
    {
        if (sinksBusy) return;
        casters.Clear();
        foreach (var m in List)
        {
            if (m.kind != MachineKind.Caster || m.site != null || casters.Count >= FluidSim.MaxSinks) continue;
            int mat = m.recipe.inMat[0], room = Mathf.FloorToInt((m.InCap(mat) - m.stock[mat] - m.melt) * FluidSim.PartPerCube);
            if (room <= 0) continue;
            var c = Cup(m.origin, m.mirrored);
            sinks[casters.Count] = new FluidSim.SinkGpu { x0 = c.xMin, y0 = c.yMin, x1 = c.xMax - 1, y1 = c.yMax - 1, mask = 1ul << mat, room = (uint)room };
            casters.Add(m);
        }
        if (casters.Count == 0) return;
        var owners = casters.ToArray();
        var asked = (FluidSim.SinkGpu[])sinks.Clone();
        int g = gen;
        sinksBusy = true;
        sim.RunSinks(sinks, owners.Length, res =>
        {
            sinksBusy = false;
            if (g != gen || res == null) return;
            for (int k = 0; k < owners.Length; k++)
            {
                var m = owners[k];
                int mat = m.recipe.inMat[0];
                if (!List.Contains(m) || asked[k].mask != 1ul << mat) continue;
                AddMelt(m, mat, (int)Mathf.Min(res[k], asked[k].room));
            }
        });
    }

    void Craft(Machine m, float dt)
    {
        var r = m.recipe;
        if (r == null) return;
        if (m.crafting)
        {
            m.progress += dt;
            if (m.progress < r.seconds) return;
            for (int i = 0; i < r.outMat.Length; i++) m.output[r.outMat[i]] += r.outCount[i];
            m.crafting = false;
            m.progress = 0f;
            m.crafted++;
        }
        for (int i = 0; i < r.inMat.Length; i++) if (m.stock[r.inMat[i]] < r.inCount[i]) return;
        for (int i = 0; i < r.outMat.Length; i++) if (m.output[r.outMat[i]] + r.outCount[i] > m.OutCap(r.outMat[i])) return;
        for (int i = 0; i < r.inMat.Length; i++) m.stock[r.inMat[i]] -= r.inCount[i];
        m.crafting = true;
    }

    /// Input of a crafting machine: what the recipe needs and has room for.
    static ulong BenchIntake(Machine m)
    {
        var r = m.recipe;
        if (r == null) return 0;
        ulong mask = 0;
        for (int i = 0; i < r.inMat.Length; i++) if (m.stock[r.inMat[i]] < m.InCap(r.inMat[i])) mask |= 1ul << r.inMat[i];
        return mask;
    }

    /// Takes the next cube an output puts out (it is returned if the port finds no room).
    static int TakeOutput(Machine m, Port p)
    {
        if (m.Crafts)
        {
            for (int mat = 1; mat < Mat.Count; mat++) if (m.output[mat] > 0) { m.output[mat]--; return mat; }
            return 0;
        }
        for (int k = 0; k < Mat.Count; k++)   // storage: materials in turn, so a mixed filter sends a mixed stream
        {
            int mat = (p.next + k) % Mat.Count;
            if (mat == 0 || m.stock[mat] <= 0 || !Has(p.mask, mat)) continue;
            m.stock[mat]--;
            p.next = mat + 1;
            return mat;
        }
        return 0;
    }

    readonly FluidSim.PortGpu[] entries = new FluidSim.PortGpu[FluidSim.MaxPorts];
    readonly List<Port> tickPorts = new List<Port>();
    readonly List<Machine> tickOwners = new List<Machine>(), tickBusy = new List<Machine>();

    void Tick()
    {
        int n = 0;
        tickPorts.Clear(); tickOwners.Clear(); tickBusy.Clear();
        foreach (var m in List)
        {
            if (m.pending > 0 || m.site != null) continue;
            int free = m.kind == MachineKind.Storage ? StorageCapacity - m.Total : 0;
            int before = n;
            foreach (var p in m.ports)
            {
                if (n >= FluidSim.MaxPorts) break;
                if (p.cube.x < 1 || p.cube.y < 1 || p.cube.x >= FluidSim.CubesW - 1 || p.cube.y >= FluidSim.CubesH - 2) continue;
                ulong arg;
                uint mode = (uint)p.dir | (p.output ? 4u : 0u);
                if (m.kind == MachineKind.Splitter)
                {
                    int lane = m.ports.IndexOf(p) - 1;
                    if (p.output) mode |= 8u;      // onto a belt only
                    arg = p.output ? (ulong)SplitterGive(m, lane) : SplitterIntake(m);
                }
                else if (m.kind == MachineKind.Crossing)
                {
                    int lane = LaneOf(m, p);
                    if (p.output) mode |= 8u;
                    arg = p.output ? (ulong)SplitterGive(m, lane) : LaneFree(m.splitter, lane) ? LooseMask : 0ul;
                }
                else if (m.kind == MachineKind.Planter)
                {
                    if (p.output) mode |= 8u | 16u;
                    arg = p.output ? (ulong)(PlanterW - 2) : m.stock[Mat.Sapling] < SaplingRoom ? 1ul << Mat.Sapling : 0ul;
                }
                else if (p.output) arg = (ulong)TakeOutput(m, p);
                else if (m.kind == MachineKind.Launcher) arg = Market.Reserve();
                else if (m.kind == MachineKind.Storage) { arg = free > 0 ? p.mask & ItemsMask : 0ul; if (arg != 0) free--; }
                else arg = BenchIntake(m);
                if (arg == 0 && (mode & 8u) == 0) continue;
                if (p.output && m.kind == MachineKind.Caster) arg |= (ulong)(HotShare * sim.MatTable[(int)arg].hotT) << 32;
                entries[n++] = new FluidSim.PortGpu { cube = (uint)(p.cube.y * FluidSim.CubesW + p.cube.x), mode = mode, arg = arg };
                tickPorts.Add(p);
                tickOwners.Add(m);
            }
            if (n > before) { m.pending++; tickBusy.Add(m); }
        }
        // the bowls of the drills; the goods never leave the world, so nobody waits for the result
        if (Drills != null)
            foreach (var d in Drills.List)
                for (int side = -1; side <= 1; side += 2)
                {
                    var q = DrillSystem.PortCube(d.pos, side);
                    if (d.site != null || n >= FluidSim.MaxPorts || q.x < 1 || q.x >= FluidSim.CubesW - 1 || q.y >= FluidSim.CubesH - 2) continue;
                    entries[n++] = new FluidSim.PortGpu { cube = (uint)(q.y * FluidSim.CubesW + q.x), mode = (side < 0 ? 1u : 3u) | 4u | 8u | 16u, arg = DrillSystem.BowlW - 2 };
                    tickPorts.Add(null);
                    tickOwners.Add(null);
                }
        if (n == 0) return;
        var ports = tickPorts.ToArray();
        var owners = tickOwners.ToArray();
        var busy = tickBusy.ToArray();
        var args = new ulong[n];
        for (int k = 0; k < n; k++) args[k] = entries[k].arg;
        int g = gen;
        sim.RunPorts(entries, n, res => OnPorts(g, ports, owners, busy, args, res));
    }

    void OnPorts(int g, Port[] ports, Machine[] owners, Machine[] busy, ulong[] args, uint[] res)
    {
        if (g != gen) return;
        foreach (var m in busy) m.pending--;
        for (int k = 0; k < ports.Length; k++)
        {
            var m = owners[k];
            var p = ports[k];
            if (m == null || (m.kind == MachineKind.Planter && p.output)) continue;       // out of a bowl
            uint r = res != null && k < res.Length ? res[k] : 0u;
            bool alive = List.Contains(m);    // taken down meanwhile: what the pass moved falls out
            if (!p.output)
            {
                if (m.kind == MachineKind.Launcher) Market.Release(args[k]);
                if (r == 0 || r >= Mat.Count) continue;
                if (alive && m.kind == MachineKind.Launcher) Load(m, (int)r, 1);
                else if (alive && m.kind == MachineKind.Splitter) SplitterTake(m, (int)r);
                else if (alive && m.kind == MachineKind.Crossing) m.splitter.lanes[LaneOf(m, p)].Add(new Splitter.Piece { mat = (int)r });
                else if (alive) m.stock[r]++;
                else DropAt(m.Center, (int)r, 1);
            }
            else if (alive && m.kind == MachineKind.Splitter) SplitterResult(m, m.ports.IndexOf(p) - 1, (int)args[k], r);
            else if (alive && m.kind == MachineKind.Crossing) SplitterResult(m, LaneOf(m, p), (int)args[k], r);
            else if (r != 1 && (uint)args[k] != 0)
            {
                int mat = (int)(args[k] & 0xFFFFFFFFul);
                if (!alive) DropAt(m.Center, mat, 1);
                else if (m.kind == MachineKind.Storage) m.stock[mat]++;
                else m.output[mat]++;
            }
        }
    }

    struct PendingDrop { public Vector2 pos; public int mat, n, tries; public float radius, temp; }
    readonly List<PendingDrop> drops = new List<PendingDrop>();

    /// Drops loose cubes around pos; what finds no room is tried again in a wider circle a bit higher.
    public void DropAt(Vector2 pos, int mat, int n, float radius = 0f, int tries = 8, float temp = 20f)
    {
        if (n <= 0) return;
        float r = radius > 0 ? radius : (Mathf.Sqrt(n / Mathf.PI) * 1.4f + 1f) * Cube;
        int g = gen;
        bool ok = sim.Drop(pos, mat, n, temp, placed =>
        {
            if (g == gen && placed < n && tries > 1) DropAt(pos + new Vector2(0, r * 0.5f), mat, n - placed, r * 1.5f, tries - 1, temp);
        }, r);
        if (!ok) drops.Add(new PendingDrop { pos = pos, mat = mat, n = n, radius = r, tries = tries, temp = temp });   // no result slot free: next frame
    }

    public static string BenchStatus(Machine m)
    {
        var r = m.recipe;
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        if (r == null) return "Рецепт не выбран";
        if (m.crafting) return $"Работает: {Mathf.FloorToInt(m.progress / r.seconds * 100f)}%";
        for (int i = 0; i < r.inMat.Length; i++)
            if (m.stock[r.inMat[i]] < r.inCount[i]) return $"Ждёт: {MaterialDB.Names[r.inMat[i]]}";
        return "Выход полон: продукцию нужно увозить";
    }

    // ------------------------------------------------------------ drawing (OnGUI, after Gfx.SetView)
    public static readonly Color InCol = new Color(0.35f, 0.9f, 0.45f), OutCol = new Color(1f, 0.6f, 0.2f);
    static readonly Color Gold = new Color(1f, 0.8f, 0.35f, 0.9f), ClosedCol = new Color(0.55f, 0.55f, 0.58f), SteelCol = new Color(0.7f, 0.73f, 0.78f);
    GUIStyle center;

    public static Rect GuiRect(MachineKind k, Vector2Int origin) => GuiRect(new RectInt(origin, CubesOf(k)));
    public static Rect GuiRect(RectInt cubes) => Gfx.WorldRect(cubes.xMin * Cube, cubes.yMin * Cube, cubes.xMax * Cube, cubes.yMax * Cube);

    /// Info mode shows the same as icons: the plain texts over the machines are left out.
    public bool InfoMode;

    public void Draw(Machine hover, GUIStyle small)
    {
        if (center == null) center = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
        foreach (var m in List)
        {
            if (m.kind == MachineKind.Storage) DrawStorage(m);
            else if (m.kind == MachineKind.Launcher) DrawLauncher(m);
            else if (m.kind == MachineKind.Caster) DrawCaster(m);
            else if (m.kind == MachineKind.Planter) DrawPlanter(m);
            else if (m.kind == MachineKind.Splitter) DrawSplitter(m);
            else if (m.kind == MachineKind.Crossing) DrawCrossing(m);
            else if (m.kind == MachineKind.Sawmill) DrawSawmill(m);
            else DrawBench(m);
            foreach (var p in m.ports) if (m.kind != MachineKind.Splitter || !p.output) DrawPort(p, m.site == null && (m.kind == MachineKind.Storage ? p.mask != 0 : m.kind == MachineKind.Crossing ? m.splitter.open[LaneOf(m, p)] : m.kind != MachineKind.Launcher || LauncherOpen), 1f);
            if (m == hover || m == Selected) foreach (var p in Parts(m.kind, m.origin)) Gfx.Frame(GuiRect(p), Gold, 2f);
        }
        DrawShots();
    }

    /// Port marker: the port cube tinted (green input, orange output, grey closed) and an arrow through the
    /// wall one cube higher, so it does not hide the goods on the belt.
    public static void DrawPort(Port p, bool open, float alpha)
    {
        var r = Gfx.CubeRect(p.cube.x, p.cube.y);
        var c = !open ? ClosedCol : p.output ? OutCol : InCol;
        Gfx.Fill(r, new Color(c.r, c.g, c.b, 0.8f * alpha));
        if (!p.output)      // an input also takes what comes one cube higher or lower
            for (int k = -1; k <= 1; k += 2) Gfx.Fill(Gfx.CubeRect(p.cube.x, p.cube.y + k), new Color(c.r, c.g, c.b, 0.3f * alpha));
        var d = ValveSystem.DirOf(p.dir);
        var dg = new Vector2(d.x, -d.y);
        float s = Cube * Gfx.Ppc, w = Mathf.Max(1.5f, Gfx.Ppc * 0.4f);
        var mid = r.center + new Vector2(0, -s);
        Vector2 inner = mid - dg * s * 0.4f, outer = mid + dg * s * 1.8f;
        c.a = 0.95f * alpha;
        if (p.output) Arrow(inner, outer, w, c); else Arrow(outer, inner, w, c);
    }

    static void Arrow(Vector2 a, Vector2 b, float w, Color c)
    {
        var d = (b - a).normalized;
        var n = new Vector2(-d.y, d.x);
        float head = Mathf.Min((b - a).magnitude * 0.4f, Cube * 1.5f * Gfx.Ppc);
        Gfx.Line(a, b, w, c);
        Gfx.Line(b, b - d * head + n * head * 0.75f, w, c);
        Gfx.Line(b, b - d * head - n * head * 0.75f, w, c);
    }

    Color MatColor(int m) { Color c = sim.MatTable[m].color; return new Color(c.r, c.g, c.b, 1f); }

    /// Inside of a storage: packed goods in layers by material, the fill level against the capacity.
    void DrawStorage(Machine m)
    {
        float T = TileUnits;
        float x0 = m.origin.x * Cube + T, y0 = m.origin.y * Cube + T, x1 = m.origin.x * Cube + (StorageW - 1) * T, y1 = m.origin.y * Cube + (StorageH - 1) * T;
        var inside = Gfx.WorldRect(x0, y0, x1, y1);
        Gfx.Fill(inside, new Color(0.08f, 0.075f, 0.07f, 0.93f));
        int cap = StorageCapacity, total = 0;
        float y = y0;
        for (int mat = 1; mat < Mat.Count; mat++)
        {
            int c = m.stock[mat];
            if (c <= 0) continue;
            total += c;
            float h = Mathf.Max((y1 - y0) * c / cap, 0.7f);   // every material inside stays visible
            Gfx.Fill(Gfx.WorldRect(x0, y, x1, y + h), MatColor(mat));
            y += h;
            Gfx.Fill(Gfx.WorldRect(x0, y - 0.15f, x1, y), new Color(0, 0, 0, 0.35f));
        }
        if (y > y0)   // packed crates: a faint grid over the goods
        {
            var filled = Gfx.WorldRect(x0, y0, x1, y);
            for (float gx = x0 + 4f; gx < x1 - 0.1f; gx += 4f)
            {
                float px = Gfx.ToGui(new Vector2(gx, 0)).x;
                Gfx.Fill(new Rect(px, filled.y, 1f, filled.height), new Color(0, 0, 0, 0.3f));
            }
        }
        Gfx.Frame(inside, new Color(0, 0, 0, 0.6f), 1f);
        if (Gfx.Ppc >= 1.2f && !InfoMode)
        {
            string txt = $"{total} / {cap}";
            var tr = new Rect(inside.center.x - 60, inside.y + 4, 120, 18);
            Gfx.Fill(new Rect(inside.center.x - center.CalcSize(new GUIContent(txt)).x * 0.5f - 4, tr.y + 1, center.CalcSize(new GUIContent(txt)).x + 8, 16), new Color(0, 0, 0, 0.55f));
            GUI.Label(tr, txt, center);
        }
    }

    /// Nursery looks (mirrored with it): a hopper with the inputs over the input housing, a row of pots on the worktop,
    /// the stack of products over the output housing.
    void DrawBench(Machine m)
    {
        float T = TileUnits, X0 = m.origin.x * Cube, Y0 = m.origin.y * Cube, W = BenchW * T, top = Y0 + BenchH * T;
        float L(float u) => m.mirrored ? X0 + W - u : X0 + u;
        Rect R(float u0, float v0, float u1, float v1) => Gfx.WorldRect(Mathf.Min(L(u0), L(u1)), v0, Mathf.Max(L(u0), L(u1)), v1);
        var r = m.recipe;
        int inMat = r != null ? r.inMat[0] : 0, outMat = r != null ? r.outMat[0] : 0;
        // hopper
        float fill = r != null ? Mathf.Clamp01(m.stock[inMat] / (float)Mathf.Max(1, m.InCap(inMat))) : 0f;
        if (fill > 0) Gfx.Fill(R(1.2f, top, T - 1.2f, top + 0.4f + fill * 3.6f), MatColor(inMat));
        Gfx.WorldLine(new Vector2(L(0.2f), top + 4.5f), new Vector2(L(1.4f), top), 0.5f, SteelCol);
        Gfx.WorldLine(new Vector2(L(T - 0.2f), top + 4.5f), new Vector2(L(T - 1.4f), top), 0.5f, SteelCol);
        // flow arrow in the hollow under the worktop
        var a = Gfx.ToGui(new Vector2(L(T + 3f), Y0 + 6f));
        var b = Gfx.ToGui(new Vector2(L(W - T - 3f), Y0 + 6f));
        Arrow(a, b, Mathf.Max(1f, Gfx.Ppc * 0.3f), new Color(1f, 0.8f, 0.3f, 0.35f));
        {
            // a row of pots on the worktop, their sprouts grow with the craft
            float u = m.crafting ? Mathf.Clamp01(m.progress / r.seconds) : 0f;
            for (int k = 0; k < 5; k++)
            {
                float x = T + 3.2f + k * (W - 2f * T - 6.4f) / 4f;
                Gfx.Fill(R(x - 1.3f, top, x + 1.3f, top + 1.4f), new Color(0.62f, 0.33f, 0.2f));
                Gfx.Fill(R(x - 1.5f, top + 1.1f, x + 1.5f, top + 1.6f), new Color(0.72f, 0.4f, 0.25f));
                if (m.crafting) DrawSprout(new Vector2(L(x), top + 1.6f), Mathf.Clamp01(u * 1.3f - k * 0.06f));
            }
        }
        // products waiting for the output
        int outN = r != null ? m.output[outMat] : 0;
        if (outN > 0)
        {
            float h = Mathf.Clamp01(outN / (float)Mathf.Max(1, m.OutCap(outMat))) * 5f + 0.4f;
            Gfx.Fill(R(W - T + 0.6f, top, W - 0.6f, top + h), MatColor(outMat));
            for (float v = top + 0.8f; v < top + h; v += 0.8f) Gfx.Fill(R(W - T + 0.6f, v - 0.08f, W - 0.6f, v), new Color(0, 0, 0, 0.35f));
        }
        // progress bar
        if (r != null)
        {
            var bar = R(T, top + 5.5f, W - T, top + 6.3f);
            Gfx.Fill(bar, new Color(0, 0, 0, 0.6f));
            float u = m.crafting ? Mathf.Clamp01(m.progress / r.seconds) : 0f;
            if (u > 0) Gfx.Fill(R(T, top + 5.5f, T + (W - 2f * T) * u, top + 6.3f), new Color(1f, 0.8f, 0.3f, 0.9f));
            if (Gfx.Ppc >= 2.5f && !InfoMode)
            {
                string txt = $"{r.name}:  {MaterialDB.Names[inMat]} {m.stock[inMat]}/{m.InCap(inMat)}  →  {MaterialDB.Names[outMat]} {outN}/{m.OutCap(outMat)}";
                var w = center.CalcSize(new GUIContent(txt)).x;
                var tr = new Rect(bar.center.x - w * 0.5f, bar.y - 20, w, 18);
                Gfx.Fill(new Rect(tr.x - 4, tr.y + 1, w + 8, 16), new Color(0, 0, 0, 0.55f));
                GUI.Label(tr, txt, center);
            }
        }
    }

    /// Sawmill, a conveyor on whose way the logs become planks: the pile of logs behind the input, one log riding out
    /// of it under three saws set in the roof (behind each saw it is cut once more), the stack of planks at the output.
    void DrawSawmill(Machine m)
    {
        const float C = Cube, W = SawW * N * C, H = SawH * N * C, Floor = C, Roof = H - C, Thick = 1f, LogW = 2.7f;
        float X0 = m.origin.x * C, Y0 = m.origin.y * C;
        float L(float u) => m.mirrored ? X0 + W - u : X0 + u;
        Rect R(float u0, float v0, float u1, float v1) => Gfx.WorldRect(Mathf.Min(L(u0), L(u1)), Y0 + v0, Mathf.Max(L(u0), L(u1)), Y0 + v1);
        var r = m.recipe;
        int inMat = r.inMat[0], outMat = r.outMat[0], outN = m.output[outMat];
        Color log = MatColor(inMat), plank = MatColor(outMat), dark = new Color(0, 0, 0, 0.45f);
        Gfx.Fill(R(C, Floor, W - C, Roof), new Color(0.09f, 0.085f, 0.08f, 0.93f));
        // the buffer: every log it holds, three side by side in a row
        for (int k = 0; k < Mathf.Min(m.stock[inMat], 12); k++)
        {
            float a = C + 0.2f + k % 3 * LogW, v = Floor + k / 3 * Thick;
            Gfx.Fill(R(a, v, a + LogW - 0.15f, v + Thick - 0.12f), Gfx.Shade(log, k % 2 == 0 ? 1f : 0.86f));
            Gfx.Fill(R(a + LogW - 0.7f, v + 0.12f, a + LogW - 0.2f, v + Thick - 0.24f), Color.Lerp(log, plank, 0.7f));     // the cut end
        }
        // the log being sawn: solid before the saws, sliced and pale behind them
        const float From = 5.4f, To = 25.6f, Len = 4.6f, Tall = 1.7f;
        if (m.crafting)
        {
            float tail = Mathf.Lerp(From, To - Len, Mathf.Clamp01(m.progress / r.seconds)), head = tail + Len;
            Gfx.Fill(R(tail, Floor, head, Floor + Tall), log);
            for (int k = 0; k < SawAt.Length; k++)
            {
                float a = Mathf.Max(tail, SawAt[k]);
                if (a >= head) break;
                Gfx.Fill(R(a, Floor, head, Floor + Tall), Color.Lerp(log, plank, (k + 1f) / SawAt.Length));
                for (int cut = 1; cut <= k + 1; cut++) Gfx.Fill(R(a, Floor + Tall * cut / (k + 2f) - 0.08f, head, Floor + Tall * cut / (k + 2f) + 0.08f), dark);
            }
        }
        // planks waiting for the output, two stacks
        float board = (Roof - Floor) / Mathf.Ceil(Mathf.Max(1, m.OutCap(outMat)) / 2f);
        for (int k = 0; k < Mathf.Min(outN, m.OutCap(outMat)); k++)
        {
            float a = W - C - 4.4f + k % 2 * 2.2f, v = Floor + k / 2 * board;
            Gfx.Fill(R(a, v, a + 2.05f, v + board * 0.8f), plank);
        }
        // saws: they stand out of the roof and reach down through the log
        float spin = m.crafting ? Time.time * 700f * (m.mirrored ? -1f : 1f) : 0f, size = 6.6f * Gfx.Ppc;
        var gm = GUI.matrix;
        for (int k = 0; k < SawAt.Length; k++)
        {
            var c = Gfx.ToGui(new Vector2(L(SawAt[k]), Y0 + Roof - 0.4f));
            GUIUtility.RotateAroundPivot(spin + k * 17f, c);
            GUI.DrawTexture(new Rect(c.x - size * 0.5f, c.y - size * 0.5f, size, size), ToolIcons.SawBlade);
            GUI.matrix = gm;
            Gfx.Fill(R(SawAt[k] - 0.8f, Roof - 1.2f, SawAt[k] + 0.8f, Roof + 0.4f), new Color(0.25f, 0.26f, 0.3f));      // the motor on its axle
        }
        if (Gfx.Ppc < 2.5f || InfoMode) return;
        string txt = $"{MaterialDB.Names[inMat]} {m.stock[inMat]}/{m.InCap(inMat)}  →  {MaterialDB.Names[outMat]} {outN}/{m.OutCap(outMat)}";
        float w = center.CalcSize(new GUIContent(txt)).x;
        var over = Gfx.ToGui(new Vector2(X0 + W * 0.5f, Y0 + H + 2.4f));
        var tr = new Rect(over.x - w * 0.5f, over.y - 20, w, 18);
        Gfx.Fill(new Rect(tr.x - 4, tr.y + 1, w + 8, 16), new Color(0, 0, 0, 0.55f));
        GUI.Label(tr, txt, center);
    }
    static readonly float[] SawAt = { 13.2f, 17.4f, 21.6f };       // units from the input end

    /// Casting machine, after a real ingot casting line (a tundish pouring into moulds on an endless chain): the cup
    /// with the melt at the input end, moulds riding to the output end while their metal goes from glowing to solid.
    void DrawCaster(Machine m)
    {
        float T = TileUnits, C = Cube, X0 = m.origin.x * Cube, Y0 = m.origin.y * Cube, W = BenchW * T;
        float L(float u) => m.mirrored ? X0 + W - u : X0 + u;
        Rect R(float u0, float v0, float u1, float v1) => Gfx.WorldRect(Mathf.Min(L(u0), L(u1)), Y0 + v0, Mathf.Max(L(u0), L(u1)), Y0 + v1);
        var r = m.recipe;
        int inMat = r.inMat[0], outMat = r.outMat[0];
        float hotT = sim.MatTable[outMat].hotT;
        Color metal = MatColor(outMat), melt = GlowColor(MatColor(inMat), hotT + 100f);
        // the melt taken in, seen in the cup
        float fill = Mathf.Clamp01((m.stock[inMat] + m.melt) / Mathf.Max(1, m.InCap(inMat)));
        if (fill > 0) Gfx.Fill(R(1f * C, 4f * C, 6f * C, (4f + 3.4f * fill) * C), melt);
        // chain with moulds
        float x0 = 8f * C, x1 = 20f * C, y = 4f * C + 0.9f;
        const int moulds = 6;
        float pitch = (x1 - x0) / moulds, u = m.crafting ? Mathf.Clamp01(m.progress / r.seconds) : 0f;
        Gfx.Fill(R(x0, 4f * C, x1, 4f * C + 0.8f), new Color(0.12f, 0.12f, 0.13f));
        for (float x = x0 + Mathf.Repeat(u * pitch, 1.6f); x < x1 - 0.4f; x += 1.6f) Gfx.Fill(R(x, 4f * C + 0.15f, x + 0.7f, 4f * C + 0.65f), SteelCol);
        int poured = m.crafted + (m.crafting ? 1 : 0);
        for (int k = 0; k < moulds; k++)
        {
            float x = x0 + (k + (m.crafting ? u : 1f)) * pitch - pitch;      // the first mould slides in from under the spout
            float a = Mathf.Max(x + 0.4f, x0), b = Mathf.Min(x + pitch - 0.4f, x1);
            if (b <= a) continue;
            Gfx.Fill(R(a, y, b, y + 2.6f), new Color(0.2f, 0.19f, 0.19f));
            if (k < poured && b - a > 1.2f) Gfx.Fill(R(a + 0.5f, y + 0.7f, b - 0.5f, y + 2.6f), GlowColor(metal, Mathf.Lerp(hotT, HotShare * hotT, (k + u) / moulds)));
        }
        // spout from the cup over the first mould, and the stream while pouring
        Gfx.Fill(R(6f * C, 6.2f * C, 9.2f * C, 6.7f * C), new Color(0.27f, 0.25f, 0.24f));
        if (m.crafting && u < 0.6f) Gfx.Fill(R(8.6f * C, y + 1.4f, 9f * C, 6.2f * C), melt);
        // ingots waiting for the output
        int outN = m.output[outMat];
        float top = BenchH * T;
        if (outN > 0)
        {
            float h = Mathf.Clamp01(outN / (float)Mathf.Max(1, m.OutCap(outMat))) * 5f + 0.6f;
            Gfx.Fill(R(W - T + 0.8f, top, W - 0.8f, top + h), GlowColor(metal, HotShare * hotT));
            for (float v = top + 0.8f; v < top + h; v += 0.8f) Gfx.Fill(R(W - T + 0.8f, v - 0.08f, W - 0.8f, v), new Color(0, 0, 0, 0.35f));
        }
        var bar = R(T, top + 5.5f, W - T, top + 6.3f);
        Gfx.Fill(bar, new Color(0, 0, 0, 0.6f));
        if (u > 0) Gfx.Fill(R(T, top + 5.5f, T + (W - 2f * T) * u, top + 6.3f), new Color(1f, 0.8f, 0.3f, 0.9f));
        if (Gfx.Ppc < 2.5f || InfoMode) return;
        string txt = $"{MaterialDB.Names[inMat]} {m.stock[inMat]}/{m.InCap(inMat)}  →  {MaterialDB.Names[outMat]} {outN}/{m.OutCap(outMat)}";
        var w = center.CalcSize(new GUIContent(txt)).x;
        var tr = new Rect(bar.center.x - w * 0.5f, bar.y - 20, w, 18);
        Gfx.Fill(new Rect(tr.x - 4, tr.y + 1, w + 8, 16), new Color(0, 0, 0, 0.55f));
        GUI.Label(tr, txt, center);
    }

    /// A metal's colour at a temperature: glows from about 500 C up, like HeatEmission in the shaders.
    static Color GlowColor(Color c, float t)
    {
        float x = Mathf.Clamp01((t - 480f) / 900f);
        var hot = Color.Lerp(new Color(0.85f, 0.18f, 0.04f), new Color(1f, 0.78f, 0.35f), x);
        c = Color.Lerp(c, hot, Mathf.Clamp01(x * 2f));
        c.a = 1f;
        return c;
    }

    // ------------------------------------------------------------ settings panel
    GUIStyle toggle, number;
    int portSel;
    Machine panelFor;

    Rect PanelRect(Machine m, float w, float h)
    {
        var top = Gfx.ToGui(new Vector2(m.Center.x, m.Rect.yMax * Cube));
        var r = new Rect(top.x - w * 0.5f, top.y - h - 10f, w, h);
        r.x = Mathf.Clamp(r.x, 4, Screen.width - r.width - 4);
        r.y = Mathf.Clamp(r.y, 4, Screen.height - r.height - 4);
        Panel = r;
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.94f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.7f));
        return r;
    }

    /// Settings of the selected machine next to it.
    public void DrawPanel(GUIStyle title, GUIStyle small, Color[] matColors)
    {
        var m = Selected;
        if (m == null) { Panel = Rect.zero; return; }
        if (toggle == null) toggle = new GUIStyle(GUI.skin.button) { fontSize = 11, richText = true, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(18, 4, 2, 2) };
        if (number == null) number = new GUIStyle(GUI.skin.button) { fontSize = 12, richText = true, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0) };
        if (panelFor != m) { panelFor = m; portSel = 0; }
        if (m.kind == MachineKind.Storage) StoragePanel(m, title, small, matColors);
        else if (m.kind == MachineKind.Launcher) LauncherPanel(m, title, small, matColors);
        else if (m.kind == MachineKind.Planter) PlanterPanel(m, title, small);
        else if (m.kind == MachineKind.Splitter) SplitterPanel(m, title, small, matColors);
        else if (m.kind == MachineKind.Crossing) CrossingPanel(m, title, small);
        else BenchPanel(m, title, small);
    }

    void Swatch(Rect b, Color c)
    {
        var sw = new Rect(b.x + 5, b.y + (b.height - 10) * 0.5f, 10, 10);
        Gfx.Fill(sw, new Color(c.r, c.g, c.b, 1f));
        Gfx.Frame(sw, new Color(0, 0, 0, 0.6f));
    }

    void StoragePanel(Machine m, GUIStyle title, GUIStyle small, Color[] matColors)
    {
        const float W = 440f;
        var have = new List<int>();
        for (int i = 1; i < Mat.Count; i++) if (m.stock[i] > 0) have.Add(i);
        int contentRows = Mathf.Max(1, (have.Count + 2) / 3), filterRows = (StorageItems.Length + 2) / 3;
        float h = 30 + 22 + contentRows * 20 + 30 + 2 * 28 + 38 + 24 + filterRows * 24 + 44;
        var r = PanelRect(m, W, h);
        float bw = (W - 28) / 3f;
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Склад</b> · {MaterialDB.Names[m.mat]}", title);
        float y = r.y + 30;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Заполнено: <b>{m.Total}</b> из {StorageCapacity}  <color=#aaa>(в {Pack} раз плотнее россыпи)</color>", small);
        y += 22;
        if (have.Count == 0) GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), "<color=#aaa>Пусто</color>", small);
        for (int k = 0; k < have.Count; k++)
        {
            int mat = have[k];
            var b = new Rect(r.x + 10 + (k % 3) * (bw + 4), y + (k / 3) * 20, bw, 18);
            Swatch(b, matColors[mat]);
            GUI.Label(new Rect(b.x + 20, b.y, b.width - 20, 18), $"{MaterialDB.Names[mat]} <b>{m.stock[mat]}</b>", small);
        }
        y += contentRows * 20 + 6;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), "<b>Порты</b> — выберите, чтобы настроить фильтр:", small);
        y += 24;
        portSel = Mathf.Clamp(portSel, 0, m.ports.Count - 1);
        float pw = (W - 24) / 2f;
        for (int k = 0; k < m.ports.Count; k++)
        {
            var p = m.ports[k];
            var b = new Rect(r.x + 10 + (k % 2) * (pw + 4), y + (k / 2) * 28, pw, 24);
            string state = p.mask == 0 ? "закрыт" : (p.mask & ItemsMask) == ItemsMask ? "всё" : $"{Bits(p.mask)} мат.";
            var prev = GUI.backgroundColor;
            var col = p.mask == 0 ? ClosedCol : p.output ? OutCol : InCol;
            GUI.backgroundColor = k == portSel ? new Color(1f, 0.8f, 0.35f) : Color.Lerp(col, Color.white, 0.4f);
            if (GUI.Button(b, $"{p.name}: <b>{state}</b>", toggle)) portSel = k;
            GUI.backgroundColor = prev;
            Swatch(b, col);
        }
        y += 2 * 28 + 2;
        var sel = m.ports[portSel];
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 36), sel.output
            ? $"<b>{sel.name}</b> выталкивает отмеченное по очереди, со скоростью ленты. Ничего не отмечено — выход закрыт."
            : $"<b>{sel.name}</b> принимает с ленты отмеченное, остальное ждёт на ленте.", small);
        y += 38;
        ulong mask = sel.mask;
        GUI.Label(new Rect(r.x + 10, y, 150, 20), "<b>Сыпучие</b>", small);
        if (GUI.Button(new Rect(r.xMax - 140, y, 62, 18), "Все")) mask |= ItemsMask;
        if (GUI.Button(new Rect(r.xMax - 74, y, 64, 18), "Ничего")) mask = 0;
        y += 24;
        for (int k = 0; k < StorageItems.Length; k++)
        {
            int mat = StorageItems[k];
            var b = new Rect(r.x + 10 + (k % 3) * (bw + 4), y + (k / 3) * 24f, bw, 22);
            bool on = Has(mask, mat);
            var prev = GUI.backgroundColor;
            GUI.backgroundColor = on ? new Color(1f, 0.8f, 0.35f) : new Color(0.55f, 0.55f, 0.58f);
            if (GUI.Button(b, on ? $"<b>{MaterialDB.Names[mat]}</b>" : $"<color=#ccc>{MaterialDB.Names[mat]}</color>", toggle)) mask ^= 1ul << mat;
            GUI.backgroundColor = prev;
            Swatch(b, matColors[mat]);
        }
        sel.mask = mask;
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }

    static int Bits(ulong v) { int c = 0; while (v != 0) { c += (int)(v & 1ul); v >>= 1; } return c; }

    void BenchPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        const float W = 420f;
        var list = Recipes.Of(m.kind);
        float h = 30 + 22 + list.Length * 30 + 8 + 22 + 22 + 22 + 44;
        var r = PanelRect(m, W, h);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>{NameOf(m.kind)}</b> · {MaterialDB.Names[m.mat]}, скорость {m.Price.speed * 100f:0}%", title);
        float y = r.y + 30;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), m.kind == MachineKind.Caster ? "Что отливать — клик выбирает:" : "Рецепт — клик выбирает:", small);
        y += 22;
        foreach (var rec in list)
        {
            var prev = GUI.backgroundColor;
            bool on = m.recipe == rec;
            GUI.backgroundColor = on ? new Color(1f, 0.8f, 0.35f) : new Color(0.7f, 0.7f, 0.72f);
            if (GUI.Button(new Rect(r.x + 10, y, r.width - 20, 26), $"<b>{rec.name}</b>   {rec.Text()}   <color=#ddd>{rec.seconds / m.Price.speed:0.#} с</color>", toggle) && !on) SetRecipe(m, rec);
            GUI.backgroundColor = prev;
            y += 30;
        }
        y += 8;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Состояние: <b>{BenchStatus(m)}</b>   сделано: {m.crafted}", small);
        y += 22;
        var rc = m.recipe;
        if (rc != null)
        {
            string ins = "", outs = "";
            for (int i = 0; i < rc.inMat.Length; i++) ins += $"{MaterialDB.Names[rc.inMat[i]]} <b>{m.stock[rc.inMat[i]]}</b>/{m.InCap(rc.inMat[i])}  ";
            for (int i = 0; i < rc.outMat.Length; i++) outs += $"{MaterialDB.Names[rc.outMat[i]]} <b>{m.output[rc.outMat[i]]}</b>/{m.OutCap(rc.outMat[i])}  ";
            GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Вход: {ins}", small);
            GUI.Label(new Rect(r.x + 10, y + 22, r.width - 20, 20), $"Выход: {outs}", small);
        }
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
