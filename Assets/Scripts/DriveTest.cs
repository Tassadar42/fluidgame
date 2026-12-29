using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest -drivetest: a drive with a rod against walls, heaps and liquids, told by a lever and by a number, as an electrode.
/// What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool driveTest;
    string driveLog = "";

    IEnumerator DriveRun()
    {
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY, n = 0;
        void Say(string s) { driveLog += (driveLog == "" ? "" : " ") + s; Debug.Log("drive " + s); }
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"drive_{name}.png"));
        string At(Machine m) => m.drive.ext + (m.drive.why == Drive.Why.Solid ? "!" : m.drive.why == Drive.Why.Full ? "?" : "");
        DevFill(x - 200, y - 6, 400, 6, Mat.Stone);
        yield return null;
        // dir: 0 down, 1 left, 2 up, 3 right; its rod stands right before it
        Machine Put(int cx, int cy, int dir, int len, int mat = Mat.Metal) => machines.Add(MachineKind.Drive, new Vector2Int(cx, cy), MachineSystem.DriveTurn(dir, len), mat);
        void Box(int cx, int w, int h) { DevFill(cx - 1, y, 1, h, Mat.Stone); DevFill(cx + w, y, 1, h, Mat.Stone); }
        IEnumerator Count(int cx, int cy, int w, int h, int mat, string name) { yield return CountIn(DevAt(cx, cy, w, h), (c, f) => c == mat, k => n = k); Say($"{name}={n}"); }

        // 1: a graphite rod into a wide heap of sand: it parts and rises. 2: into a shaft as wide as the rod: no way. 3: at a wall
        Box(x - 110, 16, 26); DevFill(x - 110, y, 16, 8, Mat.Sand);
        var heap = Put(x - 104, y + 28, 0, 24); DevFill(x - 104, y + 16, 4, 12, Mat.GraphiteRod);
        Box(x - 84, 4, 20); DevFill(x - 84, y, 4, 6, Mat.Sand);
        var tight = Put(x - 84, y + 24, 0, 24); DevFill(x - 84, y + 14, 4, 10, Mat.GraphiteRod);
        var wall = Put(x - 74, y + 2, 3, 32); DevFill(x - 70, y + 3, 3, 2, Mat.Steel); DevFill(x - 55, y, 1, 12, Mat.Stone);
        // 4: down into an open tank, 5: into a closed one that is full, 6: into a closed one with air under its lid
        Machine Tanked(int cx, int deep, bool lid)
        {
            Box(cx, 14, 16); DevFill(cx, y, 14, deep, Mat.Water);
            if (lid) { DevFill(cx, y + 15, 5, 1, Mat.Stone); DevFill(cx + 9, y + 15, 5, 1, Mat.Stone); }
            var m = Put(cx + 5, y + 28, 0, 12);
            DevFill(cx + 5, y + 12, 4, 16, Mat.GraphiteRod);
            return m;
        }
        Machine open = Tanked(x - 44, 9, false), full = Tanked(x - 22, 15, true), airy = Tanked(x, 8, true);
        // 7: a press: a wide plate two cubes thick lifts gravel; only the four lanes before the plate go along
        var lift = Put(x + 30, y, 2, 10); DevFill(x + 30, y + 4, 4, 2, Mat.Steel); DevFill(x + 29, y + 4, 1, 20, Mat.Stone); DevFill(x + 34, y + 4, 1, 20, Mat.Stone); DevFill(x + 30, y + 6, 4, 4, Mat.Gravel);
        // 8: a thin rod, two lanes, along the ground into gravel; 9: no load at all
        var thin = Put(x + 46, y, 3, 14); DevFill(x + 50, y, 6, 2, Mat.Copper); DevFill(x + 58, y, 6, 4, Mat.Gravel);
        var bare = Put(x + 90, y + 10, 1, 7);
        DevSee(x - 40, y + 14, 5f);
        yield return Ticks(2.5f);
        Say("loads=" + string.Join(",", new[] { heap, tight, wall, open, full, airy, lift, thin, bare }.Select(m => m.drive.Load)));
        yield return Count(x - 110, y, 16, 26, Mat.Sand, "sand");
        int water = 0;
        sim.CountLiquid(new RectInt(x - 46, y - 1, 64, 34), k => water = k);
        machines.Selected = heap;
        yield return Ticks(0.2f);
        yield return null; Shot("start"); yield return null;
        foreach (var m in new[] { heap, tight, wall, open, full, airy, lift, thin, bare }) m.drive.want = 99;
        yield return Ticks(1f);
        Say($"speed={bare.drive.ext}");
        yield return Ticks(9f);
        Say("out=" + string.Join(",", new[] { heap, tight, wall, open, full, airy, lift, thin, bare }.Select(At)));
        yield return null; Shot("out"); yield return null;
        DevSee(x + 50, y + 14, 6f); machines.Selected = thin;
        yield return Ticks(0.2f);
        yield return null; Shot("out2"); yield return null;
        machines.Selected = null;
        yield return Count(x - 110, y, 16, 34, Mat.Sand, "sand");
        yield return Count(x - 112, y, 160, 60, Mat.GraphiteRod, "rods");
        yield return Count(x + 30, y + 12, 4, 14, Mat.Gravel, "lifted");
        yield return Count(x + 40, y, 60, 14, Mat.Gravel, "gravel");
        int then = 0;
        sim.CountLiquid(new RectInt(x - 46, y - 1, 64, 34), k => then = k);
        yield return Ticks(0.3f);
        Say($"water={water}->{then}");

        // back again: everything stands where it did
        foreach (var m in machines.List) if (m.drive != null) m.drive.want = 0;
        yield return Ticks(9f);
        Say("back=" + string.Join(",", machines.List.Where(m => m.drive != null).Select(At)));
        yield return Count(x - 104, y + 16, 4, 12, Mat.GraphiteRod, "rod");
        yield return Count(x - 200, y, 400, 60, Mat.Metal, "steel cases");

        // a lever: all the way; a number: so many cubes; the wire turned round: the rest
        var lever = signals.Add(new Vector2Int(x + 90, y + 24), DeviceKind.Lever, null);
        var link = signals.Connect(lever, bare.WorldRect.center);
        signals.Flip(lever);
        yield return Ticks(2.5f);
        Say($"lever={bare.drive.ext}");
        signals.Flip(lever);
        yield return Ticks(2.5f);
        signals.Disconnect(link);
        var five = signals.Add(new Vector2Int(x + 98, y + 24), DeviceKind.Math, new SignalSystem.Setup { mode = 0, at = 5f });
        link = signals.Connect(five, bare.WorldRect.center);
        yield return Ticks(2.5f);
        Say($"five={bare.drive.ext}");
        link.off = true;
        yield return Ticks(1.5f);
        Say($"turned={bare.drive.ext}");
        signals.Disconnect(link);

        // the mouse pulls it, then it is taken down: the shaft goes, the load stays where it is
        machines.StartDrag(thin, new Vector2(x + 48, y + 2) * 2f);
        machines.Drag(new Vector2(x + 54, y + 2) * 2f);
        bool click = machines.EndDrag();
        yield return Ticks(2.5f);
        Say($"drag={thin.drive.ext}{(click ? "?" : "")}");
        machines.Remove(thin, true);
        yield return Ticks(0.5f);
        yield return CountIn(DevAt(x + 44, y, 40, 8), (c, f) => c == Mat.Metal, k => n = k); Say($"shaft={n}");
        yield return Count(x + 44, y, 40, 8, Mat.Copper, "left");

        // an anode: it takes the current through its case and strikes an arc when it comes near enough
        DevFill(x + 120, y, 16, 2, Mat.GraphiteRod);
        var anode = Put(x + 126, y + 24, 0, 12); DevFill(x + 126, y + 14, 4, 10, Mat.GraphiteRod);
        var knife = machines.Add(MachineKind.Knife, new Vector2Int(x + 106, y), 0, Mat.Copper);
        machines.Attach(knife, 0, anode.origin + Vector2Int.one); machines.Attach(knife, 1, new Vector2Int(x + 121, y));
        yield return Ticks(4f);
        Say($"arc={knife.knife.fault}");
        anode.drive.want = 8;
        yield return Ticks(6f);
        Say($"near={knife.knife.fault}:{knife.knife.arcs.Count(a => a.rod == anode)}");
        machines.Throw(knife);
        DevSee(x + 124, y + 14, 9f);
        machines.Selected = anode;
        yield return Ticks(5f);
        Say($"hot={knife.knife.temp:0} spent={knife.knife.spent:0.00}");
        yield return null; Shot("anode"); yield return null;
        machines.Selected = null;
        Say("done");
    }
}
