using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;

/// Hinged paddle wheels (1 rotational DOF) - the first kind of dynamic object. Fluid pushes the blades and WheelK turns
/// them on the GPU, angle and speed are read back here. Heat: the wheel body is
/// split into Sectors sectors that turn with it; each has its own temperature (WheelHeatK on the GPU).
/// If any sector passes the material's melting point the whole wheel breaks and melts.
public partial class WheelSystem
{
    public const int Sectors = 8;    // = WHEEL_SECTORS in SimCommon.hlsl

    [StructLayout(LayoutKind.Sequential)]
    public struct WheelGpu
    {
        public Vector2 center; public float angle, omega;
        public float radius, hub, halfThick, bladeCount;
        public float mat, sectorCap, rows, heavy, push, stiff;
    }

    public class Wheel
    {
        public Vector2 center;
        public float angle, omega;      // read back, 1-3 frames old
        public float load;              // braking torque of what it drives
        public int dynamo;              // material of the rotor on its axle (0: none), see PowerSystem
        public bool held;               // braked by a signal (SignalSystem)
        public float drag, watts, could, dynamoLoad;    // what the dynamo adds to the friction, gives, could give, its load 0..1
        public float radius = 40, hub = 5, halfThick = 0.8f;
        public int blades = 6;
        public int rows = 1;            // of blades one behind the other on one shaft: more than one is a big turbine
        public bool Big => rows > 1;
        public int mat = Mat.Metal;
        public readonly float[] temps = { 20, 20, 20, 20, 20, 20, 20, 20 };
        public float Rpm => omega * 60f / (2f * Mathf.PI);
        public float MaxTemp { get { float m = temps[0]; foreach (var t in temps) m = Mathf.Max(m, t); return m; } }
        /// Body area in world units^2 (blades + hub).
        public float Area => rows * (blades * (radius - hub) * 2f * halfThick + Mathf.PI * hub * hub);
    }

    public const int Max = 16;
    // A big turbine, as in a power station: several rows of blades on one shaft, the flow gives something to each of them, and
    // one large generator. It weighs more than it is pushed harder and its bearings stick: a weak flow does not even start it,
    // a strong one gives several times the current of a plain wheel of that size (a dynamo's rating follows the inertia).
    public const int BigRows = 4, BigBlades = 8;
    public static float BigHeavy = 4.5f, BigPush = 3.3f, BigStiff = 16f;
    public readonly List<Wheel> List = new List<Wheel>();
    public float MassScale = 0.1f;
    public float Friction = 0.1f;        // viscous, 1/s
    public float StaticFriction = 0.01f; // rad/s^2

    readonly WheelGpu[] gpu = new WheelGpu[Max];
    /// Bumped whenever the list changes: sector temperatures read back for an older list are dropped.
    public int Version { get; private set; }
    public bool TempsDirty { get; private set; }
    public bool StateDirty { get; private set; } = true;

    public int Count => List.Count;

    public void Add(Vector2 center, float radius, int blades, int mat = Mat.Metal, int rows = 1)
    {
        if (List.Count >= Max) return;
        List.Add(new Wheel { center = center, radius = radius, blades = blades, mat = mat, hub = HubOf(radius), rows = rows });
        Changed();
    }

    public static float HubOf(float radius) => Mathf.Max(3f, radius * 0.12f);

    /// As WheelK reckons it.
    public float Inertia(Wheel w) => Mathf.Max(1f, MassScale * w.blades * 2f * w.halfThick * (w.radius * w.radius * w.radius - w.hub * w.hub * w.hub) / 3f * 0.25f) * (w.Big ? BigHeavy : 1f);

    public List<Wheel> RemoveNear(Vector2 p, float r)
    {
        var removed = List.FindAll(w => Vector2.Distance(w.center, p) < r + w.hub);
        if (removed.Count > 0) { List.RemoveAll(removed.Contains); Changed(); }
        return removed;
    }

    public void Remove(Wheel w) { if (List.Remove(w)) Changed(); }

    void Changed() { Version++; TempsDirty = StateDirty = true; }

    /// Writes the wheels as the CPU knows them (after the list changed): from then on WheelK turns them.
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
                rows = w.rows, heavy = w.Big ? BigHeavy : 1f, push = w.Big ? BigPush : 1f, stiff = w.Big ? BigStiff : 1f,
            };
        }
        buf.SetData(gpu);
        StateDirty = false;
    }

    /// Angle and speed as they were a few frames ago.
    public void ReadState(NativeArray<WheelGpu> d, int version)
    {
        if (version != Version) return;
        for (int i = 0; i < List.Count; i++) { List[i].angle = d[i].angle; List[i].omega = d[i].omega; }
    }

    readonly Vector4[] loads = new Vector4[Max];
    /// What WheelK needs every step: friction and the brakes.
    public Vector4[] Loads
    {
        get
        {
            for (int i = 0; i < Max; i++) loads[i] = i < List.Count ? new Vector4(List[i].load, List[i].drag) : Vector4.zero;
            return loads;
        }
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
