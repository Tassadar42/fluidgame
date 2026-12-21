using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// Sandbox editor: camera, brush tools, UI panel and an optional automated test mode.
/// Created automatically on scene load, so the scene itself can stay empty.
public class SandboxApp : MonoBehaviour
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
        Mat.LooseDirt, Mat.Gravel, Mat.BasaltGravel, Mat.Logs, Mat.Litter, Mat.CopperOre, Mat.TinOre,
        Mat.Coal, Mat.CoalLump,
    };

    /// What the collect tool has picked up, in inventory units: a natural cube gives its material's yield
    /// (a tree cube = 10 logs, an ore cube = several ingots), a cube the player built gives 1 back, liquids
    /// count in cube volumes. Painting does not spend it yet: materials are infinite for now.
    public static readonly bool InfiniteMaterials = true;
    readonly float[] inventory = new float[Mat.Count];

    FluidSim sim;
    FluidRenderer render;
    BuildUI build;
    PlayerTools tools;
    DrillSystem drills;
    ValveSystem valves;
    GameAudio sfx;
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
    /// materials; two overlap pairs from stone with inventory spending on (expect 16 + 7 = 23 stone cubes and
    /// 100 - 23 = 77 left); a bronze turbine. Add -showui to see the menu, the palette and a material popup.
    void BuildTest(float t)
    {
        const int x0 = 1200, y0 = 1400;
        var shapes = BuildCatalog.Categories[0].items;
        int tile = BuildCatalog.N * FluidSim.Cube;
        if (buildStage == 3) build.RefreshHover();
        if (buildStage == 0 && t > 1f)
        {
            sim.Clear();
            build.Infinite = false;
            foreach (int m in BuildCatalog.Materials) inventory[m] = 400f;
            inventory[Mat.Stone] = 100f;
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
                var tc = BuildUI.TileAt(new Vector2(x0 + i * tile * 2, y0 + (3 - r) * tile * 2));
                build.PlaceShape(tc, shapes[i], r, mat);
            }
            var a = BuildUI.TileAt(new Vector2(x0 + 176, y0));
            build.PlaceShape(a, shapes[6], 0, Mat.Stone);                    // triangle
            var b = BuildUI.TileAt(new Vector2(x0 + 176 + 3 * tile, y0));
            build.PlaceShape(b, shapes[2], 0, Mat.Stone);                    // plate along the bottom
            build.PlaceTurbine(new Vector2(x0 + 60, y0 + 90), 30f, Mat.Bronze);
            buildStage = 2;
        }
        else if (buildStage == 2 && t > 2.5f)
        {
            build.PlaceShape(BuildUI.TileAt(new Vector2(x0 + 176, y0)), shapes[6], 2, Mat.Stone);            // opposite triangle: +6
            build.PlaceShape(BuildUI.TileAt(new Vector2(x0 + 176 + 3 * tile, y0)), shapes[2], 1, Mat.Stone); // plate on the left: +3
            build.FreezeHover(new Vector2(x0 + 176 + 3 * tile + 1, y0 + 1));   // ghost over the plate pair: taken cubes in red
            buildStage = 3;
        }
    }

    int mineStage;
    DrillSystem.Drill testDrill;
    /// Player tools check (-minetest): natural ground (dirt over stone with a copper pocket) and a tree; the tree
    /// is chopped (5 hits) and falls as logs and leaves, dirt / stone / ore tiles are mined, a burst of clicks
    /// checks the cooldown buffer, the grab hook moves loose dirt, a drill throws its spoil onto a conveyor
    /// that carries it up an inclined belt, a built block is deconstructed back into the inventory.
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
            build.Infinite = false;
            foreach (int m in BuildCatalog.Materials) inventory[m] = 200f;
            inventory[Mat.Stone] = 50f;
            camPos = new Vector2(x0 - 30, y0 + 10) - new Vector2(Screen.width, Screen.height) * 0.5f / 3.2f;
            ppc = 3.2f;
            mineStage = 1;
        }
        else if (mineStage == 1 && t > 1.5f)
        {
            var shaft = BuildUI.TileAt(new Vector2(x0 + 84, y0 + 20));                       // rig row just above the ground
            build.PlaceDrill(shaft, Mat.Metal);
            testDrill = drills.List.Count > 0 ? drills.List[0] : null;
            if (testDrill != null) testDrill.mode = DrillSystem.Throw.Right;
            var logi = BuildCatalog.Categories[6].items;
            for (int k = 2; k <= 5; k++) build.PlaceShape(new Vector2Int(shaft.x + k, shaft.y), logi[0], 0, Mat.Metal);   // belt to the right
            build.PlaceShape(new Vector2Int(shaft.x + 6, shaft.y), logi[1], 0, Mat.Metal);                               // up the slope
            for (int k = 7; k <= 9; k++) build.PlaceShape(new Vector2Int(shaft.x + k, shaft.y + 1), logi[0], 0, Mat.Metal);
            build.PlaceShape(BuildUI.TileAt(new Vector2(x0 - 140, y0 + 20)), BuildCatalog.Categories[0].items[0], 0, Mat.Stone);   // to deconstruct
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

    bool fireTest;
    int fireStage;
    ValveSystem.Valve testValve, testFilter;
    /// Fire and valves check (-firetest): empty world.
    /// - logs and coal lumps dropped on a lava pool float, catch fire and burn away, leaving some slag (ash);
    /// - the heat tool clicked on a log pile lights it, clicked on a coal pile only warms it (max 350 C);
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
            var block = BuildCatalog.Categories[0].items[0];
            var logi = BuildCatalog.Categories[6].items;
            foreach (int tx in new[] { tx1, tx2 })
            {
                for (int k = 0; k < 5; k++)
                    if (k != 2) build.PlaceShape(new Vector2Int(tx + k, ty), block, 0, Mat.Stone);   // tank floor
                for (int r = 0; r < 4; r++)
                {
                    build.PlaceShape(new Vector2Int(tx - 1, ty + r), block, 0, Mat.Stone);         // walls
                    build.PlaceShape(new Vector2Int(tx + 5, ty + r), block, 0, Mat.Stone);
                }
                // the valve tile's empty corners (above and below its body) are closed off at the sides by the
                // neighbouring floor blocks; the upper row is part of the tank
            }
            testValve = build.PlaceValve(new Vector2Int(tx1 + 2, ty), logi[2], 0, Mat.Metal);
            testFilter = build.PlaceValve(new Vector2Int(tx2 + 2, ty), logi[3], 0, Mat.Bronze);
            if (testFilter != null) valves.SetMask(testFilter, 1u << Mat.Sand);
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
            tools.Select(PlayerTools.Tool.Ignite);
            if (showUiInTest) { build.OpenCategory = 6; valves.Selected = testFilter; }   // menu and filter settings on screen
            fireStage = 2;
        }
        else if (fireStage >= 2 && fireStage < 6 && t > 3f + (fireStage - 2) * 0.25f) { tools.TestClick(logPile); fireStage++; }
        else if (fireStage >= 6 && fireStage < 18 && t > 4.5f + (fireStage - 6) * 0.25f) { tools.TestClick(coalPile); fireStage++; }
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
        Application.targetFrameRate = 60;
        QualitySettings.vSyncCount = 1;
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
        matColors = Array.ConvertAll(sim.MatTable, m => (Color)m.color);
        build = new BuildUI(sim, inventory) { Drills = drills, Valves = valves };
        tools = new PlayerTools(sim, sfx, drills, inventory) { Flash = build.Flash, Valves = valves };
        build.Picked = () => { tools.Select(PlayerTools.Tool.None); tool = Tool.None; drills.Selected = null; valves.Selected = null; };
        paletteNames = Array.ConvertAll(Palette, m => MaterialDB.Names[m]);
        paletteLabels = (string[])paletteNames.Clone();
        ScenePresets.SteamEngine(sim);
        FitCamera();
        ParseArgs();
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
            if (args[i] == "-shotdir") shotDir = args[i + 1];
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
            if (args[i] == "-cam" && i + 3 < args.Length)   // -cam <worldX> <worldY> <pixelsPerCell>
            {
                ppc = float.Parse(args[i + 3], CultureInfo.InvariantCulture);
                var c = new Vector2(float.Parse(args[i + 1], CultureInfo.InvariantCulture), float.Parse(args[i + 2], CultureInfo.InvariantCulture));
                camPos = c - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
            }
        }
        toolsTest = Array.IndexOf(args, "-toolstest") >= 0;
        radTest = Array.IndexOf(args, "-radtest") >= 0;
        objTest = Array.IndexOf(args, "-objtest") >= 0;
        buildTest = Array.IndexOf(args, "-buildtest") >= 0;
        mineTest = Array.IndexOf(args, "-minetest") >= 0;
        fireTest = Array.IndexOf(args, "-firetest") >= 0;
        if (Array.IndexOf(args, "-hidedebug") >= 0) showDebug = false;
        showIcons = Array.IndexOf(args, "-showicons") >= 0;
        showUiInTest = Array.IndexOf(args, "-showui") >= 0;
        if (Array.IndexOf(args, "-novsync") >= 0)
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
            showHelp = false;
            if (string.IsNullOrEmpty(shotDir)) shotDir = Application.dataPath + "/../shots";
            Directory.CreateDirectory(shotDir);
            File.WriteAllText(Path.Combine(shotDir, "log.txt"), "");
            nextShot = shotEvery;
            nextLog = 1f;
        }
    }

    void Update()
    {
        fps = Mathf.Lerp(fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-4f), 0.05f);
        if (Recording) VideoDirector(); else HandleInput();
        GpuTimer.BeginFrame();
        sim.Step(paused);
        sim.TakeCollected(inventory);
        tools.Update(Time.deltaTime);
        valves.Update();
        AudioListener.volume = soundOn ? 1f : 0f;
        if (!paused) drills.Update(Time.deltaTime, new Rect(camPos, new Vector2(Screen.width, Screen.height) / ppc));
        if (Time.frameCount % 15 == 0) sim.RequestStats();
        GpuTimer.Mark("Misc");
        render.Render(camPos, ppc, heatView ? 1 : airView ? 2 : 0, ViewW, ViewH, ScenePresets.BaseSurface);
        if (Recording) { CaptureVideoFrame(); return; }
        Autotest();
        Bench();
    }

    // ------------------------------------------------------------ input
    Vector2 MouseWorld(Vector3 m) => camPos + new Vector2(m.x, m.y) / ppc;

    void HandleInput()
    {
        panelRect = showDebug ? new Rect(8, 8, 236, Screen.height - 16) : Rect.zero;
        Vector3 mouse = Input.mousePosition;
        var gui = new Vector2(mouse.x, Screen.height - mouse.y);
        bool overUI = panelRect.Contains(gui) || build.IsOverUI(gui) || (drills.Selected != null && drillPanel.Contains(gui))
            || (valves.Selected != null && valves.Panel.Contains(gui));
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
        if (Input.GetKeyDown(KeyCode.F5)) { drills.Clear(); valves.Clear(); ScenePresets.SteamEngine(sim); FitCamera(); }
        if (Input.GetKeyDown(KeyCode.F)) FitCamera();
        if (Input.GetKeyDown(KeyCode.H)) showHelp = !showHelp;
        if (Input.GetKeyDown(KeyCode.Z)) showDebug = !showDebug;
        if (Input.GetKeyDown(KeyCode.G)) PickTool(PlayerTools.Tool.Grab);
        if (Input.GetKeyDown(KeyCode.Q)) PickTool(PlayerTools.Tool.Mine);
        if (Input.GetKeyDown(KeyCode.X)) PickTool(PlayerTools.Tool.Deconstruct);
        if (Input.GetKeyDown(KeyCode.E)) PickTool(PlayerTools.Tool.Ignite);
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (tools.Current != PlayerTools.Tool.None) tools.Select(PlayerTools.Tool.None);
            drills.Selected = null;
            valves.Selected = null;
            if (tool != Tool.None) tool = Tool.None;
        }
        if (tool != Tool.None && !build.TurbineSelected)
        {
            if (Input.GetKeyDown(KeyCode.LeftBracket)) brushRadius = Mathf.Max(1f, brushRadius - 1f);
            if (Input.GetKeyDown(KeyCode.RightBracket)) brushRadius = Mathf.Min(60f, brushRadius + 1f);
        }
        build.HandleKeys();   // R rotate, Esc, 1-0 building materials, [ ] turbine size

        bool down = Input.GetMouseButtonDown(0);
        if (down)
        {
            strokeOnUI = overUI;
            lastBrushWorld = world;
        }
        if (build.Active)
        {
            if (!overUI || Input.GetMouseButton(0)) build.HandleWorld(world, down && !overUI, Input.GetMouseButton(0) && !strokeOnUI);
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
            valves.Selected = drills.Selected == null ? valves.At(world) : null;
        }
        hoverDrill = !overUI ? drills.At(world) : null;
        hoverValve = !overUI && hoverDrill == null && !build.Active && tools.Current == PlayerTools.Tool.None && tool == Tool.None ? valves.At(world) : null;

        lastMouse = mouse;
        sim.RequestProbe(world);
    }

    DrillSystem.Drill hoverDrill;
    ValveSystem.Valve hoverValve;

    void PickTool(PlayerTools.Tool t)
    {
        tools.Select(t);
        if (tools.Current != PlayerTools.Tool.None) { build.Deselect(); tool = Tool.None; drills.Selected = null; valves.Selected = null; }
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
        Gfx.SetView(camPos, ppc);
        drills.Draw(sim, hoverDrill);
        valves.Draw(hoverValve);
        tools.DrawWorld();
        build.DrawPreview(camPos, ppc, panelRect.Contains(mgui) || build.IsOverUI(mgui));

        if (showDebug) DrawDebugPanel();
        else GUI.Label(new Rect(10, 6, 300, 20), "<color=#bbb>Z — отладочная панель</color>", small);

        build.Draw(showDebug ? panelRect.xMax + 8 : 8f);
        DrawToolButtons();
        DrawDrillPanel();
        valves.DrawPanel(title, small, matColors);
        if (showIcons)   // -showicons: every procedural icon and crack stage, large (art check)
        {
            var all = new[] { ToolIcons.Pickaxe, ToolIcons.Axe, ToolIcons.Shovel, ToolIcons.Hook, ToolIcons.Wrench, ToolIcons.Drill, ToolIcons.Conveyor, ToolIcons.ConveyorDiag, ToolIcons.Torch, ToolIcons.Valve, ToolIcons.ValveFilter };
            for (int i = 0; i < all.Length; i++) { Gfx.Fill(new Rect(20 + i * 110, 20, 100, 100), new Color(0.3f, 0.32f, 0.36f)); GUI.DrawTexture(new Rect(22 + i * 110, 22, 96, 96), all[i]); }
            for (int i = 0; i < ToolIcons.Cracks.Length; i++) { Gfx.Fill(new Rect(20 + i * 110, 130, 96, 96), new Color(0.45f, 0.43f, 0.4f)); GUI.DrawTexture(new Rect(20 + i * 110, 130, 96, 96), ToolIcons.Cracks[i]); }
        }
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
        void Btn(Rect rect, PlayerTools.Tool t, Texture2D icon, string name, string key, string hint)
        {
            var h = tools.DrawButton(rect, t, icon, name, key, hint, caption);
            if (h != null) { tip = h; tipAnchor = rect; }
            if (tools.Current == t && t != PlayerTools.Tool.None) { build.Deselect(); }
        }
        var prevTool = tools.Current;
        Btn(new Rect(l.x, l.y, w, l.height), PlayerTools.Tool.Ignite, ToolIcons.Torch, "Нагрев", "E",
            $"Каждый клик немного греет пятно под курсором, но не выше {FluidSim.IgniteCap:0}°C: хватит, чтобы разжечь дерево, брёвна и листву (огонь дальше пойдёт сам), но не уголь — его поджигают горящим деревом.");
        Btn(new Rect(l.x + w + 4, l.y, w, l.height), PlayerTools.Tool.Grab, ToolIcons.Hook, "Захват", "G",
            $"Зажмите ЛКМ над сыпучим — крюк соберёт до {PlayerTools.HandCapacity} кубов одного материала. Отпустите — высыплет.");
        Btn(new Rect(l.x + 2 * (w + 4), l.y, w, l.height), PlayerTools.Tool.Mine, ToolIcons.Pickaxe, "Сбор", "Q",
            "Кликайте по блоку 4×4: дерево — 5 ударов, земля — 3, камень — 6, уголь — 8, руда — 10. Блок рассыпается и падает. Не чаще 5 ударов в секунду, повреждение заживает за минуту.");
        Btn(new Rect(r.x, r.y, w, r.height), PlayerTools.Tool.Deconstruct, ToolIcons.Wrench, "Разбор", "X",
            "Убирает построенное и возвращает материалы: механизм под курсором целиком, иначе постройки в блоке 4×4 (можно вести).");
        if (tools.Current != prevTool && tools.Current != PlayerTools.Tool.None) { tool = Tool.None; drills.Selected = null; valves.Selected = null; }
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

    static readonly string[] ThrowNames = { "◀ Влево", "Разброс", "Вправо ▶" };

    void DrawDrillPanel()
    {
        var d = drills.Selected;
        if (d == null) { drillPanel = Rect.zero; return; }
        var apex = Gfx.ToGui(d.Apex);
        var r = new Rect(apex.x - 140, apex.y - 168, 280, 158);
        r.x = Mathf.Clamp(r.x, 4, Screen.width - r.width - 4);
        r.y = Mathf.Clamp(r.y, 4, Screen.height - r.height - 4);
        drillPanel = r;
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.92f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.7f));
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Бур</b> · {MaterialDB.Names[d.mat]}", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 36),
            $"{d.status}\nГлубина: {d.Depth} бл.   Груз: {d.LoadTotal}", small);
        GUI.Label(new Rect(r.x + 10, r.y + 66, r.width - 20, 18), "Куда выбрасывать породу:", small);
        int cur = (int)d.mode + 1;
        int sel = GUI.SelectionGrid(new Rect(r.x + 10, r.y + 86, r.width - 20, 26), cur, ThrowNames, 3);
        if (sel != cur) d.mode = (DrillSystem.Throw)(sel - 1);
        if (GUI.Button(new Rect(r.x + 10, r.y + 120, 128, 28), d.running ? "Остановить" : "Запустить")) d.running = !d.running;
        if (GUI.Button(new Rect(r.xMax - 138, r.y + 120, 128, 28), "Закрыть")) drills.Selected = null;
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
        if (GUILayout.Button("Сброс (F5)")) { drills.Clear(); valves.Clear(); ScenePresets.SteamEngine(sim); FitCamera(); }
        if (GUILayout.Button("Очистить")) { drills.Clear(); valves.Clear(); sim.Clear(); }
        GUILayout.EndHorizontal();

        GUILayout.Space(6);
        GUILayout.Label(StatsText(), small);
        GUILayout.Label(ProbeText(), small);
        if (showHelp)
            GUILayout.Label("<color=#aaa>Внизу: нагрев (E), захват (G), сбор (Q), стройка, разбор (X). Материал стройки — справа (1–7), R — поворот, Esc — отмена. Клик по буру или клапану без инструмента — его настройки. ПКМ/СКМ или WASD — двигать (Shift — быстрее), колесо — зум, F — к движку, F5 — сброс, Z — скрыть панель, H — справка</color>", small);
        GUILayout.EndArea();
    }

    string StatsText()
    {
        var sb = new StringBuilder();
        sb.Append($"FPS {fps:0}   частиц {sim.AliveParticles}   активных тайлов {sim.ActiveTileCount}\n");
        sb.Append($"Вода {sim.MatCount[Mat.Water]}  Пар {sim.MatCount[Mat.Steam]}\n");
        sb.Append($"Лава {sim.MatCount[Mat.Lava]}  Шлак {sim.MatCount[Mat.Slag]}  Базальт {sim.MatCount[Mat.Basalt]}\n");
        sb.Append($"Металл макс. {sim.MatMaxT[Mat.Metal]}°C");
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
        if (toolsTest) ToolsTest(t);
        if (radTest) RadTest(t);
        if (objTest) ObjTest(t);
        if (buildTest) BuildTest(t);
        if (mineTest) MineTest(t);
        if (fireTest) FireTest(t);
        if (t >= nextLog)
        {
            nextLog += 1f;
            var w = sim.Wheels.Count > 0 ? sim.Wheels.List[0] : null;
            string line = string.Format(CultureInfo.InvariantCulture,
                "t={0:0} sim={1:0.0} fps={2:0} alive={3} water={4} steam={5} lava={6} slag={7} tiles={8} metalMax={9} waterMax={10} lavaMax={11} wheelRpm={12:0.00} angle={13:0.00} oil={14} mCu={15} mSn={16} mBr={17} br={18} inv={19} cuMax={20:0} radT={21:0}/{22:0}/{23:0}/{24:0} wheelT={25:0} sand={26} bad={27}/{28} wheels={29} mSnAll={30} stone={31} invStone={32:0.#} invBronze={33:0.#} wood={34} metal={35} mFe={36}\n",
                t, sim.SimTime, fps, sim.AliveParticles, sim.MatCount[Mat.Water], sim.MatCount[Mat.Steam], sim.MatCount[Mat.Lava],
                sim.MatCount[Mat.Slag], sim.ActiveTileCount, sim.MatMaxT[Mat.Metal], sim.MatMaxT[Mat.Water], sim.MatMaxT[Mat.Lava],
                w != null ? w.Rpm : 0f, w != null ? w.angle : 0f, sim.MatCount[Mat.Oil], sim.MatCount[Mat.MoltenCopper],
                sim.MatCount[Mat.MoltenTin], sim.MatCount[Mat.MoltenBronze], sim.MatCount[Mat.Bronze], InventoryText(), sim.MatMaxT[Mat.Copper], radT[0], radT[1], radT[2], radT[3], w != null ? w.MaxTemp : 0f, sim.MatCount[Mat.Sand], sim.BadTemp, sim.BadAir, sim.Wheels.Count, sim.MatCount[Mat.MoltenTin] + sim.MatCount[Mat.Tin],
                sim.MatCount[Mat.Stone], inventory[Mat.Stone], inventory[Mat.Bronze], sim.MatCount[Mat.Wood], sim.MatCount[Mat.Metal], sim.MatCount[Mat.MoltenMetal]);
            if (mineTest)
                line = line.TrimEnd('\n') + string.Format(CultureInfo.InvariantCulture,
                    " | leaves={0} logs={1} litter={2} looseDirt={3} gravel={4} cuOre={5} dirt={6} copper={7} felled={8} burstHits={9} grabbed={10} held={11} drill=[{12} d{13} load{14}] belt={15}\n",
                    sim.MatCount[Mat.Leaves], sim.MatCount[Mat.Logs], sim.MatCount[Mat.Litter], sim.MatCount[Mat.LooseDirt], sim.MatCount[Mat.Gravel],
                    sim.MatCount[Mat.CopperOre], sim.MatCount[Mat.Dirt], sim.MatCount[Mat.Copper], tools.LastFelled, mineHitsAfterBurst, grabbedInTest, tools.Held,
                    testDrill != null ? testDrill.status : "-", testDrill != null ? testDrill.Depth : 0, testDrill != null ? testDrill.LoadTotal : 0, sim.MatCount[Mat.Sand]);
            if (fireTest)
                line = line.TrimEnd('\n') + string.Format(CultureInfo.InvariantCulture,
                    " | logs={0} logsMax={1} coalLump={2} coalMax={3} slag={4} lava={5} water={6} sand={7} clicks={8} valves={9}\n",
                    sim.MatCount[Mat.Logs], sim.MatMaxT[Mat.Logs], sim.MatCount[Mat.CoalLump], sim.MatMaxT[Mat.CoalLump], sim.MatCount[Mat.Slag],
                    sim.MatCount[Mat.Lava], sim.MatCount[Mat.Water], sim.MatCount[Mat.Sand], tools.IgniteClicks, valves.List.Count);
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
