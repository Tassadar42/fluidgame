using System;
using System.Collections.Generic;
using UnityEngine;

/// What the build menu offers: categories (bottom bar) and their items. Things are placed cube by cube. Shapes are
/// masks on a square of N x N cubes, belts, troughs and beams are lines of any length (Run, BuildLine.cs); rotations are not separate items (R turns any of them by 90 degrees).
public static class BuildCatalog
{
    /// Side of a building block in cubes (4 x 4 = 16 cubes = 8 x 8 world units): shapes, walls of machines, the step
    /// of a dragged wall. Masks support up to 8.
    public const int N = 4;

    public enum Kind { Shape, Turbine, Conveyor, Drill, Valve, Storage, Sawmill, Launcher, Caster, Nursery, Planter, Splitter, Crossing, Lamp, Doser, Dynamo, Accumulator, Pole, Wire, Well, Pipe, Pump, Column, Burner }

    /// One material a building can be made of, its price in loose materials and what it does to the building.
    public class Option
    {
        public int mat;               // the body's material
        public int item;              // what is paid
        public int count;             // how much (0: by cubes, see CubePrice)
        public int also, alsoCount;   // a second thing it takes (0: nothing)
        public float watts;           // current it takes while it works (0: works by itself)
        public float boost = 1f;      // over 1: works without current too, with it so many times faster
        public int grade;             // drill: the hardest rock it takes (MaterialDB.Grade)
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
    public static readonly int[] Materials = { Mat.Wood, Mat.Stone, Mat.Basalt, Mat.Metal, Mat.Copper, Mat.Tin, Mat.Bronze };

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

    static Option Wired(float watts, Option o) { o.watts = watts; return o; }

    /// Drills and sawmills: a wheel that turns well (100 W) feeds a dozen of them.
    public const float SmallWatts = 8f, DrillBoost = 3f, SawBoost = 2f;
    static Option Boosted(float boost, Option o) { o.watts = SmallWatts; o.boost = boost; return o; }
    static Option DrillOf(int mat, float speed) { var o = Boosted(DrillBoost, Price(mat, 20, speed)); o.grade = 1; return o; }

    static Option[] byCubes;
    static Option[] ByCubes => byCubes ??= Array.ConvertAll(Materials, m => Price(m, 0));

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
        Shape(plat, "Скос", "Квадрат, разрезанный по диагонали", (x, y) => x + y <= N - 1);
        Shape(plat, "Срезанный угол", "Блок со скошенным углом", (x, y) => x + y <= N);
        Shape(plat, "Клин", "Малый скос в углу", (x, y) => x + y <= N / 2 - 1);
        Shape(plat, "Наклонная балка", "Гладкая балка под 45° любой длины, не протекает. R — наклон в другую сторону", (x, y) => x == y || x == y + 1);
        plat.items[plat.items.Count - 1].line = plat.items[plat.items.Count - 1].diagonal = true;

        var mech = Cat("Механизмы", "Движущиеся части");
        mech.items.Add(new Item { name = "Турбина", hint = "Колесо с лопастями на оси, крутится от потока. Размер — [ ]", kind = Kind.Turbine, icon = TurbineIcon, options = ByCubes });
        mech.items.Add(new Item { name = "Бур", kind = Kind.Drill, icon = ToolIcons.Drill, options = new[] { Price(Mat.Wood, 20, 0.25f), DrillOf(Mat.Copper, 0.5f), DrillOf(Mat.Bronze, 0.6f), DrillOf(Mat.Metal, 0.75f), DrillOf(Mat.Steel, 1.125f) },
            hint = "Вышка 6×10 кубов: голова бурит столбец между опорами блоками 4×4, поднимает породу и ссыпает в чашу наверху. Из чаши берут захватом (G), а ленты у выходов слева и справа увозят сами; без ленты выход закрыт. Чаша полна — бур ждёт. Чем глубже, тем дольше рейсы. Деревянный медленный и не берёт железную руду. Медный и лучше берут всё, а от тока работают втрое быстрее. Другой материал можно поставить поверх. Клик без инструмента — остановить или запустить" });
        mech.items.Add(new Item { name = "Лесопилка", kind = Kind.Sawmill, icon = ToolIcons.Sawmill, options = new[] { Price(Mat.Wood, 5, 0.5f), Boosted(SawBoost, Price(Mat.Copper, 5, 0.75f)) },
            hint = $"4×1 блок: низкий конвейер, который по пути пилит брёвна на доски, 1 бревно → 2 доски. Вход слева, выход справа (R — зеркально). У входа копится запас до {MachineSystem.Pack} брёвен, дальше они едут через три пилы, доски складываются у выхода и уходят на ленту. Брёвна можно положить и захватом. Медная от тока пилит вдвое быстрее. Другой материал можно поставить поверх: содержимое сохранится. При разборе всё содержимое высыпается" });
        mech.items.Add(new Item { name = "Питомник", kind = Kind.Nursery, icon = ToolIcons.Nursery, options = new[] { Price(Mat.Wood, 5, 0.5f), Price(Mat.Stone, 5, 0.75f) },
            hint = $"4×2 блока: {Recipes.Nursery[0].inCount[0]} «Веток и листвы» → 1 саженец. Вход слева, выход справа (R — зеркально): лента с ветками — во вход, саженцы уходят на ленту у выхода. Ветки можно положить и захватом. Саженцы нужны леснику" });
        mech.items.Add(new Item { name = "Лесник", kind = Kind.Planter, icon = ToolIcons.Planter, options = new[] { Price(Mat.Wood, 10), Price(Mat.Metal, 10, 1.5f) },
            hint = $"5×9 кубов. Ставится высоко над землёй: до неё нужно от {TreeGrowth.Height} кубов и свободный проход. Лебёдка сажает саженец, ждёт {TreeGrowth.Stages * TreeGrowth.StageSeconds / 60f:0.#} мин, пока дерево вырастет, рубит его и поднимает в чашу наверху. Из чаши берут захватом, а лента у выхода увозит сама; без ленты выход закрыт. Саженцы — с ленты на вход внизу или захватом. R — вход и выход меняются сторонами" });

        mech.items.Add(new Item { name = "Скважина", kind = Kind.Well, icon = ToolIcons.Well, options = new[] { Wired(60f, Price2(Mat.Steel, 10, Mat.Planks, 10)) },
            hint = $"Вышка 6×10 кубов. Штанга уходит вниз сквозь всё, куб в секунду, и ничего не ломает; на каждые {MachineSystem.RodCubes} кубов сама берёт со склада железный слиток. По пути находит родники, нефть и затопленные пещеры. Клик без инструмента — разрез земли: что нашлось и что качать, до 5 кубов в секунду. Выход сбоку (R — зеркально): в трубу или прямо на землю. Нужен ток" });

        var power = Cat("Электрика", "Генераторы, провода, потребители");
        power.items.Add(new Item { name = "Динамо", kind = Kind.Dynamo, icon = ToolIcons.Dynamo, options = new[] { Price2(Mat.Metal, 8, Mat.CopperIngot, 8), Price2(Mat.Steel, 8, Mat.CopperIngot, 8, PowerSystem.SteelGain) },
            hint = "Ставится на ось готовой турбины. Железный ротор крутится в кольце медных катушек и даёт ток: чем быстрее, тем больше. Под нагрузкой колесо замедляется, но не встаёт; когда ток никому не нужен — крутится свободно. Стальной ротор — магнит, даёт в полтора раза больше: выберите сталь и кликните по готовому динамо." });
        power.items.Add(new Item { name = "Провод", kind = Kind.Wire, icon = ToolIcons.Wire, options = new[] { Price(Mat.Copper, 1) },
            hint = $"Клик по одному зажиму, клик по другому. До {PowerSystem.WireReach} кубов, один медный слиток на {PowerSystem.CubesPerIngot} кубов длины. Висит на заднем плане: ничему не мешает, ничто его не рвёт." });
        power.items.Add(new Item { name = "Опора", kind = Kind.Pole, icon = ToolIcons.Pole, options = new[] { Price2(Mat.Wood, 1, Mat.CopperIngot, 1) },
            hint = "2×6 кубов, на заднем плане: можно ставить где угодно, даже позади лент и построек. Держит провода, когда одного не хватает." });
        power.items.Add(new Item { name = "Аккумулятор", kind = Kind.Accumulator, icon = ToolIcons.Accumulator, options = new[] { Price2(Mat.Metal, 6, Mat.CopperIngot, 6) },
            hint = $"4×4 куба. Копит лишний ток, до {PowerSystem.CellRoom / 1000f:0} кДж, и отдаёт, когда его не хватает. Расплавится — заряд пропадёт." });
        var pipes = Cat("Трубы", "Трубы, клапаны, насосы");
        pipes.items.Add(new Item { name = "Труба", kind = Kind.Pipe, icon = ToolIcons.Pipe, options = new[] { Price(Mat.Copper, 1), Price(Mat.Metal, 1) },
            hint = $"Зажмите ЛКМ и ведите туда, куда должна течь жидкость: прямо, вверх, вниз или под 45°. Идёт на заднем плане, сквозь стены и породу. Свободное начало забирает жидкость вокруг, конец выливает; у механизмов прилипает к их выходам и входам. Течёт сама, если конец ниже начала, вверх — с насосом. Концы соединяются, ответвление делит поток поровну. Один слиток на {PipeSystem.CubesPerIngot} кубов. Расплавы не берёт. Клик по началу без инструмента — что забирать" });
        pipes.items.Add(new Item { name = "Насос", kind = Kind.Pump, icon = ToolIcons.Pump, options = new[] { Wired(PipeSystem.PumpWatts, Price2(Mat.Metal, 4, Mat.CopperIngot, 4)) },
            hint = $"2×2 куба, врезается в трубу кликом. Поднимает жидкость ещё на {PipeSystem.PumpLift} кубов, несколько насосов складываются. Нужен ток" });
        var store = Cat("Склады", "Хранилища и отправка товаров");
        store.items.Add(new Item { name = "Склад", kind = Kind.Storage, icon = ToolIcons.Crate, options = new[] { Price(Mat.Wood, 20), Price(Mat.Stone, 40) },
            hint = $"6×4 блока, стены — кольцо в один блок. Деревянный вмещает {MachineSystem.CapacityOf(Mat.Wood)} кубов сыпучего и горит, каменный — {MachineSystem.CapacityOf(Mat.Stone)}, не горит и не плавится. Каменный можно поставить прямо поверх деревянного: груз и фильтры останутся. Входы слева сверху и справа снизу, выходы слева снизу и справа сверху (R — зеркально). У каждого порта фильтр: сначала отмечено всё. Подведите к выходу ленту, идущую от склада, — и груз поедет сам; без ленты ничего не выходит. Клик без инструмента — настройки. Со складов сами берутся материалы для стройки. Разобрать можно только пустой" });
        store.items.Add(new Item { name = "Пушка доставки", kind = Kind.Launcher, icon = ToolIcons.Launcher, options = new[] { Price(Mat.Wood, 10, 1f, Mat.Planks), Price(Mat.Stone, 20) },
            hint = "Раз в минуту выстреливает груз покупателям на орбиту. За груз приходят монеты. 6×9 блоков, четыре входа внизу. Груз — товары из списка спроса, с ленты или из захвата; пушек можно поставить несколько, но лимит в минуту на каждый товар у них общий: вторая экономит дорогу, а не поднимает продажи. Над стволом до самого неба должно быть свободно, и строить там потом нельзя. Клик без инструмента — груз и лимиты" });
        var heat = Cat("Тепло", "Печи, котлы, литьё");
        heat.items.Add(new Item { name = "Литейная машина", kind = Kind.Caster, icon = ToolIcons.Caster, options = new[] { Price(Mat.Stone, 10, 0.5f), Price(Mat.Metal, 10, 1f) },
            hint = $"6×2 блока. Расплав по наклонной балке или прямо сверху льётся в чашу слева (R — зеркально), разливается по формам на цепи и остывает; горячие слитки выходят справа. 1 куб расплава → 1 слиток, запас — {MachineSystem.Pack}. Что отливать, выбирается кликом без инструмента, другие жидкости в чаше остаются. Слитки выезжают раскалёнными: деревянный конвейер от них загорится, нужен каменный" });
        heat.items.Add(new Item { name = "Горелка", kind = Kind.Burner, icon = ToolIcons.Burner, options = new[] { Price(Mat.Metal, 4) },
            hint = "4×2 куба. Топливо — по трубе сбоку (R — с другой стороны): мазут, газ, бензин или дизель. Пламя греет первое твёрдое над собой, до 10 кубов вверх, как 24 куба горящего угля; мазут даёт до 1700 °C, дизель — до 2000. Клик без инструмента — до скольких градусов греть. Под нефтяной колонной сама держит нужное тепло" });
        heat.items.Add(new Item { name = "Нефтяная колонна", kind = Kind.Column, icon = ToolIcons.Column, options = new[] { Price(Mat.Steel, 40) },
            hint = "8×32 куба. Нефть — по трубе внизу сбоку (R — зеркально). Дно греют снизу: костёр, уголь, лава или горелка, нужно 340–480 °C. Нефть кипит, пары поднимаются, и на каждой высоте оседает своё: из 10 кубов 4 мазута, 3 дизеля, 2 бензина и 1 газа, до 4 кубов в секунду. Каждому выходу — своя труба: если хоть один полон, колонна стоит. Вода из скважины колонне не годится, её сначала отстаивают в баке" });
        heat.items.Add(new Item { name = "Лампа", kind = Kind.Lamp, icon = ToolIcons.Lamp, options = new[] { Price(Mat.Wood, 1), Price(Mat.Coal, 1) },
            hint = "2×2 куба, висит на задней стенке: ленты, вода и грузы проходят перед ней. Освещает пещеры и шахты: на бревне — на 15 кубов, на угле — на 22, сквозь породу вдвое ближе. Бревно горит час, уголь — пять, новую порцию лампа сама берёт со складов. Кончились запасы — погаснет и будет ждать топлива, его можно принести и захватом. Немного греет всё вокруг, но не поджигает и воду не кипятит. Лампу на другом топливе можно поставить поверх" });
        var belts = new[] { Price(Mat.Wood, 0, 1f, Mat.Planks), Price(Mat.Stone, 0) };   // by cubes; faster belts come later: a new line with a material of higher beltSpeed
        var logi = Cat("Логистика", "Конвейеры и подача материалов");
        logi.items.Add(new Item { name = "Конвейер", kind = Kind.Conveyor, line = true, icon = ToolIcons.Conveyor, options = belts, cells = Cells((x, y) => y == 0),
            hint = "Лента в один куб толщиной: везёт сыпучее и тянет жидкости, что лежат на ней. Зажмите ЛКМ и ведите: лента ляжет ровно и повезёт туда, куда ведёте. Наклонные ленты пересекает сама: в месте встречи груз переходит на наклонную. R — направление" });
        logi.items.Add(new Item { name = "Наклонный конвейер", kind = Kind.Conveyor, line = true, diagonal = true, icon = ToolIcons.ConveyorDiag, options = belts, cells = Cells((x, y) => x == y || x == y + 1),
            hint = "Лента под 45°: поднимает сыпучее или спускает вниз. Зажмите ЛКМ и ведите примерно по диагонали: лента ляжет точно под 45°. Обычная лента на пути расступается, её груз переходит на наклонную. R — подъём/спуск и наклон в другую сторону" });
        // valves: a 4 x 2 body across the middle of the tile (R turns it, the arrow shows the way it lets things through)
        logi.items.Add(new Item { name = "Клапан", kind = Kind.Valve, icon = ToolIcons.Valve, options = ByCubes, cells = Cells((x, y) => y == 1 || y == 2),
            hint = "Тело 4×2 куба: пропускает в одну сторону (по стрелке) всё — жидкости, пар и сыпучее. Что вошло с нужной стороны, сразу оказывается по другую сторону, если там есть место. Сбоку и в обратную сторону — стена. Можно ставить поверх ленты и стен: займёт место старых кубов. R — повернуть" });
        logi.items.Add(new Item { name = "Клапан с фильтром", kind = Kind.Valve, filter = true, icon = ToolIcons.ValveFilter, options = ByCubes, cells = Cells((x, y) => y == 1 || y == 2),
            hint = "Как клапан, но пропускает только выбранные материалы (сыпучие, жидкие, газообразные). Сначала не пропускает ничего: клик по клапану без инструмента — настройки. Ставится прямо в ленту: поперёк — пропускает по ленте только отмеченное; стрелкой вниз — отмеченное проваливается сквозь ленту, остальное едет дальше. R — повернуть" });
        // troughs: a floor for liquids; the wall in front of it (TROUGH_H cubes) is only drawn, it hides what flows inside.
        // Out of the menu while liquids are tried on plain platforms: take out `hidden` to bring them back.
        logi.items.Add(new Item { name = "Жёлоб", hidden = true, kind = Kind.Shape, line = true, trough = true, icon = ToolIcons.Trough, options = ByCubes, cells = Cells((x, y) => y == 0),
            hint = "Дно в один куб и высокие стенки: по нему течёт жидкость, не выплёскиваясь. Наведите курсор — стенка станет прозрачной. Расплав в жёлобе остывает и, если путь длинный, застывает: пробку разбивают «Сбором». Деревянный от горячего металла загорится" });
        logi.items.Add(new Item { name = "Наклонный жёлоб", hidden = true, kind = Kind.Shape, line = true, trough = true, diagonal = true, icon = ToolIcons.TroughDiag, options = ByCubes, cells = Cells((x, y) => x == y || x == y + 1),
            hint = "Жёлоб под 45°: жидкость стекает по нему сама. Зажмите ЛКМ и ведите по диагонали. R — наклон в другую сторону" });
        logi.items.Add(new Item { name = "Разделитель с фильтром", kind = Kind.Splitter, icon = ToolIcons.Splitter, options = new[] { Price(Mat.Wood, 3), Price(Mat.Stone, 3) },
            hint = "4×4 куба: одна лента на входе, две на выходе — нижняя (I) на уровне входа, верхняя (II) на 3 куба выше. Сначала делит всё поровну; клик без инструмента — какие материалы в какой выход пускать. Лента на выходе не обязательна: без неё груз сыплется вниз. Если выход забит или упёрся в стену, груз идёт в другой. Можно ставить поверх ленты: заменит её кусок. R — зеркально" });
        logi.items.Add(new Item { name = "Перекрёсток", kind = Kind.Crossing, icon = ToolIcons.Crossing, options = new[] { Price(Mat.Wood, 3), Price(Mat.Stone, 3) },
            hint = "4×7 кубов: два потока проходят крест-накрест из угла в угол и не смешиваются, без фильтров. Ставится на пересечение двух наклонных лент или между двумя ровными, одна на 4 куба выше другой; занятые лентой кубы заменит. Можно занять один поток, второй не мешает; без ленты у выхода груз сыплется вниз. R — куда едут потоки: оба вправо, оба влево, оба вверх, оба вниз" });
        logi.items.Add(new Item { name = "Дозатор", kind = Kind.Doser, icon = ToolIcons.Doser, options = new[] { Price(Mat.Wood, 6), Price(Mat.Stone, 6) },
            hint = "10×6 кубов: смешивает сыпучее в точной пропорции. Четыре ячейки, каждой — свой материал: например, три медной руды и одна оловянной. Пока не полны все, ничего не выходит; полны — партия уезжает по ленте. Три входа, выход справа снизу. Клик без инструмента — задать ячейки. Каждую ленту держите из одного материала: лишнее на смешанной ленте встанет перед входом" });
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

    public const int FlagBuilt = 1, FlagConveyor = 2, FlagLeft = 4, FlagValve = 8, FlagFilter = 128, FlagTrough = 1 << 24, FlagSlope = 1 << 25, FlagUnder = 1 << 26, FlagRiseLeft = 1 << 27, FlagHousing = 1 << 29;   // CellFlags, see SimCommon.hlsl

    /// What sets the cubes of a line apart from plain walls (0 for a beam: it is told by FlagSlope).
    public static int LineFlag(Item it) => it.kind == Kind.Conveyor ? FlagConveyor : it.trough ? FlagTrough : 0;

    static void Shape(Category c, string name, string hint, Func<int, int, bool> f)
    {
        var cells = Cells(f);
        c.items.Add(new Item { name = name, hint = hint, kind = Kind.Shape, cells = cells, icon = ShapeIcon(cells), options = ByCubes });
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
