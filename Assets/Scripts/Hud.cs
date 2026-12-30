using System.Collections.Generic;
using UnityEngine;

/// Panels are drawn in units of their own: a pixel at 100 %, more at a larger interface size (GameSettings.uiScale).
/// Everything over the world (Gfx.ToGui) stays in pixels. Draw panels between Begin and End; the mouse inside comes out
/// right by itself (Event.current.mousePosition), what comes from Input goes through At.
public static class Ui
{
    public static float Scale = 1f;
    public static float W => Screen.width / Scale;
    public static float H => Screen.height / Scale;

    public static Vector2 At(Vector2 gui) => gui / Scale;
    /// A point of the world on the panels' scale.
    public static Vector2 ToUi(Vector2 world) => Gfx.ToGui(world) / Scale;
    public static Rect ToUi(Rect gui) => new Rect(gui.position / Scale, gui.size / Scale);

    /// Always instead of GUI.matrix: with it Unity puts the mouse of the event back to where the real one is.
    public static Matrix4x4 Matrix { get => GUI.matrix; set { GUI.matrix = value; Remote.Aim(); } }
    public static void Begin() => Ui.Matrix = Matrix4x4.Scale(new Vector3(Scale, Scale, 1f));
    public static void End() => Ui.Matrix = Matrix4x4.identity;

    /// The size the player set, or one that fits the monitor.
    public static void Fit()
    {
        float want = GameSettings.Current.uiScale;
        if (want <= 0f) want = Screen.height >= 2000 ? 1.5f : Screen.height >= 1300 ? 1.25f : 1f;
        Scale = Mathf.Max(0.75f, Mathf.Min(want, Screen.width / 1000f, Screen.height / 600f));     // the bars must fit
    }

    public static readonly Color Gold = new Color(1f, 0.78f, 0.3f), Blue = new Color(0.45f, 0.75f, 1f);

    public static Rect Clamp(Rect r)
    {
        r.x = Mathf.Clamp(r.x, 4, Mathf.Max(4, W - r.width - 4));
        r.y = Mathf.Clamp(r.y, 4, Mathf.Max(4, H - r.height - 4));
        return r;
    }

    static GUIStyle popup;

    /// Explanation of a button: to the side of the screen's middle from it.
    public static void Popup(string text, Rect anchor, float w = 280f)
    {
        if (popup == null)
        {
            popup = new GUIStyle(GUI.skin.box) { fontSize = 12, richText = true, wordWrap = true, alignment = TextAnchor.UpperLeft, padding = new RectOffset(10, 10, 8, 8) };
            popup.normal.textColor = new Color(0.92f, 0.92f, 0.9f);
        }
        float h = popup.CalcHeight(new GUIContent(text), w);
        Rect r;
        if (anchor.yMax < 60f) r = new Rect(anchor.center.x - w * 0.5f, anchor.yMax + 8, w, h);
        else if (anchor.xMax < W * 0.2f && anchor.yMax < H - 60f) r = new Rect(anchor.xMax + 8, anchor.y, w, h);
        else if (anchor.x > W - 240f && anchor.yMax < H - 60f) r = new Rect(anchor.x - w - 8, anchor.y, w, h);
        else r = new Rect(anchor.center.x - w * 0.5f, anchor.y - h - 8, w, h);
        r = Clamp(r);
        Gfx.Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.94f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.6f));
        GUI.Label(r, text, popup);
    }
}

/// The player's bars: tools in a column on the left, what is shown at the top left, the time in the middle of the top.
/// The build menu, materials and money are BuildUI's. Where everything goes is set in Layout and nowhere else.
public class Hud
{
    /// A round button of the top bar: a switch or an action.
    public class Toggle
    {
        public string name, key, hint;
        public Texture2D icon;
        public System.Func<bool> on;
        public System.Action click;
    }

    public class ToolButton
    {
        public PlayerTools.Tool tool;
        public Texture2D icon;
        public string name, key;
        public System.Func<string> hint;
        public System.Func<bool> locked = () => false;
        public bool apart;      // stands a little away from the rest
        /// Not a tool of PlayerTools but an action that is under way while `on`.
        public System.Action click;
        public System.Func<bool> on, shown = () => true;
    }

    public readonly List<Toggle> Views = new List<Toggle>();
    public readonly List<ToolButton> Tools = new List<ToolButton>();
    public System.Action<int> SetSpeed = _ => { };
    public System.Action<bool> SetPause = _ => { };
    public System.Func<string, bool> Marked = _ => false;       // the guide points at a button

    const float ViewW = 66f, ViewH = 44f, ToolW = 78f, ToolH = 60f, SpeedW = 38f, Gap = 4f, Edge = 8f;
    Rect views, column, speed, ores;
    float left;

    /// `leftReserved`: what the debug panel takes; `radar`: its tool is in the hand, the list of what it looks for is open.
    public void Layout(float leftReserved, bool radar = false)
    {
        left = leftReserved + Edge;
        views = new Rect(left, Edge, Views.Count * (ViewW + Gap) - Gap + 8, ViewH + 8);
        float apart = Tools.Exists(t => t.apart) ? 10f : 0f;
        float h = Tools.FindAll(t => t.shown()).Count * (ToolH + Gap) - Gap + 8 + apart;
        column = new Rect(left, Mathf.Clamp((Ui.H - h) * 0.45f, views.yMax + 10f, Mathf.Max(views.yMax + 10f, Ui.H - h - 70f)), ToolW + 8, h);
        int at = Tools.FindIndex(t => t.tool == PlayerTools.Tool.Radar);
        ores = radar && at >= 0 ? new Rect(column.xMax + 4f, Mathf.Clamp(column.y + at * (ToolH + Gap) - 60f, views.yMax + 10f, Mathf.Max(views.yMax + 10f, Ui.H - PlayerTools.OreListH - 70f)), PlayerTools.OreListW, PlayerTools.OreListH) : Rect.zero;
        float w = 4 * (SpeedW + Gap) - Gap + 8;
        speed = new Rect(Mathf.Max((Ui.W - w) * 0.5f, views.xMax + 10f), Edge, w, 34f);
        if (speed.xMax > Ui.W - 252f) speed = new Rect(views.x + 270f, views.yMax + 6f, w, 34f);        // no room before the upgrades and coins: under the views, beside their scale
    }

    /// The lowest free point under the bars at the top left, for what others put there.
    public float LeftEdge => column.xMax + 8f;
    public Rect ViewsRect => views;
    public Rect SpeedRect => speed;

    public bool Contains(Vector2 p) => views.Contains(p) || column.Contains(p) || speed.Contains(p) || ores.Contains(p);
    public void AddRects(List<Rect> to) { to.Add(views); to.Add(column); to.Add(speed); if (ores.width > 0f) to.Add(ores); }

    GUIStyle caption, speedStyle, big;

    /// Returns the tool that was picked by a click, if any.
    public PlayerTools.Tool Draw(PlayerTools tools)
    {
        if (caption == null)
        {
            caption = new GUIStyle(GUI.skin.label) { fontSize = 11, richText = true, alignment = TextAnchor.UpperCenter };
            speedStyle = new GUIStyle(GUI.skin.button) { fontSize = 14, fontStyle = FontStyle.Bold, padding = new RectOffset(0, 0, 0, 0) };
            big = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold, richText = true, alignment = TextAnchor.MiddleCenter };
        }
        string tip = null;
        Rect anchor = default;
        var mouse = Event.current.mousePosition;

        // ---- what is shown
        Back(views);
        for (int i = 0; i < Views.Count; i++)
        {
            var v = Views[i];
            var r = new Rect(views.x + 4 + i * (ViewW + Gap), views.y + 4, ViewW, ViewH);
            bool on = v.on != null && v.on();
            var bg = GUI.backgroundColor;
            if (on) GUI.backgroundColor = new Color(0.55f, 0.8f, 1f);
            if (GUI.Button(r, GUIContent.none)) v.click();
            GUI.backgroundColor = bg;
            if (on) Gfx.Frame(r, Ui.Blue, 2f);
            GUI.DrawTexture(new Rect(r.center.x - 13, r.y + 2, 26, 26), v.icon);
            GUI.Label(new Rect(r.x - 4, r.y + 26, r.width + 8, 18), $"{v.name} <color=#888>{v.key}</color>", caption);
            if (r.Contains(mouse)) { tip = $"<b>{v.name}</b>  <color=#aaa>{v.key}</color>\n{v.hint}"; anchor = r; }
        }

        // ---- the player's tools
        Back(column);
        var picked = PlayerTools.Tool.None;
        float y = column.y + 4;
        foreach (var t in Tools)
        {
            if (!t.shown()) continue;
            if (t.apart) y += 10f;
            var r = new Rect(column.x + 4, y, ToolW, ToolH);
            if (t.click != null)
            {
                bool on = t.on();
                var was = GUI.backgroundColor;
                if (on) GUI.backgroundColor = new Color(1f, 0.8f, 0.35f);
                if (GUI.Button(r, GUIContent.none)) t.click();
                GUI.backgroundColor = was;
                if (on) Gfx.Frame(r, Ui.Gold, 2f);
                GUI.DrawTexture(new Rect(r.center.x - 19f, r.y + 3f, 38f, 38f), t.icon);
                GUI.Label(new Rect(r.x - 4f, r.yMax - 19f, r.width + 8f, 18f), $"{t.name} <color=#888>{t.key}</color>", caption);
                if (r.Contains(mouse)) { tip = $"<b>{t.name}</b>  <color=#aaa>{t.key}</color>\n{t.hint()}"; anchor = r; }
                y += ToolH + Gap;
                continue;
            }
            var before = tools.Current;
            var h = tools.DrawButton(r, t.tool, t.icon, t.name, t.key, r.Contains(mouse) ? t.hint() : "", caption, t.locked());
            if (h != null) { tip = h; anchor = r; }
            if (tools.Current != before) picked = tools.Current;
            if (Marked("tool:" + t.tool)) Guide.Mark(r);
            y += ToolH + Gap;
        }

        if (ores.width > 0f && tools.DrawOres(ores, caption) is string about) { tip = about; anchor = new Rect(ores.x, mouse.y - 14f, ores.width, 28f); }

        // ---- time
        Back(speed);
        for (int i = 0; i <= GameClock.MaxSpeed; i++)
        {
            var r = new Rect(speed.x + 4 + i * (SpeedW + Gap), speed.y + 4, SpeedW, speed.height - 8);
            bool on = i == 0 ? GameClock.Paused : !GameClock.Paused && GameClock.Speed == i;
            var bg = GUI.backgroundColor;
            if (on) GUI.backgroundColor = new Color(1f, 0.8f, 0.35f);
            if (GUI.Button(r, i == 0 ? "" : "×" + i, speedStyle)) { if (i == 0) SetPause(!GameClock.Paused); else SetSpeed(i); }
            GUI.backgroundColor = bg;
            if (i == 0)
            {
                Gfx.Fill(new Rect(r.center.x - 6, r.center.y - 6, 4, 12), Color.white);
                Gfx.Fill(new Rect(r.center.x + 2, r.center.y - 6, 4, 12), Color.white);
            }
            if (on) Gfx.Frame(r, Ui.Gold, 2f);
            if (r.Contains(mouse))
            {
                tip = i == 0 ? "<b>Пауза</b>  <color=#aaa>Пробел</color>\nМир стоит, строить и осматриваться можно."
                    : $"<b>Скорость ×{i}</b>  <color=#aaa>+ и −</color>\nФизика, механизмы, дождь и рынок идут в {(i == 1 ? "обычном темпе" : i == 2 ? "два раза быстрее" : "три раза быстрее")}. Если компьютер не успевает, скорость снизится сама.";
                anchor = r;
            }
        }
        if (GameClock.Paused)
        {
            const float t = 3f;
            var c = new Color(1f, 0.78f, 0.3f, 0.55f);
            Gfx.Frame(new Rect(0, 0, Ui.W, Ui.H), c, t);
            var r = new Rect(speed.center.x - 60, speed.yMax + 6, 120, 26);
            Gfx.Fill(r, new Color(0, 0, 0, 0.6f));
            GUI.Label(r, "<color=#ffc84d>ПАУЗА</color>", big);
        }
        hover = tip;
        hoverAnchor = anchor;
        return picked;
    }

    string hover;
    Rect hoverAnchor;
    /// Drawn after all panels, over them.
    public void DrawPopup() { if (hover != null) Ui.Popup(hover, hoverAnchor); }

    /// What every bar lies on.
    public static void Back(Rect r)
    {
        Gfx.Fill(r, new Color(0.07f, 0.08f, 0.1f, 0.8f));
        Gfx.Frame(r, new Color(1f, 1f, 1f, 0.12f));
    }

    // ------------------------------------------------------------ legend of the heat view
    static Texture2D ramp;

    /// HeatColor of FluidRender.compute.
    static Color HeatColor(float t)
    {
        float x = Mathf.Clamp01(Mathf.Log(1f + Mathf.Max(t, 0f) / 50f, 2f) / Mathf.Log(31f, 2f));
        var c = Color.Lerp(new Color(0.05f, 0.05f, 0.35f), new Color(0f, 0.55f, 1f), x * 4f);
        c = Color.Lerp(c, new Color(0.1f, 0.9f, 0.35f), x * 4f - 1f);
        c = Color.Lerp(c, new Color(1f, 0.9f, 0.1f), x * 4f - 2f);
        c = Color.Lerp(c, new Color(1f, 0.12f, 0.05f), x * 4f - 3f);
        return Color.Lerp(c, new Color(1f, 0.92f, 0.85f), Mathf.Log(Mathf.Max(t, 1f) / 1500f, 2f) / 2.6f);
    }

    static readonly int[] Marks = { 0, 20, 100, 300, 700, 1500, 9000 };
    // the last sixth of the bar is for reactors
    const float Red = 0.84f;
    static float Place(float t) => t <= 1500f ? Red * Mathf.Log(1f + t / 50f) / Mathf.Log(31f) : Mathf.Lerp(Red, 1f, Mathf.Log(t / 1500f) / Mathf.Log(6f));
    static float At(float x) => x <= Red ? 50f * (Mathf.Pow(31f, x / Red) - 1f) : 1500f * Mathf.Pow(6f, (x - Red) / (1f - Red));

    public void DrawHeatLegend(GUIStyle small)
    {
        if (ramp == null)
        {
            ramp = new Texture2D(128, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i < 128; i++) ramp.SetPixel(i, 0, HeatColor(At(i / 127f)));
            ramp.Apply();
        }
        var r = new Rect(views.x, views.yMax + 6, 262, 38);
        Back(r);
        var bar = new Rect(r.x + 10, r.y + 6, r.width - 34, 10);
        GUI.DrawTexture(bar, ramp);
        foreach (int t in Marks)
        {
            float x = bar.x + Place(t) * bar.width;
            Gfx.Fill(new Rect(x, bar.yMax, 1, 4), new Color(1, 1, 1, 0.7f));
            GUI.Label(new Rect(x - (t == 0 ? 3 : 10), bar.yMax + 1, 50, 18), t == 9000 ? "9000°" : t.ToString(), small);
        }
    }

    Texture2D neutronRamp;

    /// NeutronColor of FluidRender.compute.
    public void DrawNeutronLegend(GUIStyle small)
    {
        if (neutronRamp == null)
        {
            neutronRamp = new Texture2D(64, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i < 64; i++)
            {
                float x = i / 63f * 4f;
                var c = Color.Lerp(Color.black, new Color(0.16f, 0.04f, 0.42f), x);
                c = Color.Lerp(c, new Color(0.05f, 0.38f, 0.85f), x - 1f);
                c = Color.Lerp(c, new Color(0.20f, 0.90f, 0.78f), x - 2f);
                neutronRamp.SetPixel(i, 0, Color.Lerp(c, new Color(1f, 1f, 0.85f), x - 3f));
            }
            neutronRamp.Apply();
        }
        var r = new Rect(views.x, views.yMax + 6, 262, 38);
        Back(r);
        GUI.DrawTexture(new Rect(r.x + 10, r.y + 6, r.width - 20, 10), neutronRamp);
        GUI.Label(new Rect(r.x + 10, r.y + 17, 90, 18), "нет нейтронов", small);
        GUI.Label(new Rect(r.x + 118, r.y + 17, 60, 18), "тлеет", small);
        GUI.Label(new Rect(r.x + 182, r.y + 17, 76, 18), "в работе", small);
    }

    public void DrawAirLegend(GUIStyle small)
    {
        DrawHeatLegend(small);
        var r = new Rect(views.x, views.yMax + 46, 262, 24);
        Back(r);
        GUI.Label(new Rect(r.x + 8, r.y + 3, r.width - 12, 20), "Стрелки — куда дует, ярче — сильнее", small);
    }
}
