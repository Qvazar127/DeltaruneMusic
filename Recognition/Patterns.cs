namespace DeltaruneMusic;

internal readonly record struct PixelBox(int X, int Y, int Width, int Height)
{
    public bool HasArea => Width > 0 && Height > 0;
}

internal readonly record struct Region(double X, double Y, double Width, double Height)
{
    public static Region From(PixelBox box, int frameWidth, int frameHeight) =>
        new((double)box.X / frameWidth, (double)box.Y / frameHeight,
            (double)box.Width / frameWidth, (double)box.Height / frameHeight);

    public bool Valid => X >= 0 && Y >= 0 && Width > 0 && Height > 0 &&
                         X + Width <= 1.000001 && Y + Height <= 1.000001 &&
                         Width * Height <= 0.20;

    public PixelBox ToPixels(PixelBox frame)
    {
        int left = (int)Math.Round(X * frame.Width);
        int top = (int)Math.Round(Y * frame.Height);
        int right = Math.Min(frame.Width, (int)Math.Round((X + Width) * frame.Width));
        int bottom = Math.Min(frame.Height, (int)Math.Round((Y + Height) * frame.Height));
        return new PixelBox(frame.X + left, frame.Y + top, right - left, bottom - top);
    }
}

internal sealed record Pattern(Region Region, int Width, int Height, byte[] Pixels,
    double? Threshold = null, bool Tight = false)
{
    public const int MaxWidth = 160;
    public const int MaxHeight = 48;

    public bool Valid =>
        Region.Valid && (Threshold is null or (>= 0.70 and <= 1.0)) && Width is >= 8 and <= MaxWidth && Height is >= 4 and <= MaxHeight &&
        Pixels?.Length == Width * Height && HasContrast(Pixels);

    public static void Sample(ReadOnlySpan<byte> pixels, int stride, int sourceWidth, int sourceHeight,
        Span<byte> sample, int width, int height)
    {
        for (int y = 0; y < height; y++)
        {
            int row = ((2 * y + 1) * sourceHeight / (2 * height)) * stride;
            for (int x = 0; x < width; x++)
            {
                int at = row + ((2 * x + 1) * sourceWidth / (2 * width)) * 4;
                sample[y * width + x] = (byte)((29 * pixels[at] + 150 * pixels[at + 1] +
                                               77 * pixels[at + 2]) >> 8);
            }
        }
    }

    public static bool HasContrast(ReadOnlySpan<byte> sample)
    {
        double sum = 0, squares = 0;
        foreach (byte value in sample)
        {
            sum += value;
            squares += value * value;
        }
        return sample.Length > 0 && squares - sum * sum / sample.Length >= 64 * sample.Length;
    }
}
