using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DeltaruneMusic;

internal sealed class Recognition
{
    private static readonly int[] UndertaleButtons = [355, 705, 1060, 1407];
    private static readonly Region WeirdBackdrop = new(0.43, 0.265, 0.091, 0.14);
    private readonly Dictionary<Cue, Pattern[]> pendingPatterns;
    private readonly Dictionary<Cue, SearchPattern[]> patterns = [];
    private readonly Dictionary<Cue, SearchGroup[]> groups = [];
    private readonly Dictionary<int, byte[]> blurAverages = [];
    private PixelBox size;
    private byte[] smooth = [];
    private byte[] horizontal = [];
    private int[] columnTotals = [];

    public Recognition(Dictionary<Cue, List<Pattern>> references)
    {
        pendingPatterns = references.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    }

    public bool Has(Cue cue) => cue switch
    {
        Cue.KingSpade or Cue.SpamtonPortrait or Cue.DialogueClosed or Cue.EramBlackout or Cue.SpamtonBlackout or Cue.BattleBright or Cue.BattleDim
            or Cue.WeirdAura or Cue.WeirdBlackout or Cue.PinkCurtain or Cue.TitanImpactWing or Cue.UndertaleHud
            or Cue.PlayerControls or Cue.PapyrusBones or Cue.ExitBlackout or Cue.PinkResetAttack
            or Cue.WeirdKnightMosaic or Cue.FightEntryMosaic or Cue.AsrielFlashFull or Cue.AsrielFlashClear or Cue.AsrielFlashReturn => true,
        _ => PatternsFor(cue).Length > 0
    };

    private SearchPattern[] PatternsFor(Cue cue)
    {
        if (patterns.TryGetValue(cue, out var prepared))
            return prepared;
        if (!pendingPatterns.Remove(cue, out var references))
            return [];

        // Each cue prepares its grids only when that cue is checked for the first time.
        return patterns[cue] = references.Where(pattern => pattern.Valid)
            .Select(pattern => new SearchPattern(pattern, cue)).ToArray();
    }

    public bool Match(Cue cue, PixelBox frame, Func<PixelBox, byte[]?> read)
    {
        if (cue == Cue.KingSpade)
        {
            // Sample the fixed spade silhouette, away from sprites and the right-hand overlay.
            var box = Region.From(new PixelBox(750, 300, 420, 290),1920,1080).ToPixels(CenteredCanvas(frame));
            if (box.Width < 20 || box.Height < 20 || read(box) is not { } p) return false;
            int At(int x,int y) => p[(y * box.Height / 290) * box.Width + x * box.Width / 420];
            int ground = At(30, 25);
            if (ground is < 28 or > 60) return false;
            bool Ink(int x,int y) => At(x,y) < ground - 10 && At(x,y) > 5;
            return Ink(210,70) && Ink(70,150) && Ink(350,150) && Ink(210,240) &&
                Math.Abs(At(370,25)-ground)<7 && Math.Abs(At(55,240)-ground)<7 &&
                Math.Abs(At(360,240)-ground)<7;
        }
        if (cue == Cue.SpamtonPortrait)
        {
            // The two WEIRD ROUTE titles are identical. Spamton has a large
            // mid-tone coat, while the Knight is a white outline on black.
            var patch = Region.From(new PixelBox(348, 331, 338, 165), 1920, 1080).ToPixels(CenteredCanvas(frame));
            if (!patch.HasArea || read(patch) is not { } samples) return false;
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

        var frameSize = new PixelBox(0, 0, frame.Width, frame.Height);
        if (size != frameSize)
        {
            if (size.Height != frameSize.Height)
                blurAverages.Clear();
            size = frameSize;
            groups.Clear();
        }

        if (!groups.TryGetValue(cue, out var prepared))
        {
            var references = PatternsFor(cue);
            if (references.Length == 0)
                return false;
            groups[cue] = prepared = Prepare(references, frameSize);
        }

        double threshold = cue switch
        {
            Cue.IntroText => 0.72,
            Cue.Spare or Cue.Refusal or Cue.Start => 0.80,
            Cue.Boss or Cue.FirstTurn => 0.82,
            Cue.Intro => 0.82,
            Cue.Menu => 0.84,
            _ => 0.85
        };

        bool smoothSprite = cue is Cue.CombatId or Cue.FinalImpact;
        foreach (var group in prepared)
        {
            var box = group.Bounds;
            if (read(box with { X = box.X + frame.X, Y = box.Y + frame.Y }) is not { } pixels ||
                pixels.LongLength < Area(box) || !HasDetail(pixels, box))
                continue;
            if (smoothSprite || cue is Cue.ArenaHud or Cue.MusicStop or Cue.FinaleFade or Cue.CardArt or Cue.ArenaProof)
                pixels = Smooth(pixels, box, Math.Max(1, (int)Math.Round(frame.Height * (smoothSprite ? 6d : 2d) / 1080)));
            foreach (var region in group.Regions)
            {
                if (region.Find(pixels, box, region.Threshold ?? threshold))
                    return true;
            }
        }
        // Recovery when both text cues were skipped. The normal mercy menu,
        // attack meter and pre-refusal dialogue use a much wider box.
        return cue == Cue.Resume && HasSansAttack(frame, read);
    }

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

    // Average pixel-art edges so changes in resolution do not change the sampled contours.
    private byte[] Smooth(byte[] pixels, PixelBox box, int radius)
    {
        int width = box.Width, height = box.Height;
        int length = width * height;
        if (smooth.Length < length)
        {
            smooth = new byte[length];
            horizontal = new byte[length];
        }

        int diameter = radius * 2 + 1;
        if (!blurAverages.TryGetValue(diameter, out var averages))
        {
            // The running sum uses at most diameter full-brightness pixels.
            blurAverages[diameter] = averages = new byte[diameter * byte.MaxValue + 1];
            for (int i = 0; i < averages.Length; i++)
                averages[i] = (byte)(i / diameter);
        }
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            int sum = 0;
            for (int dx = -radius; dx <= radius; dx++)
                sum += pixels[row + Math.Clamp(dx, 0, width - 1)];
            int x = 0;
            for (; x < Math.Min(radius, width); x++)
            {
                horizontal[row + x] = averages[sum];
                sum += pixels[row + Math.Min(width - 1, x + radius + 1)] - pixels[row];
            }
            for (; x < width - radius - 1; x++)
            {
                horizontal[row + x] = averages[sum];
                sum += pixels[row + x + radius + 1] - pixels[row + x - radius];
            }
            for (; x < width; x++)
            {
                horizontal[row + x] = averages[sum];
                sum += pixels[row + width - 1] - pixels[row + x - radius];
            }
        }

        // Traverse the intermediate image by rows so reads and writes are contiguous.
        if (columnTotals.Length < width)
            columnTotals = new int[width];
        Array.Clear(columnTotals, 0, width);
        for (int dy = -radius; dy <= radius; dy++)
        {
            int row = Math.Clamp(dy, 0, height - 1) * width;
            for (int x = 0; x < width; x++)
                columnTotals[x] += horizontal[row + x];
        }

        // For diameter <= 255 the reciprocal error is below 1/diameter for every possible sum.
        bool vectorize = Sse41.IsSupported && diameter <= 255;
        var reciprocal = Vector128.Create(((1 << 24) + diameter - 1) / diameter);
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            int top = Math.Max(0, y - radius) * width;
            int bottom = Math.Min(height - 1, y + radius + 1) * width;
            int x = 0;
            if (vectorize)
            {
                for (; x <= width - 16; x += 16)
                {
                    var first = AverageFour(x, top, bottom, reciprocal);
                    var second = AverageFour(x + 4, top, bottom, reciprocal);
                    var third = AverageFour(x + 8, top, bottom, reciprocal);
                    var fourth = AverageFour(x + 12, top, bottom, reciprocal);
                    var bytes = Sse2.PackUnsignedSaturate(Sse2.PackSignedSaturate(first, second),
                        Sse2.PackSignedSaturate(third, fourth));
                    bytes.CopyTo(smooth.AsSpan(row + x, 16));
                }
            }
            for (; x < width; x++)
            {
                int sum = columnTotals[x];
                smooth[row + x] = averages[sum];
                columnTotals[x] = sum - horizontal[top + x] + horizontal[bottom + x];
            }
        }

        return smooth;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector128<int> AverageFour(int x, int top, int bottom, Vector128<int> reciprocal)
    {
        var totals = columnTotals.AsSpan(x, 4);
        var sums = Vector128.Create<int>(totals);
        var outgoing = Sse41.ConvertToVector128Int32(Vector128.CreateScalar(
            MemoryMarshal.Read<uint>(horizontal.AsSpan(top + x, 4))).AsByte());
        var incoming = Sse41.ConvertToVector128Int32(Vector128.CreateScalar(
            MemoryMarshal.Read<uint>(horizontal.AsSpan(bottom + x, 4))).AsByte());
        (sums - outgoing + incoming).CopyTo(totals);
        return Sse2.ShiftRightLogical(Sse41.MultiplyLow(sums, reciprocal), 24);
    }

    private static PixelBox CenteredCanvas(PixelBox frame)
    {
        int width = Math.Min(frame.Width, (int)Math.Round(frame.Height * (16d / 9)));
        int height = Math.Min(frame.Height, (int)Math.Round(frame.Width * (9d / 16)));
        return new PixelBox(frame.X + (frame.Width - width) / 2,
            frame.Y + (frame.Height - height) / 2, width, height);
    }

    private static bool HasTitanImpactWing(PixelBox frame, Func<PixelBox, byte[]?> read)
    {
        // Unleash and ordinary hits brighten the core. The fatal animation also tints the outer wings.
        int inner = AverageBrightness(Region.From(new PixelBox(1120, 381, 20, 23), 1920, 1080).ToPixels(frame), read);
        if (inner is < 138 or > 238)
            return false;
        int outer = AverageBrightness(Region.From(new PixelBox(900, 507, 30, 34), 1920, 1080).ToPixels(frame), read);
        return outer * 2 >= inner && inner - outer >= 18;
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

    private static bool HasDetail(byte[] pixels, PixelBox box)
    {
        int low = 255, high = 0;
        for (int y = 0; y < box.Height; y += 4)
        for (int x = 0; x < box.Width; x += 4)
        {
            int value = pixels[y * box.Width + x];
            low = Math.Min(low, value);
            high = Math.Max(high, value);
            if (high - low >= 30)
                return true;
        }
        return false;
    }

    private static SearchGroup[] Prepare(SearchPattern[] references, PixelBox frame)
    {
        var groups = new List<SearchGroup>();
        foreach (var reference in references)
        {
            var region = new SearchRegion(reference, frame);
            if (!region.Bounds.HasArea)
                continue;

            var group = groups.FirstOrDefault(candidate =>
                Area(Union(candidate.Bounds, region.Bounds)) <= (Area(candidate.Bounds) + Area(region.Bounds)) * 0.9);
            if (group is null)
                groups.Add(new SearchGroup(region));
            else
            {
                group.Bounds = Union(group.Bounds, region.Bounds);
                group.Regions.Add(region);
            }
        }
        return groups.ToArray();
    }

    private static long Area(PixelBox box) => (long)box.Width * box.Height;

    private static PixelBox Union(PixelBox a, PixelBox b)
    {
        int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        int right = Math.Max(a.X + a.Width, b.X + b.Width);
        int bottom = Math.Max(a.Y + a.Height, b.Y + b.Height);
        return new PixelBox(x, y, right - x, bottom - y);
    }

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
