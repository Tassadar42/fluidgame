using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest of how far heat gets (-heattest): wood at different distances from something hot and from a fire, in the open
/// and in a closed room, and walls that keep heat in. All set-ups stand side by side at once. Numbers: README.md.
public partial class SandboxApp
{
    bool heatTest;
    string heatLog = "";

    IEnumerator HeatRun()
    {
        const int C = FluidSim.Cube, X = 400, Y = 700, Step = 60, Row = 50;
        const float Hot = 1300f, Seconds = 45f;
        Vector2 At(float x, float y) => new Vector2(X + x, Y + y) * C;
        void Fill(int x, int y, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt((X + x) * C, (Y + y) * C, w * C, h * C), mat, natural);
        yield return new WaitForSeconds(1f);
        ClearMachines(); sim.Clear();

        // rows: a hot block in the open, the same in a room, a wood fire in the open; a pair of planks stands `gap` cubes away
        int[] gaps = { 1, 2, 3, 4, 6, 8, 11, 15 };
        string[] rows = { "block", "room", "fire", "over" };
        for (int r = 0; r < rows.Length; r++)
            for (int i = 0; i < gaps.Length; i++)
            {
                int x = i * Step, y = r * Row;
                Fill(x - 5, y - 4, 40, 4, Mat.Stone);
                if (rows[r] == "room") { Fill(x - 5, y, 2, 14, Mat.Stone); Fill(x + 33, y, 2, 14, Mat.Stone); Fill(x - 5, y + 14, 40, 2, Mat.Stone); }
                if (rows[r] == "over") Fill(x + 1, y + 6 + gaps[i], 4, 1, Mat.Wood);
                else Fill(x + 6 + gaps[i], y, 1, 5, Mat.Wood);
                Fill(x, y, 6, rows[r] == "fire" ? 4 : 6, rows[r] == "fire" ? Mat.Logs : Mat.Steel);
            }
        // walls four cubes thick, one side kept at 1300 degrees; the far side is what counts
        int[] walls = { Mat.Stone, Mat.Basalt, Mat.Metal, Mat.Wood };
        int wallX = gaps.Length * Step;
        // 1300 would melt basalt (1150) where it is touched: its test is held at 1000 like the others
        for (int i = 0; i < 3; i++) { Fill(wallX + i * 40, 0, 6, 6, Mat.Steel); Fill(wallX + i * 40 + 6, 0, 4, 6, walls[i]); }
        LookAt(At(110, 85), 5f);
        yield return new WaitForSeconds(0.3f);

        var air = new float[3]; var back = new float[3];
        for (float end = Time.time + Seconds; Time.time < end;)
        {
            float t = Seconds - (end - Time.time);
            for (int i = 0; i < gaps.Length; i++)
            {
                foreach (int r in new[] { 0, 1, 3 }) sim.Ignite(At(i * Step + 3, r * Row + 3), 1.9f * C, Hot, 20000f);
                if (t < 1f) sim.Ignite(At(i * Step + 3, 2 * Row + 2), 1.5f * C, 600f, 20000f);
            }
            for (int i = 0; i < 3; i++) sim.Ignite(At(wallX + i * 40 + 3, 3), 1.9f * C, 1000f, 20000f);
            yield return null;
        }
        for (int i = 0; i < 3; i++)
        {
            int k = i;
            sim.ReadCellTemp((X + wallX + i * 40 + 9) * C, (Y + 3) * C, v => back[k] = v);
            sim.ReadCellTemp((X + 5 * Step + 6 + new[] { 1, 3, 6 }[i]) * C, (Y + 3) * C, v => air[k] = v);
        }
        ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "heat.png"));
        // burnt or burning: some of the wood is gone, or it is hotter than what lights it
        var burnt = new string[rows.Length];
        for (int r = 0; r < rows.Length; r++)
        {
            var hit = new bool[gaps.Length]; int left = gaps.Length;
            for (int i = 0; i < gaps.Length; i++)
            {
                int k = i, r0 = r, cx = X + i * Step + (rows[r] == "over" ? 1 : 6 + gaps[i]), cy = Y + r * Row + (rows[r] == "over" ? 6 + gaps[i] : 0);
                int w = rows[r] == "over" ? 4 : 1, h = rows[r] == "over" ? 1 : 5, n = 0, got = 0; float max = 0;
                for (int e = 0; e < w * h; e++) sim.ReadCellTemp((cx + e % w) * C, (cy + e / w) * C, v => max = Mathf.Max(max, v));
                sim.ReadCubes(cx, cy, w, h, (_, row) => { n += row.Count(m => m == Mat.Wood); if (++got == h) { hit[k] = n < w * h || max > 300f; left--; } });
            }
            while (left > 0) yield return null;
            burnt[r] = $"{rows[r]}=" + string.Join("/", gaps.Where((g, i) => hit[i]).Select(g => g.ToString()).DefaultIfEmpty("-"));
        }
        heatLog = string.Join(" ", burnt) + $" air={air[0]:0}/{air[1]:0}/{air[2]:0} behind=stone:{back[0]:0}/basalt:{back[1]:0}/iron:{back[2]:0} done";
        autotestSeconds = Mathf.Min(autotestSeconds, Time.timeSinceLevelLoad + 2f);
    }
}
