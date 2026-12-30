using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotests of what came with aluminium: wind turbines (-windtest), switches, arcs and the bath of bauxite (-arctest), fuel
/// oil gone through the column again and coke turned into graphite (-mazuttest), gas and petrol cracked with steam and what
/// comes of it set into plastic (-plastictest), from bauxite to ingots of aluminium (-alutest).
/// What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool windTest, arcTest, mazutTest, plasticTest, aluTest;
    string windLog = "", arcLog = "", mazutLog = "", plasticLog = "", aluLog = "";

    IEnumerator WindRun()
    {
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        void Say(string s) { windLog += (windLog == "" ? "" : " ") + s; Debug.Log("wind " + s); }
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"wind_{name}.png"));
        // the wind by itself: ten hours of it
        var w = Enumerable.Range(0, 7200).Select(k => machines.WindAt(k * 5f)).ToArray();
        float mean = w.Average();
        Say($"mean={mean * 100f:0} sd={Mathf.Sqrt(w.Average(v => (v - mean) * (v - mean))) * 100f:0} under30={w.Count(v => v < 0.3f) / 72f:0.0}% 50-90={w.Count(v => v > 0.5f && v < 0.9f) / 72f:0}% full={w.Count(v => v > 0.99f) / 72f:0}%");

        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY;
        DevFill(x - 320, y - 6, 700, 6, Mat.Stone);
        yield return null;
        Machine Put(int cx, int cy) => machines.Add(MachineKind.WindTurbine, new Vector2Int(cx, cy), 0, Mat.Aluminium);
        var open = Put(x - 6, y);
        DevFill(x + 100, y, 20, 100, Mat.Stone); var high = Put(x + 104, y + 100);            // on a tower
        var wall = Put(x - 146, y); DevFill(x - 170, y, 3, 110, Mat.Stone);                    // a wall on one side
        var roof = Put(x - 266, y); DevFill(x - 300, y + 100, 80, 3, Mat.Stone); DevFill(x - 300, y, 3, 100, Mat.Stone); DevFill(x - 223, y, 3, 100, Mat.Stone);
        var twin = Put(x + 250, y);
        var cell = machines.Add(MachineKind.Accumulator, new Vector2Int(x + 20, y), 0, Mat.Metal);
        var cooler = machines.Add(MachineKind.Cooler, new Vector2Int(x + 34, y), 0, Mat.Metal);
        foreach (var m in new[] { open, high, wall, roof, twin }) m.wind.nextLook = 0f;
        build.Free = false;
        yield return Ticks(3f);
        Vector2 Clamp(Machine m) => PowerSystem.ClampOf(m).Value;
        power.AddWire(Clamp(open), Clamp(cell)); power.AddWire(Clamp(cell), Clamp(cooler));
        DevSee(x + 10, y + 34, 6f);
        yield return Ticks(20f);
        Say($"open={open.wind.open:0.00} high={high.wind.open:0.00} wall={wall.wind.open:0.00} roof={roof.wind.open:0.00}/{roof.wind.roofed} twin={twin.wind.open:0.00}");
        Say($"could={open.wind.could:0}/{high.wind.could:0}/{wall.wind.could:0}/{roof.wind.could:0} at={machines.WindNow * 100f:0}% watts={open.wind.watts:0}/{high.wind.watts:0} cooler={cooler.Power * 100f:0}% charge={cell.charge:0}");
        machines.Selected = open;
        yield return null; yield return null; Shot("open"); yield return null;
        machines.Selected = null; powerView = true;
        yield return null; yield return null; Shot("nets"); yield return null;
        powerView = false;
        DevSee(x + 30, y + 60, 3f);
        yield return null; yield return null; Shot("far"); yield return null;
        float dry = open.wind.force / machines.WindNow;
        weather.Begin(x);
        yield return Ticks(12f);
        Say($"rain={weather.Raining} x{open.wind.force / machines.WindNow / dry:0.00} could={open.wind.could:0}");
        yield return null; Shot("rain"); yield return null;
        open.Off = true;
        yield return Ticks(1f);
        Say($"off={open.wind.watts:0} net={power.NetOf(open)?.could:0}");
        Say("done");
    }

    IEnumerator AluRun()
    {
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        void Say(string s) { aluLog += (aluLog == "" ? "" : " ") + s; Debug.Log("alu " + s); }
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"alu_{name}.png"));
        const int W = 14;
        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY;
        // "pour", "copper": the same tank full of what is molten already, no current: how fast the valve alone lets it out
        var args = System.Environment.GetCommandLineArgs();
        int arg = System.Array.IndexOf(args, "-alutest") + 1;
        string part = arg < args.Length && !args[arg].StartsWith("-") ? args[arg] : "";
        int melt = part == "copper" ? Mat.MoltenCopper : Mat.MoltenAluminium;
        DevFill(x - 60, y - 6, 140, 6, Mat.Stone);
        yield return null;
        build.Free = true;
        // a tank with a bottom of graphite over burners; a valve that lets only aluminium out, a slope, the casting machine.
        // The slope begins level with the bottom: over a sill of two cubes a bath four deep does not get, melts are thick
        DevFill(x - 2, y, 2, 24, Mat.Stone); DevFill(x + W, y, 4, 8, Mat.Stone); DevFill(x + W, y + 12, 2, 12, Mat.Stone);
        DevFill(x, y + 6, W, 2, Mat.GraphiteRod);
        var fires = new[] { machines.Add(MachineKind.Burner, new Vector2Int(x + 1, y), 0, Mat.Metal), machines.Add(MachineKind.Burner, new Vector2Int(x + 9, y), 0, Mat.Metal) };
        foreach (var b in fires) b.burner.limit = MachineSystem.LimitNone;
        var logi = BuildCatalog.Categories[6].items;
        build.PlaceValve(new Vector2Int(x + W, y + 8), logi.Find(i => i.kind == BuildCatalog.Kind.Valve && i.filter), 3, Mat.Stone, v => valves.SetMask(v, 1ul << melt));
        build.PlaceRun(new Run { a = new Vector2Int(x + W + 4, y + 7), dx = 1, slope = -1, len = 4, flow = 1 }, BuildCatalog.Categories[0].items.Find(i => i.line && i.diagonal), Mat.Stone);
        var cast = machines.Add(MachineKind.Caster, new Vector2Int(x + W + 8, y), 0, Mat.Stone);
        cast.recipe = System.Array.Find(Recipes.Caster, r => r.inMat[0] == melt);
        LayBelt(x + W + 32, y, 40);
        var rods = new[] { machines.Add(MachineKind.Electrode, new Vector2Int(x + 1, y + 12), 0, Mat.CokeRod), machines.Add(MachineKind.Electrode, new Vector2Int(x + 8, y + 12), 0, Mat.GraphiteRod) };
        DevFill(x - 4, y + 28, W + 8, 2, Mat.Copper);
        var knife = machines.Add(MachineKind.Knife, new Vector2Int(x - 20, y), 0, Mat.Copper);
        machines.Attach(knife, 0, new Vector2Int(x - 3, y + 28)); machines.Attach(knife, 1, new Vector2Int(x + 1, y + 6));
        yield return Ticks(0.3f);
        if (part == "") DevFill(x, y + 8, W, 4, Mat.Bauxite);
        else sim.FillRect(new RectInt(x * FluidSim.Cube, (y + 8) * FluidSim.Cube, W * FluidSim.Cube, 4 * FluidSim.Cube), melt, false, 1300f);
        DevSee(x + 14, y + 13, 11f);
        float melted = -1f, first = -1f, start = GameClock.Now;
        bool on = false;
        string way = "";
        for (int k = 0; k < (part == "" ? 400 : 90) && cast.crafted < 25; k++)
        {
            foreach (var b in fires) b.fluids[0].tank.Put(Mat.Diesel, Mathf.Max(0, 30 - b.fluids[0].tank.Total), 20f);
            yield return Ticks(0.5f);
            float t = GameClock.Now - start;
            int raw = sim.MatCount[Mat.Bauxite], unrefined = sim.MatCount[Mat.MoltenBauxite];
            if (melted < 0f && t > 3f && raw < 6) { melted = t; Say($"melted={t:0}s cubes={W * 4}->{unrefined / FluidSim.PartPerCube:0} aluNoArc={sim.MatCount[Mat.MoltenAluminium]} cast={cast.stock.Sum()}"); yield return null; Shot("melt"); yield return null; }
            if (part == "" && melted > 0f && !on && t > melted + 5f) { on = true; machines.Throw(knife); Say($"arcs={knife.knife.arcs.Count}:{knife.knife.fault}"); }
            if (cast.crafted > 0 && first < 0f) { first = t; yield return null; Shot("cast"); yield return null; }
            if (part != "" && k % 10 == 9) way += $"/{sim.MatCount[melt]}>{cast.stock[melt]}+{cast.crafted}";
            if (part == "" && k % 40 == 39) way += $"/{raw}+{unrefined}>{sim.MatCount[Mat.MoltenAluminium]}+{sim.MatCount[Mat.Aluminium]}+{sim.MatCount[Mat.SetBauxite]}>{cast.crafted}@{knife.knife.temp:0}";
        }
        yield return null; Shot("end"); yield return null;
        Say($"way={way} first={first:0}s ingots={cast.crafted} caster={cast.recipe?.outMat[0]}/{Mat.AluminiumIngot} spent={knife.knife.spent:0.0} time={GameClock.Now - start:0}s graphite={sim.MatCount[Mat.GraphiteRod]} bad={sim.BadTemp}/{sim.BadAir} done");
    }

    IEnumerator PlasticRun()
    {
        const int C = FluidSim.Cube, W = 10, H = 8;
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        void Say(string s) { plasticLog += (plasticLog == "" ? "" : " ") + s; Debug.Log("plastic " + s); }
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"plastic_{name}.png"));
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        DevFill(x - 170, y - 6, 340, 6, Mat.Stone);
        yield return null;
        build.Free = true;
        void Put(int cx, int cy, int w, int h, int mat, float t) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, false, t);
        void Box(int cx, int cy, int w, int h, int mat) { DevFill(cx - 1, cy - 1, w + 2, 1, mat); DevFill(cx - 1, cy + h, w + 2, 1, mat); DevFill(cx - 1, cy, 1, h, mat); DevFill(cx + w, cy, 1, h, mat); }
        // small closed boxes; the first four: does it crack, the others: does it set
        string[] names = { "gas", "petrol", "cool", "over", "alone", "cooler", "water", "warm" };
        int[] at = new int[names.Length];
        for (int k = 0; k < names.Length; k++)
        {
            int bx = at[k] = x - 150 + k * 20, by = y + 4;
            if (k == 6) { DevFill(bx - 5, y, 1, 18, Mat.Stone); DevFill(bx + W + 4, y, 1, 18, Mat.Stone); }
            Box(bx, by, W, H, k == 6 ? Mat.Copper : Mat.Stone);
            if (k == 5)
            {
                DevFill(bx + W, by, 1, H, 0);
                var cooler = machines.Add(MachineKind.CoolerSide, new Vector2Int(bx + W, by), 0, Mat.Metal);
                build.Free = true;
            }
        }
        yield return Ticks(0.3f);
        for (int k = 0; k < names.Length; k++)
        {
            int bx = at[k], by = y + 4;
            if (k == 0 || k == 3) { float t = k == 0 ? 160f : 600f; Put(bx, by, W / 2, H, Mat.OilGas, t); Put(bx + W / 2, by, W / 2, H, Mat.Steam, t); }
            else if (k == 1) { Put(bx, by, W, 2, Mat.Petrol, 150f); Put(bx, by + 2, W, H - 2, Mat.Steam, 180f); }
            else if (k == 2) { Put(bx, by, W / 2, H, Mat.OilGas, 40f); Put(bx + W / 2, by, W / 2, H, Mat.Steam, 104f); }
            else Put(bx, by, W, H, Mat.Ethylene, k == 7 ? 220f : 90f);
            if (k == 6) { DevFill(bx - 4, y, 3, 16, Mat.Water); DevFill(bx + W + 1, y, 3, 16, Mat.Water); DevFill(bx - 1, y + 4 + H + 1, W + 2, 3, Mat.Water); DevFill(bx - 1, y, W + 2, 3, Mat.Water); }
        }
        // the whole of it: gas of a column by pipe into a vessel with boiling water, ethylene out of its top by a pump with a
        // filter into a second one that stands in water
        int vx = x + 60, vy = y + 4;
        var tower = machines.Add(MachineKind.Column, new Vector2Int(x + 30, y + 4), 0, Mat.Steel);
        var fire = machines.Add(MachineKind.Burner, new Vector2Int(vx + 4, y), 0, Mat.Metal);
        fire.burner.limit = 200;
        Box(vx, vy, 12, 14, Mat.Stone); DevFill(vx, vy - 1, 12, 1, Mat.Copper); DevFill(vx - 1, y, 1, 3, Mat.Stone); DevFill(vx + 12, y, 1, 3, Mat.Stone);
        int sx = vx + 26;
        Box(sx, vy, 12, 12, Mat.Copper); DevFill(sx - 5, y, 1, 20, Mat.Stone); DevFill(sx + 16, y, 1, 20, Mat.Stone);
        yield return Ticks(0.3f);
        DevFill(vx, vy, 12, 4, Mat.Water);
        DevFill(sx - 4, y, 3, 18, Mat.Water); DevFill(sx + 13, y, 3, 18, Mat.Water); DevFill(sx - 1, vy + 13, 14, 3, Mat.Water); DevFill(sx - 1, y, 14, 3, Mat.Water);
        void Lay(params (int x, int y)[] q) { for (int k = 1; k < q.Length; k++) build.PlacePipe(new Vector2Int(q[k - 1].x, q[k - 1].y), new Vector2Int(q[k].x, q[k].y), Mat.Copper); }
        Lay((x + 38, y + 32), (vx - 6, y + 32), (vx - 6, vy + 7), (vx + 2, vy + 7));
        Lay((vx + 10, vy + 12), (vx + 10, y + 26), (sx + 2, y + 26), (sx + 2, vy + 10));
        pipes.Filters[new Vector2Int(vx + 10, vy + 12)] = 1ul << Mat.Ethylene;
        build.PlacePump(new Vector2Int(vx + 20, y + 26), false);
        FluidSim.ParticleGpu[] now = null;
        int In(int bx, int by, int w, int h, int mat) => now.Count(p => p.mat == mat && p.pos.x >= bx * C && p.pos.x < (bx + w) * C && p.pos.y >= by * C && p.pos.y < (by + h) * C);
        float HotIn(int bx, int by, int w, int h) { var l = now.Where(p => p.mat != 0 && p.pos.x >= bx * C && p.pos.x < (bx + w) * C && p.pos.y >= by * C && p.pos.y < (by + h) * C).ToArray(); return l.Length == 0 ? 0f : l.Average(p => p.temp); }
        DevSee(x - 75, y + 14, 5f);
        var said = new string[names.Length];
        yield return null; yield return null; Shot("start"); yield return null;
        const int Steps = 24;           // of ten seconds: the water of the chain takes a minute and a half to boil well
        string chain = "";
        for (int s = 0; s <= Steps; s++)
        {
            yield return Parts(p => now = p);
            if (s <= 8)
                for (int k = 0; k < names.Length; k++)
                {
                    int bx = at[k], by = y + 4, plastic = 0;
                    yield return CountIn(DevAt(bx, by, W, H), (m, f) => m == Mat.Plastic, n => plastic = n);
                    int feed = In(bx, by, W, H, Mat.OilGas) + In(bx, by, W, H, Mat.Petrol);
                    said[k] += $"/{(k < 4 ? $"{feed}>" : "")}{In(bx, by, W, H, Mat.Ethylene)}>{plastic}@{HotIn(bx, by, W, H):0}";
                }
            int got = 0, stuck = 0;
            yield return CountIn(DevAt(sx, vy, 12, 12), (m, f) => m == Mat.Plastic, n => got = n);
            yield return CountIn(DevAt(vx, vy, 12, 14), (m, f) => m == Mat.Plastic, n => stuck = n);
            chain += $"/{In(vx, vy, 12, 14, Mat.OilGas)}g+{In(vx, vy, 12, 14, Mat.Steam)}s+{In(vx, vy, 12, 14, Mat.Water)}w>{In(vx, vy, 12, 14, Mat.Ethylene)}e+{stuck}p@{HotIn(vx, vy, 12, 14):0} {In(sx, vy, 12, 12, Mat.Ethylene)}e>{got}p@{HotIn(sx, vy, 12, 12):0}";
            if (s == 1) Shot("boxes");
            if (s == 4) { DevSee(vx + 14, y + 16, 9f); yield return null; yield return null; Shot("chain"); yield return null; }
            if (s == Steps) { Shot("end"); yield return null; }
            for (int t = 0; t < 20; t++) { tower.fluids[4].tank.Put(Mat.OilGas, Mathf.Max(0, 30 - tower.fluids[4].tank.Total), 60f); fire.fluids[0].tank.Put(Mat.Diesel, Mathf.Max(0, 30 - fire.fluids[0].tank.Total), 20f); yield return Ticks(0.5f); }
        }
        for (int k = 0; k < names.Length; k++) Say($"{names[k]}={said[k].Substring(1)}");
        Say($"chain={chain.Substring(1)} bad={sim.BadTemp}/{sim.BadAir} done");
    }

    IEnumerator MazutRun()
    {
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        void Say(string s) { mazutLog += (mazutLog == "" ? "" : " ") + s; Debug.Log("mazut " + s); }
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"mazut_{name}.png"));
        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY;
        DevFill(x - 160, y - 6, 320, 6, Mat.Stone);
        yield return null;
        // coke over a burner: shut in stone with a bottom of graphite, and open until it burns; between two blocks of graphite
        // with an arc through it, as graphite is made in life
        var chambers = new Machine[2];
        for (int k = 0; k < 2; k++)
        {
            int cx = x + 60 + k * 26;
            chambers[k] = machines.Add(MachineKind.Burner, new Vector2Int(cx + 2, y), 0, Mat.Metal);
            chambers[k].burner.limit = MachineSystem.LimitNone;
            DevFill(cx - 1, y, 2, 12, Mat.Stone); DevFill(cx + 7, y, 2, 12, Mat.Stone);
            DevFill(cx + 1, y + 3, 6, 1, k == 0 ? Mat.GraphiteRod : Mat.Stone);
            DevFill(cx + 1, y + 4, 6, 5, Mat.Coke);
            if (k == 0) DevFill(cx + 1, y + 9, 6, 3, Mat.Stone);
        }
        int ax = x + 60 + 2 * 26;
        DevFill(ax - 3, y, 14, 4, Mat.Stone); DevFill(ax - 3, y + 4, 2, 8, Mat.Stone); DevFill(ax + 9, y + 4, 2, 8, Mat.Stone);
        DevFill(ax - 1, y + 4, 2, 5, Mat.GraphiteRod); DevFill(ax + 7, y + 4, 2, 5, Mat.GraphiteRod);
        DevFill(ax + 1, y + 4, 6, 5, Mat.Coke); DevFill(ax - 1, y + 9, 10, 3, Mat.Stone);
        var knife = machines.Add(MachineKind.Knife, new Vector2Int(ax + 20, y), 0, Mat.Copper);
        machines.Attach(knife, 0, new Vector2Int(ax, y + 6)); machines.Attach(knife, 1, new Vector2Int(ax + 7, y + 6));
        var tower = machines.Add(MachineKind.Column, new Vector2Int(x, y + 4), 0, Mat.Steel);
        DevFill(x - 1, y, 1, 4, Mat.Stone); DevFill(x + 8, y, 1, 4, Mat.Stone);
        build.Free = true;
        for (int k = 0; k < 12; k++) sim.BuildShape(x + 8 + k, y + 4, 1, 1ul, Mat.Copper, BuildCatalog.FlagBuilt | BuildCatalog.FlagConveyor);
        DevFill(x + 21, y, 1, 4, Mat.Stone);
        var c = tower.column;
        IEnumerator Heat(float t) { while (true) { for (int k = 0; k < 3; k++) c.at[k] = t; foreach (var b in chambers) b.fluids[0].tank.Put(Mat.Diesel, 30 - b.fluids[0].tank.Total, 20f); c.readAt = GameClock.Now + 9f; yield return null; } }
        int petrol = 0, lube = 0, fed = 0, gas = 0;
        IEnumerator Run(int feed, int n, float t)
        {
            var hot = StartCoroutine(Heat(t));
            int start = c.made;
            petrol = lube = gas = fed = 0;
            float until = GameClock.Now + (t < 440f ? 15f : 90f);
            while (c.made - start < n && GameClock.Now < until)
            {
                var tank = tower.fluids[0].tank;
                int put = Mathf.Min(42 - tank.Total, n - fed);
                if (put > 0) { tank.Put(feed, put, 20f); fed += put; }
                for (int k = 1; k <= 4; k++) { var f = tower.fluids[k].tank; petrol += f.Of(Mat.Petrol); lube += f.Of(Mat.LubeOil); gas += f.Of(Mat.OilGas); f.Clear(); }
                yield return Ticks(0.1f);
            }
            for (int k = 1; k <= 4; k++) { var f = tower.fluids[k].tank; petrol += f.Of(Mat.Petrol); lube += f.Of(Mat.LubeOil); f.Clear(); }
            StopCoroutine(hot);
        }
        DevSee(x + 40, y + 20, 5.4f);
        yield return Run(Mat.Mazut, 210, 400f);
        Say($"cold={c.made}");
        tower.fluids[0].tank.Clear();
        yield return Run(Mat.Mazut, 630, 540f);
        yield return Ticks(3f);
        int coke = tower.output[Mat.Coke];
        yield return CountIn(DevAt(x + 8, y, 40, 12), (m, f) => m == Mat.Coke, n => coke += n);
        Say($"made={c.made} petrol={petrol} lube={lube} gas={gas} coke={coke}({coke * FluidSim.PartPerCube:0})+{c.coke:0.0}");
        machines.Selected = tower;
        yield return null; yield return null; Shot("column"); yield return null;
        machines.Selected = null;
        yield return Run(Mat.Mazut, 210, 620f);
        Say($"over petrol={petrol} lube={lube}");
        var last = StartCoroutine(Heat(430f));
        var left = new string[3];
        machines.Throw(knife);
        DevFill(x + 60 + 26 + 1, y + 9, 6, 3, Mat.Stone);        // the burning one is shut
        for (int k = 1; k <= 6; k++)
        {
            yield return Ticks(20f);
            for (int i = 0; i < 3; i++)
            {
                int j = i, cx = x + 60 + i * 26;
                float t = 0f;
                yield return MeanT(cx + 1, y + 4, 6, 5, v => t = v);
                int a = 0, b = 0;
                yield return CountIn(DevAt(cx + 1, y + 4, 6, 8), (m, f) => m == Mat.Coke, n => a = n);
                yield return CountIn(DevAt(cx + 1, y + 4, 6, 8), (m, f) => m == Mat.Graphite, n => b = n);
                left[j] += $"/{a}:{b}@{t:0}";
            }
            if (k == 2) { DevSee(x + 90, y + 6, 9f); yield return null; Shot("coke"); yield return null; }
        }
        Say($"shut={left[0]} lit={left[1]} arc={left[2]} done");
    }

    IEnumerator ArcRun()
    {
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        void Say(string s) { arcLog += (arcLog == "" ? "" : " ") + s; Debug.Log("arc " + s); }
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"arc_{name}.png"));
        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY;
        DevFill(x - 260, y - 6, 520, 6, Mat.Stone);
        yield return null;
        Machine Switch(int cx, int cy, Vector2Int plus, Vector2Int minus) { var m = machines.Add(MachineKind.Knife, new Vector2Int(cx, cy), 0, Mat.Copper); machines.Attach(m, 0, plus); machines.Attach(m, 1, minus); return m; }

        // two steel beams end to end: 6 cubes between them, 7, none
        Machine Beams(int cx, int gap)
        {
            DevFill(cx - 12, y + 10, 12, 2, Mat.Steel); DevFill(cx + gap, y + 10, 12, 2, Mat.Steel);
            return Switch(cx - 2, y, new Vector2Int(cx - 10, y + 10), new Vector2Int(cx + gap + 8, y + 10));
        }
        var near = Beams(x - 200, 6); var far = Beams(x - 150, 7); var shut = Beams(x - 100, 0);
        yield return Ticks(4f);
        Say($"near={near.knife.fault}:{near.knife.arcs.Count} far={far.knife.fault} short={shut.knife.fault} wants={near.Wants:0}");
        machines.Throw(near);
        DevSee(x - 197, y + 10, 10f);
        yield return Ticks(1.2f);
        Say($"wants={near.Wants:0} hot={near.knife.temp:0}");
        yield return null; Shot("beams"); yield return null;
        yield return Ticks(12f);
        Say($"then={near.knife.fault} hot={near.knife.temp:0} steel={sim.MatMaxT[Mat.Steel]:0} melt={sim.MatCount[Mat.MoltenSteel]}");
        machines.Throw(near);

        // a bath: stone walls, a bottom of graphite, three rods of coke that hang over it, a bar of steel joins their holders
        const int W = 22, Deep = 5;
        DevFill(x - 1, y, W + 2, 2, Mat.GraphiteRod);
        DevFill(x - 1, y + 2, 1, 9, Mat.Stone); DevFill(x + W, y + 2, 1, 9, Mat.Stone);
        DevFill(x, y + 2, W, Deep, Mat.MoltenBauxite);
        var rods = new Machine[3];
        for (int k = 0; k < 3; k++) rods[k] = machines.Add(MachineKind.Electrode, new Vector2Int(x + 3 + k * 6, y + 6), 0, Mat.CokeRod);
        DevFill(x - 4, y + 22, W + 8, 2, Mat.Steel);
        var bath = Switch(x - 20, y, new Vector2Int(x - 2, y + 22), new Vector2Int(x + 2, y));
        yield return Ticks(4f);
        Say($"bath={bath.knife.fault}:{bath.knife.arcs.Count} rods={string.Join(",", bath.knife.arcs.Select(a => a.a.y - a.b.y - 1))}");
        int before = sim.MatCount[Mat.MoltenBauxite];
        DevSee(x + 6, y + 12, 9f);
        machines.Selected = bath;
        yield return Ticks(1f);
        yield return null; Shot("cold"); yield return null;
        machines.Throw(bath);
        yield return Ticks(3f);
        yield return null; Shot("bath"); yield return null;
        machines.Selected = null;
        for (int k = 1; k <= 8; k++)
        {
            yield return Ticks(15f);
            float t = 0f;
            yield return MeanT(x, y + 2, W, Deep, v => t = v);
            Say($"{k * 15}s={sim.MatCount[Mat.MoltenBauxite]}+{sim.MatCount[Mat.SetBauxite]}->{sim.MatCount[Mat.MoltenAluminium]}+{sim.MatCount[Mat.Aluminium]}@{t:0}<{bath.knife.temp:0}");
            if (k == 2) { yield return null; Shot("half"); yield return null; }
        }
        yield return null; Shot("end"); yield return null;
        Say($"of={before} spent={bath.knife.spent:0.0}");
        // current from accumulators, two pieces of coke for three rods: one goes out and the log says so
        var shed = machines.Add(MachineKind.Storage, new Vector2Int(x - 60, y), 0, Mat.Stone);
        shed.stock[Mat.Coke] = 2;
        var cells = new Machine[2];
        for (int k = 0; k < 2; k++) { cells[k] = machines.Add(MachineKind.Accumulator, new Vector2Int(x - 44 + k * 5, y), 0, Mat.Gold); cells[k].charge = PowerSystem.RoomOf(Mat.Gold); }
        var step = machines.Add(MachineKind.Transformer, new Vector2Int(x - 34, y), 0, Mat.Steel);
        power.AddWire(PowerSystem.ClampOf(cells[0]).Value, PowerSystem.ClampOf(cells[1]).Value);
        power.AddWire(PowerSystem.ClampOf(cells[1]).Value, PowerSystem.ClampOf(step.trafo.low).Value);
        power.AddWire(PowerSystem.ClampOf(step.trafo.high).Value, PowerSystem.ClampOf(bath).Value);
        yield return Ticks(1f);
        foreach (var m in rods) m.electrode.worn = 0.97f;
        float full = cells[0].charge;
        build.Free = false;
        yield return Ticks(5f);
        Say($"net={bath.Power * 100f:0}% through={step.trafo.watts:0}W took={full - cells[0].charge:0}J coke={shed.stock[Mat.Coke]} out={rods.Count(m => m.electrode.empty)}");
        yield return null; Shot("out"); yield return null;
        yield return Ticks(32f);
        Say($"log={Alerts.History.Count(e => e.Text.StartsWith("Электрод"))} bad={sim.BadTemp}/{sim.BadAir}");
        // more coke comes in
        shed.stock[Mat.Coke] = 5;
        yield return Ticks(3f);
        Say($"back={rods.Count(m => m.electrode.empty)} done");
    }
}
