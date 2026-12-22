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
    private readonly PlaybackEngine playback;
    private TrackPlayer CurrentTrack => playback.Current;
    private readonly FrameAnalyzer analyzer;
    private readonly BossSession battle = new();
    private readonly CaptureMetrics metrics = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly FrameClock timer;
    private readonly DispatcherTimer sessionTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private Settings settings = new();
    private Cue[] visibleCues = Cues;
    private HwndSource? source;
    private IntPtr activeRoblox;
    private bool followingRoblox;
    private uint activeRobloxProcess;
    private TaskCompletionSource<BitmapSource?>? pendingSnapshot;

    private bool running;
    private bool preview;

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
        timer = new FrameClock(Dispatcher, ProcessFrame, frameSource);
        analyzer = new FrameAnalyzer(frameSource.ReadGray);
        playback = new PlaybackEngine(battle, settings, clock);
        playback.Status += ShowState;
        Loaded += StartServices;
        InitializeComponent();
        LoadTextures();
        AlignPixels(this);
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
        playback.Error += OnTrackError;

        initialized = true;
        sessionTimer.Tick += CheckRobloxSession;
        RefreshCues();
        RefreshControls();

        var area = SystemParameters.WorkArea;
        MinHeight = Math.Min(MinHeight, area.Height);
        MinWidth = Math.Min(MinWidth, area.Width);
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
        previewClock.Tick += UpdatePreview;
        IsVisibleChanged += (_, _) => UpdateMeter();
        Closed += (_, _) => { previewClock.Stop(); waveformJob?.Cancel(); };
    }

    private void OnTrackError(string error)
    {
        if (preview)
        {
            previewClock.Stop();
            preview = false;
            RefreshControls();
        }
        Notify("MediaError", error);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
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
        StopPlayback();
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

    private void SelectTrackPhase(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!initialized || applyingUi)
            return;
        if (preview)
            StopPlayback();
        RefreshControls();
    }

    private void ChooseTrack(object sender, RoutedEventArgs e)
    {
        if (EditingArea != NavigationArea.None) { ChooseNavigationTrack(sender, e); return; }
        var dialog = new OpenFileDialog { Filter = T("AudioFilter") };
        if (dialog.ShowDialog(this) != true)
            return;

        if (preview)
            StopPlayback();
        var boss = EditingBoss;
        settings.SetPhaseTrack(boss, EditingPhase, dialog.FileName);
        RefreshPlaybackTargets();

        Notify("TrackPicked", boss);
        SaveSettings();
        RefreshControls();
    }

    private void ChangeVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!initialized || applyingUi)
            return;
        Speaker.Opacity = e.NewValue == 0 ? .4 : 1;
        settings.Volume = e.NewValue / 100;
        VolumeValue.Text = $"{e.NewValue:F0}%";
        playback.ApplyVolume();
        settingsChanged = true;
    }

    private string ModeName => settings.Mode switch
    {
        ScanMode.Economy => L("Эконом", "Economy"),
        ScanMode.Fast => L("Быстрый", "Fast"),
        _ => L("Баланс", "Balanced")
    };

    private void RefreshScanMode()
    {
        ModePicker.ItemsSource = settings.English
            ? new[] { "Economy", "Balanced", "Fast" }
            : new[] { "Эконом", "Баланс", "Быстрый" };
        ModePicker.SelectedIndex = (int)settings.Mode;
        UpdateModeHint();
        string autoMode = CaptureSource.Resolve(CaptureMode.Auto) == CaptureMode.Wgc ? "WGC" : "DXGI";
        CapturePicker.ItemsSource = new[] { L("Авто", "Auto") + $" ({autoMode})", T("DesktopCapture"), T("WindowCapture") };
        CapturePicker.SelectedIndex = (int)settings.Capture;
        UpdateCaptureHint();
        CapturePicker.ToolTip = L("Авто выбирает DXGI на Windows 10 и WGC на Windows 11. При сбое WGC в режиме авто используется DXGI. DXGI видит монитор, WGC — только окно игры.",
            "Auto uses DXGI on Windows 10 and WGC on Windows 11. Auto falls back to DXGI if WGC fails. DXGI sees the monitor. WGC captures the game window only.");
    }

    private CaptureMode CurrentCapture => fallbackDxgi ? CaptureMode.Dxgi : CaptureSource.Resolve(settings.Capture);
    private bool fallbackDxgi;

    private void UpdateToolsExclusion() => toolsExclusion?.Set(
        excludeToolsFromCapture && (running || pendingSnapshot != null) && CurrentCapture == CaptureMode.Dxgi);

    private void ChangeCapture(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!initialized || applyingUi || CapturePicker.SelectedIndex < 0) return;
        settings.Capture = (CaptureMode)CapturePicker.SelectedIndex;
        UpdateCaptureHint();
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
            if (toolsExclusion is { Requested: false, Applied: true })
                return mode + L(" · Закрой и снова открой диагностику для записи", " · Reopen Tools to restore recording");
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

    private void UpdateCaptureHint() => CaptureModeHint.Text = CaptureSource.Resolve(settings.Capture) == CaptureMode.Wgc
        ? L("Видит только окно Roblox.", "Captures only the Roblox window.")
        : L("Не перекрывайте окно Roblox, иначе захват может сбоить.", "Keep the Roblox window uncovered so capture works properly.");

    private void UpdateModeHint() => ModeHint.Text = settings.Mode switch
    {
        ScanMode.Economy => L("До 30 проверок/с. Снижает нагрузку.", "Up to 30 checks/s. Lower resource use."),
        ScanMode.Fast => L("До 60 проверок/с. Повышенная нагрузка на ПК.",
            "Up to 60 checks/s. Higher resource use."),
        _ => L("До 60 проверок/с.", "Up to 60 checks/s.")
    };

    private void OnScanModeChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!initialized || applyingUi || ModePicker.SelectedIndex < 0) return;
        settings.Mode = battle.Mode = (ScanMode)ModePicker.SelectedIndex;
        UpdateModeHint();
        ClearMetrics();
        UpdateInterval();
        SaveSettings();
    }

    private void RefreshControls()
    {
        bool custom = settings.CustomBosses.ContainsKey(EditingBoss);
        ProfileHeading.Text = T(custom ? "CustomProfile" : "ProfilesHeading");
        ProfileHint.Text = custom ? T("CustomWorkflow") : "";
        CustomBossActions.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        RefreshInterruptionSetting();
        bool nav = EditingArea != NavigationArea.None;
        CustomBanner.Visibility = !nav && custom ? Visibility.Visible : Visibility.Collapsed;
        AreaCard.Visibility = nav ? Visibility.Visible : Visibility.Collapsed;
        if (nav)
        {
            AreaName.Text = T(EditingArea switch { NavigationArea.Menu => "NavMenu", NavigationArea.Shop => "NavShop", _ => "NavParty" });
            AreaHint.Text = EditingArea == NavigationArea.Menu
                ? L("Этот трек также играет в парти и магазине, если для них не выбрана своя музыка.",
                    "This track also plays in the party and shop unless you choose a separate track for them.")
                : L("Оставь трек пустым, чтобы продолжала играть музыка меню.",
                    "Leave the track empty to keep the menu music playing.");
        }
        SamplesCard.Visibility = nav ? Visibility.Collapsed : Visibility.Visible;
        SettingsCard.Visibility = !nav && Advanced.IsExpanded ? Visibility.Collapsed : Visibility.Visible;
        TrackPhasePicker.Visibility = !nav && settings.PhaseCount(EditingBoss) > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (nav) DisableTrackInterruption.Visibility = Visibility.Collapsed;
        string? path = CurrentFile;
        string? key = WaveCache.FileKey(path);
        bool hasTrack = key != null;
        bool assigned = !string.IsNullOrWhiteSpace(nav ? settings.GetNavigationTrack(EditingArea)
            : settings.GetAssignedTrack(EditingBoss, EditingPhase));
        TrackLabel.Text = string.IsNullOrWhiteSpace(path) ? T("NoTrack")
            : !hasTrack ? F("MissingTrack", Path.GetFileName(path))
            : assigned ? Path.GetFileNameWithoutExtension(path)
            : F(nav ? "FromMenu" : EditingPhase == MusicPhase.One ? "FromSpamton" : "FromPhase", Path.GetFileName(path));
        TrackLabel.ToolTip = path;
        RemoveTrackButton.IsEnabled = assigned;
        PickMusic.Content = assigned ? L("Сменить трек","Change track") : T("PickTrack");
        RunPlayIcon.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        RunStopIcon.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        RunTitle.Text = running ? L("Выключить","Disable") : L("Включить","Enable");
        PreviewButton.IsEnabled = hasTrack && !running;
        bool showPause = preview && !CurrentTrack.Paused;
        PlayIcon.Visibility = showPause ? Visibility.Collapsed : Visibility.Visible;
        PauseIcon.Visibility = showPause ? Visibility.Visible : Visibility.Collapsed;
        PreviewButton.ToolTip = showPause ? L("Пауза","Pause") : T("Preview");
        UpdateWave(path, key);
        UpdateMeter();
        if (!running)
        {
            ShowState(!preview ? "Off" : CurrentTrack.Paused ? "PreviewPaused" : "PreviewState");
            if (preview)
                Message.Text = Path.GetFileName(path);
            else if (messageKey == "Ready")
                Message.Text = hasTrack ? L("Готов к запуску", "Ready to start")
                    : nav ? L("Выбери трек", "Choose a track") : T("Ready");
            else RenderMessage();
        }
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
        StatusIcon.SetSource(null);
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
        playback.Dispose();

        if (settingsChanged)
            SaveSettings();
        tray?.Dispose();
        base.OnClosed(e);
    }
}
