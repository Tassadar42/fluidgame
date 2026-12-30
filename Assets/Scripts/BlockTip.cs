using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// The card of what is under the cursor: name, temperature, what the player can do with it (and the key for it), at what
/// heat it melts or catches fire. It appears when the mouse has rested on something for a moment, goes along while the
/// mouse stays on the same thing, and keeps clear of the cursor, of the tool's spot and of the panels.
public class BlockTip
{
    const float Delay = 0.5f;      // seconds of rest before it appears
    const float Settle = 0.2f;     // seconds a thing has to stay under the cursor: goods on a belt and drops only pass by
    const float HookDelay = 0.1f;  // both of them with the hook: what it would take is wanted at once
    const float Linger = 0.4f;     // seconds it stays when the thing went away by itself
    const float Refresh = 0.25f;   // seconds between updates of the text: a flickering number cannot be read
    const float Slack = 3f;        // pixels: a hand is never quite still
    const float MaxW = 290f, OffX = 60f, OffY = 44f, Margin = 6f;

    readonly FluidSim sim;
    readonly PlayerTools tools;
    readonly DrillSystem drills;
    public Springs Springs;
    /// Screen areas it must not cover, filled in before every Draw.
    public readonly List<Rect> Avoid = new List<Rect>();

    /// What the cursor is on. Two of them are the same thing if everything but the temperature is equal.
    struct Target
    {
        public int mat, flags;     // flags: FluidSim.Probe*
        public object owner;       // machine, drill, valve or wheel
        public bool goods;         // a cube drawn in a storage, the owner
        public float temp, charred;
        public float power, neutrons, used;     // a cube of fuel (FissionK)
        const int Kind = FluidSim.ProbeBuilt | FluidSim.ProbeBelt | FluidSim.ProbeTrough | FluidSim.ProbeRich;
        public bool Same(Target o) => mat == o.mat && owner == o.owner && goods == o.goods && (flags & Kind) == (o.flags & Kind);
        public bool Is(int flag) => (flags & flag) != 0;
    }

    Target under, shown;
    float underSince, restSince, lastSeen, textAt;
    Vector2 restGui, restWorld, seenGui, seenWorld, gui;
    GUIStyle style;

    /// The text on the screen, null while hidden.
    public string Text { get; private set; }

    public BlockTip(FluidSim sim, PlayerTools tools, DrillSystem drills) { this.sim = sim; this.tools = tools; this.drills = drills; }

    public void Hide() { Text = null; restSince = Time.time; }

    /// Every frame. allowed: the mouse is over the world and not busy with something.
    public void Update(Vector2 world, Vector2 mouseGui, float ppc, bool allowed)
    {
        gui = mouseGui;
        float now = Time.time;
        bool Moved(Vector2 g, Vector2 w) => (g - gui).magnitude > Slack || (w - world).magnitude * ppc > Slack;    // the camera moves too
        if (Moved(restGui, restWorld)) { restGui = gui; restWorld = world; restSince = now; }
        if (!allowed) { Hide(); return; }

        var t = Look(world);
        if (!t.Same(under)) underSince = now;
        under = t;
        bool hook = tools.Current == PlayerTools.Tool.Grab;
        // the answer about the cube comes a few frames late: until then it tells of where the mouse was
        bool settled = t.mat != 0 && now - underSince >= (hook ? HookDelay : Settle) && (sim.ProbeAt - world).magnitude * ppc <= Slack;
        if (Text == null)
        {
            if (settled && now - restSince >= (hook ? HookDelay : Delay)) Show(t, world);
        }
        else if (t.Same(shown))
        {
            lastSeen = now; seenGui = gui; seenWorld = world;
            if (now - textAt >= Refresh) Show(t, world);
        }
        else if (Moved(seenGui, seenWorld)) Hide();
        else if (settled) Show(t, world);
        else if (now - lastSeen > Linger) Hide();
    }

    void Show(Target t, Vector2 world)
    {
        shown = t;
        textAt = lastSeen = Time.time;
        seenGui = gui; seenWorld = world;
        Text = Describe(t);
    }

    // ------------------------------------------------------------ what is there
    Target Look(Vector2 world)
    {
        var d = sim.ProbeData;
        // what is hidden deep in the ground stays unknown; a building site has a card of its own
        if (d[0] < 0 || d[5] < FluidSim.SeenLeast || tools.Sites.At(world) != null) return default;
        int cube = (int)d[0], part = (int)d[6];
        var t = new Target { mat = cube != 0 ? cube : part, flags = cube != 0 ? (int)d[4] & 255 : 0, charred = cube != 0 ? ((int)d[4] >> 8 & 255) / 255f : 0f, temp = d[7] };
        if (cube != 0 && sim.MatTable[cube].fission > 0f) { t.neutrons = d[8]; t.power = d[9]; t.used = d[10]; }
        if (tools.Signals.At(world) is SignalSystem.Device box) return new Target { mat = Mat.Stone, owner = box, temp = d[7] };
        if (tools.Dosers.At(world) is DoserSystem.Doser dose) return new Target { mat = Mat.Copper, owner = dose, temp = d[7] };
        var w = sim.Wheels.List.Find(x => OnWheel(x, world));
        w ??= tools.Net.DynamoAt(world);
        if (w != null) return new Target { mat = w.mat, owner = w, temp = w.MaxTemp };
        var lamp = cube == 0 && part == 0 ? tools.Lamps.At(world) : null;
        if (lamp != null) return new Target { mat = lamp.mat, owner = lamp, temp = d[7] };
        var pole = cube == 0 && part == 0 ? tools.Net.PoleAt(world) : null;
        if (pole != null) return new Target { mat = Mat.Wood, owner = pole, temp = d[7] };
        // they are drawn over the ground they stand in; with a tool in hand the ground is what matters
        bool device = cube == 0 || (!t.Is(FluidSim.ProbeBuilt) && tools.Current == PlayerTools.Tool.None);
        var pump = device ? tools.Pipes.PumpAt(world) : null;
        if (pump != null) return new Target { mat = Mat.Metal, owner = pump, temp = d[7] };
        var tap = device ? tools.Pipes.TapAt(world) : null;
        if (tap != null) return new Target { mat = Mat.Copper, owner = tap, temp = d[7] };
        var tube = cube == 0 && part == 0 && tools.Machines.At(world) == null ? tools.Tubes.At(world) : null;
        if (tube != null) return new Target { mat = tube.mat, owner = tube, temp = d[7] };
        var pipe = cube == 0 && part == 0 && tools.Machines.At(world) == null ? tools.Pipes.At(world) : null;
        if (pipe != null) return new Target { mat = pipe.mat, owner = pipe, temp = d[7] };
        var wire = cube == 0 && part == 0 ? tools.Net.WireAt(world) : null;
        if (wire != null) return new Target { mat = wire.mat, owner = wire, temp = d[7] };
        if (cube == 0 && part == 0 && tools.Signals.LinkAt(world) is SignalSystem.Link link) return new Target { mat = Mat.Copper, owner = link, temp = d[7] };
        // goods and liquids inside of a machine or on it are themselves
        if (part != 0 || (cube != 0 && (!t.Is(FluidSim.ProbeBuilt) || MaterialDB.IsPowder(cube)))) return t;
        var m = tools.Machines.At(world);
        var r = m == null ? drills.At(world) : null;
        var v = m == null && r == null ? tools.Valves.At(world) : null;
        t.owner = (object)m ?? (object)r ?? v;
        if (t.owner == null) return t;
        int goods = tools.Machines.GoodsAt(m, world);
        if (goods != 0) return new Target { mat = goods, owner = m, goods = true };
        t.mat = m != null ? m.mat : r != null ? r.mat : v.mat;
        t.flags &= FluidSim.ProbeBurning;
        return t;
    }

    static bool OnWheel(WheelSystem.Wheel w, Vector2 p)
    {
        var d = p - w.center;
        float r = d.magnitude;
        if (r < w.hub || r > w.radius) return r < w.hub;
        for (int b = 0; b < w.blades; b++)
        {
            float a = w.angle + b * Mathf.PI * 2f / w.blades;
            var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            if (Vector2.Dot(d, dir) > 0f && Mathf.Abs(d.x * dir.y - d.y * dir.x) < w.halfThick + 0.6f) return true;
        }
        return false;
    }

    // ------------------------------------------------------------ what to say about it
    const string Good = "#9fe08a", Bad = "#ffc060", Grey = "#aaa";

    /// What only gets faster from current.
    static string Boost(IPowered u, BuildCatalog.Option o) => u.Wants <= 0f || u.Power < PowerSystem.Dead
        ? $"С током ×{o.boost:0.#}, нужно {PowerSystem.Watts(o.watts)}" : $"Ток: {PowerSystem.Watts(u.Wants * u.Power)} из {PowerSystem.Watts(o.watts)}, скорость ×{o.Rate(u.Power):0.#}";

    /// The voltage of its net is not the one it is made for.
    string Wrong(IPowered u) => tools.Net.WrongLevel(u) is string s ? $"\n<color={Bad}>{s}</color>" : "";

    /// What a signal has to say to a thing.
    string Signal(object o) => tools.Signals.Told(o) is bool goes ? $"\n<color={(goes ? Good : Bad)}>{(o is Machine m && m.gate != null || o is ValveSystem.Valve || o is PipeSystem.Tap ? goes ? "Открыто сигналом" : "Закрыто сигналом" : goes ? "Сигнал разрешает работу" : "Остановлено сигналом")}</color>" : "";

    float lastPower = -1f, lastPowerAt, growth;

    /// What goes on in fuel: how hard it works, whether that grows, how much of it is left.
    string Reaction(Target t)
    {
        // the text is made anew twice a second or so: from one time to the next
        float dt = Time.time - lastPowerAt;
        if (dt > 3f || lastPower <= 0f) growth = 0f;
        else if (dt > 0.05f) growth = Mathf.Log(Mathf.Max(t.power, 1e-6f) / lastPower) / dt;
        if (dt > 0.05f) { lastPower = Mathf.Max(t.power, 1e-6f); lastPowerAt = Time.time; }
        string goes = growth > 0.01f ? "<color=#ffb060>разгорается</color>" : growth < -0.01f ? "затухает" : t.power > Quiet ? $"<color={Good}>держится ровно</color>" : "молчит: нейтроны улетают быстрее, чем рождаются";
        return (t.power > Quiet ? $"\n<color=#ffd070>Реакция: греет как {t.power * FluidSim.FissionHeat / CoalPower:0.0} куба горящего угля</color>, {goes}" : $"\n<color=#ccc>Реакция {goes}</color>")
            + $"\n<color=#ccc>Выгорело: {t.used * 100f:0} %</color>";
    }
    const float Quiet = 0.02f;                  // FISSION_QUIET
    float CoalPower => sim.MatTable[Mat.CoalLump].burnPower;

    string Describe(Target t)
    {
        if (t.owner is DoserSystem.Doser dose) return tools.Dosers.About(dose, Good, Grey);
        if (t.owner is SignalSystem.Device box) return tools.Signals.About(box, Good, Grey);
        if (t.owner is SignalSystem.Link link) return $"<b><size=14>Сигнальный провод</size></b>\n{SignalSystem.NameOf(link.from)} → {SignalSystem.NameOf(link.target)}: {(link.from.value > 0f ? "сигнал есть" : "сигнала нет")}\n<color={Good}>Можно разобрать (X)</color>";
        if (t.owner is LampSystem.Lamp l)
            return $"<b><size=14>Лампа {l.Fuel.on}</size></b>\n{(l.left > 0f ? "Горит, " + l.Left : "Погасла")}\n<color=#ccc>Светит на {l.Fuel.reach:0} куб., вокруг {t.temp:0}°C</color>\n<color={Good}>Можно разобрать (X)</color>{Signal(l)}";
        if (t.owner is PowerSystem.Pole { sw: not null } post) return $"<b><size=14>Выключатель</size></b>\n{tools.Net.About(post.sw)}\nСеть: {PowerSystem.About(tools.Net.NetOf(post))}\n<color={Good}>Клик — рычаг и предел. Можно разобрать (X)</color>{Signal(post.sw)}";
        if (t.owner is PowerSystem.Pole pole) return $"<b><size=14>Опора</size></b>\nСеть: {PowerSystem.About(tools.Net.NetOf(pole))}\n<color={Good}>Можно разобрать (X)</color>";
        if (t.owner is PowerSystem.Wire wire) return $"<b><size=14>Провод</size></b> <color={Grey}>· {MaterialDB.Names[wire.mat]}, {PowerSystem.Length(wire.from, wire.to):0} куб.</color>\n<color=#ffd070>{tools.Net.About(wire)}</color>\nСеть: {PowerSystem.About(wire.net)}\n<color={Good}>Можно разобрать (X)</color>";
        if (t.owner is Tube tube) return $"<b><size=14>Пневмотруба</size></b> <color={Grey}>· {MaterialDB.Names[tube.mat]}</color>\n{tools.Tubes.About(tube, tools.Net)}\n<color={Good}>Можно разобрать целиком (X)</color>";
        if (t.owner is PipeSystem.Pipe pipe) return $"<b><size=14>Труба</size></b> <color={Grey}>· {MaterialDB.Names[pipe.mat]}, {pipe.Len:0} куб.</color>\n{tools.Pipes.About(pipe)}\n<color={Good}>Можно разобрать (X)</color>";
        if (t.owner is PipeSystem.Tap tap) return $"<b><size=14>Вентиль</size></b>\n{tools.Pipes.About(tap)}\n<color={Good}>Можно разобрать (X)</color>{Signal(tap)}";
        if (t.owner is PipeSystem.Pump pu) return $"<b><size=14>Насос</size></b>\nПоднимает на {PipeSystem.Lift} куб.\n<color=#ffd070>Ток: {PowerSystem.Watts(pu.Wants * pu.Power)} из {PowerSystem.Watts(PipeSystem.PumpWatts)}</color>{Wrong(pu)}{(pu.busy ? "" : "\nПоднимать нечего")}\n<color={Good}>Можно разобрать (X)</color>{Signal(pu)}";
        var p = sim.MatTable[t.mat];
        string mat = MaterialDB.Names[t.mat];
        bool solid = MaterialDB.IsSolid(t.mat), rich = t.Is(FluidSim.ProbeRich);
        string made = t.goods ? null : t.owner is Machine m ? MachineSystem.NameOf(m.kind) : t.owner is DrillSystem.Drill rig ? rig.Name
            : t.owner is ValveSystem.Valve v ? (v.filter ? "Клапан с фильтром" : "Клапан") : t.owner is WheelSystem.Wheel big && big.Big ? "Большая турбина" : t.owner != null ? "Турбина"
            : t.Is(FluidSim.ProbeBelt) ? "Конвейер" : t.Is(FluidSim.ProbeTrough) ? "Жёлоб" : null;
        var sb = new StringBuilder();
        sb.Append("<b><size=14>").Append(made ?? mat).Append("</size></b>");
        if (made != null) sb.Append($" <color={Grey}>· {mat}</color>");
        else if (t.goods) sb.Append($" <color={Grey}>· в складе {((Machine)t.owner).stock[t.mat]}</color>");
        else if (rich) sb.Append($" <color={Grey}>· богатая жила</color>");
        else if (t.Is(FluidSim.ProbeBuilt) && !MaterialDB.IsPowder(t.mat)) sb.Append($" <color={Grey}>· постройка</color>");
        if (!t.goods) sb.Append($"\nТемпература: <b>{t.temp:0}°C</b>");
        if (t.Is(FluidSim.ProbeBurning)) sb.Append(" <color=#ff8040><b>горит</b></color>");
        if (t.charred > 0f) sb.Append($"\n<color=#ffd070>{(MaterialDB.Burns(p) ? "Обугливается" : "Обжигается")}: <b>{t.charred * 100f:0} %</b></color>");
        if (!t.goods && p.fission > 0f) sb.Append(Reaction(t));
        sb.Append('\n').Append(Action(t));

        var body = t.goods ? null : (t.owner as Machine)?.body ?? (t.owner as DrillSystem.Drill)?.body ?? (t.owner as ValveSystem.Valve)?.body;
        if (body != null && body.lost > 0) sb.Append($"\n<color={Bad}>Повреждение: {body.Loss * 100f:0} %, выдержит {Body.Spare * 100f:0} %. {(tools.CanRepair ? "Можно починить (B)" : "Починить можно после улучшения «Ремонт» (U)")}</color>");

        if (t.owner is WheelSystem.Wheel wh)
        {
            sb.Append($"\n<color=#ccc>{Mathf.Abs(wh.Rpm):0.0} об/мин</color>");
            if (wh.dynamo != 0) sb.Append($"\n<color=#ffd070>Динамо: {PowerSystem.Watts(wh.watts)} из {PowerSystem.Watts(wh.could)}</color>");
        }
        else if (t.owner is Machine ac && ac.kind == MachineKind.Accumulator) sb.Append($"\n<color=#ffd070>{tools.Machines.CellStatus(ac)}</color>");
        else if (t.owner is Machine tf && tf.trafo != null) sb.Append($"\n<color=#ffd070>{tools.Machines.TrafoStatus(tf)}</color>");
        else if (t.owner is Machine wm && wm.well != null) sb.Append($"\n<color=#ccc>{wm.well.depth:0} куб. вглубь. {wm.well.status}</color>\n<color=#ffd070>Ток: {PowerSystem.Watts(wm.Wants * wm.Power)} из {PowerSystem.Watts(wm.Price.watts)}</color>");
        else if (t.owner is Machine cm && cm.column != null) sb.Append($"\n<color=#ccc>{cm.column.status}</color>");
        else if (t.owner is Machine bm && bm.burner != null) sb.Append($"\n<color=#ccc>{bm.burner.status}</color>");
        else if (t.owner is Machine mm && mm.mirrors != null) sb.Append($"\n<color=#ccc>{tools.Machines.MirrorStatus(mm)}</color>");
        else if (t.owner is Machine km && km.cooler != null) sb.Append($"\n<color=#ccc>{tools.Machines.CoolerStatus(km)}\nХолодная сторона {km.cooler.cold:0} °C, горячая {km.cooler.hot:0} °C</color>");
        else if (t.owner is Machine dm && dm.drive != null) sb.Append($"\n<color=#ccc>{MachineSystem.DriveStatus(dm)}\n{MachineSystem.DriveLoadText(dm)}</color>\n<color={Good}>Можно тянуть мышью</color>");
        else if (t.owner is Machine gm && gm.gate != null) sb.Append($"\n<color=#ccc>{MachineSystem.GateStatus(gm)}</color>\n<color={Good}>Можно тянуть мышью</color>");
        else if (t.owner is Machine wt && wt.wind != null) sb.Append($"\n<color=#ccc>{tools.Machines.WindStatus(wt)}</color>\n<color=#ffd070>Отдаёт: {PowerSystem.Watts(wt.wind.watts)}</color>");
        else if (t.owner is Machine pm && pm.photo != null) sb.Append($"\n<color=#ccc>{tools.Machines.PhotoStatus(pm)}</color>\n<color=#ffd070>Отдаёт: {PowerSystem.Watts(pm.photo.watts)} из {pm.photo.could:0.0}</color>");
        else if (t.owner is Machine em && em.emitter != null) sb.Append($"\n<color=#ccc>{tools.Machines.EmitterStatus(em)}</color>");
        else if (t.owner is Machine kn && kn.knife != null) sb.Append($"\n<color=#ccc>{tools.Machines.KnifeStatus(kn)}</color>\n<color={Good}>Клик по ручке — {(kn.knife.on ? "выключить" : "включить")}</color>");
        else if (t.owner is Machine er && er.electrode != null) sb.Append($"\n<color=#ccc>{tools.Machines.ElectrodeStatus(er)}</color>");
        else if (t.owner is Machine bo && bo.Price.boost > 1f) sb.Append($"\n<color=#ffd070>{Boost(bo, bo.Price)}</color>");
        else if (t.owner is DrillSystem.Drill db && db.Price.boost > 1f) sb.Append($"\n<color=#ffd070>{Boost(db, db.Price)}</color>");
        else if (t.owner is DrillSystem.Drill dr && dr.Electric) sb.Append($"\n<color=#ffd070>Ток: {PowerSystem.Watts(dr.Wants * dr.Power)} из {PowerSystem.Watts(dr.Price.watts)}</color>");

        if (!t.goods && t.owner is IPowered eats) sb.Append(Wrong(eats));
        if (!t.goods && t.owner != null) sb.Append(Signal(t.owner));
        void Line(string s) => sb.Append($"\n<color=#ccc>{s}</color>");
        if (rich) Line("Богатую жилу нельзя расплавить: её берёт только бур");
        else
        {
            if (p.hotT < 1e8f) Line($"{(solid || MaterialDB.IsGrain(t.mat) ? "Плавится" : "Кипит")}: {p.hotT:0}°C → {MaterialDB.Names[p.hotTo]}");
            if (p.coldT > -1e8f) Line($"{(MaterialDB.IsLiquid(t.mat) ? "Застывает" : "Конденсируется")}: {p.coldT:0}°C → {MaterialDB.Names[p.coldTo]}");
            if (MaterialDB.Burns(p))
            {
                Line($"Загорается: {p.igniteT:0}°C, жар до {p.flameT:0}°C");
                if (p.ash > 0f) Line(MaterialDB.AshLine(p));
                if (p.charT > 0f) Line(MaterialDB.CharLine(p));
                if (solid && t.temp >= p.igniteT && !t.Is(FluidSim.ProbeBurning)) sb.Append($"\n<color={Bad}>Не горит: нет воздуха</color>");
            }
            else if (p.charT > 0f) Line(MaterialDB.FireLine(p));
            if (p.dryTo != 0) Line(MaterialDB.DryLine(p));
        }
        if (solid && !MaterialDB.IsPowder(t.mat)) Line($"Теплопроводность: {p.conductivity:0.##} ({BuildUI.Conductivity(p.conductivity)})");
        if (t.mat == Mat.Spring && Springs?.At(seenWorld) is Springs.Spring sp) Line(sp.About);
        Line($"Теплоёмкость: {p.heatCap:0.#}");
        if (p.moderates > 0f) Line("Возвращает нейтроны в урановое топливо: реакция идёт сильнее");
        if (t.owner == null && !t.goods && !t.Is(FluidSim.ProbeBuilt) && MaterialDB.Grade[t.mat] > 0) Line(MaterialDB.Grade[t.mat] >= MaterialDB.NoDrill ? "Бур его не берёт" : $"Чтобы бурить, {DrillSystem.Needs(t.mat)}");
        return sb.ToString();
    }

    /// What the player can do with it, by the same rules as the tools themselves (PlayerTools).
    string Action(Target t)
    {
        string Can(string s) => $"<color={Good}>{s}</color>";
        string Not(string s) => $"<color={Bad}>{s}</color>";
        if (!t.goods && t.owner is Machine m && m.kind == MachineKind.Storage && m.Total > 0) return Not("Разобрать (X) можно только пустой склад");
        if (MaterialDB.IsPowder(t.mat)) return Can("Можно захватить (G)");
        if (t.owner != null || t.Is(FluidSim.ProbeBuilt)) return Can("Можно разобрать (X)");
        if (t.Is(FluidSim.ProbeRich)) return Not("Киркой не добыть, нужен бур");
        if (MaterialDB.IsLiquid(t.mat)) return tools.Ups.Liquids ? Can("Можно захватить (G)") : Not("Захватить (G) можно после улучшения «Захват жидкостей» (U)");
        if (!MaterialDB.IsSolid(t.mat)) return Not("Захватить нельзя");
        if (MaterialDB.Grade[t.mat] >= MaterialDB.NoDrill) return Not("Киркой не взять");
        if (MaterialDB.Grade[t.mat] > tools.PickGrade) return Not($"Киркой не взять: {tools.Ups.PickNeeds(t.mat)}");
        return MaterialDB.MineHits[t.mat] > 0 ? Can("Можно собрать (Q)") : Not("Киркой не добыть");
    }

    // ------------------------------------------------------------ drawing
    public void Draw()
    {
        if (Text == null || Event.current.type != EventType.Repaint) return;
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { fontSize = 12, richText = true, wordWrap = true, padding = new RectOffset(9, 9, 6, 6) };
            style.normal.textColor = new Color(0.94f, 0.94f, 0.92f);
        }
        var c = new GUIContent(Text);
        style.wordWrap = false;
        float w = Mathf.Min(Mathf.Ceil(style.CalcSize(c).x) + 1f, MaxW);
        style.wordWrap = true;
        var r = Place(w, Mathf.Ceil(style.CalcHeight(c, w)));
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.88f));
        Gfx.Frame(r, new Color(1f, 1f, 1f, 0.28f));
        GUI.Label(r, c, style);
    }

    /// To the right and below; near an edge or a panel on the other side, level with the cursor or above it. Always
    /// beside the cursor, never over it.
    Rect Place(float w, float h)
    {
        float spot = tools.SpotRadius * Gfx.Ppc / Ui.Scale + 16f;
        float ox = Mathf.Clamp(spot, OffX, 160f), oy = Mathf.Clamp(spot, OffY, 130f);
        for (int k = 0; k < 6; k++)
        {
            var r = new Rect((k & 1) == 0 ? gui.x + ox : gui.x - ox - w, k < 2 ? gui.y + oy : k < 4 ? gui.y - h * 0.5f : gui.y - oy - h, w, h);
            if (Free(r)) return r;
        }
        float x = gui.x + ox + w + Margin <= Ui.W ? gui.x + ox : gui.x - ox - w;
        return new Rect(x, Mathf.Clamp(gui.y + oy, Margin, Mathf.Max(Margin, Ui.H - h - Margin)), w, h);
    }

    bool Free(Rect r)
    {
        if (r.x < Margin || r.y < Margin || r.xMax > Ui.W - Margin || r.yMax > Ui.H - Margin) return false;
        foreach (var a in Avoid) if (a.width > 0f && a.Overlaps(r)) return false;
        return true;
    }
}
