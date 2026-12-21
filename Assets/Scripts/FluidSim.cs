using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

/// Owns all GPU simulation state and dispatches FluidSim.compute.
/// Hybrid model: liquids, steam and grains are SPH particles living in world units; solids, powders,
/// heat and air live on a grid of cubes (Cube x Cube units). Particles and cubes exchange heat, air is
/// displaced and dragged by particles and carries them in turn.
public class FluidSim : IDisposable
{
    public const int GridW = 2560, GridH = 2880;                          // world size in units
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
    const int HeatChannels = 8;

    readonly ComputeShader cs;
    public readonly MatProps[] MatTable;
    public readonly WheelSystem Wheels = new WheelSystem();

    public ComputeBuffer Particles, ParticlesB, Latent, LatentB, Densities, VelOut, Pending, Rank, PBucket,
        Counters, Args, Mats, Reactions, CellMat, CellTemp, CellFlags, BucketCount, BucketStart, HeatAccum, HeatCell,
        HeatA, HeatB, HeatDelta, WheelBuf, WheelTorque, WheelTemp, StatsBuf, ProbeBuf, SkyRaw, SkyMax,
        TileMark, TileKeep, TileAct, ActiveTiles, TileArgs, CollectBuf, Surface,
        AirRho, AirRhoB, AirTB, AirP, AirVel, AirVelB, AirPart, OpBuf, ConvList, ValveMasks;
    ComputeBuffer[] allBuffers;

    readonly int kClearB, kExt, kScan, kScatter, kFinalize, kCopyBack, kDens, kForces, kInteg, kUpdateArgs,
        kHDep, kHInit, kHDiff, kHFin, kHApply, kMelt, kBrushC, kBrushP, kSpawn,
        kStatsP, kStatsC, kProbe, kSkyRaw, kSkyMax, kReset, kResetAir, kTileReset, kTileBuild, kTileArgs,
        kAirP, kAirV, kAirA, kAirC, kAirF, kPowder, kWheelHeat, kMine, kGrab, kDrop, kConvert, kConveyor, kBurn;

    /// Valves: their cubes carry the valve id (CellFlags bits 16..23); ValveMasks[id] = materials let through.
    public const int MaxValves = 256;
    readonly uint[] valveMask = new uint[MaxValves];

    /// Heat tool: heat one click gives per cube volume, and the temperature it stops at (enough to light wood,
    /// not coal; a heat tool is no way to run a boiler).
    public const float IgniteHeat = 60f, IgniteCap = 350f;

    /// OpBuf: OpSlots slots of Mat.Count counters for operations whose result the CPU reads back
    /// (drill digs, drops); the last slot belongs to the grab hook.
    const int OpSlots = 16, GrabSlot = OpSlots;
    const int ConvCapacity = 1 << 16;
    readonly bool[] opBusy = new bool[OpSlots];
    int opNext;
    static readonly int[] ZeroSlot = new int[Mat.Count];

    /// Conveyor belts: a loose cube on a belt moves one cube every ConveyorEvery frames (even and odd columns
    /// take turns, so a lone cube runs at 60 / ConveyorEvery cubes/s), liquids are dragged at BeltSpeed.
    public const int ConveyorEvery = 10;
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
    public readonly float[] ProbeData = new float[4];
    public int AliveParticles;
    public int ActiveTileCount;
    public int BadTemp, BadAir;      // NaN/inf counters (diagnostics)

    /// Collected by the collect tool since the last call to TakeCollected (inventory units).
    readonly float[] collected = new float[Mat.Count];
    readonly float[] buildRefund = new float[Mat.Count];   // estimates already taken by the caller, returned with the exact count
    bool collectPending, skyDirty = true;
    static readonly int[] ZeroCollect = new int[2 * Mat.Count];

    static readonly int[] Zero8 = new int[8];
    static readonly int[] StatsInit = BuildStatsInit();

    static int[] BuildStatsInit()
    {
        var a = new int[2 * Mat.Count + 4];
        for (int i = Mat.Count; i < 2 * Mat.Count; i++) a[i] = -100000;
        return a;
    }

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
        StatsBuf = new ComputeBuffer(2 * Mat.Count + 4, 4);
        ProbeBuf = new ComputeBuffer(4, 4);
        SkyRaw = new ComputeBuffer(GridW, 4);
        SkyMax = new ComputeBuffer(GridW, 4);
        TileMark = new ComputeBuffer(Tiles, 4);
        TileKeep = new ComputeBuffer(Tiles, 4);
        TileAct = new ComputeBuffer(Tiles, 4);
        ActiveTiles = new ComputeBuffer(Tiles, 4);
        TileArgs = new ComputeBuffer(3, 4, ComputeBufferType.IndirectArguments);
        CollectBuf = new ComputeBuffer(2 * Mat.Count, 4);
        Surface = new ComputeBuffer(GridW, 4);
        AirRho = new ComputeBuffer(Cubes, 4);
        AirRhoB = new ComputeBuffer(Cubes, 4);
        AirTB = new ComputeBuffer(Cubes, 4);
        AirP = new ComputeBuffer(Cubes, 4);
        AirVel = new ComputeBuffer(Cubes, 8);
        AirVelB = new ComputeBuffer(Cubes, 8);
        AirPart = new ComputeBuffer(Cubes, 16);
        OpBuf = new ComputeBuffer((OpSlots + 1) * Mat.Count, 4);
        ConvList = new ComputeBuffer(ConvCapacity, 4);
        ValveMasks = new ComputeBuffer(MaxValves, 4);
        ValveMasks.SetData(valveMask);
        allBuffers = new[] { Particles, ParticlesB, Latent, LatentB, Densities, VelOut, Pending, Rank, PBucket,
            Counters, Args, Mats, Reactions, CellMat, CellTemp, CellFlags, BucketCount, BucketStart, HeatAccum, HeatCell,
            HeatA, HeatB, HeatDelta, WheelBuf, WheelTorque, WheelTemp, StatsBuf, ProbeBuf, SkyRaw, SkyMax,
            TileMark, TileKeep, TileAct, ActiveTiles, TileArgs, CollectBuf, Surface,
            AirRho, AirRhoB, AirTB, AirP, AirVel, AirVelB, AirPart, OpBuf, ConvList, ValveMasks };
        OpBuf.SetData(new int[(OpSlots + 1) * Mat.Count]);

        Mats.SetData(MatTable);
        Reactions.SetData(MaterialDB.BuildReactions());
        WheelTorque.SetData(Zero8);
        CollectBuf.SetData(ZeroCollect);
        TileArgs.SetData(new uint[] { 0, 1, 1 });
        Surface.SetData(new int[GridW]);
        Wheels.UploadTemps(WheelTemp);

        kClearB = cs.FindKernel("ClearBuckets");
        kExt = cs.FindKernel("ExternalForces");
        kScan = cs.FindKernel("ScanBuckets");
        kScatter = cs.FindKernel("Scatter");
        kFinalize = cs.FindKernel("FinalizeCount");
        kCopyBack = cs.FindKernel("CopyBack");
        kDens = cs.FindKernel("CalcDensity");
        kForces = cs.FindKernel("CalcForces");
        kInteg = cs.FindKernel("Integrate");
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
        kConvert = cs.FindKernel("ConvertListK");
        kConveyor = cs.FindKernel("ConveyorK");
        kBurn = cs.FindKernel("BurnK");

        foreach (int k in new[] { kClearB, kExt, kScan, kScatter, kFinalize, kCopyBack, kDens, kForces, kInteg,
                     kUpdateArgs, kHDep, kHInit, kHDiff, kHFin, kHApply, kMelt, kBrushC, kBrushP, kSpawn,
                     kStatsP, kStatsC, kProbe, kSkyRaw, kSkyMax, kReset, kResetAir, kTileReset, kTileBuild, kTileArgs,
                     kAirP, kAirV, kAirA, kAirC, kAirF, kPowder, kWheelHeat, kMine, kGrab, kDrop, kConvert, kConveyor, kBurn })
            BindAll(k);
        SetConstants();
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
        cs.SetBuffer(k, "WheelTemp", WheelTemp);
        cs.SetBuffer(k, "StatsBuf", StatsBuf);
        cs.SetBuffer(k, "ProbeBuf", ProbeBuf);
        cs.SetBuffer(k, "SkyRaw", SkyRaw);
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
        cs.SetBuffer(k, "CellFlagsR", CellFlags);
        cs.SetBuffer(k, "ValveMask", ValveMasks);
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
        cs.SetFloat("GravityY", -Gravity);
        cs.SetFloat("MaxSpeed", 0.5f / Dt);                  // at most half a unit per substep
        cs.SetFloat("ParticleRadius", 0.2f * H);
        cs.SetFloat("ReactDist", 0.8f * H);
        // heat: capacities are per cube volume, a particle carries 1/PartPerCube of its material's.
        // A face between two cubes conducts like one between two unit cells (k * length / distance),
        // while a cube stores 4x the heat, so ConductScale 1 keeps diffusion in world units as before.
        cs.SetFloat("ParticleHeatScale", 1f / PartPerCube);
        cs.SetFloat("PartPerCube", PartPerCube);
        cs.SetFloat("ConductScale", 1f);
        cs.SetFloat("CondenseScale", 2f);    // a wall face now touches the particles of a whole cube
        cs.SetFloat("HeatMix", 0.2f);
        cs.SetFloat("AirCap", 0.05f);        // air stores little heat
        cs.SetFloat("AirCond", 0.5f);       // air film at surfaces: a hot block in the open cools in ~half a minute
        cs.SetFloat("AirAmbient", 0.5f);     // open air near the ground: radiation and unresolved small eddies
        cs.SetFloat("AirAmbientHigh", 3f);   // high above the skyline warm air mixes away: plumes fade out
        cs.SetFloat("AirRefresh", 0.02f);    // air under a roof / underground: warm pockets stay
        cs.SetFloat("FluidAirScale", 0.5f);
        // air as a gas on the cubes
        cs.SetFloat("AirK", 1600f);          // sound speed 40 cubes/s: pressure evens out quickly, density stays ~1
        cs.SetFloat("AirBuoy", 40f);         // warm air rises (cubes/s^2 per (T - 20) / (T + 273))
        cs.SetFloat("AirDrag", 2.0f);
        cs.SetFloat("AirVisc", 4f);
        cs.SetFloat("AirPartDrag", 20f);     // particles drag the air they move through
        cs.SetFloat("AirMaxV", 30f);
        cs.SetFloat("AirOcc", 1f);
        cs.SetFloat("AirEddy", 1.5f);
        cs.SetFloat("SleepT", 1f);
        cs.SetFloat("SleepRho", 0.02f);
        cs.SetFloat("SleepV", 0.5f);
        cs.SetFloat("WheelContact", 1f);
        cs.SetFloat("GasSweep", 0.4f);
        cs.SetFloat("SectorLink", 0.5f);
        cs.SetFloat("PowderRate", 0.6f);
        cs.SetFloat("PowderLiquidRate", 0.08f);
        cs.SetFloat("GasTurbulence", 8f);
        cs.SetFloat("TurbScale", 0.07f);
        cs.SetFloat("GrainFriction", 2f);
        cs.SetFloat("GasExpansion", 8f);   // 1 boiled liquid particle -> 8 gas particles (real water ~1700x)
        cs.SetFloat("BeltSpeed", BeltSpeed);
        cs.SetFloat("IgniteCap", IgniteCap);
        cs.SetInt("BuildFlags", 1);
        cs.SetInt("BrushFlagsVal", 1);
        cs.SetFloat("DeltaTime", Dt);
    }

    void Dispatch(int k, int n) => cs.Dispatch(k, (n + 255) / 256, 1, 1);
    void DispatchParticles(int k) => cs.DispatchIndirect(k, Args, 0);
    void Dispatch2D(int k, int w, int h) => cs.Dispatch(k, (w + 7) / 8, (h + 7) / 8, 1);
    void RefreshArgs() => cs.Dispatch(kUpdateArgs, 1, 1, 1);
    void DispatchTiles(int k) => cs.DispatchIndirect(k, TileArgs, 0);

    /// Reads the temperature of the cube under a world point (solid: its own, empty: air + particles) asynchronously.
    public void ReadCellTemp(int x, int y, Action<float> done) =>
        AsyncGPUReadback.Request(CellTemp, 4, ((y / Cube) * CubesW + x / Cube) * 4, r => { if (!r.hasError) done(r.GetData<float>()[0]); });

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
        cs.SetBuffer(kReset, "HeatTIn", HeatA);
        cs.SetBuffer(kReset, "HeatTOut", HeatB);
        Dispatch(kReset, Cubes);
        Dispatch(kResetAir, Cubes);
        BucketCount.SetData(new uint[Buckets]);
        BucketStart.SetData(new uint[Buckets]);
        TileMark.SetData(new uint[Tiles]);
        TileKeep.SetData(new uint[Tiles]);
        TileAct.SetData(new uint[Tiles]);
        skyDirty = true;
        Wheels.List.Clear();
        Wheels.UploadTemps(WheelTemp);
        SimTime = 0;
        AliveParticles = 0;
    }

    /// Loads the world from a unit-resolution material map: each cube takes the most common material of
    /// its 2x2 units when at least two of them are filled. Also sets the terrain surface used for the backdrop.
    public void LoadCells(uint[] mats, int[] surface)
    {
        var cubes = new uint[Cubes];
        var votes = new uint[4];
        for (int qy = 0; qy < CubesH; qy++)
        for (int qx = 0; qx < CubesW; qx++)
        {
            int n = 0;
            for (int k = 0; k < 4; k++)
            {
                uint m = mats[(qy * Cube + (k >> 1)) * GridW + qx * Cube + (k & 1)];
                if (m != 0) votes[n++] = m;
            }
            if (n < 2) continue;
            uint best = votes[0]; int bestN = 0;
            for (int a = 0; a < n; a++)
            {
                int c = 0;
                for (int b = 0; b < n; b++) if (votes[b] == votes[a]) c++;
                if (c > bestN) { bestN = c; best = votes[a]; }
            }
            cubes[qy * CubesW + qx] = best;
        }
        CellMat.SetData(cubes);
        Surface.SetData(surface);
        skyDirty = true;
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
        var refund = (float[])buildRefund.Clone();
        Array.Clear(buildRefund, 0, Mat.Count);
        AsyncGPUReadback.Request(CollectBuf, r =>
        {
            if (r.hasError) return;
            var d = r.GetData<int>();
            for (int i = 1; i < Mat.Count; i++) collected[i] += refund[i];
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

    /// Heat tool click: every cube and particle within r of pos gets IgniteHeat of heat (per cube volume),
    /// but nothing is heated above IgniteCap.
    public void Ignite(Vector2 pos, float r)
    {
        int size = SetCircle(pos, r, 0, 4, IgniteHeat);
        Dispatch2D(kBrushC, size, size);
        DispatchParticles(kBrushP);
    }

    /// Materials valve `id` lets through (bit m = material m).
    public void SetValveMask(int id, uint mask)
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

    /// Fills every cube overlapping the rectangle (world units).
    public void FillRect(RectInt rect, int mat, bool natural = false)
    {
        cs.SetInt("BrushFlagsVal", natural ? 0 : 1);   // natural: as if generated with the world (minable, not built)
        int x0 = Mathf.FloorToInt(rect.xMin / (float)Cube), y0 = Mathf.FloorToInt(rect.yMin / (float)Cube);
        int x1 = Mathf.CeilToInt(rect.xMax / (float)Cube), y1 = Mathf.CeilToInt(rect.yMax / (float)Cube);
        SetBrush(new Vector2(rect.center.x, rect.center.y), 1e6f, mat, 0, 0, x0, y0, x1 - x0, y1 - y0);
        if (MaterialDB.IsSolid(mat)) { Dispatch2D(kBrushC, x1 - x0, y1 - y0); skyDirty = true; }
        else
        {
            Dispatch2D(kSpawn, x1 - x0, y1 - y0);
            RefreshArgs();
        }
        cs.SetInt("BrushFlagsVal", 1);
    }

    /// Build tool: fills the cubes of an n x n tile at cube (cx, cy) whose mask bit (y * n + x, y up) is set,
    /// but only those that are empty, so overlapping shapes cost only the new part. With spend, every placed
    /// cube is taken from the inventory (arrives through TakeCollected as a negative amount).
    /// The caller takes `estimate` from the inventory right away (so quick repeated placement cannot overspend);
    /// when the GPU count arrives, the estimate is returned and the exact number of placed cubes is taken instead.
    public void BuildShape(int cx, int cy, int n, ulong mask, int mat, bool spend, int estimate, int flags = 1)
    {
        if (spend) buildRefund[mat] += estimate;
        SetBrush(new Vector2((cx + n * 0.5f) * Cube, (cy + n * 0.5f) * Cube), 1e6f, mat, 3, 0, cx, cy, n, n);
        SetMask(n, mask);
        cs.SetInt("BuildFlags", flags);
        cs.SetInt("BuildSpend", spend ? 1 : 0);
        Dispatch2D(kBrushC, n, n);
        skyDirty = true;
        if (spend) collectPending = true;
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
            OpBuf.SetData(ZeroSlot, 0, s * Mat.Count, Mat.Count);
            cs.SetInt("OpSlot", s);
            return s;
        }
        return -1;
    }

    void ReadSlot(int s, Action<int[]> done)
    {
        AsyncGPUReadback.Request(OpBuf, Mat.Count * 4, s * Mat.Count * 4, r =>
        {
            opBusy[s] = false;
            if (!r.hasError) done(r.GetData<int>().ToArray());
        });
    }

    void SetBlock(int cx, int cy, int w, int h)
    {
        cs.SetInt("BrushMinX", cx);
        cs.SetInt("BrushMinY", cy);
        cs.SetInt("BrushW", w);
        cs.SetInt("BrushH", h);
    }

    /// Mining: natural cubes of `mat` in the n x n block at cube (cx, cy) crumble into `loose` (falls by itself).
    public void Crumble(int cx, int cy, int n, int mat, int loose)
    {
        SetBlock(cx, cy, n, n);
        cs.SetInt("ToolMode", 0);
        cs.SetInt("ToolUseMask", 0);
        cs.SetInt("ToolMat", mat);
        cs.SetInt("ToolMat2", loose);
        Dispatch2D(kMine, n, n);
    }

    /// Deconstruct: built cubes of the n x n block (only where the mask bit is set, if a mask is given) are
    /// removed and refunded 1:1 through TakeCollected.
    public void Deconstruct(int cx, int cy, int n, ulong mask = ulong.MaxValue)
    {
        SetBlock(cx, cy, n, n);
        cs.SetInt("ToolMode", 1);
        cs.SetInt("ToolUseMask", mask == ulong.MaxValue ? 0 : 1);
        SetMask(n, mask);
        Dispatch2D(kMine, n, n);
        collectPending = skyDirty = true;
    }

    /// Drill: removes every natural cube of the block and reports how many of each material were taken.
    /// Returns false when no result slot is free (try again next frame).
    public bool DrillOut(int cx, int cy, int n, Action<int[]> done)
    {
        int s = TakeSlot();
        if (s < 0) return false;
        SetBlock(cx, cy, n, n);
        cs.SetInt("ToolMode", 2);
        cs.SetInt("ToolUseMask", 0);
        Dispatch2D(kMine, n, n);
        skyDirty = true;
        ReadSlot(s, done);
        return true;
    }

    /// Grab hook: starts a new grab (the hand can take `capacity` more cubes).
    public void GrabBegin(int capacity)
    {
        OpBuf.SetData(ZeroSlot, 0, GrabSlot * Mat.Count, Mat.Count);
        grabCap = capacity;
    }
    int grabCap;

    /// Takes loose cubes of `mat` within r of pos into the hand; done(count so far this grab, temperature sum).
    public void Grab(Vector2 pos, float r, int mat, Action<int, int> done)
    {
        SetCircle(pos, r, 0, 0, 0);
        cs.SetInt("OpSlot", GrabSlot);
        cs.SetInt("ToolMat", mat);
        cs.SetInt("GrabCap", grabCap);
        int size = Mathf.CeilToInt(2f * r / Cube) + 3;
        Dispatch2D(kGrab, size, size);
        AsyncGPUReadback.Request(OpBuf, 8, GrabSlot * Mat.Count * 4, rq =>
        {
            if (rq.hasError) return;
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

    /// Reads the materials of an n x n block of cubes at (cx, cy) asynchronously (row by row, y up).
    /// Cubes outside the world read as stone (cannot be built on).
    public void ReadCubes(int cx, int cy, int n, Action<int, uint[]> rowDone)
    {
        for (int r = 0; r < n; r++)
        {
            int y = cy + r, row = r;
            if (y < 0 || y >= CubesH || cx < 0 || cx + n > CubesW)
            {
                var solid = new uint[n];
                for (int i = 0; i < n; i++) solid[i] = Mat.Stone;
                rowDone(row, solid);
                continue;
            }
            AsyncGPUReadback.Request(CellMat, n * 4, (y * CubesW + cx) * 4, rq => { if (!rq.hasError) rowDone(row, rq.GetData<uint>().ToArray()); });
        }
    }

    // ------------------------------------------------------------ dynamic objects
    readonly List<WheelSystem.Wheel> breaking = new List<WheelSystem.Wheel>();

    void UpdateWheels()
    {
        // a wheel whose hottest sector passed its material's melting point breaks as a whole
        foreach (var w in breaking)
        {
            var m = MatTable[w.mat];
            Wheels.Remove(w);
            if (m.hotTo == 0) continue;
            float step = Mathf.PI * 2f / w.blades;
            for (int b = 0; b < w.blades; b++)
            {
                var dir = new Vector2(Mathf.Cos(w.angle + b * step), Mathf.Sin(w.angle + b * step));
                for (float r = w.hub; r < w.radius; r += 3f) Paint(w.center + dir * r, 1.5f, m.hotTo);
            }
            Paint(w.center, w.hub, m.hotTo);
        }
        breaking.Clear();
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

    // ------------------------------------------------------------ simulation
    public void Step(bool paused)
    {
        frame++;
        cs.SetInt("FrameSeed", frame * 7919);
        FlushCollect();
        if (paused) return;

        cs.SetFloat("DeltaTime", Dt);
        cs.SetFloat("SimTime", SimTime);
        cs.SetInt("WheelCount", Wheels.Count);
        for (int s = 0; s < Substeps; s++)
        {
            Wheels.Advance(Dt);
            Wheels.Upload(WheelBuf, MatTable);
            // sort + compact live particles by bucket (keeps neighbour reads contiguous)
            Dispatch(kClearB, Buckets);
            DispatchParticles(kExt);
            cs.Dispatch(kScan, 1, 1, 1);
            DispatchParticles(kScatter);
            cs.Dispatch(kFinalize, 1, 1, 1);
            DispatchParticles(kCopyBack);
            GpuTimer.Mark("Forces+Sort");
            DispatchParticles(kDens); GpuTimer.Mark("Density");
            DispatchParticles(kForces); GpuTimer.Mark("Forces");
            DispatchParticles(kInteg); GpuTimer.Mark("Integrate");
        }
        if (Wheels.Count > 0)
        {
            AsyncGPUReadback.Request(WheelTorque, r => { if (!r.hasError) Wheels.ApplyImpulses(r.GetData<int>()); });
            WheelTorque.SetData(Zero8);
        }

        float frameTime = Substeps * Dt;
        SimTime += frameTime;
        cs.SetFloat("FrameTime", frameTime);
        cs.SetFloat("HeatDt", frameTime * HeatSpeed / HeatIterations);
        if (skyDirty || frame % 16 == 0)      // skyline: column scans are slow on a tall world
        {
            skyDirty = false;
            cs.Dispatch(kSkyRaw, (GridW + 63) / 64, 1, 1);
            cs.Dispatch(kSkyMax, (GridW + 63) / 64, 1, 1);
        }
        // heat and air run only on active tiles: particles, anything away from ambient, moving air, and neighbours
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
        for (int p = 0; p < 2; p++)        // powders: both row parities, slide direction alternates per frame
        {
            cs.SetInt("PowderPass", p | ((frame & 1) << 1));
            DispatchTiles(kPowder);
        }
        // conveyors: every ConveyorEvery frames even and odd columns take turns to move; the frames between
        // only keep loaded belts awake
        cs.SetInt("ConveyorPhase", frame % ConveyorEvery == 0 ? (frame / ConveyorEvery) & 1 : -1);
        DispatchTiles(kConveyor);
        UpdateWheels();
        RefreshArgs();
        GpuTimer.Mark("Phase+Objects");
    }

    public void RequestStats()
    {
        StatsBuf.SetData(StatsInit);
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
        });
    }

    public void RequestProbe(Vector2 world)
    {
        cs.SetVector("ProbePos", world);
        cs.Dispatch(kProbe, 1, 1, 1);
        AsyncGPUReadback.Request(ProbeBuf, r =>
        {
            if (r.hasError) return;
            var d = r.GetData<float>();
            for (int i = 0; i < 4; i++) ProbeData[i] = d[i];
        });
    }

    public void Dispose()
    {
        foreach (var b in allBuffers) b?.Release();
    }
}
