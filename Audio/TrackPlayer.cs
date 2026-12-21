using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio;

namespace DeltaruneMusic;

internal sealed class TrackPlayer : IDisposable
{
    private enum Playback { Stopped, Playing, Paused }
    private enum EventType { ItemSet = 6, Error = 10, Ended = 11 }

    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private IntPtr player;
    private Playback state;
    private int generation;
    private bool ready;
    private CancellationTokenSource? decodingOgg;
    private OggAudio? ogg;
    private float volume = 0.65f;
    private float gain = 1f;
    private DispatcherTimer? fade;
    private long fadeStarted;
    private TimeSpan fadeDuration;
    private float fadeFrom;
    private float fadeTo;
    private enum FadeEnd { KeepPlaying, Pause, Stop, Dispose }
    private FadeEnd fadeEnd;

    public event Action<string>? Error;
    public bool Available => player != IntPtr.Zero || ogg is not null || decodingOgg is not null;
    public bool Ready => ready;
    public bool Playing => ready && state == Playback.Playing;
    public bool Paused => state == Playback.Paused;

    public double Volume
    {
        set
        {
            volume = (float)value;
            ApplyVolume();
        }
    }

    public void Load(string path, bool forPreview = false)
    {
        Dispose();
        if (string.Equals(Path.GetExtension(path), ".ogg", StringComparison.OrdinalIgnoreCase))
        {
            decodingOgg = new CancellationTokenSource();
            _ = LoadOggAsync(path, generation, decodingOgg, forPreview);
        }
        else
            Open(path);
    }

    private async Task LoadOggAsync(string path, int current, CancellationTokenSource decoding, bool forPreview)
    {
        OggAudio? prepared = null;
        try
        {
            var cancellation = decoding.Token;
            try
            {
                prepared = await Task.Run(() =>
                {
                    var prefix = forPreview ? null : OggPrefixCache.Load(path);
                    cancellation.ThrowIfCancellationRequested();
                    if (!forPreview && prefix is null)
                        _ = OggPrefixCache.Prepare([path]);
                    return new OggAudio(path, dispatcher, prefix, forPreview);
                }, cancellation)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
                                          InvalidDataException or InvalidOperationException or NotSupportedException or
                                          OverflowException or IndexOutOfRangeException or MmException)
            {
                // Media Foundation can also try the original file if Windows has its codec.
            }

            await dispatcher.InvokeAsync(() =>
            {
                if (current != generation)
                    return;
                decodingOgg = null;
                if (prepared is null)
                {
                    Open(path);
                    return;
                }

                ogg = prepared;
                prepared = null;
                ogg.Error += Fail;
                ready = true;
                ApplyVolume();
                if (state == Playback.Playing)
                    ApplyOggState(Playback.Playing);
            });
        }
        catch (OperationCanceledException) { }
        finally
        {
            prepared?.Dispose();
            decoding.Dispose();
        }
    }

    private void Open(string path)
    {
        int current = generation;
        var callback = new MediaCallback((type, result) =>
        {
            dispatcher.BeginInvoke(() =>
            {
                if (current == generation)
                    HandleEvent(type, result);
            });
        });
        IntPtr callbackPointer = Marshal.GetComInterfaceForObject(callback, typeof(IMfPlayCallback));
        try
        {
            if (Check(MediaFoundation.Open(Path.GetFullPath(path), false, 0, callbackPointer,
                    IntPtr.Zero, out player)))
                Check(MediaFoundation.SetVolume(player, volume * gain));
        }
        finally
        {
            Marshal.Release(callbackPointer);
            GC.KeepAlive(callback);
        }
    }

    public double PreviewSeconds => ogg?.PreviewSeconds ?? (ready && player != IntPtr.Zero ? MediaFoundation.Seconds(player) : 0);

    public void SeekPreview(double seconds)
    {
        if (!ready) return;
        if (ogg != null) ogg.SeekPreview(seconds);
        else if (player != IntPtr.Zero) Check(MediaFoundation.Rewind(player, TimeSpan.FromSeconds(seconds).Ticks));
    }

    public void Play()
    {
        if (fade?.IsEnabled == true)
        {
            if (fadeEnd == FadeEnd.KeepPlaying && state == Playback.Playing)
                return;
            fade.Stop();
        }
        SetGain(1f);
        SetPlayback(Playback.Playing);
    }

    public void Pause()
    {
        if (state == Playback.Playing)
            SetPlayback(Playback.Paused);
    }

    public void Stop()
    {
        SetPlayback(Playback.Stopped);
        fade?.Stop();
    }

    public void FadeIn(TimeSpan duration)
    {
        SetGain(0f);
        SetPlayback(Playback.Playing);
        if (state == Playback.Playing)
            StartGainRamp(duration, FadeEnd.KeepPlaying);
    }

    public void FadeOut(TimeSpan duration) => StartGainRamp(duration, FadeEnd.Stop);
    public void FadeToPause(TimeSpan duration) => StartGainRamp(duration, FadeEnd.Pause);
    public void FadeOutAndDispose(TimeSpan duration) => StartGainRamp(duration, FadeEnd.Dispose);

    private void StartGainRamp(TimeSpan duration, FadeEnd end)
    {
        if (state != Playback.Playing || duration <= TimeSpan.Zero)
        {
            fade?.Stop();
            if (end == FadeEnd.KeepPlaying) SetGain(1f);
            FinishFade(end);
            return;
        }

        if (fade is null)
        {
            fade = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            fade.Tick += FadeStep;
        }

        fadeEnd = end;
        fadeDuration = duration;
        fadeFrom = gain;
        fadeTo = end == FadeEnd.KeepPlaying ? 1f : 0f;
        fadeStarted = Stopwatch.GetTimestamp();
        fade.Start();
    }

    private void FadeStep(object? sender, EventArgs e)
    {
        double progress = Stopwatch.GetElapsedTime(fadeStarted) / fadeDuration;
        if (progress < 1)
        {
            SetGain(fadeFrom + (fadeTo - fadeFrom) * (float)progress);
            return;
        }
        fade?.Stop();
        SetGain(fadeTo);
        FinishFade(fadeEnd);
    }

    private void FinishFade(FadeEnd end)
    {
        switch (end)
        {
            case FadeEnd.Pause: Pause(); break;
            case FadeEnd.Stop: Stop(); break;
            case FadeEnd.Dispose: Dispose(); break;
        }
    }

    private void SetGain(float next)
    {
        if (next == gain)
            return;

        gain = next;
        ApplyVolume();
    }

    private void ApplyVolume()
    {
        if (ogg is { } streaming)
            streaming.Volume = volume * gain;
        else if (player != IntPtr.Zero)
            Check(MediaFoundation.SetVolume(player, volume * gain));
    }

    private void SetPlayback(Playback next)
    {
        if (state == next || !Available)
            return;
        state = next;
        if (!ready)
            return;
        if (ogg is not null)
        {
            ApplyOggState(next);
            return;
        }

        Check(next switch
        {
            Playback.Playing => MediaFoundation.Play(player),
            Playback.Paused => MediaFoundation.Pause(player),
            _ => MediaFoundation.Stop(player)
        });
    }

    private void ApplyOggState(Playback next)
    {
        if (ogg is not { } streaming)
            return;
        try
        {
            switch (next)
            {
                case Playback.Playing: streaming.Play(); break;
                case Playback.Paused: streaming.Pause(); break;
                default: streaming.Stop(); break;
            }
        }
        catch (MmException error)
        {
            Fail(error.Message);
        }
    }

    private void HandleEvent(int type, int result)
    {
        if (player == IntPtr.Zero || !Check(result))
            return;

        switch ((EventType)type)
        {
            case EventType.ItemSet:
                ready = true;
                if (state == Playback.Playing)
                    Check(MediaFoundation.Play(player));
                break;
            case EventType.Ended when state == Playback.Playing:
                if (Check(MediaFoundation.Rewind(player)))
                    Check(MediaFoundation.Play(player));
                break;
            case EventType.Error:
                Fail("Media Foundation");
                break;
        }
    }

    private bool Check(int result)
    {
        if (result >= 0)
            return true;

        Fail($"0x{result:X8}");
        return false;
    }

    private void Fail(string message)
    {
        Dispose();
        Error?.Invoke(message);
    }

    public void Dispose()
    {
        if (fade is not null)
        {
            fade.Stop();
            fade.Tick -= FadeStep;
            fade = null;
        }
        gain = 1f;
        generation++;
        decodingOgg?.Cancel();
        decodingOgg = null;
        IntPtr previous = player;
        player = IntPtr.Zero;
        state = Playback.Stopped;
        ready = false;
        if (previous != IntPtr.Zero)
        {
            MediaFoundation.Shutdown(previous);
            Marshal.Release(previous);
        }
        if (ogg is { } streaming)
        {
            ogg = null;
            streaming.Error -= Fail;
            streaming.Dispose();
        }
    }

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class MediaCallback(Action<int, int> notify) : IMfPlayCallback
    {
        public void OnMediaPlayerEvent(IntPtr data) => notify(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4));
    }
}
