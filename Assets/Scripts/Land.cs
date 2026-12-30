using System;
using System.Collections.Generic;
using UnityEngine;

/// Whose land it is. The world is cut into plots from its bottom to the sky; the one in the middle belongs to the player,
/// on the others nothing can be built until they are bought, one after another outwards, so that his land stays in one piece. Digging down costs nothing: who asks always gives the cube, not
/// only its column, so that plots can be cut by depth as well some day (then `PlotAt` is the place).
public class Land : ISaved
{
    /// Cubes: the first plot is about a screen at the smallest zoom, the others are half of it. Together they fill the world.
    public const int HomeW = 768, PlotW = 384;
    public const int Side = (FluidSim.CubesW - HomeW) / 2 / PlotW;       // plots on each side of the first one
    public const int Count = 2 * Side + 1, Home = Side;
    public const int HomeFrom = (FluidSim.CubesW - HomeW) / 2, HomeTo = HomeFrom + HomeW;

    readonly bool[] owned = new bool[Count];
    readonly Market market;

    /// Nobody is asked: tests and films build where they like.
    public bool Everywhere;
    /// Plots paid for: every further one costs more, wherever it lies.
    public int Bought { get; private set; }

    static readonly int[] First = { 200, 1000, 5000 };
    const int Step = 5000;
    public static int PriceOf(int bought) => bought < First.Length ? First[bought] : First[First.Length - 1] + (bought - First.Length + 1) * Step;
    public int Price => PriceOf(Bought);

    public Land(Market market) { this.market = market; Clear(); }

    public void Clear()
    {
        Array.Clear(owned, 0, Count);
        owned[Home] = true;
        Bought = 0;
        Asked = -1;
    }

    /// -1: off the world.
    public static int PlotAt(Vector2Int cube) =>
        cube.x < 0 || cube.x >= FluidSim.CubesW ? -1 : cube.x < HomeFrom ? cube.x / PlotW : cube.x < HomeTo ? Home : Home + 1 + (cube.x - HomeTo) / PlotW;
    /// Its columns, cubes.
    public static (int from, int to) Span(int plot) =>
        plot < Home ? (plot * PlotW, (plot + 1) * PlotW) : plot == Home ? (HomeFrom, HomeTo) : (HomeTo + (plot - Home - 1) * PlotW, HomeTo + (plot - Home) * PlotW);

    bool Has(int plot) => plot < 0 || owned[plot];
    public bool Owns(Vector2Int cube) => Everywhere || Has(PlotAt(cube));

    /// The first cube of a rectangle that is not the player's, null: all of it is.
    public Vector2Int? Foreign(RectInt r)
    {
        if (Everywhere) return null;
        for (int x = r.xMin; ; x += PlotW / 2)           // no plot is narrower
        {
            var q = new Vector2Int(Mathf.Min(x, r.xMax - 1), r.yMin);
            if (!Has(PlotAt(q))) return q;
            if (x >= r.xMax - 1) return null;
        }
    }

    /// Only the nearest one on each side: all between it and the first plot is the player's.
    public bool ForSale(int plot)
    {
        if (Has(plot)) return false;
        int side = plot < Home ? 1 : -1;
        for (int i = plot + side; i != Home; i += side) if (!owned[i]) return false;
        return true;
    }

    /// Pays for it; false if it is not for sale yet or there are not enough coins.
    public bool Buy(int plot)
    {
        if (!ForSale(plot) || !market.Spend(Price)) return false;
        owned[plot] = true;
        Bought++;
        return true;
    }

    /// A game from before land was sold: what has something built on it is the player's.
    public void Adopt(IEnumerable<RectInt> built)
    {
        foreach (var r in built)
            for (var q = Foreign(r); q != null; q = Foreign(r)) owned[PlotAt(q.Value)] = true;
    }

    // ------------------------------------------------------------ saved games
    public string Id => "land";
    public int Version => 1;

    /// Columns rather than numbers of plots: they may be cut another way later.
    public void Write(SaveWriter w)
    {
        w.Write(Bought);
        int n = 0;
        for (int i = 0; i < Count; i++) if (i != Home && owned[i]) n++;
        w.Write(n);
        for (int i = 0; i < Count; i++) if (i != Home && owned[i]) { var (from, to) = Span(i); w.Write(from); w.Write(to); }
    }

    public void Read(SaveReader r)
    {
        Clear();
        Bought = r.ReadInt32();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            int plot = PlotAt(new Vector2Int((r.ReadInt32() + r.ReadInt32()) / 2, 0));
            if (plot >= 0) owned[plot] = true;
        }
    }

    // ------------------------------------------------------------ the question
    public int Asked { get; private set; } = -1;
    public bool Asking => Asked >= 0;
    public void Ask(Vector2Int cube) { int p = PlotAt(cube); if (!Everywhere && !Has(p)) Asked = p; }
    public void Close() => Asked = -1;

    public Action<int> Sold = _ => { };                  // which plot

    public void Accept()
    {
        int plot = Asked;
        if (!Buy(plot)) return;
        Asked = -1;
        Sold(plot);
    }

    static readonly Color Gold = new Color(1f, 0.8f, 0.35f);
    GUIStyle title, text, button, sign;

    void Styles()
    {
        if (title != null) return;
        title = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, richText = true, alignment = TextAnchor.MiddleCenter };
        text = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true, wordWrap = true };
        button = new GUIStyle(GUI.skin.button) { fontSize = 15, fontStyle = FontStyle.Bold, richText = true };
        sign = new GUIStyle(text) { fontSize = 13, alignment = TextAnchor.MiddleCenter, wordWrap = false };
    }

    /// The window over the world, on the scale of the panels.
    public void DrawQuestion()
    {
        if (!Asking) return;
        Styles();
        Gfx.Fill(new Rect(0, 0, Ui.W, Ui.H), new Color(0.02f, 0.03f, 0.05f, 0.5f));
        bool sale = ForSale(Asked);
        float W = 430f, H = sale ? 236f : 176f;
        var r = new Rect((Ui.W - W) * 0.5f, Mathf.Max(8f, (Ui.H - H) * 0.42f), W, H);
        Gfx.Fill(r, new Color(0.08f, 0.09f, 0.115f, 0.97f));
        Gfx.Frame(r, new Color(Gold.r, Gold.g, Gold.b, 0.7f), 2f);
        GUI.Label(new Rect(r.x, r.y + 12, r.width, 30), "Чужая земля", title);
        if (!sale)
        {
            GUI.Label(new Rect(r.x + 24, r.y + 52, W - 48, 64), $"Этот участок пока не продаётся: землю покупают подряд, от своей. Сначала купите соседний участок {(Asked < Home ? "слева" : "справа")} от вашей земли, он стоит {Price} мон.", text);
            if (GUI.Button(new Rect(r.x + (W - 170) * 0.5f, r.yMax - 52, 170, 36), "Понятно", button)) Close();
            return;
        }
        int lack = Price - market.Coins;
        GUI.Label(new Rect(r.x + 24, r.y + 52, W - 48, 44), "Для строительства на этой земле вам надо купить её в собственность.", text);
        GUI.Label(new Rect(r.x + 24, r.y + 98, W - 48, 22), $"Участок {(Asked < Home ? "слева" : "справа")}: {PlotW / BuildCatalog.N} блоков в ширину, глубина любая.", text);
        GUI.Label(new Rect(r.x + 24, r.y + 130, W - 48, 24), $"Цена: <b><color=#ffd860>{Price} мон.</color></b>   У вас {market.Coins}"
            + (lack > 0 ? $"   <color=#ff9a7a>не хватает {lack}</color>" : ""), text);
        bool was = GUI.enabled;
        GUI.enabled = was && lack <= 0;
        if (GUI.Button(new Rect(r.x + 24, r.yMax - 58, 200, 38), $"Купить за {Price}", button)) Accept();
        GUI.enabled = was;
        if (GUI.Button(new Rect(r.xMax - 24 - 170, r.yMax - 58, 170, 38), "Не сейчас", button)) Close();
    }

    // ------------------------------------------------------------ the world
    /// Land that is not the player's lies in a shade, with a sign over the ground. `at`: what the mouse points at, null: at a panel.
    public void DrawWorld(Vector2Int? at)
    {
        if (Everywhere || Event.current.type != EventType.Repaint) return;
        Styles();
        const float C = FluidSim.Cube;
        int hot = at is Vector2Int q ? PlotAt(q) : -1;
        for (int i = 0; i < Count; i++)
        {
            if (owned[i]) continue;
            var (from, to) = Span(i);
            var r = Gfx.WorldRect(from * C, 0f, to * C, FluidSim.GridH);
            float x0 = Mathf.Max(0f, r.xMin), x1 = Mathf.Min(Screen.width, r.xMax);
            if (x1 <= x0) continue;
            bool sale = ForSale(i), on = i == hot && sale;
            Gfx.Fill(new Rect(x0, 0, x1 - x0, Screen.height), on ? new Color(0.16f, 0.14f, 0.05f, 0.34f) : new Color(0.03f, 0.05f, 0.11f, 0.42f));
            for (int side = 0; side < 2; side++)          // the border: a dashed line
            {
                float x = side == 0 ? r.xMin : r.xMax;
                if (x < -2f || x > Screen.width + 2f) continue;
                for (float y = Mathf.Repeat(r.yMax, 26f) - 26f; y < Screen.height; y += 26f) Gfx.Fill(new Rect(x - 1f, y, 2f, 15f), new Color(Gold.r, Gold.g, Gold.b, on ? 0.9f : 0.45f));
            }
            var words = new GUIContent("<b>Чужая земля</b>\n" + (sale ? $"<color=#ffd860>{Price} мон.</color> — нажмите, чтобы купить" : "<color=#aaa>сначала купите соседний участок</color>"));
            var size = sign.CalcSize(words) + new Vector2(20, 10);
            if (x1 - x0 < size.x + 16f) continue;
            int ground = ScenePresets.World != null ? ScenePresets.World.top[(from + to) / 2] : FluidSim.CubesH / 2;
            float mid = Mathf.Clamp((r.xMin + r.xMax) * 0.5f, x0 + size.x * 0.5f + 8f, x1 - size.x * 0.5f - 8f);
            float top = Mathf.Clamp(Gfx.ToGui(new Vector2(0, (ground + 40) * C)).y, 90f * Ui.Scale, Mathf.Max(90f * Ui.Scale, Screen.height - 260f * Ui.Scale));
            var box = new Rect(mid - size.x * 0.5f, top, size.x, size.y);
            Gfx.Fill(box, new Color(0.06f, 0.07f, 0.09f, on ? 0.9f : 0.7f));
            Gfx.Frame(box, new Color(Gold.r, Gold.g, Gold.b, on ? 0.95f : 0.4f), 1f);
            GUI.Label(box, words, sign);
        }
    }

    public string Hint(Vector2Int cube) => ForSale(PlotAt(cube)) ? $"<color=#ffb060>чужая земля: сначала купите её, {Price} мон.</color>" : "<color=#ffb060>чужая земля: сначала купите соседний участок</color>";
}
