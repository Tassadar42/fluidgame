#ifndef SIM_COMMON_INCLUDED
#define SIM_COMMON_INCLUDED

// Shared between FluidSim.compute and FluidRender.compute. Keep in sync with Materials.cs.
#define MAT_COUNT 96        // material masks are 64 bits (HasMat): from 64 on only cubes that never move
#define OP_STRIDE (2 * MAT_COUNT)   // counters in one OpBuf slot
#define FLAG_FLUID 1
#define FLAG_GAS 2
#define FLAG_SOLID 4
#define FLAG_GRANULAR 8
#define FLAG_POWDER 16      // grid cube that falls and piles up (with FLAG_SOLID)
#define FLAG_CLEAR 32       // solid cube that lets light through
#define FLAG_CONDUCTS 64    // electricity
#define CELL_BUILT 1u       // CellFlags: placed by the player (collecting gives it back 1:1)
#define CELL_CONVEYOR 2u    // CellFlags: conveyor belt cube, moves powders resting on it and drags liquids
#define CELL_LEFT 4u        // CellFlags: the belt runs to the left (else to the right)
#define CELL_VALVE 8u       // CellFlags: valve body cube, passes things only along its direction (bits VALVE_DIR_SHIFT)
#define CELL_BURNING 16u    // CellFlags: the cube is alight this frame (set by BurnK, used by the renderer)
#define VALVE_DIR_SHIFT 5   // 2 bits: 0 down, 1 left, 2 up, 3 right
#define CELL_FILTER 128u    // CellFlags: the valve has a material filter (only for the looks, the mask decides)
#define CELL_TROUGH (1u << 24)   // CellFlags: trough floor; the renderer draws the front wall over the cubes above it
#define CELL_SLOPE (1u << 25)      // CellFlags: cube of a 45 degree belt, trough or beam. The physics sees steps, the
                                    // renderer cuts them into a smooth band (SlopeOf in FluidRender.compute)
#define CELL_UNDER (1u << 26)      // ... the lower cube of a step: it closes the corner between two upper ones
#define CELL_RISE_LEFT (1u << 27)  // ... the slope goes up to the left (else to the right)
#define CELL_RICH (1u << 28)       // CellFlags: cube of a rich vein: only a drill takes ore from it, fire does not touch it
#define CELL_HOUSING (1u << 29)  // machine panel, bits 16..19 hold origin modulo four cubes (never a valve)
#define CELL_PLATE (1u << 28)    // ... that conducts heat like a plain wall: the plates of a cooler (on natural cubes the bit is CELL_RICH)
#define RICH_MELT 99999.0          // its melting point, whatever the ore (MaterialDB.RichMeltT)
#define LINING 0.05          // troughs, belts and valves of a material that does not burn are lined: they conduct this share
#define MELT_OVER 40.0       // a machine that gives way to the heat runs out this much over its melting point
#define TROUGH_H 3          // height of that wall in cubes
#define BURN_SHIFT 8        // 8 bits: how much of a burning cube is already burnt (0..255)
#define CHAR_SHIFT 16       // 8 bits, loose fuel only: how far it has charred (0..255)
#define VALVE_ID_SHIFT 16   // 8 bits: valve id -> ValveMask (materials it lets through)
#define CELL_PAID 0x40F00000u    // CellFlags of a cube of a machine or a wooden belt (never a valve): how much of a cube of its
                                 // material was paid for it (PackPaid): low 4 bits at 20, the fifth at 30. 0: MatProps.wallShare
// a belt with a doser on it (DoserSystem): the doser's number, low 4 bits at 16, high 3 at 5
#define DOSE_BITS 0x000F00E0u
uint DoseOf(uint f) { return ((f >> 16) & 15u) | ((f >> 1) & 0x70u); }
uint DoseBits(uint id) { return ((id & 15u) << 16) | ((id & 0x70u) << 1); }
#define AMBIENT_T 20.0

static const int2 VALVE_DIR[4] = { int2(0, -1), int2(-1, 0), int2(0, 1), int2(1, 0) };
int2 ValveDir(uint f) { return VALVE_DIR[(f >> VALVE_DIR_SHIFT) & 3u]; }

#define MAT_EMPTY 0
#define MAT_STONE 1
#define MAT_METAL 2
#define MAT_BASALT 85
#define MAT_COPPER 4
#define MAT_DIRT 70
#define MAT_WOOD 16
#define MAT_LEAVES 17
#define MAT_SAND 18
#define MAT_WATER 7
#define MAT_CLEAN_SAND 6
#define MAT_GLASS_MIX 13
#define MAT_CLEAN_ORE 14
#define MAT_PRESSED_CLAY 3
#define MAT_CLAY 26
#define MAT_RAW_BRICK 32
#define MAT_BRICK 33
#define MAT_WET_CONCRETE 38
#define MAT_BRICK_WALL 86
#define MAT_CONCRETE 87
#define MAT_SLAG 10
#define MAT_LOOSE_DIRT 20
#define MAT_GRAVEL 21
#define MAT_BASALT_GRAVEL 22
#define MAT_LOGS 23
#define MAT_LITTER 24
#define MAT_COPPER_ORE 25
#define MAT_COAL 74
#define MAT_COKE 27
#define MAT_GRAPHITE 49
#define MAT_PLASTIC 54
#define MAT_COAL_LUMP 28
#define MAT_PLANKS 29
#define MAT_IRON_INGOT 30     
#define MAT_COPPER_INGOT 31
#define MAT_ASH 34
#define MAT_SAPLING 35
#define MAT_IRON_ORE 37
#define MAT_STEEL 81
#define MAT_STEEL_INGOT 41
#define MAT_STEEL_SCRAP 42
#define MAT_IRON_VEIN 72
#define MAT_GOLD_VEIN 73
#define MAT_BAUXITE 36
#define MAT_BAUXITE_VEIN 77
#define MAT_ALUMINIUM 76
#define MAT_ALUMINIUM_INGOT 48
#define MAT_GRAPHITE_ROD 80
#define MAT_GOLD_ORE 44
#define MAT_GOLD 82
#define MAT_URANIUM_ORE 5
#define MAT_URANIUM 40
#define MAT_SPENT_FUEL 46
#define MAT_URANIUM_VEIN 84
#define MAT_GOLD_INGOT 47
#define MAT_WATER_SAND 71
#define MAT_OIL_ROCK 75
#define MAT_GLASS_INGOT 56
#define MAT_CHARCOAL 57
#define MAT_SLATE_RUBBLE 59   // rubble of the deep rocks, in their order: 59..62
#define MAT_OBSIDIAN_RUBBLE 62
#define MAT_SLATE 64          // rocks: 64 slate, 65 limestone, 66 quartzite, 67 obsidian
#define MAT_LIMESTONE 65
#define MAT_OBSIDIAN 67
#define MAT_SPRING 68
#define MAT_GLASS 69
bool IsDeepRock(uint m) { return m >= MAT_SLATE && m <= MAT_OBSIDIAN; }
bool IsRubble(uint m) { return m == MAT_GRAVEL || m == MAT_BASALT_GRAVEL || (m >= MAT_SLATE_RUBBLE && m <= MAT_OBSIDIAN_RUBBLE); }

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
    float ash;        // probability that a burnt-out cube leaves a cube of ash
    float beltSpeed;  // a conveyor built from it runs at this share of the default speed
    float evaporate;  // liquids: 1/s, how fast a lone drop dries up at 20 C (see Drying)
    float wallShare;  // of a cube of it that a cube of a wall has cost
    float charT; float charSeconds; float charShare; int charTo;   // hot without air: see Smoulder
    float reactT; float reactKeep;         // particles: from this temperature on they react, this share of them becomes the product
    float fireT; float fireHeat;           // particles: burn by themselves when so hot (0 = do not), heat of each
    int setTo; float setFrom; float setUpTo; float setSeconds; float setHeat;   // gas: sets into cubes of setTo, see HeatApply
    int dryTo; float dryFrom; float dryUpTo; float drySeconds; float dryCold; int crackTo;      // liquid: dries or sets with time, see DryOut
    int arcTo;                             // melt: what an arc from a coal electrode makes of it, see ArcK
    float neutronPass; float neutronLoss; float moderates; float fission; int spentTo;     // see NeutronK, FissionK
};

// The price of a built cube in cubes of its material, as five bits: steps of a fourth root of two from 1.68 (1) down to
// 0.009 (31). Between two steps `rnd` decides, so that a whole body comes out right.
float PaidStep(uint s) { return exp2((4.0 - (float)s) * 0.25); }
uint PackPaid(float paid, float rnd)
{
    if (paid <= 0.0) return 0u;
    uint s = (uint)clamp(4.0 - 4.0 * log2(paid), 1.0, 30.0);
    float more = PaidStep(s), less = PaidStep(s + 1u);
    if (rnd * (more - less) > paid - less) s++;
    return (s & 15u) << 20 | (s >> 4) << 30;
}
uint PaidBits(uint flags) { return (flags & CELL_VALVE) != 0u ? 0u : (flags >> 20 & 15u) | (flags >> 26 & 16u); }

// What reaches a cube from the sky and from lamps (SightK), packed: light of the sky 0..1, how far the player's sight
// still goes from here by daylight and by lamp light, in cubes of air. Read back by FluidSim.ReadSeen.
#define DAY_REACH 40.0
uint PackSight(float sun, float day, float lamp)
{
    return ((uint)(saturate(sun) * 4095.0) << 20) | ((uint)(clamp(day, 0.0, 40.9) * 25.0 + 0.01) << 10) | (uint)(clamp(lamp, 0.0, 25.5) * 40.0 + 0.01);
}
float SunOf(uint s) { return (float)(s >> 20) / 4095.0; }
float DayOf(uint s) { return (float)((s >> 10) & 1023u) / 25.0; }
float LampOf(uint s) { return (float)(s & 1023u) / 40.0; }
// 1: clearly visible, 0: hidden. Daylight fades out over its last 20 cubes, a lamp's over its last 5.
float SeenBy(float day, float lamp) { return max(smoothstep(0.0, 20.0, day), smoothstep(0.0, 5.0, lamp)); }

// Bit m of a 64-bit material mask (x = low half). Materials from 64 on are in no mask.
bool HasMat(uint2 mask, uint m) { return m < 64u && (((m < 32u ? mask.x : mask.y) >> (m & 31u)) & 1u) != 0u; }

struct Wheel
{
    float2 center; float angle; float omega;
    float radius; float hub; float halfThick; float bladeCount;
    float mat; float sectorCap;   // material id, heat capacity of one of WHEEL_SECTORS sectors
    float rows;                   // of blades, one behind the other on the shaft (a big turbine), 1: a plain wheel
    float heavy, push, stiff;     // times the inertia, the torque and the static friction of a plain one
};
#define WHEEL_SECTORS 8

// Units: particles, brushes and rendering work in world units (7680 x 2880). Materials, heat and air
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
