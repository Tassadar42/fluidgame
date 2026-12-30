using System.Collections;
using UnityEngine;

public partial class SandboxApp
{
    bool lampTest, caveTest;
    int lampStage;
    float lampNext;
    string lampLog = "";
    LampSystem.Lamp lampA;
    Machine lampStore;

    const int LampX = 1800, LampY = 700;        // cubes: the left end of the scene and its ground

    void LampAir(string name, int x, int y) =>
        sim.ReadCellTemp(x * FluidSim.Cube, y * FluidSim.Cube, T => lampLog += $" {name}={T:0}");

    /// Lamps (-lamptest, 175 s): `up`, `side`: air 1, 2, 4, 8 cubes over a lamp and beside it; `room`: 8 cubes from one in a closed
    /// room of 24 x 12; `pile`: litter, logs, wood and tin next to one; `pot`: water in a copper pot on five lamps, `steam`
    /// must stay 0; `air`, `rock`: cubes the light of a log and of a coal lamp reaches along a tunnel and into the rock; then
    /// the fuel: out of a storage, out of nothing (`out`), from the hook (`again`).
    void LampTest(float t)
    {
        const int C = FluidSim.Cube, x0 = LampX, y0 = LampY;
        void Box(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt(x * C, y * C, w * C, h * C), mat);
        if (t < lampNext) return;
        switch (lampStage)
        {
            case 0:
                if (t < 1f) return;
                ClearMachines(); sim.Clear();
                if (!camGiven) LookAt(new Vector2(x0 + 105, y0 + 6) * C, 3.1f);
                Box(x0, y0 - 8, 220, 8, Mat.Stone);
                lamps.Add(new Vector2Int(x0 + 12, y0 + 6), Mat.Wood);                 // in the open
                Box(x0 + 28, y0, 28, 16, Mat.Stone); Box(x0 + 30, y0 + 2, 24, 12, 0);     // a closed room
                lamps.Add(new Vector2Int(x0 + 32, y0 + 4), Mat.Wood);
                int[] pile = { Mat.Litter, Mat.Logs, Mat.Wood, Mat.Copper };
                for (int i = 0; i < 4; i++)
                {
                    lamps.Add(new Vector2Int(x0 + 62 + 7 * i, y0), Mat.Coal);
                    Box(x0 + 64 + 7 * i, y0, 3, 2, pile[i]);
                }
                Box(x0 + 94, y0 + 4, 14, 1, Mat.Copper); Box(x0 + 94, y0 + 5, 1, 6, Mat.Copper); Box(x0 + 107, y0 + 5, 1, 6, Mat.Copper);
                Box(x0 + 95, y0 + 5, 12, 4, Mat.Water);
                for (int i = 0; i < 5; i++) lamps.Add(new Vector2Int(x0 + 95 + 2 * i, y0 + 2), Mat.Coal);
                sim.TestGround(Mat.Stone, new RectInt(x0, y0 - 86, 160, 54), new RectInt(x0, y0 - 146, 160, 54));
                for (int i = 0; i < 2; i++)     // a tunnel for each kind, dark but for its lamp
                {
                    int y = y0 - 60 - 60 * i;
                    sim.FillRect(new RectInt(x0 * C, (y - 26) * C, 160 * C, 54 * C), Mat.Stone, natural: true);
                    Box(x0 + 60, y, 80, 2, 0);
                    lamps.Add(new Vector2Int(x0 + 62, y), i == 0 ? Mat.Wood : Mat.Coal);
                }
                lampNext = t + 20f; lampStage++;
                return;
            case 1:
                for (int i = 0; i < 2; i++)
                {
                    string kind = i == 0 ? "log" : "coal";
                    int y = y0 - 60 - 60 * i;
                    sim.ReadSight(x0 + 64, y, 40, s => { int n = 0; while (n < 40 && FluidSim.LampLeft(s[n]) > 0f) n++; lampLog += $" air_{kind}={n}"; });
                    // straight up from the lamp
                    int deep = 0;
                    for (int k = 0; k < 20; k++) { int at = k; sim.ReadSight(x0 + 62, y + 2 + k, 1, s => { if (FluidSim.LampLeft(s[0]) > 0f) deep++; if (at == 19) lampLog += $" rock_{kind}={deep}"; }); }
                }
                lampNext = t + 140f; lampStage++;
                return;
            case 2:
                foreach (int d in new[] { 1, 2, 4, 8 }) LampAir($"up{d}", x0 + 12, y0 + 7 + d);
                foreach (int d in new[] { 1, 2, 4, 8 }) LampAir($"side{d}", x0 + 13 + d, y0 + 6);
                LampAir("room", x0 + 41, y0 + 5);
                for (int i = 0; i < 4; i++) LampAir($"pile{i}", x0 + 64 + 7 * i, y0);
                LampAir("pot", x0 + 100, y0 + 6);
                lampLog += $" steam={sim.MatCount[Mat.Steam]}";
                lampNext = t + 1f; lampStage++;
                return;
            case 3:     // the fuel: a storage with one log for one lamp, which burns a piece in 4 s
                lamps.Clear();
                lampStore = machines.Add(MachineKind.Storage, new Vector2Int(x0 + 130, y0), 0, Mat.Wood);
                lampStore.stock[Mat.Logs] = 1;
                build.Free = false;
                build.PlaceLamp(new Vector2Int(x0 + 124, y0 + 6), Mat.Wood);
                lampA = lamps.List.Count > 0 ? lamps.List[0] : null;
                lampLog += $" built={lamps.List.Count}/{lampStore.stock[Mat.Logs]}";
                lampStore.stock[Mat.Logs] = 1;
                lamps.Rate = LampSystem.Fuels[0].seconds / 4f;
                lampNext = t + 6f; lampStage++;
                return;
            case 4:
                lampLog += $" second={(lampA.Lit ? "lit" : "out")}/{lampStore.stock[Mat.Logs]}";
                lampNext = t + 4f; lampStage++;
                return;
            case 5:
                lampLog += $" out={(lampA.Lit ? "lit" : "out")}/{sites.List.Count}";
                sim.ReadSight(lampA.pos.x, lampA.pos.y, 1, s => lampLog += $" dark={FluidSim.LampLeft(s[0]):0}");
                int used = lampA.site != null ? sites.Deliver(lampA.site, Mat.Logs, 1) : 0;
                lampLog += $" again={(lampA.Lit ? "lit" : "out")}/{used}";
                lamps.Rate = 1f;
                bool swap = build.PlaceLamp(lampA.pos, Mat.Coal);        // no coal: waits, the old one burns on
                lampLog += $" swap={swap}/{sites.List.Count}/{(lampA.Lit ? "lit" : "out")}";
                lampStore.stock[Mat.CoalLump] = 1;
                lampNext = t + 2f; lampStage++;
                return;
            case 6:
                lampLog += $" coal={lampA.mat == Mat.Coal}/{lampStore.stock[Mat.CoalLump]}";
                build.Undo();
                lampStage++;
                lampLog += " done";
                return;
        }
    }

    int benchLamps;

    /// -lamps n: hangs n coal lamps in the caves nearest to the middle, for -bench.
    void HangLamps()
    {
        const int W = FluidSim.CubesW;
        var world = ScenePresets.World;
        for (int d = 0; d < W / 2 - 10 && lamps.List.Count < benchLamps; d += 6)
            foreach (int x in new[] { W / 2 - d, W / 2 + d })
                for (int y = 20; y < world.top[x] - 20 && lamps.List.Count < benchLamps; y += 12)
                    if (world.mats[y * W + x] == 0 && world.mats[(y + 1) * W + x + 1] == 0) lamps.Add(new Vector2Int(x, y), Mat.Coal);
        lampLog += $" hung={lamps.List.Count}";
        benchLamps = 0;
    }

    // ------------------------------------------------------------ caves
    Vector2Int caveSpot;
    RectInt caveArea;

    /// How much of a cave daylight opens (-cavetest, 40 s): a shaft down to the floor of the biggest cave. `seen`: cubes of the cave that can
    /// be seen (they must not grow without end), `floor`: the bottom of the shaft is seen, `far`: the farthest of them from the
    /// shaft; then the same with a coal lamp at the edge of the light and after it is gone.
    void CaveTest(float t)
    {
        const int C = FluidSim.Cube, W = FluidSim.CubesW;
        if (t < lampNext) return;
        var world = ScenePresets.World;
        switch (lampStage)
        {
            case 0:
                if (t < 1f) return;
                caveSpot = BiggestCave(world, out int size);
                lampLog += $" cave={size} depth={world.top[caveSpot.x] - caveSpot.y}";
                for (int y = caveSpot.y; y < world.top[caveSpot.x] + 4; y += 3) sim.Collect(new Vector2(caveSpot.x + 0.5f, y) * C, 3.2f * C);
                caveArea = new RectInt(caveSpot.x - 150, caveSpot.y - 100, 300, 200);
                caveArea.yMin = Mathf.Max(1, caveArea.yMin);
                if (!camGiven) LookAt((Vector2)caveSpot * C, 3f);
                lampNext = t + 8f; lampStage++;
                return;
            case 1: case 2: case 4: case 6:
                CaveSeen(world);
                lampNext = t + 6f; lampStage++;
                return;
            case 3:
                lampA = lamps.Add(caveEdge, Mat.Coal);
                lampNext = t + 4f; lampStage++;
                return;
            case 5:
                lamps.Remove(lampA);
                lampNext = t + 4f; lampStage++;
                return;
            case 7: if (darkLog.Contains("told")) { lampLog += " done"; lampStage++; } return;      // -untildone quits at the first "done" there is
        }
    }

    Vector2Int caveEdge;

    /// -cavetest too: pick and hook in a closed cave without light, with a lamp and after it is gone.
    /// `rock`: cubes broken out of the wall, `hand`: gravel on the hook, `told`: entries in the log.
    IEnumerator DarkRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(1.5f);
        var p = caveSpot + new Vector2Int(caveSpot.x > FluidSim.CubesW / 2 ? -500 : 500, 0);
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt((p.x + x) * C, (p.y + y) * C, w * C, h * C), mat, true);
        Fill(-40, -25, 80, 50, Mat.Stone);
        Fill(-12, -5, 24, 10, 0);
        Fill(-6, -5, 12, 3, Mat.Gravel);
        yield return Ticks(2f);
        Vector2 At(int x, int y) => ((Vector2)(p + new Vector2Int(x, y)) + Vector2.one * 0.5f) * C;

        IEnumerator Try(string name)
        {
            int left = -1, was = -1;
            void Count(System.Action<int> done) => sim.ReadBlock(p.x - 20, p.y - 6, 10, 12, (m, f) => done(System.Linq.Enumerable.Count(m, q => q == Mat.Stone)));
            Count(n => was = n);
            testHover = At(-13, 0);
            tools.Current = PlayerTools.Tool.Mine;
            yield return Ticks(0.3f);
            for (float till = GameClock.Now + 2.2f, first = 1f; GameClock.Now < till; first = 0f) { tools.HandleWorld(At(-13, 0), false, first > 0f, true, false); yield return null; }
            yield return Ticks(0.3f);
            Count(n => left = n);
            testHover = At(0, -4);
            tools.Current = PlayerTools.Tool.Grab;
            yield return Ticks(0.3f);
            for (float till = GameClock.Now + 0.8f, first = 1f; GameClock.Now < till; first = 0f) { tools.HandleWorld(At(0, -4), false, first > 0f, true, false); yield return null; }
            int hand = tools.Held;
            tools.HandleWorld(At(0, -4), false, false, false, true);
            yield return Ticks(1.5f);
            tools.Current = PlayerTools.Tool.None;
            testHover = null;
            darkLog += $" {name}: rock={was - left} hand={hand}";
        }

        yield return Try("dark");
        var lamp = lamps.Add(p, Mat.Coal);
        yield return Ticks(3f);
        yield return Try("lamp");
        lamps.Remove(lamp);
        yield return Ticks(5f);
        yield return Try("again");
        int told = 0;
        foreach (var e in Alerts.History) if (e.kind == Alerts.Kind.Dark) told++;
        darkLog += $" told={told}";
    }

    string darkLog = "";

    void CaveSeen(WorldGen world)
    {
        const int W = FluidSim.CubesW;
        int rows = caveArea.height, seen = 0, far = 0, edge = 0;
        bool floor = false;
        for (int k = 0; k < caveArea.height; k++)
        {
            int y = caveArea.yMin + k;
            sim.ReadSight(caveArea.xMin, y, caveArea.width, s =>
            {
                for (int i = 0; i < s.Length; i++)
                {
                    int x = caveArea.xMin + i;
                    if (y >= world.top[x] || world.mats[y * W + x] != 0 || (FluidSim.DayLeft(s[i]) < 1f && FluidSim.LampLeft(s[i]) < 1f)) continue;
                    if (x == caveSpot.x && y == caveSpot.y) floor = true;
                    if (Mathf.Abs(x - caveSpot.x) <= 3) continue;       // the shaft
                    seen++;
                    if (Mathf.Abs(x - caveSpot.x) > far) far = Mathf.Abs(x - caveSpot.x);
                    // where there is room for a lamp
                    if (Mathf.Abs(x - caveSpot.x) > edge && lampA == null && world.mats[y * W + x + 1] == 0 && world.mats[(y + 1) * W + x] == 0) { edge = Mathf.Abs(x - caveSpot.x); caveEdge = new Vector2Int(x, y); }
                }
                if (--rows == 0) lampLog += $" seen={seen} far={far} floor={floor}";
            });
        }
    }

    const int CaveDeepest = 140;        // cubes under the ground: daylight does not get down a deeper shaft

    /// A column through the biggest cave system the light can get to: the lowest cube of the cave there.
    static Vector2Int BiggestCave(WorldGen world, out int size)
    {
        const int W = FluidSim.CubesW, H = FluidSim.CubesH;
        var mark = new bool[W * H];
        var queue = new System.Collections.Generic.Queue<int>();
        size = 0;
        var best = new Vector2Int(W / 2, H / 2);
        for (int x0 = 100; x0 < W - 100; x0 += 3)
            for (int y0 = 40; y0 < world.top[x0] - 30; y0 += 3)
            {
                int i0 = y0 * W + x0;
                if (mark[i0] || world.mats[i0] != 0) continue;
                int n = 0;
                var shallow = new Vector2Int(0, -1000000);
                mark[i0] = true;
                queue.Enqueue(i0);
                while (queue.Count > 0)
                {
                    int i = queue.Dequeue(), x = i % W, y = i / W;
                    n++;
                    if (world.mats[i - W] != 0 && y - world.top[x] > shallow.y && x > 200 && x < W - 200 && !world.LakeList.Exists(l => x > l.x0 - 40 && x < l.x1 + 40)) shallow = new Vector2Int(i, y - world.top[x]);
                    foreach (int j in new[] { i - 1, i + 1, i - W, i + W })
                    {
                        int jx = j % W, jy = j / W;
                        if (j < W || jy >= H - 1 || jx < 1 || jx >= W - 1 || mark[j] || world.mats[j] != 0 || jy >= world.top[jx]) continue;
                        mark[j] = true;
                        queue.Enqueue(j);
                    }
                }
                if (n > size && shallow.y > -CaveDeepest) { size = n; best = new Vector2Int(shallow.x % W, shallow.x / W); }
            }
        return best;
    }
}
