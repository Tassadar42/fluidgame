using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

/// Stands in for UnityEngine.Input everywhere in the game (a class of the global namespace wins over a `using`): the real
/// mouse and keyboard, or with -remote <folder> those of a player who writes commands into a file.
public static class Input
{
    public static Vector3 mousePosition => Remote.On ? new Vector3(Remote.Mouse.x, Screen.height - Remote.Mouse.y) : UnityEngine.Input.mousePosition;
    public static Vector2 mouseScrollDelta => Remote.On ? Remote.Scroll : UnityEngine.Input.mouseScrollDelta;
    public static bool GetKey(KeyCode k) => Remote.On ? Remote.Held(k) : UnityEngine.Input.GetKey(k);
    public static bool GetKeyDown(KeyCode k) => Remote.On ? Remote.Down(k) : UnityEngine.Input.GetKeyDown(k);
    public static bool GetMouseButton(int b) => Remote.On ? Remote.Held(KeyCode.Mouse0 + b) : UnityEngine.Input.GetMouseButton(b);
    public static bool GetMouseButtonDown(int b) => Remote.On ? Remote.Down(KeyCode.Mouse0 + b) : UnityEngine.Input.GetMouseButtonDown(b);
    public static bool GetMouseButtonUp(int b) => Remote.On ? Remote.Up(KeyCode.Mouse0 + b) : UnityEngine.Input.GetMouseButtonUp(b);
}

/// The keys and the mouse of a remote player, and the events the panels (OnGUI) get from them.
public static class Remote
{
    public static bool On;
    public static Vector2 Mouse = new Vector2(800, 450);       // pixels, from the top left
    static Vector2 scroll;
    static int scrollAt;
    static readonly Dictionary<KeyCode, int> down = new Dictionary<KeyCode, int>(), up = new Dictionary<KeyCode, int>();      // the frame it happens in
    static readonly Queue<Event> events = new Queue<Event>();

    public static Vector2 Scroll => scrollAt == Time.frameCount ? scroll : Vector2.zero;
    public static bool Held(KeyCode k) => down.TryGetValue(k, out int f) && f <= Time.frameCount;
    public static bool Down(KeyCode k) => down.TryGetValue(k, out int f) && f == Time.frameCount;
    public static bool Up(KeyCode k) => up.TryGetValue(k, out int f) && f == Time.frameCount;

    static bool IsMouse(KeyCode k) => k >= KeyCode.Mouse0 && k <= KeyCode.Mouse2;

    /// From the next frame on.
    public static void Press(KeyCode k)
    {
        down[k] = Time.frameCount + 1;
        if (IsMouse(k)) events.Enqueue(new Event { type = EventType.MouseDown, button = k - KeyCode.Mouse0, mousePosition = Mouse, clickCount = 1 });
    }

    public static void Release(KeyCode k)
    {
        down.Remove(k);
        up[k] = Time.frameCount + 1;
        if (IsMouse(k)) events.Enqueue(new Event { type = EventType.MouseUp, button = k - KeyCode.Mouse0, mousePosition = Mouse, clickCount = 1 });
    }

    public static void Move(Vector2 to)
    {
        var by = to - Mouse;
        Mouse = to;
        for (var k = KeyCode.Mouse0; k <= KeyCode.Mouse2; k++)
            if (Held(k)) events.Enqueue(new Event { type = EventType.MouseDrag, button = k - KeyCode.Mouse0, mousePosition = to, delta = by });
    }

    public static void Wheel(float by)
    {
        scroll = new Vector2(0f, by); scrollAt = Time.frameCount + 1;
        events.Enqueue(new Event { type = EventType.ScrollWheel, mousePosition = Mouse, delta = new Vector2(0f, -3f * by) });
    }

    public static void Type(char c) => events.Enqueue(new Event { type = EventType.KeyDown, character = c, keyCode = KeyCode.None });
    public static void TypeKey(KeyCode k) => events.Enqueue(new Event { type = EventType.KeyDown, keyCode = k });

    /// Draws the panels. A waiting event takes the place of one repaint: between a layout and a repaint is where Unity itself
    /// sends events, the controls have their ids by then (in a layout they have none yet and no button would answer).
    public static void Gui(Action draw)
    {
        var real = Event.current;
        if (real.type == EventType.Repaint && events.Count > 0)
        {
            Event.current = events.Dequeue();
            aim = Event.current.mousePosition;
            try { draw(); } finally { Event.current = real; }
            return;
        }
        if (real.type != EventType.Layout && real.type != EventType.Repaint) return;      // whatever the real mouse does
        real.mousePosition = aim = Mouse;
        draw();
    }

    static Vector2 aim;
    /// Puts the mouse of the event being handled back where the player has it (see Ui.Matrix).
    public static void Aim() { if (On && Event.current != null) Event.current.mousePosition = GUI.matrix.inverse.MultiplyPoint3x4(aim); }
}

/// Plays the game for somebody without a mouse here (-remote <folder>): reads commands from <folder>/in.txt, one a line, does what
/// a hand would do and writes what came of it to <folder>/out.txt. What it can say of the world is what is on the screen.
/// Tools/remote.py sends the commands; they are listed there.
public partial class SandboxApp
{
    string remoteDir;
    float remotePlayed;             // s, without pauses

    static float Num(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    Vector2 PixelOf(float cx, float cy) { var w = new Vector2(cx, cy) * FluidSim.Cube; return new Vector2((w.x - viewPos.x) * ppc, Screen.height - (w.y - viewPos.y) * ppc); }

    IEnumerator RemoteRun()
    {
        string from = Path.Combine(remoteDir, "in.txt"), to = Path.Combine(remoteDir, "out.txt");
        Directory.CreateDirectory(remoteDir);
        while (true)
        {
            if (!GameClock.Paused) remotePlayed += Time.unscaledDeltaTime;
            yield return null;
            if (!File.Exists(from)) continue;
            string[] lines;
            try { lines = File.ReadAllLines(from, Encoding.UTF8); File.Delete(from); } catch (IOException) { continue; }
            var says = new StringBuilder();
            foreach (var line in lines)
            {
                var a = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (a.Length == 0 || a[0].StartsWith("#")) continue;
                var run = Do(a, line, says);
                while (true)
                {
                    bool more;
                    try { more = run.MoveNext(); }
                    catch (Exception e) { says.AppendLine($"! {line}: {e.Message}"); break; }
                    if (!more) break;
                    if (!GameClock.Paused) remotePlayed += Time.unscaledDeltaTime;
                    yield return run.Current;
                }
            }
            says.AppendLine($"[играю {remotePlayed / 60f:0.0} мин · мир {GameClock.Now / 60f:0.0} мин · {(GameClock.Paused ? "пауза" : "×" + GameClock.Speed)} · монет {machines.Market.Coins}{(build.Free ? " · БЕСПЛАТНО!" : "")}]");
            File.WriteAllText(to + ".tmp", says.ToString(), new UTF8Encoding(false));
            if (File.Exists(to)) File.Delete(to);
            File.Move(to + ".tmp", to);
        }
    }

    static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

    IEnumerator Do(string[] a, string line, StringBuilder says)
    {
        KeyCode Key(string s) => (KeyCode)Enum.Parse(typeof(KeyCode), s, true);
        Vector2 On(string x, string y)
        {
            var p = PixelOf(Num(x), Num(y));
            if (p.x < 0 || p.y < 0 || p.x >= Screen.width || p.y >= Screen.height) throw new Exception("за краем экрана");
            return p;
        }
        IEnumerator Click(KeyCode k)
        {
            for (int i = 0; i < 2; i++) yield return null;
            Remote.Press(k);
            for (int i = 0; i < 3; i++) yield return null;
            Remote.Release(k);
            for (int i = 0; i < 3; i++) yield return null;
        }
        IEnumerator Slide(Vector2 to, float seconds)
        {
            var was = Remote.Mouse;
            float t = 0f;
            while (t < 1f)
            {
                t = Mathf.Min(1f, t + Time.unscaledDeltaTime / Mathf.Max(0.01f, seconds));
                Remote.Move(Vector2.Lerp(was, to, t));
                yield return null;
            }
        }
        IEnumerator Drag(Vector2 p, Vector2 q, float seconds)
        {
            Remote.Move(p);
            for (int i = 0; i < 2; i++) yield return null;
            Remote.Press(KeyCode.Mouse0);
            for (int i = 0; i < 3; i++) yield return null;
            for (var s = Slide(q, seconds); s.MoveNext();) yield return null;
            for (int i = 0; i < 3; i++) yield return null;
            Remote.Release(KeyCode.Mouse0);
            for (int i = 0; i < 3; i++) yield return null;
        }
        IEnumerator go = null;
        switch (a[0])
        {
            // the hand
            case "mouse": Remote.Move(new Vector2(Num(a[1]), Num(a[2]))); go = Frames(2); break;
            case "at": Remote.Move(On(a[1], a[2])); go = Frames(2); break;
            case "slide": go = Slide(new Vector2(Num(a[1]), Num(a[2])), Num(a[3])); break;
            case "slideat": go = Slide(On(a[1], a[2]), Num(a[3])); break;
            case "click": if (a.Length > 2) Remote.Move(new Vector2(Num(a[1]), Num(a[2]))); go = Click(KeyCode.Mouse0); break;
            case "clickat": Remote.Move(On(a[1], a[2])); go = Click(KeyCode.Mouse0); break;
            case "rclick": go = Click(KeyCode.Mouse1); break;
            case "drag": go = Drag(new Vector2(Num(a[1]), Num(a[2])), new Vector2(Num(a[3]), Num(a[4])), a.Length > 5 ? Num(a[5]) : 0.4f); break;
            case "dragat": go = Drag(On(a[1], a[2]), On(a[3], a[4]), a.Length > 5 ? Num(a[5]) : 0.4f); break;
            case "press": Remote.Press(a.Length > 1 ? Key(a[1]) : KeyCode.Mouse0); go = Frames(2); break;
            case "release": Remote.Release(a.Length > 1 ? Key(a[1]) : KeyCode.Mouse0); go = Frames(3); break;
            case "key": go = Click(Key(a[1])); break;
            case "wheel": Remote.Wheel(Num(a[1])); go = Frames(2); break;
            case "type": foreach (char c in line.Substring(5)) Remote.Type(c); go = Frames(line.Length + 2); break;
            case "typekey": Remote.TypeKey(Key(a[1])); go = Frames(3); break;
            case "wait": for (float t = 0f; t < Num(a[1]); t += Time.unscaledDeltaTime) yield return null; break;
            // the camera: what dragging and the wheel do, at once
            case "cam":
                if (a.Length > 3) ppc = Mathf.Clamp(Num(a[3]), MinPpc, MaxPpc);
                camPos = new Vector2(Num(a[1]), Num(a[2])) * FluidSim.Cube - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
                ClampCamera();
                go = Frames(3);
                break;
            // what is on the screen
            case "shot":
            {
                string file = Path.GetFullPath(Path.Combine(remoteDir, a[1] + ".png"));
                if (File.Exists(file)) File.Delete(file);
                ScreenCapture.CaptureScreenshot(file);
                for (float t = 0f; t < 5f && !File.Exists(file); t += Time.unscaledDeltaTime) yield return null;
                go = Frames(4);
                break;
            }
            case "tip":
                for (float t = 0f; t < 1.2f && (t < 0.3f || tip.Text == null); t += Time.unscaledDeltaTime) yield return null;
                says.AppendLine("карточка: " + Plain(tip.Text ?? "пусто").Replace("\n", " | "));
                break;
            case "ghost": for (int k = 0; k < 4; k++) yield return null; says.AppendLine("призрак: " + build.InWords); break;
            case "map": for (var m = RemoteMap(a, says); m.MoveNext();) yield return null; break;
            case "state": RemoteState(says, a.Length > 1 ? a[1] : ""); break;
            case "log": foreach (var e in Alerts.History.Skip(Mathf.Max(0, Alerts.History.Count - (a.Length > 1 ? (int)Num(a[1]) : 10)))) says.AppendLine($"{e.when / 60.0:0.0} {e.level} {Plain(e.Text)}"); break;
            case "say": says.AppendLine(line.Substring(4)); break;
            case "save": saves.Save(Path.Combine(SaveSystem.Folder, a[1] + SaveFile.Extension), null, SaveSystem.Kind.Named, a[1], ok => says.AppendLine(ok ? "сохранено" : "не сохранено")); go = Frames(60); break;
            case "quit": Application.Quit(); break;
            default: throw new Exception("нет такой команды");
        }
        if (go != null) while (go.MoveNext()) yield return null;
    }

    static string Plain(string s) => System.Text.RegularExpressions.Regex.Replace(s, "<[^>]+>", "");

    static readonly Dictionary<int, char> Signs = new Dictionary<int, char>
    {
        [Mat.Stone] = '#', [Mat.Basalt] = 'B', [Mat.Dirt] = 'd', [Mat.Wood] = 'W', [Mat.Leaves] = 'l', [Mat.Sand] = 's', [Mat.LooseDirt] = ',', [Mat.Gravel] = '.', [Mat.Logs] = 'L', [Mat.Litter] = '"',
        [Mat.Copper] = 'C', [Mat.CopperOre] = 'c', [Mat.IronVein] = 'F', [Mat.IronOre] = 'f', [Mat.Coal] = 'K', [Mat.CoalLump] = 'k', [Mat.Charcoal] = 'h', [Mat.Ash] = 'a', [Mat.Planks] = 'p',
        [Mat.GoldVein] = 'G', [Mat.GoldOre] = 'g', [Mat.Slate] = 'S', [Mat.Limestone] = 'N', [Mat.Quartzite] = 'Q', [Mat.Obsidian] = 'O', [Mat.Metal] = 'M', [Mat.Steel] = 'X', [Mat.Gold] = 'U', [Mat.Glass] = 'x',
        [Mat.WaterSand] = 'w', [Mat.OilRock] = 'o', [Mat.Spring] = '^', [Mat.Sapling] = 'y', [Mat.BasaltGravel] = ':', [Mat.SlateRubble] = ':', [Mat.LimestoneRubble] = ':', [Mat.CleanSand] = 's', [Mat.GlassMix] = 's', [Mat.PressedClay] = ':', [Mat.RawBrick] = 'b', [Mat.Brick] = 'b', [Mat.BrickWall] = 'H', [Mat.Concrete] = 'C', [Mat.CleanOre] = 'u', [Mat.QuartziteRubble] = ':', [Mat.ObsidianRubble] = ':',
        [Mat.CopperIngot] = 'i', [Mat.IronIngot] = 'i', [Mat.SteelIngot] = 'i', [Mat.GoldIngot] = 'i', [Mat.GlassIngot] = 'i', [Mat.AluminiumIngot] = 'i',
        [Mat.BauxiteVein] = 'A', [Mat.SetBauxite] = 'A', [Mat.Bauxite] = 'e', [Mat.Aluminium] = 'I', [Mat.Coke] = 'j', [Mat.Graphite] = 'q', [Mat.CokeRod] = 'J', [Mat.GraphiteRod] = 'J', [Mat.Carbide] = 'J', [Mat.Plastic] = 'z', [Mat.UraniumVein] = 'V', [Mat.UraniumOre] = 'v', [Mat.Uranium] = 'u', [Mat.SpentFuel] = 'n',
    };

    /// map left bottom width height [step]: cubes as letters, only those that are on the screen and not in the dark ('?').
    IEnumerator RemoteMap(string[] a, StringBuilder says)
    {
        const int C = FluidSim.Cube;
        int x0 = Mathf.Max(0, (int)Num(a[1])), y0 = Mathf.Max(0, (int)Num(a[2])), w = (int)Num(a[3]), h = (int)Num(a[4]), step = a.Length > 5 ? (int)Num(a[5]) : 1;
        // no further than the screen shows
        int left = Mathf.CeilToInt(viewPos.x / C), low = Mathf.CeilToInt(viewPos.y / C), right = Mathf.FloorToInt((viewPos.x + Screen.width / ppc) / C), high = Mathf.FloorToInt((viewPos.y + Screen.height / ppc) / C);
        int x1 = Mathf.Min(x0 + w, right, FluidSim.CubesW), y1 = Mathf.Min(y0 + h, high, FluidSim.CubesH);
        x0 = Mathf.Max(x0, left); y0 = Mathf.Max(y0, low);
        w = x1 - x0; h = y1 - y0;
        if (w <= 0 || h <= 0) { says.AppendLine("map: за краем экрана"); yield break; }
        var mats = new uint[w * h]; var flags = new uint[w * h]; var seen = new uint[w * h];
        int asked = 0, got = 0, rows = Mathf.Max(1, FluidSim.BlockCubes / w);
        for (int y = 0; y < h; y += rows)
        {
            int at = y, n = Mathf.Min(rows, h - y);
            asked++;
            sim.ReadBlock(x0, y0 + y, w, n, (m, f) => { Array.Copy(m, 0, mats, at * w, n * w); Array.Copy(f, 0, flags, at * w, n * w); got++; }, () => got++);
            yield return null;
        }
        for (int y = 0; y < h; y++) { int at = y; asked++; sim.ReadSight(x0, y0 + y, w, s => { Array.Copy(s, 0, seen, at * w, w); got++; }); }
        for (int k = 0; k < 300 && got < asked; k++) yield return null;
        char Sign(int i)
        {
            if (!FluidSim.IsSeen(seen[i])) return '?';
            uint f = flags[i];
            int m = (int)(mats[i] & 0xffu);
            if (m == 0) return (f & FluidSim.BlockWet) != 0 ? '~' : ' ';
            if ((f & BuildCatalog.FlagConveyor) != 0) return '=';
            char c = Signs.TryGetValue(m, out char s) ? s : '*';
            return c;
        }
        // the rarest thing in a block of `step` cubes speaks for it
        const string Rank = "GgOFfTtCcKkUXbMihpLWloQNSxw^y=\"asB#d.:,~? *";
        says.AppendLine($"карта x {x0}..{x1 - 1}, y сверху {y0 + (h - 1) / step * step}{(step > 1 ? $", знак = {step}×{step}" : "")}");
        for (int y = (h - 1) / step * step; y >= 0; y -= step)
        {
            var row = new StringBuilder();
            for (int x = 0; x < w; x += step)
            {
                char best = '*'; int bestRank = 999;
                for (int dy = 0; dy < step && y + dy < h; dy++)
                    for (int dx = 0; dx < step && x + dx < w; dx++) { char c = Sign((y + dy) * w + x + dx); int r = Rank.IndexOf(c); if (r >= 0 && r < bestRank || best == '*') { best = c; bestRank = r < 0 ? 998 : r; } }
                row.Append(best);
            }
            says.AppendLine($"{y0 + y,4} {row.ToString().TrimEnd()}");
        }
    }

    /// What the panels, the info view and the cards say, in one go.
    void RemoteState(StringBuilder says, string what)
    {
        string Items(int[] of) => string.Join(", ", Enumerable.Range(1, Mat.Count - 1).Where(m => of[m] > 0).Select(m => $"{MaterialDB.Names[m]} {of[m]}"));
        says.AppendLine($"вид {(viewPos.x / FluidSim.Cube):0},{(viewPos.y / FluidSim.Cube):0} +{Screen.width / ppc / FluidSim.Cube:0}×{Screen.height / ppc / FluidSim.Cube:0} ppc={ppc:0.0} · инструмент {tools.Current} · в крюке {(tools.Held > 0 ? $"{MaterialDB.Names[tools.HeldMat]} {tools.Held}" : "пусто")}/{tools.HandCapacity} · стройка {(build.Active ? build.Selected?.name : "-")} · выстрел через {machines.Market.Left:0} с · потрачено {machines.Market.Spent}{(weather.Raining ? " · дождь" : "")}");
        says.AppendLine("на складах: " + string.Join(", ", MachineSystem.StorageItems.Where(m => machines.InStorages(m) > 0).Select(m => $"{MaterialDB.Names[m]} {machines.InStorages(m)}")));
        if (guide.Current != null && guide.Visible) says.AppendLine($"обучение {guide.State}: {guide.Current.title} — {Plain(guide.Current.text)}{(guide.Current.count != null ? $" [{guide.Current.count()}]" : "")}");
        says.AppendLine("стройка: " + build.InWords);
        foreach (var e in Alerts.History.Where(e => e.Shown)) says.AppendLine($"журнал: {e.level} {Plain(e.Text)}{(e.places.Count > 0 ? $" @{e.places[0].area.center / FluidSim.Cube}" : "")}");
        if (what == "short") return;
        foreach (var s in sites.List) says.AppendLine($"план {s.name}{(s.ready != null && !s.ready() ? " (ждёт опоры)" : "")} @{s.cubes.x},{s.cubes.y} {s.cubes.width}×{s.cubes.height}: {MaterialDB.Names[s.item]} {s.have}/{s.need}{(s.alsoNeed > 0 ? $", {MaterialDB.Names[s.also]} {s.alsoHave}/{s.alsoNeed}" : "")}");
        foreach (var d in drills.List) says.AppendLine($"{d.Name} ({MaterialDB.Names[d.mat]}) @{d.pos.x},{d.pos.y}: {Plain(d.Status)} · глубина {d.Depth} бл. · {Items(d.load)}");
        foreach (var m in machines.List)
        {
            string more = m.planter?.status ?? m.well?.status ?? m.column?.status ?? m.burner?.status ?? "";
            says.AppendLine($"{MachineSystem.NameOf(m.kind)} ({MaterialDB.Names[m.mat]}) @{m.origin.x},{m.origin.y} {m.Size.x}×{m.Size.y}: {Items(m.stock)}{(m.output.Any(k => k > 0) ? " → " + Items(m.output) : "")}{(m.lacks != null ? $" · нет: {m.lacks}" : "")}{(m.recipe != null ? $" · сделано {m.crafted}" : "")}{(m.Wants > 0f ? $" · ток {m.Power * 100f:0}% из {m.Wants:0} Вт" : "")}{(m.kind == MachineKind.Accumulator ? $" · заряд {m.charge:0} Дж" : "")}{(more != "" ? " · " + Plain(more).Replace("\n", " ") : "")}{string.Concat(m.fluids.Select(f => $" · {f.name}@{f.at.x},{f.at.y} {f.tank.Total}/{f.cap}"))}");
        }
        foreach (var l in sim.Wheels.List) says.AppendLine($"Турбина @{l.center.x / 2:0},{l.center.y / 2:0} r{l.radius / 2:0}: {l.Rpm:0.0} об/мин{(l.dynamo != 0 ? $", динамо {l.watts:0} Вт" : "")}");
        foreach (var n in power.Nets) says.AppendLine($"сеть {PowerSystem.LevelText(n.level)}: может {n.could:0} Вт, просят {n.asked:0}, теряется {n.lost:0.0}, запас {n.stored:0}/{n.room:0} Дж");
        foreach (var l in power.Wires) if (l.Load > 0.5f) says.AppendLine($"провод ({MaterialDB.Names[l.mat]}) @{l.from.x / 2:0},{l.from.y / 2:0} → {l.to.x / 2:0},{l.to.y / 2:0}: {l.amps:0.0} А, загрузка {l.Load * 100f:0}%, нагрев {l.heat * 100f:0}%");
        foreach (var m in machines.List) if (m.trafo != null) says.AppendLine($"трансформатор @{m.origin.x},{m.origin.y}: {Plain(machines.TrafoStatus(m))}");
        foreach (var p in power.Poles) if (p.sw != null) says.AppendLine($"выключатель @{p.pos.x},{p.pos.y}: {(p.sw.Closed ? "замкнут" : p.sw.tripped ? "сработал" : "разомкнут")}, {p.sw.amps:0.0} А");
        foreach (var t in tubes.List) says.AppendLine($"Пневмотруба ({MaterialDB.Names[t.mat]}) @{t.points[0].x},{t.points[0].y} → {t.points[t.points.Count - 1].x},{t.points[t.points.Count - 1].y}: в пути {t.items.Count}, приехало {t.sent}, ток {t.Power * 100f:0}%, берёт {t.Wants * t.Power:0.#} Вт");
        foreach (var u in pipes.Pumps) says.AppendLine($"Насос @{u.at.x},{u.at.y}: {(!u.busy ? "поднимать нечего" : u.Runs ? "работает" : "стоит")}, ток {u.Power * 100f:0}%, берёт {u.Wants * u.Power:0} Вт");
        if (lamps.List.Count > 0) says.AppendLine($"ламп {lamps.List.Count}, горят {lamps.List.Count(l => l.Lit)}");
        if (what == "ups") foreach (var u in ups.List) says.AppendLine($"  {u.id}: {u.name} {u.level}/{u.max}{(u.Maxed ? "" : $" цена {u.Price}")}{(u.Unlocked ? "" : " (закрыт)")}{(web.Open ? $" @{web.NodeRect(u).center * Ui.Scale}" : "")}");
    }
}
