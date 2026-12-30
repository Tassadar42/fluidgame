using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// What the build menu offers: categories (bottom bar) and their items. Things are placed cube by cube. Shapes are
/// masks on a square of N x N cubes, belts, troughs and beams are lines of any length (Run, BuildLine.cs); rotations are not separate items (R turns any of them by 90 degrees).
public static class BuildCatalog
{
    /// Side of a building block in cubes (4 x 4 = 16 cubes = 8 x 8 world units): shapes, walls of machines, the step
    /// of a dragged wall. Masks support up to 8.
    public const int N = 4;

    public enum Kind { Shape, Turbine, Conveyor, Drill, BigDrill, Valve, Storage, Sawmill, Launcher, Caster, Nursery, Planter, Splitter, Crossing, Lamp, Doser, Dynamo, Accumulator, Pole, Wire, Well, Pipe, Pump, Column, Burner, Crusher, Mirrors, Cooler, Gate, Signal, Device, Tap, WindTurbine, Knife, Electrode, Drive, Enricher, BigTurbine, Switch, Transformer, Tube, TubeIn, TubeOut, Forester, Mixer, Emitter, Photo }

    /// One material a building can be made of, its price in loose materials and what it does to the building.
    public class Option
    {
        public int mat;               // the body's material
        public int item;              // what is paid
        public int count;             // how much (0: by cubes, see CubePrice)
        public int also, alsoCount;   // a second thing it takes (0: nothing)
        public float watts;           // current it takes while it works (0: works by itself)
        public int level;             // ... and at what voltage (PowerSystem.Volts)
        public float boost = 1f;      // over 1: works without current too, with it so many times faster
        public int grade;             // drill: the hardest rock it takes (MaterialDB.Grade)
        public float feed = 1f;       // planter: over 1: with ash its trees grow so many times faster
        public int ash;               // ... and take so much of it a stage
        public float speed = 1f;      // sawmill, nursery: crafting, drill, planter: the winch; belts: MatProps.beltSpeed
        /// Its pace at this share of the current it asks for.
        public float Rate(float power) => watts <= 0f ? 1f : boost > 1f ? Mathf.Lerp(1f, boost, power) : power;
    }

    /// Price of plain building cubes: one item for every CubesPerItem cubes, rounded up; what the rounding leaves over is
    /// remembered (MachineSystem.BookCubes).
    public const int CubesPerItem = 4;
    public static int CubePrice(float cubes) => Mathf.CeilToInt(cubes / CubesPerItem - 1e-4f);

    public class Item
    {
        public string name, hint;
        public Kind kind;
        public bool[] cells;          // N * N, index y * N + x, y up (rotation 0)
        public bool line;             // laid in lines of any length: belts, troughs, beams
        public bool diagonal;         // line: at 45 degrees
        public bool trough;           // shape: floor of a trough, the front wall over it is drawn by the renderer
        public bool hidden;           // not offered in the menu; everything else about it works
        public bool filter;           // valve: lets through only the materials ticked in its settings
        public DeviceKind device;     // Kind.Device: which one
        public Texture2D icon;
        public Option[] options;      // materials it can be built from, the first is the usual one
        public int CellCount { get { int c = 0; if (cells != null) foreach (var b in cells) if (b) c++; return c; } }
    }

    public class Category
    {
        public string name, hint;
        public readonly List<Item> items = new List<Item>();
        List<Item> shown;
        /// What the menu offers, in the order of the number keys.
        public List<Item> Shown => shown ??= items.FindAll(i => !i.hidden);
    }

    /// Solid, finished materials that plain walls, valves and turbines are built from.
    public static readonly int[] Materials = { Mat.Wood, Mat.Stone, Mat.Basalt, Mat.Limestone, Mat.Slate, Mat.Quartzite, Mat.Obsidian, Mat.BrickWall, Mat.Metal, Mat.Copper, Mat.Aluminium };

    /// The bevel, and what is left of its square: a line of bevels along their slope gets these between them.
    public static Item Bevel, BevelCorner;

    static List<Category> categories;
    /// Built on first use (on the main thread: icons are textures).
    public static List<Category> Categories => categories ??= BuildCategories();

    static Option Price(int mat, int count, float speed = 1f, int item = 0) =>
        new Option { mat = mat, item = item != 0 ? item : MaterialDB.ItemOf[mat], count = count, speed = speed };

    static Option Price2(int mat, int count, int also, int alsoCount, float speed = 1f, int item = 0)
    {
        var o = Price(mat, count, speed, item);
        o.also = also; o.alsoCount = alsoCount;
        return o;
    }

    static Option Wired(float watts, Option o, int level = 0) { o.watts = watts; o.level = level; return o; }

    /// Drills and sawmills: a wheel that turns well (100 W) feeds a dozen of them.
    public const float SmallWatts = 8f, DrillBoost = 3f, SawBoost = 2f;
    static Option Boosted(float boost, Option o, float watts = SmallWatts) { o.watts = watts; o.boost = boost; return o; }
    static Option Fed(float feed, int ash, Option o) { o.feed = feed; o.ash = ash; return o; }
    static Option DrillOf(int mat, float speed, int grade) { var o = Boosted(DrillBoost, Price(mat, 20, speed)); o.grade = grade; return o; }
    /// Three times the shaft for twice the current.
    static Option BigDrillOf(int mat, float speed, int grade) { var o = DrillOf(mat, speed, grade); o.count = 50; o.watts = 2f * SmallWatts; return o; }

    static Option[] byCubes;
    static Option[] ByCubes => byCubes ??= Array.ConvertAll(Materials, m => Price(m, 0));
    /// Walls and roofs also come in glass: the sun shines through (SunK, SightK); and in coke and graphite: they conduct and never melt.
    static Option[] ForWalls => Array.ConvertAll(ByCubes, o => o).Append(Price(Mat.Glass, 0)).Append(Price(Mat.CokeRod, 0)).Append(Price(Mat.GraphiteRod, 0)).ToArray();

    /// The option of an item for a material; a material it is not offered in (tests, debug) counts as a plain one.
    public static Option OptionOf(Item it, int mat) =>
        Array.Find(it.options, o => o.mat == mat) ?? Price(mat, it.options[0].count);

    /// What a built cube was paid with (and gives back): a wooden belt takes planks, a wooden wall logs.
    public static int PaidWith(int mat, uint flags) => (flags & FlagConveyor) != 0 ? OptionOf(Kind.Conveyor, mat).item : MaterialDB.ItemOf[mat];

    static readonly Dictionary<Kind, Item> byKind = new Dictionary<Kind, Item>();

    public static Option OptionOf(Kind kind, int mat)
    {
        if (!byKind.TryGetValue(kind, out var it))
        {
            foreach (var c in Categories) { it = c.items.Find(i => i.kind == kind); if (it != null) break; }
            byKind[kind] = it;
        }
        return OptionOf(it, mat);
    }

    static Item[] devices;
    public static Item DeviceItem(DeviceKind k)
    {
        if (devices == null)
        {
            devices = new Item[Enum.GetValues(typeof(DeviceKind)).Length];
            foreach (var c in Categories) foreach (var i in c.items) if (i.kind == Kind.Device) devices[(int)i.device] = i;
        }
        return devices[(int)k];
    }

    /// The first item of a kind.
    public static Item Find(Kind kind) { OptionOf(kind, 0); return byKind[kind]; }

    static List<Category> BuildCategories()
    {
        ToolIcons.Init();
        var list = new List<Category>();
        Category Cat(string name, string hint) { var c = new Category { name = name, hint = hint }; list.Add(c); return c; }

        var plat = Cat("Платформы", "Блоки, плиты, балки и скосы из одного материала");
        // predicates on cube coordinates inside the tile, (0,0) = bottom left
        Shape(plat, "Блок", "Цельный квадрат", (x, y) => true);
        Shape(plat, "Полублок", "Половина квадрата у края", (x, y) => y < N / 2);
        Shape(plat, "Плита", "Тонкая плита в один куб у края", (x, y) => y == 0);
        Shape(plat, "Балка", "Балка по центру квадрата", (x, y) => Mathf.Abs(y + 0.5f - N * 0.5f) < N * 0.25f + 0.01f);
        Shape(plat, "Четверть", "Квадрат в углу", (x, y) => x < N / 2 && y < N / 2);
        Shape(plat, "Уголок", "Две тонкие стенки углом", (x, y) => x == 0 || y == 0);
        Shape(plat, "Скос", "Квадрат, разрезанный по диагонали. Ведите вдоль склона — ляжет ровный скат, углы под ним закроются сами", (x, y) => x + y <= N - 1);
        Bevel = plat.items[plat.items.Count - 1];
        Shape(plat, "Угол к скосу", "Закрывает ступеньку под скосом: вместе они — целый квадрат", (x, y) => x + y >= N);
        BevelCorner = plat.items[plat.items.Count - 1];
        Shape(plat, "Срезанный угол", "Блок со скошенным углом", (x, y) => x + y <= N);
        Shape(plat, "Клин", "Малый скос в углу", (x, y) => x + y <= N / 2 - 1);
        Shape(plat, "Наклонная балка", "Гладкая балка под 45° любой длины, не протекает. R — наклон в другую сторону", (x, y) => x == y || x == y + 1);
        plat.items[plat.items.Count - 1].line = plat.items[plat.items.Count - 1].diagonal = true;

        var mech = Cat("Механизмы", "Движущиеся части");
        mech.items.Add(new Item { name = "Бур", kind = Kind.Drill, icon = ToolIcons.Drill, options = new[] { Price(Mat.Wood, 20, 0.25f), DrillOf(Mat.Copper, 0.5f, 1), DrillOf(Mat.Metal, 0.75f, 3), DrillOf(Mat.Steel, 1.125f, 4) },
            hint = "Вышка 6×10 кубов: голова бурит столбец между опорами блоками 4×4, поднимает породу и ссыпает в чашу наверху. Из чаши берут захватом (G), а ленты у выходов слева и справа увозят сами; без ленты выход закрыт. Чаша полна — бур ждёт. Чем глубже, тем дольше рейсы. Чем глубже, тем твёрже порода: деревянный берёт землю, камень, известняк, уголь, медь и золото, медный — ещё железо, сланец и базальт, железный — боксит, кварцит и уран, стальной — обсидиан. Все, кроме деревянного, от тока работают втрое быстрее. Другой материал можно поставить поверх. Клик без инструмента — остановить или запустить" });
        mech.items.Add(new Item { name = "Большой бур", kind = Kind.BigDrill, icon = ToolIcons.BigDrill, options = new[] { BigDrillOf(Mat.Metal, 0.75f, 3), BigDrillOf(Mat.Steel, 1.125f, 4) },
            hint = "Вышка 14×10 кубов с шахтой втрое шире обычной: за рейс голова вынимает три блока сразу. Берёт те же породы и работает с той же скоростью, что обычный бур из того же металла, а тока ест только вдвое больше. Для узкой жилы и тесного места лучше обычный. Без тока копает медленно, от тока — втрое быстрее" });
        mech.items.Add(new Item { name = "Лесопилка", kind = Kind.Sawmill, icon = ToolIcons.Sawmill, options = new[] { Price(Mat.Wood, 5, 0.5f), Boosted(SawBoost, Price(Mat.Copper, 5, 0.75f)) },
            hint = $"4×1 блок: низкий конвейер, который по пути пилит брёвна на доски, 1 бревно → 2 доски. Вход слева, выход справа (R — зеркально). У входа копится запас до {MachineSystem.Pack} брёвен, дальше они едут через три пилы, доски складываются у выхода и уходят на ленту. Брёвна можно положить и захватом. Медная от тока пилит вдвое быстрее. Другой материал можно поставить поверх: содержимое сохранится. При разборе всё содержимое высыпается" });
        mech.items.Add(new Item { name = "Питомник", kind = Kind.Nursery, icon = ToolIcons.Nursery, options = new[] { Price(Mat.Wood, 5, 0.75f), Price(Mat.Stone, 5), Boosted(2f, Price(Mat.Copper, 5)), Boosted(3f, Price(Mat.Metal, 5), 1.5f * SmallWatts), Boosted(4f, Price(Mat.Steel, 5), 2f * SmallWatts) },
            hint = $"4×2 блока: {Recipes.Nursery[0].inCount[0]} «Веток и листвы» → 1 саженец. Вход слева, выход справа (R — зеркально): лента с ветками — во вход, саженцы уходят на ленту у выхода. Ветки можно положить и захватом. Металлический с током работает быстрее: медный вдвое, железный втрое, стальной вчетверо. Саженцы нужны леснику" });
        mech.items.Add(new Item { name = "Старый лесник", hidden = true, kind = Kind.Planter, icon = ToolIcons.Planter, options = new[] { Price(Mat.Wood, 10), Fed(2f, 1, Price(Mat.Copper, 10, 1.25f)), Fed(3f, 2, Price(Mat.Metal, 10, 1.5f)) },
            hint = $"5×9 кубов. Ставится высоко над землёй: до неё нужно от {TreeGrowth.Height} кубов и свободный проход. Лебёдка сажает саженец, ждёт {TreeGrowth.Stages * TreeGrowth.StageSeconds / 60f:0.#} мин, пока дерево вырастет, рубит его и поднимает в чашу наверху. Из чаши берут захватом, а лента у выхода увозит сама; без ленты выход закрыт. Саженцы — с ленты на вход внизу или захватом. R — вход и выход меняются сторонами. Входов слева два, саженцы можно подавать в любой. Медный и железный принимают в них и золу: с ней дерево растёт вдвое и втрое быстрее, железному золы нужно больше. Деревянный золу не берёт" });
        mech.items.Add(new Item { name = "Дробилка", kind = Kind.Crusher, icon = ToolIcons.Crusher, options = new[] { Price(Mat.Stone, 20, 0.5f), Price(Mat.Metal, 10) },
            hint = "8×8 кубов, сверху открытый бункер. Втягивает всё сыпучее, что в нём лежит, и размалывает: щебень → песок, сланцевый щебень → спрессованную глину, слитки → обратно в руду, лом или стекольную смесь. Остальное проходит как было. Насыпайте лентой, которая кончается над бункером, или захватом (G). Выходы внизу слева и справа, как у бура: без ленты, идущей от дробилки, выход закрыт; заняты оба — груз делится поровну. Каменная вдвое медленнее железной" });

        mech.items.Add(new Item { name = "Заслонка", kind = Kind.Gate, icon = ToolIcons.Gate, options = new[] { Price(Mat.Stone, 10), Price(Mat.Copper, 10), Price(Mat.Metal, 10), Price(Mat.Steel, 10) },
            hint = $"4×4 куба. Из корпуса выезжает балка толщиной 2 куба: держит насыпь, перекрывает воду и воздух. R — куда выезжает, [ ] — длина, от {MachineSystem.GateMin} до {MachineSystem.GateMax}. Без инструмента её тянут мышью; сыпучее на пути сдвигает, о твёрдое останавливается. Слушается и сигнала." });
        mech.items.Add(new Item { name = "Привод", kind = Kind.Drive, icon = ToolIcons.Drive, options = new[] { Price(Mat.Copper, 12), Price(Mat.Metal, 12), Price(Mat.Steel, 12) },
            hint = $"4×4 куба, поршень. Возит блоки, которые стоят вплотную перед его плитой: заслонку любой формы, графитовый стержень реактора, электрод дуговой печи. Берёт в каждом из четырёх рядов всё построенное подряд, до {MachineSystem.DriveLoad} кубов; что взял, подсвечено. R — куда толкает, [ ] — ход, от {MachineSystem.DriveMin} до {MachineSystem.DriveMax} кубов, блок в секунду. О твёрдое останавливается, сыпучее и воду раздвигает, а если им некуда деться — ждёт. Тянется мышью, слушается рычага и датчиков." });
        mech.items.Add(new Item { name = "Смеситель", kind = Kind.Mixer, icon = ToolIcons.Mixer, options = new[] { Boosted(MachineSystem.MixerBoost, Price(Mat.Stone, 20, 0.5f)), Boosted(MachineSystem.MixerBoost, Price(Mat.Metal, 20)) },
            hint = "4×3 блока, барабан с лопастями. Моет, разбавляет и смешивает: песок → чистый песок, чистый песок с золой → стекольная смесь, земля → глина и песок, спрессованная глина → много глины, известняк со щебнем и песком → бетон, урановая руда → чистая руда. Рецепт выбирают кликом по машине. Слева два входа с лент и труба для воды, справа два выхода на ленты и труба для готовой жидкости (R — зеркально). Воду можно принести захватом (G), им же забрать глину, бетон и готовые кубы у выходов. Первый продукт идёт в нижний выход, остальное — в верхний. Работает без тока, с током втрое быстрее. Железный вдвое быстрее каменного" });
        mech.items.Add(new Item { name = "Обогатитель", kind = Kind.Enricher, icon = ToolIcons.Enricher, options = new[] { Wired(MachineSystem.EnricherWatts, Price2(Mat.Steel, 40, Mat.WetConcrete, 40), 1) },
            hint = $"4×2 блока, пять центрифуг на бетонном основании. Жидкий бетон делает смеситель; на склад его не положить: принесите захватом (G) или доведите до стройки трубу. Делит урановую руду: {Recipes.Enricher[0].inCount[0]} куска → {Recipes.Enricher[0].outCount[0]} топливо и {Recipes.Enricher[0].outCount[1]} щебня. Вход слева, оба выхода справа (R — зеркально): внизу топливо, вверху щебень. Руду, промытую в смесителе, берёт тоже, и её нужно вдвое меньше: {Recipes.Enricher[1].inCount[0]} куска → {Recipes.Enricher[1].outCount[0]} топливо. Без ленты, идущей от выхода, он закрыт, и машина встаёт, когда ей некуда складывать. Нужен сильный ток: {MachineSystem.EnricherWatts:0} Вт при {PowerSystem.LevelText(1)}, то есть линия через трансформатор. Реактор — это куча топлива в стенах из камня или стали: чем её больше и чем ближе к ней графит, тем сильнее она греет. Уберёте графит — ослабеет" });
        mech.items.Add(new Item { name = "Скважина", kind = Kind.Well, icon = ToolIcons.Well, options = new[] { Wired(60f, Price2(Mat.Steel, 10, Mat.Planks, 10)) },
            hint = $"Вышка 6×10 кубов. Штанга уходит вниз сквозь всё, куб в секунду, и ничего не ломает; на каждые {MachineSystem.RodCubes} кубов сама берёт со склада железный слиток. По пути находит подземную воду, нефть и затопленные пещеры. Клик без инструмента — разрез земли: что нашлось и что качать, до 5 кубов в секунду. Выход сбоку (R — зеркально): в трубу или прямо на землю. Нужен ток" });
        mech.items.Insert(mech.items.FindIndex(i => i.kind == Kind.Planter), new Item { name = "Лесник", kind = Kind.Forester, icon = ToolIcons.Forester, options = new[] { Price2(Mat.Wood, 10, Mat.LooseDirt, 40, 1f, Mat.Planks), Price2(Mat.Glass, 40, Mat.LooseDirt, 40, 2f) },
            hint = $"Коробка 4×9 блоков с землёй на дне. Крюк сажает саженец, за {TreeGrowth.Stages * TreeGrowth.StageSeconds / 60f:0.#} мин вырастает дерево, крюк рубит его и носит в буфер под крышей. Саженцы — в нижний вход слева или справа, брёвна и ветки уезжают лентой из верхних выходов. У стеклянного и крюк, и рост дерева вдвое быстрее, а сам он не горит; «Скорость роста» из улучшений умножается на это. Ставьте лесников вплотную: ряд работает как одно здание, саженцы и груз проходят насквозь, хватает одной ленты с каждого края." });

        var power = Cat("Электрика", "Генераторы, провода, потребители");
        power.items.Add(new Item { name = "Турбина", hint = "Колесо с лопастями на оси, крутится от потока воды, лавы или пара. Сама по себе тока не даёт: на её ось нужно поставить динамо. Чем легче материал, тем быстрее она раскручивается и тем больше тока от того же потока. Размер — [ ]", kind = Kind.Turbine, icon = TurbineIcon, options = Array.ConvertAll(WheelSystem.Makes, k => Price(k.mat, 0)) });
        // Out of the menu for now, see Upgrades: those of old worlds still work.
        power.items.Add(new Item { name = "Большая турбина", hidden = true, kind = Kind.BigTurbine, icon = ToolIcons.BigTurbine, options = new[] { Price(Mat.Metal, 0), Price(Mat.Steel, 0) },
            hint = $"Как на электростанции: {WheelSystem.BigRows} ряда лопастей на одном валу, поток отдаёт силу каждому. Крутится от чего угодно — от пара, воды, лавы, — но тяжёлая: слабый поток её не стронет. Зато динамо на её оси даёт в несколько раз больше тока, чем на обычной турбине того же размера. Ставьте там, где потока с избытком. Размер — [ ]" });
        power.items.Add(new Item { name = "Динамо", kind = Kind.Dynamo, icon = ToolIcons.Dynamo, options = new[] { Price2(Mat.Metal, 8, Mat.CopperIngot, 32), Price2(Mat.Steel, 8, Mat.CopperIngot, 32, PowerSystem.SteelGain) },
            hint = "Ставится на ось готовой турбины: пока вы его держите, подходящие оси подсвечены зелёным. Железный ротор крутится в кольце медных катушек и даёт ток: чем быстрее, тем больше. Под нагрузкой колесо замедляется, но не встаёт; когда ток никому не нужен — крутится свободно. Стальной ротор — магнит, даёт в полтора раза больше: выберите сталь и кликните по готовому динамо. Любое динамо даёт 100 В; выше поднимает трансформатор." });
        power.items.Add(new Item { name = "Провод", kind = Kind.Wire, icon = ToolIcons.Wire, options = new[] { Price(Mat.Copper, 1), Price(Mat.Gold, 1), Price(Mat.Aluminium, 1) },
            hint = $"Клик по одному зажиму, клик по другому; от опоры цепочка идёт дальше, у механизма заканчивается, ПКМ — закончить самому. До {PowerSystem.WireReach} кубов, один слиток на {PowerSystem.CubesPerIngot} кубов длины. Висит на заднем плане: ничему не мешает. Чем длиннее провод и сильнее в нём ток, тем больше теряется по дороге; от слишком сильного он плавится и капает: медь от {PowerSystem.Amps(PowerSystem.Metals[0].amps)}, золото от {PowerSystem.Amps(PowerSystem.Metals[1].amps)} (и теряет меньше всех), алюминий от {PowerSystem.Amps(PowerSystem.Metals[2].amps)} (но теряет больше всех). Мощность — это напряжение × ток: при {PowerSystem.LevelText(1)} та же мощность идёт впятеро меньшим током. Клик тем же инструментом по концам готового провода заменит его на другой металл." });
        power.items.Add(new Item { name = "Опора", kind = Kind.Pole, icon = ToolIcons.Pole, options = new[] { Price2(Mat.Wood, 1, Mat.CopperIngot, 1) },
            hint = "2×6 кубов, на заднем плане: можно ставить где угодно, даже позади лент и построек. Держит провода, когда одного не хватает." });
        power.items.Add(new Item { name = "Аккумулятор", kind = Kind.Accumulator, icon = ToolIcons.Accumulator, options = new[] { Price2(Mat.Metal, 6, Mat.CopperIngot, 6), Price2(Mat.Gold, 8, Mat.SteelIngot, 8) },
            hint = $"4×4 куба. Копит ток, который остался от механизмов, и отдаёт, когда генераторов не хватает. Каждый проход через него с потерями: железный с медью возвращает {PowerSystem.CellKeeps(Mat.Metal) * 100f:0} % того, что взял, золотой {PowerSystem.CellKeeps(Mat.Gold) * 100f:0} %. Железный работает при {PowerSystem.LevelText(0)}, как динамо и простые механизмы; золотой — при {PowerSystem.LevelText(1)}, за трансформатором. Запас и мощность — в подсказке материала. Расплавится — заряд пропадёт." });
        power.items.Add(new Item { name = "Ветряк", kind = Kind.WindTurbine, icon = ToolIcons.Wind, options = new[] { Price(Mat.Aluminium, 40) },
            hint = $"Широкое основание 12×4 куба, мачта и три лопасти: ось на высоте {MachineSystem.HubH} кубов, мачта и лопасти на заднем плане. Даёт до {MachineSystem.WindWatts:0} Вт, обычно около 70 %: ветер то сильнее, то слабее. Чем выше стоит и чем просторнее вокруг лопастей, тем лучше: стены и склоны ближе {60} кубов отнимают ветер, под крышей его почти нет. В дождь ветер вдвое сильнее, до {MachineSystem.WindWatts * MachineSystem.WindMost:0} Вт." });
        power.items.Add(new Item { name = "Излучатель", kind = Kind.Emitter, icon = ToolIcons.Emitter, options = new[] { Price2(Mat.Carbide, 16, Mat.CoalLump, 16, 1f, Mat.Sand), Price(Mat.GraphiteRod, 16) },
            hint = $"8×2 куба, R — повернуть. Раскалите его: огнём, расплавом, реактором — и он светит вперёд, по стрелке, не дальше {MachineSystem.ShineReach} кубов. Напротив ставят фотоэлемент, стеклом к нему. Чем горячее, тем больше света: вдвое горячее — в 16 раз. Из песка и угля спекается карбид кремния, он держит до {MaterialDB.CarbideMelts:0} °C: это печь на угле. Графитовый — до 3100 °C, для реактора: горячее он горит, если рядом воздух. Свет по дороге не слабеет, а горячий воздух поднимается: светить лучше вниз или вбок и издалека" });
        power.items.Add(new Item { name = "Фотоэлемент", kind = Kind.Photo, icon = ToolIcons.Photo, options = new[] { Price2(Mat.Copper, 12, Mat.GlassIngot, 8), Price2(Mat.Gold, 12, Mat.GlassIngot, 8) },
            hint = $"8×4 куба, R — повернуть. Делает ток из света раскалённого излучателя: свет должен падать на стекло, стрелки показывают куда. Стеклянные блоки между ними свет пропускают, а горячий воздух — нет. На дровах даёт крохи, на угле — немного, на уране — в десятки раз больше. Сам греется: до {MachineSystem.CellFull:0} °C работает в полную силу, дальше слабеет, от {MachineSystem.CellDead:0} °C тока нет. Тепло отводите с задней, металлической стороны: у угольной печи хватит рёбер из меди или золота, концами хоть в воду, у реактора нужен охладитель. Горячий воздух греет не меньше света: ставьте подальше. Золотой даёт в {1f / MachineSystem.GainOf(Mat.Copper):0.0} раза больше медного. {PowerSystem.LevelText(0)}" });
        power.items.Add(new Item { name = "Рубильник", kind = Kind.Knife, icon = ToolIcons.Knife, options = new[] { Wired(MachineSystem.ArcWatts, Price(Mat.Copper, 16), 2) },
            hint = $"4×8 кубов. Подводит ток сети к обычным кубам: два кабеля, «+» и «−», цепляются к металлу, коксу или графиту не дальше {MachineSystem.CableReach} кубов. Ток идёт по всему, что соприкасается. Где между двумя кусками остаётся не больше {MachineSystem.ArcReach} кубов, загорается дуга до {MachineSystem.ArcT:0} °C и плавит всё, что в ней. Клик по ручке — включить и выключить, слушается и сигнала. Каждая дуга берёт {MachineSystem.ArcWatts:0} Вт при {PowerSystem.LevelText(2)}: без стального трансформатора её не зажечь." });
        power.items.Add(new Item { name = "Электрод", kind = Kind.Electrode, icon = ToolIcons.Electrode, options = new[] { Price2(Mat.CokeRod, 12, Mat.IronIngot, 6), Price2(Mat.GraphiteRod, 12, Mat.IronIngot, 6) },
            hint = $"Стержень 2×12 кубов в стальном держателе. Соедините держатель металлом или кабелем с рубильником: дуга горит от нижнего конца стержня к тому, что подключено ко второму кабелю. Стержень в дуге сгорает и сам берёт новый кусок со складов: кокса хватает на {MachineSystem.RodLasts(Mat.CokeRod):0} с, графита на {MachineSystem.RodLasts(Mat.GraphiteRod):0}. Только под электродом расплав боксита становится алюминием. Можно ставить вплотную, в ряд." });
        power.items.Add(new Item { name = "Выключатель", kind = Kind.Switch, icon = ToolIcons.Switch, options = new[] { Price2(Mat.Metal, 2, Mat.CopperIngot, 4) },
            hint = "4×6 кубов, на заднем плане, как опора, но с двумя зажимами и рычагом между ними: врезается в линию и размыкает её. Клик без инструмента — рычаг и предел: выше этого тока он разомкнёт сам и сбережёт провод. Слушается рычага, датчиков и логики." });
        power.items.Add(new Item { name = "Трансформатор", kind = Kind.Transformer, icon = ToolIcons.Transformer, options = new[] { Price2(Mat.Metal, 8, Mat.CopperIngot, 8), Price2(Mat.Steel, 10, Mat.GoldIngot, 10) },
            hint = $"8×6 кубов, два зажима: короткий — низкое напряжение, длинный — высокое, на ступень выше (R — зеркально). Работает в обе стороны сам: у генератора повышает, у потребителя понижает. {PowerSystem.LevelText(0)} — динамо, буры, насосы; {PowerSystem.LevelText(1)} — дальние линии, обогатитель, золотой аккумулятор; {PowerSystem.LevelText(2)} — дуговая печь и станция при реакторе. Из железа и меди: {PowerSystem.LevelText(0)} ↔ {PowerSystem.LevelText(1)}, до {PowerSystem.Watts(PowerSystem.WattsOf(Mat.Metal))}. Из стали и золота: любая ступень, до {PowerSystem.Watts(PowerSystem.WattsOf(Mat.Steel))}. Высокое напряжение на простом механизме плавит его." });
        var pipes = Cat("Трубы", "Трубы, клапаны, насосы");
        pipes.items.Add(new Item { name = "Труба", kind = Kind.Pipe, icon = ToolIcons.Pipe, options = new[] { Price(Mat.Copper, 1), Price(Mat.Metal, 1) },
            hint = $"ЛКМ ставит точки: прямо, вверх, вниз или под 45°. У входа механизма или у другой трубы достроится сама, иначе ПКМ — построить. Идёт на заднем плане, сквозь стены и породу; у механизмов прилипает к их выходам и входам. Сообщающиеся сосуды: жидкость течёт в любую сторону оттуда, где стоит выше, туда, где ниже, хоть вниз и снова вверх, но сама не поднимается выше уровня в баке. Выше — с насосом. Конец, который смотрит вверх, бьёт фонтаном. Один слиток на {PipeSystem.CubesPerIngot} кубов. Лаву и горячие расплавы не держит: медная плавится от {PipeSystem.Holds(Mat.Copper):0}°C, железная от {PipeSystem.Holds(Mat.Metal):0}°C, вместе с насосами. Клик по трубе без инструмента — напор и что забирать свободному концу" });
        pipes.items.Add(new Item { name = "Насос", kind = Kind.Pump, icon = ToolIcons.Pump, options = new[] { Wired(PipeSystem.PumpWatts, Price2(Mat.Metal, 4, Mat.CopperIngot, 4)) },
            hint = $"2×2 куба, врезается в трубу кликом, R — в какую сторону качать. Поднимает жидкость ещё на {PipeSystem.PumpLift} кубов, несколько насосов складываются. Назад не пускает и без тока: бак наверху не вытечет. Чем больше качает, тем больше берёт тока" });
        pipes.items.Add(new Item { name = "Вентиль", kind = Kind.Tap, icon = ToolIcons.Tap, options = new[] { Price(Mat.Copper, 2) },
            hint = "Врезается в трубу кликом. Закрыт — в этом месте не течёт ни туда, ни обратно. Клик по готовому без инструмента: открыть, закрыть и какие жидкости пропускать. Сигнальный провод открывает и закрывает его сам. Два вентиля с разными фильтрами после развилки разведут воду и нефть по разным трубам" });
        var store = Cat("Склады", "Хранилища и отправка товаров");
        store.items.Add(new Item { name = "Склад", kind = Kind.Storage, icon = ToolIcons.Crate, options = Array.ConvertAll(MachineSystem.StorageMats, m => Price(m, m == Mat.Wood ? 20 : 40)),
            hint = $"6×4 блока, стены — кольцо в один блок. Деревянный вмещает {MachineSystem.CapacityOf(Mat.Wood)} кубов сыпучего и горит, каменный — {MachineSystem.CapacityOf(Mat.Stone)}, не горит и не плавится. Металл вмещает ещё больше: медь — {MachineSystem.CapacityOf(Mat.Copper)}, железо — {MachineSystem.CapacityOf(Mat.Metal)}, сталь — {MachineSystem.CapacityOf(Mat.Steel)}, алюминий — {MachineSystem.CapacityOf(Mat.Aluminium)}. Лучший можно поставить прямо поверх старого: груз и фильтры останутся. Входы слева сверху и справа снизу, выходы слева снизу и справа сверху (R — зеркально). У каждого порта фильтр: сначала отмечено всё. Подведите к выходу ленту, идущую от склада, — и груз поедет сам; без ленты ничего не выходит. Клик без инструмента — настройки. Со складов сами берутся материалы для стройки. Разобрать можно только пустой" });
        store.items.Add(new Item { name = "Пушка доставки", kind = Kind.Launcher, icon = ToolIcons.Launcher, options = new[] { Price(Mat.Wood, 10, 1f, Mat.Planks), Price(Mat.Stone, 20) },
            hint = "Раз в минуту выстреливает груз покупателям на орбиту. За груз приходят монеты. 6×9 блоков, четыре входа внизу. Груз — товары из списка спроса, с ленты или из захвата; пушек можно поставить несколько, но лимит в минуту на каждый товар у них общий: вторая экономит дорогу, а не поднимает продажи. Над стволом до самого неба должно быть свободно, и строить там потом нельзя. Клик без инструмента — груз и лимиты" });
        var heat = Cat("Тепло", "Печи, котлы, литьё");
        heat.items.Add(new Item { name = "Литейная машина", kind = Kind.Caster, icon = ToolIcons.Caster, options = new[] { Price(Mat.Stone, 10, 0.5f), Price(Mat.Metal, 10, 1f), Price(Mat.BrickWall, 20, 1.5f) },
            hint = $"6×2 блока. Расплав по наклонной балке или прямо сверху льётся в чашу слева (R — зеркально), разливается по формам на цепи и остывает; горячие слитки выходят справа. 1 куб расплава → 1 слиток, запас — {MachineSystem.Pack}. Настраивать не нужно: льёт то, что налили; начали лить другое — доделает прежнее и перейдёт на него. Боксит и лава в чаше остаются. Слитки выезжают раскалёнными: деревянный конвейер от них загорится, нужен каменный. Железная льёт вдвое быстрее каменной, кирпичная — втрое. Другой материал можно поставить поверх: содержимое сохранится" });
        heat.items.Add(new Item { name = "Горелка", kind = Kind.Burner, icon = ToolIcons.Burner, options = new[] { Price(Mat.Metal, 4) },
            hint = "4×2 куба. Топливо — по трубе сбоку (R — с другой стороны): мазут, масло, газ, бензин или дизель. Пламя греет первое твёрдое над собой, до 10 кубов вверх, как 60 кубов горящего кускового угля; мазут даёт до 1700 °C, дизель — до 2000. Клик без инструмента — до скольких градусов греть. Под нефтяной колонной сама держит нужное тепло" });
        heat.items.Add(new Item { name = "Массив зеркал", kind = Kind.Mirrors, icon = ToolIcons.Mirrors, options = new[] { Price(Mat.Glass, 30) },
            hint = "24×6 кубов: много маленьких зеркал. Солнце светит строго сверху, над ними не должно быть ничего, кроме стекла. Клик по готовому без инструмента — навести на точку: греется первое, во что упрётся луч (стекло он проходит). Один массив греет до 45 °C, четыре в одну точку — до 120 °C: небольшой котёл под крышей со щелью для пара закипит. Под открытым небом тёплая вода высыхает раньше. В дождь под тучей не работает." });
        heat.items.Add(new Item { name = "Охладитель", kind = Kind.Cooler, icon = ToolIcons.Cooler, options = new[] { Wired(40f, Price2(Mat.Metal, 12, Mat.CopperIngot, 12)), Wired(40f, Price2(Mat.Steel, 12, Mat.CopperIngot, 12, 2f)) },
            hint = "8×4 куба. Забирает тепло с одной длинной стороны и отдаёт на другой: одно остывает, другое греется. R — повернуть. Нужен ток. Чем больше перепад, тем слабее качает: железный — до 400 °C разницы, стальной вдвое сильнее и до 600." });
        heat.items.Add(new Item { name = "Нефтяная колонна", kind = Kind.Column, icon = ToolIcons.Column, options = new[] { Price(Mat.Steel, 40) },
            hint = "8×32 куба. Нефть — по трубе внизу сбоку (R — зеркально). Дно греют снизу: костёр, уголь, лава или горелка, нужно 340–480 °C. Нефть кипит, пары поднимаются, и на каждой высоте оседает своё: из 10 кубов 4 мазута, 3 дизеля, 2 бензина и 1 газа, до 4 кубов в секунду. Каждому выходу — своя труба: если хоть один полон, колонна стоит. Вода из скважины колонне не годится, её сначала отстаивают в баке. Мазут можно пустить на вход ещё раз, дно греть уже до 440–580 °C: выйдет поровну бензина, масла (из выхода дизеля) и нефтяного кокса, он сыплется сбоку внизу на ленту" });
        heat.items.Add(new Item { name = "Лампа", kind = Kind.Lamp, icon = ToolIcons.Lamp, options = new[] { Price(Mat.Wood, 1), Price(Mat.Coal, 1) },
            hint = "2×2 куба, висит на задней стенке: ленты, вода и грузы проходят перед ней. Освещает пещеры и шахты: на бревне — на 15 кубов, на угле — на 22, сквозь породу вдвое ближе. Бревно горит час, уголь — пять, новую порцию лампа сама берёт со складов. Кончились запасы — погаснет и будет ждать топлива, его можно принести и захватом. Немного греет всё вокруг, но не поджигает и воду не кипятит. Лампу на другом топливе можно поставить поверх" });
        // by cubes; how fast each of them runs: MatProps.beltSpeed. What stands in a belt's way comes in the same makes, or it would hold up the fast ones
        var belts = new[] { Price(Mat.Wood, 0, 1f, Mat.Planks), Price(Mat.Stone, 0), Price(Mat.Copper, 0), Price(Mat.Metal, 0), Price(Mat.Steel, 0), Price(Mat.Aluminium, 0) };
        const int LinePiece = 4;      // twice an inclined belt as wide as a splitter: 7 or 8 cubes, two pieces
        Option[] InBelts(int count) => Array.ConvertAll(belts, b => Price(b.mat, count, 1f, b.item));
        var logi = Cat("Логистика", "Конвейеры и подача материалов");
        logi.items.Add(new Item { name = "Конвейер", kind = Kind.Conveyor, line = true, icon = ToolIcons.Conveyor, options = belts, cells = Cells((x, y) => y == 0),
            hint = "Лента в один куб толщиной: везёт сыпучее и тянет жидкости, что лежат на ней. Нажмите ЛКМ там, откуда везти, и ведите курсор: путь найдётся сам — ровно, под 45°, с разворотами, а через чужую ленту ляжет перекрёсток. Ещё клики — точки, через которые пройти. Конец — у входа механизма или по ПКМ, Esc сбрасывает путь. Скорость: дерево 50 %, медь 100, железо 125, сталь 150, алюминий 200; каменная — 25, зато ей не страшен жар" });
        // out of the menu: the way of a belt is found by itself (BeltRoute.cs); scenes of the autotests lay slopes with it
        logi.items.Add(new Item { name = "Наклонный конвейер", hidden = true, kind = Kind.Conveyor, line = true, diagonal = true, icon = ToolIcons.ConveyorDiag, options = belts, cells = Cells((x, y) => x == y || x == y + 1),
            hint = "Лента под 45°: поднимает сыпучее или спускает вниз. Обычная лента на пути расступается, её груз переходит на наклонную. R — подъём/спуск и наклон в другую сторону" });
        // valves: a 4 x 2 body across the middle of the tile (R turns it, the arrow shows the way it lets things through)
        logi.items.Add(new Item { name = "Клапан", kind = Kind.Valve, icon = ToolIcons.Valve, options = ByCubes, cells = Cells((x, y) => y == 1 || y == 2),
            hint = "Тело 4×2 куба: пропускает в одну сторону (по стрелке) всё — жидкости, пар и сыпучее. Что вошло с нужной стороны, сразу оказывается по другую сторону, если там есть место. Сбоку и в обратную сторону — стена. Можно ставить поверх ленты и стен: займёт место старых кубов. R — повернуть. Горячий воздух сквозь него назад не выходит, греется только сам корпус: в стену или крышу печи ставьте клапан из того, что не проводит тепло, — кирпича, сланца, обсидиана" });
        logi.items.Add(new Item { name = "Клапан с фильтром", kind = Kind.Valve, filter = true, icon = ToolIcons.ValveFilter, options = ByCubes, cells = Cells((x, y) => y == 1 || y == 2),
            hint = "Как клапан, но пропускает только выбранные материалы (сыпучие, жидкие, газообразные). Сначала не пропускает ничего: клик по клапану без инструмента — настройки. Ставится прямо в ленту: поперёк — пропускает по ленте только отмеченное; стрелкой вниз — отмеченное проваливается сквозь ленту, остальное едет дальше. R — повернуть" });
        // troughs: a floor for liquids; the wall in front of it (TROUGH_H cubes) is only drawn, it hides what flows inside.
        // Out of the menu while liquids are tried on plain platforms: take out `hidden` to bring them back.
        logi.items.Add(new Item { name = "Жёлоб", hidden = true, kind = Kind.Shape, line = true, trough = true, icon = ToolIcons.Trough, options = ByCubes, cells = Cells((x, y) => y == 0),
            hint = "Дно в один куб и высокие стенки: по нему течёт жидкость, не выплёскиваясь. Наведите курсор — стенка станет прозрачной. Расплав в жёлобе остывает и, если путь длинный, застывает: пробку разбивают «Сбором». Деревянный от горячего металла загорится" });
        logi.items.Add(new Item { name = "Наклонный жёлоб", hidden = true, kind = Kind.Shape, line = true, trough = true, diagonal = true, icon = ToolIcons.TroughDiag, options = ByCubes, cells = Cells((x, y) => x == y || x == y + 1),
            hint = "Жёлоб под 45°: жидкость стекает по нему сама. Зажмите ЛКМ и ведите по диагонали. R — наклон в другую сторону" });
        logi.items.Add(new Item { name = "Разделитель с фильтром", kind = Kind.Splitter, icon = ToolIcons.Splitter, options = InBelts(LinePiece),
            hint = "4×4 куба: одна лента на входе, две на выходе — нижняя (I) на уровне входа, верхняя (II) на 3 куба выше. Сначала делит всё поровну; клик без инструмента — какие материалы в какой выход пускать. Лента на выходе не обязательна: без неё груз сыплется вниз. Если выход забит или упёрся в стену, груз идёт в другой. Можно ставить поверх ленты: заменит её кусок. R — зеркально" });
        logi.items.Add(new Item { name = "Перекрёсток", kind = Kind.Crossing, icon = ToolIcons.Crossing, options = InBelts(LinePiece),
            hint = "4×7 кубов: два потока проходят крест-накрест из угла в угол и не смешиваются, без фильтров. Ставится на пересечение двух наклонных лент или между двумя ровными, одна на 4 куба выше другой; занятые лентой кубы заменит. Можно занять один поток, второй не мешает; без ленты у выхода груз сыплется вниз. R — куда едут потоки: оба вправо, оба влево, оба вверх, оба вниз" });
        logi.items.Add(new Item { name = "Дозатор", kind = Kind.Doser, icon = ToolIcons.Doser, options = new[] { Price(Mat.Copper, 4) },
            hint = "Коробка на ленту, ровную или наклонную: пропускает не больше стольких кубов в секунду, сколько задано, лишнее ждёт перед ней. Сначала это вся скорость ленты; клик без инструмента — другое число, можно дробное: 0.5 — один куб в две секунды. Счёт обновляется каждую секунду, так что неровный поток в среднем выходит верным. Две ленты с дозаторами, сведённые в одну, дают смесь в нужной доле: для стали 4 железа на 1 уголь" });
        int[] tubeMats = { Mat.Copper, Mat.Metal, Mat.Steel, Mat.Aluminium };
        logi.items.Add(new Item { name = "Пневмотруба", kind = Kind.Tube, icon = ToolIcons.Tube, options = Array.ConvertAll(tubeMats, m => Price(m, 1)),
            hint = $"Везёт сыпучее от входа к выходу на заднем плане: за породой, стенами и машинами, вверх, вниз и за угол. ЛКМ — где вход, ещё ЛКМ — повороты, конец — у входа механизма или по ПКМ. Нужен ток, провод цепляется в любом месте трубы: {TubeSystem.ItemWatts:0.##} Вт на каждый груз, пока он едет. Скорость: медь 100 %, железо 150, сталь 200, алюминий 300. Цена: слиток за {TubeSystem.CubesPerIngot} куба и по {TubeSystem.MouthPrice} за вход и выход" });
        logi.items.Add(new Item { name = "Вход пневмотрубы", hidden = true, kind = Kind.TubeIn, icon = ToolIcons.Tube, options = Array.ConvertAll(tubeMats, m => Price(m, TubeSystem.MouthPrice)), hint = "Забирает груз с лент и из машин по обе стороны" });
        logi.items.Add(new Item { name = "Выход пневмотрубы", hidden = true, kind = Kind.TubeOut, icon = ToolIcons.Tube, options = Array.ConvertAll(tubeMats, m => Price(m, TubeSystem.MouthPrice)), hint = "Отдаёт груз лентам и машинам по обе стороны, без них высыпает" });
        var auto = Cat("Автоматика", "Датчики, логика и сигналы: пусть механизмы включаются сами");
        auto.items.Add(new Item { name = "Сигнальный провод", kind = Kind.Signal, icon = ToolIcons.Signal, options = new[] { Price(Mat.Copper, 1) },
            hint = $"Клик по датчику, рычагу или логике, потом по тому, чем управлять: бур, насос, скважина, клапан, заслонка, горелка, лесник, склад, аккумулятор, турбина, лампа. До {SignalSystem.WireReach} кубов, один медный слиток на {SignalSystem.CubesPerIngot} кубов. Что делает сигнал, включает или выключает, — в окне датчика." });
        void Device(DeviceKind k, string name, Option price, string hint) =>
            auto.items.Add(new Item { name = name, kind = Kind.Device, device = k, icon = ToolIcons.Devices[(int)k], options = new[] { price }, hint = $"{SignalSystem.Side}×{SignalSystem.Side} куба, каменный корпус: не горит и не плавится, грузам и воде не мешает. " + hint });
        Device(DeviceKind.Lever, "Рычаг", Price2(Mat.Copper, 2, Mat.Gravel, 2), "Включает и выключает кликом то, к чему ведут провода. Может быть и кнопкой на секунду.");
        Device(DeviceKind.Heat, "Термодатчик", Price2(Mat.Copper, 4, Mat.Gravel, 2), $"Меряет температуру в точке до {SignalSystem.EyeReach} кубов от себя и даёт сигнал выше или ниже порога. Запас не даёт ему щёлкать туда-сюда.");
        Device(DeviceKind.Matter, "Датчик вещества", Price2(Mat.Copper, 4, Mat.Gravel, 2), $"Даёт сигнал, когда в точке до {SignalSystem.EyeReach} кубов от него есть отмеченное: вода, пар, зола, стена.");
        Device(DeviceKind.Gauge, "Датчик механизма", Price2(Mat.Copper, 4, Mat.Gravel, 2), "Смотрит, насколько полон склад или бак, сколько заряда в аккумуляторе, как крутится турбина, стоит ли бур.");
        Device(DeviceKind.Not, "Инвертор", Price2(Mat.Copper, 2, Mat.Gravel, 2), "Переворачивает сигнал: есть на входе — нет на выходе, и наоборот.");
        Device(DeviceKind.Siren, "Тревога", Price2(Mat.Copper, 4, Mat.Gravel, 2), "Пока есть сигнал, пишет ваш текст в журнал справа внизу, с звуком или без.");
        Device(DeviceKind.Logic, "Логика", Price2(Mat.Gold, 2, Mat.CopperIngot, 2), "И, ИЛИ, нечётное число: сводит несколько сигналов в один. С одним входом просто передаёт его дальше.");
        Device(DeviceKind.Compare, "Компаратор", Price2(Mat.Gold, 2, Mat.CopperIngot, 2), "Сравнивает два числа с датчиков или число с порогом: больше, меньше, равно.");
        Device(DeviceKind.Math, "Вычислитель", Price2(Mat.Gold, 2, Mat.CopperIngot, 2), "Складывает, вычитает, умножает и делит числа с датчиков, берёт меньшее или большее.");
        Device(DeviceKind.Memory, "Память", Price2(Mat.Gold, 2, Mat.CopperIngot, 2), "Сигнал на вход A включает её, на вход B выключает: начать на одном пороге и закончить на другом.");
        Device(DeviceKind.Timer, "Таймер", Price2(Mat.Gold, 2, Mat.CopperIngot, 2), "Задерживает сигнал, держит его после конца или мигает: столько-то секунд да, столько-то нет.");
        Cat("Чертежи", "Свои постройки: сохранить и поставить целиком");
        return list;
    }

    static bool[] Cells(Func<int, int, bool> f)
    {
        var cells = new bool[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++) cells[y * N + x] = f(x, y);
        return cells;
    }

    /// Cells an item fills at a rotation. Conveyors do not turn: R flips the belt direction, and for the
    /// inclined belt also mirrors the slope (0 up to the right, 1 down to the left, 2 up to the left, 3 down to the right).
    public static bool[] CellsFor(Item it, int rot)
    {
        if (it.kind == Kind.Conveyor)
        {
            return !it.diagonal || (rot & 3) < 2 ? it.cells : Mirror(it.cells);
        }
        if (it.line) return it.diagonal && (rot & 1) == 1 ? Mirror(it.cells) : it.cells;   // a trough stays upright
        return Rotate(it.cells, rot);
    }

    static bool[] Mirror(bool[] cells)
    {
        var m = new bool[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++) m[y * N + x] = cells[y * N + (N - 1 - x)];
        return m;
    }

    /// Belt runs to the left (else to the right).
    public static bool ConveyorLeft(Item it, int rot) => it.diagonal ? ((rot & 3) == 1 || (rot & 3) == 2) : (rot & 1) == 1;

    public static int HousingFlags(Vector2Int origin) =>
        FlagBuilt | FlagHousing | (((origin.x & 3) | ((origin.y & 3) << 2)) << 16);

    /// What one of `cubes` cubes of a body has cost, in cubes of its material `o.mat`: so much of it comes back as melt or as
    /// heat (FluidSim.BuildShape). A piece of metal is a cube of it; a log or a stack of planks has its own heat.
    public static float PaidPerCube(MatProps[] t, Option o, int cubes) => o.count * Worth(t, o.mat, o.item) / cubes;
    public static float WallPaid(MatProps[] t, int mat, int item) => Worth(t, mat, item) / CubesPerItem;
    static float Worth(MatProps[] t, int mat, int item) => MaterialDB.Burns(t[mat]) && item != 0 ? t[item].burnHeat / t[mat].burnHeat : 1f;

    public const int FlagBuilt = 1, FlagConveyor = 2, FlagLeft = 4, FlagValve = 8, FlagFilter = 128, FlagTrough = 1 << 24, FlagSlope = 1 << 25, FlagUnder = 1 << 26, FlagRiseLeft = 1 << 27, FlagHousing = 1 << 29;   // CellFlags, see SimCommon.hlsl

    /// What sets the cubes of a line apart from plain walls (0 for a beam: it is told by FlagSlope).
    public static int LineFlag(Item it) => it.kind == Kind.Conveyor ? FlagConveyor : it.trough ? FlagTrough : 0;

    static void Shape(Category c, string name, string hint, Func<int, int, bool> f)
    {
        var cells = Cells(f);
        c.items.Add(new Item { name = name, hint = hint, kind = Kind.Shape, cells = cells, icon = ShapeIcon(cells), options = ForWalls });
    }

    /// Clockwise quarter turns: a plate along the bottom edge goes to the left edge, then to the top...
    public static bool[] Rotate(bool[] cells, int turns)
    {
        var a = cells;
        for (int t = 0; t < (turns & 3); t++)
        {
            var b = new bool[N * N];
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++) b[(N - 1 - x) * N + y] = a[y * N + x];
            a = b;
        }
        return a;
    }

    public static ulong Mask(bool[] cells)
    {
        ulong m = 0;
        for (int i = 0; i < cells.Length; i++) if (cells[i]) m |= 1ul << i;
        return m;
    }

    // ------------------------------------------------------------ procedural icons
    const int IconSize = 64;
    static readonly Color IconBg = new Color(0, 0, 0, 0), IconFill = new Color(0.50f, 0.59f, 0.71f), IconGrid = new Color(1, 1, 1, 0.12f);

    static Texture2D NewIcon()
    {
        var t = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        var px = new Color[IconSize * IconSize];
        for (int i = 0; i < px.Length; i++) px[i] = IconBg;
        t.SetPixels(px);
        return t;
    }

    public static Texture2D ShapeIcon(bool[] cells)
    {
        var t = NewIcon();
        int cs = IconSize / N;
        for (int py = 0; py < IconSize; py++)
        for (int px = 0; px < IconSize; px++)
        {
            int x = px / cs, y = py / cs;
            bool Filled(int u,int v) => u>=0 && v>=0 && u<N && v<N && cells[v*N+u];
            int a = px%cs, b = py%cs;
            if (Filled(x,y))
            {
                int lit = Mathf.Min(Filled(x-1,y) ? cs : a, Filled(x,y+1) ? cs : cs-b-1);
                int dark = Mathf.Min(Filled(x+1,y) ? cs : cs-a-1, Filled(x,y-1) ? cs : b);
                Color c = Mathf.Min(lit,dark)<2 ? new Color(0.10f,0.14f,0.20f) :
                    lit<5 ? Color.Lerp(IconFill,Color.white,0.45f) :
                    dark<5 ? Gfx.Shade(IconFill,0.62f) : IconFill;
                t.SetPixel(px,py,c);
            }
            else if (a==0 || b==0 || px==IconSize-1 || py==IconSize-1) t.SetPixel(px,py,IconGrid);
        }
        t.Apply();
        return t;
    }

    static Texture2D turbineIcon;
    public static Texture2D TurbineIcon => turbineIcon ??= MakeTurbineIcon();

    static Texture2D MakeTurbineIcon()
    {
        var t = NewIcon();
        var c = new Vector2(IconSize * 0.5f, IconSize * 0.5f);
        for (int py = 0; py < IconSize; py++)
        for (int px = 0; px < IconSize; px++)
        {
            var d = new Vector2(px + 0.5f, py + 0.5f) - c;
            float r = d.magnitude, a = Mathf.Atan2(d.y, d.x);
            float blade = Mathf.Abs(Mathf.Repeat(a + 0.3f, Mathf.PI / 3f) - Mathf.PI / 6f) * r;   // distance to the nearest of 6 spokes
            if (r<4) t.SetPixel(px,py,new Color(0.95f,0.54f,0.19f));
            else if (r<9) t.SetPixel(px,py,r<7 ? IconFill : new Color(0.12f,0.17f,0.23f));
            else if (r<30 && blade < (r>20 ? 4.5f : 2.6f))
                t.SetPixel(px,py,blade<1.4f ? new Color(0.78f,0.84f,0.89f) : IconFill);
            else if (Mathf.Abs(r-27)<1.4f) t.SetPixel(px,py,Gfx.Shade(IconFill,0.6f));
        }
        t.Apply();
        return t;
    }
}
