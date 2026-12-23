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
    const float Linger = 0.4f;     // seconds it stays when the thing went away by itself
    const float Refresh = 0.25f;   // seconds between updates of the text: a flickering number cannot be read
    const float Slack = 3f;        // pixels: a hand is never quite still
    const float MaxW = 290f, OffX = 60f, OffY = 44f, Margin = 6f;

    readonly FluidSim sim;
    readonly PlayerTools tools;
    readonly DrillSystem drills;
    /// Screen areas it must not cover, filled in before every Draw.
    public readonly List<Rect> Avoid = new List<Rect>();

    /// What the cursor is on. Two of them are the same thing if everything but the temperature is equal.
    struct Target
    {
        public int mat, flags;     // flags: FluidSim.Probe*
        public object owner;       // machine, drill, valve or wheel
        public float temp;
        const int Kind = FluidSim.ProbeBuilt | FluidSim.ProbeBelt | FluidSim.ProbeTrough | FluidSim.ProbeRich;
        public bool Same(Target o) => mat == o.mat && owner == o.owner && (flags & Kind) == (o.flags & Kind);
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
        bool settled = t.mat != 0 && now - underSince >= Settle;
        if (Text == null)
        {
            if (settled && now - restSince >= Delay) Show(t, world);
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
        if (d[0] < 0 || d[5] >= FluidSim.SightEnd || tools.Sites.At(world) != null) return default;
        int cube = (int)d[0], part = (int)d[6];
        var t = new Target { mat = cube != 0 ? cube : part, flags = cube != 0 ? (int)d[4] : 0, temp = d[7] };
        var w = sim.Wheels.List.Find(x => OnWheel(x, world));
        if (w != null) return new Target { mat = w.mat, owner = w, temp = w.MaxTemp };
        // goods and liquids inside of a machine or on it are themselves
        if (part != 0 || (cube != 0 && (!t.Is(FluidSim.ProbeBuilt) || MaterialDB.IsPowder(cube)))) return t;
        var m = tools.Machines.At(world);
        var r = m == null ? drills.At(world) : null;
        var v = m == null && r == null ? tools.Valves.At(world) : null;
        t.owner = (object)m ?? (object)r ?? v;
        if (t.owner == null) return t;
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

    string Describe(Target t)
    {
        var p = sim.MatTable[t.mat];
        string mat = MaterialDB.Names[t.mat];
        bool solid = MaterialDB.IsSolid(t.mat), rich = t.Is(FluidSim.ProbeRich);
        string made = t.owner is Machine m ? MachineSystem.NameOf(m.kind) : t.owner is DrillSystem.Drill ? "Бур"
            : t.owner is ValveSystem.Valve v ? (v.filter ? "Клапан с фильтром" : "Клапан") : t.owner != null ? "Турбина"
            : t.Is(FluidSim.ProbeBelt) ? "Конвейер" : t.Is(FluidSim.ProbeTrough) ? "Жёлоб" : null;
        var sb = new StringBuilder();
        sb.Append("<b><size=14>").Append(made ?? mat).Append("</size></b>");
        if (made != null) sb.Append($" <color={Grey}>· {mat}</color>");
        else if (rich) sb.Append($" <color={Grey}>· богатая жила</color>");
        else if (t.Is(FluidSim.ProbeBuilt) && !MaterialDB.IsPowder(t.mat)) sb.Append($" <color={Grey}>· постройка</color>");
        sb.Append($"\nТемпература: <b>{t.temp:0}°C</b>");
        if (t.Is(FluidSim.ProbeBurning)) sb.Append(" <color=#ff8040><b>горит</b></color>");
        sb.Append('\n').Append(Action(t));

        void Line(string s) => sb.Append($"\n<color=#ccc>{s}</color>");
        if (rich) Line(p.hotT < 1e8f ? $"Плавится: {MaterialDB.RichMeltT:0}°C → {MaterialDB.Names[p.hotTo]}" : "Огонь её не берёт");
        else
        {
            if (p.hotT < 1e8f) Line($"{(solid || MaterialDB.IsGrain(t.mat) ? "Плавится" : "Кипит")}: {p.hotT:0}°C → {MaterialDB.Names[p.hotTo]}");
            if (p.coldT > -1e8f) Line($"{(MaterialDB.IsLiquid(t.mat) ? "Застывает" : "Конденсируется")}: {p.coldT:0}°C → {MaterialDB.Names[p.coldTo]}");
            if (MaterialDB.Burns(p)) Line($"Загорается: {p.igniteT:0}°C, жар до {p.flameT:0}°C");
        }
        Line($"Теплоёмкость: {p.heatCap:0.#}");
        return sb.ToString();
    }

    /// What the player can do with it, by the same rules as the tools themselves (PlayerTools).
    string Action(Target t)
    {
        string Can(string s) => $"<color={Good}>{s}</color>";
        string Not(string s) => $"<color={Bad}>{s}</color>";
        if (t.owner is Machine m && m.kind == MachineKind.Storage && m.Total > 0) return Not("Разобрать (X) можно только пустой склад");
        if (MaterialDB.IsPowder(t.mat)) return Can("Можно захватить (G)");
        if (t.owner != null || t.Is(FluidSim.ProbeBuilt)) return Can("Можно разобрать (X)");
        if (t.Is(FluidSim.ProbeRich)) return Not("Киркой не добыть, нужен бур");
        if (MaterialDB.IsLiquid(t.mat)) return tools.Ups.Liquids ? Can("Можно захватить (G)") : Not("Захватить (G) можно после улучшения «Захват жидкостей» (U)");
        if (!MaterialDB.IsSolid(t.mat)) return Not("Захватить нельзя");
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
        float spot = tools.SpotRadius * Gfx.Ppc + 16f;
        float ox = Mathf.Clamp(spot, OffX, 160f), oy = Mathf.Clamp(spot, OffY, 130f);
        for (int k = 0; k < 6; k++)
        {
            var r = new Rect((k & 1) == 0 ? gui.x + ox : gui.x - ox - w, k < 2 ? gui.y + oy : k < 4 ? gui.y - h * 0.5f : gui.y - oy - h, w, h);
            if (Free(r)) return r;
        }
        float x = gui.x + ox + w + Margin <= Screen.width ? gui.x + ox : gui.x - ox - w;
        return new Rect(x, Mathf.Clamp(gui.y + oy, Margin, Mathf.Max(Margin, Screen.height - h - Margin)), w, h);
    }

    bool Free(Rect r)
    {
        if (r.x < Margin || r.y < Margin || r.xMax > Screen.width - Margin || r.yMax > Screen.height - Margin) return false;
        foreach (var a in Avoid) if (a.width > 0f && a.Overlaps(r)) return false;
        return true;
    }
}
