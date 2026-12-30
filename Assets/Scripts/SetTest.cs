using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest of melts that cool and set (-settest): what a handful of melt does to a pool of water, sand that melts in a
/// furnace, what a casting machine makes of several melts and where its spill goes, where the ghosts of machines are.
/// `-settest quench|sand|cast|spill|ghost` runs one part. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool setTest;
    string setLog = "";

    IEnumerator SetRun()
    {
        const int C = FluidSim.Cube, X = 600, Y = 700;
        Vector2 At(float x, float y) => new Vector2(X + x, Y + y) * C;
        void Fill(int x, int y, int w, int h, int mat, bool natural = false, float? temp = null) => sim.FillRect(new RectInt((X + x) * C, (Y + y) * C, w * C, h * C), mat, natural, temp);
        void Floor() { ClearMachines(); sim.Clear(); weather.Reset(); Fill(-20, -10, 420, 10, Mat.Stone); }
        void Note(string s) => setLog += (setLog == "" ? "" : " ") + s;
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"set_{name}.png"));
        string F(float v, string f = "0.0") => v.ToString(f, CultureInfo.InvariantCulture);
        var args = Environment.GetCommandLineArgs();
        int arg = Array.IndexOf(args, "-settest") + 1;
        string part = arg < args.Length && !args[arg].StartsWith("-") ? args[arg] : "";
        bool Part(string name) => part == "" || part == name;
        FluidSim.ParticleGpu[] now = null;
        IEnumerable<FluidSim.ParticleGpu> In(float x, float w) => now.Where(q => q.pos.x >= (X + x) * C && q.pos.x < (X + x + w) * C);
        uint[] mats = null, flags = null;
        IEnumerator Block(int x, int y, int w, int h) { mats = null; sim.ReadBlock(X + x, Y + y, w, h, (m, f) => { mats = m; flags = f; }); while (mats == null) yield return null; }
        yield return new WaitForSeconds(1f);

        // ---- 10 cubes of melt poured into a pool of 60 x 14 cubes. `lost`: cubes of water gone for good after so many seconds
        // (what boils there and comes down again does not count), `left`: cubes of it still liquid, `set`: cubes that have set
        if (Part("quench"))
        {
            const int W = 60, Deep = 14, Step = 70;
            var melts = new[] { (Mat.MoltenGlass, "glass"), (Mat.MoltenCopper, "Cu"), (Mat.MoltenSteel, "steel"), (0, "none") };       // none: what dries up by itself
            Floor();
            for (int i = 0; i < melts.Length; i++)
            {
                Fill(i * Step - 2, 0, 2, 24, Mat.Stone); Fill(i * Step + W, 0, 2, 24, Mat.Stone);
                Fill(i * Step, 0, W, Deep, Mat.Water);
            }
            LookAt(At(2f * Step - 5, 16), 2.8f);
            yield return Ticks(4f);
            yield return Parts(p => now = p);
            float Water(int i) => In(i * Step, W).Where(q => q.mat == Mat.Water).Count() / FluidSim.PartPerCube;
            var before = melts.Select((_, i) => Water(i)).ToArray();
            for (int i = 0; i < melts.Length; i++) if (melts[i].Item1 != 0) Fill(i * Step + 27, 17, 5, 2, melts[i].Item1);
            var gone = new float[melts.Length];
            float t = 0f;
            foreach (float wait in new[] { 2f, 8f, 20f, 30f, 60f })
            {
                yield return Ticks(wait);
                t += wait;
                Shot($"quench{t:0}");
                yield return Parts(p => now = p);
                for (int i = 0; i < melts.Length; i++)
                {
                    var melt = In(i * Step, W).Where(q => q.mat == melts[i].Item1).ToArray();
                    gone[i] = before[i] - Water(i);
                    Note($"{melts[i].Item2}@{t:0}=lost{F(gone[i])}/left{F(melt.Length / FluidSim.PartPerCube)}/{(melt.Length > 0 ? melt.Average(q => q.temp) : 0f):0}C");
                }
            }
            for (int i = 0; i < 3; i++) Note($"{melts[i].Item2}.set={sim.MatCount[sim.MatTable[melts[i].Item1].coldTo]}");
        }

        // ---- sand in a stone crucible, heated from below, then on top as with the heat tool. `glass`: cubes that have set while
        // it is still being heated, `hang`: those with nothing but air or melt under them, at the worst; `sand`, `melt`: what is left
        if (Part("sand"))
        {
            foreach (var (name, heatY) in new[] { ("below", -1f), ("tool", 7f) })
            {
                Floor();
                Fill(-2, 0, 2, 16, Mat.Stone); Fill(16, 0, 2, 16, Mat.Stone);
                Fill(0, 0, 16, 8, Mat.GlassMix, true);
                LookAt(At(8, 6), 11f);
                yield return Ticks(1f);
                int glassMost = 0, hangMost = 0, shots = 0;
                string line = "";
                double from = GameClock.Exact, next = from + 1.0;
                while (GameClock.Exact < from + 60.0)
                {
                    for (int x = 0; x < 16; x += 4) sim.Ignite(At(x + 2, heatY), 3f * C, 1500f, 1500f * GameClock.Dt);
                    if (GameClock.Exact > next)
                    {
                        next += 1.0;
                        yield return Block(0, 0, 16, 16);
                        int glass = 0, hang = 0;
                        for (int i = 0; i < mats.Length; i++)
                            if (mats[i] == Mat.Glass) { glass++; if (i >= 16 && mats[i - 16] == 0) hang++; }
                        glassMost = Mathf.Max(glassMost, glass); hangMost = Mathf.Max(hangMost, hang);
                        int s = (int)(GameClock.Exact - from);
                        if (s % 10 == 0) line += $" {s}s:{mats.Count(m => m == Mat.GlassMix)}/{F(sim.MatCount[Mat.MoltenGlass] / FluidSim.PartPerCube, "0")}/{glass}/{hang}";
                        if (s >= 10 * (shots + 1) && shots < 5) { shots++; Shot($"sand_{name}{shots}"); }
                    }
                    yield return null;
                }
                Note($"sand.{name}=glass{glassMost}/hang{hangMost} [{line.Trim()}]");
                yield return Ticks(25f);
                yield return Block(0, 0, 16, 16);
                Shot($"sand_{name}_cold");
                Note($"cold=glass{mats.Count(m => m == Mat.Glass)}/melt{F(sim.MatCount[Mat.MoltenGlass] / FluidSim.PartPerCube, "0")}");
            }
        }

        // ---- a casting machine with nobody to tell it what to cast: copper, then glass, then copper, a rest of less than a cube
        // each time. `cast`: ingots of copper and glass, `rest`: what is in the cup in the end
        if (Part("cast"))
        {
            Floor();
            var m = machines.Add(MachineKind.Caster, new Vector2Int(X, Y), 0, Mat.Metal);
            Fill(24, 0, 1, 1, Mat.Stone);
            LookAt(At(12, 6), 11f);
            yield return Ticks(1f);
            int[] got = new int[3];
            string log = "";
            int k = 0;
            foreach (var (mat, cubes) in new[] { (Mat.MoltenCopper, 3.5f), (Mat.MoltenGlass, 3.4f), (Mat.MoltenCopper, 2.6f), (Mat.MoltenGold, 0.5f) })
            {
                machines.PourIn(m, mat, Mathf.RoundToInt(cubes * FluidSim.PartPerCube), out _);
                yield return Ticks(1.5f);
                Shot($"cast{++k}");
                machines.Selected = m;
                yield return Ticks(0.5f);
                Shot($"castpanel{k}");
                yield return Ticks(8f);
                machines.Selected = null;
                log += $"{m.output[Mat.CopperIngot]}+{sim.MatCount[Mat.CopperIngot]}/{m.output[Mat.GlassIngot]}+{sim.MatCount[Mat.GlassIngot]}@{F(MachineSystem.InCup(m, Mat.MoltenCopper))}/{F(MachineSystem.InCup(m, Mat.MoltenGlass))}/{F(MachineSystem.InCup(m, Mat.MoltenGold))} ";
            }
            Note($"cast=[{log.Trim()}] crafted={m.crafted}");
        }

        // ---- two casting machines whose way out is shut: more copper and glass than fits is poured from above. `inside`: cubes of anything
        // else within the machine but outside its cup
        if (Part("spill"))
        {
            Floor();
            var two = new[] { machines.Add(MachineKind.Caster, new Vector2Int(X + 20, Y), 0, Mat.Stone), machines.Add(MachineKind.Caster, new Vector2Int(X + 90, Y), 1, Mat.Metal) };
            LookAt(At(65, 12), 5f);
            yield return Ticks(1f);
            foreach (var m in two)
            {
                int cup = MachineSystem.Cup(m.origin, m.mirrored).x - X;
                Fill(cup, 16, 4, 10, Mat.MoltenCopper);
                Fill(cup, 28, 4, 6, Mat.MoltenGlass);
            }
            yield return Ticks(1.5f); Shot("spill1");
            yield return Ticks(60f); Shot("spill2");
            foreach (var m in two)
            {
                var cup = MachineSystem.Cup(m.origin, m.mirrored);
                yield return Block(m.origin.x - X, 0, 24, 8);
                int inside = 0, inCup = 0;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == 0 || (flags[i] & (uint)BuildCatalog.FlagHousing) != 0u) continue;
                    if (cup.Contains(m.origin + new Vector2Int(i % 24, i / 24))) inCup++; else inside++;
                }
                Note($"spill=inside{inside}/cup{inCup}/cast{m.crafted}/lost{m.body.lost}");
            }
        }

        // ---- the ghosts of machines are led over loose ground 6 cubes deep and down into it. `off`: how far a ghost was from where the cursor held it, at the most;
        // `port`: the same right beside a belt that ends at the height of its inlet, which it has to find
        if (Part("ghost"))
        {
            Floor();
            Fill(-10, 0, 200, 6, Mat.LooseDirt, true);
            build.Free = true;
            LookAt(At(60, 14), 6f);
            yield return Ticks(1f);
            foreach (var kind in new[] { BuildCatalog.Kind.Launcher, BuildCatalog.Kind.Sawmill, BuildCatalog.Kind.Caster, BuildCatalog.Kind.Storage, BuildCatalog.Kind.Drill })
            {
                build.Select(BuildCatalog.Find(kind));
                int most = 0;
                for (int y = 12; y >= 3; y--)
                {
                    var at = At(40.5f, y + 0.5f);
                    yield return Hold(at);
                    int w = kind == BuildCatalog.Kind.Drill ? BuildCatalog.N : MachineSystem.CubesOf(MachineSystem.KindOf(kind)).x;
                    var d = build.GhostAt - BuildUI.BlockAt(at, w, 2);
                    most = Mathf.Max(most, Mathf.Abs(d.x), Mathf.Abs(d.y));
                }
                Note($"{kind}=off{most}");
            }
            LayBelt(X + 60, Y + 6, 20);
            yield return Ticks(0.5f);
            build.Select(BuildCatalog.Find(BuildCatalog.Kind.Sawmill));
            var beside = At(60 + 20 + 8 + 2, 6 + 2);
            yield return Hold(beside);
            Shot("ghost");
            yield return Ticks(0.2f);
            Note($"port={build.GhostAt.x - X - 80}/{build.GhostAt.y - Y - 6}");
            build.Deselect(); build.Thaw();
        }
        Note("done");

        IEnumerator Hold(Vector2 at) { build.FreezeHover(at); for (int i = 0; i < 20; i++) { build.FreezeHover(at); yield return null; } }
    }
}
