using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

/// Owns all GPU simulation state and dispatches FluidSim.compute.
/// Hybrid model: liquids, steam and grains are SPH particles living in world units; solids, powders,
/// heat and air live on a grid of cubes (Cube x Cube units). Particles and cubes exchange heat, air is
/// displaced and dragged by particles and carries them in turn.
public partial class FluidSim : IDisposable
{
    public const int GridW = 7680, GridH = 2880;                          // world size in units
    public const int Cube = 2, CubesW = GridW / Cube, CubesH = GridH / Cube, Cubes = CubesW * CubesH;
    public const float H = 2f;                               // smoothing radius in units
    public const int BucketSize = 2;                         // neighbour-search bucket = H
    public const int BW = GridW / BucketSize, BH = GridH / BucketSize;   // world buckets
    public const int Buckets = 1 << 16;                                  // hashed table (256 x 256, wraps)
    public const int Tile = 16, TilesW = CubesW / Tile, TilesH = CubesH / Tile, Tiles = TilesW * TilesH;
    public const int Capacity = 1 << 18;
    public const float Dt = 1f / 240f;
    public const float Stiffness = 3.5f;
    public const float Gravity = 34.3f;                      // units / s^2
    public const float RestPerCell = 6.25f / (H * H);        // particles per unit cell at rest density
    public const float PartPerCube = RestPerCell * Cube * Cube;   // particles in one cube of liquid
    /// Liquid pushes harder the higher it stands, up to so many cubes (25 building blocks): a jet from under more is no faster.
    public const float HeadLimit = 100f;
    const int HeatChannels = 8;

    readonly ComputeShader cs;
    public readonly MatProps[] MatTable;
    public readonly WheelSystem Wheels = new WheelSystem();

    public ComputeBuffer Particles, ParticlesB, Latent, LatentB, Densities, VelOut, Pending, Rank, PBucket,
        Counters, Args, Mats, Reactions, CellMat, CellTemp, CellFlags, Flux, TileFuel, FuelTiles, FuelArgs, BucketCount, BucketStart, HeatAccum, HeatCell,
        HeatA, HeatB, HeatDelta, WheelBuf, WheelTorque, WheelTemp, StatsBuf, ProbeBuf, SkyRaw, SkyMax, HardTop,
        TileMark, TileKeep, TileAct, ActiveTiles, TileArgs, CollectBuf, Surface, HotGround,
        AirRho, AirRhoB, AirTB, AirP, AirVel, AirVelB, AirPart, OpBuf, ConvList, DropMask, ValveMasks, PortList, PortResult,
        SinkList, SinkTiles, SinkResult, SpoutList, SpoutResult, LevelList, LevelResult, FlameList, RayList, RayResult, CoolList, CoolResult, ShineList, ShineResult, BoltList, BoltResult, DriveList, DriveResult, SenseList, SenseResult, DoseList, DoseLeft, DoseResult, ArcList, ArcResult, Reveal, BlockSum, BlockOut;
    ComputeBuffer[] allBuffers;

    readonly int kClearB, kExt, kScanB, kScanT, kScanA, kScatter, kFinalize, kCopyBack, kDens, kForces, kInteg, kWheel, kUpdateArgs,
        kHDep, kHInit, kHDiff, kHFin, kHApply, kMelt, kBrushC, kBrushP, kSpawn,
        kStatsP, kStatsC, kProbe, kSkyRaw, kSkyMax, kHardTop, kReset, kResetAir, kTileReset, kTileBuild, kTileArgs,
        kAirP, kAirV, kAirA, kAirC, kAirF, kPowder, kWheelHeat, kMine, kGrab, kDrop, kGrabFluid, kDropFluid, kConvert, kConveyor, kBurn, kPort, kSink, kSpout, kLevel, kFlame, kSun, kCool, kShine, kGate, kSense, kDose, kSight, kLamp, kLampHeat, kRain, kRest, kCopyBlock, kArc, kDrive, kNeutron, kFission;

    /// Valves: their cubes carry the valve id (CellFlags bits 16..23); ValveMasks[id] = materials let through.
    public const int MaxValves = 256;
    readonly ulong[] valveMask = new ulong[MaxValves];

    /// Machine ports (storages, sawmills, bowls...) handled in one PortK dispatch.
    public const int MaxPorts = 1024;

    [StructLayout(LayoutKind.Sequential)]
    public struct PortGpu { public uint cube, mode; public ulong arg; }   // see PortK in FluidSim.compute

    /// Intakes of casting machines handled in one SinkK dispatch.
    public const int MaxSinks = 64;

    [StructLayout(LayoutKind.Sequential)]
    public struct SinkGpu { public int x0, y0, x1, y1; public ulong mask; public uint room; public float hot; }   // see SinkK in FluidSim.compute
    public const int SinkStride = 1 + 2 * Mat.Count, MaxSpouts = 64, MaxLevels = 128;
    public const int MaxFlames = 128;
    public struct FlameGpu { public int x0, x1, y; public float heat, temp; }                                  // see FlameK
    public const int MaxRays = 256, MaxCoolers = 64, MaxShines = 1024, MaxBolts = 64, MaxSenses = 256, MaxArcs = 32, MaxDrives = 64;
    public struct RayGpu { public int x0, x1, y; public float heat; public Vector2 to; public float limit; }           // see SunK
    public struct CoolGpu { public int cx0, cy0, cx1, cy1, hx0, hy0, hx1, hy1; public float heat, own, span, coldest, hottest; }   // see CoolK
    public struct ShineGpu { public int x, y, wx, wy, reach, cell; public float gain, time; }                          // see ShineK
    public struct BoltGpu { public int x, y, dx, dy, mode, mat, flags; }                                               // see GateK
    public struct DriveGpu { public int x, y, dx, dy, ext, mode, mat, flags; public uint lanes, load, wet; }          // see DriveK
    public struct SenseGpu { public int x, y, side; public uint solid, mask0, mask1; }                                 // see SenseK
    public struct ArcGpu { public int ax, ay, bx, by; public float heat, limit, melt, radius; }                        // see ArcK
    public struct SpoutGpu { public int x0, y0, x1, y1, mat; public uint count; public float temp, full, vx, vy; }     // see SpoutK

    /// Heat tool: heat one click gives per cube volume, and the temperature it stops at (enough to light wood,
    /// not coal; a heat tool is no way to run a boiler).
    public const float AmbientT = 20f;      // AMBIENT_T
    public const float IgniteHeat = 60f, IgniteCap = 350f;

    /// OpBuf: OpSlots slots of OpStride counters for operations whose result the CPU reads back
    /// (drill digs, drops); the last slot belongs to the grab hook.
    const int OpSlots = 16, GrabSlot = OpSlots, OpStride = 2 * Mat.Count;   // OP_STRIDE in SimCommon.hlsl
    const int ConvCapacity = 1 << 16;

    /// CellFlags of a cube of a rich vein (CELL_RICH): only a drill takes ore from it, how much is left DrillSystem knows.
    public const uint FlagRich = 1u << 28;
    public const int BlockCubes = 8192;      // DropInto: the largest block
    public const int ReadCubesMax = 25 * CubesH;     // ReadBlock: the widest column of the ground radar
    public const uint BlockWet = 1u << 31;   // ReadBlock: liquid or gas stands in the cube, nothing loose can be put there
    public const uint BlockGas = 1u << 30;   // ... in an empty cube: it is gas
    readonly bool[] opBusy = new bool[OpSlots];
    int opNext;
    static readonly int[] ZeroSlot = new int[OpStride];
    readonly List<Func<bool>> waiting = new List<Func<bool>>();   // operations that found no free slot, tried again every frame

    /// Conveyor belts at the default speed: a loose cube moves one cube every ConveyorEvery frames (even and odd
    /// columns take turns, so a lone cube runs at 60 / ConveyorEvery cubes/s), liquids are dragged at BeltSpeed.
    /// MatProps.beltSpeed of the belt's material scales both.
    public const int ConveyorEvery = 10;
    const int ConveyorWrap = 1000000;      // ConveyorK multiplies it: every belt has made an even number of steps by then
    public const float BeltSpeed = 10f;

    public int Substeps = 4;
    public int HeatIterations = 4;    // cubes: 4 steps keep copper's explicit diffusion uncapped
    public int AirSubsteps = 2;
    public float HeatSpeed = 1f;
    public float SimTime;
    int frame;

    // diagnostics (filled asynchronously)
    public readonly int[] MatCount = new int[Mat.Count];
    public readonly int[] MatMaxT = new int[Mat.Count];
    /// What is under the cursor (kernel Probe): [0] cube material (-1 outside of the world), [1] temperature there,
    /// [2] particles in the bucket, [3] the material of one of them; [4] Probe* flags of the cube, [5] how deep it is
    /// seen, 0..1 (see SeenLeast), [6] material of the nearest particle if there is no cube, [7] temperature of the cube or particle.
    public readonly float[] ProbeData = new float[12];
    public Vector2 ProbeAt { get; private set; }      // the point ProbeData is about
    public const int ProbeBuilt = 1, ProbeBelt = 2, ProbeBurning = 16, ProbeTrough = 32, ProbeRich = 64;
    public int AliveParticles;
    public int ActiveTileCount;
    public int BadTemp, BadAir;      // NaN/inf counters (diagnostics)
    public const float FissionHeat = 1000f;     // heat a second of a cube of fuel at power 1
    /// Seconds a cube of fuel lasts at power 1, before the upgrade that stretches it (Upgrades.FuelLife). In life it works at 0.3 to 1.1; even at
    /// FISSION_MOST it is more than half an hour.
    public float FissionLife = 9000f;
    /// Power of all fuel in the world, 1 = FissionHeat.
    public float Fission { get; private set; }
    int neutronsNew;

    /// Collected by the collect tool since the last call to TakeCollected (inventory units).
    readonly float[] collected = new float[Mat.Count];
    bool collectPending, skyDirty = true;
    int sightFrames;           // frames left of a pass of sight (SightK) over the view every frame
    int sightFrame, sightBand;
    bool stood;                // paused the last time
    int stillFrames;           // frames left in which the sight on the screen catches up after the world stopped
    int settle;                // passes over the whole world to do at once: a new or a loaded one is lit from the first frame
    const int SettlePasses = 300, SightBands = 8;
    /// What the camera sees, in cubes: only here do new places open up without delay.
    public RectInt View = new RectInt(0, 0, CubesW, CubesH);
    static readonly int[] ZeroCollect = new int[2 * Mat.Count];

    static readonly int[] ZeroWheels = new int[WheelSystem.Max];
    static readonly int[] StatsInit = BuildStatsInit();

    static int[] BuildStatsInit()
    {
        var a = new int[2 * Mat.Count + 4 + ZonesW * ZonesH * 5 * ZoneKinds];
        for (int i = Mat.Count; i < 2 * Mat.Count; i++) a[i] = -100000;
        for (int i = 2 * Mat.Count + 4; i < a.Length; i += 5) { a[i + 1] = a[i + 2] = Zone; a[i + 3] = a[i + 4] = -1; }
        return a;
    }

    /// Trouble in a zone of the world, Zone x Zone cubes (ZoneAdd in FluidSim.compute).
    public struct Spot { public int zone, count; public RectInt box; }     // cubes of the world
    public const int Zone = 64, ZonesW = (CubesW + Zone - 1) / Zone, ZonesH = (CubesH + Zone - 1) / Zone;
    const int ZoneKinds = 4;
    public readonly List<Spot> Burning = new List<Spot>(), Afloat = new List<Spot>(), HotFuel = new List<Spot>(), Melting = new List<Spot>();      // built cubes on fire; goods swimming over a belt; fuel of a reactor over FUEL_HOT; built cubes that have been melting since the last look
    public int StatsRead { get; private set; }      // how many times the world has been looked over

    public FluidSim(ComputeShader shader)
    {
        cs = shader;
        MatTable = MaterialDB.Build();

        Particles = new ComputeBuffer(Capacity, 32);
        ParticlesB = new ComputeBuffer(Capacity, 32);
        Latent = new ComputeBuffer(Capacity, 4);
        LatentB = new ComputeBuffer(Capacity, 4);
        Densities = new ComputeBuffer(Capacity, 8);
        VelOut = new ComputeBuffer(Capacity, 8);
        Pending = new ComputeBuffer(Capacity, 4);
        Rank = new ComputeBuffer(Capacity, 4);
        PBucket = new ComputeBuffer(Capacity, 4);
        Counters = new ComputeBuffer(4, 4);
        Args = new ComputeBuffer(3, 4, ComputeBufferType.IndirectArguments);
        Mats = new ComputeBuffer(Mat.Count, Marshal.SizeOf<MatProps>());
        Reactions = new ComputeBuffer(Mat.Count * Mat.Count, 8);
        CellMat = new ComputeBuffer(Cubes, 4);
        CellTemp = new ComputeBuffer(Cubes, 4);
        CellFlags = new ComputeBuffer(Cubes, 4);
        Flux = new ComputeBuffer(Cubes, 8);
        TileFuel = new ComputeBuffer(Tiles, 4);
        FuelTiles = new ComputeBuffer(Tiles, 4);
        FuelArgs = new ComputeBuffer(3, 4, ComputeBufferType.IndirectArguments);
        BucketCount = new ComputeBuffer(Buckets, 4);
        BucketStart = new ComputeBuffer(Buckets, 4);
        HeatAccum = new ComputeBuffer(Cubes * HeatChannels, 4);
        HeatCell = new ComputeBuffer(Cubes, 16);
        HeatA = new ComputeBuffer(Cubes, 4);
        HeatB = new ComputeBuffer(Cubes, 4);
        HeatDelta = new ComputeBuffer(Cubes, 4);
        WheelBuf = new ComputeBuffer(WheelSystem.Max, Marshal.SizeOf<WheelSystem.WheelGpu>());
        WheelTorque = new ComputeBuffer(WheelSystem.Max, 4);
        WheelTemp = new ComputeBuffer(WheelSystem.Max * WheelSystem.Sectors, 4);
        StatsBuf = new ComputeBuffer(StatsInit.Length, 4);
        StatsBuf.SetData(StatsInit);
        ProbeBuf = new ComputeBuffer(ProbeData.Length, 4);
        SkyRaw = new ComputeBuffer(GridW, 4);
        HardTop = new ComputeBuffer(CubesW, 4);
        SkyMax = new ComputeBuffer(GridW, 4);
        TileMark = new ComputeBuffer(Tiles, 4);
        TileKeep = new ComputeBuffer(Tiles, 4);
        TileAct = new ComputeBuffer(Tiles, 4);
        ActiveTiles = new ComputeBuffer(Tiles, 4);
        TileArgs = new ComputeBuffer(3, 4, ComputeBufferType.IndirectArguments);
        CollectBuf = new ComputeBuffer(2 * Mat.Count, 4);
        Surface = new ComputeBuffer(GridW, 4);
        HotGround = new ComputeBuffer(CubesW, 4);
        AirRho = new ComputeBuffer(Cubes, 4);
        AirRhoB = new ComputeBuffer(Cubes, 4);
        AirTB = new ComputeBuffer(Cubes, 4);
        AirP = new ComputeBuffer(Cubes, 4);
        AirVel = new ComputeBuffer(Cubes, 8);
        AirVelB = new ComputeBuffer(Cubes, 8);
        AirPart = new ComputeBuffer(Cubes, 16);
        OpBuf = new ComputeBuffer((OpSlots + 1) * OpStride, 4);
        ConvList = new ComputeBuffer(ConvCapacity, 4);
        DropMask = new ComputeBuffer(BlockCubes / 32, 4);
        ValveMasks = new ComputeBuffer(MaxValves, 8);
        ValveMasks.SetData(valveMask);
        PortList = new ComputeBuffer(MaxPorts, Marshal.SizeOf<PortGpu>());
        PortResult = new ComputeBuffer(MaxPorts, 4);
        SinkList = new ComputeBuffer(MaxSinks, Marshal.SizeOf<SinkGpu>());
        SinkResult = new ComputeBuffer(MaxSinks * SinkStride, 4);
        SinkTiles = new ComputeBuffer(TilesW * TilesH, 8);
        SpoutList = new ComputeBuffer(MaxSpouts, Marshal.SizeOf<SpoutGpu>());
        SpoutResult = new ComputeBuffer(MaxSpouts, 4);
        LevelList = new ComputeBuffer(MaxLevels, 16);
        LevelResult = new ComputeBuffer(MaxLevels, 16);
        FlameList = new ComputeBuffer(MaxFlames, Marshal.SizeOf<FlameGpu>());
        RayList = new ComputeBuffer(MaxRays, Marshal.SizeOf<RayGpu>());
        RayResult = new ComputeBuffer(MaxRays, 8);
        CoolList = new ComputeBuffer(MaxCoolers, Marshal.SizeOf<CoolGpu>());
        CoolResult = new ComputeBuffer(MaxCoolers, 16);
        ShineList = new ComputeBuffer(MaxShines, Marshal.SizeOf<ShineGpu>());
        ShineResult = new ComputeBuffer(MaxShines, 16);
        BoltList = new ComputeBuffer(MaxBolts, Marshal.SizeOf<BoltGpu>());
        BoltResult = new ComputeBuffer(MaxBolts, 4);
        DriveList = new ComputeBuffer(MaxDrives, Marshal.SizeOf<DriveGpu>());
        DriveResult = new ComputeBuffer(MaxDrives, 4);
        SenseList = new ComputeBuffer(MaxSenses, Marshal.SizeOf<SenseGpu>());
        SenseResult = new ComputeBuffer(MaxSenses, 8);
        DoseList = new ComputeBuffer(2 * DoserSystem.Max, Marshal.SizeOf<DoseGpu>());
        DoseLeft = new ComputeBuffer(DoserSystem.Max + 1, 4);
        DoseResult = new ComputeBuffer(2 * DoserSystem.Max, 16);
        ResetDoses();
        ArcList = new ComputeBuffer(MaxArcs, Marshal.SizeOf<ArcGpu>());
        ArcResult = new ComputeBuffer(MaxArcs, 4);
        Reveal = new ComputeBuffer(Cubes, 4);
        BlockSum = new ComputeBuffer(256, 4);
        BlockOut = new ComputeBuffer(ReadCubesMax, 8);
        allBuffers = new[] { DoseList, DoseLeft, DoseResult, Particles, ParticlesB, Latent, LatentB, Densities, VelOut, Pending, Rank, PBucket,
            Counters, Args, Mats, Flux, TileFuel, FuelTiles, FuelArgs, Reactions, CellMat, CellTemp, CellFlags, BucketCount, BucketStart, HeatAccum, HeatCell,
            HeatA, HeatB, HeatDelta, WheelBuf, WheelTorque, WheelTemp, StatsBuf, ProbeBuf, SkyRaw, SkyMax, HardTop,
            TileMark, TileKeep, TileAct, ActiveTiles, TileArgs, CollectBuf, Surface, HotGround,
            AirRho, AirRhoB, AirTB, AirP, AirVel, AirVelB, AirPart, OpBuf, ConvList, DropMask, ValveMasks, PortList, PortResult, SinkList, SinkTiles, SinkResult, SpoutList, SpoutResult, LevelList, LevelResult, FlameList, RayList, RayResult, CoolList, CoolResult, ShineList, ShineResult, ArcList, ArcResult, BoltList, BoltResult, DriveList, DriveResult, SenseList, SenseResult, Reveal, LampList, BlockSum, BlockOut };
        OpBuf.SetData(new int[(OpSlots + 1) * OpStride]);

        Mats.SetData(MatTable);
        Reactions.SetData(MaterialDB.BuildReactions());
        WheelTorque.SetData(ZeroWheels);
        CollectBuf.SetData(ZeroCollect);
        TileArgs.SetData(new uint[] { 0, 1, 1 });
        FuelArgs.SetData(new uint[] { 0, 1, 1 });
        Surface.SetData(new int[GridW]);
        HotGround.SetData(new uint[CubesW]);
        Wheels.UploadTemps(WheelTemp);

        kClearB = cs.FindKernel("ClearBuckets");
        kExt = cs.FindKernel("ExternalForces");
        kScanB = cs.FindKernel("ScanBlocks");
        kScanT = cs.FindKernel("ScanTotals");
        kScanA = cs.FindKernel("ScanAdd");
        kScatter = cs.FindKernel("Scatter");
        kFinalize = cs.FindKernel("FinalizeCount");
        kCopyBack = cs.FindKernel("CopyBack");
        kDens = cs.FindKernel("CalcDensity");
        kForces = cs.FindKernel("CalcForces");
        kInteg = cs.FindKernel("Integrate");
        kWheel = cs.FindKernel("WheelK");
        kUpdateArgs = cs.FindKernel("UpdateArgs");
        kHDep = cs.FindKernel("HeatDeposit");
        kHInit = cs.FindKernel("HeatInit");
        kHDiff = cs.FindKernel("HeatDiffuse");
        kHFin = cs.FindKernel("HeatFinish");
        kHApply = cs.FindKernel("HeatApply");
        kMelt = cs.FindKernel("MeltCells");
        kBrushC = cs.FindKernel("BrushCells");
        kBrushP = cs.FindKernel("BrushParticles");
        kSpawn = cs.FindKernel("SpawnCells");
        kStatsP = cs.FindKernel("StatsParticles");
        kStatsC = cs.FindKernel("StatsCells");
        kProbe = cs.FindKernel("Probe");
        kSkyRaw = cs.FindKernel("SkyRawK");
        kHardTop = cs.FindKernel("HardTopK");
        kSkyMax = cs.FindKernel("SkyMaxK");
        kReset = cs.FindKernel("ResetGrid");
        kResetAir = cs.FindKernel("ResetAir");
        kTileReset = cs.FindKernel("TileReset");
        kTileBuild = cs.FindKernel("TileBuild");
        kTileArgs = cs.FindKernel("TileArgsK");
        kAirP = cs.FindKernel("AirPressureK");
        kAirV = cs.FindKernel("AirVelocityK");
        kAirA = cs.FindKernel("AirAdvectK");
        kAirC = cs.FindKernel("AirCommitK");
        kAirF = cs.FindKernel("AirFinishK");
        kPowder = cs.FindKernel("PowderK");
        kWheelHeat = cs.FindKernel("WheelHeatK");
        kMine = cs.FindKernel("MineK");
        kGrab = cs.FindKernel("GrabK");
        kDrop = cs.FindKernel("DropK");
        kGrabFluid = cs.FindKernel("GrabFluidK");
        kDropFluid = cs.FindKernel("DropFluidK");
        kConvert = cs.FindKernel("ConvertListK");
        kConveyor = cs.FindKernel("ConveyorK");
        kBurn = cs.FindKernel("BurnK");
        kNeutron = cs.FindKernel("NeutronK");
        kFission = cs.FindKernel("FissionK");
        kPort = cs.FindKernel("PortK");
        kSink = cs.FindKernel("SinkK");
        kSpout = cs.FindKernel("SpoutK");
        kLevel = cs.FindKernel("LevelK");
        kSight = cs.FindKernel("SightK");
        kLamp = cs.FindKernel("LampK");
        kLampHeat = cs.FindKernel("LampHeatK");
        kFlame = cs.FindKernel("FlameK");
        kSun = cs.FindKernel("SunK");
        kCool = cs.FindKernel("CoolK");
        kShine = cs.FindKernel("ShineK");
        kGate = cs.FindKernel("GateK");
        kDrive = cs.FindKernel("DriveK");
        kSense = cs.FindKernel("SenseK");
        kDose = cs.FindKernel("DoseK");
        kRain = cs.FindKernel("RainK");
        kRest = cs.FindKernel("RestGrid");
        kCopyBlock = cs.FindKernel("CopyBlockK");
        kArc = cs.FindKernel("ArcK");

        foreach (int k in new[] { kClearB, kExt, kScanB, kScanT, kScanA, kScatter, kFinalize, kCopyBack, kDens, kForces, kInteg, kWheel,
                     kUpdateArgs, kHDep, kHInit, kHDiff, kHFin, kHApply, kMelt, kBrushC, kBrushP, kSpawn,
                     kStatsP, kStatsC, kProbe, kSkyRaw, kSkyMax, kHardTop, kReset, kResetAir, kTileReset, kTileBuild, kTileArgs,
                     kAirP, kAirV, kAirA, kAirC, kAirF, kPowder, kWheelHeat, kMine, kGrab, kDrop, kGrabFluid, kDropFluid, kConvert, kConveyor, kBurn, kPort, kSink, kSpout, kLevel, kFlame, kSun, kCool, kShine, kGate, kSense, kDose, kSight, kLamp, kLampHeat, kRain, kRest, kCopyBlock, kArc, kDrive, kNeutron, kFission })
            BindAll(k);
        SetConstants();
        InitSnap();
        Clear();
    }

    void BindAll(int k)
    {
        cs.SetBuffer(k, "Particles", Particles);
        cs.SetBuffer(k, "ParticlesB", ParticlesB);
        cs.SetBuffer(k, "Latent", Latent);
        cs.SetBuffer(k, "LatentB", LatentB);
        cs.SetBuffer(k, "Densities", Densities);
        cs.SetBuffer(k, "VelOut", VelOut);
        cs.SetBuffer(k, "Pending", Pending);
        cs.SetBuffer(k, "Rank", Rank);
        cs.SetBuffer(k, "PBucket", PBucket);
        cs.SetBuffer(k, "Counters", Counters);
        cs.SetBuffer(k, "DispatchArgs", Args);
        cs.SetBuffer(k, "Mats", Mats);
        cs.SetBuffer(k, "Reactions", Reactions);
        cs.SetBuffer(k, "CellMat", CellMat);
        cs.SetBuffer(k, "CellMatR", CellMat);
        cs.SetBuffer(k, "CellTemp", CellTemp);
        cs.SetBuffer(k, "CellFlags", CellFlags);
        cs.SetBuffer(k, "BucketCount", BucketCount);
        cs.SetBuffer(k, "BucketStart", BucketStart);
        cs.SetBuffer(k, "HeatAccum", HeatAccum);
        cs.SetBuffer(k, "HeatDeltaR", HeatDelta);
        cs.SetBuffer(k, "HeatCellR", HeatCell);
        cs.SetBuffer(k, "HeatCell", HeatCell);
        cs.SetBuffer(k, "HeatTIn", HeatA);
        cs.SetBuffer(k, "HeatTOut", HeatB);
        cs.SetBuffer(k, "HeatDelta", HeatDelta);
        cs.SetBuffer(k, "Wheels", WheelBuf);
        cs.SetBuffer(k, "WheelTorque", WheelTorque);
        cs.SetBuffer(k, "WheelsRW", WheelBuf);
        cs.SetBuffer(k, "WheelTemp", WheelTemp);
        cs.SetBuffer(k, "StatsBuf", StatsBuf);
        cs.SetBuffer(k, "ProbeBuf", ProbeBuf);
        cs.SetBuffer(k, "SkyRaw", SkyRaw);
        cs.SetBuffer(k, "HardTop", HardTop);
        cs.SetBuffer(k, "SkyMax", SkyMax);
        cs.SetBuffer(k, "SkyMaxR", SkyMax);
        cs.SetBuffer(k, "TileMark", TileMark);
        cs.SetBuffer(k, "TileKeep", TileKeep);
        cs.SetBuffer(k, "TileAct", TileAct);
        cs.SetBuffer(k, "ActiveTiles", ActiveTiles);
        cs.SetBuffer(k, "ActiveTilesR", ActiveTiles);
        cs.SetBuffer(k, "TileDispatch", TileArgs);
        cs.SetBuffer(k, "CollectBuf", CollectBuf);
        cs.SetBuffer(k, "AirRho", AirRho);
        cs.SetBuffer(k, "AirRhoB", AirRhoB);
        cs.SetBuffer(k, "AirTB", AirTB);
        cs.SetBuffer(k, "AirP", AirP);
        cs.SetBuffer(k, "AirVel", AirVel);
        cs.SetBuffer(k, "AirVelR", AirVel);
        cs.SetBuffer(k, "AirVelB", AirVelB);
        cs.SetBuffer(k, "AirPart", AirPart);
        cs.SetBuffer(k, "OpBuf", OpBuf);
        cs.SetBuffer(k, "ConvList", ConvList);
        cs.SetBuffer(k, "DropMask", DropMask);
        cs.SetBuffer(k, "CellFlagsR", CellFlags);
        cs.SetBuffer(k, "Flux", Flux);
        cs.SetBuffer(k, "FluxR", Flux);
        cs.SetBuffer(k, "TileFuel", TileFuel);
        cs.SetBuffer(k, "FuelTiles", FuelTiles);
        cs.SetBuffer(k, "FuelTilesR", FuelTiles);
        cs.SetBuffer(k, "FuelDispatch", FuelArgs);
        cs.SetBuffer(k, "ValveMask", ValveMasks);
        cs.SetBuffer(k, "PortList", PortList);
        cs.SetBuffer(k, "PortResult", PortResult);
        cs.SetBuffer(k, "SinkList", SinkList);
        cs.SetBuffer(k, "SinkResult", SinkResult);
        cs.SetBuffer(k, "SinkTiles", SinkTiles);
        cs.SetBuffer(k, "SpoutList", SpoutList);
        cs.SetBuffer(k, "FlameList", FlameList);
        cs.SetBuffer(k, "RayList", RayList);
        cs.SetBuffer(k, "RayResult", RayResult);
        cs.SetBuffer(k, "CoolList", CoolList);
        cs.SetBuffer(k, "CoolResult", CoolResult);
        cs.SetBuffer(k, "ShineList", ShineList);
        cs.SetBuffer(k, "ShineResult", ShineResult);
        cs.SetBuffer(k, "BoltList", BoltList);
        cs.SetBuffer(k, "BoltResult", BoltResult);
        cs.SetBuffer(k, "DriveList", DriveList);
        cs.SetBuffer(k, "DriveResult", DriveResult);
        cs.SetBuffer(k, "SenseList", SenseList);
        cs.SetBuffer(k, "SenseResult", SenseResult);
        cs.SetBuffer(k, "DoseList", DoseList);
        cs.SetBuffer(k, "DoseLeft", DoseLeft);
        cs.SetBuffer(k, "DoseResult", DoseResult);
        cs.SetBuffer(k, "ArcList", ArcList);
        cs.SetBuffer(k, "ArcResult", ArcResult);
        cs.SetBuffer(k, "SpoutResult", SpoutResult);
        cs.SetBuffer(k, "LevelList", LevelList);
        cs.SetBuffer(k, "LevelResult", LevelResult);
        cs.SetBuffer(k, "Reveal", Reveal);
        cs.SetBuffer(k, "LampList", LampList);
        cs.SetBuffer(k, "BlockSum", BlockSum);
        cs.SetBuffer(k, "BlockOut", BlockOut);
        cs.SetBuffer(k, "SkyRawR", SkyRaw);
        cs.SetBuffer(k, "SurfaceR", Surface);
        cs.SetBuffer(k, "HotGroundR", HotGround);
        cs.SetBuffer(k, "AirPartR", AirPart);
        cs.SetBuffer(k, "DensitiesR", Densities);
    }

    void SetConstants()
    {
        float pi = Mathf.PI;
        cs.SetInt("GridW", GridW);
        cs.SetInt("GridH", GridH);
        cs.SetInt("CubesW", CubesW);
        cs.SetInt("CubesH", CubesH);
        cs.SetInt("Capacity", Capacity);
        cs.SetInt("BucketsW", BW);
        cs.SetInt("BucketsH", BH);
        cs.SetInt("TilesW", TilesW);
        cs.SetInt("TilesH", TilesH);
        cs.SetFloat("GasDissipate", 0.5f);   // 1/s at 200+ units above the skyline (none near the chimney)
        cs.SetFloat("InvBucketSize", 1f / BucketSize);
        cs.SetFloat("SmoothingRadius", H);
        cs.SetFloat("K_SpikyPow2", 6f / (pi * Mathf.Pow(H, 4)));
        cs.SetFloat("K_SpikyPow3", 10f / (pi * Mathf.Pow(H, 5)));
        cs.SetFloat("K_DSpikyPow2", 12f / (pi * Mathf.Pow(H, 4)));
        cs.SetFloat("K_DSpikyPow3", 30f / (pi * Mathf.Pow(H, 5)));
        cs.SetFloat("K_Poly6", 4f / (pi * Mathf.Pow(H, 8)));
        // Lague's 2D constants (h = 0.35, g = 12) made dimensionless: rest density ~ 1/h^2,
        // pressure ~ g*h, viscosity ~ h*sqrt(g*h). Gravity stays fixed in world units.
        float s = H / 0.35f;
        cs.SetFloat("TargetDensity", 55f / (s * s));
        cs.SetFloat("PressureMul", 500f / (0.35f * 12f) * H * Gravity * Stiffness);
        cs.SetFloat("NearPressureMul", 18f / (0.35f * 12f) * H * Gravity * 2f);
        cs.SetFloat("ViscosityMul", 0.06f / (0.35f * Mathf.Sqrt(12f * 0.35f)) * H * Mathf.Sqrt(Gravity * H));
        cs.SetFloat("JetSpeed", Mathf.Sqrt(2f * Gravity * HeadLimit * Cube));
        cs.SetFloat("Heft", 1.5f);           // gold dropped from 25 cubes splashes 8 cubes high, water 16; at 0 it was 13 (-flowtest)
        cs.SetFloat("HeftFrom", 15f);        // a fall of a cube. Lower, and it holds up the melt in a furnace: half as much steel, or none (-steeltest)
        cs.SetFloat("WallGrip", 6e-5f);
        cs.SetFloat("ValveRun", 64f);
        cs.SetFloat("SetCold", 600f);
        cs.SetFloat("SetSpeed", 6f);
        cs.SetFloat("GravityY", -Gravity);
        cs.SetFloat("MaxSpeed", 0.5f / Dt);                  // at most half a unit per substep
        cs.SetFloat("ParticleRadius", 0.2f * H);
        cs.SetFloat("ReactDist", 0.8f * H);
        cs.SetFloat("MeltStir", 2f);
        cs.SetFloat("LayerStir", 10f);
        cs.SetFloat("LayerLift", 6f);
        // heat: capacities are per cube volume, a particle carries 1/PartPerCube of its material's.
        // A face between two cubes conducts like one between two unit cells (k * length / distance),
        // while a cube stores 4x the heat, so ConductScale 1 keeps diffusion in world units as before.
        cs.SetFloat("ParticleHeatScale", 1f / PartPerCube);
        cs.SetFloat("PartPerCube", PartPerCube);
        cs.SetFloat("ConductScale", 1f);
        cs.SetFloat("Casing", 0.04f);       // machines of metal: slow to heat through, so they melt from one side ...
        cs.SetFloat("MeltHeat", 4500f);     // ... and cube by cube: a bronze drill in lava loses the first after 16 s and stands for 30 (-melttest)
        cs.SetFloat("CondenseScale", 2f);    // a wall face now touches the particles of a whole cube
        cs.SetFloat("HeatMix", 0.2f);
        cs.SetFloat("AirCap", 0.05f);        // air stores little heat
        cs.SetFloat("AirCond", 0.05f);      // air film at surfaces. At 0.5 a hot block lit wood 15 cubes away (-heattest)
        cs.SetFloat("AirAmbient", 2f);       // open air near the ground: radiation and unresolved small eddies
        cs.SetFloat("AirAmbientHigh", 3f);   // high above the skyline warm air mixes away: plumes fade out
        cs.SetFloat("BoilerGlow", 3f);
        cs.SetFloat("DeepSlow", 0.5f);     // at 0.7 a heap of logs lit at a corner goes out: fuel gives its heat slowly (-heaptest)
        cs.SetFloat("FlameAir", 0.1f);     // more, and one burning log heats a bubble of air that lights all within 15 cubes
        cs.SetFloat("AirRefresh", 0.02f);    // air under a roof / underground: warm pockets stay
        cs.SetFloat("FluidAirScale", 0.5f);
        // air as a gas on the cubes
        cs.SetFloat("AirK", 1600f);          // sound speed 40 cubes/s: pressure evens out quickly, density stays ~1
        cs.SetFloat("AirBuoy", 40f);         // warm air rises (cubes/s^2 per (T - 20) / (T + 273))
        cs.SetFloat("AirDrag", 2.0f);
        cs.SetFloat("AirVisc", 4f);
        cs.SetFloat("AirPartDrag", 20f);     // particles drag the air they move through
        cs.SetFloat("AirMaxV", 30f);
        cs.SetFloat("CalmV", 4f);
        cs.SetFloat("AirOcc", 1f);
        cs.SetFloat("AirEddy", 1.5f);
        cs.SetFloat("SleepT", 1f);
        cs.SetFloat("SleepRho", 0.02f);
        cs.SetFloat("SleepV", 0.5f);
        cs.SetFloat("WheelContact", 1f);
        cs.SetFloat("GasSweep", 0.4f);
        cs.SetFloat("LiquidPush", 0.03f);
        cs.SetFloat("SectorLink", 0.5f);
        cs.SetFloat("PowderRate", 0.6f);
        cs.SetFloat("PowderLiquidRate", 0.25f);
        cs.SetFloat("GasTurbulence", 8f);
        cs.SetFloat("TurbScale", 0.07f);
        cs.SetFloat("GrainFriction", 2f);
        cs.SetFloat("GasExpansion", MaterialDB.GasExpansion);
        cs.SetFloat("ShineHeat", MachineSystem.ShineHeat);
        cs.SetFloat("ShineGrow", MachineSystem.ShineGrow);
        cs.SetFloat("ShineFrom", MachineSystem.ShineFrom);
        cs.SetFloat("ShineBest", MachineSystem.ShineBest);
        cs.SetFloat("WattHeat", MachineSystem.ArcHeat / MachineSystem.ArcWatts);
        cs.SetFloat("CellTakes", MachineSystem.CellTakes);
        cs.SetFloat("CellFull", MachineSystem.CellFull);
        cs.SetFloat("CellDead", MachineSystem.CellDead);
        cs.SetFloat("BeltSpeed", BeltSpeed);
        cs.SetFloat("ConveyorEvery", ConveyorEvery);
        cs.SetFloat("IgniteCap", IgniteCap);
        // a reactor (FissionK): settles near FissionHot * (k - 1) °C, k being the neutrons that each one leaves in cold fuel: 1 in a
        // heap 12 cubes across or in 4 lined with graphite, 2 in 12 lined ones, 2.5 with rods in it as well
        cs.SetFloat("FissionSlow", 2.3f);
        cs.SetFloat("FissionHot", 9000f);
        cs.SetFloat("FissionHeat", FissionHeat);
        cs.SetFloat("FissionRise", 2.5f);
        cs.SetFloat("FissionFall", 0.5f);
        cs.SetInt("BuildFlags", 1);
        cs.SetInt("BrushFlagsVal", 1);
        cs.SetFloat("DeltaTime", Dt);
    }

    void Dispatch(int k, int n) => cs.Dispatch(k, (n + 255) / 256, 1, 1);
    void DispatchParticles(int k) => cs.DispatchIndirect(k, Args, 0);

    /// Burning lamps: bottom left cube and reach (see LampK).
    public const int MaxLamps = 1024, MaxSpots = 4096;         // spots: lamps and the rods of wells, which only show what is around them
    readonly ComputeBuffer LampList = new ComputeBuffer(MaxSpots, 16);
    int lampCount;
    public void SetLamps(Vector4[] lamps, int count, bool now = true)
    {
        lampCount = Mathf.Min(count, MaxSpots);
        if (lampCount > 0) LampList.SetData(lamps, 0, 0, lampCount);
        cs.SetInt("LampCount", lampCount);
        cs.SetFloat("LampCap", LampSystem.HeatCap);
        if (now) sightFrames = Mathf.Max(sightFrames, 90);       // else the bands get there by themselves
    }

    /// Columns the ground radar has opened to the sight (Scans in SightK).
    public const int MaxScans = 12;
    public void SetScans(Vector4[] scans, int count)
    {
        cs.SetInt("ScanCount", count);
        cs.SetVectorArray("Scans", scans);
        sightFrames = Mathf.Max(sightFrames, 90);
    }

    int flameCount, boilerCount;
    /// For the next step: flames of burners first, then what boiling takes from the bottoms of boilers.
    public void SetFlames(List<FlameGpu> list, int burners)
    {
        int n = Mathf.Min(list.Count, MaxFlames);
        flameCount = Mathf.Min(burners, n);
        boilerCount = n - flameCount;
        if (n > 0) FlameList.SetData(list, 0, 0, n);
    }

    /// Mirrors, right now: what each of the rays lights and warms (SunK). `shade`: the cloud that hides the sun, from - to in
    /// units. done, if any: the cube hit + 1, lit columns | material << 8 | temperature << 16; null if it could not be read.
    public void RunRays(List<RayGpu> list, Vector2 shade, Action<Vector2Int[]> done)
    {
        int n = Mathf.Min(list.Count, MaxRays);
        RayList.SetData(list, 0, 0, n);
        cs.SetVector("SunShade", shade);
        cs.Dispatch(kSun, n, 1, 1);
        if (done != null) AsyncGPUReadback.Request(RayResult, n * 8, 0, r => done(r.hasError ? null : r.GetData<Vector2Int>().ToArray()));
    }

    /// Coolers, right now (CoolK). done, if any: temperature of the cold plate, of the hot one, heat moved.
    public void RunCoolers(List<CoolGpu> list, Action<Vector4[]> done)
    {
        int n = Mathf.Min(list.Count, MaxCoolers);
        CoolList.SetData(list, 0, 0, n);
        cs.Dispatch(kCool, n, 1, 1);
        if (done != null) AsyncGPUReadback.Request(CoolResult, n * 16, 0, r => done(r.hasError ? null : r.GetData<Vector4>().ToArray()));
    }

    /// Faces of emitters, right now (ShineK). done, if any: for each row see ShineResult.
    public void RunShines(List<ShineGpu> list, Action<Vector4[]> done)
    {
        int n = Mathf.Min(list.Count, MaxShines);
        ShineList.SetData(list, 0, 0, n);
        cs.Dispatch(kShine, n, 1, 1);
        if (done != null) AsyncGPUReadback.Request(ShineResult, n * 16, 0, r => done(r.hasError ? null : r.GetData<Vector4>().ToArray()));
    }

    /// Electric arcs, right now (ArcK); what they make of a melt around them comes with the next step (HeatApply). done, if any:
    /// the hottest cube each of them touches.
    public void RunArcs(List<ArcGpu> list, Action<float[]> done)
    {
        int n = Mathf.Min(list.Count, MaxArcs);
        cs.SetInt("ArcCount", n);
        if (n == 0) return;
        ArcList.SetData(list, 0, 0, n);
        cs.Dispatch(kArc, n, 1, 1);
        if (done != null) AsyncGPUReadback.Request(ArcResult, n * 4, 0, r => done(r.hasError ? null : r.GetData<float>().ToArray()));
    }

    /// Bolts of gates go one cube on or back, right now (GateK). done: 1 for each that has.
    public void RunBolts(List<BoltGpu> list, Action<uint[]> done)
    {
        int n = Mathf.Min(list.Count, MaxBolts);
        BoltList.SetData(list, 0, 0, n);
        cs.Dispatch(kGate, n, 1, 1);
        skyDirty = true;
        AsyncGPUReadback.Request(BoltResult, n * 4, 0, r => done(r.hasError ? null : r.GetData<uint>().ToArray()));
    }

    /// Drives go one cube on or back or only look at their load, right now (DriveK). done: what became of each.
    public void RunDrives(List<DriveGpu> list, Action<uint[]> done)
    {
        int n = Mathf.Min(list.Count, MaxDrives);
        DriveList.SetData(list, 0, 0, n);
        cs.Dispatch(kDrive, n, 1, 1);
        skyDirty = true;
        if (done != null) AsyncGPUReadback.Request(DriveResult, n * 4, 0, r => done(r.hasError ? null : r.GetData<uint>().ToArray()));
    }

    /// What sensors find at their points, right now (SenseK): temperature, cubes with what they look for.
    [StructLayout(LayoutKind.Sequential)]
    public struct DoseGpu { public int x, y, id, grant, keep; }       // DoseK

    /// Four numbers for each: the way of the belt under it, its material, how many could still pass, how many can now.
    public void RunDoses(List<DoseGpu> list, Action<int[]> done)
    {
        int n = Mathf.Min(list.Count, DoseList.count);
        DoseList.SetData(list, 0, 0, n);
        cs.Dispatch(kDose, n, 1, 1);
        AsyncGPUReadback.Request(DoseResult, n * 16, 0, r => done(r.hasError ? null : r.GetData<int>().ToArray()));
    }

    /// Belts of a world without dosers let everything through, whatever number they carry.
    public void ResetDoses() { var all = new int[DoserSystem.Max + 1]; Array.Fill(all, 1 << 29); DoseLeft.SetData(all); }

    public void RunSenses(List<SenseGpu> list, Action<Vector2[]> done)
    {
        int n = Mathf.Min(list.Count, MaxSenses);
        SenseList.SetData(list, 0, 0, n);
        cs.Dispatch(kSense, n, 1, 1);
        AsyncGPUReadback.Request(SenseResult, n * 8, 0, r => done(r.hasError ? null : r.GetData<Vector2>().ToArray()));
    }

    /// One pass of sight and sky light over a block of cubes.
    void Look(RectInt r)
    {
        r.ClampToBounds(new RectInt(0, 0, CubesW, CubesH));
        if (r.width <= 0 || r.height <= 0) return;
        cs.SetInts("SightBox", r.x, r.y, r.width, r.height);
        Dispatch(kSight, r.width * r.height);
        if (lampCount > 0) cs.Dispatch(kLamp, (lampCount + 63) / 64, 1, 1);
    }
    void Dispatch2D(int k, int w, int h) => cs.Dispatch(k, (w + 7) / 8, (h + 7) / 8, 1);
    void RefreshArgs() => cs.Dispatch(kUpdateArgs, 1, 1, 1);
    void DispatchTiles(int k) => cs.DispatchIndirect(k, TileArgs, 0);

    /// Reads the temperature of the cube under a world point (solid: its own, empty: air + particles) asynchronously.
    public void ReadCellTemp(int x, int y, Action<float> done) =>
        AsyncGPUReadback.Request(CellTemp, 4, ((y / Cube) * CubesW + x / Cube) * 4, r => { if (!r.hasError) done(r.GetData<float>()[0]); });

    /// Autotest: neutrons (x) and power (y) of a row of cubes.
    public void ReadFlux(int cx, int cy, int n, Action<Vector2[]> done) =>
        AsyncGPUReadback.Request(Flux, n * 8, (cy * CubesW + cx) * 8, r => { if (!r.hasError) done(r.GetData<Vector2>().ToArray()); });

    /// Tuning from the command line: shader uniform override (-set Name value).
    public void SetParam(string name, float v) => cs.SetFloat(name, v);

    /// Tuning from the command line: material conductivity override (-matk id value).
    public void SetConductivity(int mat, float k) { MatTable[mat].conductivity = k; Mats.SetData(MatTable); }

    /// Tuning from the command line: any float field of a material (-matf id field value).
    public void SetMatField(int mat, string field, float v)
    {
        var f = typeof(MatProps).GetField(field);
        if (f == null || f.FieldType != typeof(float)) { Debug.LogWarning("no float field " + field); return; }
        object boxed = MatTable[mat];
        f.SetValue(boxed, v);
        MatTable[mat] = (MatProps)boxed;
        Mats.SetData(MatTable);
    }

    // ------------------------------------------------------------ world setup
    public void Clear()
    {
        Counters.SetData(new uint[4]);
        Args.SetData(new uint[] { 0, 1, 1 });
        Dispatch(kReset, Cubes);
        Dispatch(kResetAir, Cubes);
        HotGround.SetData(new uint[CubesW]);
        CoolDown(0f, 0f);
        BucketCount.SetData(new uint[Buckets]);
        BucketStart.SetData(new uint[Buckets]);
        TileMark.SetData(new uint[Tiles]);
        TileKeep.SetData(new uint[Tiles]);
        TileAct.SetData(new uint[Tiles]);
        TileFuel.SetData(new uint[Tiles]);
        Reveal.SetData(new uint[Cubes]);
        SetLamps(null, 0);
        skyDirty = true;
        settle = 4;
        Wheels.List.Clear();
        Wheels.UploadTemps(WheelTemp);
        SimTime = 0;
        AliveParticles = 0;
        waiting.Clear();
        SetOrigin(null, null, null, null);
    }

    public const float HotGroundT = 1100f;      // of the pools of lava: basalt around them melts at 1150 (HOT_GROUND_T)
    float coolPerCube, coolMost;
    /// The temperature the ground has this many cubes down.
    public float GroundTemp(float depth) => 20f - Mathf.Clamp(depth * coolPerCube, 0f, coolMost);

    /// Sets how the ground cools down with depth (degrees per cube, the most of it) and puts every cube at its rest temperature.
    void CoolDown(float perCube, float most)
    {
        coolPerCube = perCube; coolMost = most;
        cs.SetVector("DepthCool", new Vector2(perCube, most));
        cs.SetBuffer(kRest, "HeatTIn", HeatA);
        cs.SetBuffer(kRest, "HeatTOut", HeatB);
        Dispatch(kRest, Cubes);
    }

    /// Evaporation: minutes in which a small puddle at 20 C is gone (0: never), the temperature where it starts, how many
    /// cubes of water halve it (kernel HeatApply, Drying).
    public void SetEvaporation(float puddleMinutes, float fromDegrees, float shallowCubes)
    {
        cs.SetFloat("EvapFrom", Mathf.Min(fromDegrees, AmbientT - 1f));
        cs.SetFloat("EvapDepth", Mathf.Max(0.1f, shallowCubes));
        SetMatField(Mat.Water, nameof(MatProps.evaporate), puddleMinutes > 0f ? PuddleRate / (puddleMinutes * 60f) : 0f);
    }
    /// Around springs water dries up slower: middle, radius squared, how fast (Springs.cs).
    public void SetSprings(Vector4[] auras, int count)
    {
        cs.SetVectorArray("SpringAura", auras);
        cs.SetInt("SpringCount", count);
    }

    const float PuddleRate = 5f;       // measured by -evaptest: the last drops of a puddle of ~25 go after `puddleMinutes`

    /// Loads the world: a material and flags per cube, and the terrain surface (units, per unit column) used for the backdrop.
    public void LoadCells(uint[] cubes, uint[] flags, int[] surface, WorldConfig.Ground ground = null, uint[] hot = null)
    {
        HotGround.SetData(hot ?? new uint[CubesW]);
        CellMat.SetData(cubes);
        CellFlags.SetData(flags);
        Surface.SetData(surface);
        var d = ground ?? WorldConfig.Current.ground;
        SetOrigin(cubes, flags, surface, d);
        CoolDown(1f / Mathf.Max(0.01f, d.cubesPerDegree), Mathf.Max(0f, AmbientT - d.deepDegrees));
        skyDirty = true;
        settle = SettlePasses;
    }

    void SetBrush(Vector2 pos, float radius, int mat, int mode, float heat, int x0, int y0, int w, int h)
    {
        cs.SetVector("BrushPos", pos);
        cs.SetFloat("BrushRadius", radius);
        cs.SetInt("BrushMat", mat);
        cs.SetFloat("BrushTemp", MatTable[mat].spawnTemp);
        cs.SetInt("BrushMode", mode);
        cs.SetFloat("BrushHeat", heat);
        cs.SetInt("BrushMinX", x0);
        cs.SetInt("BrushMinY", y0);
        cs.SetInt("BrushW", w);
        cs.SetInt("BrushH", h);
    }

    /// Brush over the cubes whose centre lies within r of pos; returns the cube region size.
    int SetCircle(Vector2 pos, float r, int mat, int mode, float heat)
    {
        int x0 = Mathf.FloorToInt((pos.x - r) / Cube) - 1, y0 = Mathf.FloorToInt((pos.y - r) / Cube) - 1;
        int size = Mathf.CeilToInt(2f * r / Cube) + 3;
        SetBrush(pos, r, mat, mode, heat, x0, y0, size, size);
        return size;
    }

    /// Paints with any material: solids and powders become cubes, fluids fill empty cubes with particles.
    public void Paint(Vector2 pos, float r, int mat)
    {
        int size = SetCircle(pos, r, mat, 0, 0);
        if (MaterialDB.IsSolid(mat)) { Dispatch2D(kBrushC, size, size); skyDirty = true; }
        else
        {
            Dispatch2D(kSpawn, size, size);
            RefreshArgs();
        }
    }

    /// Collect tool: removes cubes, particles and wheels under the brush; what was removed goes to TakeCollected.
    public void Collect(Vector2 pos, float r)
    {
        int size = SetCircle(pos, r, 0, 1, 0);
        Dispatch2D(kBrushC, size, size);
        DispatchParticles(kBrushP);
        foreach (var w in Wheels.RemoveNear(pos, r)) collected[w.mat] += w.Area / (Cube * Cube);   // a built object: 1:1
        collectPending = skyDirty = true;
    }

    /// Adds what the collect tool picked up (arrives a frame or two late) to the given per-material totals.
    public void TakeCollected(float[] into)
    {
        for (int i = 0; i < Mat.Count; i++) { into[i] += collected[i]; collected[i] = 0; }
    }

    void FlushCollect()
    {
        if (!collectPending) return;
        collectPending = false;
        AsyncGPUReadback.Request(CollectBuf, r =>
        {
            if (r.hasError) return;
            var d = r.GetData<int>();
            for (int i = 1; i < Mat.Count; i++)
            {
                if (MaterialDB.IsSolid(i)) collected[i] += d[i] * MatTable[i].yield + d[Mat.Count + i];   // natural: yield, built: 1
                else if (d[i] != 0) collected[i] += d[i] / PartPerCube;                                  // liquids in cube volumes
            }
        });
        CollectBuf.SetData(ZeroCollect);
    }

    /// degreesPerSecond > 0 heats, < 0 cools.
    public void Heat(Vector2 pos, float r, float degreesPerSecond)
    {
        cs.SetFloat("FrameTime", 1f / 60f);
        int size = SetCircle(pos, r, 0, 2, degreesPerSecond);
        Dispatch2D(kBrushC, size, size);
        DispatchParticles(kBrushP);
    }

    /// Heat tool click: every cube and particle within r of pos gets `heat` of heat (per cube volume), but nothing is
    /// heated above `cap`.
    public void Ignite(Vector2 pos, float r, float cap = IgniteCap, float heat = IgniteHeat)
    {
        cs.SetFloat("IgniteCap", cap);
        int size = SetCircle(pos, r, 0, 4, heat);
        Dispatch2D(kBrushC, size, size);
        DispatchParticles(kBrushP);
    }

    /// Materials valve `id` lets through (bit m = material m).
    public void SetValveMask(int id, ulong mask)
    {
        valveMask[id] = mask;
        ValveMasks.SetData(valveMask, id, id, 1);
    }

    /// Reads the flags of one cube asynchronously.
    public void ReadFlags(int cx, int cy, Action<uint> done)
    {
        if (cx < 0 || cy < 0 || cx >= CubesW || cy >= CubesH) { done(0); return; }
        AsyncGPUReadback.Request(CellFlags, 4, (cy * CubesW + cx) * 4, r => { if (!r.hasError) done(r.GetData<uint>()[0]); });
    }

    /// Tests: cubes of a solid with a temperature of their own.
    public void FillAt(RectInt cubes, int mat, float temp)
    {
        cs.SetInt("BrushFlagsVal", 1);
        SetBrush(cubes.center * Cube, 1e6f, mat, 0, 0, cubes.x, cubes.y, cubes.width, cubes.height);
        cs.SetFloat("BrushTemp", temp);
        Dispatch2D(kBrushC, cubes.width, cubes.height);
        skyDirty = true;
    }

    /// Fills every cube overlapping the rectangle (world units); material 0 clears them.
    /// `temp`: of a liquid, if not the usual; AmbientT: what the place has.
    public void FillRect(RectInt rect, int mat, bool natural = false, float? temp = null)
    {
        cs.SetInt("BrushFlagsVal", natural ? 0 : 1);   // natural: as if generated with the world (minable, not built)
        int x0 = Mathf.FloorToInt(rect.xMin / (float)Cube), y0 = Mathf.FloorToInt(rect.yMin / (float)Cube);
        int x1 = Mathf.CeilToInt(rect.xMax / (float)Cube), y1 = Mathf.CeilToInt(rect.yMax / (float)Cube);
        SetBrush(new Vector2(rect.center.x, rect.center.y), 1e6f, mat, mat == 0 ? 1 : 0, 0, x0, y0, x1 - x0, y1 - y0);
        if (mat == 0 || MaterialDB.IsSolid(mat)) { Dispatch2D(kBrushC, x1 - x0, y1 - y0); skyDirty = true; }
        else
        {
            if (temp != null) cs.SetFloat("BrushTemp", temp.Value);
            Dispatch2D(kSpawn, x1 - x0, y1 - y0);
            RefreshArgs();
        }
        cs.SetInt("BrushFlagsVal", 1);
    }

    /// Build tool: fills the cubes of an n x n tile at cube (cx, cy) whose mask bit (y * n + x, y up) is set,
    /// but only those that are empty, so overlapping shapes cost only the new part. `paid`: what each cube has cost, in
    /// cubes of the material (BuildCatalog.PaidPerCube); 0: as a wall.
    public void BuildShape(int cx, int cy, int n, ulong mask, int mat, int flags = 1, float paid = 0f)
    {
        SetBrush(new Vector2((cx + n * 0.5f) * Cube, (cy + n * 0.5f) * Cube), 1e6f, mat, 3, 0, cx, cy, n, n);
        SetMask(n, mask);
        cs.SetInt("BuildFlags", flags);
        cs.SetFloat("BuildPaid", paid);
        Dispatch2D(kBrushC, n, n);
        skyDirty = true;
    }

    void SetMask(int n, ulong mask)
    {
        cs.SetInt("BuildN", n);
        cs.SetInt("BuildMaskLo", unchecked((int)(uint)mask));
        cs.SetInt("BuildMaskHi", unchecked((int)(uint)(mask >> 32)));
    }

    // ------------------------------------------------------------ player tools and machines
    int TakeSlot()
    {
        for (int k = 0; k < OpSlots; k++)
        {
            int s = (opNext + k) % OpSlots;
            if (opBusy[s]) continue;
            opNext = (s + 1) % OpSlots;
            opBusy[s] = true;
            flight++;
            OpBuf.SetData(ZeroSlot, 0, s * OpStride, OpStride);
            cs.SetInt("OpSlot", s);
            return s;
        }
        return -1;
    }

    void ReadSlot(int s, Action<int[]> done, Action failed = null)
    {
        AsyncGPUReadback.Request(OpBuf, OpStride * 4, s * OpStride * 4, r =>
        {
            opBusy[s] = false;
            flight--;
            if (!r.hasError) done(r.GetData<int>().ToArray());
            else failed?.Invoke();
        });
    }

    void SetBlock(int cx, int cy, int w, int h)
    {
        cs.SetInt("BrushMinX", cx);
        cs.SetInt("BrushMinY", cy);
        cs.SetInt("BrushW", w);
        cs.SetInt("BrushH", h);
    }

    /// Mining: natural cubes of `mat` in the n x n block (n <= 8) at cube (cx, cy) whose mask bit is set crumble into
    /// `loose` (falls by itself).
    public void Crumble(int cx, int cy, int n, ulong mask, int mat, int loose)
    {
        SetBlock(cx, cy, n, n);
        cs.SetInt("ToolMode", 0);
        cs.SetInt("ToolUseMask", 1);
        SetMask(n, mask);
        cs.SetInt("ToolMat", mat);
        cs.SetInt("ToolMat2", loose);
        Dispatch2D(kMine, n, n);
    }

    /// Runs an operation that needs a result slot, now or as soon as one is free (operations keep their order).
    void WhenSlotFree(Func<bool> op) { if (waiting.Count > 0 || !op()) waiting.Add(op); }

    void RunWaiting()
    {
        while (waiting.Count > 0 && waiting[0]()) waiting.RemoveAt(0);
    }

    bool CountedMine(int mode, int cx, int cy, int w, int h, int n, ulong mask, Action<int[]> done)
    {
        int s = TakeSlot();
        if (s < 0) return false;
        SetBlock(cx, cy, w, h);
        cs.SetInt("ToolMode", mode);
        cs.SetInt("ToolUseMask", mask == ulong.MaxValue ? 0 : 1);
        SetMask(n, mask);
        Dispatch2D(kMine, w, h);
        skyDirty = true;
        ReadSlot(s, done);
        return true;
    }

    /// Deconstruct: built cubes of the n x n block (only where the mask bit is set, if a mask is given) are
    /// removed; done(counts): [m] cubes of material m, [Mat.Count + m] conveyor cubes of it. `then` runs right
    /// after the removal is queued (something new can be built in the same place).
    public void Deconstruct(int cx, int cy, int n, Action<int[]> done, ulong mask = ulong.MaxValue, Action then = null) =>
        WhenSlotFree(() =>
        {
            if (!CountedMine(1, cx, cy, n, n, n, mask, done)) return false;
            then?.Invoke();
            return true;
        });

    /// Building site: loose cubes of a w x h block (masked if w = h = 4..8 and a mask is given) are taken out of
    /// the way; done(counts) says what to put somewhere else, `then` runs right after the removal is queued.
    public void ClearLoose(int cx, int cy, int w, int h, ulong mask, Action<int[]> done, Action then) =>
        WhenSlotFree(() =>
        {
            if (!CountedMine(3, cx, cy, w, h, w, mask, done)) return false;
            then();
            return true;
        });

    /// Removes the built cubes of a machine's body (nothing is counted: the caller knows its price).
    public void RemoveBuilt(int cx, int cy, int n, ulong mask)
    {
        SetBlock(cx, cy, n, n);
        cs.SetInt("ToolMode", 4);
        cs.SetInt("ToolUseMask", 1);
        SetMask(n, mask);
        Dispatch2D(kMine, n, n);
        skyDirty = true;
    }

    /// The built cubes of an n x n block all melt at once, at `temp` or a little over their melting point; what cannot melt goes.
    public void MeltDown(int cx, int cy, int n, ulong mask, float temp)
    {
        SetBlock(cx, cy, n, n);
        cs.SetInt("ToolMode", 6);
        cs.SetInt("ToolUseMask", 1);
        SetMask(n, mask);
        cs.SetFloat("ToolTemp", temp);
        Dispatch2D(kMine, n, n);
        skyDirty = true;
    }

    /// Repair: whatever is in the masked cubes of an n x n block and nobody built is removed (also metal that has set
    /// there); done(counts), and `then` runs right after the removal is queued.
    public void ClearPlace(int cx, int cy, int n, ulong mask, Action<int[]> done, Action then) =>
        WhenSlotFree(() =>
        {
            if (!CountedMine(7, cx, cy, n, n, n, mask, done)) return false;
            then();
            return true;
        });

    /// Looks at the cubes of a machine's body in a w x h block (4 x 4 if a mask is given): done(counts) with [m] cubes of
    /// material m, [Mat.Count + m] those of them that burn, [0] the highest temperature and [Mat.Count] the sum of all.
    /// False when no result slot is free.
    public bool CountBuilt(int cx, int cy, int w, int h, Action<int[]> done, ulong mask = ulong.MaxValue)
    {
        int s = TakeSlot();
        if (s < 0) return false;
        SetBlock(cx, cy, w, h);
        cs.SetInt("ToolMode", 5);
        cs.SetInt("ToolUseMask", mask == ulong.MaxValue ? 0 : 1);
        SetMask(w, mask);
        Dispatch2D(kMine, w, h);
        ReadSlot(s, done);
        return true;
    }

    /// Drill: removes every natural cube of the block and reports how many of each material were taken: [m] ordinary
    /// ones, [Mat.Count + m] rich ones. Those stay, except the ones whose bit (y * n + x) is set in `spent`.
    /// Returns false when no result slot is free (try again next frame).
    public bool DrillOut(int cx, int cy, int n, ulong spent, Action<int[]> done)
    {
        int s = TakeSlot();
        if (s < 0) return false;
        SetBlock(cx, cy, n, n);
        cs.SetInt("ToolMode", 2);
        cs.SetInt("ToolUseMask", 0);
        SetMask(n, spent);
        Dispatch2D(kMine, n, n);
        skyDirty = true;
        ReadSlot(s, done);
        return true;
    }

    /// Grab hook: starts a new grab (the hand can take `capacity` more cubes).
    public void GrabBegin(int capacity)
    {
        OpBuf.SetData(ZeroSlot, 0, GrabSlot * OpStride, OpStride);
        grabCap = capacity;
    }
    int grabCap;
    public float GrabHot = 1e9f;        // liquids hotter than this are left alone (PlayerTools)

    /// Takes loose cubes (a liquid: particles) of `mat` within r of pos into the hand; done(count so far this grab,
    /// temperature sum), done(-1, 0) if the result could not be read.
    public void Grab(Vector2 pos, float r, int mat, Action<int, int> done)
    {
        SetCircle(pos, r, 0, 0, 0);
        cs.SetInt("OpSlot", GrabSlot);
        cs.SetInt("ToolMat", mat);
        cs.SetInt("GrabCap", grabCap);
        cs.SetFloat("GrabHot", GrabHot);
        int size = Mathf.CeilToInt(2f * r / Cube) + 3;
        if (MaterialDB.IsLiquid(mat)) DispatchParticles(kGrabFluid);
        else Dispatch2D(kGrab, size, size);
        flight++;
        AsyncGPUReadback.Request(OpBuf, 8, GrabSlot * OpStride * 4, rq =>
        {
            flight--;
            if (rq.hasError) { done(-1, 0); return; }
            var d = rq.GetData<int>();
            done(Mathf.Min(d[0], grabCap), d[1]);
        });
    }

    /// Drops `count` loose cubes of `mat` into free cubes around pos; done(placed).
    public bool Drop(Vector2 pos, int mat, int count, float temp, Action<int> done, float radius = 0f)
    {
        if (count <= 0) return true;
        int s = TakeSlot();
        if (s < 0) return false;
        float r = radius > 0 ? radius : (Mathf.Sqrt(count / Mathf.PI) * 1.4f + 1f) * Cube;
        int size = SetCircle(pos, r, 0, 0, 0);
        cs.SetInt("ToolMat", mat);
        cs.SetFloat("ToolTemp", temp);
        cs.SetInt("DropCount", count);
        Dispatch2D(kDrop, size, size);
        ReadSlot(s, d => done(Mathf.Min(d[0], count)));
        return true;
    }

    /// Lets go of `count` loose cubes of `mat` (a liquid: particles) into the free ones among the listed cubes of a block:
    /// `mask` has a bit for each, row-major. done(placed). False when no result slot is free.
    public bool DropInto(RectInt block, uint[] mask, int mat, int count, float temp, Action<int> done, Action failed = null)
    {
        if (count <= 0) return true;
        int s = TakeSlot();
        if (s < 0) return false;
        bool liquid = MaterialDB.IsLiquid(mat);
        SetBlock(block.x, block.y, block.width, block.height);
        DropMask.SetData(mask, 0, 0, (block.width * block.height + 31) / 32);
        cs.SetInt("DropMasked", 1);
        cs.SetInt("ToolMat", mat);
        cs.SetFloat("ToolTemp", temp);
        cs.SetInt("DropCount", count);
        Dispatch2D(liquid ? kDropFluid : kDrop, block.width, block.height);
        cs.SetInt("DropMasked", 0);
        if (liquid) RefreshArgs();
        ReadSlot(s, d => done(Mathf.Min(d[0], count)), failed);
        return true;
    }

    /// Reads the highest solid cube (loose ones do not count) of every column of cubes, -1 where there is none.
    public void ReadHardTop(Action<int[]> done)
    {
        cs.Dispatch(kHardTop, (CubesW + 63) / 64, 1, 1);
        AsyncGPUReadback.Request(HardTop, r => done(r.hasError ? null : r.GetData<int>().ToArray()));
    }
    public static int TopOf(int v) => v < 0 ? -1 : v & 0xffff;
    public static int TopMat(int v) => v < 0 ? 0 : v >> 16;

    /// Turns the listed cubes (index | material << 24) into the given materials.
    public void ConvertCubes(List<uint> list)
    {
        for (int off = 0; off < list.Count; off += ConvCapacity)
        {
            int n = Mathf.Min(ConvCapacity, list.Count - off);
            ConvList.SetData(list, off, 0, n);
            cs.SetInt("ConvCount", n);
            Dispatch(kConvert, n);
        }
        skyDirty = true;
    }

    /// Growth and felling of trees: turns the listed cubes (index | material << 24, 0 clears) into the given materials,
    /// but only those nobody built whose material is in `mask` (bit 0: empty cubes).
    public void Grow(List<uint> list, ulong mask)
    {
        cs.SetInt("ConvGrow", 1);
        cs.SetInt("ConvMaskLo", unchecked((int)(uint)mask));
        cs.SetInt("ConvMaskHi", unchecked((int)(uint)(mask >> 32)));
        ConvertCubes(list);
        cs.SetInt("ConvGrow", 0);
    }

    /// Puts `count` loose cubes of `mat` into free cubes of a rectangle (a machine's bowl); done(placed). False when no
    /// result slot is free.
    public bool DropIn(RectInt cubes, int mat, int count, float temp, Action<int> done)
    {
        int s = TakeSlot();
        if (s < 0) return false;
        SetBrush(cubes.center * Cube, 1e6f, 0, 0, 0, cubes.x, cubes.y, cubes.width, cubes.height);
        cs.SetInt("ToolMat", mat);
        cs.SetFloat("ToolTemp", temp);
        cs.SetInt("DropCount", count);
        Dispatch2D(kDrop, cubes.width, cubes.height);
        ReadSlot(s, d => done(Mathf.Min(d[0], count)));
        return true;
    }

    /// Reads a w x h block of cubes (at most ReadCubesMax, wholly inside the world): done(materials, flags), row-major, y up.
    /// Only the block itself travels to the CPU; ReadRows brings whole rows of a wide world. `failed`: it could not be read.
    public void ReadBlock(int cx, int cy, int w, int h, Action<uint[], uint[]> done, Action failed = null)
    {
        SetBlock(cx, cy, w, h);
        Dispatch2D(kCopyBlock, w, h);
        AsyncGPUReadback.Request(BlockOut, w * h * 8, 0, r =>
        {
            if (r.hasError) { failed?.Invoke(); return; }
            var d = r.GetData<uint>();
            var mats = new uint[w * h];
            var flags = new uint[w * h];
            for (int i = 0; i < w * h; i++) { mats[i] = d[2 * i]; flags[i] = d[2 * i + 1]; }
            done(mats, flags);
        });
    }

    /// Particles in a rectangle of cubes, by rows of AirPart (tests only: reads whole rows).
    public void CountLiquid(RectInt r, Action<int> done) =>
        AsyncGPUReadback.Request(AirPart, r.height * CubesW * 16, r.y * CubesW * 16, q =>
        {
            if (q.hasError) return;
            var d = q.GetData<Vector4>();
            float n = 0;
            for (int y = 0; y < r.height; y++) for (int x = r.x; x < r.xMax; x++) n += Mathf.Floor(Mathf.Max(d[y * CubesW + x].w, 0f));
            done(Mathf.RoundToInt(n));
        });

    /// Every live particle (tests only: the whole buffer travels).
    public void ReadParticles(Action<ParticleGpu[]> done)
    {
        uint live = 0;
        AsyncGPUReadback.Request(Counters, r => { if (!r.hasError) live = r.GetData<uint>()[0]; });
        AsyncGPUReadback.Request(Particles, r =>
        {
            if (r.hasError) return;
            var d = r.GetData<ParticleGpu>();
            var list = new List<ParticleGpu>();
            for (int i = 0; i < Mathf.Min((int)live, d.Length); i++) if (d[i].mat != 0) list.Add(d[i]);
            done(list.ToArray());
        });
    }

    /// Rain: `count` drops at random over the columns x - half .. x + half, `fall` units above the highest thing there,
    /// carried sideways by `wind` (units/s). Nothing falls while there are more than `limit` particles.
    public void Rain(float x, float half, float wind, float fall, int count, int limit)
    {
        if (count <= 0) return;
        cs.SetVector("RainArea", new Vector4(x, half, wind, fall));
        cs.SetInt("RainCount", count);
        cs.SetInt("RainLimit", limit);
        cs.Dispatch(kRain, (count + 63) / 64, 1, 1);
        RefreshArgs();
    }

    /// Reads rows [y0, y0 + rows) of cubes, full width: materials and flags, row-major, y up.
    public void ReadRows(int y0, int rows, Action<uint[], uint[]> done)
    {
        y0 = Mathf.Clamp(y0, 0, CubesH - 1);
        rows = Mathf.Clamp(rows, 1, CubesH - y0);
        uint[] mats = null, flags = null;
        AsyncGPUReadback.Request(CellMat, rows * CubesW * 4, y0 * CubesW * 4, r =>
        {
            if (r.hasError) return;
            mats = r.GetData<uint>().ToArray();
            if (flags != null) done(mats, flags);
        });
        AsyncGPUReadback.Request(CellFlags, rows * CubesW * 4, y0 * CubesW * 4, r =>
        {
            if (r.hasError) return;
            flags = r.GetData<uint>().ToArray();
            if (mats != null) done(mats, flags);
        });
    }

    /// Same into the caller's arrays (at least rows * CubesW long; the rows must lie inside the world): for what is
    /// read many times a second. done(false) on a read error.
    public void ReadRows(int y0, int rows, uint[] mats, uint[] flags, Action<bool> done)
    {
        int left = 2;
        bool ok = true;
        void Get(ComputeBuffer src, uint[] dst) => AsyncGPUReadback.Request(src, rows * CubesW * 4, y0 * CubesW * 4, r =>
        {
            if (r.hasError) ok = false;
            else Unity.Collections.NativeArray<uint>.Copy(r.GetData<uint>(), 0, dst, 0, rows * CubesW);
            if (--left == 0) done(ok);
        });
        Get(CellMat, mats);
        Get(CellFlags, flags);
    }

    /// Reads the materials of an n x n block of cubes at (cx, cy) asynchronously (row by row, y up).
    /// Cubes outside the world read as stone (cannot be built on).
    public void ReadCubes(int cx, int cy, int n, Action<int, uint[]> rowDone) => ReadCubes(cx, cy, n, n, rowDone);

    /// Same for a w x h block.
    public void ReadCubes(int cx, int cy, int w, int h, Action<int, uint[]> rowDone)
    {
        for (int r = 0; r < h; r++)
        {
            int y = cy + r, row = r;
            if (y < 0 || y >= CubesH || cx < 0 || cx + w > CubesW)
            {
                var solid = new uint[w];
                for (int i = 0; i < w; i++) solid[i] = Mat.Stone;
                rowDone(row, solid);
                continue;
            }
            AsyncGPUReadback.Request(CellMat, w * 4, (y * CubesW + cx) * 4, rq => { if (!rq.hasError) rowDone(row, rq.GetData<uint>().ToArray()); });
        }
    }

    /// Materials and flags of an n x n build tile (y up); done(null, null) if it is not wholly inside the world
    /// or could not be read.
    public void ReadTile(int cx, int cy, int n, Action<uint[], uint[]> done)
    {
        if (cx < 0 || cy < 0 || cx + n > CubesW || cy + n > CubesH) { done(null, null); return; }
        var mats = new uint[n * n];
        var flags = new uint[n * n];
        int left = 2 * n;
        bool failed = false;
        void Row(ComputeBuffer src, uint[] dst, int r) =>
            AsyncGPUReadback.Request(src, n * 4, ((cy + r) * CubesW + cx) * 4, rq =>
            {
                if (rq.hasError) failed = true; else Unity.Collections.NativeArray<uint>.Copy(rq.GetData<uint>(), 0, dst, r * n, n);
                if (--left == 0) { if (failed) done(null, null); else done(mats, flags); }
            });
        for (int r = 0; r < n; r++) { Row(CellMat, mats, r); Row(CellFlags, flags, r); }
    }

    /// Machine ports: one PortK pass over `count` entries; done(result per entry) or done(null) on a read error.
    public void RunPorts(PortGpu[] entries, int count, Action<uint[]> done)
    {
        count = Mathf.Min(count, MaxPorts);
        PortList.SetData(entries, 0, 0, count);
        cs.SetInt("PortCount", count);
        cs.Dispatch(kPort, (count + 63) / 64, 1, 1);
        flight++;
        AsyncGPUReadback.Request(PortResult, count * 4, 0, r => { flight--; done(r.hasError ? null : r.GetData<uint>().ToArray()); });
    }

    /// Takes liquid particles out of `count` intakes; done(SinkStride numbers for each, see SinkResult) or done(null) on a
    /// read error. An intake without room only looks.
    public void RunSinks(SinkGpu[] entries, int count, Action<int[]> done)
    {
        count = Mathf.Min(count, MaxSinks);
        SinkList.SetData(entries, 0, 0, count);
        SinkResult.SetData(ZeroSinks, 0, 0, count * SinkStride);
        PlaceSinks(entries, count);
        cs.SetInt("SinkCount", count);
        DispatchParticles(kSink);
        flight++;
        AsyncGPUReadback.Request(SinkResult, count * SinkStride * 4, 0, r => { flight--; done(r.hasError ? null : r.GetData<int>().ToArray()); });
    }
    static readonly int[] ZeroSinks = new int[MaxSinks * SinkStride];

    // which intakes reach into which tile: sent only when one of them moves
    ulong[] sinkTiles;
    long sinkPlace;

    void PlaceSinks(SinkGpu[] entries, int count)
    {
        long h = count;
        for (int i = 0; i < count; i++) h = h * 1000003 + ((entries[i].x0 * 4099L + entries[i].y0) * 4099L + entries[i].x1) * 4099L + entries[i].y1;
        if (sinkTiles != null && h == sinkPlace) return;
        sinkPlace = h;
        if (sinkTiles == null) sinkTiles = new ulong[TilesW * TilesH]; else Array.Clear(sinkTiles, 0, sinkTiles.Length);
        for (int i = 0; i < count; i++)
        {
            var e = entries[i];
            for (int y = Mathf.Max(0, e.y0 / Tile); y <= Mathf.Min(TilesH - 1, e.y1 / Tile); y++)
            for (int x = Mathf.Max(0, e.x0 / Tile); x <= Mathf.Min(TilesW - 1, e.x1 / Tile); x++) sinkTiles[y * TilesW + x] |= 1ul << i;
        }
        SinkTiles.SetData(sinkTiles);
    }

    /// Pipes let liquid out: done(how many particles found room, per outlet) or done(null) on a read error.
    public void RunSpouts(SpoutGpu[] entries, int count, Action<uint[]> done)
    {
        count = Mathf.Min(count, MaxSpouts);
        SpoutList.SetData(entries, 0, 0, count);
        cs.Dispatch(kSpout, count, 1, 1);
        RefreshArgs();
        flight++;
        AsyncGPUReadback.Request(SpoutResult, count * 4, 0, r => { flight--; done(r.hasError ? null : r.GetData<uint>().ToArray()); });
    }

    /// How high the liquid stands around free ends of pipes: done(surface, 1 wet / 0 dry / -1 walled in) or done(null).
    public const int LevelSkin = 65536;     // added to x of a point: only how hot the liquid is there (LEVEL_SKIN)
    struct Vector4Int { public int x, y, z, w; public Vector4Int(int x, int y, int z, int w) { this.x = x; this.y = y; this.z = z; this.w = w; } }
    readonly Vector4Int[] levels = new Vector4Int[MaxLevels];
    public void RunLevels(List<(Vector2Int at, ulong gases)> at, Action<Vector4[]> done)
    {
        int n = Mathf.Min(at.Count, MaxLevels);
        for (int i = 0; i < n; i++) levels[i] = new Vector4Int(at[i].at.x, at[i].at.y, (int)(uint)at[i].gases, (int)(uint)(at[i].gases >> 32));
        LevelList.SetData(levels, 0, 0, n);
        cs.Dispatch(kLevel, n, 1, 1);
        AsyncGPUReadback.Request(LevelResult, n * 16, 0, r => done(r.hasError ? null : r.GetData<Vector4>().ToArray()));
    }

    /// A cube shows this much of itself at least (0..1, SeenBy in SimCommon.hlsl), else it is hidden.
    public const float SeenLeast = 0.02f;
    public static bool IsSeen(uint sight) => Seen(sight) >= SeenLeast;
    static float Seen(uint s) => Mathf.Max(Smooth(((s >> 10) & 1023u) / 25f / 20f), Smooth((s & 1023u) / 40f / 5f));
    static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

    /// Tests: the packed light of a row of cubes (PackSight in SimCommon.hlsl).
    public void ReadSight(int cx, int cy, int n, Action<uint[]> done) =>
        AsyncGPUReadback.Request(Reveal, n * 4, (cy * CubesW + cx) * 4, r => { if (!r.hasError) done(r.GetData<uint>().ToArray()); });
    public static float DayLeft(uint s) => ((s >> 10) & 1023u) / 25f;
    public static float LampLeft(uint s) => (s & 1023u) / 40f;

    /// Reads what light reaches a cube (see SightK): done(true) if the player can see it.
    public void ReadSeen(int cx, int cy, Action<bool> done)
    {
        if (cx < 0 || cy < 0 || cx >= CubesW || cy >= CubesH) { done(false); return; }
        AsyncGPUReadback.Request(Reveal, 4, (cy * CubesW + cx) * 4, r => done(!r.hasError && Seen(r.GetData<uint>()[0]) >= SeenLeast));
    }

    // ------------------------------------------------------------ dynamic objects
    readonly List<WheelSystem.Wheel> breaking = new List<WheelSystem.Wheel>();

    public Action<WheelSystem.Wheel> WheelMelted = _ => { };

    void UpdateWheels()
    {
        // a wheel whose hottest sector passed its material's melting point breaks as a whole (no free result slot: next frame)
        for (int i = breaking.Count - 1; i >= 0; i--)
        {
            var w = breaking[i];
            bool there = Wheels.List.Contains(w);
            if (there && !PourWheel(w)) continue;
            if (there) WheelMelted(w);
            Wheels.Remove(w);
            breaking.RemoveAt(i);
        }
        if (Wheels.TempsDirty) Wheels.UploadTemps(WheelTemp);
        if (Wheels.Count == 0) return;
        cs.SetInt("WheelCount", Wheels.Count);
        cs.Dispatch(kWheelHeat, 1, 1, 1);
        int version = Wheels.Version;
        AsyncGPUReadback.Request(WheelTemp, r =>
        {
            if (r.hasError) return;
            Wheels.ReadTemps(r.GetData<float>(), version);
            if (version != Wheels.Version) return;
            foreach (var w in Wheels.List)
                if (MatTable[w.mat].hotTo != 0 && w.MaxTemp > MatTable[w.mat].hotT && !breaking.Contains(w)) breaking.Add(w);
        });
    }

    /// A wheel runs out: as much melt as was paid for it, along the blades; what finds no room there (steam, water)
    /// anywhere within its reach.
    bool PourWheel(WheelSystem.Wheel w)
    {
        var m = MatTable[w.mat];
        int R = Mathf.CeilToInt(w.radius / Cube) + 1, side = 2 * R + 1;
        var block = new RectInt(Mathf.FloorToInt(w.center.x / Cube) - R, Mathf.FloorToInt(w.center.y / Cube) - R, side, side);
        uint[] Cells(bool all)
        {
            var mask = new uint[(side * side + 31) / 32];
            for (int k = 0; k < side * side; k++)
            {
                var d = new Vector2(block.x + k % side + 0.5f, block.y + k / side + 0.5f) * Cube - w.center;
                bool on = d.magnitude < (all ? w.radius : w.hub);
                for (int b = 0; b < w.blades && !on && d.magnitude < w.radius; b++)
                {
                    float a = w.angle + b * Mathf.PI * 2f / w.blades;
                    var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    on = Vector2.Dot(d, dir) > 0f && Mathf.Abs(d.x * dir.y - d.y * dir.x) < 0.5f * Cube;
                }
                if (on) mask[k >> 5] |= 1u << (k & 31);
            }
            return mask;
        }
        int parts = Mathf.RoundToInt(BuildCatalog.CubePrice(w.Area / (Cube * Cube)) * PartPerCube);
        float temp = m.hotT + 40f;          // MELT_OVER
        return DropInto(block, Cells(false), m.hotTo, parts, temp, put => { if (put < parts) DropInto(block, Cells(true), m.hotTo, parts - put, temp, _ => { }); });
    }

    // ------------------------------------------------------------ simulation
    public void Step(bool paused)
    {
        frame++;
        cs.SetInt("FrameSeed", frame * 7919);
        FlushCollect();
        RunWaiting();
        if (skyDirty || frame % 16 == 0)      // skyline: column scans are slow on a tall world
        {
            if (skyDirty) sightFrames = 300;
            skyDirty = false;
            cs.Dispatch(kSkyRaw, (GridW + 63) / 64, 1, 1);
            cs.Dispatch(kSkyMax, (GridW + 63) / 64, 1, 1);
        }
        // after the skyline: with a stale one every cave counts as open air. Once a frame, whatever the speed of the game:
        // an eighth of the world, and for a while after an edit what is on the screen
        for (; settle > 0; settle--) Look(new RectInt(0, 0, CubesW, CubesH));
        if (sightFrame != Time.frameCount)
        {
            sightFrame = Time.frameCount;
            const int band = CubesH / SightBands;
            Look(new RectInt(0, sightBand++ % SightBands * band, CubesW, band));
            if (sightFrames-- > 0) Look(View);
            // the shadow of what moved last would go on creeping in a pause: it gets where it is going within a few frames
            if (paused && !stood) stillFrames = 6;
            stood = paused;
            if (!paused) stillFrames = 0;
            for (int k = 0; k < 40 && stillFrames > 0; k++) Look(View);
            if (stillFrames > 0) stillFrames--;
        }
        GpuTimer.Mark("Sight");
        if (Wheels.StateDirty) Wheels.Upload(WheelBuf, MatTable);
        if (paused) return;

        cs.SetFloat("DeltaTime", Dt);
        cs.SetFloat("SimTime", SimTime);
        cs.SetInt("WheelCount", Wheels.Count);
        cs.SetFloat("WheelMass", Wheels.MassScale);
        cs.SetFloat("WheelFriction", Wheels.Friction);
        cs.SetFloat("WheelStatic", Wheels.StaticFriction);
        cs.SetVectorArray("WheelLoad", Wheels.Loads);
        for (int s = 0; s < Substeps; s++)
        {
            // sort + compact live particles by bucket (keeps neighbour reads contiguous)
            Dispatch(kClearB, Buckets);
            DispatchParticles(kExt);
            cs.Dispatch(kScanB, 256, 1, 1);
            cs.Dispatch(kScanT, 1, 1, 1);
            cs.Dispatch(kScanA, 256, 1, 1);
            DispatchParticles(kScatter);
            cs.Dispatch(kFinalize, 1, 1, 1);
            DispatchParticles(kCopyBack);
            GpuTimer.Mark("Sort");
            DispatchParticles(kDens); GpuTimer.Mark("Density");
            DispatchParticles(kForces); GpuTimer.Mark("Forces");
            DispatchParticles(kInteg); GpuTimer.Mark("Integrate");
            if (Wheels.Count > 0) cs.Dispatch(kWheel, 1, 1, 1);
        }
        if (Wheels.Count > 0)
        {
            int version = Wheels.Version;
            AsyncGPUReadback.Request(WheelBuf, r => { if (!r.hasError) Wheels.ReadState(r.GetData<WheelSystem.WheelGpu>(), version); });
        }

        float frameTime = Substeps * Dt;
        SimTime += frameTime;
        cs.SetFloat("FrameTime", frameTime);
        cs.SetFloat("HeatDt", frameTime * HeatSpeed / HeatIterations);
        // heat and air run only on active tiles: particles, anything away from ambient, moving air, and neighbours
        if (lampCount > 0) cs.Dispatch(kLampHeat, (lampCount + 63) / 64, 1, 1);
        cs.Dispatch(kTileReset, 1, 1, 1);
        DispatchParticles(kHDep);
        cs.Dispatch(kTileBuild, (Tiles + 63) / 64, 1, 1);
        cs.Dispatch(kTileArgs, 1, 1, 1);
        cs.SetBuffer(kHInit, "HeatTIn", HeatA);
        DispatchTiles(kHInit);
        ComputeBuffer a = HeatA, b = HeatB;
        for (int i = 0; i < HeatIterations; i++)
        {
            cs.SetBuffer(kHDiff, "HeatTIn", a);
            cs.SetBuffer(kHDiff, "HeatTOut", b);
            DispatchTiles(kHDiff);
            (a, b) = (b, a);
        }
        cs.SetBuffer(kHFin, "HeatTIn", a);
        DispatchTiles(kHFin);
        GpuTimer.Mark("Heat");
        cs.SetFloat("AirDt", frameTime / AirSubsteps);
        for (int i = 0; i < AirSubsteps; i++)
        {
            DispatchTiles(kAirP);
            DispatchTiles(kAirV);
            DispatchTiles(kAirA);
            DispatchTiles(kAirC);
        }
        DispatchTiles(kAirF);
        GpuTimer.Mark("Air");
        DispatchParticles(kHApply);
        DispatchTiles(kMelt);
        DispatchTiles(kBurn);
        // nothing to do where there is no fuel. A world just loaded has its power but no neutrons yet
        for (int s = neutronsNew-- > 0 ? 40 : 2; s > 0; s--)
            for (int turn = 0; turn < 2; turn++) { cs.SetInt("NeutronTurn", turn); cs.DispatchIndirect(kNeutron, FuelArgs, 0); }
        neutronsNew = Mathf.Max(neutronsNew, 0);
        cs.SetFloat("FissionLife", FissionLife * (Upgrades.Now?.FuelLife ?? 1f));
        cs.DispatchIndirect(kFission, FuelArgs, 0);
        if (flameCount > 0) { cs.SetInt("FlameFrom", 0); cs.Dispatch(kFlame, flameCount, 1, 1); }
        if (boilerCount > 0) { cs.SetInt("FlameFrom", flameCount); cs.Dispatch(kFlame, boilerCount, 1, 1); }
        flameCount = boilerCount = 0;
        for (int p = 0; p < 2; p++)        // powders: both row parities, slide direction alternates per frame
        {
            cs.SetInt("PowderPass", p | ((frame & 1) << 1));
            DispatchTiles(kPowder);
        }
        cs.SetInt("PowderPass", 4 | (frame & 1) | (frame & 2));      // and what floats up: one of the two halves a frame
        DispatchTiles(kPowder);
        // conveyors: each belt picks its own steps by its speed; the frames between only keep loaded belts awake
        cs.SetInt("ConveyorFrame", frame % ConveyorWrap);
        DispatchTiles(kConveyor);
        UpdateWheels();
        RefreshArgs();
        GpuTimer.Mark("Phase+Objects");
    }

    public void RequestStats()
    {
        DispatchParticles(kStatsP);
        Dispatch(kStatsC, Cubes);
        AsyncGPUReadback.Request(StatsBuf, r =>
        {
            if (r.hasError) return;
            var d = r.GetData<int>();
            int alive = 0;
            for (int i = 0; i < Mat.Count; i++)
            {
                MatCount[i] = d[i];
                MatMaxT[i] = d[Mat.Count + i];
                if (!MaterialDB.IsSolid(i) && i != 0) alive += d[i];
            }
            AliveParticles = alive;
            ActiveTileCount = d[2 * Mat.Count];
            BadTemp = d[2 * Mat.Count + 1];
            BadAir = d[2 * Mat.Count + 2];
            Fission = d[2 * Mat.Count + 3] * 0.01f;
            Burning.Clear(); Afloat.Clear(); HotFuel.Clear(); Melting.Clear();
            for (int z = 0, i = 2 * Mat.Count + 4; z < ZonesW * ZonesH; z++, i += 5 * ZoneKinds)
                for (int what = 0; what < ZoneKinds; what++)
                {
                    int b = i + 5 * what;
                    if (d[b] <= 0) continue;
                    int x = z % ZonesW * Zone, y = z / ZonesW * Zone;
                    (what == 0 ? Burning : what == 1 ? Afloat : what == 2 ? HotFuel : Melting).Add(new Spot { zone = z, count = d[b], box = new RectInt(x + d[b + 1], y + d[b + 2], d[b + 3] - d[b + 1] + 1, d[b + 4] - d[b + 2] + 1) });
                }
            StatsRead++;
        });
        StatsBuf.SetData(StatsInit);        // now, not before the next look: MeltCells counts into it all the time
    }

    public void RequestProbe(Vector2 world)
    {
        cs.SetVector("ProbePos", world);
        cs.Dispatch(kProbe, 1, 1, 1);
        AsyncGPUReadback.Request(ProbeBuf, r =>
        {
            if (r.hasError) return;
            var d = r.GetData<float>();
            for (int i = 0; i < ProbeData.Length; i++) ProbeData[i] = d[i];
            ProbeAt = world;
        });
    }

    public void Dispose()
    {
        foreach (var b in allBuffers) b?.Release();
        DisposeSnap();
    }
}
