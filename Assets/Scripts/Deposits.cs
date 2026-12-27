using System;
using System.Collections.Generic;
using UnityEngine;

/// Liquid on the CPU: what stands in a pipe or in the tank of a machine, first in, first out. Counted in particles, whole
/// ones, so nothing is lost on the way.
public class Fluid
{
    public struct Bit { public int mat, n; public float temp; }
    public readonly List<Bit> bits = new List<Bit>();
    public int Total { get; private set; }

    public void Put(int mat, int n, float temp)
    {
        if (n <= 0) return;
        Total += n;
        if (bits.Count > 0 && bits[bits.Count - 1].mat == mat) bits[bits.Count - 1] = Mix(bits[bits.Count - 1], n, temp);
        else bits.Add(new Bit { mat = mat, n = n, temp = temp });
    }

    /// Back to where it was taken from.
    public void Return(int mat, int n, float temp)
    {
        if (n <= 0) return;
        Total += n;
        if (bits.Count > 0 && bits[0].mat == mat) bits[0] = Mix(bits[0], n, temp);
        else bits.Insert(0, new Bit { mat = mat, n = n, temp = temp });
    }

    static Bit Mix(Bit b, int n, float temp) => new Bit { mat = b.mat, n = b.n + n, temp = (b.temp * b.n + temp * n) / (b.n + n) };

    /// Up to `most` of what comes first; 0: it is empty.
    public int Take(int most, out int mat, out float temp)
    {
        mat = 0; temp = 0f;
        if (bits.Count == 0 || most <= 0) return 0;
        var b = bits[0];
        mat = b.mat; temp = b.temp;
        int n = Mathf.Min(most, b.n);
        b.n -= n;
        Total -= n;
        if (b.n == 0) bits.RemoveAt(0); else bits[0] = b;
        return n;
    }

    /// The same of the first liquid that is in the mask.
    public int TakeOf(ulong mask, int most, out int mat, out float temp)
    {
        mat = 0; temp = 0f;
        for (int i = 0; i < bits.Count && most > 0; i++)
        {
            var b = bits[i];
            if (((mask >> b.mat) & 1ul) == 0) continue;
            mat = b.mat; temp = b.temp;
            int n = Mathf.Min(most, b.n);
            b.n -= n;
            Total -= n;
            if (b.n == 0) bits.RemoveAt(i); else bits[i] = b;
            return n;
        }
        return 0;
    }

    public int First => bits.Count > 0 ? bits[0].mat : 0;
    public int Of(int mat) { int n = 0; foreach (var b in bits) if (b.mat == mat) n += b.n; return n; }
    public void Clear() { bits.Clear(); Total = 0; }

    public void Write(SaveWriter w)
    {
        w.Write(bits.Count);
        foreach (var b in bits) { w.WriteMat(b.mat); w.Write(b.n); w.Write(b.temp); }
    }

    public void Read(SaveReader r)
    {
        Clear();
        for (int k = r.ReadInt32(); k > 0; k--) { int mat = r.ReadMat(), n = r.ReadInt32(); float t = r.ReadSingle(); if (mat != 0) Put(mat, n, t); }
    }

    /// Particles as cubes, for people.
    public static string Cubes(float particles) => (particles / FluidSim.PartPerCube).ToString(particles < 10f * FluidSim.PartPerCube ? "0.0" : "0", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
}

/// Rock with a liquid in its pores: the cubes are ordinary ones and sleep, the amount is a number here. All wells that
/// reach a deposit share it. A spring refills, oil does not.
public class Deposits : ISaved
{
    public class Deposit
    {
        public WorldGen.Deposit rock;
        public double left;                                  // cubes of liquid
        public readonly HashSet<int> gone = new HashSet<int>();     // cubes that were dug out
        public float Room => rock.cubes.Length * rock.perCube;
        public float Max => (rock.cubes.Length - gone.Count) * rock.perCube;
        public float Share => (float)(left / Math.Max(1f, Room));
        public bool Has(int cube) => Array.BinarySearch(rock.cubes, cube) >= 0;
    }

    public readonly List<Deposit> List = new List<Deposit>();
    /// Digging one of its cubes out lets this much liquid go: where, what, particles.
    public Action<Vector2, int, int> Spill = (at, mat, n) => { };

    /// For the world that stands now.
    public void Reset()
    {
        List.Clear();
        if (ScenePresets.World == null) return;
        foreach (var d in ScenePresets.World.DepositList) List.Add(new Deposit { rock = d, left = d.cubes.Length * d.perCube });
    }

    public void Clear() => List.Clear();

    public void Update(float dt)
    {
        foreach (var d in List)
            if (d.left < d.Max) d.left = Math.Min(d.Max, d.left + d.rock.refill * dt);
            else d.left = d.Max;
    }

    public Deposit At(int cube) => List.Find(d => d.Has(cube) && !d.gone.Contains(cube));

    public bool Holds(int mat) => List.Exists(d => d.rock.mat == mat);

    /// Up to n particles out of it.
    public static int Take(Deposit d, int n)
    {
        n = Mathf.Min(n, (int)(d.left * FluidSim.PartPerCube + 1e-6));
        d.left -= n / (double)FluidSim.PartPerCube;
        return n;
    }

    /// These cubes (index in the world) are no more: their share of the liquid goes, a cube of it each runs out.
    public void Dug(IEnumerable<int> cubes)
    {
        foreach (int q in cubes)
        {
            var d = At(q);
            if (d == null) continue;
            float share = 1f / Mathf.Max(1, d.rock.cubes.Length - d.gone.Count);
            int n = Take(d, Mathf.Min(Mathf.RoundToInt(FluidSim.PartPerCube), (int)(d.left * share * FluidSim.PartPerCube)));
            d.left *= 1.0 - share;
            d.gone.Add(q);
            if (n > 0) Spill(new Vector2(q % FluidSim.CubesW + 0.5f, q / FluidSim.CubesW + 0.5f) * FluidSim.Cube, d.rock.liquid, n);
        }
    }

    // ------------------------------------------------------------ saving
    public string Id => "deposits";
    public int Version => 1;

    public void Write(SaveWriter w)
    {
        w.Write(List.Count);
        foreach (var d in List)
        {
            w.Write(d.left);
            w.Write(d.gone.Count);
            foreach (int q in d.gone) w.Write(q);
        }
    }

    public void Read(SaveReader r)
    {
        int n = r.ReadInt32();
        foreach (var d in List) d.gone.Clear();
        for (int i = 0; i < n; i++)
        {
            double left = r.ReadDouble();
            var d = i < List.Count ? List[i] : null;
            if (d != null) d.left = left;
            for (int k = r.ReadInt32(); k > 0; k--) { int q = r.ReadInt32(); d?.gone.Add(q); }
        }
    }
}
