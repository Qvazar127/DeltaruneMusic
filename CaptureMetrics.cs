using System.Diagnostics;

namespace DeltaruneMusic;

internal sealed class CaptureMetrics
{
    private readonly double[] samples = new double[128];
    private long started;
    private int count;

    public void Reset() => count = 0;

    public (double Rate, double Latency)? Record(long captureStarted)
    {
        if (count == 0)
            started = captureStarted;

        samples[count++] = Stopwatch.GetElapsedTime(captureStarted).TotalMilliseconds;
        double seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
        if (seconds < 1 && count < samples.Length)
            return null;

        Array.Sort(samples, 0, count);
        int percentile = (int)Math.Ceiling(count * 0.95) - 1;
        double frequency = count / Math.Max(seconds, 0.001);
        double latency = samples[percentile];
        Reset();
        return (frequency, latency);
    }
}

