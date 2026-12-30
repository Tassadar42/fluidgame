using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest -reactortest [heaps|limit|rods|boil|spent|enrich|plant]: fuel alone and between graphite, rods on drives with a thermometer, a boiler,
/// fuel that is used up, the machine that makes it. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    string reactorTest, reactorLog = "";

    IEnumerator ReactorRun()
    {
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY;
        void Say(string s) { reactorLog += (reactorLog == "" ? "" : " ") + s; Debug.Log("reactor " + s); }
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"reactor_{name}.png"));
        DevFill(x - 260, y - 8, 520, 8, Mat.Stone);
        yield return null;
        // a vessel w x h inside with walls 4 thick, a lid if wanted, full of fuel
        void Pot(int cx, int cy, int w, int h, int wall, bool lid, int fuel = Mat.Uranium)
        {
            DevFill(cx - 4, cy - 4, w + 8, 4, wall); DevFill(cx - 4, cy, 4, h, wall); DevFill(cx + w, cy, 4, h, wall);
            if (lid) DevFill(cx - 4, cy + h, w + 8, 4, wall);
            if (fuel != 0) DevFill(cx, cy, w, h, fuel);
        }
        Machine Rod(int cx, int cy, int len, int stroke)        // hangs over cy with its lower end
        {
            DevFill(cx, cy, 4, len, Mat.GraphiteRod);
            return machines.Add(MachineKind.Drive, new Vector2Int(cx, cy + len), MachineSystem.DriveTurn(0, stroke), Mat.Steel);
        }
        float t = 0f;
        if (reactorTest == "heaps")
        {
            // far enough apart: 8 bare, 16 bare, a layer, 4 and 6 and 12 in graphite
            var at = new[] { x - 230, x - 190, x - 145, x - 70, x - 40, x };
            Pot(at[0], y + 4, 8, 8, Mat.Stone, false);
            Pot(at[1], y + 4, 16, 16, Mat.Stone, false);
            DevFill(at[2], y, 48, 2, Mat.Uranium);
            Pot(at[3], y + 4, 4, 4, Mat.GraphiteRod, true);
            Pot(at[4], y + 4, 6, 6, Mat.GraphiteRod, true);
            Pot(at[5], y + 4, 12, 12, Mat.GraphiteRod, true);
            var mid = new[] { new Vector2Int(at[0] + 3, y + 7), new Vector2Int(at[1] + 7, y + 11), new Vector2Int(at[2] + 23, y), new Vector2Int(at[3] + 1, y + 5), new Vector2Int(at[4] + 2, y + 6), new Vector2Int(at[5] + 5, y + 9) };
            DevSee(x - 100, y + 20, 3f);
            for (int k = 1; k <= 8; k++)
            {
                yield return Ticks(k <= 4 ? 10f : 20f);
                string s = "";
                foreach (var m in mid) { yield return MeanT(m.x, m.y, 2, 2, v => t = v); s += (s == "" ? "" : "/") + $"{t:0}"; }
                Say($"{GameClock.Now:0}s={s} power={sim.Fission:0} fuel={sim.MatCount[Mat.Uranium]}");
                if (k == 3) { neutronView = true; yield return null; yield return null; Shot("map"); yield return null; neutronView = false; }
                if (k == 4 || k == 8) { yield return null; Shot("heaps" + k); yield return null; }
            }
            Say($"graphite={sim.MatCount[Mat.GraphiteRod]} log=[{string.Join("; ", Alerts.History.Select(e => e.text).Distinct())}]");
        }
        else if (reactorTest == "limit")
        {
            // how hot it gets at the most: thick graphite around it, then with columns of it inside too
            int a = x - 60, b = x + 20;
            for (int k = 0; k < 2; k++)
            {
                int at = k == 0 ? a : b, w = k == 0 ? 20 : 44, h = k == 0 ? 18 : 36;
                DevFill(at - 8, y, w + 16, h + 16, Mat.GraphiteRod);
                yield return null;
                DevFill(at, y + 8, w, h, 0);
                yield return null; yield return null;
                DevFill(at, y + 8, w, h, Mat.Uranium);
                yield return null;
                for (int c = 0; k == 1 && c < 5; c++) DevFill(at + 4 + c * 8, y + 8, 4, h, Mat.GraphiteRod);
            }
            DevSee(x - 4, y + 28, 5.5f);
            for (int k = 1; k <= 14; k++)
            {
                yield return Ticks(30f);
                float other = 0f;
                yield return MeanT(a + 9, y + 16, 2, 2, v => t = v); yield return MeanT(b + 17, y + 26, 2, 2, v => other = v);
                Say($"{k * 30}s={t:0}/{other:0} max={sim.MatMaxT[Mat.Uranium]} power={sim.Fission:0} graphite={sim.MatCount[Mat.GraphiteRod]}");
                if (k == 4) { yield return null; Shot("limit"); yield return null; }
            }
        }
        else if (reactorTest == "enrich")
        {
            var m = machines.Add(MachineKind.Enricher, new Vector2Int(x, y + 8), 0, Mat.Steel);
            LayBelt(x - 30, y + 8, 30, 1, Mat.Copper); LayBelt(x + 16, y + 8, 20, 1, Mat.Copper); LayBelt(x + 16, y + 12, 34, 1, Mat.Copper);
            DevFill(x + 38, y, 2, 11, Mat.Stone); DevFill(x + 60, y, 2, 16, Mat.Stone);
            var cell = machines.Add(MachineKind.Accumulator, new Vector2Int(x + 4, y), 0, Mat.Gold);
            DevSee(x + 12, y + 14, 12f);
            yield return Ticks(0.5f);
            build.Free = false;         // in the free game everything has current
            int fed = 0;
            void Feed() { if (fed < 60) { DevFill(x - 28, y + 9, 1, 1, Mat.UraniumOre); fed++; } }
            string Now() => $"made={m.crafted} in={m.stock[Mat.UraniumOre]} out={m.output[Mat.Uranium]}+{m.output[Mat.Gravel]} fuel={sim.MatCount[Mat.Uranium]} gravel={sim.MatCount[Mat.Gravel]}";
            for (int k = 0; k < 20; k++) { Feed(); yield return Ticks(0.5f); }
            Say($"dead: {Now()} [{MachineSystem.BenchStatus(m)}]");
            cell.charge = PowerSystem.RoomOf(Mat.Gold);
            power.AddWire(PowerSystem.ClampOf(cell).Value, PowerSystem.ClampOf(m).Value);
            for (int k = 0; k < 80; k++) { Feed(); yield return Ticks(0.5f); if (k == 60) { yield return null; Shot("enrich"); yield return null; } }
            for (int k = 0; k < 20; k++) yield return Ticks(1f);
            Say($"run: {Now()} fed={fed} used={PowerSystem.RoomOf(Mat.Gold) - cell.charge:0}J");
            yield return Ticks(6f);
            // no way out for the rubble
            sim.FillRect(new RectInt((x + 16) * FluidSim.Cube, (y + 12) * FluidSim.Cube, 34 * FluidSim.Cube, 2 * FluidSim.Cube), 0, false);
            m.stock[Mat.UraniumOre] = 40; m.output[Mat.Gravel] = 28;
            yield return Ticks(3f);
            Say($"shut: {Now()} [{MachineSystem.BenchStatus(m)}]");
            machines.Selected = m;
            yield return null; yield return null; Shot("panel"); yield return null;
        }
        else if (reactorTest == "plant")
        {
            // a power station: fuel in a steel vessel, two rods on drives that pass the boiler in shafts, steam onto a big turbine
            const int W = 20, H = 12, Wall = 4;
            int b = y + 6, lid = b + H + Wall, water = lid + 8, roof = lid + 18, left = x - 18, right = x + W + 18;
            DevFill(left - 3, y, right - left + 6, 3, Mat.Stone);
            DevFill(left - 3, y + 3, 3, roof - y, Mat.Stone); DevFill(right, y + 3, 3, roof - y, Mat.Stone);
            DevFill(x - Wall, y + 3, W + 2 * Wall, 3, Mat.Steel);
            DevFill(x - Wall, b, Wall, H + Wall, Mat.Steel); DevFill(x + W, b, Wall, H + Wall, Mat.Steel);
            DevFill(x, b, W, H - 4, Mat.Uranium);          // room above it: the rods push the fuel aside
            DevFill(x, b + H, W, Wall, Mat.Steel);
            DevFill(left - 3, roof, right - left + 6, 3, Mat.Stone);
            yield return null; yield return null;
            var rods = new Machine[2];
            for (int k = 0; k < 2; k++)
            {
                int at = x + 3 + 10 * k;
                DevFill(at, b + H, 4, roof + 3 - b - H, 0);
                yield return null; yield return null;
                DevFill(at - 2, lid, 2, roof - lid, Mat.Steel); DevFill(at + 4, lid, 2, roof - lid, Mat.Steel);
                DevFill(at, b + H, 4, 30, Mat.GraphiteRod);
                rods[k] = machines.Add(MachineKind.Drive, new Vector2Int(at, b + H + 30), MachineSystem.DriveTurn(0, 12), Mat.Steel);
            }
            DevFill(left, y + 3, x - Wall - left, water - y - 3, Mat.Water); DevFill(x + W + Wall, y + 3, right - x - W - Wall, water - y - 3, Mat.Water);
            for (int k = 0; k < 3; k++) { int a = k == 0 ? x - Wall : k == 1 ? x + 9 : x + 19, z = k == 0 ? x + 1 : k == 1 ? x + 11 : x + W + Wall; DevFill(a, lid, z - a, water - lid, Mat.Water); }
            // the way out of the steam: a chimney in the roof, its jet goes up past the left side of the wheel
            DevFill(right - 9, roof, 6, 3, 0);
            DevFill(right - 11, roof + 3, 2, 6, Mat.Stone); DevFill(right - 3, roof + 3, 2, 6, Mat.Stone);
            sim.Wheels.Add(new Vector2((right + 10) * FluidSim.Cube, (roof + 34) * FluidSim.Cube), 44f, WheelSystem.BigBlades, Mat.Steel, WheelSystem.BigRows);
            var w = sim.Wheels.List[0];
            power.SetDynamo(w, Mat.Metal);
            // its current is too strong for copper: a short thick line to a transformer, from there at 500 V into two gold accumulators
            var step = machines.Add(MachineKind.Transformer, new Vector2Int(right + 20, y), 0, Mat.Steel);
            power.AddWire(PowerSystem.ClampOf(w).Value, PowerSystem.ClampOf(step.trafo.low).Value, Mat.Aluminium);
            var cells = new[] { machines.Add(MachineKind.Accumulator, new Vector2Int(right + 34, y), 0, Mat.Gold), machines.Add(MachineKind.Accumulator, new Vector2Int(right + 40, y), 0, Mat.Gold) };
            foreach (var c in cells) power.AddWire(PowerSystem.ClampOf(step.trafo.high).Value, PowerSystem.ClampOf(c).Value);
            var eye = signals.Add(new Vector2Int(left - 14, y + 30), DeviceKind.Heat, null);
            eye.set.eye = new Vector2Int(x + 9, b + 5) - eye.Mid; eye.set.at = 1000f; eye.set.gap = 20f; eye.set.less = true;
            foreach (var r in rods) signals.Connect(eye, r.WorldRect.center);
            DevSee(x + 24, y + 38, 5.6f);
            for (int k = 1; k <= 20; k++)
            {
                yield return Ticks(12f);
                yield return MeanT(x + 9, b + 5, 2, 2, v => t = v);
                Say($"{k * 12}s={t:0}@{sim.Fission:0} rods={rods[0].drive.ext},{rods[1].drive.ext} rpm={w.Rpm:0.0} watts={w.watts:0}>{step.trafo.watts:0}>{cells[0].flow + cells[1].flow:0}/{power.Wires[0].amps:0.0}A water={sim.MatCount[Mat.Water]} steam={sim.MatCount[Mat.Steam]}");
                foreach (var c in cells) c.charge = 0f;
                if (k % 4 == 0) { yield return null; Shot("plant" + k); yield return null; }
            }
        }
        else if (reactorTest == "rods")
        {
            // stone, two channels for the rods, fuel around them; both hang above it and go all the way in
            Pot(x, y + 4, 20, 12, Mat.Stone, false);
            var rods = new[] { Rod(x + 3, y + 16, 14, 12), Rod(x + 13, y + 16, 14, 12) };
            DevSee(x + 10, y + 22, 9f);
            IEnumerator Watch(string name, float seconds, int steps)
            {
                string s = "";
                for (int k = 0; k < steps; k++)
                {
                    yield return Ticks(seconds / steps);
                    yield return MeanT(x + 9, y + 8, 2, 2, v => t = v);
                    s += (s == "" ? "" : ",") + $"{t:0}@{sim.Fission:0}";
                }
                Say($"{name}={s}");
            }
            yield return Watch("out", 10f, 2);
            foreach (var r in rods) r.drive.want = 6;
            yield return Watch("half", 80f, 8);
            Say($"ext={rods[0].drive.ext},{rods[1].drive.ext}");
            foreach (int row in new[] { y + 1, y + 3, y + 4, y + 6, y + 9, y + 14 })
            {
                Vector2[] flux = null;
                sim.ReadFlux(x - 6, row, 32, v => flux = v);
                while (flux == null) yield return null;
                Debug.Log($"flux {row - y}: " + string.Join(" ", flux.Select(v => $"{v.x:0.0}/{v.y:0.0}")));
            }
            neutronView = true; yield return null; yield return null; Shot("half"); yield return null; neutronView = false;
            foreach (var r in rods) r.drive.want = 0;
            yield return Watch("pulled", 40f, 5);
            // a thermometer pulls them at 2000 degrees
            var eye = signals.Add(new Vector2Int(x - 14, y + 30), DeviceKind.Heat, null);
            eye.set.eye = new Vector2Int(x + 9, y + 9) - eye.Mid; eye.set.at = 2000f; eye.set.gap = 20f; eye.set.less = true;
            foreach (var r in rods) signals.Connect(eye, r.WorldRect.center);
            yield return Watch("kept", 120f, 12);
            yield return null; Shot("kept"); yield return null;
        }
        else if (reactorTest == "boil")
        {
            // a graphite pot in a tank of water with a lid and a chimney
            Pot(x, y + 8, 8, 8, Mat.GraphiteRod, true);
            DevFill(x - 14, y, 2, 40, Mat.Stone); DevFill(x + 20, y, 2, 40, Mat.Stone);
            DevFill(x - 4, y, 4, 4, Mat.Stone); DevFill(x + 8, y, 4, 4, Mat.Stone);
            DevFill(x - 12, y, 8, 30, Mat.Water); DevFill(x + 12, y, 8, 30, Mat.Water); DevFill(x - 4, y + 20, 16, 10, Mat.Water);
            DevSee(x + 4, y + 26, 8f);
            for (int k = 1; k <= 10; k++)
            {
                yield return Ticks(12f);
                yield return MeanT(x + 3, y + 11, 2, 2, v => t = v);
                float wall = 0f; yield return MeanT(x - 4, y + 11, 1, 2, v => wall = v);
                Say($"{k * 12}s={t:0}|{wall:0}@{sim.Fission:0} water={sim.MatCount[Mat.Water]} steam={sim.MatCount[Mat.Steam]}");
                if (k == 5) { yield return null; Shot("boil"); yield return null; }
            }
        }
        else if (reactorTest == "spent")
        {
            sim.FissionLife = 20f;
            // the same load without the upgrade and with it at +100 %
            var life = ups.Find("fuelLife");
            for (int pass = 0; pass < 2; pass++)
            {
                life.level = 2 * pass;
                DevFill(x - 4, y, 16, 16, 0);
                yield return null; yield return null;
                Pot(x, y + 4, 8, 8, Mat.GraphiteRod, true);
                for (int k = 1; k <= 12 + 10 * pass; k++)
                {
                    yield return Ticks(8f);
                    if (k % 2 == 0) Say($"{(pass == 0 ? "" : "x2:")}{k * 8}s={sim.MatCount[Mat.Uranium]}+{sim.MatCount[Mat.SpentFuel]}@{sim.Fission:0}");
                }
            }
            DevSee(x + 4, y + 8, 14f);
            yield return null; Shot("spent"); yield return null;
            web.Toggle(); web.TestView(life.at * 190f, 1f); web.ForceHover = life;
            yield return null; yield return null; Shot("upgrade"); yield return null;
            web.Close(); web.ForceHover = null;
        }
        Say($"tiles={sim.ActiveTileCount} bad={sim.BadTemp}/{sim.BadAir} done");
    }
}
