using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

/// Sandbox editor: camera, brush tools, UI panel and an optional automated test mode.
/// Created automatically on scene load, so the scene itself can stay empty.
public partial class SandboxApp : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (FindAnyObjectByType<SandboxApp>() == null) new GameObject("SandboxApp").AddComponent<SandboxApp>();
    }

    enum Tool { None, Paint, Collect, Heat, Cool }   // debug brushes (left panel)

    static readonly string[] ToolNames = { "Кисть", "Сбор", "Нагрев", "Охлажд." };
    static readonly int[] Palette =
    {
        Mat.Water, Mat.Lava, Mat.Steam, Mat.Oil, Mat.Slag,
        Mat.MoltenCopper, Mat.MoltenTin, Mat.MoltenBronze, Mat.MoltenMetal,
        Mat.Stone, Mat.Metal, Mat.Basalt, Mat.Copper, Mat.Tin, Mat.Bronze,
        Mat.Dirt, Mat.Wood, Mat.Leaves, Mat.Sand,
        Mat.LooseDirt, Mat.Gravel, Mat.BasaltGravel, Mat.Logs, Mat.Litter, Mat.CopperOre, Mat.TinOre, Mat.IronVein, Mat.IronOre, Mat.BronzeScrap,
        Mat.Coal, Mat.CoalLump, Mat.Planks,
        Mat.IronIngot, Mat.CopperIngot, Mat.TinIngot, Mat.BronzeIngot, Mat.Ash, Mat.Sapling,
    };

    /// What the debug collect brush has picked up: a natural cube gives its material's yield, a built one 1,
    /// liquids count in cube volumes. Only a counter: the player's goods are what lies in the storages.
    readonly float[] inventory = new float[Mat.Count];

    FluidSim sim;
    FluidRenderer render;
    Weather weather;
    BuildUI build;
    PlayerTools tools;
    DrillSystem drills;
    ValveSystem valves;
    MachineSystem machines;
    ConstructionSystem sites;
    GameAudio sfx;
    Upgrades ups;
    UpgradeScreen web;
    InfoOverlay info;
    BlockTip tip;
    /// Sound is off by default (debug panel: "Звук"), switched on to test the sounds.
    bool soundOn;
    Color[] matColors;
    string[] paletteNames, paletteLabels;
    /// Debug panel on the left (Z). Visible for now; later the game starts with it hidden.
    bool showDebug = true, showIcons;
    Rect drillPanel;

    Vector2 camPos;
    float ppc = 3f;
    Vector3 lastMouse;
    Vector2 lastBrushWorld;
    bool strokeOnUI;

    Tool tool = Tool.None;
    int material = Mat.Water;
    float brushRadius = 6f;
    bool paused, heatView, airView, showHelp = true;
    Rect panelRect;
    float fps = 60f;

    // autotest: -autotest <seconds> -shotdir <dir> -shotevery <seconds>
    float autotestSeconds = -1f, shotEvery = 10f, nextShot, nextLog;
    string shotDir;
    int quitFrames = -1, heatShot, toolStage;
    bool toolsTest, showUiInTest, mineTest;

    /// Exercises brushes: density layering (oil vs water), alloy reaction and the eraser.
    // -bench <start seconds>: time GPU phases for 120 frames after the given moment, write to log
    float benchStart = -1f;
    int benchFrames;
    void Bench()
    {
        if (benchStart < 0) return;
        float t = Time.timeSinceLevelLoad;
        if (!GpuTimer.Enabled && t >= benchStart) { GpuTimer.Enabled = true; GpuTimer.Reset(); benchFrames = 0; }
        else if (GpuTimer.Enabled && ++benchFrames >= 120)
        {
            GpuTimer.Enabled = false;
            benchStart = -1f;
            File.AppendAllText(Path.Combine(shotDir, "log.txt"), $"BENCH particles={sim.AliveParticles}\n" + GpuTimer.Report());
        }
    }

    void ToolsTest(float t)
    {
        if (toolStage == 0 && t > 2f)
        {
            sim.FillRect(SR(396, 12, 4, 44), Mat.Stone);   // right cup
            sim.FillRect(SR(464, 12, 4, 44), Mat.Stone);
            sim.FillRect(SR(20, 12, 4, 44), Mat.Stone);    // left cup
            sim.FillRect(SR(84, 12, 4, 44), Mat.Stone);
            toolStage = 1;
        }
        else if (toolStage == 1 && t > 2.5f)
        {
            sim.Paint(SP(432, 24), 10, Mat.Oil);           // oil first, water on top: water must sink
            sim.Paint(SP(52, 22), 9, Mat.MoltenCopper);
            toolStage = 2;
        }
        else if (toolStage == 2 && t > 3.5f)
        {
            sim.Paint(SP(432, 44), 10, Mat.Water);
            sim.Paint(SP(52, 42), 9, Mat.MoltenTin);
            toolStage = 3;
        }
        else if (toolStage == 3 && t > 12f)
        {
            sim.Collect(SP(466, 30), 4);                   // punch a hole in the right cup wall
            toolStage = 4;
        }
        else if (toolStage >= 4 && toolStage < 12 && t > 20f + (toolStage - 4) * 1.5f)
        {
            sim.Paint(SP(144, 80), 12, Mat.Lava);          // pour fresh lava into the basin
            toolStage++;
        }
        else if (toolStage == 12 && t > 34f)
        {
            sim.Collect(new Vector2(ScenePresets.Origin.x - 300, ScenePresets.BaseSurface + 30), 14);   // chop into a tree / dig
            toolStage++;
        }
    }

    bool radTest;
    int radStage;
    readonly float[] radT = new float[4];   // tank block, open block, air under the tank roof, air at the same height in the open
    /// Heat-exchange check (-radtest): empty world, a sealed copper box with fins, filled with steam twice.
    void RadTest(float t)
    {
        const int x0 = 1200, y0 = 1500;
        if (radStage == 0 && t > 1f)
        {
            sim.Clear();
            sim.FillRect(new RectInt(x0, y0, 24, 2), Mat.Copper);
            sim.FillRect(new RectInt(x0, y0 + 22, 24, 2), Mat.Copper);
            sim.FillRect(new RectInt(x0, y0, 2, 24), Mat.Copper);
            sim.FillRect(new RectInt(x0 + 22, y0, 2, 24), Mat.Copper);
            for (int y = y0; y < y0 + 24; y += 6)        // fins: one cube thick, two cubes apart
            {
                sim.FillRect(new RectInt(x0 - 14, y, 14, 2), Mat.Copper);
                sim.FillRect(new RectInt(x0 + 24, y, 14, 2), Mat.Copper);
            }
            for (int x = x0; x < x0 + 24; x += 6) sim.FillRect(new RectInt(x, y0 + 24, 2, 12), Mat.Copper);
            // convection check: the same heated metal block in a sealed stone tank and in the open
            sim.FillRect(new RectInt(x0 + 60, y0, 32, 2), Mat.Stone);
            sim.FillRect(new RectInt(x0 + 60, y0 + 26, 32, 2), Mat.Stone);
            sim.FillRect(new RectInt(x0 + 60, y0, 2, 28), Mat.Stone);
            sim.FillRect(new RectInt(x0 + 90, y0, 2, 28), Mat.Stone);
            sim.FillRect(new RectInt(x0 + 72, y0 + 2, 6, 4), Mat.Metal);
            sim.FillRect(new RectInt(x0 + 116, y0, 32, 2), Mat.Stone);
            sim.FillRect(new RectInt(x0 + 128, y0 + 2, 6, 4), Mat.Metal);
            camPos = new Vector2(x0 + 60, y0 + 30) - new Vector2(Screen.width, Screen.height) * 0.5f / 7f;
            ppc = 7f;
            radStage = 1;
        }
        else if ((radStage == 1 && t > 1.5f) || (radStage == 2 && t > 25f))
        {
            sim.Paint(new Vector2(x0 + 12, y0 + 12), 9.5f, Mat.Steam);
            radStage++;
        }
        if (radStage >= 1)
        {
            sim.ReadCellTemp(x0 + 74, y0 + 4, v => radT[0] = v);
            sim.ReadCellTemp(x0 + 130, y0 + 4, v => radT[1] = v);
            sim.ReadCellTemp(x0 + 74, y0 + 24, v => radT[2] = v);
            sim.ReadCellTemp(x0 + 130, y0 + 24, v => radT[3] = v);
        }
        if (radStage >= 1 && t < 15f)
        {
            sim.Heat(new Vector2(x0 + 75, y0 + 4f), 3.5f, 60f);
            sim.Heat(new Vector2(x0 + 131, y0 + 4f), 3.5f, 60f);
        }
    }

    // ------------------------------------------------------------ smelter on wood
    bool smeltTest;
    int smeltStage, smeltFuel = Mat.Logs, smeltLen, smeltTrough = Mat.Stone, smeltFloor = 2, smeltLogs, smeltOre, smeltFeed = 1;
    bool smeltBeam;                            // plain platforms in place of the troughs
    int[] smeltOres = { Mat.CopperOre };      // dropped in turn; two different ores make bronze
    int SmeltMelt => smeltOres.All(o => sim.MatTable[o].hotTo == sim.MatTable[smeltOres[0]].hotTo) ? sim.MatTable[smeltOres[0]].hotTo : Mat.MoltenBronze;
    int SmeltIngot => Array.Find(Recipes.Caster, r => r.inMat[0] == SmeltMelt).outMat[0];
    int SmeltOreLeft => smeltOres.Distinct().Sum(o => sim.MatCount[o]);
    float smeltNext, smeltOreNext, smeltMapNext = 20f;
    readonly float[] smeltT = new float[6];   // fire, partition top, ore bed, trough floor at its start and end, first belt behind the machine
    Machine testCaster;

    /// The whole copper chain on wood (-smelttest), built from ordinary parts in an empty world:
    /// logs drop off a belt through a valve in the top left of a stone fire chamber and are lit once with the heat
    /// tool; its floor is a stone belt that carries the ash out through a filter valve. Above it, behind a stone
    /// partition, ore drops in through a valve in the roof and melts; a filter valve lets only molten copper out into stone
    /// troughs that run down to a casting machine; stone belts carry the hot ingots off.
    /// -smeltfuel <material>, -smeltfeed <cubes every 2 s>, -smeltlen <extra trough tiles>, -smelttrough <material>, -smeltfloor <partition cubes>,
    /// -smeltore <material,material,...>: 37 iron ore; 25,25,25,26 three copper to one tin. -smeltbeam: a slab and a beam in place of the troughs.
    void SmeltTest(float t)
    {
        const int C = FluidSim.Cube, N = BuildCatalog.N;
        const int bx = 600, by = 720;                      // chamber's inner bottom left corner, cubes (tile aligned)
        int tx = bx / N, ty = by / N;
        var logi = BuildCatalog.Categories[6].items;
        BuildCatalog.Item belt = logi[0], valve = logi[2], filter = logi[3], trough = logi[4], slope = logi[5];
        if (smeltBeam) { var plat = BuildCatalog.Categories[0].items; trough = plat[2]; slope = plat[plat.Count - 1]; }
        void Box(int x0, int y0, int x1, int y1, int mat) =>    // cubes, inclusive
            sim.FillRect(new RectInt((bx + x0) * C, (by + y0) * C, (x1 - x0 + 1) * C, (y1 - y0 + 1) * C), mat);
        void Tile(BuildCatalog.Item it, int x, int y, int rot, int mat) => build.PlaceShape(At4(tx + x, ty + y), it, rot, mat);
        Vector2 At(float x, float y) => new Vector2((bx + x) * C, (by + y) * C);
        if (smeltStage == 0 && t > 1f)
        {
            ClearMachines(); sim.Clear();
            Box(-60, -8, 120, -5, Mat.Stone);                                       // ground
            // fire chamber 12 wide, 7 high inside; crucible of the same width above the partition
            // the chamber goes on to the left under a loading hatch, its wall ends short of the belt above
            Box(-16, -4, 15, -1, Mat.Stone);
            Box(-16, 0, -13, 6, Mat.Stone);
            Box(-8, 4, -5, 7, Mat.Stone);
            Box(-4, 4, -1, 15, Mat.Stone);                                          // left wall of the crucible
            Box(12, 4, 15, 7, Mat.Stone); Box(12, 12, 15, 15, Mat.Stone);           // right wall, gaps for the ash and the copper valve
            Box(0, 10 - smeltFloor, 11, 9, Mat.Stone);                              // partition
            Box(-4, 16, -1, 19, Mat.Stone); Box(4, 16, 15, 19, Mat.Stone);          // roof with a gap for the ore valve
            smeltStage++;
        }
        else if (smeltStage == 1 && t > 1.6f)
        {
            for (int k = -3; k < 3; k++) Tile(belt, k, 0, 0, Mat.Stone);            // ash belt: the chamber's floor
            // logs drop off the belt's end through the hatch, under the open sky: a belt touching the furnace would carry
            // the fire back, and air under a roof (the ore belt would be one, so it comes from the other side) stays hot
            for (int k = 1; k <= 7; k++) { Tile(belt, -3 - k, 4, 0, k < 4 ? Mat.Stone : Mat.Wood); Tile(belt, k, 5, 1, Mat.Stone); }
            Vector2Int V(int x, int y) => At4(tx + x, ty + y);
            build.PlaceValve(V(-3, 1), valve, 0, Mat.Stone);
            build.PlaceValve(V(0, 4), valve, 0, Mat.Stone);
            build.PlaceValve(V(3, 0), filter, 3, Mat.Stone);
            build.PlaceValve(V(3, 2), filter, 3, Mat.Stone);
            Tile(belt, 4, 0, 0, Mat.Stone);                                         // ash out, into the pit behind it
            Tile(slope, 4, 1, 1, smeltTrough);
            // casting machine: its cup takes the melt from the trough's end
            for (int k = 0; k <= smeltLen; k++) Tile(trough, 5 + k, 1, 0, smeltTrough);
            smeltStage++;
        }
        else if (smeltStage == 2 && t > 2f)
        {
            // a sideways valve fills the middle of its tile: belts lead up to it and on, the melt gets a sill
            Tile(belt, 3, 0, 0, Mat.Stone);
            Box(12, 8, 12, 9, Mat.Stone);       // none on the outside: melt sets on a cold lip and would plug the way out
            smeltStage++;
        }
        else if (smeltStage == 3 && t > 2.8f)
        {
            int cx = 6 + smeltLen;
            Box(cx * N, -4, (cx + 6) * N - 1, -1, Mat.Stone);
            testCaster = build.PlaceMachine(At4(tx + cx, ty), MachineKind.Caster, false, Mat.Stone);
            for (int k = 0; k < 6; k++) Tile(belt, cx + 6 + k, 0, 0, Mat.Stone);
            valves.SetMask(valves.AtPos(At4(tx + 3, ty)), 1ul << Mat.Ash);
            valves.SetMask(valves.AtPos(At4(tx + 3, ty + 2)), 1ul << SmeltMelt);
            testCaster.recipe = Array.Find(Recipes.Caster, r => r.inMat[0] == SmeltMelt);
            if (!camGiven)
            {
                ppc = 5.6f;
                camPos = At(16, 8) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
            }
            smeltStage++;
        }
        else if (smeltStage >= 4 && t > smeltNext)
        {
            smeltNext = t + 2f;
            // supply: about what burns, logs queueing up at the valve would carry the fire back along the belt
            if (sim.MatCount[smeltFuel] < 150 && sim.Drop(At(-38, 18), smeltFuel, smeltFeed, 20f, n => smeltLogs += n, 2f * C)) { }
        }
        if (smeltStage >= 4 && t > smeltOreNext)
        {
            smeltOreNext = t + 1.5f;
            if (SmeltOreLeft < 90 && t > 6f && sim.Drop(At(29, 22), smeltOres[smeltOre % smeltOres.Length], 1, 20f, n => smeltOre += n, 2f * C)) { }
            if (t > 14f && t < 30f && smeltT[0] < 400f) for (int k = 0; k < 6; k++) sim.Ignite(At(2 + (int)t % 3 * 4, 3), 12f, smeltFuel == Mat.CoalLump ? Upgrades.HeatCaps[3] : FluidSim.IgniteCap);
        }
        if (smeltStage >= 4 && t > smeltMapNext)
        {
            // where what has set: map_NNN.txt, one letter per cube
            smeltMapNext += 20f;
            const int W = 90, H = 24;
            string file = Path.Combine(shotDir, $"map_{Mathf.RoundToInt(t):000}.txt");
            var rows = new string[H];
            int got = 0;
            sim.ReadCubes(bx - 40, by - 1, W, H, (r, row) =>
            {
                var s = new System.Text.StringBuilder();
                foreach (uint m in row) s.Append(m == 0 ? '.' : m == Mat.Stone ? '#' : m == Mat.Copper ? 'C' : m == Mat.CopperOre ? 'o' : m == Mat.Ash ? 'a' : m == Mat.CopperIngot ? 'I' : m == smeltFuel ? 'f' : m == Mat.Wood ? 'w' : '?');
                rows[H - 1 - r] = s.ToString();
                if (++got == H) File.WriteAllLines(file, rows);
            });
        }
        if (smeltStage >= 4)
        {
            void Probe(int k, float x, float y) => sim.ReadCellTemp((int)((bx + x) * C), (int)((by + y) * C), v => smeltT[k] = v);
            Probe(0, 6, 7); Probe(1, 6, 9); Probe(2, 6, 10); Probe(3, 16, 7); Probe(4, 6 * N - 1 + smeltLen * N, 4); Probe(5, (12 + smeltLen) * N, 0);
        }
    }

    // ------------------------------------------------------------ burning buildings, hot goods
    bool burnTest;
    int burnStage;
    readonly int[] burnIngots = new int[3];
    /// What fire does to buildings (-burntest): a wooden storage with gravel, ingots and logs, a wooden launcher, bench and
    /// drill are set alight, a stone launcher next to them is not; casting machines with a full and with a single portion
    /// feed wooden belts, one feeds a stone belt; molten copper runs down a wooden and a stone trough.
    void BurnTest(float t)
    {
        const int C = FluidSim.Cube, N = BuildCatalog.N;
        const int tx = 130, ty = 180;
        var logi = BuildCatalog.Categories[6].items;
        Vector2 At(float x, float y) => new Vector2((tx + x) * N * C, (ty + y) * N * C);
        Machine Put(int x, int y, MachineKind k, int mat) => build.PlaceMachine(At4(tx + x, ty + y), k, false, mat);
        if (burnStage == 0 && t > 1f)
        {
            ClearMachines(); sim.Clear();
            sim.FillRect(new RectInt((tx - 14) * N * C, ty * N * C - 8, 76 * N * C, 8), Mat.Stone);
            sim.FillRect(new RectInt((tx - 6) * N * C, (ty + 10) * N * C - 8, 60 * N * C, 8), Mat.Stone);
            testStore = Put(0, 0, MachineKind.Storage, Mat.Wood);
            testStore.stock[Mat.Gravel] = 60; testStore.stock[Mat.CopperIngot] = 20; testStore.stock[Mat.Logs] = 100;
            shopA = Put(12, 0, MachineKind.Launcher, Mat.Wood);
            testBench = Put(24, 0, MachineKind.Sawmill, Mat.Wood);
            testBench.stock[Mat.Logs] = 5;
            shopB = Put(44, 0, MachineKind.Launcher, Mat.Stone);
            build.PlaceDrill(At4(tx + 52, ty), Mat.Wood);     // the launchers' lanes pass between the casters above
            // hot goods, on the upper floor
            for (int k = 0; k < 3; k++)
            {
                var c = Put(k * 16, 10, MachineKind.Caster, Mat.Stone);
                c.stock[Mat.MoltenCopper] = k == 1 ? 1 : 10;
                for (int b = 0; b < 7; b++) build.PlaceShape(At4(tx + k * 16 + 6 + b, ty + 10), logi[0], 0, k == 2 ? Mat.Stone : Mat.Wood);
            }
            for (int s = 0; s < 2; s++)
                build.PlaceRun(new Run { a = At4(tx + 2 + s * 8, ty + 18) + new Vector2Int(0, 3), dx = 1, slope = -1, len = 12 }, logi[5], s == 0 ? Mat.Wood : Mat.Stone);
            if (!camGiven)
            {
                ppc = 3.1f;
                camPos = At(24, 9) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
            }
            burnStage++;
        }
        else if (burnStage == 1 && t > 3f)
        {
            foreach (float x in new[] { 0.5f, 5.5f, 12.5f, 17.5f, 24.5f, 27.5f, 44.5f, 49.5f, 51.9f, 53.1f }) for (int k = 0; k < 14; k++) sim.Ignite(At(x, 0.6f), 9f);
            for (int s = 0; s < 2; s++) sim.Paint(At(2.4f + s * 8, 20), 5f, Mat.MoltenCopper);
            burnStage++;
        }
    }

    bool objTest;
    int objStage;
    /// Grid objects check (-objtest): empty world, a blob of sand falls and piles up on a stone floor;
    /// a tin wheel dips into a lava pool, heats sector by sector and melts as a whole.
    void ObjTest(float t)
    {
        const int x0 = 1200, y0 = 1400;
        if (objStage == 0 && t > 1f)
        {
            sim.Clear();
            sim.FillRect(new RectInt(x0 - 40, y0, 120, 4), Mat.Stone);            // floor for the sand
            sim.FillRect(new RectInt(x0 + 100, y0, 80, 4), Mat.Stone);            // lava basin
            sim.FillRect(new RectInt(x0 + 100, y0, 4, 30), Mat.Stone);
            sim.FillRect(new RectInt(x0 + 176, y0, 4, 30), Mat.Stone);
            sim.FillRect(new RectInt(x0 + 104, y0 + 4, 72, 14), Mat.Lava);
            sim.Wheels.Add(new Vector2(x0 + 140, y0 + 34), 22, 6, Mat.Tin);       // lower blades reach the lava
            sim.FillRect(new RectInt(x0 + 220, y0, 40, 4), Mat.Stone);            // metal block heated past 1538 °C melts
            sim.FillRect(new RectInt(x0 + 236, y0 + 4, 8, 6), Mat.Metal);
            camPos = new Vector2(x0 + 70, y0 + 40) - new Vector2(Screen.width, Screen.height) * 0.5f / 5f;
            ppc = 5f;
            objStage = 1;
        }
        else if (objStage == 1 && t > 1.5f)
        {
            sim.Paint(new Vector2(x0 + 20, y0 + 60), 12f, Mat.Sand);
            objStage = 2;
        }
        if (objStage >= 1 && t < 8f) sim.Heat(new Vector2(x0 + 240, y0 + 7), 6f, 600f);
    }

    bool buildTest;
    int buildStage;
    /// Build menu check (-buildtest): empty world, every platform shape in all four rotations from different
    /// materials, paid from a storage; two overlap pairs from stone (expect 16 + 7 = 23 stone cubes; a tile costs one
    /// gravel per 4 cubes rounded up, so 4 + 2 = 6 of 100 are spent: storeGravel=94); a bronze turbine. Add -showui to see the menu, the palette and a material popup.
    void BuildTest(float t)
    {
        const int x0 = 1200, y0 = 1400;
        var shapes = BuildCatalog.Categories[0].items;
        int tile = BuildCatalog.N * FluidSim.Cube;
        if (buildStage == 3) build.RefreshHover();
        if (buildStage == 0 && t > 1f)
        {
            ClearMachines();
            sim.Clear();
            testStore = build.PlaceMachine(BlockUnder(new Vector2(x0 - 400, y0)), MachineKind.Storage, false, Mat.Wood);
            foreach (int m in BuildCatalog.Materials) testStore.stock[MaterialDB.ItemOf[m]] = 100;
            build.Free = false;
            build.OpenCategory = 0;
            build.Select(shapes[6]);
            build.Rotation = 1;
            build.Material = Mat.Copper;
            build.ForceHoverMaterial = Mat.Copper;
            camPos = new Vector2(x0 - 70, y0 - 45);
            ppc = 5f;
            buildStage = 1;
        }
        else if (buildStage == 1 && t > 1.5f)
        {
            var mats = Array.FindAll(BuildCatalog.Materials, m => m != Mat.Stone);
            for (int i = 0; i < shapes.Count; i++)
            for (int r = 0; r < 4; r++)
            {
                int mat = mats[i % mats.Length];
                var tc = BlockUnder(new Vector2(x0 + i * tile * 2, y0 + (3 - r) * tile * 2));
                build.PlaceShape(tc, shapes[i], r, mat);
            }
            var a = BlockUnder(new Vector2(x0 + 176, y0));
            build.PlaceShape(a, shapes[6], 0, Mat.Stone);                    // triangle
            var b = BlockUnder(new Vector2(x0 + 176 + 3 * tile, y0));
            build.PlaceShape(b, shapes[2], 0, Mat.Stone);                    // plate along the bottom
            build.PlaceTurbine(new Vector2(x0 + 60, y0 + 90), 30f, Mat.Bronze);
            buildStage = 2;
        }
        else if (buildStage == 2 && t > 2.5f)
        {
            build.PlaceShape(BlockUnder(new Vector2(x0 + 176, y0)), shapes[6], 2, Mat.Stone);            // opposite triangle: +6
            build.PlaceShape(BlockUnder(new Vector2(x0 + 176 + 3 * tile, y0)), shapes[2], 1, Mat.Stone); // plate on the left: +3
            build.FreezeHover(new Vector2(x0 + 176 + 3 * tile + 1, y0 + 1));   // ghost over the plate pair: taken cubes in red
            buildStage = 3;
        }
    }

    int mineStage;
    DrillSystem.Drill testDrill;
    /// Player tools check (-minetest): natural ground (dirt over stone with a copper pocket) and a tree; the tree
    /// is chopped (5 hits) and falls as logs and leaves, dirt / stone / ore tiles are mined, a burst of clicks
    /// checks the cooldown buffer, the grab hook moves loose dirt, a drill's bowl feeds a conveyor
    /// that carries it up an inclined belt, a built block is deconstructed: no storage keeps gravel,
    /// so its 4 pieces fall down.
    void MineTest(float t)
    {
        const int x0 = 1200, y0 = 1400;    // ground top at y0 + 16
        int tile = BuildCatalog.N * FluidSim.Cube;
        Vector2 trunk = new Vector2(x0 - 58, y0 + 20), dirt = new Vector2(x0 - 20, y0 + 10), stone = new Vector2(x0 - 20, y0 - 4), ore = new Vector2(x0 + 44, y0 - 36);
        if (mineStage == 0 && t > 1f)
        {
            sim.Clear();
            drills.Clear();
            sim.FillRect(new RectInt(x0 - 160, y0 - 96, 480, 96), Mat.Stone, true);
            sim.FillRect(new RectInt(x0 - 160, y0, 480, 16), Mat.Dirt, true);
            sim.FillRect(new RectInt(x0 + 40, y0 - 40, 16, 16), Mat.Copper, true);
            sim.FillRect(new RectInt(x0 - 60, y0 + 16, 4, 44), Mat.Wood, true);           // trunk
            sim.FillRect(new RectInt(x0 - 56, y0 + 40, 10, 2), Mat.Wood, true);           // branch
            sim.FillRect(new RectInt(x0 - 78, y0 + 56, 40, 14), Mat.Leaves, true);        // crown
            sim.FillRect(new RectInt(x0 - 50, y0 + 38, 8, 8), Mat.Leaves, true);
            camPos = new Vector2(x0 - 30, y0 + 10) - new Vector2(Screen.width, Screen.height) * 0.5f / 3.2f;
            ppc = 3.2f;
            mineStage = 1;
        }
        else if (mineStage == 1 && t > 1.5f)
        {
            var shaft = BlockUnder(new Vector2(x0 + 84, y0 + 20));                       // rig row just above the ground
            build.PlaceDrill(shaft, Mat.Wood);
            testDrill = drills.List.Count > 0 ? drills.List[0] : null;
            var foot = DrillSystem.Foot(shaft, 1);
            var logi = BuildCatalog.Categories[6].items;
            for (int k = 0; k <= 3; k++) build.PlaceShape(foot + At4(k, 0), logi[0], 0, Mat.Metal);   // belt to the right
            build.PlaceShape(foot + At4(4, 0), logi[1], 0, Mat.Metal);                               // up the slope
            for (int k = 5; k <= 7; k++) build.PlaceShape(foot + At4(k, 1), logi[0], 0, Mat.Metal);
            build.PlaceShape(BlockUnder(new Vector2(x0 - 140, y0 + 20)), BuildCatalog.Categories[0].items[0], 0, Mat.Stone);   // to deconstruct
            sim.Paint(new Vector2(x0 + 84 + 3 * tile, y0 + 40), 5f, Mat.Sand);               // sand dropped onto the belt
            tools.Select(PlayerTools.Tool.Mine);
            mineStage = 2;
        }
        else if (mineStage >= 2 && mineStage < 7 && t > 2f + (mineStage - 2) * 0.3f) { tools.TestClick(trunk); mineStage++; }   // 5 chops: the tree falls
        else if (mineStage >= 7 && mineStage < 10 && t > 4f + (mineStage - 7) * 0.3f) { tools.TestClick(dirt); mineStage++; }
        else if (mineStage == 10 && t > 5.2f)
        {
            // a burst of 4 clicks within 60 ms: one hit now, one buffered, the rest ignored -> 2 hits on the stone
            tools.TestClick(stone); tools.TestClick(stone); tools.TestClick(stone); tools.TestClick(stone);
            mineStage++;
        }
        else if (mineStage == 11 && t > 6.5f) { mineHitsAfterBurst = tools.TestDamage(stone); mineStage++; }
        else if (mineStage >= 12 && mineStage < 16 && t > 6.6f + (mineStage - 12) * 0.3f) { tools.TestClick(stone); mineStage++; }   // 2 + 4 = 6: breaks
        else if (mineStage >= 16 && mineStage < 26 && t > 8.2f + (mineStage - 16) * 0.25f) { tools.TestClick(ore); mineStage++; }
        else if (mineStage == 26 && t > 11.5f)
        {
            tools.Select(PlayerTools.Tool.Grab);
            tools.HeldMat = Mat.LooseDirt;   // the probe follows the real mouse in tests
            tools.HandleWorld(dirt + new Vector2(0, -2), false, true, true, false);
            mineStage++;
        }
        else if (mineStage == 27 && t < 13f) tools.HandleWorld(dirt + new Vector2(Mathf.Sin(t * 6f) * 3f, -2f), false, false, true, false);
        else if (mineStage == 27) { grabbedInTest = tools.Held; tools.HandleWorld(new Vector2(x0 + 10, y0 + 40), false, false, false, true); mineStage++; }
        else if (mineStage == 28 && t > 14f)
        {
            tools.Select(PlayerTools.Tool.Deconstruct);
            tools.HandleWorld(new Vector2(x0 - 138, y0 + 20), false, true, true, false);
            tools.HandleWorld(new Vector2(x0 - 138, y0 + 20), false, false, false, true);
            tools.Select(PlayerTools.Tool.Mine);
            mineStage++;
        }
    }
    int mineHitsAfterBurst = -1, grabbedInTest = -1;

    // ------------------------------------------------------------ generated world
    float rainAt = -1f;          // -rain <s>: from then on a rain comes in from the left edge of the view
    void RainHere(int way) => weather.Begin(way > 0 ? camPos.x : camPos.x + Screen.width / ppc, way);

    bool worldTest, lakeTest, caveSeen;
    int worldStage;
    string worldNote = "";
    Vector2Int richTop, caveAt;
    float bowlNext;
    int bowlSum;
    void LookAt(Vector2 c, float zoom) { ppc = zoom; camPos = c - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }

    /// The generated world (-worldtest, with -richyield 3 to see a vein run out): what it holds goes to the log; a drill is
    /// put on the shallowest rich vein, at the bottom of a shaft from the surface, after the pick has been tried on it;
    /// near the end a shaft is dug into the nearest cave: its walls must become visible (seen=True).
    void WorldTest(float t)
    {
        const int C = FluidSim.Cube, W = FluidSim.CubesW;
        float caveFrom = autotestSeconds - 15f;
        var world = ScenePresets.World;
        void Shaft(int x, int y) { for (int yy = y; yy < world.top[x] + 4; yy += 3) sim.Collect(new Vector2(x + 0.5f, yy) * C, 3.2f * C); }
        if (worldStage == 0 && t > 1f)
        {
            File.AppendAllText(Path.Combine(shotDir, "log.txt"), world.Summary());
            WorldGen.Vein v = null;
            foreach (var x in world.Veins) if (x.rich && (v == null || x.depth < v.depth)) v = x;
            if (v == null) { worldNote = "no rich vein"; worldStage = 9; return; }
            int y = v.at.y;
            while ((world.flags[y * W + v.at.x] & FluidSim.FlagRich) != 0) y++;
            richTop = new Vector2Int(v.at.x, y - 1);
            worldNote = $"{MaterialDB.Names[v.mat]} {v.size}";
            sim.Collect(new Vector2(richTop.x + 0.5f, richTop.y + 9) * C, 8f * C);
            Shaft(richTop.x, richTop.y + 9);
            if (!camGiven) LookAt((Vector2)richTop * C, 9f);
            worldStage++;
        }
        else if (worldStage == 1 && t > 4f)
        {
            tools.Select(PlayerTools.Tool.Mine);
            worldStage++;
        }
        else if (worldStage >= 2 && worldStage < 18 && t > 4f + worldStage * 0.25f) { tools.TestClick((Vector2)richTop * C + Vector2.one); worldStage++; }
        else if (worldStage == 18)
        {
            sim.ReadBlock(richTop.x, richTop.y, 1, 1, (m, f) => worldNote += (f[0] & FluidSim.FlagRich) != 0 ? ", pick: stands" : ", pick: BROKEN");
            build.PlaceDrill(new Vector2Int(richTop.x - 1, richTop.y + 1), Mat.Wood);
            testDrill = drills.List.Count > 0 ? drills.List[0] : null;
            worldStage++;
        }
        else if (worldStage == 19 && t > bowlNext)
        {
            // nobody takes the ore away here: empty the bowl and count it
            bowlNext = t + 1f;
            var b = DrillSystem.Bowl(testDrill.pos);
            sim.ClearLoose(b.x, b.y, b.width, b.height, ulong.MaxValue, c => { foreach (int n in c) bowlSum += n; }, () => { });
        }
        if (worldStage == 19 && t > caveFrom)
        {
            // the cave nearest to the middle, not under the engine
            int best = int.MaxValue;
            for (int x = 40; x < W - 40; x += 4)
            for (int y = 40; y < world.top[x] - 50; y += 4)
            {
                int far = Mathf.Abs(Mathf.Abs(x - W / 2) - 200) + (world.top[x] - y) * 2;
                if (far >= best || world.mats[y * W + x] != 0 || Mathf.Abs(x - W / 2) < 170) continue;
                best = far; caveAt = new Vector2Int(x, y);
            }
            Shaft(caveAt.x, caveAt.y);
            if (!camGiven) LookAt((Vector2)caveAt * C, 3f);
            worldStage++;
        }
        else if (worldStage == 20) sim.ReadSeen(caveAt.x, caveAt.y, ok => caveSeen = ok);
    }

    bool tipTest;
    Vector2? testHover;       // world point the mouse is on in a test
    int tipStage;
    float tipAt, tipFrom, tipDelay;
    bool tipShot;
    List<(string name, Vector2 at)> tipSpots;

    /// The card of the block under the cursor (-tiptest): a rich vein and rock out of sight in the generated world, then one
    /// thing of every kind and the corners of the screen in an empty one. Every card goes to the log (after= seconds it
    /// took to appear) and to a picture tip_NN.png; the magenta square is the cursor.
    void TipTest(float t)
    {
        const int C = FluidSim.Cube;
        if (tipSpots == null && t > 1f)
        {
            var world = ScenePresets.World;
            WorldGen.Vein v = null;
            foreach (var x in world.Veins) if (x.rich && (v == null || x.depth < v.depth)) v = x;
            for (int y = v.at.y; y < world.top[v.at.x] + 4; y += 3) sim.Collect(new Vector2(v.at.x + 7.5f, y) * C, 3.2f * C);
            LookAt((Vector2)v.at * C, 5f);
            tipSpots = new List<(string, Vector2)> { ("rich", (Vector2)v.at * C + Vector2.one), ("hidden", new Vector2(v.at.x - 60, v.at.y) * C) };
            tipAt = t + 4f;       // the shaft has to become visible
        }
        if (tipSpots == null || t < tipAt) return;
        if (tipStage == 2 && tipSpots.Count == 2)
        {
            ClearMachines(); sim.Clear();
            showDebug = false;
            const int x0 = 3700, y0 = 1400;
            LookAt(new Vector2(x0 + 130, y0 + 40), 5f);
            sim.FillRect(new RectInt(x0, y0 - 16, 260, 16), Mat.Stone);
            int[] row = { Mat.Dirt, Mat.Copper, Mat.Wood, Mat.Metal };
            for (int i = 0; i < row.Length; i++) { sim.FillRect(new RectInt(x0 + 20 * i, y0, 12, 12), row[i], true); tipSpots.Add((MaterialDB.Names[row[i]], new Vector2(x0 + 20 * i + 6, y0 + 6))); }
            sim.FillRect(new RectInt(x0 + 84, y0, 12, 12), Mat.CoalLump, true);
            tipSpots.Add(("lumps", new Vector2(x0 + 90, y0 + 3)));
            int[] pools = { Mat.Water, Mat.Lava };
            for (int i = 0; i < 2; i++)
            {
                int px = x0 + 108 + 28 * i;
                sim.FillRect(new RectInt(px, y0, 4, 16), Mat.Stone); sim.FillRect(new RectInt(px + 20, y0, 4, 16), Mat.Stone);
                sim.FillRect(new RectInt(px + 4, y0, 16, 12), pools[i]);
                tipSpots.Add((MaterialDB.Names[pools[i]], new Vector2(px + 12, y0 + 4)));
            }
            tipSpots.Add(("wall", new Vector2(x0 + 110, y0 + 8)));
            build.PlaceShape(new Vector2Int((x0 + 168) / C, y0 / C), BuildCatalog.Categories[6].items[0], 0, Mat.Wood);
            tipSpots.Add(("belt", new Vector2(x0 + 172, y0 + 1)));
            testStore = build.PlaceMachine(new Vector2Int((x0 + 184) / C, y0 / C), MachineKind.Storage, false, Mat.Wood);
            if (testStore != null) { tipSpots.Add(("empty storage", testStore.Center)); tipSpots.Add(("full storage", testStore.Center)); }
            sim.Wheels.Add(new Vector2(x0 + 60, y0 + 50), 16, 6, Mat.Bronze);
            tipSpots.Add(("wheel", new Vector2(x0 + 60, y0 + 50)));
            tipSpots.Add(("air", new Vector2(x0 + 110, y0 + 60)));
            // the corners, and right over the bottom bar
            foreach (var s in new[] { new Vector2(0.01f, 0.02f), new Vector2(0.985f, 0.02f), new Vector2(0.01f, 0.98f), new Vector2(0.86f, 0.96f), new Vector2(0.5f, 0.1f) })
            {
                var p = MouseWorld(new Vector2(s.x * Screen.width, s.y * Screen.height));
                sim.FillRect(new RectInt((int)p.x - 5, (int)p.y - 5, 10, 10), Mat.Wood, true);
                tipSpots.Add(($"corner {s.x} {s.y}", p));
            }
            tipAt = t + 1.5f;
            return;
        }
        if (tipStage >= tipSpots.Count) return;
        var spot = tipSpots[tipStage];
        if (testHover == null)
        {
            if (spot.name == "full storage") testStore.stock[Mat.Logs] = 10;
            testHover = spot.at;
            tip.Hide();
            tipFrom = t; tipDelay = -1f; tipShot = false;
            return;
        }
        if (tipDelay < 0f && tip.Text != null) tipDelay = t - tipFrom;
        if (t < tipFrom + 1.4f) return;
        if (!tipShot)
        {
            string card = (tip.Text ?? "-").Replace("\n", " | "), after = tipDelay.ToString("0.00", CultureInfo.InvariantCulture);
            File.AppendAllText(Path.Combine(shotDir, "log.txt"), $"TIP {tipStage:00} {spot.name} after={after}: {card}\n");
            ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"tip_{tipStage:00}.png"));
            tipShot = true;
            return;
        }
        testHover = null;
        tipStage++;
    }

    /// A lake and the rain (-laketest): half of the lake nearest to the engine is taken away, then it rains over it.
    void LakeTest(float t)
    {
        const int C = FluidSim.Cube;
        var lakes = ScenePresets.World.LakeList;
        if (worldStage == 0 && t > 2f)
        {
            WorldGen.Lake l = null;
            foreach (var x in lakes) if (l == null || Mathf.Abs(x.x0 + x.x1 - FluidSim.CubesW) < Mathf.Abs(l.x0 + l.x1 - FluidSim.CubesW)) l = x;
            if (l == null) { worldNote = "no lake"; worldStage = 9; return; }
            if (!camGiven) LookAt(new Vector2((l.x0 + l.x1) * 0.5f, l.level + 25) * C, 2.6f);
            lakeSpot = l;
            worldStage++;
        }
        else if (worldStage == 1 && t > 5f)
        {
            for (int x = lakeSpot.x0; x <= lakeSpot.x1; x += 4) sim.Collect(new Vector2(x, lakeSpot.level + 2) * C, 7f * C);
            worldStage++;
        }
        else if (worldStage == 2 && t > 10f) { RainHere(1); worldStage++; }
        if (worldStage >= 1 && worldStage < 9)
        {
            // how full it is: particles of the last heat step in the columns of the lake
            sim.CountLiquid(new RectInt(lakeSpot.x0, lakeSpot.bed, lakeSpot.x1 - lakeSpot.x0 + 1, lakeSpot.level - lakeSpot.bed + 8), n =>
                worldNote = $"lake {lakeSpot.x0}..{lakeSpot.x1}: {n} of {lakeFull = Mathf.Max(lakeFull, n)}");
        }
    }
    WorldGen.Lake lakeSpot;
    int lakeFull;

    static readonly int[] HeatPiles = { Mat.Litter, Mat.Logs, Mat.CoalLump };
    readonly float[] heatT = new float[3];      // the hottest it got in the pile
    bool fireTest;
    int fireStage;
    bool evapTest;
    int evapStage;
    float evapNext;
    string evapNote = "";
    /// Ground temperature and evaporation (-evaptest, best with -fast -autotest 620): a flat world of stone loaded like a real
    /// one, so it cools down with depth, with water in pits of several sizes. `left`: per cent of each still there: a
    /// puddle 3 x 1 cubes, a film 40 x 1, a pool 10 x 3, a lake 100 x 12, a pipe 1 x 6, a puddle 60 cubes down, the same one
    /// kept warm. `T`: temperature 1, 12, 24 and 60 cubes under the surface (expected 20, 14, 8, 8 less half a degree).
    void EvapTest(float t)
    {
        const int gy = 700, C = FluidSim.Cube;                // ground level, cubes
        const int x0 = 1800;
        var pits = new[] { new RectInt(x0, gy - 1, 3, 1), new RectInt(x0 + 10, gy - 1, 40, 1), new RectInt(x0 + 60, gy - 3, 10, 3), new RectInt(x0 + 80, gy - 12, 100, 12),
            new RectInt(x0 + 190, gy - 6, 1, 6), new RectInt(x0 + 20, gy - 60, 3, 1), new RectInt(x0 + 120, gy - 60, 3, 1) };
        if (evapStage == 0 && t > 1f)
        {
            ClearMachines(); sim.Clear();
            var mats = new uint[FluidSim.CubesW * FluidSim.CubesH];
            var ground = new int[FluidSim.GridW];
            for (int x = 0; x < ground.Length; x++) ground[x] = gy * C;
            for (int i = 0; i < gy * FluidSim.CubesW; i++) mats[i] = Mat.Stone;
            void Dig(RectInt r) { foreach (var q in r.allPositionsWithin) mats[q.y * FluidSim.CubesW + q.x] = 0; }
            foreach (var p in pits) Dig(p);
            for (int k = 5; k < 7; k++) Dig(new RectInt(pits[k].x - 4, pits[k].y + 1, 11, 6));       // caves over the deep ones
            sim.LoadCells(mats, new uint[mats.Length], ground);
            if (!camGiven) { ppc = 3.4f; camPos = new Vector2((x0 + 100) * C, (gy - 25) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }
            evapStage = 1;
        }
        else if (evapStage == 1 && t > 1.5f)
        {
            foreach (var p in pits) sim.FillRect(new RectInt(p.x * C, p.y * C, p.width * C, p.height * C), Mat.Water);
            evapStage = 2;
            evapNext = 5f;
        }
        else if (evapStage == 2)
        {
            sim.Heat((pits[6].center + Vector2.up) * C, 8f, evapWarm < 40f ? 30f : 0f);
            sim.ReadCellTemp((int)pits[6].center.x * C, pits[6].y * C, v => evapWarm = v);
            if (t < evapNext) return;
            evapNext += 15f;
            for (int k = 0; k < pits.Length; k++)
            {
                int at = k;
                sim.CountLiquid(new RectInt(pits[k].x - 2, pits[k].y - 1, pits[k].width + 4, pits[k].height + 5), n => { evapLeft[at] = n; evapFull[at] = Mathf.Max(evapFull[at], n); });
            }
            evapNote = "left=" + string.Join("/", evapLeft.Select((v, i) => evapFull[i] > 0 ? 100 * v / evapFull[i] : -1)) + $" of {string.Join("/", evapFull)}";
            var under = new[] { 1, 12, 24, 60 };
            for (int k = 0; k < 4; k++) { int at = k; sim.ReadCellTemp((x0 - 30) * C, (gy - under[k]) * C, v => evapT[at] = v); }
        }
    }
    readonly int[] evapFull = new int[7], evapLeft = new int[7];
    float evapWarm;
    readonly float[] evapT = new float[4];

    ValveSystem.Valve testValve, testFilter;
    /// Fire and valves check (-firetest): empty world.
    /// - logs and coal lumps dropped on a lava pool float, catch fire and burn away, leaving some slag (ash);
    /// - the heat tool clicked on a log pile lights it, clicked on a coal pile only warms it (level 2: max 350 C);
    /// - the same tool on piles of its own by level: litter and logs at level 1, coal at level 3 (heat=1/0/1: lit or not);
    /// - a tank of water drains through a downward valve in its floor; a second tank with water and sand has a
    ///   filter valve that lets only sand through.
    void FireTest(float t)
    {
        const int x0 = 1200, y0 = 1400;
        const int tw = BuildCatalog.N * FluidSim.Cube;
        Vector2 logPile = new Vector2(x0 + 116, y0 + 6), coalPile = new Vector2(x0 + 146, y0 + 6);
        int tx1 = (x0 + 200) / tw, tx2 = tx1 + 9, ty = (y0 + 24) / tw;
        if (fireStage == 0 && t > 1f)
        {
            sim.Clear();
            drills.Clear();
            valves.Clear();
            sim.FillRect(new RectInt(x0 - 60, y0 - 8, 720, 8), Mat.Stone);              // ground
            sim.FillRect(new RectInt(x0 - 40, y0, 4, 30), Mat.Stone);                   // lava basin
            sim.FillRect(new RectInt(x0 + 56, y0, 4, 30), Mat.Stone);
            sim.FillRect(new RectInt(x0 - 36, y0, 92, 12), Mat.Lava);
            sim.FillRect(new RectInt(x0 + 104, y0, 24, 6), Mat.Logs);                   // piles for the heat tool
            sim.FillRect(new RectInt(x0 + 140, y0, 14, 6), Mat.CoalLump);
            for (int k = 0; k < 3; k++) sim.FillRect(new RectInt(x0 + 440 + k * 60, y0, 16, 6), HeatPiles[k]);
            var block = BuildCatalog.Categories[0].items[0];
            var logi = BuildCatalog.Categories[6].items;
            foreach (int tx in new[] { tx1, tx2 })
            {
                for (int k = 0; k < 5; k++)
                    if (k != 2) build.PlaceShape(At4(tx + k, ty), block, 0, Mat.Stone);   // tank floor
                for (int r = 0; r < 4; r++)
                {
                    build.PlaceShape(At4(tx - 1, ty + r), block, 0, Mat.Stone);         // walls
                    build.PlaceShape(At4(tx + 5, ty + r), block, 0, Mat.Stone);
                }
                // the valve tile's empty corners (above and below its body) are closed off at the sides by the
                // neighbouring floor blocks; the upper row is part of the tank
            }
            testValve = build.PlaceValve(At4(tx1 + 2, ty), logi[2], 0, Mat.Metal);
            testFilter = build.PlaceValve(At4(tx2 + 2, ty), logi[3], 0, Mat.Bronze);
            if (testFilter != null) valves.SetMask(testFilter, 1ul << Mat.Sand);
            camPos = new Vector2(x0 + 140, y0 + 30) - new Vector2(Screen.width, Screen.height) * 0.5f / 3.6f;
            ppc = 3.6f;
            fireStage = 1;
        }
        else if (fireStage == 1 && t > 1.5f)
        {
            // sand cannot sink into a cube full of water: it goes in first, the water on top of it
            sim.FillRect(new RectInt(tx2 * tw + 8, (ty + 1) * tw, 3 * tw, 6), Mat.Sand);
            sim.FillRect(new RectInt(tx1 * tw, (ty + 1) * tw, 5 * tw, 3 * tw - 2), Mat.Water);
            sim.FillRect(new RectInt(tx2 * tw, (ty + 1) * tw + 6, 5 * tw, 2 * tw), Mat.Water);
            sim.FillRect(new RectInt(x0 - 30, y0 + 30, 30, 6), Mat.Logs);              // onto the lava
            sim.FillRect(new RectInt(x0 + 14, y0 + 30, 30, 6), Mat.CoalLump);
            ups.Find("heat").level = 2;          // logs, not coal
            tools.Select(PlayerTools.Tool.Ignite);
            if (showUiInTest) { build.OpenCategory = 6; valves.Selected = testFilter; }   // menu and filter settings on screen
            fireStage = 2;
        }
        else if (fireStage >= 2 && fireStage < 6 && t > 3f + (fireStage - 2) * 0.25f) { tools.TestClick(logPile); fireStage++; }
        else if (fireStage >= 6 && fireStage < 18 && t > 4.5f + (fireStage - 6) * 0.25f) { tools.TestClick(coalPile); fireStage++; }
        else if (fireStage >= 18 && fireStage < 18 + 3 * 16 && t > 8f + (fireStage - 18) * 0.25f)
        {
            int k = (fireStage - 18) / 16;
            ups.Find("heat").level = k < 2 ? 1 : 3;
            tools.TestClick(new Vector2(x0 + 448 + k * 60, y0 + 4));
            fireStage++;
        }
        if (fireStage >= 18)
            for (int k = 0; k < 3; k++) { int at = k; sim.ReadCellTemp(x0 + 448 + k * 60, y0 + 1, v => heatT[at] = Mathf.Max(heatT[at], v)); }
    }

    bool storeTest;
    int storeStage;
    Machine testBench, testStore;
    int handLeft = -1;
    /// Storage and sawmill check (-storetest): empty world with a stone floor. 26 logs ride a belt into a
    /// sawmill (input on the left) that cuts each into 2 planks; the planks ride on into a mirrored storage
    /// (input bottom left), whose bottom-right output, set to planks only, puts them on a belt that drops them on
    /// the floor. The hook puts 8 logs into the storage (they stay: the output lets only planks out), so taking
    /// the storage down is refused (refused=1); 3 planks released over the sawmill stay in the hook
    /// (handLeft=3). At 40 s the sawmill is taken down and drops what it holds. Everything is free here and the
    /// bench is of metal, which has no speed of its own (100 %); prices and speeds are checked by -econtest.
    void StoreTest(float t)
    {
        const int x0 = 1200, y0 = 1400, T = BuildCatalog.N * FluidSim.Cube;   // floor top at y0 = tile row 175
        int ty = y0 / T, bx = x0 / T;
        var logi = BuildCatalog.Categories[6].items;
        if (storeStage == 0 && t > 1f)
        {
            ClearMachines(); sim.Clear();
            sim.FillRect(new RectInt(x0 - 80, y0 - 16, 400, 16), Mat.Stone);
            for (int k = 1; k <= 4; k++) build.PlaceShape(At4(bx - k, ty), logi[0], 0, Mat.Metal);    // feed belt, to the right
            testBench = build.PlaceMachine(At4(bx, ty), MachineKind.Sawmill, false, Mat.Metal);
            for (int k = 4; k <= 8; k++) build.PlaceShape(At4(bx + k, ty), logi[0], 0, Mat.Metal);    // sawmill -> storage
            testStore = build.PlaceMachine(At4(bx + 9, ty), MachineKind.Storage, true, Mat.Stone);
            for (int k = 15; k <= 17; k++) build.PlaceShape(At4(bx + k, ty), logi[0], 0, Mat.Metal);  // storage -> floor
            if (testStore != null)
                foreach (var p in testStore.ports) if (p.output && p.cube.y < (ty + 1) * BuildCatalog.N) p.mask = 1ul << Mat.Planks;
            camPos = new Vector2(x0 + 62, y0 + 24) - new Vector2(Screen.width, Screen.height) * 0.5f / 3.2f;
            ppc = 3.2f;
            storeStage = 1;
        }
        else if (storeStage == 1 && t > 1.5f)
        {
            sim.FillRect(new RectInt(x0 - 30, y0 + 2, 26, 4), Mat.Logs, true);   // two layers of logs on the feed belt
            storeStage = 2;
        }
        else if (storeStage == 2 && t > 4f && testStore != null)
        {
            tools.TestRelease(testStore.Center, Mat.Logs, 8);
            storeStage = 3;
        }
        else if (storeStage == 3 && t > 5f)
        {
            tools.Select(PlayerTools.Tool.Deconstruct);
            tools.HandleWorld(testStore.Center, false, true, true, false);
            tools.HandleWorld(testStore.Center, false, false, false, true);
            tools.Select(PlayerTools.Tool.None);
            storeStage = 4;
        }
        else if (storeStage == 4 && t > 6f && testBench != null)
        {
            tools.TestRelease(testBench.Center, Mat.Planks, 3);
            handLeft = tools.Held;
            tools.Held = 0; tools.HeldMat = 0;
            if (showUiInTest) machines.Selected = testStore;
            storeStage = 5;
        }
        else if (storeStage == 5 && t > 25f && showUiInTest) { machines.Selected = testBench; storeStage = 6; }
        else if (storeStage >= 5 && storeStage < 7 && t > 40f && testBench != null)
        {
            machines.Selected = null;
            tools.Select(PlayerTools.Tool.Deconstruct);
            tools.HandleWorld(testBench.Center, false, true, true, false);
            tools.HandleWorld(testBench.Center, false, false, false, true);
            tools.Select(PlayerTools.Tool.None);
            storeStage = 7;
        }
        else if (storeStage == 7 && t > 42f && showUiInTest)
        {
            // ghost of a mirrored storage half sunk into the floor (taken cubes in red), for the screenshot at 45 s
            build.Select(BuildCatalog.Categories[4].items[0]);
            build.Rotation = 1;
            build.FreezeHover(new Vector2(x0 - 40, y0 - 4));
            storeStage = 8;
        }
        else if (storeStage == 8 && t > 46f)
        {
            build.Deselect();
            tools.Select(PlayerTools.Tool.Deconstruct);   // the warning popup over the non-empty storage, shot at 50 s
            storeStage = 9;
        }
        if (storeStage == 9 && testStore != null) tools.HandleWorld(testStore.Center, false, false, false, false);
        if (storeStage == 8) build.RefreshHover();
    }

    bool farmTest;
    int farmStage;
    Machine farmNursery, farmPlanter;
    readonly Machine[] farmSplit = new Machine[3];
    readonly Machine[,] farmStore = new Machine[3, 3];
    Machine farmMirror, farmMirrorTree;
    readonly DrillSystem.Drill[] farmDrill = new DrillSystem.Drill[2];
    int farmGrabbed = -1;
    /// Trees, bowls and splitters (-farmtest, with -growth <s> a stage; run it with -fast): empty world, natural ground.
    /// - 30 pieces of litter make 3 saplings in a nursery; a belt brings them to a planter 24 cubes over the ground,
    ///   which plants, waits, chops and lifts the tree; its bowl feeds splitter 0, whose outlet II lets no logs out.
    /// - Splitter 1, untouched: 24 gravel leave 12 / 12. Splitter 2: II takes no sand; 12 sand and 12 gravel leave 18 / 6.
    /// - Two drills: one feeds a belt, the other has none: its bowl fills up and it waits; the hook takes from it.
    void FarmTest(float t)
    {
        const int x0 = 560, y0 = 700, C = FluidSim.Cube;
        Vector2Int P(int x, int y) => new Vector2Int(x0 + x, y0 + y);
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((x0 + x) * C, (y0 + y) * C, w * C, h * C), mat, true);
        var logi = BuildCatalog.Categories[6].items;
        void Belt(Vector2Int from, int tiles) { for (int k = 0; k < tiles; k++) build.PlaceShape(from + At4(k, 0), logi[0], 0, Mat.Metal); }
        // a storage whose upper left input is served by a belt ending at `foot`
        Machine Store(Vector2Int foot)
        {
            var feet = new List<(Vector2Int cube, int side, bool output)>();
            MachineSystem.Feet(MachineKind.Storage, Vector2Int.zero, 0, false, feet);
            return build.PlaceMachine(foot - feet.Find(f => !f.output && f.side < 0).cube, MachineKind.Storage, false, Mat.Stone);
        }
        // a splitter at s with a storage at each outlet
        void Split(int i, Vector2Int s)
        {
            farmSplit[i] = build.PlaceMachine(s, MachineKind.Splitter, false, i == 1 ? Mat.Wood : Mat.Stone);
            Belt(s + new Vector2Int(4, 0), 1);
            build.PlaceShape(s + new Vector2Int(8, -4), logi[1], 3, Mat.Metal);
            build.PlaceShape(s + new Vector2Int(12, -8), logi[1], 3, Mat.Metal);
            Belt(s + new Vector2Int(16, -8), 1);
            farmStore[i, 0] = Store(s + new Vector2Int(19, -8));
            Belt(s + new Vector2Int(4, 3), 11);
            farmStore[i, 1] = Store(s + new Vector2Int(47, 3));
        }
        if (farmStage == 0 && t > 1f)
        {
            ClearMachines(); sim.Clear();
            Fill(-60, -60, 330, 52, Mat.Stone);
            Fill(-60, -8, 330, 8, Mat.Dirt);
            farmNursery = build.PlaceMachine(P(-4 - MachineSystem.CubesOf(MachineKind.Nursery).x, 24), MachineKind.Nursery, false, Mat.Metal);
            Belt(P(-4, 24), 1);
            farmPlanter = build.PlaceMachine(P(0, 24), MachineKind.Planter, false, Mat.Wood);
            Belt(P(5, 27), 3);
            Split(0, P(17, 27));
            Belt(P(100, 40), 7); Split(1, P(128, 40));
            Belt(P(100, 70), 7); Split(2, P(128, 70));
            if (farmSplit[0] != null) farmSplit[0].ports[2].mask &= ~(1ul << Mat.Logs);
            if (farmSplit[2] != null) farmSplit[2].ports[2].mask &= ~(1ul << Mat.Sand);
            build.PlaceDrill(P(112, 0), Mat.Metal);
            build.PlaceDrill(P(-46, 0), Mat.Metal);
            var down = DrillSystem.Foot(P(112, 0), 1);
            Belt(down, 1);
            build.PlaceShape(down + new Vector2Int(4, -4), logi[1], 3, Mat.Metal);
            Belt(down + new Vector2Int(8, -4), 1);
            farmStore[2, 2] = build.PlaceMachine(down + new Vector2Int(12, -4), MachineKind.Storage, true, Mat.Stone);
            // mirrored: the input is on the right
            farmMirror = build.PlaceMachine(P(200, 90), MachineKind.Splitter, true, Mat.Wood);
            farmMirrorTree = build.PlaceMachine(P(200, 24), MachineKind.Planter, true, Mat.Metal);
            for (int k = 0; k < 3; k++)
            {
                build.PlaceShape(P(204 + 4 * k, 90), logi[0], 1, Mat.Metal);
                build.PlaceShape(P(205 + 4 * k, 24), logi[0], 1, Mat.Metal);
                build.PlaceShape(P(196 - 4 * k, 90), logi[0], 1, Mat.Metal);
                build.PlaceShape(P(196 - 4 * k, 93), logi[0], 1, Mat.Metal);
                build.PlaceShape(P(196 - 4 * k, 27), logi[0], 1, Mat.Metal);
            }
            for (int k = 0; k < drills.List.Count && k < 2; k++) farmDrill[k] = drills.List[k];
            ppc = 5f;
            camPos = new Vector2(x0 + 6, y0 + 18) * C - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
            farmStage = 1;
        }
        else if (farmStage == 1 && t > 2f)
        {
            if (farmNursery != null) tools.TestRelease(farmNursery.Center, Mat.Litter, 30);
            Fill(102, 41, 12, 2, Mat.Gravel);
            Fill(204, 91, 10, 1, Mat.Gravel);
            Fill(206, 25, 2, 1, Mat.Sapling);
            Fill(102, 71, 12, 1, Mat.Gravel);
            Fill(102, 72, 12, 1, Mat.Sand);
            farmStage = 2;
        }
        else if (farmStage == 2 && t > 3f && showUiInTest) { machines.Selected = farmSplit[0]; farmStage = 3; }
        else if (farmStage == 3 && t > 11f) { machines.Selected = farmPlanter; farmStage = 4; }
        else if (farmStage == 4 && t > 21f)
        {
            machines.Selected = null;
            build.Select(BuildCatalog.Categories.SelectMany(c => c.items).First(i => i.kind == BuildCatalog.Kind.Planter));
            build.FreezeHover((Vector2)P(-34, 24) * C);
            farmStage = 5;
        }
        else if (farmStage == 5 && t > 31f)
        {
            build.Select(BuildCatalog.Categories.SelectMany(c => c.items).First(i => i.kind == BuildCatalog.Kind.Drill));
            build.FreezeHover((Vector2)P(14, 4) * C);
            farmStage = 6;
        }
        else if (farmStage == 6 && t > 41f)
        {
            build.Select(logi[logi.Count - 1]);
            build.FreezeHover((Vector2)P(14, 12) * C);
            farmStage = 7;
        }
        else if (farmStage == 7 && t > 51f)
        {
            build.Deselect();
            camPos = new Vector2(x0 + 134, y0 + 40) * C - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
            farmStage = 8;
        }
        else if (farmStage == 8 && t > 61f)
        {
            camPos = new Vector2(x0 - 30, y0 + 10) * C - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
            farmStage = 9;
        }
        else if ((farmStage == 9 || (farmStage < 4 && !showUiInTest)) && farmDrill[1] != null && t > 90f && farmGrabbed < 0)
        {
            tools.Select(PlayerTools.Tool.Grab);
            tools.HeldMat = Mat.LooseDirt;   // the probe follows the real mouse in tests
            tools.HandleWorld(DrillSystem.Bowl(farmDrill[1].pos).center * C, false, true, true, false);
            farmGrabbed = 0;
        }
        else if (farmGrabbed == 0 && t > 91f)
        {
            farmGrabbed = tools.Held;
            tools.HandleWorld((Vector2)P(-55, 4) * C, false, false, false, true);
            tools.Select(PlayerTools.Tool.None);
        }
        else if (farmGrabbed > 0 && farmStage == 9 && t > 100f)
        {
            // taken down with a tree half grown: the tree stays, the saplings and the bowl's goods fall out
            tools.Select(PlayerTools.Tool.Deconstruct);
            tools.HandleWorld(farmPlanter.Center, false, true, true, false);
            tools.HandleWorld(farmPlanter.Center, false, false, false, true);
            tools.Select(PlayerTools.Tool.None);
            farmStage = 10;
        }
        if (farmStage >= 5 && farmStage < 8) build.RefreshHover();
    }

    string FarmLine()
    {
        string Two(int i) => $"{(farmStore[i, 0] != null ? farmStore[i, 0].Total : -1)}/{(farmStore[i, 1] != null ? farmStore[i, 1].Total : -1)}";
        string D(int i) => farmDrill[i] == null ? "-" : $"{farmDrill[i].status} d{farmDrill[i].Depth} load{farmDrill[i].LoadTotal}";
        var p = farmPlanter?.planter;
        var s0 = farmStore[0, 1];
        return $" | saplings={(farmNursery != null ? farmNursery.crafted : -1)} planted={p?.planted} felled={p?.felled} stage={p?.stage} [{p?.status}] logs={sim.MatCount[Mat.Logs]} litter={sim.MatCount[Mat.Litter]}"
            + $" split0={Two(0)} logsInII={(s0 != null ? s0.stock[Mat.Logs] : -1)} split1={Two(1)} split2={Two(2)} drillA=[{D(0)}] drillB=[{D(1)}] storeDrill={farmStore[2, 2]?.Total} mirror={farmMirror?.splitter.sent[0]}/{farmMirror?.splitter.sent[1]} mirrorTree={farmMirrorTree?.planter.planted}/{farmMirrorTree?.planter.felled} grabbed={farmGrabbed} saplingsLoose={sim.MatCount[Mat.Sapling]} machines={machines.List.Count}\n";
    }

    bool lineTest;
    int lineStage, strokeAt, strokeFrame;
    string lineNote = "";
    readonly Machine[] lineStores = new Machine[6];
    readonly Vector2Int[] backLoads = new Vector2Int[3];
    int InStore(int k) => lineStores[k] != null ? lineStores[k].Total : -1;
    readonly List<(int item, int mat, Vector2Int from, Vector2Int to)> strokes = new List<(int, int, Vector2Int, Vector2Int)>();

    /// Lines, snapping and crossings (-linetest): empty world with a stone floor, everything is drawn with a shaking
    /// mouse. `level` and `slope`: cubes of a copper belt 40 cubes long and a tin one of 30 steps (30 + 29).
    /// - Storage A: a slope up to its input, drawn over a level belt that is there already; B: the other way round.
    ///   Gravel is put on both belts and all of it has to arrive (12 + 12).
    /// - Storage C: a slope down to its input and a level belt drawn away from the slope's upper end, which has to
    ///   run towards it (12).
    /// - Storages D, E, F: switchbacks, drawn with snapping on: up to the right and from there back up to the left; down to
    ///   the right and back down to the left; up to the right and back down to the left, under the first one (back=12/12/12).
    /// - Two crossing troughs; a sawmill clicked near the end of the copper belt moves to it (bench=0,0).
    void LineTest(float t)
    {
        const int x0 = 590, y0 = 700, C = FluidSim.Cube;
        Vector2 At(Vector2Int c) => new Vector2(c.x + 0.5f, c.y + 0.5f) * C;
        void Load(int x, int y) => sim.FillRect(new RectInt((x0 + x) * C, (y0 + y) * C, 6 * C, 2 * C), Mat.Gravel, true);
        var logi = BuildCatalog.Categories[6].items;
        if (lineStage == 0 && t > 1f)
        {
            ClearMachines(); sim.Clear();
            sim.FillRect(new RectInt((x0 - 20) * C, (y0 - 8) * C, 400 * C, 8 * C), Mat.Stone);
            Vector2Int P(int x, int y) => new Vector2Int(x0 + x, y0 + y);
            for (int k = 0; k < 2; k++)
            {
                sim.FillRect(new RectInt((x0 + 50 + k * 90) * C, y0 * C, 30 * C, 20 * C), Mat.Stone);
                lineStores[k] = build.PlaceMachine(P(50 + k * 90, 20), MachineKind.Storage, false, Mat.Stone);
            }
            lineStores[2] = build.PlaceMachine(P(200, 0), MachineKind.Storage, false, Mat.Stone);
            build.PlaceMachine(P(236, 60), MachineKind.Caster, false, Mat.Stone);     // what a selected platform points out
            var valve = BuildCatalog.Categories.SelectMany(c => c.items).First(i => i.kind == BuildCatalog.Kind.Valve);
            build.PlaceValve(P(200, 70), valve, 3, Mat.Stone);
            build.PlaceValve(P(290, 70), valve, 0, Mat.Stone);
            var feet = new List<(Vector2Int cube, int side, bool output)>();
            Vector2Int Input(int k, int side)
            {
                MachineSystem.Feet(MachineKind.Storage, lineStores[k].origin, 0, false, feet);
                return feet.Find(f => f.side == side && !f.output).cube;
            }
            for (int k = 0; k < 2; k++)
            {
                var f = Input(k, -1);
                int h = f.y - y0;
                var slope = (1, Mat.Metal, f - new Vector2Int(h, h), f + new Vector2Int(-2, -1));      // released a little off the port
                var level = (0, Mat.Metal, f - new Vector2Int(45, 16), f + new Vector2Int(-3, -16));
                strokes.Add(k == 0 ? level : slope);
                strokes.Add(k == 0 ? slope : level);
            }
            var c = Input(2, 1);
            strokes.Add((1, Mat.Metal, c + new Vector2Int(30, 30), c + new Vector2Int(2, 1)));
            strokes.Add((0, Mat.Metal, c + new Vector2Int(33, 31), c + new Vector2Int(55, 30)));
            for (int k = 0; k < 2; k++)
            {
                lineStores[3 + k] = build.PlaceMachine(P(-60, k == 0 ? 110 : 40), MachineKind.Storage, false, Mat.Stone);
                var f = Input(3 + k, 1);
                // the turn: where the second belt has to start for the port, and the end of the first one right by it
                int way = k == 0 ? -1 : 1, len = 14;
                var turn = f + new Vector2Int(len, way * len);
                var end = turn + new Vector2Int(-1, k == 0 ? 0 : 2);
                strokes.Add((1, Mat.Metal, end + new Vector2Int(-16, way * 16), end));
                strokes.Add((1, Mat.Metal, turn + new Vector2Int(-1, way), f + new Vector2Int(2, way)));     // pressed a little off
                backLoads[k] = end + new Vector2Int(-13, way * 13 + 1);
            }
            {
                lineStores[5] = build.PlaceMachine(P(-60, 170), MachineKind.Storage, false, Mat.Stone);
                var f = Input(5, 1);
                var turn = f + new Vector2Int(20, 20);
                var end = turn + new Vector2Int(-1, 3);
                strokes.Add((1, Mat.Metal, end - new Vector2Int(16, 16), end));
                strokes.Add((1, Mat.Metal, turn + new Vector2Int(-1, 0), f + new Vector2Int(2, 1)));
                backLoads[2] = end + new Vector2Int(-13, -12);
            }
            strokes.Add((4, Mat.Stone, P(290, 12), P(340, 12)));
            strokes.Add((5, Mat.Stone, P(330, 30), P(302, 2)));
            strokes.Add((0, Mat.Copper, P(0, 50), P(39, 50)));
            strokes.Add((1, Mat.Tin, P(90, 45), P(119, 74)));
            if (!camGiven) { ppc = 2.2f; camPos = new Vector2((x0 + 165) * C, (y0 + 40) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }
            lineStage = 1;
        }
        else if (lineStage == 1 && t > 1.5f)
        {
            // one stroke: hover, press, 24 frames of shaking on the way, release, a pause for the read-back
            var s = strokes[strokeAt];
            var dir = (Vector2)(s.to - s.from);
            var across = new Vector2(-dir.y, dir.x).normalized;
            float k = Mathf.Clamp01((strokeFrame - 10) / 24f);
            var at = At(s.from) + dir * (k * C) + across * (k > 0f && k < 1f ? 6f * Mathf.Sin(strokeFrame * 1.7f) : 0f);
            if (strokeFrame == 0) { build.Select(logi[s.item]); build.Material = s.mat; }
            build.HandleWorld(at, strokeFrame == 10, strokeFrame >= 10 && strokeFrame < 36);
            if (++strokeFrame < 44) return;
            strokeFrame = 0;
            if (++strokeAt == strokes.Count) { build.Select(BuildCatalog.Categories.SelectMany(c => c.items).First(i => i.kind == BuildCatalog.Kind.Sawmill)); lineStage = 2; }
        }
        else if (lineStage == 2)
        {
            // the bench's port has to meet the end of the copper belt, the click is 2 cubes off
            var size = MachineSystem.CubesOf(MachineKind.Sawmill);
            int had = machines.List.Count;
            build.HandleWorld(new Vector2(x0 + 42 + size.x * 0.5f, y0 + 53) * C, ++strokeFrame == 12, strokeFrame == 12);
            if (strokeFrame < 12) return;
            if (machines.List.Count > had) lineNote += $"bench={machines.List[had].origin.x - x0 - 40},{machines.List[had].origin.y - y0 - 50}";
            build.Deselect();
            for (int k = 0; k < 2; k++)
            {
                Load(10 + k * 90, 17);
                sim.FillRect(new RectInt((x0 + 26 + k * 90) * C, (y0 + 12) * C, 3 * C, 4 * C), Mat.Gravel, true);
            }
            foreach (var b in backLoads) for (int k = 0; k < 12; k++)      // one layer: a heap would roll off the slope
                sim.FillRect(new RectInt((b.x + k) * C, (b.y + (b == backLoads[1] ? -k : k)) * C, C, C), Mat.Gravel, true);
            var top = strokes[5].to;
            sim.FillRect(new RectInt((top.x - 14) * C, (top.y + 1) * C, 6 * C, 2 * C), Mat.Gravel, true);
            lineStage = 3;
        }
        else if (lineStage == 3 && t > 26f && showUiInTest)
        {
            build.OpenCategory = 6;                                     // ghost of a line that is being drawn over another one
            build.Select(logi[1]);
            build.HandleWorld(At(new Vector2Int(x0 + 10, y0 + 34)), true, true);
            lineStage = 4;
        }
        else if (lineStage == 4 && t > 31f)
        {
            build.Deselect();
            build.OpenCategory = 0;
            build.Select(BuildCatalog.Categories[0].items[2]);
            lineStage = 5;
        }
        else if (lineStage == 5) build.HandleWorld(At(new Vector2Int(x0 + 215, y0 + 64)), false, false);
        else if (lineStage == 4) build.HandleWorld(At(new Vector2Int(x0 + 45, y0 + 65)), false, true);
        else if (lineStage == 3 && t < 25f) sim.Paint(At(new Vector2Int(x0 + 327, y0 + 30)), 2f, Mat.Water);
    }

    /// Bottom-left cube of a building block, counted in blocks from the world's corner; the one a world point lies in.
    static Vector2Int At4(int x, int y) => new Vector2Int(x, y) * BuildCatalog.N;
    static Vector2Int BlockUnder(Vector2 world) => At4(Mathf.FloorToInt(world.x / (BuildCatalog.N * FluidSim.Cube)), Mathf.FloorToInt(world.y / (BuildCatalog.N * FluidSim.Cube)));

    bool upgradeTest;
    int upStage;
    string upNote = "";
    Machine upGun, upBench, upCaster;
    int upBefore;
    Blueprint upPrint;
    /// Upgrades check (-upgradetest): buying and locks, milestones, the launcher's shot and its lane, mining spot,
    /// carrying liquids, blueprints; every step notes its result (expected values in README). With -showui also
    /// screenshots up_*.png of the web, the info mode and the lanes.
    void UpgradeTest(float t)
    {
        const int x0 = 1200, y0 = 1400, T = BuildCatalog.N * FluidSim.Cube;
        int ty = y0 / T, bx = x0 / T;
        var plat = BuildCatalog.Categories[0].items;
        var mech = BuildCatalog.Categories[1].items;
        var logi = BuildCatalog.Categories[6].items;
        var gunItem = BuildCatalog.Categories[4].items[1];
        var drillItem = mech.Find(i => i.kind == BuildCatalog.Kind.Drill);
        Vector2 At(float tx, float up) => new Vector2((bx + tx) * T, y0 + up);
        void Note(string s) => upNote += (upNote == "" ? "" : " ") + s;
        void Snap(string name) { if (showUiInTest) ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"up_{name}.png")); }
        void Look(float x, float y, float zoom) { ppc = zoom; camPos = new Vector2(x, y) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }
        build.FollowSky();
        if (upStage == 0 && t > 1f)
        {
            ClearMachines(); sim.Clear();
            sim.SetMatField(Mat.Water, nameof(MatProps.evaporate), 0f);     // it counts every drop it poured
            sim.FillRect(new RectInt(x0 - 200, y0 - 16, 700, 16), Mat.Stone);
            Look(x0 + 130, y0 + 60, 3f);
            build.Free = false;
            build.Select(drillItem);
            Note($"drillLocked={(build.Selected == null ? 1 : 0)}");
            var mine = ups.Find("mine");
            Note($"poor={(ups.Buy(mine) ? 1 : 0)}");
            machines.Market.Coins = 1000;
            Note($"early={(ups.Buy(ups.Find("grab")) || ups.Buy(ups.Find("valve")) ? 1 : 0)}");
            ToggleWeb();
            upStage++;
        }
        else if (upStage == 1 && t > 1.6f) { Snap("web_start"); upStage++; }
        else if (upStage == 2 && t > 2f)
        {
            ups.Buy(ups.Find("mine")); ups.Buy(ups.Find("grab"));
            Note($"liquidsEarly={(ups.Buy(ups.Find("liquids")) ? 1 : 0)}");
            ups.Buy(ups.Find("grab")); ups.Buy(ups.Find("liquids"));
            var d = machines.Market.Demands;
            Note($"spent={machines.Market.Spent} planks={d[0].perMinute} copper={(d[1].open ? 1 : 0)}");      // 10 + 15 + 30 + 50
            ups.Buy(ups.Find("prints")); ups.Buy(ups.Find("drill")); ups.Buy(ups.Find("valve")); ups.Buy(ups.Find("valveFilter"));
            Note($"spent={machines.Market.Spent} copper={(d[1].open ? 1 : 0)}");
            web.ForceHover = ups.Find("mine");
            upStage++;
        }
        else if (upStage == 3 && t > 2.6f) { Snap("web_bought"); upStage++; }
        else if (upStage == 4 && t > 3f)
        {
            ups.Buy(ups.Find("caster")); ups.Buy(ups.Find("turbine"));
            Note($"spent={machines.Market.Spent} planks={machines.Market.Demands[0].perMinute} coins={machines.Market.Coins} hand={tools.HandCapacity} cells={ups.MineCells.Length} prints={build.Ups.BlueprintSlots}");
            string v = web.ViewText;
            web.TestView(new Vector2(150f, 40f), 1.6f);
            string moved = web.ViewText;
            ToggleWeb(); ToggleWeb();
            Note($"viewKept={(web.ViewText == moved && moved != v ? 1 : 0)}");
            web.ForceHover = ups.Find("valveFilter");
            upStage++;
        }
        else if (upStage == 5 && t > 3.6f) { Snap("web_moved"); upStage++; }
        else if (upStage == 6 && t > 4f)
        {
            web.ForceHover = null;
            ToggleWeb();
            build.Select(drillItem);
            Note($"drillOpen={(build.Selected != null ? 1 : 0)}");
            build.Deselect();
            build.Free = true;
            // launcher, and what may not stand in its lane (cubes 10..13 of its width)
            upGun = build.PlaceMachine(At4(bx, ty), MachineKind.Launcher, false, Mat.Wood);
            build.PlaceShape(At4(bx + 2, ty + 14), plat[0], 0, Mat.Tin);          // half of it is in the lane: 8 cubes
            bool drill = build.PlaceDrill(At4(bx + 2, ty + 20), Mat.Wood);
            var m = build.PlaceMachine(At4(bx + 1, ty + 20), MachineKind.Sawmill, false, Mat.Wood);
            var v = build.PlaceValve(At4(bx + 3, ty + 20), logi[2], 0, Mat.Stone);
            bool wheel = build.PlaceTurbine(At(0f, 200f), 24f, Mat.Wood);
            Note($"laneThings={(drill ? 1 : 0) + (m != null ? 1 : 0) + (v != null ? 1 : 0) + (wheel ? 1 : 0)}");
            sim.FillRect(new RectInt((bx + 14) * T, y0 + 300, 48, 8), Mat.Tin);    // a roof far above
            sim.FillRect(new RectInt((bx + 24) * T, y0 + 300, 48, 8), Mat.Gravel, true);   // loose cubes do not count
            upStage++;
        }
        else if (upStage == 7 && t > 5f)
        {
            Note($"laneTin={sim.MatCount[Mat.Tin] - 96}");
            var under = build.PlaceMachine(At4(bx + 14, ty), MachineKind.Launcher, false, Mat.Wood);
            Note($"underRoof={(under != null ? 1 : 0)}");
            // cargo by hand: 10 planks and 10 ingots
            tools.TestRelease(upGun.Center, Mat.Planks, 10);
            tools.TestRelease(upGun.Center, Mat.CopperIngot, 10);
            Note($"cargo={upGun.Total}");
            machines.Market.Left = 3f;                                             // fires at t = 8
            upBefore = machines.Market.Coins;
            build.Select(gunItem);
            build.FreezeHover(At(17f, 24));
            upStage++;
        }
        else if (upStage == 8 && t > 5.5f) { Snap("under_roof"); upStage++; }
        else if (upStage == 9 && t > 6f) { build.Select(plat[0]); build.FreezeHover(At(3f, 150f)); Look(x0 + 40, y0 + 90, 4f); upStage++; }
        else if (upStage == 10 && t > 6.5f) { Snap("lane"); upStage++; }
        else if (upStage == 11 && machines.Market.Left < 0.4f) { build.Deselect(); Snap("charge"); upStage++; }
        else if (upStage == 12 && machines.Fired > 0)
        {
            Note($"beforeCoins={machines.Market.Coins - upBefore}");
            upStage++;
        }
        else if (upStage == 13) { Snap("shot"); upBefore = machines.Market.Coins; mixUntil = t; upStage++; }
        else if (upStage == 14 && t > mixUntil + 1.4f)
        {
            Snap("coins");
            Note($"paid={machines.Market.Coins - upBefore} shots={machines.Fired}");
            // mining: natural stone, one full set of hits at 21 cubes
            sim.FillRect(new RectInt(x0 + 200, y0 + 40, 40, 40), Mat.Stone, true);
            upStage++;
        }
        else if (upStage == 15 && t > mixUntil + 3f)
        {
            upBefore = sim.MatCount[Mat.Stone];
            tools.Select(PlayerTools.Tool.Mine);
            upStage++;
            StartCoroutine(MineOut(new Vector2(x0 + 221, y0 + 61)));
        }
        else if (upStage == 16 && t > mixUntil + 7f)
        {
            Note($"mined={upBefore - sim.MatCount[Mat.Stone]}");
            tools.Select(PlayerTools.Tool.None);
            // a basin; 20 cubes of water are carried by hand
            foreach (int x in new[] { 330, 390 }) sim.FillRect(new RectInt(x0 + x, y0, 8, 40), Mat.Stone);
            tools.TestRelease(new Vector2(x0 + 364, y0 + 16), Mat.Water, 125);
            Look(x0 + 364, y0 + 30, 5f);
            upStage++;
        }
        else if (upStage == 17 && t > mixUntil + 9f)
        {
            Note($"poured={sim.MatCount[Mat.Water]} left={tools.Held}");
            Snap("water");
            tools.Select(PlayerTools.Tool.Grab);
            tools.HeldMat = Mat.Water;                                             // the probe follows the real mouse in tests
            tools.HandleWorld(new Vector2(x0 + 342, y0 + 4), false, true, true, false);
            upStage++;
        }
        else if (upStage == 18 && t < mixUntil + 11f) tools.HandleWorld(new Vector2(Mathf.Lerp(x0 + 388, x0 + 342, (mixUntil + 11f - t) / 2f), y0 + 4), false, false, true, false);
        else if (upStage == 18 && t > mixUntil + 11.6f) { Note($"held={(tools.Held > 60 ? "ok" : tools.Held.ToString())} sum={tools.Held + sim.MatCount[Mat.Water]}"); tools.HandleWorld(new Vector2(x0 + 364, y0 + 20), false, false, false, true); upStage++; }
        else if (upStage == 19 && t > mixUntil + 13f)
        {
            tools.Select(PlayerTools.Tool.None);
            Note($"back={sim.MatCount[Mat.Water]}");
            // something for the info mode and the blueprint
            upCaster = build.PlaceMachine(At4(bx - 12, ty), MachineKind.Caster, false, Mat.Stone);
            machines.SetRecipe(upCaster, Recipes.Caster[2]);
            tools.TestRelease(upCaster.Center, Mat.MoltenBronze, 25);
            tools.TestRelease(upCaster.Center, Mat.Water, 25);                     // refused, stays in the hand
            Note($"melt={upCaster.stock[Mat.MoltenBronze]} refused={tools.Held}");
            tools.Held = 0; tools.HeldMat = 0;
            testStore = build.PlaceMachine(At4(bx - 20, ty), MachineKind.Storage, false, Mat.Wood);
            foreach (var (m, n) in new[] { (Mat.Logs, 120), (Mat.Planks, 1450), (Mat.Gravel, 64), (Mat.CopperOre, 33), (Mat.CopperIngot, 7), (Mat.CoalLump, 12), (Mat.Sapling, 3) }) testStore.stock[m] = n;
            upBench = build.PlaceMachine(At4(bx + 8, ty + 1), MachineKind.Sawmill, false, Mat.Wood);
            upBench.stock[Mat.Logs] = 5;
            for (int k = -2; k < 8; k++) build.PlaceShape(At4(bx + 8 + k, ty), logi[0], 0, Mat.Wood);
            valves.SetMask(build.PlaceValve(At4(bx + 16, ty + 1), logi[3], 0, Mat.Stone), (1ul << Mat.Sand) | (1ul << Mat.Water));
            var split = build.PlaceMachine(At4(bx - 5, ty), MachineKind.Splitter, false, Mat.Wood);
            split.ports[1].mask = 1ul << Mat.Logs;
            split.ports[2].mask &= ~(1ul << Mat.Logs);
            upStage++;
        }
        else if (upStage == 20 && t > mixUntil + 14f)
        {
            // dragged with the mouse from the top right corner to the bottom left one
            build.StartCapture();
            build.HandlePrint(At(18f, 47f) - Vector2.one, true, true);
            build.HandlePrint(At(6f, 1f) + Vector2.right, false, true);
            build.HandlePrint(At(6f, 1f) + Vector2.right, false, false);
            info.On = true;
            Look(x0 - 10, y0 + 45, 4.6f);
            build.Deselect();
            upStage++;
        }
        else if (upStage == 21 && t > mixUntil + 15f) { Snap("info"); mixUntil += 0.2f; upStage = 30; }
        else if (upStage == 30 && t > mixUntil + 15f)
        {
            upPrint = build.Prints.Count > 0 ? build.Prints[0] : null;
            if (upPrint == null) { Note("print=none"); upStage = 99; return; }
            Note($"print={upPrint.cubes.Count}c{upPrint.machines.Count}m{upPrint.valves.Count}v");
            build.PickPrint(upPrint);
            build.OpenCategory = BuildUI.PrintsCategory;
            build.FreezeHover(At(12f, 140f));
            Look(x0 + 60, y0 + 90, 3.6f);
            upStage = 22;
        }
        else if (upStage == 22 && t < mixUntil + 16f) build.RefreshPrintHover();
        else if (upStage == 22)
        {
            Snap("print");
            int ms = machines.List.Count, vs = valves.List.Count;
            var at = build.StampAt;                                               // where the ghost is: those rows are read
            bool first = build.PlacePrint(upPrint, at), inLane = build.PlacePrint(upPrint, new Vector2Int(bx * BuildCatalog.N, at.y));
            Note($"placed={(first ? 1 : 0)} m+{machines.List.Count - ms} v+{valves.List.Count - vs} lane={(inLane ? 1 : 0)}");
            var copy = valves.List[valves.List.Count - 1];
            Note($"mask={(copy.mask == ((1ul << Mat.Sand) | (1ul << Mat.Water)) ? 1 : 0)}");
            upStage++;
        }
        else if (upStage == 23 && t < mixUntil + 17.5f) build.RefreshPrintHover();
        else if (upStage == 23)
        {
            Snap("print_taken");
            Note($"again={(build.PlacePrint(upPrint, build.StampAt) ? 1 : 0)}");
            build.FreezeHover(At(12f, 200f));
            upStage++;
        }
        else if (upStage == 24 && t < mixUntil + 18.5f) build.RefreshPrintHover();
        else if (upStage == 24)
        {
            foreach (var m in machines.List) if (m.kind == MachineKind.Storage) Array.Clear(m.stock, 0, m.stock.Length);
            build.Free = false;
            bool paid = build.PlacePrint(upPrint, build.StampAt);
            build.Free = true;
            Note($"ordered={(paid ? 1 : 0)} sites={sites.List.Count}");
            build.Deselect();
            upStage = 99;
        }
    }

    /// Autotest: clicks one spot until its cube breaks.
    System.Collections.IEnumerator MineOut(Vector2 at)
    {
        for (int k = 0; k < MaterialDB.MineHits[Mat.Stone]; k++) { tools.TestClick(at); yield return new WaitForSeconds(0.35f); }
    }

    bool econTest;
    int econStage, econSwap;
    bool camGiven;                  // -cam: tests that place the camera leave it alone
    string econNote = "";
    Machine shopA, shopB;
    float mixUntil;
    /// Economy check (-econtest): prices, building sites, replacing, refunds, the launchers and the hook. One storage
    /// with 12 logs and 2 gravel; every step notes its result in the log (see README for the expected values).
    void EconTest(float t)
    {
        const int x0 = 1200, y0 = 1400, T = BuildCatalog.N * FluidSim.Cube;
        int ty = y0 / T, bx = x0 / T;
        var logi = BuildCatalog.Categories[6].items;
        var block = BuildCatalog.Categories[0].items[0];
        Vector2 At(float tx, float up) => new Vector2((bx + tx) * T, y0 + up);
        void Note(string s) => econNote += (econNote == "" ? "" : " ") + s;
        void Deconstruct(Vector2 p)
        {
            tools.Select(PlayerTools.Tool.Deconstruct);
            tools.HandleWorld(p, false, true, true, false);
            tools.HandleWorld(p, false, false, false, true);
            tools.Select(PlayerTools.Tool.None);
        }
        if (econStage == 0 && t > 1f)
        {
            ClearMachines(); sim.Clear();
            sim.FillRect(new RectInt(x0 - 200, y0 - 16, 640, 16), Mat.Stone);
            testStore = build.PlaceMachine(At4(bx - 8, ty), MachineKind.Storage, false, Mat.Wood);
            testStore.stock[Mat.Logs] = 12;
            testStore.stock[Mat.Gravel] = 2;
            build.Free = false;
            if (!camGiven)
            {
                ppc = 2.4f;
                camPos = new Vector2(x0 + 110, y0 + 26) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
            }
            econStage++;
        }
        else if (econStage == 1 && t > 1.5f)
        {
            testBench = build.PlaceMachine(At4(bx, ty), MachineKind.Sawmill, false, Mat.Wood);   // 5 logs, paid at once
            for (int k = 16; k <= 18; k++) build.PlaceShape(At4(bx + k, ty), logi[0], 0, Mat.Wood);   // 3 belts: 1 log each
            econStage++;
        }
        else if (econStage == 2 && t > 2.5f)
        {
            Note($"autoBench={(testBench != null ? 1 : 0)} logsLeft={testStore.stock[Mat.Logs]}");
            build.PlaceMachine(At4(bx + 8, ty), MachineKind.Storage, false, Mat.Wood);   // 20 logs, only 4 there
            Note($"site={(sites.List.Count > 0 ? sites.List[0].have : -1)}/20");
            econStage++;
        }
        else if (econStage == 3 && t > 5.5f) { tools.TestRelease(At(11, 16), Mat.Logs, 10); econStage++; }
        else if (econStage == 4 && t > 6f)
        {
            tools.TestRelease(At(11, 16), Mat.Logs, 10);       // 6 needed, 4 fall down
            Note($"delivered={tools.LastDelivered} machines={machines.List.Count}");
            tools.TestRelease(testBench.Center, Mat.Logs, 4);
            econStage++;
        }
        else if (econStage == 5 && t > 10.5f)
        {
            Note($"crafted={testBench.crafted}");               // 3 s per craft on wood
            build.PlaceMachine(testBench.origin, MachineKind.Sawmill, false, Mat.Stone);   // 5 gravel, only 2 there
            econStage++;
        }
        else if (econStage == 6 && t > 16f)
        {
            Note($"paused={testBench.crafted} on={MaterialDB.Names[testBench.mat]}");
            tools.TestRelease(testBench.Center, Mat.Gravel, 3);
            Note($"rebuilt={MaterialDB.Names[testBench.mat]} kept={testBench.stock[Mat.Logs] + (testBench.crafting ? 1 : 0)}");
            testStore.stock[Mat.Gravel] = 10;
            build.PlaceShape(At4(bx - 12, ty), block, 0, Mat.Stone);
            econStage++;
        }
        else if (econStage == 7 && t > 17f)
        {
            Note($"wallGravel={testStore.stock[Mat.Gravel]}");
            build.PlaceShape(At4(bx - 12, ty), block, 0, Mat.Copper);    // nothing to pay with: stays a site
            econStage++;
        }
        else if (econStage == 8 && t > 18f)
        {
            Note($"swapSites={sites.List.Count}");
            tools.TestRelease(At(-11.5f, 4), Mat.CopperIngot, 4);                   // copper wall instead of stone
            testStore.stock[Mat.CopperIngot] = 1;
            econStage++;
        }
        else if (econStage == 9 && t > 19f) { Note($"swapGravel={testStore.stock[Mat.Gravel]}"); Deconstruct(At(-11.5f, 4)); econStage++; }
        else if (econStage == 10 && t > 20f)
        {
            Note($"ingots={testStore.stock[Mat.CopperIngot]}");
            testStore.stock[Mat.CopperIngot] = 0;
            testStore.stock[Mat.Planks] = 20;
            shopA = build.PlaceMachine(At4(bx + 19, ty), MachineKind.Launcher, false, Mat.Wood);
            shopB = build.PlaceMachine(At4(bx + 27, ty), MachineKind.Launcher, false, Mat.Wood);
            Note($"launchers={(shopA != null ? 1 : 0) + (shopB != null ? 1 : 0)} planksLeft={testStore.stock[Mat.Planks]}");
            machines.Market.Left = 25f;                         // limits start anew at t = 45
            build.Free = true;
            build.PlaceShape(At4(bx + 26, ty), logi[0], 0, Mat.Wood);
            build.Free = false;
            sim.FillRect(new RectInt((bx + 17) * T, y0 + 2, 12, 2), Mat.Planks, true);     // 6 planks on the belt, a log behind them
            sim.FillRect(new RectInt((bx + 17) * T - 2, y0 + 2, 2, 2), Mat.Logs, true);
            econStage++;
        }
        else if (econStage == 11 && t > 30f)
        {
            Note($"beltCargo={machines.Market.Demands[0].loaded}");
            int left = 0;
            for (int k = 0; k < 4; k++) { tools.TestRelease(shopB.Center, Mat.Planks, 16); left = tools.Held; tools.Held = 0; tools.HeldMat = 0; }
            Note($"cargo={machines.Market.Demands[0].loaded} coins={machines.Market.Coins} handLeft={left}");                 // 60 a minute for both launchers together, paid after the shot
            sim.FillRect(new RectInt((bx + 26) * T, y0 + 2, 8, 2), Mat.Planks, true);     // 4 planks stand on the belt of launcher B until the limit starts anew
            // logs and litter mixed: the hook takes logs only
            for (int k = 0; k < 12; k++) sim.FillRect(new RectInt(x0 - 150 + k * 2, y0, 2, 4), (k & 1) == 0 ? Mat.Logs : Mat.Litter, true);
            tools.Select(PlayerTools.Tool.Grab);
            tools.HeldMat = Mat.Logs;                           // the probe follows the real mouse in tests
            tools.HandleWorld(At(0, 0) + new Vector2(-148, 2), false, true, true, false);
            mixUntil = t + 1.5f;
            econStage++;
        }
        else if (econStage == 12 && t < mixUntil) tools.HandleWorld(new Vector2(Mathf.Lerp(x0 - 126, x0 - 150, (mixUntil - t) / 1.5f), y0 + 2), false, false, true, false);
        else if (econStage == 12)
        {
            tools.HandleWorld(At(-9.5f, 40), false, false, false, true);            // release right after the last grab
            econStage++;
        }
        else if (econStage == 13 && t > 34f)
        {
            tools.Select(PlayerTools.Tool.None);
            Note($"litter={sim.MatCount[Mat.Litter]} inHand={tools.Held}");
            for (int k = 0; k < 6; k++) build.PlaceShape(At4(bx + k, ty + 5), logi[0], 0, Mat.Wood);   // 6 belts, no logs in stock
            econStage++;
        }
        else if (econStage == 14 && t > 35f)
        {
            Note($"beltSites={sites.List.Count}");
            if (!showUiInTest) { econStage++; return; }
            build.OpenCategory = 1;
            build.Select(BuildCatalog.Categories[1].items[2]);
            build.FreezeHover(At(3, 2));
            econStage++;
        }
        else if (econStage == 15 && t > 37f)
        {
            build.Deselect(); build.OpenCategory = -1;
            tools.TestRelease(At(0.5f, 44), Mat.Logs, 10);      // one drop pays for the whole row, 4 are left over
            Note($"beltSites={sites.List.Count}");
            build.PlaceMachine(At4(bx + 1, ty + 8), MachineKind.Sawmill, false, Mat.Wood);
            tools.TestRelease(At(4, 68), Mat.Logs, 2);
            if (showUiInTest) machines.Selected = shopA;
            econStage++;
        }
        else if (econStage == 16 && t > 42f)
        {
            Deconstruct(At(4, 68));                             // cancelled: the 2 logs come back
            Note($"sites={sites.List.Count}");
            machines.Selected = null;
            econStage++;
        }
        else if (econStage == 17 && t > 50f) { Note($"newMinute={machines.Market.Coins} cargo={machines.Market.Demands[0].loaded}"); econStage++; }
        if (econStage == 15) build.RefreshHover();

        // a drill, a valve and a turbine rebuilt from another material by hand
        var drillPos = At4(bx + 40, ty);
        var valvePos = At4(bx + 36, ty + 3);
        var wheelAt = BuildUI.SnapTurbine(At(48, 50));
        var valveItem = BuildCatalog.Categories[6].items[2];
        void Place(int drill, int valve, int wheel)
        {
            build.PlaceDrill(drillPos, drill);
            build.PlaceValve(valvePos, valveItem, 0, valve);
            build.PlaceTurbine(wheelAt, 20f, wheel);
        }
        if (econSwap == 0 && econStage > 10 && t > 21f)
        {
            build.Free = true; Place(Mat.Wood, Mat.Stone, Mat.Bronze); build.Free = false;
            econSwap++;
        }
        else if (econSwap == 1 && t > 24f)
        {
            Place(Mat.Metal, Mat.Copper, Mat.Tin);
            Note($"rebuildSites={sites.List.Count} drillStops={(drills.List[0].site != null ? 1 : 0)}");
            econSwap++;
        }
        else if (econSwap == 2 && t > 25f)
        {
            tools.TestRelease(At(40.5f, 4), Mat.IronIngot, 16);
            tools.TestRelease(At(40.5f, 4), Mat.IronIngot, 4);
            tools.TestRelease(At(36.5f, 28), Mat.CopperIngot, 2);
            tools.TestRelease(wheelAt + new Vector2(3, 3), Mat.TinIngot, BuildUI.TurbinePrice(20f));
            Note($"rebuilt={drills.List.Count}:{MaterialDB.Names[drills.List[0].mat]},{valves.List.Count}:{MaterialDB.Names[valves.List[0].mat]},{sim.Wheels.Count}:{MaterialDB.Names[sim.Wheels.List[0].mat]} sites={sites.List.Count}");
            econSwap++;
        }
    }

    // ------------------------------------------------------------ video recording
    // -video <dir> -videoscene 0|1 -videoframes <n> -videoevery <k>: scripted camera, every k-th frame saved as JPG
    // straight from the render target (1920x1080, independent of the window and of FPS: the sim is frame-locked).
    const int VideoW = 1920, VideoH = 1080;
    string videoDir;
    int videoScene, videoFrames = 4500, videoEvery = 2, videoFrame, videoSaved;
    Texture2D videoTex;
    bool Recording => videoDir != null;
    int ViewW => Recording ? VideoW : Screen.width;
    int ViewH => Recording ? VideoH : Screen.height;

    // camera keys: frame, scene-coordinate centre x, y, pixels per cell
    static readonly float[,] EngineKeys =
    {
        { 0, 256, 144, 3.75f }, { 100, 256, 144, 3.75f },      // wide: lava chamber under the water boiler (sim paused)
        { 330, 256, 74, 8f }, { 960, 256, 74, 8f },             // boiler: lava heats the plate, water boils
        { 1260, 262, 158, 7f }, { 4200, 262, 158, 7f },         // chimney jet spins the wheel
        { 4500, 256, 144, 3.75f }, { 99999, 256, 144, 3.75f },
    };
    static readonly float[,] StreamKeys =
    {
        { 0, 262, 130, 4.0f }, { 99999, 262, 130, 4.0f },
    };

    void VideoDirector()
    {
        var keys = videoScene == 0 ? EngineKeys : StreamKeys;
        int k = 0;
        while (k < keys.GetLength(0) - 2 && videoFrame >= keys[k + 1, 0]) k++;
        float u = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(keys[k, 0], keys[k + 1, 0], videoFrame));
        var c = Vector2.Lerp(new Vector2(keys[k, 1], keys[k, 2]), new Vector2(keys[k + 1, 1], keys[k + 1, 2]), u) + (Vector2)ScenePresets.Origin;
        ppc = Mathf.Exp(Mathf.Lerp(Mathf.Log(keys[k, 3]), Mathf.Log(keys[k + 1, 3]), u));
        camPos = c - new Vector2(VideoW, VideoH) * 0.5f / ppc;

        if (videoScene == 0) paused = videoFrame < 100;
        else if (videoFrame > 30) sim.Paint(ScenePresets.WaterWheelStream, 1.6f, Mat.Water);
    }

    void CaptureVideoFrame()
    {
        if (videoFrame % videoEvery == 0)
        {
            if (videoTex == null) videoTex = new Texture2D(VideoW, VideoH, TextureFormat.RGBA32, false, true);
            var prev = RenderTexture.active;
            RenderTexture.active = render.Output;
            videoTex.ReadPixels(new Rect(0, 0, VideoW, VideoH), 0, 0, false);
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(videoDir, $"f_{videoSaved++:00000}.jpg"), videoTex.EncodeToJPG(93));
            if (videoFrame % 60 == 0)
            {
                var w = sim.Wheels.Count > 0 ? sim.Wheels.List[0] : null;
                File.AppendAllText(Path.Combine(videoDir, "log.txt"), string.Format(CultureInfo.InvariantCulture,
                    "frame={0} saved={1} sim={2:0.0} rpm={3:0.00} steam={4} water={5}\n", videoFrame, videoSaved, sim.SimTime,
                    w != null ? w.Rpm : 0f, sim.MatCount[Mat.Steam], sim.MatCount[Mat.Water]));
            }
        }
        if (++videoFrame >= videoFrames) Application.Quit();
    }

    // scene coordinates (original 512x288 sandbox) -> world
    static Vector2 SP(float x, float y) => new Vector2(x + ScenePresets.Origin.x, y + ScenePresets.Origin.y);
    static RectInt SR(int x, int y, int w, int h) => new RectInt(x + ScenePresets.Origin.x, y + ScenePresets.Origin.y, w, h);

    void Start()
    {
        PaceFrames();
        var cam = new GameObject("Camera").AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.cullingMask = 0;
        cam.gameObject.AddComponent<AudioListener>();

        sim = new FluidSim(Resources.Load<ComputeShader>("FluidSim"));
        render = new FluidRenderer(Resources.Load<ComputeShader>("FluidRender"), sim);
        ToolIcons.Init();
        sfx = new GameAudio(gameObject);
        drills = new DrillSystem(sim, sfx);
        DrillSystem.MaterialColor = m => sim.MatTable[m].color;
        valves = new ValveSystem(sim);
        machines = new MachineSystem(sim) { Audio = sfx, Drills = drills };
        sites = new ConstructionSystem(machines);
        ups = new Upgrades(machines.Market);
        web = new UpgradeScreen(ups, machines.Market, sfx);
        info = new InfoOverlay(sim, machines, valves, drills);
        matColors = Array.ConvertAll(sim.MatTable, m => (Color)m.color);
        build = new BuildUI(sim) { Drills = drills, Valves = valves, Machines = machines, Sites = sites, Ups = ups, OpenUpgrades = ToggleWeb };
        tools = new PlayerTools(sim, sfx, drills) { Flash = build.Flash, Valves = valves, Machines = machines, Sites = sites, Ups = ups, Free = () => build.Free };
        tip = new BlockTip(sim, tools, drills);
        machines.Notify = build.Flash;
        drills.Notify = build.Flash;
        machines.Market.Reached = m => build.Flash($"Веха: {m.name}. {m.text}");
        build.Picked = () => { tools.Select(PlayerTools.Tool.None); tool = Tool.None; drills.Selected = null; valves.Selected = null; machines.Selected = null; };
        paletteNames = Array.ConvertAll(Palette, m => MaterialDB.Names[m]);
        paletteLabels = (string[])paletteNames.Clone();
        weather = new Weather(sim);
        NewWorld();
        ParseArgs();
    }

    void NewWorld()
    {
        ClearMachines();
        ScenePresets.SteamEngine(sim);
        weather.Reset();
        FitCamera();
    }

    void OnDestroy()
    {
        sim?.Dispose();
        render?.Dispose();
    }

    const float MinPpc = 1.25f, MaxPpc = 40f;

    /// Frames the steam engine area (the original sandbox) next to the panel.
    void FitCamera()
    {
        float panel = 250f;
        ppc = Mathf.Min((Screen.width - panel) / ScenePresets.SceneW, (float)Screen.height / ScenePresets.SceneH);
        camPos = new Vector2(ScenePresets.Origin.x - panel / ppc,
            ScenePresets.Origin.y + (ScenePresets.SceneH * ppc - Screen.height) / (2f * ppc));
    }

    void ClampCamera()
    {
        Vector2 view = new Vector2(Screen.width, Screen.height) / ppc;
        Vector2 c = camPos + view * 0.5f;
        c.x = Mathf.Clamp(c.x, 0f, FluidSim.GridW);
        c.y = Mathf.Clamp(c.y, 0f, FluidSim.GridH);
        camPos = c - view * 0.5f;
    }

    void ParseArgs()   // tuning flags: -set Uniform v, -matk id k, -matf id field v, -view 0|1|2, -cam x y ppc
    {
        var args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "-autotest") autotestSeconds = float.Parse(args[i + 1], CultureInfo.InvariantCulture);
            if (args[i] == "-richyield") WorldConfig.Current.rich.yield = int.Parse(args[i + 1]);
            if (args[i] == "-rain") rainAt = float.Parse(args[i + 1], CultureInfo.InvariantCulture);
            if (args[i] == "-smeltfuel") smeltFuel = int.Parse(args[i + 1]);
            if (args[i] == "-smeltore") smeltOres = Array.ConvertAll(args[i + 1].Split(','), int.Parse);
            if (args[i] == "-smeltfeed") smeltFeed = int.Parse(args[i + 1]);
            if (args[i] == "-growth") TreeGrowth.StageSeconds = float.Parse(args[i + 1], CultureInfo.InvariantCulture);
            if (args[i] == "-smeltlen") smeltLen = int.Parse(args[i + 1]);
            if (args[i] == "-smelttrough") smeltTrough = int.Parse(args[i + 1]);
            if (args[i] == "-smeltfloor") smeltFloor = int.Parse(args[i + 1]);
            if (args[i] == "-shotdir") shotDir = args[i + 1];
            if (args[i] == "-minelevel") startMine = Mathf.Clamp(int.Parse(args[i + 1]), 0, MineShape.Levels);
            if (args[i] == "-coins") startCoins = int.Parse(args[i + 1]);
            if (args[i] == "-shotevery") shotEvery = float.Parse(args[i + 1], CultureInfo.InvariantCulture);
            if (args[i] == "-video") videoDir = args[i + 1];
            if (args[i] == "-videoscene") videoScene = int.Parse(args[i + 1]);
            if (args[i] == "-videoframes") videoFrames = int.Parse(args[i + 1]);
            if (args[i] == "-videoevery") videoEvery = int.Parse(args[i + 1]);
            if (args[i] == "-bench") benchStart = float.Parse(args[i + 1], CultureInfo.InvariantCulture);
            if (args[i] == "-view") { heatView = args[i + 1] == "1"; airView = args[i + 1] == "2"; }
            if (args[i] == "-set" && i + 2 < args.Length)
                sim.SetParam(args[i + 1], float.Parse(args[i + 2], CultureInfo.InvariantCulture));
            if (args[i] == "-matf" && i + 3 < args.Length)
                sim.SetMatField(int.Parse(args[i + 1]), args[i + 2], float.Parse(args[i + 3], CultureInfo.InvariantCulture));
            if (args[i] == "-matk" && i + 2 < args.Length)
                sim.SetConductivity(int.Parse(args[i + 1]), float.Parse(args[i + 2], CultureInfo.InvariantCulture));
            if (args[i] == "-hover" && i + 2 < args.Length)   // -hover <worldX> <worldY>: where the mouse would be: see-through troughs, the card of the block
                testHover = render.HoverPos = new Vector2(float.Parse(args[i + 1], CultureInfo.InvariantCulture), float.Parse(args[i + 2], CultureInfo.InvariantCulture));
            if (args[i] == "-cam" && i + 3 < args.Length)   // -cam <worldX> <worldY> <pixelsPerCell>
            {
                ppc = float.Parse(args[i + 3], CultureInfo.InvariantCulture);
                var c = new Vector2(float.Parse(args[i + 1], CultureInfo.InvariantCulture), float.Parse(args[i + 2], CultureInfo.InvariantCulture));
                camPos = c - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
                camGiven = true;
            }
        }
        toolsTest = Array.IndexOf(args, "-toolstest") >= 0;
        worldTest = Array.IndexOf(args, "-worldtest") >= 0;
        lakeTest = Array.IndexOf(args, "-laketest") >= 0;
        tipTest = Array.IndexOf(args, "-tiptest") >= 0;
        evapTest = Array.IndexOf(args, "-evaptest") >= 0;
        radTest = Array.IndexOf(args, "-radtest") >= 0;
        objTest = Array.IndexOf(args, "-objtest") >= 0;
        buildTest = Array.IndexOf(args, "-buildtest") >= 0;
        mineTest = Array.IndexOf(args, "-minetest") >= 0;
        fireTest = Array.IndexOf(args, "-firetest") >= 0;
        storeTest = Array.IndexOf(args, "-storetest") >= 0;
        econTest = Array.IndexOf(args, "-econtest") >= 0;
        lineTest = Array.IndexOf(args, "-linetest") >= 0;
        logiTest = Array.IndexOf(args, "-logitest") >= 0;
        smeltBeam = Array.IndexOf(args, "-smeltbeam") >= 0;
        metalTest = Array.IndexOf(args, "-metaltest") >= 0;
        smeltTest = Array.IndexOf(args, "-smelttest") >= 0;
        farmTest = Array.IndexOf(args, "-farmtest") >= 0;
        burnTest = Array.IndexOf(args, "-burntest") >= 0;
        upgradeTest = Array.IndexOf(args, "-upgradetest") >= 0;
        StartWith();
        info.On = Array.IndexOf(args, "-info") >= 0;
        if (Array.IndexOf(args, "-hidedebug") >= 0) showDebug = false;
        showIcons = Array.IndexOf(args, "-showicons") >= 0;
        showUiInTest = Array.IndexOf(args, "-showui") >= 0;
        bool fast = Array.IndexOf(args, "-fast") >= 0;      // every frame is 1/60 s of game time, as many as the GPU makes
        if (fast) Time.captureFramerate = 60;
        if (fast || Array.IndexOf(args, "-novsync") >= 0)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 1000;
        }
        if (Recording)
        {
            Directory.CreateDirectory(videoDir);
            File.WriteAllText(Path.Combine(videoDir, "log.txt"), "");
            showHelp = false;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 1000;
            if (videoScene == 1) ScenePresets.WaterWheel(sim);
        }
        if (autotestSeconds > 0)
        {
            build.Free = true;      // scenes are put up by the test itself; those that check prices switch it off
            showHelp = false;
            if (string.IsNullOrEmpty(shotDir)) shotDir = Application.dataPath + "/../shots";
            Directory.CreateDirectory(shotDir);
            File.WriteAllText(Path.Combine(shotDir, "log.txt"), "");
            nextShot = shotEvery;
            nextLog = 1f;
        }
    }

    /// One frame is one step of the world, so the game must run at 60 on any monitor: on a 144 Hz one plain vsync
    /// would both speed the world up and load the card 2.4 times as much.
    static void PaceFrames()
    {
        double hz = Screen.currentResolution.refreshRateRatio.value;
        int n = Mathf.Max(1, (int)System.Math.Round(hz / 60.0));
        QualitySettings.vSyncCount = System.Math.Abs(hz / n - 60.0) < 2.0 ? Mathf.Min(n, 4) : 0;
        Application.targetFrameRate = 60;      // used when vsync is off
    }

    void Update()
    {
        fps = Mathf.Lerp(fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-4f), 0.05f);
        if (Recording) VideoDirector(); else HandleInput();
        GpuTimer.BeginFrame();
        if (!paused) weather.Update(Time.deltaTime);
        render.Storm = weather.Storm;
        render.LineGrid = Mathf.MoveTowards(render.LineGrid, build.WantsGrid ? 1f : 0f, Time.unscaledDeltaTime * 6f);
        const int Edge = 24;      // cubes past the screen: deeper than sight goes into the ground
        sim.View = new RectInt((int)viewPos.x / FluidSim.Cube - Edge, (int)viewPos.y / FluidSim.Cube - Edge,
            (int)(ViewW / ppc) / FluidSim.Cube + 2 * Edge, (int)(ViewH / ppc) / FluidSim.Cube + 2 * Edge);
        sim.Step(paused);
        sim.TakeCollected(inventory);
        tools.Update(Time.deltaTime);
        valves.Update();
        AudioListener.volume = soundOn ? 1f : 0f;
        machines.View = new Rect(camPos, new Vector2(Screen.width, Screen.height) / ppc);
        if (!paused) drills.Update(Time.deltaTime, machines.View);
        if (!paused) machines.Update(Time.deltaTime);
        sites.Update();
        // a launcher's shot shakes the picture, not the camera
        float shake = machines.Shake * machines.Shake * 9f / ppc;
        viewPos = camPos + new Vector2(Mathf.PerlinNoise(Time.time * 31f, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, Time.time * 37f) - 0.5f) * 2f * shake;
        if (Time.frameCount % (showDebug || autotestSeconds > 0 ? 15 : 60) == 0) sim.RequestStats();   // scans the whole world
        GpuTimer.Mark("Misc");
        // behind another window the world goes on, but every third picture is enough
        if (Application.isFocused || autotestSeconds > 0 || Recording || Time.frameCount % 3 == 0)
        render.Render(viewPos, ppc, heatView ? 1 : airView ? 2 : 0, ViewW, ViewH, ScenePresets.BaseSurface);
        if (Recording) { CaptureVideoFrame(); return; }
        Autotest();
        Bench();
    }

    // ------------------------------------------------------------ input
    Vector2 MouseWorld(Vector3 m) => camPos + new Vector2(m.x, m.y) / ppc;

    Vector2 viewPos;        // camera position with the shake of a shot

    void ToggleWeb()
    {
        web.Toggle();
        if (!web.Open) return;
        tools.EndStroke();
        build.EndStroke();
    }

    void HandleInput()
    {
        if (Input.GetKeyDown(KeyCode.U)) ToggleWeb();
        if (web.Open)       // covers everything; the world goes on under it
        {
            if (Input.GetKeyDown(KeyCode.Escape)) web.Close();
            if (Input.GetKeyDown(KeyCode.Space)) paused = !paused;
            lastMouse = Input.mousePosition;
            strokeOnUI = true;
            tip.Hide();
            return;
        }
        if (Input.GetKeyDown(KeyCode.Tab)) info.On = !info.On;
        panelRect = showDebug ? new Rect(8, 8, 236, Screen.height - 16) : Rect.zero;
        Vector3 mouse = Input.mousePosition;
        var gui = new Vector2(mouse.x, Screen.height - mouse.y);
        bool overUI = panelRect.Contains(gui) || build.IsOverUI(gui) || (drills.Selected != null && drillPanel.Contains(gui))
            || (valves.Selected != null && valves.Panel.Contains(gui)) || (machines.Selected != null && machines.Panel.Contains(gui));
        Vector2 world = MouseWorld(mouse);

        float scroll = Input.mouseScrollDelta.y;
        if (!overUI && Mathf.Abs(scroll) > 0.01f)
        {
            ppc = Mathf.Clamp(ppc * Mathf.Pow(1.15f, scroll), MinPpc, MaxPpc);
            camPos = world - new Vector2(mouse.x, mouse.y) / ppc;
            world = MouseWorld(mouse);
        }
        if (Input.GetMouseButton(1) || Input.GetMouseButton(2))
            camPos -= new Vector2(mouse.x - lastMouse.x, mouse.y - lastMouse.y) / ppc;
        float pan = 600f / ppc * Time.unscaledDeltaTime * (Input.GetKey(KeyCode.LeftShift) ? 3f : 1f);
        if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) camPos.x -= pan;
        if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) camPos.x += pan;
        if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) camPos.y -= pan;
        if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) camPos.y += pan;
        ClampCamera();

        if (Input.GetKeyDown(KeyCode.Space)) paused = !paused;
        if (Input.GetKeyDown(KeyCode.T)) { heatView = !heatView; airView = false; }
        if (Input.GetKeyDown(KeyCode.Y)) { airView = !airView; heatView = false; }
        if (Input.GetKeyDown(KeyCode.F5)) NewWorld();
        if (Input.GetKeyDown(KeyCode.F)) FitCamera();
        if (Input.GetKeyDown(KeyCode.H)) showHelp = !showHelp;
        if (Input.GetKeyDown(KeyCode.Z))
        {
            if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) showDebug = !showDebug;
            else if (build.Undo()) sfx.Play(GameAudio.Sfx.Dismantle, 0.6f);
        }
        if (Input.GetKeyDown(KeyCode.G)) PickTool(PlayerTools.Tool.Grab);
        if (Input.GetKeyDown(KeyCode.Q)) PickTool(PlayerTools.Tool.Mine);
        if (Input.GetKeyDown(KeyCode.X)) PickTool(PlayerTools.Tool.Deconstruct);
        if (Input.GetKeyDown(KeyCode.E)) PickTool(PlayerTools.Tool.Ignite);
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (tools.Current != PlayerTools.Tool.None) tools.Select(PlayerTools.Tool.None);
            drills.Selected = null;
            valves.Selected = null;
            machines.Selected = null;
            if (tool != Tool.None) tool = Tool.None;
        }
        if (tool != Tool.None && !build.TurbineSelected)
        {
            if (Input.GetKeyDown(KeyCode.LeftBracket)) brushRadius = Mathf.Max(1f, brushRadius - 1f);
            if (Input.GetKeyDown(KeyCode.RightBracket)) brushRadius = Mathf.Min(60f, brushRadius + 1f);
        }
        build.HandleKeys();   // R rotate, Esc, 1-0 items of the open section, Shift+1-9 materials, [ ] turbine size

        bool down = Input.GetMouseButtonDown(0);
        if (down)
        {
            strokeOnUI = overUI;
            lastBrushWorld = world;
        }
        if (build.PrintMode)
        {
            if (!overUI || Input.GetMouseButton(0) || Input.GetMouseButtonUp(0)) build.HandlePrint(world, down && !overUI, Input.GetMouseButton(0) && !strokeOnUI);
        }
        else if (build.Active)
        {
            if (!lineTest && !logiTest && (!overUI || Input.GetMouseButton(0) || build.Stroking)) build.HandleWorld(world, down && !overUI, Input.GetMouseButton(0) && !strokeOnUI);
        }
        else if (tools.Current != PlayerTools.Tool.None)
        {
            if (autotestSeconds <= 0) tools.HandleWorld(world, overUI, down, Input.GetMouseButton(0) && !strokeOnUI, Input.GetMouseButtonUp(0));
        }
        else if (tool != Tool.None)
        {
            if (Input.GetMouseButton(0) && !strokeOnUI)
            {
                float dist = Vector2.Distance(lastBrushWorld, world);
                int steps = Mathf.Clamp(Mathf.CeilToInt(dist / Mathf.Max(1f, brushRadius * 0.5f)), 1, 8);
                for (int s = 1; s <= steps; s++) ApplyTool(Vector2.Lerp(lastBrushWorld, world, s / (float)steps));
                lastBrushWorld = world;
            }
        }
        else if (down && !overUI)
        {
            // no tool: a click opens a machine's settings
            drills.Selected = drills.At(world);
            machines.Selected = drills.Selected == null ? machines.At(world) : null;
            valves.Selected = drills.Selected == null && machines.Selected == null ? valves.At(world) : null;
        }
        bool idle = !build.Active && !build.PrintMode && tools.Current == PlayerTools.Tool.None && tool == Tool.None;
        hoverSite = !overUI ? sites.At(world) : null;
        if (autotestSeconds <= 0) tools.SetMouse(world, overUI);   // tests move their own mouse
        if (autotestSeconds <= 0) render.HoverPos = overUI ? new Vector2(-1000, -1000) : world;
        hoverDrill = !overUI ? drills.At(world) : null;
        hoverMachine = !overUI && hoverDrill == null && idle ? machines.At(world) : null;
        hoverValve = !overUI && hoverDrill == null && hoverMachine == null && idle ? valves.At(world) : null;

        lastMouse = mouse;
        if (testHover != null) { world = testHover.Value; gui = new Vector2((world.x - camPos.x) * ppc, Screen.height - (world.y - camPos.y) * ppc); }
        // a pressed button means work, and a build item on the cursor has a label of its own
        bool busy = overUI || build.Active || build.PrintMode || Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);
        tip.Update(world, gui, ppc, testHover != null || (autotestSeconds <= 0 && !busy));
        sim.RequestProbe(world);
    }

    void ClearMachines() { drills.Clear(); valves.Clear(); machines.Clear(); sites.Clear(); ups.Clear(); StartWith(); }

    int startMine, startCoins;      // -minelevel, -coins: kept over a clearing
    void StartWith() { ups.Find("mine").level = startMine; machines.Market.Coins = startCoins; }

    DrillSystem.Drill hoverDrill;
    Site hoverSite;
    ValveSystem.Valve hoverValve;
    Machine hoverMachine;

    void PickTool(PlayerTools.Tool t)
    {
        tools.Select(t);
        if (tools.Current != PlayerTools.Tool.None) { build.Deselect(); tool = Tool.None; drills.Selected = null; valves.Selected = null; machines.Selected = null; }
    }

    void ApplyTool(Vector2 p)
    {
        switch (tool)
        {
            case Tool.Paint: sim.Paint(p, brushRadius, material); break;
            case Tool.Collect: sim.Collect(p, brushRadius); break;
            case Tool.Heat: sim.Heat(p, brushRadius, 600f); break;
            case Tool.Cool: sim.Heat(p, brushRadius, -600f); break;
        }
    }

    // ------------------------------------------------------------ UI
    GUIStyle small, title;

    void OnGUI()
    {
        if (Event.current.type == EventType.Repaint && render?.Output != null)
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), render.Output, ScaleMode.StretchToFill, false);
        if ((autotestSeconds > 0 && !showUiInTest) || Recording) return;

        if (small == null)
        {
            small = new GUIStyle(GUI.skin.label) { fontSize = 12, richText = true, wordWrap = true };
            title = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold, richText = true };
        }

        var mgui = Event.current.mousePosition;
        if (web.Open)
        {
            if (Event.current.type == EventType.Repaint) Cursor.visible = true;
            web.Draw();
            return;
        }
        Gfx.SetView(viewPos, ppc);
        machines.InfoMode = info.On;
        drills.Draw(sim, hoverDrill);
        valves.Draw(hoverValve);
        machines.Draw(hoverMachine, small);
        sites.Draw(hoverSite, small);
        info.Draw(small);
        tools.Quiet = build.Active || build.PrintMode;
        tools.DrawWorld();
        build.DrawPreview(viewPos, ppc, panelRect.Contains(mgui) || build.IsOverUI(mgui));

        if (showDebug) DrawDebugPanel();
        else GUI.Label(new Rect(10, 6, 300, 20), "<color=#bbb>Z — отладочная панель</color>", small);

        build.Draw(showDebug ? panelRect.xMax + 8 : 8f);
        DrawToolButtons();
        DrawDrillPanel();
        valves.DrawPanel(title, small, matColors);
        machines.DrawPanel(title, small, matColors);
        if (showIcons)   // -showicons: every procedural icon and crack stage, large (art check)
        {
            var all = new[] { ToolIcons.Pickaxe, ToolIcons.Axe, ToolIcons.Shovel, ToolIcons.Hook, ToolIcons.Wrench, ToolIcons.Drill, ToolIcons.Conveyor, ToolIcons.ConveyorDiag, ToolIcons.Torch, ToolIcons.Valve, ToolIcons.ValveFilter, ToolIcons.Caster, ToolIcons.Trough, ToolIcons.TroughDiag, ToolIcons.Crate, ToolIcons.Workbench, ToolIcons.Sawmill, ToolIcons.SawBlade, ToolIcons.Launcher, ToolIcons.Lock, ToolIcons.Bucket, ToolIcons.Blueprint, ToolIcons.Info, ToolIcons.Nursery, ToolIcons.Planter, ToolIcons.Splitter, ToolIcons.Crossing, ToolIcons.Coin };
            for (int i = 0; i < all.Length; i++) { var at = new Vector2(20 + i % 12 * 110, i < 12 ? 20 : i < 24 ? 240 : 350); Gfx.Fill(new Rect(at.x, at.y, 100, 100), new Color(0.3f, 0.32f, 0.36f)); GUI.DrawTexture(new Rect(at.x + 2, at.y + 2, 96, 96), all[i]); }
            int at0 = 0;
            foreach (int m in ValveSystem.Filterable) { var at = new Vector2(20 + at0 % 16 * 78, 470 + at0 / 16 * 78); at0++; Gfx.Fill(new Rect(at.x, at.y, 72, 72), new Color(0.3f, 0.32f, 0.36f)); GUI.DrawTexture(new Rect(at.x + 4, at.y + 4, 64, 64), ToolIcons.Item(m)); }
            for (int i = 0; i < ToolIcons.Cracks.Length; i++) { Gfx.Fill(new Rect(20 + i * 110, 130, 96, 96), new Color(0.45f, 0.43f, 0.4f)); GUI.DrawTexture(new Rect(20 + i * 110, 130, 96, 96), ToolIcons.Cracks[i]); }
        }
        tip.Avoid.Clear();
        build.AddRects(tip.Avoid);
        tip.Avoid.Add(panelRect); tip.Avoid.Add(drillPanel); tip.Avoid.Add(valves.Panel); tip.Avoid.Add(machines.Panel);
        tip.Avoid.Add(tools.HintRect); tip.Avoid.Add(tools.HeldRect);
        tip.Draw();
        if (testHover != null) { var h = Gfx.ToGui(testHover.Value); Gfx.Frame(new Rect(h.x - 5, h.y - 5, 10, 10), Color.magenta, 2f); }
        if (Event.current.type == EventType.Repaint) Cursor.visible = !tools.CursorShown;
        tools.DrawCursor(mgui, small);
    }

    GUIStyle caption, tipStyle;

    void DrawToolButtons()
    {
        if (caption == null)
        {
            caption = new GUIStyle(GUI.skin.label) { fontSize = 10, richText = true, alignment = TextAnchor.UpperCenter };
            tipStyle = new GUIStyle(GUI.skin.box) { fontSize = 12, richText = true, wordWrap = true, alignment = TextAnchor.UpperLeft, padding = new RectOffset(10, 10, 8, 8) };
            tipStyle.normal.textColor = new Color(0.92f, 0.92f, 0.9f);
        }
        float w = PlayerTools.ButtonW;
        var l = build.LeftToolsRect;
        var r = build.RightToolsRect;
        string tip = null;
        Rect tipAnchor = default;
        void Btn(Rect rect, PlayerTools.Tool t, Texture2D icon, string name, string key, string hint, bool locked = false)
        {
            var h = tools.DrawButton(rect, t, icon, name, key, hint, caption, locked);
            if (h != null) { tip = h; tipAnchor = rect; }
            if (tools.Current == t && t != PlayerTools.Tool.None) { build.Deselect(); }
        }
        var prevTool = tools.Current;
        Btn(new Rect(l.x, l.y, w, l.height), PlayerTools.Tool.Ignite, ToolIcons.Torch, "Нагрев", "E",
            tools.HeatLevel == 0 ? $"<color=#ffc060>Откройте в улучшениях (U), до него {ups.Find("heat").PathCost} мон.</color>\nГреет пятно под курсором и поджигает: сначала ветки, потом доски и брёвна, потом уголь."
            : $"Каждый клик греет пятно под курсором, но не выше {Upgrades.HeatCaps[tools.HeatLevel]:0}°C. Поджигает: {Upgrades.HeatWhat[tools.HeatLevel]}. Огонь дальше пойдёт сам."
                + (tools.HeatLevel < Upgrades.HeatCaps.Length - 1 ? $" Со следующим улучшением: {Upgrades.HeatWhat[tools.HeatLevel + 1]}." : ""), tools.HeatLevel == 0);
        Btn(new Rect(l.x + w + 4, l.y, w, l.height), PlayerTools.Tool.Grab, ToolIcons.Hook, "Захват", "G",
            $"Зажмите ЛКМ над сыпучим — крюк соберёт до {tools.HandCapacity} кубов одного материала (больше — в улучшениях, там же и жидкости): какой схватил первым, остальные не тронет. Отпустите — высыплет; над складом, лесопилкой или масс-драйвером — положит внутрь, над стройкой — отдаст на неё.");
        Btn(new Rect(l.x + 2 * (w + 4), l.y, w, l.height), PlayerTools.Tool.Mine, ToolIcons.Pickaxe, "Сбор", "Q",
            $"Удар приходится на пятно из {ups.MineCells.Length} клеток вокруг курсора (растёт в улучшениях), на все кубы того материала, по которому кликнули: дерево — 5 ударов, земля — 3, камень — 6, уголь — 8, руда — 10. Разбитое рассыпается и падает. Не чаще 5 ударов в секунду, повреждение заживает за минуту.");
        Btn(new Rect(r.x, r.y, w, r.height), PlayerTools.Tool.Deconstruct, ToolIcons.Wrench, "Разбор", "X",
            "Убирает построенное: механизм под курсором целиком, иначе постройки в квадрате 4×4 вокруг курсора (можно вести). Материалы уходят на склад, где такие уже лежат, иначе падают на землю. Стройку отменяет.");
        // info mode is a switch, not a tool: it goes together with any of them
        var ir = new Rect(r.x + w + 4, r.y, w, r.height);
        var bg = GUI.backgroundColor;
        if (info.On) GUI.backgroundColor = new Color(0.55f, 0.8f, 1f);
        if (GUI.Button(ir, GUIContent.none)) info.On = !info.On;
        GUI.backgroundColor = bg;
        if (info.On) Gfx.Frame(ir, new Color(0.45f, 0.75f, 1f), 2f);
        GUI.DrawTexture(new Rect(ir.center.x - 13, ir.y + 2, 26, 26), ToolIcons.Info);
        GUI.Label(new Rect(ir.x, ir.y + 26, ir.width, 16), "Инфо <color=#888>Tab</color>", caption);
        if (ir.Contains(Event.current.mousePosition)) { tip = "<b>Инфо</b>  <color=#aaa>Tab</color>\nЗначки поверх построек: что пропускают фильтры, что делают и сколько накопили лесопилки и литейные машины, что лежит на складах."; tipAnchor = ir; }
        if (tools.Current != prevTool && tools.Current != PlayerTools.Tool.None) { tool = Tool.None; drills.Selected = null; valves.Selected = null; machines.Selected = null; }
        if (tip != null)
        {
            const float tw = 280f;
            float th = tipStyle.CalcHeight(new GUIContent(tip), tw);
            var tr = new Rect(Mathf.Clamp(tipAnchor.center.x - tw * 0.5f, 4, Screen.width - tw - 4), tipAnchor.y - th - 14, tw, th);
            Gfx.Fill(tr, new Color(0.08f, 0.08f, 0.1f, 0.94f));
            Gfx.Frame(tr, new Color(1f, 0.8f, 0.35f, 0.6f));
            GUI.Label(tr, tip, tipStyle);
        }
    }

    void DrawDrillPanel()
    {
        var d = drills.Selected;
        if (d == null) { drillPanel = Rect.zero; return; }
        var apex = Gfx.ToGui(d.Apex);
        var r = new Rect(apex.x - 140, apex.y - 158, 280, 148);
        r.x = Mathf.Clamp(r.x, 4, Screen.width - r.width - 4);
        r.y = Mathf.Clamp(r.y, 4, Screen.height - r.height - 4);
        drillPanel = r;
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.92f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.7f));
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Бур</b> · {MaterialDB.Names[d.mat]}, скорость {d.speed * 100f:0}%", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 36),
            $"{d.status}\nГлубина: {d.Depth} бл.   Груз: {d.LoadTotal}", small);
        GUI.Label(new Rect(r.x + 10, r.y + 66, r.width - 20, 38), "Порода лежит в чаше: берите захватом или подведите ленты к выходам слева и справа.", small);
        if (GUI.Button(new Rect(r.x + 10, r.y + 110, 128, 28), d.running ? "Остановить" : "Запустить")) d.running = !d.running;
        if (GUI.Button(new Rect(r.xMax - 138, r.y + 110, 128, 28), "Закрыть")) drills.Selected = null;
    }

    void DrawDebugPanel()
    {
        GUILayout.BeginArea(panelRect, GUI.skin.box);
        GUILayout.Label("Fluid Sandbox", title);

        GUILayout.Label("Отладочная кисть  <color=#888>Z — скрыть</color>", small);
        int shownTool = build.Active || tool == Tool.None ? -1 : (int)tool - 1;   // build items and player tools replace the brush
        int newTool = GUILayout.SelectionGrid(shownTool, ToolNames, 2);
        if (newTool != shownTool) { tool = (Tool)(newTool + 1); build.Deselect(); tools.Select(PlayerTools.Tool.None); drills.Selected = null; }

        GUILayout.Label("Материал кисти · в скобках — собрано", small);
        for (int i = 0; i < Palette.Length; i++)
        {
            float have = inventory[Palette[i]];
            paletteLabels[i] = have >= 1f ? $"{paletteNames[i]} ({have:0})" : paletteNames[i];
        }
        int sel = build.Active || tool != Tool.Paint ? -1 : Array.IndexOf(Palette, material);
        int newSel = GUILayout.SelectionGrid(sel, paletteLabels, 2);
        if (newSel != sel) { material = Palette[newSel]; tool = Tool.Paint; build.Deselect(); tools.Select(PlayerTools.Tool.None); drills.Selected = null; }

        GUILayout.Label($"Кисть: {brushRadius:0}  ([ ])", small);
        brushRadius = GUILayout.HorizontalSlider(brushRadius, 1f, 60f);

        GUILayout.Space(6);
        GUILayout.Label($"Скорость симуляции: {sim.Substeps}", small);
        sim.Substeps = Mathf.RoundToInt(GUILayout.HorizontalSlider(sim.Substeps, 1, 16));
        GUILayout.Label($"Скорость тепла: {sim.HeatSpeed:0.00}x", small);
        sim.HeatSpeed = GUILayout.HorizontalSlider(sim.HeatSpeed, 0.25f, 4f);
        GUILayout.Label($"Масса колеса: {sim.Wheels.MassScale:0.00}x", small);
        sim.Wheels.MassScale = GUILayout.HorizontalSlider(sim.Wheels.MassScale, 0.1f, 5f);
        GUILayout.Label($"Трение оси: {sim.Wheels.Friction:0.00}", small);
        sim.Wheels.Friction = GUILayout.HorizontalSlider(sim.Wheels.Friction, 0f, 2f);
        GUILayout.Label($"Свечение: {render.GlowStrength:0.00}", small);
        render.GlowStrength = GUILayout.HorizontalSlider(render.GlowStrength, 0f, 3f);
        GUILayout.Label($"Сила света: {render.LightGain:0.00}  Фон: {render.Ambient:0.00}", small);
        render.LightGain = GUILayout.HorizontalSlider(render.LightGain, 0f, 4f);
        render.Ambient = GUILayout.HorizontalSlider(render.Ambient, 0f, 1f);
        GUILayout.Label($"Экспозиция: {render.Exposure:0.00}", small);
        render.Exposure = GUILayout.HorizontalSlider(render.Exposure, 0.3f, 3f);

        GUILayout.Space(6);
        paused = GUILayout.Toggle(paused, " Пауза (Space)");
        soundOn = GUILayout.Toggle(soundOn, " Звук (для проверки звуков)");
        heatView = GUILayout.Toggle(heatView, " Температура (T)");
        airView = GUILayout.Toggle(airView, " Потоки воздуха (Y)");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Сброс (F5)")) NewWorld();
        if (GUILayout.Button("Очистить")) { ClearMachines(); sim.Clear(); }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("+1000 монет")) machines.Market.Coins += 1000;
        GUI.enabled = !weather.Raining;
        if (GUILayout.Button("Дождь сюда")) RainHere(1);
        GUI.enabled = true;
        GUILayout.EndHorizontal();

        GUILayout.Space(6);
        GUILayout.Label(StatsText(), small);
        GUILayout.Label(ProbeText(), small);
        if (showHelp)
            GUILayout.Label("<color=#aaa>Внизу: нагрев (E), захват (G), сбор (Q), стройка, разбор (X). Цифры 1–0 — постройка открытого раздела, Shift+1–9 — её материал. Платят со складов или приносят захватом. R — поворот, Esc — отмена, Ctrl+Z — убрать последнюю постройку. Клик по буру, клапану, складу, лесопилке или масс-драйверу без инструмента — его настройки. ПКМ/СКМ или WASD — двигать (Shift — быстрее), колесо — зум, F — к движку, F5 — сброс, Z — скрыть панель, H — справка</color>", small);
        GUILayout.EndArea();
    }

    string StatsText()
    {
        var sb = new StringBuilder();
        sb.Append($"FPS {fps:0}   частиц {sim.AliveParticles}   активных тайлов {sim.ActiveTileCount}\n");
        sb.Append($"Вода {sim.MatCount[Mat.Water]}  Пар {sim.MatCount[Mat.Steam]}\n");
        sb.Append($"Лава {sim.MatCount[Mat.Lava]}  Шлак {sim.MatCount[Mat.Slag]}  Базальт {sim.MatCount[Mat.Basalt]}\n");
        sb.Append($"Железо макс. {sim.MatMaxT[Mat.Metal]}°C");
        for (int i = 0; i < sim.Wheels.Count; i++)
        {
            var w = sim.Wheels.List[i];
            sb.Append($"\nКолесо {i + 1} ({MaterialDB.Names[w.mat]}): {w.Rpm:0.0} об/мин, до {w.MaxTemp:0}°C");
        }
        return sb.ToString();
    }

    string ProbeText()
    {
        var d = sim.ProbeData;
        if (d[0] < 0) return "";
        int m = (int)d[0];
        if (m != 0) return $"Под курсором: {MaterialDB.Names[m]}, {d[1]:0}°C";
        if (d[2] > 0) return $"Под курсором: {MaterialDB.Names[Mathf.Clamp((int)d[3], 0, Mat.Count - 1)]}, {d[1]:0}°C";
        return "Под курсором: воздух";
    }

    string InventoryText()
    {
        var sb = new StringBuilder();
        for (int i = 1; i < Mat.Count; i++)
            if (inventory[i] >= 1f) sb.Append(MaterialDB.Names[i].Replace(' ', '_')).Append(':').Append(Mathf.RoundToInt(inventory[i])).Append(',');
        return sb.Length > 0 ? sb.ToString() : "-";
    }

    // ------------------------------------------------------------ autotest
    void Autotest()
    {
        if (autotestSeconds <= 0) return;
        if (quitFrames >= 0)
        {
            if (--quitFrames < 0) Application.Quit();
            return;
        }
        float t = Time.timeSinceLevelLoad;
        if (rainAt >= 0 && t > rainAt) { rainAt = -1f; RainHere(1); }
        if (worldTest) WorldTest(t);
        if (lakeTest) LakeTest(t);
        if (tipTest) TipTest(t);
        if (evapTest) EvapTest(t);
        if (toolsTest) ToolsTest(t);
        if (radTest) RadTest(t);
        if (objTest) ObjTest(t);
        if (buildTest) BuildTest(t);
        if (mineTest) MineTest(t);
        if (fireTest) FireTest(t);
        if (storeTest) StoreTest(t);
        if (econTest) EconTest(t);
        if (lineTest) LineTest(t);
        if (logiTest) LogiTest(t);
        if (metalTest) MetalTest(t);
        if (farmTest) FarmTest(t);
        if (smeltTest) SmeltTest(t);
        if (burnTest) BurnTest(t);
        if (upgradeTest) UpgradeTest(t);
        if (t >= nextLog)
        {
            nextLog += 1f;
            var w = sim.Wheels.Count > 0 ? sim.Wheels.List[0] : null;
            string line = string.Format(CultureInfo.InvariantCulture,
                "t={0:0} sim={1:0.0} fps={2:0} alive={3} water={4} steam={5} lava={6} slag={7} tiles={8} metalMax={9} waterMax={10} lavaMax={11} wheelRpm={12:0.00} angle={13:0.00} oil={14} mCu={15} mSn={16} mBr={17} br={18} inv={19} cuMax={20:0} radT={21:0}/{22:0}/{23:0}/{24:0} wheelT={25:0} sand={26} bad={27}/{28} wheels={29} mSnAll={30} stone={31} storeGravel={32} storeBronze={33} wood={34} metal={35} mFe={36}\n",
                t, sim.SimTime, fps, sim.AliveParticles, sim.MatCount[Mat.Water], sim.MatCount[Mat.Steam], sim.MatCount[Mat.Lava],
                sim.MatCount[Mat.Slag], sim.ActiveTileCount, sim.MatMaxT[Mat.Metal], sim.MatMaxT[Mat.Water], sim.MatMaxT[Mat.Lava],
                w != null ? w.Rpm : 0f, w != null ? w.angle : 0f, sim.MatCount[Mat.Oil], sim.MatCount[Mat.MoltenCopper],
                sim.MatCount[Mat.MoltenTin], sim.MatCount[Mat.MoltenBronze], sim.MatCount[Mat.Bronze], InventoryText(), sim.MatMaxT[Mat.Copper], radT[0], radT[1], radT[2], radT[3], w != null ? w.MaxTemp : 0f, sim.MatCount[Mat.Sand], sim.BadTemp, sim.BadAir, sim.Wheels.Count, sim.MatCount[Mat.MoltenTin] + sim.MatCount[Mat.Tin],
                sim.MatCount[Mat.Stone], machines.InStorages(Mat.Gravel), machines.InStorages(Mat.BronzeIngot), sim.MatCount[Mat.Wood], sim.MatCount[Mat.Metal], sim.MatCount[Mat.MoltenMetal]);
            if (mineTest)
                line = line.TrimEnd('\n') + string.Format(CultureInfo.InvariantCulture,
                    " | leaves={0} logs={1} litter={2} looseDirt={3} gravel={4} cuOre={5} dirt={6} copper={7} felled={8} burstHits={9} grabbed={10} held={11} drill=[{12} d{13} load{14}] belt={15}\n",
                    sim.MatCount[Mat.Leaves], sim.MatCount[Mat.Logs], sim.MatCount[Mat.Litter], sim.MatCount[Mat.LooseDirt], sim.MatCount[Mat.Gravel],
                    sim.MatCount[Mat.CopperOre], sim.MatCount[Mat.Dirt], sim.MatCount[Mat.Copper], tools.LastFelled, mineHitsAfterBurst, grabbedInTest, tools.Held,
                    testDrill != null ? testDrill.status : "-", testDrill != null ? testDrill.Depth : 0, testDrill != null ? testDrill.LoadTotal : 0, sim.MatCount[Mat.Sand]);
            if (worldTest || lakeTest)
                line = line.TrimEnd('\n') + $" | drill=[{(testDrill != null ? $"{testDrill.status} d{testDrill.Depth} load{testDrill.LoadTotal} rich{drills.RichLeft(testDrill)} mined{bowlSum}" : "-")}] [{worldNote}] seen={caveSeen} rain={weather.Raining}\n";
            if (fireTest)
                line = line.TrimEnd('\n') + string.Format(CultureInfo.InvariantCulture,
                    " | logs={0} logsMax={1} coalLump={2} coalMax={3} ash={4} lava={5} water={6} sand={7} clicks={8} valves={9} heat={10} ({11:0}/{12:0}/{13:0})\n",
                    sim.MatCount[Mat.Logs], sim.MatMaxT[Mat.Logs], sim.MatCount[Mat.CoalLump], sim.MatMaxT[Mat.CoalLump], sim.MatCount[Mat.Ash],
                    sim.MatCount[Mat.Lava], sim.MatCount[Mat.Water], sim.MatCount[Mat.Sand], tools.IgniteClicks, valves.List.Count,
                    string.Join("/", heatT.Select(x => x > 600f ? 1 : 0)), heatT[0], heatT[1], heatT[2]);
            if (smeltTest)
                line = line.TrimEnd('\n') + string.Format(CultureInfo.InvariantCulture,
                    " | fire={0:0} floor={1:0} bed={2:0} trough={3:0}/{4:0} belt={5:0} fuel={6}/{7} ore={8}/{9} mCu={10} cu={11} ingots={12} ingotMax={13} crafted={14} ash={15} valves={16} wood={17} melt={18:0.0}\n",
                    smeltT[0], smeltT[1], smeltT[2], smeltT[3], smeltT[4], smeltT[5], sim.MatCount[smeltFuel], smeltLogs, SmeltOreLeft, smeltOre,
                    sim.MatCount[SmeltMelt], sim.MatCount[sim.MatTable[SmeltMelt].coldTo], sim.MatCount[SmeltIngot], sim.MatMaxT[SmeltIngot], testCaster != null ? testCaster.crafted : -1,
                    sim.MatCount[Mat.Ash], valves.List.Count, sim.MatCount[Mat.Wood], testCaster != null ? testCaster.melt : 0f);
            if (burnTest)
                line = line.TrimEnd('\n') + $" | destroyed={machines.Destroyed} machines={machines.List.Count} drills={drills.List.Count} wood={sim.MatCount[Mat.Wood]} gravel={sim.MatCount[Mat.Gravel]} ingots={sim.MatCount[Mat.CopperIngot]} ingotMax={sim.MatMaxT[Mat.CopperIngot]} logs={sim.MatCount[Mat.Logs]} ash={sim.MatCount[Mat.Ash]} mCu={sim.MatCount[Mat.MoltenCopper]} cu={sim.MatCount[Mat.Copper]}\n";
            if (storeTest)
                line = line.TrimEnd('\n') + string.Format(CultureInfo.InvariantCulture,
                    " | bench={0}/{1} crafted={2} store={3} storeLogs={4} storePlanks={5} planks={6} logs={7} refused={8} inserted={9} handLeft={10} machines={11}\n",
                    testBench != null ? testBench.stock[Mat.Logs] : -1, testBench != null ? testBench.output[Mat.Planks] : -1, testBench != null ? testBench.crafted : -1,
                    testStore != null ? testStore.Total : -1, testStore != null ? testStore.stock[Mat.Logs] : -1, testStore != null ? testStore.stock[Mat.Planks] : -1,
                    sim.MatCount[Mat.Planks], sim.MatCount[Mat.Logs], tools.Refused, tools.LastInserted, handLeft, machines.List.Count);
            if (metalTest) line = line.TrimEnd('\n') + $" | [{metalNote}]\n";
            if (logiTest) line = line.TrimEnd('\n') + $" | [{logiNote}]\n";
            if (lineTest)
                line = line.TrimEnd('\n') + $" | storeA={InStore(0)} storeB={InStore(1)} storeC={InStore(2)} back={InStore(3)}/{InStore(4)}/{InStore(5)} level={sim.MatCount[Mat.Copper]} slope={sim.MatCount[Mat.Tin]} gravel={sim.MatCount[Mat.Gravel]} [{lineNote}]\n";
            if (evapTest) line = line.TrimEnd('\n') + string.Format(CultureInfo.InvariantCulture, " | {0} T={1:0.0}/{2:0.0}/{3:0.0}/{4:0.0} warm={5:0}\n", evapNote, evapT[0], evapT[1], evapT[2], evapT[3], evapWarm);
            if (farmTest) line = line.TrimEnd('\n') + FarmLine();
            if (upgradeTest) line = line.TrimEnd('\n') + $" | coins={machines.Market.Coins} spent={machines.Market.Spent} shots={machines.Fired} sites={sites.List.Count} [{upNote}]\n";
            if (econTest)
                line = line.TrimEnd('\n') + $" | logs={sim.MatCount[Mat.Logs]} planks={sim.MatCount[Mat.Planks]} gravel={sim.MatCount[Mat.Gravel]} benchCrafted={(testBench != null ? testBench.crafted : -1)} coins={machines.Market.Coins} cargo={machines.Market.Demands[0].loaded} sites={sites.List.Count} [{econNote}]\n";
            File.AppendAllText(Path.Combine(shotDir, "log.txt"), line);
        }
        if (heatShot == 1) heatView = true;   // rendered next frame, then captured
        else if (heatShot == 2) ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"heat_{Mathf.RoundToInt(nextShot - shotEvery):000}.png"));
        else if (heatShot == 3) { heatView = false; heatShot = -1; }
        if (heatShot > 0) heatShot++;
        if (heatShot < 0) heatShot = 0;
        if (t >= nextShot && heatShot == 0)
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"shot_{Mathf.RoundToInt(nextShot):000}.png"));
            nextShot += shotEvery;
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-heatshots") >= 0) heatShot = 1;
        }
        if (t >= autotestSeconds) quitFrames = 3;
    }
}
