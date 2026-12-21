namespace DeltaruneMusic;

internal sealed partial class Recognition
{
    private static readonly Region WeirdBackdrop = new(0.43, 0.265, 0.091, 0.14);

    private static bool HasTitanImpactWing(PixelBox frame, Func<PixelBox, byte[]?> read)
    {
        // Unleash and ordinary hits brighten the core. The fatal animation also tints the outer wings.
        int inner = AverageBrightness(Region.From(new PixelBox(1120, 381, 20, 23), 1920, 1080).ToPixels(frame), read);
        if (inner is < 138 or > 238)
            return false;
        int outer = AverageBrightness(Region.From(new PixelBox(900, 507, 30, 34), 1920, 1080).ToPixels(frame), read);
        return outer * 2 >= inner && inner - outer >= 18;
    }

    private static bool HasClosingCurtain(PixelBox frame, Func<PixelBox, byte[]?> read)
    {
        var left = new Region(0.128, 0.50, 0.009, 0.10).ToPixels(frame);
        var right = new Region(0.863, 0.50, 0.009, 0.10).ToPixels(frame);
        var center = new Region(0.48, 0.45, 0.04, 0.07).ToPixels(frame);
        return HasBrightBackdrop(left, read, 225) && HasBrightBackdrop(right, read, 225) &&
               IsDark(center, read, 24, brightTolerance: 0.02);
    }

    private static bool HasBrokenTpBar(PixelBox frame, Func<PixelBox, byte[]?> read)
    {
        var strip = Region.From(new PixelBox(338, 142, 31, 320), 1920, 1080).ToPixels(frame);
        if (!strip.HasArea || read(strip) is not { } pixels)
            return false;

        // A passing diamond can cover about 30 of 1080 rows. The result
        // transition removes whole tiles across the width of the TP meter.
        int minimumGap = Math.Max(3, frame.Height / 24);
        int minimumSolid = Math.Max(2, frame.Height / 210);
        int edgeTolerance = Math.Max(2, frame.Height / 300);
        int solid = 0, gap = 0, darkRows = 0, cuts = 0;
        bool insideBar = false;
        for (int y = 0; y < strip.Height; y++)
        {
            int row = y * strip.Width;
            bool leftLit = pixels[row + strip.Width / 4] >= 11;
            bool centerLit = pixels[row + strip.Width / 2] >= 11;
            bool rightLit = pixels[row + strip.Width * 3 / 4] >= 11;
            if (leftLit && centerLit && rightLit)
            {
                if (++solid >= minimumSolid)
                {
                    // Results tiles cut straight across the bar. Projectiles cross it at an angle.
                    if (insideBar && darkRows >= minimumGap && gap - darkRows <= edgeTolerance && ++cuts >= 2)
                        return true;
                    insideBar = true;
                    gap = darkRows = 0;
                }
            }
            else
            {
                solid = 0;
                if (insideBar)
                {
                    gap++;
                    if (!leftLit && !centerLit && !rightLit)
                        darkRows++;
                }
            }
        }
        return false;
    }

    private static bool HasPinkResetAttack(PixelBox frame, Func<PixelBox, byte[]?> read)
    {
        var arena = new Region(0.18, 0.25, 0.64, 0.64).ToPixels(frame);
        if (!arena.HasArea || read(arena) is not { } pixels)
            return false;

        // The attack fills a square from below with a flat purple surface. The box outline uses the player's color.
        int step = Math.Max(1, frame.Width / 230);
        int verticalGap = Math.Max(2, frame.Height / 60);
        int depth = Math.Max(3, frame.Height / 23);
        int minimumWidth = frame.Width / 8;
        int maximumWidth = frame.Width / 4;
        for (int y = verticalGap; y + depth < arena.Height; y += verticalGap / 2)
        {
            int run = 0;
            for (int x = 0; x <= arena.Width; x += step)
            {
                if (x < arena.Width && IsPinkFill(pixels[y * arena.Width + x]))
                {
                    run += step;
                    continue;
                }
                if (run >= minimumWidth && run <= maximumWidth && IsSurface(x - run, x, y))
                    return true;
                run = 0;
            }
        }
        return false;

        bool IsSurface(int start, int end, int y)
        {
            int filled = 0, empty = 0, samples = 0;
            for (int x = start + 2 * step; x < end - 2 * step; x += 2 * step)
            {
                samples++;
                if (IsPinkFill(pixels[(y + depth) * arena.Width + x]))
                    filled++;
                if (pixels[(y - verticalGap) * arena.Width + x] < 24)
                    empty++;
            }
            return samples >= 5 && filled * 5 >= samples * 4 && empty * 5 >= samples * 4;
        }
    }

    private static bool IsPinkFill(byte value) => value is >= 72 and <= 89;
}
