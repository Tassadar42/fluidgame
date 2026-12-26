using System.Collections;
using System.Linq;
using UnityEngine;

/// -heaptest: fire inside of heaps. Every case stands by itself; how many of its cubes burn is read once a second.
/// `corner`: a heap of logs lit at a lower corner, when its top caught, whether the bottom still burnt then, when it was
/// gone. `middle`, `coal`: 20 strikes of the heat tool into the middle of logs, into logs under coal. `sand`, `water`,
/// `shut`: no air gets in, nothing may burn. `wall`: only its faces burn. Results: heapLog in shots/log.txt, "done" last.
public partial class SandboxApp
{
    bool heapTest;
    string heapLog = "";

    IEnumerator HeapRun()
    {
        const int C = FluidSim.Cube, X0 = 700, Y0 = 700, Step = 80, W = 12;
        const uint Burning = 16;        // CELL_BURNING
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        void Say(string s) { heapLog += (heapLog == "" ? "" : " ") + s; Debug.Log("heap " + s); }
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((X0 + x) * C, (Y0 + y) * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        void Box(int x, int h, bool lid) { Fill(x - 2, 0, 2, h, Mat.Stone); Fill(x + W, 0, 2, h, Mat.Stone); if (lid) Fill(x - 2, h, W + 4, 2, Mat.Stone); }
        string[] names = { "corner", "middle", "coal", "sand", "water", "shut", "wall" };
        int n = names.Length;
        sim.FillRect(new RectInt((X0 - 40) * C, (Y0 - 10) * C, (Step * n + 40) * C, 10 * C), Mat.Stone, true);
        for (int k = 0; k < n; k++)
        {
            int x = k * Step;
            switch (names[k])
            {
                case "corner": case "middle": Box(x, 4, false); Fill(x, 0, W, 12, Mat.Logs); break;
                case "coal": Box(x, 9, false); Fill(x, 0, W, 4, Mat.Logs); Fill(x, 4, W, 4, Mat.CoalLump); break;
                case "sand": Box(x, 9, false); Fill(x, 0, W, 4, Mat.Logs); Fill(x, 4, W, 4, Mat.Sand); break;
                // logs float: a slab keeps them under, two thirds of the way down
                case "water": Box(x, 12, false); Fill(x + 2, 4, 8, 1, Mat.Stone); Fill(x + 2, 2, 8, 2, Mat.Logs);
                    Fill(x, 0, W, 2, Mat.Water); Fill(x, 5, W, 6, Mat.Water); Fill(x, 2, 2, 3, Mat.Water); Fill(x + 10, 2, 2, 3, Mat.Water); break;
                case "shut": Box(x, 6, true); Fill(x, 0, W, 6, Mat.CoalLump); break;
                case "wall": Fill(x, 0, 4, 12, Mat.Wood); break;
            }
        }
        LookAt(new Vector2(X0 + 6 + Step * 0.5f, Y0 + 20) * C, 4f);
        yield return Ticks(3f);
        Vector2 Hot(int k) => new Vector2(X0 + k * Step, Y0) * C + (names[k] == "corner" ? new Vector2(1, 1) : names[k] == "middle" ? new Vector2(6, 6) : names[k] == "water" ? new Vector2(6, 3) : names[k] == "wall" ? new Vector2(1, 4) : new Vector2(6, 2)) * C;
        for (int hit = 0; hit < 20; hit++)
        {
            for (int k = 0; k < n; k++)
                if (names[k] == "shut") sim.Ignite(Hot(k), 9f, 900f, 120f);      // hotter than coal needs
                else sim.Ignite(Hot(k), PlayerTools.IgniteRadius, Upgrades.HeatCaps[2], Upgrades.HeatClicks[2]);
            yield return Ticks(PlayerTools.IgniteInterval);
        }

        var burnt = new int[n]; var most = new int[n]; var first = Enumerable.Repeat(-1f, n).ToArray(); var gone = Enumerable.Repeat(-1f, n).ToArray(); var start = new int[n];
        float top = -1f, t0 = GameClock.Now;
        bool below = false;
        int inside = 0, faces = 0;
        bool shot = false;
        while (GameClock.Now - t0 < 900f && (gone[0] < 0f || gone[1] < 0f || gone[2] < 0f))
        {
            int wait = n;
            for (int i = 0; i < n; i++)
            {
                int k = i;
                sim.ReadBlock(X0 + k * Step, Y0, W, 14, (mats, flags) =>
                {
                    wait--;
                    int lit = 0, fuel = 0, high = 0, low = 0;
                    for (int c = 0; c < mats.Length; c++)
                    {
                        if (mats[c] == 0 || !MaterialDB.Burns(sim.MatTable[mats[c]])) continue;
                        fuel++;
                        if ((flags[c] & Burning) == 0) continue;
                        lit++;
                        if (c / W >= 9) high++; else if (c / W < 3) low++;
                        if (names[k] == "wall" && GameClock.Now - t0 < 20f) { int x = c % W; if ((x == 1 || x == 2) && c / W < 9) inside++; else faces++; }
                    }
                    float now = GameClock.Now - t0;
                    if (start[k] == 0) start[k] = fuel;
                    most[k] = Mathf.Max(most[k], lit);
                    if (lit > 0 && first[k] < 0f) first[k] = now;
                    if (fuel <= start[k] / 20 && gone[k] < 0f) gone[k] = now;
                    if (k == 0 && high > 0 && top < 0f) { top = now; below = low > 0; }
                });
            }
            while (wait > 0) yield return null;
            if (!shot && GameClock.Now - t0 > 25f) { shot = true; ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "heap.png")); }
            yield return Ticks(1f);
        }
        for (int k = 0; k < n; k++)
            Say($"{names[k]}={(first[k] < 0f ? "no" : "burns")}:{most[k]}/{start[k]}" + (names[k] == "corner" ? $" top={top:0}s below={(below ? 1 : 0)}" : "") + (gone[k] >= 0f ? $" gone={gone[k]:0}s" : "") + (names[k] == "wall" ? $" inside={inside} faces={faces}" : ""));
        Say("done");
    }
}
