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
    private readonly CaptureSource frameSource = new();
    private TrackPlayer track = new();
    private readonly BossSession battle = new();
    private readonly CaptureMetrics metrics = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly FrameClock timer;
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
    private bool followingRoblox;
    private uint activeRobloxProcess;
    private TaskCompletionSource<BitmapSource?>? pendingSnapshot;
    private TimeSpan captureTime;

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
        timer = new FrameClock(Dispatcher, () => Tick(null, EventArgs.Empty), frameSource);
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
        sessionTimer.Tick += CheckRobloxSession;
        RefreshCues();
        RefreshControls();

        // Fit the initial profile before the first paint. Later edits must not resize the window.
        var workArea = SystemParameters.WorkArea;
        MaxHeight = workArea.Height;
        MinHeight = Math.Min(MinHeight, MaxHeight);
        MinWidth = Math.Min(MinWidth, workArea.Width);
        Width = Math.Min(Width, workArea.Width);
        Loaded += FinishInitialLayout;
    }

    private void FinishInitialLayout(object sender, RoutedEventArgs e)
    {
        Loaded -= FinishInitialLayout;
        Height = ActualHeight;
        SizeToContent = SizeToContent.Manual;
        ClearValue(MaxHeightProperty);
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

    private static BitmapSource? ToSnapshot(byte[]? pixels, PixelBox area) =>
        pixels == null ? null : BitmapSource.Create(area.Width, area.Height, 96, 96,
            System.Windows.Media.PixelFormats.Bgr32, null, pixels, area.Width * 4);

    private async void CaptureFrame()
    {
        if (workingWithConfig || !Advanced.IsExpanded || calibrating || pendingSnapshot != null ||
            !roblox.TryGetActive(out var window, out var frame)) return;

        var request = pendingSnapshot = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int marker = Markers.SelectedIndex;
        var boss = EditingBoss;
        try
        {
            var mode = settings.Capture;
            await CaptureBorder.RequestAsync(mode);
            if (mode != settings.Capture || !roblox.TryGetActive(out var active, out var current) ||
                active != window || current != frame) return;
            UpdateToolsExclusion();
            var snapshot = running && followingRoblox
                ? await request.Task.WaitAsync(TimeSpan.FromSeconds(2))
                : ToSnapshot(await Task.Run(() => CaptureSource.Snapshot(window, frame, mode)), frame);
            if (!IsLoaded || workingWithConfig || calibrating || marker != Markers.SelectedIndex || boss != EditingBoss)
                return;
            if (snapshot == null) Notify("CaptureError");
            else Calibrate(snapshot);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or TimeoutException)
        {
            if (IsLoaded) Notify("CaptureError");
        }
        finally { pendingSnapshot = null; UpdateToolsExclusion(); }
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

    private string ModeName => settings.Mode switch
    {
        ScanMode.Economy => L("Эконом", "Economy"),
        ScanMode.Fast => L("Быстрый", "Fast"),
        _ => L("Баланс", "Balanced")
    };

    private void RefreshMode()
    {
        ModePicker.ItemsSource = settings.English
            ? new[] { "Economy", "Balanced", "Fast" }
            : new[] { "Эконом", "Баланс", "Быстрый" };
        ModePicker.SelectedIndex = (int)settings.Mode;
        UpdateModeHint();
        string autoMode = CaptureSource.Resolve(CaptureMode.Auto) == CaptureMode.Wgc ? "WGC" : "DXGI";
        CapturePicker.ItemsSource = new[] { L("Авто", "Auto") + $" ({autoMode})", T("DesktopCapture"), T("WindowCapture") };
        CapturePicker.SelectedIndex = (int)settings.Capture;
        CapturePicker.ToolTip = L("Авто выбирает DXGI на Windows 10 и WGC на Windows 11. При сбое WGC в режиме авто используется DXGI. DXGI видит монитор, WGC — только окно игры.",
            "Auto uses DXGI on Windows 10 and WGC on Windows 11. Auto falls back to DXGI if WGC fails. DXGI sees the monitor. WGC captures the game window only.");
    }

    private CaptureMode CurrentCapture => fallbackDxgi ? CaptureMode.Dxgi : CaptureSource.Resolve(settings.Capture);
    private bool fallbackDxgi;

    private void UpdateToolsExclusion() => toolsExclusion?.Set(
        (running || pendingSnapshot != null) && CurrentCapture == CaptureMode.Dxgi);

    private void ChangeCapture(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!initialized || applyingUi || CapturePicker.SelectedIndex < 0) return;
        settings.Capture = (CaptureMode)CapturePicker.SelectedIndex;
        fallbackDxgi = false;
        timer.Detach();
        ClearMetrics();
        UpdateToolsExclusion();
        if (running) _ = CaptureBorder.RequestAsync(settings.Capture);
        SaveSettings();
    }

    private string CaptureDetails()
    {
        if (CurrentCapture == CaptureMode.Dxgi)
        {
            string mode = fallbackDxgi ? L("DXGI (резерв)", "DXGI (fallback)") : "DXGI";
            if (toolsExclusion is not { Requested: true }) return mode;
            return mode + (toolsExclusion.Applied
                ? L(" · Диагностика исключена из захвата", " · Tools excluded from capture")
                : L(" · Перемести диагностику за пределы игры", " · Move Tools outside the game") +
                    (toolsExclusion.Error != 0 ? $" (Win32 {toolsExclusion.Error})" : ""));
        }
        return CaptureBorder.State switch
        {
            CaptureBorder.Permission.Allowed when frameSource.BorderRequested =>
                L("WGC · Запрошен захват без рамки", "WGC · Borderless capture requested"),
            CaptureBorder.Permission.Pending => L("WGC · Запрос разрешения", "WGC · Asking for permission"),
            CaptureBorder.Permission.Denied => L("WGC · Windows запретила скрывать рамку", "WGC · Border removal denied"),
            CaptureBorder.Permission.Unavailable => L("WGC · Разрешение на скрытие рамки недоступно", "WGC · Border permission unavailable"),
            _ => CaptureBorder.Supported ? "WGC" : L("WGC · Системная рамка", "WGC · System border")
        };
    }

    private void UpdateModeHint() => ModeHint.Text = settings.Mode switch
    {
        ScanMode.Economy => L("До 30 проверок/с. Снижает нагрузку.", "Up to 30 checks/s. Lower resource use."),
        ScanMode.Fast => L("До 60 проверок/с. Повышенная нагрузка на ПК.",
            "Up to 60 checks/s. Higher resource use."),
        _ => L("До 60 проверок/с для коротких событий.", "Up to 60 checks/s for brief events.")
    };

    private void ChangeMode(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!initialized || applyingUi || ModePicker.SelectedIndex < 0) return;
        settings.Mode = battle.Mode = (ScanMode)ModePicker.SelectedIndex;
        UpdateModeHint();
        ClearMetrics();
        UpdateInterval();
        SaveSettings();
    }

    private byte[]? ReadPatch(PixelBox box)
    {
        // Most cards use the same search region.
        if (patchFound && lastPatch == box)
            return lastPixels;

        long at = counters == null ? 0 : Stopwatch.GetTimestamp();
        var pixels = frameSource.ReadGray(box);
        lastPatch = box;
        lastPixels = pixels;
        counters?.AddRead(box, at);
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
        followingRoblox = false;
        timer.Detach();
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
        fallbackDxgi = false;
        UpdateToolsExclusion();
        _ = CaptureBorder.RequestAsync(settings.Capture);
        UpdateInterval(idle: true);
        timer.Start();
        sessionTimer.Start();
        RefreshControls();
        ShowState("Switch");
    }

    private void StopRun()
    {
        running = preview = false;
        fallbackDxgi = false;
        UpdateToolsExclusion();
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
        lastMatch = null;
        CloseCapture();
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
            CloseCapture();
            UpdateInterval(idle: true);
            ClearMetrics();
            ShowState("JoinWait");
            return;
        }

        // Only carry an existing Roblox session across a click on its pinned diagnostics.
        // Opening Tools from another app must never start window recognition.
        if (!focused && !(followingRoblox && toolsWindow is { IsActive: true, Topmost: true }))
        {
            CloseCapture();
            WaitForRoblox("Switch");
            return;
        }
        followingRoblox = true;

        if (!timer.TryFrame(window, bounds, settings.Capture, out var frameStatus))
        {
            UpdateInterval();
            return;
        }
        if (frameSource.Active != CurrentCapture)
        {
            fallbackDxgi = frameSource.Active == CaptureMode.Dxgi;
            UpdateToolsExclusion();
            ClearMetrics();
            if (fallbackDxgi && toolsExclusion != null) return; // acquired before Tools was excluded
        }
        long started = Stopwatch.GetTimestamp();
        captureTime = clock.Elapsed;
        counters?.Capture(frameStatus, frameSource.Discarded, timer.AcquireMs, timer.Missed);
        if (frameStatus == FrameStatus.Unavailable)
        {
            WaitForRoblox("FrameWait");
            return;
        }
        if (frameStatus == FrameStatus.Unchanged)
            battle.AdvanceTime(captureTime);
        else
        {
            if (pendingSnapshot is { Task.IsCompleted: false } request)
                request.TrySetResult(ToSnapshot(frameSource.ReadColor(bounds), bounds));
            patchFound = false;
            frameMatches.Clear();
            counters?.Frame();
            battle.Observe(captureTime, match);
        }
        if (metrics.Record(started, frameStatus == FrameStatus.Ready))
            Performance.Text = T(CurrentCapture == CaptureMode.Wgc ? "WindowCapture" : "DesktopCapture") + " · " + F("Stats", metrics.Rate, metrics.P95);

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
                // Leaving a fight can select the very same file. LoadTrack then reuses
                // the decoder, so stop the old playback explicitly on that edge.
                if (phaseChanged && navigationPlayback == NavigationArea.None)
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
        timer.Rate = idle ? 15 : battle.CaptureRate;
    }

    private void ClearMetrics()
    {
        if (counters != null && metrics.PollRate > 0) counters = new();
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

        long at = counters == null ? 0 : Stopwatch.GetTimestamp();
        matched = profile.Match(cue, bounds, readPatch);
        counters?.AddCheck(boss, cue, at);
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
        timer.Dispose();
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

        if (settingsChanged)
            SaveSettings();
        tray?.Dispose();
        base.OnClosed(e);
    }
}
