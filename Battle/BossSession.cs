namespace DeltaruneMusic;

internal sealed partial class BossSession
{
    private ScanMode mode = ScanMode.Balanced;
    public ScanMode Mode
    {
        get => mode;
        set
        {
            if (mode == value) return;
            mode = value;
            nextCardCheck = nextNavigationCheck = nextArenaCheck = nextRushCardCheck = nextRushStageCheck =
                nextAction = nextModifier = nextExit = nextPrompt = nextDetail = nextArenaDetail = TimeSpan.Zero;
        }
    }

    public int MaxRate => Mode == ScanMode.Economy ? 30 : 60;
    public int NormalRate => Mode switch { ScanMode.Economy => 15, ScanMode.Fast => 60, _ => 30 };
    private int DetailRate => Mode switch { ScanMode.Economy => 15, ScanMode.Fast => 60, _ => 20 };
    private int SlowRate => Mode == ScanMode.Fast ? 60 : 15;
    public int CaptureRate => HasWatchedBosses ? MaxRate : NormalRate;
    private TimeSpan nextAction, nextModifier, nextExit, nextPrompt, nextDetail, nextArenaDetail;
    private bool ordinary, precheckDetails;

    // Advance from the previous deadline so a few microseconds of jitter don't halve the rate.
    // At the mode maximum inspect every fresh frame. Never queue catch-up work.
    private bool Due(TimeSpan now, ref TimeSpan next, int hz)
    {
        if (hz >= MaxRate) return true;
        if (now + TimeSpan.FromMilliseconds(1) < next) return false;
        var period = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / hz);
        next = next == TimeSpan.Zero || next + period <= now ? now + period : next + period;
        return true;
    }
    private static readonly TimeSpan CustomSelectionGrace = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan LeaveWindow = TimeSpan.FromMilliseconds(1450);
    private static readonly TimeSpan ReturnWindow = TimeSpan.FromMilliseconds(1750);
    private static readonly TimeSpan FightEntryWindow = TimeSpan.FromMilliseconds(1400);
    private static readonly TimeSpan NavigationGrace = TimeSpan.FromMilliseconds(2250);
    private static readonly TimeSpan UnidentifiedArenaConfirm = TimeSpan.FromMilliseconds(200);
    // Longer and route-specific names are checked before their base variants.
    private static readonly BossId[] DetectionOrder =
    [
        BossId.KaizoSideB, BossId.KaizoKnight, BossId.WeirdKnight, BossId.WeirdSpamton,
        BossId.King, BossId.Tenna, BossId.Gerson, BossId.Titan, BossId.Pink, BossId.Flowery,
        BossId.Toriel, BossId.Papyrus, BossId.UndyneClassic, BossId.Muffet, BossId.Mettaton, BossId.Asgore, BossId.Asriel,
        BossId.Jevil, BossId.Spamton, BossId.Queen, BossId.Eram, BossId.Knight, BossId.Undyne, BossId.Sans
    ];
    private static readonly BossId[] ArenaCandidates =
    [
        BossId.King, BossId.Tenna, BossId.Gerson, BossId.Titan, BossId.Pink, BossId.Flowery,
        BossId.Jevil, BossId.WeirdSpamton, BossId.Spamton, BossId.Queen, BossId.WeirdKnight, BossId.Knight
    ];
    private static readonly BossId[] UndertaleCandidates =
    [
        BossId.Asgore, BossId.Asriel, BossId.UndyneClassic, BossId.Mettaton,
        BossId.Muffet, BossId.Papyrus, BossId.Toriel
    ];
    private readonly Battle battle = new();
    private BossId[] watchedArenaCandidates = ArenaCandidates;
    private BossId[] watchedUndertaleCandidates = UndertaleCandidates;
    private BossId[] watchedCards = DetectionOrder;
    private HashSet<BossId>? watchedBosses;
    private HashSet<NavigationArea>? watchedAreas;
    private Func<BossId, Cue, bool>? match;
    private readonly Func<Cue, bool> matchActive;
    private BossId? visibleCard;
    private TimeSpan nextCardCheck;
    private TimeSpan nextArenaCheck;
    private Dictionary<BossId, int[]> customProfiles = [];
    private int customPhase;
    private BossId? pendingCustomBoss;
    private TimeSpan customCardUntil;
    private TimeSpan navigationUntil;
    private Cue? stableMenu;
    private TimeSpan? navigationHudSince;
    private bool keepAsrielTrack;
    private TimeSpan nextNavigationCheck;
    private TimeSpan? leaveUntil;
    private TimeSpan? returningUntil;
    private TimeSpan? enteringUntil;
    private TimeSpan lastFightOptions;
    private bool onCarousel;
    private bool inFightOptions;
    private bool confirmedFightCard;
    private bool returnedToCard;
    private TimeSpan observationTime;
    private static readonly TimeSpan AsrielIntroGrace = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan AsrielFlashGrace = TimeSpan.FromSeconds(5);

    public BossId? Boss { get; private set; }
    public NavigationArea Area { get; private set; }
    public bool FightEntryStarted { get; private set; }
    public bool AsrielFinalePending => Boss == BossId.Asriel && State == BattleState.Intermediate &&
        !KeepAsrielTrack && (asrielIntroUntil is not null || asrielWhiteUntil is not null);
    public BossId? PreparedCardBoss => State == BattleState.Selected && inFightOptions ? Boss : null;
    public bool HasPlaybackTargets => HasWatchedBosses || watchedAreas is null or { Count: > 0 };
    public BattleState State => battle.State;
    public MusicPhase Phase => State switch
    {
        BattleState.Finale => MusicPhase.Two,
        BattleState.Intermediate => MusicPhase.TwoAndHalf,
        BattleState.LastPhase => MusicPhase.Three,
        _ => (MusicPhase)customPhase
    };

    public void SetCustomProfiles(Dictionary<BossId, int[]> profiles) => customProfiles = profiles;

    public void SetPlaybackTargets(HashSet<BossId> bosses, HashSet<NavigationArea> areas)
    {
        watchedBosses = bosses;
        watchedAreas = areas;
        watchedArenaCandidates = ArenaCandidates.Where(WatchesBoss).ToArray();
        watchedUndertaleCandidates = UndertaleCandidates.Where(WatchesBoss).ToArray();
        watchedCards = DetectionOrder.Where(WatchesBoss).ToArray();
        recoverKnight = KnightRush.Skip(1).Any(WatchesBoss);
        recoverBoss = BossRush.Skip(1).Any(WatchesBoss);
        watchesBossRush = BossRush.Any(WatchesBoss);
        watchesKnightRush = KnightRush.Any(WatchesBoss);
        if (rushStage < 0 && Boss is { } boss && !WatchesBoss(boss) ||
            ReferenceEquals(rush, BossRush) && !watchesBossRush ||
            ReferenceEquals(rush, KnightRush) && !watchesKnightRush)
            Reset();
        if (!WatchesArea(Area))
            Area = NavigationArea.None;
    }

    private bool HasWatchedBosses => watchedBosses is null or { Count: > 0 };
    private bool WatchesBoss(BossId boss) => watchedBosses?.Contains(boss) ?? true;
    private bool WatchesArea(NavigationArea area) => watchedAreas?.Contains(area) ?? true;
    private bool ChecksArea(NavigationArea area) => WatchesArea(area) || Area != NavigationArea.None;
    private bool WatchesKaizo => WatchesBoss(BossId.KaizoKnight) || WatchesBoss(BossId.KaizoSideB);
    public bool KeepAsrielTrack
    {
        get => keepAsrielTrack;
        set
        {
            keepAsrielTrack = value;
            if (value && Boss == BossId.Asriel)
                battle.ResumeAsrielTrack();
        }
    }
    private bool pauseAfterPapyrusBones = true;
    public bool PauseAfterPapyrusBones
    {
        get => pauseAfterPapyrusBones;
        set
        {
            pauseAfterPapyrusBones = value;
            if (!value && Boss == BossId.Papyrus)
                battle.CancelPendingBonePause();
        }
    }

    public BossSession() => matchActive = Sees;

    public void Reset()
    {
        ClearRush();
        ResetAsrielFlash();
        RushStageStarted = false;
        battle.Reset();
        Boss = null;
        visibleCard = null;
        nextCardCheck = TimeSpan.Zero;
        nextArenaCheck = TimeSpan.Zero;
        nextNavigationCheck = nextAction = nextModifier = nextExit = nextPrompt = nextDetail = nextArenaDetail = TimeSpan.Zero;
        leaveUntil = returningUntil = enteringUntil = null;
        Area = NavigationArea.None;
        stableMenu = null;
        onCarousel = false;
        weirdOpeningUntil = TimeSpan.Zero;
        FightEntryStarted = false;
        navigationHudSince = null;
        pendingCustomBoss = null;
        inFightOptions = confirmedFightCard = returnedToCard = false;
        ResetPinkCurtains();
        customPhase = 0;
    }

    public void AdvanceTime(TimeSpan now)
    {
        FightEntryStarted = RushStageStarted = false;
        battle.AdvanceTime(now, visibleCard is not null);
    }

    public void Observe(TimeSpan now, Func<BossId, Cue, bool> sees)
    {
        FightEntryStarted = RushStageStarted = false;
        if (!HasPlaybackTargets)
            return;
        observationTime = now;
        bool checkNavigation = Due(now, ref nextNavigationCheck, NormalRate);
        ordinary = Due(now, ref nextAction, NormalRate);
        // While a static menu is confirmed, avoid scanning every boss. A missed
        // confirmation falls through to normal detection on this same frame.
        if (stableMenu is { } menu)
        {
            if (State == BattleState.Waiting && Area != NavigationArea.None &&
                rush is null && pendingCustomBoss is null && !inFightOptions && !returnedToCard)
            {
                if (!checkNavigation || menu == Cue.ModifierEditor && !Due(now, ref nextModifier, SlowRate))
                    return;
                if (sees(BossId.Sans, menu) && (menu != Cue.Shop || sees(BossId.Sans, Cue.ShopControls)))
                {
                    SetNavigation(Area, now);
                    return;
                }
            }
            stableMenu = null;
        }

        if (IsInFight && ObserveExit(now, sees, Due(now, ref nextPrompt, SlowRate)))
            return;

        if (ordinary && inFightOptions && Area == NavigationArea.Menu && !returnedToCard &&
            now - lastFightOptions <= FightEntryWindow && sees(BossId.Sans, Cue.FightEntryMosaic))
        {
            // The modifier editor slides over the same border that the battle tiles cut.
            if (!IsInFight && ObserveModifierEditor(now, sees))
                return;

            FightEntryStarted = true;
            Area = NavigationArea.None;
            enteringUntil = now + FightEntryWindow;
            visibleCard = null;
            inFightOptions = false;
        }

        if (returningUntil is { } returning && now < returning)
        {
            if (checkNavigation)
                ObserveNavigation(now, sees);
            return;
        }
        returningUntil = null;

        if ((rush != null || !(now < enteringUntil)) && ObserveRush(now, sees, checkNavigation))
            return;

        if (ObserveSelection(now, sees, checkNavigation))
            return;

        if (HasWatchedBosses && !(now < enteringUntil) &&
            State is (BattleState.Waiting or BattleState.Selected or BattleState.Retry) &&
            Due(now, ref nextCardCheck, NormalRate))
        {
            visibleCard = null;
            if (!HasBattleHud(sees))
            {
                precheckDetails = Due(now, ref nextDetail, DetailRate);
                visibleCard = FindCard(sees);
                if (visibleCard is not null)
                    pendingCustomBoss = null;
                else
                    ObserveCustomCards(now, sees);
            }

            if (visibleCard is { } selected && selected != Boss)
            {
                battle.Reset();
                Boss = WatchesBoss(selected) ? selected : null;
            }
        }

        var previousState = State;
        match = sees;
        try
        {
            var profile = Boss ?? BossId.Sans;
            battle.Observe(now, matchActive, allowRetry: true, simple: profile != BossId.Sans, probeLight: ordinary || profile != BossId.WeirdSpamton,
                selectionGrace: customProfiles.ContainsKey(profile) ? CustomSelectionGrace : null);
            if (State == BattleState.Waiting)
                Boss = null;
            else
                Boss = profile;
        }
        finally { match = null; }

        if (State == BattleState.Retry ||
            State == BattleState.Waiting && previousState is not (BattleState.Waiting or BattleState.Selected))
            returnedToCard = true;

        if (State is BattleState.Waiting or BattleState.Selected or BattleState.Retry ||
            Boss is not { } active || !customProfiles.TryGetValue(active, out var phases))
        {
            customPhase = 0;
        }
        else if (previousState is (BattleState.Playing or BattleState.FadingBattle) &&
                 State is (BattleState.Playing or BattleState.FadingBattle) &&
                 customPhase + 1 < phases.Length && sees(active, CustomCue.Start(phases[customPhase + 1])))
        {
            customPhase++;
            battle.AttachToFight(false);
        }

        if (HasWatchedBosses && visibleCard is null && State is (BattleState.Waiting or BattleState.Selected) &&
            Due(now, ref nextArenaCheck, Boss is null ? NormalRate : MaxRate))
        {
            precheckDetails = Due(now, ref nextArenaDetail, DetailRate);
            if (FindArenaBoss(sees) is { } boss && !sees(boss, Cue.Defeat) && !sees(boss, Cue.End))
            {
                Boss = boss;
                battle.AttachToFight(Bosses.UsesFinalImpact(boss) && sees(boss, Cue.FinalHit),
                    boss == BossId.Asriel ? IdentifyAsrielPhase(sees) : BattleState.Playing);
            }
        }

        if (ordinary && !IsInFight && visibleCard is null && pendingCustomBoss is { } customBoss)
        {
            if (now > customCardUntil || !WatchesBoss(customBoss) || !customProfiles.TryGetValue(customBoss, out var customPhases))
                pendingCustomBoss = null;
            else if (sees(customBoss, CustomCue.Start(customPhases[0])) &&
                     !sees(customBoss, Cue.Defeat) && !sees(customBoss, Cue.End))
            {
                Boss = customBoss;
                battle.Reset();
                battle.AttachToFight(false);
            }
        }

        // The entrance uncovers the same TP tiles that the victory covers.
        // Ignore only this inferred result cue while the opening finishes.
        if (Boss == BossId.WeirdKnight && State == BattleState.Playing && previousState != BattleState.Playing)
            weirdOpeningUntil = now + TimeSpan.FromMilliseconds(650);

        if (IsInFight)
        {
            Area = NavigationArea.None;
            enteringUntil = null;
            navigationHudSince = null;
            inFightOptions = confirmedFightCard = returnedToCard = false;
            pendingCustomBoss = null;
        }
        if (Boss != BossId.Pink || State is BattleState.Waiting or BattleState.Selected or BattleState.Retry)
            ResetPinkCurtains();
        if (Boss != BossId.Asriel || State != BattleState.Intermediate)
            ResetAsrielFlash();
        if (checkNavigation && (HasWatchedBosses || watchedAreas is null or { Count: > 0 }))
            ObserveNavigation(now, sees);
    }

    private bool IsInFight => State is not (BattleState.Waiting or BattleState.Selected or BattleState.Retry);

    private static bool HasBattleHud(Func<BossId, Cue, bool> sees) =>
        sees(BossId.Sans, Cue.UndertaleHud) || sees(BossId.Knight, Cue.ArenaHud);

    private bool Sees(Cue cue)
    {
        var profile = Boss ?? BossId.Sans;
        if (rushStage >= 0 && cue is (Cue.End or Cue.Defeat or Cue.Menu))
            return false;
        if (!WatchesBoss(profile) &&
            !(rushStage >= 0 && profile == BossId.KaizoKnight && cue is (Cue.FinalHit or Cue.FinalImpact)))
            return false;
        if (!ordinary && (cue == Cue.Menu ||
            profile == BossId.Sans && cue == Cue.FirstTurn && State == BattleState.Intro ||
            profile == BossId.Titan && cue == Cue.FinaleStart ||
            profile == BossId.Spamton && cue == Cue.FinaleStop ||
            profile == BossId.WeirdKnight && cue == Cue.MusicStop ||
            cue is (Cue.Start or Cue.End or Cue.Defeat) && customProfiles.ContainsKey(profile)))
            return false;
        return cue switch
        {
            Cue.Boss => visibleCard == profile,
            Cue.Start when customProfiles.TryGetValue(profile, out var phases) =>
                match!(profile, CustomCue.Start(phases[0])),
            Cue.BattleFade when customProfiles.TryGetValue(profile, out var custom) =>
                match!(profile, CustomCue.Fade(custom[customPhase])),
            Cue.IntermediateStart or Cue.LastPhaseStart when profile != BossId.Asriel => false,
            Cue.LastPhaseStart => ShouldStartAsrielLastPhase(),
            // A Lost Soul sprite can match the ASRIEL title while the battle controls are visible.
            Cue.End when profile == BossId.Asriel =>
                match!(profile, cue) && !match(BossId.Sans, Cue.UndertaleHud),
            Cue.FinalImpact when profile == BossId.Toriel =>
                match!(profile, Cue.TorielFace) || match(profile, cue),
            Cue.PapyrusBones when profile != BossId.Papyrus || !PauseAfterPapyrusBones => false,
            Cue.BattleResume when profile != BossId.Papyrus => false,
            Cue.BattleResume =>
                !PauseAfterPapyrusBones || match!(profile, Cue.PlayerControls) || match(profile, cue),
            // During a confirmed transition the first visible battle UI
            // is enough even when the first line has already been skipped.
            Cue.Start when CanStartFromSetup(profile) &&
                (match!(BossId.Sans, Cue.OpeningHud) || match(BossId.Knight, Cue.ArenaHud)) => true,
            Cue.Start when profile == BossId.UndyneClassic =>
                match!(profile, Cue.PlayerControls) && match(profile, Cue.CombatId),
            Cue.Start when profile is BossId.WeirdKnight or BossId.Knight || IsKaizo(profile) =>
                IsKnightStart(profile),
            Cue.BattleFade when profile == BossId.Titan =>
                match!(profile, Cue.CustomBattleFade) ||
                (match(profile, Cue.TitanImpactWing) && match(profile, cue)),
            Cue.BattleFade when profile == BossId.Pink =>
                ShouldClosePinkCurtain(),
            Cue.BattleFade when profile == BossId.Asriel && KeepAsrielTrack => false,
            Cue.FinaleStart when profile == BossId.WeirdSpamton =>
                State == BattleState.FadingBattle && (match!(profile, Cue.WeirdAura) || match(profile, cue)),
            Cue.BattleBright or Cue.BattleDim or Cue.WeirdBlackout when profile != BossId.WeirdSpamton => false,
            Cue.MusicStop when profile == BossId.Eram =>
                match!(profile, Cue.EramBlackout) || match(profile, cue),
            Cue.MusicStop when profile == BossId.WeirdKnight =>
                IsWeirdKnightEnding(),
            Cue.FinaleStop when profile == BossId.Spamton =>
                match!(profile, Cue.SpamtonBlackout) || match(profile, cue),
            _ => match!(profile, cue)
        };
    }
}
