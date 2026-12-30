using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest -phototest [fins|bank|pot|hand]: emitters and photocells (Photo.cs). What a furnace is worth: `-boiltest light`.
/// Without a word more: pairs over blocks kept at a temperature, the backs of the cells kept cold: watts by temperature, then what
/// gets into the way of the light. `fins`: the same, cooled by blocks alone. `bank`: three pairs side by side on one block of
/// copper, cooled by ribs, or by ribs behind coolers. `pot`: a reactor held at 2500 degrees between ribs and a cooler that lives
/// on the current of its own cells. `hand`: built by clicks in all four directions, paid and given back.
public partial class SandboxApp
{
    string photoTest, photoLog = "";

    /// Holds blocks of cubes at a temperature from now on, for as long as the test runs.
    readonly List<(RectInt at, int mat, float t)> held = new List<(RectInt, int, float)>();
    IEnumerator Hold()
    {
        while (true)
        {
            foreach (var h in held) sim.FillAt(h.at, h.mat, h.t);
            yield return Ticks(0.1f);
        }
    }

    IEnumerator PhotoRun()
    {
        const int L = MachineSystem.ShineL;
        yield return Ticks(0.3f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        void Say(string s) { photoLog += (photoLog == "" ? "" : " ") + s; Debug.Log("photo " + s); }
        IEnumerator Shot(string name) { yield return null; yield return null; ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"photo_{name}.png")); yield return null; }
        int x = EngineX(0) + ScenePresets.SceneW / FluidSim.Cube / 2, y = GroundY;
        DevFill(x - 220, y - 6, 440, 6, Mat.Stone);
        build.Free = true;
        yield return null;
        // a block kept hot, an emitter on it, a photocell over that
        (Machine e, Machine p) Pair(int at, float t, int cell, int gap = 6)
        {
            held.Add((new RectInt(at, y, L, 4), Mat.GraphiteRod, t));
            var e = machines.Add(MachineKind.Emitter, new Vector2Int(at, y + 4), 0, t < 1900f ? Mat.Carbide : Mat.GraphiteRod);
            return (e, machines.Add(MachineKind.Photo, new Vector2Int(at, y + 6 + gap), 0, cell));
        }
        string Of((Machine e, Machine p) q) => $"{q.e.emitter.temp:0}:{q.p.photo.could:0.00}W@{q.p.photo.temp:0}";

        if (photoTest == "table")
        {
            float[] ts = { 900f, 1100f, 1300f, 1500f, 1700f, 2000f, 2500f, 3000f };
            var gold = new List<(Machine e, Machine p)>(); var copper = new List<(Machine e, Machine p)>();
            for (int k = 0; k < ts.Length; k++)
                for (int g = 0; g < 2; g++)
                {
                    int at = x - 130 + (2 * k + g) * 16;
                    (g == 0 ? copper : gold).Add(Pair(at, ts[k], g == 0 ? Mat.Copper : Mat.Gold));
                    held.Add((new RectInt(at, y + 16, L, 2), Mat.Copper, 20f));
                }
            StartCoroutine(Hold());
            DevSee(x, y + 12, 2.4f);
            yield return Ticks(25f);
            Say("copper=" + string.Join(",", copper.Select(Of)));
            Say("gold=" + string.Join(",", gold.Select(Of)));
            Say("light=" + string.Join(",", copper.Select(q => $"{q.e.emitter.light:0}")));
            Say($"rows={copper.Concat(gold).Min(q => q.p.photo.rows)}");
            // glass in between, a stone, one that looks away, one half beside
            var a = gold[7]; var b = gold[6]; var c = gold[5]; var d = gold[4];
            DevFill(a.p.origin.x - 1, a.p.origin.y - 3, L + 2, 1, Mat.Glass);
            DevFill(b.p.origin.x, b.p.origin.y - 3, L, 1, Mat.Stone);
            machines.Remove(c.p); machines.Remove(d.p);
            yield return Ticks(1f);
            c.p = machines.Add(MachineKind.Photo, c.p.origin, 1, Mat.Gold);
            d.p = machines.Add(MachineKind.Photo, d.p.origin + new Vector2Int(3, 0), 0, Mat.Gold);
            yield return Ticks(6f);
            Say($"glass={Of(a)}/{a.p.photo.rows} stone={Of(b)}/{b.p.photo.rows} away={Of(c)}/{c.p.photo.rows} beside={Of(d)}/{d.p.photo.rows}");
            Say($"says={machines.EmitterStatus(b.e).Split('\n')[0]}|{machines.EmitterStatus(c.e).Split('\n')[0]}");
            DevSee(gold[6].p.origin.x + 4, y + 9, 11f);
            machines.Selected = a.p;
            yield return Shot("panel");
            machines.Selected = b.e;
            yield return Shot("emitter");
            machines.Selected = null;
        }
        else if (photoTest == "fins")
        {
            // what keeps a cell cold: nothing, ribs of copper of two sizes, ribs that stand in water
            string[] how = { "bare", "ribs", "comb", "pool" };
            float[] ts = { 1700f, 2500f, 3000f };
            var all = new List<(Machine e, Machine p)>();
            for (int k = 0; k < ts.Length * how.Length; k++)
            {
                int at = x - 170 + k * 28, h = k % how.Length, top = y + 16;
                all.Add(Pair(at, ts[k / how.Length], ts[k / how.Length] < 2000f ? Mat.Copper : Mat.Gold));
                yield return null;
                if (h == 1) { for (int f = 0; f < L; f += 2) DevFill(at + f, top, 1, 10, Mat.Copper); }
                if (h == 2) { DevFill(at - 4, top, L + 8, 2, Mat.Copper); for (int f = 0; f <= L + 7; f += 3) DevFill(at - 4 + f, top + 2, 1, 20, Mat.Copper); }
                if (h == 3)
                {
                    DevFill(at - 6, top, L + 12, 1, Mat.Copper); DevFill(at - 6, top + 1, 1, 13, Mat.Stone); DevFill(at + L + 5, top + 1, 1, 13, Mat.Stone);
                    for (int f = 0; f < L; f += 3) DevFill(at + f, top + 1, 1, 9, Mat.Copper);
                    yield return null;
                    DevFill(at - 5, top + 1, L + 10, 12, Mat.Water);
                }
            }
            StartCoroutine(Hold());
            DevSee(x, y + 20, 1.8f);
            for (int s = 1; s <= 4; s++)
            {
                yield return Ticks(30f);
                for (int t = 0; t < ts.Length; t++) Say($"{s * 30}s:{ts[t]:0}=" + string.Join(",", how.Select((n, h) => { var q = all[t * how.Length + h]; return $"{n}:{q.p.photo.could:0.0}W@{q.p.photo.temp:0}"; })));
                if (s == 2) yield return Shot("fins");
            }
        }
        else if (photoTest == "bank")
        {
            string[] how = { "ribs", "glass", "steel", "steel+glass" };
            float[] ts = { 2500f, 3000f };
            var all = new List<List<(Machine e, Machine p)>>();
            var cool = new List<Machine>();
            for (int k = 0; k < ts.Length * how.Length; k++)
            {
                int at = x - 170 + k * 44, h = k % how.Length, top = y + 20;
                all.Add(Enumerable.Range(0, 3).Select(n => Pair(at + n * L, ts[k / how.Length], Mat.Gold)).ToList());
                yield return null;
                DevFill(at, y + 16, 3 * L, 4, Mat.Copper);
                Machine c = null;
                if ((h & 1) == 1) DevFill(at - 3, y + 10, 3 * L + 6, 1, Mat.Glass);
                if (h > 1) c = machines.Add(MachineKind.Cooler, new Vector2Int(at + L, top), 0, Mat.Steel);
                cool.Add(c);
                yield return null;
                if (h > 1) { top += 4; DevFill(at, top, 3 * L, 4, Mat.Copper); top += 4; }
                for (int f = 0; f < 3 * L; f += 3) DevFill(at + f, top, 1, 24, Mat.Copper);
            }
            StartCoroutine(Hold());
            DevSee(x, y + 24, 1.8f);
            for (int s = 1; s <= 5; s++)
            {
                yield return Ticks(45f);
                for (int t = 0; t < ts.Length; t++)
                    Say($"{s * 45}s:{ts[t]:0}=" + string.Join(",", how.Select((n, h) => { int k = t * how.Length + h; return $"{n}:{all[k].Sum(q => q.p.photo.could):0}W@{all[k].Max(q => q.p.photo.temp):0}" + (cool[k] != null ? $"/{cool[k].cooler.cold:0}>{cool[k].cooler.hot:0}:{cool[k].cooler.moved:0}" : ""); })));
                if (s == 2) yield return Shot("bank");
            }
        }
        else if (photoTest == "hand")
        {
            build.Free = false; ups.OpenAll();
            var store = machines.Add(MachineKind.Storage, new Vector2Int(x - 60, y), 0, Mat.Stone);
            int[] goods = { Mat.Sand, Mat.CoalLump, Mat.CopperIngot, Mat.GlassIngot };
            foreach (int g in goods) store.stock[g] = 100;
            var items = new[] { BuildCatalog.Kind.Emitter, BuildCatalog.Kind.Photo }.Select(k => BuildCatalog.Categories.SelectMany(s => s.items).First(i => i.kind == k)).ToArray();
            DevSee(x, y + 24, 6f);
            string faces = "";
            for (int r = 0; r < 4; r++)
                for (int k = 0; k < 2; k++)
                {
                    // turned alike they look at each other: the cell stands where the emitter shines
                    var d = new[] { Vector2.up, Vector2.right, Vector2.down, Vector2.left }[r];
                    Vector2 at = (new Vector2(x - 42 + 28 * r, y + 26) + d * 12f * k) * FluidSim.Cube;
                    build.Select(items[k]); build.Rotation = r;
                    for (int f = 0; f < 14; f++) { build.HandleWorld(at, false, false); yield return null; }
                    build.FreezeHover(at);
                    if (r < 2 || k == 1) yield return Shot($"ghost{r}{k}");
                    build.Thaw();
                    build.HandleWorld(at, true, true);
                    for (int f = 0; f < 4; f++) { yield return null; build.HandleWorld(at, false, false); }
                    build.Deselect();
                }
            yield return Ticks(25f);
            var made = machines.List.Where(m => m.emitter != null || m.photo != null).ToList();
            foreach (var m in made) faces += $" {m.kind}:{MachineSystem.ShineWay(m.kind, m.mirrored)}";
            Say($"built={made.Count} sites={sites.List.Count}{faces} spent={string.Join("/", goods.Select(g => 100 - store.stock[g]))}");
            Say($"pairs={string.Join(",", made.Where(m => m.emitter != null).Select(m => m.emitter.cells))}");
            yield return Shot("built");
            foreach (var m in made) machines.Remove(m);
            yield return Ticks(15f);
            Say($"back={string.Join("/", goods.Select(g => 100 - store.stock[g]))}");
        }
        else if (photoTest == "pot")
        {
            // a box of graphite full of fuel, as hot as it gets; two pairs on each side with glass in between, the left ones cooled by ribs alone
            build.Free = false;
            const int W = 20, H = 8, Gap = 24;        // the light does not mind the way, the hot air rises before it gets there
            DevFill(x - 4, y, W + 8, H + 8, Mat.GraphiteRod);
            yield return null;
            DevFill(x, y + 4, W, H, Mat.Uranium);
            var left = new List<Machine>(); var right = new List<Machine>();
            for (int k = 0; k < 2; k++)
            {
                machines.Add(MachineKind.EmitterSide, new Vector2Int(x - 6, y + L * k), 1, Mat.GraphiteRod); machines.Add(MachineKind.EmitterSide, new Vector2Int(x + W + 4, y + L * k), 0, Mat.GraphiteRod);
                left.Add(machines.Add(MachineKind.PhotoSide, new Vector2Int(x - 10 - Gap, y + L * k), 1, Mat.Gold)); right.Add(machines.Add(MachineKind.PhotoSide, new Vector2Int(x + W + 6 + Gap, y + L * k), 0, Mat.Gold));
            }
            int l = x - 14 - Gap, r = x + W + 10 + Gap;
            DevFill(l, y, 4, 2 * L, Mat.Copper); DevFill(r, y, 4, 2 * L, Mat.Copper);
            var c = machines.Add(MachineKind.CoolerSide, new Vector2Int(r + 4, y + 4), 0, Mat.Steel);
            DevFill(r + 8, y, 4, 2 * L, Mat.Copper);
            for (int f = 0; f < 2 * L; f += 3) { DevFill(l - 24, y + f, 24, 1, Mat.Copper); DevFill(r + 12, y + f, 24, 1, Mat.Copper); }
            var store = new[] { machines.Add(MachineKind.Accumulator, new Vector2Int(l - 34, y), 0, Mat.Gold), machines.Add(MachineKind.Accumulator, new Vector2Int(r + 44, y), 0, Mat.Gold) };
            foreach (var p in left) power.AddWire(PowerSystem.ClampOf(p).Value, PowerSystem.ClampOf(store[0]).Value);
            foreach (var p in right) power.AddWire(PowerSystem.ClampOf(p).Value, PowerSystem.ClampOf(store[1]).Value);
            power.AddWire(PowerSystem.ClampOf(c).Value, PowerSystem.ClampOf(store[1]).Value);
            DevFill(x - 4 - Gap, y, 1, 2 * L + 3, Mat.Glass); DevFill(x + W + 3 + Gap, y, 1, 2 * L + 3, Mat.Glass);
            DevSee(x + 10, y + 16, 4f);
            for (int s = 1; s <= 12; s++)
            {
                if (s == 5) machines.Selected = right[1];
                yield return Ticks(15f);
                float t = 0f;
                yield return MeanT(x + 9, y + 7, 2, 2, v => t = v);
                Say($"{s * 15}s={t:0}@{sim.Fission:0} left={left.Sum(p => p.photo.could):0}W@{left.Max(p => p.photo.temp):0}<{left[0].photo.from:0} right={right.Sum(p => p.photo.could):0}W@{right.Max(p => p.photo.temp):0}<{right[0].photo.from:0} cooler={c.cooler.cold:0}>{c.cooler.hot:0} net={left.Sum(p => p.photo.watts):0}/{right.Sum(p => p.photo.watts):0} glass={sim.MatCount[Mat.Glass]}@{sim.MatMaxT[Mat.Glass]:0}");
                foreach (var a in store) a.charge = Mathf.Min(a.charge, 10f);
                if (s == 5 || s == 11) yield return Shot("pot" + s);
            }
        }
        Say($"log=[{string.Join("; ", Alerts.History.Select(e => e.text).Distinct())}]");
        Say($"bad={sim.BadTemp}/{sim.BadAir} done");
    }
}
