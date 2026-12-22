using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.Wave;
using NVorbis;

namespace DeltaruneMusic;

public sealed class WaveStrip : FrameworkElement
{
    private static readonly SemaphoreSlim Decoder = new(1, 1);

    internal float[] Peaks = [];
    internal double Fraction;
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0,0,w,h));
        var gold = (Brush)FindResource("png-wave");
        var dim = (Brush)FindResource(Peaks.Length == 0 ? "Line" : "png-unplayed");
        int count = Math.Max(1,(int)(w / 5));
        for (int i = 0; i < count; i++)
        {
            double x = i * w / count;
            double peak = Peaks.Length == 0 ? 0 : Peaks[i * Peaks.Length / count];
            double bar = Math.Max(2, Math.Round((h - 6) * peak));
            dc.DrawRectangle(x < Fraction*w ? gold : dim, null, new Rect(x,(h-bar)/2,3,bar));
        }
        if (Peaks.Length == 0) return;
        dc.DrawRectangle(Brushes.White, null, new Rect(Fraction*w,4,1,h-6));
        dc.DrawEllipse(Brushes.White,null,new Point(Fraction*w,5),4,4);
    }

    internal static Waveform Read(string path, CancellationToken cancel)
    {
        // Cancelled codec calls can take a moment to return when switching profiles.
        Decoder.Wait(cancel);
        try
        {
            var thread = Thread.CurrentThread;
            var priority = thread.Priority;
            try
            {
                thread.Priority = ThreadPriority.BelowNormal;
                return Decode(path, cancel);
            }
            finally { thread.Priority = priority; }
        }
        finally { Decoder.Release(); }
    }

    private static Waveform Decode(string path, CancellationToken cancel)
    {
        if (Path.GetExtension(path).Equals(".ogg", StringComparison.OrdinalIgnoreCase))
        {
            using var vorbis = new VorbisReader(path);
            long frames = vorbis.TotalSamples;
            return Analyze((buffer, _, count) => OggAudio.ReadFrames(vorbis, frames, buffer, count),
                checked(frames * vorbis.Channels),
                vorbis.Channels * vorbis.SampleRate, cancel);
        }
        using var mf = new MediaFoundationReader(path);
        var format = mf.WaveFormat;
        return Analyze(mf.ToSampleProvider().Read, mf.Length / format.BlockAlign * format.Channels,
            format.Channels * format.SampleRate, cancel);
    }

    private static Waveform Analyze(Func<float[],int,int,int> read, long size, int rate, CancellationToken cancel)
    {
        if (size <= 0 || size > long.MaxValue / (WaveCache.Bins + 1) || rate <= 0) return new([],0);
        float[] peaks = new float[WaveCache.Bins], buffer = new float[16384];
        long offset = 0;
        while (offset < size)
        {
            cancel.ThrowIfCancellationRequested();
            int n = read(buffer,0,(int)Math.Min(size-offset,buffer.Length));
            if (n <= 0) break;
            // Compute each bin boundary once instead of dividing for every sample.
            for (int i = 0; i < n;)
            {
                int bin = (int)((offset + i) * peaks.Length / size);
                long end = ((bin + 1L) * size + peaks.Length - 1) / peaks.Length;
                int stop = (int)Math.Min(end - offset, n);
                float peak = peaks[bin];
                for (; i < stop; i += 3)
                    peak = Math.Max(peak, Math.Abs(buffer[i]));
                peaks[bin] = peak;
            }
            offset += n;
        }
        if (offset == 0) throw new InvalidDataException("Empty audio stream.");
        float max = Math.Max(.001f,peaks.Max());
        for (int i=0;i<peaks.Length;i++) peaks[i] = float.IsFinite(peaks[i]) ? peaks[i]/max : 0;
        return new(peaks,size/(double)rate);
    }
}

public partial class MainWindow
{
    private readonly DispatcherTimer previewClock = new() { Interval = TimeSpan.FromMilliseconds(125) };
    private CancellationTokenSource? waveformJob;
    private readonly Lazy<Task<WaveCache>> waveCache = new(() =>
        Task.Run(() => WaveCache.Load(Path.Combine(Path.GetDirectoryName(Settings.Path)!, "waveforms.bin"))));
    private string? waveKey;
    private bool readingAudio;
    private double duration;
    private double? pendingSeek;
    private string? CurrentFile => EditingArea == NavigationArea.None ? EditingTrack : settings.GetNavigationPlaybackTrack(EditingArea);
    private static string Stamp(double seconds) => $"{(long)seconds/60}:{(long)seconds%60:00}";

    private void UpdateWave(string? path, string? key)
    {
        Wave.IsHitTestVisible = !running && key != null;
        Wave.Cursor = Wave.IsHitTestVisible ? Cursors.Hand : Cursors.Arrow;
        if (!preview) SetProgress(0);

        bool changed = key != waveKey;
        if (changed || running && readingAudio)
        {
            waveformJob?.Cancel();
            waveformJob = null;
            readingAudio = false;
        }
        if (changed)
        {
            waveKey = key;
            Wave.Peaks = [];
            duration = 0;
            LengthLabel.Text = "0:00";
            Wave.InvalidateVisual();
        }
        if (path == null || key == null || duration > 0 || waveformJob != null) return;
        var loading = waveCache.Value;
        if (loading.IsCompletedSuccessfully)
        {
            if (loading.Result.Find(key) is { } hit) { DisplayWave(hit); return; }
            if (running) return;
        }
        // Startup can run before WPF installs its synchronization context.
        var job = waveformJob = new CancellationTokenSource();
        _ = Dispatcher.InvokeAsync(() => LoadWaveAsync(path, key, job));
    }

    private void DisplayWave(Waveform wave)
    {
        Wave.Peaks = wave.Peaks;
        duration = wave.Seconds;
        LengthLabel.Text = Stamp(duration);
        Wave.InvalidateVisual();
    }

    private async Task LoadWaveAsync(string path, string key, CancellationTokenSource job)
    {
        var token = job.Token;
        try
        {
            var cache = await waveCache.Value;
            token.ThrowIfCancellationRequested();
            if (cache.Find(key) is { } hit) { DisplayWave(hit); return; }
            if (running) return;
            readingAudio = true;
            await Task.Delay(240, token);
            var result = await Task.Run(() =>
            {
                var wave = WaveStrip.Read(path, token);
                token.ThrowIfCancellationRequested();
                if (WaveCache.FileKey(path) != key) return null;
                cache.Store(key, wave);
                return wave;
            }, token);
            if (!token.IsCancellationRequested && result != null) DisplayWave(result);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        finally
        {
            if (waveformJob == job)
            {
                waveformJob = null;
                readingAudio = false;
            }
            job.Dispose();
        }
    }

    private void SetProgress(double at)
    {
        ElapsedLabel.Text = Stamp(at);
        Wave.Fraction = duration > 0 ? Math.Clamp(at/duration,0,1) : 0;
        Wave.InvalidateVisual();
    }

    private void PreviewTrack(object sender, RoutedEventArgs e)
    {
        if (running || CurrentFile is not { } file || !File.Exists(file)) return;
        if (preview)
        {
            if (CurrentTrack.Paused) CurrentTrack.Play(); else CurrentTrack.Pause();
        }
        else
        {
            playback.LoadPreview(file);
            if (!CurrentTrack.Available) return;
            preview = true;
            CurrentTrack.Play();
            previewClock.Start();
        }
        RefreshControls();
    }

    private void SeekPreview(object sender, MouseButtonEventArgs e)
    {
        if (running || duration <= 0 || Wave.ActualWidth <= 0) return;
        if (!preview) PreviewTrack(sender,e);
        if (!preview) return;
        pendingSeek = Math.Clamp(e.GetPosition(Wave).X/Wave.ActualWidth,0,.9999)*duration;
        UpdatePreview(null,EventArgs.Empty);
    }

    private void UpdatePreview(object? sender, EventArgs e)
    {
        if (!preview || !CurrentTrack.Ready) return;
        try
        {
            if (pendingSeek is double at)
            {
                pendingSeek = null;
                CurrentTrack.SeekPreview(at);
                SetProgress(at);
            }
            else SetProgress(CurrentTrack.PreviewSeconds);
        }
        catch (Exception ex) { StopPlayback(); Notify("MediaError",ex.Message); }
    }
}
