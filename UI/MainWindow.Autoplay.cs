using System.Diagnostics;
using System.Windows;

namespace DeltaruneMusic;

public partial class MainWindow
{
    private void CloseCapture()
    {
        followingRoblox = false;
        timer.Detach();
    }

    private void OnAutoplayClick(object sender, RoutedEventArgs e) => ToggleAutoplay();

    private void ToggleAutoplay()
    {
        if (workingWithConfig) return;
        bool wasRunning = running;
        StopPlayback();
        if (wasRunning) return;

        Notify("On");
        running = true;
        fallbackDxgi = false;
        UpdateToolsExclusion();
        _ = CaptureBorder.RequestAsync(settings.Capture);
        UpdateInterval(idle: true);
        timer.Start();
        sessionTimer.Start();
        RefreshControls();
        ShowState("Switch");
    }

    private void StopPlayback()
    {
        if (running && messageKey == "On") messageKey = "Ready";
        previewClock.Stop();
        pendingSeek = null;
        running = preview = false;
        fallbackDxgi = false;
        UpdateToolsExclusion();
        timer.Stop();
        sessionTimer.Stop();
        robloxSession.Dispose();
        activeRoblox = IntPtr.Zero;
        activeRobloxProcess = 0;
        ResetBattle();
        RefreshControls();
    }

    private void ResetBattle()
    {
        playback.Reset();
        battle.Reset();
        analyzer.ClearMatch();
        CloseCapture();
        UpdateInterval(idle: true);
        ClearMetrics();
    }

    private void CheckRobloxSession(object? sender, EventArgs e)
    {
        if (activeRobloxProcess == 0)
            return;

        if (Native.GetWindowThreadProcessId(activeRoblox, out uint owner) == 0 || owner != activeRobloxProcess)
        {
            activeRoblox = IntPtr.Zero;
            activeRobloxProcess = 0;
            robloxSession.Dispose();
            ResetBattle();
            ShowState("WindowWait");
        }
        else if (robloxSession.Poll())
        {
            ResetBattle();
            ShowState("LeftGame");
        }
    }

    private PixelBox bounds;

    private void ProcessFrame()
    {
        if (!battle.HasPlaybackTargets)
        {
            playback.Reset();
            CloseCapture();
            UpdateInterval(idle: true);
            ClearMetrics();
            ShowState("NoAudioAssigned");
            return;
        }
        if (!roblox.TryGet(out var window, out bounds, out bool focused))
        {
            CloseCapture();
            WaitForRoblox("WindowWait");
            return;
        }

        uint processId = roblox.ProcessId;
        if (window != activeRoblox || processId != activeRobloxProcess)
        {
            if (processId != activeRobloxProcess)
            {
                robloxSession.Follow(processId);
                robloxSession.Poll();
            }
            activeRoblox = window;
            activeRobloxProcess = processId;
            ResetBattle();
        }

        if (robloxSession.OutsideExperience)
        {
            CloseCapture();
            UpdateInterval(idle: true);
            ClearMetrics();
            ShowState("JoinWait");
            return;
        }

        // Only carry an existing Roblox session across a click on its pinned diagnostics.
        // Opening Tools from another app must never start window recognition.
        if (!focused && !(followingRoblox && toolsWindow is { IsActive: true, Topmost: true }))
        {
            CloseCapture();
            WaitForRoblox("Switch");
            return;
        }
        followingRoblox = true;

        if (!timer.TryFrame(window, bounds, settings.Capture, out var frameStatus))
        {
            UpdateInterval();
            return;
        }
        if (frameSource.Active != CurrentCapture)
        {
            fallbackDxgi = frameSource.Active == CaptureMode.Dxgi;
            UpdateToolsExclusion();
            ClearMetrics();
            if (fallbackDxgi && toolsExclusion?.Applied == true) return; // acquired before Tools was excluded
        }
        long started = Stopwatch.GetTimestamp();
        var captureTime = clock.Elapsed;
        counters?.Capture(frameStatus, frameSource.Discarded, timer.AcquireMs, timer.Missed);
        if (frameStatus == FrameStatus.Unavailable)
        {
            WaitForRoblox("FrameWait");
            return;
        }
        if (frameStatus == FrameStatus.Unchanged)
            battle.AdvanceTime(captureTime);
        else
        {
            if (pendingSnapshot is { Task.IsCompleted: false } request)
                request.TrySetResult(ToSnapshot(frameSource.ReadColor(bounds), bounds));
            analyzer.Process(battle, settings, bounds, captureTime, counters);
        }
        if (metrics.Record(started, frameStatus == FrameStatus.Ready))
            Performance.Text = T(CurrentCapture == CaptureMode.Wgc ? "WindowCapture" : "DesktopCapture") + " · " + F("Stats", metrics.Rate, metrics.P95);

        UpdateInterval();
        playback.Update();
    }

    private void WaitForRoblox(string message)
    {
        playback.Pause();
        UpdateInterval(idle: true);
        ClearMetrics();
        ShowState(message);
    }

    private void UpdateInterval(bool idle = false)
    {
        timer.Rate = idle ? 15 : battle.CaptureRate;
    }

    private void ClearMetrics()
    {
        if (counters != null && metrics.PollRate > 0) counters = new();
        metrics.Reset();
        if (Performance.Text.Length > 0)
            Performance.Text = "";
    }
}
