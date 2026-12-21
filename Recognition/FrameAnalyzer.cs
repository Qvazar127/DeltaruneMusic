using System.Diagnostics;

namespace DeltaruneMusic;

internal sealed class FrameAnalyzer
{
    private readonly Func<BossId, Cue, bool> match;
    private readonly Dictionary<BossId, Recognition> recognition = [];
    private readonly Dictionary<(BossId Boss, Cue Cue), bool> frameMatches = [];
    private PixelBox lastPatch;
    private byte[]? lastPixels;
    private bool patchFound;
    private readonly Func<PixelBox, byte[]?> readPatch;
    private PixelBox bounds;
    private readonly Func<PixelBox, byte[]?> read;
    private Settings settings = null!;
    private DiagnosticCounters? counters;

    public (BossId Boss, Cue Cue, TimeSpan At)? LastMatch { get; private set; }
    private TimeSpan frameTime;

    public void ClearMatch() => LastMatch = null;
    public void Invalidate(BossId boss) => recognition.Remove(boss);

    public FrameAnalyzer(Func<PixelBox, byte[]?> read)
    {
        this.read = read;
        match = Match;
        readPatch = ReadPatch;
    }

    public void Process(BossSession battle, Settings settings, PixelBox bounds, TimeSpan captureTime, DiagnosticCounters? counters)
    {
        this.bounds = bounds;
        if (!ReferenceEquals(this.settings, settings))
        {
            recognition.Clear();
            this.settings = settings;
        }
        frameTime = captureTime;
        this.counters = counters;
        patchFound = false;
        frameMatches.Clear();
        counters?.Frame();
        try { battle.Observe(captureTime, match); }
        finally
        {
            lastPixels = null;
            this.counters = null;
        }
    }

    private byte[]? ReadPatch(PixelBox box)
    {
        // Most cards use the same search region.
        if (patchFound && lastPatch == box)
            return lastPixels;

        long at = counters == null ? 0 : Stopwatch.GetTimestamp();
        var pixels = read(box);
        lastPatch = box;
        lastPixels = pixels;
        counters?.AddRead(box, at);
        patchFound = true;
        return lastPixels;
    }

    private bool Match(BossId boss, Cue cue)
    {
        var key = (boss, cue);
        if (frameMatches.TryGetValue(key, out bool matched))
            return matched;

        if (!recognition.TryGetValue(boss, out var profile))
            recognition[boss] = profile = settings.CreateRecognition(boss);
        if (!profile.Has(cue))
            return frameMatches[key] = false;

        long at = counters == null ? 0 : Stopwatch.GetTimestamp();
        matched = profile.Match(cue, bounds, readPatch);
        counters?.AddCheck(boss, cue, at);
        if (matched && counters != null)
            LastMatch = (boss, cue, frameTime);
        return frameMatches[key] = matched;
    }
}
