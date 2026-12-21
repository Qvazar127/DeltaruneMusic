namespace DeltaruneMusic;

internal sealed partial class Recognition
{
    private static readonly int[] UndertaleButtons = [355, 705, 1060, 1407];

    private static bool HasSansAttack(PixelBox frame, Func<PixelBox, byte[]?> read)
    {
        // A narrow square or the paired vertical bones after the blackout.
        // Use distances relative to height so a window clipped on the right works too.
        var box = new Region(.325, .565, .35, .21).ToPixels(frame);
        if (box.Width < 40 || box.Height < 25 || read(box) is not { } pixels ||
            pixels.Length < box.Width * box.Height) return false;
        int w = box.Width, h = box.Height;
        bool Wall(int x)
        {
            for (int y = h / 4; y < h; y += 2)
                if (pixels[y * w + x] < 170) return false;
            return true;
        }
        // Reject white flashes and full-width UI stripes before looking for walls.
        int dark = 0;
        for (int x = w / 3; x < 2 * w / 3; x++)
            if (pixels[h / 2 * w + x] < 55) dark++;
        if (dark < w / 6) return false;
        int half = Math.Min(frame.Height, frame.Width * 9 / 16);
        for (int dx = half * 16 / 100; dx < Math.Min(w / 2, frame.Height * 18 / 100); dx++)
        {
            if (!Wall(w / 2 - dx)) continue;
            for (int x = w / 2 + dx - 3; x <= Math.Min(w - 1, w / 2 + dx + 3); x++)
                if (Wall(x)) return true;
        }

        // A horizontal rim within the patch excludes the taller FIGHT meter.
        int rim = 0;
        for (int y = 0; y < h / 5; y++)
        {
            int white = 0;
            for (int x = 0; x < w; x += 3)
                if (pixels[y * w + x] > 175) white++;
            rim = Math.Max(rim, white);
        }
        if (rim * 3 < w * .86) return false;
        int bars = 0;
        for (int x = 0; x < w; x++)
        {
            if (!Wall(x)) continue;
            bars++;
            x += Math.Max(3, w / 35);
        }
        return bars >= 2 && IsDialogueClosed(frame, read);
    }

    private static bool HasAsrielFlashLevel(PixelBox frame, Func<PixelBox, byte[]?> read, bool bright, int black)
    {
        var left = Region.From(new PixelBox(279, 475, 26, 26), 1920, 1080).ToPixels(frame);
        var right = Region.From(new PixelBox(1540, 481, 30, 26), 1920, 1080).ToPixels(frame);
        int first = AverageBrightness(left, read);
        if (bright ? first < 200 : first < 0 || first > black)
            return false;
        int second = AverageBrightness(right, read);
        return bright ? second >= 200 : second >= 0 && second <= black;
    }

    private static bool HasUndertaleButtons(PixelBox frame, Func<PixelBox, byte[]?> read, bool selected)
    {
        var strip = Region.From(new PixelBox(345, 956, 1230, 29), 1920, 1080).ToPixels(frame);
        if (!strip.HasArea || read(strip) is not { } pixels)
            return false;

        int found = 0;
        int width = Math.Max(5, strip.Width * 120 / 1230);
        foreach (int origin in UndertaleButtons)
        {
            int x = strip.Width * (origin - 345) / 1230;
            for (int y = 0; y < strip.Height; y++)
            {
                int count = 0;
                for (int dx = 0; dx < width; dx += 3)
                {
                    byte value = pixels[y * strip.Width + x + dx];
                    if (selected ? value >= 197 : value is >= 120 and <= 243)
                        count++;
                }
                if (count * 3 < width * 0.85)
                    continue;

                if (++found == (selected ? 1 : 3))
                    return true;
                break;
            }
        }
        return false;
    }

    private static bool HasBlueBones(PixelBox frame, Func<PixelBox, byte[]?> read)
    {
        var box = Region.From(new PixelBox(659, 575, 602, 295), 1920, 1080).ToPixels(frame);
        if (!box.HasArea || read(box) is not { } pixels)
            return false;

        int stride = Math.Max(1, frame.Height / 360);
        // The timing bar for FIGHT also contains tall lines. Only scan the narrow dodge box.
        if (!HasWhiteEdge(pixels, box, 5, 31, stride) || !HasWhiteEdge(pixels, box, 569, 601, stride))
            return false;

        int minRun = Math.Max(8, frame.Height * 60 / (1080 * stride));
        for (int x = 31 * box.Width / 602; x < 569 * box.Width / 602; x += Math.Max(1, stride - 1))
        {
            int run = 0;
            for (int y = 0; y < box.Height; y += stride)
            {
                run = pixels[y * box.Width + x] is >= 85 and <= 176 ? run + 1 : 0;
                if (run >= minRun)
                    return true;
            }
        }
        return false;
    }

    private static bool IsDialogueClosed(PixelBox frame, Func<PixelBox, byte[]?> read)
    {
        // An interior patch of Sans's speech bubble, away from its edge and pointer.
        var box = new Region(0.662, 0.288, 0.099, 0.06).ToPixels(frame);
        if (!box.HasArea || read(box) is not { } pixels)
            return false;

        int bright = 0, total = 0;
        for (int y = 0; y < box.Height; y += 3)
        for (int x = 0; x < box.Width; x += 3)
        {
            total++;
            if (pixels[y * box.Width + x] >= 160)
                bright++;
        }

        return bright * 10 < total;
    }
}
