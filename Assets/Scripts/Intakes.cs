using System;
using System.Collections.Generic;
using UnityEngine;

/// Everything that takes liquid out of the world (cups of casting machines, ends of pipes, wells) asks here; all of it
/// goes to the GPU in one pass (SinkK). One pass at a time: ask only while Ready.
public class Intakes
{
    /// `got`, for every material that came in: material, particles, mean temperature. A look (no room) gets what is there.
    class Asked { public Action<int, int, float> got; public Action done; }

    readonly FluidSim sim;
    readonly FluidSim.SinkGpu[] entries = new FluidSim.SinkGpu[FluidSim.MaxSinks];
    readonly List<Asked> asked = new List<Asked>();
    bool busy;
    int gen;

    public Intakes(FluidSim sim) { this.sim = sim; }

    public bool Ready => !busy;
    public void Clear() { asked.Clear(); gen++; }

    /// Takes up to `room` particles of the materials in `mask` that are not hotter than `hot` out of these cubes. False:
    /// no place in this pass. `done` comes after the last `got`, also when nothing came.
    public bool Ask(RectInt cubes, ulong mask, int room, float hot, Action<int, int, float> got, Action done = null)
    {
        if (busy || asked.Count >= FluidSim.MaxSinks || room <= 0) return false;
        Add(cubes, mask, (uint)room, hot, got, done);
        return true;
    }

    /// Only counts what is there.
    public bool Look(RectInt cubes, ulong mask, Action<int, int, float> got, Action done = null)
    {
        if (busy || asked.Count >= FluidSim.MaxSinks) return false;
        Add(cubes, mask, 0u, 1e9f, got, done);
        return true;
    }

    void Add(RectInt c, ulong mask, uint room, float hot, Action<int, int, float> got, Action done)
    {
        entries[asked.Count] = new FluidSim.SinkGpu { x0 = c.xMin, y0 = c.yMin, x1 = c.xMax - 1, y1 = c.yMax - 1, mask = mask, room = room, hot = hot };
        asked.Add(new Asked { got = got, done = done });
    }

    /// Right before a pass: who takes as much as it has room for asks now and not a tick after the last pass.
    public Action Asking = () => { };

    public void Run()
    {
        if (busy) return;
        Asking();
        if (asked.Count == 0) return;
        busy = true;
        var list = asked.ToArray();
        asked.Clear();
        int g = gen;
        sim.RunSinks(entries, list.Length, res =>
        {
            busy = false;
            if (g != gen) return;                       // another world
            if (res == null) { foreach (var l in list) l.done?.Invoke(); return; }
            for (int k = 0; k < list.Length; k++)
            {
                int at = k * FluidSim.SinkStride;
                if (res[at] > 0)
                    for (int m = 1; m < Mat.Count; m++)
                        if (res[at + 1 + 2 * m] is int n && n > 0) list[k].got(m, n, res[at + 2 + 2 * m] / (float)n);
                list[k].done?.Invoke();
            }
        });
    }
}
