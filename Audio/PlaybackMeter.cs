using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.CoreAudioApi;

namespace DeltaruneMusic;

// A short history of output levels. No audio samples or microphone access are needed.
public sealed class PlaybackMeter : FrameworkElement
{
    private static readonly int[] idle = [8, 18, 26, 18, 8];
    private readonly int[] heights = (int[])idle.Clone();
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background);
    private CancellationTokenSource? monitor;
    private Func<bool>? playing;
    private volatile float peak;

    public PlaybackMeter()
    {
        timer.Tick += (_, _) => Tick();
        Unloaded += (_, _) => SetSource(null);
    }

    internal void SetSource(Func<bool>? source)
    {
        playing = source;
        if (source == null)
        {
            timer.Stop();
            StopMonitor();
        }
        else if (!timer.IsEnabled)
        {
            timer.Start();
            Tick();
        }
    }

    private void Tick()
    {
        if (playing?.Invoke() != true)
        {
            StopMonitor();
            timer.Interval = TimeSpan.FromMilliseconds(120);
            return;
        }
        if (monitor == null)
        {
            timer.Interval = TimeSpan.FromMilliseconds(50);
            var job = monitor = new CancellationTokenSource();
            _ = RunMonitorAsync(job);
        }
        bool changed = false;
        for (int i = 0; i < heights.Length; i++)
        {
            int next = i == heights.Length - 1
                ? 2 + 2 * (int)Math.Round(Math.Sqrt(peak) * 13)
                : heights[i + 1];
            changed |= next != heights[i];
            heights[i] = next;
        }
        if (changed) InvalidateVisual();
    }

    private void StopMonitor()
    {
        if (monitor == null) return;
        monitor.Cancel();
        monitor = null;
        peak = 0;
        idle.CopyTo(heights, 0);
        InvalidateVisual();
    }

    private async Task RunMonitorAsync(CancellationTokenSource job)
    {
        try
        {
            await Task.Run(() => WatchOutput(job.Token), job.Token);
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested) { }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        finally
        {
            // Disposal and cancellation both run on the dispatcher.
            if (monitor == job) StopMonitor();
            job.Dispose();
        }
    }

    private async Task WatchOutput(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var devices = new MMDeviceEnumerator();
                using var output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var sessions = output.AudioSessionManager.Sessions;
                var owned = new List<AudioSessionControl>();
                try
                {
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        var session = sessions[i];
                        if (session.GetProcessID == Environment.ProcessId) owned.Add(session);
                        else session.Dispose();
                    }
                    // Re-enumerate after sustained silence, e.g. when the output device changes.
                    int silent = 0;
                    while (owned.Count > 0 && silent < 40)
                    {
                        token.ThrowIfCancellationRequested();
                        float level = 0;
                        foreach (var session in owned)
                            level = Math.Max(level, session.AudioMeterInformation.MasterPeakValue);
                        if (!float.IsFinite(level)) level = 0;
                        silent = level > 0 ? 0 : silent + 1;
                        if (!token.IsCancellationRequested) peak = Math.Clamp(level, 0, 1);
                        await Task.Delay(50, token).ConfigureAwait(false);
                    }
                }
                finally
                {
                    foreach (var session in owned) session.Dispose();
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or NotSupportedException)
            {
                if (!token.IsCancellationRequested) peak = 0;
            }
            await Task.Delay(400, token).ConfigureAwait(false);
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var brush = (Brush)FindResource("png-meter");
        for (int i = 0; i < heights.Length; i++)
            dc.DrawRectangle(brush, null, new Rect(i * 5, (30 - heights[i]) / 2, 3, heights[i]));
    }
}

public partial class MainWindow
{
    private bool AudibleTrack() => playback.Audible;

    private void UpdateMeter() => StatusIcon?.SetSource(
        IsVisible && WindowState != WindowState.Minimized && (running || preview && !CurrentTrack.Paused)
            ? AudibleTrack : null);
}
