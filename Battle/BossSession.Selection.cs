namespace DeltaruneMusic;

internal sealed partial class BossSession
{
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
}
