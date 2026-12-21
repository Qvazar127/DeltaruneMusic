namespace DeltaruneMusic;

internal sealed partial class BossSession
{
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
}
