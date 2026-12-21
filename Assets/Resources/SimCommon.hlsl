#ifndef SIM_COMMON_INCLUDED
#define SIM_COMMON_INCLUDED

// Shared between FluidSim.compute and FluidRender.compute. Keep in sync with Materials.cs.
#define MAT_COUNT 32
#define FLAG_FLUID 1
#define FLAG_GAS 2
#define FLAG_SOLID 4
#define FLAG_GRANULAR 8
#define FLAG_POWDER 16      // grid cube that falls and piles up (with FLAG_SOLID)
#define CELL_BUILT 1u       // CellFlags: placed by the player (collecting gives it back 1:1)
#define CELL_CONVEYOR 2u    // CellFlags: conveyor belt cube, moves powders resting on it and drags liquids
#define CELL_LEFT 4u        // CellFlags: the belt runs to the left (else to the right)
#define CELL_VALVE 8u       // CellFlags: valve body cube, passes things only along its direction (bits VALVE_DIR_SHIFT)
#define CELL_BURNING 16u    // CellFlags: the cube is alight this frame (set by BurnK, used by the renderer)
#define VALVE_DIR_SHIFT 5   // 2 bits: 0 down, 1 left, 2 up, 3 right
#define CELL_FILTER 128u    // CellFlags: the valve has a material filter (only for the looks, the mask decides)
#define BURN_SHIFT 8        // 8 bits: how much of a burning cube is already burnt (0..255)
#define VALVE_ID_SHIFT 16   // 8 bits: valve id -> ValveMask (materials it lets through)
#define AMBIENT_T 20.0

static const int2 VALVE_DIR[4] = { int2(0, -1), int2(-1, 0), int2(0, 1), int2(1, 0) };
int2 ValveDir(uint f) { return VALVE_DIR[(f >> VALVE_DIR_SHIFT) & 3u]; }

#define MAT_EMPTY 0
#define MAT_STONE 1
#define MAT_METAL 2
#define MAT_BASALT 3
#define MAT_COPPER 4
#define MAT_TIN 5
#define MAT_BRONZE 6
#define MAT_DIRT 15
#define MAT_WOOD 16
#define MAT_LEAVES 17
#define MAT_SAND 18
#define MAT_SLAG 10
#define MAT_LOGS 23
#define MAT_LITTER 24
#define MAT_COPPER_ORE 25
#define MAT_TIN_ORE 26
#define MAT_COAL 27
#define MAT_COAL_LUMP 28

struct Particle
{
    float2 pos;   // cell units
    float2 vel;   // cells / s
    float2 pred;  // predicted position (neighbour search)
    float temp;   // deg C
    uint mat;     // 0 = dead
};

struct MatProps
{
    float4 color;
    float mass; float restScale; float stiffness; float viscosity;
    float gravity; float drag; float heatCap; float conductivity;
    float expansion; float ambient; float hotT; int hotTo;
    float hotLatent; float coldT; int coldTo; float coldLatent;
    int flags; float spawnTemp; float emissive; float cohesion;
    float maxSpeed;   // 0 = global limit
    float coldKeep;   // share of particles that survive the cold transition (rest vanish)
    float airContact; // heat exchange with free air, relative (liquids/gases)
    float condenseK;  // gas only: conductivity towards a colder solid wall (condensation film), 0 = none
    float windDrag;   // particles: 1/s, how strongly moving air carries it
    float yield;      // grid cubes: inventory units from collecting a natural cube (built cubes give 1)
    float igniteT;    // combustible cubes: catch fire above this temperature with air next to them (0 = do not burn)
    float flameT;     // burning heats the cube (and the air at it) up to this temperature, not higher
    float burnHeat;   // heat one whole cube gives off while burning
    float burnPower;  // heat a burning cube gives off per second (burns for burnHeat / burnPower seconds)
    float ash;        // ash (slag) particles left by a burnt-out cube, on average
};

struct Wheel
{
    float2 center; float angle; float omega;
    float radius; float hub; float halfThick; float bladeCount;
    float mat; float sectorCap;   // material id, heat capacity of one of WHEEL_SECTORS sectors
};
#define WHEEL_SECTORS 8

// Units: particles, brushes and rendering work in world units (2560 x 2880). Materials, heat and air
// live on a grid of cubes, one cube = 2 x 2 units: every unit cell maps to its cube.
int GridW;     // world size in units
int GridH;
int CubesW;    // material grid size in cubes
int CubesH;

int CubeIndex(int2 q) { return q.y * CubesW + q.x; }
bool InCubes(int2 q) { return q.x >= 0 && q.y >= 0 && q.x < CubesW && q.y < CubesH; }
int CellIndex(int2 c) { return (c.y >> 1) * CubesW + (c.x >> 1); }   // unit cell -> index of its cube
bool InGrid(int2 c) { return c.x >= 0 && c.y >= 0 && c.x < GridW && c.y < GridH; }

uint Hash(uint x)
{
    x ^= x >> 16; x *= 0x7feb352du;
    x ^= x >> 15; x *= 0x846ca68bu;
    x ^= x >> 16;
    return x;
}
float Rand01(uint s) { return (Hash(s) & 0x00FFFFFFu) / 16777216.0; }
uint HashI(int2 i) { return Hash((uint)i.x * 73856093u ^ (uint)i.y * 19349663u); }

float VNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    int2 ii = int2(i);
    float a = Rand01(HashI(ii)), b = Rand01(HashI(ii + int2(1, 0)));
    float c = Rand01(HashI(ii + int2(0, 1))), d = Rand01(HashI(ii + int2(1, 1)));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

// Divergence-free swirl field (curl of animated value noise), used for steam turbulence.
float2 CurlNoise(float2 p, float t)
{
    const float e = 0.35;
    float2 q = p + float2(t * 0.7, -t * 0.45);
    float n1 = VNoise(q + float2(0, e)), n2 = VNoise(q - float2(0, e));
    float n3 = VNoise(q + float2(e, 0)), n4 = VNoise(q - float2(e, 0));
    float2 c = float2(n1 - n2, n4 - n3);
    q = p * 2.3 + float2(-t * 0.9, t * 0.6) + 17.0;
    n1 = VNoise(q + float2(0, e)); n2 = VNoise(q - float2(0, e));
    n3 = VNoise(q + float2(e, 0)); n4 = VNoise(q - float2(e, 0));
    c += 0.5 * float2(n1 - n2, n4 - n3);
    return c / (2.0 * e);
}

// Approximate black-body glow (HDR, 0 below ~480C).
float3 HeatEmission(float t)
{
    float x = saturate((t - 480.0) / 900.0);
    if (x <= 0.0) return 0;
    float3 c = lerp(float3(0.55, 0.03, 0.0), float3(1.0, 0.33, 0.04), saturate(x * 2.0));
    c = lerp(c, float3(1.0, 0.85, 0.5), saturate(x * 2.0 - 1.0));
    return c * (x * x * 3.0 + x * 0.6);
}

#endif
