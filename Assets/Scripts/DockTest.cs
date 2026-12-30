using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// -docktest (-autotest 60 -fast -showui -hidedebug): machines and drills standing right against each other pass their
/// goods on without a belt, through filters too, and nothing is lost; then how much belts of every material carry, and
/// straight lines of blocks drawn with an unsteady hand. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool dockTest;
    string dockLog = "";

    IEnumerator DockRun()
    {
        const int C = FluidSim.Cube, X0 = 400, Y0 = 700;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;
        var logi = BuildCatalog.Categories[6].items;
        void Fill(int x, int y, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt((X0 + x) * C, (Y0 + y) * C, w * C, h * C), mat, natural);
        // the machine whose inlet number `inlet` stands right in front of the cube `gate` of an outlet that looks to `side`
        Machine Against(Vector2Int gate, int side, MachineKind kind, int mat = Mat.Stone, int gap = 0, int inlet = 0)
        {
            foreach (int turn in new[] { 0, 1 })
            {
                var ports = MachineSystem.Ghost(kind, turn).ports.Where(p => !p.output && p.dir == (side > 0 ? 1 : 3)).ToList();
                if (ports.Count > inlet) return machines.Add(kind, gate + new Vector2Int(side * (1 + gap), 0) - ports[inlet].cube, turn, mat);
            }
            return null;
        }
        Port Out(Machine m, int k, int side = 1) => m.ports.Where(p => p.output && p.dir == (side > 0 ? 3 : 1)).ElementAt(k);
        // a drill on a pillar of its own: half earth and half stone, or earth alone
        DrillSystem.Drill Drill(int x, int y, int right = Mat.Stone)
        {
            Fill(x - 2, y - 40, 4, 40, Mat.Dirt, true); Fill(x + 2, y - 40, 4, 40, right, true);
            return drills.Add(new Vector2Int(X0 + x, Y0 + y), Mat.Steel, _ => { });
        }
        ValveSystem.Valve Filter(Vector2Int gate, int side, ulong mask)
        {
            var item = logi.First(i => i.kind == BuildCatalog.Kind.Valve && i.filter);
            for (int rot = 0; rot < 4; rot++)
            {
                var v = new ValveSystem.Valve { rot = rot };
                if (v.Dir.x != side) continue;
                // its cubes nearest to the outlet
                var cells = BuildCatalog.CellsFor(item, rot);
                int near = side > 0 ? 99 : -1;
                for (int i = 0; i < 16; i++) if (cells[i]) near = side > 0 ? Mathf.Min(near, i % 4) : Mathf.Max(near, i % 4);
                var at = gate + new Vector2Int(side - near, 0);
                ValveSystem.Valve made = null;
                build.PlaceValve(at, item, rot, Mat.Metal, x => made = x, 0, mask);
                return made;
            }
            return null;
        }
        const ulong Dirt = 1ul << Mat.LooseDirt, Gravel = 1ul << Mat.Gravel, Sand = 1ul << Mat.Sand;

        // 1. drill > splitter > storage
        var d1 = Drill(20, 0, Mat.Dirt);
        var split = Against(DrillSystem.PortCube(d1.pos, d1.w, 1), 1, MachineKind.Splitter);
        split.ports[1].mask = Dirt; split.ports[2].mask = Gravel;
        var s1 = Against(split.ports[1].cube, 1, MachineKind.Storage);
        // 2. drill > filter > storage
        var d2 = Drill(100, 0);
        Filter(DrillSystem.PortCube(d2.pos, d2.w, 1), 1, Gravel);
        var s2 = Against(DrillSystem.PortCube(d2.pos, d2.w, 1), 1, MachineKind.Storage, gap: 2);
        // 3. to the left, straight into a storage
        var d3 = Drill(200, 0);
        var s3 = Against(DrillSystem.PortCube(d3.pos, d3.w, -1), -1, MachineKind.Storage);
        // 4. storage > splitter with a filter > storage and storage
        var a = machines.Add(MachineKind.Storage, new Vector2Int(X0 + 20, Y0 + 80), 0, Mat.Stone);
        a.stock[Mat.Gravel] = a.stock[Mat.Sand] = 40;
        foreach (var p in a.ports) if (p.output) p.mask = 0;
        Out(a, 0).mask = Gravel | Sand;
        var mid = Against(Out(a, 0).cube, 1, MachineKind.Splitter);
        mid.ports[2].mask = Sand;                // the upper lane; the lower one ends in a storage that takes gravel only
        var b = Against(mid.ports[1].cube, 1, MachineKind.Storage);
        foreach (var p in b.ports) { if (!p.output) p.mask = Gravel; else p.mask = 0; }
        // 5. storage > sawmill > storage
        var logs = machines.Add(MachineKind.Storage, new Vector2Int(X0 + 120, Y0 + 80), 0, Mat.Stone);
        logs.stock[Mat.Logs] = 10;
        foreach (var p in logs.ports) if (p.output && p != Out(logs, 0)) p.mask = 0;
        var mill = Against(Out(logs, 0).cube, 1, MachineKind.Sawmill, Mat.Steel);
        var planks = Against(Out(mill, 0).cube, 1, MachineKind.Storage);
        foreach (var p in planks.ports) if (p.output) p.mask = 0;
        // 6. two storages side by side, each other's outlet at the other's inlet: nothing goes round
        yield return Ticks(0.6f);
        LookAt(new Vector2(X0 + 120, Y0 + 45) * C, 3.2f);

        // how much a belt carries: from a storage to a storage, a machine of the belt's material makes no difference
        int[] belts = { Mat.Wood, Mat.Copper, Mat.Metal, Mat.Steel, Mat.Aluminium };
        var ends = new Machine[belts.Length];
        for (int i = 0; i < belts.Length; i++)
        {
            var from = machines.Add(MachineKind.Storage, new Vector2Int(X0 + 260, Y0 + i * 30), 0, Mat.Stone);
            from.stock[Mat.Gravel] = 640;
            foreach (var p in from.ports) if (p.output) p.mask = 0;
            var o = Out(from, 0);
            o.mask = Gravel;
            var foot = o.cube + new Vector2Int(1, -1);
            build.PlaceRun(new Run { a = foot, dx = 1, slope = 0, len = 32, flow = 1 }, logi[0], belts[i]);
            ends[i] = Against(o.cube + new Vector2Int(31, 0), 1, MachineKind.Storage, gap: 1);
            foreach (var p in ends[i].ports) if (p.output) p.mask = 0;
        }
        yield return Ticks(12f);
        var had = ends.Select(m => m.Total).ToArray();
        yield return Ticks(16f);
        string flow = string.Join(" ", belts.Select((m, i) => $"{MaterialDB.Ids[m]}:{(ends[i].Total - had[i]) / 16f:0.0}"));

        // 7. straight lines: the hand starts to the right and strays far up and down
        var block = BuildCatalog.Categories[0].items[0];
        build.Select(block);
        build.Material = Mat.Stone;
        for (int k = 0; k <= 40; k++)
        {
            float t = k / 40f;
            build.HandleWorld(new Vector2(X0 + 20 + 80 * t, Y0 + 141 + 30f * t * Mathf.Sin(t * 9f)) * C, k == 0, true);
        }
        build.EndStroke();
        build.Select(null);
        yield return Ticks(1f);
        int wall = 0, off = 0, waiting = 1;
        sim.ReadBlock(X0 + 10, Y0 + 110, 110, 70, (mats, _) => { for (int i = 0; i < mats.Length; i++) if (mats[i] != 0) { if (i / 110 >= 30 && i / 110 < 34) wall++; else off++; } waiting--; });
        while (waiting > 0) yield return null;
        ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "dock.png"));
        yield return Ticks(6f);
        string Has(Machine m) => $"{m.stock[Mat.LooseDirt]}/{m.stock[Mat.Gravel]}";
        dockLog = $"drillSplit={Has(s1)} drillFilter={Has(s2)} drillStore={Has(s3)} store={a.stock[Mat.Gravel]}+{a.stock[Mat.Sand]}>{b.stock[Mat.Gravel]}+{b.stock[Mat.Sand]}"
            + $" mill={logs.stock[Mat.Logs]}+{mill.stock[Mat.Logs]}>{planks.stock[Mat.Planks]} belts=({flow}) line={wall}+{off} done";
        autotestSeconds = Mathf.Min(autotestSeconds, Time.timeSinceLevelLoad + 2f);
    }
}
