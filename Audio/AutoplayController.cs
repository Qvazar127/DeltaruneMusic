namespace DeltaruneMusic;

internal readonly record struct PlaybackTransition(
    bool StateChanged, bool LeaveNavigation, MusicPhase? PreparedPhase, bool Restart, TimeSpan? Fade);

internal sealed class AutoplayController
{
    private BattleState previous;

    public void Reset() => previous = BattleState.Waiting;

    public PlaybackTransition Advance(BossId boss, BattleState state, bool rushStarted, NavigationArea navigation)
    {
        bool changed = state != previous;
        previous = state;
        // Rushes can replace the boss while the battle stays in Playing.
        MusicPhase? prepared = rushStarted ? MusicPhase.One : !changed ? null : state switch
        {
            BattleState.LastPhase when boss == BossId.Asriel => MusicPhase.Three,
            BattleState.Playing or BattleState.Intro => MusicPhase.One,
            _ => null
        };
        bool leaveNavigation = navigation != NavigationArea.None &&
            state is not (BattleState.Waiting or BattleState.Selected);
        TimeSpan? fade = changed && state is (BattleState.FadingBattle or BattleState.FadingFinale)
            ? Bosses.FadeDuration(boss, state) : null;
        return new(changed, leaveNavigation, prepared, rushStarted, fade);
    }
}
