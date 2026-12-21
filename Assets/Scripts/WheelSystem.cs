using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;

/// Hinged paddle wheels (1 rotational DOF) - the first kind of dynamic object. Fluid pushes the blades
/// on the GPU, the accumulated angular impulse is read back and integrated here. Heat: the wheel body is
/// split into Sectors sectors that turn with it; each has its own temperature (WheelHeatK on the GPU).
/// If any sector passes the material's melting point the whole wheel breaks and melts.
public class WheelSystem
{
    public const int Sectors = 8;    // = WHEEL_SECTORS in SimCommon.hlsl

    [StructLayout(LayoutKind.Sequential)]
    public struct WheelGpu
    {
        public Vector2 center; public float angle, omega;
        public float radius, hub, halfThick, bladeCount;
        public float mat, sectorCap;
    }

    public class Wheel
    {
        public Vector2 center;
        public float angle, omega;
        public float radius = 40, hub = 5, halfThick = 0.8f;
        public int blades = 6;
        public int mat = Mat.Metal;
        public readonly float[] temps = { 20, 20, 20, 20, 20, 20, 20, 20 };
        public float Rpm => omega * 60f / (2f * Mathf.PI);
        public float MaxTemp { get { float m = temps[0]; foreach (var t in temps) m = Mathf.Max(m, t); return m; } }
        /// Body area in world units^2 (blades + hub).
        public float Area => blades * (radius - hub) * 2f * halfThick + Mathf.PI * hub * hub;
    }

    public const int Max = 8;
    public const float TorqueScale = 100f;
    public readonly List<Wheel> List = new List<Wheel>();
    public float MassScale = 0.1f;
    public float Friction = 0.1f;        // viscous, 1/s
    public float StaticFriction = 0.01f; // rad/s^2

    readonly WheelGpu[] gpu = new WheelGpu[Max];
    /// Bumped whenever the list changes: sector temperatures read back for an older list are dropped.
    public int Version { get; private set; }
    public bool TempsDirty { get; private set; }

    public int Count => List.Count;

    public void Add(Vector2 center, float radius, int blades, int mat = Mat.Metal)
    {
        if (List.Count >= Max) return;
        List.Add(new Wheel { center = center, radius = radius, blades = blades, mat = mat, hub = Mathf.Max(3f, radius * 0.12f) });
        Changed();
    }

    public List<Wheel> RemoveNear(Vector2 p, float r)
    {
        var removed = List.FindAll(w => Vector2.Distance(w.center, p) < r + w.hub);
        if (removed.Count > 0) { List.RemoveAll(removed.Contains); Changed(); }
        return removed;
    }

    public void Remove(Wheel w) { if (List.Remove(w)) Changed(); }

    void Changed() { Version++; TempsDirty = true; }

    public float Inertia(Wheel w)
    {
        float r3 = w.radius * w.radius * w.radius - w.hub * w.hub * w.hub;
        return Mathf.Max(1f, MassScale * w.blades * (2f * w.halfThick) * r3 / 3f * 0.25f);
    }

    public void Advance(float dt)
    {
        foreach (var w in List)
        {
            w.omega *= Mathf.Exp(-Friction * dt);
            float sf = StaticFriction * dt;
            w.omega = Mathf.Abs(w.omega) <= sf ? 0f : w.omega - Mathf.Sign(w.omega) * sf;
            w.angle = Mathf.Repeat(w.angle + w.omega * dt, 2f * Mathf.PI);
        }
    }

    public void ApplyImpulses(NativeArray<int> data)
    {
        for (int i = 0; i < List.Count && i < data.Length; i++)
        {
            var w = List[i];
            // single heavy hits (water drops) must not fling the light wheel: limit the change per frame
            w.omega += Mathf.Clamp(data[i] / TorqueScale / Inertia(w), -0.15f, 0.15f);
            // keep blade tip motion below ~0.7 cell per substep so particles cannot tunnel through
            float maxOmega = 120f / Mathf.Max(10f, w.radius);
            w.omega = Mathf.Clamp(w.omega, -maxOmega, maxOmega);
        }
    }

    public void Upload(ComputeBuffer buf, MatProps[] mats)
    {
        for (int i = 0; i < List.Count; i++)
        {
            var w = List[i];
            gpu[i] = new WheelGpu
            {
                center = w.center, angle = w.angle, omega = w.omega,
                radius = w.radius, hub = w.hub, halfThick = w.halfThick, bladeCount = w.blades,
                mat = w.mat, sectorCap = mats[w.mat].heatCap * w.Area / (FluidSim.Cube * FluidSim.Cube) / Sectors,
            };
        }
        buf.SetData(gpu);
    }

    /// Writes the CPU copy of all sector temperatures (after the list changed).
    public void UploadTemps(ComputeBuffer buf)
    {
        var t = new float[Max * Sectors];
        for (int i = 0; i < t.Length; i++) t[i] = 20f;
        for (int i = 0; i < List.Count; i++) List[i].temps.CopyTo(t, i * Sectors);
        buf.SetData(t);
        TempsDirty = false;
    }

    public void ReadTemps(NativeArray<float> d, int version)
    {
        if (version != Version) return;
        for (int i = 0; i < List.Count; i++)
            for (int s = 0; s < Sectors; s++) List[i].temps[s] = d[i * Sectors + s];
    }
}
