using System;
using System.Collections.Generic;
using UnityEngine;

/// The delivery gun ("Пушка доставки"): a coil gun that shoots goods straight up into orbit.
/// - The base is the storage's body with four inputs, on it stand two rails with a bore of BoreW cubes between them.
/// - What comes in is cargo (Machine.stock) up to the limits of the Market. Once a minute every launcher that has any
///   fires; the coins come PayDelay seconds after the shot.
/// - The capsule is only drawn: it has no collision and nothing on its way matters. That the way up (Lane) is clear is
///   checked when things are built: a launcher needs it free of anything solid, and nothing may be built in it later.
public partial class MachineSystem
{
    const int BarrelH = 20, RailW = 2, BoreW = 4, BoreX = (StorageW * N - BoreW) / 2;      // cubes
    public const int LauncherH = StorageH * N + BarrelH;
    const float ChargeTime = 3f, PayDelay = 1.1f, ShotSpeed = 1100f, ShotLife = 3f;       // s, units/s

    static bool OnRail(int x) => (x >= BoreX - RailW && x < BoreX) || (x >= BoreX + BoreW && x < BoreX + BoreW + RailW);

    /// The way of the shot from the muzzle to the top of the world, cubes.
    public static RectInt Lane(Vector2Int origin) =>
        new RectInt(origin.x + BoreX, origin.y + LauncherH, BoreW, Mathf.Max(0, FluidSim.CubesH - origin.y - LauncherH));

    /// The rectangles a machine is made of, world cubes: other things can stand beside a launcher's rails.
    public static RectInt[] Parts(MachineKind k, Vector2Int origin)
    {
        if (k != MachineKind.Launcher) return new[] { new RectInt(origin, CubesOf(k)) };
        return new[]
        {
            new RectInt(origin.x, origin.y, StorageW * N, StorageH * N),
            new RectInt(origin.x + BoreX - RailW, origin.y + StorageH * N, BoreW + 2 * RailW, BarrelH),
        };
    }

    /// Where loose things go that are in a machine's way: on top of it, on a launcher's base beside the rails.
    public static Vector2 SpillAt(MachineKind k, Vector2Int origin) => k == MachineKind.Launcher
        ? new Vector2(origin.x + 4f, origin.y + StorageH * N + 2f) * Cube
        : new Vector2(origin.x + CubesOf(k).x * 0.5f, origin.y + CubesOf(k).y + 2f) * Cube;

    void Load(Machine m, int mat, int n)
    {
        m.stock[mat] += n;
        foreach (var d in Market.Demands) if (d.mat == mat) d.loaded += n;
    }

    /// The cargo leaves the machine unsold: its share of the limits is free again.
    void DropCargo(Machine m)
    {
        foreach (var d in Market.Demands) d.loaded = Mathf.Max(0, d.loaded - m.stock[d.mat]);
    }

    // ------------------------------------------------------------ the shot
    class Shot { public Vector2 muzzle; public float age; public int coins; public bool paid; }
    struct Floater { public Vector2 at; public string text; public float age; }
    readonly List<Shot> shots = new List<Shot>();
    readonly List<Floater> floaters = new List<Floater>();
    readonly int[] sold = new int[Mat.Count];       // on its way and not paid yet, for the log

    public int Fired;               // autotest: shots so far
    /// How hard the picture shakes right now, 0..1.
    public float Shake { get; private set; }

    /// Fires every launcher with cargo. What is over a limit (it came in while the results of the ports were on their
    /// way) and the cargo of one that is being rebuilt wait for the next shot and count in its limit.
    void Fire()
    {
        var coins = new Dictionary<Machine, int>();
        foreach (var d in Market.Demands)
        {
            int room = d.perMinute;
            d.loaded = 0;
            foreach (var m in List)
            {
                if (m.kind != MachineKind.Launcher || m.stock[d.mat] == 0) continue;
                int go = m.site == null ? Mathf.Min(m.stock[d.mat], room) : 0;
                room -= go;
                m.stock[d.mat] -= go;
                sold[d.mat] += go;
                d.loaded += m.stock[d.mat];
                if (go == 0) continue;
                coins.TryGetValue(m, out int had);
                coins[m] = had + go * d.price;
            }
        }
        float loud = 0f;
        foreach (var kv in coins)
        {
            var at = new Vector2(kv.Key.origin.x + BoreX + BoreW * 0.5f, kv.Key.origin.y + LauncherH) * Cube;
            shots.Add(new Shot { muzzle = at, coins = kv.Value });
            Fired++;
            float away = Mathf.Max(0f, Mathf.Abs(at.x - View.center.x) - View.width * 0.5f, Mathf.Abs(at.y - View.center.y) - View.height * 0.5f);
            loud = Mathf.Max(loud, Mathf.Clamp01(1f - away / 400f));
            Gfx.Debris(at, new Color(0.6f, 0.9f, 1f), 14, 60f);
            Gfx.Debris(at, new Color(1f, 0.85f, 0.4f), 8, 40f);
        }
        if (coins.Count == 0) return;
        Shake = Mathf.Max(Shake, loud);
        Audio?.Play(GameAudio.Sfx.Launch, 0.25f + 0.75f * loud, 0.03f);
    }

    void StepShots(float dt)
    {
        Shake = Mathf.Max(0f, Shake - dt * 1.8f);
        int paid = 0;
        for (int i = shots.Count - 1; i >= 0; i--)
        {
            var s = shots[i];
            s.age += dt;
            if (!s.paid && s.age >= PayDelay)
            {
                s.paid = true;
                paid += s.coins;
                floaters.Add(new Floater { at = s.muzzle, text = $"+{s.coins}" });
            }
            if (s.age > ShotLife) shots.RemoveAt(i);
        }
        if (paid > 0)
        {
            Market.Coins += paid;
            TellIncome(paid);
            Audio?.Play(GameAudio.Sfx.Coins, 0.8f, 0.02f);
        }
        for (int i = floaters.Count - 1; i >= 0; i--)
        {
            var f = floaters[i];
            f.age += dt;
            if (f.age > 2.2f) floaters.RemoveAt(i); else floaters[i] = f;
        }
    }

    /// One entry a shot, however many launchers fired. The goods are not saved: right after loading there is only the sum.
    void TellIncome(int coins)
    {
        var goods = new List<string>();
        foreach (var d in Market.Demands)
            if (sold[d.mat] > 0) goods.Add($"{MaterialDB.Names[d.mat].ToLowerInvariant()} {sold[d.mat]}");
        Array.Clear(sold, 0, sold.Length);
        Alerts.Tell(Alerts.Kind.Income, Alerts.Level.White, $"+{Alerts.Count(coins, "монета", "монеты", "монет")}" + (goods.Count > 0 ? ": " + string.Join(", ", goods) : ""), key: "income", instead: true);
    }

    // ------------------------------------------------------------ drawing
    bool LauncherOpen => Array.Exists(Market.Demands, d => d.Room > 0);
    static readonly Color CoilCol = new Color(0.75f, 0.38f, 0.15f), ChargeCol = new Color(0.42f, 0.76f, 0.89f), HullCol = new Color(0.67f, 0.74f, 0.83f);

    /// Base: a board with the cargo of the coming shot. Rails: copper coils around a dark bore that light up one after
    /// the other in the last seconds, the capsule waits at the breech.
    void DrawLauncher(Machine m)
    {
        float T = TileUnits, X0 = m.origin.x * Cube, Y0 = m.origin.y * Cube, W = StorageW * T, H = StorageH * T;
        int cargo = m.Total;
        float charge = cargo > 0 && m.site == null ? Mathf.Clamp01(1f - Market.Left / ChargeTime) : 0f;
        float bx0 = X0 + BoreX * Cube, bx1 = bx0 + BoreW * Cube, by1 = Y0 + LauncherH * Cube, rail = RailW * Cube, cx = (bx0 + bx1) * 0.5f;

        // bore, down through the roof of the base to the breech
        float breech = Y0 + H - T + 1f;
        Gfx.Fill(Gfx.WorldRect(bx0, breech, bx1, by1), new Color(0.05f, 0.06f, 0.08f, 0.94f));
        if (charge > 0f)
            Gfx.Fill(Gfx.WorldRect(bx0, breech, bx1, Mathf.Lerp(breech, by1, charge)), new Color(ChargeCol.r, ChargeCol.g, ChargeCol.b, 0.12f + 0.3f * charge));
        if (cargo > 0) DrawCapsule(new Vector2(cx, breech + 1f), charge);
        const int coils = 7;
        for (int k = 0; k < coils; k++)
        {
            float y = Mathf.Lerp(Y0 + H + 2f, by1 - 2.6f, k / (coils - 1f));
            float lit = Mathf.Clamp01(charge * (coils + 2f) - k);
            var c = Color.Lerp(CoilCol, ChargeCol, lit);
            for (int side = 0; side < 2; side++)        // outside of each rail and its inner edge: the bore stays visible
            {
                float a = side == 0 ? bx0 - rail - 0.9f : bx1 - 0.5f, b = side == 0 ? bx0 + 0.5f : bx1 + rail + 0.9f;
                Gfx.Fill(Gfx.WorldRect(a, y - 1f, b, y + 1f), Gfx.Shade(c, 0.6f + 0.2f * lit));
                Gfx.Fill(Gfx.WorldRect(a, y - 0.5f, b, y + 0.6f), c);
            }
            if (lit > 0f) Gfx.Fill(Gfx.WorldRect(bx0 + 0.5f, y - 0.4f, bx1 - 0.5f, y + 0.4f), new Color(ChargeCol.r, ChargeCol.g, ChargeCol.b, 0.55f * lit));
        }
        for (int side = 0; side < 2; side++)            // muzzle collars and the braces that hold the rails
        {
            float a = side == 0 ? bx0 - rail - 0.6f : bx1, b = side == 0 ? bx0 : bx1 + rail + 0.6f;
            Gfx.Fill(Gfx.WorldRect(a, by1 - 1.2f, b, by1), SteelCol);
            float foot = side == 0 ? bx0 - rail - 8f : bx1 + rail + 8f, up = side == 0 ? bx0 - rail : bx1 + rail;
            Gfx.Fill(Gfx.WorldRect(foot-1.2f,Y0+H-0.5f,foot+1.2f,Y0+H+0.9f),SteelCol);
            Gfx.Fill(Gfx.WorldRect(up-0.8f,Y0+H+13.2f,up+0.8f,Y0+H+14.8f),CoilCol);
        }

        // the board
        var inside = Gfx.WorldRect(X0 + T, Y0 + T, X0 + W - T, Y0 + H - T);
        Gfx.Fill(inside, new Color(0.07f, 0.085f, 0.1f, 0.95f));
        Gfx.Frame(inside, new Color(0, 0, 0, 0.6f), 1f);
        // time to the shot along the top of the board
        Gfx.Fill(new Rect(inside.x, inside.y, inside.width * (1f - Market.Left / Market.Period), Mathf.Max(2f, Gfx.Ppc * 0.6f)), cargo > 0 ? ChargeCol : ClosedCol);
        if (InfoMode || Gfx.Ppc < 1.8f) return;
        var open = Array.FindAll(Market.Demands, d => d.open);
        int columns = open.Length > 2 ? 2 : 1, rows = (open.Length + columns - 1) / columns;
        float row = (inside.height - Gfx.Ppc) / rows, wide = (inside.width - 8f) / columns;
        for (int k = 0; k < open.Length; k++)
        {
            var d = open[k];
            var r = new Rect(inside.x + 4 + k / rows * wide, inside.y + Gfx.Ppc + k % rows * row, wide, row);
            float s = Mathf.Clamp(row - 4f, 8f, 26f);
            GUI.DrawTexture(new Rect(r.x, r.center.y - s * 0.5f, s, s), ToolIcons.Item(d.mat));
            GUI.Label(new Rect(r.x + s, r.center.y - 9f, r.width - s, 18), wide - s < 58f ? $"{d.loaded}" : $"{d.loaded}/{d.perMinute}", center);
        }
    }

    static void DrawCapsule(Vector2 foot, float glow)
    {
        var c = Color.Lerp(HullCol, Color.white, glow);
        Gfx.Fill(Gfx.WorldRect(foot.x - 2.2f, foot.y, foot.x + 2.2f, foot.y + 6f), c);
        Gfx.Fill(Gfx.WorldRect(foot.x - 1.5f, foot.y + 6f, foot.x + 1.5f, foot.y + 7.4f), c);
        Gfx.Fill(Gfx.WorldRect(foot.x - 0.7f, foot.y + 7.4f, foot.x + 0.7f, foot.y + 8.4f), new Color(0.76f, 0.32f, 0.15f));
        Gfx.Fill(Gfx.WorldRect(foot.x - 2.2f, foot.y + 1.2f, foot.x + 2.2f, foot.y + 2.2f), new Color(0.76f, 0.32f, 0.15f));
        Gfx.Fill(Gfx.WorldRect(foot.x + 1.2f, foot.y, foot.x + 2.2f, foot.y + 6f), new Color(0, 0, 0, 0.2f));
    }

    GUIStyle floater;

    void DrawShots()
    {
        foreach (var s in shots)
        {
            float y = s.muzzle.y + ShotSpeed * s.age, fade = Mathf.Clamp01(1f - s.age / 0.9f), w = 2.4f * fade;
            // the trail glows out from the edges in
            if (fade > 0f)
            {
                Gfx.Fill(Gfx.WorldRect(s.muzzle.x - w * 1.7f, s.muzzle.y, s.muzzle.x + w * 1.7f, y), new Color(ChargeCol.r, ChargeCol.g, ChargeCol.b, 0.25f * fade));
                Gfx.Fill(Gfx.WorldRect(s.muzzle.x - w * 0.6f, s.muzzle.y, s.muzzle.x + w * 0.6f, y), new Color(0.9f, 0.98f, 1f, 0.8f * fade));
            }
            DrawCapsule(new Vector2(s.muzzle.x, y), 1f);
            // muzzle flash and the ring of the shock wave
            float f = Mathf.Clamp01(1f - s.age / 0.16f);
            if (f > 0f)
                for (int k = 1; k <= 3; k++)
                    Gfx.Fill(Gfx.WorldRect(s.muzzle.x - k * 5f * f - 2f, s.muzzle.y - 1f, s.muzzle.x + k * 5f * f + 2f, s.muzzle.y + 26f * f / k), new Color(1f, 0.97f, 0.85f, 0.45f * f));
            float u = s.age / 0.55f;
            if (u < 1f)
                for (int k = 0; k < 24; k++)
                {
                    float a = k * Mathf.PI / 12f, b = a + Mathf.PI / 12f;
                    Vector2 P(float t) => s.muzzle + new Vector2(Mathf.Cos(t) * 46f, Mathf.Sin(t) * 13f) * Mathf.Sqrt(u);
                    Gfx.WorldLine(P(a), P(b), 1.2f * (1f - u), new Color(0.85f, 0.95f, 1f, 0.7f * (1f - u)));
                }
        }
        if (floaters.Count == 0) return;
        if (floater == null) floater = new GUIStyle(center) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
        var prev = GUI.color;
        foreach (var f in floaters)
        {
            var g = Gfx.ToGui(f.at);
            g.y = Mathf.Max(g.y, 90f) - f.age * 26f;                 // high rails: still on the screen
            GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01((2.2f - f.age) * 1.5f));
            GUI.DrawTexture(new Rect(g.x - 30, g.y - 12, 24, 24), ToolIcons.Coin);
            GUI.Label(new Rect(g.x - 3, g.y - 13, 120, 26), $"<color=#000000>{f.text}</color>", floater);
            GUI.Label(new Rect(g.x - 4, g.y - 14, 120, 26), $"<color=#ffd860>{f.text}</color>", floater);
        }
        GUI.color = prev;
    }

    void LauncherPanel(Machine m, GUIStyle title, GUIStyle small, Color[] matColors)
    {
        const float W = 400f;
        var open = Array.FindAll(Market.Demands, d => d.open);
        var r = PanelRect(m, W, 30 + 74 + open.Length * 26 + 26 + 40);
        GUI.Label(new Rect(r.x + 10, r.y + 6, r.width - 20, 22), $"<b>Пушка доставки</b> · {MaterialDB.Names[m.mat]}", title);
        float y = r.y + 30;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 70), "Раз в минуту выстреливает груз покупателям на орбиту, после выстрела приходят монеты; лишнее и ненужное ждёт на ленте. Пушек можно поставить несколько, но лимит в минуту у них общий: вторая экономит дорогу, а не поднимает продажи.", small);
        y += 68;
        foreach (var d in open)
        {
            var b = new Rect(r.x + 10, y, r.width - 20, 22);
            float u = Mathf.Clamp01(d.loaded / (float)d.perMinute);
            Gfx.Fill(b, new Color(1, 1, 1, 0.08f));
            Gfx.Fill(new Rect(b.x, b.y, b.width * u, b.height), u >= 1f ? new Color(0.85f, 0.3f, 0.2f, 0.45f) : new Color(1f, 0.8f, 0.3f, 0.35f));
            GUI.DrawTexture(new Rect(b.x + 2, b.y + 2, 18, 18), ToolIcons.Item(d.mat));
            GUI.Label(new Rect(b.x + 24, b.y + 2, b.width - 24, 20), $"<b>{MaterialDB.Names[d.mat]}</b>: здесь {m.stock[d.mat]}, всего {d.loaded} из {d.perMinute}, цена {d.price} мон.", small);
            y += 26;
        }
        GUI.Label(new Rect(r.x + 10, y + 2, r.width - 20, 20), $"Выстрел через <b>{Market.Timer}</b>   ·   монет: <b>{Market.Coins}</b>", small);
        if (GUI.Button(new Rect(r.xMax - 110, r.yMax - 34, 100, 26), "Закрыть")) Selected = null;
    }
}
