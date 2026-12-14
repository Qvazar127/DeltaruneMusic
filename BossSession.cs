namespace DeltaruneMusic;

internal enum BossId { Sans, Undyne, Knight, KaizoKnight, KaizoSideB, WeirdKnight, Jevil, Spamton, WeirdSpamton, Queen, Eram, King, Tenna, Gerson, Titan, Pink, Flowery, Toriel, Papyrus, UndyneClassic, Muffet, Mettaton, Asgore, Asriel }

internal enum MusicPhase { One, Two, TwoAndHalf, Three }

internal static class Bosses
{
    public static IReadOnlyList<BossId> DisplayOrder { get; } =
        Array.AsReadOnly(Enum.GetValues<BossId>()
            .OrderBy(boss => boss is BossId.Sans or BossId.Undyne || IsUndertaleBoss(boss)).ToArray());

    public static bool HasFinaleTrack(BossId boss) => boss is BossId.Spamton or BossId.WeirdSpamton or BossId.Titan or BossId.Asriel;

    public static int PhaseCount(BossId boss) => boss == BossId.Asriel ? 4 : HasFinaleTrack(boss) ? 2 : 1;

    public static bool IsUndertaleBoss(BossId boss) => boss is
        BossId.Toriel or BossId.Papyrus or BossId.UndyneClassic or BossId.Muffet or
        BossId.Mettaton or BossId.Asgore or BossId.Asriel;

    public static bool FadesBattleTrack(BossId boss) =>
        boss is BossId.WeirdSpamton or BossId.Titan or BossId.Pink or BossId.Flowery or BossId.Papyrus or BossId.Asriel;

    public static bool FadesFinaleTrack(BossId boss) => boss is BossId.WeirdSpamton or BossId.Titan;

    public static TimeSpan FadeDuration(BossId boss, BattleState state) => (boss, state) switch
    {
        (BossId.Titan, BattleState.FadingFinale) => TimeSpan.FromMilliseconds(300),
        (BossId.Flowery, BattleState.FadingBattle) => TimeSpan.FromMilliseconds(200),
        _ => TimeSpan.FromMilliseconds(500)
    };

    public static bool UsesFinalImpact(BossId boss) =>
        boss is BossId.Knight or BossId.KaizoKnight or BossId.KaizoSideB or BossId.WeirdKnight or BossId.Toriel;

    public static string Name(BossId boss, bool english = false) => english ? boss switch
    {
        BossId.Undyne => "Undyne the Undying",
        BossId.UndyneClassic => "Undyne",
        BossId.Knight => "The Roaring Knight",
        BossId.KaizoKnight => "Kaizo Knight · Side A",
        BossId.KaizoSideB => "Kaizo Knight · Side B",
        BossId.WeirdKnight => "Knight · Weird Route",
        BossId.Spamton => "Spamton NEO",
        BossId.WeirdSpamton => "Spamton NEO · Weird Route",
        BossId.Mettaton => "Mettaton EX",
        BossId.Asgore => "Asgore",
        BossId.Asriel => "Asriel Dreemurr",
        _ => boss.ToString()
    } : boss switch
    {
        BossId.Sans => "Санс",
        BossId.Undyne => "Бессмертная Андайн",
        BossId.Knight => "Рокочущий Рыцарь",
        BossId.KaizoKnight => "Кайзо Рыцарь · Side A",
        BossId.KaizoSideB => "Кайзо Рыцарь · Side B",
        BossId.WeirdKnight => "Рыцарь · Weird Route",
        BossId.Jevil => "Джевил",
        BossId.Spamton => "Спамтон NEO",
        BossId.WeirdSpamton => "Спамтон NEO · Weird Route",
        BossId.Queen => "Королева",
        BossId.Eram => "Ерам",
        BossId.King => "Король Хаоса",
        BossId.Tenna => "Ант Тенна",
        BossId.Gerson => "Герсон",
        BossId.Titan => "Титан",
        BossId.Pink => "Розовая",
        BossId.Flowery => "Флауэри",
        BossId.Toriel => "Ториэль",
        BossId.Papyrus => "Папирус",
        BossId.UndyneClassic => "Андайн",
        BossId.Muffet => "Маффет",
        BossId.Mettaton => "Меттатон EX",
        BossId.Asgore => "Азгор",
        BossId.Asriel => "Азриэль Дримурр",
        _ => throw new ArgumentOutOfRangeException(nameof(boss))
    };
}

internal enum ScanMode { Economy, Balanced, Fast }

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
    private static readonly TimeSpan PinkConfirmationWindow = TimeSpan.FromSeconds(3);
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
    private TimeSpan weirdOpeningUntil;
    private bool inFightOptions;
    private bool confirmedFightCard;
    private bool returnedToCard;
    private int confirmedCurtains;
    private TimeSpan nextPinkProbe;
    private TimeSpan nextPinkResetCheck;
    private TimeSpan? pendingCurtain;
    private TimeSpan observationTime;
    private static readonly TimeSpan AsrielIntroGrace = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan AsrielFlashGrace = TimeSpan.FromSeconds(5);
    private TimeSpan? asrielIntroUntil;
    private TimeSpan? asrielWhiteUntil, asrielDimSince, asrielTargetUntil;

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

    // The list contains several readable neighbours. Only a setup card can
    // commit a normal boss. Side A/B and custom profiles also use list cues.
    private bool ObserveSelection(TimeSpan now, Func<BossId, Cue, bool> sees, bool checkNavigation)
    {
        if (IsInFight || rush != null || now < enteringUntil ||
            (!HasWatchedBosses && !ChecksArea(NavigationArea.Menu)))
            return false;
        if (!checkNavigation)
            return onCarousel || inFightOptions && now - lastFightOptions < TimeSpan.FromMilliseconds(60);

        onCarousel = false;
        if (sees(BossId.Sans, Cue.FightList))
        {
            var variant = WatchesKaizo ? FindKaizoTitle(sees, Cue.SelectedTitle) : null;
            EnterNavigation(NavigationArea.Menu, now);
            onCarousel = true;
            if (variant is { } knight && WatchesBoss(knight))
            {
                Boss = visibleCard = knight;
                battle.Select(now);
            }
            else if (customProfiles.Count > 0)
                ObserveCustomCards(now, sees);
            return true;
        }

        if (!sees(BossId.Sans, Cue.FightMusicPanel))
            return false;

        // A setup screen can slide vertically. Search the common title strip
        // first, then use the old patterns for other bosses and custom cards.
        BossId? card = null;
        if (HasWatchedBosses)
        {
            card = WatchesKaizo ? FindKaizoTitle(sees, Cue.CardTitle) : null;
            if (card is null)
            {
                foreach (var id in SetupTitles)
                {
                    if (!WatchesBoss(id) || !sees(id, Cue.CardTitle))
                        continue;
                    // Coarse titles can confuse LANCER/QUEEN and ASGORE/GERSON. Require the
                    // more detailed name template before allowing a generic HUD start.
                    if (id is BossId.Queen or BossId.Gerson && !sees(id, Cue.Boss))
                        continue;
                    // PINK and SANS can both match the coarse KING title.
                    // Require the King's portrait even when Pink has no track.
                    if (id == BossId.King && (!sees(id, Cue.CardArt) || sees(BossId.Sans, Cue.Boss)))
                        continue;
                    if (id == BossId.WeirdSpamton && !sees(id, Cue.SpamtonPortrait))
                        continue;
                    if (id == BossId.WeirdKnight && (sees(BossId.WeirdSpamton, Cue.SpamtonPortrait) || !sees(id, Cue.CardArt)))
                        continue;
                    card = id;
                    break;
                }
            }
            if (card is null && confirmedFightCard && Boss is { } current && sees(current, Cue.Boss) &&
                (current != BossId.King || sees(current, Cue.CardArt)))
                card = current;
            if (card is null)
            {
                precheckDetails = true;
                card = FindCard(sees);
            }
            if (card is null)
                ObserveCustomCards(now, sees);
            else
                pendingCustomBoss = null;
        }

        if (card is { } detected)
        {
            if (Boss != detected)
                battle.Reset();
            Boss = visibleCard = WatchesBoss(detected) ? detected : null;
            confirmedFightCard = true;
            if (Boss != null)
                battle.Select(now);
        }

        inFightOptions = true;
        lastFightOptions = now;
        if (!returnedToCard)
            SetNavigation(NavigationArea.Menu, now);
        return true;
    }

    private static readonly BossId[] SetupTitles =
    [
        BossId.WeirdSpamton, BossId.WeirdKnight, BossId.King, BossId.Queen,
        BossId.Spamton, BossId.Gerson, BossId.Titan
    ];

    private bool IsInFight => State is not (BattleState.Waiting or BattleState.Selected or BattleState.Retry);

    private static bool HasBattleHud(Func<BossId, Cue, bool> sees) =>
        sees(BossId.Sans, Cue.UndertaleHud) || sees(BossId.Knight, Cue.ArenaHud);

    private bool ObserveExit(TimeSpan now, Func<BossId, Cue, bool> sees, bool checkNavigation)
    {
        if (checkNavigation && sees(BossId.Sans, Cue.LeavePrompt))
            leaveUntil = now + LeaveWindow;
        if (leaveUntil is not { } until || now > until)
        {
            leaveUntil = null;
            return false;
        }
        if (!Due(now, ref nextExit, NormalRate) || !(sees(BossId.Sans, Cue.ExitMosaic) || sees(BossId.Sans, Cue.ExitBlackout)) ||
            sees(BossId.Sans, Cue.LeavePrompt))
            return false;

        ReturnFromFight(now, mosaic: true);
        return true;
    }

    private void ObserveNavigation(TimeSpan now, Func<BossId, Cue, bool> sees)
    {
        if (enteringUntil is { } entering && now < entering)
            return;
        enteringUntil = null;
        if (IsInFight && leaveUntil is null)
            return;
        bool hasHud = HasBattleHud(sees);

        if (!hasHud && (HasWatchedBosses || ChecksArea(NavigationArea.Menu)) &&
            (sees(BossId.Sans, Cue.FightOptions) && sees(BossId.Sans, Cue.FightSetup) ||
             sees(BossId.Sans, Cue.FightMusicPanel)))
        {
            if (IsInFight)
                ReturnFromFight(now, mosaic: false);

            returningUntil = null;
            navigationHudSince = null;
            if (!returnedToCard && WatchesArea(NavigationArea.Menu))
                SetNavigation(NavigationArea.Menu, now);
            else
                Area = NavigationArea.None;
            if (!confirmedFightCard)
            {
                var detected = WatchesKaizo ? FindKaizoTitle(sees, Cue.CardTitle) : null;
                if (detected is null && (Boss is not { } known || !IsKaizo(known)))
                    detected = FindCard(sees);
                confirmedFightCard = detected is not null;
                visibleCard = detected ?? Boss;
            }
            inFightOptions = true;
            lastFightOptions = now;
            if ((visibleCard ?? Boss) is { } selected)
            {
                if (Boss != selected)
                    battle.Reset();
                Boss = WatchesBoss(selected) ? selected : null;
                if (Boss is not null)
                    battle.Select(now);
            }
            return;
        }

        if (IsInFight)
            return;
        if (ChecksArea(NavigationArea.Party) && sees(BossId.Sans, Cue.Party))
            EnterNavigation(NavigationArea.Party, now);
        else if (ChecksArea(NavigationArea.Shop) && sees(BossId.Sans, Cue.Shop) && sees(BossId.Sans, Cue.ShopControls))
            EnterNavigation(NavigationArea.Shop, now);
        else if (ChecksArea(NavigationArea.Menu) && sees(BossId.Sans, Cue.Lobby))
        {
            EnterNavigation(NavigationArea.Menu, now);
            stableMenu = Cue.Lobby;
        }
        else if (ChecksArea(NavigationArea.Menu) && sees(BossId.Sans, Cue.FightList))
        {
            // On the carousel the normal card pass may have just selected another boss.
            inFightOptions = confirmedFightCard = returnedToCard = false;
            returningUntil = null;
            SetNavigation(NavigationArea.Menu, now);
        }
        else if (!hasHud && !returnedToCard && ChecksArea(NavigationArea.Menu) && visibleCard is not null)
            SetNavigation(NavigationArea.Menu, now);
        else if (!hasHud && Due(now, ref nextModifier, SlowRate) && ObserveModifierEditor(now, sees))
            return;
        else if (returningUntil is null)
        {
            if (hasHud)
            {
                navigationHudSince ??= now;
                if (now - navigationHudSince >= UnidentifiedArenaConfirm)
                {
                    Area = NavigationArea.None;
                    returnedToCard = true;
                    return;
                }
            }
            else
                navigationHudSince = null;

            if (now >= navigationUntil)
                Area = NavigationArea.None;
        }
    }

    private bool ObserveModifierEditor(TimeSpan now, Func<BossId, Cue, bool> sees)
    {
        if (!WatchesArea(NavigationArea.Menu) || !sees(BossId.Sans, Cue.ModifierEditor))
            return false;

        inFightOptions = confirmedFightCard = false;
        if (!returnedToCard)
        {
            SetNavigation(NavigationArea.Menu, now);
            stableMenu = Cue.ModifierEditor;
        }
        return true;
    }

    private void EnterNavigation(NavigationArea area, TimeSpan now)
    {
        if (Boss is not null || State != BattleState.Waiting)
            battle.Reset();
        Boss = visibleCard = null;
        leaveUntil = returningUntil = enteringUntil = null;
        inFightOptions = confirmedFightCard = returnedToCard = false;
        customPhase = 0;
        pendingCustomBoss = null;
        SetNavigation(area, now);
        stableMenu = area switch
        {
            NavigationArea.Party => Cue.Party,
            NavigationArea.Shop => Cue.Shop,
            _ => null
        };
        ResetPinkCurtains();
    }

    private void SetNavigation(NavigationArea area, TimeSpan now)
    {
        Area = WatchesArea(area) ? area : NavigationArea.None;
        navigationUntil = now + NavigationGrace;
        navigationHudSince = null;
    }

    private void ReturnFromFight(TimeSpan now, bool mosaic)
    {
        ClearRush();
        ResetAsrielFlash();
        battle.Reset();
        if (Boss is not null)
            battle.Select(now);
        visibleCard = null;
        inFightOptions = confirmedFightCard = false;
        returnedToCard = true;
        leaveUntil = null;
        enteringUntil = null;
        returningUntil = mosaic ? now + ReturnWindow : null;
        pendingCustomBoss = null;
        customPhase = 0;
        Area = NavigationArea.None;
        navigationHudSince = null;
        ResetPinkCurtains();
    }

    private static BattleState IdentifyAsrielPhase(Func<BossId, Cue, bool> sees)
    {
        if (sees(BossId.Asriel, Cue.LastPhaseStart) && sees(BossId.Asriel, Cue.AsrielFlashClear))
            return BattleState.LastPhase;
        if (sees(BossId.Asriel, Cue.IntermediateStart))
            return BattleState.Intermediate;
        return sees(BossId.Asriel, Cue.FinaleStart) ? BattleState.Finale : BattleState.Playing;
    }

    private BossId? FindArenaBoss(Func<BossId, Cue, bool> sees)
    {
        if (Boss is { } selected)
        {
            if (IsInArena(selected, sees))
                return selected;
            // A missed setup card must not lock out a different arena for eight seconds.
            // Keep dedicated start rules for Sans, custom fights and both Kaizo sides.
            if (customProfiles.ContainsKey(selected) || IsKaizo(selected))
                return null;
            // A fast return can skip both the list and the new setup screen.
            // Let a positive Undertale identity supersede a stale card only after exit.
            if (!(returnedToCard && sees(BossId.Sans, Cue.UndertaleHud)) &&
                (selected == BossId.Sans || !sees(BossId.Knight, Cue.ArenaHud)))
                return null;
        }

        if (watchedUndertaleCandidates.Length > 0 && sees(BossId.Sans, Cue.UndertaleHud))
        {
            foreach (var candidate in watchedUndertaleCandidates)
                if (HasArenaIdentity(candidate, sees))
                    return candidate;
        }

        if (WatchesBoss(BossId.Undyne) && IsInArena(BossId.Undyne, sees))
            return BossId.Undyne;
        if (WatchesBoss(BossId.Eram) && IsInArena(BossId.Eram, sees))
            return BossId.Eram;

        if (watchedArenaCandidates.Length == 0 || !sees(BossId.Knight, Cue.ArenaHud))
            return null;

        // The two Kaizo variants share both the encounter text and the sprite.
        // Their card is the evidence that assigns the proper track.
        foreach (var candidate in watchedArenaCandidates)
        {
            if ((candidate is BossId.Queen or BossId.Jevil) && sees(candidate, Cue.Start))
                return candidate;
            if (HasArenaIdentity(candidate, sees, precheckDetails))
                return candidate;
        }

        return null;
    }

    private bool IsInArena(BossId boss, Func<BossId, Cue, bool> sees)
    {
        if (Bosses.IsUndertaleBoss(boss))
            return sees(BossId.Sans, Cue.UndertaleHud) && HasArenaIdentity(boss, sees, precheckDetails);
        var hud = boss is BossId.Sans or BossId.Undyne or BossId.Eram ? boss : BossId.Knight;
        return sees(hud, Cue.ArenaHud) && HasArenaIdentity(boss, sees, precheckDetails);
    }

    private BossId? FindCard(Func<BossId, Cue, bool> sees)
    {
        if (WatchesKaizo && sees(BossId.Sans, Cue.FightList) && FindKaizoTitle(sees, Cue.SelectedTitle) is { } kaizo)
            return kaizo;

        foreach (var candidate in watchedCards)
        {
            // Between optional prechecks, confirm a positive title on the same frame.
            bool screen = Bosses.IsUndertaleBoss(candidate) || IsKaizo(candidate);
            if (screen && precheckDetails && !sees(BossId.Knight, Cue.CardScreen))
                continue;
            if (!sees(candidate, Cue.Boss))
                continue;
            if (screen && !precheckDetails && !sees(BossId.Knight, Cue.CardScreen))
                continue;
            if (NeedsCardArt(candidate) && !sees(candidate, Cue.CardArt))
                continue;
            return candidate;
        }

        return null;
    }

    private void ObserveCustomCards(TimeSpan now, Func<BossId, Cue, bool> sees)
    {
        // Treat a user sample as a candidate until the battle-start sample agrees.
        foreach (var candidate in customProfiles.Keys)
        {
            if (!WatchesBoss(candidate) || !sees(candidate, Cue.Boss))
                continue;
            pendingCustomBoss = candidate;
            customCardUntil = now + CustomSelectionGrace;
            return;
        }
    }

    private static bool IsKaizo(BossId boss) => boss is BossId.KaizoKnight or BossId.KaizoSideB;

    private static BossId? FindKaizoTitle(Func<BossId, Cue, bool> sees, Cue cue)
    {
        bool sideA = sees(BossId.KaizoKnight, cue);
        bool sideB = sees(BossId.KaizoSideB, cue);
        return sideA == sideB ? null : sideA ? BossId.KaizoKnight : BossId.KaizoSideB;
    }

    private static bool NeedsCardArt(BossId boss) => boss is
        BossId.WeirdKnight or BossId.WeirdSpamton or BossId.KaizoKnight or BossId.KaizoSideB or
        BossId.King or BossId.Tenna or BossId.Gerson or BossId.Titan or BossId.Pink or BossId.Flowery ||
        Bosses.IsUndertaleBoss(boss);

    private static bool HasArenaIdentity(BossId boss, Func<BossId, Cue, bool> sees, bool precheck = true)
    {
        if (boss == BossId.UndyneClassic)
            return sees(boss, Cue.PlayerControls) && sees(boss, Cue.CombatId);
        bool proof = IsKaizo(boss) || boss is BossId.Knight or BossId.Spamton or BossId.WeirdKnight;
        if (proof && precheck && !sees(boss, Cue.ArenaProof)) return false;
        if (!sees(boss, Cue.CombatId)) return false;
        if (proof && !precheck && !sees(boss, Cue.ArenaProof)) return false;
        return boss != BossId.Knight || !sees(BossId.KaizoKnight, Cue.CombatId);
    }

    private bool CanStartFromSetup(BossId profile) =>
        State == BattleState.Selected && confirmedFightCard &&
        (observationTime < enteringUntil || inFightOptions && observationTime - lastFightOptions < FightEntryWindow) &&
        (IsKaizo(profile) || Array.IndexOf(SetupTitles, profile) >= 0);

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
            Cue.Start when profile == BossId.WeirdKnight =>
                match!(profile, cue) && HasArenaIdentity(profile, match),
            Cue.Start when profile == BossId.Knight =>
                match!(profile, cue) && !match(BossId.KaizoKnight, Cue.CombatId),
            Cue.Start when IsKaizo(profile) =>
                match!(profile, cue) && (match(profile, Cue.ArenaProof) || match(profile, Cue.CombatId)),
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
                observationTime >= weirdOpeningUntil && match!(profile, Cue.WeirdKnightMosaic) || match!(profile, cue),
            Cue.FinaleStop when profile == BossId.Spamton =>
                match!(profile, Cue.SpamtonBlackout) || match(profile, cue),
            _ => match!(profile, cue)
        };
    }

    private bool ShouldStartAsrielLastPhase()
    {
        var sees = match!;
        if (State == BattleState.Intermediate)
        {
            var now = observationTime;
            if (asrielIntroUntil is { } intro && now > intro)
                asrielIntroUntil = null;
            if (asrielWhiteUntil is { } white && now > white)
                asrielWhiteUntil = null;

            // The narration about the friends' SOULs appears after the sixth rescue too.
            // Arm on the final dialogue before accepting a white flash.
            if (asrielIntroUntil is null && asrielWhiteUntil is null)
            {
                if (sees(BossId.Asriel, Cue.AsrielFlashIntro))
                    asrielIntroUntil = now + AsrielIntroGrace;
            }

            if (asrielWhiteUntil is null && asrielIntroUntil is not null && sees(BossId.Asriel, Cue.AsrielFlashFull))
                asrielWhiteUntil = now + AsrielFlashGrace;

        }

        // A target can appear during the fade. Prefer the first fully clear
        // frame. Allow elevated black levels only after a sustained dark return.
        bool armed = State == BattleState.Intermediate && asrielWhiteUntil is not null;
        bool returningHud = armed && sees(BossId.Sans, Cue.UndertaleHud);
        // The SAVE target may only be readable just before the flash clears.
        if (!returningHud && sees(BossId.Asriel, Cue.LastPhaseStart))
            asrielTargetUntil = observationTime + TimeSpan.FromMilliseconds(450);
        if (!returningHud && !(observationTime <= asrielTargetUntil))
        {
            asrielDimSince = null;
            return false;
        }
        if (sees(BossId.Asriel, Cue.AsrielFlashClear)) return true;
        if (!sees(BossId.Asriel, Cue.AsrielFlashReturn))
        {
            asrielDimSince = null;
            return false;
        }
        asrielDimSince ??= observationTime;
        return observationTime - asrielDimSince >= TimeSpan.FromMilliseconds(180);
    }

    private void ResetAsrielFlash()
    {
        asrielIntroUntil = asrielWhiteUntil = asrielDimSince = asrielTargetUntil = null;
    }

    private void ResetPinkCurtains()
    {
        confirmedCurtains = 0;
        pendingCurtain = null;
        nextPinkProbe = nextPinkResetCheck = TimeSpan.Zero;
    }

    private bool ShouldClosePinkCurtain()
    {
        var now = observationTime;
        if ((confirmedCurtains > 0 || pendingCurtain is not null) && Due(now, ref nextPinkResetCheck, Mode == ScanMode.Fast ? 60 : 10))
        {
            if (match!(BossId.Pink, Cue.PinkResetAttack))
            {
                ResetPinkCurtains();
                return false;
            }
        }
        if (confirmedCurtains == 2)
            return match!(BossId.Pink, Cue.PinkCurtain) || match(BossId.Pink, Cue.BattleFade);
        if (!Due(now, ref nextPinkProbe, 10))
            return false;

        if (pendingCurtain is { } pending && now - pending > PinkConfirmationWindow)
            pendingCurtain = null;
        if (match!(BossId.Pink, Cue.PinkCurtain))
        {
            pendingCurtain ??= now;
            return false;
        }
        if (pendingCurtain is not null &&
            match(BossId.Pink, confirmedCurtains == 0 ? Cue.PinkFirstScene : Cue.PinkSecondScene))
        {
            confirmedCurtains++;
            pendingCurtain = null;
        }
        return false;
    }
}
