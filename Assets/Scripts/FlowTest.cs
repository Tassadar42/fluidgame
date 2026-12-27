using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest of pressure and thickness (-flowtest): how fast a jet leaves a tank under so much liquid, and what thin and
/// thick, light and heavy liquids do when they are dropped, let run and rocked. `-flowtest jet|splash|run|rock` runs one
/// part. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool flowTest;
    string flowLog = "";

    static readonly (int mat, string name)[] FlowLiquids =
    {
        (Mat.Petrol, "petrol"), (Mat.Water, "water"), (Mat.Oil, "oil"), (Mat.Mazut, "mazut"),
        (Mat.MoltenCopper, "Cu"), (Mat.MoltenGold, "Au"), (Mat.Lava, "lava"),
    };

    IEnumerator FlowRun()
    {
        const int C = FluidSim.Cube, Y = 700;
        const float G = FluidSim.Gravity / C;               // cubes / s^2
        void Fill(int x, int y, int w, int h, int mat) => sim.FillRect(new RectInt(x * C, (Y + y) * C, w * C, h * C), mat);
        void Floor() { ClearMachines(); sim.Clear(); weather.Reset(); }
        void Note(string s) => flowLog += (flowLog == "" ? "" : " ") + s;
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"flow_{name}.png"));
        string F(float v, string f = "0.0") => v.ToString(f, CultureInfo.InvariantCulture);
        var args = System.Environment.GetCommandLineArgs();
        int arg = System.Array.IndexOf(args, "-flowtest") + 1;
        string part = arg < args.Length && !args[arg].StartsWith("-") ? args[arg] : "";
        bool Part(string name) => part == "" || part == name;
        FluidSim.ParticleGpu[] now = null;
        IEnumerable<FluidSim.ParticleGpu> In(float x, float y, float w, float h) =>
            now.Where(q => q.pos.x >= x * C && q.pos.x < (x + w) * C && q.pos.y >= (Y + y) * C && q.pos.y < (Y + y + h) * C);
        yield return new WaitForSeconds(1f);

        // ---- a tank with a hole at its foot, the liquid so deep over it. The speed of the jet right behind the wall, cubes/s,
        // against what falling from as high gives, and how far it lands 20 cubes lower
        if (Part("jet"))
        {
            var jets = new[] { 5, 10, 20, 40, 70, 100, 150, 220 }.Select(h => (mat: Mat.Water, name: "water", deep: h, hole: 3))
                .Append((mat: Mat.Water, name: "slit", deep: 20, hole: 1))
                .Concat(FlowLiquids.Where(l => l.mat != Mat.Water).Select(l => (l.mat, l.name, deep: 20, hole: 3))).ToArray();
            const int W = 20, Step = 180, X = 120, Up = 20;
            float Level(int x) { var ys = In(x, Up, W, 260).Select(q => q.pos.y / C - Y - Up).OrderBy(v => v).ToArray(); return ys.Length > 0 ? ys[ys.Length * 99 / 100] : 0f; }
            Floor();
            for (int i = 0; i < jets.Length; i++)
            {
                var (mat, _, deep, hole) = jets[i];
                int x = X + i * Step;
                Fill(x - 4, -4, Step, 4, Mat.Stone);
                Fill(x + Step - 8, 0, 2, 30, Mat.Stone);
                Fill(x - 2, 0, W + 4, Up, Mat.Stone);
                Fill(x - 2, Up, 2, deep + 8, Mat.Stone); Fill(x + W, Up, 2, deep + 8, Mat.Stone);
                Fill(x, Up, W, deep + 2, mat);
            }
            LookAt(new Vector2(X + 3.5f * Step, Y + 45) * C, 1.25f);
            // so high a column poured in at once swings like a spring for a long time: let it come to rest in syrup
            foreach (var l in FlowLiquids) sim.SetMatField(l.mat, "drag", 6f);
            yield return Ticks(8f);
            foreach (var l in FlowLiquids) sim.SetMatField(l.mat, "drag", 0f);
            yield return Ticks(0.5f);
            var deepest = new float[jets.Length];
            yield return Parts(p => now = p);
            for (int i = 0; i < jets.Length; i++) deepest[i] = Level(X + i * Step);
            for (int i = 0; i < jets.Length; i++) Fill(X + i * Step + W, Up, 2, jets[i].hole, 0);
            yield return Ticks(1.2f);
            var speed = new float[jets.Length]; var flow = new float[jets.Length]; var far = new float[jets.Length]; var top = new float[jets.Length]; var level = new float[jets.Length];
            int turns = 0;
            for (double end = GameClock.Exact + 1.5; GameClock.Exact < end; turns++)
            {
                yield return Parts(p => now = p);
                for (int i = 0; i < jets.Length; i++)
                {
                    int x = X + i * Step + W + 2;
                    var jet = In(x, Up - 1, 3, jets[i].hole + 1).ToArray();
                    if (jet.Length > 0) { speed[i] += jet.Average(q => q.vel.magnitude) / C; flow[i] += jet.Sum(q => q.vel.x) / C / 3f / FluidSim.PartPerCube; }
                    level[i] += Level(x - W - 2);
                    foreach (var q in In(x, 0, Step - W - 8, 2)) far[i] = Mathf.Max(far[i], q.pos.x / C - x);
                    foreach (var q in In(x, 0, Step - W - 8, 260)) top[i] = Mathf.Max(top[i], q.vel.magnitude / C);
                }
                if (turns == 3) Shot("jet");
                yield return Ticks(0.1f);
            }
            for (int i = 0; i < jets.Length; i++)
                Note($"{jets[i].name}{jets[i].deep}={F(speed[i] / turns)}of{F(Mathf.Sqrt(2f * G * level[i] / turns))}/flow{F(flow[i] / turns, "0")}/max{F(top[i], "0")}/lay{F(deepest[i])}");
            LookAt(new Vector2(X + 2 * Step + 50, Y + 25) * C, 5f);
            yield return Ticks(0.1f); Shot("jet_low"); yield return Ticks(0.1f);
            LookAt(new Vector2(X + 11 * Step + 50, Y + 25) * C, 3.3f);
            yield return Ticks(0.1f); Shot("jet_oil"); yield return Ticks(0.1f);
        }

        // ---- 8 x 8 cubes dropped from 25 cubes into a shallow basin. `up`: how high the splash gets over the rest, `spray`: how
        // much of the liquid is on its own or thrown up, cubes on average, `calm`: seconds until it is slower than 1.5 cubes/s
        if (Part("splash"))
        {
            const int W = 48, Step = 60, X = 200;
            Floor();
            for (int i = 0; i < FlowLiquids.Length; i++)
            {
                int x = X + i * Step;
                Fill(x - 2, -4, W + 4, 4, Mat.Stone); Fill(x - 2, 0, 2, 50, Mat.Stone); Fill(x + W, 0, 2, 50, Mat.Stone);
                Fill(x, 0, W, 4, FlowLiquids[i].mat);
            }
            LookAt(new Vector2(X + 3.5f * Step, Y + 22) * C, 1.95f);
            yield return Ticks(4f);
            for (int i = 0; i < FlowLiquids.Length; i++) Fill(X + i * Step + W / 2 - 4, 25, 8, 8, FlowLiquids[i].mat);
            double from = GameClock.Exact;
            int n = FlowLiquids.Length, turns = 0, shots = 0;
            var up = new float[n]; var spray = new float[n]; var calm = new float[n];
            while (GameClock.Exact < from + 9.0)
            {
                float t = (float)(GameClock.Exact - from);
                yield return Parts(p => now = p);
                for (int i = 0; i < n; i++)
                {
                    var all = In(X + i * Step, 0, W, 60).ToArray();
                    if (t > 1.9f) up[i] = Mathf.Max(up[i], all.Select(q => q.pos.y / C - Y).DefaultIfEmpty(0f).Max() - 5.3f);
                    if (t > 1.9f && t < 4f) spray[i] += all.Count(q => q.pos.y / C - Y > 8f) / FluidSim.PartPerCube;
                    if (all.Length > 0 && all.Average(q => q.vel.magnitude) / C > 1.5f) calm[i] = t;
                }
                if (t > 1.9f && t < 4f) turns++;
                yield return Ticks(0.05f);
                if (shots == 0 && t > 2.1f) { shots++; Shot("splash1"); yield return Ticks(0.1f); }
                if (shots == 1 && t > 2.7f) { shots++; Shot("splash2"); yield return Ticks(0.1f); }
            }
            for (int i = 0; i < n; i++) Note($"{FlowLiquids[i].name}.drop=up{F(up[i])}/spray{F(spray[i] / Mathf.Max(1, turns))}/calm{F(calm[i])}");
        }

        // ---- a column 10 wide, 20 high let go on a long floor: how far its front has come after 1, 2 and 4 seconds
        if (Part("run"))
        {
            const int Long = 150, High = 40;
            Floor();
            for (int i = 0; i < FlowLiquids.Length; i++)
            {
                int y = i * High - 100;
                Fill(300, y - 3, Long + 10, 3, Mat.Stone); Fill(300, y, 2, 28, Mat.Stone); Fill(300 + Long, y, 2, 28, Mat.Stone);
                Fill(312, y, 2, 24, Mat.Stone);
                Fill(302, y, 10, 20, FlowLiquids[i].mat);
            }
            LookAt(new Vector2(375, Y + 20) * C, 1.55f);
            yield return Ticks(3f);
            for (int i = 0; i < FlowLiquids.Length; i++) Fill(312, i * High - 100, 2, 24, 0);
            var front = new string[FlowLiquids.Length];
            foreach (float wait in new[] { 1f, 1f, 2f })
            {
                yield return Ticks(wait);
                yield return Parts(p => now = p);
                for (int i = 0; i < front.Length; i++)
                {
                    var xs = In(302, i * High - 101, Long, High - 4).Select(q => q.pos.x / C - 312f).OrderBy(v => v).ToArray();
                    front[i] += (front[i] == null ? "" : "/") + F(xs.Length > 0 ? xs[xs.Length * 97 / 100] : 0f, "0");
                }
                Shot($"run{wait:0}_{front[0].Count(c => c == '/')}");
            }
            for (int i = 0; i < front.Length; i++) Note($"{FlowLiquids[i].name}.run={front[i]}");
        }

        // ---- a basin filled on one side only: how often the liquid swings over to the other side by more than half a cube, and
        // how long until the two sides stay level within half a cube
        if (Part("rock"))
        {
            const int W = 40, Step = 50, X = 200;
            Floor();
            for (int i = 0; i < FlowLiquids.Length; i++)
            {
                int x = X + i * Step;
                Fill(x - 2, -4, W + 4, 4, Mat.Stone); Fill(x - 2, 0, 2, 40, Mat.Stone); Fill(x + W, 0, 2, 40, Mat.Stone);
                Fill(x + W / 2, 0, 1, 20, Mat.Stone);
                Fill(x, 0, W / 2, 16, FlowLiquids[i].mat);
            }
            LookAt(new Vector2(X + 3.5f * Step, Y + 15) * C, 2.3f);
            yield return Ticks(3f);
            for (int i = 0; i < FlowLiquids.Length; i++) Fill(X + i * Step + W / 2, 0, 1, 20, 0);
            double from = GameClock.Exact;
            int n = FlowLiquids.Length;
            var swings = new int[n]; var side = new int[n]; var level = new float[n];
            for (int i = 0; i < n; i++) side[i] = 1;
            bool shown = false;
            while (GameClock.Exact < from + 14.0)
            {
                float t = (float)(GameClock.Exact - from);
                yield return Parts(p => now = p);
                for (int i = 0; i < n; i++)
                {
                    float a = In(X + i * Step, 0, 10, 40).Count(), b = In(X + i * Step + W - 10, 0, 10, 40).Count();
                    float d = (a - b) / FluidSim.PartPerCube / 10f;
                    if (Mathf.Abs(d) > 0.5f) level[i] = t;
                    if (d * side[i] < -0.5f) { side[i] = -side[i]; swings[i]++; }
                }
                yield return Ticks(0.05f);
                if (!shown && t > 1.2f) { shown = true; Shot("rock"); yield return Ticks(0.1f); }
            }
            for (int i = 0; i < n; i++) Note($"{FlowLiquids[i].name}.rock={swings[i]}x/{F(level[i])}s");
        }
        Note("done");
    }
}
