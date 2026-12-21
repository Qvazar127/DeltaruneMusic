using System.Diagnostics;
using System.IO;

namespace DeltaruneMusic;

internal sealed partial class PlaybackEngine : IDisposable
{
    private readonly BossSession battle;
    private readonly Stopwatch clock;
    private readonly AutoplayController autoplay = new();
    private Settings settings;
    private TrackPlayer track = new();
    private string? loadedTrack;
    private TimeSpan retryTrackAt;

    public bool Audible => settings.Volume > 0 && (track.Playing || fadingMenuTrack?.Playing == true);
    public TrackPlayer Current => track;
    public string? LoadedTrack => loadedTrack;
    public event Action<string>? Error;
    public event Action<string, BossId?, MusicPhase?>? Status;

    public PlaybackEngine(BossSession battle, Settings settings, Stopwatch clock)
    {
        this.battle = battle;
        this.settings = settings;
        this.clock = clock;
        track.Error += OnTrackError;
    }

    private void ShowState(string key, BossId? boss = null, MusicPhase? phase = null) =>
        Status?.Invoke(key, boss, phase);

    private void OnTrackError(string error)
    {
        retryTrackAt = clock.Elapsed + TimeSpan.FromSeconds(2);
        Error?.Invoke(error);
    }

    public void Configure(Settings current)
    {
        settings = current;
        retryTrackAt = TimeSpan.Zero;
        if (!track.Available) loadedTrack = null;
    }

    public void ApplyVolume()
    {
        track.Volume = settings.Volume;
        if (fadingMenuTrack is not null)
            fadingMenuTrack.Volume = settings.Volume;
    }

    public void LoadPreview(string file)
    {
        loadedTrack = null;
        track.Load(file, forPreview: true);
    }

    public void Pause()
    {
        ReleaseMenuFade();
        track.Pause();
    }

    public void Reset()
    {
        ReleaseMenuFade();
        ReleasePreparedBattleTrack();
        track.Stop();
        retryTrackAt = TimeSpan.Zero;
        autoplay.Reset();
        navigationPlayback = NavigationArea.None;
    }

    public void Dispose()
    {
        ReleaseMenuFade();
        ReleasePreparedBattleTrack();
        track.Error -= OnTrackError;
        track.Dispose();
    }

    private void EnsureTrack(BossId boss) => LoadTrack(settings.GetBattleTrack(boss));

    private void AdoptTrack(TrackPlayer replacement, string? path)
    {
        track.Error -= OnTrackError;
        track.Dispose();
        track = replacement;
        track.Volume = settings.Volume;
        track.Error += OnTrackError;
        loadedTrack = path;
        retryTrackAt = TimeSpan.Zero;
    }

    private bool LoadTrack(string? file)
    {
        if (!string.Equals(file, loadedTrack, StringComparison.OrdinalIgnoreCase) ||
            !track.Available && !string.IsNullOrWhiteSpace(file) && clock.Elapsed >= retryTrackAt)
        {
            // Retry missing files without probing the disk on every frame.
            retryTrackAt = clock.Elapsed + TimeSpan.FromSeconds(2);
            loadedTrack = file;
            if (File.Exists(file))
                track.Load(file!);
            else
                track.Dispose();
        }
        return track.Available;
    }

    public void Update()
    {
        if (battle.FightEntryStarted && navigationPlayback == NavigationArea.Menu)
            FadeMenuForFight();

        var boss = battle.Boss ?? BossId.Sans;
        var transition = autoplay.Advance(boss, battle.State, battle.RushStageStarted, navigationPlayback);
        if (transition.PreparedPhase is { } prepared)
            StartPreparedBattleTrack(boss, prepared, restart: transition.Restart);
        if (transition.LeaveNavigation)
        {
            ReleaseMenuFade();
            track.Stop();
            navigationPlayback = NavigationArea.None;
        }
        switch (battle.State)
        {
            case BattleState.Playing:
            case BattleState.Finale:
            case BattleState.Intermediate:
            case BattleState.LastPhase:
                var phase = battle.Phase;
                if (!LoadTrack(settings.GetPlaybackTrack(boss, phase)))
                {
                    ShowState("Unavailable", boss);
                    break;
                }
                track.Play();
                ShowState(settings.PhaseCount(boss) > 1 ? "PlayingPhase" : "Plays", boss, phase);
                break;
            case BattleState.FadingBattle:
            case BattleState.FadingFinale:
                if (transition.Fade is { } duration)
                {
                    if (boss == BossId.Papyrus)
                        track.FadeToPause(duration);
                    else
                        track.FadeOut(duration);
                }
                ShowState("FadeState", boss);
                break;
            case BattleState.FinaleDone:
            case BattleState.Finishing:
                track.Stop();
                ShowState("FinishState", boss);
                break;
            case BattleState.Spared:
                track.Pause();
                ShowState("MercyState", boss);
                break;
            case BattleState.Intro:
                track.Stop();
                EnsureTrack(boss);
                ShowState("IntroState", boss);
                break;
            case BattleState.Selected:
                // Leaving a fight can select the very same file. LoadTrack then reuses
                // the decoder, so stop the old playback explicitly on that edge.
                if (transition.StateChanged && navigationPlayback == NavigationArea.None)
                    track.Stop();
                if (!PlayNavigationAudio() && navigationPlayback == NavigationArea.None)
                {
                    if (preparedBattleTrack is not null)
                        StartPreparedBattleTrack(boss, MusicPhase.One, restart: false);
                    EnsureTrack(boss);
                }
                if (battle.Area == NavigationArea.None)
                    ShowState("SelectedState", boss);
                break;
            case BattleState.Retry:
                track.Stop();
                ShowState("RetryState", boss);
                break;
            default:
                if (!PlayNavigationAudio())
                    ShowState("FindBoss");
                break;
        }
        PrepareUpcomingBattleTrack();
    }
}
