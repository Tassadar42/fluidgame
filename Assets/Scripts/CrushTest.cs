using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest of the crusher (-crushtest): a mixed belt into the hopper and out by both outlets, a load from the hook, shut
/// without belts, every ingot back to its ore, straight into a storage, taken down; then a drill through a pocket of sand.
/// What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool crushTest;
    string crushLog = "";

    IEnumerator CrushRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int cx, int cy, int w, int h, int mat) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        RectInt At(int cx, int cy, int w, int h) => new RectInt(cx - LogiAt.x, cy - LogiAt.y, w, h);
        void See(float cx, float cy, float zoom) { ppc = zoom; camPos = new Vector2(cx * C, cy * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"crush_{name}.png"));
        const int S = MachineSystem.CrusherSide;
        Fill(x - 90, y - 6, 260, 6, Mat.Stone);
        yield return null;

        // gravel, ingots and dirt on one belt; both outlets have belts of their own that end over bins
        var m = machines.Add(MachineKind.Crusher, new Vector2Int(x - 4, y + 12), 0, Mat.Metal);
        LayBelt(x - 24, y + 20, 20, 1, Mat.Copper);
        LayBelt(x - 16, y + 12, 12, -1, Mat.Copper); LayBelt(x + 4, y + 12, 12, 1, Mat.Copper);
        for (int side = -1; side <= 1; side += 2) { Fill(x + side * 32, y, 1, 10, Mat.Stone); Fill(x + side * 6, y, 1, 10, Mat.Stone); }
        See(x, y + 14, 14f);
        int[] rubble = { Mat.Gravel, Mat.BasaltGravel, Mat.SlateRubble, Mat.GraniteRubble, Mat.QuartziteRubble, Mat.ObsidianRubble, Mat.Gravel };     // 7: every one of them comes up between the others
        for (int k = 0; k < 40; k++)
        {
            Fill(x - 23, y + 21, 1, 1, k % 8 == 3 ? Mat.CopperIngot : k % 8 == 7 ? Mat.LooseDirt : rubble[k % rubble.Length]);
            yield return Ticks(0.5f);
            if (k == 26) Shot("run");
        }
        yield return Ticks(9f);
        int[] kinds = { Mat.Sand, Mat.CopperOre, Mat.LooseDirt, Mat.Gravel, Mat.CopperIngot };
        for (int side = -1; side <= 1; side += 2)
        {
            crushLog += side < 0 ? "left=" : " right=";
            foreach (int kind in kinds)
            {
                int n = 0;
                yield return CountIn(At(side < 0 ? x - 32 : x + 6, y, 27, 12), (c, f) => c == kind, got => n = got);
                crushLog += (kind == kinds[0] ? "" : "/") + n;
            }
        }
        crushLog += $" crushed={m.crusher.crushed} holds={m.Total}";

        // a load let go over the hopper lies in it and is drawn in; over the case it goes straight between the rotors, as much as fits
        tools.TestRelease(new Vector2((x) * C, (y + 18) * C), Mat.Gravel, 18);
        yield return Ticks(0.8f);
        int hopper = 0;
        yield return CountIn(At(x - 3, y + 16, 6, 6), (c, f) => c == Mat.Gravel, n => hopper = n);
        Shot("hook");
        yield return Ticks(12f);
        int kept = 0;
        yield return CountIn(At(x - 3, y + 16, 6, 6), (c, f) => c != 0, n => kept = n);
        int put = machines.Insert(m, Mat.Gravel, 9, out string why);
        crushLog += $" hook={hopper}->{kept} hand={put}{(why == null ? "!" : "")}";

        // no belts: it fills up and stands; with a belt it goes on. A stone one takes twice as long
        var q = machines.Add(MachineKind.Crusher, new Vector2Int(x + 50, y + 12), 0, Mat.Stone);
        yield return Ticks(0.3f);
        Fill(x + 51, y + 16, 6, 4, Mat.Gravel);
        yield return Ticks(14f);
        int waits = 0, coming = 0;
        yield return CountIn(At(x + 51, y + 16, 6, 6), (c, f) => c == Mat.Gravel, n => waits = n);
        machines.Selected = q;
        See(x + 54, y + 16, 14f);
        yield return null; yield return null;
        Shot("shut");
        yield return Ticks(0.3f);
        machines.Selected = null;
        LayBelt(x + 50 + S, y + 12, 14, -1);            // runs towards it: no outlet
        yield return Ticks(3f);
        yield return CountIn(At(x + 50 + S, y + 13, 14, 1), (c, f) => c != 0, n => coming = n);
        LayBelt(x + 38, y + 12, 12, -1, Mat.Copper);
        yield return Ticks(20f);
        crushLog += $" shut={waits} wrongBelt={coming} after={q.Total}";

        // every ingot back into what was melted for it
        string back = "";
        foreach (int ingot in new[] { Mat.CopperIngot, Mat.TinIngot, Mat.BronzeIngot, Mat.IronIngot, Mat.SteelIngot, Mat.GoldIngot, Mat.GlassIngot })
        {
            machines.Insert(m, ingot, 1, out _);
            int from = ingot, to = 0;
            for (int k = 0; k < 40 && to == 0; k++) { yield return Ticks(0.05f); for (int i = 1; i < Mat.Count; i++) if (m.output[i] > 0) to = i; }
            back += (back == "" ? "" : ",") + (MaterialDB.LooseOf[MeltsInto(from)] == to ? "ok" : $"{MaterialDB.Ids[from]}>{(to == 0 ? "?" : MaterialDB.Ids[to])}");
            yield return Ticks(1f);
        }
        crushLog += $" back={back}";

        // right against a storage: no belt between them
        var store = machines.Add(MachineKind.Storage, new Vector2Int(x + 90, y + 4), 0, Mat.Stone);
        var inlet = store.ports.Find(p => !p.output && p.dir == 3).cube;
        var d = machines.Add(MachineKind.Crusher, new Vector2Int(inlet.x + 1, inlet.y - 1), 0, Mat.Metal);
        yield return Ticks(0.3f);
        Fill(d.origin.x + 1, d.origin.y + 4, 6, 2, Mat.Gravel);
        yield return Ticks(9f);
        crushLog += $" store={store.stock[Mat.Sand]}/{store.stock[Mat.Gravel]}";
        See(d.origin.x - 6, d.origin.y + 8, 12f);
        Fill(d.origin.x + 1, d.origin.y + 4, 6, 4, Mat.Gravel);
        yield return Ticks(1.5f);
        Shot("dock");

        // taken down half way: nothing is lost
        int had = store.stock[Mat.Sand];
        machines.Remove(d, true);
        yield return Ticks(2f);
        int sand = 0, gravel = 0;
        var around = At(x + 84, y, 70, 30);
        yield return CountIn(around, (c, f) => c == Mat.Sand, n => sand = n);
        yield return CountIn(around, (c, f) => c == Mat.Gravel, n => gravel = n);
        crushLog += $" removed={store.stock[Mat.Sand] - 12 + sand + gravel}/24 had={had}";

        // a drill goes down through a pocket of sand that runs into its shaft
        int px = x - 70;
        sim.FillRect(new RectInt((px - 16) * C, (y - 46) * C, 40 * C, 46 * C), Mat.Stone, true);
        yield return null;
        sim.FillRect(new RectInt((px - 8) * C, (y - 18) * C, 20 * C, 8 * C), Mat.Sand, true);
        yield return null;
        drills.Add(new Vector2Int(px, y), Mat.Steel, _ => { });
        sim.FillRect(new RectInt((px + 19) * C, (y - 40) * C, 5 * C, 40 * C), Mat.Empty);       // a pit for the spoil: a heap would block the belt
        LayBelt(px + 5, y + DrillSystem.Floor, 14, 1, Mat.Copper);
        sim.FillRect(new RectInt((px - 15) * C, y * C, 6 * C, 5 * C), Mat.Glass, true);         // for the picture only: glass that has set, and ingots
        sim.FillRect(new RectInt((px - 7) * C, y * C, 4 * C, 2 * C), Mat.GlassIngot, true);
        See(px + 2, y - 10, 10f);
        yield return Ticks(60f);
        Shot("drill");
        crushLog += $" drillRow={drills.List[drills.List.Count - 1].deepest}";
        yield return Ticks(0.5f);
        crushLog += " done";
        yield return Ticks(1.2f);
        quitFrames = 3;
    }

    /// The set metal an ingot melts into.
    int MeltsInto(int ingot) => sim.MatTable[sim.MatTable[ingot].hotTo].coldTo;
}
