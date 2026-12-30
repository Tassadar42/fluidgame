using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// Short films in the hints of the build menu and the guide. A film is one picture, Assets/StreamingAssets/clips/<id>.jpg:
/// 60 frames of 320 x 200, six in a row, from the top left. It is read when it is first asked for.
public static class Films
{
    public const int W = 320, H = 200, Columns = 6, Rows = 10, Frames = Columns * Rows, Rate = 12;
    const int Keep = 4;             // sheets in memory, 15 MB each

    class Sheet { public string id; public Texture2D tex; public float began, last; }
    static readonly List<Sheet> sheets = new List<Sheet>();
    static readonly Dictionary<string, bool> known = new Dictionary<string, bool>();

    public static string Folder => Path.Combine(Application.streamingAssetsPath, "clips");
    public static string PathOf(string id) => Path.Combine(Folder, id + ".jpg");

    /// Tests: this film's hint is open whatever the mouse does.
    public static string Force;

    public static bool Has(string id)
    {
        if (id == null) return false;
        if (!known.TryGetValue(id, out bool there)) known[id] = there = File.Exists(PathOf(id));
        return there;
    }

    /// The film on, from its beginning whenever it was out of sight.
    public static void Draw(Rect r, string id)
    {
        if (Event.current.type != EventType.Repaint) return;
        var s = sheets.Find(k => k.id == id) ?? Load(id);
        if (s == null) return;
        float now = Time.unscaledTime;
        if (now - s.last > 0.3f) s.began = now;
        s.last = now;
        int f = (int)((now - s.began) * Rate) % Frames;
        // half a pixel in: the next frame must not show at the edge
        const float SW = W * Columns, SH = H * Rows;
        GUI.DrawTextureWithTexCoords(r, s.tex, new Rect((f % Columns * W + 0.5f) / SW, 1f - ((f / Columns + 1) * H - 0.5f) / SH, (W - 1) / SW, (H - 1) / SH));
        Gfx.Frame(r, new Color(1f, 1f, 1f, 0.15f));
    }

    static Sheet Load(string id)
    {
        if (!Has(id)) return null;
        var t = new Texture2D(2, 2, TextureFormat.RGB24, false) { wrapMode = TextureWrapMode.Clamp };
        try { if (!t.LoadImage(File.ReadAllBytes(PathOf(id)), true)) throw new IOException("not a picture"); }
        catch (Exception e) { Debug.LogWarning($"film {id}: {e.Message}"); known[id] = false; return null; }
        if (sheets.Count >= Keep)
        {
            var old = sheets.OrderBy(k => k.last).First();
            UnityEngine.Object.Destroy(old.tex);
            sheets.Remove(old);
        }
        var s = new Sheet { id = id, tex = t, last = -1f };
        sheets.Add(s);
        return s;
    }

    /// One line under each film.
    public static readonly Dictionary<string, string> Captions = new Dictionary<string, string>
    {
        ["chop"] = "Держите кнопку на стволе внизу: дерево падает целиком",
        ["grab"] = "Зажмите над брёвнами, отпустите над складом",
        ["dig"] = "Камень — 6 ударов; щебень и землю носит крюк",
        ["storage"] = "Принимает всё, отдаёт то, что отмечено на выходе",
        ["sawmill"] = "Брёвна въезжают слева, доски выезжают справа",
        ["launcher"] = "Копит груз и раз в минуту стреляет: приходят монеты",
        ["nursery"] = $"{Recipes.Nursery[0].inCount[0]} веток — один саженец",
        ["planter"] = "Сажает, ждёт, рубит и поднимает брёвна в чашу",
        ["forester"] = "Ряд — одно здание: саженцы снизу, дерево — сверху",
        ["conveyor"] = "Клики — начало, поворот, конец: путь найдётся сам",
        ["tube"] = "Провод к любому месту трубы — и груз поехал",
        ["drill"] = "Бурит вниз, породу ссыпает в чашу, лента увозит",
        ["smelter"] = "Внизу горят дрова, над ними на камне плавится руда",
        ["ironSmelter"] = "Та же печь, но на угле: жара хватает и на железо",
        ["charcoal"] = "Горит — засыпали землёй: без воздуха выйдет уголь",
        ["boiler"] = "Пар бьёт из щели котла и крутит турбину",
        ["caster"] = "Клапан выпускает расплав, машина льёт из него слитки",
        ["copper"] = "Рыжие жилы — медь: копайте вниз и вешайте лампы",
        ["splitter"] = "Один поток — на две ленты поровну",
        ["doser"] = "4 железа и 1 уголь в секунду: на общей ленте выходит шихта для стали",
        ["crusher"] = "Щебень сверху — песок на обе ленты",
        ["dynamo"] = "Колесо крутит ротор, катушки дают ток: бур втрое быстрее",
        ["wire"] = "Клик по зажиму, клик по другому — бур втрое быстрее",
        ["switch"] = "Рычаг вниз — линия разомкнута, бур остаётся без тока",
        ["transformer"] = "100 В → 500 В: центрифуги получают свой ток",
        ["pole"] = "Опора держит провод, когда далеко",
        ["accumulator"] = "Лишний ток копится и кормит бур, когда колесо стоит",
        ["crossing"] = "Два потока крест-накрест и не смешиваются",
        ["valve"] = "Пропускает только по стрелке",
        ["valveFilter"] = "Люк на ленте: отмеченное проваливается, остальное едет",
        ["turbine"] = "Струя воды или пара крутит колесо",
        ["well"] = "Бурит до воды или нефти и качает наверх",
        ["pipe"] = "Бак повыше гонит воду сам: внизу бьёт фонтан",
        ["tap"] = "Вода дошла до датчика — вентиль закрыл трубу",
        ["pump"] = "Наверх — насосом: 80 кубов на один",
        ["burner"] = "Топливо по трубе, пламя греет то, что над ним",
        ["column"] = "Нефть кипит: мазут внизу, дизель, бензин, газ",
        ["lamp"] = "Повесьте лампу — пещеру станет видно",
        ["belts"] = "Склад, лесопилка, пушка: дальше всё едет само",
        ["bigDrill"] = "Шахта втрое шире, тока — вдвое больше",
        ["gate"] = "Балка держит песок; потяните её мышью — высыплется",
        ["drive"] = "Возит блоки перед собой; песок расступается",
        ["mixer"] = "Земля и вода — глина в трубу, песок на ленту",
        ["enricher"] = "Руда слева; топливо снизу справа, щебень сверху",
        ["bigTurbine"] = "Струя нужна сильная, зато тока в разы больше",
        ["mirrors"] = "Наведите на котёл: солнце медленно греет воду",
        ["cooler"] = "Слева вода остывает, справа греется",
        ["emitter"] = "Раскалённый излучатель светит на стекло",
        ["photo"] = "Свет проходит сквозь стекло, ток идёт к буру",
        ["windTurbine"] = "Чем выше и просторнее, тем больше тока",
        ["knife"] = "Рубильник включён, просвет до 6 кубов — горит дуга",
        ["electrode"] = "Под дугой боксит становится алюминием",
        ["signal"] = "Рычаг, провод — и заслонка слушается сигнала",
        ["deviceHeat"] = "Вода холодная — горелка горит, нагрелась — погасла",
        ["deviceMatter"] = "Песок дошёл до отметки — заслонка закрылась",
        ["deviceGauge"] = "Склад пустеет — датчик поднимает тревогу",
        ["deviceTimer"] = "Мигает: заслонка открывается и закрывается по часам",
    };

    /// The film of a building in the menu.
    public static string Of(BuildCatalog.Item it) => it.kind switch
    {
        BuildCatalog.Kind.Shape => null,
        BuildCatalog.Kind.Valve => it.filter ? "valveFilter" : "valve",
        BuildCatalog.Kind.Device => it.device == DeviceKind.Lever ? "signal" : it.device == DeviceKind.Siren ? "deviceGauge" : "device" + it.device,
        _ => char.ToLowerInvariant(it.kind.ToString()[0]) + it.kind.ToString().Substring(1),
    };

    /// The mark in the corner of a button; true while the mouse is on it.
    public static bool Badge(string id, Rect button, Vector2 mouse)
    {
        var r = new Rect(button.xMax - 19, button.y + 3, 16, 16);
        bool on = r.Contains(mouse) || id == Force;
        Gfx.Fill(r, on ? Ui.Gold : new Color(0.1f, 0.12f, 0.15f, 0.9f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.8f));
        var c = on ? new Color(0.1f, 0.1f, 0.1f) : Ui.Gold;
        for (int i = 0; i < 4; i++) Gfx.Fill(new Rect(r.x + 5 + i * 2, r.y + 4 + i, 2, 8 - 2 * i), c);      // a triangle: play
        return on;
    }

    /// The film with its line, by the side of `anchor` like Ui.Popup.
    public static void Popup(string id, Rect anchor)
    {
        const float P = 8f;
        float w = W + 2 * P, h = H + 2 * P + 22f;
        var r = anchor.x > Ui.W - 300f ? new Rect(anchor.x - w - 8, anchor.y, w, h) : new Rect(anchor.center.x - w * 0.5f, anchor.y - h - 8, w, h);
        r = Ui.Clamp(r);
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.96f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.6f));
        Draw(new Rect(r.x + P, r.y + P, W, H), id);
        caption ??= new GUIStyle(GUI.skin.label) { fontSize = 12, alignment = TextAnchor.MiddleCenter };
        GUI.Label(new Rect(r.x + 4, r.yMax - 26, w - 8, 22), Captions.TryGetValue(id, out var t) ? t : "", caption);
    }
    static GUIStyle caption;
}

/// Shooting them: -clip <id|all> -clipdir <folder> (Tools/make_clips.ps1). Every scene is put up by code in an empty
/// world, so all films can be shot again after a change of the graphics. How to add one: docs/CLIPS.md.
public partial class SandboxApp
{
    class Scene
    {
        public Vector2 mid;             // cubes: the middle of the picture
        public float wide;              // cubes across it
        public float warm = 3f;         // seconds before the camera runs
        public int step = 5;            // ticks per frame of the film: 5 is real time
        public Action<float> live;      // every tick, t: seconds since the camera runs (before it: negative)
        public bool land;               // in the generated world, not an empty one
        public Action build;
    }

    /// A wheel with a dynamo over the ground at `x`, an electric drill `far` cubes on, an accumulator between them.
    void PowerScene(int x, int y, int far, bool cell, bool wired)
    {
        build.Free = false;         // no current for nothing
        sim.Wheels.Add(new Vector2(x, y + 17) * FluidSim.Cube, 26f, 6, Mat.Metal);
        var w = sim.Wheels.List[0];
        power.SetDynamo(w, Mat.Metal);
        drills.Add(new Vector2Int(x + far + 4, y), Mat.Metal, _ => { });
        LayBelt(x + far + 9, y + DrillSystem.Floor, 40);
        Vector2 a = PowerSystem.ClampOf(w).Value, b = PowerSystem.ClampOf(drills.List[0]).Value;
        var c = cell ? machines.Add(MachineKind.Accumulator, new Vector2Int(x + far - 6, y), 0, Mat.Metal) : null;
        if (!wired) return;
        if (cell) { power.AddWire(a, PowerSystem.ClampOf(c).Value); power.AddWire(PowerSystem.ClampOf(c).Value, b); }
        else power.AddWire(a, b);
    }

    /// White-hot graphite with an emitter on its right side for every eight cubes of height, a photocell `gap` cubes off, ribs of copper behind that.
    List<Machine> Glowing(int x, int y, int gap, int pairs, bool glass)
    {
        const int C = FluidSim.Cube, L = MachineSystem.ShineL;
        void Put(int cx, int cy, int w, int h, int mat) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat);
        sim.FillAt(new RectInt(x, y, 14, L * pairs), Mat.GraphiteRod, 2900f);
        var cells = new List<Machine>();
        int at = x + 14, to = at + MachineSystem.EmitterT + gap;
        for (int k = 0; k < pairs; k++)
        {
            machines.Add(MachineKind.EmitterSide, new Vector2Int(at, y + L * k), 0, Mat.GraphiteRod);
            cells.Add(machines.Add(MachineKind.PhotoSide, new Vector2Int(to, y + L * k), 0, Mat.Gold));
        }
        for (int f = 0; f < L * pairs; f += 3) Put(to + MachineSystem.PhotoT, y + f, 8, 1, Mat.Copper);
        if (glass) Put(to - 6, y, 1, L * pairs + 2, Mat.Glass);
        return cells;
    }

    string clipIds, clipDir = "clips";
    bool filming;
    Vector2? filmMouse;                 // the player's hand in a film

    Dictionary<string, Scene> Scenes()
    {
        const int C = FluidSim.Cube;
        int x = EngineX(0) + ScenePresets.SceneW / C / 2, y = GroundY;
        void Fill(int cx, int cy, int w, int h, int mat) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, MaterialDB.IsPowder(mat));
        void Rock(int cx, int cy, int w, int h, int mat) => sim.FillRect(new RectInt(cx * C, cy * C, w * C, h * C), mat, true);     // natural: can be dug, drilled, planted on
        void Ground() { Rock(x - 90, y - 40, 180, 40, Mat.Stone); Rock(x - 90, y - 6, 180, 6, Mat.Dirt); }
        // something every `every` seconds from the start of the scene
        Action<float> Feed(float every, Action what) { float next = float.MinValue; return t => { if (next == float.MinValue) next = t + 0.4f; if (t < next) return; next += every; what(); }; }
        Action<float> Both(params Action<float>[] all) => t => { foreach (var a in all) a(t); };
        Action<float> Once(float at, Action what) { bool did = false; return t => { if (did || t < at) return; did = true; what(); }; }
        // the smelter of -smelttest, already hot: a stone chamber with a stone belt for a floor, logs fall into it on the left; over it
        // one cube of stone with the ore on it; a filter valve lets the copper out to the casting machine, another one the ash
        void Smelter(int bx, int by, bool iron = false)
        {
            int ore = iron ? Mat.IronOre : Mat.CopperOre, melt = iron ? Mat.MoltenMetal : Mat.MoltenCopper;
            float more = iron ? 450f : 0f;
            void Box(int x0, int y0, int x1, int y1, int mat, float? temp = null) => sim.FillRect(new RectInt((bx + x0) * C, (by + y0) * C, (x1 - x0 + 1) * C, (y1 - y0 + 1) * C), mat, MaterialDB.IsPowder(mat), temp);
            Box(-16, -4, 19, -1, Mat.Stone, 500f); Box(-16, 0, -13, 6, Mat.Stone); Box(-8, 4, -1, 7, Mat.Stone, 700f);
            Box(-4, 8, -1, 19, Mat.Stone, 700f); Box(12, 4, 15, 7, Mat.Stone, 700f); Box(12, 12, 15, 19, Mat.Stone, 600f); Box(4, 16, 11, 19, Mat.Stone, 600f);
            Box(0, 9, 11, 9, Mat.Stone, 1230f + more);
            LayBelt(bx - 12, by, 24); LayBelt(bx + 46, by, 30);
            LayBelt(bx - 40, by + 16, 28); LayBelt(bx + 4, by + 20, 40, -1);
            var logi = BuildCatalog.Categories[6].items;
            BuildCatalog.Item plain = logi.Find(i => i.kind == BuildCatalog.Kind.Valve && !i.filter), filter = logi.Find(i => i.kind == BuildCatalog.Kind.Valve && i.filter);
            build.PlaceValve(new Vector2Int(bx - 12, by + 4), plain, 0, Mat.Stone);
            build.PlaceValve(new Vector2Int(bx, by + 16), plain, 0, Mat.Stone);
            build.PlaceValve(new Vector2Int(bx + 12, by), filter, 3, Mat.Stone, v => valves.SetMask(v, 1ul << Mat.Ash));
            build.PlaceValve(new Vector2Int(bx + 12, by + 8), filter, 3, Mat.Stone, v => valves.SetMask(v, 1ul << melt));
            Box(12, 8, 12, 9, Mat.Stone, 1150f + more);
            build.PlaceRun(new Run { a = new Vector2Int(bx + 16, by + 9), dx = 1, slope = -1, len = 6, flow = 1 }, Array.Find(BuildCatalog.Categories[0].items.ToArray(), i => i.line && i.diagonal), Mat.Stone);
            var m = machines.Add(MachineKind.Caster, new Vector2Int(bx + 22, by), 0, Mat.Metal);
            m.recipe = Array.Find(Recipes.Caster, r => r.inMat[0] == melt); m.stock[melt] = 30;
            Box(1, 1, 10, 3, iron ? Mat.Charcoal : Mat.Logs, 900f + more);
            Box(0, 10, 11, 13, melt, 1300f + more); Box(1, 14, 8, 14, ore, 1000f + more);
        }
        Action<float> FeedSmelter(int bx, int by, bool iron = false) => Both(t => { if (t < -4f) sim.Ignite(new Vector2(bx + 2 + Mathf.Abs((int)(t * 4f)) % 3 * 4, by + 2) * C, 12f, 560f, 150f); }, Feed(1.1f, () => Fill(bx - 30, by + 17, 1, 1, iron ? Mat.Charcoal : Mat.Logs)), Feed(1.1f, () => Fill(bx + 34, by + 21, 1, 1, iron ? Mat.IronOre : Mat.CopperOre)));
        void Hand(PlayerTools.Tool tool, Vector2 at) { tools.Current = tool; filmMouse = at * C; }
        var tree = Vector2Int.zero;
        int clicks = 0;

        return new Dictionary<string, Scene>
        {
            ["storage"] = new Scene { mid = new Vector2(x, y + 8.5f), wide = 48, warm = 18f,
                build = () =>
                {
                    Ground();
                    var s = machines.Add(MachineKind.Storage, new Vector2Int(x - 12, y), 0, Mat.Wood);
                    s.stock[Mat.Gravel] = 60; s.stock[Mat.Logs] = 40; s.stock[Mat.Sand] = 30;
                    s.ports[3].mask = 1ul << Mat.Gravel;
                    LayBelt(x - 32, s.ports[1].cube.y - 1, 20); LayBelt(x + 12, s.ports[3].cube.y - 1, 24);
                },
                live = Feed(3f, () => { Fill(x - 31, y + 13, 1, 1, Mat.Logs); Fill(x - 29, y + 13, 1, 1, Mat.Gravel); Fill(x - 27, y + 13, 1, 1, Mat.Sand); }) },
            ["sawmill"] = new Scene { mid = new Vector2(x, y + 5), wide = 36, warm = 18f,
                build = () => { Ground(); machines.Add(MachineKind.Sawmill, new Vector2Int(x - 8, y), 0, Mat.Copper); LayBelt(x - 30, y, 22); LayBelt(x + 8, y, 26); },
                live = Feed(1.4f, () => Fill(x - 28, y + 1, 1, 1, Mat.Logs)) },
            ["launcher"] = new Scene { mid = new Vector2(x, y + 21), wide = 74, warm = 7f, step = 6,
                build = () =>
                {
                    Ground();
                    var g = machines.Add(MachineKind.Launcher, new Vector2Int(x - 12, y), 0, Mat.Stone);
                    g.stock[Mat.Planks] = 40; machines.Market.Demands[0].loaded = 40;
                    LayBelt(x - 45, g.ports[0].cube.y - 1, 33); LayBelt(x + 12, g.ports[2].cube.y - 1, 33, -1);
                },
                live = Both(Feed(1f, () => { Fill(x - 44, y + 1, 2, 1, Mat.Planks); Fill(x + 42, y + 1, 2, 1, Mat.Planks); }), Once(-6.9f, () => machines.Market.Left = 6.9f + 2.4f)) },
            ["nursery"] = new Scene { mid = new Vector2(x, y + 5), wide = 36, warm = 18f, step = 9,
                build = () => { Ground(); machines.Add(MachineKind.Nursery, new Vector2Int(x - 8, y), 0, Mat.Stone).stock[Mat.Litter] = 200; LayBelt(x - 30, y, 22); LayBelt(x + 8, y, 26); },
                live = Feed(0.6f, () => Fill(x - 28, y + 1, 1, 1, Mat.Litter)) },
            ["planter"] = new Scene { mid = new Vector2(x + 1, y + 15), wide = 56, warm = 2f, step = 16,
                build = () =>
                {
                    Ground();
                    TreeGrowth.StageSeconds = 1.6f;
                    var p = machines.Add(MachineKind.Planter, new Vector2Int(x - 2, y + 22), 0, Mat.Metal);
                    p.stock[Mat.Sapling] = 6;
                    LayBelt(x + 3, p.ports[1].cube.y - 1, 40);
                } },
            // two of them: the saplings of one belt, the goods of both to one outlet
            ["forester"] = new Scene { mid = new Vector2(x, y + 18.5f), wide = 66, warm = 3f, step = 24,
                build = () =>
                {
                    Ground();
                    TreeGrowth.StageSeconds = 0.9f;
                    var a = machines.Add(MachineKind.Forester, new Vector2Int(x - MachineSystem.ForesterW, y), 0, Mat.Wood);
                    machines.Add(MachineKind.Forester, new Vector2Int(x, y), 0, Mat.Wood);
                    a.stock[Mat.Sapling] = 3;
                    LayBelt(x - 50, y, 50 - MachineSystem.ForesterW);
                    LayBelt(x + MachineSystem.ForesterW, y + MachineSystem.ForesterTop, 40, 1, Mat.Steel);
                },
                live = Feed(5f, () => Fill(x - 40, y + 1, 1, 1, Mat.Sapling)) },
            // the player's hand: three clicks, then the goods go
            ["conveyor"] = new Scene { mid = new Vector2(x, y + 11), wide = 60, warm = 2f, step = 9,
                build = () =>
                {
                    Ground();
                    var from = machines.Add(MachineKind.Storage, new Vector2Int(x - 43, y), 0, Mat.Wood);
                    from.stock[Mat.Gravel] = 200; from.stock[Mat.Sand] = 200;
                    machines.Add(MachineKind.Storage, new Vector2Int(x + 19, y), 0, Mat.Wood);
                    Rock(x - 7, y, 13, 6, Mat.Stone); Rock(x - 4, y + 6, 7, 2, Mat.Dirt);
                    build.Select(BuildCatalog.Find(BuildCatalog.Kind.Conveyor));
                    build.PickMaterial(Mat.Aluminium);
                },
                live = t =>
                {
                    Vector2Int a = machines.List[0].ports.Find(p => p.output && p.dir == 3).cube, b = machines.List[1].ports.Find(p => !p.output && p.dir == 1).cube;
                    Vector2 off = new Vector2(x - 10, y + 23), p0 = a + new Vector2(2.5f, 0.5f), p1 = new Vector2(x - 0.5f, y + 11.5f), p2 = b + new Vector2(-1.5f, 0.5f);
                    Vector2 Go(Vector2 u, Vector2 v, float from, float to) => Vector2.Lerp(u, v, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(from, to, t)));
                    filmMouse = (t < 1f ? Go(off, p0, 0f, 0.8f) : t < 2.6f ? Go(p0, p1, 1.2f, 2.4f) : t < 4.2f ? Go(p1, p2, 2.8f, 4f) : Go(p2, off, 4.5f, 5.3f)) * C;
                    bool click = clicks < 3 && t >= new[] { 1f, 2.6f, 4.2f }[clicks];
                    if (click) clicks++;
                    if (build.Active) build.HandleWorld(filmMouse.Value, click, false);
                    if (t > 4.4f && build.Active) build.Deselect();
                } },
            ["tube"] = new Scene { mid = new Vector2(x, y + 10), wide = 60, warm = 3f, step = 8,
                build = () =>
                {
                    Ground();
                    var from = machines.Add(MachineKind.Storage, new Vector2Int(x - 43, y), 0, Mat.Wood);
                    from.stock[Mat.Gravel] = 200; from.stock[Mat.CopperIngot] = 200;
                    var to = machines.Add(MachineKind.Storage, new Vector2Int(x + 19, y), 0, Mat.Wood);
                    Rock(x - 6, y, 12, 17, Mat.Stone);
                    Vector2Int a = from.ports.Find(p => p.output && p.dir == 3).cube + new Vector2Int(2, 0), b = to.ports.Find(p => !p.output && p.dir == 1).cube - new Vector2Int(2, 0);
                    build.PlaceTube(new[] { a, new Vector2Int(x - 12, a.y), new Vector2Int(x - 12, y - 4), new Vector2Int(x + 12, y - 4), new Vector2Int(x + 12, b.y), b }, Mat.Aluminium);
                    machines.Add(MachineKind.Accumulator, new Vector2Int(x - 2, y + 17), 0, Mat.Metal).charge = PowerSystem.Room;
                    build.Free = false;
                },
                live = t =>
                {
                    Vector2 a = PowerSystem.ClampOf(machines.List.Find(m => m.kind == MachineKind.Accumulator)).Value, b = Tube.Mid(new Vector2Int(x + 12, y + 6)), off = new Vector2(x + 8, y + 27) * C;
                    filmMouse = t < 0.8f ? Vector2.Lerp(off, a, Mathf.SmoothStep(0, 1, t / 0.7f)) : t < 1.1f ? a : t < 1.9f ? Vector2.Lerp(a, b, Mathf.SmoothStep(0, 1, (t - 1.1f) / 0.7f)) : Vector2.Lerp(b, off, Mathf.SmoothStep(0, 1, (t - 2.2f) / 1f));
                    if (t >= 1.9f && power.Wires.Count == 0) power.AddWire(a, b);
                } },
            ["drill"] = new Scene { mid = new Vector2(x + 2, y - 2), wide = 44, warm = 10f, step = 10,
                build = () =>
                {
                    Ground();
                    drills.Add(new Vector2Int(x - 2, y), Mat.Metal, _ => { });
                    LayBelt(x + 3, y + DrillSystem.Floor, 40);
                } },
            // the same smelter twice: from near by, how it is made, and as a whole with the machine it feeds
            ["smelter"] = new Scene { mid = new Vector2(x + 3, y + 9), wide = 46, warm = 14f, step = 6,
                build = () => { Ground(); Smelter(x, y); }, live = FeedSmelter(x, y) },
            ["caster"] = new Scene { mid = new Vector2(x, y + 11), wide = 68, warm = 15f, step = 6,
                build = () => { Ground(); Smelter(x - 16, y); }, live = FeedSmelter(x - 16, y) },
            ["ironSmelter"] = new Scene { mid = new Vector2(x, y + 11), wide = 68, warm = 15f, step = 6,
                build = () => { Ground(); Smelter(x - 16, y, true); }, live = FeedSmelter(x - 16, y, true) },
            // a minute and a half in five seconds: the heap burns, earth over it, no flame, dug up it is black
            ["charcoal"] = new Scene { mid = new Vector2(x, y + 8), wide = 44, warm = 4f, step = 90,
                build = () => { Ground(); Fill(x - 8, y, 1, 4, Mat.Stone); Fill(x + 7, y, 1, 4, Mat.Stone); Fill(x - 7, y, 14, 7, Mat.Logs); },
                live = Both(t => { if (t < 2f) sim.Ignite(new Vector2(x - 6 + Mathf.Repeat(t * 6f, 12f), y + 1) * C, 8f, 560f, 150f); },
                    Once(8f, () => { for (int k = 0; k < 4; k++) Fill(x - 14, y + 9 + 2 * k, 28, 1, Mat.LooseDirt); Fill(x - 13, y, 5, 5, Mat.LooseDirt); Fill(x + 8, y, 5, 5, Mat.LooseDirt); }),
                    Once(10f, () => Fill(x - 13, y + 11, 26, 2, Mat.LooseDirt)),
                    // dug up only when it has cooled down, else it would burn: the film does not wait for that
                    Once(80f, () => { Fill(x - 13, y + 3, 26, 14, 0); Fill(x - 7, y, 14, 6, Mat.Charcoal); })) },
            ["boiler"] = new Scene { mid = new Vector2(x, y + 20), wide = 66, warm = 60f,
                build = () =>
                {
                    Ground();
                    Fill(x - 14, y + 5, 2, 10, Mat.Stone); Fill(x + 12, y, 2, 15, Mat.Stone); Fill(x - 14, y, 1, 2, Mat.Stone);      // open below on the left: the fire needs air
                    Fill(x - 12, y + 7, 24, 1, Mat.Copper); Fill(x - 12, y + 8, 24, 4, Mat.Water);
                    Fill(x - 14, y + 15, 19, 2, Mat.Stone); Fill(x + 8, y + 15, 6, 2, Mat.Stone); Fill(x + 4, y + 17, 1, 3, Mat.Stone); Fill(x + 8, y + 17, 1, 3, Mat.Stone);
                    Fill(x - 11, y, 22, 3, Mat.Logs);
                    sim.Wheels.Add(new Vector2(x - 3, y + 33) * C, 26f, 6, Mat.Copper);
                    power.SetDynamo(sim.Wheels.List[0], Mat.Metal);
                },
                live = Both(t => { sim.Ignite(new Vector2(x - 9 + Mathf.Repeat(t * 40f, 18f), y + 5) * C, 6f, 900f, 260f); }, Feed(0.35f, () => Fill(x - 10, y + 13, 2, 1, Mat.Water))) },
            ["copper"] = new Scene { mid = new Vector2(x + 2, y - 7), wide = 44, warm = 1.5f, step = 8,
                build = () =>
                {
                    Ground();
                    Rock(x - 24, y - 24, 60, 18, Mat.Stone); Rock(x - 14, y - 6, 4, 6, Mat.Stone); Rock(x + 8, y - 6, 4, 6, Mat.Stone);
                    Fill(x - 10, y - 13, 18, 13, 0);
                    Rock(x - 7, y - 16, 17, 3, Mat.Copper); Rock(x - 4, y - 18, 11, 2, Mat.Copper); Rock(x + 5, y - 13, 9, 4, Mat.Copper); Rock(x + 5, y - 13, 3, 2, Mat.Copper);
                    lamps.Add(new Vector2Int(x - 8, y - 9), Mat.Coal);
                    machines.Market.Coins = 100000;
                    for (int i = 0; i < 3; i++) ups.Buy(ups.Find("mine"));
                },
                live = t =>
                {
                    Hand(PlayerTools.Tool.Mine, new Vector2(x - 4.5f + Mathf.Clamp((int)(t / 2.6f), 0, 2) * 4f, y - 14.5f));
                    if (t > 0.1f && Mathf.Repeat(t, 0.205f) < 1f / 60f) tools.TestClick(filmMouse.Value);
                } },
            ["splitter"] = new Scene { mid = new Vector2(x, y + 5), wide = 32, warm = 20f,
                build = () => { Ground(); machines.Add(MachineKind.Splitter, new Vector2Int(x - 2, y + 2), 0, Mat.Wood); LayBelt(x - 26, y + 2, 24); LayBelt(x + 2, y + 2, 26); LayBelt(x + 2, y + 5, 26); },
                live = Feed(0.9f, () => Fill(x - 24, y + 3, 2, 1, Mat.Gravel)) },
            ["doser"] = new Scene { mid = new Vector2(x, y + 9), wide = 40, warm = 14f, step = 6,
                build = () =>
                {
                    Ground();
                    LayBelt(x - 32, y + 7, 24, 1, Mat.Steel); LayBelt(x - 32, y + 15, 27, 1, Mat.Steel); LayBelt(x - 9, y + 2, 40, 1, Mat.Aluminium);
                    dosers.Add(new Vector2Int(x - 14, y + 7), 4f); dosers.Add(new Vector2Int(x - 14, y + 15), 1f);
                },
                live = Both(Feed(0.12f, () => Fill(x - 31, y + 8, 1, 1, Mat.IronOre)), Feed(0.12f, () => { Fill(x - 31, y + 16, 1, 1, Mat.CoalLump); Fill(x + 31, y, 14, 3, 0); })) },     // the heap past the edge would stop the belt
            ["crusher"] = new Scene { mid = new Vector2(x, y + 6), wide = 30, warm = 24f, step = 6,
                build = () => { Ground(); machines.Add(MachineKind.Crusher, new Vector2Int(x - 4, y), 0, Mat.Metal); LayBelt(x - 30, y + 8, 26, 1, Mat.Copper); LayBelt(x - 30, y, 26, -1, Mat.Copper); LayBelt(x + 4, y, 26, 1, Mat.Copper); },
                live = Feed(0.45f, () => Fill(x - 28, y + 9, 1, 1, Mat.Gravel)) },
            ["mixer"] = new Scene { mid = new Vector2(x + 2, y + 9), wide = 54, warm = 22f, step = 6,
                build = () =>
                {
                    Ground();
                    var m = machines.Add(MachineKind.Mixer, new Vector2Int(x - 8, y), 0, Mat.Metal);
                    machines.SetRecipe(m, Recipes.Mixer[2]);
                    LayBelt(x - 34, y, 26, 1, Mat.Copper); LayBelt(x + 8, y, 30, 1, Mat.Copper);
                    int pipe = y + MachineSystem.MixerPipe;
                    Fill(x - 25, pipe + 2, 13, 1, Mat.Stone); Fill(x - 25, pipe + 3, 1, 8, Mat.Stone); Fill(x - 13, pipe + 3, 1, 8, Mat.Stone); Fill(x - 24, pipe + 3, 11, 7, Mat.Water);
                    build.PlacePipe(new Vector2Int(x - 8, pipe), new Vector2Int(x - 15, pipe), Mat.Copper);
                    build.PlacePipe(new Vector2Int(x - 15, pipe), new Vector2Int(x - 15, pipe + 3), Mat.Copper);
                    build.PlacePipe(new Vector2Int(x + 8, pipe), new Vector2Int(x + 14, pipe), Mat.Copper);
                    Fill(x + 11, y + 4, 16, 1, Mat.Stone); Fill(x + 11, y + 5, 1, 4, Mat.Stone); Fill(x + 26, y + 5, 1, 4, Mat.Stone);
                },
                live = Feed(0.42f, () => Fill(x - 32, y + 1, 1, 1, Mat.LooseDirt)) },
            ["enricher"] = new Scene { mid = new Vector2(x, y + 6), wide = 46, warm = 26f, step = 9,
                build = () => { Ground(); machines.Add(MachineKind.Enricher, new Vector2Int(x - 8, y), 0, Mat.Steel); LayBelt(x - 34, y, 26); LayBelt(x + 8, y, 28); LayBelt(x + 8, y + 4, 28); },
                live = Feed(0.9f, () => Fill(x - 32, y + 1, 1, 1, Mat.UraniumOre)) },
            ["crossing"] = new Scene { mid = new Vector2(x, y + 6), wide = 32, warm = 20f,
                build = () => { Ground(); var m = machines.Add(MachineKind.Crossing, new Vector2Int(x - 2, y + 2), 0, Mat.Wood); foreach (var p in m.ports) LayBelt(p.dir == 1 ? x - 24 : x + 2, p.cube.y - 1, 22); },
                live = Both(Feed(1.1f, () => Fill(x - 22, y + 3, 2, 1, Mat.Gravel)), Feed(1.1f, () => Fill(x - 22, y + 7, 2, 1, Mat.Sand))) },
            ["valve"] = new Scene { mid = new Vector2(x, y + 9), wide = 40, warm = 1f, step = 5,
                build = () =>
                {
                    Ground();
                    Fill(x - 14, y, 2, 18, Mat.Stone); Fill(x + 12, y, 2, 18, Mat.Stone); Fill(x - 1, y, 2, 18, Mat.Stone);
                    build.PlaceValve(new Vector2Int(x - 2, y + 2), BuildCatalog.Categories[6].Shown.Find(i => i.kind == BuildCatalog.Kind.Valve && !i.filter), 3, Mat.Metal);
                    Fill(x - 12, y, 11, 14, Mat.Water);
                } },
            ["valveFilter"] = new Scene { mid = new Vector2(x, y + 7), wide = 36, warm = 22f,
                build = () =>
                {
                    Ground();
                    LayBelt(x - 28, y + 9, 56);
                    build.PlaceValve(new Vector2Int(x - 2, y + 7), BuildCatalog.Categories[6].Shown.Find(i => i.kind == BuildCatalog.Kind.Valve && i.filter), 0, Mat.Metal, v => valves.SetMask(v, 1ul << Mat.Sand), 1);
                    Fill(x - 8, y, 1, 4, Mat.Stone); Fill(x + 8, y, 1, 4, Mat.Stone);
                },
                live = Feed(2.2f, () => { Fill(x - 26, y + 10, 1, 1, Mat.Sand); Fill(x - 24, y + 10, 1, 1, Mat.Gravel); }) },
            ["turbine"] = new Scene { mid = new Vector2(x, y + 17), wide = 64, warm = 6f,
                build = () => { Ground(); sim.Wheels.Add(new Vector2(x, y + 18) * C, 26f, 6, Mat.Metal); Fill(x - 26, y + 33, 34, 1, Mat.Stone); },
                live = t => sim.Paint(new Vector2(x + 6, y + 36) * C, 1.4f, Mat.Water) },
            ["bigTurbine"] = new Scene { mid = new Vector2(x + 2, y + 22), wide = 76, warm = 9f,
                build = () => { Ground(); sim.Wheels.Add(new Vector2(x, y + 23) * C, 40f, WheelSystem.BigBlades, Mat.Steel, WheelSystem.BigRows); },
                live = Feed(0.1f, () => Fill(x + 11, y + 46, 4, 3, Mat.Water)) },
            ["dynamo"] = new Scene { mid = new Vector2(x + 4, y + 14), wide = 62, warm = 8f, step = 6,
                build = () => { Ground(); PowerScene(x - 10, y, 14, false, true); },
                live = t => sim.Paint(new Vector2(x - 4, y + 34) * C, 1.4f, Mat.Water) },
            ["wire"] = new Scene { mid = new Vector2(x + 4, y + 14), wide = 62, warm = 8f, step = 6,
                build = () => { Ground(); PowerScene(x - 10, y, 14, false, false); },
                live = Both(t => sim.Paint(new Vector2(x - 4, y + 34) * C, 1.4f, Mat.Water), t =>
                {
                    Vector2 a = PowerSystem.ClampOf(sim.Wheels.List[0]).Value / C, b = PowerSystem.ClampOf(drills.List[0]).Value / C, off = new Vector2(x + 14, y + 26);
                    filmMouse = t < 0.8f ? Vector2.Lerp(off, a, Mathf.SmoothStep(0, 1, t / 0.7f)) * C : t < 1.1f ? a * C : t < 2.2f ? Vector2.Lerp(a, b, Mathf.SmoothStep(0, 1, (t - 1.1f) / 1f)) * C : Vector2.Lerp(b, off, Mathf.SmoothStep(0, 1, (t - 2.6f) / 1f)) * C;
                }, Once(2.2f, () => power.AddWire(PowerSystem.ClampOf(sim.Wheels.List[0]).Value, PowerSystem.ClampOf(drills.List[0]).Value))) },
            ["pole"] = new Scene { mid = new Vector2(x + 6, y + 14), wide = 84, warm = 8f, step = 6,
                build = () => { Ground(); PowerScene(x - 22, y, 44, false, false); },
                live = Both(t => sim.Paint(new Vector2(x - 16, y + 34) * C, 1.4f, Mat.Water),
                    Once(0.8f, () => power.AddPole(new Vector2Int(x + 2, y))),
                    Once(1.6f, () => power.AddWire(PowerSystem.ClampOf(sim.Wheels.List[0]).Value, PowerSystem.PoleClamp(new Vector2Int(x + 2, y)))),
                    Once(2.4f, () => power.AddWire(PowerSystem.PoleClamp(new Vector2Int(x + 2, y)), PowerSystem.ClampOf(drills.List[0]).Value))) },
            ["accumulator"] = new Scene { mid = new Vector2(x + 4, y + 10), wide = 48, warm = 6f, step = 12,
                build = () => { Ground(); PowerScene(x - 10, y, 14, true, true); },
                live = Both(t => { if (t < 5f) sim.Paint(new Vector2(x - 4, y + 34) * C, 1.4f, Mat.Water); }, t =>
                {
                    // shown much faster than it is
                    var c = machines.List.Find(m => m.kind == MachineKind.Accumulator);
                    c.charge = Mathf.Clamp01(t < 5f ? 0.1f + t / 5f : 1.1f - (t - 5f) / 8f) * PowerSystem.CellRoom;
                }) },
            ["switch"] = new Scene { mid = new Vector2(x + 3, y + 10), wide = 46, warm = 6f, step = 6,
                build = () =>
                {
                    Ground();
                    build.Free = false;
                    var c = machines.Add(MachineKind.Accumulator, new Vector2Int(x - 17, y), 0, Mat.Metal);
                    c.charge = PowerSystem.Room;
                    var p = power.AddPole(new Vector2Int(x - 3, y + 8), true);
                    drills.Add(new Vector2Int(x + 13, y), Mat.Metal, _ => { });
                    LayBelt(x + 18, y + DrillSystem.Floor, 40);
                    power.AddWire(PowerSystem.ClampOf(c).Value, PowerSystem.ClampOf(p.sw.left).Value);
                    power.AddWire(PowerSystem.ClampOf(p.sw.right).Value, PowerSystem.ClampOf(drills.List[0]).Value);
                },
                live = Both(Once(1.4f, () => power.Throw(power.Poles[0].sw)), Once(4f, () => power.Throw(power.Poles[0].sw))) },
            ["transformer"] = new Scene { mid = new Vector2(x, y + 10), wide = 56, warm = 3f, step = 6,
                build = () =>
                {
                    Ground();
                    build.Free = false;
                    var c = new Machine[3];
                    for (int k = 0; k < 3; k++) { c[k] = machines.Add(MachineKind.Accumulator, new Vector2Int(x - 26 + 5 * k, y), 0, Mat.Metal); c[k].charge = PowerSystem.Room; }
                    for (int k = 1; k < 3; k++) power.AddWire(PowerSystem.ClampOf(c[k - 1]).Value, PowerSystem.ClampOf(c[k]).Value);
                    var t = machines.Add(MachineKind.Transformer, new Vector2Int(x - 7, y), 0, Mat.Metal);
                    power.AddWire(PowerSystem.ClampOf(c[2]).Value, PowerSystem.ClampOf(t.trafo.low).Value);
                    machines.Add(MachineKind.Enricher, new Vector2Int(x + 10, y), 0, Mat.Steel).stock[Mat.UraniumOre] = 40;
                },
                live = t =>
                {
                    Vector2 a = PowerSystem.ClampOf(machines.List.Find(m => m.trafo != null).trafo.high).Value, b = PowerSystem.ClampOf(machines.List.Find(m => m.kind == MachineKind.Enricher)).Value, off = new Vector2(x + 6, y + 26) * C;
                    filmMouse = t < 0.8f ? Vector2.Lerp(off, a, Mathf.SmoothStep(0, 1, t / 0.7f)) : t < 1.1f ? a : t < 1.9f ? Vector2.Lerp(a, b, Mathf.SmoothStep(0, 1, (t - 1.1f) / 0.7f)) : Vector2.Lerp(b, off, Mathf.SmoothStep(0, 1, (t - 2.2f) / 1f));
                    if (t >= 1.9f && power.WireBetween(a, b) == null) power.AddWire(a, b);
                } },
            ["well"] = new Scene { mid = new Vector2(x + 6, y - 6), wide = 58, warm = 1f, step = 9,
                build = () =>
                {
                    Ground();
                    Rock(x - 16, y - 21, 34, 8, Mat.WaterSand);
                    var cubes = new List<int>();
                    for (int cy = y - 21; cy < y - 13; cy++) for (int cx = x - 16; cx < x + 18; cx++) cubes.Add(cy * FluidSim.CubesW + cx);
                    var rock = new WorldGen.Deposit { mat = Mat.WaterSand, liquid = Mat.Water, perCube = 3f, refill = 2f, cubes = cubes.ToArray() };
                    deposits.List.Add(new Deposits.Deposit { rock = rock, left = cubes.Count * 3 });
                    machines.Add(MachineKind.Well, new Vector2Int(x - 6, y), 0, Mat.Steel);
                    machines.WellHaste = 3.6f;
                    Fill(x + 8, y, 20, 1, Mat.Stone); Fill(x + 8, y, 1, 3, Mat.Stone); Fill(x + 27, y, 1, 7, Mat.Stone);
                }, live = t => { var w = machines.List[0].well; if (w.depth > 18f) w.drilling = false; } },
            ["pipe"] = new Scene { mid = new Vector2(x, y + 11), wide = 52, warm = 12f,
                build = () =>
                {
                    Ground();
                    Fill(x - 25, y + 14, 16, 1, Mat.Stone); Fill(x - 25, y + 14, 1, 9, Mat.Stone); Fill(x - 10, y + 14, 1, 9, Mat.Stone);
                    Fill(x + 1, y, 24, 1, Mat.Stone); Fill(x + 1, y, 1, 5, Mat.Stone); Fill(x + 24, y, 1, 5, Mat.Stone);
                    Fill(x - 24, y + 15, 14, 7, Mat.Water);
                    build.PlacePipe(new Vector2Int(x - 17, y + 17), new Vector2Int(x - 17, y + 3), Mat.Copper);
                    build.PlacePipe(new Vector2Int(x - 17, y + 3), new Vector2Int(x - 13, y - 1), Mat.Copper);
                    build.PlacePipe(new Vector2Int(x - 13, y - 1), new Vector2Int(x + 13, y - 1), Mat.Copper);
                    build.PlacePipe(new Vector2Int(x + 13, y - 1), new Vector2Int(x + 13, y + 4), Mat.Copper);
                },
                live = t => { sim.Paint(new Vector2(x - 21, y + 23) * C, 1.4f, Mat.Water); } },
            ["tap"] = new Scene { mid = new Vector2(x, y + 11), wide = 52, warm = 2f, step = 9,
                build = () =>
                {
                    Ground();
                    Fill(x - 25, y + 14, 16, 1, Mat.Stone); Fill(x - 25, y + 14, 1, 9, Mat.Stone); Fill(x - 10, y + 14, 1, 9, Mat.Stone);
                    Fill(x + 9, y, 10, 1, Mat.Stone); Fill(x + 9, y, 1, 11, Mat.Stone); Fill(x + 18, y, 1, 11, Mat.Stone);
                    Fill(x - 24, y + 15, 14, 7, Mat.Water);
                    build.PlacePipe(new Vector2Int(x - 13, y + 17), new Vector2Int(x + 14, y + 17), Mat.Copper);
                    build.PlacePipe(new Vector2Int(x + 14, y + 17), new Vector2Int(x + 14, y + 12), Mat.Copper);
                    build.PlaceTap(new Vector2Int(x, y + 17), PipeSystem.AllFluids, false);
                    var d = signals.Add(new Vector2Int(x + 2, y + 5), DeviceKind.Matter, null);
                    d.set.mask = 1ul << Mat.Water; d.set.at = 1f; d.set.eye = new Vector2Int(x + 11, y + 4) - d.Mid;
                    signals.Connect(d, new Vector2(x, y + 17) * C);
                } },
            ["pump"] = new Scene { mid = new Vector2(x, y + 13), wide = 60, warm = 6f,
                build = () =>
                {
                    Ground();
                    Fill(x - 26, y, 20, 1, Mat.Stone); Fill(x - 26, y, 1, 10, Mat.Stone); Fill(x - 7, y, 1, 10, Mat.Stone);
                    Fill(x + 6, y + 14, 18, 1, Mat.Stone); Fill(x + 6, y + 14, 1, 9, Mat.Stone); Fill(x + 23, y + 14, 1, 9, Mat.Stone);
                    Fill(x - 25, y + 1, 18, 8, Mat.Water);
                    build.PlacePipe(new Vector2Int(x - 14, y + 3), new Vector2Int(x - 14, y + 27), Mat.Copper);
                    build.PlacePipe(new Vector2Int(x - 14, y + 27), new Vector2Int(x + 14, y + 27), Mat.Copper);
                    build.PlacePump(new Vector2Int(x - 14, y + 15));
                } },
            ["burner"] = new Scene { mid = new Vector2(x + 2, y + 10), wide = 44, warm = 4f, step = 6,
                build = () =>
                {
                    Ground();
                    Fill(x - 8, y + 5, 20, 1, Mat.Metal); Fill(x - 8, y + 5, 1, 9, Mat.Metal); Fill(x + 11, y + 5, 1, 9, Mat.Metal);
                    Fill(x - 8, y, 1, 5, Mat.Stone); Fill(x + 11, y, 1, 5, Mat.Stone);
                    Fill(x - 7, y + 6, 18, 4, Mat.Water);
                    machines.Add(MachineKind.Burner, new Vector2Int(x, y), 0, Mat.Metal).fluids[0].tank.Put(Mat.Diesel, 30, 20f);
                    Fill(x - 19, y + 4, 8, 1, Mat.Stone); Fill(x - 19, y + 4, 1, 8, Mat.Stone); Fill(x - 12, y + 4, 1, 8, Mat.Stone);
                    Fill(x - 18, y + 5, 6, 6, Mat.Diesel);
                    build.PlacePipe(new Vector2Int(x - 14, y + 6), new Vector2Int(x - 14, y + 1), Mat.Copper);
                    build.PlacePipe(new Vector2Int(x - 14, y + 1), new Vector2Int(x, y + 1), Mat.Copper);
                } },
            ["column"] = new Scene { mid = new Vector2(x + 2, y + 17), wide = 66, warm = 12f, step = 10,
                build = () => { Ground(); Refinery(x - 4, y, false); }, live = Refined(x - 4) },
            ["bigDrill"] = new Scene { mid = new Vector2(x + 2, y - 2), wide = 50, warm = 8f, step = 10,
                build = () =>
                {
                    Ground();
                    var d = drills.Add(new Vector2Int(x - 6, y), Mat.Metal, _ => { }, DrillSystem.BigW);
                    LayBelt(d.Foot.xMax, y + DrillSystem.Floor, 40);
                } },
            ["gate"] = new Scene { mid = new Vector2(x, y + 9), wide = 40, warm = 1.5f, step = 6,
                build = () =>
                {
                    Ground();
                    Fill(x - 6, y + 9, 1, 11, Mat.Stone); Fill(x + 5, y + 13, 1, 7, Mat.Stone); Fill(x - 7, y, 2, 9, Mat.Stone);
                    var g = machines.Add(MachineKind.Gate, new Vector2Int(x + 5, y + 9), MachineSystem.GateTurn(1, 10), Mat.Metal);
                    g.gate.want = 10;
                },
                live = Both(Once(-0.6f, () => Fill(x - 5, y + 13, 10, 5, Mat.Sand)), Once(1.6f, () => machines.List[0].gate.want = 0)) },
            ["drive"] = new Scene { mid = new Vector2(x, y + 11), wide = 40, warm = 1.5f, step = 5,
                build = () =>
                {
                    Ground();
                    Fill(x - 13, y, 2, 9, Mat.Stone); Fill(x + 11, y, 2, 9, Mat.Stone);
                    Fill(x - 2, y + 9, 4, 8, Mat.Steel);
                    machines.Add(MachineKind.Drive, new Vector2Int(x - 2, y + 17), MachineSystem.DriveTurn(0, 8), Mat.Metal);
                },
                live = Both(Once(-1.2f, () => Fill(x - 11, y, 22, 4, Mat.Sand)), Once(0.5f, () => machines.List[0].drive.want = 8), Once(3f, () => machines.List[0].drive.want = 0)) },
            ["mirrors"] = new Scene { mid = new Vector2(x, y + 12), wide = 74, warm = 14f, step = 10,
                build = () =>
                {
                    Ground();
                    Fill(x - 4, y, 1, 12, Mat.Stone); Fill(x + 3, y, 1, 12, Mat.Stone);
                    Fill(x - 4, y + 12, 8, 1, Mat.Copper); Fill(x - 4, y + 13, 1, 7, Mat.Copper); Fill(x + 3, y + 13, 1, 7, Mat.Copper);
                    Fill(x - 3, y + 13, 6, 4, Mat.Water);
                    foreach (int at in new[] { x - 34, x + 10 }) machines.AimAt(machines.Add(MachineKind.Mirrors, new Vector2Int(at, y), 0, Mat.Glass), new Vector2(at < x ? x - 4 : x + 3, y + 15));
                } },
            ["cooler"] = new Scene { mid = new Vector2(x, y + 5), wide = 34, warm = 20f, step = 10,
                build = () =>
                {
                    Ground();
                    Fill(x - 12, y, 1, 9, Mat.Stone); Fill(x + 11, y, 1, 9, Mat.Stone);
                    machines.Add(MachineKind.CoolerSide, new Vector2Int(x - 2, y), 0, Mat.Steel);
                    Fill(x - 11, y, 9, 6, Mat.Water); Fill(x + 2, y, 9, 6, Mat.Water);
                } },
            ["emitter"] = new Scene { mid = new Vector2(x + 1, y + 9), wide = 48, warm = 6f, step = 5, build = () => { Ground(); Glowing(x - 22, y, 16, 1, false); } },
            ["photo"] = new Scene { mid = new Vector2(x + 3, y + 12), wide = 64, warm = 8f, step = 5,
                build = () =>
                {
                    Ground();
                    var cells = Glowing(x - 28, y, 14, 2, true);
                    drills.Add(new Vector2Int(x + 24, y), Mat.Metal, _ => { });
                    build.Free = false;
                    power.AddWire(PowerSystem.ClampOf(cells[0]).Value, PowerSystem.ClampOf(cells[1]).Value);
                    power.AddWire(PowerSystem.ClampOf(cells[1]).Value, PowerSystem.ClampOf(drills.List[0]).Value);
                } },
            ["windTurbine"] = new Scene { mid = new Vector2(x + 2, y + 32), wide = 112, warm = 8f, step = 5,
                build = () =>
                {
                    Ground();
                    machines.Add(MachineKind.WindTurbine, new Vector2Int(x - 24, y), 0, Mat.Aluminium);
                    var cell = machines.Add(MachineKind.Accumulator, new Vector2Int(x + 6, y), 0, Mat.Metal);
                    machines.Add(MachineKind.WindTurbine, new Vector2Int(x + 22, y), 0, Mat.Aluminium);
                    build.Free = false;
                    foreach (var m in machines.List) if (m != cell) power.AddWire(PowerSystem.ClampOf(m).Value, PowerSystem.ClampOf(cell).Value);
                } },
            ["knife"] = new Scene { mid = new Vector2(x, y + 9), wide = 44, warm = 3f, step = 5,
                build = () =>
                {
                    Ground();
                    Fill(x - 18, y, 2, 12, Mat.Stone); Fill(x + 16, y, 2, 12, Mat.Stone);
                    Fill(x - 18, y + 12, 15, 2, Mat.Steel); Fill(x + 3, y + 12, 15, 2, Mat.Steel);
                    var m = machines.Add(MachineKind.Knife, new Vector2Int(x - 2, y), 0, Mat.Copper);
                    machines.Attach(m, 0, new Vector2Int(x - 9, y + 12)); machines.Attach(m, 1, new Vector2Int(x + 9, y + 12));
                },
                live = Both(Once(0.8f, () => machines.Throw(machines.List[0])), Once(4f, () => machines.Throw(machines.List[0]))) },
            ["electrode"] = new Scene { mid = new Vector2(x + 2, y + 12), wide = 58, warm = 6f, step = 16,
                build = () =>
                {
                    Ground();
                    Fill(x - 9, y, 24, 2, Mat.GraphiteRod); Fill(x - 9, y + 2, 1, 9, Mat.Stone); Fill(x + 14, y + 2, 1, 9, Mat.Stone);
                    Fill(x - 8, y + 2, 22, 5, Mat.MoltenBauxite);
                    for (int k = 0; k < 3; k++) machines.Add(MachineKind.Electrode, new Vector2Int(x - 5 + k * 6, y + 6), 0, Mat.CokeRod);
                    Fill(x - 12, y + 22, 30, 2, Mat.Steel);
                    var m = machines.Add(MachineKind.Knife, new Vector2Int(x - 20, y), 0, Mat.Copper);
                    machines.Attach(m, 0, new Vector2Int(x - 10, y + 22)); machines.Attach(m, 1, new Vector2Int(x - 9, y));
                },
                live = Once(-3f, () => machines.Throw(machines.List.Find(m => m.knife != null))) },
            ["signal"] = new Scene { mid = new Vector2(x, y + 9), wide = 40, warm = 2f, step = 6,
                build = () =>
                {
                    Ground();
                    Fill(x - 6, y + 9, 1, 11, Mat.Stone); Fill(x + 5, y + 13, 1, 7, Mat.Stone); Fill(x - 7, y, 2, 9, Mat.Stone);
                    machines.Add(MachineKind.Gate, new Vector2Int(x + 5, y + 9), MachineSystem.GateTurn(1, 10), Mat.Metal);
                    signals.Connect(signals.Add(new Vector2Int(x + 13, y + 4), DeviceKind.Lever, null), new Vector2(x + 7, y + 11) * C);
                },
                live = Both(Once(-0.7f, () => Fill(x - 5, y + 13, 10, 5, Mat.Sand)), Once(1.4f, () => signals.Flip(signals.List[0])), Once(4f, () => signals.Flip(signals.List[0]))) },
            ["deviceHeat"] = new Scene { mid = new Vector2(x + 2, y + 8), wide = 40, warm = 1.5f, step = 10,
                build = () =>
                {
                    Ground();
                    Fill(x - 4, y + 4, 12, 1, Mat.Copper); Fill(x - 4, y + 4, 1, 8, Mat.Copper); Fill(x + 7, y + 4, 1, 8, Mat.Copper);
                    Fill(x - 3, y + 5, 10, 5, Mat.Water);
                    machines.Add(MachineKind.Burner, new Vector2Int(x, y), 0, Mat.Metal).fluids[0].tank.Put(Mat.Diesel, 60, 20f);
                    var d = signals.Add(new Vector2Int(x + 13, y + 9), DeviceKind.Heat, null);
                    d.set.less = true; d.set.at = 60f; d.set.gap = 1f; d.set.eye = new Vector2Int(x + 2, y + 5) - d.Mid;
                    signals.Connect(d, new Vector2(x + 3, y + 1) * C);
                } },
            ["deviceMatter"] = new Scene { mid = new Vector2(x, y + 11), wide = 44, warm = 1f, step = 6,
                build = () =>
                {
                    Ground();
                    Fill(x - 6, y, 1, 21, Mat.Stone); Fill(x + 5, y, 1, 14, Mat.Stone); Fill(x + 5, y + 18, 1, 3, Mat.Stone);
                    machines.Add(MachineKind.Gate, new Vector2Int(x + 5, y + 14), MachineSystem.GateTurn(1, 10), Mat.Metal);
                    var d = signals.Add(new Vector2Int(x + 11, y + 7), DeviceKind.Matter, null);
                    d.set.mask = 1ul << Mat.Sand; d.set.eye = new Vector2Int(x, y + 7) - d.Mid;
                    signals.Connect(d, new Vector2(x + 7, y + 16) * C).off = true;
                },
                live = Feed(0.35f, () => Fill(x - 4, y + 20, 8, 1, Mat.Sand)) },
            ["deviceGauge"] = new Scene { mid = new Vector2(x + 4, y + 9), wide = 48, warm = 2f, step = 6,
                build = () =>
                {
                    Ground();
                    var m = machines.Add(MachineKind.Storage, new Vector2Int(x - 14, y), 0, Mat.Stone);
                    m.stock[Mat.Logs] = 46;
                    var d = signals.Add(new Vector2Int(x + 14, y + 6), DeviceKind.Gauge, null);
                    d.set.eye = new Vector2Int(x, y + 6) - d.Mid; d.seen = m; d.set.mode = 1; d.set.less = true; d.set.at = 25f; d.set.gap = 0f;
                    signals.Connect(d, signals.Add(new Vector2Int(x + 22, y + 6), DeviceKind.Siren, null).Center);
                },
                live = Feed(0.12f, () => { var m = machines.List[0]; if (m.stock[Mat.Logs] > 4) m.stock[Mat.Logs]--; }) },
            ["deviceTimer"] = new Scene { mid = new Vector2(x, y + 9), wide = 40, warm = 1.5f, step = 6,
                build = () =>
                {
                    Ground();
                    Fill(x - 6, y + 9, 1, 11, Mat.Stone); Fill(x + 5, y + 13, 1, 7, Mat.Stone); Fill(x - 7, y, 2, 9, Mat.Stone);
                    machines.Add(MachineKind.Gate, new Vector2Int(x + 5, y + 9), MachineSystem.GateTurn(1, 10), Mat.Metal);
                    var d = signals.Add(new Vector2Int(x + 13, y + 4), DeviceKind.Timer, null);
                    d.set.mode = 2; d.set.at = 1.2f; d.set.gap = 1.8f;
                    signals.Connect(d, new Vector2(x + 7, y + 11) * C);
                },
                live = Feed(1f, () => Fill(x - 4, y + 18, 8, 1, Mat.Sand)) },
            ["lamp"] = new Scene { mid = new Vector2(x - 2, y - 34), wide = 56, warm = 3f, step = 4,
                build = () => { Ground(); Rock(x - 90, y - 80, 180, 40, Mat.Stone); Fill(x - 40, y - 39, 80, 9, 0); Rock(x - 12, y - 39, 9, 3, Mat.Dirt); Rock(x + 4, y - 32, 12, 2, Mat.Stone); Rock(x - 20, y - 42, 9, 3, Mat.Copper); lamps.Add(new Vector2Int(x - 17, y - 34), Mat.Coal); },
                live = Once(1.4f, () => lamps.Add(new Vector2Int(x + 9, y - 35), Mat.Coal)) },
            ["belts"] = new Scene { mid = new Vector2(x + 2, y + 17), wide = 92, warm = 14f, step = 6,
                build = () =>
                {
                    Ground();
                    var s = machines.Add(MachineKind.Storage, new Vector2Int(x - 42, y), 1, Mat.Wood);
                    s.stock[Mat.Logs] = 300;
                    var port = s.ports.Find(p => p.output && p.dir == 3);
                    port.mask = 1ul << Mat.Logs;
                    LayBelt(x - 18, port.cube.y - 1, 8);
                    machines.Add(MachineKind.Sawmill, new Vector2Int(x - 10, port.cube.y - 1), 0, Mat.Copper);
                    var g = machines.Add(MachineKind.Launcher, new Vector2Int(x + 18, y), 0, Mat.Stone);
                    LayBelt(x + 6, g.ports[0].cube.y - 1, 12);
                } },
            ["chop"] = new Scene { land = true, wide = 44, warm = 0.6f, step = 5, mid = Vector2.zero,
                build = () => tree = HomeTree(),
                live = t =>
                {
                    Hand(PlayerTools.Tool.Mine, tree + new Vector2(t < 1.9f ? 0.5f : 1.5f, 1.5f));
                    if (t > 0.3f && t < 3.6f && Mathf.Repeat(t, 0.32f) < 1f / 60f) tools.TestClick(filmMouse.Value);
                } },
            ["grab"] = new Scene { mid = new Vector2(x, y + 8), wide = 52, warm = 1.5f, step = 5,
                build = () => { Ground(); machines.Add(MachineKind.Storage, new Vector2Int(x + 1, y), 0, Mat.Wood); Fill(x - 21, y, 9, 2, Mat.Logs); Fill(x - 19, y + 2, 5, 2, Mat.Logs); },
                live = t =>
                {
                    var pile = new Vector2(x - 16.5f + 3f * Mathf.Sin(t * 9f), y + 2);
                    var over = new Vector2(x + 13, y + 9);
                    var p = t < 0.4f ? Vector2.Lerp(new Vector2(x - 8, y + 14), pile, t / 0.4f) : t < 2.2f ? pile : Vector2.Lerp(pile, over, Mathf.SmoothStep(0, 1, (t - 2.2f) / 1.2f));
                    Hand(PlayerTools.Tool.Grab, p);
                    if (t > 0.4f && t < 3.6f) tools.HandleWorld(p * C, false, t < 0.4f + 1.5f / 60f, true, false);
                    else if (t >= 3.6f && t < 3.6f + 1.5f / 60f) tools.HandleWorld(p * C, false, false, false, true);
                } },
            ["dig"] = new Scene { mid = new Vector2(x, y + 1), wide = 40, warm = 0.6f, step = 5,
                build = () =>
                {
                    Ground();
                    Rock(x - 8, y, 16, 3, Mat.Dirt); Rock(x - 6, y, 12, 7, Mat.Stone); Rock(x - 4, y + 7, 7, 2, Mat.Stone);
                    machines.Market.Coins = 100000;
                    for (int i = 0; i < 3; i++) ups.Buy(ups.Find("mine"));
                },
                live = t =>
                {
                    int k = Mathf.Clamp((int)(t / 1.25f), 0, 3);
                    Hand(PlayerTools.Tool.Mine, new Vector2(x - 4.5f + k * 3f, y + 5.5f));
                    if (t > 0.1f && Mathf.Repeat(t, 0.205f) < 1f / 60f) tools.TestClick(filmMouse.Value);
                } },
        };
    }

    /// The root of the tree nearest to home in the generated world.
    Vector2Int HomeTree()
    {
        var w = ScenePresets.World;
        float home = ScenePresets.Origin.x / FluidSim.Cube + ScenePresets.SceneW / FluidSim.Cube / 2;
        int x = Enumerable.Range(1, FluidSim.CubesW - 2).Where(k => w.mats[(w.top[k] + 2) * FluidSim.CubesW + k] == Mat.Wood).OrderBy(k => Mathf.Abs(k - home)).First();
        return new Vector2Int(x, w.top[x]);
    }

    IEnumerator ShootFilms()
    {
        yield return Ticks(0.5f);
        filming = true;
        clipDir = Path.GetFullPath(clipDir);
        Directory.CreateDirectory(clipDir);
        float stage = TreeGrowth.StageSeconds;
        var ids = clipIds == "all" ? Scenes().Keys.ToArray() : clipIds.Split(',');
        foreach (string id in ids)
        {
            var s = Scenes()[id];
            engine = false;
            if (s.land) NewWorld(); else { ForgetWorld(); sim.Clear(); weather.Reset(); }
            build.Free = true;
            TreeGrowth.StageSeconds = stage;
            machines.WellHaste = 1f;
            deposits.Clear();
            tools.Current = PlayerTools.Tool.None;
            filmMouse = null;
            build.Deselect();
            yield return null;
            s.build();
            if (id == "chop") s.mid = HomeTree() + new Vector2(1, 11);
            ppc = Screen.width / (s.wide * FluidSim.Cube);
            camPos = s.mid * FluidSim.Cube - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
            float t = -s.warm;
            const float Dt = 1f / 60f;
            for (; t < 0f; t += Dt) { s.live?.Invoke(t); yield return null; }
            var sheet = new Color32[Films.W * Films.Columns * Films.H * Films.Rows];
            for (int f = 0; f < Films.Frames; f++)
            {
                for (int k = 0; k < s.step; k++, t += Dt) { s.live?.Invoke(t); if (k < s.step - 1) yield return null; }
                yield return new WaitForEndOfFrame();
                var shot = ScreenCapture.CaptureScreenshotAsTexture();
                Shrink(shot.GetPixels32(), shot.width, shot.height, sheet, f);
                Destroy(shot);
                yield return null;
            }
            var tex = new Texture2D(Films.W * Films.Columns, Films.H * Films.Rows, TextureFormat.RGB24, false);
            tex.SetPixels32(sheet);
            var jpg = tex.EncodeToJPG(82);
            Destroy(tex);
            File.WriteAllBytes(Path.Combine(clipDir, id + ".jpg"), jpg);
            clipLog += $" {id}={jpg.Length / 1024}K";
        }
        clipLog += " done";
        yield return new WaitForSecondsRealtime(1.2f);
        quitFrames = 3;
    }

    string clipLog = "";

    /// The average of every block of pixels (the window is a whole number of times larger than the film).
    static void Shrink(Color32[] from, int w, int h, Color32[] sheet, int frame)
    {
        int n = Mathf.Max(1, w / Films.W), row0 = (Films.Rows - 1 - frame / Films.Columns) * Films.H, col0 = frame % Films.Columns * Films.W;
        System.Threading.Tasks.Parallel.For(0, Films.H, y =>
        {
            for (int x = 0; x < Films.W; x++)
            {
                int r = 0, g = 0, b = 0;
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        var c = from[Mathf.Min(h - 1, y * n + j) * w + Mathf.Min(w - 1, x * n + i)];
                        r += c.r; g += c.g; b += c.b;
                    }
                int k = n * n;
                sheet[(row0 + y) * Films.W * Films.Columns + col0 + x] = new Color32((byte)(r / k), (byte)(g / k), (byte)(b / k), 255);
            }
        });
    }

    /// The world with its machines and the player's hand, without panels and texts.
    void DrawFilm()
    {
        Gfx.SetView(viewPos, ppc);
        machines.InfoMode = true;
        lamps.Draw(null);
        power.Draw(null, false);
        pipes.Draw(null, false);
        tubes.Draw(null, false);
        drills.Draw(sim, null);
        valves.Draw(null);
        dosers.Draw(null);
        machines.Draw(null, small);
        signals.Draw(null, signals.List.Count > 0);
        sites.Draw(null, small);
        build.Mute = true;
        build.DrawPreview(viewPos, ppc, false);
        if (filmMouse is Vector2 m)
        {
            tools.Quiet = tools.Bare = true;
            if (tools.Current == PlayerTools.Tool.Mine) tools.DrawWorld();
            tools.DrawCursor(Gfx.ToGui(m), small);
        }
    }
}
