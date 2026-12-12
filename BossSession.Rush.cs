namespace DeltaruneMusic;

internal sealed partial class BossSession
{
    private static readonly BossId[] BossRush =
    [
        BossId.Jevil, BossId.King, BossId.Spamton, BossId.Queen, BossId.Tenna,
        BossId.Knight, BossId.Gerson, BossId.Titan, BossId.Pink, BossId.Flowery
    ];

    private static readonly BossId[] KnightRush =
        [BossId.Knight, BossId.WeirdKnight, BossId.KaizoKnight, BossId.KaizoSideB];

    private static readonly TimeSpan RushCardGrace = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan RushConfirmation = TimeSpan.FromMilliseconds(45);
    private BossId[]? rush;
    private int rushStage = -1;
    private TimeSpan rushCardSeen;
    private TimeSpan nextRushCardCheck;
    private TimeSpan nextRushStageCheck;
    private TimeSpan? rushArrivalSeen;
    private TimeSpan? kaizoGoneSince;
    private bool kaizoCleared;
    private bool watchesBossRush = true;
    private bool watchesKnightRush = true;

    public bool RushStageStarted { get; private set; }
    public BossId? NextRushBoss => rush is not null && rushStage + 1 < rush.Length ? rush[rushStage + 1] : null;

    private void ClearRush()
    {
        rush = null;
        rushStage = -1;
        nextRushCardCheck = nextRushStageCheck = TimeSpan.Zero;
        rushArrivalSeen = kaizoGoneSince = null;
        kaizoCleared = false;
    }

    private bool ObserveRush(TimeSpan now, Func<BossId, Cue, bool> sees, bool checkNavigation)
    {
        if (rushStage < 0)
        {
            if (!IsInFight && (watchesBossRush || watchesKnightRush || Area == NavigationArea.Menu) &&
                now >= nextRushCardCheck)
            {
                nextRushCardCheck = now + CardInterval;
                if ((watchesBossRush || Area == NavigationArea.Menu) && sees(BossId.Sans, Cue.BossRushCard))
                    ObserveRushCard(watchesBossRush ? BossRush : null, now);
                else if ((watchesKnightRush || Area == NavigationArea.Menu) && sees(BossId.Sans, Cue.KnightRushCard))
                    ObserveRushCard(watchesKnightRush ? KnightRush : null, now);
                else if (rush is not null && (now - rushCardSeen > RushCardGrace ||
                         sees(BossId.Sans, Cue.FightList)))
                    ClearRush();
            }

            if (rush is null)
                return false;
            if (!IsRushArrival(rush[0], sees))
                return false;

            StartRushStage(0);
            return true;
        }

        if (checkNavigation && !sees(BossId.Knight, Cue.ArenaHud) &&
            (sees(BossId.Sans, ReferenceEquals(rush, BossRush) ? Cue.BossRushResult : Cue.KnightRushResult) ||
             sees(BossId.Sans, Cue.CommonDefeat) ||
             sees(BossId.Sans, Cue.FightList) || sees(BossId.Sans, Cue.Lobby) ||
             sees(BossId.Sans, Cue.BossRushCard) || sees(BossId.Sans, Cue.KnightRushCard)))
        {
            ReturnFromFight(now, mosaic: false);
            battle.Reset();
            Boss = null;
            return true;
        }

        match = sees;
        try
        {
            battle.Observe(now, matchActive, allowRetry: false, simple: true);
        }
        finally { match = null; }

        if (rushStage + 1 == rush!.Length)
            return true;

        var current = rush[rushStage];
        var next = rush[rushStage + 1];
        if (current == BossId.KaizoKnight)
        {
            if (State != BattleState.Finishing)
                return true;
            if (!kaizoCleared)
            {
                // The two forms share a sprite. Wait for the defeated form to leave before
                // accepting the very same sprite as Side B.
                if (IsRushArrival(current, sees))
                    kaizoGoneSince = null;
                else
                    kaizoGoneSince ??= now;
                kaizoCleared = kaizoGoneSince is { } gone && now - gone >= RushConfirmation;
                if (!kaizoCleared)
                    return true;
            }
        }
        else if (State == BattleState.Playing && rushArrivalSeen is null && now < nextRushStageCheck)
            return true;

        nextRushStageCheck = now + ArenaInterval;
        if (!IsRushArrival(next, sees))
        {
            rushArrivalSeen = null;
            return true;
        }

        rushArrivalSeen ??= now;
        if (now - rushArrivalSeen.Value >= RushConfirmation)
            StartRushStage(rushStage + 1);
        return true;
    }

    private void ObserveRushCard(BossId[]? sequence, TimeSpan now)
    {
        lastFightOptions = now;
        inFightOptions = enteringUntil is null;
        if (Area == NavigationArea.Menu && !returnedToCard)
            SetNavigation(NavigationArea.Menu, now);

        rush = sequence;
        rushCardSeen = now;
        visibleCard = null;
        pendingCustomBoss = null;
        Boss = null;
        battle.Reset();
    }

    private static bool IsRushArrival(BossId boss, Func<BossId, Cue, bool> sees)
    {
        // Flowery opens in a scrolling arena without the party HUD.
        if (boss == BossId.Flowery)
            return sees(boss, Cue.RushArrival) || sees(boss, Cue.CombatId) || sees(boss, Cue.Start);
        if (!sees(BossId.Knight, Cue.ArenaHud))
            return false;
        // The rails identify Spamton even while the sprite is moving or flashing.
        if (boss == BossId.Spamton)
            return sees(boss, Cue.ArenaProof);
        return HasArenaIdentity(boss, sees);
    }

    private void StartRushStage(int stage)
    {
        rushStage = stage;
        Boss = rush![stage];
        battle.Reset();
        battle.AttachToFight(false);
        ResetPinkCurtains();
        rushArrivalSeen = kaizoGoneSince = null;
        nextRushStageCheck = TimeSpan.Zero;
        kaizoCleared = false;
        RushStageStarted = true;
        Area = NavigationArea.None;
        enteringUntil = leaveUntil = null;
        navigationHudSince = null;
        inFightOptions = confirmedFightCard = returnedToCard = false;
        visibleCard = pendingCustomBoss = null;
    }
}
