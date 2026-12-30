using System;
using System.Collections.Generic;
using UnityEngine;

/// A crafting recipe: inputs are taken when a craft starts, outputs appear when it ends.
public class Recipe
{
    public string name;
    public int[] inMat, inCount, outMat, outCount;
    public float seconds;
    public int wetIn, wetOut;               // liquids it takes and makes, 0: none (Mixer.cs)
    public float wetInCubes, wetOutCubes;

    public bool Uses(int m) => Array.IndexOf(inMat, m) >= 0;
    /// Its name in saved games.
    public string Key => string.Join("+", Array.ConvertAll(inMat, m => MaterialDB.Ids[m])) + ">" + string.Join("+", Array.ConvertAll(outMat, m => MaterialDB.Ids[m])) + (wetOut != 0 ? "~" + MaterialDB.Ids[wetOut] : "");

    public string Text()
    {
        string Side(int[] mats, int[] counts, int wet, float cubes)
        {
            var parts = new List<string>();
            for (int i = 0; i < mats.Length; i++) parts.Add($"{counts[i]} × {MaterialDB.Names[mats[i]]}");
            if (wet != 0) parts.Add($"{cubes:0.#} × {MaterialDB.Names[wet]}");
            return string.Join(" + ", parts);
        }
        return $"{Side(inMat, inCount, wetIn, wetInCubes)} → {Side(outMat, outCount, wetOut, wetOutCubes)}";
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
        new Recipe { name = "Саженцы", inMat = new[] { Mat.Litter }, inCount = new[] { 25 }, outMat = new[] { Mat.Sapling }, outCount = new[] { 1 }, seconds = 7.5f },
    };

    /// Casting machine: one cube of melt gives one ingot (what one cube of ore melts into).
    public static readonly Recipe[] Caster =
    {
        Cast("Медь", Mat.MoltenCopper, Mat.CopperIngot), Cast("Железо", Mat.MoltenMetal, Mat.IronIngot),
        Cast("Сталь", Mat.MoltenSteel, Mat.SteelIngot), Cast("Золото", Mat.MoltenGold, Mat.GoldIngot),
        Cast("Стекло", Mat.MoltenGlass, Mat.GlassIngot), Cast("Алюминий", Mat.MoltenAluminium, Mat.AluminiumIngot),
    };

    /// Crusher: one piece at a time, all of these at once; what is not here passes through as it is. Ingots go back to what
    /// was melted for them, one for one.
    public static readonly Recipe[] Crusher =
    {
        Crush(Mat.Gravel, Mat.Sand), Crush(Mat.BasaltGravel, Mat.Sand), Crush(Mat.SlateRubble, Mat.PressedClay),
        Crush(Mat.LimestoneRubble, Mat.Sand), Crush(Mat.QuartziteRubble, Mat.Sand), Crush(Mat.ObsidianRubble, Mat.Sand),
        Crush(Mat.CopperIngot, Mat.CopperOre), Crush(Mat.IronIngot, Mat.IronOre), Crush(Mat.SteelIngot, Mat.SteelScrap), Crush(Mat.GoldIngot, Mat.GoldOre),
        Crush(Mat.GlassIngot, Mat.GlassMix),
    };

    /// Enricher: mind the order, the first goes to the lower outlet (Enricher.cs). It picks by itself what there is enough of.
    public static readonly Recipe[] Enricher =
    {
        new Recipe { name = "Урановое топливо", inMat = new[] { Mat.UraniumOre }, inCount = new[] { 4 }, outMat = new[] { Mat.Uranium, Mat.Gravel }, outCount = new[] { 1, 3 }, seconds = 4f },
        new Recipe { name = "Урановое топливо", inMat = new[] { Mat.CleanOre }, inCount = new[] { 2 }, outMat = new[] { Mat.Uranium, Mat.Gravel }, outCount = new[] { 1, 1 }, seconds = 4f },
    };

    /// Mixer: the first product goes to the lower outlet (Mixer.cs). What lies in a storage comes out of it in turn, so equal
    /// parts, as in concrete, need no doser.
    public static readonly Recipe[] Mixer =
    {
        Mix("Чистый песок", new[] { Mat.Sand }, new[] { 4 }, 2f, new[] { Mat.CleanSand, Mat.LooseDirt }, new[] { 3, 1 }),
        Mix("Стекольная смесь", new[] { Mat.CleanSand, Mat.Ash }, new[] { 4, 1 }, 0f, new[] { Mat.GlassMix }, new[] { 5 }),
        Mix("Глина из земли", new[] { Mat.LooseDirt }, new[] { 4 }, 2f, new[] { Mat.Sand }, new[] { 1 }, Mat.Clay, 3f),
        Mix("Глина из сланца", new[] { Mat.PressedClay }, new[] { 2 }, 4f, new int[0], new int[0], Mat.Clay, 6f),
        Mix("Бетон", new[] { Mat.LimestoneRubble, Mat.Gravel, Mat.Sand }, new[] { 2, 2, 2 }, 2f, new int[0], new int[0], Mat.WetConcrete, 6f),
        Mix("Чистая урановая руда", new[] { Mat.UraniumOre }, new[] { 4 }, 2f, new[] { Mat.CleanOre, Mat.Gravel }, new[] { 3, 1 }),
    };

    static Recipe Mix(string name, int[] inMat, int[] inCount, float water, int[] outMat, int[] outCount, int wetOut = 0, float wetOutCubes = 0f) =>
        new Recipe { name = name, inMat = inMat, inCount = inCount, outMat = outMat, outCount = outCount, wetIn = water > 0f ? Mat.Water : 0, wetInCubes = water, wetOut = wetOut, wetOutCubes = wetOutCubes, seconds = 6f };

    static Recipe Crush(int from, int to, int count = 1, float seconds = 0.35f) =>
        new Recipe { name = "", inMat = new[] { from }, inCount = new[] { 1 }, outMat = new[] { to }, outCount = new[] { count }, seconds = seconds };

    static Recipe Cast(string name, int melt, int ingot) =>
        new Recipe { name = name, inMat = new[] { melt }, inCount = new[] { 1 }, outMat = new[] { ingot }, outCount = new[] { 1 }, seconds = 1f };

    /// What a melt is cast into, null: not into ingots.
    public static Recipe CastOf(int melt) => Array.Find(Caster, r => r.inMat[0] == melt);

    public static Recipe[] Of(MachineKind k) => k == MachineKind.Sawmill ? Sawmill : k == MachineKind.Nursery ? Nursery : k == MachineKind.Caster ? Caster : k == MachineKind.Enricher ? Enricher : k == MachineKind.Mixer ? Mixer : null;
}

/// The numbers are in saved games: new kinds go to the end.
public enum MachineKind { Storage, Sawmill, Launcher, Caster, Nursery, Planter, Splitter, Crossing, Doser, Accumulator, Well, Column, Burner, Crusher, Mirrors, Cooler, CoolerSide, Gate, WindTurbine, Knife, Electrode, Drive, Enricher, Transformer, TubeIn, TubeOut, Forester, Mixer, Emitter, EmitterSide, Photo, PhotoSide }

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
    public bool belt;           // output of a storage, splitter or crossing: a belt stands there (told by PortK)
    // Docking.cs: what stands right against the port, a valve in between, and the bowl an input reaches into (mode bits, 0: none)
    public Machine dock; public Port dockPort; public ValveSystem.Valve gate; public uint bowl;
}

public class Machine : IPowered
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
    public int byBelt;              // cubes that came in through its ports
    public float[] melts;                                // casting machine: taken in liquid short of a whole cube, of each melt
    public readonly int[] moulds = new int[MachineSystem.Moulds];        // ... and what its last castings were of, for the picture
    public bool lid;                                     // ... out of an old save, open over the chain: MachineSystem.Update closes it
    public readonly Body body = new Body();
    public int pending;                                  // port passes in flight (their results not read yet)
    public int asking;                                   // inputs asked in them: each may bring a piece
    public readonly int[] flying = new int[Mat.Count];   // pieces handed to an output in them: still counted in the stock (storage) or the output
    /// Pieces of a storage nobody has a hand on.
    public int Ready(int mat) => stock[mat] - flying[mat];
    public Planter planter;                              // planter: its winch and tree
    public Forester forester;
    public float[] fit; public float fitAt; public int fitTurn;      // crossing: heights its lanes are drawn between
    public Splitter splitter;                            // splitter, crossing: what rides through it
    public Crusher crusher;
    public Well well;
    public Column column;
    public Burner burner;
    public Mirrors mirrors;
    public Cooler cooler;
    public Gate gate;
    public WindTurbine wind;
    public Emitter emitter;
    public Photo photo;
    public Generator Makes => (Generator)wind ?? photo;  // what makes current by itself
    public Knife knife;
    public Electrode electrode;
    public Drive drive;
    public bool Off;                                     // told to stand still by a signal (SignalSystem)
    public readonly List<FluidPort> fluids = new List<FluidPort>();      // where pipes join it
    public Tube tube;                                    // a mouth: the tube it belongs to (null: not built yet)
    public float due, credit; public bool now; public int looked;        // ... its passes: MachineSystem.WindMouths, HandOver, how often it has looked for a belt
    public float charge, flow;                           // accumulator: joules, watts it takes in (less than nothing: gives)
    public Transformer trafo;
    public float Power { get; set; }                     // see IPowered
    public float Wants => knife != null ? (site == null ? MachineSystem.KnifeWants(this) : 0f) : Price.watts > 0f && site == null && !Off && (well == null || well.busy) && (!Crafts || crafting) ? Price.watts : 0f;
    /// Crafting: its material and the current it gets.
    public float Pace => Price.speed * Price.Rate(Power);
    public Site site;                                    // being rebuilt from another material: stands still, keeps everything

    public bool Crafts => Recipes.Of(kind) != null;      // sawmill, nursery, casting machine
    public BuildCatalog.Option Price => MachineSystem.PriceOf(kind, mat);
    public Vector2Int Size => MachineSystem.CubesOf(kind);
    public RectInt Rect => new RectInt(origin, Size);   // cubes
    /// Storage: how many pieces fit in. An old wooden one may hold more than that: it keeps it, but takes in nothing.
    public int Capacity => MachineSystem.CapacityOf(mat);
    public int Total { get { int s = 0; for (int i = 0; i < Mat.Count; i++) s += stock[i] + output[i]; return s + (planter != null ? planter.LoadTotal + (planter.sapling ? 1 : 0) : 0) + (forester?.Total ?? 0) + (splitter?.Total ?? 0); } }
    public Vector2 Above => MachineSystem.SpillAt(kind, origin);
    /// A cube of the machine: the space beside a launcher's rails is free.
    public bool Holds(Vector2Int q) => Array.Exists(MachineSystem.Parts(kind, origin), p => p.Contains(q)) || (gate != null && MachineSystem.BoltOf(this).Contains(q)) || (drive != null && MachineSystem.ShaftOf(this).Contains(q));
    public Vector2 Center => Rect.center * FluidSim.Cube;
    public Rect WorldRect => new Rect(Rect.x * FluidSim.Cube, Rect.y * FluidSim.Cube, Rect.width * FluidSim.Cube, Rect.height * FluidSim.Cube);
    public int brim;                    // storage: 0 not looked at yet, 1 has room, 2 full, and the log has been told
    public string lacks;                // it stands for want of this (MachineSystem.Lacks)
    public float lacksSince;

    int Index(int[] mats, int m) => recipe == null ? -1 : Array.IndexOf(mats, m);
    /// Crafting machines' buffers hold MachineSystem.Pack crafts' worth of every input and output. An enricher takes what any of its recipes needs.
    public int InCap(int m)
    {
        var r = kind == MachineKind.Enricher ? Array.Find(Recipes.Enricher, o => o.Uses(m)) : recipe;
        int i = r == null ? -1 : Array.IndexOf(r.inMat, m);
        return i < 0 ? 0 : r.inCount[i] * MachineSystem.Pack;
    }
    public int OutCap(int m) { int i = Index(recipe?.outMat, m); return i < 0 ? 0 : recipe.outCount[i] * MachineSystem.Pack; }
}

/// Storages, sawmills and launchers: machines with contents on the CPU and ports in their walls.
/// - Storage: 6 x 4 build tiles (twice the drill each way), its wall a ring one tile thick around a hollow.
///   A stone one packs goods 10x denser than its inside would hold loose, a wooden one 5x, metal up to 70x (CapacityOf). Ports only in the side walls: outputs bottom
///   left and top right, inputs top left and bottom right; R at placement mirrors left and right (top stays
///   top). Every port has a filter, everything ticked at first. An output works only onto a belt that runs away
///   from the storage: without one nothing falls out, whatever its filter says.
///   It cannot be taken down while anything is inside.
/// - Sawmill: 4 x 1 tiles, a belt under a roof with saws in it, input on the left, output on the right (R mirrors
///   it). It sucks in what its recipe
///   needs, up to 10 crafts' worth, crafts one at a time and keeps up to 10 crafts' output for the belt.
///   Taken down, it drops everything it holds where it stood. Its material sets the crafting speed.
/// - Casting machine: 6 x 2 tiles, its input is a cup open at the top and towards the input side that
///   takes in liquid metal (FluidSim.RunSinks); its ingots come out hot (HotShare of their melting point).
/// - Nursery: 4 x 2 tiles, works like the sawmill, but grows saplings from branches. Planter: Planter.cs. Splitter, crossing and crusher: Splitter.cs, Crossing.cs, Crusher.cs. (Doser: only to read old worlds, dosers are a DoserSystem now.) Enricher: Enricher.cs. Mixer: Mixer.cs.
/// - Launcher: Launcher.cs.
/// A machine whose body lost too many of its cubes (Bodies.cs) goes as a whole: a burnt one leaves a heap of what is left
/// of it, a metal one melts; its contents fall out and burn if the machine burnt and they can.
/// The grab hook released over any of them puts its load inside.
/// All storages together are the player's stock: buildings are paid from them (TakeFromStorages) and what is
/// taken down goes back to a storage that already keeps that material, else onto the ground (Refund).
/// Ports work every conveyor step (FluidSim.ConveyorEvery frames): one PortK pass for all of them, results
/// read back asynchronously. What is on its way in or out in passes still in flight is booked (asking, flying), so the
/// counts never run ahead of the GPU. Ports that stand right against one another need neither belt nor pass: Docking.cs.
public partial class MachineSystem
{
    const int N = BuildCatalog.N, Cube = FluidSim.Cube;
    public const int StorageW = 6, StorageH = 4, BenchW = 6, BenchH = 2, SawW = 4, SawH = 1, NurseryH = 2;   // build tiles
    public const int Pack = 10;
    public const float TileUnits = N * Cube;
    /// What a stone storage holds; one of anything else so many times that.
    public const int StorageCapacity = (StorageW - 2) * (StorageH - 2) * N * N * Pack;
    public static int CapacityOf(int mat) => mat == Mat.Wood ? StorageCapacity / 2 : StorageCapacity * (mat == Mat.Copper ? 2 : mat == Mat.Metal ? 3 : mat == Mat.Steel ? 5 : mat == Mat.Aluminium ? 7 : 1);
    public static readonly int[] StorageMats = { Mat.Wood, Mat.Stone, Mat.Copper, Mat.Metal, Mat.Steel, Mat.Aluminium };

    /// What a storage keeps: loose cubes (what belts carry and the hook holds).
    public static readonly int[] StorageItems = { Mat.Sand, Mat.LooseDirt, Mat.Gravel, Mat.BasaltGravel, Mat.SlateRubble, Mat.LimestoneRubble, Mat.QuartziteRubble, Mat.ObsidianRubble, Mat.CleanSand, Mat.GlassMix, Mat.PressedClay, Mat.RawBrick, Mat.Brick, Mat.Logs, Mat.Planks, Mat.Litter, Mat.CoalLump, Mat.Charcoal, Mat.Coke, Mat.Graphite, Mat.CopperOre, Mat.IronOre, Mat.Bauxite, Mat.UraniumOre, Mat.CleanOre, Mat.Uranium, Mat.SpentFuel, Mat.GoldOre, Mat.SteelScrap, Mat.IronIngot, Mat.CopperIngot, Mat.SteelIngot, Mat.GoldIngot, Mat.AluminiumIngot, Mat.GlassIngot, Mat.Plastic, Mat.Ash, Mat.Sapling };
    public static readonly ulong ItemsMask = MaskOf(StorageItems);

    public static ulong MaskOf(int[] mats) { ulong m = 0; foreach (int i in mats) m |= 1ul << i; return m; }
    static bool Has(ulong mask, int m) => m < 64 && ((mask >> m) & 1ul) != 0;


    static readonly string[] KindNames = { "Склад", "Лесопилка", "Пушка доставки", "Литейная машина", "Питомник", "Старый лесник", "Разделитель", "Перекрёсток", "Дозатор", "Аккумулятор", "Скважина", "Нефтяная колонна", "Горелка", "Дробилка", "Массив зеркал", "Охладитель", "Охладитель", "Заслонка", "Ветряк", "Рубильник", "Электрод", "Привод", "Обогатитель", "Трансформатор", "Вход пневмотрубы", "Выход пневмотрубы", "Лесник", "Смеситель", "Излучатель", "Излучатель", "Фотоэлемент", "Фотоэлемент" };
    public static string NameOf(MachineKind k) => KindNames[(int)k];
    // Russian endings: the name as an object, and whether it is feminine
    public static string ObjectOf(MachineKind k) => k == MachineKind.Sawmill ? "лесопилку" : k == MachineKind.Caster ? "литейную машину" : k == MachineKind.Launcher ? "пушку доставки" : k == MachineKind.Well ? "скважину" : k == MachineKind.Column ? "нефтяную колонну" : k == MachineKind.Burner ? "горелку" : k == MachineKind.Crusher ? "дробилку" : k == MachineKind.Gate ? "заслонку" : NameOf(k).ToLowerInvariant();
    public static bool She(MachineKind k) => k == MachineKind.Sawmill || k == MachineKind.Caster || k == MachineKind.Launcher || k == MachineKind.Well || k == MachineKind.Column || k == MachineKind.Burner || k == MachineKind.Crusher || k == MachineKind.Gate;
    static string Full(MachineKind k) => NameOf(k) + (She(k) ? " полна" : " полон");

    /// Size in cubes.
    public static Vector2Int CubesOf(MachineKind k) =>
        IsEmitter(k) || IsPhoto(k) ? ShineSize(k) : TubeSystem.IsMouth(k) ? new Vector2Int(TubeSystem.Mouth, TubeSystem.Mouth) : k == MachineKind.Planter ? new Vector2Int(PlanterW, PlanterH) : k == MachineKind.Forester ? new Vector2Int(ForesterW, ForesterH) : k == MachineKind.Splitter ? new Vector2Int(SplitterSide, SplitterSide) : k == MachineKind.Crossing ? new Vector2Int(CrossW, CrossH)
        : k == MachineKind.Doser ? new Vector2Int(OldDoserW, OldDoserH) : k == MachineKind.Accumulator ? new Vector2Int(N, N) : k == MachineKind.Well ? new Vector2Int(WellW, WellH)
        : k == MachineKind.Column ? new Vector2Int(ColumnW, ColumnH) : k == MachineKind.Burner ? new Vector2Int(BurnerW, BurnerH)
        : k == MachineKind.Mixer ? new Vector2Int(MixerW, MixerH) : k == MachineKind.Crusher ? new Vector2Int(CrusherSide, CrusherSide) : k == MachineKind.Mirrors ? new Vector2Int(MirrorsW, MirrorsH)
        : k == MachineKind.Cooler ? new Vector2Int(CoolerL, CoolerT) : k == MachineKind.CoolerSide ? new Vector2Int(CoolerT, CoolerL) : k == MachineKind.Gate || k == MachineKind.Drive ? new Vector2Int(N, N)
        : k == MachineKind.Transformer ? new Vector2Int(TrafoW, TrafoH) : k == MachineKind.WindTurbine ? new Vector2Int(WindW, WindH) : k == MachineKind.Knife ? new Vector2Int(KnifeW, KnifeH) : k == MachineKind.Electrode ? new Vector2Int(RodW, RodH)
        : k == MachineKind.Launcher ? new Vector2Int(StorageW * N, LauncherH) : k == MachineKind.Sawmill ? new Vector2Int(SawW, SawH) * N
        : k == MachineKind.Nursery || k == MachineKind.Enricher ? new Vector2Int(SawW, NurseryH) * N : k == MachineKind.Caster ? new Vector2Int(BenchW, BenchH) * N : new Vector2Int(StorageW, StorageH) * N;

    // by MachineKind
    static readonly BuildCatalog.Kind[] CatalogKinds = { BuildCatalog.Kind.Storage, BuildCatalog.Kind.Sawmill, BuildCatalog.Kind.Launcher, BuildCatalog.Kind.Caster, BuildCatalog.Kind.Nursery, BuildCatalog.Kind.Planter, BuildCatalog.Kind.Splitter, BuildCatalog.Kind.Crossing, (BuildCatalog.Kind)(-1) /* the doser of old worlds, see DropDosers */, BuildCatalog.Kind.Accumulator, BuildCatalog.Kind.Well, BuildCatalog.Kind.Column, BuildCatalog.Kind.Burner, BuildCatalog.Kind.Crusher, BuildCatalog.Kind.Mirrors, BuildCatalog.Kind.Cooler, BuildCatalog.Kind.Cooler, BuildCatalog.Kind.Gate, BuildCatalog.Kind.WindTurbine, BuildCatalog.Kind.Knife, BuildCatalog.Kind.Electrode, BuildCatalog.Kind.Drive, BuildCatalog.Kind.Enricher, BuildCatalog.Kind.Transformer, BuildCatalog.Kind.TubeIn, BuildCatalog.Kind.TubeOut, BuildCatalog.Kind.Forester, BuildCatalog.Kind.Mixer, BuildCatalog.Kind.Emitter, BuildCatalog.Kind.Emitter, BuildCatalog.Kind.Photo, BuildCatalog.Kind.Photo };
    public static BuildCatalog.Kind CatalogKind(MachineKind k) => CatalogKinds[(int)k];
    public static bool IsMachine(BuildCatalog.Kind k) => Array.IndexOf(CatalogKinds, k) >= 0;
    public static MachineKind KindOf(BuildCatalog.Kind k) => (MachineKind)Array.IndexOf(CatalogKinds, k);

    public static BuildCatalog.Option PriceOf(MachineKind k, int mat) => BuildCatalog.OptionOf(CatalogKind(k), mat);

    /// Body cubes in local cube coordinates ((0, 0) bottom left). Storage: a ring of build tiles around the hollow
    /// inside; launcher: the same with two rails on top. Nursery, sawmill, splitter and crossing: a ring one cube thick. All symmetric, so mirroring moves only the ports and the looks. Casting machine: a bed with the
    /// cup at the input end (its lip is level with the floor of a trough in the neighbouring upper tile).
    public static bool Body(MachineKind k, bool mirrored, int x, int y)
    {
        if (k == MachineKind.Caster)
        {
            if (mirrored) x = BenchW * N - 1 - x;
            if (y < N) return x < 2 * N || x >= (BenchW - 1) * N || y >= N - 2;
            return (x == 0 && y == N) || x >= 6;       // closed over the chain: what spills over the cup runs off on top
        }
        if (k == MachineKind.Planter) return x == 0 || x == PlanterW - 1 || y == PlanterBase - 1;       // open below for the winch, a bowl on top
        if (k == MachineKind.Forester) return ForesterBody(x, y);
        if (k == MachineKind.Splitter) return x == 0 || y == 0 || x == SplitterSide - 1 || y == SplitterSide - 1;
        if (k == MachineKind.Doser) return x == 0 || y == 0 || x == OldDoserW - 1 || y == OldDoserH - 1;
        if (k == MachineKind.Accumulator || k == MachineKind.Burner || k == MachineKind.Gate || k == MachineKind.Drive || k == MachineKind.WindTurbine || k == MachineKind.Knife || k == MachineKind.Transformer || IsCooler(k) || IsEmitter(k) || IsPhoto(k)) return true;
        if (TubeSystem.IsMouth(k)) return true;
        if (k == MachineKind.Electrode) return RodBody(x, y);
        if (k == MachineKind.Mirrors) return y == 0;
        if (k == MachineKind.Column) return ColumnBody(x, y);
        if (k == MachineKind.Crusher) return CrusherBody(x, y);
        if (k == MachineKind.Mixer) return x == 0 || y == 0 || x == MixerW - 1 || y == MixerH - 1;
        if (k == MachineKind.Well) return WellBody(x, y);
        if (k == MachineKind.Crossing) return x == 0 || y == 0 || x == CrossW - 1 || y == CrossH - 1;
        if (k == MachineKind.Sawmill || k == MachineKind.Nursery || k == MachineKind.Enricher) return x == 0 || y == 0 || x == SawW * N - 1 || y == CubesOf(k).y - 1;
        if (k == MachineKind.Launcher && y >= StorageH * N) return OnRail(x);
        int tx = x / N, ty = y / N;
        return tx == 0 || ty == 0 || tx == StorageW - 1 || ty == StorageH - 1;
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
    static readonly (int x, int y, int dir, bool output)[] SawPorts = { (0, 1, 1, false), (SawW * N - 1, 1, 3, true) };
    public const int Moulds = 6;
    static readonly (int x, int y, int dir, bool output)[] CasterPorts = { (BenchW * N - 1, 1, 3, true) };
    static readonly (int x, int y, int dir, bool output)[] PlanterPorts = { (0, 1, 1, false), (PlanterW - 1, PlanterBase, 3, true), (0, 3, 1, false) };      // both inlets take the same: saplings, ash
    static readonly (int x, int y, int dir, bool output)[] SplitterPorts = { (0, 1, 1, false), (SplitterSide - 1, 1, 3, true), (SplitterSide - 1, SplitterSide - 1, 3, true) };

    static readonly (int x, int y, int dir, bool output)[] NoPorts = { };

    static (int x, int y, int dir, bool output)[] PortsOf(MachineKind k, int turn) =>
        k == MachineKind.TubeIn ? TubeInPorts : k == MachineKind.TubeOut ? TubeOutPorts : k == MachineKind.Crossing ? CrossPorts[turn & 3] : (k == MachineKind.Sawmill || k == MachineKind.Nursery) ? SawPorts : k == MachineKind.Caster ? CasterPorts : k == MachineKind.Enricher ? EnricherPorts : k == MachineKind.Mixer ? MixerPorts
        : k == MachineKind.Forester ? ForesterPorts : k == MachineKind.Planter ? PlanterPorts : k == MachineKind.Splitter ? SplitterPorts : k == MachineKind.Crusher ? CrusherPorts : k == MachineKind.Column ? ColumnPorts : k == MachineKind.Accumulator || k == MachineKind.Well || k == MachineKind.Burner || k == MachineKind.Mirrors || k == MachineKind.Gate || k == MachineKind.Drive || k == MachineKind.WindTurbine || k == MachineKind.Knife || k == MachineKind.Electrode || k == MachineKind.Transformer || IsCooler(k) || IsEmitter(k) || IsPhoto(k) ? NoPorts : StoragePorts;

    /// Height of the belt that serves a port, local cubes.
    static int Foot(MachineKind k, int y) => k == MachineKind.Splitter && y > 1 ? y : y - 1;

    /// The inside of a casting machine's cup, world cubes.
    public static RectInt Cup(Vector2Int origin, bool mirrored) =>
        new RectInt(origin.x + (mirrored ? BenchW * N - 6 : 1), origin.y + N, 5, N);

    /// Ingots leave the casting machine at this share of their melting point (C): copper ~810.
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
            string level = k == MachineKind.Storage || k == MachineKind.Launcher || k == MachineKind.Crossing || k == MachineKind.Forester || k == MachineKind.Mixer || (k == MachineKind.Enricher && p.output) ? (p.y < N ? " снизу" : " сверху") : "";
            list.Add(new Port { cube = new Vector2Int(origin.x + x, origin.y + p.y), dir = dir, output = output, name = $"{(output ? "Выход" : "Вход")} {side}{level}" });
        }
        return list;
    }

    public readonly List<Machine> List = new List<Machine>();
    public Machine Selected;
    public Rect Panel;
    public readonly Market Market = new Market();
    public DrillSystem Drills;
    public int Destroyed;      // autotest: machines that fell apart
    readonly FluidSim sim;
    int frame, gen;

    public MachineSystem(FluidSim sim) { this.sim = sim; }

    /// Puts a machine up; loose cubes lying where it goes are moved on top of it.
    public Machine Add(MachineKind kind, Vector2Int origin, int turn, int mat)
    {
        var m = Make(kind, origin, turn, mat);
        var s = m.Size;
        sim.ClearLoose(origin.x, origin.y, s.x, s.y, ulong.MaxValue, counts => Spill(m.Above, counts), () => BuildBody(m));
        return m;
    }

    /// The machine without its cubes: a saved world has them already.
    Machine Make(MachineKind kind, Vector2Int origin, int turn, int mat)
    {
        var m = Blank(kind, origin, turn, mat);
        m.body.Rest(3f);        // its cubes are put up within a few frames
        List.Add(m);
        return m;
    }

    static Machine Blank(MachineKind kind, Vector2Int origin, int turn, int mat)
    {
        var m = new Machine { kind = kind, origin = origin, turn = turn, mat = mat };
        m.ports.AddRange(LayoutPorts(kind, origin, turn));
        foreach (var p in m.ports) p.mask = kind == MachineKind.Storage || (kind == MachineKind.Splitter && p.output) ? ItemsMask : 0ul;
        if (kind == MachineKind.Planter) { m.planter = new Planter { claw = ClawHome(m) }; m.planter.target = m.planter.claw; }
        if (kind == MachineKind.Forester) { m.forester = new Forester { claw = ForesterHome(m) }; m.forester.target = m.forester.claw; }
        if (kind == MachineKind.Caster) m.melts = new float[Mat.Count];
        if (kind == MachineKind.Splitter) m.splitter = new Splitter();
        if (kind == MachineKind.Crossing) m.splitter = new Splitter { room = CrossRoom };
        if (kind == MachineKind.Crusher) m.crusher = NewCrusher(origin);
        if (kind == MachineKind.Well) m.well = new Well();
        if (kind == MachineKind.Column) m.column = new Column();
        if (kind == MachineKind.Burner) m.burner = new Burner();
        if (kind == MachineKind.Mirrors) m.mirrors = new Mirrors();
        if (IsCooler(kind)) m.cooler = new Cooler();
        if (kind == MachineKind.Gate) m.gate = new Gate();
        if (kind == MachineKind.WindTurbine) m.wind = new WindTurbine { angle = origin.x * 0.7f };
        if (kind == MachineKind.Knife) m.knife = new Knife();
        if (IsEmitter(kind)) m.emitter = new Emitter();
        if (IsPhoto(kind)) m.photo = new Photo();
        if (kind == MachineKind.Transformer) m.trafo = new Transformer(m);
        if (kind == MachineKind.Electrode) m.electrode = new Electrode();
        if (kind == MachineKind.Drive) m.drive = new Drive();
        LayoutFluids(m);
        m.recipe = Recipes.Of(kind)?[0];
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

    /// The bottom of a splitter, nursery or sawmill is a running belt, all else plain cubes.
    void BuildBody(Machine m) => ForBody(m, (cx, cy, mask) => BuildTile(m, cx, cy, mask));

    void BuildTile(Machine m, int cx, int cy, ulong mask)
    {
        ulong belt = (m.kind == MachineKind.Splitter || m.kind == MachineKind.Sawmill || m.kind == MachineKind.Nursery) && cy == m.origin.y ? mask & ((1ul << N) - 1) : 0ul;
        float paid = BuildCatalog.PaidPerCube(sim.MatTable, m.Price, BodyCubes(m) - (m.kind == MachineKind.Column ? 2 * N : m.forester != null ? ForesterEarthCubes : 0));     // the brick is not of steel, the earth not of wood
        if (belt != 0) sim.BuildShape(cx, cy, N, belt, m.mat, BuildCatalog.FlagBuilt | BuildCatalog.FlagConveyor | (m.mirrored ? BuildCatalog.FlagLeft : 0), paid);
        // Non-valve cells can use the low nibble of the valve id for the visual panel origin.
        // a column has a ring of brick over its boiler, else the whole tower would have to be heated through
        bool brick = m.kind == MachineKind.Column && cy - m.origin.y == BrickY;
        bool holder = m.kind == MachineKind.Electrode && cy - m.origin.y >= RodLong;
        ulong plates = 0;
        if (m.emitter != null || m.photo != null) plates = ulong.MaxValue;     // all of it leads heat: from the fire to the face, from the glass to the back
        if (m.cooler != null)
            for (int b = 0; b < N * N; b++) if (OnPlate(m.kind, cx - m.origin.x + b % N, cy - m.origin.y + b / N)) plates |= 1ul << b;
        if (plates != 0) sim.BuildShape(cx, cy, N, mask & plates, m.mat, BuildCatalog.HousingFlags(m.origin) | (int)FluidSim.FlagRich /* CELL_PLATE */, paid);
        ulong earth = 0;
        if (m.forester != null)
            for (int b = 0; b < N * N; b++) if (ForesterEarth(cx - m.origin.x + b % N, cy - m.origin.y + b / N)) earth |= 1ul << b;
        if ((mask & earth) != 0) sim.BuildShape(cx, cy, N, mask & earth, Mat.Dirt, BuildCatalog.HousingFlags(m.origin), 0f);
        sim.BuildShape(cx, cy, N, mask & ~belt & ~plates & ~earth, brick ? Mat.Stone : holder ? Mat.Metal : m.mat, BuildCatalog.HousingFlags(m.origin), paid);
    }

    /// Puts the cubes back that its body has lost. What set or lies in their place falls out on top, metal as its ore or scrap.
    public void Mend(Machine m)
    {
        ForBody(m, (cx, cy, mask) => sim.ClearPlace(cx, cy, N, mask, counts => Spill(m.Above, counts), () => { if (List.Contains(m)) BuildTile(m, cx, cy, mask); }));
        m.body.Rest(2f);
    }

    /// The same machine from another material: contents, recipe, a craft under way and port settings stay.
    public void Rebuild(Machine m, int mat)
    {
        ForBody(m, (cx, cy, mask) => sim.RemoveBuilt(cx, cy, N, mask));
        if (m.gate != null) DropBolt(m);       // comes out again of the new material
        m.mat = mat;
        BuildBody(m);
        m.body.Rest(3f);
    }

    // ------------------------------------------------------------ the stock in all storages
    public int InStorages(int mat)
    {
        int n = 0;
        foreach (var m in List) if (m.kind == MachineKind.Storage) n += m.stock[mat];
        return n;
    }

    /// Those of them that can be taken right now.
    public int ReadyInStorages(int mat)
    {
        int n = 0;
        foreach (var m in List) if (m.kind == MachineKind.Storage) n += m.Ready(mat);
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
            int take = Mathf.Min(left, m.Ready(mat));
            m.stock[mat] -= take;
            left -= take;
        }
        return n - left;
    }

    /// Gives material back: into storages that already keep it, then into any others, the nearest first, as far as they
    /// have room. What finds none falls out at pos.
    public void Refund(Vector2 pos, BuildCatalog.Option o) { Refund(pos, o.item, o.count); Refund(pos, o.also, o.alsoCount); }

    /// What is left of a liquid something was built with: it has set in it, so rubble. Anything else stays what it is.
    public int SetOf(int mat) => MaterialDB.IsLiquid(mat) && sim.MatTable[mat].dryTo != 0 ? MaterialDB.ItemOf[sim.MatTable[mat].dryTo] : mat;

    /// Its price has a liquid in it.
    public static bool TakesLiquid(MachineKind k) => (wetPrices ??= Array.ConvertAll((MachineKind[])Enum.GetValues(typeof(MachineKind)), HasLiquid))[(int)k];
    static bool[] wetPrices;
    static bool HasLiquid(MachineKind k)
    {
        foreach (var c in BuildCatalog.Categories)
            foreach (var it in c.items) if (it.kind == CatalogKind(k) && Array.Exists(it.options, o => o.alsoCount > 0 && MaterialDB.IsLiquid(o.also))) return true;
        return false;
    }

    public void Refund(Vector2 pos, int mat, int n)
    {
        if (n <= 0 || mat <= 0) return;
        mat = SetOf(mat);
        var stores = List.FindAll(m => m.kind == MachineKind.Storage && m.Total < m.Capacity);
        float Far(Machine m) => (m.Center - pos).sqrMagnitude + (m.stock[mat] > 0 ? 0f : 1e12f);
        stores.Sort((a, b) => Far(a).CompareTo(Far(b)));
        foreach (var m in stores)
        {
            int put = Mathf.Min(m.Capacity - m.Total, n);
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
    public void RefundCubes(Vector2 pos, int[] counts, int setOffItem = 0, int setOff = 0)
    {
        spare[setOffItem] -= setOff;
        for (int mat = 1; mat < Mat.Count; mat++)
        {
            if (counts[Mat.Count + mat] > 0) spare[BuildCatalog.PaidWith(mat, BuildCatalog.FlagConveyor)] += counts[Mat.Count + mat];
            int n = counts[mat];
            if (n <= 0) continue;
            if (MaterialDB.IsPowder(mat)) Refund(pos, MaterialDB.ItemOf[mat], n);
            else spare[MaterialDB.ItemOf[mat]] += n;
        }
        for (int item = 1; item < Mat.Count; item++)
        {
            int pieces = spare[item] / BuildCatalog.CubesPerItem;
            if (pieces <= 0) continue;
            spare[item] -= pieces * BuildCatalog.CubesPerItem;
            Refund(pos, item, pieces);
        }
    }

    /// Loose cubes moved out of the way of a building fall down at pos.
    public void Spill(Vector2 pos, int[] counts)
    {
        for (int mat = 1; mat < Mat.Count; mat++) if (counts[mat] > 0) DropAt(pos, MaterialDB.IsPowder(mat) ? mat : MaterialDB.LooseOf[mat], counts[mat]);
    }

    public Machine At(Vector2 world)
    {
        var q = BuildUI.CubeAt(world);
        return List.Find(m => m.Holds(q));
    }

    public bool Overlaps(RectInt cubes) => List.Exists(m => Array.Exists(Parts(m.kind, m.origin), p => p.Overlaps(cubes)) || (m.gate != null && BoltOf(m).Overlaps(cubes)) || (m.drive != null && ShaftOf(m).Overlaps(cubes)));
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

    /// What the player has set on a machine besides its recipe and filters, for a copy of it; places count from its corner.
    /// What it holds and how far it has got is not among it: a copied accumulator is empty.
    public static float[] SettingsOf(Machine m)
    {
        if (m.burner != null) return new[] { m.burner.on ? 1f : 0f, m.burner.limit };
        if (m.mirrors != null) return m.mirrors.aimed ? new[] { m.mirrors.aim.x - m.origin.x, m.mirrors.aim.y - m.origin.y } : null;
        if (m.gate != null) return new float[] { m.gate.want };
        if (m.drive != null) return new float[] { m.drive.want };
        if (m.knife != null)
        {
            var l = new List<float>();
            foreach (var at in m.knife.at) { l.Add(at != null ? 1f : 0f); var q = (at ?? m.origin) - m.origin; l.Add(q.x); l.Add(q.y); }
            return l.ToArray();
        }
        return null;
    }

    public static void SetAs(Machine m, float[] set)
    {
        if (set == null) return;
        if (m.burner != null && set.Length == 2) { m.burner.on = set[0] > 0f; m.burner.limit = (int)set[1]; }
        else if (m.mirrors != null && set.Length == 2) { m.mirrors.aimed = true; m.mirrors.aim = m.origin + new Vector2(set[0], set[1]); }
        else if (m.gate != null && set.Length == 1) m.gate.want = (int)set[0];
        else if (m.drive != null && set.Length == 1) m.drive.want = (int)set[0];
        else if (m.knife != null && set.Length == 6)
            for (int k = 0; k < 2; k++) m.knife.at[k] = set[3 * k] > 0f ? m.origin + new Vector2Int((int)set[3 * k + 1], (int)set[3 * k + 2]) : (Vector2Int?)null;
    }

    /// Dosers used to be machines that put batches together. Worlds with one of those open without it: its cubes go, what it
    /// cost and held comes back.
    const int OldDoserW = 10, OldDoserH = 6, OldDoserPrice = 6;
    readonly List<Machine> oldDosers = new List<Machine>();

    void DropDosers()
    {
        if (oldDosers.Count == 0) return;
        foreach (var m in oldDosers)
        {
            ForBody(m, (cx, cy, mask) => sim.RemoveBuilt(cx, cy, N, mask));
            Refund(m.Above, MaterialDB.ItemOf[m.mat], OldDoserPrice);
            for (int mat = 1; mat < Mat.Count; mat++) Refund(m.Above, mat, m.stock[mat] + m.output[mat]);
        }
        Alerts.Tell(Alerts.Kind.Wreck, Alerts.Level.White, $"Старые дозаторы ({oldDosers.Count}) сняты, цена вернулась. Новый дозатор надевается прямо на ленту", Alerts.Spot(oldDosers[0].Center, 12f));
        oldDosers.Clear();
    }

    /// Takes the machine down: its price, less what its body has lost, is given back (unless `free`), everything it holds falls out where it stood.
    public void Remove(Machine m, bool free = false)
    {
        List.Remove(m);
        if (Selected == m) Selected = null;
        ForBody(m, (cx, cy, mask) => sim.RemoveBuilt(cx, cy, N, mask));
        if (m.gate != null) DropBolt(m);
        if (m.drive != null) DropShaft(m);
        ReturnCraft(m);
        if (!free) Refund(m.Center, m.body.Kept(m.Price));
        if (!free && m.well != null) Refund(m.Center, Mat.IronIngot, m.well.paid);
        if (m.forester != null) FindRows();
        Empty(m, false);                   // queued after the deconstruct: the body's cubes are free by then
    }

    /// Everything a machine that is gone held falls out; in a fire what can burn comes out alight.
    void Empty(Machine m, bool fire)
    {
        EmptyClaw(m);
        EmptyForester(m);
        EmptySplitter(m);
        foreach (var f in m.fluids) { Pour(m.Center, f.tank); f.tank.Clear(); }
        if (m.kind == MachineKind.Launcher) DropCargo(m);
        for (int mat = 1; mat < Mat.Count; mat++)
        {
            int n = m.stock[mat] + m.output[mat] - m.flying[mat];      // what is flying falls out if it comes back
            m.stock[mat] = m.output[mat] = 0;
            if (n <= 0) continue;
            int loose = mat;
            if (!MaterialDB.IsPowder(mat)) loose = Recipes.CastOf(mat).outMat[0];   // melt in the cup sets into ingots
            DropAt(m.Center, loose, n, 0f, 8, DebrisTemp(loose, fire));
        }
    }

    public Action<Vector2, Fluid> Pour = (at, what) => { };          // PipeSystem.Pour

    float DebrisTemp(int mat, bool fire)
    {
        var p = sim.MatTable[mat];
        return !fire ? 20f : MaterialDB.IsFuel(p) ? p.igniteT + 150f : 100f;
    }

    // ------------------------------------------------------------ integrity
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
            if (GameClock.Now < mc.body.nextCheck) continue;
            var m = mc;
            if (!m.body.Look(sim, m.Rect, BodyCubes(m), m.mat, () => List.Contains(m), melted => Destroy(m, melted))) return;
        }
    }

    void Destroy(Machine m, bool melted)
    {
        bool fire = m.body.burning > 0 && !melted;
        float share = 1f - m.body.Loss;
        Destroyed++;
        List.Remove(m);
        if (Selected == m) Selected = null;
        ForBody(m, (cx, cy, mask) => { if (melted) sim.MeltDown(cx, cy, N, mask, m.body.mean); else sim.RemoveBuilt(cx, cy, N, mask); });
        if (m.gate != null) DropBolt(m);
        if (m.drive != null) DropShaft(m);
        ReturnCraft(m);
        if (!melted) DropAt(m.Center, m.Price.item, Mathf.FloorToInt(m.Price.count * share), 0f, 8, DebrisTemp(m.Price.item, fire));
        if (m.Price.alsoCount > 0) DropAt(m.Center, SetOf(m.Price.also), Mathf.FloorToInt(m.Price.alsoCount * share), 0f, 8, DebrisTemp(SetOf(m.Price.also), fire));
        Empty(m, fire);
        for (int k = 0; k < 12; k++) Gfx.Debris(m.Center + new Vector2((k % 4 - 1.5f) * 8f, (k / 4 - 1) * 6f), sim.MatTable[m.mat].color, 3);
        string how = melted ? (She(m.kind) ? "расплавилась" : "расплавился") : (fire ? "сгорел" : "разрушен") + (She(m.kind) ? "а" : "");
        Alerts.Tell(fire || melted ? Alerts.Kind.Fire : Alerts.Kind.Wreck, Alerts.Level.Red, $"{NameOf(m.kind)} {how}", m.WorldRect);
    }

    public void Clear()
    {
        List.Clear();
        Selected = Aiming = Dragged = null;
        drops.Clear();
        shots.Clear();
        floaters.Clear();
        Array.Clear(sold, 0, sold.Length);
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
            if (d == null) { why = $"Пушка доставки отправляет только: {Market.Names()}"; return 0; }
            int put = Mathf.Min(count, d.Room);
            Load(m, mat, put);
            if (put < count) why = $"Лимит {d.perMinute} в минуту выбран, следующий выстрел через {Market.Timer}" + (put > 0 ? " — часть осталась в захвате" : "");
            return put;
        }
        if (m.kind == MachineKind.Storage)
        {
            room = !Has(ItemsMask, mat) ? 0 : m.Capacity - m.Total;
            if (room <= 0) { why = !Has(ItemsMask, mat) ? "Склад хранит только сыпучие кубы" : "Склад полон"; return 0; }
        }
        else
        {
            if (m.kind == MachineKind.Caster) { why = "Литейная машина принимает только расплав: из жёлоба или сверху в чашу"; return 0; }
            if (m.splitter != null) { why = $"{NameOf(m.kind)} берёт груз только с ленты"; return 0; }
            if (m.kind == MachineKind.Accumulator) { why = "Аккумулятор хранит только заряд"; return 0; }
            if (m.trafo != null) { why = "В трансформатор ничего не кладут"; return 0; }
            if (m.column != null) { why = "Нефть и мазут в колонну приходят по трубе"; return 0; }
            if (m.burner != null) { why = "Топливо в горелку приходит по трубе"; return 0; }
            if (m.mirrors != null || m.cooler != null || m.gate != null || m.drive != null || m.wind != null || m.knife != null || m.emitter != null || m.photo != null) { why = $"{NameOf(m.kind)}: класть внутрь нечего"; return 0; }
            if (m.electrode != null) { why = "Электрод берёт куски со складов сам"; return 0; }
            if (TubeSystem.IsMouth(m.kind))
            {
                room = TubeSystem.MouthRoom - m.Total;
                if (m.kind == MachineKind.TubeOut) { why = "Это выход пневмотрубы: груз кладут во вход"; return 0; }
                if (!Has(LooseMask, mat)) { why = "Пневмотруба возит только сыпучее"; return 0; }
                if (room <= 0) { why = "Вход пневмотрубы полон"; return 0; }
                int put = Mathf.Min(room, count);
                m.stock[mat] += put;
                return put;
            }
            if (m.well != null) { why = "Скважина берёт железные слитки со складов сама"; return 0; }
            if (m.kind == MachineKind.Planter)
            {
                if (mat == Mat.Ash && m.Price.feed <= 1f) { why = "Деревянному леснику зола ни к чему: её берут медный и железный"; return 0; }
                if (mat != Mat.Sapling && mat != Mat.Ash) { why = "Лесник принимает только саженцы" + (m.Price.feed > 1f ? " и золу" : ": их выращивает питомник"); return 0; }
            }
            else if (m.forester != null)
            {
                if (mat != Mat.Sapling) { why = "Лесник принимает только саженцы: их выращивает питомник"; return 0; }
                room = 0;
                for (var k = m.forester.first ?? m; k != null; k = k.forester.right) room += ForesterRoom - k.stock[mat] - k.forester.saplings.Count - k.asking;
                if (room <= 0) { why = $"Саженцев уже хватает: {ForesterRoom} на каждого лесника"; return 0; }
                int fits = Mathf.Min(count, room);
                m.stock[mat] += fits;
                if (fits < count) why = "Больше саженцев не лезет — остальное в захвате";
                return fits;
            }
            else if (m.crusher != null)
            {
                room = MaterialDB.IsPowder(mat) ? CrusherIn - StockTotal(m) - m.asking : 0;
                if (room <= 0) { why = "Дробилка занята: высыпайте в бункер сверху"; return 0; }
                int fits = Mathf.Min(count, room);
                m.stock[mat] += fits;
                if (fits < count) why = "Больше не лезет: остальное высыпайте в бункер сверху";
                return fits;
            }
            else if (m.recipe == null) { why = "Сначала выберите рецепт: клик по машине"; return 0; }
            else if (m.InCap(mat) == 0) { why = $"{NameOf(m.kind)} делает «{m.recipe.name}» и принимает только: {InputNames(m)}"; return 0; }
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
        if (m.kind == MachineKind.Mixer) return PourIntoMixer(m, mat, parts, out why);
        if (m.kind != MachineKind.Caster) { why = $"{NameOf(m.kind)}: жидкость сюда не нальёшь"; return 0; }
        if (Recipes.CastOf(mat) == null) { why = $"Литейная машина льёт слитки только из этого: {CastNames}"; return 0; }
        int room = CupRoom(m), take = Mathf.Clamp(room, 0, parts);
        AddMelt(m, mat, take);
        if (take < parts) why = "Чаша полна — часть осталась в захвате";
        return take;
    }

    static void AddMelt(Machine m, int mat, int parts)
    {
        m.melts[mat] += parts / FluidSim.PartPerCube;
        int whole = Mathf.FloorToInt(m.melts[mat] + 1e-3f);
        m.stock[mat] += whole;
        m.melts[mat] = Mathf.Max(0f, m.melts[mat] - whole);
    }

    static readonly ulong CastMask = MaskOf(Array.ConvertAll(Recipes.Caster, r => r.inMat[0])), IngotMask = MaskOf(Array.ConvertAll(Recipes.Caster, r => r.outMat[0]));
    static string CastNames => string.Join(", ", Array.ConvertAll(Recipes.Caster, r => r.name.ToLowerInvariant()));

    /// Cubes of a melt in the cup.
    public static float InCup(Machine m, int mat) => m.stock[mat] + m.melts[mat];

    /// Particles the cup still has room for: all melts share it.
    static int CupRoom(Machine m)
    {
        float room = Pack;
        foreach (var r in Recipes.Caster) room -= InCup(m, r.inMat[0]);
        return Mathf.Max(0, Mathf.FloorToInt(room * FluidSim.PartPerCube));
    }

    /// Between two castings: it goes on with the same melt while there is a whole cube of it, then takes the one there is most
    /// of. Rests of less than a cube are thrown away then, or they would fill the cup in time.
    static void ChooseMelt(Machine m)
    {
        if (m.stock[m.recipe.inMat[0]] > 0) return;
        Recipe most = null;
        foreach (var r in Recipes.Caster) if (m.stock[r.inMat[0]] > (most == null ? 0 : m.stock[most.inMat[0]])) most = r;
        if (most == null) return;
        m.recipe = most;
        foreach (var r in Recipes.Caster) if (m.stock[r.inMat[0]] == 0) m.melts[r.inMat[0]] = 0f;
    }

    /// The same for an enricher: ore, washed or not.
    static void ChooseOre(Machine m)
    {
        if (Fed(m, m.recipe)) return;
        m.recipe = Array.Find(Recipes.Enricher, r => Fed(m, r)) ?? m.recipe;
    }

    static bool Fed(Machine m, Recipe r)
    {
        for (int i = 0; i < r.inMat.Length; i++) if (m.stock[r.inMat[i]] < r.inCount[i]) return false;
        return true;
    }

    static string InputNames(Machine m)
    {
        var names = new List<string>();
        for (int mat = 1; mat < Mat.Count; mat++) if (m.InCap(mat) > 0) names.Add(MaterialDB.Names[mat]);
        return string.Join(", ", names);
    }

    /// New recipe: a craft under way gives its inputs back, inputs the new recipe does not use fall out on top.
    public void SetRecipe(Machine m, Recipe r)
    {
        if (m.recipe == r || m.kind == MachineKind.Caster || m.kind == MachineKind.Enricher) return;       // those choose by themselves
        ReturnCraft(m);
        m.recipe = r;
        for (int mat = 1; mat < Mat.Count; mat++)
            if (m.stock[mat] > 0 && (r == null || !r.Uses(mat))) { DropAt(m.Above, mat, m.stock[mat]); m.stock[mat] = 0; }
    }

    static void ReturnCraft(Machine m)
    {
        if (m.crafting && m.recipe != null)
        {
            for (int i = 0; i < m.recipe.inMat.Length; i++) m.stock[m.recipe.inMat[i]] += m.recipe.inCount[i];
            GiveWater(m, m.recipe);
        }
        m.crafting = false;
        m.progress = 0f;
        if (m.crusher != null && m.crusher.now != 0) { m.stock[m.crusher.now]++; m.crusher.now = 0; }
    }

    // ------------------------------------------------------------ simulation
    public void Update(float dt)
    {
        if (Market.Tick(dt)) Fire();
        StepShots(dt);
        FindRows();
        foreach (var m in List) if (m.lid && m.site == null) { m.lid = false; Mend(m); }
        foreach (var m in List)
        {
            if (m.forester != null && m.forester.first == m) StepRow(m, dt);
            if (m.site != null || (m.Off && m.burner == null)) continue;
            if (m.electrode != null || m.drive != null) Lacks(m, Alerts.Kind.Arc);
            if (m.Crafts) Craft(m, dt * m.Pace);
            else if (m.kind == MachineKind.Planter) StepPlanter(m, dt);
            else if (m.forester != null) StepForester(m, dt);
            else if (m.splitter != null) StepSplitter(m, dt);
            else if (m.crusher != null) StepCrusher(m, dt);
            else if (m.well != null) { UpdateWell(m, dt); Lacks(m, Alerts.Kind.Well); }
            else if (m.column != null) { UpdateColumn(m, dt); Lacks(m, Alerts.Kind.Column); }
            else if (m.burner != null) { UpdateBurner(m, dt); Lacks(m, Alerts.Kind.Burner); }
        }
        RunFlames(dt);
        RunMirrors(dt);
        RunCoolers(dt);
        RunGates();
        RunDrives();
        UpdateWind(dt);
        RunShine(dt);
        RunArcs(dt);
        if (drops.Count > 0)
        {
            var list = drops.ToArray();
            drops.Clear();
            foreach (var d in list) DropAt(d.pos, d.mat, d.n, d.radius, d.tries, d.temp);
        }
        DropDosers();
        CheckBodies();
        foreach (var m in List) if (m.kind == MachineKind.Storage) Brim(m);
        bool mouths = WindMouths(dt);
        if (++frame % FluidSim.ConveyorEvery == 0) { Tick(true); TakeMelt(); Intakes.Run(); }
        else if (mouths) Tick(false);
    }

    const float RoomAgain = 0.9f;   // share of its capacity a full storage has to fall under to be news again

    /// Tells the log the moment a storage fills up; one that was full when it was loaded or built is no news.
    static void Brim(Machine m)
    {
        int total = m.Total, cap = m.Capacity;
        if (total < cap) { if (m.brim == 0 || total < cap * RoomAgain) m.brim = 1; return; }
        if (m.brim == 1)
        {
            int most = Array.IndexOf(m.stock, Mathf.Max(m.stock));
            Alerts.Tell(Alerts.Kind.Storage, Alerts.Level.Yellow, $"Склад заполнился: {cap} из {cap}, больше всего — {MaterialDB.Names[most].ToLowerInvariant()}", m.WorldRect, "storage");
        }
        m.brim = 2;
    }

    const float LackFor = 30f;      // s it stands before the log says so

    /// What it said this tick that it stands for want of; nothing: it works.
    static void Lacks(Machine m, Alerts.Kind kind, float after = LackFor)
    {
        if (m.lacks == null) m.lacksSince = GameClock.Now;
        else if (GameClock.Now - m.lacksSince > after) Alerts.Trouble(kind, Alerts.Level.Yellow, m.lacks, m.WorldRect);
        m.lacks = null;
    }

    // ------------------------------------------------------------ casting machines: melt from the cup
    public Intakes Intakes;

    void TakeMelt()
    {
        if (!Intakes.Ready) return;
        foreach (var mc in List)
        {
            var m = mc;
            if (m.kind != MachineKind.Caster || m.site != null) continue;
            int room = CupRoom(m);
            if (room > 0) Intakes.Ask(Cup(m.origin, m.mirrored), CastMask, room, 1e9f, (got, n, temp) => { if (List.Contains(m)) AddMelt(m, got, n); });
        }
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
            MakeLiquid(m, r);
            m.crafting = false;
            m.progress = 0f;
            m.crafted++;
        }
        if (m.kind == MachineKind.Caster) { ChooseMelt(m); r = m.recipe; }
        else if (m.kind == MachineKind.Enricher) { ChooseOre(m); r = m.recipe; }
        if (!Fed(m, r) || !HasWater(m, r) || !HasTank(m, r)) return;
        for (int i = 0; i < r.outMat.Length; i++) if (m.output[r.outMat[i]] + r.outCount[i] > m.OutCap(r.outMat[i])) return;
        for (int i = 0; i < r.inMat.Length; i++) m.stock[r.inMat[i]] -= r.inCount[i];
        TakeWater(m, r);
        m.crafting = true;
        if (m.kind == MachineKind.Caster) m.moulds[m.crafted % Moulds] = r.outMat[0];
    }

    /// Input of a crafting machine: what the recipe needs and has room for.
    static ulong BenchIntake(Machine m)
    {
        var r = m.recipe;
        if (r == null) return 0;
        ulong mask = 0;
        foreach (var o in Recipes.Of(m.kind))
            if (o == r || m.kind == MachineKind.Enricher)
                foreach (int mat in o.inMat) if (m.stock[mat] + m.asking < m.InCap(mat)) mask |= 1ul << mat;
        return mask;
    }

    readonly FluidSim.PortGpu[] entries = new FluidSim.PortGpu[FluidSim.MaxPorts];
    /// What one entry of a pass was about.
    struct Asked { public Machine m; public Port p; public ulong mask; public int mat; public Splitter.Piece piece; }
    readonly List<Asked> asked = new List<Asked>();
    readonly List<Machine> tickBusy = new List<Machine>();

    /// `all`: every machine; else only the mouths of tubes that are due, those of fast metal come in between.
    void Tick(bool all)
    {
        int n = 0;
        asked.Clear(); tickBusy.Clear();
        if (all) FindDocks();
        foreach (var m in List)
        {
            if (m.site != null || (TubeSystem.IsMouth(m.kind) ? !m.now : !all)) continue;
            m.now = false;
            int before = n;
            foreach (var p in m.ports)
            {
                if (Inner(m, p)) continue;
                if (p.output && p.dock != null)
                {
                    if (!all && !List.Contains(p.dock)) continue;       // taken down since the docks were found
                    if (m.kind != MachineKind.Planter && !m.Off) HandOver(m, p);       // out of a bowl: the neighbour reaches in
                    continue;
                }
                if (m.Off && (p.output || m.kind == MachineKind.Launcher || m.splitter != null)) continue;      // stopped by a signal
                if (n >= FluidSim.MaxPorts || m.pending >= MaxFlight || (!p.output && p.dock != null)) continue;
                if (p.cube.x < 1 || p.cube.y < 1 || p.cube.x >= FluidSim.CubesW - 1 || p.cube.y >= FluidSim.CubesH - 2) continue;
                var e = new Asked { m = m, p = p };
                uint mode = (uint)p.dir;
                ulong arg;
                if (!p.output)
                {
                    arg = e.mask = Intake(m, p);
                    if (p.bowl != 0 && p.gate != null) arg &= p.gate.mask;
                    if (arg == 0) { if (m.kind == MachineKind.Launcher) Market.Release(e.mask); continue; }
                    if (m.kind == MachineKind.Crossing && p.bowl == 0 && UnderPour(m, p)) mode |= 8u;
                    mode |= p.bowl;
                    m.asking++;
                }
                else if (m.kind == MachineKind.Planter) { mode |= 4u | 8u | 16u; arg = PlanterW - 2; }
                else
                {
                    mode |= 4u | (m.kind == MachineKind.TubeOut ? Pours(m, p) ? 64u : 8u | 32u : m.splitter != null ? 64u /* onto a belt or just out */ : m.kind == MachineKind.Storage || m.crusher != null || Sorts(m) || m.forester != null ? 8u | 32u : 0u);
                    if (m.Crafts && !Sorts(m) && OutputTotal(m) == 0) continue;
                    // the idle side of a tube's outlet only looks for a belt: a piece tried there would be missing on the other
                    if (m.kind != MachineKind.TubeOut || p.belt || Pours(m, p) || !m.ports.Exists(q => q.belt || q.dock != null)) e.mat = Give(m, p, ulong.MaxValue, out e.piece);
                    arg = (ulong)e.mat;
                    if (e.mat != 0 && m.kind == MachineKind.Caster) arg |= (ulong)(HotShare * sim.MatTable[e.mat].hotT) << 32;
                }
                entries[n++] = new FluidSim.PortGpu { cube = (uint)CubeKey(p.cube), mode = mode, arg = arg };
                asked.Add(e);
            }
            if (m.crusher != null && n < FluidSim.MaxPorts && m.pending < MaxFlight && HopperPort(m, out var mouth, out uint reach) && mouth.cube.x >= 1 && mouth.cube.x < FluidSim.CubesW - 1)
            {
                m.asking++;
                entries[n++] = new FluidSim.PortGpu { cube = (uint)CubeKey(mouth.cube), mode = reach, arg = LooseMask };
                asked.Add(new Asked { m = m, p = mouth });
            }
            if (n > before) { m.pending++; tickBusy.Add(m); }
        }
        // the bowls of the drills; the goods never leave the world, so nobody waits for the result
        if (all && Drills != null)
            foreach (var d in Drills.List)
                for (int side = -1; side <= 1; side += 2)
                {
                    var q = DrillSystem.PortCube(d.pos, d.w, side);
                    if (d.site != null || n >= FluidSim.MaxPorts || q.x < 1 || q.x >= FluidSim.CubesW - 1 || q.y >= FluidSim.CubesH - 2 || TakesFrom(q, side)) continue;
                    entries[n++] = new FluidSim.PortGpu { cube = (uint)CubeKey(q), mode = (side < 0 ? 1u : 3u) | 4u | 8u | 16u, arg = (ulong)d.w };
                    asked.Add(default);
                }
        if (n == 0) return;
        var of = asked.ToArray();
        var busy = tickBusy.ToArray();
        int g = gen;
        sim.RunPorts(entries, n, res => OnPorts(g, of, busy, res));
    }

    void OnPorts(int g, Asked[] of, Machine[] busy, uint[] res)
    {
        if (g != gen) return;
        foreach (var m in busy) m.pending--;
        for (int k = 0; k < of.Length; k++)
        {
            var (m, p) = (of[k].m, of[k].p);
            if (m == null) continue;
            uint r = res != null && k < res.Length ? res[k] : 0u;
            bool alive = List.Contains(m);    // taken down meanwhile: what the pass moved falls out
            if (!p.output)
            {
                m.asking--;
                if (m.kind == MachineKind.Launcher) Market.Release(of[k].mask);
                if (r == 0 || r >= Mat.Count) continue;
                if (alive) Take(m, p, (int)r);
                else DropAt(m.Center, (int)r, 1);
                continue;
            }
            p.belt = (r & 4u) != 0;
            if (m.looked < 1000) m.looked++;
            r &= 3u;
            if (m.kind == MachineKind.Planter) continue;       // out of a bowl
            int mat = of[k].mat;
            if (mat != 0) Settle(m, mat, of[k].piece, r == 1);
            if (mat != 0 && r != 1 && !alive) DropAt(m.Center, mat, 1);
            if (!alive || !m.ports.Contains(p)) continue;       // a crossing turned meanwhile
            if (m.splitter == null) continue;
            int lane = OutLane(m, p);
            m.splitter.open[lane] = r != 2;
            if (r == 2 && m.kind == MachineKind.Splitter) Reroute(m, lane);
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
        bool ok = !sim.Hold && sim.Drop(pos, mat, n, temp, placed =>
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
        if (m.crafting) return $"Работает: {Mathf.FloorToInt(m.progress / r.seconds * 100f)}%" + (m.Price.watts <= 0f || m.Power > 0.98f ? "" : m.Power < PowerSystem.Dead ? ", без тока" : $", тока {m.Power * 100f:0}%");
        for (int i = 0; i < r.inMat.Length; i++)
            if (m.stock[r.inMat[i]] < r.inCount[i]) return m.kind == MachineKind.Caster ? "Ждёт расплав" : $"Ждёт: {MaterialDB.Names[r.inMat[i]]}";
        return (m.kind == MachineKind.Mixer ? MixerWaits(m) : null) ?? (Sorts(m) ? SortedStuck(m) : "Выход полон: продукцию нужно увозить");
    }

    // ------------------------------------------------------------ drawing (OnGUI, after Gfx.SetView)
    public static readonly Color InCol = new Color(0.49f, 0.78f, 0.65f), OutCol = new Color(0.92f, 0.65f, 0.36f);
    static readonly Color Gold = new Color(1f, 0.8f, 0.35f, 0.9f), ClosedCol = new Color(0.55f, 0.55f, 0.58f), SteelCol = new Color(0.60f, 0.68f, 0.78f);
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
            if (m.kind != MachineKind.Splitter && m.kind != MachineKind.Crossing && !TubeSystem.IsMouth(m.kind) && m.kind != MachineKind.Accumulator && m.mirrors == null && m.cooler == null && m.gate == null && m.drive == null && m.wind == null && m.knife == null && m.trafo == null && m.electrode == null && m.emitter == null && m.photo == null)       // these draw themselves
            {
                var origin = m.origin * Cube;
                var end = origin + m.Size * Cube;
                var rect = Gfx.WorldRect(origin.x,origin.y,end.x,end.y);
                if (Event.current.type == EventType.Repaint && rect.xMax > 0 && rect.xMin < Screen.width && rect.yMax > 0 && rect.yMin < Screen.height)
                    GUI.DrawTextureWithTexCoords(rect, WorkshopArt.Skin(m.kind,m.mat,MatColor(m.mat)),
                        m.mirrored ? new Rect(1,0,-1,1) : new Rect(0,0,1,1));
            }
            if (m.kind == MachineKind.Storage) DrawStorage(m);
            else if (m.kind == MachineKind.Launcher) DrawLauncher(m);
            else if (m.kind == MachineKind.Caster) DrawCaster(m);
            else if (m.kind == MachineKind.Planter) DrawPlanter(m);
            else if (m.forester != null) DrawForester(m, m == hover || m == Selected);
            else if (m.kind == MachineKind.Splitter) DrawSplitter(m);
            else if (m.kind == MachineKind.Crossing) DrawCrossing(m);
            else if (m.crusher != null) DrawCrusher(m);
            else if (m.kind == MachineKind.Accumulator) DrawAccumulator(m);
            else if (m.well != null) DrawWell(m, m == hover || m == Selected);
            else if (m.column != null) DrawColumn(m);
            else if (m.burner != null) DrawBurner(m);
            else if (m.mirrors != null) DrawMirrors(m, m == hover || m == Selected);
            else if (m.cooler != null) DrawCooler(m);
            else if (m.gate != null) DrawGate(m, m == hover || m == Selected);
            else if (m.drive != null) DrawDrive(m, m == hover || m == Selected);
            else if (m.wind != null) DrawWind(m);
            else if (m.emitter != null) DrawEmitter(m, m == hover || m == Selected);
            else if (m.photo != null) DrawPhoto(m, m == hover || m == Selected);
            else if (m.knife != null) DrawKnife(m, m == hover || m == Selected);
            else if (m.trafo != null) DrawTrafo(m);
            else if (m.electrode != null) DrawElectrode(m);
            else if (TubeSystem.IsMouth(m.kind)) DrawMouth(m);
            else if (m.kind == MachineKind.Sawmill) DrawSawmill(m);
            else if (m.kind == MachineKind.Enricher) DrawEnricher(m);
            else if (m.kind == MachineKind.Mixer) DrawMixer(m);
            else DrawNursery(m);
            foreach (var p in m.ports) if (!Inner(m, p) && (m.kind != MachineKind.Splitter || !p.output)) DrawPort(p, m.site == null && (m.kind == MachineKind.Storage ? p.mask != 0 && (!p.output || p.belt) : m.crusher != null || (Sorts(m) && p.output) ? p.belt : m.kind == MachineKind.Crossing ? m.splitter.open[LaneOf(m, p)] : m.kind != MachineKind.Launcher || LauncherOpen), 1f);
            if (m == hover || m == Selected) foreach (var p in Parts(m.kind, m.origin)) Gfx.Frame(GuiRect(p), Gold, 2f);
        }
        DrawArcs();
        DrawShots();
    }

    /// Port marker: the port cube tinted (green input, orange output, grey closed) and an arrow through the
    /// wall one cube higher, so it does not hide the goods on the belt.
    public static void DrawPort(Port p, bool open, float alpha)
    {
        var r = Gfx.CubeRect(p.cube.x, p.cube.y);
        var c = !open ? ClosedCol : p.output ? OutCol : InCol;
        Gfx.Fill(r,new Color(c.r,c.g,c.b,.34f*alpha));
        if (!p.output)
            for (int k=-1;k<=1;k+=2) Gfx.Fill(Gfx.CubeRect(p.cube.x,p.cube.y+k),new Color(c.r,c.g,c.b,.13f*alpha));
        var d = ValveSystem.DirOf(p.dir);
        var dg = new Vector2(d.x,-d.y);
        float s = Cube*Gfx.Ppc;
        var mid = r.center + new Vector2(0,-s) + dg*s*.7f;
        c.a = .93f*alpha;
        Gfx.FlowArrow(mid,p.output ? dg : -dg,Mathf.Max(14,2.2f*s),c);
    }

    /// A case with two copper poles; the column fills with the charge.
    static void DrawAccumulator(Machine m)
    {
        float x = m.origin.x * Cube, y = m.origin.y * Cube;
        Rect R(float x0, float y0, float x1, float y1) => Gfx.WorldRect(x + x0, y + y0, x + x1, y + y1);
        var whole = R(0, 0, 8, 8);
        if (Event.current.type != EventType.Repaint || whole.xMax < 0 || whole.yMax < 0 || whole.x > Screen.width || whole.y > Screen.height) return;
        bool gold = m.mat == Mat.Gold;
        var pole = gold ? new Color(0.95f, 0.74f, 0.27f) : new Color(0.80f, 0.46f, 0.27f);
        Gfx.Fill(whole, gold ? new Color(0.24f, 0.22f, 0.34f) : new Color(0.20f, 0.25f, 0.33f));
        Gfx.Fill(R(0, 7.1f, 8, 8), gold ? new Color(0.62f, 0.50f, 0.24f) : new Color(0.42f, 0.50f, 0.61f));
        if (gold) Gfx.Fill(R(0, 0, 8, 0.6f), new Color(0.62f, 0.50f, 0.24f));
        Gfx.Fill(R(1f, 7.1f, 2.6f, 8.7f), pole);
        Gfx.Fill(R(5.4f, 7.1f, 7f, 8.7f), pole);
        Gfx.Fill(R(1f, 0.9f, 5f, 6.3f), new Color(0.05f, 0.07f, 0.10f));
        float full = Mathf.Clamp01(m.charge / PowerSystem.RoomOf(m.mat));
        var c = Color.Lerp(new Color(0.95f, 0.45f, 0.2f), new Color(1f, 0.83f, 0.3f), full * 2f);
        for (int k = 0; k < 6; k++)
        {
            float part = Mathf.Clamp01(full * 6f - k);
            if (part > 0f) Gfx.Fill(R(1.35f, 1.2f + k * 0.83f, 1.35f + 3.3f * part, 1.85f + k * 0.83f), c);
        }
        Gfx.Fill(R(5.7f, 3.3f, 7.3f, 3.8f), c);
        Gfx.Fill(R(6.25f, 2.75f, 6.75f, 4.35f), c);
        Gfx.Frame(whole, new Color(0.06f, 0.08f, 0.12f), Mathf.Max(1f, 0.25f * Gfx.Ppc));
    }

    public PowerSystem Current;

    void AccumulatorPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var r = PanelRect(m, 400f, 144f);
        var n = Current?.NetOf(m);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>{(m.mat == Mat.Gold ? "Золотой аккумулятор" : "Аккумулятор")}</b> · {PowerSystem.LevelText(PowerSystem.CellLevel(m.mat))}", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 76), CellStatus(m) + $"\nБерёт до {PowerSystem.Watts(PowerSystem.TakesOf(m.mat))}, отдаёт до {PowerSystem.Watts(PowerSystem.GivesOf(m.mat))}, возвращает {PowerSystem.CellKeeps(m.mat) * 100f:0} % взятого\n"
            + (n == null ? "<color=#ffc060>Не подключён: Электрика → Провод</color>" : $"Сеть: {PowerSystem.About(n)}"), small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }

    /// How much an accumulator holds and which way it goes.
    public string CellStatus(Machine m)
    {
        var n = Current?.NetOf(m);
        string s = $"Заряд: <b>{PowerSystem.Joules(m.charge)}</b> из {PowerSystem.Joules(PowerSystem.RoomOf(m.mat))}";
        if (n == null) return s;
        if (m.Off) return s + ", отключён сигналом";
        if (n.level >= 0 && n.level < PowerSystem.CellLevel(m.mat)) return s + $"\n<color=#ffc060>В сети {PowerSystem.LevelText(n.level)}, а ему нужно {PowerSystem.LevelText(PowerSystem.CellLevel(m.mat))}: поставьте трансформатор</color>";
        return s + (m.flow > 0.5f ? $", заряжается: {PowerSystem.Watts(m.flow)}" : m.flow < -0.5f ? $", отдаёт {PowerSystem.Watts(-m.flow)}" : "");
    }

    Color MatColor(int m) { Color c = sim.MatTable[m].color; return new Color(c.r, c.g, c.b, 1f); }

    /// Inside of a storage: its goods as cubes (StorageView.cs), how much there is against the capacity.
    void DrawStorage(Machine m)
    {
        var at = m.origin * Cube;
        const float T = TileUnits;
        var inside = Gfx.WorldRect(at.x + T, at.y + T, at.x + (StorageW - 1) * T, at.y + (StorageH - 1) * T);
        if (Event.current.type != EventType.Repaint || inside.xMax < 0 || inside.yMax < 0 || inside.x > Screen.width || inside.y > Screen.height) return;
        DrawGoods(m, inside);
        Gfx.Frame(inside, new Color(0, 0, 0, 0.6f), 1f);
        if (Gfx.Ppc >= 1.2f && !InfoMode)
        {
            var txt = new GUIContent($"{m.Total} / {m.Capacity}");
            float w = center.CalcSize(txt).x;
            Gfx.Fill(new Rect(inside.center.x - w * 0.5f - 4, inside.y + 5, w + 8, 16), new Color(0, 0, 0, 0.55f));
            GUI.Label(new Rect(inside.center.x - 60, inside.y + 4, 120, 18), txt, center);
        }
    }

    void DrawNursery(Machine m)
    {
        float w = m.Size.x * Cube, x0 = m.origin.x * Cube, y0 = m.origin.y * Cube;
        float X(float u) => x0 + (m.mirrored ? w-u : u);
        Rect R(float u, float y, float width, float height) =>
            Gfx.WorldRect(X(u)-width/2, y0+y, X(u)+width/2, y0+y+height);
        var r = m.recipe;
        int input = r.inMat[0], output = r.outMat[0];
        int count = m.stock[input], ready = m.output[output];
        float u = m.crafting ? Mathf.Clamp01(m.progress/r.seconds) : 0;
        // A single batch goes from feed hopper to pot to the output chute.
        if (count > 0) GUI.DrawTexture(R(2,3,3.8f,4.6f),ToolIcons.Item(input));
        if (m.crafting)
        {
            if (u < 0.22f) GUI.DrawTexture(R(Mathf.Lerp(2,8,u/0.22f),2+u*22,3.4f,3.4f),ToolIcons.Item(input));
            for (int k=0;k<3;k++)
            {
                float t = Mathf.InverseLerp(0.09f+0.19f*k,0.36f+0.22f*k,u);
                if (t > 0 && (k<2 || u<0.84f))
                    GUI.DrawTexture(R(8+8*k,7.1f,4.7f*t,5.1f*t),ToolIcons.Sprout);
            }
            if (u >= 0.84f)
            {
                float t = Mathf.InverseLerp(0.84f,1,u);
                GUI.DrawTexture(R(24+6*t,7.1f-4.8f*t,4.2f,4.6f),ToolIcons.Item(output));
            }
        }
        if (ready > 0) GUI.DrawTexture(R(30,3,3.65f,5.3f),ToolIcons.Item(output));
        Gfx.Fill(R(w/2,14.3f,w-4,0.85f),new Color(0.04f,0.08f,0.12f));
        if (u>0) Gfx.Fill(R(2+(w-4)*u/2,14.3f,(w-4)*u,0.85f),new Color(0.66f,0.79f,0.34f));
        if (Gfx.Ppc >= 2.5f && !InfoMode)
            Caption(x0+w/2,y0+m.Size.y*Cube+1,$"{MaterialDB.Names[input]} {count}/{m.InCap(input)}  →  {MaterialDB.Names[output]} {ready}/{m.OutCap(output)}");
    }

    /// Sawmill, a conveyor on whose way the logs become planks: the pile of logs behind the input, one log riding out
    /// of it under three saws set in the roof (behind each saw it is cut once more), the stack of planks at the output.
    void DrawSawmill(Machine m)
    {
        const float C = Cube, W = SawW * N * C, H = SawH * N * C, Floor = C, Roof = H - C, Thick = 1f, LogW = 1.98f;
        float X0 = m.origin.x * C, Y0 = m.origin.y * C;
        float L(float u) => m.mirrored ? X0 + W - u : X0 + u;
        Rect R(float u0, float v0, float u1, float v1) => Gfx.WorldRect(Mathf.Min(L(u0), L(u1)), Y0 + v0, Mathf.Max(L(u0), L(u1)), Y0 + v1);
        var r = m.recipe;
        int inMat = r.inMat[0], outMat = r.outMat[0], outN = m.output[outMat];
        Color log = MatColor(inMat), plank = MatColor(outMat), dark = new Color(0, 0, 0, 0.45f);
        var enamel = new Color(0.76f, 0.36f, 0.135f);
        Gfx.Fill(R(5, Roof - 1.1f, 6.4f, Roof), dark);
        Gfx.Fill(R(5.2f, Roof - 0.95f, 6.2f, Roof - 0.2f), m.crafting ? Gold : enamel);
        // Input buffer, three logs per row.
        for (int k = 0; k < Mathf.Min(m.stock[inMat], 12); k++)
        {
            float a = C + 0.2f + k % 3 * LogW, v = Floor + k / 3 * Thick;
            Gfx.Fill(R(a, v, a + LogW - 0.15f, v + Thick - 0.12f), Gfx.Shade(log, k % 2 == 0 ? 1f : 0.86f));
            Gfx.Fill(R(a + LogW - 0.7f, v + 0.12f, a + LogW - 0.2f, v + Thick - 0.24f), Color.Lerp(log, plank, 0.7f));     // the cut end
        }
        // the log being sawn: solid before the saws, sliced and pale behind them
        const float From = 4.0f, To = 27.6f, Len = 4.6f, Tall = 1.7f;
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
        float spin = m.crafting ? GameClock.Now * 700f * (m.mirrored ? -1f : 1f) : 0f, size = 6.3f * Gfx.Ppc;
        var gm = Ui.Matrix;
        for (int k = 0; k < SawAt.Length; k++)
        {
            var c = Gfx.ToGui(new Vector2(L(SawAt[k]), Y0 + Roof - 0.4f));
            Gfx.Rotate(spin + k * 17f, c);
            GUI.DrawTexture(new Rect(c.x - size * 0.5f, c.y - size * 0.5f, size, size), ToolIcons.SawBlade);
            Ui.Matrix = gm;
            Gfx.Fill(R(SawAt[k] - 0.85f, Roof - 1.25f, SawAt[k] + 0.85f, Roof + 0.45f), enamel);
            Gfx.Fill(R(SawAt[k] - 0.42f, Roof - 0.82f, SawAt[k] + 0.42f, Roof + 0.02f), SteelCol);
        }
        if (Gfx.Ppc < 2.5f || InfoMode) return;
        string txt = $"{MaterialDB.Names[inMat]} {m.stock[inMat]}/{m.InCap(inMat)}  →  {MaterialDB.Names[outMat]} {outN}/{m.OutCap(outMat)}";
        float w = center.CalcSize(new GUIContent(txt)).x;
        var over = Gfx.ToGui(new Vector2(X0 + W * 0.5f, Y0 + H + 2.4f));
        var tr = new Rect(over.x - w * 0.5f, over.y - 20, w, 18);
        Gfx.Fill(new Rect(tr.x - 4, tr.y + 1, w + 8, 16), new Color(0, 0, 0, 0.55f));
        GUI.Label(tr, txt, center);
    }
    static readonly float[] SawAt = { 10.4f, 17.4f, 24.4f };       // units from the input end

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
        // the melts taken in, seen in the cup, the one being cast at the bottom
        float full = 0f;
        void Layer(int mat)
        {
            float part = Mathf.Min(InCup(m, mat) / Pack, 1f - full);
            if (part <= 0f) return;
            Gfx.Fill(R(1f * C, (4f + 3.4f * full) * C, 6f * C, (4f + 3.4f * (full + part)) * C), GlowColor(MatColor(mat), sim.MatTable[mat].coldT + 150f));
            full += part;
        }
        Layer(inMat);
        foreach (var o in Recipes.Caster) if (o != r) Layer(o.inMat[0]);
        // a window in the body, the chain runs behind it
        Gfx.Fill(R(8f * C, 4f * C, 20f * C, 7.2f * C), new Color(0.055f, 0.075f, 0.105f));
        // chain with moulds
        float x0 = 8f * C, x1 = 20f * C, y = 4f * C + 0.9f;
        float pitch = (x1 - x0) / Moulds, u = m.crafting ? Mathf.Clamp01(m.progress / r.seconds) : 0f;
        Gfx.Fill(R(x0, 4f * C, x1, 4f * C + 0.8f), new Color(0.09f, 0.13f, 0.19f));
        for (float x = x0 + Mathf.Repeat(u * pitch, 1.6f); x < x1 - 0.4f; x += 1.6f) Gfx.Fill(R(x, 4f * C + 0.15f, x + 0.7f, 4f * C + 0.65f), SteelCol);
        int poured = m.crafted + (m.crafting ? 1 : 0);
        for (int k = 0; k < Moulds; k++)
        {
            float x = x0 + (k + (m.crafting ? u : 1f)) * pitch - pitch;      // the first mould slides in from under the spout
            float a = Mathf.Max(x + 0.4f, x0), b = Mathf.Min(x + pitch - 0.4f, x1);
            if (b <= a) continue;
            Gfx.Fill(R(a, y, b, y + 2.6f), new Color(0.17f, 0.21f, 0.28f));
            if (k >= poured || b - a <= 1.2f) continue;
            int of = m.moulds[(poured - 1 - k) % Moulds];
            float melts = of != 0 ? sim.MatTable[of].hotT : hotT;
            Gfx.Fill(R(a + 0.5f, y + 0.7f, b - 0.5f, y + 2.6f), GlowColor(of != 0 ? MatColor(of) : metal, Mathf.Lerp(melts, HotShare * melts, (k + u) / Moulds)));
        }
        // spout from the cup over the first mould, and the stream while pouring
        Gfx.Fill(R(6f * C, 6.2f * C, 9.2f * C, 6.7f * C), new Color(0.24f, 0.29f, 0.37f));
        if (m.crafting && u < 0.6f) Gfx.Fill(R(8.6f * C, y + 1.4f, 9f * C, 6.2f * C), melt);
        // ingots waiting for the output
        int outN = m.output[outMat];
        float top = BenchH * T, heap = top;
        foreach (var o in Recipes.Caster)
        {
            int n = m.output[o.outMat[0]];
            if (n == 0) continue;
            float h = Mathf.Min(n * 0.5f, top + 5.5f - heap);
            if (h > 0f) Gfx.Fill(R(W - T + 0.8f, heap, W - 0.8f, heap + h), GlowColor(MatColor(o.outMat[0]), HotShare * sim.MatTable[o.outMat[0]].hotT));
            heap += h;
        }
        for (float v = top + 0.5f; v < heap; v += 0.5f) Gfx.Fill(R(W - T + 0.8f, v - 0.08f, W - 0.8f, v), new Color(0, 0, 0, 0.35f));
        var bar = R(T, top + 5.5f, W - T, top + 6.3f);
        Gfx.Fill(bar, new Color(0, 0, 0, 0.6f));
        if (u > 0) Gfx.Fill(R(T, top + 5.5f, T + (W - 2f * T) * u, top + 6.3f), new Color(1f, 0.8f, 0.3f, 0.9f));
        if (Gfx.Ppc < 2.5f || InfoMode) return;
        string txt = m.crafted == 0 && !m.crafting && full <= 0f ? "Ждёт расплав" : $"{MaterialDB.Names[inMat]} {m.stock[inMat]}/{m.InCap(inMat)}  →  {MaterialDB.Names[outMat]} {outN}/{m.OutCap(outMat)}";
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
        var top = Ui.ToUi(new Vector2(m.Center.x, m.Rect.yMax * Cube));
        var r = Ui.Clamp(new Rect(top.x - w * 0.5f, top.y - h - 10f, w, h));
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
        else if (m.forester != null) ForesterPanel(m, title, small);
        else if (m.kind == MachineKind.Splitter) SplitterPanel(m, title, small, matColors);
        else if (m.kind == MachineKind.Crossing) CrossingPanel(m, title, small);
        else if (m.crusher != null) CrusherPanel(m, title, small);
        else if (m.kind == MachineKind.Accumulator) AccumulatorPanel(m, title, small);
        else if (m.well != null) WellPanel(m, title, small);
        else if (m.column != null) ColumnPanel(m, title, small);
        else if (m.burner != null) BurnerPanel(m, title, small);
        else if (m.mirrors != null) MirrorsPanel(m, title, small);
        else if (m.cooler != null) CoolerPanel(m, title, small);
        else if (m.gate != null) GatePanel(m, title, small);
        else if (m.drive != null) DrivePanel(m, title, small);
        else if (m.wind != null) WindPanel(m, title, small);
        else if (m.emitter != null) EmitterPanel(m, title, small);
        else if (m.photo != null) PhotoPanel(m, title, small);
        else if (m.knife != null) KnifePanel(m, title, small);
        else if (m.trafo != null) TrafoPanel(m, title, small);
        else if (m.electrode != null) ElectrodePanel(m, title, small);
        else if (TubeSystem.IsMouth(m.kind)) TubePanel(m, title, small);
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
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Заполнено: <b>{m.Total}</b> из {m.Capacity}{(m.mat == Mat.Wood || m.mat == Mat.Stone ? "  <color=#aaa>(металлический вмещает больше)</color>" : "")}", small);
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
            // each button where its port is in the wall
            var b = new Rect(r.x + 10 + (p.dir == 1 ? 0 : 1) * (pw + 4), y + (p.cube.y - m.origin.y < N ? 1 : 0) * 28, pw, 24);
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
            ? $"<b>{sel.name}</b> выкладывает отмеченное на ленту, по очереди. " + (sel.dock != null ? $"Отдаёт {DockText(sel)}." : sel.belt ? "<color=#8fe08f>Лента подключена.</color>" : "<color=#ffb060>Нет ленты, идущей от склада, — ничего не выйдет.</color>")
            : $"<b>{sel.name}</b> принимает с ленты отмеченное, остальное ждёт на ленте.", small);
        y += 38;
        ulong mask = sel.mask;
        GUI.Label(new Rect(r.x + 10, y, 150, 20), "<b>Сыпучие</b>", small);
        ValveSystem.FuelButton(new Rect(r.xMax - 254, y, 110, 18), ref mask, ItemsMask);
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

    /// What is in the cup and what is ready; there is nothing to set.
    void CasterPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        const float W = 420f;
        var rows = Array.FindAll(Recipes.Caster, o => InCup(m, o.inMat[0]) > 0f || m.output[o.outMat[0]] > 0 || (m.crafting && o == m.recipe));
        float h = 30 + 22 + 40 + 22 + Mathf.Max(1, rows.Length) * 24 + 44 + 16, all = 0f;
        foreach (var o in Recipes.Caster) all += InCup(m, o.inMat[0]);
        var r = PanelRect(m, W, h);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>{NameOf(m.kind)}</b> · {MaterialDB.Names[m.mat]}, скорость {m.Price.speed * 100f:0}%", title);
        float y = r.y + 30;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Состояние: <b>{Current?.WrongLevel(m) ?? BenchStatus(m)}</b>   сделано: {m.crafted}", small);
        y += 22;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 52), $"<color=#aaa>Льёт то, что в чаше: {CastNames}. Остаток меньше куба пропадает, когда начинается другой расплав.</color>", small);
        y += 56;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"В чаше <b>{all:0.0}</b> из {Pack} кубов", small);
        GUI.Label(new Rect(r.x + 230, y, r.width - 240, 20), "Готово слитков", small);
        y += 22;
        if (rows.Length == 0) GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), "<color=#aaa>Пусто</color>", small);
        foreach (var o in rows)
        {
            bool now = o == m.recipe && m.crafting;
            Swatch(new Rect(r.x + 10, y, 200, 18), MatColor(o.inMat[0]));
            GUI.Label(new Rect(r.x + 30, y, 200, 20), $"{(now ? "<color=#ffd070>" : "")}{o.name} <b>{InCup(m, o.inMat[0]):0.0}</b>{(now ? "  льётся</color>" : "")}", small);
            GUI.Label(new Rect(r.x + 230, y, r.width - 240, 20), $"<b>{m.output[o.outMat[0]]}</b> / {o.outCount[0] * Pack}", small);
            y += 24;
        }
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }

    void BenchPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        if (m.kind == MachineKind.Caster) { CasterPanel(m, title, small); return; }
        float W = m.kind == MachineKind.Mixer ? 640f : m.kind == MachineKind.Enricher ? 500f : 420f;
        bool tanks = m.kind == MachineKind.Mixer;
        var list = Recipes.Of(m.kind);
        float h = 30 + 22 + list.Length * 30 + 8 + 22 + 22 + 22 + (tanks ? 22 : 0) + 44;
        var r = PanelRect(m, W, h);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>{NameOf(m.kind)}</b> · {MaterialDB.Names[m.mat]}, скорость {m.Price.speed * 100f:0}{(m.Price.boost > 1f ? $"→{m.Price.speed * m.Price.boost * 100f:0}" : "")}%", title);
        float y = r.y + 30;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), m.kind == MachineKind.Enricher ? "Сам берёт то, чего хватает:" : "Рецепт — клик выбирает:", small);
        y += 22;
        foreach (var rec in list)
        {
            var prev = GUI.backgroundColor;
            bool on = m.recipe == rec;
            GUI.backgroundColor = on ? new Color(1f, 0.8f, 0.35f) : new Color(0.7f, 0.7f, 0.72f);
            if (GUI.Button(new Rect(r.x + 10, y, r.width - 20, 26), $"<b>{rec.name}</b>   {rec.Text()}   <color=#ddd>{rec.seconds / m.Pace:0.#} с</color>", toggle) && !on) SetRecipe(m, rec);
            GUI.backgroundColor = prev;
            y += 30;
        }
        y += 8;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Состояние: <b>{Current?.WrongLevel(m) ?? BenchStatus(m)}</b>   сделано: {m.crafted}", small);
        y += 22;
        var rc = m.recipe;
        if (rc != null)
        {
            string ins = "", outs = "";
            for (int mat = 1; mat < Mat.Count; mat++) if (m.InCap(mat) > 0) ins += $"{MaterialDB.Names[mat]} <b>{m.stock[mat]}</b>/{m.InCap(mat)}  ";
            for (int i = 0; i < rc.outMat.Length; i++) outs += $"{MaterialDB.Names[rc.outMat[i]]} <b>{m.output[rc.outMat[i]]}</b>/{m.OutCap(rc.outMat[i])}  ";
            GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Вход: {ins}", small);
            GUI.Label(new Rect(r.x + 10, y + 22, r.width - 20, 20), $"Выход: {(outs != "" ? outs : "—")}", small);
            if (tanks)
            {
                var (water, made) = (m.fluids[WaterPort], m.fluids[LiquidPort]);
                GUI.Label(new Rect(r.x + 10, y + 44, r.width - 20, 20), $"Баки: вода <b>{Fluid.Cubes(water.tank.Total)}</b>/{Fluid.Cubes(water.cap)}   {(made.tank.First != 0 ? MaterialDB.Names[made.tank.First].ToLowerInvariant() : "готовое")} <b>{Fluid.Cubes(made.tank.Total)}</b>/{Fluid.Cubes(made.cap)}   <color=#aaa>трубой или захватом (G)</color>", small);
            }
        }
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
