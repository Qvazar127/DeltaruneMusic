namespace DeltaruneMusic;

internal sealed partial class BossSession
{
    private static readonly TimeSpan PinkConfirmationWindow = TimeSpan.FromSeconds(3);
    private int confirmedCurtains;
    private TimeSpan nextPinkProbe;
    private TimeSpan nextPinkResetCheck;
    private TimeSpan? pendingCurtain;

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
