using System;
using UnityEngine;

/// The mixer: 4 x 3 tiles, a drum with paddles. It works like a bench (Craft) on the recipe chosen in its panel, but takes water
/// as well (Recipe.wetIn) and may make a liquid (wetOut). Two inlets for loose cubes, a pipe for water over them; across from
/// them two outlets onto belts, the first product to the lower one, all else to the upper, and a pipe for the liquid. The hook
/// brings water and takes away what is ready.
public partial class MachineSystem
{
    public const int MixerW = 4 * N, MixerH = 3 * N, MixerPipe = 2 * N + 2;       // cubes; how high its pipes are
    public const float MixerBoost = 3f;
    const int MixerTank = 156, WaterPort = 0, LiquidPort = 1;       // particles; places in Machine.fluids
    static readonly (int x, int y, int dir, bool output)[] MixerPorts =
        { (0, 1, 1, false), (MixerW - 1, 1, 3, true), (MixerW - 1, N + 1, 3, true), (0, N + 1, 1, false) };

    static int Parts(float cubes) => Mathf.RoundToInt(cubes * FluidSim.PartPerCube);

    static void LayoutMixer(Machine m)
    {
        if (m.kind != MachineKind.Mixer) return;
        int near = m.mirrored ? 3 : 1;
        m.fluids.Add(new FluidPort { at = new Vector2Int(m.origin.x + (m.mirrored ? MixerW : 0), m.origin.y + MixerPipe), dir = near, mask = 1ul << Mat.Water, cap = MixerTank, name = "Вода" });
        m.fluids.Add(new FluidPort { at = new Vector2Int(m.origin.x + (m.mirrored ? 0 : MixerW), m.origin.y + MixerPipe), dir = 4 - near, output = true, cap = MixerTank, head = 3f, name = "Глина или бетон" });
    }

    /// Outlets that sort: the first one lets out the first product, the other everything else.
    static bool Sorts(Machine m) => m.kind == MachineKind.Enricher || m.kind == MachineKind.Mixer;
    static ulong SortedLets(Machine m, Port p)
    {
        ulong product = m.recipe.outMat.Length > 0 ? 1ul << m.recipe.outMat[0] : 0ul;
        return m.ports.IndexOf(p) == 1 ? product : ~product;
    }

    // ---- the liquids of a recipe
    static bool HasWater(Machine m, Recipe r) => r.wetIn == 0 || m.fluids[WaterPort].tank.Total >= Parts(r.wetInCubes);
    /// Clay and concrete do not mix: the tank has to be empty of the one before the other goes in.
    static bool HasTank(Machine m, Recipe r)
    {
        if (r.wetOut == 0) return true;
        var f = m.fluids[LiquidPort];
        return f.tank.Of(r.wetOut) == f.tank.Total && f.tank.Total + Parts(r.wetOutCubes) <= f.cap;
    }

    static void TakeWater(Machine m, Recipe r) { if (r.wetIn != 0) m.fluids[WaterPort].tank.Take(Parts(r.wetInCubes), out _, out _); }
    static void GiveWater(Machine m, Recipe r) { if (r.wetIn != 0) m.fluids[WaterPort].tank.Put(r.wetIn, Parts(r.wetInCubes), 20f); }
    static void MakeLiquid(Machine m, Recipe r) { if (r.wetOut != 0) m.fluids[LiquidPort].tank.Put(r.wetOut, Parts(r.wetOutCubes), 20f); }

    /// Why it does not start, null: a solid is missing or nothing.
    static string MixerWaits(Machine m)
    {
        var r = m.recipe;
        if (!HasWater(m, r)) return $"Ждёт воду: {Fluid.Cubes(m.fluids[WaterPort].tank.Total)} из {r.wetInCubes:0} куб.";
        if (!HasTank(m, r))
        {
            var tank = m.fluids[LiquidPort].tank;
            return tank.First != r.wetOut ? $"Сначала слейте: {MaterialDB.Names[tank.First].ToLowerInvariant()} {Fluid.Cubes(tank.Total)} куб." : "Бак полон: заберите трубой или захватом (G)";
        }
        return null;
    }

    static string SortedStuck(Machine m)
    {
        for (int k = 0; k < m.recipe.outMat.Length; k++)
        {
            int mat = m.recipe.outMat[k];
            if (m.output[mat] + m.recipe.outCount[k] <= m.OutCap(mat)) continue;
            return $"{MaterialDB.Names[mat]}: {(m.ports[1 + k].belt ? "лента не успевает увозить" : $"нет ленты у {(k == 0 ? "нижнего" : "верхнего")} выхода")}";
        }
        return "Ждёт";
    }

    // ---- the hook
    /// Whether the hook may pour this in: water, and what it has taken out by mistake.
    public static bool Pours(Machine m, int mat) => m.kind == MachineKind.Caster ? Recipes.CastOf(mat) != null : m.kind == MachineKind.Mixer && (mat == Mat.Water || mat == m.fluids[LiquidPort].tank.First);

    static int PourIntoMixer(Machine m, int mat, int parts, out string why)
    {
        why = null;
        if (!Pours(m, mat)) { why = "В смеситель наливают только воду"; return 0; }
        var f = m.fluids[mat == Mat.Water ? WaterPort : LiquidPort];
        int take = Mathf.Clamp(f.cap - f.tank.Total, 0, parts);
        f.tank.Put(mat, take, 20f);
        if (take < parts) why = "Бак полон — часть осталась в захвате";
        return take;
    }

    /// What the hook takes from a point of it: the goods at an outlet, the liquid anywhere else.
    static int MixedAt(Machine m, Vector2 world)
    {
        var q = BuildUI.CubeAt(world) - m.origin;
        int u = m.mirrored ? MixerW - 1 - q.x : q.x;
        if (u >= MixerW - 2 && q.y < 2 * N)
            for (int mat = 1; mat < Mat.Count; mat++)
                if (m.output[mat] > m.flying[mat] && Has(SortedLets(m, m.ports[1 + q.y / N]), mat)) return mat;
        return m.fluids[LiquidPort].tank.First;
    }

    static int TakeMixed(Machine m, int mat, int n)
    {
        if (MaterialDB.IsLiquid(mat)) return m.fluids[LiquidPort].tank.TakeOf(1ul << mat, n, out _, out _);
        int take = Mathf.Min(n, m.output[mat] - m.flying[mat]);
        m.output[mat] -= take;
        return take;
    }

    // ---- looks
    public const float DrumX = 16f, DrumY = 11.4f, DrumR = 8f;      // units from its corner

    void DrawMixer(Machine m)
    {
        float w = m.Size.x * Cube, h = m.Size.y * Cube, x0 = m.origin.x * Cube, y0 = m.origin.y * Cube;
        var whole = Gfx.WorldRect(x0, y0, x0 + w, y0 + h);
        if (Event.current.type != EventType.Repaint || whole.xMax < 0 || whole.yMax < 0 || whole.x > Screen.width || whole.y > Screen.height) return;
        float X(float u) => m.mirrored ? x0 + w - u : x0 + u;
        Rect R(float u0, float v0, float u1, float v1) => Gfx.WorldRect(Mathf.Min(X(u0), X(u1)), y0 + v0, Mathf.Max(X(u0), X(u1)), y0 + v1);
        var r = m.recipe;
        float part = m.crafting ? Mathf.Clamp01(m.progress / r.seconds) : 0f;
        // what is in the drum: the inputs, more and more like what comes out of them
        Color raw = Blend(r.inMat, r.inCount, r.wetIn, r.wetInCubes), done = r.wetOut != 0 ? MatColor(r.wetOut) : MatColor(r.outMat[0]);
        var mix = Color.Lerp(raw, done, part);
        float spin = m.crafting && !m.Off ? GameClock.Now * 1.6f * Mathf.Max(m.Pace, 0.3f) : m.crafted * 0.7f;
        if (m.crafting)
            for (float v = -DrumR + 0.4f; v < 1.6f; v += 0.8f)
            {
                float half = Mathf.Sqrt(Mathf.Max(0f, (DrumR - 0.5f) * (DrumR - 0.5f) - v * v)), wave = v > 0.8f ? Mathf.Sin(spin * 5f) * 1.2f : 0f;
                Gfx.Fill(R(DrumX - half + Mathf.Max(0f, wave), DrumY + v, DrumX + half + Mathf.Min(0f, wave), DrumY + v + 0.85f), v > 0.8f ? Gfx.Shade(mix, 1.2f) : mix);
            }
        Vector2 At(float a, float far) => new Vector2(X(DrumX + Mathf.Cos(a) * far), y0 + DrumY + Mathf.Sin(a) * far);
        for (int k = 0; k < 4; k++)
        {
            float a = -spin + k * Mathf.PI * 0.5f;
            Gfx.WorldLine(At(a, 0.6f), At(a, DrumR - 1.2f), 0.7f, SteelCol);
            Gfx.WorldLine(At(a - 0.16f, DrumR - 1.5f), At(a + 0.16f, DrumR - 1.5f), 1.5f, Gfx.Shade(SteelCol, 0.8f));
        }
        if (m.crafting)
            for (int k = 0; k < 9; k++)         // lumps of the inputs, carried round and gone by the end
            {
                float a = -spin * (0.8f + 0.05f * (k % 3)) + k * 2.4f, far = 2.6f + k % 4 * 1.2f, size = 0.55f * (1f - part * 0.8f);
                var q = At(a, far);
                Gfx.Fill(Gfx.WorldRect(q.x - size, q.y - size, q.x + size, q.y + size), Gfx.Shade(MatColor(r.inMat[k % r.inMat.Length]), 1.1f));
            }
        Gfx.Fill(R(DrumX - 1f, DrumY - 1f, DrumX + 1f, DrumY + 1f), Gfx.Shade(SteelCol, 0.6f));
        // gauges of both tanks, what waits at the ports
        for (int k = 0; k < 2; k++)
        {
            var f = m.fluids[k];
            float u = k == 0 ? 1.1f : w - 2.9f, full = Mathf.Clamp01(f.tank.Total / (float)f.cap);
            Gfx.Fill(R(u, 16.6f, u + 1.8f, 23f), new Color(0.05f, 0.07f, 0.10f));
            if (full > 0f) Gfx.Fill(R(u + 0.25f, 16.85f, u + 1.55f, 16.85f + 5.9f * full), MatColor(f.tank.First));
        }
        for (int i = 0, row = 0; i < r.inMat.Length && row < 2; i++) if (m.stock[r.inMat[i]] > 0) { GUI.DrawTexture(R(0.3f, 4.2f + 8f * row, 3.7f, 7.6f + 8f * row), ToolIcons.Item(r.inMat[i])); row++; }
        for (int i = 0; i < r.outMat.Length; i++) if (m.output[r.outMat[i]] > 0) GUI.DrawTexture(R(w - 3.7f, 4.2f + 8f * i, w - 0.3f, 7.6f + 8f * i), ToolIcons.Item(r.outMat[i]));
        Gfx.Fill(R(6f, 21.4f, w - 6f, 22.2f), new Color(0.04f, 0.08f, 0.12f));
        if (part > 0f) Gfx.Fill(R(6f, 21.4f, 6f + (w - 12f) * part, 22.2f), new Color(0.95f, 0.72f, 0.36f));
        if (Gfx.Ppc >= 2.5f && !InfoMode) Caption(x0 + w / 2, y0 + h + 1, $"{r.name}: {BenchStatus(m).ToLowerInvariant()}");
    }

    Color Blend(int[] mats, int[] counts, int wet, float cubes)
    {
        Color c = wet != 0 ? MatColor(wet) * cubes * 0.5f : Color.clear;
        float sum = wet != 0 ? cubes * 0.5f : 0f;
        for (int i = 0; i < mats.Length; i++) { c += MatColor(mats[i]) * counts[i]; sum += counts[i]; }
        c /= sum;
        c.a = 1f;
        return c;
    }
}
