using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// -guidetest (-autotest 200 -fast -showui): the first chain of the guide is walked through in the world a player starts
/// with, by the calls the mouse makes. Every step as it is shown goes to guide_NN_id.png, the log gets "id@seconds".
/// Then the steps in another order: nothing may get stuck. `faults`: texts that are too long, marks without a button.
public partial class SandboxApp
{
    bool guideTest;
    string guideLog = "";

    IEnumerator GuideTestRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(1.5f);
        build.Free = false;         // after the start: tests build for free
        yield return Ticks(0.5f);
        guideLog += $"faults={guide.Faults(hud)}";
        int shot = 0;
        float began = GameClock.Now;
        IEnumerator Shot(string name)
        {
            yield return null;
            ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"guide_{shot++:00}_{name}.png"));
            yield return null; yield return null;
        }
        // the step on the panel is `id`: a picture, then `act`, then the next one has to come up
        IEnumerator Step(string id, IEnumerator act, float limit = 40f)
        {
            if (guide.Current?.id != id) { guideLog += $" WANTED {id} GOT {guide.State}"; yield break; }
            yield return Shot(id);
            yield return act;
            float until = Time.realtimeSinceStartup + limit;
            while (guide.Current?.id == id && Time.realtimeSinceStartup < until) yield return null;
            guideLog += guide.Current?.id == id ? $" STUCK {id}" : $" {id}@{GameClock.Now - began:0}";
        }
        IEnumerator Do(System.Action a) { a(); yield return null; }
        IEnumerator Seq(params IEnumerator[] all) { foreach (var a in all) yield return a; }
        void Mouse(Vector2 w, bool down, bool held, bool up) { tools.SetMouse(w, false); tools.HandleWorld(w, false, down, held, up); }

        var tree = Vector2.zero;
        int trunk = 0;
        IEnumerator Chop()
        {
            var w = ScenePresets.World;
            float home = ScenePresets.Origin.x / C + ScenePresets.SceneW / C / 2;
            trunk = Enumerable.Range(1, FluidSim.CubesW - 2).Where(x => w.mats[(w.top[x] + 2) * FluidSim.CubesW + x] == Mat.Wood).OrderBy(x => Mathf.Abs(x - home)).First();
            tree = new Vector2(trunk + 0.5f, w.top[trunk] + 2.5f) * C;
            LookAt(tree + new Vector2(0, 20), ppc);
            tools.Select(PlayerTools.Tool.Mine);
            for (int side = -1; side <= 2; side++)
                for (int i = 0; i < 6 && All() < 5; i++) { tools.TestClick(tree + new Vector2(side * C, 0)); yield return Ticks(0.25f); }
            yield return Ticks(3f);
        }
        int All() => sim.MatCount[Mat.Logs];
        // picks up with the hook along the fallen logs, then lets go at `to`
        IEnumerator Carry(Vector2 to, int least)
        {
            tools.Select(PlayerTools.Tool.Grab);
            var from = tree;
            Mouse(from, true, true, false);
            tools.HeldMat = Mat.Logs;           // the probe follows the real mouse in tests
            for (int i = 0; i < 300 && tools.Held < least; i++)
            {
                from = tree + new Vector2(Mathf.Sin(i * 0.05f) * 30f, -3f + 4f * Mathf.Sin(i * 0.37f));
                Mouse(from, false, true, false);
                yield return null;
            }
            for (int i = 0; i < 20; i++) { Mouse(Vector2.Lerp(from, to, i / 20f), false, true, false); yield return null; }
            Mouse(to, false, false, true);
            yield return Ticks(0.6f);
        }

        Vector2Int At(int cubes) { int x = trunk + cubes; return new Vector2Int(x, ScenePresets.World.top[x]); }
        Vector2 Mid(MachineKind k) => machines.List.Find(m => m.kind == k)?.Center ?? sites.List.Find(s => s.name == MachineSystem.NameOf(k))?.Center ?? tree;

        yield return Step("look", Seq(Do(() => camPos.x += 60f), Do(() => ppc *= 1.2f)));
        yield return Step("chop", Chop());
        yield return Step("grab", Carry(tree + new Vector2(60, 6), 6));
        yield return Step("plan", Seq(Do(() => build.OpenCategory = 4), Ticks(0.3f), Shot("plan_open"), Do(() => build.Select(BuildCatalog.Categories[4].Shown[0])), Ticks(0.3f), Shot("plan_cursor"),
            Do(() => { build.PlaceMachine(At(24), MachineKind.Storage, false, Mat.Wood); build.Deselect(); build.OpenCategory = -1; })));
        yield return Step("store", Seq(Carry(Mid(MachineKind.Storage), 10), Carry(Mid(MachineKind.Storage), 10), Do(() => guideLog += $" tree={sites.List[0].have}"),
            Do(() => tools.TestRelease(Mid(MachineKind.Storage), Mat.Logs, 20))));          // the first tree may be a small one: the rest comes from another
        yield return Step("fill", Do(() => tools.TestRelease(Mid(MachineKind.Storage), Mat.Logs, 15)));
        yield return Step("mill", Do(() => build.PlaceMachine(At(52), MachineKind.Sawmill, false, Mat.Wood)));
        yield return Step("planks", Do(() => tools.TestRelease(Mid(MachineKind.Sawmill), Mat.Logs, 10)), 60f);
        yield return Step("gun", Seq(Do(() => build.PlaceMachine(At(76), MachineKind.Launcher, false, Mat.Wood)), Ticks(0.3f), Shot("gun_plan"), Do(() => tools.TestRelease(Mid(MachineKind.Launcher), Mat.Planks, 10))));
        machines.Market.Left = 60f;          // else a shot on the way brings the coins of the next step
        yield return Step("belts", Belt(MachineKind.Launcher, Mat.Planks, 2));
        yield return Step("sell", Seq(Do(() => tools.TestRelease(Mid(MachineKind.Launcher), Mat.Planks, 10)), Do(() => machines.Market.Left = 1.5f)));
        yield return Step("buy", Seq(Do(web.Toggle), Ticks(0.3f), Shot("buy_web"), Do(web.Toggle), Do(() => ups.Buy(ups.Find("mine")))));
        yield return Step("auto", Belt(MachineKind.Sawmill, Mat.Logs, 9));
        yield return Shot("next");

        // a wooden belt to the left input of a machine, paid with planks from the storage, and goods on it
        IEnumerator Belt(MachineKind to, int goods, int loads)
        {
            var port = machines.List.Find(m => m.kind == to).ports.Find(p => !p.output && p.dir == 1);
            var stock = machines.List.Find(m => m.kind == MachineKind.Storage).stock;
            int x = port.cube.x - 8, y = port.cube.y - 1;
            stock[Mat.Planks] = 10;
            LayBelt(x, y, 8, 1, Mat.Wood);
            yield return Ticks(0.6f);
            guideLog += $" paid={10 - stock[Mat.Planks]}";
            for (int i = 0; i < loads; i++) { sim.FillRect(new RectInt(x * C, (y + 1) * C, 7 * C, C), goods, true); yield return Ticks(4f); }
        }

        // ---- another order: a storage and a sawmill before anything was looked at
        NewWorld();
        yield return Ticks(1.5f);
        trunk = ScenePresets.Origin.x / C + 100;
        build.PlaceMachine(At(0), MachineKind.Storage, false, Mat.Wood);
        yield return Ticks(0.2f);
        tools.TestRelease(Mid(MachineKind.Storage), Mat.Logs, 20);
        yield return Ticks(1f);
        tools.TestRelease(Mid(MachineKind.Storage), Mat.Logs, 40);
        yield return Ticks(1f);
        build.PlaceMachine(At(28), MachineKind.Sawmill, false, Mat.Wood);
        yield return Ticks(1.5f);
        guideLog += $" ahead={guide.State}";
        guide.Skip();
        yield return Ticks(1f);
        guideLog += $" then={guide.State}";
        // the last chain, metal: what the player would build is stood in for by what the steps look at
        for (int i = 0; i < 40 && guide.Current != null && guide.Current.id != "copper"; i++) { guide.Skip(); yield return Ticks(0.1f); }
        yield return Ticks(3f);
        var pot = At(110);
        void Fill(int cx, int cy, int w, int h, int mat, float? temp = null) => sim.FillRect(new RectInt((pot.x + cx) * C, (pot.y + cy) * C, w * C, h * C), mat, MaterialDB.IsPowder(mat), temp);
        IEnumerator Buy(params string[] ids) { machines.Market.Coins += 1000; foreach (string id in ids) ups.Buy(ups.Find(id)); yield return null; }
        yield return Step("copper", Do(() => Fill(0, 6, 3, 2, Mat.CopperOre)));
        yield return Step("torch", Buy("planter", "mine", "grab", "heat"));
        yield return Step("foundry", Buy("drill", "caster", "valve", "valveFilter"));
        yield return Step("smelter", Do(() => { Fill(10, 0, 10, 8, Mat.Stone, 1200f); Fill(12, 2, 6, 6, 0); Fill(12, 2, 6, 4, Mat.MoltenCopper, 1300f); }));
        yield return Step("caster", Do(() => { build.Free = true; build.PlaceMachine(At(140), MachineKind.Caster, false, Mat.Stone); build.Free = false; }));
        yield return Step("ingots", Do(() => { var m = machines.List.Find(k => k.kind == MachineKind.Caster); m.recipe = System.Array.Find(Recipes.Caster, r => r.inMat[0] == Mat.MoltenCopper); m.stock[Mat.MoltenCopper] = 100; m.crafted = 8; }), 60f);
        // iron, then electricity
        yield return Step("iron", Do(() => Fill(0, 6, 3, 2, Mat.IronOre)));
        yield return Step("charcoal", Do(() => Fill(-14, 2, 6, 2, Mat.Charcoal)));
        yield return Step("coalfire", Do(() => Fill(12, 2, 6, 4, Mat.MoltenMetal, 1700f)));
        yield return Step("ironcast", Do(() => Fill(-14, 6, 6, 2, Mat.IronIngot)));
        yield return Step("power", Buy("dynamo"));
        yield return Step("wheel", Do(() => { build.Free = true; build.PlaceTurbine((Vector2)(At(170) + new Vector2Int(0, 24)) * C, 30f, Mat.Copper); build.Free = false; }));
        yield return Step("rotor", Do(() => power.SetDynamo(sim.Wheels.List[0], Mat.Metal)));
        IEnumerator Spin()
        {
            for (int i = 0; i < 400 && guide.Current?.id != "wire"; i++) { sim.Paint(sim.Wheels.List[0].center + new Vector2(20f, 34f), 2.5f, Mat.Water); yield return Ticks(0.05f); }
        }
        yield return Step("steam", Spin());
        yield return Step("wire", Seq(Do(() => { var c = machines.Add(MachineKind.Accumulator, At(192), 0, Mat.Metal); power.AddWire(PowerSystem.ClampOf(sim.Wheels.List[0]).Value, PowerSystem.ClampOf(c).Value); }), Spin()));
        for (int i = 0; i < 40 && guide.State != "end"; i++) { guide.Skip(); yield return Ticks(0.1f); }
        guideLog += $" skipped={guide.State} done";
        yield return new WaitForSecondsRealtime(1.2f);
        quitFrames = 3;
    }
}
