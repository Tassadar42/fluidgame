using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest -mixtest [leak|mix|site|dry|fire|concrete|walls|cast]: the mixer and everything that comes out of it, every part a run
/// of its own. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    string mixTest = "", mixLog = "";

    IEnumerator MixRun()
    {
        const int C = FluidSim.Cube, X0 = 400, Y0 = 700;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        void Say(string s) { mixLog += (mixLog == "" ? "" : " ") + s; Debug.Log("mix " + s); }
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((X0 + x) * C, (Y0 + y) * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        Vector2 At(float x, float y) => new Vector2(X0 + x, Y0 + y) * C;
        Vector2Int Q(int x, int y) => new Vector2Int(X0 + x, Y0 + y);
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"mix_{name}.png"));
        // a block of one material inside of a steel shell is held at a temperature
        void Hold(int x, int y, int w, int h, float t) { for (int k = 0; k < w; k += 2) sim.Ignite(At(x + k + 1, y + h * 0.5f), Mathf.Max(1.5f, h * 0.5f + 0.3f) * C, t, 6000f); }
        IEnumerator Look(int x, int y, int w, int h, Action<uint[], uint[]> done)
        {
            bool wait = true;
            sim.ReadBlock(X0 + x, Y0 + y, w, h, (m, f) => { if (m != null) done(m, f); wait = false; }, () => wait = false);
            while (wait) yield return null;
        }
        IEnumerator Temps((float x, float y)[] at, float[] into)
        {
            int left = at.Length;
            for (int i = 0; i < at.Length; i++) { int k = i; sim.ReadCellTemp(Mathf.FloorToInt((X0 + at[i].x) * C), Mathf.FloorToInt((Y0 + at[i].y) * C), v => { into[k] = v; left--; }); }
            while (left > 0) yield return null;
        }
        string Cubes(int mat) => (sim.MatCount[mat] / FluidSim.PartPerCube).ToString("0.0", CultureInfo.InvariantCulture);

        if (mixTest == "leak")
        {
            // cold gravel falls through a valve into a closed chamber full of hot air: how hot it gets over the valve
            // (the second one is the same, but nothing falls into it: what gets through the walls alone)
            Fill(-10, -4, 100, 4, Mat.Stone);
            foreach (int x in new[] { 0, 40 })
            {
                Fill(x, 0, 2, 22, Mat.BrickWall); Fill(x + 18, 0, 2, 22, Mat.BrickWall); Fill(x, 18, 8, 4, Mat.BrickWall); Fill(x + 12, 18, 8, 4, Mat.BrickWall);
                yield return null;
                build.PlaceValve(Q(x + 8, 18), BuildCatalog.Categories[6].items.First(i => i.kind == BuildCatalog.Kind.Valve && !i.filter), 0, Mat.BrickWall);
                Fill(x + 2, 0, 16, 11, Mat.Steel);
                Fill(x + 7, 22, 1, 6, Mat.BrickWall); Fill(x + 12, 22, 1, 6, Mat.BrickWall);
            }
            LookAt(At(30, 14), 7f);
            yield return Ticks(1f);
            float hottest = 0f, inside = 0f, still = 0f;
            int through = 0;
            for (int k = 0; k < 60; k++)
            {
                for (float end = GameClock.Now + 0.4f; GameClock.Now < end;) { foreach (int x in new[] { 4, 8, 12, 16, 44, 48, 52, 56 }) sim.Ignite(At(x, 9), 2.4f * C, 1200f, 20000f);
                    // the cube right over the valve, every frame: what comes up through it is gone in a moment
                    float over = 21.5f; int col = Time.frameCount % 4;
                    void Peak(float x, Action<float> got) => sim.ReadCellTemp(Mathf.FloorToInt((X0 + x) * C), Mathf.FloorToInt((Y0 + over) * C), got);
                    Peak(8.5f + col, v => hottest = Mathf.Max(hottest, v)); Peak(48.5f + col, v => still = Mathf.Max(still, v));
                    yield return null;
                }
                Fill(8 + k % 4, 26, 1, 1, Mat.Gravel);
                var t = new float[1];
                yield return Temps(new[] { (10.5f, 16.5f) }, t);
                inside = Mathf.Max(inside, t[0]);
            }
            Shot("leak");
            yield return Look(2, 0, 16, 18, (m, _) => through = m.Count(v => v == Mat.Gravel || v == Mat.Slag));
            Say($"leak: inside={inside:0} over={hottest:0} still={still:0} through={through}/60");
        }
        else if (mixTest == "mix")
        {
            // one mixer for every recipe, both products on belts of their own into bins, the liquid stays in
            build.Free = true;
            Fill(-20, -4, 420, 4, Mat.Stone);
            var all = new List<Machine>();
            int n = Recipes.Mixer.Length;
            for (int i = 0; i < n; i++)
            {
                int x = i * 60;
                var m = machines.Add(MachineKind.Mixer, Q(x, 12), i == 1 ? 1 : 0, Mat.Metal);
                all.Add(m);
                machines.SetRecipe(m, Recipes.Mixer[i]);
                int dir = i == 1 ? -1 : 1, from = i == 1 ? X0 + x - 8 : X0 + x + MachineSystem.MixerW;
                LayBelt(from, Y0 + 12, 8, dir, Mat.Copper);
                LayBelt(i == 1 ? from - 8 : from, Y0 + 16, 16, dir, Mat.Copper);
                foreach (int wall in new[] { 6, 14, 22 }) Fill(i == 1 ? x - 1 - wall : x + MachineSystem.MixerW + wall, 0, 1, 11, Mat.Stone);
            }
            yield return Ticks(0.5f);
            for (int i = 0; i < n; i++)
            {
                var (m, r) = (all[i], Recipes.Mixer[i]);
                for (int k = 0; k < r.inMat.Length; k++) machines.Insert(m, r.inMat[k], 5 * r.inCount[k], out _);
                if (r.wetIn != 0 && machines.PourIn(m, Mat.Water, Mathf.RoundToInt(5 * r.wetInCubes * FluidSim.PartPerCube), out _) == 0) Say($"noWater{i}");
            }
            int refused = machines.PourIn(all[0], Mat.Oil, 10, out string why);
            LookAt(At(150, 14), 3.2f);
            yield return Ticks(3f);
            Shot("run");
            yield return null;
            LookAt(At(8, 16), 16f);
            yield return Ticks(0.5f);
            Shot("near");
            yield return null;
            machines.Selected = all[2];
            LookAt(At(128, 16), 14f);
            yield return Ticks(0.5f);
            Shot("panel");
            yield return Ticks(45f);
            machines.Selected = null;
            for (int i = 0; i < n; i++)
            {
                var (m, r) = (all[i], Recipes.Mixer[i]);
                var low = new int[2]; var high = new int[2];
                int x = i * 60, side = MachineSystem.MixerW;
                yield return Look(i == 1 ? x - 14 : x + side + 7, 0, 7, 12, (c, _) => { low[0] = r.outMat.Length > 0 ? c.Count(v => v == r.outMat[0]) : 0; low[1] = c.Count(v => v != 0 && MaterialDB.IsPowder((int)v)) - low[0]; });
                yield return Look(i == 1 ? x - 22 : x + side + 15, 0, 7, 12, (c, _) => { high[0] = r.outMat.Length > 1 ? c.Count(v => v == r.outMat[1]) : 0; high[1] = c.Count(v => v != 0 && MaterialDB.IsPowder((int)v)) - high[0]; });
                Say($"{i}:made={m.crafted} low={low[0]}+{low[1]} high={high[0]}+{high[1]} liquid={Fluid.Cubes(m.fluids[1].tank.Total)} water={m.fluids[0].tank.Total}");
            }
            // the hook takes the clay out; concrete is not stirred into what is left of it
            var clay = all[2];
            int took = machines.GoodsAt(clay, clay.Center) == Mat.Clay ? machines.TakeOut(clay, Mat.Clay, 40) : -1;
            machines.SetRecipe(clay, Recipes.Mixer[4]);
            machines.Insert(clay, Mat.LimestoneRubble, 4, out _); machines.Insert(clay, Mat.Gravel, 4, out _); machines.Insert(clay, Mat.Sand, 4, out _);
            machines.PourIn(clay, Mat.Water, 40, out _);
            yield return Ticks(1f);
            string says = MachineSystem.BenchStatus(clay);
            // a storage right against the inlets gives the three parts of concrete by itself; no belts
            var store = machines.Add(MachineKind.Storage, Q(400, 0), 0, Mat.Stone);
            foreach (int mat in Recipes.Mixer[4].inMat) store.stock[mat] = 60;
            var outlet = store.ports.Find(p => p.output && p.dir == 3).cube;
            var next = machines.Add(MachineKind.Mixer, new Vector2Int(outlet.x + 1, outlet.y - 1), 0, Mat.Metal);
            machines.SetRecipe(next, Recipes.Mixer[4]);
            next.fluids[0].tank.Put(Mat.Water, 150, 20f);
            // raw ore and washed into one enricher
            var spin = machines.Add(MachineKind.Enricher, Q(470, 0), 0, Mat.Steel);
            spin.stock[Mat.UraniumOre] = 4; spin.stock[Mat.CleanOre] = 4;
            for (float end = GameClock.Now + 50f; GameClock.Now < end;) { spin.Power = 1f; yield return null; }
            Say($"took={took} oil={refused}{(why != null ? "" : "?")} says=[{says}] docked={next.crafted} concrete={Fluid.Cubes(next.fluids[1].tank.Total)} fuel={spin.output[Mat.Uranium]} waste={spin.output[Mat.Gravel]}");
        }
        else if (mixTest == "site")
        {
            // enrichers paid with liquid concrete: through a pipe out of a mixer, by the hook; one given up, one taken down
            build.Free = false;
            Fill(-40, -4, 330, 4, Mat.Stone);
            Fill(-41, -4, 1, 30, Mat.Stone); Fill(290, -4, 1, 30, Mat.Stone);
            var store = machines.Add(MachineKind.Storage, Q(-36, 0), 0, Mat.Stone);
            store.stock[Mat.SteelIngot] = 160; store.stock[Mat.GlassIngot] = 40; store.stock[Mat.LooseDirt] = 40;
            int full = Mathf.CeilToInt(40 * FluidSim.PartPerCube);
            Site Of(int x) => sites.List.Find(s => s.cubes.x == X0 + x && !s.behind);
            Machine Built(int x) => machines.List.Find(m => m.kind == MachineKind.Enricher && m.origin == Q(x, 0));

            var mixer = machines.Add(MachineKind.Mixer, Q(0, 0), 0, Mat.Metal);
            var tank = mixer.fluids[1];
            build.PlaceMachine(Q(50, 0), MachineKind.Enricher, 0, Mat.Steel);
            var end = Q(50, 2);
            bool joins = Of(50) != null && Of(50).Drinks(end);
            pipes.Add(tank.at, new Vector2Int(tank.at.x + (tank.at.y - end.y), end.y), Mat.Copper);
            pipes.Add(new Vector2Int(tank.at.x + (tank.at.y - end.y), end.y), end, Mat.Copper);
            LookAt(At(40, 8), 8f);
            float from = GameClock.Now, took = -1f;
            bool shot = false;
            while (GameClock.Now - from < 60f && took < 0f)
            {
                if (tank.tank.Total < 60) tank.tank.Put(Mat.WetConcrete, 60, 20f);
                yield return null;
                if (!shot && Of(50) != null && Of(50).alsoHave >= 15) { shot = true; Shot("site"); }
                if (Built(50) != null) took = GameClock.Now - from;
            }
            for (float till = GameClock.Now + 8f; GameClock.Now < till;) { if (tank.tank.Total < 60) tank.tank.Put(Mat.WetConcrete, 60, 20f); yield return null; }
            Say($"site: joins={(joins ? 1 : 0)} pipe={(took > 0f ? $"built@{took:0}" : "waits")} spilt={sim.MatCount[Mat.WetConcrete]} why=[{pipes.Why(pipes.Pipes[pipes.Pipes.Count - 1])}]");
            Shot("fed");
            yield return null;

            // the hook: too little, then too much
            IEnumerator Carry(int x, int parts)
            {
                tools.Current = PlayerTools.Tool.Grab;
                tools.HeldMat = Mat.WetConcrete; tools.Held = parts;
                for (float till = Time.time + 1.5f; Time.time < till;) { tools.TestPress(At(x + 8, 4), false, false, false); yield return null; }
            }
            build.PlaceMachine(Q(90, 0), MachineKind.Enricher, 0, Mat.Steel);
            yield return Carry(90, full - 30);
            string some = Of(90) != null ? $"{Of(90).alsoHave}/{Of(90).alsoNeed}" : "none";
            yield return Carry(90, 50);
            Say($"hook={(Built(90) != null ? "built" : "waits")} some={some} left={tools.Held}/20");
            tools.Held = tools.HeldMat = 0;

            // given up: what has been poured in runs out again
            build.PlaceMachine(Q(130, 0), MachineKind.Enricher, 0, Mat.Steel);
            yield return Carry(130, Mathf.CeilToInt(20 * FluidSim.PartPerCube));
            int steel = store.stock[Mat.SteelIngot];
            tools.Held = tools.HeldMat = 0;
            sites.Cancel(Of(130));
            yield return Ticks(2f);
            Say($"back={Cubes(Mat.WetConcrete)}/20 steel={store.stock[Mat.SteelIngot] - steel}");
            // taken down: it has set
            int had = store.stock[Mat.SteelIngot], stones = store.stock[Mat.Gravel];
            machines.Remove(Built(90));
            yield return Ticks(1f);
            Say($"refund={store.stock[Mat.SteelIngot] - had}+{store.stock[Mat.Gravel] - stones}");

            // a forester of glass
            TreeGrowth.StageSeconds = 4f;
            build.PlaceMachine(Q(180, 0), MachineKind.Forester, 0, Mat.Glass);
            yield return Ticks(1f);
            var tree = machines.List.Find(m => m.forester != null);
            if (tree != null) machines.Insert(tree, Mat.Sapling, 2, out _);
            var wood = machines.Add(MachineKind.Forester, Q(230, 0), 0, Mat.Wood);
            machines.Insert(wood, Mat.Sapling, 2, out _);
            LookAt(At(212, 18), 7f);
            yield return Ticks(20f);
            Shot("glass");
            yield return null;
            Say($"glass={(tree != null ? 1 : 0)}/{tree?.forester.planted ?? 0} paid={40 - store.stock[Mat.GlassIngot]}+{40 - store.stock[Mat.LooseDirt]}");

            // what the menu says about the prices
            build.Ups.OpenAll();
            foreach (var (kind, mat) in new[] { (BuildCatalog.Kind.Enricher, Mat.Steel), (BuildCatalog.Kind.Forester, Mat.Glass) })
            {
                build.Select(BuildCatalog.Find(kind)); build.PickMaterial(mat);
                build.ForceHoverMaterial = mat;
                build.FreezeHover(At(212, 45));
                yield return Ticks(0.5f);
                Shot("price_" + kind);
                yield return null;
            }
            build.ForceHoverMaterial = -1; build.Thaw(); build.Deselect();

            // saved half way
            build.PlaceMachine(Q(130, 12), MachineKind.Enricher, 0, Mat.Steel);
            sites.List[0].Pour(100);
            string was = $"{sites.List[0].have}/{sites.List[0].alsoHave}/{sites.List[0].drops}", path = Path.Combine(shotDir, "site.fgs");
            yield return SaveAs(path);
            yield return LoadFrom(path);
            yield return Ticks(0.5f);
            var again = sites.List.Count > 0 ? sites.List[0] : null;
            Say($"save={was}->{(again != null ? $"{again.have}/{again.alsoHave}/{again.drops}" : loadWhy ?? "none")}");
        }
        else if (mixTest == "dry")
        {
            // pans of clay two deep, their steel floors held at a temperature
            float[] at = { 20f, 70f, 100f, 130f, 170f, 250f, 600f };
            Fill(-10, -20, 40 * at.Length, 4, Mat.Stone);
            for (int i = 0; i < at.Length; i++) { int x = i * 24; Fill(x - 1, 0, 12, 2, Mat.Steel); Fill(x - 1, 2, 1, 5, Mat.BrickWall); Fill(x + 10, 2, 1, 5, Mat.BrickWall); }
            yield return null;
            for (int i = 0; i < at.Length; i++) Fill(i * 24, 2, 10, 2, Mat.Clay);
            LookAt(At(78, 4), 5.2f);
            var raw = new int[at.Length]; var dirt = new int[at.Length]; var done = new int[at.Length];
            float t0 = GameClock.Now;
            int second = 0;
            while (GameClock.Now - t0 < 130f)
            {
                for (int i = 1; i < at.Length; i++) for (int k = 0; k < 5; k++) sim.Ignite(At(i * 24 + 1 + 2 * k, 1), 1.2f * C, at[i], 3000f);
                yield return null;
                if (GameClock.Now - t0 < second) continue;
                second += 5;
                for (int i = 0; i < at.Length; i++)
                {
                    int k = i, s = second - 5;
                    sim.ReadBlock(X0 + i * 24, Y0 + 2, 10, 6, (m, _) =>
                    {
                        if (m == null) return;
                        int b = m.Count(v => v == Mat.RawBrick), d = m.Count(v => v == Mat.LooseDirt);
                        if (b != raw[k] || d != dirt[k]) done[k] = s;
                        raw[k] = b; dirt[k] = d;
                    });
                }
                if (second == 45) Shot("dry");
            }
            Shot("dried");
            Say("dry: " + string.Join(" ", at.Select((t, i) => $"{t:0}={raw[i]}+{dirt[i]}@{done[i]}")) + $" clay={Cubes(Mat.Clay)}");
        }
        else if (mixTest == "fire")
        {
            // raw bricks held at a temperature; and a belt of stone that carries them through a chamber over burning logs
            float[] at = { 550f, 650f, 1200f };
            Fill(-10, -4, 160, 4, Mat.Stone);
            for (int i = 0; i < at.Length; i++) { int x = i * 14; Fill(x - 1, 0, 1, 6, Mat.BrickWall); Fill(x + 4, 0, 1, 6, Mat.BrickWall); Fill(x, 0, 4, 4, Mat.RawBrick); }
            const int K = 56, L = 28;
            Fill(K - 2, 0, 2, 7, Mat.BrickWall); Fill(K + L, 0, 2, 7, Mat.BrickWall);           // the firebox
            Fill(K, 0, L, 5, Mat.Logs);
            LayBelt(X0 + K - 14, Y0 + 8, L + 28, 1, Mat.Stone);
            Fill(K - 2, 12, L + 4, 2, Mat.BrickWall);
            Fill(K - 2, 10, 2, 2, Mat.BrickWall); Fill(K + L, 10, 2, 2, Mat.BrickWall);
            Fill(K + L + 14, 0, 1, 7, Mat.Stone); Fill(K + L + 24, 0, 1, 14, Mat.Stone);
            LookAt(At(56, 8), 6.5f);
            yield return Ticks(0.5f);
            var fired = new int[at.Length]; var when = new float[at.Length];
            int put = 0, got = 0, rawOut = 0;
            string line = "";             // what leaves the chamber, in its order
            uint last = 0;
            float t0 = GameClock.Now, next = 0f, look = 0f;
            var seen = new float[1];
            float hot = 0f;
            while (GameClock.Now - t0 < 210f)
            {
                for (int i = 0; i < at.Length; i++) sim.Ignite(At(i * 14 + 2, 2), 3f * C, at[i], 6000f);
                if (GameClock.Now - t0 < 8f) for (int k = 2; k < L; k += 4) sim.Ignite(At(K + k, 5), PlayerTools.IgniteRadius, 700f, 60f);
                float t = GameClock.Now - t0;
                if (t > 20f && t > next && put < 24) { next = t + 3f; Fill(K - 12, 9, 1, 1, Mat.RawBrick); put++; }
                if (t > look)
                {
                    look = t + 2f;
                    for (int i = 0; i < at.Length; i++) { int k = i; sim.ReadBlock(X0 + i * 14, Y0, 4, 5, (m, _) => { if (m == null) return; int b = m.Count(v => v == Mat.Brick); if (b != fired[k]) when[k] = GameClock.Now - t0; fired[k] = b; }); }
                    yield return Temps(new[] { (K + L * 0.5f, 10.5f) }, seen);
                    hot = Mathf.Max(hot, seen[0]);
                }
                if (put == 12 && next > t + 2.9f) Shot("fire");
                sim.ReadBlock(X0 + K + L + 5, Y0 + 9, 1, 1, (m, _) => { if (m == null) return; if (m[0] != 0 && last == 0) line += m[0] == Mat.Brick ? "B" : "r"; last = m[0]; });
                yield return null;
            }
            yield return Look(K + L + 15, 0, 9, 10, (m, _) => { got = m.Count(v => v == Mat.Brick); rawOut = m.Count(v => v == Mat.RawBrick); });
            Shot("fired");
            Say("fire: " + string.Join(" ", at.Select((t, i) => $"{t:0}={fired[i]}/16@{when[i]:0}")) + $" belt={got}+{rawOut}raw/{put} order={line} chamber={hot:0}");
        }
        else if (mixTest == "concrete")
        {
            // out of a mixer by a pipe into a mould, straight into water, and a pipe full of it that is shut
            build.Free = true;
            Fill(-10, -4, 200, 4, Mat.Stone);
            var m = machines.Add(MachineKind.Mixer, Q(0, 12), 0, Mat.Metal);
            Fill(0, 0, 16, 12, Mat.Stone);
            m.fluids[1].tank.Put(Mat.WetConcrete, 150, 20f);
            build.PlacePipe(Q(16, 12 + MachineSystem.MixerPipe), Q(30, 12 + MachineSystem.MixerPipe), Mat.Copper);
            build.PlacePipe(Q(30, 12 + MachineSystem.MixerPipe), Q(30, 9), Mat.Copper);
            Fill(24, 0, 1, 8, Mat.BrickWall); Fill(36, 0, 1, 8, Mat.BrickWall);
            // a pool with water, a load of concrete let go into it
            Fill(50, 0, 1, 12, Mat.Stone); Fill(63, 0, 1, 12, Mat.Stone); Fill(51, 0, 12, 7, Mat.Water);
            // shut in a pipe from a tank that stands still
            var idle = machines.Add(MachineKind.Mixer, Q(80, 12), 0, Mat.Metal);
            idle.fluids[1].tank.Put(Mat.WetConcrete, 60, 20f);
            Fill(80, 0, 16, 12, Mat.Stone);
            build.PlacePipe(Q(96, 12 + MachineSystem.MixerPipe), Q(110, 12 + MachineSystem.MixerPipe), Mat.Copper);
            build.PlacePipe(Q(110, 12 + MachineSystem.MixerPipe), Q(110, 40), Mat.Copper);
            LookAt(At(54, 12), 6.5f);
            yield return Ticks(1f);
            tools.TestRelease(At(57, 9), Mat.WetConcrete, 150);
            float t0 = GameClock.Now, first = -1f;
            int mould = 0, pool = 0;
            string steps = "";
            for (int s = 0; s < 14; s++)
            {
                yield return Ticks(15f);
                yield return Look(25, 0, 11, 8, (c, _) => mould = c.Count(v => v == Mat.Concrete));
                yield return Look(51, 0, 12, 12, (c, _) => pool = c.Count(v => v == Mat.Concrete));
                if (first < 0f && mould + pool > 0) first = GameClock.Now - t0;
                steps += $"{mould}/{pool} ";
                if (s == 1) Shot("poured");
            }
            Shot("set");
            int InPipes(int from) => pipes.Pipes.Where(p => p.a.x >= X0 + from).Sum(p => p.slugs.Sum(k => k.n));
            Say($"concrete: first={first:0}s mould/pool={steps.Trim()} of24 piped={InPipes(90)}+{idle.fluids[1].tank.Total}/60 left={m.fluids[1].tank.Total}+{InPipes(0) - InPipes(90)} liquid={sim.MatCount[Mat.WetConcrete]}");
        }
        else if (mixTest == "walls")
        {
            // four cubes of wall with 1300 degrees on one side, half a minute as in -rocktest and four minutes
            int[] mats = { Mat.Stone, Mat.Limestone, Mat.Concrete, Mat.Slate, Mat.BrickWall, Mat.Obsidian };
            for (int i = 0; i < mats.Length; i++) { Fill(i * 24, 0, 6, 6, Mat.Steel); Fill(i * 24 + 6, 0, 4, 6, mats[i]); }
            LookAt(At(66, 3), 5f);
            var back = new float[mats.Length];
            float t0 = GameClock.Now;
            foreach (float until in new[] { 30f, 240f })
            {
                while (GameClock.Now - t0 < until) { for (int i = 0; i < mats.Length; i++) sim.Ignite(At(i * 24 + 3, 3), 1.9f * C, 1300f, 20000f); yield return null; }
                yield return Temps(mats.Select((_, i) => (i * 24 + 9.5f, 3.5f)).ToArray(), back);
                Say($"walls{until:0}: " + string.Join(" ", mats.Select((m, i) => $"{MaterialDB.Ids[m]}={back[i]:0}")));
            }
            Shot("walls");
        }
        else if (mixTest == "cast")
        {
            // casting machines of all three makes, each with ten cubes of copper; then the brick one goes over the stone one
            build.Free = true;
            Fill(-10, -4, 160, 4, Mat.Stone);
            int[] makes = { Mat.Stone, Mat.Metal, Mat.BrickWall };
            var set = makes.Select((k, i) => machines.Add(MachineKind.Caster, Q(i * 40, 0), 0, k)).ToArray();
            for (int i = 0; i < 3; i++) LayBelt(X0 + i * 40 + 24, Y0, 10, 1, Mat.Stone);
            yield return Ticks(0.5f);
            foreach (var k in set) machines.PourIn(k, Mat.MoltenCopper, 62, out _);
            LookAt(At(52, 6), 6f);
            yield return Ticks(5f);
            Shot("cast");
            Say("cast: " + string.Join("/", set.Select(k => k.crafted)));
            int holds = set[0].stock[Mat.MoltenCopper], did = set[0].crafted;
            var now = build.PlaceMachine(Q(0, 0), MachineKind.Caster, 0, Mat.BrickWall);
            yield return Ticks(1f);
            var it = machines.List.Find(k => k.origin == Q(0, 0));
            int body = 0;
            yield return Look(0, 0, 24, 8, (c, _) => body = c.Count(v => v == Mat.BrickWall));
            Say($"over={(it == set[0] ? 1 : 0)} make={MaterialDB.Ids[it.mat]} body={body} held={holds}->{it.stock[Mat.MoltenCopper]} crafted={did}->{it.crafted} speed={it.Price.speed.ToString("0.0", CultureInfo.InvariantCulture)}");
            Shot("over");
        }
        else Say("no such part");
        Say($"bad={sim.BadTemp}/{sim.BadAir} done");
        autotestSeconds = Mathf.Min(autotestSeconds, Time.timeSinceLevelLoad + 2f);
    }
}
