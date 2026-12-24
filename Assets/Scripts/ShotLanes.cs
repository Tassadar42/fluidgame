using System;
using System.Collections.Generic;
using UnityEngine;

/// The ways of the launchers' shots, kept free by the build menu: a launcher goes only where nothing solid stands above
/// its muzzle, and nothing is built in the lane of one that stands or is ordered. Loose cubes, liquids and steam do not
/// count, and nobody looks again after building.
public partial class BuildUI
{
    public const string LaneText = "Здесь пролетает снаряд пушки доставки: строить нельзя";

    readonly List<RectInt> lanes = new List<RectInt>();
    (int, int, int) lanesKey;

    /// Lanes of all launchers, standing and ordered.
    List<RectInt> Lanes
    {
        get
        {
            var key = (Time.frameCount, Machines.List.Count, Sites.List.Count);
            if (key == lanesKey) return lanes;
            lanesKey = key;
            lanes.Clear();
            foreach (var m in Machines.List) if (m.kind == MachineKind.Launcher) lanes.Add(MachineSystem.Lane(m.origin));
            foreach (var s in Sites.List) if (s.lane.height > 0) lanes.Add(s.lane);
            return lanes;
        }
    }

    bool OnShotLane(Vector2Int q)
    {
        foreach (var l in Lanes) if (l.Contains(q)) return true;
        return false;
    }

    /// A thing with these cubes (local to the rectangle) would stand in a lane.
    bool LaneHit(RectInt r, Func<int, int, bool> body)
    {
        foreach (var l in Lanes)
            for (int y = Mathf.Max(r.yMin, l.yMin); y < Mathf.Min(r.yMax, l.yMax); y++)
            for (int x = Mathf.Max(r.xMin, l.xMin); x < Mathf.Min(r.xMax, l.xMax); x++)
                if (body(x - r.xMin, y - r.yMin)) return true;
        return false;
    }

    static bool Meets(RectInt lane, Vector2 center, float radius)
    {
        const float C = FluidSim.Cube;
        var p = new Vector2(Mathf.Clamp(center.x, lane.xMin * C, lane.xMax * C), Mathf.Clamp(center.y, lane.yMin * C, lane.yMax * C));
        return Vector2.Distance(p, center) < radius;
    }

    bool LaneHit(Vector2 center, float radius) => Lanes.Exists(l => Meets(l, center, radius));

    int[] hardTop;                  // highest solid cube of every column (FluidSim.TopOf), read while a launcher is on the cursor
    int hardFrame = -1000, hardAsked = -1000;

    public void FollowSky()
    {
        if (Time.frameCount - hardAsked < 10) return;
        hardAsked = Time.frameCount;
        sim.ReadHardTop(top => { if (top != null) { hardTop = top; hardFrame = Time.frameCount; } });
    }

    /// What stands in the way of a launcher's shot, null if nothing does (or the sky is not read yet).
    string SkyBlocked(Vector2Int origin)
    {
        var lane = MachineSystem.Lane(origin);
        if (Machines.Overlaps(lane) || Drills.Overlaps(lane)) return "над стволом механизм";
        if (Sites.Overlaps(lane) || Sites.List.Exists(s => s.IsWheel && Meets(lane, s.wheelCenter, s.wheelRadius))) return "над стволом стройка";
        if (sim.Wheels.List.Exists(w => Meets(lane, w.center, w.radius))) return "над стволом турбина";
        if (hardTop == null || Time.frameCount - hardFrame > 60) return null;
        for (int x = Mathf.Max(0, lane.xMin); x < Mathf.Min(FluidSim.CubesW, lane.xMax); x++)
            if (FluidSim.TopOf(hardTop[x]) >= lane.yMin) return $"над стволом преграда на высоте {FluidSim.TopOf(hardTop[x]) - lane.yMin + 1} куб.";
        return null;
    }

    static void DrawLane(RectInt l, bool bad)
    {
        var r = MachineSystem.GuiRect(l);
        if (r.xMax < 0 || r.x > Screen.width) return;
        float top = Mathf.Max(r.y, 0f), bottom = Mathf.Min(r.yMax, Screen.height);
        if (bottom <= top) return;
        r = new Rect(r.x, top, r.width, bottom - top);
        var c = bad ? new Color(1f, 0.3f, 0.25f) : new Color(0.45f, 0.85f, 1f);
        Gfx.Fill(r, new Color(c.r, c.g, c.b, bad ? 0.3f : 0.1f));
        for (int k = 0; k < 2; k++) Gfx.Fill(new Rect(k == 0 ? r.x : r.xMax - 1f, r.y, 1f, r.height), new Color(c.r, c.g, c.b, bad ? 0.9f : 0.45f));
        // chevrons running up
        float step = 60f, run = Mathf.Repeat(Time.unscaledTime * 50f, step), w = Mathf.Clamp(r.width * 0.3f, 3f, 12f);
        for (float y = bottom - run; y > top; y -= step)
        {
            Gfx.Line(new Vector2(r.center.x - w, y + w), new Vector2(r.center.x, y), 2f, new Color(c.r, c.g, c.b, 0.5f));
            Gfx.Line(new Vector2(r.center.x + w, y + w), new Vector2(r.center.x, y), 2f, new Color(c.r, c.g, c.b, 0.5f));
        }
    }

    /// All lanes while something is being built; red the ones the ghost would block.
    void DrawLanes(Func<RectInt, bool> hit)
    {
        foreach (var l in Lanes) DrawLane(l, hit != null && hit(l));
    }
}
