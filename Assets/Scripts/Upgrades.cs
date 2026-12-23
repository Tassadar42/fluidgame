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

/// What the player has bought and what it gives. The web grows from the hub: upgrades to the left, buildings to
/// the right. A new upgrade is a new Add line; what it does is asked for with Level or Owned where it matters.
public class Upgrades
{
    public readonly List<Upgrade> List = new List<Upgrade>();
    public readonly Upgrade Hub;
    readonly Dictionary<string, Upgrade> byId = new Dictionary<string, Upgrade>();
    readonly Market market;
    public Action<Upgrade> Bought = _ => { };

    public const int HandStart = 10, HandStep = 5, PrintsStart = 5;

    public Upgrades(Market market)
    {
        this.market = market;
        Hub = Add("hub", "База", null, 0, 0f, 0f, 0, 1, ToolIcons.Workbench, "Отсюда всё начинается: слева улучшения, справа здания.");
        Hub.level = 1;

        var mine = Add("mine", "Радиус сбора", Hub, 1, -1f, 0f, 10, MineShape.Levels, ToolIcons.Pickaxe,
            "Один удар «Сбора» (Q) бьёт по большему пятну вокруг курсора.", l => $"{MineShape.Cells(l).Length} клеток");
        var grab = Add("grab", "Захват", mine, 1, -2f, -0.8f, 15, 10, ToolIcons.Hook,
            "Крюк (G) уносит больше кубов за раз.", l => $"{HandStart + HandStep * l} кубов");
        Add("liquids", "Захват жидкостей", grab, 2, -3f, -0.8f, 50, 1, ToolIcons.Bucket,
            "Крюк (G) берёт и жидкости: воду, масло, лаву, расплавы. Объём тот же, что у сыпучего.");
        Add("heat", "Нагрев", grab, 1, -3f, -1.6f, 0, HeatCaps.Length - 1, ToolIcons.Torch,
            "Факел (E) греет пятно под курсором и поджигает то, что загорается не выше его температуры.",
            l => l == 0 ? "нет инструмента" : $"{HeatWhat[l]}, до {HeatCaps[l]:0}°C").costs = new[] { 20, 50, 800 };
        Add("prints", "Чертежи", mine, 1, -2f, 0.8f, 20, 5, ToolIcons.Blueprint,
            "Сохраняйте свои постройки как чертежи и ставьте их целиком: раздел «Чертежи» внизу.", l => l == 0 ? "нельзя сохранять" : $"до {Prints(l)} чертежей");

        var drill = Add("drill", "Бур", Hub, 1, 1f, -0.5f, 100, 1, ToolIcons.Drill, "Сам бурит шахту под собой и поднимает породу. Раздел «Механизмы».");
        Add("caster", "Литейная машина", drill, 1, 2f, -1f, 150, 1, ToolIcons.Caster, "Разливает расплав в слитки. Раздел «Тепло».");
        var valve = Add("valve", "Клапан", drill, 1, 2f, 0f, 35, 1, ToolIcons.Valve, "Пропускает жидкости, пар и сыпучее только в одну сторону. Раздел «Логистика».");
        Add("valveFilter", "Клапан с фильтром", valve, 1, 3f, 0f, 50, 1, ToolIcons.ValveFilter, "Клапан, который пропускает только выбранные материалы. Раздел «Логистика».");
        Add("turbine", "Турбина", Hub, 1, 1f, 0.8f, 100, 1, BuildCatalog.TurbineIcon, "Колесо с лопастями, крутится от потока. Раздел «Механизмы».");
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
    public void Clear() { foreach (var u in List) u.level = u == Hub ? 1 : 0; }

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
    /// The heat tool by level: the most it heats to, which decides what it can light (MatProps.igniteT: leaves and
    /// branches 250, planks and logs 280, a living trunk 300, coal 500), and the heat of a click. Coal soaks up several
    /// times more than wood, so the last level heats faster too.
    public static readonly float[] HeatCaps = { 0f, 265f, 350f, 560f }, HeatClicks = { 0f, 60f, 60f, 150f };
    public static readonly string[] HeatWhat = { "ничего", "ветки и листва", "ветки, доски и брёвна", "дерево и уголь" };
    static int Prints(int level) => level == 0 ? 0 : PrintsStart << (level - 1);
    public int BlueprintSlots => Prints(Level("prints"));

    /// The upgrade that opens a building, null if it is there from the start.
    public Upgrade For(BuildCatalog.Item it)
    {
        switch (it.kind)
        {
            case BuildCatalog.Kind.Drill: return byId["drill"];
            case BuildCatalog.Kind.Caster: return byId["caster"];
            case BuildCatalog.Kind.Turbine: return byId["turbine"];
            case BuildCatalog.Kind.Valve: return byId[it.filter ? "valveFilter" : "valve"];
            default: return null;
        }
    }

    public bool Locked(BuildCatalog.Item it) { var u = For(it); return u != null && u.level == 0; }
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
    const float Step = 190f, NodeSize = 84f, TopH = 126f, MinZoom = 0.35f, MaxZoom = 2.2f, DragSlack = 5f;

    public bool Open { get; private set; }
    readonly Upgrades ups;
    readonly Market market;
    readonly GameAudio audio;
    Vector2 look;                 // the point of the web in the middle of the free space
    float zoom = 1f;
    Vector2 pressAt;
    bool pressed, dragging;
    public Upgrade ForceHover;    // autotest screenshots: show this node's popup

    public UpgradeScreen(Upgrades ups, Market market, GameAudio audio) { this.ups = ups; this.market = market; this.audio = audio; }

    public void Toggle() { Open = !Open; pressed = dragging = false; }
    public void Close() { Open = false; }

    /// Autotest: moves the view.
    public void TestView(Vector2 by, float zoom) { look += by; this.zoom = zoom; }
    public string ViewText => $"{look.x:0},{look.y:0}x{zoom:0.0}";

    Vector2 Mid => new Vector2(Screen.width * 0.5f, (Screen.height + TopH) * 0.5f);
    Vector2 ToScreen(Vector2 at) => Mid + (at * Step - look) * zoom;
    Rect NodeRect(Upgrade u) { var c = ToScreen(u.at); float s = NodeSize * zoom; return new Rect(c.x - s * 0.5f, c.y - s * 0.5f, s, s); }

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

        Gfx.Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0.05f, 0.055f, 0.07f, 0.95f));
        DrawGrid();
        DrawSides();
        var path = new HashSet<Upgrade>();
        if (hover != null) for (var n = hover; n != null; n = n.parent) path.Add(n);
        foreach (var u in ups.List) if (u.parent != null) DrawLink(u, path.Contains(u));
        foreach (var u in ups.List) DrawNode(u, u == hover, path.Contains(u));
        DrawTop();
        if (hover != null) DrawPopup(hover);
        const string Help = "<color=#999>Тяните мышью — двигать, колесо — масштаб, клик — купить, U или Esc — закрыть</color>";
        GUI.Label(new Rect(12, Screen.height - 24, 700, 20), Help, text);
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
        for (float x = Mathf.Repeat(o.x, s); x < Screen.width; x += s) Gfx.Fill(new Rect(x, TopH, 1, Screen.height - TopH), c);
        for (float y = TopH + Mathf.Repeat(o.y - TopH, s); y < Screen.height; y += s) Gfx.Fill(new Rect(0, y, Screen.width, 1), c);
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
        if (r.xMax < -80 || r.x > Screen.width + 80 || r.yMax < 0 || r.y > Screen.height) return;
        bool can = u.Unlocked && !u.Maxed && market.Coins >= u.Price;
        var edge = u.Maxed ? Green : !u.Unlocked ? (lit ? Dim : Grey) : can ? Gold : Dim;
        Gfx.Fill(r, u.Maxed ? new Color(0.12f, 0.2f, 0.13f) : u.Unlocked ? new Color(0.17f, 0.155f, 0.12f) : new Color(0.1f, 0.105f, 0.12f));
        if (can) Gfx.Fill(r, new Color(1f, 0.8f, 0.35f, 0.08f + 0.05f * Mathf.Sin(Time.unscaledTime * 4f)));
        Gfx.Frame(r, edge, Mathf.Max(1f, (hover ? 4f : 2f) * zoom));
        float s = 46f * zoom;
        var ir = new Rect(r.center.x - s * 0.5f, r.y + 7f * zoom, s, s);
        var prev = GUI.color;
        GUI.color = u.Unlocked ? Color.white : new Color(0.38f, 0.4f, 0.45f, 0.9f);
        GUI.DrawTexture(ir, u.icon);
        GUI.color = prev;
        if (!u.Unlocked) { float l = 24f * zoom; GUI.DrawTexture(new Rect(ir.xMax - l * 0.6f, ir.yMax - l * 0.8f, l, l), ToolIcons.Lock); }
        if (zoom < 0.5f) return;
        center.fontSize = Mathf.RoundToInt(12 * zoom);
        string line = u == ups.Hub ? "" : u.Maxed ? (u.max == 1 ? "<color=#9fe09f>открыто</color>" : "<color=#9fe09f>максимум</color>")
            : $"<color={(!u.Unlocked ? "#8a8d95" : can ? "#ffd860" : "#c08a70")}><b>{u.Price}</b></color>";
        var pr = new Rect(r.x, r.yMax - 25f * zoom, r.width, 22f * zoom);
        GUI.Label(pr, line, center);
        if (!u.Maxed && u != ups.Hub)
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
        Gfx.Fill(new Rect(0, 0, Screen.width, TopH), new Color(0.085f, 0.09f, 0.11f, 1f));
        Gfx.Fill(new Rect(0, TopH - 1, Screen.width, 1), new Color(1f, 0.8f, 0.35f, 0.5f));
        GUI.Label(new Rect(16, 8, 200, 26), "Улучшения", title);
        GUI.DrawTexture(new Rect(150, 8, 24, 24), ToolIcons.Coin);
        GUI.Label(new Rect(178, 8, 200, 26), $"<color=#ffd860>{market.Coins}</color>", title);
        if (GUI.Button(new Rect(Screen.width - 116, 8, 104, 26), "Закрыть (U)")) Close();

        var all = Market.Milestones;
        float x0 = 40f, x1 = Screen.width - 130f, y = 50f, step = (x1 - x0) / all.Length;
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
            float w = Mathf.Min(step - 8f, 220f), lx = Mathf.Min(x - w * 0.5f, Screen.width - w - 4f);
            GUI.Label(new Rect(lx, y + 22, w, 50), $"<b><color={(done ? "#9fe09f" : "#eeeeea")}>{m.name}</color></b>  <color=#ffd860>{m.spent}</color>\n<color=#9a9da5><size=11>{m.text}</size></color>", center);
        }
    }

    // ------------------------------------------------------------ popup
    void DrawPopup(Upgrade u)
    {
        string s = $"<b><size=15>{u.name}</size></b>" + (u.max > 1 ? $"   <color=#aaa>уровень {u.level} из {u.max}</color>" : "") + $"\n{u.text}";
        if (u.effect != null) s += u.Maxed ? $"\nСейчас: <b>{u.effect(u.level)}</b>" : $"\nСейчас: <b>{u.effect(u.level)}</b> → <color=#9fe09f><b>{u.effect(u.level + 1)}</b></color>";
        if (u != ups.Hub && !u.Maxed)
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
        if (r.xMax > Screen.width - 4) r.x = n.x - W - 10;
        r.y = Mathf.Clamp(r.y, TopH + 4, Mathf.Max(TopH + 4, Screen.height - r.height - 4));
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
