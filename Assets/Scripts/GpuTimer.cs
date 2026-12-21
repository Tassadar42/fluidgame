using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEngine;

/// Benchmark-only GPU timing: after each marked phase the CPU waits for the GPU (tiny readback),
/// so the wall time between marks is the GPU time of that phase. Adds sync overhead, use for
/// relative numbers only. Enabled with the -bench command line flag.
public static class GpuTimer
{
    public static bool Enabled;
    static ComputeBuffer syncBuf;
    static readonly int[] syncData = new int[1];
    static readonly Stopwatch sw = new Stopwatch();
    static readonly Dictionary<string, double> totals = new Dictionary<string, double>();
    static readonly List<string> order = new List<string>();
    static int frames;

    public static void BeginFrame()
    {
        if (!Enabled) return;
        if (syncBuf == null) syncBuf = new ComputeBuffer(1, 4);
        Sync();
        sw.Restart();
        frames++;
    }

    public static void Mark(string name)
    {
        if (!Enabled) return;
        Sync();
        double ms = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        if (!totals.ContainsKey(name)) { totals[name] = 0; order.Add(name); }
        totals[name] += ms;
    }

    static void Sync() => syncBuf.GetData(syncData);

    public static void Reset() { totals.Clear(); order.Clear(); frames = 0; }

    public static string Report()
    {
        var sb = new StringBuilder();
        double sum = 0;
        foreach (var k in order) sum += totals[k];
        sb.AppendFormat("GPU per frame (avg of {0} frames, incl. sync overhead): total {1:0.00} ms\n", frames, sum / Mathf.Max(1, frames));
        foreach (var k in order)
            sb.AppendFormat("  {0,-16} {1,7:0.000} ms  {2,5:0.0}%\n", k, totals[k] / Mathf.Max(1, frames), 100 * totals[k] / System.Math.Max(1e-6, sum));
        return sb.ToString();
    }
}
