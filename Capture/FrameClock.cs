using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace DeltaruneMusic;

// Absolute deadlines prevent the previous frame's work from extending each period.
// Only the worker acquires/releases frames. During the callback the dispatcher
// borrows the texture exclusively for region reads and owns recognition and audio.
internal sealed class FrameClock(Dispatcher dispatcher, Action tick, CaptureSource capture) : IDisposable
{
    private readonly AutoResetEvent changed = new(false);
    private Thread? worker;
    private volatile bool enabled, disposed;
    private volatile int rate = 15;
    private sealed record Target(IntPtr Window, PixelBox Bounds, CaptureMode Mode);
    private volatile Target? requested;
    private Target? acquired;
    private readonly AutoResetEvent completed = new(false);
    private FrameStatus status;
    public double AcquireMs { get; private set; }
    public int Missed { get; private set; }

    public void Detach() => requested = null;

    public bool TryFrame(IntPtr window, PixelBox bounds, CaptureMode mode, out FrameStatus result)
    {
        var target = requested;
        if (target == null || target.Window != window || target.Bounds != bounds || target.Mode != mode)
            requested = target = new Target(window, bounds, mode);
        result = status;
        return ReferenceEquals(acquired, target);
    }

    public int Rate
    {
        get => rate;
        set
        {
            if (rate == value || disposed) return;
            rate = value;
            if (enabled) changed.Set();
        }
    }

    public void Start()
    {
        if (disposed || enabled) return;
        enabled = true;
        if (worker == null)
        {
            worker = new Thread(Run) { IsBackground = true, Name = "Recognition clock" };
            worker.Start();
        }
        else changed.Set();
    }

    public void Stop()
    {
        if (!enabled) return;
        enabled = false;
        changed.Set();
    }

    private void Run()
    {
        using var timer = new EventWaitHandle(false, EventResetMode.AutoReset);
        using var handle = CreateWaitableTimerExW(IntPtr.Zero, null, 2, 0x100002);
        if (!handle.IsInvalid) timer.SafeWaitHandle = handle;
        WaitHandle[] signals = [changed, timer];
        Action dispatch = () =>
        {
            if (disposed) return;
            try { if (enabled) tick(); }
            finally { if (!disposed) completed.Set(); }
        };
        double next = 0;
        int previousRate = 0;
        try
        {
            while (!disposed)
            {
                if (!enabled)
                {
                    capture.CloseWindow();
                    previousRate = 0;
                    changed.WaitOne();
                    continue;
                }
                int hz = rate;
                double period = Stopwatch.Frequency / (double)hz;
                if (previousRate != hz)
                {
                    next = Stopwatch.GetTimestamp();
                    previousRate = hz;
                    Missed = 0;
                }
                double remaining = next - Stopwatch.GetTimestamp();
                if (remaining > 0)
                {
                    long due = -Math.Max(1, (long)(remaining * TimeSpan.TicksPerSecond / Stopwatch.Frequency));
                    bool reschedule = !handle.IsInvalid && SetWaitableTimer(handle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)
                        ? WaitHandle.WaitAny(signals) == 0
                        : changed.WaitOne((int)Math.Ceiling(-due / (double)TimeSpan.TicksPerMillisecond));
                    if (reschedule) continue;
                }
                acquired = requested;
                if (acquired != null)
                {
                    long start = Stopwatch.GetTimestamp();
                    status = capture.Poll(acquired.Window, acquired.Bounds, acquired.Mode, hz);
                    // Retry once if polling just preceded a frame. Sleep on the
                    // existing high-resolution timer instead of spinning.
                    if (capture.Active == CaptureMode.Wgc && status == FrameStatus.Unchanged && hz == 60 && !handle.IsInvalid)
                    {
                        long delay = -30000; // 3 ms
                        if (SetWaitableTimer(handle, ref delay, 0, IntPtr.Zero, IntPtr.Zero, false) &&
                            WaitHandle.WaitAny(signals) == 1 && enabled && !disposed)
                            status = capture.Poll(acquired.Window, acquired.Bounds, acquired.Mode, hz);
                    }
                    AcquireMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
                if (disposed) break;
                dispatcher.InvokeAsync(dispatch, DispatcherPriority.Input);
                completed.WaitOne();
                if (disposed) break;
                if (requested == null) capture.CloseWindow();
                // Return the texture before sleeping so the next image can arrive between ticks.
                else capture.ReleaseFrame();

                next += period;
                double now = Stopwatch.GetTimestamp();
                Missed = 0;
                if (now > next)
                {
                    // One late tick can start immediately. Never replay a backlog.
                    Missed = (int)((now - next) / period);
                    next = now;
                }
            }
        }
        finally { capture.Dispose(); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        enabled = false;
        changed.Set();
        completed.Set();
        if (worker is null) capture.Dispose();
        else worker.Join();
        changed.Dispose();
        completed.Dispose();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeWaitHandle CreateWaitableTimerExW(IntPtr attributes, string? name, uint flags, uint access);
    [DllImport("kernel32.dll")]
    private static extern bool SetWaitableTimer(SafeWaitHandle handle, ref long dueTime, int period,
        IntPtr callback, IntPtr arg, bool resume);
}
