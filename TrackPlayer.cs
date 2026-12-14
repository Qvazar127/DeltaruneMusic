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
    private bool pauseAfterFade;
    private bool disposeAfterFade;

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

    public void Load(string path)
    {
        Dispose();
        if (string.Equals(Path.GetExtension(path), ".ogg", StringComparison.OrdinalIgnoreCase))
        {
            decodingOgg = new CancellationTokenSource();
            _ = LoadOggAsync(path, generation, decodingOgg);
        }
        else
            Open(path);
    }

    private async Task LoadOggAsync(string path, int current, CancellationTokenSource decoding)
    {
        OggAudio? prepared = null;
        try
        {
            var cancellation = decoding.Token;
            try
            {
                prepared = await Task.Run(() =>
                {
                    var prefix = OggPrefixCache.Load(path);
                    cancellation.ThrowIfCancellationRequested();
                    if (prefix is null)
                        _ = OggPrefixCache.Prepare([path]);
                    return new OggAudio(path, dispatcher, prefix);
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

    public void Play()
    {
        if (fade?.IsEnabled == true)
        {
            if (fadeTo == 1f && state == Playback.Playing)
                return;
            fade.Stop();
        }
        SetGain(1f);
        Set(Playback.Playing);
    }

    public void Pause()
    {
        if (state == Playback.Playing)
            Set(Playback.Paused);
    }

    public void Stop()
    {
        Set(Playback.Stopped);
        fade?.Stop();
    }

    public void FadeIn(TimeSpan duration)
    {
        SetGain(0f);
        Set(Playback.Playing);
        if (state == Playback.Playing)
            StartGainRamp(duration, 1f, pause: false, dispose: false);
    }

    public void FadeOut(TimeSpan duration) => BeginFade(duration, pause: false);
    public void FadeToPause(TimeSpan duration) => BeginFade(duration, pause: true);
    public void FadeOutAndDispose(TimeSpan duration) => BeginFade(duration, pause: false, dispose: true);

    private void BeginFade(TimeSpan duration, bool pause, bool dispose = false)
    {
        if (state != Playback.Playing)
        {
            if (dispose)
                Dispose();
            else if (!pause)
                Stop();
            return;
        }

        StartGainRamp(duration, 0f, pause, dispose);
    }

    private void StartGainRamp(TimeSpan duration, float target, bool pause, bool dispose)
    {
        if (fade is null)
        {
            fade = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            fade.Tick += FadeStep;
        }

        pauseAfterFade = pause;
        disposeAfterFade = dispose;
        fadeDuration = duration;
        fadeFrom = gain;
        fadeTo = target;
        fadeStarted = Stopwatch.GetTimestamp();
        fade.Start();
    }

    private void FadeStep(object? sender, EventArgs e)
    {
        double progress = Stopwatch.GetElapsedTime(fadeStarted) / fadeDuration;
        if (progress >= 1)
        {
            SetGain(fadeTo);
            fade?.Stop();
            if (fadeTo == 1f)
                return;
            if (disposeAfterFade)
                Dispose();
            else if (pauseAfterFade)
                Pause();
            else
                Stop();
        }
        else
            SetGain(fadeFrom + (fadeTo - fadeFrom) * (float)progress);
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

    private void Set(Playback next)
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
                Dispose();
                Error?.Invoke("Media Foundation");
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
        fade?.Stop();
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

[ComVisible(true)]
[Guid("766C8FFB-5FDB-4FEA-A28D-B912996F51BD")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMfPlayCallback
{
    [PreserveSig]
    void OnMediaPlayerEvent(IntPtr data);
}

internal static unsafe class MediaFoundation
{
    // These slots follow the IMFPMediaPlayer ABI in the Windows SDK's mfplay.h.
    private const int PlaySlot = 3;
    private const int PauseSlot = 4;
    private const int StopSlot = 5;
    private const int SetPositionSlot = 7;
    private const int VolumeSlot = 20;
    private const int ShutdownSlot = 38;

    [DllImport("mfplay.dll", EntryPoint = "MFPCreateMediaPlayer", CharSet = CharSet.Unicode)]
    public static extern int Open(string path, [MarshalAs(UnmanagedType.Bool)] bool autoPlay, uint options,
        IntPtr callback, IntPtr videoWindow, out IntPtr player);

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Position
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public long Ticks;
    }

    private static IntPtr Method(IntPtr player, int slot) => (*(IntPtr**)player)[slot];

    private static int Call(IntPtr player, int slot) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(player, slot))(player);

    public static int Play(IntPtr player) => Call(player, PlaySlot);
    public static int Pause(IntPtr player) => Call(player, PauseSlot);
    public static int Stop(IntPtr player) => Call(player, StopSlot);
    public static int Shutdown(IntPtr player) => Call(player, ShutdownSlot);

    public static int SetVolume(IntPtr player, float volume) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, float, int>)Method(player, VolumeSlot))(player, volume);

    public static int Rewind(IntPtr player)
    {
        Guid unit = Guid.Empty;
        var start = new Position { Type = 20, Ticks = 0 }; // VT_I8 in 100 ns units.
        return ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Position*, int>)Method(player, SetPositionSlot))(
            player, &unit, &start);
    }
}
