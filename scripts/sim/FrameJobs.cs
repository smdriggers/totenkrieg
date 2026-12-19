using System;
using System.Threading;

/// <summary>
/// A Parallel.For for work the current frame needs finished. Parallel.For queues helpers on the thread pool and waits for them even if
/// they haven't started, so a frame can stall behind whatever background job (fog sweep, sound field) got there first. Here the calling
/// thread works through the blocks itself, pool threads help if they happen to be free, and it only waits for blocks already begun.
/// </summary>
public static class FrameJobs
{
    class Run
    {
        public int Next, Done, Count; public Action<int> Body; public Exception Error;
        public void Work()
        {
            int b;
            while ((b = Interlocked.Increment(ref Next) - 1) < Count)
            {
                try { Body(b); }
                catch (Exception e) { Volatile.Write(ref Error, e); }
                finally { Interlocked.Increment(ref Done); }
            }
        }
    }

    public static void For(int count, Action<int> body)
    {
        var run = new Run { Count = count, Body = body };
        int helpers = Math.Min(count, Environment.ProcessorCount) - 1;
        for (int i = 0; i < helpers; i++) ThreadPool.UnsafeQueueUserWorkItem(static r => r.Work(), run, false);   // one that starts late finds nothing left to do
        run.Work();
        var spin = new SpinWait();
        while (Volatile.Read(ref run.Done) < count) spin.SpinOnce();
        if (run.Error != null) throw new AggregateException(run.Error);
    }
}
