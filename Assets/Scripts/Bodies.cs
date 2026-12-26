using System;
using UnityEngine;

/// What is left of something built of ordinary cubes: a machine, a drill, a valve. Its cubes burn and melt one by one and
/// only the GPU knows, so it is looked at once a second (FluidSim.CountBuilt). It works as ever until more than Spare of it
/// is gone. Past that it falls: what burns collapses into a heap; metal gets one temperature all over, just past its melting
/// point if it was cooler, and runs out as a whole (FluidSim.MeltDown). The lost cubes can be put back: Repair.cs.
/// Such cubes conduct little heat (Casing), so metal melts from the side of the heat and there is time to do something.
public class Body
{
    public const float Spare = 0.3f;        // share of its cubes it does without
    const float Every = 1f;                 // s between looks
    const float Soft = 0.9f;                // share of its melting point it is in danger from

    public float nextCheck;
    public int whole, lost, burning;        // cubes, at the last look
    public float hot, mean;                 // its hottest cube, all of it, °C
    public float meltsAt = float.PositiveInfinity;

    public float Loss => whole > 0 ? lost / (float)whole : 0f;
    public bool InDanger => hot >= Soft * meltsAt;

    /// What is still in it of the `paid` pieces, and so comes back when it is taken down: the lost cubes have run out as melt
    /// or burnt. In full it would make metal out of nothing.
    public int Kept(int paid) => Mathf.FloorToInt(paid * (1f - Loss) + 1e-3f);
    public BuildCatalog.Option Kept(BuildCatalog.Option o) =>
        new BuildCatalog.Option { mat = o.mat, item = o.item, count = Kept(o.count), also = o.also, alsoCount = Kept(o.alsoCount) };

    /// Its cubes are being put up: they are not all there yet.
    public void Rest(float seconds) { nextCheck = GameClock.Now + seconds; lost = burning = 0; hot = mean = 0f; }

    /// Every frame. fell(melted): it stands no longer. False when no result slot is free: next frame.
    public bool Look(FluidSim sim, RectInt at, int cubes, int mat, Func<bool> there, Action<bool> fell, ulong mask = ulong.MaxValue)
    {
        if (GameClock.Now < nextCheck) return true;
        float asked = nextCheck = GameClock.Now + Every;
        if (!sim.CountBuilt(at.x, at.y, at.width, at.height, counts =>
        {
            if (nextCheck != asked || !there()) return;     // rebuilt or looked at again since
            int left = 0, fire = 0;
            for (int i = 1; i < Mat.Count; i++) { left += counts[i]; fire += counts[Mat.Count + i]; }
            whole = cubes; lost = Mathf.Clamp(cubes - left, 0, cubes); burning = fire;
            hot = counts[0]; mean = left > 0 ? counts[Mat.Count] / (float)left : 0f;
            var p = sim.MatTable[mat];
            meltsAt = MaterialDB.Burns(p) || p.hotTo == 0 ? float.PositiveInfinity : p.hotT;
            // cold: it was not the heat that took them (the debug brush)
            if (Loss > Spare) fell(hot > 0.3f * meltsAt);
        }, mask)) { nextCheck = 0f; return false; }
        return true;
    }
}
