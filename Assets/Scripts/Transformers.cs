using UnityEngine;

/// State of a transformer. It stands between two nets, its low and its high side a step of voltage apart, and lets power
/// through whichever way it is needed (PowerGrid.cs).
public class Transformer
{
    /// Why nothing goes through it.
    public enum Why { None, Open, Off, Short, TooHigh, Clash }
    public readonly Machine m;
    public readonly Terminal low, high;
    public Why why = Why.Open;
    public float watts, loss;            // watts: from the low side to the high one
    public float heat;                   // 1: its windings melt
    public Transformer(Machine m) { this.m = m; low = new Terminal(m, 0); high = new Terminal(m, 1); }

    public static string Say(Why w) => w switch
    {
        Why.Open => "нужны провода с обеих сторон",
        Why.Off => "выключен",
        Why.Short => "стороны замкнуты друг на друга",
        Why.TooHigh => "такое напряжение не держит",
        Why.Clash => "стороны не сходятся",
        _ => "",
    };
}

/// Of iron with copper windings, up to 500 V, or of steel with gold ones, for either step and much more power.
public partial class PowerSystem
{
    /// The highest level its high side can stand at.
    public static int TopOf(int mat) => mat == Mat.Steel ? 2 : 1;
    public static float WattsOf(int mat) => mat == Mat.Steel ? 2000f : 300f;

    /// Its clamps are on top; `mirrored`: the high side is on the left.
    public static Vector2 TrafoClamp(Vector2Int origin, bool mirrored, int side) =>
        new Vector2(origin.x + ((side == 0) != mirrored ? 1.5f : MachineSystem.TrafoW - 1.5f), origin.y + MachineSystem.TrafoH + (side == 0 ? 0.6f : 1.4f)) * C;
}

public partial class MachineSystem
{
    public const int TrafoW = 2 * N, TrafoH = 6;        // cubes

    public static void DrawTrafoBody(Vector2Int o, bool mirrored, int mat, float alpha, float work = 0f, float heat = 0f)
    {
        const float W = TrafoW * Cube, H = TrafoH * Cube;
        float x = o.x * Cube, y = o.y * Cube;
        Rect R(float x0, float y0, float x1, float y1) => mirrored ? Gfx.WorldRect(x + W - x1, y + y0, x + W - x0, y + y1) : Gfx.WorldRect(x + x0, y + y0, x + x1, y + y1);
        var whole = R(0f, 0f, W, H);
        if (Event.current.type != EventType.Repaint || whole.xMax < 0 || whole.x > Screen.width || whole.yMax < 0 || whole.y > Screen.height) return;
        bool strong = mat == Mat.Steel;
        Color A(float r, float g, float b, float k = 1f) => new Color(r * k, g * k, b * k, alpha);
        Color Winding(float k) => strong ? A(0.95f, 0.74f, 0.27f, k) : A(0.84f, 0.49f, 0.29f, k);
        var tank = strong ? new Vector3(0.34f, 0.42f, 0.55f) : new Vector3(0.40f, 0.43f, 0.46f);
        Gfx.Fill(whole, A(tank.x, tank.y, tank.z, 0.62f));
        for (int k = 0; k < 8; k++) Gfx.Fill(R(0.35f + 2f * k, 0.9f, 1.15f + 2f * k, H - 1.5f), A(tank.x, tank.y, tank.z, 0.9f));     // ribs that cool it
        Gfx.Fill(R(0f, H - 1.3f, W, H), A(tank.x, tank.y, tank.z, 1.35f));
        Gfx.Fill(R(0f, 0f, W, 0.8f), A(0.14f, 0.17f, 0.22f));
        // a window on the core: few thick turns on the low side, many thin ones on the high side
        Gfx.Fill(R(1.6f, 1.7f, W - 1.6f, H - 2.2f), A(0.05f, 0.07f, 0.10f));
        Gfx.Fill(R(2.2f, 2.2f, W - 2.2f, H - 2.7f), A(0.50f, 0.55f, 0.62f, 0.8f));
        Gfx.Fill(R(5.2f, 3.6f, W - 5.2f, H - 4.1f), A(0.05f, 0.07f, 0.10f));
        float glow = 1f + 0.35f * work * (0.5f + 0.5f * Mathf.Sin(GameClock.Look * 12f));
        for (int k = 0; k < 3; k++) Gfx.Fill(R(1.9f, 3.0f + 1.8f * k, 5.6f, 4.2f + 1.8f * k), Winding(glow));
        for (int k = 0; k < 7; k++) Gfx.Fill(R(W - 5.6f, 2.8f + 0.8f * k, W - 1.9f, 3.25f + 0.8f * k), Winding(glow));
        if (heat > 0.3f) Gfx.Fill(R(1.6f, 1.7f, W - 1.6f, H - 2.2f), new Color(1f, 0.35f, 0.1f, alpha * 0.6f * Mathf.InverseLerp(0.3f, 1f, heat)));
        // insulators: the higher the voltage, the longer
        void Bushing(float u, int rings)
        {
            for (int k = 0; k < rings; k++) Gfx.Fill(R(u - 1.1f, H + 0.55f * k, u + 1.1f, H + 0.55f * k + 0.35f), A(0.86f, 0.84f, 0.78f));
            Gfx.Fill(R(u - 0.55f, H, u + 0.55f, H + 0.55f * rings), A(0.70f, 0.68f, 0.62f));
            Gfx.Fill(R(u - 0.7f, H + 0.55f * rings - 0.1f, u + 0.7f, H + 0.55f * rings + 0.5f), Winding(1f));
        }
        Bushing(3f, 1); Bushing(W - 3f, 4);
        Gfx.Frame(whole, A(0.06f, 0.08f, 0.12f), Mathf.Max(1f, 0.25f * Gfx.Ppc));
    }

    void DrawTrafo(Machine m)
    {
        DrawTrafoBody(m.origin, m.mirrored, m.mat, 1f, Mathf.Clamp01(Mathf.Abs(m.trafo.watts) / PowerSystem.WattsOf(m.mat) * 3f), m.trafo.heat);
        if (Gfx.Ppc < 2.5f || InfoMode || Event.current.type != EventType.Repaint) return;
        for (int k = 0; k < 2; k++)
        {
            var side = k == 0 ? m.trafo.low : m.trafo.high;
            int level = Current?.NetOf(side)?.level ?? -1;
            var at = PowerSystem.TrafoClamp(m.origin, m.mirrored, k);
            Caption(at.x, m.origin.y * Cube + TrafoH * Cube - 1.4f, level < 0 ? (k == 0 ? "низ" : "верх") : PowerSystem.LevelText(level));
        }
    }

    public string TrafoStatus(Machine m)
    {
        var t = m.trafo;
        const string Bad = "<color=#ffc060>";
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        int low = Current?.NetOf(t.low)?.level ?? -1, high = Current?.NetOf(t.high)?.level ?? -1;
        switch (t.why)
        {
            case Transformer.Why.Off: return "Выключен сигналом";
            case Transformer.Why.Open: return Bad + "Нужны провода с обеих сторон: короткий вывод — низкая, длинный — высокая</color>";
            case Transformer.Why.Short: return Bad + "Обе стороны в одной сети: он сам себя обходит</color>";
            case Transformer.Why.TooHigh: return Bad + (m.mat == Mat.Steel ? $"Выше {PowerSystem.LevelText(2)} не поднимает</color>" : $"Выше {PowerSystem.LevelText(1)} не держит: нужен стальной с золотом</color>");
            case Transformer.Why.Clash: return Bad + $"Стороны не сходятся: внизу {PowerSystem.LevelText(low)}, вверху {PowerSystem.LevelText(high)}, а должна быть ровно одна ступень</color>";
        }
        if (low < 0) return Bad + "Тока нет ни с одной стороны</color>";
        float w = Mathf.Abs(t.watts), most = PowerSystem.WattsOf(m.mat);
        string way = w < 0.5f ? "Ток никому не нужен" : t.watts > 0f ? $"Повышает: {PowerSystem.LevelText(low)} → {PowerSystem.LevelText(high)}" : $"Понижает: {PowerSystem.LevelText(high)} → {PowerSystem.LevelText(low)}";
        return $"{way}, {PowerSystem.Watts(w)} из {PowerSystem.Watts(most)}" + (t.loss > 0.5f ? $", теряет {PowerSystem.Watts(t.loss)}" : "") + (w > most ? "\n<color=#ff9070>Перегружен: греется и расплавится</color>" : "");
    }

    void TrafoPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var r = PanelRect(m, 400f, 150f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Трансформатор</b> · {(m.mat == Mat.Steel ? "сталь и золото" : "железо и медь")}", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 36), TrafoStatus(m), small);
        GUI.Label(new Rect(r.x + 10, r.y + 60, r.width - 20, 18), $"На низкой стороне сейчас {PowerSystem.VoltsText(Current?.VoltsAt(m.trafo.low) ?? 0f)}, на высокой {PowerSystem.VoltsText(Current?.VoltsAt(m.trafo.high) ?? 0f)}", small);
        GUI.Label(new Rect(r.x + 10, r.y + 78, r.width - 20, 36), $"Сеть: {PowerSystem.About(Current?.NetOf(m))}", small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
