using System;
using System.Collections.Generic;
using UnityEngine;

/// How the log of events (Alerts) is seen: rows in the bottom right corner, the newest at the bottom, the whole log behind
/// the button under them, light at the edge of the screen on the side where something is wrong. A click on a row takes
/// the camera there.
public class AlertPanel
{
    const float RowH = 34f, Gap = 3f, Wide = 310f, Narrow = 130f, Icon = RowH - 6f, Edge = 8f;
    const int Rows = 5;

    /// Takes the camera to a point of the world.
    public Action<Vector2> Go = _ => { };
    /// The whole log is open.
    public bool Open;

    readonly List<Alerts.Entry> shown = new List<Alerts.Entry>();
    readonly List<Rect> rows = new List<Rect>();
    readonly List<Rect> avoid = new List<Rect>();
    Rect button, book;
    Vector2 scroll;
    GUIStyle line, stamp;

    /// Where the corner button is.
    public Rect Button => button;

    public void AddRects(List<Rect> to) { to.Add(button); if (Open) to.Add(book); else to.AddRange(rows); }
    public bool Contains(Vector2 p) => button.Contains(p) || (Open ? book.Contains(p) : rows.Exists(r => r.Contains(p)));

    /// The next of its places; an event that has been looked at is done with.
    public void Click(Alerts.Entry e)
    {
        if (e.places.Count > 0) Go(e.places[e.next++ % e.places.Count].area.center);
        if (!e.trouble && e.places.Count <= e.next) e.until = Mathf.Min(e.until, Time.time + 0.3f);
    }

    // ------------------------------------------------------------ where it goes
    /// The left end of the free room at the right edge between two heights.
    float Left(float y0, float y1)
    {
        float x = Edge;
        foreach (var a in avoid) if (a.width > 0f && a.y < y1 + Gap && a.yMax > y0 - Gap) x = Mathf.Max(x, a.xMax + Edge);
        return x;
    }

    /// Goes up from `bottom` until there is room at least that wide.
    Rect Fit(float bottom, float h, float least, float most)
    {
        for (; bottom - h > Edge; bottom -= 6f)
        {
            float w = Ui.W - Edge - Left(bottom - h, bottom);
            if (w >= least) return new Rect(Ui.W - Edge - Mathf.Min(w, most), bottom - h, Mathf.Min(w, most), h);
        }
        return Rect.zero;
    }

    /// Call when the other panels have been laid out: `others` are what must stay clear.
    public void Layout(Action<List<Rect>> others)
    {
        avoid.Clear();
        others(avoid);
        button = Fit(Ui.H - Edge, 26f, 30f, 30f);
        shown.Clear();
        rows.Clear();
        foreach (var e in Alerts.History) if (e.Shown) shown.Add(e);
        while (shown.Count > Rows)       // the least urgent and the oldest of them gives way
        {
            int drop = 0;
            for (int i = 1; i < shown.Count; i++) if (shown[i].level > shown[drop].level) drop = i;
            shown.RemoveAt(drop);
        }
        float y = button.y - Gap;
        for (int i = shown.Count - 1; i >= 0; i--)
        {
            var r = Fit(y, RowH, RowH, Wide);
            if (r.width <= 0f) { shown.RemoveRange(0, i + 1); break; }
            float tall = line == null || r.width < Narrow ? RowH : Mathf.Min(line.CalcHeight(new GUIContent(shown[i].Text), r.width - Icon - 14) + 6f, 64f);
            if (tall > RowH && Fit(y, tall, Narrow, Wide) is var t && t.width > 0f) r = t;      // a third line, when the window is narrow
            if (r.width < Narrow) r = new Rect(r.xMax - RowH, r.y, RowH, RowH);
            rows.Insert(0, r);
            y = r.y - Gap;
        }
        if (!Open) return;
        // the log: under what hangs at the right edge from above or beside it, over what stands at the bottom
        float right = Ui.W - Edge, w = Mathf.Min(380f, Ui.W - 2f * Edge);
        float Bound(bool top)
        {
            float y = top ? Edge : button.y - Gap;
            foreach (var a in avoid)
                if (a.width > 0f && a.center.y < Ui.H * 0.5f == top && a.x < right && a.xMax > right - w) y = top ? Mathf.Max(y, a.yMax + Edge) : Mathf.Min(y, a.y - Edge);
            return y;
        }
        if (Bound(false) - Bound(true) < 240f)
            foreach (var a in avoid) if (a.width > 0f && a.height > 60f && a.center.y < Ui.H * 0.5f && a.xMax > Ui.W * 0.7f) right = Mathf.Min(right, a.x - Edge);
        float floor = Bound(false), h = Mathf.Min(420f, floor - Bound(true));
        book = new Rect(right - w, floor - h, w, h);
    }

    // ------------------------------------------------------------ over the world (pixels, after Gfx.SetView)
    static Color FrameOf(Alerts.Entry e) => e.kind == Alerts.Kind.Flood ? new Color(0.35f, 0.7f, 1f) : Alerts.Of(e.level).back;

    /// Light at the edge towards the places nobody has looked at yet, a frame around them once they come into sight.
    public void DrawWorld()
    {
        if (Event.current.type != EventType.Repaint) return;
        bool soft = GameSettings.Current.softFlashes;
        foreach (var e in Alerts.History)
        {
            if (e.places.Count == 0 || e.level == Alerts.Level.White) continue;
            var c = FrameOf(e);
            float age = Time.time - e.framed, last = e.kind == Alerts.Kind.Flood ? 3f : 1.6f;
            if (age < last)
                foreach (var p in e.places)
                    Gfx.Frame(Gfx.WorldRect(p.area.x, p.area.y, p.area.xMax, p.area.yMax), new Color(c.r, c.g, c.b, soft ? 0.8f : Mathf.Abs(Mathf.Sin(age / last * 2f * Mathf.PI))), 3f * Ui.Scale);
            if (!e.glow || !e.Shown) continue;
            var at = Gfx.ToGui(e.places[e.places.Count - 1].area.center);
            const float In = 12f;
            if (at.x > In && at.y > In && at.x < Screen.width - In && at.y < Screen.height - In)
            {
                e.looked += Time.deltaTime;
                if (e.looked >= 1f) { e.glow = false; e.framed = Time.time; }
                continue;
            }
            var edge = new Vector2(Mathf.Clamp(at.x, 0f, Screen.width), Mathf.Clamp(at.y, 0f, Screen.height));
            float a = soft || GameClock.Paused ? 0.6f : 0.6f + 0.25f * Mathf.Sin(Time.time * 3.2f), size = 520f * Ui.Scale;
            c = Alerts.Of(e.level).back;
            var was = GUI.color;
            GUI.color = new Color(c.r, c.g, c.b, a);
            GUI.DrawTexture(new Rect(edge.x - size * 0.5f, edge.y - size * 0.5f, size, size), ToolIcons.Glow);
            GUI.color = was;
        }
    }

    // ------------------------------------------------------------ the rows and the log
    static string Clock(double s) => s < 3600 ? $"{(int)s / 60}:{(int)s % 60:00}" : $"{(int)s / 3600}:{(int)s / 60 % 60:00}:{(int)s % 60:00}";

    void Badge(Rect r, Alerts.Entry e)
    {
        var back = Alerts.Of(e.level).back;
        Gfx.Fill(r, back);
        Gfx.Frame(r, Gfx.Shade(back, 0.6f), 1f);
        GUI.DrawTexture(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4), ToolIcons.Alert(e.kind));
    }

    /// `mine`: the mouse is not over a panel that lies on top.
    public void Draw(bool mine)
    {
        if (line == null)
        {
            line = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true, richText = true, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(0, 0, 0, 0), clipping = TextClipping.Clip };
            line.normal.textColor = new Color(0.94f, 0.94f, 0.92f);
            stamp = new GUIStyle(line) { fontSize = 11, wordWrap = false };
            stamp.normal.textColor = new Color(0.62f, 0.64f, 0.68f);
        }
        var mouse = Event.current.mousePosition;
        if (button.width > 0f)
        {
            Hud.Back(button);
            if (Open) Gfx.Frame(button, Ui.Gold, 2f);
            GUI.DrawTexture(new Rect(button.center.x - 10, button.center.y - 10, 20, 20), ToolIcons.Log);
            if (mine && GUI.Button(button, GUIContent.none, GUIStyle.none)) Open = !Open;
        }
        string popup = null;
        var over = Rect.zero;
        for (int i = 0; i < rows.Count && !Open; i++)
        {
            var e = shown[i];
            var r = rows[i];
            var was = GUI.color;
            float fade = Mathf.Clamp01((Time.time - e.born) * 5f) * Mathf.Clamp01((e.until - Time.time) * 2f);
            GUI.color = new Color(1f, 1f, 1f, fade);
            bool hover = mine && r.Contains(mouse);
            Hud.Back(r);
            if (hover) Gfx.Frame(r, new Color(1f, 1f, 1f, 0.5f), 1f);
            Badge(new Rect(r.x + 3, r.center.y - Icon * 0.5f, Icon, Icon), e);
            if (r.width > RowH + 1f) GUI.Label(new Rect(r.x + Icon + 10, r.y + 1, r.width - Icon - 14, r.height - 2), e.Text, line);
            GUI.color = was;
            if (hover) { popup = e.Text + (e.places.Count > 0 ? "\n<color=#999>Клик — посмотреть" + (e.places.Count > 1 ? $", мест: {e.places.Count}" : "") + "</color>" : ""); over = r; }
            if (mine && GUI.Button(r, GUIContent.none, GUIStyle.none)) Click(e);
        }
        if (Open) DrawBook(mine);
        if (popup != null) Ui.Popup(popup, over);
        else if (mine && button.Contains(mouse)) Ui.Popup("Журнал: что случилось в мире", button, 200f);
    }

    void DrawBook(bool mine)
    {
        Hud.Back(book);
        Gfx.Frame(book, new Color(1f, 0.8f, 0.35f, 0.5f));
        GUI.Label(new Rect(book.x + 10, book.y + 4, book.width - 20, 20), "<b>Журнал</b>", line);
        const float H = 30f;
        var all = Alerts.History;
        var view = new Rect(book.x + 6, book.y + 28, book.width - 12, book.height - 34);
        if (all.Count == 0) { GUI.Label(new Rect(view.x + 4, view.y, view.width, 20), "Пока ничего не случилось", stamp); return; }
        scroll = GUI.BeginScrollView(view, scroll, new Rect(0, 0, view.width - 18, all.Count * H));
        int first = Mathf.Max(0, (int)(scroll.y / H)), last = Mathf.Min(all.Count - 1, first + (int)(view.height / H) + 1);
        for (int k = first; k <= last; k++)
        {
            var e = all[all.Count - 1 - k];          // the newest on top
            var r = new Rect(0, k * H, view.width - 18, H - 2);
            if (r.Contains(Event.current.mousePosition)) Gfx.Fill(r, new Color(1f, 1f, 1f, 0.08f));
            Badge(new Rect(r.x + 2, r.y + 2, H - 6, H - 6), e);
            GUI.Label(new Rect(r.x + H + 2, r.y, 48, H - 2), Clock(e.when), stamp);
            GUI.Label(new Rect(r.x + H + 50, r.y, r.width - H - 52, H - 2), e.Text, line);
            if (mine && GUI.Button(r, GUIContent.none, GUIStyle.none)) Click(e);
        }
        GUI.EndScrollView();
    }
}
