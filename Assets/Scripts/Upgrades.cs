using System;
using System.Collections.Generic;
using UnityEngine;

/// One node of the upgrade web.
public class Upgrade
{
    public string id, name, text;
    public Vector2 at;                       // place in the web, in steps between nodes (x right, y down)
    public Upgrade parent;
    public int needs = 1;                    // level of the parent that opens it
    public int max = 1;
    public int cost;                         // of the first level; every further one costs twice as much
    public int[] costs;                      // or: the price of every level
    public Func<int, string> effect;         // what a level gives, for the popup
    public Texture2D icon;
    public int level;

    public bool Unlocked => parent == null || parent.level >= needs;
    public bool Maxed => level >= max;
    public int Price => PriceOf(level);
    int PriceOf(int l) => costs != null ? costs[Mathf.Min(l, costs.Length - 1)] : cost << l;

    /// Coins still to be paid until this node can be bought and is.
    public int PathCost
    {
        get
        {
            int sum = Maxed ? 0 : Price;
            var n = this;
            for (; n.parent != null; n = n.parent)
                for (int l = n.parent.level; l < n.needs; l++) sum += n.parent.PriceOf(l);
            return sum;
        }
    }
}

/// What the player has bought and what it gives. The web grows from the planter in the middle: trees upwards, tools
/// to the left, buildings to the right: drill and pipes, materials, current. The first nodes to both sides are open from the start (needs = 0). A new upgrade is a new Add line; what it does is asked for with Level or Owned where it matters.
public partial class Upgrades
{
    public readonly List<Upgrade> List = new List<Upgrade>();
    readonly Dictionary<string, Upgrade> byId = new Dictionary<string, Upgrade>();
    readonly Market market;
    public Action<Upgrade> Bought = _ => { };

    public const int HandStart = 10, HandStep = 5, PrintsStart = 5, LiftStep = 20;
    public const float BoreStep = 0.5f, FlowStep = 0.25f, DrillStep = 0.2f, RoomStep = 0.5f, CoilStep = 0.1f, FuelStep = 0.5f;

    /// Those of the world that is being played, for the systems whose figures they change.
    public static Upgrades Now { get; private set; }

    public Upgrades(Market market)
    {
        this.market = market;
        Now = this;
        var planter = Add("planter", "Лесник", null, 0, 0f, 0f, 15, 1, ToolIcons.Forester, "Сам сажает деревья, рубит их и отдаёт брёвна на ленту. Раздел «Механизмы».");
        Add("growth", "Скорость роста", planter, 1, 0f, -1f, 0, GrowthCosts.Length, ToolIcons.Item(Mat.Sapling),
            "Деревья лесника вырастают быстрее.", l => $"×{1f + GrowthStep * l:0.#}").costs = GrowthCosts;

        var mine = Add("mine", "Радиус сбора", planter, 0, -1f, 0f, 10, MineShape.Levels, ToolIcons.Pickaxe,
            "Один удар «Сбора» (Q) бьёт по большему пятну вокруг курсора.", l => $"{MineShape.Cells(l).Length} клеток");
        var grab = Add("grab", "Захват", mine, 1, -2f, -0.8f, 0, GrabCosts.Length, ToolIcons.Hook,
            "Крюк (G) уносит больше кубов за раз.", l => $"{HandStart + HandStep * l} кубов");
        grab.costs = GrabCosts;
        var liquids = Add("liquids", "Захват жидкостей", grab, 2, -3f, -0.8f, 50, 1, ToolIcons.Bucket,
            "Крюк (G) берёт и жидкости: воду, нефть, топливо. Объём тот же, что у сыпучего. Горячее 100°C — только с «Захватом горячего».");
        Add("hot", "Захват горячего", liquids, 1, -4f, -0.8f, 100, 1, ToolIcons.HotBucket,
            "Крюк (G) держит и то, что горячее 100°C: лаву, расплавы металлов, стекло, кипящую нефть.");
        var heat = Add("heat", "Нагрев", grab, 1, -3f, -1.6f, 0, HeatCaps.Length - 1, ToolIcons.Torch,
            "Факел (E) греет пятно под курсором и поджигает то, что загорается не выше его температуры.",
            l => l == 0 ? "нет инструмента" : $"{HeatWhat[l]}, до {HeatCaps[l]:0}°C");
        heat.costs = new[] { 20, 50, 800 };
        Add("repair", "Ремонт", heat, 1, -4f, -1.6f, 50, 1, ToolIcons.Hammer,
            "Инструмент (B): показывает погоревшие и подтаявшие механизмы и сколько материала нужно каждому, чинит их со складов.");
        Add("radar", "Георадар", heat, 1, -3f, -2.4f, 0, RadarCosts.Length, ToolIcons.Radar,
            "Инструмент (N): выберите, что искать, и кликните — стрелки покажут, в какой стороне ближайшая залежь и ближайшая богатая жила. Каждый уровень учит искать ещё что-то одно.",
            l => l == 0 ? "нет инструмента" : $"{(l == 1 ? "" : "+ ")}{PlayerTools.Ores[l - 1].name.ToLowerInvariant()}, перезарядка {PlayerTools.RadarRest(l):0} с").costs = RadarCosts;
        Add("prints", "Чертежи", mine, 1, -2f, 0.8f, 20, 5, ToolIcons.Blueprint,
            "Копируйте свои постройки вместе с настройками: Ctrl+C, рамка, клик. И сохраняйте их как чертежи: раздел «Чертежи» внизу.", l => l == 0 ? "нельзя сохранять" : $"до {Prints(l)} чертежей");

        var drill = Add("drill", "Бур", planter, 0, 1f, -0.6f, 100, 1, ToolIcons.Drill, "Сам бурит шахту под собой и поднимает породу. Раздел «Механизмы».");
        Add("caster", "Литейная машина", drill, 1, 2f, -1.4f, 100, 1, ToolIcons.Caster, "Разливает расплав в слитки. Раздел «Тепло».");
        Add("crusher", "Дробилка", byId["caster"], 1, 2f, -2.2f, 400, 1, ToolIcons.Crusher, "Размалывает щебень в песок, сланец — в спрессованную глину, а слитки — обратно в руду. Раздел «Механизмы».");
        Add("enricher", "Обогатитель", byId["crusher"], 1, 3f, -2.2f, 5000, 1, ToolIcons.Enricher, "Делает из урановой руды топливо для реактора. Нужен сильный ток, 500 В: без трансформатора не заработает. Раздел «Механизмы».");
        Add("fuelLife", "Долгое топливо", byId["enricher"], 1, 4f, -2.2f, 0, FuelCosts.Length, ToolIcons.Item(Mat.Uranium),
            "Очищенный уран в реакторе выгорает медленнее, а греет так же.", l => l == 0 ? "обычный срок" : $"+{100f * FuelStep * l:0} % к сроку").costs = FuelCosts;
        var valve = Add("valve", "Клапан", drill, 1, 2f, -0.6f, 35, 1, ToolIcons.Valve, "Пропускает жидкости, пар и сыпучее только в одну сторону. Раздел «Логистика».");
        Add("valveFilter", "Клапан с фильтром", valve, 1, 3f, -0.6f, 50, 1, ToolIcons.ValveFilter, "Клапан, который пропускает только выбранные материалы. Раздел «Логистика».");
        Add("gate", "Заслонка", valve, 1, 2f, 0.2f, 60, 1, ToolIcons.Gate, "Балка, которая выезжает из корпуса: закрывает печь, держит насыпь, перекрывает воду. Тянется мышью. Раздел «Механизмы».");
        Add("drive", "Привод", byId["gate"], 1, 1f, 0.2f, 200, 1, ToolIcons.Drive, "Поршень: двигает любые блоки, поставленные перед ним, до 8 блоков в любую сторону, и стержень реактора, и электрод дуговой печи. Мышью, рычагом или по датчику. Раздел «Механизмы».");
        Add("doser", "Дозатор", valve, 1, 3f, -1.4f, 180, 1, ToolIcons.Doser, "Надевается на ленту и пропускает не больше стольких кубов в секунду, сколько зададите: так смешивают в нужной доле, например 4 железа на 1 уголь для стали. Раздел «Логистика».");
        var pipe = Add("pipe", "Трубы", valve, 1, 3f, 0.2f, 320, 1, ToolIcons.Pipe, "Трубы и вентили. Несут жидкость сквозь стены и породу в любую сторону: из бака повыше — без тока. Раздел «Трубы».");
        Add("mixer", "Смеситель", pipe, 1, 4f, 1f, 300, 1, ToolIcons.Mixer, "Моет песок и руду, делает стекольную смесь, глину для кирпича и бетон. Нужна вода: трубой или захватом. Раздел «Механизмы».");
        var pump = Add("pump", "Насос", pipe, 1, 4f, 0.2f, 900, 1, ToolIcons.Pump, "Гонит жидкость по трубе вверх, например в водонапорную башню. Нужен ток. Раздел «Трубы».");
        Add("cooler", "Охладитель", pump, 1, 4f, -0.6f, 1200, 1, ToolIcons.Cooler, "Забирает тепло с одной стороны и отдаёт на другой: одно остывает, другое греется. Нужен ток. Раздел «Тепло».");
        Add("lift", "Напор насоса", pump, 1, 5f, -0.6f, 400, 4, ToolIcons.Pump, "Каждый насос поднимает жидкость выше.", l => $"{PipeSystem.PumpLift + LiftStep * l} кубов вверх");
        var well = Add("well", "Скважина", pump, 1, 5f, 0.2f, 3000, 1, ToolIcons.Well, "Бурит вниз сквозь всё, находит подземную воду и нефть и качает их. Нужен ток. Раздел «Механизмы».");
        Add("bore", "Скорость проходки", well, 1, 6f, -0.6f, 1200, 4, ToolIcons.Well, "Штанга скважины уходит вниз быстрее.", l => $"{1f + BoreStep * l:0.0} куба в секунду");
        Add("flow", "Подача", well, 1, 6f, 0.2f, 1600, 4, ToolIcons.Pipe, "Скважины качают, а трубы пропускают больше.", l => $"{100f * (1f + FlowStep * l):0} %");
        Add("column", "Колонна и горелка", well, 1, 6f, 1f, 6000, 1, ToolIcons.Column, "Колонна делит нефть на мазут, дизель, бензин и газ, горелка их жжёт. Раздел «Тепло».");
        Add("drillSpeed", "Скорость бура", drill, 1, 1f, -1.4f, 500, 5, ToolIcons.Drill, "Все буры работают быстрее, ток берут тот же.", l => $"{100f * (1f + DrillStep * l):0} %");
        Add("bigDrill", "Большой бур", drill, 1, 1f, -2.2f, 600, 1, ToolIcons.BigDrill, "Шахта втрое шире обычной, а тока нужно лишь вдвое больше. Раздел «Механизмы».");

        // better materials, one after another: what each opens is worked out from the options in BuildCatalog, see For
        var copper = Add("copper", "Стройка из меди", planter, 0, 1f, 1f, 100, 1, ToolIcons.Item(Mat.CopperIngot),
            "Бур, который берёт железную руду, сланец и базальт, и лесопилка побыстрее. От тока бур ускоряется втрое, лесопилка — вдвое. Ещё ленты вдвое быстрее деревянных, стены, турбины и клапаны из меди.");
        var iron = Add("iron", "Стройка из железа", copper, 1, 2f, 1f, 400, 1, ToolIcons.Item(Mat.IronIngot),
            "Бур и кирка берут боксит и кварцит, бур в полтора раза быстрее медного. Быстрые лесник, смеситель и литейная машина. Ещё трубы, ленты, стены, турбины и клапаны из железа.");
        Add("steel", "Стройка из стали", iron, 1, 3f, 1f, 800, 1, ToolIcons.Item(Mat.SteelIngot), "Бур и кирка берут обсидиан, бур в полтора раза быстрее железного. Быстрые ленты и пневмотрубы.");

        var signals = Add("signals", "Автоматика", copper, 1, 2f, 1.8f, 150, 1, ToolIcons.Devices[(int)DeviceKind.Heat],
            "Датчики температуры, вещества и механизмов, рычаг, инвертор, тревога и сигнальные провода: буры, насосы, клапаны, заслонки и горелки включаются сами. Раздел «Автоматика».");
        Add("logic", "Логика", signals, 1, 3f, 1.8f, 500, 1, ToolIcons.Devices[(int)DeviceKind.Logic],
            "Приборы с золотыми контактами: И и ИЛИ, компаратор, вычислитель, память, таймер. Раздел «Автоматика».");

        var dynamo = Add("dynamo", "Турбина и динамо", planter, 0, 1f, 2.8f, 500, 1, BuildCatalog.TurbineIcon,
            "Колесо с лопастями крутится от потока, динамо на его оси даёт ток, 100 В, медные провода и опоры несут его к механизмам. Раздел «Электрика». Вместе с ними — пневмотрубы, раздел «Логистика».");
        // Out of the game for now, to be brought back maybe: with this line, the one in For and without `hidden` in BuildCatalog it is there again.
        // Add("bigTurbine", "Большая турбина", dynamo, 1, 1f, 3.6f, 3000, 1, ToolIcons.BigTurbine, "Четыре ряда лопастей на одном валу: раскрутить труднее, а тока в несколько раз больше. Раздел «Электрика».");
        var cell = Add("cell", "Аккумулятор", dynamo, 1, 2f, 2.8f, 600, 1, ToolIcons.Accumulator, "Копит лишний ток и отдаёт, когда его не хватает. Вместе с ним — выключатель: размыкает линию рукой, по сигналу или сам, когда ток слишком сильный. Раздел «Электрика».");
        Add("cellRoom", "Ёмкость аккумулятора", cell, 1, 3f, 2.8f, 400, 5, ToolIcons.Accumulator, "Каждый аккумулятор держит больше.", l => PowerSystem.Joules(PowerSystem.CellRoom * (1f + RoomStep * l)));
        Add("mirrors", "Массив зеркал", cell, 1, 3f, 4.4f, 1000, 1, ToolIcons.Mirrors, "Собирает солнце в одну точку и греет её без топлива, но медленно. Нужно стекло. Раздел «Тепло».");
        var transformer = Add("transformer", "Трансформатор", cell, 1, 3f, 3.6f, 1000, 1, ToolIcons.Transformer, "Поднимает напряжение со 100 до 500 В и опускает обратно, до 300 Вт. Та же мощность идёт впятеро меньшим током: дальняя линия почти ничего не теряет, а обогатитель наконец получает свои 500 В. Раздел «Электрика».");
        var gold = Add("gold", "Стройка из золота", transformer, 1, 4f, 3.6f, 1800, 1, ToolIcons.Item(Mat.GoldIngot), "Золотой провод: вдвое больше тока, чем у медного, и меньше всех теряет. Аккумулятор на 500 В, впятеро больше обычного. Трансформатор из стали и золота: до 2500 В и 2000 Вт — для дуговой печи и реактора. Раздел «Электрика».");
        var arc = Add("arc", "Дуговая печь", gold, 1, 5f, 3.6f, 3000, 1, ToolIcons.Electrode, "Рубильник подводит ток, 2500 В, к металлу, между электродом и дном печи горит дуга до 3000 °C. Только так из боксита выходит алюминий. Раздел «Электрика».");
        Add("aluminium", "Стройка из алюминия", arc, 1, 6f, 3.6f, 1200, 1, ToolIcons.Item(Mat.AluminiumIngot), "Алюминиевый провод: держит вчетверо больше тока, чем медный, но больше всех теряет — для коротких толстых линий и высокого напряжения. Самые быстрые ленты и пневмотрубы. Плавится уже при 660 °C.");
        Add("wind", "Ветряк", arc, 1, 6f, 4.4f, 2400, 1, ToolIcons.Wind, "Даёт ток от ветра: ни топлива, ни воды. Нужны простор и 40 алюминиевых слитков. Раздел «Электрика».");
        Add("photo", "Термофотоэлемент", dynamo, 1, 0f, 2.8f, 800, 1, ToolIcons.Photo, "Ток прямо из жара, без воды и колёс: огонь раскаляет излучатель, фотоэлемент ловит его свет. На дровах — крохи, на угле — немного, на уране — много. Нужны стекло и медь. Раздел «Электрика».");
        Add("coil", "Обмотка динамо", dynamo, 1, 2f, 3.6f, 400, 5, ToolIcons.Dynamo, "Динамо дают больше тока при том же ходе колеса.", l => $"{100f * (1f + CoilStep * l):0} %");
        Add("rotor", "Магнитный ротор", dynamo, 1, 2f, 4.4f, 2400, 1, ToolIcons.RotorSteel, "Стальной ротор: в полтора раза больше тока. Ставится в готовое динамо, нужна сталь.");
    }

    Upgrade Add(string id, string name, Upgrade parent, int needs, float x, float y, int cost, int max, Texture2D icon, string text, Func<int, string> effect = null)
    {
        var u = new Upgrade { id = id, name = name, parent = parent, needs = needs, at = new Vector2(x, y), cost = cost, max = max, icon = icon, text = text, effect = effect };
        List.Add(u);
        byId[id] = u;
        return u;
    }

    public Upgrade Find(string id) => byId[id];
    public int Level(string id) => byId[id].level;
    public bool Owned(string id) => byId[id].level > 0;

    /// A new game.
    public void Clear() { foreach (var u in List) u.level = 0; }

    /// Tests: every building is there, nothing is better than it starts.
    public void OpenAll() { foreach (var u in List) if (u.max == 1) u.level = 1; }

    /// Debug: everything bought up to its last level, for nothing.
    public void MaxAll() { foreach (var u in List) u.level = u.max; }

    public bool Buy(Upgrade u)
    {
        if (u.Maxed || !u.Unlocked || !market.Spend(u.Price)) return false;
        u.level++;
        Bought(u);
        return true;
    }

    // ------------------------------------------------------------ what the levels mean
    public Vector2Int[] MineCells => MineShape.Cells(Level("mine"));
    public int HandCapacity => HandStart + HandStep * Level("grab");
    public bool Liquids => Owned("liquids");
    public bool HotLiquids => Owned("hot");
    /// The hardest rock the pick takes (MaterialDB.Grade): it keeps up with the drills, so that nothing is dug past them by hand.
    public int PickGrade => Owned("steel") ? 4 : Owned("iron") ? 3 : 1;
    static readonly string[] PickNodes = { "", "", "iron", "iron", "steel" };
    /// What has to be bought before the pick takes that rock.
    public string PickNeeds(int mat) => $"откройте «{Find(PickNodes[Mathf.Clamp(MaterialDB.Grade[mat], 2, 4)]).name}» (U)";
    /// The heat tool by level: the most it heats to, which decides what it can light (MatProps.igniteT: leaves and
    /// branches 250, planks and logs 280, a living trunk 300, coal 500), and the heat of a click. Coal soaks up several
    /// times more than wood, so the last level heats faster too.
    public static readonly float[] HeatCaps = { 0f, 265f, 350f, 560f }, HeatClicks = { 0f, 60f, 60f, 150f };
    public static readonly string[] HeatWhat = { "ничего", "ветки и листва", "ветки, доски и брёвна", "дерево и уголь" };
    static int Prints(int level) => level == 0 ? 0 : PrintsStart << (level - 1);
    public int BlueprintSlots => Prints(Level("prints"));

    static readonly int[] GrowthCosts = { 50, 100, 200, 400, 800, 1600 };
    static readonly int[] FuelCosts = { 1500, 2500, 4000, 6000 };
    static readonly int[] GrabCosts = { 15, 30, 60, 120, 240, 480, 960, 1920, 3840, 7680, 9200, 11000, 13000, 16000, 19000, 23000, 27000, 33000, 40000, 48000 };
    public const float GrowthStep = 0.5f;
    static readonly int[] RadarCosts = { 100, 200, 400, 1100, 1600, 2400, 3500, 5000 };      // PlayerTools.Ores
    /// How many times faster than at first the foresters' trees grow.
    public float Growth => 1f + GrowthStep * Level("growth");

    public int PumpLift => PipeSystem.PumpLift + LiftStep * Level("lift");
    public float BoreSpeed => 1f + BoreStep * Level("bore");
    public float Flow => 1f + FlowStep * Level("flow");
    public float DrillSpeed => 1f + DrillStep * Level("drillSpeed");
    public float CellRoom => PowerSystem.CellRoom * (1f + RoomStep * Level("cellRoom"));
    public float Coil => 1f + CoilStep * Level("coil");
    /// How many times longer a cube of reactor fuel lasts; the heat it gives a second stays.
    public float FuelLife => 1f + FuelStep * Level("fuelLife");

    /// The upgrade that opens a building; with `mat`, the one that opens this make of it: the first make comes with the
    /// building itself, the others with their material. Null if it is there from the start.
    public Upgrade For(BuildCatalog.Item it, int mat = 0)
    {
        if (mat != 0 && mat != it.options[0].mat)
        {
            if (it.kind == BuildCatalog.Kind.Dynamo) return byId["rotor"];
            if (it.kind == BuildCatalog.Kind.Transformer) return byId["gold"];
            switch (mat)
            {
                case Mat.Copper: return byId["copper"];
                case Mat.Metal: return byId["iron"];
                case Mat.Steel: return byId["steel"];
                case Mat.Gold: return byId["gold"];
                case Mat.Aluminium: return byId["aluminium"];
                case Mat.CokeRod: case Mat.GraphiteRod: return byId["arc"];
            }
        }
        switch (it.kind)
        {
            case BuildCatalog.Kind.Turbine: case BuildCatalog.Kind.Dynamo: case BuildCatalog.Kind.Wire: case BuildCatalog.Kind.Pole: case BuildCatalog.Kind.Tube: return byId["dynamo"];
            // case BuildCatalog.Kind.BigTurbine: return byId["bigTurbine"];
            case BuildCatalog.Kind.Accumulator: case BuildCatalog.Kind.Switch: return byId["cell"];
            case BuildCatalog.Kind.Transformer: return byId["transformer"];
            case BuildCatalog.Kind.Doser: return byId["doser"];
            case BuildCatalog.Kind.Pipe: case BuildCatalog.Kind.Tap: return byId["pipe"];
            case BuildCatalog.Kind.Pump: return byId["pump"];
            case BuildCatalog.Kind.Well: return byId["well"];
            case BuildCatalog.Kind.Column: case BuildCatalog.Kind.Burner: return byId["column"];
            case BuildCatalog.Kind.Planter: case BuildCatalog.Kind.Forester: return byId["planter"];
            case BuildCatalog.Kind.Drill: return byId["drill"];
            case BuildCatalog.Kind.BigDrill: return byId["bigDrill"];
            case BuildCatalog.Kind.Caster: return byId["caster"];
            case BuildCatalog.Kind.Crusher: return byId["crusher"];
            case BuildCatalog.Kind.Enricher: return byId["enricher"];
            case BuildCatalog.Kind.Mixer: return byId["mixer"];
            case BuildCatalog.Kind.Mirrors: return byId["mirrors"];
            case BuildCatalog.Kind.Cooler: return byId["cooler"];
            case BuildCatalog.Kind.Gate: return byId["gate"];
            case BuildCatalog.Kind.Drive: return byId["drive"];
            case BuildCatalog.Kind.Knife: case BuildCatalog.Kind.Electrode: return byId["arc"];
            case BuildCatalog.Kind.WindTurbine: return byId["wind"];
            case BuildCatalog.Kind.Emitter: case BuildCatalog.Kind.Photo: return byId["photo"];
            case BuildCatalog.Kind.Signal: return byId["signals"];
            case BuildCatalog.Kind.Device: return byId[SignalSystem.Golden(it.device) ? "logic" : "signals"];
            case BuildCatalog.Kind.Valve: return byId[it.filter ? "valveFilter" : "valve"];
            default: return null;
        }
    }

    public bool Locked(BuildCatalog.Item it, int mat = 0) { var u = For(it, mat); return u != null && u.level == 0; }
}

/// The spot one hit of the mining tool works on. Every level adds about 12-16 cubes, whole orbits of the square's
/// symmetry at a time, so it stays symmetric and grows like a round blot.
public static class MineShape
{
    // (a, b), a >= b >= 0 stands for all cubes (+-a, +-b) and (+-b, +-a)
    static readonly (int a, int b)[][] Rings =
    {
        new[] { (0, 0), (1, 0), (1, 1) },
        new[] { (2, 0), (2, 1) }, new[] { (2, 2), (3, 0), (3, 1) }, new[] { (3, 2), (3, 3) }, new[] { (4, 0), (4, 1) }, new[] { (4, 2), (4, 3) },
        new[] { (4, 4), (5, 0), (5, 1) }, new[] { (5, 2), (5, 3) }, new[] { (6, 0), (6, 1) }, new[] { (5, 4), (6, 2) }, new[] { (7, 0), (7, 1) },
    };
    public static int Levels => Rings.Length - 1;
    static readonly Vector2Int[][] cells = new Vector2Int[Rings.Length][];

    public static Vector2Int[] Cells(int level)
    {
        level = Mathf.Clamp(level, 0, Levels);
        if (cells[level] != null) return cells[level];
        var set = new HashSet<Vector2Int>();
        for (int l = 0; l <= level; l++)
            foreach (var (a, b) in Rings[l])
                for (int s = 0; s < 4; s++)
                {
                    int x = (s & 1) == 0 ? a : -a, y = (s & 2) == 0 ? b : -b;
                    set.Add(new Vector2Int(x, y));
                    set.Add(new Vector2Int(y, x));
                }
        var list = new List<Vector2Int>(set);
        return cells[level] = list.ToArray();
    }

    /// Cubes from the middle to the farthest edge.
    public static int Reach(Vector2Int[] cells)
    {
        int r = 0;
        foreach (var c in cells) r = Mathf.Max(r, Mathf.Max(Mathf.Abs(c.x), Mathf.Abs(c.y)));
        return r;
    }
}

/// The upgrades screen (U or the button next to the coins): the bar of milestones pinned to the top, under it the web,
/// which is dragged and zoomed with the mouse. Where it was left stays when it is closed and opened again.
public class UpgradeScreen
{
    const float Step = 190f, NodeSize = 84f, TopH = 132f, MinZoom = 0.35f, MaxZoom = 2.2f, DragSlack = 5f;

    public bool Open { get; private set; }
    readonly Upgrades ups;
    readonly Market market;
    readonly GameAudio audio;
    Vector2 look;                 // the point of the web in the middle of the free space
    float zoom = 1f;
    Vector2 pressAt;
    bool pressed, dragging;
    public Func<string, bool> Marked = _ => false;    // the guide points at a node
    public Upgrade ForceHover;    // autotest screenshots: show this node's popup

    public UpgradeScreen(Upgrades ups, Market market, GameAudio audio) { this.ups = ups; this.market = market; this.audio = audio; }

    public void Toggle() { Open = !Open; pressed = dragging = false; }
    public void Close() { Open = false; }

    /// Autotest: moves the view.
    public void TestView(Vector2 by, float zoom) { look += by; this.zoom = zoom; }
    public string ViewText => $"{look.x:0},{look.y:0}x{zoom:0.0}";

    Vector2 Mid => new Vector2(Ui.W * 0.5f, (Ui.H + TopH) * 0.5f);
    Vector2 ToScreen(Vector2 at) => Mid + (at * Step - look) * zoom;
    public Rect NodeRect(Upgrade u) { var c = ToScreen(u.at); float s = NodeSize * zoom; return new Rect(c.x - s * 0.5f, c.y - s * 0.5f, s, s); }

    GUIStyle title, text, center, popup;

    static readonly Color Gold = new Color(1f, 0.8f, 0.35f), Green = new Color(0.45f, 0.85f, 0.45f), Grey = new Color(0.42f, 0.44f, 0.48f), Dim = new Color(0.72f, 0.64f, 0.5f);

    public void Draw()
    {
        if (title == null)
        {
            title = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, richText = true };
            text = new GUIStyle(GUI.skin.label) { fontSize = 12, richText = true, wordWrap = true };
            center = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true, alignment = TextAnchor.UpperCenter };
            popup = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true, wordWrap = true, padding = new RectOffset(10, 10, 8, 8) };
        }
        var e = Event.current;
        var mouse = e.mousePosition;
        bool onWeb = mouse.y > TopH;
        Upgrade hover = onWeb && !dragging ? ups.List.Find(u => NodeRect(u).Contains(mouse)) : null;
        HandleMouse(e, hover, onWeb);
        if (ForceHover != null) hover = ForceHover;

        Gfx.Fill(new Rect(0, 0, Ui.W, Ui.H), new Color(0.05f, 0.055f, 0.07f, 0.95f));
        DrawGrid();
        DrawSides();
        var path = new HashSet<Upgrade>();
        if (hover != null) for (var n = hover; n != null; n = n.parent) path.Add(n);
        foreach (var u in ups.List) if (u.parent != null) DrawLink(u, path.Contains(u));
        foreach (var u in ups.List) DrawNode(u, u == hover, path.Contains(u));
        DrawTop();
        if (hover != null) DrawPopup(hover);
        const string Help = "<color=#999>Тяните мышью — двигать, колесо — масштаб, клик — купить, U или Esc — закрыть</color>";
        GUI.Label(new Rect(12, Ui.H - 24, 700, 20), Help, text);
    }

    void HandleMouse(Event e, Upgrade hover, bool onWeb)
    {
        if (e.type == EventType.MouseDown && onWeb) { pressed = true; dragging = false; pressAt = e.mousePosition; e.Use(); }
        else if (e.type == EventType.MouseDrag && pressed)
        {
            if (!dragging && Vector2.Distance(e.mousePosition, pressAt) > DragSlack) { dragging = true; look -= (e.mousePosition - pressAt - e.delta) / zoom; }
            if (dragging) look -= e.delta / zoom;
            Clamp();
            e.Use();
        }
        else if (e.type == EventType.MouseUp && pressed)
        {
            if (!dragging && e.button == 0 && hover != null) Click(hover);
            pressed = dragging = false;
            e.Use();
        }
        else if (e.type == EventType.ScrollWheel && onWeb)
        {
            var under = (e.mousePosition - Mid) / zoom + look;
            zoom = Mathf.Clamp(zoom * Mathf.Pow(1.12f, -e.delta.y / 3f), MinZoom, MaxZoom);
            look = under - (e.mousePosition - Mid) / zoom;       // the point under the mouse stays there
            Clamp();
            e.Use();
        }
    }

    /// The web cannot be lost from sight.
    void Clamp()
    {
        Vector2 lo = Vector2.zero, hi = Vector2.zero;
        foreach (var u in ups.List) { lo = Vector2.Min(lo, u.at * Step); hi = Vector2.Max(hi, u.at * Step); }
        look = Vector2.Max(lo, Vector2.Min(hi, look));
    }

    public void Click(Upgrade u)
    {
        if (ups.Buy(u)) audio.Play(GameAudio.Sfx.Coins, 0.5f, 0.05f);
        else if (!u.Maxed) audio.Play(GameAudio.Sfx.Dismantle, 0.4f);
    }

    void DrawGrid()
    {
        float s = Step * 0.5f * zoom;
        if (s < 30f) s *= 2f;
        var o = ToScreen(Vector2.zero);
        var c = new Color(1, 1, 1, 0.03f);
        for (float x = Mathf.Repeat(o.x, s); x < Ui.W; x += s) Gfx.Fill(new Rect(x, TopH, 1, Ui.H - TopH), c);
        for (float y = TopH + Mathf.Repeat(o.y - TopH, s); y < Ui.H; y += s) Gfx.Fill(new Rect(0, y, Ui.W, 1), c);
    }

    void DrawSides()
    {
        float top = float.MaxValue;
        foreach (var u in ups.List) top = Mathf.Min(top, u.at.y);
        center.fontSize = Mathf.Clamp(Mathf.RoundToInt(20 * zoom), 9, 40);
        for (int k = 0; k < 2; k++)
        {
            var c = ToScreen(new Vector2(k == 0 ? -1.6f : 1.6f, top - 0.75f));
            GUI.Label(new Rect(c.x - 200, c.y - 20, 400, 50), k == 0 ? "<b><color=#9fb7d8>Улучшения</color></b>" : "<b><color=#9fb7d8>Здания</color></b>", center);
        }
    }

    void DrawLink(Upgrade u, bool lit)
    {
        Vector2 a = ToScreen(u.parent.at), b = ToScreen(u.at);
        var c = u.level > 0 ? Green : u.Unlocked ? Gold : lit ? Dim : Grey;
        c.a = u.Unlocked || lit ? 0.9f : 0.55f;
        Gfx.Line(a, b, Mathf.Max(2f, (lit ? 6f : 4f) * zoom), c);
        if (u.Unlocked || u.needs <= 1 || zoom < 0.6f) return;
        // a parent that has to be upgraded more than once says how far
        var m = (a + b) * 0.5f;
        center.fontSize = Mathf.RoundToInt(11 * zoom);
        var r = new Rect(m.x - 26 * zoom, m.y - 9 * zoom, 52 * zoom, 18 * zoom);
        Gfx.Fill(r, new Color(0.08f, 0.085f, 0.1f, 1f));
        GUI.Label(r, $"<color=#c8b890>ур. {u.parent.level}/{u.needs}</color>", center);
    }

    void DrawNode(Upgrade u, bool hover, bool lit)
    {
        var r = NodeRect(u);
        if (r.xMax < -80 || r.x > Ui.W + 80 || r.yMax < 0 || r.y > Ui.H) return;
        bool can = u.Unlocked && !u.Maxed && market.Coins >= u.Price;
        var edge = u.Maxed ? Green : !u.Unlocked ? (lit ? Dim : Grey) : can ? Gold : Dim;
        Gfx.Fill(r, u.Maxed ? new Color(0.12f, 0.2f, 0.13f) : u.Unlocked ? new Color(0.17f, 0.155f, 0.12f) : new Color(0.1f, 0.105f, 0.12f));
        if (can) Gfx.Fill(r, new Color(1f, 0.8f, 0.35f, 0.08f + 0.05f * Mathf.Sin(Time.unscaledTime * 4f)));
        Gfx.Frame(r, edge, Mathf.Max(1f, (hover ? 4f : 2f) * zoom));
        if (Marked("up:" + u.id)) Guide.Mark(r);
        float s = 46f * zoom;
        var ir = new Rect(r.center.x - s * 0.5f, r.y + 7f * zoom, s, s);
        var prev = GUI.color;
        GUI.color = u.Unlocked ? Color.white : new Color(0.38f, 0.4f, 0.45f, 0.9f);
        GUI.DrawTexture(ir, u.icon);
        GUI.color = prev;
        if (!u.Unlocked) { float l = 24f * zoom; GUI.DrawTexture(new Rect(ir.xMax - l * 0.6f, ir.yMax - l * 0.8f, l, l), ToolIcons.Lock); }
        if (zoom < 0.5f) return;
        center.fontSize = Mathf.RoundToInt(12 * zoom);
        string line = u.Maxed ? (u.max == 1 ? "<color=#9fe09f>открыто</color>" : "<color=#9fe09f>максимум</color>")
            : $"<color={(!u.Unlocked ? "#8a8d95" : can ? "#ffd860" : "#c08a70")}><b>{u.Price}</b></color>";
        var pr = new Rect(r.x, r.yMax - 25f * zoom, r.width, 22f * zoom);
        GUI.Label(pr, line, center);
        if (!u.Maxed)
        {
            float c = 14f * zoom, w = center.CalcSize(new GUIContent(line)).x;
            GUI.color = u.Unlocked ? Color.white : new Color(0.5f, 0.5f, 0.55f);
            GUI.DrawTexture(new Rect(pr.center.x - w * 0.5f - c, pr.y + 2f * zoom, c, c), ToolIcons.Coin);
            GUI.color = prev;
        }
        string col = u.Unlocked ? "#eeeeea" : "#8a8d95";
        GUI.Label(new Rect(r.center.x - 80f * zoom, r.yMax + 2f * zoom, 160f * zoom, 40f * zoom), $"<color={col}>{u.name}</color>" + (u.max > 1 ? $"\n<color=#9a9da5>{u.level} / {u.max}</color>" : ""), center);
    }

    // ------------------------------------------------------------ the pinned bar
    void DrawTop()
    {
        Gfx.Fill(new Rect(0, 0, Ui.W, TopH), new Color(0.085f, 0.09f, 0.11f, 1f));
        Gfx.Fill(new Rect(0, TopH - 1, Ui.W, 1), new Color(1f, 0.8f, 0.35f, 0.5f));
        GUI.Label(new Rect(16, 8, 200, 26), "Улучшения", title);
        GUI.DrawTexture(new Rect(150, 8, 24, 24), ToolIcons.Coin);
        GUI.Label(new Rect(178, 8, 200, 26), $"<color=#ffd860>{market.Coins}</color>", title);
        if (GUI.Button(new Rect(Ui.W - 116, 8, 104, 26), "Закрыть (U)")) Close();

        var all = Market.Milestones;
        float x0 = 40f, x1 = Ui.W - 130f, y = 50f, step = (x1 - x0) / all.Length;
        GUI.Label(new Rect(300, 11, 420, 20), $"Потрачено всего: <b>{market.Spent}</b>" + (Array.Find(all, m => m.spent > market.Spent) is Milestone next ? $"   <color=#aaa>до следующей вехи: {next.spent - market.Spent}</color>" : "   <color=#9fe09f>все вехи пройдены</color>"), text);
        // milestones stand at equal distances, the bar fills up between them
        float fill = 0f;
        for (int k = 0; k < all.Length; k++)
        {
            int from = k == 0 ? 0 : all[k - 1].spent;
            fill += Mathf.Clamp01((market.Spent - from) / (float)(all[k].spent - from));
        }
        Gfx.Fill(new Rect(x0, y, x1 - x0, 10), new Color(1, 1, 1, 0.1f));
        Gfx.Fill(new Rect(x0, y, step * fill, 10), Gold);
        Gfx.Frame(new Rect(x0 - 1, y - 1, x1 - x0 + 2, 12), new Color(0, 0, 0, 0.6f));
        var told = Array.Find(all, m => m.spent > market.Spent);
        for (int k = 0; k < all.Length; k++)
        {
            var m = all[k];
            bool done = market.Spent >= m.spent;
            float x = x0 + step * (k + 1);
            var b = new Rect(x - 15, y - 10, 30, 30);
            Gfx.Fill(b, done ? new Color(0.14f, 0.26f, 0.15f) : new Color(0.13f, 0.135f, 0.16f));
            Gfx.Frame(b, done ? Green : Dim, 2f);
            var prev = GUI.color;
            if (!done) GUI.color = new Color(0.65f, 0.65f, 0.7f);
            GUI.DrawTexture(new Rect(b.x + 3, b.y + 3, 24, 24), ToolIcons.Item(m.mat));
            GUI.color = prev;
            center.fontSize = 12;
            float w = Mathf.Min(step - 8f, 220f), lx = Mathf.Min(x - w * 0.5f, Ui.W - w - 4f);
            GUI.Label(new Rect(lx, y + 21, w, 36), $"<b><color={(done ? "#9fe09f" : "#eeeeea")}>{m.name}</color></b>\n<color=#ffd860>{m.spent}</color>", center);
            if (new Rect(lx, y - 12, w, 68).Contains(Event.current.mousePosition)) told = m;
        }
        if (told != null) GUI.Label(new Rect(x0, TopH - 21, x1 - x0, 20), $"<color=#9a9da5><b>{told.name}</b>: {told.text}</color>", text);
    }

    // ------------------------------------------------------------ popup
    void DrawPopup(Upgrade u)
    {
        string s = $"<b><size=15>{u.name}</size></b>" + (u.max > 1 ? $"   <color=#aaa>уровень {u.level} из {u.max}</color>" : "") + $"\n{u.text}";
        if (u.effect != null) s += u.Maxed ? $"\nСейчас: <b>{u.effect(u.level)}</b>" : $"\nСейчас: <b>{u.effect(u.level)}</b> → <color=#9fe09f><b>{u.effect(u.level + 1)}</b></color>";
        if (!u.Maxed)
        {
            if (!u.Unlocked)
            {
                s += $"\n<color=#ffb060>Сначала: «{u.parent.name}»" + (u.needs > 1 ? $" уровня {u.needs}" : "") + "</color>";
                s += $"\nВесь путь досюда: <color=#ffd860><b>{u.PathCost}</b></color> монет";
            }
            else s += market.Coins >= u.Price ? $"\n<color=#9fe09f>Клик — купить за {u.Price}</color>" : $"\n<color=#ff9a7a>Не хватает {u.Price - market.Coins} из {u.Price}</color>";
        }
        bool shape = u.id == "mine";
        const float W = 300f;
        float h = popup.CalcHeight(new GUIContent(s), W), extra = shape ? 124f : 0f;
        var n = NodeRect(u);
        var r = new Rect(n.xMax + 10, n.center.y - (h + extra) * 0.5f, W, h + extra);
        if (r.xMax > Ui.W - 4) r.x = n.x - W - 10;
        r.y = Mathf.Clamp(r.y, TopH + 4, Mathf.Max(TopH + 4, Ui.H - r.height - 4));
        Gfx.Fill(r, new Color(0.07f, 0.075f, 0.09f, 0.98f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.7f));
        GUI.Label(new Rect(r.x, r.y, W, h), s, popup);
        if (shape) DrawShape(new Vector2(r.center.x, r.y + h + 56f), u.level, u.Maxed);
    }

    /// The spot of the mining tool now and, in green, what the next level adds.
    static void DrawShape(Vector2 mid, int level, bool maxed)
    {
        const float C = 7f;
        var now = new HashSet<Vector2Int>(MineShape.Cells(level));
        foreach (var c in MineShape.Cells(maxed ? level : level + 1))
            Gfx.Fill(new Rect(mid.x + (c.x - 0.5f) * C, mid.y + (c.y - 0.5f) * C, C - 1, C - 1), now.Contains(c) ? new Color(0.8f, 0.8f, 0.78f) : Green);
    }
}
