using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;

/// -leaktest (-autotest 120 -untildone -fast -showui -hidedebug): water boils in closed chambers with walls one cube thick, each
/// inside a wider box: straight walls, walls of cubes that touch only by their corners, a wheel close to the walls, coal
/// thrown about. No steam may get out of a chamber and no water may vanish. Numbers: README.md.
public partial class SandboxApp
{
    bool leakTest;
    string leakLog = "";

    /// -steammap [x y zoom [w h]] with -load: looks at that cube and tells where the steam of a saved world is, blocks of 16 x 16 cubes with the most of it (cubes: particles).
    IEnumerator SteamMap()
    {
        while (saves.Loading || Time.frameCount < 200) yield return null;
        var args = System.Environment.GetCommandLineArgs();
        int a = System.Array.IndexOf(args, "-steammap");
        if (a + 3 < args.Length && int.TryParse(args[a + 1], out int cx) && int.TryParse(args[a + 2], out int cy))
            LookAt(new Vector2(cx, cy) * FluidSim.Cube, float.Parse(args[a + 3], CultureInfo.InvariantCulture));
        for (; ; )
        {
            FluidSim.ParticleGpu[] parts = null;
            yield return Parts(p => parts = p);
            var n = new System.Collections.Generic.Dictionary<Vector2Int, int>();
            foreach (var p in parts) if (p.mat == Mat.Steam) { var b = new Vector2Int((int)p.pos.x / 32 * 16, (int)p.pos.y / 32 * 16); n[b] = (n.TryGetValue(b, out int v) ? v : 0) + 1; }
            float all = 0f;
            if (a + 5 < args.Length && float.TryParse(args[a + 4], out float rw) && float.TryParse(args[a + 5], out float rh))
                foreach (var p in parts)
                    if ((p.mat == Mat.Water || p.mat == Mat.Steam) && Mathf.Abs(p.pos.x / FluidSim.Cube - int.Parse(args[a + 1])) < rw * 0.5f && Mathf.Abs(p.pos.y / FluidSim.Cube - int.Parse(args[a + 2])) < rh * 0.5f)
                        all += (p.mat == Mat.Steam ? 1f / MaterialDB.GasExpansion : 1f) / FluidSim.PartPerCube;
            leakLog = $"cubes of water {all:0.0} " + string.Join(" ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Take(System.Linq.Enumerable.OrderBy(n, k => -k.Value), 14), k => $"{k.Key.x},{k.Key.y}:{k.Value}"));
            yield return Ticks(2f);
        }
    }

    IEnumerator LeakRun()
    {
        const int C = FluidSim.Cube, R = 14, Step = 44;
        string[] names = { "straight", "corners", "wheel", "coal" };
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = FluidSim.CubesW / 2 - Step * 3 / 2, y = GroundY + 40;
        void Fill(int cx, int cy, int w, int h, int mat) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        int X(int k) => x + k * Step;
        for (int k = 0; k < names.Length; k++)
        {
            Fill(X(k) - 21, y - 21, 43, 43, Mat.Stone); Fill(X(k) - 18, y - 18, 37, 37, 0);
            if (k == 1)
                for (int i = 0; i <= R; i++) { Fill(X(k) - i, y - R + i, 1, 1, Mat.Stone); Fill(X(k) + i, y - R + i, 1, 1, Mat.Stone); Fill(X(k) - i, y + R - i, 1, 1, Mat.Stone); Fill(X(k) + i, y + R - i, 1, 1, Mat.Stone); }
            else { Fill(X(k) - 10, y - 10, 21, 21, Mat.Stone); Fill(X(k) - 9, y - 9, 19, 19, 0); }
            yield return null;
        }
        sim.Wheels.Add(new Vector2(X(2) + 0.5f, y + 1.5f) * C, 7.5f * C, 6, Mat.Stone);
        yield return Ticks(0.3f);
        for (int k = 0; k < names.Length; k++) Fill(X(k) - 3, y - (k == 1 ? 9 : 9), 7, 6, Mat.Water);
        LookAt(new Vector2(X(1) + Step / 2, y) * C, 5.2f);
        yield return Ticks(1f);
        bool Inside(int k, Vector2 p)
        {
            float dx = Mathf.Abs(p.x / C - X(k) - 0.5f), dy = Mathf.Abs(p.y / C - y - 0.5f);
            return k == 1 ? dx + dy < R + 0.5f : dx < 10.5f && dy < 10.5f;
        }
        float[] first = new float[names.Length], here = new float[names.Length], away = new float[names.Length];
        IEnumerator Weigh()
        {
            FluidSim.ParticleGpu[] parts = null;
            yield return Parts(p => parts = p);
            System.Array.Clear(here, 0, here.Length); System.Array.Clear(away, 0, away.Length);
            foreach (var p in parts)
            {
                if (p.mat != Mat.Water && p.mat != Mat.Steam) continue;
                int k = Mathf.Clamp(Mathf.RoundToInt((p.pos.x / C - x) / Step), 0, names.Length - 1);
                float n = (p.mat == Mat.Steam ? 1f / MaterialDB.GasExpansion : 1f) / FluidSim.PartPerCube;
                if (Inside(k, p.pos)) here[k] += n; else away[k] += n;
            }
        }
        yield return Weigh();
        System.Array.Copy(here, first, first.Length);
        for (int i = 0; i < 200; i++)
        {
            for (int k = 0; k < names.Length; k++) sim.Heat(new Vector2(X(k) + 0.5f, y + 0.5f) * C, 13f * C, 900f);      // 15 degrees more
            if (i % 10 == 0) Fill(X(3) - 6 + i / 10 % 13, y + 6, 1, 1, Mat.CoalLump);
            yield return Ticks(0.2f);
            if (i == 100) ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "leak_mid.png"));
        }
        yield return Weigh();
        string F(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);
        for (int k = 0; k < names.Length; k++) leakLog += $"{names[k]}={F(first[k])}->{F(here[k])} out={F(away[k])} lost={F(first[k] - here[k] - away[k])}; ";
        leakLog += "done";
        ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "leak_end.png"));
        yield return Ticks(1.2f);
        quitFrames = 3;
    }
}
