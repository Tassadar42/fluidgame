using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest of the metals (-metaltest): melting points, a rich vein that does not melt, set melt broken with the
/// pick. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool metalTest, metalStarted;
    string metalNote = "";

    void MetalTest(float t)
    {
        if (metalStarted || t < 1f) return;
        metalStarted = true;
        StartCoroutine(MetalSteps());
    }

    IEnumerator MetalSteps()
    {
        const int C = FluidSim.Cube, X = 600, Y = 700;
        Vector2 At(float x, float y) => new Vector2(X + x, Y + y) * C;
        void Fill(int x, int y, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt((X + x) * C, (Y + y) * C, w * C, h * C), mat, natural);
        void Box(int x, int w, int h) { Fill(x - 2, 0, 2, h, Mat.Stone); Fill(x + w, 0, 2, h, Mat.Stone); }
        void Floor() { ClearMachines(); sim.Clear(); Fill(-10, -6, 190, 6, Mat.Stone); }
        void Note(string s) => metalNote += (metalNote == "" ? "" : " ") + s;
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"metal_{name}.png"));
        int Count(int mat) => sim.MatCount[mat];
        var settle = new WaitForSeconds(1f);        // the counts come a few frames late

        // ---- a block of everything a metal or glass is found as, held just below its melting point, then just above
        int[] blocks = { Mat.Copper, Mat.CopperOre, Mat.CopperIngot, Mat.Metal, Mat.IronVein, Mat.IronOre, Mat.IronIngot, Mat.GlassMix, Mat.Glass, Mat.GlassIngot };
        Floor();
        LookAt(At(62, 10), 5f);
        for (int i = 0; i < blocks.Length; i++) { Box(i * 10, 4, 6); Fill(i * 10, 0, 4, 4, blocks[i], true); }
        yield return settle;
        foreach (int off in new[] { -12, 12 })
        {
            for (float end = Time.time + 2f; Time.time < end;)
            {
                for (int i = 0; i < blocks.Length; i++) sim.Ignite(At(i * 10 + 2, 2), 3.5f * C, sim.MatTable[blocks[i]].hotT + off, 20000f);
                yield return null;
            }
            Note($"melt{off:+0;-0}=" + string.Join("/", blocks.Select(m => Count(m))));
            Shot(off < 0 ? "below" : "above");
            yield return null;
        }

        // ---- a rich vein next to plain copper, both at 2900 C
        Floor();
        sim.BuildShape(X, Y, 4, 0xFFFF, Mat.Copper, (int)FluidSim.FlagRich);
        Fill(20, 0, 4, 4, Mat.Copper, true);
        for (float end = Time.time + 3f; Time.time < end;)
        {
            sim.Ignite(At(2, 2), 3.5f * C, 2900f, 20000f); sim.Ignite(At(22, 2), 3.5f * C, 2900f, 20000f);
            yield return null;
        }
        Note($"rich={Count(Mat.Copper)}");

        // ---- melt sets in a box and is broken with the pick; what the player built is not
        int[] melts = { Mat.MoltenMetal, Mat.MoltenCopper, Mat.MoltenGold };
        Floor();
        LookAt(At(30, 6), 9f);
        for (int i = 0; i < melts.Length; i++) { Box(i * 14, 5, 6); Fill(i * 14, 0, 5, 4, melts[i]); }
        Fill(60, 0, 3, 3, Mat.Metal);
        yield return settle;
        for (float end = Time.time + 20f; Time.time < end && melts.Any(m => Count(m) > 0);)
        {
            for (int i = 0; i < melts.Length; i++) sim.Heat(At(i * 14 + 2.5f, 3), 5f * C, -4000f);
            yield return null;
        }
        yield return settle;
        Shot("set");
        yield return null;
        tools.Select(PlayerTools.Tool.Mine);
        for (int i = 0; i < melts.Length; i++)
        {
            int set = sim.MatTable[melts[i]].coldTo, loose = MaterialDB.LooseOf[set], before = Count(set);
            for (int k = 0; k < MaterialDB.MineHits[set]; k++) { tools.TestClick(At(i * 14 + 2.5f, 1.5f)); yield return new WaitForSeconds(0.3f); }
            yield return settle;
            Note($"{(i == 0 ? "iron" : i == 1 ? "copper" : "gold")}={before}->{Count(set)}+{Count(loose)}");
        }
        int built = Count(Mat.Metal);
        for (int k = 0; k < 13; k++) { tools.TestClick(At(61.5f, 1.5f)); yield return new WaitForSeconds(0.3f); }
        yield return settle;
        Note($"built={built}->{Count(Mat.Metal)}");
        Shot("mined");
        yield return null;
        tools.Select(PlayerTools.Tool.None);

        Note("done");
    }
}
