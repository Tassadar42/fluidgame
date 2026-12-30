using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// -melttest (-autotest 90 -fast -showui -hidedebug): machines of metal in lava and in a flame, how long they stand and what
/// is left of them, and the repair tool. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool meltTest;
    string meltLog = "";

    IEnumerator MeltRun()
    {
        const int C = FluidSim.Cube, X0 = 600, Y0 = 900;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        build.Free = true;
        void Fill(int x, int y, int w, int h, int mat, bool natural = false) => sim.FillRect(new RectInt((X0 + x) * C, (Y0 + y) * C, w * C, h * C), mat, natural);
        Vector2 At(float x, float y) => new Vector2((X0 + x) * C, (Y0 + y) * C);
        void Snap(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"melt_{name}.png"));
        void Look(float x, float y, float zoom) { ppc = zoom; camPos = At(x, y) - new Vector2(Screen.width, Screen.height) * 0.5f / ppc; }
        Vector2Int Q(int x, int y) => new Vector2Int(X0 + x, Y0 + y);

        // a floor with a basin for each case, of what keeps the lava hot as a lake of it would be
        Fill(-10, -6, 260, 6, Mat.Obsidian);
        Fill(106, -6, 32, 6, Mat.Stone);            // how soon metal sets is asked on common ground
        void Basin(int x, int w, int h) { Fill(x - 2, 0, 2, h, Mat.Obsidian); Fill(x + w, 0, 2, h, Mat.Obsidian); }

        // 1. in lava up to the knees: copper and bronze melt in it, iron does not
        var inLava = new List<(string name, Body body, System.Func<bool> stands)>();
        void Rig(string name, int x, int mat)
        {
            Basin(x - 5, 16, 9);
            var d = drills.Add(Q(x, 0), mat, _ => { });
            d.running = false;
            inLava.Add((name, d.body, () => drills.List.Contains(d)));
        }
        Rig("copperDrill", 4, Mat.Copper); Rig("steelDrill", 24, Mat.Steel); Rig("ironDrill", 44, Mat.Metal);
        Basin(61, 14, 9);
        var split = machines.Add(MachineKind.Splitter, Q(66, 0), 0, Mat.Copper);
        inLava.Add(("splitter", split.body, () => machines.List.Contains(split)));
        // 2. in a flame at one corner, as at the mouth of a furnace; a store with what mends them
        var iron = machines.Add(MachineKind.Accumulator, Q(100, 0), 0, Mat.Metal);
        var crossing = machines.Add(MachineKind.Crossing, Q(120, 0), 0, Mat.Steel);
        ValveSystem.Valve valve = null;
        build.PlaceValve(Q(140, 1), BuildCatalog.Categories[6].items.First(i => i.kind == BuildCatalog.Kind.Valve && !i.filter), 0, Mat.Copper, v => valve = v);
        var wood = machines.Add(MachineKind.Sawmill, Q(160, 0), 0, Mat.Wood);
        var store = machines.Add(MachineKind.Storage, Q(200, 0), 0, Mat.Stone);
        // 3. struck by lightning
        var tall = drills.Add(Q(184, 0), Mat.Steel, _ => { }); tall.running = false;
        var tall2 = drills.Add(Q(240, 0), Mat.Copper, _ => { }); tall2.running = false;
        yield return Ticks(4f);
        // the drills up to under the bowl: none of it comes out hot enough to melt iron
        foreach (int x in new[] { -1, 19, 39 }) { Fill(x, 0, 4, 8, Mat.Lava); Fill(x + 10, 0, 6, 8, Mat.Lava); Fill(x + 5, 0, 4, 4, Mat.Lava); }
        Fill(61, 0, 14, 8, Mat.Lava);
        Look(38, 8, 6f);

        double from = GameClock.Exact;
        var began = new float[inLava.Count]; var ended = new float[inLava.Count];
        var said = new HashSet<string>();
        bool shot = false;
        float maxLoss = 0f;
        while (GameClock.Exact < from + 60f)
        {
            float now = (float)(GameClock.Exact - from);
            for (int i = 0; i < inLava.Count; i++)
            {
                var (name, body, stands) = inLava[i];
                if (began[i] == 0f && body.lost > 0) { began[i] = now; if (!shot) { shot = true; Snap("lava"); } }
                if (ended[i] == 0f && !stands()) { ended[i] = now; if (i == 1) Snap("gone"); }
            }
            foreach (var e in Alerts.History) said.Add(e.text);
            yield return null;
        }
        meltLog = "lava=(" + string.Join(" ", inLava.Select((l, i) => $"{l.name}:{began[i]:0}>{ended[i]:0}")) + ")";
        Snap("after");

        // the flame: 1700 degrees on a corner until a fifth is gone, then the repair without and with the goods for it
        Look(140, 8, 6f);
        build.Free = false;
        ups.OpenAll();
        store.stock[Mat.IronIngot] = 0;
        var cases = new List<(string name, Body body, System.Func<bool> stands, Vector2 at, float heat)>
        {
            ("accumulator", iron.body, () => machines.List.Contains(iron), At(100, 0.5f), 1700f),
            ("crossing", crossing.body, () => machines.List.Contains(crossing), At(120, 0.5f), 1700f),
            ("valve", valve.body, () => valves.List.Contains(valve), At(140, 2), 1200f),
            ("sawmill", wood.body, () => machines.List.Contains(wood), At(161, 0.5f), 600f),
        };
        var lossAt = new float[cases.Count]; var firstAt = new float[cases.Count];
        from = GameClock.Exact;
        while (GameClock.Exact < from + 120f && lossAt.Any(l => l == 0f))
        {
            float now = (float)(GameClock.Exact - from);
            for (int i = 0; i < cases.Count; i++)
            {
                var k = cases[i];
                if (lossAt[i] != 0f) continue;
                if (firstAt[i] == 0f && k.body.lost > 0) firstAt[i] = now;
                if (k.body.Loss > 0.08f || !k.stands()) { lossAt[i] = now; continue; }
                if (GameClock.TicksThisFrame > 0) sim.Ignite(k.at, 3f, k.heat, 25f * GameClock.TicksThisFrame);
            }
            foreach (var e in Alerts.History) said.Add(e.text);
            yield return null;
        }
        // put out the wood
        Fill(158, 4, 20, 6, Mat.Water);
        yield return Ticks(3f);
        string flame = string.Join(" ", cases.Select((k, i) => $"{k.name}:{firstAt[i]:0}>{lossAt[i]:0}:{(k.stands() ? $"{k.body.Loss * 100f:0}%" : "gone")}"));
        tools.Select(PlayerTools.Tool.Repair);
        tools.SetMouse(At(121, 3), false);
        testHover = At(121, 3);
        yield return Ticks(0.4f);
        int marked = tools.FindDamaged().Count;
        string costs = string.Join("/", tools.FindDamaged().Select(d => $"{d.need}{(d.alsoNeed > 0 ? "+" + d.alsoNeed : "")}"));
        Snap("repair_no");
        yield return Ticks(0.3f);
        void Click(Vector2 p) { tools.HandleWorld(p, false, true, true, false); tools.HandleWorld(p, false, false, false, true); }
        foreach (var d in tools.FindDamaged().ToList()) Click(d.rect.center);
        int refused = marked - tools.Repairs;
        foreach (int m in new[] { Mat.IronIngot, Mat.CopperIngot, Mat.SteelIngot, Mat.AluminiumIngot, Mat.Logs, Mat.Planks }) store.stock[m] = 20;
        int full = store.Total;
        yield return Ticks(0.2f);
        Snap("repair_yes");
        yield return Ticks(0.3f);
        foreach (var d in tools.FindDamaged().ToList()) Click(d.rect.center);
        int paid = full - store.Total;
        yield return Ticks(4f);
        Snap("repaired");
        string left = string.Join("/", cases.Select(k => k.stands() ? $"{k.body.lost}" : "gone"));
        meltLog += $" flame=({flame}) marked={marked} costs={costs} refused={refused} repairs={tools.Repairs} paid={paid} left={left}";

        // lightning, twice
        Look(184, 8, 6f);
        var storm = WorldConfig.Current.rain.storm;
        string bolts = "";
        for (int k = 0; k < 3; k++)
        {
            sim.Ignite(At(184 - 0.5f, 9), storm.radius, storm.degrees, storm.heat);
            sim.Ignite(At(240 - 0.5f, 9), storm.radius, storm.degrees, storm.heat);
            yield return Ticks(2.5f);
            string Lost(DrillSystem.Drill d) => drills.List.Contains(d) ? d.body.lost.ToString() : "gone";
            bolts += $"{(k > 0 ? "/" : "")}{Lost(tall)}+{Lost(tall2)}";
        }
        meltLog += $" bolts={bolts}";

        // on and on: it goes as a whole, and the metal sets
        from = GameClock.Exact;
        var spot = At(120, 0.5f);
        float whole = 0f, hold = 0f, setIn = 0f;
        int most = 0;
        Look(122, 4, 10f);
        while (GameClock.Exact < from + 90f)
        {
            if (whole == 0f && !machines.List.Contains(crossing)) { whole = (float)(GameClock.Exact - from); hold = 1f; Snap("whole"); }
            if (whole == 0f && GameClock.TicksThisFrame > 0) sim.Ignite(spot + new Vector2(0, Mathf.PingPong((float)GameClock.Exact * 3f, 12f)), 5f, 1700f, 60f * GameClock.TicksThisFrame);
            most = Mathf.Max(most, sim.MatCount[Mat.MoltenSteel]);
            if (hold > 0f && setIn == 0f && GameClock.Exact > from + whole + 3f && sim.MatCount[Mat.MoltenSteel] < most / 5) setIn = (float)(GameClock.Exact - from) - whole;
            if (setIn > 0f) break;
            maxLoss = Mathf.Max(maxLoss, crossing.body.Loss);
            foreach (var e in Alerts.History) said.Add(e.text);
            yield return null;
        }
        Snap("set");
        yield return Ticks(1.2f);
        var said2 = said.Where(s => s.Contains("плав") || s.Contains("раскал") || s.Contains("сгорел"));
        meltLog += $" whole={whole:0} setIn={setIn:0} molten={most}>{sim.MatCount[Mat.MoltenSteel]} set={sim.MatCount[Mat.Steel]} said=[{string.Join("; ", said2)}]";

        // what melts gives as much metal as was paid for it. Every case of its own metal, so the counts tell them apart
        ForgetWorld(); sim.Clear();
        build.Free = true;
        Fill(-10, -6, 260, 6, Mat.Obsidian);
        float Melted(int solid) => sim.MatCount[solid] + sim.MatCount[sim.MatTable[solid].hotTo] / FluidSim.PartPerCube;
        var pots = new (string name, int mat, int price)[]
        {
            ("wall", Mat.Glass, BuildCatalog.CubePrice(64)), ("sawmill", Mat.Copper, 5), ("drill", Mat.Metal, 20), ("crossing", Mat.Steel, 4),
            ("wheel", Mat.Aluminium, BuildUI.TurbinePrice(20f)), ("valve", Mat.Basalt, BuildUI.ValvePrice), ("natural", Mat.Gold, 16),
        };
        for (int i = 0; i < pots.Length; i++) Basin(i * 28, 22, 14);
        Fill(7, 0, 8, 8, Mat.Glass);
        machines.Add(MachineKind.Sawmill, Q(28 + 3, 0), 0, Mat.Copper);
        drills.Add(Q(56 + 9, 0), Mat.Metal, _ => { }).running = false;
        machines.Add(MachineKind.Crossing, Q(84 + 9, 0), 0, Mat.Steel);
        build.PlaceValve(Q(140 + 9, 0), BuildCatalog.Categories[6].items.First(i => i.kind == BuildCatalog.Kind.Valve && !i.filter), 0, Mat.Basalt);
        Fill(168 + 9, 0, 4, 4, Mat.Gold, true);
        Look(98, 8, 4.5f);
        yield return Ticks(4f);
        sim.Wheels.Add(At(112 + 11, 11), 20f, 6, Mat.Aluminium);
        sim.Wheels.List[sim.Wheels.List.Count - 1].temps[0] = 1000f;
        from = GameClock.Exact;
        while (GameClock.Exact < from + 7f)
        {
            for (int i = 0; i < pots.Length; i++) sim.Ignite(At(i * 28 + 11, 5), 13f * C, sim.MatTable[pots[i].mat].hotT + 400f, 20000f);
            yield return null;
        }
        Snap("paid");
        yield return Ticks(1.2f);
        meltLog += " paid=(" + string.Join(" ", pots.Select(p => $"{p.name}:{Melted(p.mat):0.0}/{p.price}")) + $") standing={machines.List.Count + drills.List.Count + valves.List.Count + sim.Wheels.Count}";

        // melted a little, then taken down: only what is still in it comes back
        ForgetWorld(); sim.Clear();
        Fill(-10, -6, 60, 6, Mat.Obsidian);
        Basin(0, 22, 8);
        var cell = machines.Add(MachineKind.Accumulator, Q(9, 0), 0, Mat.Metal);
        yield return Ticks(4f);
        from = GameClock.Exact;
        while (GameClock.Exact < from + 60f && cell.body.Loss < 0.12f)
        {
            if (GameClock.TicksThisFrame > 0) sim.Ignite(At(9, 0.5f), 3f, 1700f, 25f * GameClock.TicksThisFrame);
            yield return null;
        }
        yield return Ticks(2f);
        int gone = cell.body.lost;
        tools.Dismantle(cell.Center, Vector2Int.zero);
        yield return Ticks(3f);
        meltLog += $" broken=lost{gone}:{sim.MatCount[Mat.IronIngot]}+{Melted(Mat.Metal):0.0}/6,{sim.MatCount[Mat.CopperIngot]}+{Melted(Mat.Copper):0.0}/6 done";
        autotestSeconds = Mathf.Min(autotestSeconds, Time.timeSinceLevelLoad + 2f);
    }
}
