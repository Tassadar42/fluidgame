using System.Collections;
using System.Linq;
using UnityEngine;

/// Autotest -boiltest: what current a load of fuel is worth. Boilers with a turbine side by side, each with a load of its own under
/// a copper bottom, lit once and never fed again; water is topped up cold, the steam is let go.
/// Without a word more: four small ones with 66 cubes of logs, branches, coal and planks. `-boiltest big`: one 60 cubes wide with
/// 174 logs against a tank of the same size with a graphite pot of 70 cubes of uranium in the water. `-boiltest pots`: such a pot
/// against one of 192 cubes under a big turbine. `-boiltest light`: logs and coal, 174 cubes, under a boiler and under a ceiling of
/// emitters with photocells of copper (Photo.cs), in furnaces of the same size.
/// For each: joules, the mean and the most watts, until when it gave any, cubes of water topped up.
public partial class SandboxApp
{
    string boilTest, boilLog = "";

    IEnumerator BoilRun()
    {
        const int C = FluidSim.Cube, Level = 4;
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int mid = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        bool pots = boilTest == "pots", light = boilTest == "light", big = boilTest == "big" || pots || light;
        int wide = big ? 60 : 24, gap = wide + 66, seconds = boilTest == "light" ? 270 : 150;
        var fuels = light ? new[] { Mat.Logs, Mat.CoalLump, Mat.Logs, Mat.CoalLump } : pots ? new[] { Mat.Uranium, Mat.Uranium } : big ? new[] { Mat.Logs, Mat.Uranium } : new[] { Mat.Logs, Mat.Litter, Mat.CoalLump, Mat.Planks };
        var names = light ? new[] { "logs", "coal", "logs+", "coal+" } : pots ? new[] { "pot70", "pot192" } : big ? new[] { "logs", "uranium" } : new[] { "logs", "litter", "coal", "planks" };
        int n = fuels.Length;
        float radius = big ? 40f : 26f;
        var at = Enumerable.Range(0, n).Select(k => mid + (k - n / 2) * gap + gap / 2).ToArray();        // the middle of each
        DevFill(at[0] - gap / 2, y - 6, gap * n, 6, Mat.Stone);
        yield return null;
        PowerSystem.CellK = 12f;                    // the accumulators take all that comes
        var wheels = new WheelSystem.Wheel[n];
        var photos = new System.Collections.Generic.List<Machine>[n];
        var hot = new Machine[n];
        float Watts(int k) => wheels[k] != null ? wheels[k].watts : photos[k].Sum(m => m.photo.could);
        var cells = new Machine[n];
        var tank = new RectInt[n];                  // where the water is
        var pot = new int[n];                       // cubes of it that are not water
        for (int k = 0; k < n; k++)
        {
            int l = at[k] - wide / 2, r = l + wide, lid = y + 15;
            if (light && k >= 2)
            {
                // the fuel lies on the emitters, they shine down: the hot air goes the other way; the ribs of the cells stand in a still pool
                const int Up = 22;
                DevFill(l - 2, y + Up - 2, 2, 7, Mat.Stone); DevFill(r, y + Up - 2, 2, 7, Mat.Stone); DevFill(l - 2, y + Up + 8, 2, 5, Mat.Stone); DevFill(r, y + Up + 8, 2, 5, Mat.Stone);
                DevFill(l, y + Up, 2, 2, Mat.Stone); DevFill(r - 2, y + Up, 2, 2, Mat.Stone); DevFill(l - 2, y + Up + 13, wide + 4, 2, Mat.Stone);
                photos[k] = new System.Collections.Generic.List<Machine>();
                for (int c = l + 2; c + MachineSystem.ShineL <= r - 2; c += MachineSystem.ShineL)
                {
                    hot[k] = machines.Add(MachineKind.Emitter, new Vector2Int(c, y + Up), 1, Mat.Carbide);
                    photos[k].Add(machines.Add(MachineKind.Photo, new Vector2Int(c, y + 10), 1, Mat.Copper));
                    for (int f = 0; f < MachineSystem.ShineL; f += 2) DevFill(c + f, y, 1, 10, Mat.Copper);
                }
                DevFill(l - 2, y, 2, 8, Mat.Stone); DevFill(r, y, 2, 8, Mat.Stone);
                yield return null;
                DevFill(l, y, wide, 7, Mat.Water);
                DevFill(l + 1, y + Up + 2, wide - 2, 3, fuels[k]);
                tank[k] = new RectInt(l, y + Up + 2, 0, 0);
                continue;
            }
            if (fuels[k] == Mat.Uranium)
            {
                int w = pots && k == 1 ? 24 : 14, h = pots && k == 1 ? 8 : 5, deep = h + 10;       // of the fuel, of the water
                lid = y + deep + 5;
                DevFill(l - 2, y, 2, lid - y, Mat.Stone); DevFill(r, y, 2, lid - y, Mat.Stone);
                DevFill(l, y, wide, deep, Mat.Water);
                DevFill(at[k] - w / 2 - 3, y, w + 6, h + 6, Mat.GraphiteRod);
                yield return null;
                DevFill(at[k] - w / 2, y + 3, w, h, Mat.Uranium);
                tank[k] = new RectInt(l, y, wide, deep);
                pot[k] = (w + 6) * (h + 6);
            }
            else
            {
                DevFill(l - 2, y + 5, 2, 10, Mat.Stone); DevFill(r, y, 2, 15, Mat.Stone); DevFill(l - 2, y, 1, 2, Mat.Stone);      // open below on the left: the fire needs air
                if (big) DevFill(r, y + 3, 2, 2, 0);
                DevFill(l, y + 7, wide, 1, Mat.Copper); DevFill(l, y + 8, wide, Level, Mat.Water);
                DevFill(l + 1, y, wide - 2, 3, fuels[k]);
                tank[k] = new RectInt(l, y + 8, wide, Level);
            }
            DevFill(l - 2, lid, wide - 5, 2, Mat.Stone); DevFill(r - 4, lid, 6, 2, Mat.Stone);              // a slit for the steam, with lips
            DevFill(r - 8, lid + 2, 1, 3, Mat.Stone); DevFill(r - 4, lid + 2, 1, 3, Mat.Stone);
            int half = Mathf.RoundToInt(radius / C);
            if (pots && k == 1) sim.Wheels.Add(new Vector2(r - 5.5f - 0.73f * half, lid + 5 + half) * C, radius, WheelSystem.BigBlades, Mat.Steel, WheelSystem.BigRows);
            else sim.Wheels.Add(new Vector2(r - 5.5f - 0.73f * half, lid + 5 + half) * C, radius, 6, Mat.Copper);
            wheels[k] = sim.Wheels.List[k];
            power.SetDynamo(wheels[k], Mat.Metal);
            cells[k] = machines.Add(MachineKind.Accumulator, new Vector2Int(r + 8, y), 0, Mat.Metal);
            power.AddWire(PowerSystem.ClampOf(wheels[k]).Value, PowerSystem.ClampOf(cells[k]).Value, Mat.Aluminium);
        }
        DevSee(mid, y + 28, (float)Screen.width / (gap * n * C));
        var joules = new float[n]; var most = new float[n]; var added = new float[n]; var until = new float[n];
        FluidSim.ParticleGpu[] now = null;
        double last = GameClock.Exact, start = last;
        for (int s = 1; s <= seconds * 2; s++)               // half a second each
        {
            float t = (float)(GameClock.Exact - start);
            for (int k = 0; k < n; k++)
                if (t < 12f && fuels[k] != Mat.Uranium)
                    for (int f = 0; f < wide / 24; f++) sim.Ignite(new Vector2(tank[k].x + 2 + f * 24 + (s * 3 + k) % 20, light && k >= 2 ? tank[k].y + 3 : y + 3) * C, 6f, 900f, 260f);
            yield return Ticks(0.5f);
            double here = GameClock.Exact;
            for (int k = 0; k < n; k++)
            {
                if (cells[k] != null) cells[k].charge = 1000f;
                float w = Watts(k);
                joules[k] += w * (float)(here - last);
                most[k] = Mathf.Max(most[k], w);
                if (w > (light ? 0.5f : 2f)) until[k] = t;
            }
            last = here;
            if (s % 2 == 0)
            {
                yield return Parts(p => now = p);
                for (int k = 0; k < n; k++)
                {
                    var b = tank[k];
                    if (b.width == 0) continue;
                    float full = b.width * b.height - pot[k];
                    float wet = now.Count(p => p.mat == Mat.Water && p.pos.x > b.x * C && p.pos.x < b.xMax * C && p.pos.y > b.y * C && p.pos.y < (b.yMax + 3) * C) / FluidSim.PartPerCube;
                    int more = Mathf.Min(4, Mathf.FloorToInt(full - wet));
                    if (more > 0) { DevFill(b.x + 2, b.yMax + 1, more, 1, Mat.Water); added[k] += more; }
                }
            }
            if (s % 40 == 0 || s == seconds * 2)
            {
                boilLog = $"{t:0}s ";
                for (int k = 0; k < n; k++) boilLog += $"{names[k]}={joules[k]:0}J:{joules[k] / t:0}<{most[k]:0}W:{until[k]:0}s:{added[k]:0} ";
                if (light) for (int k = 2; k < n; k++) boilLog += $"{names[k]}:{hot[k].emitter.temp:0}/{photos[k].Max(m => m.photo.temp):0} ";
                boilLog += $"left={string.Join("/", fuels.Select(f => sim.MatCount[f]))} steam={sim.MatCount[Mat.Steam]} fission={sim.Fission:0} hot={sim.MatMaxT[Mat.Uranium]:0}";
                Debug.Log("boil " + boilLog);
            }
            if (s == 90 || s == 200) { yield return null; ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, $"boil_{s / 2}.png")); yield return null; }
        }
        boilLog += " done";
    }
}
