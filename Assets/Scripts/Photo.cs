using System;
using System.Collections.Generic;
using UnityEngine;

/// What makes current by itself and not on the axle of a wheel: a wind turbine, a photocell. W: what it could give, what the grid takes.
public abstract class Generator { public float could, watts; }

/// State of an emitter: what its face shines on, at the last look (ShineK).
public class Emitter
{
    public float temp = 20f, light;                                     // of the face, °C; heat a second that leaves it
    public int cells, walls, wall;                                      // rows that end on a photocell, on anything else, on what
    public readonly Machine[] to = new Machine[MachineSystem.ShineL];   // by row: the photocell opposite and how far its glass is, cubes
    public readonly int[] far = new int[MachineSystem.ShineL];
    public readonly int[] reach = new int[MachineSystem.ShineL];        // ... how far the light gets, looks only
    public bool aimed;
}

/// State of a photocell.
public class Photo : Generator
{
    public float raw;                    // W the light on it is worth now
    public float temp = 20f, from;       // of its glass, of what shines on it, °C
    public int rows;                     // of its glass that are lit
    public float seen = -9f;             // when light last came
}

/// Thermophotovoltaics: current out of nothing but heat. An emitter, 8 x 2 cubes, is heated from behind and from the sides by whatever touches
/// it; its face glows, by the fourth power of its temperature. A photocell, 8 x 4, turns a share of that into current if the glow
/// falls on its glass, and the hotter the emitter the bigger the share too: logs give next to nothing, coal a little, a
/// reactor a lot. What else stays in the cell warms it, and a warm one gives less: all of it up to CellFull, nothing
/// from CellDead on, so its back has to be cooled. Glass between the two lets the light through and holds the hot air back.
/// The light of mirrors is no use to it: that is gathered to warm things, up to 120 °C, and here only the glow of an emitter counts.
public partial class MachineSystem
{
    public const int ShineL = 2 * N, EmitterT = N / 2, PhotoT = N, ShineReach = 40;      // cubes
    /// Heat a second of a cube of a face at 1000 K; share of the glow that becomes current in a cell of gold,
    /// ShineGrow * exp(-ShineFrom / kelvin) up to ShineBest; share of the rest that stays in the cell.
    public const float ShineHeat = 8.7f, ShineGrow = 4f, ShineFrom = 4900f, ShineBest = 0.8f, CellTakes = 0.35f;
    public const float CellFull = 60f, CellDead = 250f;      // °C
    public const float GlowsFrom = 900f;                     // °C: colder than this nothing worth a word comes of it
    const int ShineEvery = 2, AimEvery = 8;                  // ticks; steps

    public static bool IsEmitter(MachineKind k) => k == MachineKind.Emitter || k == MachineKind.EmitterSide;
    public static bool IsPhoto(MachineKind k) => k == MachineKind.Photo || k == MachineKind.PhotoSide;
    static bool Upright(MachineKind k) => k == MachineKind.EmitterSide || k == MachineKind.PhotoSide;
    static Vector2Int ShineSize(MachineKind k)
    {
        int t = IsEmitter(k) ? EmitterT : PhotoT;
        return Upright(k) ? new Vector2Int(t, ShineL) : new Vector2Int(ShineL, t);
    }

    /// How good a cell of this metal is.
    public static float GainOf(int mat) => mat == Mat.Gold ? 1f : 0.72f;
    /// Share of the glow of something so hot that the best cell makes current of.
    public static float ShareAt(float t) => Mathf.Min(ShineGrow * Mathf.Exp(-ShineFrom / (t + 273f)), ShineBest);
    /// Of its full current, for its heat.
    public static float ColdShare(float t) => Mathf.Clamp01((CellDead - t) / (CellDead - CellFull));

    /// Which way the face of an emitter or the glass of a cell looks. Turned alike, an emitter and a cell look at each other.
    public static Vector2Int FaceOf(MachineKind k, bool mirrored)
    {
        var d = Upright(k) ? Vector2Int.right : Vector2Int.up;
        return IsPhoto(k) != mirrored ? -d : d;
    }

    /// The cube of its face in row k.
    static Vector2Int FaceCube(MachineKind k, Vector2Int at, bool mirrored, int row)
    {
        var d = FaceOf(k, mirrored);
        var s = ShineSize(k);
        return Upright(k) ? new Vector2Int(at.x + (d.x > 0 ? s.x - 1 : 0), at.y + row) : new Vector2Int(at.x + row, at.y + (d.y > 0 ? s.y - 1 : 0));
    }

    readonly List<FluidSim.ShineGpu> shines = new List<FluidSim.ShineGpu>();
    readonly List<Machine> photos = new List<Machine>();        // as of this step
    float shinesAsked = -9f;

    /// The nearest photocell that looks back at each row of an emitter. What is between them only the GPU knows.
    void AimShine(Machine m)
    {
        var e = m.emitter;
        e.aimed = true;
        var d = FaceOf(m.kind, m.mirrored);
        for (int k = 0; k < ShineL; k++)
        {
            e.to[k] = null; e.far[k] = 0;
            var q = FaceCube(m.kind, m.origin, m.mirrored, k);
            foreach (var o in photos)
            {
                if (o.site != null || FaceOf(o.kind, o.mirrored) != -d) continue;
                var c = FaceCube(o.kind, o.origin, o.mirrored, 0) - q;
                int side = d.x != 0 ? -c.y : -c.x, far = d.x != 0 ? c.x * d.x : c.y * d.y;
                if (side < 0 || side >= ShineL || far < 1 || far > ShineReach || (e.to[k] != null && far >= e.far[k])) continue;
                e.to[k] = o; e.far[k] = far;
            }
        }
    }

    void RunShine(float dt)
    {
        photos.Clear();
        foreach (var m in List)
        {
            var p = m.photo;
            if (p == null) continue;
            photos.Add(m);
            if (GameClock.Now - p.seen > 0.5f) { p.raw = 0f; p.rows = 0; p.temp = m.body.mean > 0f ? m.body.mean : FluidSim.AmbientT; }
            p.could = m.Off || m.site != null ? 0f : p.raw;
            if (m.site == null && p.rows > 0 && p.temp >= CellDead) m.lacks = "Фотоэлемент перегрелся и не даёт тока: охладите его заднюю сторону";
            if (m.site == null) Lacks(m, Alerts.Kind.Photo, 3f);      // it goes on heating, faster than before: the log has to be quick
        }
        if (frame % ShineEvery != 0) return;
        shines.Clear();
        List<Machine> of = null, onto = null;
        foreach (var m in List)
        {
            var e = m.emitter;
            if (e == null || m.site != null || shines.Count + ShineL > FluidSim.MaxShines) continue;
            if (!e.aimed || (frame / ShineEvery + shines.Count / ShineL) % AimEvery == 0) AimShine(m);      // a few at a time
            var d = FaceOf(m.kind, m.mirrored);
            (of ??= new List<Machine>()).Add(m);
            onto ??= new List<Machine>();
            for (int k = 0; k < ShineL; k++)
            {
                var q = FaceCube(m.kind, m.origin, m.mirrored, k);
                var c = e.to[k];
                onto.Add(c);
                shines.Add(new FluidSim.ShineGpu { x = q.x, y = q.y, wx = d.x, wy = d.y, reach = ShineReach, cell = c != null ? e.far[k] : 0, gain = c != null ? GainOf(c.mat) : 0f, time = dt * ShineEvery });
            }
        }
        if (of == null) return;
        bool ask = GameClock.Now >= shinesAsked;
        if (ask) shinesAsked = GameClock.Now + 2f;     // cleared by the answer
        int was = gen;
        sim.RunShines(shines, !ask ? null : (Action<Vector4[]>)(r =>
        {
            shinesAsked = -9f;
            if (r == null || was != gen) return;
            foreach (var m in List) if (m.photo != null) { m.photo.raw = 0f; m.photo.rows = 0; m.photo.from = 0f; }
            for (int i = 0; i < of.Count; i++)
            {
                var e = of[i].emitter;
                float sum = 0f, light = 0f;
                int n = 0;
                e.cells = e.walls = e.wall = 0;
                for (int k = 0; k < ShineL; k++)
                {
                    var a = r[i * ShineL + k];
                    int far = (int)(a.z / 8192f);
                    float t = a.z - far * 8192f;
                    light += a.y;
                    if (t > 0f) { sum += t; n++; }
                    e.reach[k] = far;
                    if (a.w < 0f) continue;
                    int what = (int)(a.w / 8192f);
                    var p = onto[i * ShineL + k]?.photo;
                    if (what < 128 || p == null) { e.walls++; e.wall = what & 127; continue; }
                    e.cells++;
                    p.temp = p.rows == 0 ? a.w - what * 8192f : Mathf.Lerp(p.temp, a.w - what * 8192f, 1f / (p.rows + 1));
                    p.raw += a.x;
                    p.rows++;
                    p.from = Mathf.Max(p.from, t);
                    p.seen = GameClock.Now;
                }
                e.temp = n > 0 ? sum / n : FluidSim.AmbientT;
                e.light = light;
            }
        }));
    }

    // ------------------------------------------------------------ looks
    static readonly Color Pale = new Color(0.62f, 0.83f, 0.86f), Silicon = new Color(0.10f, 0.15f, 0.33f);

    /// The colour of something so hot.
    static Color GlowOf(float t) => t < 1500f ? Color.Lerp(new Color(0.85f, 0.22f, 0.08f), new Color(1f, 0.62f, 0.24f), (t - 700f) / 800f) : Color.Lerp(new Color(1f, 0.62f, 0.24f), new Color(1f, 0.95f, 0.82f), (t - 1500f) / 1100f);
    static float GlowPower(float t) => Mathf.Clamp01((t - 700f) / 1800f);

    /// Units: u along the face, v from the back to the face.
    static Vector2 ShineAt(MachineKind k, Vector2Int at, bool mirrored, float u, float v)
    {
        var d = FaceOf(k, mirrored);
        float t = (IsEmitter(k) ? EmitterT : PhotoT) * Cube, x = at.x * Cube, y = at.y * Cube;
        if (d.x + d.y < 0) v = t - v;
        return d.x != 0 ? new Vector2(x + v, y + u) : new Vector2(x + u, y + v);
    }

    static Rect ShineRect(MachineKind k, Vector2Int at, bool mirrored, float u0, float v0, float u1, float v1)
    {
        Vector2 a = ShineAt(k, at, mirrored, u0, v0), b = ShineAt(k, at, mirrored, u1, v1);
        return Gfx.WorldRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
    }

    static bool Hidden(MachineKind k, Vector2Int at)
    {
        var r = GuiRect(new RectInt(at, ShineSize(k)));
        return r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height;
    }

    /// Its cubes glow by themselves (FluidRender); over them lie only the grooves of the face and an arrow. ghost: there are no cubes yet.
    public static void DrawEmitterBody(MachineKind k, Vector2Int at, bool mirrored, Color metal, bool ghost, float alpha)
    {
        if (Hidden(k, at)) return;
        const float L = ShineL * Cube, T = EmitterT * Cube;
        Rect R(float u0, float v0, float u1, float v1) => ShineRect(k, at, mirrored, u0, v0, u1, v1);
        if (ghost) Gfx.Fill(R(0, 0, L, T), new Color(metal.r, metal.g, metal.b, alpha));
        var dark = new Color(0.04f, 0.05f, 0.07f, 0.55f * alpha);
        for (float u = 0.6f; u < L; u += 2f) Gfx.Fill(R(u, T - 1.5f, u + 0.8f, T), dark);
        Gfx.Fill(R(0, 0, L, 0.5f), dark);
        Gfx.Frame(R(0, 0, L, T), new Color(0.05f, 0.06f, 0.09f, alpha), Mathf.Max(1f, 0.22f * Gfx.Ppc));
        var d = FaceOf(k, mirrored);
        Gfx.FlowArrow(Gfx.ToGui(ShineAt(k, at, mirrored, L * 0.5f, 1.6f)), new Vector2(d.x, -d.y), Mathf.Max(8f, 2.6f * Gfx.Ppc), new Color(1f, 0.80f, 0.38f, 0.95f * alpha));
    }

    void DrawEmitter(Machine m, bool chosen)
    {
        if (Event.current.type != EventType.Repaint) return;
        var e = m.emitter;
        DrawEmitterBody(m.kind, m.origin, m.mirrored, MatColor(m.mat), false, 1f);
        float power = GlowPower(e.temp);
        if (m.site != null || (power <= 0f && !chosen)) return;
        var c = Color.Lerp(GlowOf(e.temp), new Color(1f, 0.66f, 0.24f), 0.6f);      // white over a blue sky looks grey
        const float T = EmitterT * Cube;
        float drift = GameClock.Now * 9f % Cube;
        for (int k = 0; k < ShineL; k++)
        {
            int far = (e.reach[k] > 0 ? e.reach[k] : ShineReach) - 1;
            if (far <= 0) continue;
            bool cell = e.to[k] != null && e.far[k] == e.reach[k];
            float a = Mathf.Max((cell ? 0.30f : 0.16f) * power, chosen ? 0.10f : 0f), end = T + far * Cube;
            Gfx.Fill(ShineRect(m.kind, m.origin, m.mirrored, k * Cube, T, (k + 1) * Cube, end), new Color(c.r, c.g, c.b, a));
            // threads that run along it, so that it is seen which way
            for (float v = T + drift + (k * 7 % 5) * 1.3f; v < end - 1f; v += 5f * Cube)
                Gfx.Fill(ShineRect(m.kind, m.origin, m.mirrored, (k + 0.38f) * Cube, v, (k + 0.62f) * Cube, Mathf.Min(v + 2.2f * Cube, end)), new Color(1f, 0.90f, 0.62f, 1.3f * a));
        }
    }

    /// lit 0..1: the light on its glass, of the colour `glow`; work 0..1: its lamp.
    public static void DrawPhotoBody(MachineKind k, Vector2Int at, bool mirrored, Color metal, Color glow, float lit, float work, float alpha, bool ghost)
    {
        if (Hidden(k, at)) return;
        const float L = ShineL * Cube, T = PhotoT * Cube;
        Rect R(float u0, float v0, float u1, float v1) => ShineRect(k, at, mirrored, u0, v0, u1, v1);
        Color A(Color c, float d = 1f) => new Color(c.r * d, c.g * d, c.b * d, alpha);
        // the back: metal with ribs, that is where the heat has to go
        Gfx.Fill(R(0, 0, L, T), A(metal, 0.92f));
        for (float u = 1f; u < L; u += 2f) Gfx.Fill(R(u, 0f, u + 0.8f, 3.1f), A(metal, 0.62f));
        Gfx.Fill(R(0, 3.1f, L, 3.7f), A(metal, 1.2f));
        // the plates under the glass, with thin contacts of the metal between them
        Gfx.Fill(R(0, 4.4f, L, T), A(Silicon));
        for (float u = 0f; u < L; u += 4f) Gfx.Fill(R(u + 0.3f, 4.8f, u + 3.7f, 6.3f), A(Color.Lerp(Silicon * 1.9f, glow, 0.35f * lit)));
        for (float u = 2f; u < L; u += 4f) Gfx.Fill(R(u - 0.15f, 4.4f, u + 0.15f, 6.4f), A(metal, 1.25f));
        // the glass
        Gfx.Fill(R(0, 6.4f, L, T), A(Color.Lerp(Pale, glow, 0.75f * lit)));
        for (float u = 1.2f; u < L; u += 5.3f) Gfx.Fill(R(u, 6.4f, u + 1.1f, T), A(Color.Lerp(Color.white, glow, 0.5f * lit), 0.98f));
        Gfx.Fill(R(L * 0.5f - 2.2f, 1.1f, L * 0.5f + 2.2f, 2.5f), A(new Color(0.05f, 0.07f, 0.10f)));
        if (work > 0f) Gfx.Fill(R(L * 0.5f - 1.9f, 1.4f, L * 0.5f - 1.9f + 3.8f * Mathf.Clamp01(work), 2.2f), A(new Color(1f, 0.83f, 0.3f)));
        Gfx.Frame(R(0, 0, L, T), A(new Color(0.06f, 0.08f, 0.12f)), Mathf.Max(1f, 0.25f * Gfx.Ppc));
        if (!ghost) return;
        var d = FaceOf(k, mirrored);         // where the light has to come from
        for (int s = 0; s < 3; s++) Gfx.FlowArrow(Gfx.ToGui(ShineAt(k, at, mirrored, L * (0.2f + 0.3f * s), T + 3.2f)), new Vector2(-d.x, d.y), Mathf.Max(10f, 3.4f * Gfx.Ppc), new Color(1f, 0.80f, 0.38f, 0.9f));
    }

    void DrawPhoto(Machine m, bool chosen)
    {
        if (Event.current.type != EventType.Repaint) return;
        var p = m.photo;
        float lit = p.rows / (float)ShineL * GlowPower(p.from);
        DrawPhotoBody(m.kind, m.origin, m.mirrored, Color.Lerp(MatColor(m.mat), HotCol, 0.7f * Mathf.InverseLerp(CellFull, CellDead, p.temp)), GlowOf(p.from), lit, p.raw > 0.05f ? ColdShare(p.temp) : 0f, 1f, chosen && p.rows == 0);
    }

    static string Looks(Vector2Int d) => d.x > 0 ? "вправо" : d.x < 0 ? "влево" : d.y > 0 ? "вверх" : "вниз";
    public static string ShineWay(MachineKind k, bool mirrored) => (IsEmitter(k) ? "светит " : "стеклом ") + Looks(FaceOf(k, mirrored));

    public string EmitterStatus(Machine m)
    {
        var e = m.emitter;
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        string at = e.cells > 0 ? $"Светит на фотоэлемент{(e.cells < ShineL ? $": {e.cells} из {ShineL} рядов" : "")}"
            : e.walls > 0 ? $"Светит в стену: {MaterialDB.Names[e.wall]}. Нужен фотоэлемент, стеклом к нему" : $"Перед ним пусто: фотоэлемент нужен не дальше {ShineReach} кубов, стеклом к нему";
        return e.temp < GlowsFrom ? $"{at}\nПока холодный: ток появляется от {GlowsFrom:0} °C, хороший — от 1500" : $"{at}\nОтдаёт светом {e.light:0} тепла в секунду";
    }

    public string PhotoStatus(Machine m)
    {
        var p = m.photo;
        if (m.site != null) return $"Перестраивается: {m.site.Progress}";
        if (m.Off) return "Отключён сигналом";
        if (p.rows == 0) return "Света нет: напротив стекла нужен раскалённый излучатель. Между ними может быть только стекло";
        if (p.temp >= CellDead) return $"<color=#ff9070>Перегрелся: {p.temp:0} °C, тока нет. Отведите тепло от задней стороны</color>";
        if (p.from < GlowsFrom) return $"Излучатель ещё холодный: {p.from:0} °C";
        return p.temp > CellFull + 1f ? $"<color=#ffc060>Нагрет до {p.temp:0} °C: работает на {100f * ColdShare(p.temp):0} %</color>" : $"Холодный, {p.temp:0} °C: работает в полную силу";
    }

    void EmitterPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var e = m.emitter;
        var r = PanelRect(m, 440f, 184f);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Излучатель</b> · {MaterialDB.Names[m.mat]} · {ShineWay(m.kind, m.mirrored)}", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 54), EmitterStatus(m), small);
        GUI.Label(new Rect(r.x + 10, r.y + 86, r.width - 20, 20), $"Температура: <b>{e.temp:0} °C</b>, выдержит {(m.mat == Mat.Carbide ? MaterialDB.CarbideMelts : sim.MatTable[m.mat].igniteT):0}", small);
        GUI.Label(new Rect(r.x + 10, r.y + 108, r.width - 20, 36), "<color=#aaa>Греется от всего, что его касается: огня, расплава, графита реактора. Вдвое горячее — в 16 раз больше света</color>", small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 32, 100, 24), "Закрыть")) Selected = null;
    }

    void PhotoPanel(Machine m, GUIStyle title, GUIStyle small)
    {
        var p = m.photo;
        var r = PanelRect(m, 400f, 192f);
        var n = Current?.NetOf(m);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Фотоэлемент</b> · {MaterialDB.Names[m.mat]} · {ShineWay(m.kind, m.mirrored)}", title);
        GUI.Label(new Rect(r.x + 10, r.y + 30, r.width - 20, 36), PhotoStatus(m), small);
        GUI.Label(new Rect(r.x + 10, r.y + 66, r.width - 20, 20), $"Сейчас отдаёт <b>{PowerSystem.Watts(p.watts)}</b> из {p.could:0.0}" + (p.rows > 0 ? $"; излучатель {p.from:0} °C, освещено {p.rows} из {ShineL}" : ""), small);
        GUI.Label(new Rect(r.x + 10, r.y + 86, r.width - 20, 20), n == null ? "<color=#ffc060>Не подключён: Электрика → Провод</color>" : $"Сеть: {PowerSystem.About(n)}", small);
        GUI.Label(new Rect(r.x + 10, r.y + 108, r.width - 20, 52), $"<color=#aaa>До {CellFull:0} °C даёт всё, дальше слабеет, от {CellDead:0} °C — ничего. Тепло отводят с задней, металлической стороны: рёбрами из меди или золота в воздух и воду, у реактора — охладителем</color>", small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 32, 100, 24), "Закрыть")) Selected = null;
    }
}
