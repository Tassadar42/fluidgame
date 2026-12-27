using System.Collections;
using System.Linq;
using UnityEngine;

/// -alerttest: the log of events by itself, then a drill, a lamp and a burnt sawmill that report to it. Run it with
/// -showui. Results: alertLog in shots/log.txt, "done" last.
public partial class SandboxApp
{
    bool alertTest;
    string alertLog = "";

    IEnumerator AlertRun()
    {
        const int C = FluidSim.Cube;
        yield return Ticks(0.5f);
        ForgetWorld(); sim.Clear(); weather.Reset();
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        sim.FillRect(new RectInt((x - 300) * C, (y - 60) * C, 600 * C, 60 * C), Mat.Stone, true);
        Vector2 At(int cx, int cy) => new Vector2(x + cx, y + cy) * C;
        LookAt(At(0, 40), 4f);
        yield return Ticks(0.5f);
        void Say(string s) { alertLog += (alertLog == "" ? "" : " ") + s; Debug.Log("alert " + s); }
        Alerts.Entry Entry(string key) => Alerts.History.FindLast(e => e.key == key);
        IEnumerator Real(float s) { for (float till = Time.time + s; Time.time < till;) yield return null; }

        // 1. a silent start, then one sound however much comes
        int before = Alerts.Sounds;
        Alerts.Tell(Alerts.Kind.Wreck, Alerts.Level.Red, "Проба", key: "silent");
        int early = Alerts.Sounds - before;
        yield return Real(5.2f);
        for (int i = 0; i < 20; i++) Alerts.Tell(Alerts.Kind.Wreck, Alerts.Level.Red, "Склад сгорел", key: "same");
        Say($"sounds={early}/{Alerts.Sounds - before} same={Alerts.History.Count(e => e.key == "same")}:{Entry("same").times}");

        // 2. a row for every kind: five of them on the screen, the red ones stay
        foreach (Alerts.Kind k in System.Enum.GetValues(typeof(Alerts.Kind))) Alerts.Tell(k, (Alerts.Level)((int)k % 3), "Проба: " + k, key: "k" + k);
        yield return null; yield return null;
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "alert_rows.png"));
        var rects = new System.Collections.Generic.List<Rect>();
        alerts.AddRects(rects);
        Say($"rows={rects.Count - 1}");
        alerts.Open = true;
        yield return null; yield return null;
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "alert_log.png"));
        yield return null;
        alerts.Open = false;

        // 3. trouble in three places: one row, goes when put right, is quiet for a while, a red one is not
        int seconds = 0;
        for (float till = GameClock.Now + 3f; GameClock.Now < till; seconds++)
        {
            for (int i = 0; i < 3; i++) Alerts.Trouble(Alerts.Kind.Flood, Alerts.Level.Yellow, "Проба места", Alerts.Spot(At(-250 + 200 * i, 10)), "places");
            yield return null;
        }
        var e3 = Entry("places");
        bool glowed = e3.glow;
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "alert_edge.png"));
        Say($"places={e3.places.Count} times={e3.times} row={(e3.Shown ? 1 : 0)}");
        // 4. a click goes from place to place; seen for a second, it is framed
        alerts.Click(e3);
        var at1 = camPos + new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
        alerts.Click(e3);
        var at2 = camPos + new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
        Say($"click={(at1 - At(-250, 10)).magnitude:0}/{(at2 - At(-50, 10)).magnitude:0}");
        LookAt(e3.places[e3.places.Count - 1].area.center, 4f);
        for (float till = Time.time + 1.4f; Time.time < till;)
        {
            for (int i = 0; i < 3; i++) Alerts.Trouble(Alerts.Kind.Flood, Alerts.Level.Yellow, "Проба места", Alerts.Spot(At(-250 + 200 * i, 10)), "places");
            yield return null;
        }
        Say($"glow={(glowed ? 1 : 0)}>{(e3.glow ? 1 : 0)} framed={(Time.time - e3.framed < 1.5f ? 1 : 0)}");
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "alert_frame.png"));
        yield return Ticks(3f);
        yield return Real(1.2f);
        bool gone = !Alerts.Live("places") && !e3.Shown;
        bool again = Alerts.Trouble(Alerts.Kind.Flood, Alerts.Level.Yellow, "Проба места", Alerts.Spot(At(-250, 10)), "places") != null;
        Alerts.Trouble(Alerts.Kind.Fire, Alerts.Level.Red, "Проба огня", Alerts.Spot(At(0, 10)), "red");
        yield return Ticks(3f);
        bool redGone = !Alerts.Live("red"), redAgain = Alerts.Trouble(Alerts.Kind.Fire, Alerts.Level.Red, "Проба огня", Alerts.Spot(At(0, 10)), "red") != null;
        Say($"gone={(gone ? 1 : 0)} again={(again ? 1 : 0)} red={(redGone ? 1 : 0)}{(redAgain ? 1 : 0)}");

        // 5. what the game itself reports
        Alerts.Clear();
        sim.FillRect(new RectInt((x + 40) * C, (y - 12) * C, 4 * C, 12 * C), Mat.Metal, true);     // iron ore's metal: too hard for a wooden drill
        int hard = System.Array.FindIndex(MaterialDB.Grade, g => g > BuildCatalog.OptionOf(BuildCatalog.Kind.Drill, Mat.Wood).grade);
        sim.FillRect(new RectInt((x + 40) * C, (y - 12) * C, 4 * C, 12 * C), hard, true);
        drills.Add(new Vector2Int(x + 40, y), Mat.Wood, _ => { });
        build.Free = false;
        lamps.Add(new Vector2Int(x - 40, y + 20), Mat.Coal).left = 0.5f;
        machines.Add(MachineKind.Sawmill, new Vector2Int(x - 10, y), 0, Mat.Wood);
        LookAt(At(0, 30), 4f);
        yield return Ticks(4f);
        Say("game=[" + string.Join("; ", Alerts.History.Select(e => $"{e.level} {e.text}")) + "]");
        sim.FillRect(new RectInt((x - 10) * C, y * C, 20 * C, 20 * C), 0);
        yield return Ticks(3f);
        Say("wreck=[" + string.Join("; ", Alerts.History.Where(e => e.level == Alerts.Level.Red).Select(e => e.text)) + "]");
        // a storage says so once when the last cube goes in, and again only after it has been emptied by a tenth
        Alerts.Clear();
        var full = machines.Add(MachineKind.Storage, new Vector2Int(x - 100, y), 0, Mat.Wood);
        int Told() => Alerts.History.Where(e => e.kind == Alerts.Kind.Storage).Sum(e => e.times);
        int room = full.Capacity;
        string fill = "";
        foreach (int have in new[] { room - 1, room, room - 1, room, room / 2, room }) { full.stock[Mat.Logs] = have; yield return Ticks(0.3f); fill += Told(); }
        Say($"full={fill} \"{Alerts.History.Find(e => e.kind == Alerts.Kind.Storage)?.text}\"");
        LookAt(At(400, 30), 4f);
        yield return Real(0.3f);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shotDir, "alert_game.png"));
        yield return null;
        Say("done");
    }
}
