namespace DeltaruneMusic;

internal sealed partial class Settings
{
    public string? GetTrack(BossId boss) => GetAssignedTrack(boss, MusicPhase.One);

    public string? GetBattleTrack(BossId boss)
    {
        string? file = GetTrack(boss);
        return boss == BossId.WeirdSpamton && string.IsNullOrWhiteSpace(file) ? GetTrack(BossId.Spamton) : file;
    }

    public string? GetPlaybackTrack(BossId boss, MusicPhase phase) =>
        GetPhaseTrack(boss, boss == BossId.Asriel && KeepAsrielTrack ? MusicPhase.One : phase);

    public string? GetNavigationTrack(NavigationArea area) => NavigationTracks.GetValueOrDefault(area);

    public string? GetNavigationPlaybackTrack(NavigationArea area)
    {
        var assigned = GetNavigationTrack(area);
        return string.IsNullOrWhiteSpace(assigned) && area is (NavigationArea.Party or NavigationArea.Shop)
            ? GetNavigationTrack(NavigationArea.Menu) : assigned;
    }

    public void SetNavigationTrack(NavigationArea area, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            NavigationTracks.Remove(area);
        else
            NavigationTracks[area] = path;
    }

    public string? GetAssignedTrack(BossId boss, MusicPhase phase) =>
        CustomBosses.TryGetValue(boss, out var custom)
            ? custom.Phases.ElementAtOrDefault((int)phase)?.Track
            : phase switch
    {
        MusicPhase.One when boss == BossId.Sans => Track,
        MusicPhase.One => Tracks.GetValueOrDefault(boss),
        MusicPhase.Two => FinaleTracks.GetValueOrDefault(boss),
        MusicPhase.TwoAndHalf => InterludeTracks.GetValueOrDefault(boss),
        MusicPhase.Three => LastPhaseTracks.GetValueOrDefault(boss),
        _ => null
    };

    public string? GetPhaseTrack(BossId boss, MusicPhase phase)
    {
        if (phase == MusicPhase.One)
            return GetBattleTrack(boss);

        var assigned = GetAssignedTrack(boss, phase);
        if (!string.IsNullOrWhiteSpace(assigned))
            return assigned;

        return boss == BossId.Asriel && (phase is MusicPhase.Two or MusicPhase.Three)
            ? GetPhaseTrack(boss, MusicPhase.TwoAndHalf)
            : GetBattleTrack(boss);
    }

    public void SetPhaseTrack(BossId boss, MusicPhase phase, string? file)
    {
        if (CustomBosses.TryGetValue(boss, out var custom))
        {
            custom.Phases[(int)phase].Track = file;
            return;
        }
        if (boss == BossId.Sans && phase == MusicPhase.One)
        {
            Track = file;
            return;
        }

        var tracks = phase switch
        {
            MusicPhase.One => Tracks,
            MusicPhase.Two => FinaleTracks,
            MusicPhase.TwoAndHalf => InterludeTracks,
            MusicPhase.Three => LastPhaseTracks,
            _ => throw new ArgumentOutOfRangeException(nameof(phase))
        };
        if (string.IsNullOrWhiteSpace(file))
            tracks.Remove(boss);
        else
            tracks[boss] = file;
    }

    public void ClearTrackAssignments()
    {
        Track = null;
        Tracks.Clear();
        FinaleTracks.Clear();
        InterludeTracks.Clear();
        LastPhaseTracks.Clear();
        NavigationTracks.Clear();
        foreach (var profile in CustomBosses.Values)
            foreach (var phase in profile.Phases)
                phase.Track = null;
    }

    public void RestoreLocalTracks(Settings current)
    {
        NavigationTracks = new(current.NavigationTracks);
        foreach (var boss in Bosses.DisplayOrder)
            for (int i = 0; i < Bosses.PhaseCount(boss); i++)
                SetPhaseTrack(boss, (MusicPhase)i, current.GetAssignedTrack(boss, (MusicPhase)i));

        var oldProfiles = current.CustomBosses.Values.ToLookup(profile => profile.Identity);
        foreach (var profile in CustomBosses.Values)
        {
            var old = oldProfiles[profile.Identity].FirstOrDefault();
            if (old is null)
                continue;
            var previousTracks = old.Phases.ToDictionary(phase => phase.Key, phase => phase.Track);
            foreach (var phase in profile.Phases)
                phase.Track = previousTracks.GetValueOrDefault(phase.Key);
        }
    }
}
