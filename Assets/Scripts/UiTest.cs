using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/// -uitest: the bars, the menu and an open section at several interface sizes. A picture of every state goes to
/// ui_NN_name.png, `overlaps` in the log lists panels that lie on each other or stick out of the screen.
public partial class SandboxApp
{
    bool uiTest;
    int uiStage;
    float uiNext;
    readonly StringBuilder uiLog = new StringBuilder();

    (string name, System.Action set)[] UiStates => new (string, System.Action)[]
    {
        ("plain", () => { }),
        ("heat", () => ShowHeat(true)),
        ("air_paused", () => { ShowAir(true); paused = true; }),
        ("section", () => { ShowAir(false); paused = false; build.Free = false; build.OpenCategory = 0; build.Select(BuildCatalog.Categories[0].Shown[0]); }),
        ("machines", () => { build.Free = true; build.OpenCategory = 1; build.Select(BuildCatalog.Categories[1].Shown[2]); }),
        ("film", () => { build.Deselect(); Films.Force = "sawmill"; }),
        ("belts", () => { Films.Force = null; build.OpenCategory = 6; build.Select(BuildCatalog.Categories[6].Shown[0]); }),
        ("turbine_of", () => Of(BuildCatalog.Kind.Turbine, Mat.Copper)),
        ("dynamo_of", () => Of(BuildCatalog.Kind.Dynamo, Mat.Steel)),
        ("wire_of", () => Of(BuildCatalog.Kind.Wire, Mat.Copper)),
        ("cell_of", () => Of(BuildCatalog.Kind.Accumulator, Mat.Metal)),
        ("cell2_of", () => Of(BuildCatalog.Kind.Accumulator, Mat.Gold)),
        ("trafo_of", () => Of(BuildCatalog.Kind.Transformer, Mat.Steel)),
        ("filter_valve", () => { build.ForceHoverMaterial = -1; build.Deselect(); build.OpenCategory = -1; FilterBench(); valves.Selected = valves.List[0]; }),
        ("filter_sensor", () => { valves.Selected = null; signals.Selected = signals.List[0]; }),
        ("filter_storage", () => { signals.Selected = null; machines.Selected = machines.List.Find(m => m.kind == MachineKind.Storage); }),
        ("filter_splitter", () => machines.Selected = machines.List.Find(m => m.kind == MachineKind.Splitter)),
        ("filter_pipe", () => { machines.Selected = null; pipes.Selected = pipes.Pipes[0]; }),
        ("log", () => { pipes.Selected = null; alerts.Open = true; }),
        ("debug", () => { alerts.Open = false; showDebug = true; }),
        ("menu", () => { showDebug = false; build.OpenCategory = -1; menu.Show(); }),
        ("settings", () => menu.Show(GameMenu.Page.Settings)),
        ("keys", () => menu.Show(GameMenu.Page.Keys)),
        ("newworld", () => menu.Show(GameMenu.Page.NewWorld)),
        ("save", () => menu.Show(GameMenu.Page.Save)),
        ("load", () => menu.Show(GameMenu.Page.Load)),
        ("upgrades", () => { menu.Close(); web.Toggle(); }),
        ("plain2", () => web.Toggle()),
    };

    /// The page of a material for that building.
    void Of(BuildCatalog.Kind kind, int mat)
    {
        build.OpenCategory = BuildCatalog.Categories.FindIndex(c => c.Shown.Exists(i => i.kind == kind));
        build.Select(BuildCatalog.Find(kind));
        build.ForceHoverMaterial = mat;
    }

    /// One of everything that has a list of materials to choose from; what burns is picked in each.
    void FilterBench()
    {
        if (machines.List.Count > 0) return;
        int x = (ScenePresets.Origin.x + ScenePresets.SceneW / 2) / FluidSim.Cube - 180, y = GroundY + 10;     // not in the lava of the engine
        build.Free = true;
        build.PlaceValve(new Vector2Int(x - 40, y + 4), BuildCatalog.Categories[6].Shown.Find(i => i.kind == BuildCatalog.Kind.Valve && i.filter), 0, Mat.Metal, v => valves.SetMask(v, MaterialDB.Fuels));
        machines.Add(MachineKind.Storage, new Vector2Int(x - 20, y), 0, Mat.Wood).ports.FindAll(p => p.output).ForEach(p => p.mask = MaterialDB.Fuels);
        machines.Add(MachineKind.Splitter, new Vector2Int(x + 20, y), 0, Mat.Wood);
        signals.Add(new Vector2Int(x + 34, y + 6), DeviceKind.Matter, null);
        build.PlacePipe(new Vector2Int(x + 50, y + 4), new Vector2Int(x + 50, y + 24), Mat.Copper);
    }

    static readonly float[] UiScales = { 1f, 1.5f };

    void UiTest(float t)
    {
        var states = UiStates;
        if (t < uiNext || uiStage >= states.Length * UiScales.Length * 2) return;
        uiNext = t + 0.25f;
        var (name, set) = states[uiStage / 2 % states.Length];
        float scale = UiScales[uiStage / 2 / states.Length];
        if (uiStage % 2 == 0)
        {
            GameSettings.Current.uiScale = scale;
            foreach (Alerts.Level level in System.Enum.GetValues(typeof(Alerts.Level)))      // the longest texts there are
                for (int k = 0; k < 2; k++)
                    Alerts.Tell(level == Alerts.Level.Red ? Alerts.Kind.Fire : level == Alerts.Level.Yellow ? Alerts.Kind.Flood : Alerts.Kind.Income, level,
                        level == Alerts.Level.White ? "+1250 монет: доски 96, медные слитки 12, железные слитки 40, стальные слитки 8" : "Вода мешает лентам: 3 места. Накройте крышей или выпарите нагревом (E)", key: level.ToString() + k);
            set();
        }
        else
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"ui_{uiStage / 2:00}_{name}.png"));
            if (!menu.Open && !web.Open) CheckRects(name + "@" + scale);
        }
        uiStage++;
        if (uiStage == states.Length * UiScales.Length * 2) uiLog.Append(" done");
    }

    void CheckRects(string state)
    {
        var all = new List<Rect>();
        build.AddRects(all);
        hud.AddRects(all);
        all.Add(guide.Panel);
        alerts.AddRects(all);
        if (showDebug) all.Add(panelRect);
        var screen = new Rect(0, 0, Ui.W, Ui.H);
        for (int i = 0; i < all.Count; i++)
        {
            var a = all[i];
            if (a.width <= 0) continue;
            if (a.x < 0 || a.y < 0 || a.xMax > screen.width || a.yMax > screen.height) uiLog.Append($" {state}:{i}out");
            for (int k = i + 1; k < all.Count; k++) if (all[k].width > 0 && a.Overlaps(all[k])) uiLog.Append($" {state}:{i}x{k}");
        }
    }
}
