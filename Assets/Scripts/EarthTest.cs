using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// -earthtest (-autotest 110 -fast -showui -hidedebug): the loose ground of the world. A new world has to stand still, for
/// several seeds; a shaft without supports caves in at its sides; a tree stands on loose ground and falls when it is cut.
/// Numbers: README.md.
public partial class SandboxApp
{
    bool earthTest;
    string earthLog = "";

    IEnumerator EarthRun()
    {
        const int C = FluidSim.Cube, W = FluidSim.CubesW, H = FluidSim.CubesH;
        void Say(string s) => earthLog += s + " ";
        IEnumerator Shot(string name) { yield return Ticks(0.3f); ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"earth_{name}.png")); yield return null; yield return null; }
        engine = false;
        // what is not where it was made; the crowns of the trees and the lakes are left out
        foreach (int seed in new[] { 1234, 7, 991 })
        {
            ScenePresets.Seed = seed;
            ScenePresets.Renew();
            NewWorld();
            int steep = Enumerable.Range(1, W - 1).Max(x => Mathf.Abs(ScenePresets.World.top[x] - ScenePresets.World.top[x - 1]));
            yield return Ticks(8f);
            uint[] now = null;
            sim.ReadRows(0, H, (m, f) => now = m);
            while (now == null) yield return null;
            var was = ScenePresets.World.mats;
            int moved = 0, ground = 0, x0 = -1, y0 = 0;
            for (int i = 0; i < was.Length; i++)
            {
                bool a = MaterialDB.IsGround((int)was[i]), b = MaterialDB.IsGround((int)now[i]);
                if (a) ground++;
                if (a == b) continue;
                if (moved++ == 0) { x0 = i % W; y0 = i / W; }
            }
            Say($"seed{seed}=moved{moved}/{ground / 1000}k,steep{steep}" + (moved > 0 ? $"@{x0}:{y0}" : ""));
        }
        // a bare shaft in the flat ground, with a drill over it
        int mid = (ScenePresets.Origin.x + ScenePresets.SceneW / 2) / C, y = GroundY;
        build.Free = true;
        build.PlaceDrill(new Vector2Int(mid, y), Mat.Copper);
        LookAt(new Vector2(mid + 2, y - 4) * C, 7f);
        yield return Shot("before");
        var bowl = new RectInt(mid + 1, y + DrillSystem.Floor + 1, 4, DrillSystem.BowlH);
        int mined = 0;
        for (int k = 0; k < 120; k++)
        {
            sim.ClearLoose(bowl.x, bowl.y, bowl.width, bowl.height, ulong.MaxValue, c => mined += c.Sum(), () => { });
            yield return Ticks(0.5f);
        }
        yield return Shot("shaft");
        var top = new int[60];
        uint[] pit = null;
        sim.ReadBlock(mid - 28, y - 40, 60, 40, (m, f) => pit = m);
        while (pit == null) yield return null;
        for (int x = 0; x < 60; x++) while (top[x] < 40 && pit[(39 - top[x]) * 60 + x] == 0) top[x]++;
        Say($"mined={mined} shaft={top.Max()} wide={top.Count(d => d > 0)}");
        // a tree of the world: a bite out of its crown leaves it standing, a cut at the root does not
        var tree = HomeTree();
        LookAt(new Vector2(tree.x, tree.y + 10) * C, 7f);
        tools.LastFelled = 0;
        for (int k = 0; k < 8; k++) { tools.Current = PlayerTools.Tool.Mine; tools.TestClick(new Vector2(tree.x + 1.5f, tree.y + 12) * C); yield return Ticks(0.25f); }
        yield return Ticks(0.5f);
        yield return Shot("tree");
        uint[] trunk = null;
        sim.ReadBlock(tree.x, tree.y, 2, 6, (m, f) => trunk = m);
        while (trunk == null) yield return null;
        Say($"trunk={trunk.Count(m => m == Mat.Wood)}/12");
        for (int k = 0; k < 8; k++) { tools.TestClick(new Vector2(tree.x + 0.5f, tree.y + 2.5f) * C); yield return Ticks(0.25f); }
        yield return Ticks(1f);
        Say($"felled={tools.LastFelled}");
        yield return Shot("felled");
        Say("done");
    }
}
