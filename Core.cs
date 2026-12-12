namespace DeltaruneMusic;

internal enum Cue { Boss, Intro, IntroText, Start, FirstTurn, Spare, Refusal, DialogueClosed, Resume, FinalHit, End, Defeat, Menu, ArenaHud, CombatId, FinalImpact, MusicStop, FinaleStart, FinaleStop, FinaleFade, CardArt, EramBlackout, SpamtonBlackout, BattleFade, BattleBright, BattleDim, WeirdAura, ArenaProof, WeirdBlackout, PinkCurtain, CardScreen, TitanImpactWing, CustomBattleFade, UndertaleHud, PapyrusBones, BattleResume, IntermediateStart, LastPhaseStart, PlayerControls, TorielFace, Lobby, Party, Shop, ShopControls, FightOptions, FightList, CardTitle, SelectedTitle, LeavePrompt, ExitMosaic, ExitBlackout, PinkFirstScene, PinkSecondScene, PinkResetAttack, FightSetup, WeirdKnightMosaic, FightEntryMosaic, FightMusicPanel, BossRushCard, KnightRushCard, BossRushResult, KnightRushResult, RushArrival, CommonDefeat, AsrielFlashIntro, AsrielFlashReturn, AsrielFlashFull, AsrielFlashClear, ModifierEditor }
internal enum BattleState { Waiting, Selected, Intro, Playing, Spared, Finishing, FadingBattle, Finale, FadingFinale, FinaleDone, Retry, Intermediate, LastPhase }
internal enum NavigationArea { None, Menu, Party, Shop }

internal readonly record struct HotkeyGesture(uint Key, uint Modifiers)
{
    public const uint Alt = 1;
    public const uint Control = 2;
    public const uint Shift = 4;
    public static HotkeyGesture DefaultCapture => new(0x76, Control);
    public static HotkeyGesture DefaultAutoplay => new(0x75, 0);
    public static HotkeyGesture PreviousDefaultAutoplay => new(0x78, Control | Alt);

    public bool Valid => (Modifiers & ~(Alt | Control | Shift)) == 0 &&
        (Key is >= 0x70 and <= 0x7A or >= 0x7C and <= 0x87 ||
         (Modifiers & (Alt | Control)) != 0 && Key is (>= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A));
}

internal sealed class Battle
{
    private static readonly TimeSpan SelectionGrace = TimeSpan.FromSeconds(8);
    private TimeSpan lastSelection;
    private bool refusedMercy;
    private bool finalTurn;
    private bool battleWasBright;
    private bool papyrusBonesSeen;
    private bool papyrusTransitionHandled;
    private TimeSpan? bonesGoneSince;
    private static readonly TimeSpan BonesGoneConfirm = TimeSpan.FromMilliseconds(80);
    private TimeSpan? quietDimSince;
    private TimeSpan? blackoutSince;
    private static readonly TimeSpan QuietDimConfirm = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan BlackoutConfirm = TimeSpan.FromMilliseconds(60);
    private TimeSpan? dialogueClosedAt;
    private static readonly TimeSpan DialogueConfirm = TimeSpan.FromMilliseconds(32);
    public BattleState State { get; private set; }

    public void Reset()
    {
        State = BattleState.Waiting;
        finalTurn = false;
        battleWasBright = false;
        ResetBones();
        quietDimSince = blackoutSince = null;
    }

    public void AttachToFight(bool finalTurn, BattleState initial = BattleState.Playing)
    {
        this.finalTurn = finalTurn;
        State = initial;
    }

    public void Select(TimeSpan now)
    {
        lastSelection = now;
        State = BattleState.Selected;
    }

    public void ResumeAsrielTrack()
    {
        if (State == BattleState.FadingBattle)
            State = BattleState.Playing;
    }


    public void AdvanceTime(TimeSpan now, bool cardVisible = false)
    {
        if (cardVisible && State == BattleState.Selected)
            lastSelection = now;

        if (State == BattleState.Playing && bonesGoneSince is { } missing && now - missing >= BonesGoneConfirm)
            FadeAfterBones();

        if ((State is BattleState.Playing or BattleState.Finale) && blackoutSince is { } observed &&
            now - observed >= BlackoutConfirm)
            State = BattleState.FadingFinale;
    }

    public void Observe(TimeSpan now, Func<Cue, bool> sees, bool allowRetry, bool simple = false,
        TimeSpan? selectionGrace = null)
    {
        switch (State)
        {
            case BattleState.Waiting:
                if (sees(Cue.Boss))
                {
                    lastSelection = now;
                    State = BattleState.Selected;
                }
                else if (!simple && sees(Cue.Intro))
                {
                    if (sees(Cue.FirstTurn))
                        State = BattleState.Playing;
                    else if (sees(Cue.IntroText))
                        State = BattleState.Intro;
                }
                break;

            case BattleState.Selected:
                if (simple && sees(Cue.Start))
                    State = BattleState.Playing;
                else if (!simple && sees(Cue.Intro))
                    State = sees(Cue.FirstTurn) ? BattleState.Playing : BattleState.Intro;
                else if (sees(Cue.Boss))
                    lastSelection = now;
                else if (now - lastSelection > (selectionGrace ?? SelectionGrace))
                    Reset();
                break;

            case BattleState.Intro:
                if (sees(Cue.Menu) || sees(Cue.End))
                    Reset();
                else if (sees(Cue.Defeat))
                    State = allowRetry ? BattleState.Retry : BattleState.Waiting;
                else if (sees(Cue.Start) || sees(Cue.FirstTurn))
                    State = BattleState.Playing;
                break;

            case BattleState.Playing:
            case BattleState.Spared:
            case BattleState.Finishing:
            case BattleState.FadingBattle:
            case BattleState.Finale:
            case BattleState.FadingFinale:
            case BattleState.FinaleDone:
            case BattleState.Intermediate:
            case BattleState.LastPhase:
                if (sees(Cue.Defeat))
                    State = allowRetry ? BattleState.Retry : BattleState.Waiting;
                else if (sees(Cue.Menu))
                    Reset();
                else if (sees(Cue.End))
                    State = simple && allowRetry ? BattleState.Retry : BattleState.Waiting;
                else if ((State is BattleState.Playing or BattleState.Finale) &&
                    HasPersisted(sees(Cue.WeirdBlackout), now, BlackoutConfirm, ref blackoutSince))
                    State = BattleState.FadingFinale;
                else if ((State is BattleState.Playing or BattleState.FadingBattle or BattleState.Finale or BattleState.Intermediate) && sees(Cue.LastPhaseStart))
                    State = BattleState.LastPhase;
                else if ((State is BattleState.Playing or BattleState.FadingBattle or BattleState.Finale) && sees(Cue.IntermediateStart))
                    State = BattleState.Intermediate;
                else if (State == BattleState.FadingBattle && sees(Cue.BattleResume))
                    State = BattleState.Playing;
                else if (State == BattleState.Finale && sees(Cue.FinaleFade))
                    State = BattleState.FadingFinale;
                else if (State == BattleState.Finale && sees(Cue.FinaleStop))
                    State = BattleState.FinaleDone;
                else if ((State is BattleState.Playing or BattleState.Finishing or BattleState.FadingBattle) && sees(Cue.FinaleStart))
                    State = BattleState.Finale;
                else if (State == BattleState.Playing && ShouldFadeAfterBones(now, sees))
                    FadeAfterBones();
                else if (State == BattleState.Playing && ShouldFadeBattle(now, sees))
                    State = BattleState.FadingBattle;
                else if (State == BattleState.Playing && (sees(Cue.MusicStop) || ShouldFinish(sees)))
                    State = BattleState.Finishing;
                else if (!simple && State == BattleState.Playing && sees(Cue.Spare))
                {
                    refusedMercy = false;
                    dialogueClosedAt = null;
                    State = BattleState.Spared;
                }
                else if (State == BattleState.Spared && ShouldResume(now, sees))
                    State = BattleState.Playing;
                break;

            case BattleState.Retry:
                finalTurn = false;
                battleWasBright = false;
                ResetBones();
                quietDimSince = blackoutSince = null;
                if (sees(Cue.Boss))
                {
                    lastSelection = now;
                    State = BattleState.Selected;
                }
                else if (sees(Cue.Menu) || (!simple && sees(Cue.End)))
                    Reset();
                else if (!sees(Cue.Defeat))
                {
                    if (simple && !sees(Cue.End) && sees(Cue.Start))
                        State = BattleState.Playing;
                    else if (!simple && sees(Cue.Intro))
                        State = BattleState.Intro;
                }
                break;
        }
    }

    private bool ShouldFadeAfterBones(TimeSpan now, Func<Cue, bool> sees)
    {
        if (papyrusTransitionHandled)
            return false;
        if (sees(Cue.PapyrusBones))
        {
            papyrusBonesSeen = true;
            bonesGoneSince = null;
            return false;
        }
        return papyrusBonesSeen && HasPersisted(true, now, BonesGoneConfirm, ref bonesGoneSince);
    }

    private void FadeAfterBones()
    {
        papyrusTransitionHandled = true;
        bonesGoneSince = null;
        State = BattleState.FadingBattle;
    }

    public void CancelPendingBonePause()
    {
        papyrusBonesSeen = false;
        bonesGoneSince = null;
    }

    private void ResetBones()
    {
        papyrusTransitionHandled = false;
        CancelPendingBonePause();
    }

    private bool ShouldFadeBattle(TimeSpan now, Func<Cue, bool> sees)
    {
        if (sees(Cue.BattleFade))
            return true;
        if (battleWasBright)
            return HasPersisted(sees(Cue.BattleDim), now, QuietDimConfirm, ref quietDimSince);
        battleWasBright = sees(Cue.BattleBright);
        return false;
    }

    private static bool HasPersisted(bool found, TimeSpan now, TimeSpan duration, ref TimeSpan? since)
    {
        if (!found)
        {
            since = null;
            return false;
        }

        since ??= now;
        return now - since.Value >= duration;
    }

    private bool ShouldFinish(Func<Cue, bool> sees)
    {
        // Existing profiles store the warning line under FinalHit.
        finalTurn = finalTurn || sees(Cue.FinalHit);
        return finalTurn && sees(Cue.FinalImpact);
    }

    private bool ShouldResume(TimeSpan now, Func<Cue, bool> sees)
    {
        if (!refusedMercy && sees(Cue.Refusal))
            refusedMercy = true;

        if (!refusedMercy)
            return sees(Cue.Resume) && !sees(Cue.Spare);

        if (!sees(Cue.DialogueClosed))
        {
            dialogueClosedAt = null;
            return false;
        }

        dialogueClosedAt ??= now;
        return now - dialogueClosedAt >= DialogueConfirm;
    }
}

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
    public const double MinimumScore = 0.90;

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

    public double Score(ReadOnlySpan<byte> sample)
    {
        double sumA = 0, sumB = 0, squareA = 0, squareB = 0, product = 0;
        for (int i = 0; i < sample.Length; i++)
        {
            int a = Pixels[i], b = sample[i];
            sumA += a;
            sumB += b;
            squareA += a * a;
            squareB += b * b;
            product += a * b;
        }

        double length = sample.Length;
        double varianceB = squareB - sumB * sumB / length;
        if (varianceB < 64 * length)
            return 0;

        double varianceA = squareA - sumA * sumA / length;
        return (product - sumA * sumB / length) / Math.Sqrt(varianceA * varianceB);
    }
}








