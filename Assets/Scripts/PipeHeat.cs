using System.Collections.Generic;
using UnityEngine;

/// Part of PipeSystem: what is too hot for a pipe. A thin wall gives way long before its metal melts (Holds), either to what flows in it or to the liquid it stands in; fire and glowing walls do not count, pipes run behind
/// them. It goes like a fuse: a short piece after another, for as long as something hot comes to its new end.
public partial class PipeSystem
{
    const float Withstands = 0.8f;                      // s
    const int Piece = 8, SkinStep = 6;                  // steps along the pipe: how much goes at once, how often it is felt
    readonly List<(Pipe p, float at)> skins = new List<(Pipe, float)>();
    int skinTurn;

    /// The hottest a pipe, a pump or a rod can take: about 0.6 of the melting point of copper and of iron.
    public static float Holds(int metal) => metal == Mat.Copper ? 650f : 920f;

    static Vector2Int StepOf(Pipe p) => new Vector2Int(System.Math.Sign(p.b.x - p.a.x), System.Math.Sign(p.b.y - p.a.y));

    /// Fills the rest of the look around with points along the pipes, a few pipes at a time.
    void AskSkins()
    {
        skins.Clear();
        for (int k = 0; k < Pipes.Count; k++)
        {
            var p = Pipes[skinTurn++ % Pipes.Count];
            var step = StepOf(p);
            float one = ((Vector2)step).magnitude;
            for (int s = SkinStep / 2; s * one < p.Len; s += SkinStep)
            {
                if (looks.Count >= FluidSim.MaxLevels - 1) { skinTurn--; return; }
                skins.Add((p, s * one));
                looks.Add((p.a + step * s + new Vector2Int(FluidSim.LevelSkin, 0), 0ul));
            }
        }
    }

    static void Skin(Pipe p, float at, float temp)
    {
        if (temp < Holds(Mat.Copper) || (GameClock.Now < p.skinTill && p.skinT > temp)) return;
        p.skinT = temp; p.skinAt = at; p.skinTill = GameClock.Now + 1f;
    }

    void Melt(float dt)
    {
        foreach (var p in Pipes)
        {
            float t = GameClock.Now < p.skinTill ? p.skinT : 0f, at = p.skinAt;
            int inside = 0;
            foreach (var s in p.slugs) if (s.temp > t) { t = s.temp; at = Mathf.Clamp((s.head + s.Tail) * 0.5f, 0f, p.Len); inside = s.mat; }
            bool all = t > Holds(p.mat);
            // pumps and taps have copper in them, whatever the pipe is made of
            if (!all && (t <= Holds(Mat.Copper) || !Pumps.Exists(u => u.pipe == p) && !Taps.Exists(x => x.at == p.a || x.at == p.b))) { p.cook = Mathf.Max(0f, p.cook - dt); continue; }
            p.cook += dt;
            if (p.cook < Withstands) continue;
            p.cook = 0f;
            string why = inside != 0 ? $"внутри {MaterialDB.Names[inside].ToLowerInvariant()}, {t:0}°C" : $"она стоит в жаре, {t:0}°C";
            if (all) Burst(p, at, why); else BurstFittings(p, why);
            return;                                     // the list has changed: the others wait for the next tick
        }
    }

    void BurstFittings(Pipe p, string why)
    {
        for (int i = Pumps.Count - 1; i >= 0; i--) if (Pumps[i].pipe == p) RemovePump(Pumps[i], false);
        for (int i = Taps.Count - 1; i >= 0; i--) if (Taps[i].at == p.a || Taps[i].at == p.b) RemoveTap(Taps[i], false);
        Alerts.Melts("pipe");
        Alerts.Tell(Alerts.Kind.Fire, Alerts.Level.Red, $"Насосы и вентили на трубе расплавились: {why}", Alerts.Spot(p.At(p.Len * 0.5f)), "pipe-melt");
    }

    /// A pump gives out by itself: too high a voltage.
    public void BurnPump(Pump u, string why)
    {
        var at = Clamp(u.at);
        RemovePump(u, false);
        Gfx.Debris(at, sim.MatTable[Mat.Copper].color, 5);
        Alerts.Tell(Alerts.Kind.Wire, Alerts.Level.Red, $"Насос сгорел: {why}", Alerts.Spot(at));
    }

    /// The piece around that place is gone, with what stood on it, and its metal runs out.
    void Burst(Pipe p, float at, string why)
    {
        var step = StepOf(p);
        float one = ((Vector2)step).magnitude;
        int all = Mathf.RoundToInt(p.Len / one), from = Mathf.RoundToInt(at / one) - Piece / 2, to = from + Piece;
        if (from < Piece) from = 0;                     // no stumps
        if (all - to < Piece) to = all;
        Vector2Int a = p.a + step * from, b = p.a + step * to;
        if (from > 0) { Split(Pipes.IndexOf(p), a); p = Pipes[Pipes.Count - 1]; }
        if (to < all) { int i = Pipes.IndexOf(p); Split(i, b); p = Pipes[i]; }
        var mid = p.At(p.Len * 0.5f);
        var props = sim.MatTable[p.mat];
        var metal = new Fluid();
        metal.Put(props.hotTo, Mathf.RoundToInt(p.paid * FluidSim.PartPerCube), props.hotT + 40f);
        Remove(p, false);
        Pour(mid, metal);
        for (int k = 0; k < 4; k++) Gfx.Debris(mid, props.color, 3);
        Melted++;
        Alerts.Melts("pipe");
        Alerts.Tell(Alerts.Kind.Fire, Alerts.Level.Red, $"Труба плавится: {why}", Alerts.Spot(mid), "pipe-melt");
    }

    public int Melted { get; private set; }             // pieces, since the start (tests)
}
