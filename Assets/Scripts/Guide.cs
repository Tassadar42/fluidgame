using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// The list of first steps at the right edge: what to do next, a golden frame around the button that is needed, an arrow
/// in the world. A step is done when the world shows it (what stands, what the storages hold), not when something was
/// clicked: the order is free and what was done before counts. It never blocks anything.
public class Guide : ISaved
{
    public class Step
    {
        public string id, title, text;
        public Func<bool> done;
        public Func<string> count;          // "12 / 20" on the way, null: nothing to count
        public string[] marks = { };        // tool:Mine, cat:Склады, item:Storage, btn:upgrades, up:mine
        public Func<Vector2?> where;        // world units: what the arrow points at
        public string clip;                 // the film of it (Clips)
    }

    public class Chain { public string name; public int[] after = { 0 }; public Step[] steps; }      // after: the chains that have to be through before it comes up

    public readonly Chain[] Chains;
    readonly HashSet<string> made = new HashSet<string>();
    int shown;                              // the chain on the panel
    bool folded;
    Step cheer;                             // just done: a tick and a pause before the next one
    float cheerUntil, nextLook;

    readonly BuildUI build;
    readonly MachineSystem machines;
    readonly ConstructionSystem sites;
    readonly PlayerTools tools;
    readonly Upgrades ups;
    readonly FluidSim sim;
    readonly GameAudio audio;

    /// Whether it is there at all; set every frame.
    public bool Visible;
    public Func<bool> WebOpen = () => false;

    public Guide(BuildUI build, MachineSystem machines, ConstructionSystem sites, PlayerTools tools, Upgrades ups, FluidSim sim, GameAudio audio)
    {
        this.build = build; this.machines = machines; this.sites = sites; this.tools = tools; this.ups = ups; this.sim = sim; this.audio = audio;
        Chains = MakeChains();
    }

    // ------------------------------------------------------------ what there is
    Machine Of(MachineKind k, int mat = 0) => machines.List.Find(m => m.kind == k && (mat == 0 || m.mat == mat));
    Site Plan(MachineKind k) { string n = MachineSystem.NameOf(k); return sites.List.Find(s => s.name == n); }
    int Stored(int mat) => machines.InStorages(mat);
    int Hand(int mat) => tools.HeldMat == mat ? tools.Held : 0;
    /// Loose, in the hook and in storages.
    int All(int mat) => sim.MatCount[mat] + Hand(mat) + Stored(mat);
    int Most(MachineKind k, Func<Machine, int> f) => machines.List.Where(m => m.kind == k).Select(f).DefaultIfEmpty(0).Max();
    /// The top of it, for the arrow.
    Vector2? At(MachineKind k)
    {
        if (Of(k) is Machine m) return new Vector2(m.Center.x, (m.origin.y + MachineSystem.CubesOf(k).y) * FluidSim.Cube);
        return Plan(k) is Site s ? new Vector2(s.cubes.center.x, s.cubes.yMax) * FluidSim.Cube : (Vector2?)null;
    }
    int Coal() => All(Mat.Charcoal) + All(Mat.CoalLump);
    bool HasIron() => All(Mat.IronIngot) >= 10;
    WheelSystem.Wheel Wheel() => sim.Wheels.List.Find(w => w.dynamo != 0) ?? sim.Wheels.List.FirstOrDefault();
    Vector2? Hub() => Wheel()?.center;
    static string Of(int have, int need) => $"{Mathf.Min(have, need)} / {need}";

    Chain[] MakeChains()
    {
        const MachineKind store = MachineKind.Storage, mill = MachineKind.Sawmill, gun = MachineKind.Launcher;
        return new[]
        {
            new Chain { name = "Первые монеты", after = new int[0], steps = new[]
            {
                new Step { id = "look", title = "Осмотритесь", text = "WASD или правая кнопка мыши — двигать камеру, колесо — приближать. F — вернуться домой",
                    done = () => panned && zoomed },
                new Step { id = "chop", title = "Срубите дерево", text = "«Сбор» (Q): держите левую кнопку на стволе у самой земли, пока дерево не упадёт", marks = new[] { "tool:Mine" }, where = Tree, clip = "chop",
                    done = () => All(Mat.Logs) >= 20 || Of(store) != null || Of(mill) != null, count = () => Of(All(Mat.Logs), 20) },
                new Step { id = "grab", title = "Поднимите брёвна", text = "«Захват» (G): зажмите левую кнопку над брёвнами. Отпустите — высыплются", marks = new[] { "tool:Grab" }, clip = "grab",
                    done = () => lifted >= 5 || Of(store) != null || sites.List.Exists(s => s.item == Mat.Logs && s.have > 0), count = () => Of(lifted, 5) },
                new Step { id = "plan", title = "Поставьте склад", text = "«Склады» → «Склад». Появится план: ему нужно 20 брёвен", marks = new[] { "cat:Склады", "item:Storage" }, clip = "storage",
                    done = () => At(store) != null },
                new Step { id = "store", title = "Принесите брёвна", text = "Отпустите крюк над планом склада. Число на нём покажет, сколько ещё нужно", marks = new[] { "tool:Grab" }, where = () => At(store),
                    done = () => Of(store) != null, count = () => Plan(store) is Site s ? $"{s.Have} / {s.Need}" : null },
                new Step { id = "fill", title = "Пополните склад", text = "Отпустите крюк с брёвнами над складом. Стройка потом сама берёт с него материалы", marks = new[] { "tool:Grab" }, where = () => At(store),
                    done = () => Stored(Mat.Logs) >= 10, count = () => Of(Stored(Mat.Logs), 10) },
                new Step { id = "mill", title = "Поставьте лесопилку", text = "«Механизмы» → «Лесопилка». Брёвна для неё спишутся со склада сразу", marks = new[] { "cat:Механизмы", "item:Sawmill" }, clip = "sawmill",
                    done = () => Of(mill) != null, count = () => Plan(mill) is Site s ? $"{s.Have} / {s.Need}" : null },
                new Step { id = "planks", title = "Напилите досок", text = "Отпустите 8 брёвен над лесопилкой. Из каждого выйдет 2 доски: хватит на пушку и ленту к ней", marks = new[] { "tool:Grab" }, where = () => At(mill), clip = "sawmill",
                    done = () => Most(mill, m => m.crafted) >= 8, count = () => Of(Most(mill, m => m.crafted), 8) },
                new Step { id = "gun", title = "Поставьте пушку доставки", text = "«Склады» → «Пушка доставки»: 10 досок и чистое небо. Ставьте у выхода лесопилки: оттуда к ней пойдёт лента", marks = new[] { "cat:Склады", "item:Launcher" }, where = () => At(gun) ?? At(mill), clip = "launcher",
                    done = () => Of(gun) != null, count = () => Plan(gun) is Site s ? $"{s.Have} / {s.Need}" : null },
                new Step { id = "belts", title = "Подведите к пушке ленту", text = "«Логистика» → «Конвейер»: клик у выхода лесопилки, клик у входа пушки — путь найдётся сам. Доски на план — крюком", marks = new[] { "cat:Логистика", "item:Conveyor" }, where = () => At(gun), clip = "conveyor",
                    done = () => Most(gun, m => m.byBelt) >= 5, count = () => "лентой в пушку: " + Of(Most(gun, m => m.byBelt), 5) },
                new Step { id = "sell", title = "Продайте доски", text = "Доски едут в пушку сами, можно добавить и крюком. Она стреляет раз в минуту, и после выстрела приходят монеты", marks = new[] { "tool:Grab" }, where = () => At(gun), clip = "launcher",
                    done = () => machines.Market.Coins + machines.Market.Spent > 0, count = () => Of(gun) == null ? null : "выстрел через " + machines.Market.Timer },
                new Step { id = "buy", title = "Купите улучшение", text = "«Улучшения» (U) → «Радиус сбора», 10 монет. Монеты дают доски: по одной за штуку", marks = new[] { "btn:upgrades", "up:mine" },
                    done = () => ups.Level("mine") >= 1, count = () => Of(machines.Market.Coins, 10) },
                new Step { id = "auto", title = "Пусть работает само", text = "Лента от выхода склада ко входу лесопилки, в обход — клики по дороге. Лишнее на ней закройте фильтром: клик по складу", marks = new[] { "cat:Логистика", "item:Conveyor" }, where = () => At(mill), clip = "belts",
                    done = () => Most(mill, m => m.byBelt) >= 10, count = () => "лентой в лесопилку: " + Of(Most(mill, m => m.byBelt), 10) },
            } },
            new Chain { name = "Копаем", steps = new[]
            {
                new Step { id = "gravel", title = "Накопайте щебня", text = "«Сбор» (Q) по серому камню под землёй: земля — 3 удара, камень — 6. Нужно 10 щебня", marks = new[] { "tool:Mine" }, clip = "dig",
                    done = () => All(Mat.Gravel) >= 10, count = () => Of(All(Mat.Gravel), 10) },
                new Step { id = "stonestore", title = "Каменный склад", text = "Поставьте каменный склад прямо поверх деревянного, 40 щебня: он вдвое больше и не горит, а груз останется", marks = new[] { "cat:Склады", "item:Storage" }, where = () => At(store),
                    done = () => Of(store, Mat.Stone) != null, count = () => Plan(store) is Site s ? $"{s.Have} / {s.Need}" : null },
            } },
            new Chain { name = "Лес не кончается", steps = new[]
            {
                new Step { id = "nursery", title = "Питомник", text = $"Ветки от деревьев — в питомник: из {Recipes.Nursery[0].inCount[0]} веток вырастает саженец", marks = new[] { "cat:Механизмы", "item:Nursery" }, where = () => At(MachineKind.Nursery), clip = "nursery",
                    done = () => Most(MachineKind.Nursery, m => m.crafted) >= 1 },
                new Step { id = "forester", title = "Откройте лесника", text = "«Улучшения» (U) → «Лесник», 15 монет. Там же потом можно ускорить рост деревьев", marks = new[] { "btn:upgrades", "up:planter" },
                    done = () => ups.Level("planter") >= 1 || Of(MachineKind.Forester) != null, count = () => Of(machines.Market.Coins, 15) },
                new Step { id = "planter", title = "Лесник", text = "«Механизмы» → «Лесник»: 10 досок и 40 земли. Дерево растёт у него внутри. Вплотную друг к другу — одно здание", marks = new[] { "cat:Механизмы", "item:Forester" }, clip = "forester",
                    done = () => Of(MachineKind.Forester) != null, count = () => Plan(MachineKind.Forester) is Site s ? $"{s.Have} / {s.Need}" : null },
                new Step { id = "sapling", title = "Дайте ему саженец", text = "Саженцы — в нижний вход лесника: лентой или крюком. Он сам посадит, срубит и поднимет дерево наверх", marks = new[] { "tool:Grab" }, where = () => At(MachineKind.Forester), clip = "forester",
                    done = () => Most(MachineKind.Forester, m => m.forester.planted) >= 1 },
                new Step { id = "woodline", title = "Лента к складу", text = "Клик у верхнего выхода лесника, клик у входа склада: брёвна и ветки поедут сами", marks = new[] { "cat:Логистика", "item:Conveyor" }, where = () => At(MachineKind.Forester), clip = "conveyor",
                    done = () => Most(MachineKind.Forester, m => m.forester.felled) >= 1 && Most(store, m => m.byBelt) >= 10, count = () => "лентой на склад: " + Of(Most(store, m => m.byBelt), 10) },
            } },
            // long and dear next to the rest, so it waits until all of that is done
            new Chain { name = "Металл", after = new[] { 0, 1, 2 }, steps = new[]
            {
                new Step { id = "copper", title = "Найдите медь", text = "Рыжие жилы медной руды лежат глубже 8 кубов. Копайте вниз, внизу темно — повесьте лампу", marks = new[] { "tool:Mine", "cat:Тепло", "item:Lamp" }, clip = "copper",
                    done = () => All(Mat.CopperOre) >= 1 },
                new Step { id = "torch", title = "Откройте «Нагрев»", text = "«Улучшения» (U) → «Нагрев». Факел (E) поджигает ветки, а от них займутся и брёвна", marks = new[] { "btn:upgrades", "up:heat" },
                    done = () => tools.HeatLevel > 0, count = () => Of(machines.Market.Coins, ups.Find("heat").PathCost) },
                new Step { id = "foundry", title = "Откройте литьё", text = "«Улучшения» (U) → «Литейная машина» и «Клапан с фильтром»: он выпустит из печи расплав, но не руду", marks = new[] { "btn:upgrades", "up:caster", "up:valveFilter" },
                    done = () => Of(MachineKind.Caster) != null || (ups.Level("caster") > 0 && ups.Level("valveFilter") > 0),
                    count = () => Of(machines.Market.Coins, ups.Find(ups.Level("caster") > 0 ? "valveFilter" : "caster").PathCost) },
                new Step { id = "smelter", title = "Сложите плавильню", text = "Каменная печь в два этажа: внизу горят брёвна, над ними пол в 1 куб камня («Плита»), на нём плавится руда", marks = new[] { "cat:Платформы" }, clip = "smelter",
                    done = () => sim.MatCount[Mat.MoltenCopper] > 0 || Most(MachineKind.Caster, m => m.crafted) > 0 },
                new Step { id = "caster", title = "Поставьте литейную машину", text = "«Тепло» → «Литейная машина». Фильтр «медь (расплав)» в стене над полом, от него короткий каменный скат в её чашу", marks = new[] { "cat:Тепло", "item:Caster" }, where = () => At(MachineKind.Caster), clip = "caster",
                    done = () => Of(MachineKind.Caster) != null, count = () => Plan(MachineKind.Caster) is Site s ? $"{s.Have} / {s.Need}" : null },
                new Step { id = "ingots", title = "Отлейте слитки", text = "Все ленты у печи — каменные: деревянные сгорят. Ими же увозите слитки, они выходят раскалёнными", marks = new[] { "cat:Логистика", "item:Conveyor" }, where = () => At(MachineKind.Caster), clip = "caster",
                    done = () => Most(MachineKind.Caster, m => m.crafted) >= 10, count = () => Of(Most(MachineKind.Caster, m => m.crafted), 10) },
            } },
            new Chain { name = "Железо", after = new[] { 3 }, steps = new[]
            {
                new Step { id = "iron", title = "Найдите железо", text = "Красно-бурые жилы железной руды лежат глубже медных. В какой стороне искать, подскажет «Георадар» (N)", marks = new[] { "tool:Mine" },
                    done = () => All(Mat.IronOre) >= 1 || HasIron() },
                // whoever has dug up lump coal does without it
                new Step { id = "charcoal", title = "Выжгите уголь", text = "Железу мало жара дров. Подожгите кучу брёвен (E) и через 5 секунд засыпьте землёй: без воздуха выйдет уголь", marks = new[] { "tool:Ignite" }, clip = "charcoal",
                    done = () => Coal() >= 10 || HasIron(), count = () => $"{Of(Coal(), 10)}, годится и кусковой из-под земли" },
                new Step { id = "coalfire", title = "Расплавьте руду на угле", text = "Нужно 1538 °C. Печь та же, что для меди, но в топке уголь: внизу брёвна на растопку, уголь поверх них", marks = new[] { "tool:Ignite" }, clip = "ironSmelter",
                    done = () => sim.MatCount[Mat.MoltenMetal] > 0 || HasIron() },
                new Step { id = "ironcast", title = "Отлейте железо", text = "Клапан из печи — с фильтром «Железо (расплав)», дальше короткий скат и литейная машина. Лента от неё — каменная", marks = new[] { "cat:Тепло", "item:Caster" }, where = () => At(MachineKind.Caster), clip = "ironSmelter",
                    done = HasIron, count = () => Of(All(Mat.IronIngot), 10) },
            } },
            new Chain { name = "Электричество", after = new[] { 4 }, steps = new[]
            {
                new Step { id = "power", title = "Откройте турбину", text = "«Улучшения» (U) → «Турбина и динамо». С током буры и лесопилки работают втрое быстрее", marks = new[] { "btn:upgrades", "up:dynamo" },
                    done = () => ups.Level("dynamo") > 0 || Wheel() != null, count = () => Of(machines.Market.Coins, ups.Find("dynamo").PathCost) },
                new Step { id = "wheel", title = "Поставьте турбину", text = "«Электрика» → «Турбина». Крутить её будет пар снизу, так что под ней нужно место для котла. Медная легче деревянной", marks = new[] { "cat:Электрика", "item:Turbine" }, clip = "boiler",
                    done = () => Wheel() != null },
                new Step { id = "rotor", title = "Наденьте динамо", text = "«Электрика» → «Динамо», клик по оси турбины. Ротор крутится в медных катушках и даёт ток", marks = new[] { "cat:Электрика", "item:Dynamo" }, where = Hub, clip = "dynamo",
                    done = () => sim.Wheels.List.Exists(w => w.dynamo != 0) },
                new Step { id = "steam", title = "Пустите на неё пар", text = "Котёл: топка, над ней плита, на плите вода, сверху крышка со щелью. Щель — под краем турбины, а не под осью", marks = new[] { "cat:Платформы" }, where = Hub, clip = "boiler",
                    done = () => sim.Wheels.List.Exists(w => w.dynamo != 0 && Mathf.Abs(w.Rpm) >= 1f), count = () => Wheel() is WheelSystem.Wheel w ? $"{Mathf.Abs(w.Rpm):0.0} об/мин" : null },
                new Step { id = "wire", title = "Подключите механизм", text = "«Электрика» → «Провод»: клик по зажиму динамо, клик по буру или лесопилке. Куда идёт ток, видно в «Ток» (V)", marks = new[] { "cat:Электрика", "item:Wire" }, where = Hub, clip = "wire",
                    done = () => sim.Wheels.List.Exists(w => w.watts >= 1f) },
                new Step { id = "cell", title = "Запасите лишнее", text = "«Аккумулятор» берёт ток, который не нужен механизмам, и отдаёт, когда его не хватает. Но вернёт только 60 %", marks = new[] { "cat:Электрика", "item:Accumulator" }, where = () => At(MachineKind.Accumulator), clip = "accumulator",
                    done = () => machines.List.Exists(m => m.kind == MachineKind.Accumulator && m.charge > 1f) },
            } },
        };
    }

    // ------------------------------------------------------------ progress
    public Step Current
    {
        get
        {
            if (cheer != null) return cheer;
            return shown < Chains.Length ? Next(Chains[shown]) : null;
        }
    }
    Step Next(Chain c) => Array.Find(c.steps, s => !made.Contains(s.id));
    int Made(Chain c) => c.steps.Count(s => made.Contains(s.id));
    bool Open(int i) => Next(Chains[i]) != null && Array.TrueForAll(Chains[i].after, k => Next(Chains[k]) == null);
    public string State => Current == null ? "end" : $"{Chains[shown].name}:{Array.IndexOf(Chains[shown].steps, Current) + 1}{(cheer != null ? "+" : "")}";

    bool panned, zoomed;
    int lifted;                     // the most logs the hook has held: looked at every frame, a quick hand lets go at once
    Vector2 lookFrom;
    float ppcFrom;

    public void Clear() { made.Clear(); shown = 0; cheer = null; folded = panned = zoomed = false; lifted = 0; ppcFrom = 0f; tree = null; }

    public void Skip() { var s = Current; if (s != null && cheer == null) { made.Add(s.id); Choose(); } }

    /// The panel stays on its chain while there is something left in it, then takes the next.
    void Choose()
    {
        if (shown < Chains.Length && Next(Chains[shown]) != null) return;
        shown = Enumerable.Range(0, Chains.Length + 1).First(i => i == Chains.Length || Open(i));
    }

    /// `middle`: of the camera, world units.
    public void Update(Vector2 middle, float ppc)
    {
        if (!Visible) return;
        if (ppcFrom <= 0f) { lookFrom = middle; ppcFrom = ppc; }
        panned |= (middle - lookFrom).magnitude > 60f / ppc;
        zoomed |= Mathf.Abs(Mathf.Log(ppc / ppcFrom)) > 0.12f;
        lifted = Mathf.Max(lifted, Hand(Mat.Logs));
        if (cheer != null && Time.unscaledTime >= cheerUntil) { cheer = null; Choose(); }
        if (Time.unscaledTime < nextLook) return;
        nextLook = Time.unscaledTime + 0.25f;
        var now = Current;
        foreach (var c in Chains) foreach (var s in c.steps) if (!made.Contains(s.id) && s.done()) made.Add(s.id);
        if (cheer == null && now != null && made.Contains(now.id))
        {
            cheer = now;
            cheerUntil = Time.unscaledTime + 1.5f;
            audio.Play(GameAudio.Sfx.StepDone, 0.5f, 0f);
        }
        if (cheer == null) Choose();
    }

    /// The nearest tree to home that the world was made with.
    Vector2? tree;
    Vector2? Tree()
    {
        if (tree != null) return tree;
        var w = ScenePresets.World;
        float best = float.MaxValue, home = ScenePresets.Origin.x / FluidSim.Cube + ScenePresets.SceneW / FluidSim.Cube / 2;
        for (int x = 1; x < FluidSim.CubesW - 1; x++)
            if (w.top[x] + 6 < FluidSim.CubesH && w.mats[(w.top[x] + 2) * FluidSim.CubesW + x] == Mat.Wood && Mathf.Abs(x - home) < best)
            {
                best = Mathf.Abs(x - home);
                tree = new Vector2(x + 1, w.top[x] + 3) * FluidSim.Cube;
            }
        return tree;
    }

    // ------------------------------------------------------------ what is marked
    /// A closed section blinks, in an open one the item, and nothing once it is on the cursor.
    public bool Marked(string id)
    {
        var s = Visible && !folded && cheer == null ? Current : null;
        if (s == null) return false;
        string item = Array.Find(s.marks, m => m.StartsWith("item:"));
        // ordered already: now it needs its material
        if (item != null && Enum.TryParse(item.Substring(5), out MachineKind kind) && Plan(kind) != null) return id == "tool:Grab" && tools.Current != PlayerTools.Tool.Grab;
        if (Array.IndexOf(s.marks, id) < 0) return false;
        if (item != null)
        {
            if (build.Selected != null && "item:" + build.Selected.kind == item) return false;
            if (id.StartsWith("cat:")) return build.OpenCategory < 0 || "cat:" + BuildCatalog.Categories[build.OpenCategory].name != id;
        }
        if (id.StartsWith("tool:")) return tools.Current.ToString() != id.Substring(5) && !build.Active;
        return true;
    }

    /// A pulsing golden frame (on the panels' scale).
    public static void Mark(Rect r)
    {
        float k = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f), o = 2f + 3f * k;
        Gfx.Frame(new Rect(r.x - o, r.y - o, r.width + 2 * o, r.height + 2 * o), new Color(1f, 0.8f, 0.3f, 0.55f + 0.45f * k), 3f);
    }

    // ------------------------------------------------------------ drawing
    const float W = 260f;
    Rect panel;
    GUIStyle head, body, tiny, btn;
    static Texture2D arrow;

    public Rect Panel => panel;
    /// Where the panels under it begin.
    public float Bottom => Visible && Current != null ? panel.yMax + 8f : 46f;
    public bool Contains(Vector2 p) => Visible && Current != null && panel.Contains(p);

    /// `small`: a list of materials needs the room, only the title stays.
    public void Draw(bool small)
    {
        var s = Visible ? Current : null;
        if (s == null) { panel = Rect.zero; return; }
        if (head == null)
        {
            head = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, richText = true, wordWrap = true };
            body = new GUIStyle(GUI.skin.label) { fontSize = 12, richText = true, wordWrap = true };
            tiny = new GUIStyle(GUI.skin.label) { fontSize = 11, richText = true };
            btn = new GUIStyle(GUI.skin.button) { fontSize = 11, richText = true };
        }
        var c = Chains[shown];
        int at = Array.IndexOf(c.steps, s) + 1;
        bool others = Enumerable.Range(0, Chains.Length).Count(Open) > 1;
        if (folded || small)
        {
            panel = new Rect(Ui.W - W - 8, 46, W, 26);
            Hud.Back(panel);
            GUI.Label(new Rect(panel.x + 8, panel.y + 4, W - 80, 20), $"<color=#ffd070>{at}/{c.steps.Length}</color> {s.title}", tiny);
            if (folded && GUI.Button(new Rect(panel.xMax - 74, panel.y + 3, 70, 20), "Показать", btn)) folded = false;
            return;
        }
        float th = body.CalcHeight(new GUIContent(s.text), W - 20);
        string count = cheer == null ? s.count?.Invoke() : null;
        // the film of the step where there is room for it
        const float FilmH = (W - 20) * Films.H / Films.W;
        bool film = Films.Has(s.clip) && !build.Active && Ui.H >= 760f;
        panel = new Rect(Ui.W - W - 8, 46, W, 52 + th + (count != null ? 18 : 0) + (film ? FilmH + 8 : 0) + 34);
        Hud.Back(panel);
        Gfx.Frame(panel, cheer != null ? new Color(0.5f, 0.95f, 0.5f, 0.9f) : new Color(1f, 0.8f, 0.35f, 0.5f), cheer != null ? 2f : 1f);
        GUI.Label(new Rect(panel.x + 10, panel.y + 4, W - 20, 18), $"<color=#aaa>{c.name} · {at} из {c.steps.Length}</color>", tiny);
        var bar = new Rect(panel.x + 10, panel.y + 23, W - 20, 3);
        Gfx.Fill(bar, new Color(1, 1, 1, 0.15f));
        Gfx.Fill(new Rect(bar.x, bar.y, bar.width * Made(c) / c.steps.Length, bar.height), Ui.Gold);
        GUI.Label(new Rect(panel.x + 10, panel.y + 28, W - 20, 22), cheer != null ? $"<color=#90f090>{s.title}</color>" : s.title, head);
        if (cheer != null)
        {
            var t = new Vector2(panel.xMax - 26, panel.y + 38);
            Gfx.Line(t + new Vector2(-7, 0), t + new Vector2(-1, 6), 3f, new Color(0.55f, 1f, 0.55f));
            Gfx.Line(t + new Vector2(-2, 6), t + new Vector2(9, -7), 3f, new Color(0.55f, 1f, 0.55f));
        }
        float y = panel.y + 50;
        GUI.Label(new Rect(panel.x + 10, y, W - 20, th + 2), s.text, body);
        y += th + 2;
        if (count != null) { GUI.Label(new Rect(panel.x + 10, y, W - 20, 18), $"<color=#ffd070>{count}</color>", tiny); y += 18; }
        if (film) Films.Draw(new Rect(panel.x + 10, y + 4, W - 20, FilmH), s.clip);
        y = panel.yMax - 26;
        if (GUI.Button(new Rect(panel.x + 8, y, 70, 20), "Свернуть", btn)) folded = true;
        if (GUI.Button(new Rect(panel.x + 82, y, 100, 20), "Пропустить шаг", btn)) Skip();
        if (others && GUI.Button(new Rect(panel.x + 186, y, 66, 20), "Другое", btn))
        {
            cheer = null;
            do shown = (shown + 1) % Chains.Length; while (!Open(shown));
        }
    }

    /// The arrow to what the step is about, at the edge of the screen when it is out of sight. Pixels; after Gfx.SetView.
    public void DrawWorld()
    {
        var s = Visible && !folded && cheer == null ? Current : null;
        var to = s?.where?.Invoke();
        if (to == null) return;
        if (arrow == null) arrow = Arrow();
        var p = Gfx.ToGui(to.Value);
        float k = Ui.Scale, m = 70f * k, bob = Mathf.Sin(GameClock.Real * 5f) * 5f * k, size = 34f * k;
        var inside = new Rect(m + 60f * k, m, Screen.width - 2 * m - 280f * k, Screen.height - 2 * m - 30f * k);
        bool seen = inside.Contains(p);
        var at = seen ? p - new Vector2(0, 30f * k + bob) : new Vector2(Mathf.Clamp(p.x, inside.x, inside.xMax), Mathf.Clamp(p.y, inside.y, inside.yMax));
        float turn = seen ? 0f : Mathf.Atan2(p.y - at.y, p.x - at.x) * Mathf.Rad2Deg - 90f;
        var old = Ui.Matrix;
        Gfx.Rotate(turn, at);
        GUI.DrawTexture(new Rect(at.x - size * 0.5f, at.y - size * 0.5f, size, size), arrow);
        Ui.Matrix = old;
    }

    /// Points down.
    static Texture2D Arrow()
    {
        const int N = 16;
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        bool In(int x, int y) => y >= 1 && (y < 8 ? Mathf.Abs(x - 7.5f) < y : y < 15 && Mathf.Abs(x - 7.5f) < 3);
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                bool rim = !In(x, y) && (In(x + 1, y) || In(x - 1, y) || In(x, y + 1) || In(x, y - 1));
                t.SetPixel(x, y, In(x, y) ? (x < 8 ? new Color(1f, 0.86f, 0.45f) : new Color(1f, 0.72f, 0.25f)) : rim ? new Color(0.12f, 0.1f, 0.08f) : Color.clear);
            }
        t.Apply();
        return t;
    }

    // ------------------------------------------------------------ saving
    public string Id => "guide";
    public int Version => 1;

    public void Write(SaveWriter w)
    {
        w.Write(folded); w.Write(panned); w.Write(zoomed); w.Write((byte)shown);
        w.Write(made.Count);
        foreach (var s in made.OrderBy(n => n, StringComparer.Ordinal)) w.Write(s);
    }

    public void Read(SaveReader r)
    {
        folded = r.ReadBoolean(); panned = r.ReadBoolean(); zoomed = r.ReadBoolean(); shown = Mathf.Min(r.ReadByte(), Chains.Length);
        for (int n = r.ReadInt32(); n > 0; n--) made.Add(r.ReadString());
        Choose();
    }

    // ------------------------------------------------------------ checks (-guidetest)
    /// Texts that are too long, and marks that nothing on the screen answers to.
    public string Faults(Hud hud)
    {
        var bad = new List<string>();
        foreach (var c in Chains) foreach (var s in c.steps)
        {
            if (s.text.Length > 120) bad.Add($"{s.id}: {s.text.Length} знаков");
            foreach (var m in s.marks)
            {
                string v = m.Substring(m.IndexOf(':') + 1);
                bool ok = m.StartsWith("tool:") ? hud.Tools.Exists(t => t.tool.ToString() == v)
                    : m.StartsWith("cat:") ? BuildCatalog.Categories.Exists(k => k.name == v && Array.TrueForAll(s.marks, n => !n.StartsWith("item:") || k.Shown.Exists(i => "item:" + i.kind == n)))
                    : m.StartsWith("item:") ? BuildCatalog.Categories.Exists(k => k.Shown.Exists(i => i.kind.ToString() == v))
                    : m.StartsWith("up:") ? ups.Find(v) != null : m == "btn:upgrades";
                if (!ok) bad.Add($"{s.id}: {m}");
            }
        }
        return bad.Count == 0 ? "ok" : string.Join("; ", bad);
    }
}
