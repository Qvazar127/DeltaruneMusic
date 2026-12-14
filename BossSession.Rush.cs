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
    private TimeSpan nextRecovery;
    private TimeSpan? soloSince, recoverySince;
    public string? RushName => rush == null ? null : ReferenceEquals(rush, KnightRush) ? "Knight Rush" : "Boss Rush";
    public int RushStep => rushStage + 1;
    public int RushLength => rush?.Length ?? 0;
    private bool recoverKnight = true, recoverBoss = true;
    private bool watchesBossRush = true;
    private bool watchesKnightRush = true;

    public bool RushStageStarted { get; private set; }
    public BossId? NextRushBoss => rush is not null && rushStage + 1 < rush.Length ? rush[rushStage + 1] : null;

    private void ClearRush()
    {
        nextRecovery = TimeSpan.Zero;
        soloSince = recoverySince = null;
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
                Due(now, ref nextRushCardCheck, NormalRate))
            {
                if ((watchesBossRush || Area == NavigationArea.Menu) && sees(BossId.Sans, Cue.BossRushCard))
                    ObserveRushCard(watchesBossRush ? BossRush : null, now);
                else if ((watchesKnightRush || Area == NavigationArea.Menu) && sees(BossId.Sans, Cue.KnightRushCard))
                    ObserveRushCard(watchesKnightRush ? KnightRush : null, now);
                else if (rush is not null && (now - rushCardSeen > RushCardGrace ||
                         sees(BossId.Sans, Cue.FightList)))
                    ClearRush();
            }

            if (rush is null)
                return RecoverRush(now, sees);
            if (IsInFight && Boss == rush[0])
            {
                // Ordinary recognition won the first frame. Keep that audio position.
                rushStage = 0;
                soloSince = recoverySince = null;
                return true;
            }
            if (!IsRushArrival(rush[0], sees) &&
                !(rush[0] == BossId.Jevil && sees(BossId.Knight, Cue.ArenaHud) && sees(BossId.Jevil, Cue.Start)))
                return false;

            StartRushStage(0);
            return true;
        }

        if (!sees(BossId.Knight, Cue.ArenaHud) &&
            (sees(BossId.Sans, ReferenceEquals(rush, BossRush) ? Cue.BossRushResult : Cue.KnightRushResult) ||
             sees(BossId.Sans, Cue.CommonDefeat) ||
             checkNavigation && (sees(BossId.Sans, Cue.FightList) || sees(BossId.Sans, Cue.Lobby) ||
             sees(BossId.Sans, Cue.BossRushCard) || sees(BossId.Sans, Cue.KnightRushCard))))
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
                if (sees(current, Cue.FinalImpact) || IsRushArrival(current, sees))
                    kaizoGoneSince = null;
                else
                    kaizoGoneSince ??= now;
                kaizoCleared = kaizoGoneSince is { } gone && now - gone >= RushConfirmation;
                if (!kaizoCleared)
                    return true;
            }
        }
        // Only the scrolling intro sample has a lower cadence. Never delay the sprite or start cue.
        bool arrived = next == BossId.Flowery
            ? (Due(now, ref nextRushStageCheck, NormalRate) && sees(next, Cue.RushArrival)) ||
                sees(next, Cue.CombatId) || sees(next, Cue.Start)
            : IsRushArrival(next, sees);
        if (current == BossId.Knight && next == BossId.WeirdKnight && !arrived)
        {
            // During a skip neither the line nor the animated sprite is reliable.
            // The party HUD turns into a centered KRIS panel in Weird Route.
            if (sees(BossId.WeirdKnight, Cue.ArenaProof) && !sees(BossId.Knight, Cue.ArenaProof))
                soloSince ??= now;
            else
                soloSince = null;
            if (soloSince is { } since && now - since >= TimeSpan.FromMilliseconds(100))
            {
                StartRushStage(rushStage + 1);
                return true;
            }
        }
        if (!arrived)
        {
            rushArrivalSeen = null;
            return true;
        }

        rushArrivalSeen ??= now;
        if (now - rushArrivalSeen.Value >= RushConfirmation)
            StartRushStage(rushStage + 1);
        return true;
    }

    // If the rush card was missed, only infer the first handoff from two
    // distinct, consecutive arenas. Never scan all bosses inside a fight.
    private bool RecoverRush(TimeSpan now, Func<BossId, Cue, bool> sees)
    {
        if (!IsInFight || Boss is not (BossId.Knight or BossId.Jevil) || leaveUntil != null)
        {
            recoverySince = null;
            return false;
        }
        bool knight = Boss == BossId.Knight;
        var sequence = knight ? KnightRush : BossRush;
        if (!(knight ? recoverKnight : recoverBoss) || now < nextRecovery) return false;
        nextRecovery = now + TimeSpan.FromMilliseconds(150);
        bool changed = knight
            ? sees(BossId.WeirdKnight, Cue.ArenaProof) && !sees(BossId.Knight, Cue.ArenaProof)
            : sees(BossId.King, Cue.KingSpade);
        if (!changed || !sees(BossId.Knight, Cue.ArenaHud))
        {
            recoverySince = null;
            return false;
        }
        if (recoverySince is not { } previous || now - previous > TimeSpan.FromMilliseconds(500))
        {
            recoverySince = now;
            return false;
        }
        rush = sequence;
        StartRushStage(1);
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
        // Within Knight Rush the party panel returns after solo KRIS. The player
        // can replace the entire Kaizo backdrop. Prefer the small SUSIE panel
        // plus the sprite, keeping the stock arena as a fallback for hidden panels.
        if (IsKaizo(boss))
        {
            if (sees(BossId.WeirdKnight, Cue.ArenaProof)) return false;
            return (sees(BossId.Knight, Cue.ArenaProof) || sees(boss, Cue.ArenaProof)) &&
                sees(boss, Cue.CombatId);
        }
        if (boss == BossId.King && sees(boss, Cue.KingSpade))
            return true;
        if (boss == BossId.WeirdKnight && sees(boss, Cue.ArenaProof) && sees(boss, Cue.Start))
            return true;
        // The rails identify Spamton even while the sprite is moving or flashing.
        if (boss == BossId.Spamton)
            return sees(boss, Cue.ArenaProof);
        return HasArenaIdentity(boss, sees);
    }

    private void StartRushStage(int stage)
    {
        soloSince = recoverySince = null;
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
