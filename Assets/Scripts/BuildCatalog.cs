using System;
using System.Collections.Generic;
using UnityEngine;

/// What the build menu offers: categories (bottom bar) and their items. Shapes are masks on a square
/// tile of N x N cubes; rotations are not separate items (R turns any of them by 90 degrees).
public static class BuildCatalog
{
    /// Build tile side in cubes (4 x 4 = 16 cubes = 8 x 8 world units). Masks support up to 8.
    public const int N = 4;

    public enum Kind { Shape, Turbine, Conveyor, Drill, Valve }

    public class Item
    {
        public string name, hint;
        public Kind kind;
        public bool[] cells;          // N * N, index y * N + x, y up (rotation 0)
        public bool diagonal;         // conveyor: inclined belt
        public bool filter;           // valve: lets through only the materials ticked in its settings
        public Texture2D icon;
        public int CellCount { get { int c = 0; if (cells != null) foreach (var b in cells) if (b) c++; return c; } }
    }

    public class Category
    {
        public string name, hint;
        public readonly List<Item> items = new List<Item>();
    }

    /// Solid, finished materials the player builds from (right-hand palette).
    public static readonly int[] Materials = { Mat.Wood, Mat.Stone, Mat.Basalt, Mat.Metal, Mat.Copper, Mat.Tin, Mat.Bronze };

    static List<Category> categories;
    /// Built on first use (on the main thread: icons are textures).
    public static List<Category> Categories => categories ??= BuildCategories();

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
        Shape(plat, "Наклонная балка", "Диагональная балка без щелей (не протекает)", (x, y) => x == y || x == y + 1);

        var mech = Cat("Механизмы", "Движущиеся части");
        mech.items.Add(new Item { name = "Турбина", hint = "Колесо с лопастями на оси, крутится от потока. Размер — [ ]", kind = Kind.Turbine, icon = TurbineIcon() });
        mech.items.Add(new Item { name = "Бур", kind = Kind.Drill, icon = ToolIcons.Drill,
            hint = "Вышка шириной 12 кубов: голова бурит средний столбец блоками 4×4, поднимает породу наверх и выбрасывает её в стороны или на одну сторону (настройка — клик по буру без инструмента). Чем глубже, тем дольше рейсы" });

        Cat("Электрика", "Генераторы, провода, потребители");
        Cat("Трубы", "Трубы, клапаны, насосы");
        Cat("Склады", "Хранилища материалов и жидкостей");
        Cat("Тепло", "Печи, котлы, теплообменники");
        var logi = Cat("Логистика", "Конвейеры и подача материалов");
        logi.items.Add(new Item { name = "Конвейер", kind = Kind.Conveyor, icon = ToolIcons.Conveyor, cells = Cells((x, y) => y == 0),
            hint = "Лента в один куб толщиной: везёт сыпучее и тянет жидкости, что лежат на ней. R — сменить направление" });
        logi.items.Add(new Item { name = "Наклонный конвейер", kind = Kind.Conveyor, diagonal = true, icon = ToolIcons.ConveyorDiag, cells = Cells((x, y) => x == y || x == y + 1),
            hint = "Лента под 45°: поднимает сыпучее по ступеням или спускает вниз. R — подъём/спуск и наклон в другую сторону" });
        // valves: a 4 x 2 body across the middle of the tile (R turns it, the arrow shows the way it lets things through)
        logi.items.Add(new Item { name = "Клапан", kind = Kind.Valve, icon = ToolIcons.Valve, cells = Cells((x, y) => y == 1 || y == 2),
            hint = "Тело 4×2 куба: пропускает в одну сторону (по стрелке) всё — жидкости, пар и сыпучее. Что вошло с нужной стороны, сразу оказывается по другую сторону, если там есть место. Сбоку и в обратную сторону — стена. R — повернуть" });
        logi.items.Add(new Item { name = "Клапан с фильтром", kind = Kind.Valve, filter = true, icon = ToolIcons.ValveFilter, cells = Cells((x, y) => y == 1 || y == 2),
            hint = "Как клапан, но пропускает только выбранные материалы (сыпучие, жидкие, газообразные). Сначала не пропускает ничего: клик по клапану без инструмента — настройки. R — повернуть" });
        Cat("Чертежи", "Свои конструкции из нескольких частей");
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
            if (!it.diagonal || (rot & 3) < 2) return it.cells;
            var m = new bool[N * N];
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++) m[y * N + x] = it.cells[y * N + (N - 1 - x)];
            return m;
        }
        return Rotate(it.cells, rot);
    }

    /// Belt runs to the left (else to the right).
    public static bool ConveyorLeft(Item it, int rot) => it.diagonal ? ((rot & 3) == 1 || (rot & 3) == 2) : (rot & 1) == 1;

    public const int FlagBuilt = 1, FlagConveyor = 2, FlagLeft = 4, FlagValve = 8, FlagFilter = 128;   // CellFlags, see SimCommon.hlsl

    public static int FlagsFor(Item it, int rot) =>
        it.kind == Kind.Conveyor ? FlagBuilt | FlagConveyor | (ConveyorLeft(it, rot) ? FlagLeft : 0) : FlagBuilt;

    static void Shape(Category c, string name, string hint, Func<int, int, bool> f)
    {
        var cells = Cells(f);
        c.items.Add(new Item { name = name, hint = hint, kind = Kind.Shape, cells = cells, icon = ShapeIcon(cells) });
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
    const int IconSize = 40;
    static readonly Color IconBg = new Color(0, 0, 0, 0), IconFill = new Color(0.86f, 0.84f, 0.78f), IconGrid = new Color(1, 1, 1, 0.12f);

    static Texture2D NewIcon()
    {
        var t = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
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
            bool edge = px % cs == 0 || py % cs == 0;
            if (cells[y * N + x]) t.SetPixel(px, py, edge ? IconFill * 0.8f : IconFill);
            else if (edge || px == IconSize - 1 || py == IconSize - 1) t.SetPixel(px, py, IconGrid);
        }
        t.Apply();
        return t;
    }

    static Texture2D TurbineIcon()
    {
        var t = NewIcon();
        var c = new Vector2(IconSize * 0.5f, IconSize * 0.5f);
        for (int py = 0; py < IconSize; py++)
        for (int px = 0; px < IconSize; px++)
        {
            var d = new Vector2(px + 0.5f, py + 0.5f) - c;
            float r = d.magnitude, a = Mathf.Atan2(d.y, d.x);
            float blade = Mathf.Abs(Mathf.Repeat(a + 0.3f, Mathf.PI / 3f) - Mathf.PI / 6f) * r;   // distance to the nearest of 6 spokes
            if (r < 5f || (r < 18f && blade < 1.6f)) t.SetPixel(px, py, IconFill);
            else if (Mathf.Abs(r - 18.5f) < 0.6f) t.SetPixel(px, py, IconGrid);
        }
        t.Apply();
        return t;
    }
}
