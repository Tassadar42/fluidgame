using System.Collections;
using System.IO;
using UnityEngine;

/// Autotest of the doser (-dosetest): three to one out of belts that run at different speeds, no tin - no batches,
/// the hook, a cell set to something else, a mirrored one. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool doseTest;
    string doseLog = "";

    IEnumerator DoserRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int cx, int cy, int w, int h, int mat) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        Fill(x - 90, y - 6, 220, 6, Mat.Stone);
        Fill(x - 90, y + 44, 220, 1, Mat.Stone);
        yield return null;
        int cu = 0, sn = 0;
        // copper below on wood, tin above on stone (more than twice as slow); a bin at the end of the outlet
        var m = machines.Add(MachineKind.Doser, new Vector2Int(x - 5, y + 14), 0, Mat.Wood);
        for (int i = 0; i < Doser.Cells; i++) machines.SetCell(m, i, i < 3 ? Mat.CopperOre : Mat.TinOre);
        LayBelt(x - 20, y + 14, 15, 1, Mat.Wood);
        LayBelt(x - 20, y + 17, 15);
        LayBelt(x + 5, y + 14, 12, 1, Mat.Wood);
        Fill(x + 16, y, 1, 14, Mat.Stone); Fill(x + 42, y, 1, 16, Mat.Stone);
        var bin = new RectInt(x + 5 - LogiAt.x, y - LogiAt.y, 46, 16);
        ppc = 9f; camPos = new Vector2((x + 2) * C, (y + 17) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
        for (int k = 0; k < 56; k++)
        {
            Fill(x - 19, y + 15, 1, 1, Mat.CopperOre);
            if (k % 3 == 0) Fill(x - 19, y + 18, 1, 1, Mat.TinOre);
            yield return Ticks(0.8f);
            if (k == 45) Shoot("run");
        }
        int before = m.doser.batches;
        yield return CountIn(bin, (c, f) => c == Mat.CopperOre, n => cu = n);
        yield return CountIn(bin, (c, f) => c == Mat.TinOre, n => sn = n);
        doseLog = $"batches={before} out={cu}/{sn}";
        // the tin runs out: what is there leaves, then nothing more
        for (int k = 0; k < 60 && DoserIdle(m) < 0; k++) { Fill(x - 19, y + 15, 1, 1, Mat.CopperOre); yield return Ticks(0.8f); }
        yield return Ticks(4f);
        int idle = m.doser.batches;
        for (int k = 0; k < 8; k++) { Fill(x - 19, y + 15, 1, 1, Mat.CopperOre); yield return Ticks(0.8f); }
        doseLog += $" noTin={(m.doser.batches == idle ? "waits" : "goes on")} stock={m.stock[Mat.CopperOre]}/{m.stock[Mat.TinOre]}";
        Shoot("waits");
        // the hook fills the missing cell and is refused what no cell is for
        int put = machines.Insert(m, Mat.TinOre, 5, out _), no = machines.Insert(m, Mat.Sand, 5, out string why);
        yield return Ticks(3f);
        doseLog += $" hook={put}/{no}{(why != null ? "" : "!")} more={m.doser.batches - idle}";
        // another recipe: the ore goes, coal and iron are waited for
        for (int i = 0; i < Doser.Cells; i++) machines.SetCell(m, i, i < 3 ? Mat.IronOre : Mat.CoalLump);
        yield return Ticks(1f);
        doseLog += $" reset={m.stock[Mat.CopperOre]}+{m.stock[Mat.TinOre]}";
        // a mirrored one fed from both sides above, its outlet without a belt: it asks for one and keeps the batch
        var q = machines.Add(MachineKind.Doser, new Vector2Int(x - 5, y + 28), 1, Mat.Stone);
        for (int i = 0; i < Doser.Cells; i++) machines.SetCell(q, i, i < 2 ? Mat.Logs : Mat.CoalLump);
        LayBelt(x - 25, y + 31, 20); LayBelt(x + 5, y + 31, 20, -1);
        yield return null;
        Fill(x - 20, y + 32, 12, 1, Mat.Logs); Fill(x + 8, y + 32, 12, 1, Mat.CoalLump);
        yield return Ticks(12f);
        doseLog += $" closed={(q.doser.open ? "open" : "no belt")} holds={q.Total}";
        machines.Selected = q;
        Shoot("panel");
        yield return Ticks(0.3f);
        machines.Selected = null;
        LayBelt(x - 25, y + 28, 20, -1);
        yield return Ticks(8f);
        doseLog += $" mirrored={q.doser.batches} left={q.Total} done";
        Shoot("mirrored");
        yield return Ticks(1.2f);
        quitFrames = 3;
    }

    /// The batch count while it stands for want of tin, -1 while it runs.
    static int DoserIdle(Machine m) => m.stock[Mat.TinOre] == 0 && m.output[Mat.TinOre] == 0 ? m.doser.batches : -1;

    void Shoot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"dose_{name}.png"));
}
