namespace DeltaruneMusic;

internal sealed partial class BossSession
{
    private TimeSpan? asrielIntroUntil;
    private TimeSpan? asrielWhiteUntil, asrielDimSince, asrielTargetUntil;

    private static BattleState IdentifyAsrielPhase(Func<BossId, Cue, bool> sees)
    {
        if (sees(BossId.Asriel, Cue.LastPhaseStart) && sees(BossId.Asriel, Cue.AsrielFlashClear))
            return BattleState.LastPhase;
        if (sees(BossId.Asriel, Cue.IntermediateStart))
            return BattleState.Intermediate;
        return sees(BossId.Asriel, Cue.FinaleStart) ? BattleState.Finale : BattleState.Playing;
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
}
