using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// Large worlds for tests, saved as files a player could load (-makesaves <folder>, Tools/make_saves.ps1), and the cost of
/// saving one (-savebench with -load). New stages of the game add worlds of their own here.
public partial class SandboxApp
{
    string makeSaves, loadAtStart, onlyWorld;
    bool saveBench;

    /// Flat ground w cubes wide with free air above it; y: the first free row.
    void Terrace(int x, int y, int w, int air = 70)
    {
        sim.FillRect(new RectInt(x * 2, y * 2, w * 2, air * 2), 0);
        sim.FillRect(new RectInt(x * 2, (y - 8) * 2, w * 2, 16), Mat.Dirt, true);     // natural: it is drilled and planted on
    }

    static int GroundY => ScenePresets.BaseSurface / FluidSim.Cube;
    static int EngineX(int cubes) => ScenePresets.Origin.x / FluidSim.Cube + cubes;

    void LayBelt(int x, int y, int len, int dir = 1, int mat = Mat.Stone) =>
        build.PlaceRun(new Run { a = new Vector2Int(x, y), dx = 1, slope = 0, len = len, flow = dir }, BuildCatalog.Categories[6].items[0], mat);

    /// Logs out of a storage through a sawmill into another storage: 3 machines, 82 cubes wide, `belts` more cubes of belt.
    void WoodWorks(int x, int y, int logs)
    {
        var from = machines.Add(MachineKind.Storage, new Vector2Int(x, y), 0, Mat.Wood);
        from.stock[Mat.Logs] = logs; from.stock[Mat.Gravel] = 50;
        var port = from.ports.Find(p => p.output && p.dir == 3);
        port.mask = 1ul << Mat.Logs;
        int py = port.cube.y;                                   // the upper outlet: the sawmill stands on a floor of its own
        sim.FillRect(new RectInt((x + 24) * 2, (py - 3) * 2, 58 * 2, 2), Mat.Stone);
        LayBelt(x + 24, py - 1, 14);
        machines.Add(MachineKind.Sawmill, new Vector2Int(x + 38, py - 1), 0, Mat.Wood);
        LayBelt(x + 54, py - 1, 4);
        var to = machines.Add(MachineKind.Storage, new Vector2Int(x + 58, y), 0, Mat.Stone);
        foreach (var p in to.ports) if (!p.output) p.mask = MachineSystem.ItemsMask;
        to.stock[Mat.Planks] = 30;
    }

    IEnumerator WorldStart()        // ten minutes of play
    {
        int x = EngineX(290), y = GroundY;
        Terrace(x, y, 260);
        yield return Ticks(0.3f);
        WoodWorks(x + 10, y, 120);
        var gun = machines.Add(MachineKind.Launcher, new Vector2Int(x + 110, y), 0, Mat.Stone);
        gun.stock[Mat.Planks] = 40;
        machines.Market.Demands[0].loaded = 40;
        machines.Market.Coins = 86;
        machines.Market.Left = 25f;
        ups.Find("mine").level = 1;
        drills.Add(new Vector2Int(x + 160, y), Mat.Wood, _ => { });
        lamps.Add(new Vector2Int(x + 180, y + 4), Mat.Wood);
        GameClock.Set(600);
        LookAt(new Vector2(x + 110, y + 20) * 2f, 4f);
        yield return Ticks(12f);
    }

    IEnumerator WorldBase()         // a factory: 40 machines, 1500 cubes of belts, melt, two foresters, four drills, rain
    {
        int x = EngineX(290), y = GroundY;
        Terrace(x, y, 640, 130);
        yield return Ticks(0.3f);
        for (int floor = 0; floor < 3; floor++)
        {
            if (floor > 0) sim.FillRect(new RectInt(x * 2, (y + floor * 34 - 2) * 2, 380 * 2, 4), Mat.Stone);
            for (int k = 0; k < 4; k++) WoodWorks(x + 6 + k * 92, y + floor * 34, 400);
            yield return Ticks(0.2f);
        }
        for (int k = 0; k < 2; k++)
        {
            var p = machines.Add(MachineKind.Forester, new Vector2Int(x + 400 + k * MachineSystem.ForesterW, y), 0, Mat.Wood);
            p.stock[Mat.Sapling] = MachineSystem.ForesterRoom;
            for (int i = 0; i < 6; i++) LayBelt(x + 392, y + 60 + i * 5, 120, i % 2 == 0 ? 1 : -1, i % 3 == 0 ? Mat.Wood : Mat.Copper);
        }
        for (int k = 0; k < 4; k++) drills.Add(new Vector2Int(x + 470 + k * 14, y), Mat.Metal, _ => { });
        // a crucible of bronze over lava and two casting machines beside it
        Vector2Int c = new Vector2Int(x + 540, y);
        void Box(int bx, int by, int w, int h, int mat) => sim.FillRect(new RectInt((c.x + bx) * 2, (c.y + by) * 2, w * 2, h * 2), mat);
        Box(0, 0, 40, 3, Mat.Stone); Box(0, 3, 3, 22, Mat.Stone); Box(37, 3, 3, 22, Mat.Stone); Box(3, 11, 34, 2, Mat.Stone);
        Box(3, 3, 34, 7, Mat.Lava); Box(3, 13, 34, 8, Mat.MoltenCopper);
        var cast = machines.Add(MachineKind.Caster, new Vector2Int(x + 600, y), 0, Mat.Stone);
        cast.recipe = Recipes.CastOf(Mat.MoltenCopper); cast.stock[Mat.MoltenCopper] = 10;
        machines.Add(MachineKind.Nursery, new Vector2Int(x + 600, y + 14), 0, Mat.Wood).stock[Mat.Litter] = 80;
        ups.Find("mine").level = 3; ups.Find("grab").level = 2; ups.Find("drill").level = 1; ups.Find("caster").level = 1;
        machines.Market.Coins = 740; machines.Market.Spent = 320;
        GameClock.Set(5400);
        weather.Begin((x + 100) * 2f, 1);
        LookAt(new Vector2(x + 300, y + 45) * 2f, 2.4f);
        yield return Ticks(15f);
    }

    IEnumerator WorldCaves()        // a deep shaft with galleries and 60 lamps: burning, burning low, out
    {
        int x = EngineX(320), y = GroundY;
        Terrace(x, y, 120);
        yield return Ticks(0.3f);
        void Box(int bx, int by, int w, int h, int mat) => sim.FillRect(new RectInt((x + bx) * 2, (y + by) * 2, w * 2, h * 2), mat);
        Box(40, -260, 12, 252, 0);
        for (int k = 0; k < 10; k++)
        {
            int gy = -30 - k * 25;
            Box(k % 2 == 0 ? -60 : 52, gy, 100, 10, 0);
            for (int i = 0; i < 6; i++)
            {
                int lx = (k % 2 == 0 ? -54 : 56) + i * 16;
                int kind = (k + i) % 3;
                lamps.Add(new Vector2Int(x + lx, y + gy + 5), kind == 0 ? Mat.Coal : Mat.Wood, kind == 0 ? 9000f : kind == 1 ? 200f + 40f * i : 3f);
            }
        }
        Box(-20, -258, 60, 26, 0); Box(-20, -258, 60, 8, Mat.Water);
        var s = machines.Add(MachineKind.Storage, new Vector2Int(x + 80, y), 0, Mat.Wood);
        s.stock[Mat.Gravel] = 300; s.stock[Mat.CopperOre] = 60;
        drills.Add(new Vector2Int(x + 70, y), Mat.Metal, _ => { });
        GameClock.Set(3600);
        LookAt(new Vector2(x + 40, y - 130) * 2f, 2f);
        yield return Ticks(8f);
    }

    IEnumerator WorldBig()          // as much as a world is meant to hold
    {
        int x = 700, y = 860;
        for (int floor = 0; floor < 5; floor++)
        {
            sim.FillRect(new RectInt(x * 2, (y + floor * 34 - 2) * 2, 930 * 2, 4), Mat.Stone);
            for (int k = 0; k < 10; k++) WoodWorks(x + 4 + k * 92, y + floor * 34, 900);
            yield return Ticks(0.1f);
        }
        // pools beside them
        for (int k = 0; k < 4; k++)
        {
            int px = 1800 + k * 130;
            sim.FillRect(new RectInt(px * 2, 858 * 2, 124 * 2, 6), Mat.Stone);
            sim.FillRect(new RectInt(px * 2, 858 * 2, 4, 170 * 2), Mat.Stone);
            sim.FillRect(new RectInt((px + 122) * 2, 858 * 2, 4, 170 * 2), Mat.Stone);
            int want = 36000, w = 120, h = Mathf.RoundToInt(want / FluidSim.PartPerCube / w);
            sim.FillRect(new RectInt((px + 2) * 2, 861 * 2, w * 2, h * 2), k == 3 ? Mat.Oil : Mat.Water);
            for (int i = 0; i < 2; i++) sim.Wheels.Add(new Vector2(px + 34 + i * 56, 861 + h) * 2f, 36f, 6, Mat.Metal);
            yield return Ticks(0.1f);
        }
        sim.FillRect(new RectInt(2340 * 2, 858 * 2, 80 * 2, 6), Mat.Stone);
        sim.FillRect(new RectInt(2340 * 2, 861 * 2, 2 * 2, 20), Mat.Stone); sim.FillRect(new RectInt(2418 * 2, 861 * 2, 2 * 2, 20), Mat.Stone);
        sim.FillRect(new RectInt(2342 * 2, 861 * 2, 76 * 2, 8), Mat.MoltenCopper);
        sim.FillRect(new RectInt(2440 * 2, 861 * 2, 60 * 2, 40 * 2), Mat.Wood);
        sim.Heat(new Vector2(2470, 862) * 2f, 30f, 2000f);
        for (int i = 0; i < 100; i++) lamps.Add(new Vector2Int(x + 10 + i % 50 * 18, y + 26 + i / 50 * 34), i % 2 == 0 ? Mat.Coal : Mat.Wood, 1000f + i);
        build.Free = false;
        for (int i = 0; i < 30; i++) build.PlaceMachine(new Vector2Int(x + 10 + i * 30, y + 180), MachineKind.Storage, 0, Mat.Metal);
        build.Free = true;
        machines.Market.Coins = 4000; machines.Market.Spent = 900;
        GameClock.Set(20000);
        LookAt(new Vector2(1800, y + 60) * 2f, 1.3f);
        yield return Ticks(6f);
    }

    IEnumerator MakeSaves()
    {
        foreach (var (name, make) in new (string, Func<IEnumerator>)[] { ("start", WorldStart), ("base", WorldBase), ("caves", WorldCaves), ("big", WorldBig) })
        {
            if (onlyWorld != null && onlyWorld != name) continue;
            engine = name != "start";
            NewWorld();
            build.Free = true;
            yield return Ticks(1f);
            yield return make();
            land.Everywhere = false; land.Adopt(BuiltAreas()); land.Everywhere = true;
            yield return SaveAs(Path.Combine(makeSaves, name + SaveFile.Extension), "Проверка: " + name);
            saveLog += $" {name}: {saves.Took:0.00}s {saves.Size / 1024}K machines={machines.List.Count} particles={sim.AliveParticles} lamps={lamps.List.Count} sites={sites.List.Count}";
        }
        saveLog += " done";
        yield return new WaitForSecondsRealtime(1.2f);
        quitFrames = 3;
    }

    /// Loads a world and saves it a few times; `usual`, `saving`: the median, 99th percentile and longest frame, ms.
    IEnumerator SaveBench()
    {
        while (saves.Loading) yield return null;
        saveLog += $" load={saves.Took:0.00}s";
        SaveSystem.Folder = Path.Combine(Path.GetFullPath(shotDir ?? "shots"), "saves");
        yield return new WaitForSecondsRealtime(3f);
        var plain = new List<float>();
        var during = new List<float>();
        string slow = "";
        float last = Time.realtimeSinceStartup;
        for (int round = 0; round < 8; round++)
        {
            bool saving = round % 2 == 1, over = false;
            float until = last + 1.5f, began = last;
            if (saving) StartCoroutine(Then(SaveAs(Path.Combine(SaveSystem.Folder, "bench.fgs")), () => over = true));
            var to = saving ? during : plain;
            int frames = 0;
            while (saving ? !over : last < until)
            {
                yield return null;
                float now = Time.realtimeSinceStartup, ms = (now - last) * 1000f;
                to.Add(ms);
                if (saving && ms > 20f) slow += $" {frames}:{ms:0}";
                frames++;
                last = now;
            }
            if (saving) saveLog += $" took={saves.Took:0.00}s/{frames}f";
        }
        string Line(List<float> l) { l.Sort(); return $"{l[l.Count / 2]:0.0}/{l[l.Count * 99 / 100]:0.0}/{l[l.Count - 1]:0.0}"; }
        saveLog += $" usual={Line(plain)} saving={Line(during)} size={saves.Size / 1024}K{slow} done";
        yield return new WaitForSecondsRealtime(1.2f);
        quitFrames = 3;
    }

    static IEnumerator Then(IEnumerator first, Action then) { yield return first; then(); }
}
