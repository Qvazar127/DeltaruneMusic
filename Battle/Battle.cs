namespace DeltaruneMusic;

internal sealed partial class Battle
{
    private static readonly TimeSpan SelectionGrace = TimeSpan.FromSeconds(8);
    private TimeSpan lastSelection;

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

    public BattleState State { get; private set; }

    public void Reset()
    {
        State = BattleState.Waiting;
        mercyHandled = false;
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
        TimeSpan? selectionGrace = null, bool probeLight = true)
    {
        if (State is BattleState.Waiting or BattleState.Selected or BattleState.Retry or BattleState.Intro)
            mercyHandled = false;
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
                ObserveFight(now, sees, allowRetry, simple, probeLight);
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

    private void ObserveFight(TimeSpan now, Func<Cue, bool> sees, bool allowRetry, bool simple, bool probeLight)
    {
        if (sees(Cue.Defeat))
            State = allowRetry ? BattleState.Retry : BattleState.Waiting;
        else if (sees(Cue.Menu))
            Reset();
        else if (sees(Cue.End))
            State = simple && allowRetry ? BattleState.Retry : BattleState.Waiting;
        else
            ObservePhase(now, sees, simple, probeLight);
    }

    private void ObservePhase(TimeSpan now, Func<Cue, bool> sees, bool simple, bool probeLight)
    {
        if ((State is BattleState.Playing or BattleState.Finale) &&
            probeLight && HasPersisted(sees(Cue.WeirdBlackout), now, BlackoutConfirm, ref blackoutSince))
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
        else if (State == BattleState.Playing)
            ObservePlaying(now, sees, simple, probeLight);
        else if (State == BattleState.Spared && ShouldResumeAfterMercy(now, sees))
        {
            mercyHandled = true;
            State = BattleState.Playing;
        }
    }

    private void ObservePlaying(TimeSpan now, Func<Cue, bool> sees, bool simple, bool probeLight)
    {
        if (ShouldFadeAfterBones(now, sees))
            FadeAfterBones();
        else if (probeLight && ShouldFadeBattle(now, sees))
            State = BattleState.FadingBattle;
        else if (sees(Cue.MusicStop) || ShouldFinish(sees))
            State = BattleState.Finishing;
        else if (!simple && !mercyHandled && sees(Cue.Spare))
        {
            refusedMercy = false;
            dialogueClosedAt = null;
            State = BattleState.Spared;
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
}
