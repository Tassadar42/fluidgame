using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// -jumptest (-autotest 60 -fast -showui -hidedebug): goods that cannot get any further lie still instead of hopping to and
/// fro. `one`: a single cube on every pair of belts, `jam`: after the belts have been fed for a while; both count the cubes
/// that changed places in 3 s. `hops`: cubes that slid back up a belt while it was fed. `flicker`: how often the numbers
/// inside of jammed machines changed. `over`: goods of a jammed belt that got onto another one above it : goods in the
/// queue; `stairs`, `turn`: heaps that came up belts led into each other, step by step and back over themselves. What they have to be is in README.md.
public partial class SandboxApp
{
    bool jumpTest;
    string jumpLog = "";

    IEnumerator JumpRun()
    {
        const int C = FluidSim.Cube, W = 44, H = 26;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;
        const int X0 = 500, Y0 = 700;
        var logi = BuildCatalog.Categories[6].items;
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((X0 + x) * C, (Y0 + y) * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        // a belt from its first cube on, `dx` to that side, `up` -1, 0, 1 for every cube
        void Belt(int x, int y, int len, int dx, int up = 0) =>
            build.PlaceRun(new Run { a = new Vector2Int(X0 + x, Y0 + y), dx = dx, slope = up, len = len, flow = dx }, logi[up == 0 ? 0 : 1], Mat.Metal);
        Machine Put(MachineKind kind, int x, int y) => machines.Add(kind, new Vector2Int(X0 + x, Y0 + y), 0, Mat.Stone);

        // every scene: a belt to the right that is fed at `feed` and is `end` columns long, and what it runs into
        string[] names = { "face", "under", "step", "slope", "inlet", "mill", "ledge" };
        int n = names.Length;
        var feed = new Vector2Int[n]; var at = new Vector2Int[n]; var end = new int[n];
        for (int k = 0; k < n; k++)
        {
            int x = k % 4 * 60, y = k / 4 * 40;
            at[k] = new Vector2Int(x, y);
            Fill(x, y, W, 1, Mat.Stone);
            Fill(x, y + 1, 1, 6, Mat.Stone); Fill(x + W - 1, y + 1, 1, 12, Mat.Stone);
            void Feed(int fx, int fy, int last) { feed[k] = new Vector2Int(x + fx, y + fy); end[k] = last; }
            switch (names[k])
            {
                case "face": Belt(x + 4, y + 6, 12, 1); Belt(x + 27, y + 6, 12, -1); Feed(4, 7, 15); break;
                case "step": Belt(x + 4, y + 8, 12, 1); Belt(x + 27, y + 7, 12, -1); Feed(4, 9, 15); break;
                case "under": Belt(x + 4, y + 16, 12, 1, -1); Belt(x + 30, y + 3, 15, -1); Feed(4, 17, 15); break;
                case "slope": Belt(x + 6, y + 15, 15, 1, -1); Feed(6, 16, 20); break;
                case "ledge": Belt(x + 4, y + 4, 16, 1); Feed(4, 5, 19); break;
                case "inlet": foreach (var p in Put(MachineKind.Storage, x + 18, y + 1).ports) p.mask = 0; Belt(x + 3, y + 23, 11, 1, -1); Belt(x + 14, y + 13, 4, 1); Feed(3, 24, 17); break;
                case "mill": Put(MachineKind.Sawmill, x + 20, y + 2); Belt(x + 3, y + 19, 17, 1, -1); Feed(3, 20, 19); break;
            }
        }
        // jammed machines: every outlet onto a short belt that ends at a wall
        var jam = new List<Machine>();
        foreach (var (kind, x) in new[] { (MachineKind.Storage, 20), (MachineKind.Sawmill, 70), (MachineKind.Splitter, 110) })
        {
            var m = Put(kind, x, 90);
            jam.Add(m);
            foreach (var p in m.ports)
            {
                if (!p.output) continue;
                int side = p.dir == 1 ? -1 : 1, fx = p.cube.x - X0 + side, fy = p.cube.y - Y0 - (kind == MachineKind.Splitter && p.cube.y > m.origin.y + 1 ? 0 : 1);
                Belt(fx, fy, 4, side);
                Fill(fx + 4 * side, fy, 1, 4, Mat.Stone);
            }
        }
        jam[0].stock[Mat.Gravel] = jam[0].stock[Mat.Sand] = 60;
        jam[1].stock[Mat.Logs] = 10;
        Belt(94, 90, 16, 1);
        // two belts one over the other, the lower one jammed; stairs of belts; a turn upwards
        const int Q = 130, OverW = 60, StepW = 60, TurnW = 50;
        foreach (var (x, w) in new[] { (0, OverW), (70, StepW), (140, TurnW) })
        {
            Fill(x, Q, w, 1, Mat.Stone);
            Fill(x, Q + 1, 1, 8, Mat.Stone); Fill(x + w - 1, Q + 1, 1, 8, Mat.Stone);
        }
        Belt(8, Q + 22, 14, 1, -1); Belt(22, Q + 9, 9, 1); Fill(31, Q + 9, 1, 5, Mat.Stone);
        Belt(8, Q + 26, 10, 1, -1); Belt(18, Q + 17, 20, 1);
        for (int k = 0; k < 3; k++) Belt(74 + 10 * k, Q + 6 + k, 10, 1);
        Belt(154, Q + 6, 14, 1); Belt(168, Q + 7, 8, -1, 1); Belt(160, Q + 14, 8, -1);
        ppc = 3f; camPos = new Vector2((X0 + 118) * C, (Y0 + 55) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
        yield return Ticks(0.5f);

        var was = new uint[n][];
        var moves = new int[n]; var hops = new int[n];
        int waiting = 0;
        void Look()
        {
            for (int s = 0; s < n; s++)
            {
                int k = s;
                waiting++;
                sim.ReadBlock(X0 + at[k].x, Y0 + at[k].y, W, H, (now, _) =>
                {
                    waiting--;
                    var old = was[k];
                    was[k] = now;
                    if (now == null || old == null) return;
                    for (int i = 0; i < now.Length; i++)
                    {
                        if (now[i] == 0 || old[i] != 0) continue;
                        moves[k]++;
                        int from = i + W + 1;          // one up and to the right: down the slide, against the belt
                        if (i % W < end[k] && from < now.Length && old[from] != 0 && now[from] == 0 && old[i + W] == 0) hops[k]++;
                    }
                });
            }
        }
        IEnumerator Watch(float seconds, System.Action each = null, float every = 0.4f)
        {
            float next = 0f;
            for (float until = GameClock.Now + seconds; GameClock.Now < until;)
            {
                if (each != null && GameClock.Now >= next) { next = GameClock.Now + every; each(); }
                if (waiting == 0) Look();
                yield return null;
            }
            while (waiting > 0) yield return null;
        }
        void Give() { for (int k = 0; k < n; k++) Fill(feed[k].x, feed[k].y, 1, 1, Mat.Logs); }
        string List(int[] v) => string.Join(" ", names.Select((s, k) => $"{s}:{v[k]}"));

        Give();
        yield return Watch(6f);
        System.Array.Clear(moves, 0, n);
        yield return Watch(3f);
        jumpLog = $"one=({List(moves)})";
        System.Array.Clear(hops, 0, n);
        int fed = 0;
        yield return Watch(22f, () =>
        {
            Give();
            Fill(10, Q + 21, 1, 2, Mat.Logs);
            if (fed % 3 == 0 && fed < 36) { Fill(76, Q + 7, 1, 3, Mat.Logs); Fill(156, Q + 7, 1, 3, Mat.Logs); }
            if (fed++ < 16) Fill(95, 91, 1, 1, Mat.Gravel);
        });
        jumpLog += $" hops=({List(hops)})";
        yield return Watch(5f);
        ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "jump.png"));
        yield return null;
        ppc = 4f; camPos = new Vector2((X0 + 95) * C, (Y0 + Q + 14) * C) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
        yield return null; yield return null;
        ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "queue.png"));
        yield return null;
        int over = 0, queue = 0, stairs = 0, turn = 0;
        void Logs(int x, int w, System.Action<int, int> each)
        {
            waiting++;
            sim.ReadBlock(X0 + x, Y0 + Q, w, 34, (now, _) => { waiting--; for (int i = 0; now != null && i < now.Length; i++) if (now[i] == Mat.Logs) each(i % w, i / w); });
        }
        Logs(0, OverW, (x, y) => { if (x > 31 || y > (x < 18 ? 34 - x : 17)) over++; else queue++; });
        Logs(70, StepW, (x, y) => { if (x > 25 && y < 7) stairs++; });
        Logs(140, TurnW, (x, y) => { if (x < 20 && y < 7) turn++; });
        while (waiting > 0) yield return null;
        System.Array.Clear(moves, 0, n);
        int Sum() => jam.Sum(m => m.Total * 1000 + m.stock.Sum() * 7 + m.output.Sum() * 3);
        int flicker = 0, sum = Sum();
        for (float until = GameClock.Now + 3f; GameClock.Now < until;)
        {
            if (waiting == 0) Look();
            yield return null;
            if (Sum() != sum) { flicker++; sum = Sum(); }
        }
        jumpLog += $" jam=({List(moves)}) flicker={flicker} inside={string.Join("/", jam.Select(m => m.Total))} over={over}:{queue} stairs={stairs} turn={turn} done";
        yield return Ticks(1.2f);
        quitFrames = 3;
    }
}
