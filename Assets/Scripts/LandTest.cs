using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

/// Autotest of the land (-landtest). `plots`: how many, `home`: columns of the first one from the middle of the world;
/// `lake`: where the lake of the first plot lies. `refused`: what was tried on foreign land and put up (0) of so many kinds;
/// `across`: the same over the border; `own`: a storage on the player's own ground. `click`: a click with a building in hand /
/// with nothing asks to buy. `poor`: with too little money nothing is bought. `far`: plots for sale at first and after the
/// one on the right is bought, and what was paid for one that does not lie next to the player's land. `paid`: what the plots cost. `then`: built
/// after buying. `belt`: a belt does not go over foreign ground. `save`: loaded with what was bought; `old`: a game without
/// this piece keeps what is built on. What the numbers have to be is in README.md.
public partial class SandboxApp
{
    bool landTest;
    string landLog = "";

    IEnumerator LandRun()
    {
        const int C = FluidSim.Cube, N = BuildCatalog.N;
        void Say(string s) { landLog += (landLog == "" ? "" : " ") + s; Debug.Log("land " + s); }
        void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"land_{name}.png"));
        void Look(float cx, float cy, float zoom) { ppc = zoom; LookAt(new Vector2(cx, cy) * C, zoom); }
        engine = false;
        NewWorld();
        yield return Ticks(1f);
        int home = FluidSim.CubesW / 2, y = GroundY;
        land.Everywhere = false;
        build.Free = false;
        ups.OpenAll();
        Say($"plots={Land.Count} home={Land.HomeFrom - home}..{Land.HomeTo - home}");
        var lake = ScenePresets.World.LakeList.Find(l => l.x0 > Land.HomeFrom && l.x1 < Land.HomeTo);
        Say(lake == null ? "lake=-" : $"lake={lake.x0 - home}..{lake.x1 - home}");
        Look(home, y, MinPpc);
        yield return Ticks(1f);
        Shot("home");
        yield return Ticks(0.3f);

        // a yard in the air on both sides of the right border, a storage at home to pay from
        int b = Land.HomeTo, up = y + 150;
        sim.FillRect(new RectInt((b - 100) * C, up * C, 200 * C, 60 * C), 0);
        sim.FillRect(new RectInt((b - 100) * C, (up - 4) * C, 200 * C, 4 * C), Mat.Dirt, true);
        var purse = machines.Add(MachineKind.Storage, new Vector2Int(b - 90, up), 0, Mat.Metal);
        purse.stock[Mat.Logs] = 200; purse.stock[Mat.Planks] = 200; purse.stock[Mat.Gravel] = 200; purse.stock[Mat.CopperIngot] = 200; purse.stock[Mat.IronIngot] = 150;
        Look(b, up + 20, 5f);
        yield return Ticks(0.5f);
        build.Select(BuildCatalog.Find(BuildCatalog.Kind.Storage));
        build.FreezeHover(new Vector2(b + 20, up + 10) * C);
        for (int f = 0; f < 20; f++) { build.RefreshHover(); yield return null; }

        var logi = BuildCatalog.Categories[6].items;
        (string name, Action<int> put)[] kinds =
        {
            ("storage", x => build.PlaceMachine(new Vector2Int(x, up), MachineKind.Storage, 0, Mat.Wood)),
            ("drill", x => build.PlaceDrill(new Vector2Int(x + 12, up), Mat.Wood)),
            ("wall", x => build.PlaceShape(new Vector2Int(x + 12, up + 20), BuildCatalog.Categories[0].items[0], 0, Mat.Wood)),
            ("trough", x => build.PlaceRun(new Run { a = new Vector2Int(x, up + 30), dx = 1, len = 16 }, logi[4], Mat.Wood)),
            ("valve", x => build.PlaceValve(new Vector2Int(x + 12, up + 36), logi[2], 0, Mat.Wood)),
            ("lamp", x => build.PlaceLamp(new Vector2Int(x + 13, up + 44), Mat.Wood)),
            ("turbine", x => build.PlaceTurbine(new Vector2(x + 8, up + 50) * C, 16f, Mat.Wood)),
            ("pole", x => build.PlacePole(new Vector2Int(x + 13, up + 24))),
            ("wire", x => build.PlaceWire(new Vector2(x, up + 26) * C, new Vector2(x + 14, up + 26) * C)),
            ("pipe", x => build.PlacePipe(new Vector2Int(x, up + 34), new Vector2Int(x + 14, up + 34), Mat.Copper)),
            ("device", x => build.PlaceDevice(new Vector2Int(x + 13, up + 40), DeviceKind.Lever)),
        };
        // ground that is not the player's, then half of it, then all his own
        string Tried(int x, out int done)
        {
            string s = ""; done = 0;
            foreach (var k in kinds)
            {
                int was = sites.List.Count + machines.List.Count + drills.List.Count;
                build.AsPlayer(() => k.put(x));
                if (sites.List.Count + machines.List.Count + drills.List.Count > was) { done++; s += (s == "" ? "" : "+") + k.name; }
            }
            return s;
        }
        int before = Things();
        int Things() => sites.List.Count + machines.List.Count + drills.List.Count + lamps.List.Count + pipes.Pipes.Count + power.Poles.Count + sim.Wheels.Count;
        string far = Tried(b + 30, out int n1), over = Tried(b - 8, out int n2);
        yield return Ticks(1f);                          // walls and troughs are read first
        Say($"refused={Things() - before}/{kinds.Length}{far} across={n2}{over}");
        var own = build.PlaceMachine(new Vector2Int(b - 40, up), MachineKind.Storage, 0, Mat.Wood);
        Say($"own={(own != null ? 1 : 0)}");

        // the mouse
        Shot("ghost");
        yield return Ticks(0.3f);
        build.Thaw();
        build.HandleWorld(new Vector2(b + 20, up + 10) * C, true, true);
        bool a1 = land.Asking; int asked = land.Asked;
        machines.Market.Coins = 150;
        yield return Ticks(0.3f);
        Shot("poor");
        yield return Ticks(0.3f);
        land.Accept();
        string poor = $"{machines.Market.Coins}{(land.Asking ? "" : "!")}";
        land.Close();
        build.HandleWorld(new Vector2(b - 60, up + 40) * C, false, false);
        bool a2 = land.Asking;
        build.Deselect();
        land.Ask(new Vector2Int(b + 20, up + 10));
        Say($"click={(a1 && !a2 && asked == Land.Home + 1 ? 1 : 0)}/{(land.Asking ? 1 : 0)} poor={poor}");
        machines.Market.Coins = 100000;
        yield return Ticks(0.3f);
        Shot("rich");
        yield return Ticks(0.3f);

        // a belt from home to home around nothing: over the border there is no way
        build.Select(logi[0]);
        build.PickMaterial(Mat.Stone);
        string Belt()
        {
            build.HandleWorld(new Vector2(b - 20.5f, up + 30.5f) * C, true, true);
            build.HandleWorld(new Vector2(b + 20.5f, up + 30.5f) * C, true, true);
            string r = land.Asking ? "asks" : build.Routing ? "goes" : "-";
            land.Close();
            return r;
        }
        for (int f = 0; f < 20; f++) { build.HandleWorld(new Vector2(b - 20.5f, up + 30.5f) * C, false, false); yield return null; }
        string shut = Belt();
        build.Deselect();

        // not the one after the next
        string Sale() => string.Join("", Enumerable.Range(0, Land.Count).Select(i => land.ForSale(i) ? "x" : "."));
        string sale = Sale();
        int purseWas = machines.Market.Coins;
        land.Ask(new Vector2Int(Land.Span(Land.Home + 2).from + 5, up));
        Look(b + Land.PlotW, up - 40, MinPpc * 1.5f);
        yield return Ticks(0.4f);
        Shot("far");
        yield return Ticks(0.3f);
        land.Accept();
        int farPaid = purseWas - machines.Market.Coins;
        land.Close();

        // bought one after another
        land.Ask(new Vector2Int(b + 20, up + 10));
        string paid = "";
        int next = Land.Home + 1;
        for (int k = 0; k < 5; k++)
        {
            int had = machines.Market.Coins;
            if (k > 0) land.Ask(new Vector2Int((Land.Span(k % 2 == 1 ? Land.Home - (k + 1) / 2 : Land.Home + 1 + k / 2).from) + 5, up));
            land.Accept();
            paid += (paid == "" ? "" : "/") + (had - machines.Market.Coins);
            if (k == 0) Say($"far={sale}>{Sale()}:{farPaid}");
        }
        Say($"paid={paid} next={land.Price}");
        var there = build.PlaceMachine(new Vector2Int(b + 30, up), MachineKind.Storage, 0, Mat.Wood);
        var both = build.PlaceMachine(new Vector2Int(b - 8, up), MachineKind.Storage, 0, Mat.Wood);
        Say($"then={(there != null ? 1 : 0) + (both != null ? 1 : 0)}");
        build.Select(logi[0]);
        for (int f = 0; f < 20; f++) { build.HandleWorld(new Vector2(b - 20.5f, up + 30.5f) * C, false, false); yield return null; }
        string open = Belt();
        build.Deselect();
        Say($"belt={shut}/{open}");
        Look(b, up - 40, 2.5f);
        yield return Ticks(0.5f);
        Shot("bought");
        yield return Ticks(0.3f);

        // saved and loaded; then the same file without this piece
        string dir = Path.Combine(Path.GetFullPath(shotDir), "saves");
        Directory.CreateDirectory(dir);
        string A = Path.Combine(dir, "land.fgs"), B = Path.Combine(dir, "old.fgs");
        string Mine() => string.Join("", Enumerable.Range(0, Land.Count).Select(i => land.Owns(new Vector2Int((Land.Span(i).from + Land.Span(i).to) / 2, 5)) ? "x" : "."));
        string was1 = Mine();
        yield return SaveAs(A);
        land.Clear();
        string none = Mine();
        yield return LoadFrom(A);
        Say($"save={was1}>{none}>{Mine()} next={land.Price}");
        var chunks = SaveFile.Read(A, out var info);
        chunks.Remove("land");
        SaveFile.Write(B, info, info.picture, chunks.Values.ToList());
        yield return LoadFrom(B);
        Say($"old={Mine()} next={land.Price}");
        Say("done");
        yield return new WaitForSecondsRealtime(1.2f);
        quitFrames = 3;
    }
}
