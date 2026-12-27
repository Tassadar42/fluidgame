using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest of the communicating vessels (-vesseltest): levels, a tower with detours and a fountain, a tap closed by a sensor,
/// a pump as a check valve, taps with filters at a tee, a siphon, vessels of plain walls. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool vesselTest;
    string vesselLog = "";

    IEnumerator Parts(System.Action<FluidSim.ParticleGpu[]> got)
    {
        FluidSim.ParticleGpu[] all = null;
        sim.ReadParticles(p => all = p);
        while (all == null) yield return null;
        got(all);
    }

    IEnumerator VesselRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        ups.OpenAll();
        build.Free = true;
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int cx, int cy, int w, int h, int mat) => sim.FillRect(new RectInt((x + cx) * C, (y + cy) * C, w * C, h * C), mat);
        void Box(int cx, int cy, int w, int h, int rows = 0, int liquid = Mat.Water)
        {
            Fill(cx, cy, w, 1, Mat.Stone); Fill(cx, cy, 1, h, Mat.Stone); Fill(cx + w - 1, cy, 1, h, Mat.Stone);
            if (rows > 0) Fill(cx + 1, cy + 1, w - 2, rows, liquid);
        }
        Vector2Int P(int px, int py) => new Vector2Int(x + px, y + py);
        void Way(params int[] at) { for (int i = 0; i + 3 < at.Length; i += 2) build.PlacePipe(P(at[i], at[i + 1]), P(at[i + 2], at[i + 3]), Mat.Copper); }
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"vessel_{name}.png"));
        FluidSim.ParticleGpu[] now = null;
        IEnumerable<FluidSim.ParticleGpu> In(int cx, int cy, int w, int h) => now.Where(q => q.pos.x >= (x + cx) * C && q.pos.x < (x + cx + w) * C && q.pos.y >= (y + cy) * C && q.pos.y < (y + cy + h) * C);
        float Rows(int cx, int cy, int w, int h) => In(cx, cy, w, h).Count() / FluidSim.PartPerCube / w;      // how deep it stands
        float Cubes(int cx, int cy, int w, int h, int mat) => In(cx, cy, w, h).Count(q => q.mat == mat) / FluidSim.PartPerCube;
        PipeSystem.Pipe At(int cx, int cy) => pipes.PipeOver(P(cx, cy));
        string Go(PipeSystem.Pipe p) => (p.moved * p.way / FluidSim.PartPerCube).ToString("0.0");
        Fill(-170, -40, 340, 40, Mat.Stone);
        DevSee(x, y + 28, 2.35f);
        yield return null;

        // levels: two tanks over a pipe under the ground
        Box(-160, 0, 20, 20, 14); Box(-134, 0, 12, 20);
        Way(-150, 2, -150, -10, -128, -10, -128, 2);
        // the tower: down under the ground, up again, down to a fountain; a standing pipe higher than the tower
        Box(-110, 60, 40, 16, 12);
        Box(-46, 0, 34, 12);
        Way(-78, 62, -78, -20, -60, -20, -60, 40, -40, 40, -40, -5, -28, -5, -28, 5);
        Way(-60, 40, -60, 100);
        // the pump and its tower
        Box(0, 0, 20, 14, 11); Box(0, 50, 20, 14);
        Way(10, 2, 10, 53);
        build.PlacePump(P(10, 10));
        // what comes mixed is parted at a tee by two taps
        Box(40, 40, 20, 18, 7); Fill(41, 49, 18, 7, Mat.Oil);
        Box(32, 0, 16, 18); Box(54, 0, 16, 18);
        Way(50, 42, 50, 30, 40, 30, 40, 5);
        Way(50, 30, 62, 30, 62, 5);
        build.PlaceTap(P(45, 30), 1ul << Mat.Water, false);
        build.PlaceTap(P(56, 30), 1ul << Mat.Oil, false);
        // over a hill: runs once a pump has filled it
        Box(82, 20, 16, 14, 11); Box(104, 0, 16, 20);
        Way(90, 22, 90, 38, 112, 38, 112, 12);
        // vessels of plain walls
        Fill(130, 0, 1, 20, Mat.Stone); Fill(160, 0, 1, 20, Mat.Stone); Fill(142, 3, 2, 17, Mat.Stone); Fill(131, 0, 11, 15, Mat.Water);
        yield return Ticks(1f);
        var siphon = At(100, 38);
        yield return Ticks(9f);
        vesselLog = $"siphon0={Go(siphon)}";
        build.PlacePump(P(90, 28));
        Shot("start");
        yield return Ticks(24f);
        yield return Parts(p => now = p);
        float jet = In(-46, 5, 34, 80).Select(q => q.pos.y / C - y).DefaultIfEmpty(0f).Max();
        var stand = At(-60, 90);
        vesselLog += $" | tower={y + 61 + Rows(-109, 61, 38, 15) - y:0.0} head={pipes.HeadAt(P(-28, 5)) - y:0.0} stands={(stand.slugs.Count > 0 ? Mathf.Max(stand.a.y, stand.b.y) - y - (stand.b.y > stand.a.y ? stand.Len - stand.slugs.Max(s => s.head) : 0f) : 0f):0.0} jet={jet:0.0} flow={Go(At(-28, 0))} in={pipes.Nodes[P(-78, 62)].head - y:0.0}/{pipes.Nodes[P(-78, 62)].give:0.00}/{pipes.Nodes[P(-78, 62)].hold.Total}";
        DevSee(x - 45, y + 32, 4.4f);
        yield return Ticks(0.2f);
        Shot("fountain");
        yield return Ticks(1f);
        DevSee(x, y + 28, 2.35f);

        // a sensor in the basin closes the way to the fountain
        build.PlaceTap(P(-50, 40), PipeSystem.AllLiquids, false);
        var tap = pipes.TapAt((Vector2)P(-50, 40) * C);
        var eye = signals.Add(P(-52, 8), DeviceKind.Matter, null);
        eye.set.mask = 1ul << Mat.Water; eye.set.side = 1; eye.set.at = 1f; eye.set.gap = 0f;
        eye.set.eye = P(-43, 4) - eye.Mid;
        var wire = signals.Connect(eye, (Vector2)P(-50, 40) * C);
        vesselLog += $" | sensor={(wire != null ? 1 : 0)}{(tap != null ? 1 : 0)}";
        yield return Ticks(16f);
        // no current: the pump keeps what is up there, the siphon goes on by itself
        yield return Parts(p => now = p);
        float up0 = Rows(1, 51, 18, 13), lift = pipes.Pumps[0].Wants, siphoned = Rows(105, 1, 14, 19);
        build.Free = false;
        yield return Ticks(12f);
        yield return Parts(p => now = p);
        float up1 = Rows(1, 51, 18, 13);
        vesselLog += $" shut={tap.Closed} basin={Rows(-45, 1, 32, 11):0.0} after={Go(At(-28, 0))} | pump={up0:0.0}->{up1:0.0} {lift:0}W back={Go(At(10, 30))} | siphon={siphoned:0.0}->{Rows(105, 1, 14, 19):0.0}";
        Shot("dark");
        yield return Ticks(14f);
        yield return Parts(p => now = p);
        vesselLog += $" | levels={Rows(-159, 1, 18, 19):0.0}/{Rows(-133, 1, 10, 19):0.0} walls={Rows(131, 0, 11, 20):0.0}/{Rows(144, 0, 16, 20):0.0}"
            + $" | parted water={Cubes(33, 1, 14, 17, Mat.Water):0}+{Cubes(33, 1, 14, 17, Mat.Oil):0} oil={Cubes(55, 1, 14, 17, Mat.Oil):0}+{Cubes(55, 1, 14, 17, Mat.Water):0} left={Cubes(41, 41, 18, 17, Mat.Water):0}/{Cubes(41, 41, 18, 17, Mat.Oil):0}"
            + $" | sum={pipes.Taken - pipes.Given - pipes.InPipes - pipes.Leaving}";
        Shot("end");
        // by hand, and back
        signals.Remove(eye);
        yield return Ticks(1f);
        bool open = !tap.Closed;
        yield return Ticks(3f);
        string again = Go(At(-28, 0));
        tap.hand = true;
        yield return Ticks(8f);
        vesselLog += $" hand={open} {again}->{Go(At(-28, 0))}";
        pipes.Selected = At(-28, 0);
        DevSee(x - 45, y + 32, 4.4f);
        yield return Ticks(0.3f);
        Shot("panel");
        yield return Ticks(0.3f);
        pipes.SelectedTap = pipes.Taps.First(t => t.mask != PipeSystem.AllLiquids);
        DevSee(x + 50, y + 28, 5f);
        yield return Ticks(0.3f);
        Shot("tap");
        yield return Ticks(0.3f);
        vesselLog += " done";
    }
}
