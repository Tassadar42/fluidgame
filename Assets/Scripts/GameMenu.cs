using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// The menu (Esc with nothing to cancel, or the button at the top left): a page at a time over the darkened world, which
/// stands still meanwhile.
public class GameMenu
{
    public enum Page { Main, Settings, Keys, NewWorld, Save, Load }

    public bool Open { get; private set; }
    public Page Current;
    public Action NewWorld = () => { };
    public Action Quit = () => { };
    public Action<string> Load = _ => { };
    public SaveSystem Saves;
    public Func<bool> TestWorlds = () => false;       // the debug panel is open: worlds made for tests are listed too
    bool wasPaused;

    public void Show(Page page = Page.Main)
    {
        if (!Open) wasPaused = GameClock.Paused;
        Open = true;
        Turn(page);
        GameClock.Paused = true;
    }

    public void Close()
    {
        if (!Open) return;
        Open = false;
        Forget();
        GameClock.Paused = wasPaused;
        GameSettings.Save();
    }

    /// Esc: a page back, from the first one out.
    public void Back() { if (Current == Page.Main) Close(); else Turn(Page.Main); }

    GUIStyle title, text, button, key, field;
    const float W = 380f;

    static readonly (string key, string what)[] Keys =
    {
        ("A D W S, стрелки", "двигать камеру (Shift — быстрее), правая кнопка мыши — тащить"),
        ("Колесо мыши", "приблизить и отдалить; F — домой, к началу"),
        ("Q  G  E  B  N  X", "сбор, захват, нагрев, ремонт, георадар, разбор"),
        ("1–9, 0", "постройка открытого раздела"),
        ("Shift + 1–9", "её материал"),
        ("R, Shift + R", "повернуть или отразить постройку"),
        ("ЛКМ, ПКМ", "точка пути ленты, трубы, провода; построить, закончить"),
        ("C", "прилипание вкл / выкл"),
        ("[  ]", "размер турбины"),
        ("Ctrl + Z", "отменить последнюю постройку"),
        ("Ctrl + C", "скопировать постройки рамкой (нужны «Чертежи»)"),
        ("Ctrl + колесо", "размер разбора"),
        ("Tab", "режим «Инфо»: что делают механизмы"),
        ("T  Y  J  V", "вид температуры, воздух, нейтроны, ток"),
        ("U", "улучшения"),
        ("Пробел, +, −", "пауза, скорость ×1 – ×3"),
        ("F5  F9", "быстрое сохранение, вернуться к нему"),
        ("Esc", "отменить, закрыть, меню"),
    };

    public void Draw()
    {
        if (!Open) return;
        if (title == null)
        {
            title = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, richText = true, alignment = TextAnchor.MiddleCenter };
            text = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true, wordWrap = true };
            button = new GUIStyle(GUI.skin.button) { fontSize = 15, fontStyle = FontStyle.Bold, richText = true };
            key = new GUIStyle(text) { alignment = TextAnchor.UpperRight };
            field = new GUIStyle(GUI.skin.textField) { fontSize = 16, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(10, 10, 4, 4) };
        }
        Gfx.Fill(new Rect(0, 0, Ui.W, Ui.H), new Color(0.02f, 0.03f, 0.05f, 0.6f));
        switch (Current)
        {
            case Page.Main: DrawMain(); break;
            case Page.Settings: DrawSettings(); break;
            case Page.Keys: DrawKeys(); break;
            case Page.NewWorld: DrawNewWorld(); break;
            case Page.Save: DrawSave(); break;
            case Page.Load: DrawLoad(); break;
        }
    }

    Rect Frame(string name, float w, float h)
    {
        var r = new Rect((Ui.W - w) * 0.5f, Mathf.Max(8f, (Ui.H - h) * 0.45f), w, h);
        Gfx.Fill(r, new Color(0.08f, 0.09f, 0.115f, 0.97f));
        Gfx.Frame(r, new Color(1f, 0.8f, 0.35f, 0.7f), 2f);
        GUI.Label(new Rect(r.x, r.y + 12, r.width, 30), name, title);
        return new Rect(r.x + 24, r.y + 54, r.width - 48, r.height - 70);
    }

    void DrawMain()
    {
        (string name, Action act)[] rows =
        {
            ("Продолжить", Close),
            ("Сохранить", () => Turn(Page.Save)),
            ("Загрузить", () => Turn(Page.Load)),
            ("Новый мир", () => Turn(Page.NewWorld)),
            ("Настройки", () => Turn(Page.Settings)),
            ("Управление", () => Turn(Page.Keys)),
            ("Выход", Quit),
        };
        var r = Frame("Меню", W, 70 + rows.Length * 46);
        for (int i = 0; i < rows.Length; i++)
            if (GUI.Button(new Rect(r.x, r.y + i * 46, r.width, 38), rows[i].name, button)) { rows[i].act(); return; }
    }

    static readonly float[] Sizes = { 0f, 1f, 1.25f, 1.5f, 2f };
    static readonly string[] SizeNames = { "сам", "100 %", "125 %", "150 %", "200 %" };

    static readonly int[] Every = { 0, 5, 10, 15 };
    static readonly string[] EveryNames = { "нет", "5 мин", "10 мин", "15 мин" };

    void DrawSettings()
    {
        var s = GameSettings.Current;
        var r = Frame("Настройки", 460f, 430f);
        float y = r.y;
        GUI.Label(new Rect(r.x, y, 150, 22), $"Громкость: <b>{s.volume * 100f:0} %</b>", text);
        s.volume = Mathf.Round(GUI.HorizontalSlider(new Rect(r.x + 160, y + 6, r.width - 160, 16), s.volume, 0f, 1f) * 20f) / 20f;
        y += 38;
        GUI.Label(new Rect(r.x, y, 150, 22), "Размер интерфейса", text);
        int size = Mathf.Max(0, Array.FindIndex(Sizes, v => Mathf.Abs(v - s.uiScale) < 0.01f));
        int now = GUI.SelectionGrid(new Rect(r.x + 160, y, r.width - 160, 24), size, SizeNames, SizeNames.Length);
        if (now != size) s.uiScale = Sizes[now];        // Ui.Fit takes it up next frame
        y += 42;
        s.autoSlow = Tick(r, ref y, s.autoSlow, "Снижать скорость, если компьютер не успевает");
        s.softFlashes = Tick(r, ref y, s.softFlashes, "Мягкие вспышки: молния без яркого света, тревога без мигания");
        s.tips = Tick(r, ref y, s.tips, "Карточка блока под курсором");
        s.guide = Tick(r, ref y, s.guide, "Обучение: что делать дальше");
        y += 8;
        GUI.Label(new Rect(r.x, y, 150, 22), "Автосохранение", text);
        int every = Mathf.Max(0, Array.IndexOf(Every, s.autosaveMinutes));
        s.autosaveMinutes = Every[GUI.SelectionGrid(new Rect(r.x + 160, y, r.width - 160, 24), every, EveryNames, EveryNames.Length)];
        if (GUI.Button(new Rect(r.x, r.yMax - 38, r.width, 34), "Назад", button)) Back();
    }

    bool Tick(Rect r, ref float y, bool on, string what)
    {
        on = GUI.Toggle(new Rect(r.x, y, r.width, 22), on, "  " + what);
        y += 30;
        return on;
    }

    void DrawKeys()
    {
        var r = Frame("Управление", 600f, 122f + Keys.Length * 25f);
        for (int i = 0; i < Keys.Length; i++)
        {
            GUI.Label(new Rect(r.x, r.y + i * 25, 130, 22), $"<color=#ffd070>{Keys[i].key}</color>", key);
            GUI.Label(new Rect(r.x + 146, r.y + i * 25, r.width - 146, 22), Keys[i].what, text);
        }
        if (GUI.Button(new Rect(r.x, r.yMax - 38, r.width, 34), "Назад", button)) Back();
    }

    // ------------------------------------------------------------ saved games
    List<SaveInfo> list;
    readonly Dictionary<string, Texture2D> pictures = new Dictionary<string, Texture2D>();
    string typed = "", doomed;              // doomed: the file that a second click deletes
    Vector2 scroll;

    void Turn(Page p)
    {
        Forget();
        Current = p;
        if (p != Page.Save && p != Page.Load) return;
        list = SaveSystem.All(p == Page.Load && TestWorlds());
        scroll = Vector2.zero;
        int n = 1;
        while (list.Exists(i => i.name == $"Мир {n}")) n++;
        typed = $"Мир {n}";
    }

    void Forget()
    {
        foreach (var t in pictures.Values) UnityEngine.Object.Destroy(t);
        pictures.Clear();
        list = null;
        doomed = null;
    }

    Texture2D Picture(SaveInfo i)
    {
        if (pictures.TryGetValue(i.path, out var t)) return t;
        t = new Texture2D(2, 2, TextureFormat.RGB24, false);
        if (i.picture == null || i.picture.Length == 0 || !t.LoadImage(i.picture)) { t.SetPixels(new Color[4]); t.Apply(); }
        return pictures[i.path] = t;
    }

    static string Played(float s) => s < 3600f ? $"{Mathf.FloorToInt(s / 60f)} мин" : $"{Mathf.FloorToInt(s / 3600f)} ч {Mathf.FloorToInt(s / 60f) % 60} мин";

    /// The rows of the list; `act` draws the buttons of one within its rectangle.
    void DrawList(Rect r, List<SaveInfo> rows, Action<Rect, SaveInfo> act)
    {
        const float H = 84f;
        Gfx.Fill(r, new Color(0f, 0f, 0f, 0.25f));
        if (rows.Count == 0) { GUI.Label(new Rect(r.x + 16, r.y + 12, r.width - 32, 24), "<color=#9aa4b0>Сохранений пока нет</color>", text); return; }
        scroll = GUI.BeginScrollView(r, scroll, new Rect(0, 0, r.width - 18, rows.Count * H));
        for (int i = 0; i < rows.Count; i++)
        {
            if ((i + 1) * H < scroll.y || i * H > scroll.y + r.height) continue;
            var s = rows[i];
            var row = new Rect(4, i * H + 3, r.width - 26, H - 6);
            Gfx.Fill(row, new Color(1f, 1f, 1f, 0.045f));
            GUI.DrawTexture(new Rect(row.x + 3, row.y + 3, 128, 72), Picture(s), ScaleMode.ScaleAndCrop);
            float x = row.x + 142;
            GUI.Label(new Rect(x, row.y + 6, row.width - 142 - 220, 22), $"<b>{s.name}</b>", text);
            var when = new DateTime(Math.Max(0, s.time), DateTimeKind.Utc).ToLocalTime();
            GUI.Label(new Rect(x, row.y + 27, 260, 20), $"<color=#9aa4b0>{when:dd.MM.yyyy  HH:mm}</color>", text);
            GUI.Label(new Rect(x, row.y + 47, 300, 20), s.broken != null ? $"<color=#ff7a6a>{s.broken}</color>" : $"<color=#9aa4b0>в игре {Played(s.seconds)}   монет {s.coins}</color>", text);
            act(new Rect(row.xMax - 216, row.y + 21, 210, 34), s);
        }
        GUI.EndScrollView();
    }

    /// Deleting asks once more.
    void DrawDelete(Rect r, SaveInfo s)
    {
        if (doomed != s.path) { if (GUI.Button(r, "Удалить", button)) doomed = s.path; return; }
        if (!GUI.Button(r, "<color=#ff7a6a>Точно?</color>", button)) return;
        doomed = null;
        try { File.Delete(s.path); } catch (Exception e) { Debug.LogWarning(e.Message); return; }
        list.Remove(s);
    }

    float ListHeight => Mathf.Clamp(Ui.H - 210f, 180f, 430f);

    void DrawSave()
    {
        float h = ListHeight;
        var r = Frame("Сохранить", 680f, h + 162f);
        typed = GUI.TextField(new Rect(r.x, r.y, r.width - 190, 32), typed, 40, field);
        var named = list.FindAll(i => i.kind == SaveSystem.Kind.Named.ToString());
        string name = typed.Trim();
        bool over = named.Exists(i => string.Equals(i.path, SaveSystem.NamedPath(name), StringComparison.OrdinalIgnoreCase));
        GUI.enabled = name.Length > 0 && !Saves.Saving;
        if (GUI.Button(new Rect(r.xMax - 180, r.y, 180, 32), Saves.Saving ? "Сохраняю…" : over ? "Перезаписать" : "Сохранить", button))
            Saves.SaveNamed(name, ok => { if (Open && Current == Page.Save) Turn(Page.Save); });
        GUI.enabled = true;
        DrawList(new Rect(r.x, r.y + 44, r.width, h), named, (at, s) =>
        {
            if (GUI.Button(new Rect(at.x, at.y, 100, at.height), "Выбрать", button)) typed = s.name;
            DrawDelete(new Rect(at.x + 108, at.y, 100, at.height), s);
        });
        if (GUI.Button(new Rect(r.x, r.yMax - 34, r.width, 34), "Назад", button)) Back();
    }

    void DrawLoad()
    {
        float h = ListHeight + 40f;
        var r = Frame("Загрузить", 680f, h + 122f);
        SaveInfo pick = null;
        DrawList(new Rect(r.x, r.y, r.width, h), list, (at, s) =>
        {
            GUI.enabled = s.broken == null;
            if (GUI.Button(new Rect(at.x, at.y, 100, at.height), "Загрузить", button)) pick = s;
            GUI.enabled = true;
            DrawDelete(new Rect(at.x + 108, at.y, 100, at.height), s);
        });
        if (GUI.Button(new Rect(r.x, r.yMax - 34, r.width, 34), "Назад", button)) { Back(); return; }
        if (pick == null) return;
        Close();
        Load(pick.path);
    }

    void DrawNewWorld()
    {
        var r = Frame("Новый мир", 440f, 210f);
        GUI.Label(new Rect(r.x, r.y, r.width, 60), "Мир создаётся заново, каждый раз другой: постройки, склады, монеты и улучшения начнутся с нуля.", text);
        if (GUI.Button(new Rect(r.x, r.yMax - 84, r.width, 36), "<color=#ffb060>Начать заново</color>", button)) { Close(); NewWorld(); return; }
        if (GUI.Button(new Rect(r.x, r.yMax - 40, r.width, 36), "Назад", button)) Back();
    }
}
