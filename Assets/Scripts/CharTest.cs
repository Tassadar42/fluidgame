using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest of charcoal (-chartest), every case by itself. `mound`, `twigs`: a heap of logs, of branches is lit, burns for a
/// while and is covered with earth. `late`: covered when much of it has burnt. `open`: never covered, nothing is left of it.
/// `box`: a steel chamber full of logs, heated from below. `gap`: the same with air left under its lid: it burns, as in a furnace. `cold`: covered
/// without being lit. Each: charcoal / ash / wood left out of how many cubes, and when nothing changed any more.
public partial class SandboxApp
{
    bool charTest;
    string charLog = "";

    IEnumerator CharRun()
    {
        const int C = FluidSim.Cube, X0 = 700, Y0 = 700, Step = 60, W = 14, H = 7;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        void Say(string s) { charLog += (charLog == "" ? "" : " ") + s; Debug.Log("char " + s); }
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((X0 + x) * C, (Y0 + y) * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        string[] names = { "mound", "twigs", "late", "open", "box", "gap", "cold" };
        float[] cover = { 6f, 4f, 45f, -1f, -1f, -1f, 0f };      // s after it was lit
        int n = names.Length;
        sim.FillRect(new RectInt((X0 - 40) * C, (Y0 - 10) * C, (Step * n + 40) * C, 10 * C), Mat.Stone, true);
        bool Chamber(int k) => names[k] == "box" || names[k] == "gap";
        for (int k = 0; k < n; k++)
        {
            int x = k * Step, mat = names[k] == "twigs" ? Mat.Litter : Mat.Logs;
            if (Chamber(k))
            {
                Fill(x - 2, 0, W + 4, 2, Mat.Steel); Fill(x - 2, 2, 2, H + 4, Mat.Steel); Fill(x + W, 2, 2, H + 4, Mat.Steel);
                Fill(x, 2, W, names[k] == "gap" ? H : H + 2, mat); Fill(x - 2, H + 4, W + 4, 2, Mat.Steel);
            }
            else { Fill(x - 1, 0, 1, 3, Mat.Stone); Fill(x + W, 0, 1, 3, Mat.Stone); Fill(x, 0, W, H, mat); }
        }
        LookAt(new Vector2(X0 + Step * 0.5f + 8, Y0 + 6) * C, 5f);
        yield return Ticks(1f);
        var start = new int[n]; var coal = new int[n]; var ash = new int[n]; var wood = new int[n]; var hot = new float[n]; var last = new float[n]; var seen = new int[n];
        float t0 = GameClock.Now;
        for (int hit = 0; hit < 24; hit++)
        {
            for (int k = 0; k < n; k++) if (cover[k] != 0f && !Chamber(k)) for (int d = 1; d < W; d += 4) sim.Ignite(new Vector2(X0 + k * Step + d, Y0 + 1) * C, PlayerTools.IgniteRadius, 560f, 150f);
            yield return Ticks(PlayerTools.IgniteInterval);
        }
        var covered = new bool[n];
        float shot = 0f;
        while (GameClock.Now - t0 < 420f && (GameClock.Now - t0 < 200f || last.Max() > GameClock.Now - t0 - 60f))
        {
            float now = GameClock.Now - t0;
            for (int k = 0; k < n; k++)
            {
                int x = k * Step;
                if (Chamber(k) && now < 240f) for (int d = 0; d < W; d += 3) sim.Ignite(new Vector2(X0 + x + d + 0.5f, Y0 + 0.5f) * C, 4f, 650f, 400f);
                if (cover[k] < 0f || covered[k] || now < cover[k]) continue;
                covered[k] = true;
                // as a player does it: earth from above, over the edges too
                for (int layer = 0; layer < 5; layer++) { Fill(x - 7, H + 2 + layer * 2, W + 14, 1, Mat.LooseDirt); yield return Ticks(0.25f); }
                Fill(x - 7, 0, 5, 5, Mat.LooseDirt); Fill(x + W + 2, 0, 5, 5, Mat.LooseDirt);
            }
            int wait = n;
            for (int i = 0; i < n; i++)
            {
                int k = i;
                sim.ReadBlock(X0 + k * Step - 8, Y0, W + 16, H + 14, (mats, flags) =>
                {
                    wait--;
                    int Of(params int[] what) => mats.Count(q => what.Contains((int)q));
                    coal[k] = Of(Mat.Charcoal); ash[k] = Of(Mat.Ash); wood[k] = Of(Mat.Logs, Mat.Litter);
                    if (start[k] == 0) start[k] = wood[k] + coal[k] + ash[k];
                    int sum = coal[k] * 10000 + wood[k];
                    if (sum != seen[k]) { seen[k] = sum; last[k] = now; }
                });
                sim.ReadCellTemp((X0 + k * Step + W / 2) * C, (Y0 + 3) * C, t => hot[k] = Mathf.Max(hot[k], t));
            }
            while (wait > 0) yield return null;
            if (now > shot + 30f && shot < 200f) { shot = now; ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"char_{now:000}.png")); }
            yield return Ticks(1f);
        }
        for (int k = 0; k < n; k++) Say($"{names[k]}={coal[k]}/{ash[k]}/{wood[k]} of {start[k]} T{hot[k]:0} at {last[k]:0}s");
        Say("done");
    }
}
