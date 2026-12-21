using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio;
using NAudio.Wave;
using NVorbis;

namespace DeltaruneMusic;

internal sealed class OggAudio : IWaveProvider, IDisposable
{
    private readonly Dispatcher dispatcher;
    private readonly string path;
    private readonly OggPrefix? prefix;
    private readonly long sampleFrames;
    private readonly bool hasContinuation;
    private readonly WaveOutEvent output = new() { DesiredLatency = 75, NumberOfBuffers = 3 };
    private readonly object readerLock = new();
    private VorbisReader? reader;
    private Task<VorbisReader>? pendingReader;
    private float[] input = [];
    private int prefixPosition;
    private long decodedPosition;
    private volatile float volume = 0.65f;
    private volatile bool disposed;
    private bool atStart = true;
    private bool resetReader;
    private bool rewindOnPlay;
    private bool stopping;
    private bool playWhenStopped;

    // NVorbis 0.10.5 may spin inside ReadSamples past the last granule.
    // SamplePosition can differ from the number of decoded frames by encoder padding.
    internal static int ReadFrames(VorbisReader decoder, long total, float[] buffer, int count)
    {
        long left = total - decoder.SamplePosition;
        if (left <= 0) return 0;
        int frames = (int)Math.Min(left, count / decoder.Channels);
        return frames == 0 ? 0 : decoder.ReadSamples(buffer, 0, frames * decoder.Channels);
    }

    public OggAudio(string path, Dispatcher dispatcher, OggPrefix? prefix, bool forPreview = false)
    {
        this.path = path;
        this.dispatcher = dispatcher;
        this.prefix = prefix;

        try
        {
            if (prefix is null)
            {
                reader = new VorbisReader(path);
                if (reader.Channels is < 1 or > 2 || reader.SampleRate <= 0)
                    throw new InvalidDataException("Only mono and stereo Ogg Vorbis tracks are supported.");
                sampleFrames = reader.TotalSamples;
                if (sampleFrames <= 0)
                    throw new InvalidDataException("The Ogg track has no audio samples.");
                WaveFormat = new WaveFormat(reader.SampleRate, 16, reader.Channels);
            }
            else
            {
                sampleFrames = prefix.TotalFrames;
                WaveFormat = new WaveFormat(prefix.SampleRate, 16, prefix.Channels);
                hasContinuation = prefix.Samples.Length / prefix.Channels < sampleFrames;
            }

            if (forPreview)
            {
                output.DesiredLatency = 120;
                output.NumberOfBuffers = 4;
            }
            output.Init(this);
            output.PlaybackStopped += OnPlaybackStopped;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public WaveFormat WaveFormat { get; }
    public event Action<string>? Error;

    public float Volume
    {
        set => volume = value;
    }

    // Preview uses a single seekable reader. Gameplay still starts from the cached prefix.
    public double PreviewSeconds => Interlocked.Read(ref decodedPosition) / (double)WaveFormat.SampleRate;

    public void SeekPreview(double seconds)
    {
        lock (readerLock)
        {
            if (disposed || reader == null || prefix != null) return;
            reader.SamplePosition = Math.Clamp((long)(seconds * WaveFormat.SampleRate), 0, sampleFrames - 1);
            Interlocked.Exchange(ref decodedPosition, reader.SamplePosition);
            resetReader = false;
            atStart = false;
        }
    }

    public void Play()
    {
        if (stopping)
        {
            playWhenStopped = true;
            return;
        }

        if (rewindOnPlay)
        {
            lock (readerLock)
                resetReader = true;
            rewindOnPlay = false;
        }
        output.Play();
    }

    public void Pause()
    {
        playWhenStopped = false;
        if (!stopping)
            output.Pause();
    }

    public void Stop()
    {
        playWhenStopped = false;
        rewindOnPlay = true;
        if (stopping || output.PlaybackState == PlaybackState.Stopped)
            return;
        stopping = true;
        output.Stop();
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        lock (readerLock)
        {
            if (disposed)
                return 0;
            if (resetReader)
            {
                Rewind();
                resetReader = false;
            }

            int bytes = count - count % WaveFormat.BlockAlign;
            var samples = MemoryMarshal.Cast<byte, short>(buffer.AsSpan(offset, bytes));
            if (hasContinuation && reader is null && pendingReader is null && !samples.IsEmpty)
                BeginContinuation();
            float gain = volume;

            int written = 0;
            while (written < samples.Length)
            {
                if (prefix is not null && prefixPosition < prefix.Samples.Length)
                {
                    int copied = Math.Min(samples.Length - written, prefix.Samples.Length - prefixPosition);
                    var cached = prefix.Samples.AsSpan(prefixPosition, copied);
                    if (gain == 1f)
                        cached.CopyTo(samples[written..]);
                    else
                        for (int i = 0; i < copied; ++i)
                            samples[written + i] = (short)(cached[i] * gain);
                    prefixPosition += copied;
                    written += copied;
                    atStart = false;
                    continue;
                }

                if (prefix is not null && !hasContinuation)
                {
                    Rewind();
                    continue;
                }

                var decoder = reader ??= TakeContinuation();
                if (input.Length < samples.Length)
                    input = new float[samples.Length];
                int read = ReadFrames(decoder, sampleFrames, input, samples.Length - written);
                if (read == 0)
                {
                    if (atStart)
                        throw new InvalidDataException("The Ogg track has no audio samples.");
                    Rewind();
                    continue;
                }

                for (int i = 0; i < read; ++i)
                    samples[written + i] = OggPrefixCache.ToPcm16(input[i] * gain);
                atStart = false;
                written += read;
            }

            if (prefix == null) Interlocked.Exchange(ref decodedPosition, reader!.SamplePosition);
            return bytes;
        }
    }

    private void BeginContinuation()
    {
        pendingReader = Task.Run(() => OpenAfterPrefix(prefix!));
    }

    private VorbisReader OpenAfterPrefix(OggPrefix start)
    {
        var decoder = new VorbisReader(path);
        try
        {
            ValidateFormat(decoder, start);
            int remaining = start.Samples.Length;
            var scratch = new float[Math.Min(remaining, 8192)];
            // A linear continuation preserves the decoder's final trim and the loop boundary.
            while (remaining > 0)
            {
                if (disposed)
                    throw new OperationCanceledException();
                int read = ReadFrames(decoder, sampleFrames, scratch, Math.Min(scratch.Length, remaining));
                if (read == 0)
                    throw new InvalidDataException("The Ogg track ended inside its cached prefix.");
                remaining -= read;
            }
            return decoder;
        }
        catch
        {
            decoder.Dispose();
            throw;
        }
    }

    private static void ValidateFormat(VorbisReader decoder, OggPrefix start)
    {
        if (decoder.SampleRate != start.SampleRate || decoder.Channels != start.Channels)
            throw new InvalidDataException("The Ogg track changed while it was being opened.");
    }

    private VorbisReader TakeContinuation()
    {
        var next = pendingReader ?? throw new InvalidOperationException("No Ogg continuation was prepared.");
        pendingReader = null;
        return next.GetAwaiter().GetResult();
    }

    private void Rewind()
    {
        atStart = true;
        prefixPosition = 0;
        if (prefix is null)
        {
            reader!.SamplePosition = 0;
        }
        else if (reader is not null)
        {
            // The cache covers the time needed to reopen the decoder on each loop.
            reader.Dispose();
            reader = null;
            BeginContinuation();
        }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e) => dispatcher.BeginInvoke(() =>
    {
        if (disposed)
            return;
        stopping = false;
        if (e.Exception is { } error)
        {
            Error?.Invoke(error.Message);
            return;
        }
        if (!playWhenStopped)
            return;
        playWhenStopped = false;
        try { Play(); }
        catch (MmException outputError) { Error?.Invoke(outputError.Message); }
    });

    public void Dispose()
    {
        lock (readerLock)
        {
            if (disposed)
                return;
            disposed = true;
            reader?.Dispose();
            if (pendingReader is { } pending)
                _ = pending.ContinueWith(task =>
                {
                    if (task.IsCompletedSuccessfully)
                        task.Result.Dispose();
                    else
                        _ = task.Exception;
                }, TaskScheduler.Default);
            pendingReader = null;
        }
        output.PlaybackStopped -= OnPlaybackStopped;
        try { output.Dispose(); }
        catch (MmException) { }
    }
}
