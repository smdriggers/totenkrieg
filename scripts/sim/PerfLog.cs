using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using Godot;

/// <summary>
/// Frame-by-frame timing, off unless the game is started with --perflog=file.csv. Rows are kept in memory and written when the
/// battle scene closes, so logging doesn't disturb what it measures.
/// </summary>
public static class PerfLog
{
    public enum P { Sound, Horde, Soldiers, Units, Guns, Vision, HordeRender, UnitRender, Fx, Count }

    public static bool On;
    public static int Fired, Impacts, NavBuilds;           // events since the last row (main thread)
    static long _preTicks, _fieldTicks; static int _preJobs, _fieldJobs;   // worker-thread sound jobs finished since the last row

    static string _path;
    static readonly double[] _ms = new double[(int)P.Count];
    static readonly List<string> _rows = new();
    static long _lastFrame, _alloc; static double _pause; static int _g0, _g1, _g2; static Rid _vp;

    public static void Start(string path, Viewport vp)
    {
        _path = path; On = true; _vp = vp.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(_vp, true);
        var head = "t,frame_ms";
        for (int i = 0; i < (int)P.Count; i++) head += "," + ((P)i).ToString().ToLowerInvariant();
        _rows.Clear();
        _rows.Add(head + ",gc0,gc1,gc2,gc_pause_ms,alloc_kb,fired,impacts,nav_builds,pre_jobs,pre_ms,field_jobs,field_ms,render_cpu_ms,render_gpu_ms,sources,moving,visible,fps_counter,draw_calls,primitives,pool_queue");
        _lastFrame = 0;
    }

    public static long Now => On ? Stopwatch.GetTimestamp() : 0;
    /// <summary>Charge the time since t0 to a part; returns the new start time.</summary>
    public static long Add(P part, long t0)
    {
        if (!On) return 0;
        long t = Stopwatch.GetTimestamp();
        _ms[(int)part] += (t - t0) * 1000.0 / Stopwatch.Frequency;
        return t;
    }
    public static void PreJob(long t0) { if (On) { Interlocked.Add(ref _preTicks, Stopwatch.GetTimestamp() - t0); Interlocked.Increment(ref _preJobs); } }
    public static void FieldJob(long t0) { if (On) { Interlocked.Add(ref _fieldTicks, Stopwatch.GetTimestamp() - t0); Interlocked.Increment(ref _fieldJobs); } }

    /// <summary>End of Battle._Process: one row, covering the time since the previous call.</summary>
    public static void Frame(Battle b)
    {
        if (!On) return;
        long t = Stopwatch.GetTimestamp();
        long alloc = GC.GetTotalAllocatedBytes(); double pause = GC.GetTotalPauseDuration().TotalMilliseconds;
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        double ToMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        if (_lastFrame != 0)
        {
            var c = CultureInfo.InvariantCulture;
            var s = new System.Text.StringBuilder();
            s.Append(b.SimTime.ToString("F3", c)).Append(',').Append(ToMs(t - _lastFrame).ToString("F2", c));
            foreach (var m in _ms) s.Append(',').Append(m.ToString("F2", c));
            s.Append(c, $",{g0 - _g0},{g1 - _g1},{g2 - _g2},{pause - _pause:F2},{(alloc - _alloc) / 1024},{Fired},{Impacts},{NavBuilds}");
            s.Append(c, $",{Interlocked.Exchange(ref _preJobs, 0)},{ToMs(Interlocked.Exchange(ref _preTicks, 0)):F2},{Interlocked.Exchange(ref _fieldJobs, 0)},{ToMs(Interlocked.Exchange(ref _fieldTicks, 0)):F2}");
            s.Append(c, $",{RenderingServer.ViewportGetMeasuredRenderTimeCpu(_vp):F2},{RenderingServer.ViewportGetMeasuredRenderTimeGpu(_vp):F2},{b.Sound.ActiveCount},{b.Horde.Moving},{b.Horde.VisibleCount},{Engine.GetFramesPerSecond():F0}");
            s.Append(c, $",{RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)},{RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)},{ThreadPool.PendingWorkItemCount}");
            _rows.Add(s.ToString());
        }
        Array.Clear(_ms); Fired = 0; Impacts = 0; NavBuilds = 0;
        (_lastFrame, _alloc, _pause, _g0, _g1, _g2) = (t, GC.GetTotalAllocatedBytes(), pause, g0, g1, g2);
    }

    public static void Stop()
    {
        if (!On) return;
        On = false;
        File.WriteAllLines(_path, _rows);
        GD.Print($"[Perf] wrote {_rows.Count - 1} frames to {_path}");
    }
}
