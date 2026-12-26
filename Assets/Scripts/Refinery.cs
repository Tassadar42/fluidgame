using System;
using System.Collections.Generic;
using UnityEngine;

/// Oil: the column that boils it into fractions and the burner that makes heat of them.
/// - Column: 8 x 32 cubes, a boiler at the bottom that the player heats from below by whatever burns: its bottom are real cubes
///   and it reads their temperature. Oil comes by a pipe on one side; gas, petrol, diesel and fuel oil go out on the other,
///   the lightest highest, 1 : 2 : 3 : 4. Any outlet that is full stops it. Boiling takes its heat from the bottom.
/// - Burner: 4 x 2 cubes, fuel by a pipe, flames as wide as itself that heat the first solid over them (FlameK).
///   It can hold a temperature: under a column it does so by itself.
public partial class MachineSystem
{
    public const int ColumnW = 8, ColumnH = 32, BrickY = 8, BurnerW = 4, BurnerH = 2;
    /// From the bottom up, as the outlets are: what ten cubes of oil make.
    public static readonly int[] Fractions = { Mat.Mazut, Mat.Diesel, Mat.Petrol, Mat.OilGas };
    public static readonly int[] Shares = { 4, 3, 2, 1 };
    static readonly int[] OutletY = { 4, 12, 20, 28 };
    static readonly float[] OutTemp = { 120f, 90f, 60f, 40f };          // they have warmed the oil that comes in
    public const float ColumnWarm = 340f, ColumnBest = 400f, ColumnHot = 480f, ColumnRate = 4f, SettleSeconds = 10f, BoilHeat = 900f;
    const int ColumnBatch = 20, ColumnTank = 100, OilTank = 60, FuelTank = 40;
    public const float BurnerPower = 12000f;        // heat a second at full flame: as 60 cubes of burning lump coal
    const float BurnerSpan = 40f;                   // the flame goes down over the last degrees before its limit
    public const int LimitAuto = 0, LimitNone = -1;

    /// What burns in it: the flame's temperature and the heat of a cube (coal: 40000).
    public static readonly (int mat, float flame, float heat)[] Fuels = { (Mat.Mazut, 1700f, 44000f), (Mat.OilGas, 1900f, 30000f), (Mat.Petrol, 1950f, 36000f), (Mat.Diesel, 2000f, 40000f) };
    static (int mat, float flame, float heat) FuelOf(int mat) => Array.Find(Fuels, f => f.mat == mat);

    readonly List<FluidSim.FlameGpu> flames = new List<FluidSim.FlameGpu>();

    static bool ColumnBody(int x, int y) => y < 2 || y == ColumnH - 1 || x == 0 || x == ColumnW - 1;

    static void LayoutRefinery(Machine m)
    {
        int near = m.mirrored ? 3 : 1, far = 4 - near;
        if (m.kind == MachineKind.Column)
        {
            m.fluids.Add(new FluidPort { at = new Vector2Int(m.origin.x + (m.mirrored ? ColumnW : 0), m.origin.y + 5), dir = near, mask = 1ul << Mat.Oil, cap = OilTank, name = "Нефть" });
            for (int k = 0; k < Fractions.Length; k++)
                m.fluids.Add(new FluidPort { at = new Vector2Int(m.origin.x + (m.mirrored ? 0 : ColumnW), m.origin.y + OutletY[k]), dir = far, output = true, cap = ColumnTank, head = 5f, name = MaterialDB.Names[Fractions[k]] });
        }
        else if (m.kind == MachineKind.Burner)
        {
            ulong mask = 0;
            foreach (var f in Fuels) mask |= 1ul << f.mat;
            m.fluids.Add(new FluidPort { at = new Vector2Int(m.origin.x + (m.mirrored ? BurnerW : 0), m.origin.y + 1), dir = near, mask = mask, cap = FuelTank, name = "Топливо" });
        }
    }

    // ------------------------------------------------------------ the column
    void UpdateColumn(Machine m, float dt)
    {
        var c = m.column;
        c.rate = Mathf.MoveTowards(c.rate, GameClock.Now - c.workedAt < 1.5f ? c.now : 0f, dt * 4f);
        if (m.site != null) { c.status = "Перестраивается"; return; }
        if (GameClock.Now >= c.readAt)
        {
            c.readAt = GameClock.Now + 0.25f;
            for (int k = 0; k < 3; k++)
            {
                int i = k;
                sim.ReadCellTemp((m.origin.x + 1 + 3 * k - k / 2) * Cube, m.origin.y * Cube, t => c.at[i] = t);
            }
        }
        c.temp = (c.at[0] + c.at[1] + c.at[2]) / 3f;
        var oil = m.fluids[0].tank;
        bool hot = c.temp >= ColumnWarm;
        c.over = c.temp > ColumnHot;
        c.settled = Mathf.Clamp(c.settled + (hot && oil.Total > 0 ? dt : hot ? 0f : -dt), 0f, SettleSeconds);
        int full = -1;
        for (int k = 0; k < Fractions.Length; k++) if (m.fluids[1 + k].tank.Total + ColumnBatch > m.fluids[1 + k].cap) full = k;
        if (!hot) { c.status = $"Холодная: {c.temp:0} °C, нефть кипит с {ColumnWarm:0}. Грейте дно снизу"; return; }
        if (full >= 0) { m.lacks = $"Колонна стоит: {MaterialDB.Names[Fractions[full]].ToLowerInvariant()} некуда девать"; c.status = $"<color=#ffc060>{MaterialDB.Names[Fractions[full]]} некуда девать</color>: выход полон, колонна стоит"; return; }
        if (oil.Total < ColumnBatch && c.budget < 1f) { c.status = "Горячая, ждёт нефти"; return; }
        if (c.settled < SettleSeconds) { c.status = $"Пары расходятся по тарелкам: {Mathf.CeilToInt(SettleSeconds - c.settled)} с"; return; }
        float rate = ColumnRate * Mathf.Lerp(0.1f, 1f, (c.temp - ColumnWarm) / (ColumnBest - ColumnWarm));
        c.budget = Mathf.Min(c.budget + rate * FluidSim.PartPerCube * dt, ColumnBatch * 2f);
        c.boil += rate * BoilHeat * dt;
        while (c.budget >= ColumnBatch && oil.Total >= ColumnBatch)
        {
            for (int left = ColumnBatch; left > 0;) left -= oil.Take(left, out _, out _);
            c.budget -= ColumnBatch;
            // too hot: the light ones crack and half of them ends as fuel oil
            int rest = ColumnBatch;
            for (int k = Fractions.Length - 1; k >= 0; k--)
            {
                int n = k == 0 ? rest : ColumnBatch / 10 * Shares[k] / (c.over ? 2 : 1);
                rest -= n;
                m.fluids[1 + k].tank.Put(Fractions[k], n, OutTemp[k]);
            }
            c.made += ColumnBatch;
            c.now = rate;
            c.workedAt = GameClock.Now;
            bool room = true;
            for (int k = 0; k < Fractions.Length; k++) room &= m.fluids[1 + k].tank.Total + ColumnBatch <= m.fluids[1 + k].cap;
            if (!room) break;
        }
        c.status = c.over ? $"<color=#ff8060>Перегрев: {c.temp:0} °C</color> — лёгкого вдвое меньше, остальное в мазут" : $"Работает: {rate:0.0} куб./с";
    }

    // ------------------------------------------------------------ the burner
    void UpdateBurner(Machine m, float dt)
    {
        var b = m.burner;
        if (m.site != null) { b.status = "Перестраивается"; b.level = 0f; return; }
        int cx = m.origin.x + BurnerW / 2, top = m.origin.y + BurnerH;
        if (GameClock.Now >= b.lookAt)
        {
            b.lookAt = GameClock.Now + 1f;
            var over = List.Find(o => o.kind == MachineKind.Column && o.origin.x <= cx && cx < o.origin.x + ColumnW && o.origin.y >= top && o.origin.y <= top + 10);
            b.auto = over != null ? Mathf.RoundToInt((ColumnBest + ColumnHot) * 0.5f) : LimitNone;
            sim.ReadBlock(cx, top, 1, 10, (mats, flags) =>
            {
                int y = Array.FindIndex(mats, q => q != 0 && !MaterialDB.IsPowder((int)q));      // not the ash that fell on it
                if (y < 0) y = Array.FindIndex(mats, q => q != 0);
                b.above = y < 0 ? -1 : top + y;
            });
        }
        if (GameClock.Now >= b.readAt && b.above >= 0)
        {
            b.readAt = GameClock.Now + 0.25f;
            sim.ReadCellTemp(cx * Cube, b.above * Cube, t => b.temp = t);
        }
        int limit = b.limit == LimitAuto ? b.auto : b.limit;
        float want = !b.on || m.Off ? 0f : limit == LimitNone || b.above < 0 ? 1f : Mathf.Clamp01((limit - b.temp) / BurnerSpan);
        if (want > 0f && b.heat <= 0f)
        {
            int n = m.fluids[0].tank.Take(1, out int mat, out _);
            if (n > 0) { b.fuel = mat; b.heat += FuelOf(mat).heat / FluidSim.PartPerCube; }
        }
        if (b.heat <= 0f && want > 0f) { b.level = 0f; b.status = "Нет топлива: подведите трубу"; m.lacks = "Горелка погасла: нет топлива"; return; }
        b.level = Mathf.MoveTowards(b.level, want, dt * 1.5f);
        b.heat -= b.level * BurnerPower * dt;
        b.used += b.level * BurnerPower * dt / FuelOf(b.fuel).heat;
        b.status = !b.on ? "Выключена" : m.Off ? "Выключена сигналом" : b.level > 0.02f ? $"Горит {MaterialDB.Names[b.fuel].ToLowerInvariant()}: {b.level * 100f:0}% пламени" : $"Держит {limit} °C";
    }

    /// Flames that burn now and the heat that boiling takes, for this tick.
    void RunFlames(float dt)
    {
        flames.Clear();
        foreach (var m in List)
            if (m.burner != null && m.burner.level > 0.02f && m.site == null)
                flames.Add(new FluidSim.FlameGpu { x0 = m.origin.x, x1 = m.origin.x + BurnerW - 1, y = m.origin.y + BurnerH, heat = m.burner.level * BurnerPower * dt, temp = FuelOf(m.burner.fuel).flame });
        int burners = flames.Count;
        foreach (var m in List)
            if (m.column != null && m.site == null)
            {
                flames.Add(new FluidSim.FlameGpu { x0 = m.origin.x, x1 = m.origin.x + ColumnW - 1, y = m.origin.y, heat = -m.column.boil, temp = 100f });
                m.column.boil = 0f;
            }
        sim.SetFlames(flames, burners);
    }

    /// Burners light up what is around them, as lamps do.
    public void FlameEyes(List<Vector4> into)
    {
        foreach (var m in List) if (m.burner != null && m.burner.level > 0.02f) into.Add(new Vector4(m.origin.x + 1, m.origin.y + BurnerH, 26f, 0f));
    }

    public int FlamesLit { get { int s = 0; foreach (var m in List) if (m.burner != null && m.burner.level > 0.02f) s++; return s; } }

    // ------------------------------------------------------------ drawing
    void DrawColumn(Machine m)
    {
        if (Event.current.type != EventType.Repaint) return;
        var c = m.column;
        float x = m.origin.x * Cube, y = m.origin.y * Cube;
        var all = Gfx.WorldRect(x, y, x + ColumnW * Cube, y + ColumnH * Cube);
        if (all.xMax < 0 || all.x > Screen.width || all.yMax < 0 || all.y > Screen.height) return;
        float fill = c.settled / SettleSeconds, run = c.rate / ColumnRate;
        // the boiler: oil that bubbles, red-hot bottom
        float oil = Mathf.Clamp01(m.fluids[0].tank.Total / (float)OilTank);
        Color dark = MatColor(Mat.Oil);
        Gfx.Fill(Gfx.WorldRect(x + 4f, y + 5f, x + 12f, y + 5f + 7f * Mathf.Max(0.06f, oil)), new Color(dark.r, dark.g, dark.b, 0.95f));
        if (c.temp > ColumnWarm && oil > 0f && Gfx.Ppc > 2f)
            for (int k = 0; k < 6; k++)
            {
                float t = Mathf.Repeat(GameClock.Now * (0.7f + 0.13f * k) + k * 0.37f, 1f), bx = x + 5f + k * 1.2f;
                Gfx.Fill(Gfx.WorldRect(bx, y + 5f + 7f * oil * t, bx + 0.6f, y + 5.6f + 7f * oil * t), new Color(0.75f, 0.6f, 0.35f, 0.8f * (1f - t)));
            }
        // trays: each fraction settles at its own height once the vapours have got there
        for (int k = 0; k < Fractions.Length; k++)
        {
            float wy = y + (OutletY[k] - 1) * Cube + (k == 0 ? 8f : 0f), rise = Mathf.Clamp01(fill * 4f - k);
            Color col = MatColor(Fractions[k]);
            float level = Mathf.Clamp01(m.fluids[1 + k].tank.Total / (float)ColumnTank);
            Gfx.Fill(Gfx.WorldRect(x + 4f, wy + 0.4f, x + 12f, wy + 0.4f + 4.6f), new Color(col.r, col.g, col.b, 0.16f + 0.22f * rise));
            Gfx.Fill(Gfx.WorldRect(x + 4f, wy + 0.4f, x + 12f, wy + 0.4f + 4.6f * level), new Color(col.r, col.g, col.b, 0.95f));
            if (run > 0.02f && rise > 0f && Gfx.Ppc > 2f)
                for (int d = 0; d < 3; d++)
                {
                    float t = Mathf.Repeat(GameClock.Now * 0.8f + d * 0.33f + k * 0.21f, 1f);
                    Gfx.Fill(Gfx.WorldRect(x + 5f + d * 2.6f, wy + t * 4.6f, x + 5.8f + d * 2.6f, wy + t * 4.6f + 0.8f), new Color(1f, 1f, 1f, 0.28f * (1f - t)));
                }
        }
        // the gauge by the boiler
        float g = Mathf.InverseLerp(0f, 600f, c.temp);
        Gfx.Fill(Gfx.WorldRect(x + 1.0f, y + 5f, x + 2.4f, y + 13f), new Color(0.05f, 0.06f, 0.08f, 0.95f));
        Gfx.Fill(Gfx.WorldRect(x + 1.3f, y + 5.2f, x + 2.1f, y + 5.2f + 7.6f * g), c.over ? new Color(1f, 0.35f, 0.2f) : c.temp >= ColumnWarm ? new Color(0.45f, 0.95f, 0.45f) : new Color(0.55f, 0.75f, 1f));
    }

    void DrawBurner(Machine m)
    {
        var b = m.burner;
        if (Event.current.type != EventType.Repaint || Gfx.Ppc < 1.5f) return;
        float x = m.origin.x * Cube, y = m.origin.y * Cube, level = m.fluids[0].tank.Total / (float)FuelTank;
        Color col = m.fluids[0].tank.First != 0 ? MatColor(m.fluids[0].tank.First) : new Color(0.1f, 0.1f, 0.12f);
        Gfx.Fill(Gfx.WorldRect(x + 2.4f, y + 0.8f, x + 2.4f + 3.2f * Mathf.Clamp01(level), y + 1.6f), col);
        for (int k = 0; k < 3; k++)
        {
            float a = b.level * (0.7f + 0.3f * Mathf.PerlinNoise(GameClock.Look * 8f, k * 5.3f));
            if (a > 0.02f) Gfx.Fill(Gfx.WorldRect(x + 1.1f + k * 2.2f, y + 3.1f, x + 2.5f + k * 2.2f, y + 3.9f), Color.Lerp(new Color(0.5f, 0.12f, 0.04f), new Color(1f, 0.85f, 0.45f), a));
        }
    }

    // ------------------------------------------------------------ panels
    void ColumnPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var c = m.column;
        var r = PanelRect(m, 400f, 276f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), "<b>Нефтяная колонна</b>", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 20), c.status, small);
        // the thermometer of its bottom, 0..600
        var bar = new Rect(r.x + 14, r.y + 62, r.width - 28, 12);
        float X(float t) => bar.x + bar.width * Mathf.Clamp01(t / 600f);
        Gfx.Fill(bar, new Color(0.25f, 0.32f, 0.42f));
        Gfx.Fill(new Rect(X(ColumnWarm), bar.y, X(ColumnBest) - X(ColumnWarm), bar.height), new Color(0.35f, 0.55f, 0.30f));
        Gfx.Fill(new Rect(X(ColumnBest), bar.y, X(ColumnHot) - X(ColumnBest), bar.height), new Color(0.35f, 0.78f, 0.35f));
        Gfx.Fill(new Rect(X(ColumnHot), bar.y, bar.xMax - X(ColumnHot), bar.height), new Color(0.80f, 0.28f, 0.20f));
        Gfx.Frame(bar, new Color(0f, 0f, 0f, 0.8f));
        Gfx.Fill(new Rect(X(c.temp) - 2f, bar.y - 4f, 4f, bar.height + 8f), Color.white);
        GUI.Label(new Rect(Mathf.Clamp(X(c.temp) - 30, bar.x, bar.xMax - 60), bar.y - 19, 60, 16), $"<b>{c.temp:0} °C</b>", Middle(small));
        foreach (float t in new[] { ColumnWarm, ColumnBest, ColumnHot }) GUI.Label(new Rect(X(t) - 20, bar.yMax + 2, 40, 16), $"<color=#aaa>{t:0}</color>", Middle(small));
        // what is in it: the lightest on top, as in the column
        float y = r.y + 100;
        for (int k = Fractions.Length; k >= 0; k--)
        {
            var f = m.fluids[k];
            int mat = k == 0 ? Mat.Oil : Fractions[k - 1];
            Color col = MatColor(mat);
            if (k == 0) y += 4;
            GUI.Label(new Rect(r.x + 14, y, 150, 20), k == 0 ? "<b>Нефть</b> на входе" : $"<b>{MaterialDB.Names[mat]}</b> <color=#aaa>{Shares[k - 1] * 10}%</color>", small);
            var b = new Rect(r.x + 160, y + 4, 90, 10);
            Gfx.Fill(b, new Color(0f, 0f, 0f, 0.6f));
            Gfx.Fill(new Rect(b.x, b.y, b.width * Mathf.Clamp01(f.tank.Total / (float)f.cap), b.height), col);
            bool full = k > 0 && f.tank.Total + ColumnBatch > f.cap;
            GUI.Label(new Rect(b.xMax + 8, y, 130, 20), k == 0 ? (f.tank.Total == 0 ? "<color=#ffc060>пусто</color>" : $"{Fluid.Cubes(f.tank.Total)} куб.") : f.blocked != null ? $"<color=#ffc060>{(f.blocked.StartsWith("Труба") ? "труба не течёт" : "слишком горяч")}</color>" : full ? "<color=#ffc060>полон — нужна труба</color>" : $"{Fluid.Cubes(f.tank.Total)} куб.", small);
            y += 21;
        }
        GUI.Label(new Rect(r.x + 10, r.yMax - 60, r.width - 20, 22), "<color=#aaa>Лишний газ сожжёт открытый конец трубы</color>", small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }

    static readonly (string name, int limit)[] Limits = { ("Сама", LimitAuto), ("110 °C", 110), ("430 °C", 430), ("1200 °C", 1200), ("Без предела", LimitNone) };

    void BurnerPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var b = m.burner;
        var r = PanelRect(m, 400f, 168f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), "<b>Горелка</b>", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 20), b.status, small);
        int mat = m.fluids[0].tank.First != 0 ? m.fluids[0].tank.First : b.heat > 0f ? b.fuel : 0;
        GUI.Label(new Rect(r.x + 10, r.y + 50, r.width - 20, 20), mat == 0 ? "<color=#aaa>Топливо: мазут, газ, бензин или дизель</color>" : $"<color=#aaa>{MaterialDB.Names[mat]}, пламя {FuelOf(mat).flame:0} °C, в баке {Fluid.Cubes(m.fluids[0].tank.Total)} куб.</color>", small);
        GUI.Label(new Rect(r.x + 10, r.y + 74, r.width - 20, 20), b.above < 0 ? "Греть до <color=#aaa>(над ней пока ничего нет)</color>:" : $"Греть до <color=#aaa>(сейчас над ней {b.temp:0} °C)</color>:", small);
        float w = (r.width - 20f - 4f * (Limits.Length - 1)) / Limits.Length;
        for (int k = 0; k < Limits.Length; k++)
        {
            var prev = GUI.backgroundColor;
            GUI.backgroundColor = b.limit == Limits[k].limit ? new Color(1f, 0.8f, 0.35f) : Color.white;
            if (GUI.Button(new Rect(r.x + 10 + k * (w + 4f), r.y + 96, w, 26), $"<size=11>{Limits[k].name}</size>", number)) b.limit = Limits[k].limit;
            GUI.backgroundColor = prev;
        }
        if (GUI.Button(new Rect(r.x + 10, r.yMax - 34, 120, 26), b.on ? "Выключить" : "Включить")) b.on = !b.on;
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }

    GUIStyle middleLabel;
    GUIStyle Middle(GUIStyle small) => middleLabel ??= new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
}

public class Column
{
    public float temp = 20f, settled, budget, rate;     // rate: cubes a second, smoothed, for people
    public float boil;                                  // heat it has used and not yet taken from its bottom
    public bool over;
    public int made;                                    // particles of oil gone through
    public readonly float[] at = { 20f, 20f, 20f };
    public float readAt, workedAt = -9f, now;
    public string status = "";
}

public class Burner
{
    public bool on = true;
    public int limit = MachineSystem.LimitAuto, auto = MachineSystem.LimitNone;
    public float level, heat, temp = 20f;               // heat: what is left of the particle that burns
    public int fuel = Mat.Mazut, above = -1;            // above: the row of what it heats
    public double used;                                 // cubes of fuel (tests)
    public float lookAt, readAt;
    public string status = "";
}
