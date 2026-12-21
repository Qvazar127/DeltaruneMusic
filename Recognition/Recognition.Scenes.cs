namespace DeltaruneMusic;

internal sealed partial class Recognition
{
    public bool Match(Cue cue, PixelBox frame, Func<PixelBox, byte[]?> read)
    {
        if (cue == Cue.KingSpade)
        {
            // Sample the fixed spade silhouette, away from sprites and the right-hand overlay.
            var box = Region.From(new PixelBox(750, 300, 420, 290), 1920, 1080).ToPixels(CenteredCanvas(frame));
            if (box.Width < 20 || box.Height < 20 || read(box) is not { } pixels || pixels.LongLength < Area(box))
                return false;

            int Sample(int x, int y) => pixels[(y * box.Height / 290) * box.Width + x * box.Width / 420];
            int ground = Sample(30, 25);
            if (ground is < 28 or > 60) return false;
            bool IsInk(int x, int y)
            {
                int shade = Sample(x, y);
                return shade > 5 && shade < ground - 10;
            }
            bool IsGround(int x, int y) => Math.Abs(Sample(x, y) - ground) < 7;
            return IsInk(210, 70) && IsInk(70, 150) && IsInk(350, 150) && IsInk(210, 240) &&
                   IsGround(370, 25) && IsGround(55, 240) && IsGround(360, 240);
        }
        if (cue == Cue.SpamtonPortrait)
        {
            // The two WEIRD ROUTE titles are identical. Spamton has a large
            // mid-tone coat, while the Knight is a white outline on black.
            var patch = Region.From(new PixelBox(348, 331, 338, 165), 1920, 1080).ToPixels(CenteredCanvas(frame));
            if (!patch.HasArea || read(patch) is not { } samples || samples.LongLength < Area(patch)) return false;
            int shaded = 0, count = 0;
            for (int y = 0; y < patch.Height; y += 4)
            for (int x = 0; x < patch.Width; x += 4)
            {
                count++;
                if (samples[y * patch.Width + x] is >= 38 and <= 206) shaded++;
            }
            return shaded * 5 > count;
        }
        if (cue == Cue.DialogueClosed)
            return IsDialogueClosed(frame, read);
        if (cue == Cue.EramBlackout)
            return IsDark(new Region(0.36, 0.245, 0.16, 0.275).ToPixels(frame), read, 25);
        if (cue == Cue.SpamtonBlackout)
            return IsDark(new Region(0.40, 0.10, 0.18, 0.10).ToPixels(frame), read, 18);
        if (cue == Cue.ExitBlackout)
            return IsDark(new Region(0.14, 0.69, 0.27, 0.085).ToPixels(frame), read, 15, brightTolerance: 0.01) &&
                   IsDark(new Region(0.44, 0.68, 0.17, 0.07).ToPixels(frame), read, 15, brightTolerance: 0.01) &&
                   IsDark(new Region(0.44, 0.85, 0.18, 0.105).ToPixels(frame), read, 15, brightTolerance: 0.01);
        if (cue == Cue.WeirdKnightMosaic)
        {
            if (HasBrokenTpBar(frame, read))
                return true;
            var centered = CenteredCanvas(frame);
            return centered != frame && HasBrokenTpBar(centered, read);
        }
        if (cue == Cue.FightEntryMosaic)
        {
            if (HasCutFightCard(frame, read))
                return true;
            var centered = CenteredCanvas(frame);
            return centered != frame && HasCutFightCard(centered, read);
        }

        if (cue is Cue.AsrielFlashFull or Cue.AsrielFlashClear or Cue.AsrielFlashReturn)
        {
            bool bright = cue == Cue.AsrielFlashFull;
            int black = cue == Cue.AsrielFlashReturn ? 12 : 1;
            var centered = CenteredCanvas(frame);
            return HasAsrielFlashLevel(frame, read, bright, black) ||
                   centered != frame && HasAsrielFlashLevel(centered, read, bright, black);
        }

        if (cue == Cue.WeirdBlackout)
        {
            // The final transition removes the arena, the TP bar, and the party HUD.
            return IsDark(WeirdBackdrop.ToPixels(frame), read, 8) &&
                   IsDark(new Region(0.133, 0.155, 0.034, 0.10).ToPixels(frame), read, 8) &&
                   IsDark(new Region(0.423, 0.70, 0.107, 0.065).ToPixels(frame), read, 8);
        }

        if (cue is Cue.UndertaleHud or Cue.PlayerControls)
        {
            bool selected = cue == Cue.PlayerControls;
            if (HasUndertaleButtons(frame, read, selected))
                return true;

            var centered = CenteredCanvas(frame);
            return centered != frame && HasUndertaleButtons(centered, read, selected);
        }

        if (cue == Cue.PapyrusBones)
        {
            if (HasBlueBones(frame, read))
                return true;

            var centered = CenteredCanvas(frame);
            return centered != frame && HasBlueBones(centered, read);
        }

        if (cue == Cue.PinkResetAttack)
            return HasPinkResetAttack(CenteredCanvas(frame), read);

        if (cue is Cue.PinkCurtain or Cue.TitanImpactWing)
        {
            bool pink = cue == Cue.PinkCurtain;
            if (pink ? HasClosingCurtain(frame, read) : HasTitanImpactWing(frame, read))
                return true;

            var centered = CenteredCanvas(frame);
            return centered != frame &&
                   (pink ? HasClosingCurtain(centered, read) : HasTitanImpactWing(centered, read));
        }

        if (cue == Cue.WeirdAura)
            return HasBrightBackdrop(new Region(0.648, 0.366, 0.029, 0.10).ToPixels(frame), read, 10);

        if (cue is Cue.BattleBright or Cue.BattleDim)
        {
            var backdrop = WeirdBackdrop.ToPixels(frame);
            if (cue == Cue.BattleBright)
                return HasBrightBackdrop(backdrop, read, 62);

            // Ordinary dodging also dims the backdrop. Its box and projectiles
            // are still visible around the edges of the arena.
            return IsDark(backdrop, read, 47) &&
                   IsDark(new Region(0.362, 0.361, 0.258, 0.232).ToPixels(frame), read, 62,
                       stride: 2, brightTolerance: 0.007);
        }
        return MatchPatterns(cue, frame, read);
    }

    private static PixelBox CenteredCanvas(PixelBox frame)
    {
        int width = Math.Min(frame.Width, (int)Math.Round(frame.Height * (16d / 9)));
        int height = Math.Min(frame.Height, (int)Math.Round(frame.Width * (9d / 16)));
        return new PixelBox(frame.X + (frame.Width - width) / 2,
            frame.Y + (frame.Height - height) / 2, width, height);
    }

    private static int AverageBrightness(PixelBox box, Func<PixelBox, byte[]?> read)
    {
        if (!box.HasArea || read(box) is not { } pixels)
            return -1;

        int sum = 0, count = 0;
        for (int y = 0; y < box.Height; y += 3)
        for (int x = 0; x < box.Width; x += 3)
        {
            sum += pixels[y * box.Width + x];
            count++;
        }
        return sum / count;
    }

    private static bool HasWhiteEdge(byte[] pixels, PixelBox box, int left, int right, int stride)
    {
        int top = 25 * box.Height / 295;
        int bottom = 263 * box.Height / 295;
        int samples = (bottom - top + stride - 1) / stride;
        for (int x = left * box.Width / 602; x < right * box.Width / 602; x++)
        {
            int white = 0;
            for (int y = top; y < bottom; y += stride)
                if (pixels[y * box.Width + x] >= 220)
                    white++;
            if (white * 5 >= samples * 4)
                return true;
        }
        return false;
    }

    private static bool HasCutFightCard(PixelBox frame, Func<PixelBox, byte[]?> read)
    {
        // The first tiles punch rectangular holes in the fight card's silver top border.
        var strip = Region.From(new PixelBox(203, 141, 440, 43), 1920, 1080).ToPixels(frame);
        if (!strip.HasArea || read(strip) is not { } pixels)
            return false;

        int solidWidth = strip.Width * 19 / 20;
        int shortRun = Math.Max(3, frame.Width / 120);
        int widestGap = Math.Max(shortRun + 1, frame.Width / 10);
        int cutRows = 0;
        for (int y = 0; y < strip.Height; y++)
        {
            int light = 0, dark = 0;
            bool leftBorder = false, cut = false;
            for (int x = 0; x < strip.Width; x++)
            {
                byte value = pixels[y * strip.Width + x];
                if (value >= 55)
                {
                    if (++light >= solidWidth)
                        return false;
                    cut |= light >= shortRun && leftBorder && dark >= shortRun && dark <= widestGap;
                    continue;
                }
                if (light > 0)
                {
                    leftBorder = light >= shortRun;
                    light = 0;
                    dark = 0;
                }
                if (value <= 20 && leftBorder)
                    dark++;
                else
                    leftBorder = false;
            }
            if (cut)
                cutRows++;
        }
        if (cutRows >= Math.Max(2, frame.Height / 430))
            return true;

        // Slow capture can miss the short interval when the border is partially visible.
        return IsDark(Region.From(new PixelBox(300, 235, 400, 400), 1920, 1080).ToPixels(frame), read, 12, brightTolerance: 0.006) &&
               IsDark(Region.From(new PixelBox(1280, 360, 400, 310), 1920, 1080).ToPixels(frame), read, 12, brightTolerance: 0.006);
    }

    private static bool HasBrightBackdrop(PixelBox box, Func<PixelBox, byte[]?> read, byte minimum)
    {
        if (!box.HasArea || read(box) is not { } pixels)
            return false;

        int bright = 0, total = 0;
        for (int y = 0; y < box.Height; y += 4)
        for (int x = 0; x < box.Width; x += 4)
        {
            total++;
            if (pixels[y * box.Width + x] >= minimum)
                bright++;
        }
        return bright * 2 > total;
    }

    private static bool IsDark(PixelBox box, Func<PixelBox, byte[]?> read, byte ceiling,
        int stride = 4, double brightTolerance = 0)
    {
        if (!box.HasArea || read(box) is not { } pixels)
            return false;

        int samples = ((box.Width + stride - 1) / stride) * ((box.Height + stride - 1) / stride);
        int remainingBright = (int)(samples * brightTolerance);
        for (int y = 0; y < box.Height; y += stride)
        for (int x = 0; x < box.Width; x += stride)
        {
            if (pixels[y * box.Width + x] > ceiling && --remainingBright < 0)
                return false;
        }
        return true;
    }

}
