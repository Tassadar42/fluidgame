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
    static readonly Dictionary<string, int> marks = new Dictionary<string, int>();
    static int frames;
    static double syncCost;     // ms one empty wait costs, taken off every mark

    public static void BeginFrame()
    {
        if (!Enabled) return;
        if (syncBuf == null) syncBuf = new ComputeBuffer(1, 4);
        Sync();
        sw.Restart();
        Sync();
        syncCost += sw.Elapsed.TotalMilliseconds;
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
        marks[name] = marks.TryGetValue(name, out int n) ? n + 1 : 1;
    }

    static void Sync() => syncBuf.GetData(syncData);

    public static void Reset() { totals.Clear(); order.Clear(); marks.Clear(); frames = 0; syncCost = 0; }

    public static string Report()
    {
        var sb = new StringBuilder();
        double sum = 0, one = syncCost / Mathf.Max(1, frames);
        foreach (var k in order) { totals[k] = System.Math.Max(0, totals[k] - marks[k] * one); sum += totals[k]; }
        sb.AppendFormat("GPU per frame (avg of {0} frames, {2:0.000} ms of sync taken off every mark): total {1:0.00} ms\n", frames, sum / Mathf.Max(1, frames), one);
        foreach (var k in order)
            sb.AppendFormat("  {0,-16} {1,7:0.000} ms  {2,5:0.0}%\n", k, totals[k] / Mathf.Max(1, frames), 100 * totals[k] / System.Math.Max(1e-6, sum));
        return sb.ToString();
    }
}
