namespace DeltaruneMusic;

internal sealed partial class BossSession
{
    private TimeSpan weirdOpeningUntil;

    private static bool IsKaizo(BossId boss) => boss is BossId.KaizoKnight or BossId.KaizoSideB;

    private static BossId? FindKaizoTitle(Func<BossId, Cue, bool> sees, Cue cue)
    {
        bool sideA = sees(BossId.KaizoKnight, cue);
        bool sideB = sees(BossId.KaizoSideB, cue);
        return sideA == sideB ? null : sideA ? BossId.KaizoKnight : BossId.KaizoSideB;
    }

    private bool IsKnightStart(BossId profile)
    {
        var sees = match!;
        if (!sees(profile, Cue.Start)) return false;
        return profile switch
        {
            BossId.WeirdKnight => HasArenaIdentity(profile, sees),
            BossId.Knight => !sees(BossId.KaizoKnight, Cue.CombatId),
            _ => sees(profile, Cue.ArenaProof) || sees(profile, Cue.CombatId)
        };
    }

    private bool IsWeirdKnightEnding() =>
        (observationTime >= weirdOpeningUntil && match!(BossId.WeirdKnight, Cue.WeirdKnightMosaic)) ||
        match!(BossId.WeirdKnight, Cue.MusicStop);
}
