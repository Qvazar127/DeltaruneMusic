using System.IO;

namespace DeltaruneMusic;

internal sealed partial class PlaybackEngine
{
    private (BossId Boss, MusicPhase Phase)? preparedBattle;
    private string? preparedBattlePath;
    private TrackPlayer? preparedBattleTrack;

    private void StartPreparedBattleTrack(BossId boss, MusicPhase phase, bool restart)
    {
        string? path = settings.GetPlaybackTrack(boss, phase);
        if (preparedBattle == (boss, phase) && preparedBattleTrack is { Available: true } prepared &&
            string.Equals(path, preparedBattlePath, StringComparison.OrdinalIgnoreCase))
        {
            preparedBattleTrack = null;
            AdoptTrack(prepared, path);
        }
        else if (restart)
            track.Stop();
    }

    private void PrepareUpcomingBattleTrack()
    {
        (BossId Boss, MusicPhase Phase)? next = null;
        if (battle.NextRushBoss is { } rushBoss)
            next = (rushBoss, MusicPhase.One);
        else if (battle.AsrielFinalePending)
            next = (BossId.Asriel, MusicPhase.Three);
        else if (battle.Area == NavigationArea.Menu && battle.PreparedCardBoss is { } selected)
            next = (selected, MusicPhase.One);
        string? path = next is { } target ? settings.GetPlaybackTrack(target.Boss, target.Phase) : null;
        if (next == preparedBattle && string.Equals(path, preparedBattlePath, StringComparison.OrdinalIgnoreCase))
            return;

        ReleasePreparedBattleTrack();
        preparedBattle = next;
        preparedBattlePath = path;
        if (!File.Exists(preparedBattlePath) ||
            string.Equals(preparedBattlePath, loadedTrack, StringComparison.OrdinalIgnoreCase))
            return;

        preparedBattleTrack = new TrackPlayer { Volume = settings.Volume };
        preparedBattleTrack.Load(preparedBattlePath);
    }

    private void ReleasePreparedBattleTrack()
    {
        preparedBattleTrack?.Dispose();
        preparedBattleTrack = null;
        preparedBattlePath = null;
        preparedBattle = null;
    }
}
