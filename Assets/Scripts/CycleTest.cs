using System.Collections;
using System.Linq;
using UnityEngine;

/// -cycletest (with -growth 1): does a farm live on its own litter? Three farms of one forester and one nursery each get
/// the litter for a single sapling and nothing after it. What the storage behind the forester receives goes back into the
/// nursery (moved by the test, in place of a belt). Results: cycleLog in shots/log.txt, "done" after ten trees each.
public partial class SandboxApp
{
    bool cycleTest;
    string cycleLog = "";

    IEnumerator CycleRun()
    {
        const int C = FluidSim.Cube, X0 = 560, Y0 = 700, Step = 110, Farms = 3, Trees = 10;
        int price = Recipes.Nursery[0].inCount[0];
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        sim.FillRect(new RectInt((X0 - 60) * C, (Y0 - 60) * C, (Step * Farms + 60) * C, 52 * C), Mat.Stone, true);
        sim.FillRect(new RectInt((X0 - 60) * C, (Y0 - 8) * C, (Step * Farms + 60) * C, 8 * C), Mat.Dirt, true);
        var logi = BuildCatalog.Categories[6].items;
        void Belt(Vector2Int from, int tiles) { for (int k = 0; k < tiles; k++) build.PlaceShape(from + At4(k, 0), logi[0], 0, Mat.Metal); }
        var nursery = new Machine[Farms]; var wood = new Machine[Farms]; var store = new Machine[Farms];
        var litter = new int[Farms];
        for (int i = 0; i < Farms; i++)
        {
            Vector2Int P(int x, int y) => new Vector2Int(X0 + i * Step + x, Y0 + y);
            nursery[i] = build.PlaceMachine(P(-4 - MachineSystem.CubesOf(MachineKind.Nursery).x, 0), MachineKind.Nursery, false, Mat.Metal);
            Belt(P(-4, 0), 1);
            wood[i] = build.PlaceMachine(P(0, 0), MachineKind.Forester, false, Mat.Wood);
            Belt(P(MachineSystem.ForesterW, MachineSystem.ForesterTop), 4);
            var feet = new System.Collections.Generic.List<(Vector2Int cube, int side, bool output)>();
            MachineSystem.Feet(MachineKind.Storage, Vector2Int.zero, 0, false, feet);
            store[i] = build.PlaceMachine(P(MachineSystem.ForesterW + 15, MachineSystem.ForesterTop) - feet.Find(f => !f.output && f.side < 0).cube, MachineKind.Storage, false, Mat.Stone);
            if (nursery[i] == null || wood[i] == null || store[i] == null) { cycleLog = "not built"; yield break; }
            nursery[i].stock[Mat.Litter] = price;
        }
        LookAt(new Vector2(X0 + Step, Y0 + 20) * C, 2.6f);
        while (wood.Any(p => p.forester.felled < Trees) && GameClock.Now < 900f)
        {
            yield return Ticks(1f);
            for (int i = 0; i < Farms; i++)
            {
                int n = store[i].stock[Mat.Litter];
                litter[i] += n;
                store[i].stock[Mat.Litter] = 0; store[i].stock[Mat.Logs] = 0;
                nursery[i].stock[Mat.Litter] += n;
            }
            cycleLog = string.Join(" ", Enumerable.Range(0, Farms).Select(i => $"farm{i + 1}={wood[i].forester.felled}:{(float)litter[i] / Mathf.Max(1, wood[i].forester.felled):0.0}/{price} spare={nursery[i].stock[Mat.Litter]} [{wood[i].forester.status}]"));
        }
        cycleLog += " done";
    }
}
