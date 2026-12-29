using System.Runtime.InteropServices;
using UnityEngine;

/// Material ids. Must match SimCommon.hlsl (materials with the Solid flag are grid cells, the rest are particles).
public static class Mat
{
    public const int Empty = 0, Stone = 1, Metal = 2, Basalt = 3, Copper = 4, Bronze = 6;
    public const int UraniumOre = 5, Uranium = 40, SpentFuel = 46;      // the ore does nothing, the cleaned metal makes neutrons (NeutronK)
    public const int Water = 7, Steam = 8, Lava = 9, Slag = 10, Oil = 11;
    public const int MoltenCopper = 12, MoltenTin = 13, MoltenBronze = 14;
    public const int MoltenAluminium = 15, Wood = 16, Leaves = 17, Sand = 18;
    public const int MoltenMetal = 19;
    // loose (falling) forms of what the player and drills dig out
    public const int LooseDirt = 20, Gravel = 21, BasaltGravel = 22, Logs = 23, Litter = 24, CopperOre = 25, TinOre = 26;
    public const int Coke = 27, CoalLump = 28;   // of fuel oil; what a coal seam crumbles into
    public const int Planks = 29;                // crafted in the sawmill from logs
    // ingots: metals in the form that is carried, stored and paid with (order = Metal, Copper, Tin, Bronze)
    public const int IronIngot = 30, CopperIngot = 31, TinIngot = 32, BronzeIngot = 33;
    public const int Ash = 34;                   // what burnt fuel leaves: a loose cube, carried off by belts and valves
    public const int Sapling = 35;               // grown in the nursery from branches, planted by the planter
    public const int Bauxite = 36, IronOre = 37;    // hematite (iron itself is Metal)
    public const int BronzeScrap = 38;           // what set bronze crumbles into: an alloy has no ore, this is not in the ground
    public const int MoltenSteel = 39, SteelIngot = 41, SteelScrap = 42;
    public const int MoltenBauxite = 43, GoldOre = 44, MoltenGold = 45, GoldIngot = 47;     // melt that only current makes metal of
    public const int AluminiumIngot = 48, Graphite = 49;     // graphite: coke that got very hot without air
    public const int Petrol = 50, Diesel = 51, Mazut = 52, OilGas = 53;   // what the column makes of oil
    public const int Plastic = 54;               // granules that ethylene sets into
    // deep rocks by hardness, and the rubble of each in the same order (IsRock, IsRubble in SimCommon.hlsl)
    public const int MoltenGlass = 55, GlassIngot = 56;      // sand melts into glass
    public const int Charcoal = 57;              // loose wood that got hot without air (MatProps.charT)
    public const int Ethylene = 58, LubeOil = 63;    // a gas made of petrol or oil gas with steam; the middle fraction of fuel oil
    public const int SlateRubble = 59, GraniteRubble = 60, QuartziteRubble = 61, ObsidianRubble = 62;
    // From 64 on: cubes that stay where they are. Material masks (filters, ports, storages) are 64 bits, so whatever a belt,
    // a port or a pipe can carry needs an id below 64. All of those are taken: to free one, move Wood or a metal up here
    public const int Slate = 64, Granite = 65, Quartzite = 66, Obsidian = 67;
    public const int Spring = 68;                // the mouth of a spring (Springs.cs): nothing takes it out of the ground
    public const int Glass = 69;                 // melt that has set
    public const int Dirt = 70, WaterSand = 71, IronVein = 72, GoldVein = 73, Coal = 74, OilRock = 75;     // WaterSand, OilRock: ground with a liquid in it, only a well gets it out
    public const int Aluminium = 76, BauxiteVein = 77, SetBauxite = 78;
    public const int CokeRod = 79, GraphiteRod = 80;     // electrodes (Arcs.cs)
    public const int Steel = 81, Gold = 82, Tin = 83;    // metals that have set, and the vein of tin: moved up here to make room below
    public const int UraniumVein = 84;
    public const int Count = 96;
}

[StructLayout(LayoutKind.Sequential)]
public struct MatProps
{
    public Vector4 color;          // rgb albedo, a = opacity (liquids)
    public float mass;             // relative density, water = 1
    public float restScale;        // rest density multiplier (gases < 1)
    public float stiffness;        // pressure multiplier
    public float viscosity;        // how hard it is to tear apart and to set moving: water 1, oil 25, fuel oil 80
    public float gravity;          // gravity scale (negative = rises in air)
    public float drag;             // 1/s
    public float heatCap;          // heat capacity per cell volume
    public float conductivity;
    public float expansion;        // thermal expansion (hot = lighter)
    public float ambient;          // heat loss to environment, 1/s
    public float hotT; public int hotTo;    // above hotT -> hotTo
    public float hotLatent;
    public float coldT; public int coldTo;  // below coldT -> coldTo
    public float coldLatent;
    public int flags;              // 1 fluid, 2 gas, 4 grid cube, 8 granular particle, 16 powder cube, 32 lets light through
    public float spawnTemp;
    public float emissive;
    public float cohesion;         // share of negative pressure kept (1 liquid, 0 sand)
    public float maxSpeed;         // cells/s, 0 = global limit
    public float coldKeep;         // share of particles surviving the cold transition into a liquid/grain
    public float airContact;       // heat exchange with free air, relative (liquids/gases)
    public float condenseK;        // gas only: conductivity towards a colder solid wall (condensation film), 0 = none
    public float windDrag;         // particles: 1/s, how strongly moving air carries it
    public float yield;            // grid cubes: inventory units from collecting a natural cube (built cubes give 1)
    // burning (grid cubes). A cube hotter than igniteT with air next to it burns for burnHeat / burnPower
    // seconds, giving off burnPower of heat per second: into itself up to flameT, the rest into the air next to
    // it (hot gases, also capped at flameT). A burnt-out cube turns into a cube of ash with probability `ash`.
    public float igniteT;          // 0 = does not burn
    public float flameT;
    public float burnHeat;         // heat of one whole cube (lava cooling 1200 -> 20 C gives ~16500)
    public float burnPower;
    public float ash;
    public float beltSpeed;        // a conveyor built from it runs at this share of the default speed
    public float evaporate;        // liquids: 1/s, how fast a lone drop dries up at 20 C; puddles and lakes go slower
    public float wallShare;        // of a cube of it that a cube of a wall has cost (BuildCatalog.WallPaid)
    // charring: loose fuel hotter than charT that no air comes to turns within charSeconds into charTo, with
    // probability charShare, less what of it had burnt before, else into ash: no gap opens for air to get in
    public float charT;            // 0 = does not
    public float charSeconds;
    public float charShare;
    public int charTo;
    // chemistry of particles
    public float reactT;           // colder than this it takes no part in reactions (BuildReactions)
    public float reactKeep;        // share of its particles that become the product, the rest is gone
    public float fireT;            // a liquid or a gas that catches fire when it gets so hot, 0 = does not. Tanks are full of air
    public float fireHeat;         // ... and the heat of a particle of it
    public int setTo;              // sets into cubes of this loose material between setFrom and setUpTo, where there is enough of it
    public float setFrom, setUpTo, setSeconds;
    public float setHeat;          // ... giving off so much heat a particle
    public int arcTo;              // what an electric arc from a coal electrode makes of this melt
    // neutrons (NeutronK): how easily they get through a cube, 1 = as through air, and the share it swallows
    public float neutronPass, neutronLoss;
    public float moderates;        // slows them down: fuel within a few cubes of it splits better
    public float fission;          // fuel: neutrons it gives for each one it swallows, without anything that slows them down. 0 = is none
    public int spentTo;            // ... and what it is when it is used up
}

public static class MaterialDB
{
    public const int Fluid = 1, Gas = 2, Solid = 4, Granular = 8, Powder = 16, Clear = 32, Conducts = 64;    // Conducts: electricity

    /// What the materials are called in files (world.json, saved games): the names in Mat.
    public static readonly string[] Ids = FindIds();
    static string[] FindIds()
    {
        var ids = new string[Mat.Count];
        for (int i = 0; i < ids.Length; i++) ids[i] = "";
        foreach (var f in typeof(Mat).GetFields()) if (f.Name != nameof(Mat.Count) && f.IsLiteral) ids[(int)f.GetRawConstantValue()] = f.Name;
        return ids;
    }
    public static readonly string[] Names = new string[Mat.Count];

    /// Mining (CPU only, not on the GPU): clicks to break a natural cube (0 = cannot be mined),
    /// the loose material it crumbles into and the sound of a hit.
    public enum HitSound { None, Wood, Dirt, Stone }
    public static readonly int[] MineHits = new int[Mat.Count];
    /// What a drill has to be to take it (BuildCatalog.Option.grade): 0 any, 1 copper or better, 2 bronze, 3 iron, 4 steel.
    public static readonly int[] Grade = new int[Mat.Count];
    public const int NoDrill = 9;
    public static readonly int[] LooseOf = new int[Mat.Count];
    public static readonly HitSound[] Sound = new HitSound[Mat.Count];
    /// The loose material that pays for building from a solid one, and what taking such a building down gives back.
    public static readonly int[] ItemOf = new int[Mat.Count];

    static void Mine(int id, int hits, int loose, HitSound sound, int grade = 0)
    {
        Grade[id] = grade;
        MineHits[id] = hits; LooseOf[id] = loose; Sound[id] = sound;
        if (ItemOf[id] == 0) ItemOf[id] = loose;   // metals are paid with ingots, not with the ore they are mined as
    }

    /// Steam makes ethylene of petrol and gas from CrackFrom °C on; ethylene sets into plastic between SetFrom and SetUpTo.
    public const float CrackFrom = 100f, SetFrom = 70f, SetUpTo = 150f, GraphiteFrom = 1650f;
    const float CrackRate = 0.0012f;    // chance of a touching pair a substep
    const float GasFire = 5000f;        // heat of a particle that burns: as in a burner, a cube of petrol 36000
    const float MeltGravity = 1.3f;
    const float MeltViscosity = 15f;    // at 8 a drop of steel left a valve like water and flew several blocks, at 25 a shallow bath drains twice as slowly
    const float GlassMelts = 1050f;     // a little below copper: a furnace on logs manages it
    const float GlassSets = 800f;       // well below: sand that has only just melted must run together before any of it sets
    public const float WoodFlame = 1350f, CoalFlame = 2100f;
    /// Melting point of a cube of a rich vein, whatever its ore: nothing gets so hot, the player reads that it cannot be melted. RICH_MELT in SimCommon.hlsl.
    public const float RichMeltT = 99999f;

    static void Burn(ref MatProps m, float ignite, float flame, float heat, float seconds, float ashShare)
    {
        m.igniteT = ignite; m.flameT = flame; m.burnHeat = heat; m.burnPower = heat / seconds; m.ash = ashShare;
    }

    /// The heat for one particle of steam, in degrees of a particle of water: how much steam a fire gives depends on this and
    /// not on GasExpansion. With less of it the engine makes so much steam that it flows round the wheel on both sides and
    /// stops it under a dynamo (-dynamo 2: always at 67 and 101, 4 runs of 14 at 135, none of 10 at 170).
    const float SteamHeat = 170f;
    public const float GasExpansion = 16f;      // 1 particle of water boils into so many of steam, and as many make one again (really ~1700)
    public static bool Burns(MatProps m) => m.igniteT > 0;
    /// Catches fire easily, unlike graphite (HARD_TO_LIGHT).
    public static bool IsFuel(MatProps m) => m.igniteT > 0 && m.igniteT < 1000f;
    /// All that burns, as a mask for filters: goods by the table, liquids by what a burner takes.
    public static ulong Fuels { get; private set; }

    /// Heat of a cube of charcoal and how much more of it there is than the wood had: a log gives one cube, branches of a
    /// quarter of its heat one in four. In life it is the other way round (half of the heat goes up in smoke); here the work is worth it.
    public const float CharcoalHeat = 60000f, CharGain = 2.5f, CharFrom = 400f;
    static void Char(ref MatProps m, float seconds)
    {
        m.charT = CharFrom; m.charSeconds = seconds; m.charTo = Mat.Charcoal; m.charShare = Mathf.Min(1f, m.burnHeat * CharGain / CharcoalHeat);
    }

    /// What charring makes of it, in words.
    public static string CharLine(MatProps m)
    {
        string k = m.charShare > 0.99f ? "1 : 1" : $"{1f / m.charShare:0.#} : 1";
        return $"Без воздуха от {m.charT:0}°C обугливается: {Names[m.charTo].ToLowerInvariant()} {k}, остальное в золу";
    }

    public static string AshLine(MatProps m) => $"Сгорая, оставляет золу: {m.ash * 100f:0} % кубов";

    public static bool IsPowder(int id) => id > 0 && id < Mat.Count && powder[id];
    /// Loose, but it can be what the world stands on (lake beds, all ground in saves of December 2026): trees and springs hold on to it.
    public static bool IsGround(int id) => id == Mat.LooseDirt || id == Mat.Sand;

    static MatProps Base(string name, int id, Color c, int flags, float spawnTemp)
    {
        Names[id] = name;
        return new MatProps
        {
            color = c, mass = 1, restScale = 1, stiffness = 1, viscosity = 1, gravity = 1,
            heatCap = 2, conductivity = 1, hotT = 1e9f, coldT = -1e9f,
            flags = flags, spawnTemp = spawnTemp, cohesion = 1f, coldKeep = 1f, airContact = 1f, windDrag = 0.05f, yield = 1f, beltSpeed = 1f,
            reactT = -1e9f, reactKeep = 1f, neutronPass = 0.5f, neutronLoss = 0.12f,
        };
    }

    public static MatProps[] Build()
    {
        var t = new MatProps[Mat.Count];
        for (int i = 0; i < Mat.Count; i++) Names[i] = "-";
        Names[0] = "Пусто";

        // ---- solids (grid cells)
        var m = Base("Камень", Mat.Stone, new Color(0.335f, 0.385f, 0.482f), Solid, 20);
        m.heatCap = 2.0f; m.conductivity = 1.3f; m.ambient = 0.0005f; m.emissive = 0.6f;
        m.yield = 2f;
        m.beltSpeed = 0.25f;                      // heavy slabs: slow, but fire and hot goods do not hurt them
        t[Mat.Stone] = m;

        m = Base("Железо", Mat.Metal, new Color(0.522f, 0.584f, 0.675f), Solid, 20);
        m.heatCap = 3.5f; m.conductivity = 30f;   // iron/steel: ~1/3 of copper
        m.ambient = 0.002f; m.emissive = 1f;
        m.hotT = 1538; m.hotTo = Mat.MoltenMetal;   // iron: hotter than lava, so lava alone does not melt it
        m.beltSpeed = 1.25f;
        t[Mat.Metal] = m;

        m = Base("Базальт", Mat.Basalt, new Color(0.188f, 0.204f, 0.286f), Solid, 20);
        m.heatCap = 2.2f; m.conductivity = 0.3f; m.ambient = 0.0005f; m.emissive = 1f;   // porous: the heat insulator among building stones (but it melts at 1150)
        m.hotT = 1150; m.hotTo = Mat.Lava;
        m.yield = 2f;
        t[Mat.Basalt] = m;

        m = Base("Медь", Mat.Copper, new Color(0.776f, 0.416f, 0.212f), Solid, 20);
        m.heatCap = 3.4f; m.conductivity = 100f;  // best common conductor
        m.ambient = 0.002f; m.emissive = 1f;
        m.hotT = 1085; m.hotTo = Mat.MoltenCopper;
        m.yield = 5f;      // ore vein seen in section: one cube holds more than one ingot of copper
        t[Mat.Copper] = m;

        m = Base("Олово", Mat.Tin, new Color(0.627f, 0.761f, 0.788f), Solid, 20);
        m.heatCap = 1.7f; m.conductivity = 20f; m.ambient = 0.002f; m.emissive = 1f;
        m.hotT = 232; m.hotTo = Mat.MoltenTin;
        m.yield = 5f;
        t[Mat.Tin] = m;

        m = Base("Бронза", Mat.Bronze, new Color(0.718f, 0.541f, 0.267f), Solid, 20);
        m.heatCap = 3.2f; m.conductivity = 18f; m.ambient = 0.002f; m.emissive = 1f;
        m.hotT = 950; m.hotTo = Mat.MoltenBronze;
        m.beltSpeed = 1.25f;
        t[Mat.Bronze] = m;

        // the ground of the world: holds until it is dug, then it is LooseDirt
        m = Base("Земля", Mat.Dirt, new Color(0.443f, 0.271f, 0.220f), Solid, 20);
        m.heatCap = 2.0f; m.conductivity = 0.8f; m.ambient = 0.0005f; m.emissive = 0.6f;
        m.yield = 2f;
        t[Mat.Dirt] = m;

        m = Base("Дерево", Mat.Wood, new Color(0.475f, 0.271f, 0.173f), Solid, 20);
        m.heatCap = 2.0f; m.conductivity = 0.3f; m.ambient = 0.001f; m.emissive = 0.5f;
        m.yield = 10f;     // a tree cube gives a stack of logs
        m.beltSpeed = 0.5f;
        // wood ~8 GJ/m3, about twice the heat lava holds; catches fire at ~300 C. Its flame is hot enough to melt
        // copper through a stone floor (WoodFlame): logs and planks burn alike, leaves and litter far cooler
        Burn(ref m, 300f, WoodFlame, 14000f, 104f, 0.15f);
        t[Mat.Wood] = m;

        m = Base("Листва", Mat.Leaves, new Color(0.188f, 0.345f, 0.275f), Solid, 20);
        m.heatCap = 1.5f; m.conductivity = 0.2f; m.ambient = 0.002f; m.emissive = 0.3f;
        m.yield = 3f;
        Burn(ref m, 250f, 700f, 6000f, 30f, 0.03f);
        t[Mat.Leaves] = m;

        m = Base("Песок", Mat.Sand, new Color(0.769f, 0.647f, 0.416f), Solid | Powder, 20);
        m.mass = 1.6f; m.heatCap = 1.8f; m.conductivity = 0.6f; m.ambient = 0.0005f; m.emissive = 0.6f; m.yield = 2f;
        m.hotT = GlassMelts; m.hotTo = Mat.MoltenGlass;     // (pure quartz sand needs 1700 C, soda glass 1000-1100 C)
        t[Mat.Sand] = m;

        // ---- loose materials (powder cubes: fall and pile up). Real bulk values: a heap holds 30-45 % air,
        // so it is lighter, stores less heat per volume and conducts far worse than the solid rock it came from.
        // mass = bulk density relative to water (below 1: floats on liquids instead of sinking).
        m = Base("Рыхлая земля", Mat.LooseDirt, new Color(0.533f, 0.337f, 0.263f), Solid | Powder, 20);
        m.mass = 1.3f; m.heatCap = 1.3f; m.conductivity = 0.3f; m.ambient = 0.0005f; m.emissive = 0.6f;
        t[Mat.LooseDirt] = m;

        m = Base("Щебень", Mat.Gravel, new Color(0.396f, 0.451f, 0.541f), Solid | Powder, 20);
        m.mass = 1.6f; m.heatCap = 1.5f; m.conductivity = 0.45f; m.ambient = 0.0005f; m.emissive = 0.6f;
        t[Mat.Gravel] = m;

        m = Base("Базальтовый щебень", Mat.BasaltGravel, new Color(0.263f, 0.278f, 0.353f), Solid | Powder, 20);
        m.mass = 1.8f; m.heatCap = 1.6f; m.conductivity = 0.15f; m.ambient = 0.0005f; m.emissive = 1f;
        m.hotT = 1150; m.hotTo = Mat.Lava;     // same rock as basalt: melts back into lava
        t[Mat.BasaltGravel] = m;

        m = Base("Брёвна", Mat.Logs, new Color(0.522f, 0.314f, 0.196f), Solid | Powder, 20);
        m.mass = 0.5f;                         // pine ~0.5 t/m3: floats
        m.heatCap = 0.6f; m.conductivity = 0.12f; m.ambient = 0.001f; m.emissive = 0.5f;
        Burn(ref m, 280f, WoodFlame, 24000f, 120f, 0.1f);   // firewood: a belt of it keeps a stone furnace going
        Char(ref m, 60f);
        t[Mat.Logs] = m;

        m = Base("Ветки и листва", Mat.Litter, new Color(0.376f, 0.388f, 0.204f), Solid | Powder, 20);
        m.mass = 0.15f; m.heatCap = 0.3f; m.conductivity = 0.06f; m.ambient = 0.002f; m.emissive = 0.3f;
        Burn(ref m, 250f, 700f, 6000f, 30f, 0.03f);     // keeps a furnace at ~500 C: too cool for copper
        Char(ref m, 30f);
        t[Mat.Litter] = m;

        m = Base("Медная руда", Mat.CopperOre, new Color(0.843f, 0.482f, 0.243f), Solid | Powder, 20);
        m.mass = 2.4f; m.heatCap = 1.8f; m.conductivity = 1.0f; m.ambient = 0.0005f; m.emissive = 0.8f;
        m.hotT = 1085; m.hotTo = Mat.MoltenCopper;  // as the metal: ore melting cooler than copper freezes would set at once
        t[Mat.CopperOre] = m;

        m = Base("Оловянная руда", Mat.TinOre, new Color(0.580f, 0.725f, 0.776f), Solid | Powder, 20);
        m.mass = 3.8f; m.heatCap = 1.8f; m.conductivity = 1.2f; m.ambient = 0.0005f; m.emissive = 0.8f;
        m.hotT = 232; m.hotTo = Mat.MoltenTin;      // as the metal, like every ore (the real mineral needs 1630 C)
        t[Mat.TinOre] = m;

        // iron: hematite, dark red to tell it from tin and stone. Melts as the metal does (see copper ore)
        m = Base("Железная жила", Mat.IronVein, new Color(0.659f, 0.259f, 0.200f), Solid, 20);
        m.heatCap = 2.6f; m.conductivity = 4f; m.ambient = 0.0005f; m.emissive = 0.9f;
        m.hotT = 1538; m.hotTo = Mat.MoltenMetal;
        m.yield = 5f;
        t[Mat.IronVein] = m;

        m = Base("Железная руда", Mat.IronOre, new Color(0.706f, 0.302f, 0.216f), Solid | Powder, 20);
        m.mass = 2.8f; m.heatCap = 1.8f; m.conductivity = 1.1f; m.ambient = 0.0005f; m.emissive = 0.8f;
        m.hotT = 1538; m.hotTo = Mat.MoltenMetal;
        t[Mat.IronOre] = m;

        m = Base("Бронзовый лом", Mat.BronzeScrap, new Color(0.745f, 0.565f, 0.294f), Solid | Powder, 20);
        m.mass = 3.6f; m.heatCap = 2.0f; m.conductivity = 4f; m.ambient = 0.001f; m.emissive = 0.9f;
        m.hotT = 950; m.hotTo = Mat.MoltenBronze;
        t[Mat.BronzeScrap] = m;

        // gold: deep, small veins, melts over burning logs like copper
        m = Base("Золотая жила", Mat.GoldVein, new Color(0.878f, 0.675f, 0.200f), Solid, 20);
        m.heatCap = 2.6f; m.conductivity = 60f; m.ambient = 0.0005f; m.emissive = 0.9f;
        m.hotT = 1064; m.hotTo = Mat.MoltenGold;
        m.yield = 5f;
        t[Mat.GoldVein] = m;

        m = Base("Золото", Mat.Gold, new Color(0.910f, 0.725f, 0.259f), Solid, 20);
        m.heatCap = 2.6f; m.conductivity = 75f; m.ambient = 0.002f; m.emissive = 1f;
        m.hotT = 1064; m.hotTo = Mat.MoltenGold;
        t[Mat.Gold] = m;

        m = Base("Золотая руда", Mat.GoldOre, new Color(0.898f, 0.698f, 0.231f), Solid | Powder, 20);
        m.mass = 4f; m.heatCap = 1.6f; m.conductivity = 1.5f; m.ambient = 0.0005f; m.emissive = 0.8f;
        m.hotT = 1064; m.hotTo = Mat.MoltenGold;
        t[Mat.GoldOre] = m;

        // ground with a liquid in its pores. How much is in it only its deposit knows (Deposits); it neither melts nor boils
        m = Base("Водоносный песок", Mat.WaterSand, new Color(0.510f, 0.533f, 0.478f), Solid, 20);
        m.heatCap = 3f; m.conductivity = 1f; m.ambient = 0.0005f; m.emissive = 0.6f; m.yield = 2f;
        t[Mat.WaterSand] = m;

        m = Base("Нефтеносная порода", Mat.OilRock, new Color(0.231f, 0.196f, 0.180f), Solid, 20);
        m.heatCap = 2.6f; m.conductivity = 1f; m.ambient = 0.0005f; m.emissive = 0.6f; m.yield = 5f;
        t[Mat.OilRock] = m;

        // steel: iron that has taken carbon from coal (Dissolve in BuildReactions). Melts a little lower than iron
        m = Base("Сталь", Mat.Steel, new Color(0.427f, 0.498f, 0.612f), Solid, 20);
        m.heatCap = 3.5f; m.conductivity = 25f; m.ambient = 0.002f; m.emissive = 1f;
        m.hotT = 1460; m.hotTo = Mat.MoltenSteel;
        m.beltSpeed = 1.5f;
        t[Mat.Steel] = m;

        m = Base("Стальной лом", Mat.SteelScrap, new Color(0.447f, 0.518f, 0.631f), Solid | Powder, 20);
        m.mass = 3.6f; m.heatCap = 2.1f; m.conductivity = 4f; m.ambient = 0.001f; m.emissive = 0.9f;
        m.hotT = 1460; m.hotTo = Mat.MoltenSteel;
        t[Mat.SteelScrap] = m;

        // glass: sand that has melted and set. Passes little heat; the pick breaks it back into sand
        m = Base("Стекло", Mat.Glass, new Color(0.553f, 0.741f, 0.706f), Solid | Clear, 20);
        m.heatCap = 2.1f; m.conductivity = 1f; m.ambient = 0.001f; m.emissive = 1f;
        m.hotT = GlassMelts; m.hotTo = Mat.MoltenGlass;
        t[Mat.Glass] = m;

        // coal: ~3x the heat of wood per volume, burns hotter (hot enough to melt copper ore), needs ~500 C to catch
        // fire (more than the heat tool gives: it is lit with burning wood)
        m = Base("Уголь", Mat.Coal, new Color(0.125f, 0.129f, 0.173f), Solid, 20);
        m.heatCap = 2.6f; m.conductivity = 0.5f; m.ambient = 0.0005f; m.emissive = 0.9f;
        m.yield = 5f;
        Burn(ref m, 500f, CoalFlame, 40000f, 240f, 0.1f);
        t[Mat.Coal] = m;

        m = Base("Кусковой уголь", Mat.CoalLump, new Color(0.161f, 0.169f, 0.220f), Solid | Powder, 20);
        m.mass = 0.9f;                         // a loose heap floats on liquids (and on lava, where it catches fire)
        m.heatCap = 1.2f; m.conductivity = 0.4f; m.ambient = 0.0005f; m.emissive = 0.9f;
        Burn(ref m, 500f, CoalFlame, 30000f, 150f, 0.08f);     // at 0.25 the ash choked a furnace within six minutes
        t[Mat.CoalLump] = m;

        m = Base("Доски", Mat.Planks, new Color(0.784f, 0.529f, 0.259f), Solid | Powder, 20);
        m.mass = 0.55f;                        // a stack of boards: less air than a log heap, still floats
        m.heatCap = 0.8f; m.conductivity = 0.14f; m.ambient = 0.001f; m.emissive = 0.5f;
        Burn(ref m, 280f, WoodFlame, 12000f, 60f, 0.1f);   // half a log each: a log gives two
        Char(ref m, 40f);
        t[Mat.Planks] = m;

        // charcoal: lighter than coal, catches fire easier and leaves less ash
        m = Base("Древесный уголь", Mat.Charcoal, new Color(0.212f, 0.200f, 0.216f), Solid | Powder, 20);
        m.mass = 0.3f; m.heatCap = 0.7f; m.conductivity = 0.12f; m.ambient = 0.0005f; m.emissive = 0.9f;
        Burn(ref m, CharFrom, 2000f, CharcoalHeat, 250f, 0.04f);
        t[Mat.Charcoal] = m;

        // petroleum coke: nearly pure carbon, hotter than coal and hardly any ash. Kept from air in the hottest of fires it turns
        // into graphite (in life that takes 2500 °C and current)
        m = Base("Нефтяной кокс", Mat.Coke, new Color(0.255f, 0.250f, 0.275f), Solid | Powder, 20);
        m.mass = 0.8f; m.heatCap = 1.1f; m.conductivity = 0.4f; m.ambient = 0.0005f; m.emissive = 0.9f;
        Burn(ref m, 550f, 2200f, 45000f, 190f, 0.01f);
        m.charT = GraphiteFrom; m.charSeconds = 90f; m.charTo = Mat.Graphite; m.charShare = 1f;
        t[Mat.Coke] = m;

        m = Base("Графит", Mat.Graphite, new Color(0.405f, 0.430f, 0.480f), Solid | Powder, 20);
        m.mass = 1.3f; m.heatCap = 1.5f; m.conductivity = 12f; m.ambient = 0.001f; m.emissive = 0.35f;     // it bears more than anything else: a full glow would leave only white of a reactor
        t[Mat.Graphite] = m;

        // pressed carbon, for electrodes and for the bottoms of electric furnaces: conducts and never melts (Arcs.cs)
        foreach (var (id, item, name) in new[] { (Mat.CokeRod, Mat.Coke, "Коксовый блок"), (Mat.GraphiteRod, Mat.Graphite, "Графитовый блок") })
        {
            m = Base(name, id, t[item].color, Solid, 20);
            m.heatCap = 2.4f; m.conductivity = 15f; m.ambient = 0.002f; m.emissive = id == Mat.GraphiteRod ? 0.35f : 1f;
            t[id] = m;
            ItemOf[id] = item;
        }

        // aluminium. Any fire melts bauxite, but what comes of it is no metal yet: the oxygen in it leaves only with the coal of an
        // electrode, under current (arcTo). In life the melt is alumina in cryolite, at 950 °C
        m = Base("Бокситовая жила", Mat.BauxiteVein, new Color(0.735f, 0.480f, 0.395f), Solid, 20);
        m.heatCap = 2.4f; m.conductivity = 1.5f; m.ambient = 0.0005f; m.emissive = 0.8f; m.yield = 5f;
        m.hotT = 960; m.hotTo = Mat.MoltenBauxite;
        t[Mat.BauxiteVein] = m;

        m = Base("Боксит", Mat.Bauxite, new Color(0.805f, 0.555f, 0.460f), Solid | Powder, 20);
        m.mass = 1.7f; m.heatCap = 1.7f; m.conductivity = 1f; m.ambient = 0.0005f; m.emissive = 0.8f;
        m.hotT = 960; m.hotTo = Mat.MoltenBauxite;
        t[Mat.Bauxite] = m;

        m = Base("Застывший боксит", Mat.SetBauxite, new Color(0.640f, 0.450f, 0.400f), Solid, 20);
        m.heatCap = 2.4f; m.conductivity = 1.5f; m.ambient = 0.001f; m.emissive = 1f;
        m.hotT = 960; m.hotTo = Mat.MoltenBauxite;
        t[Mat.SetBauxite] = m;

        // uranium. Only what the enricher has cleaned makes neutrons: a vein in the ground would keep the whole world awake.
        // The fuel does not melt: it is loose already, and falls through a floor that has given way
        m = Base("Урановая жила", Mat.UraniumVein, new Color(0.560f, 0.660f, 0.200f), Solid, 20);
        m.heatCap = 2.4f; m.conductivity = 4f; m.ambient = 0.0005f; m.emissive = 0.8f; m.yield = 5f;
        t[Mat.UraniumVein] = m;

        m = Base("Урановая руда", Mat.UraniumOre, new Color(0.630f, 0.730f, 0.250f), Solid | Powder, 20);
        m.mass = 3f; m.heatCap = 1.8f; m.conductivity = 1.5f; m.ambient = 0.0005f; m.emissive = 0.8f;
        t[Mat.UraniumOre] = m;

        m = Base("Очищенный уран", Mat.Uranium, new Color(0.420f, 0.780f, 0.380f), Solid | Powder, 20);
        m.mass = 9f; m.heatCap = 6f; m.conductivity = 10f; m.ambient = 0.0005f; m.emissive = 0.5f;
        m.neutronPass = 1f; m.neutronLoss = 0.06f; m.fission = 1.7f; m.spentTo = Mat.SpentFuel;
        t[Mat.Uranium] = m;

        m = Base("Отработанное топливо", Mat.SpentFuel, new Color(0.400f, 0.415f, 0.375f), Solid | Powder, 20);
        m.mass = 9f; m.heatCap = 6f; m.conductivity = 10f; m.ambient = 0.0005f; m.emissive = 0.5f;
        m.neutronPass = 1f; m.neutronLoss = 0.03f;      // hardly in the way: a reactor runs on until about half of its fuel is gone
        t[Mat.SpentFuel] = m;

        // graphite does not melt. An arc of 3000 °C does not light it, only a reactor gets hotter; without air it bears that too
        foreach (int id in new[] { Mat.Graphite, Mat.GraphiteRod })
        {
            t[id].neutronPass = 0.8f; t[id].neutronLoss = 0.015f; t[id].moderates = 1f;
            Burn(ref t[id], 3100f, 3300f, 60000f, 300f, 0.02f);
        }

        m = Base("Алюминий", Mat.Aluminium, new Color(0.735f, 0.775f, 0.820f), Solid, 20);
        m.heatCap = 2.4f; m.conductivity = 60f; m.ambient = 0.002f; m.emissive = 1f;
        m.hotT = 660; m.hotTo = Mat.MoltenAluminium;
        t[Mat.Aluminium] = m;
        Ingot("Алюминиевые слитки", Mat.AluminiumIngot, Mat.Aluminium, 1.7f);

        Ingot("Железные слитки", Mat.IronIngot, Mat.Metal, 4.5f);
        Ingot("Медные слитки", Mat.CopperIngot, Mat.Copper, 5f);
        Ingot("Оловянные слитки", Mat.TinIngot, Mat.Tin, 4f);
        Ingot("Бронзовые слитки", Mat.BronzeIngot, Mat.Bronze, 4.8f);
        Ingot("Стальные слитки", Mat.SteelIngot, Mat.Steel, 4.5f);
        Ingot("Золотые слитки", Mat.GoldIngot, Mat.Gold, 9f);
        Ingot("Стеклянные слитки", Mat.GlassIngot, Mat.Glass, 2f);

        // a stack of ingots: the metal's own values with a third of the volume air; melts like the metal
        void Ingot(string name, int id, int metal, float mass)
        {
            var s = t[metal];
            var i = Base(name, id, s.color, Solid | Powder, 20);
            i.mass = mass; i.heatCap = s.heatCap * 0.65f; i.conductivity = s.conductivity * 0.3f;
            i.ambient = s.ambient; i.emissive = s.emissive;
            i.hotT = s.hotT; i.hotTo = s.hotTo;
            t[id] = i;
            ItemOf[metal] = id;
            Sound[id] = HitSound.Stone;
        }

        // Rocks of the deep, each harder than the one above it (Mine, WorldConfig.strata). None of them melts; what sets them
        // apart is how they pass heat: slate and obsidian keep it in (walls of furnaces), granite and most of all quartzite
        // let it through (their floors). By nature quartz conducts best of all rock, volcanic glass worst.
        Rock("Сланец", Mat.Slate, Mat.SlateRubble, "Сланцевый щебень", new Color(0.275f, 0.345f, 0.345f), 2.1f, 0.45f, 1.5f, 7, 1);
        Rock("Гранит", Mat.Granite, Mat.GraniteRubble, "Гранитный щебень", new Color(0.486f, 0.384f, 0.392f), 2.3f, 4f, 1.7f, 11, 2);
        Rock("Кварцит", Mat.Quartzite, Mat.QuartziteRubble, "Кварцитовый щебень", new Color(0.655f, 0.627f, 0.580f), 2.4f, 12f, 1.7f, 15, 3);
        Rock("Обсидиан", Mat.Obsidian, Mat.ObsidianRubble, "Обсидиановый щебень", new Color(0.129f, 0.102f, 0.169f), 1.9f, 0.1f, 1.5f, 20, 4);

        m = t[Mat.Stone];
        m.color = new Color(0.36f, 0.43f, 0.51f); m.yield = 1f; m.beltSpeed = 1f;
        t[Mat.Spring] = m;
        Names[Mat.Spring] = "Родник";
        Grade[Mat.Spring] = NoDrill;

        void Rock(string name, int id, int rubble, string loose, Color c, float heatCap, float conductivity, float bulk, int hits, int grade)
        {
            var s = Base(name, id, c, Solid, 20);
            s.heatCap = heatCap; s.conductivity = conductivity; s.ambient = 0.0005f; s.emissive = 0.6f; s.yield = 2f;
            t[id] = s;
            var r = Base(loose, rubble, Color.Lerp(c, Color.white, 0.08f), Solid | Powder, 20);        // as gravel to stone: a third of the volume is air
            r.mass = bulk; r.heatCap = heatCap * 0.75f; r.conductivity = conductivity * 0.35f; r.ambient = 0.0005f; r.emissive = 0.6f;
            t[rubble] = r;
            Mine(id, hits, rubble, HitSound.Stone, grade);
            Sound[rubble] = HitSound.Dirt;
        }

        // wood ash: light and a good heat insulator, does not melt or burn. Smothers a fire if it is not cleared away
        m = Base("Зола", Mat.Ash, new Color(0.565f, 0.557f, 0.573f), Solid | Powder, 20);
        m.mass = 0.8f; m.heatCap = 0.8f; m.conductivity = 0.15f; m.ambient = 0.001f; m.emissive = 0.5f;
        t[Mat.Ash] = m;
        Sound[Mat.Ash] = HitSound.Dirt;

        // young trees with a ball of soil at the root
        m = Base("Саженцы", Mat.Sapling, new Color(0.396f, 0.514f, 0.278f), Solid | Powder, 20);
        m.mass = 0.4f; m.heatCap = 0.6f; m.conductivity = 0.1f; m.ambient = 0.002f; m.emissive = 0.3f;
        Burn(ref m, 250f, 700f, 6000f, 30f, 0.03f);
        t[Mat.Sapling] = m;
        Sound[Mat.Sapling] = HitSound.Wood;

        // what each natural material crumbles into, clicks to break it, hit sound
        Mine(Mat.Wood, 5, Mat.Logs, HitSound.Wood);
        Mine(Mat.Leaves, 3, Mat.Litter, HitSound.Wood);
        Mine(Mat.Dirt, 3, Mat.LooseDirt, HitSound.Dirt);
        Mine(Mat.Stone, 6, Mat.Gravel, HitSound.Stone);
        Mine(Mat.Basalt, 8, Mat.BasaltGravel, HitSound.Stone, 1);
        Mine(Mat.Copper, 10, Mat.CopperOre, HitSound.Stone);
        Mine(Mat.Tin, 10, Mat.TinOre, HitSound.Stone);
        Mine(Mat.IronVein, 12, Mat.IronOre, HitSound.Stone, 1);
        Mine(Mat.GoldVein, 10, Mat.GoldOre, HitSound.Stone);
        Mine(Mat.Coal, 8, Mat.CoalLump, HitSound.Stone);
        Mine(Mat.BauxiteVein, 12, Mat.Bauxite, HitSound.Stone, 2);
        Mine(Mat.SetBauxite, 8, Mat.Bauxite, HitSound.Stone);
        Mine(Mat.UraniumVein, 14, Mat.UraniumOre, HitSound.Stone, 3);
        Mine(Mat.Aluminium, 10, Mat.AluminiumIngot, HitSound.Stone);     // there is no scrap of it
        Mine(Mat.CokeRod, 8, Mat.Coke, HitSound.Stone);
        Mine(Mat.GraphiteRod, 8, Mat.Graphite, HitSound.Stone);
        Mine(Mat.WaterSand, 5, Mat.Sand, HitSound.Dirt);
        Mine(Mat.OilRock, 8, Mat.Gravel, HitSound.Stone);
        // metals that are not in the ground: melt that has set. Copper and tin set into the same cubes as their veins
        Mine(Mat.Metal, 12, Mat.IronOre, HitSound.Stone, 1);
        Mine(Mat.Bronze, 10, Mat.BronzeScrap, HitSound.Stone);
        Mine(Mat.Steel, 14, Mat.SteelScrap, HitSound.Stone, 1);
        Mine(Mat.Gold, 10, Mat.GoldOre, HitSound.Stone);
        Mine(Mat.Glass, 6, Mat.Sand, HitSound.Stone);
        Sound[Mat.Sand] = HitSound.Dirt;
        for (int i = Mat.LooseDirt; i <= Mat.TinOre; i++) Sound[i] = HitSound.Dirt;
        Sound[Mat.UraniumOre] = Sound[Mat.Uranium] = Sound[Mat.SpentFuel] = Sound[Mat.Coke] = Sound[Mat.Graphite] = Sound[Mat.Bauxite] = Sound[Mat.CoalLump] = Sound[Mat.Charcoal] = Sound[Mat.IronOre] = Sound[Mat.GoldOre] = Sound[Mat.BronzeScrap] = Sound[Mat.SteelScrap] = HitSound.Dirt;
        Sound[Mat.Planks] = HitSound.Wood;

        // ---- liquids & gases (particles)
        m = Base("Вода", Mat.Water, new Color(0.173f, 0.323f, 0.438f, 0.62f), Fluid, 20);
        m.mass = 1f; m.viscosity = 1f; m.heatCap = 4.2f; m.conductivity = 5f;   // boosted: stands in for convective boiling
        m.expansion = 0.0008f; m.ambient = 0.003f;
        m.hotT = 100; m.hotTo = Mat.Steam; m.hotLatent = SteamHeat * GasExpansion;
        t[Mat.Water] = m;

        m = Base("Пар", Mat.Steam, new Color(0.88f, 0.90f, 0.94f, 0.5f), Fluid | Gas, 100);
        // behaves like a light, viscous, slightly cohesive liquid that "falls upwards": it pools under
        // the boiler roof, leaves through the chimney as one stream and rises slowly as a plume
        m.mass = 0.15f; m.restScale = 0.85f; m.stiffness = 0.5f; m.viscosity = 10f; m.cohesion = 0.4f;
        m.gravity = -0.5f; m.drag = 0.6f; m.maxSpeed = 30f;
        m.heatCap = 2.0f; m.conductivity = 0.05f; m.ambient = 0.002f;   // poor conductor: a hot plate barely superheats it
        m.condenseK = 3f;       // but it condenses readily on a colder wall (film condensation is very efficient)
        m.coldT = 100; m.coldTo = Mat.Water; m.coldLatent = SteamHeat * 4.2f / 2f;  // = the heat that boiled it
        m.coldKeep = 1f / GasExpansion;
        m.windDrag = 0.5f;      // carried along by moving air (stronger slows the chimney jet too much)
        t[Mat.Steam] = m;

        m = Base("Лава", Mat.Lava, new Color(0.35f, 0.07f, 0.02f, 1f), Fluid, 1200);
        m.mass = 2.6f; m.viscosity = 40f; m.heatCap = 14f; m.conductivity = 6f;   // stores a lot of heat: stays hot long
        m.expansion = 0.0002f; m.ambient = 0.0005f; m.emissive = 1f;
        m.coldT = 680; m.coldTo = Mat.Slag;
        m.coldKeep = 0.1f;      // cooling lava leaves ~10x less slag than its volume
        m.airContact = 0.1f;    // free air barely cools it: no quick crust, the pool stays hot
        m.windDrag = 0.01f;
        t[Mat.Lava] = m;

        // cooled lava: heavy sand-like sediment, sinks below lava, carried along by flows
        m = Base("Шлак", Mat.Slag, new Color(0.27f, 0.23f, 0.21f, 1f), Fluid | Granular, 300);
        m.mass = 3.6f; m.viscosity = 6f; m.heatCap = 2.5f; m.conductivity = 3f; m.cohesion = 0f;
        m.ambient = 0.002f; m.emissive = 1f;
        m.hotT = 850; m.hotTo = Mat.Lava;   // re-melts in hot lava
        t[Mat.Slag] = m;

        m = Base("Нефть", Mat.Oil, new Color(0.32f, 0.22f, 0.07f, 0.9f), Fluid, 20);
        // lighter than water and yet much thicker: weight and thickness are two different things. Up to about 6 the eye sees no
        // difference to water, at 25 it splashes half as high, at 80 it creeps (-flowtest)
        m.mass = 0.8f; m.viscosity = 25f; m.heatCap = 2.0f; m.conductivity = 0.15f; m.ambient = 0.002f;
        t[Mat.Oil] = m;

        // what the column makes of oil: 4 parts of fuel oil, 3 of diesel, 2 of petrol, 1 of gas. They layer by themselves
        m = Base("Мазут", Mat.Mazut, new Color(0.105f, 0.088f, 0.095f, 0.98f), Fluid, 20);
        m.mass = 0.95f; m.viscosity = 80f; m.heatCap = 2.0f; m.conductivity = 0.15f; m.ambient = 0.002f;
        t[Mat.Mazut] = m;

        m = Base("Дизель", Mat.Diesel, new Color(0.62f, 0.55f, 0.16f, 0.82f), Fluid, 20);
        m.mass = 0.84f; m.viscosity = 2f; m.heatCap = 2.0f; m.conductivity = 0.15f; m.ambient = 0.002f;
        t[Mat.Diesel] = m;

        m = Base("Бензин", Mat.Petrol, new Color(0.90f, 0.56f, 0.30f, 0.72f), Fluid, 20);
        m.mass = 0.72f; m.viscosity = 0.8f; m.heatCap = 2.0f; m.conductivity = 0.15f; m.ambient = 0.002f;
        t[Mat.Petrol] = m;

        // the middle fraction of fuel oil that has gone through the column once more: green, or nobody would tell it from diesel
        m = Base("Масло", Mat.LubeOil, new Color(0.30f, 0.44f, 0.15f, 0.92f), Fluid, 20);
        m.mass = 0.89f; m.viscosity = 35f; m.heatCap = 2.0f; m.conductivity = 0.15f; m.ambient = 0.002f;
        t[Mat.LubeOil] = m;

        // Gases that a steam cracker is about. In life they cannot be seen; here each has a colour of its own, steam is white.
        // They behave as steam does, but nothing makes them liquid again
        Vapour("Газ", Mat.OilGas, new Color(0.26f, 0.62f, 1f, 0.5f));
        Vapour("Этилен", Mat.Ethylene, new Color(1f, 0.80f, 0.16f, 0.5f));
        void Vapour(string name, int id, Color c)
        {
            var g = Base(name, id, c, Fluid | Gas, 20);
            g.mass = 0.17f; g.restScale = 0.85f; g.stiffness = 0.5f; g.viscosity = 10f; g.cohesion = 0.4f;
            g.gravity = -0.45f; g.drag = 0.6f; g.maxSpeed = 30f;
            g.heatCap = 2.0f; g.conductivity = 0.3f; g.ambient = 0.002f; g.windDrag = 0.5f;
            t[id] = g;
        }
        // Steam cracking. In life it takes 800 °C and no air at all; a tank in the game cannot be emptied of air, so it goes on at
        // what steam brings along, and the limit is where the stuff catches fire by itself (these are real)
        Cracks(Mat.OilGas, 1f, 550f);
        Cracks(Mat.Petrol, 0.5f, 280f);
        t[Mat.Ethylene].fireT = 430f; t[Mat.Ethylene].fireHeat = GasFire;
        void Cracks(int id, float keep, float fire) { t[id].reactT = CrackFrom; t[id].reactKeep = keep; t[id].fireT = fire; t[id].fireHeat = GasFire; }
        // polyethylene: 80-100 °C in life; above 150 the granules would melt together
        t[Mat.Ethylene].setTo = Mat.Plastic; t[Mat.Ethylene].setFrom = SetFrom; t[Mat.Ethylene].setUpTo = SetUpTo;
        t[Mat.Ethylene].setSeconds = 25f; t[Mat.Ethylene].setHeat = 600f;
        t[Mat.Steam].reactKeep = 0f;

        m = Base("Пластик", Mat.Plastic, new Color(0.925f, 0.935f, 0.900f), Solid | Powder, 20);
        m.mass = 0.55f; m.heatCap = 0.9f; m.conductivity = 0.1f; m.ambient = 0.001f; m.emissive = 0.3f;     // floats
        Burn(ref m, 350f, 1200f, 24000f, 60f, 0f);
        t[Mat.Plastic] = m;
        Sound[Mat.Plastic] = HitSound.Dirt;

        // Melts are thick and heavy: they creep and slump, a splash falls back at once. Thinner than lava, so that they still
        // get down a trough before they set
        m = Base("Медь (расплав)", Mat.MoltenCopper, new Color(0.85f, 0.45f, 0.25f, 1f), Fluid, 1450);
        m.mass = 4.5f; m.viscosity = MeltViscosity; m.gravity = MeltGravity; m.heatCap = 3.4f; m.conductivity = 20f; m.ambient = 0.004f; m.emissive = 1f;
        m.coldT = 1055; m.coldTo = Mat.Copper;
        m.coldLatent = 2500; m.airContact = 0.1f;   // as with lava: a thin stream must get down a trough before it sets
        t[Mat.MoltenCopper] = m;

        m = Base("Олово (расплав)", Mat.MoltenTin, new Color(0.72f, 0.74f, 0.78f, 1f), Fluid, 700);
        m.mass = 3.5f; m.viscosity = MeltViscosity; m.gravity = MeltGravity; m.heatCap = 1.7f; m.conductivity = 10f; m.ambient = 0.004f; m.emissive = 1f;
        m.coldT = 220; m.coldTo = Mat.Tin;
        t[Mat.MoltenTin] = m;

        m = Base("Бронза (расплав)", Mat.MoltenBronze, new Color(0.82f, 0.62f, 0.32f, 1f), Fluid, 1100);
        m.mass = 4.4f; m.viscosity = MeltViscosity; m.gravity = MeltGravity; m.heatCap = 3.2f; m.conductivity = 12f; m.ambient = 0.004f; m.emissive = 1f;
        m.coldT = 920; m.coldTo = Mat.Bronze; m.coldLatent = 2500; m.airContact = 0.1f;
        t[Mat.MoltenBronze] = m;

        m = Base("Железо (расплав)", Mat.MoltenMetal, new Color(0.80f, 0.52f, 0.36f, 1f), Fluid, 1650);
        m.mass = 7.0f; m.viscosity = MeltViscosity; m.gravity = MeltGravity; m.heatCap = 3.5f; m.conductivity = 15f; m.ambient = 0.004f; m.emissive = 1f;
        m.coldT = 1500; m.coldTo = Mat.Metal; m.coldLatent = 2500; m.airContact = 0.1f;
        t[Mat.MoltenMetal] = m;

        m = Base("Сталь (расплав)", Mat.MoltenSteel, new Color(0.86f, 0.66f, 0.50f, 1f), Fluid, 1600);
        m.mass = 7.0f; m.viscosity = MeltViscosity; m.gravity = MeltGravity; m.heatCap = 3.5f; m.conductivity = 15f; m.ambient = 0.004f; m.emissive = 1f;
        m.coldT = 1420; m.coldTo = Mat.Steel; m.coldLatent = 2500; m.airContact = 0.1f;
        t[Mat.MoltenSteel] = m;

        m = Base("Золото (расплав)", Mat.MoltenGold, new Color(0.98f, 0.74f, 0.24f, 1f), Fluid, 1250);
        m.mass = 9f; m.viscosity = MeltViscosity; m.gravity = MeltGravity; m.heatCap = 2.9f; m.conductivity = 18f; m.ambient = 0.004f; m.emissive = 1f;
        m.coldT = 1040; m.coldTo = Mat.Gold; m.coldLatent = 2500; m.airContact = 0.1f;
        t[Mat.MoltenGold] = m;

        // lighter than the metal that comes of it, so the metal gathers at the bottom
        m = Base("Боксит (расплав)", Mat.MoltenBauxite, new Color(0.88f, 0.48f, 0.34f, 1f), Fluid, 1050);
        m.mass = 1.9f; m.viscosity = MeltViscosity; m.gravity = MeltGravity; m.heatCap = 2.6f; m.conductivity = 12f; m.ambient = 0.004f; m.emissive = 1f;
        m.coldT = 930; m.coldTo = Mat.SetBauxite; m.coldLatent = 2500; m.airContact = 0.1f;
        m.arcTo = Mat.MoltenAluminium;
        t[Mat.MoltenBauxite] = m;

        m = Base("Алюминий (расплав)", Mat.MoltenAluminium, new Color(0.80f, 0.85f, 0.92f, 1f), Fluid, 900);
        m.mass = 2.5f; m.viscosity = MeltViscosity; m.gravity = MeltGravity; m.heatCap = 2.6f; m.conductivity = 20f; m.ambient = 0.004f; m.emissive = 1f;
        m.coldT = 640; m.coldTo = Mat.Aluminium; m.coldLatent = 2500; m.airContact = 0.1f;
        t[Mat.MoltenAluminium] = m;

        foreach (int id in new[] { Mat.Metal, Mat.Copper, Mat.Tin, Mat.Bronze, Mat.Steel, Mat.Gold, Mat.Aluminium, Mat.CokeRod, Mat.GraphiteRod,
                                   Mat.MoltenMetal, Mat.MoltenCopper, Mat.MoltenTin, Mat.MoltenBronze, Mat.MoltenSteel, Mat.MoltenGold, Mat.MoltenAluminium }) t[id].flags |= Conducts;

        // thicker than metals and much lighter: it floats on them
        m = Base("Стекло (расплав)", Mat.MoltenGlass, new Color(0.60f, 0.78f, 0.72f, 1f), Fluid, 1400);
        m.mass = 2.4f; m.viscosity = MeltViscosity; m.gravity = MeltGravity; m.heatCap = 2.4f; m.conductivity = 10f; m.ambient = 0.004f; m.emissive = 1f;
        m.coldT = GlassSets; m.coldTo = Mat.Glass; m.coldLatent = 2500; m.airContact = 0.1f;
        t[Mat.MoltenGlass] = m;

        for (int i = 0; i < Mat.Count; i++)
        {
            solid[i] = (t[i].flags & Solid) != 0;
            conducts[i] = (t[i].flags & Conducts) != 0;
            powder[i] = (t[i].flags & Powder) != 0;
            liquid[i] = (t[i].flags & (Fluid | Gas | Granular)) == Fluid;
            grain[i] = (t[i].flags & Granular) != 0;
            gas[i] = (t[i].flags & Gas) != 0;
            if (powder[i]) ItemOf[i] = i;
            if (IsFuel(t[i]) && i < 64) Fuels |= 1ul << i;
        }
        foreach (var f in MachineSystem.Fuels) Fuels |= 1ul << f.mat;
        for (int i = 0; i < Mat.Count; i++) t[i].wallShare = BuildCatalog.WallPaid(t, i, ItemOf[i]);
        return t;
    }

    /// Liquid + liquid reactions: (a touching b) -> a becomes product with given probability per substep and touching pair.
    /// Liquid + cube: see Dissolve; those are looked up in HeatApply.
    public static Vector2[] BuildReactions()
    {
        var r = new Vector2[Mat.Count * Mat.Count];
        // Both see the same pairs, so the rates set the proportion: `parts` of a are used up for every one of b, and what
        // is left over stays as it is. Keep the rates low: at high ones a particle with many partners counts only once.
        void Alloy(int a, int b, int product, float parts, float rate)
        {
            r[a * Mat.Count + b] = new Vector2(product, rate * parts);
            r[b * Mat.Count + a] = new Vector2(product, rate);
            foreach (int m in new[] { a, b }) r[m * Mat.Count + product] = r[product * Mat.Count + m] = new Vector2(0, 1);   // no product: they only mix
        }
        // A melt eats up the cubes of `solid` it touches: `parts` cubes of it become the product for each one, a particle at a
        // neighbour turns with probability `rate` a second. Row 0 says that this liquid does so at all.
        void Dissolve(int liquid, int solid, int product, float parts, float rate)
        {
            r[liquid * Mat.Count] = new Vector2(1, 0);
            r[liquid * Mat.Count + solid] = new Vector2(product, rate);
            r[solid * Mat.Count + liquid] = new Vector2(0, 1f / (parts * FluidSim.PartPerCube));      // the cube's lot at each particle
            r[liquid * Mat.Count + product] = r[product * Mat.Count + liquid] = new Vector2(0, 1);
        }
        // bell metal, 78 : 22 by weight, is 3 : 1 by volume, and the game counts cubes
        Alloy(Mat.MoltenCopper, Mat.MoltenTin, Mat.MoltenBronze, 3f, 0.005f);
        // carburizing. Coal floats: from below the iron takes it, on top it meets the air and burns, so more than 1 : 4 is needed
        Dissolve(Mat.MoltenMetal, Mat.CoalLump, Mat.MoltenSteel, 4f, 0.5f);
        Dissolve(Mat.MoltenMetal, Mat.Charcoal, Mat.MoltenSteel, 4f, 0.5f);
        Dissolve(Mat.MoltenMetal, Mat.Coke, Mat.MoltenSteel, 4f, 0.5f);
        // steam cracking. In life steam only thins the stuff, but a closed tank that boils would soon be crammed with it: here a
        // particle of steam is gone for every one of ethylene (its reactKeep is 0)
        r[Mat.OilGas * Mat.Count + Mat.Steam] = r[Mat.Petrol * Mat.Count + Mat.Steam] = r[Mat.Steam * Mat.Count + Mat.OilGas] = new Vector2(Mat.Ethylene, CrackRate);
        r[Mat.Steam * Mat.Count + Mat.Petrol] = new Vector2(Mat.Ethylene, CrackRate * 0.5f);
        foreach (var (a, b) in new[] { (Mat.OilGas, Mat.Ethylene), (Mat.Steam, Mat.Ethylene), (Mat.Steam, Mat.OilGas) })
            foreach (int k in new[] { a * Mat.Count + b, b * Mat.Count + a }) if (r[k].x < 0.5f) r[k] = new Vector2(0, 1);
        return r;
    }

    static readonly bool[] solid = new bool[Mat.Count], powder = new bool[Mat.Count], liquid = new bool[Mat.Count], grain = new bool[Mat.Count], conducts = new bool[Mat.Count], gas = new bool[Mat.Count];
    /// Current runs through it: metals, their melts, coal rods.
    public static bool IsConductor(int id) => id > 0 && id < Mat.Count && conducts[id];
    /// Flows: water, oil, lava, melts (not steam, not slag).
    public static bool IsLiquid(int id) => id > 0 && id < Mat.Count && liquid[id];
    public static bool IsGas(int id) => id > 0 && id < Mat.Count && gas[id];
    /// Slag: a sediment of particles, neither a cube nor a liquid.
    public static bool IsGrain(int id) => id > 0 && id < Mat.Count && grain[id];
    public static bool IsSolid(int id) => id > 0 && id < Mat.Count && solid[id];
}
