using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DeltaruneMusic;

internal sealed partial class Recognition
{
    private sealed class SearchGroup(SearchRegion region)
    {
        public PixelBox Bounds = region.Bounds;
        public List<SearchRegion> Regions = [region];
    }

    private sealed class SearchRegion
    {
        private readonly SearchPattern pattern;
        private readonly Layout[] layouts;
        private PixelBox? previous;
        public PixelBox Bounds { get; }
        public double? Threshold => pattern.Threshold;

        public SearchRegion(SearchPattern pattern, PixelBox frame)
        {
            this.pattern = pattern;
            var region = pattern.Region;
            var normal = region.ToPixels(frame);
            var boxes = new HashSet<PixelBox> { normal };

            // Roblox can position and scale the same artwork on a centered 16:9 canvas.
            foreach (double scale in new[] { frame.Width / 1920.0, frame.Height / 1080.0 })
            {
                int width = (int)Math.Round(1920 * scale);
                int height = (int)Math.Round(1080 * scale);
                boxes.Add(region.ToPixels(new PixelBox((frame.Width - width) / 2,
                    (frame.Height - height) / 2, width, height)));
            }

            if (Math.Abs(frame.Width / (double)frame.Height - 16 / 9.0) > 0.025)
            {
                int taller = (int)Math.Round(frame.Height * 1.06);
                boxes.Add(region.ToPixels(frame with { Height = taller }));
            }

            double relativeX = pattern.Tight ? 0.009 : pattern.FinalImpact ? 0.023 : 0.031;
            double relativeY = pattern.Tight ? 0.021 : pattern.FinalImpact ? 0.048 : 0.078;
            int xRadius = Math.Max(pattern.Tight ? 3 : 10, (int)Math.Round(frame.Width * relativeX));
            int yRadius = Math.Max(pattern.Tight ? 3 : 12, (int)Math.Round(frame.Height * relativeY));
            layouts = boxes.Where(box => box.Width >= 8 && box.Height >= 4)
                .Select(box => new Layout(box, frame, xRadius, yRadius, pattern))
                .Where(layout => layout.Bounds.HasArea).ToArray();
            if (layouts.Length > 0)
                Bounds = layouts.Select(layout => layout.Bounds).Aggregate(Union);
        }

        public bool Find(byte[] pixels, PixelBox capture, double threshold)
        {
            if (previous is { } last)
            {
                var cached = GetOffsets(last);
                if (pattern.Fine.Score(pixels, capture, last.X, last.Y, cached.X, cached.Y) >= threshold)
                    return true;
            }

            foreach (var layout in layouts)
            {
                var box = layout.Expected;
                if (layout.Fits(box.X, box.Y) &&
                    pattern.Fine.Score(pixels, capture, box.X, box.Y, layout.FineX, layout.FineY) >= threshold)
                {
                    previous = box;
                    return true;
                }
            }

            // Setup titles slide vertically. Probe this axis at pixel precision
            // before the more general 2D search. Thin letters alias on a coarse grid.
            if (pattern.SetupTitle)
            {
                foreach (var layout in layouts)
                {
                    var box = layout.Expected;
                    if (box.X < layout.MinX || box.X > layout.MaxX) continue;
                    for (int y = layout.MinY; y <= layout.MaxY; y++)
                    {
                        if (pattern.Coarse.Score(pixels, capture, box.X, y, layout.CoarseX, layout.CoarseY) < 0.35 ||
                            pattern.Fine.Score(pixels, capture, box.X, y, layout.FineX, layout.FineY) < threshold)
                            continue;
                        previous = box with { Y = y };
                        return true;
                    }
                }
            }
            Span<Candidate> best = stackalloc Candidate[4];
            foreach (var layout in layouts)
            {
                best.Clear();
                int count = 0;
                int step = Math.Clamp(Math.Min(layout.Expected.Width, layout.Expected.Height) / 10, 2, 7);
                for (int y = layout.MinY; y <= layout.MaxY; y += step)
                for (int x = layout.MinX; x <= layout.MaxX; x += step)
                {
                    double score = pattern.Coarse.Score(pixels, capture, x, y, layout.CoarseX, layout.CoarseY);
                    if (score <= 0.56 || (count == best.Length && score <= best[^1].Score))
                        continue;

                    var next = new Candidate(x, y, score);
                    int index = 0;
                    while (index < count && score <= best[index].Score)
                        index++;
                    int end = Math.Min(count, best.Length - 1);
                    for (int i = end; i > index; --i)
                        best[i] = best[i - 1];
                    best[index] = next;
                    count = Math.Min(count + 1, best.Length);
                }

                for (int i = 0; i < count; i++)
                {
                    var candidate = best[i];
                    int right = Math.Min(layout.MaxX, candidate.X + step);
                    int bottom = Math.Min(layout.MaxY, candidate.Y + step);
                    var refined = best[..i];
                    for (int y = Math.Max(layout.MinY, candidate.Y - step); y <= bottom; y++)
                    for (int x = Math.Max(layout.MinX, candidate.X - step); x <= right; x++)
                    {
                        if (AlreadyRefined(refined, x, y, step))
                            continue;
                        if (pattern.Fine.Score(pixels, capture, x, y, layout.FineX, layout.FineY) >= threshold)
                        {
                            previous = layout.Expected with { X = x, Y = y };
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private static bool AlreadyRefined(ReadOnlySpan<Candidate> refined, int x, int y, int radius)
        {
            // A matching position would already have ended the search on the first visit.
            foreach (var candidate in refined)
                if (Math.Abs(x - candidate.X) <= radius && Math.Abs(y - candidate.Y) <= radius)
                    return true;
            return false;
        }

        private (int[] X, int[] Y) GetOffsets(PixelBox box)
        {
            foreach (var layout in layouts)
                if (layout.Expected.Width == box.Width && layout.Expected.Height == box.Height)
                    return (layout.FineX, layout.FineY);
            throw new InvalidOperationException("Missing layout for cached match.");
        }

        private readonly record struct Candidate(int X, int Y, double Score);
    }

    private sealed class Layout(PixelBox expected, PixelBox frame, int radiusX, int radiusY, SearchPattern pattern)
    {
        public PixelBox Expected { get; } = expected;
        public int MinX { get; } = Math.Max(0, expected.X - radiusX);
        public int MinY { get; } = Math.Max(0, expected.Y - radiusY);
        public int MaxX { get; } = Math.Min(frame.Width - expected.Width, expected.X + radiusX);
        public int MaxY { get; } = Math.Min(frame.Height - expected.Height, expected.Y + radiusY);
        public int[] CoarseX { get; } = Offsets(expected.Width, pattern.Coarse.Width);
        public int[] CoarseY { get; } = Offsets(expected.Height, pattern.Coarse.Height);
        public int[] FineX { get; } = Offsets(expected.Width, pattern.Fine.Width);
        public int[] FineY { get; } = Offsets(expected.Height, pattern.Fine.Height);

        public PixelBox Bounds => MaxX < MinX || MaxY < MinY ? default
            : new PixelBox(MinX, MinY, MaxX - MinX + Expected.Width, MaxY - MinY + Expected.Height);

        public bool Fits(int x, int y) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;
    }

    private sealed class SearchPattern(Pattern original, Cue cue)
    {
        public Region Region { get; } = original.Region;
        public double? Threshold { get; } = original.Threshold;
        public bool SetupTitle { get; } = cue == Cue.CardTitle;
        public bool FinalImpact { get; } = cue == Cue.FinalImpact;
        public bool Tight { get; } = original.Tight;
        public Grid Coarse { get; } = new(original, 16, 10);
        public Grid Fine { get; } = cue is Cue.CombatId or Cue.FinalImpact
            ? new(original, 28, 18)
            : new(original, 44, 24);
    }

    private sealed class Grid
    {
        private readonly byte[] values;
        private readonly double templateSum;
        private readonly double templateVariance;
        public int Width { get; }
        public int Height { get; }

        public Grid(Pattern pattern, int width, int height)
        {
            Width = Math.Min(width, pattern.Width);
            Height = Math.Min(height, pattern.Height);
            var xs = Offsets(pattern.Width, Width);
            var ys = Offsets(pattern.Height, Height);
            values = new byte[Width * Height];
            double squares = 0;
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                byte value = pattern.Pixels[ys[y] * pattern.Width + xs[x]];
                values[y * Width + x] = value;
                templateSum += value;
                squares += value * value;
            }
            templateVariance = squares - templateSum * templateSum / values.Length;
        }

        public double Score(byte[] pixels, PixelBox capture, int x, int y, int[] xs, int[] ys)
        {
            int sum = 0, squares = 0, product = 0, at = 0;
            int stride = capture.Width;
            int offset = (y - capture.Y) * stride + x - capture.X;
            int width = Width, height = Height;

            // Search layouts keep every sample inside the patch, which Match validates once.
            ref byte patchStart = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(pixels), offset);
            ref byte templateStart = ref MemoryMarshal.GetArrayDataReference(values);
            for (int row = 0; row < height; row++)
            {
                ref byte rowStart = ref Unsafe.Add(ref patchStart, ys[row] * stride);
                int col = 0;
                for (; col <= width - 4; col += 4)
                {
                    int a = Unsafe.Add(ref rowStart, xs[col]);
                    int b = Unsafe.Add(ref rowStart, xs[col + 1]);
                    int c = Unsafe.Add(ref rowStart, xs[col + 2]);
                    int d = Unsafe.Add(ref rowStart, xs[col + 3]);
                    sum += a + b + c + d;
                    squares += a * a + b * b + c * c + d * d;
                    product += a * Unsafe.Add(ref templateStart, at)
                        + b * Unsafe.Add(ref templateStart, at + 1)
                        + c * Unsafe.Add(ref templateStart, at + 2)
                        + d * Unsafe.Add(ref templateStart, at + 3);
                    at += 4;
                }
                for (; col < width; col++)
                {
                    int value = Unsafe.Add(ref rowStart, xs[col]);
                    sum += value;
                    squares += value * value;
                    product += value * Unsafe.Add(ref templateStart, at++);
                }
            }

            double n = values.Length;
            double variance = squares - (double)sum * sum / n;
            if (variance < 64 * n || templateVariance < 64 * n)
                return 0;
            return (product - templateSum * sum / n) / Math.Sqrt(templateVariance * variance);
        }
    }

    private static int[] Offsets(int source, int samples) =>
        Enumerable.Range(0, samples).Select(i => (2 * i + 1) * source / (2 * samples)).ToArray();
}
