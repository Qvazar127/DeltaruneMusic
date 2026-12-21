using System.Diagnostics;

namespace DeltaruneMusic;

internal sealed class CaptureMetrics
{
    private readonly double[] samples = new double[128];
    private int count, polls;
    private long start;
    public double PollRate { get; private set; }
    public double Rate { get; private set; }
    public double P95 { get; private set; }
    public void Reset()
    {
        start = 0;
        count = polls = 0;
        Rate = PollRate = P95 = 0;
    }

    public bool Record(long at, bool processed)
    {
        if (start == 0) start = at;
        double seconds = (at - start) / (double)Stopwatch.Frequency;
        bool publish = seconds >= 1 || count == samples.Length;
        if (publish)
        {
            Array.Sort(samples, 0, count);
            P95 = count > 0 ? samples[(int)Math.Ceiling(count * .95) - 1] : 0;
            PollRate = polls / seconds;
            Rate = count / seconds;
            count = polls = 0;
            start = at;
        }
        polls++;
        if (processed) samples[count++] = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
        return publish;
    }
}

// Used only while the diagnostics window is open. No pixels are retained.
internal sealed class DiagnosticCounters
{
    private long started = Stopwatch.GetTimestamp();
    private readonly Dictionary<(BossId Boss, Cue Cue), (int Calls, long Ticks)> checks = [];
    private long bytes, readTicks;
    private int reads, frames;
    private int attempts, timeouts, missed;
    private long merged;
    private double acquireMs;
    public void Capture(FrameStatus status, uint coalesced, double elapsed, int late)
    {
        attempts++;
        acquireMs += elapsed;
        missed += late;
        merged += coalesced;
        if (status == FrameStatus.Unchanged) timeouts++;
    }
    public void AddRead(PixelBox box, long at)
    {
        reads++;
        bytes += (long)box.Width * box.Height * 4;
        readTicks += Stopwatch.GetTimestamp() - at;
    }
    public void Frame() => frames++;
    public void AddCheck(BossId boss, Cue cue, long at)
    {
        var key = (boss, cue);
        var row = checks.GetValueOrDefault(key);
        checks[key] = (row.Calls + 1, row.Ticks + Stopwatch.GetTimestamp() - at);
    }
    public string Summary { get; private set; } = "";
    public string Details { get; private set; } = "";
    public void Publish(bool en, Func<BossId,string> name, Func<BossId,Cue,string> label)
    {
        double seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
        if (seconds < .95) return;
        double ms = 1000.0 / Stopwatch.Frequency;
        Summary = (en ? "Reads/frame" : "Чтений/кадр") + $"  {reads/(double)Math.Max(1,frames):F1}   ·   " +
            (en ? "read + grayscale" : "чтение и перевод в серый") + $"  {readTicks*ms/Math.Max(1,frames):F2} " + (en ? "ms" : "мс") +
            "\n" + (en ? "Pixel data" : "Объём областей") + $"  ≈ {bytes / seconds / 1048576:F2} " + (en ? "MiB/s" : "МиБ/с");
        Summary += "\n" + (en ? "Capture request avg" : "Получение кадра в среднем") +
            $"  {acquireMs/Math.Max(1,attempts):F2} " + (en ? "ms" : "мс") +
            "\n" + (en ? "No new frame/s" : "Без нового кадра/с") + $"  {timeouts/seconds:F1}   ·   " +
            (en ? "Older frames skipped/s" : "Устаревшие кадры/с") + $"  {merged/seconds:F1}" +
            "\n" + (en ? "Missed ticks/s" : "Пропуски таймера/с") + $"  {missed/seconds:F1}";
        attempts = timeouts = missed = 0;
        merged = 0;
        acquireMs = 0;
        Details = string.Join("\n", checks.OrderByDescending(p => p.Value.Ticks).Take(60).Select(p =>
            $"{p.Value.Calls/seconds,4:F0}   {p.Value.Ticks * ms/p.Value.Calls,6:F3}    {label(p.Key.Boss,p.Key.Cue)} · {name(p.Key.Boss)}"));
        checks.Clear();
        started = Stopwatch.GetTimestamp();
        frames = reads = 0;
        readTicks = bytes = 0;
    }
}
