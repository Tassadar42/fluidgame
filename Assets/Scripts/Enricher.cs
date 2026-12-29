using UnityEngine;

/// The enricher: 4 x 2 tiles, a row of centrifuges behind glass. It works like a bench (Craft), but sorts what comes out: the
/// purified uranium goes to the lower outlet, the rubble to the upper one, each only onto a belt. Real ones spin a gas for
/// months; here a recipe and a good deal of current stand for all of that.
public partial class MachineSystem
{
    public const float EnricherWatts = 150f;
    static readonly (int x, int y, int dir, bool output)[] EnricherPorts = { (0, 1, 1, false), (SawW * N - 1, 1, 3, true), (SawW * N - 1, N + 1, 3, true) };

    /// What an outlet lets out: the first one the product, the other everything else.
    static ulong EnricherLets(Machine m, Port p)
    {
        ulong product = 1ul << m.recipe.outMat[0];
        return m.ports.IndexOf(p) == 1 ? product : ~product;
    }

    static string EnricherStuck(Machine m)
    {
        for (int k = 0; k < 2; k++)
        {
            int mat = m.recipe.outMat[k];
            if (m.output[mat] + m.recipe.outCount[k] <= m.OutCap(mat)) continue;
            return $"{MaterialDB.Names[mat]}: {(m.ports[1 + k].belt ? "лента не успевает увозить" : $"нет ленты у {(k == 0 ? "нижнего" : "верхнего")} выхода")}";
        }
        return "Ждёт";
    }

    void DrawEnricher(Machine m)
    {
        float w = m.Size.x * Cube, x0 = m.origin.x * Cube, y0 = m.origin.y * Cube;
        var whole = Gfx.WorldRect(x0, y0, x0 + w, y0 + m.Size.y * Cube);
        if (Event.current.type != EventType.Repaint || whole.xMax < 0 || whole.yMax < 0 || whole.x > Screen.width || whole.y > Screen.height) return;
        float X(float u) => m.mirrored ? x0 + w - u : x0 + u;
        Rect R(float u0, float v0, float u1, float v1) => Gfx.WorldRect(Mathf.Min(X(u0), X(u1)), y0 + v0, Mathf.Max(X(u0), X(u1)), y0 + v1);
        var r = m.recipe;
        int input = r.inMat[0], fuel = r.outMat[0], waste = r.outMat[1];
        Color ore = MatColor(input), pure = MatColor(fuel);
        float part = m.crafting ? Mathf.Clamp01(m.progress / r.seconds) : 0f, turns = m.crafting && !m.Off ? GameClock.Now * 5f * Mathf.Max(m.Power, 0.1f) : 0f;
        for (int k = 0; k < Drums; k++)
        {
            float u = DrumAt(k), lit = m.crafting ? 1f : 0.45f;
            // the further along, the purer what is spun
            var c = Color.Lerp(ore, pure, k / (Drums - 1f));
            Gfx.Fill(R(u - 1.35f, 3.4f, u + 1.35f, 11.6f), Gfx.Shade(c, 0.45f * lit));
            Gfx.Fill(R(u - 1.35f, 3.4f, u + 1.35f, 3.4f + 8.2f * (m.crafting ? 0.35f + 0.5f * Mathf.PingPong(part * 2f + k * 0.2f, 1f) : 0.25f)), Gfx.Shade(c, lit));
            // stripes that run across the drum and thin out at its edges show that it turns
            for (int s = 0; s < 3; s++)
            {
                float a = Mathf.Repeat(turns + k * 0.21f + s / 3f, 1f) * Mathf.PI, at = -1.35f * Mathf.Cos(a), half = 0.22f * Mathf.Sin(a);
                if (half > 0.03f) Gfx.Fill(R(u + at - half, 3.4f, u + at + half, 11.6f), new Color(1f, 1f, 1f, 0.22f * lit));
            }
        }
        if (m.stock[input] > 0) GUI.DrawTexture(R(0.2f, 4.2f, 3.8f, 7.8f), ToolIcons.Item(input));
        if (m.output[fuel] > 0) GUI.DrawTexture(R(w - 3.8f, 3.6f, w - 0.2f, 7.2f), ToolIcons.Item(fuel));
        if (m.output[waste] > 0) GUI.DrawTexture(R(w - 3.8f, 11.2f, w - 0.2f, 14.8f), ToolIcons.Item(waste));
        Gfx.Fill(R(4.6f, 14.3f, w - 4.6f, 15.1f), new Color(0.04f, 0.08f, 0.12f));
        if (part > 0f) Gfx.Fill(R(4.6f, 14.3f, 4.6f + (w - 9.2f) * part, 15.1f), new Color(0.55f, 0.92f, 0.36f));
        if (Gfx.Ppc >= 2.5f && !InfoMode)
            Caption(x0 + w / 2, y0 + m.Size.y * Cube + 1, $"{MaterialDB.Names[input]} {m.stock[input]}/{m.InCap(input)}  →  {MaterialDB.Names[fuel]} {m.output[fuel]} + {MaterialDB.Names[waste].ToLowerInvariant()} {m.output[waste]}");
    }
    public const int Drums = 5;
    public static float DrumAt(int k) => 6.4f + k * 4.8f;       // units from the input end
}
