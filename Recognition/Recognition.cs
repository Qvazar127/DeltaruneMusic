namespace DeltaruneMusic;

internal sealed partial class Recognition
{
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

    private bool MatchPatterns(Cue cue, PixelBox frame, Func<PixelBox, byte[]?> read)
    {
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
            Cue.Boss or Cue.FirstTurn or Cue.Intro => 0.82,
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
}
