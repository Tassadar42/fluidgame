using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// -springtest (-autotest 70 -fast -showui -hidedebug): the spring of the lake nearest to the middle. The lake is emptied;
/// the spring gives water, stops under sand and under stone, runs again when it is dug free, and dries up on a piece cut
/// out of the ground. It gives twenty times as much as in the game. Numbers: README.md.
public partial class SandboxApp
{
    bool springTest;
    string springLog = "";

    IEnumerator SpringRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(3f);
        if (springs.List.Count == 0) { springLog = "no springs"; yield break; }
        var cfg = WorldConfig.Current.springs;
        float usual = cfg.rate;
        var s = springs.List.OrderBy(q => Mathf.Abs(q.at.x - FluidSim.CubesW / 2)).First();
        var lake = ScenePresets.World.LakeList.First(l => s.at.x >= l.x0 && s.at.x <= l.x1);
        void Say(string x) => springLog += x + " ";
        int Water() => sim.MatCount[Mat.Water];
        LookAt(new Vector2(s.at.x, (lake.level + lake.bed) * 0.5f + 4) * C, 3f);
        yield return Ticks(2f);
        ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "spring_lake.png"));
        // full: nothing comes; water in all lakes of the world, particles
        Say($"springs={springs.List.Count} water={Water()} full={(s.full ? 1 : 0)} given={s.given}");
        for (int x = lake.x0; x <= lake.x1; x += 3)
            for (int y = lake.level + 1; y > s.at.y + 6; y -= 4) sim.Collect(new Vector2(x, y) * C, 5f * C);
        yield return Ticks(3f);
        cfg.rate = usual * 20f;
        IEnumerator Gives(string name)
        {
            yield return Ticks(3f);
            int from = s.given;
            yield return Ticks(4f);
            Say($"{name}={(s.given - from) / 4f / FluidSim.PartPerCube:0.0}");
        }
        yield return Gives("runs");
        LookAt(new Vector2(s.at.x + 1, s.at.y + 4) * C, 14f);
        yield return Ticks(0.5f);
        ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "spring_near.png"));
        yield return null;
        var over = new RectInt((s.at.x - 3) * C, (s.at.y + 2) * C, 8 * C, 3 * C);
        sim.FillRect(over, Mat.Sand, true);
        yield return Gives("sand");
        sim.FillRect(over, 0);
        yield return Gives("dug");
        sim.FillRect(new RectInt(s.at.x * C, (s.at.y + 2) * C, 2 * C, C), Mat.Stone);
        yield return Gives("stone");
        sim.FillRect(over, 0);
        yield return Gives("again");
        // cut out: a piece of 20 x 8 cubes is left
        int left = s.at.x - 10, low = s.at.y - 7;
        sim.FillRect(new RectInt((left - 3) * C, (low - 3) * C, 3 * C, 40 * C), 0);
        sim.FillRect(new RectInt((left + 20) * C, (low - 3) * C, 3 * C, 40 * C), 0);
        sim.FillRect(new RectInt((left - 3) * C, (low - 3) * C, 26 * C, 3 * C), 0);
        s.nextGround = 0f;
        yield return Gives("cut");
        Say($"rooted={(s.rooted ? 1 : 0)}");
        sim.FillRect(new RectInt((left + 5) * C, (low - 4) * C, 6 * C, 4 * C), Mat.Stone);
        s.nextGround = 0f;
        yield return Gives("held");
        cfg.rate = usual;
        ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "spring_cut.png"));
        Say("done");
        autotestSeconds = Mathf.Min(autotestSeconds, Time.timeSinceLevelLoad + 2f);
    }
}
