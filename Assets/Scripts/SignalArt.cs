using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

// How sensors, logic and signal wires look, and the panel of a device.
public partial class SignalSystem
{
    static readonly Color Case = new Color(0.40f, 0.41f, 0.44f), Rim = new Color(0.17f, 0.18f, 0.21f), Gold = new Color(0.86f, 0.68f, 0.26f), Copper = new Color(0.72f, 0.45f, 0.30f);
    public static readonly Color OnCol = new Color(0.36f, 1f, 0.45f), OffCol = new Color(0.62f, 0.30f, 0.28f);
    static readonly Color Panels = new Color(0.08f, 0.08f, 0.1f, 0.94f), Edge = new Color(1f, 0.8f, 0.35f, 0.7f);

    public static void DrawAt(Vector2Int pos, DeviceKind kind, bool lit, float alpha = 1f)
    {
        var r = Gfx.CubeRect(pos.x, pos.y, Side);
        if (r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height) return;
        Color A(Color c) => new Color(c.r, c.g, c.b, c.a * alpha);
        float t = Mathf.Max(1f, r.width * 0.07f);
        Gfx.Fill(r, A(Rim));
        Gfx.Fill(new Rect(r.x + t, r.y + t, r.width - 2 * t, r.height - 2 * t), A(Case));
        Gfx.Fill(new Rect(r.x + t, r.y + t, r.width - 2 * t, t), A(Golden(kind) ? Gold : Copper));
        var was = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        float i = r.width * 0.15f;
        GUI.DrawTexture(new Rect(r.x + i, r.y + i * 1.25f, r.width - 2 * i, r.height - 2 * i), ToolIcons.Devices[(int)kind]);
        GUI.color = was;
        float led = Mathf.Max(2f, r.width * 0.2f);
        if (lit) Gfx.Fill(new Rect(r.xMax - led * 1.35f, r.y - led * 0.05f, led * 1.4f, led * 1.4f), A(new Color(OnCol.r, OnCol.g, OnCol.b, 0.35f)));
        Gfx.Fill(new Rect(r.xMax - led * 1.15f, r.y + led * 0.15f, led, led), A(lit ? OnCol : OffCol));
    }

    static bool Wants(object o, Device d) => o is Device x && x == d;

    /// `open`: the section of the menu is open, everything about wires is shown.
    public void Draw(Device hover, bool open)
    {
        if (Event.current.type != EventType.Repaint) return;
        foreach (var d in List) DrawAt(d.pos, d.kind, d.value > 0f);
        foreach (var l in Links)
        {
            bool mine = l.from == Selected || Wants(l.target, Selected) || l.from == hover || Wants(l.target, hover);
            if (open || mine) DrawFlow(l);
        }
        foreach (var d in List) if (d.Senses && (open || d == Selected || d == hover)) DrawEye(d, d == Selected || d == hover ? 1f : 0.45f);
        foreach (var d in new[] { hover, Selected }) if (d != null) Gfx.Frame(Gfx.CubeRect(d.pos.x, d.pos.y, Side), new Color(1f, 0.8f, 0.35f, 0.9f), 2f);
        if (Aiming != null) DrawAiming();
    }

    /// Beads that run along a wire the way its signal goes; a dead one shows arrows that stand.
    static void DrawFlow(Link l)
    {
        bool on = l.from.value > 0f;
        float len = Vector2.Distance(l.from.Center, l.to), step = 10f / Mathf.Max(10f, len), phase = on ? Mathf.Repeat(Time.unscaledTime * 14f / Mathf.Max(10f, len), step) : step * 0.5f;
        float s = Mathf.Max(3f, Gfx.Ppc * 0.8f);
        for (float t = phase; t < 1f; t += step)
        {
            var g = Gfx.ToGui(PowerSystem.At(l.from.Center, l.to, t));
            Gfx.Fill(new Rect(g.x - s * 0.5f, g.y - s * 0.5f, s, s), on ? OnCol : OffCol);
        }
        if (l.target is Device) return;
        var e = Gfx.ToGui(l.to);
        Gfx.Frame(new Rect(e.x - s, e.y - s, 2f * s, 2f * s), l.off ? new Color(1f, 0.55f, 0.25f) : OnCol, 2f);
    }

    static void DrawEye(Device d, float alpha)
    {
        int n = d.kind == DeviceKind.Matter ? d.set.side : 1;
        var q = d.Eye - Vector2Int.one * (n / 2);
        var col = new Color(0.45f, 0.8f, 1f, alpha);
        if (d.kind != DeviceKind.Gauge || d.seen == null) Gfx.Frame(Gfx.CubeRect(q.x, q.y, n), col, 2f);
        Vector2 a = d.Center, b = ((Vector2)d.Eye + Vector2.one * 0.5f) * Cube;
        int dots = Mathf.CeilToInt(Vector2.Distance(a, b) / 2.5f);
        for (int i = 1; i <= dots; i++)
        {
            var g = Gfx.ToGui(Vector2.Lerp(a, b, i / (float)(dots + 1)));
            Gfx.Fill(new Rect(g.x - 1.5f, g.y - 1.5f, 3f, 3f), col);
        }
    }

    void DrawAiming()
    {
        var c = Gfx.ToGui(Aiming.Center);
        float r = EyeReach * Cube * Gfx.Ppc;
        for (int i = 0; i < 64; i++)
        {
            float a = i * Mathf.PI / 32f;
            Gfx.Fill(new Rect(c.x + Mathf.Cos(a) * r - 1.5f, c.y + Mathf.Sin(a) * r - 1.5f, 3f, 3f), new Color(0.45f, 0.8f, 1f, 0.7f));
        }
        var world = Gfx.Cam + new Vector2(Event.current.mousePosition.x, Screen.height - Event.current.mousePosition.y) / Gfx.Ppc;
        var q = BuildUI.CubeAt(world);
        int n = Aiming.kind == DeviceKind.Matter ? Aiming.set.side : 1;
        Gfx.Frame(Gfx.CubeRect(q.x - n / 2, q.y - n / 2, n), Reaches(Aiming, q) ? new Color(0.45f, 0.8f, 1f) : new Color(1f, 0.3f, 0.25f), 2f);
    }

    /// Wires in view, behind everything; `bright`: shown over it.
    public void ToBack(List<BackLine> into, Rect view, bool bright)
    {
        foreach (var l in Links)
        {
            var a = l.from.Center;
            float sag = PowerSystem.Sag(a, l.to);
            var r = Rect.MinMaxRect(Mathf.Min(a.x, l.to.x), Mathf.Min(a.y, l.to.y) - sag, Mathf.Max(a.x, l.to.x) + 0.1f, Mathf.Max(a.y, l.to.y) + 0.1f);
            if (!view.Overlaps(r)) continue;
            var c = l.from.value > 0f ? new Color(0.30f, 0.72f, 0.38f) : new Color(0.46f, 0.27f, 0.26f);
            c.a = bright ? 1f : 0.7f;
            into.Add(new BackLine(a, l.to, 0.3f, c, 3, sag));
        }
    }

    // ------------------------------------------------------------ the panel
    public Rect Panel;
    /// The keyboard writes into a field of the panel.
    public bool Typing => Selected != null && focus != null && focus.StartsWith(Field);
    const string Field = "signal:";
    string focus, typed;
    float panelH = 200f, y;
    Rect p;
    Device shown;
    bool dropFocus;
    GUIStyle field, button;

    public void StopTyping() => dropFocus = true;

    /// The number over a device in the info mode: what a sensor reads, what the others give.
    public static string Shows(Device d) => !d.Senses ? Num(d.value) : !d.known ? "?" : d.kind == DeviceKind.Heat ? $"{d.read:0} °C" : Num(d.read);
    static string Num(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    static string About(Device d) => d.kind switch
    {
        DeviceKind.Lever => "Включается кликом прямо в мире.",
        DeviceKind.Heat => "Температура в одной точке, до 16 кубов от датчика: стенка, жидкость или воздух.",
        DeviceKind.Matter => "Есть ли в точке отмеченное ниже: вода, пар, зола, что угодно. Считает кубы.",
        DeviceKind.Gauge => "Читает, что внутри механизма или как он работает.",
        DeviceKind.Not => "Даёт сигнал, пока на входе его нет.",
        DeviceKind.Siren => "Пока есть сигнал, пишет в журнал справа внизу.",
        DeviceKind.Logic => "Сводит любое число входов в один сигнал.",
        DeviceKind.Compare => "Сравнивает вход A со входом B или с числом.",
        DeviceKind.Math => "Считает: вход A и вход B или число.",
        DeviceKind.Memory => "Сигнал на A включает и запоминает, сигнал на B сбрасывает.",
        _ => "Работает со временем сигнала.",
    };

    /// For the card under the cursor.
    public string About(Device d, string good, string grey) =>
        $"<b><size=14>{NameOf(d.kind)}</size></b>\n" + (d.kind == DeviceKind.Siren ? d.value > 0f ? "Тревога" : "Тихо" : (d.kind == DeviceKind.Logic ? d.set.mode == 0 ? "И, все сразу. " : d.set.mode == 1 ? "ИЛИ, хоть один. " : "Нечётное число. " : "") + (d.value != 0f ? $"Даёт сигнал {Num(d.value)}" : "Сигнала нет"))
        + (d.kind == DeviceKind.Heat && d.known ? $"\nВ точке {d.read:0} °C" : d.kind == DeviceKind.Matter && d.known ? $"\nНашёл {d.read:0} куб." : d.kind == DeviceKind.Gauge && d.seen != null ? $"\n{NameOf(d.seen)}: {Readings(d.seen)[Mathf.Min(d.set.mode, Readings(d.seen).Length - 1)]} {Num(d.read)}" : "")
        + $"\n<color={grey}>{(d.kind == DeviceKind.Lever ? "Клик — переключить" : "Клик — настройки")}</color>\n<color={good}>Можно разобрать (X)</color>";

    void Text(string s, float h = 18f) { GUI.Label(new Rect(p.x + 10, y, p.width - 20, h), s, style); y += h; }
    GUIStyle style;

    /// A row of buttons, one of them pressed.
    int Pick(int now, params string[] names)
    {
        float w = (p.width - 20 - 4 * (names.Length - 1)) / names.Length;
        for (int i = 0; i < names.Length; i++)
        {
            var was = GUI.backgroundColor;
            GUI.backgroundColor = i == now ? new Color(1f, 0.8f, 0.35f) : new Color(0.55f, 0.55f, 0.58f);
            if (GUI.Button(new Rect(p.x + 10 + i * (w + 4), y, w, 24), i == now ? $"<b>{names[i]}</b>" : $"<color=#ccc>{names[i]}</color>", button)) now = i;
            GUI.backgroundColor = was;
        }
        y += 28;
        return now;
    }

    float Number(string name, float v, float step, float min, float max, string unit)
    {
        GUI.Label(new Rect(p.x + 10, y + 3, 170, 20), name, style);
        float k = Event.current.shift ? 10f : 1f, x = p.x + 186;
        if (GUI.Button(new Rect(x, y, 28, 22), "−")) { v -= step * k; typed = null; }
        string id = Field + name;
        GUI.SetNextControlName(id);
        string shows = focus == id && typed != null ? typed : Num(v), t = GUI.TextField(new Rect(x + 32, y, 84, 22), shows, 8, field);
        if (t != shows)
        {
            typed = t;
            if (float.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float n)) v = n;
        }
        if (GUI.Button(new Rect(x + 120, y, 28, 22), "+")) { v += step * k; typed = null; }
        GUI.Label(new Rect(x + 154, y + 3, 60, 20), unit, style);
        y += 26;
        return Mathf.Clamp(v, min, max);
    }

    bool Tick(bool on, string name)
    {
        on = GUI.Toggle(new Rect(p.x + 10, y, p.width - 20, 20), on, " " + name);
        y += 22;
        return on;
    }

    public void DrawPanel(GUIStyle title, GUIStyle small, Color[] matColors)
    {
        string now = GUI.GetNameOfFocusedControl();
        if (now != focus) { focus = now; typed = null; }
        var d = Selected;
        if (dropFocus || shown != d) { if (Typing || dropFocus) GUI.FocusControl(null); dropFocus = false; shown = d; typed = null; }
        if (d == null || Aiming != null) { Panel = Rect.zero; return; }
        style = small;
        field ??= new GUIStyle(GUI.skin.textField) { fontSize = 13, alignment = TextAnchor.MiddleLeft };
        button ??= new GUIStyle(GUI.skin.button) { fontSize = 12, richText = true, padding = new RectOffset(2, 2, 2, 2) };
        float W = d.kind == DeviceKind.Matter ? Ui.H < 760f ? Mathf.Min(1020f, Ui.W - 16f) : 580f : 420f;
        var anchor = Ui.ToUi(d.Center + new Vector2(0, Side * Cube * 0.5f));
        p = Ui.Clamp(new Rect(anchor.x - W * 0.5f, anchor.y - panelH - 10f, W, panelH));
        Panel = p;
        Gfx.Fill(p, Panels);
        Gfx.Frame(p, Edge);
        string gives = d.kind == DeviceKind.Siren ? d.value > 0f ? "<color=#ff8a70>тревога</color>" : "тихо" : d.value > 0f ? $"<color=#6bff7c>даёт {Num(d.value)}</color>" : d.value < 0f ? $"даёт {Num(d.value)}" : "<color=#d08a84>сигнала нет</color>";
        GUI.Label(new Rect(p.x + 10, p.y + 6, p.width - 20, 22), $"<b>{NameOf(d.kind)}</b> · {gives}", title);
        y = p.y + 32;
        string about = About(d);
        Text($"<color=#aaa>{about}</color>", about.Length * 7f > W ? 32f : 20f);
        Settings(d, d.set, matColors);
        Wires(d);
        y += 6;
        float x = p.x + 10;
        if (d.Gives && GUI.Button(new Rect(x, y, 130, 26), "Провести провод")) StartWire(d);
        if (d.Gives) x += 136;
        if (d.Senses && GUI.Button(new Rect(x, y, 130, 26), "Навести на точку")) Aiming = d;
        if (GUI.Button(new Rect(p.xMax - 110, y, 100, 26), "Закрыть")) Selected = null;
        panelH = y + 34 - p.y;
    }

    /// Takes up the tool for wires with one end at the device (BuildUI).
    public System.Action<Device> StartWire = _ => { };

    void Settings(Device d, Setup s, Color[] matColors)
    {
        switch (d.kind)
        {
            case DeviceKind.Lever:
                int was = s.mode;
                s.mode = Pick(s.mode, "Переключатель", "Кнопка: на секунду");
                if (was != s.mode) s.on = false;
                if (Pick(s.on ? 0 : 1, "Включён", "Выключен") is int k && (k == 0) != s.on) { s.on = k == 0; d.since = 0f; }
                break;
            case DeviceKind.Heat:
                Text(d.known ? $"Сейчас в точке: <b>{d.read:0} °C</b>" : "Сейчас в точке: ещё не измерено");
                Marks(s, 1f, -50f, 5000f, "°C");
                break;
            case DeviceKind.Matter:
                Text(d.known ? $"Сейчас нашёл: <b>{d.read:0}</b> из {s.side * s.side} куб." : "Ещё не смотрел");
                s.side = Pick(s.side / 2, "1 куб", "3×3 куба", "5×5 кубов") * 2 + 1;
                Marks(s, 1f, 0f, 25f, "куб.");
                ValveSystem.FuelButton(new Rect(p.xMax - 266, y, 120, 18), ref s.mask, ValveSystem.Listed);
                y = valves.Group("Сыпучие", ValveSystem.Loose, ref s.mask, p, y, style, matColors);
                y = valves.Group("Жидкие", ValveSystem.Liquids, ref s.mask, p, y, style, matColors);
                y = valves.Group("Газообразные", ValveSystem.Gases, ref s.mask, p, y, style, matColors);
                s.solid = Tick(s.solid, "Твёрдые блоки: стены, порода, балка заслонки");
                break;
            case DeviceKind.Gauge:
            {
                var names = Readings(d.seen);
                if (names.Length == 0) { Text("<color=#ff7a6a>Смотрит в пустоту: наведите на механизм</color>"); break; }
                s.mode = Mathf.Clamp(s.mode, 0, names.Length - 1);
                Text($"{NameOf(d.seen)}, сейчас {names[s.mode]}: <b>{Num(d.read)}</b>");
                for (int from = 0; from < names.Length && names.Length > 1; from += 3)
                {
                    int pick = Pick(s.mode - from, new System.ArraySegment<string>(names, from, Mathf.Min(3, names.Length - from)).ToArray());
                    if (pick != s.mode - from) { Look(d, d.seen, from + pick); break; }
                }
                if (s.mode == 1 && d.seen is Machine m && m.kind == MachineKind.Storage)
                {
                    int at = System.Array.IndexOf(MachineSystem.StorageItems, s.item), n = MachineSystem.StorageItems.Length;
                    if (GUI.Button(new Rect(p.x + 10, y, 28, 22), "◄")) at = at < 0 ? n - 1 : at - 1;
                    GUI.Label(new Rect(p.x + 46, y + 3, 240, 20), "Считать: " + (at < 0 ? "всё подряд" : MaterialDB.Names[MachineSystem.StorageItems[at]]), style);
                    if (GUI.Button(new Rect(p.x + 290, y, 28, 22), "►")) at = at == n - 1 ? -1 : at + 1;
                    s.item = at < 0 ? 0 : MachineSystem.StorageItems[at];
                    y += 28;
                }
                Marks(s, names[s.mode].EndsWith(", А") ? 0.1f : 1f, 0f, 100000f, "");
                break;
            }
            case DeviceKind.Siren:
                GUI.SetNextControlName(Field + "text");
                s.text = GUI.TextField(new Rect(p.x + 10, y, p.width - 20, 24), s.text ?? "", 80, field);
                y += 30;
                s.mode = Pick(s.mode, "Срочно, со звуком", "Важно", "К сведению");
                break;
            case DeviceKind.Logic:
                s.mode = Pick(s.mode, "И: все сразу", "ИЛИ: хоть один", "Нечётное число");
                break;
            case DeviceKind.Compare:
                s.mode = Pick(s.mode, "A > B", "A < B", "A = B", "A ≠ B");
                Text($"A = <b>{(d.inA > 0 ? Num(d.a) : "нет провода")}</b>,  B = <b>{(d.inB > 0 ? Num(d.b) : Num(s.at) + " (число)")}</b>");
                if (d.inB == 0) s.at = Number("B, пока нет провода", s.at, 1f, -100000f, 100000f, "");
                s.gap = Number(s.mode < 2 ? "Запас до выключения" : "Считать равными до", s.gap, 1f, 0f, 100000f, "");
                s.number = Tick(s.number, "Давать не 1, а само число A");
                break;
            case DeviceKind.Math:
                s.mode = Pick(s.mode, "A + B", "A − B", "A × B", "A ÷ B", "меньшее", "большее");
                Text($"A = <b>{(d.inA > 0 ? Num(d.a) : "нет провода")}</b>,  B = <b>{(d.inB > 0 ? Num(d.b) : Num(s.at) + " (число)")}</b>");
                if (d.inB == 0) s.at = Number("B, пока нет провода", s.at, 1f, -100000f, 100000f, "");
                break;
            case DeviceKind.Memory:
                if (Pick(d.on ? 0 : 1, "Помнит сигнал", "Пусто") is int j) d.on = j == 0;
                break;
            case DeviceKind.Timer:
                was = s.mode;
                s.mode = Pick(s.mode, "Задержка", "Держать", "Мигать");
                if (was != s.mode) d.since = 0f;
                Text(s.mode == 0 ? "Включается, когда сигнал продержался столько" : s.mode == 1 ? "Сигнал пропал — держит ещё столько" : "Даёт сигнал и молчит по очереди; без провода — всегда");
                s.at = Number(s.mode == 2 ? "Сигнал" : "Время", s.at, 1f, 0.1f, 3600f, "с");
                if (s.mode == 2) s.gap = Number("Тишина", s.gap, 1f, 0.1f, 3600f, "с");
                break;
        }
    }

    /// Where a sensor switches.
    void Marks(Setup s, float step, float min, float max, string unit)
    {
        s.less = Pick(s.less ? 1 : 0, "Не меньше порога", "Меньше порога") == 1;
        s.at = Number("Порог", s.at, step, min, max, unit);
        s.gap = Number("Запас до выключения", s.gap, step, 0f, max, unit);
        Text(s.less ? $"<color=#aaa>Включится ниже {Num(s.at)}, выключится от {Num(s.at + s.gap)}</color>" : $"<color=#aaa>Включится от {Num(s.at)}, выключится ниже {Num(s.at - s.gap)}</color>");
        s.number = Tick(s.number, "Давать не 1, а само число (для компаратора)");
    }

    void Wires(Device d)
    {
        Link drop = null;
        foreach (var l in Links)
        {
            if (l.from != d && l.target != d) continue;
            bool goes = l.from == d;
            string s = goes ? $"→ {NameOf(l.target)}" : $"{(d.TwoInputs ? l.port == 0 ? "A " : "B " : "")}← {NameOf(l.from.kind)}: {Num(l.from.value)}";
            GUI.Label(new Rect(p.x + 10, y + 3, 190, 20), s, style);
            var mid = new Rect(p.x + 200, y, 130, 22);
            if (goes && !(l.target is Device) && GUI.Button(mid, "сигнал " + Verb(l.target, l.off), button)) l.off = !l.off;
            if (!goes && d.TwoInputs && GUI.Button(mid, l.port == 0 ? "на вход B" : "на вход A", button)) l.port = 1 - l.port;
            if (GUI.Button(new Rect(p.xMax - 80, y, 70, 22), "Убрать")) drop = l;
            y += 24;
        }
        if (drop == null) return;
        Disconnect(drop);
        machines.Refund(d.Center, Mat.CopperIngot, WirePrice(drop.from.Center, drop.to));
    }

    public Link LinkAt(Vector2 world)
    {
        float least = Mathf.Max(1.2f, 5f / Gfx.Ppc);
        Link best = null;
        foreach (var l in Links)
        {
            var q = l.from.Center;
            for (int i = 1; i <= 16; i++)
            {
                var n = PowerSystem.At(l.from.Center, l.to, i / 16f);
                float t = Mathf.Clamp01(Vector2.Dot(world - q, n - q) / Mathf.Max(1e-3f, (n - q).sqrMagnitude)), far = Vector2.Distance(world, Vector2.Lerp(q, n, t));
                if (far < least) { least = far; best = l; }
                q = n;
            }
        }
        return best;
    }
}
