using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DeltaruneMusic;

public partial class MainWindow : Window
{
    private static readonly Cue[] Cues =
    [
        Cue.Boss, Cue.Intro, Cue.Start, Cue.Spare, Cue.Resume, Cue.FinalHit, Cue.FinalImpact,
        Cue.MusicStop, Cue.BattleFade, Cue.BattleResume, Cue.FinaleStart, Cue.FinaleStop,
        Cue.FinaleFade, Cue.IntermediateStart, Cue.LastPhaseStart, Cue.End, Cue.Defeat, Cue.Menu
    ];

    private readonly RobloxWindow roblox = new();
    private readonly RobloxSessionLog robloxSession = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs"));
    private readonly ScreenCapture capture = new();
    private readonly DesktopDuplication duplication = new();
    private TrackPlayer track = new();
    private readonly BossSession battle = new();
    private readonly CaptureMetrics metrics = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(67) };
    private readonly DispatcherTimer sessionTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly Func<BossId, Cue, bool> match;
    private Settings settings = new();
    private readonly Dictionary<BossId, Recognition> recognition = [];
    private readonly Dictionary<(BossId Boss, Cue Cue), bool> frameMatches = [];
    private Cue[] visibleCues = Cues;
    private string? loadedTrack;
    private TimeSpan retryTrackAt;
    private BattleState audioState;
    private PixelBox lastPatch;
    private byte[]? lastPixels;
    private bool patchFound;
    private readonly Func<PixelBox, byte[]?> readPatch;
    private HwndSource? source;
    private IntPtr activeRoblox;
    private uint activeRobloxProcess;
    private IntPtr desktop;
    private TimeSpan captureTime;
    private TimeSpan nextMenuCheck;
    private static readonly TimeSpan IdleInterval = TimeSpan.FromMilliseconds(67);
    private TimeSpan BattleInterval => TimeSpan.FromMilliseconds(Math.Ceiling(1000d / settings.ChecksPerSecond));
    private PixelBox bounds;
    private bool running;
    private bool preview;
    private bool previewNavigation;
    private bool initialized;
    private bool settingsChanged;
    private bool hotKey;
    private bool calibrating;
    private const int CaptureId = 1;
    private BossId EditingBoss => selectedBoss;

    private MusicPhase EditingPhase => (MusicPhase)Math.Max(0, TrackPhasePicker.SelectedIndex);
    private string? EditingTrack => settings.GetPhaseTrack(EditingBoss, EditingPhase);

    public MainWindow()
    {
        match = Match;
        readPatch = ReadPatch;
        InitializeComponent();
        try
        {
            settings = Settings.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            App.Log(ex);
            Notify("LoadError", ex.Message);
        }

        ApplySettings();
        ApplyPresentation();
        track.Error += OnTrackError;

        initialized = true;
        timer.Tick += Tick;
        sessionTimer.Tick += CheckRobloxSession;
        RefreshCues();
        RefreshControls();
    }

    private void OnTrackError(string error)
    {
        if (preview)
        {
            preview = false;
            RefreshControls();
        }
        retryTrackAt = clock.Elapsed + TimeSpan.FromSeconds(2);
        Notify("MediaError", error);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Loaded += StartServices;
        IntPtr handle = new WindowInteropHelper(this).Handle;
        source = HwndSource.FromHwnd(handle);
        source?.AddHook(HandleMessage);
        RegisterHotkeys();
    }

    private IntPtr HandleMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (workingWithConfig || message != 0x0312)
            return IntPtr.Zero;
        if (wParam.ToInt32() == AutoplayId)
        {
            handled = true;
            if (!choosingHotkey && !calibrating)
                Dispatcher.BeginInvoke(ToggleAutoplay);
            return IntPtr.Zero;
        }
        if (wParam.ToInt32() != CaptureId)
            return IntPtr.Zero;
        handled = true;
        if (!choosingHotkey)
            Dispatcher.BeginInvoke(CaptureFrame);
        return IntPtr.Zero;
    }

    private void CaptureFrame()
    {
        if (workingWithConfig || !Advanced.IsExpanded || calibrating || !roblox.TryGetActive(out _, out var frame))
            return;

        IntPtr dc = Native.GetDC(IntPtr.Zero);
        BitmapSource snapshot;
        try
        {
            using var snapshotCapture = new ScreenCapture();
            snapshot = snapshotCapture.Snapshot(dc, frame);
        }
        catch (InvalidOperationException)
        {
            Notify("CaptureError");
            return;
        }
        finally
        {
            if (dc != IntPtr.Zero)
                Native.ReleaseDC(IntPtr.Zero, dc);
        }
        Calibrate(snapshot);
    }

    private void OpenFrame(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = T("ImageFilter") };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            using var input = File.OpenRead(dialog.FileName);
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            Calibrate(decoder.Frames[0]);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or FormatException)
        {
            Notify("FrameError", ex.Message);
        }
    }

    private void Calibrate(BitmapSource frame)
    {
        var cue = visibleCues[Math.Max(0, Markers.SelectedIndex)];
        var boss = EditingBoss;
        StopRun();
        calibrating = true;
        try
        {
            var picker = new RegionPicker(frame, CueLabel(cue), T, this);
            if (picker.ShowDialog() != true || picker.Result is not { } pattern)
                return;

            settings.AddPattern(boss, cue, pattern);
            RefreshRecognition(boss);
            Notify("Added", CueLabel(cue));
            SaveSettings();
            RefreshCues();
            RefreshControls();
        }
        finally
        {
            calibrating = false;
        }
    }

    private void RefreshCues()
    {
        int selection = Math.Max(0, Markers.SelectedIndex);
        visibleCues = settings.CustomBosses.TryGetValue(EditingBoss, out var custom)
            ? CustomCues(EditingBoss, custom).ToArray()
            : Cues.Where(cue => cue switch
        {
            Cue.Intro or Cue.Spare or Cue.Resume => EditingBoss == BossId.Sans,
            Cue.FinalHit or Cue.FinalImpact => Bosses.UsesFinalImpact(EditingBoss),
            Cue.MusicStop => EditingBoss is BossId.Sans or BossId.Toriel or BossId.Undyne or BossId.Jevil or BossId.Spamton or BossId.Queen or BossId.Eram,
            Cue.IntermediateStart or Cue.LastPhaseStart => EditingBoss == BossId.Asriel,
            Cue.BattleResume => EditingBoss == BossId.Papyrus,
            Cue.FinaleStart => Bosses.HasFinaleTrack(EditingBoss),
            Cue.FinaleStop => EditingBoss == BossId.Spamton,
            Cue.BattleFade => Bosses.FadesBattleTrack(EditingBoss),
            Cue.FinaleFade => Bosses.FadesFinaleTrack(EditingBoss),
            _ => true
        }).ToArray();
        var required = settings.RequiredCues(EditingBoss).ToHashSet();
        Markers.ItemsSource = visibleCues.Select(cue =>
        {
            int count = settings.Count(EditingBoss, cue);
            string name = CueLabel(cue);
            if (required.Contains(cue))
                name += $" · {T("Required")}";
            return count == 0 ? name : $"{name}    ·    {count}";
        }).ToArray();
        int missing = required.Count(cue => !settings.HasCustom(EditingBoss, cue));
        RequiredStatus.Visibility = custom is null ? Visibility.Collapsed : Visibility.Visible;
        RequiredStatus.Text = missing == 0 ? T("AllSamples") : F("MissingSamples", missing);
        Markers.SelectedIndex = Math.Min(selection, visibleCues.Length - 1);
    }

    private string CueLabel(Cue cue) => RecognitionLabel(EditingBoss, cue);

    private string RecognitionLabel(BossId boss, Cue cue)
    {
        if (TryPhaseCue(boss, cue, out int phase, out bool fade))
        {
            string name = PhaseLabel(boss, (MusicPhase)phase);
            return fade ? F("PhaseFadeLabel", name) : name;
        }
        return cue == Cue.FinalImpact && boss == BossId.Toriel
            ? T("TorielFaceLabel")
            : UiText.RecognitionCue(cue, settings.English);
    }

    private string CueHelp(Cue cue)
    {
        if (TryPhaseCue(EditingBoss, cue, out int phase, out bool fade))
            return T(fade ? "CustomFadeHint" : phase == 0 ? "CustomFirstHint" : "CustomLaterHint");
        if (settings.CustomBosses.ContainsKey(EditingBoss))
        {
            if (cue == Cue.Boss)
                return T("CustomCardHint");
            if (cue == Cue.End)
                return T("CustomEndHint");
            if (cue == Cue.Defeat)
                return T("CustomDefeatHint");
        }
        return T(cue == Cue.FinalImpact && EditingBoss == BossId.Toriel ? "TorielFaceHint" : "Hint" + cue);
    }

    private void SelectCue(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        int index = Markers.SelectedIndex;
        if (index < 0)
            return;
        var cue = visibleCues[index];
        CueHint.Text = CueHelp(cue);
        ClearButton.IsEnabled = settings.HasCustom(EditingBoss, cue);
    }

    private void SelectBoss(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!initialized || applyingUi || BossPicker.SelectedItem is not BossChoice choice)
            return;
        if (choice.Boss is not { } boss)
        {
            RefreshBossPicker(selectedBoss);
            Dispatcher.BeginInvoke(new Action(() => EditCustomBoss(null)));
            return;
        }

        if (preview)
            StopRun();
        selectedBoss = boss;
        if (settings.CustomBosses.ContainsKey(boss))
            Advanced.IsExpanded = true;
        Markers.SelectedIndex = 0;
        RefreshPhasePicker(0);
        RefreshCues();
        RefreshControls();
    }

    private void SelectTrackPhase(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!initialized || applyingUi)
            return;
        if (preview)
            StopRun();
        RefreshControls();
    }

    private void ChooseTrack(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = T("AudioFilter") };
        if (dialog.ShowDialog(this) != true)
            return;

        if (preview)
            StopRun();
        var boss = EditingBoss;
        settings.SetPhaseTrack(boss, EditingPhase, dialog.FileName);
        RefreshPlaybackTargets();
        if (!track.Available)
            loadedTrack = null;
        if (!running)
            LoadTrack(EditingTrack);
        Notify("TrackPicked", boss);
        SaveSettings();
        RefreshControls();
    }

    private void ChangeVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!initialized || applyingUi)
            return;
        settings.Volume = e.NewValue / 100;
        VolumeValue.Text = $"{e.NewValue:F0}%";
        track.Volume = settings.Volume;
        if (fadingMenuTrack is not null)
            fadingMenuTrack.Volume = settings.Volume;
        settingsChanged = true;
    }

    private void ChangeFrequency(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!initialized || applyingUi)
            return;
        settings.ChecksPerSecond = (int)e.NewValue;
        FrequencyValue.Text = settings.ChecksPerSecond.ToString();
        UpdateInterval();
        settingsChanged = true;
    }

    private byte[]? ReadPatch(PixelBox box)
    {
        // Most cards use the same search region.
        if (patchFound && lastPatch == box)
            return lastPixels;

        var pixels = duplication.ReadGray(box);
        lastPatch = box;
        lastPixels = pixels ?? capture.ReadGray(desktop, box);
        patchFound = true;
        return lastPixels;
    }

    private bool EnsureTrack(BossId boss) => LoadTrack(settings.GetBattleTrack(boss));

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

    private void CloseCapture()
    {
        duplication.Close();
    }

    private void PreviewTrack(object sender, RoutedEventArgs e) => PreviewAudio(EditingTrack, navigation: false);

    private void PreviewAudio(string? path, bool navigation)
    {
        if (preview && previewNavigation == navigation)
            StopRun();
        else
        {
            StopRun();
            if (!LoadTrack(path))
                return;
            previewNavigation = navigation;
            preview = true;
            track.Play();
            RefreshControls();
        }
    }

    private void ToggleRun(object sender, RoutedEventArgs e) => ToggleAutoplay();

    private void ToggleAutoplay()
    {
        if (workingWithConfig) return;
        if (running)
        {
            StopRun();
            return;
        }

        StopRun();

        Notify("On");
        running = true;
        UpdateInterval(idle: true);
        timer.Start();
        sessionTimer.Start();
        RefreshControls();
        ShowState("Switch");
    }

    private void StopRun()
    {
        running = preview = false;
        timer.Stop();
        sessionTimer.Stop();
        robloxSession.Dispose();
        activeRoblox = IntPtr.Zero;
        activeRobloxProcess = 0;
        ResetBattle();
        RefreshControls();
    }

    private void ResetBattle()
    {
        ReleaseMenuFade();
        ReleasePreparedBattleTrack();
        track.Stop();
        retryTrackAt = TimeSpan.Zero;
        audioState = BattleState.Waiting;
        navigationPlayback = NavigationArea.None;
        battle.Reset();
        CloseCapture();
        nextMenuCheck = TimeSpan.Zero;
        UpdateInterval(idle: true);
        ClearMetrics();
    }

    private void RefreshControls()
    {
        bool custom = settings.CustomBosses.ContainsKey(EditingBoss);
        ProfileHeading.Text = T(custom ? "CustomProfile" : "ProfilesHeading");
        ProfileHint.Text = custom ? T("CustomWorkflow") : "";
        CustomBossActions.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        RefreshInterruptionSetting();
        string? path = EditingTrack;
        bool hasTrack = File.Exists(path);
        bool assigned = !string.IsNullOrWhiteSpace(settings.GetAssignedTrack(EditingBoss, EditingPhase));
        TrackLabel.Text = string.IsNullOrWhiteSpace(path) ? T("NoTrack")
            : !hasTrack ? F("MissingTrack", Path.GetFileName(path))
            : assigned ? Path.GetFileName(path)
            : F(EditingPhase == MusicPhase.One ? "FromSpamton" : "FromPhase", Path.GetFileName(path));
        TrackLabel.ToolTip = path;
        RemoveTrackButton.IsEnabled = assigned;
        RunButton.Content = T(running ? "StopRun" : "StartRun");
        PreviewButton.IsEnabled = hasTrack && !running;
        PreviewButton.Content = T(preview && !previewNavigation ? "StopPreview" : "Preview");
        RefreshNavigationControls();
        if (!running)
            ShowState(preview ? "PreviewState" : "Off");
    }

    private void CheckRobloxSession(object? sender, EventArgs e)
    {
        if (activeRobloxProcess == 0)
            return;

        if (Native.GetWindowThreadProcessId(activeRoblox, out uint owner) == 0 || owner != activeRobloxProcess)
        {
            activeRoblox = IntPtr.Zero;
            activeRobloxProcess = 0;
            robloxSession.Dispose();
            ResetBattle();
            ShowState("WindowWait");
        }
        else if (robloxSession.Poll())
        {
            ResetBattle();
            ShowState("LeftGame");
        }
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (!battle.HasPlaybackTargets)
        {
            ReleaseMenuFade();
            ReleasePreparedBattleTrack();
            track.Stop();
            CloseCapture();
            UpdateInterval(idle: true);
            ClearMetrics();
            ShowState("NoAudioAssigned");
            return;
        }
        if (!roblox.TryGet(out var window, out bounds, out bool focused))
        {
            CloseCapture();
            WaitForRoblox("WindowWait");
            return;
        }

        uint processId = roblox.ProcessId;
        if (window != activeRoblox || processId != activeRobloxProcess)
        {
            if (processId != activeRobloxProcess)
            {
                robloxSession.Follow(processId);
                robloxSession.Poll();
            }
            activeRoblox = window;
            activeRobloxProcess = processId;
            ResetBattle();
        }

        if (robloxSession.OutsideExperience)
        {
            ShowState("JoinWait");
            return;
        }

        if (!focused)
        {
            duplication.Close();
            WaitForRoblox("Switch");
            return;
        }

        long started = Stopwatch.GetTimestamp();
        captureTime = clock.Elapsed;
        var frameStatus = duplication.Poll(window, bounds);
        if (frameStatus == FrameStatus.Unchanged)
            battle.AdvanceTime(captureTime);
        else
        {
            desktop = focused && frameStatus == FrameStatus.Unavailable
                ? Native.GetDC(IntPtr.Zero) : IntPtr.Zero;
            try
            {
                if (frameStatus != FrameStatus.Ready && desktop == IntPtr.Zero)
                {
                    WaitForRoblox("FrameWait");
                    return;
                }
                patchFound = false;
                frameMatches.Clear();
                battle.Observe(captureTime, match);
            }
            finally
            {

                if (desktop != IntPtr.Zero)
                    Native.ReleaseDC(IntPtr.Zero, desktop);
                desktop = IntPtr.Zero;
            }

            if (metrics.Record(started) is { } measurement)
            {
                Performance.Text = T(frameStatus == FrameStatus.Ready ? "Dxgi" : "Desktop") +
                    " · " + F("Stats", measurement.Rate, measurement.Latency);
            }
        }

        UpdateInterval();
        UpdatePlayback();
    }

    private void UpdatePlayback()
    {
        if (battle.FightEntryStarted && navigationPlayback == NavigationArea.Menu)
            FadeMenuForFight();

        var boss = battle.Boss ?? BossId.Sans;
        bool phaseChanged = battle.State != audioState;
        if (battle.RushStageStarted)
            StartPreparedBattleTrack(boss, MusicPhase.One, restart: true);
        else if (phaseChanged && boss == BossId.Asriel && battle.State == BattleState.LastPhase)
            StartPreparedBattleTrack(boss, MusicPhase.Three, restart: false);
        else if (phaseChanged && battle.State is (BattleState.Playing or BattleState.Intro))
            StartPreparedBattleTrack(boss, MusicPhase.One, restart: false);
        audioState = battle.State;
        if (navigationPlayback != NavigationArea.None &&
            battle.State is not (BattleState.Waiting or BattleState.Selected))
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
                if (phaseChanged)
                {
                    var duration = Bosses.FadeDuration(boss, battle.State);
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
                if (!PlayNavigationAudio() && navigationPlayback == NavigationArea.None)
                {
                    if (preparedBattleTrack is not null)
                        StartPreparedBattleTrack(boss, MusicPhase.One, restart: false);
                    EnsureTrack(boss);
                }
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

    private void WaitForRoblox(string message)
    {
        ReleaseMenuFade();
        track.Pause();
        UpdateInterval(idle: true);
        ClearMetrics();
        ShowState(message);
    }

    private void UpdateInterval(bool idle = false)
    {
        var interval = BattleInterval;
        if ((idle || battle.State is BattleState.Waiting or BattleState.Retry) && interval < IdleInterval)
            interval = IdleInterval;
        if (timer.Interval != interval)
            timer.Interval = interval;
    }

    private void ClearMetrics()
    {
        metrics.Reset();
        if (Performance.Text.Length > 0)
            Performance.Text = "";
    }

    private bool Match(BossId boss, Cue cue)
    {
        var key = (boss, cue);
        if (frameMatches.TryGetValue(key, out bool matched))
            return matched;

        if (!recognition.TryGetValue(boss, out var profile))
            recognition[boss] = profile = settings.CreateRecognition(boss);
        if (!profile.Has(cue))
            return frameMatches[key] = false;

        if (cue == Cue.Menu)
        {
            if (captureTime < nextMenuCheck)
                return false;
            nextMenuCheck = captureTime + IdleInterval;
        }

        matched = profile.Match(cue, bounds, readPatch);
        if (matched && diagnosticView != null)
            lastMatch = (boss, cue, clock.Elapsed);
        return frameMatches[key] = matched;
    }

    private void SaveSettings()
    {
        try
        {
            settings.Save();
            settingsChanged = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notify("SaveError", ex.Message);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        timer.Stop();
        sessionTimer.Stop();
        robloxSession.Dispose();
        if (source is not null)
        {
            if (hotKey)
                Native.UnregisterHotKey(source.Handle, CaptureId);
            if (autoplayHotkeyRegistered)
                Native.UnregisterHotKey(source.Handle, AutoplayId);
        }
        source?.RemoveHook(HandleMessage);
        ReleaseMenuFade();
        ReleasePreparedBattleTrack();
        track.Dispose();
        capture.Dispose();
        duplication.Dispose();
        if (settingsChanged)
            SaveSettings();
        tray?.Dispose();
        base.OnClosed(e);
    }
}













