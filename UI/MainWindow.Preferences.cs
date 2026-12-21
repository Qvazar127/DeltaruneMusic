using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace DeltaruneMusic;

public partial class MainWindow
{
    private bool applyingUi;
    private bool showingInterruptionSetting;
    private bool workingWithConfig;
    private string? stateKey;
    private BossId? stateBoss;
    private MusicPhase? statePhase;
    private string messageKey = "Ready";
    private object[] messageArgs = [];

    private string T(string key) => UiText.Get(key, settings.English);

    private string F(string key, params object[] args) =>
        string.Format(CultureInfo.GetCultureInfo(settings.English ? "en-US" : "ru-RU"), T(key), args);

    private void ApplySettings()
    {
        RefreshPlaybackTargets();

        applyingUi = true;
        VolumeSlider.Value = Math.Round(settings.Volume * 100);
        Speaker.Opacity = settings.Volume == 0 ? .4 : 1;
        VolumeValue.Text = $"{VolumeSlider.Value:F0}%";
        battle.Mode = settings.Mode;
        RefreshScanMode();
        applyingUi = false;
        playback.ApplyVolume();
        battle.PauseAfterPapyrusBones = settings.PauseAfterPapyrusBones;
        battle.KeepAsrielTrack = settings.KeepAsrielTrack;
    }

    private void RefreshPlaybackTargets(bool prepareAudio = true)
    {
        playback.Configure(settings);
        battle.SetCustomProfiles(settings.ReadyCustomBosses());
        var bosses = settings.AllBosses().Where(boss =>
            Enumerable.Range(0, settings.PhaseCount(boss)).Any(index =>
                !string.IsNullOrWhiteSpace(settings.GetPlaybackTrack(boss, (MusicPhase)index)))).ToHashSet();
        NavigationArea[] navigation = [NavigationArea.Menu, NavigationArea.Party, NavigationArea.Shop];
        var areas = navigation.Where(area => !string.IsNullOrWhiteSpace(settings.GetNavigationPlaybackTrack(area))).ToHashSet();
        battle.SetPlaybackTargets(bosses, areas);
        if (prepareAudio)
            PrepareAssignedOgg();
    }

    private void PrepareAssignedOgg()
    {
        _ = OggPrefixCache.PrepareAssigned(new[] { settings.GetNavigationTrack(NavigationArea.Menu), settings.GetBattleTrack(EditingBoss) }
            .Concat(settings.NavigationTracks.Values)
            .Concat(settings.AllBosses().SelectMany(boss => Enumerable.Range(0, settings.PhaseCount(boss))
                .Select(phase => settings.GetAssignedTrack(boss, (MusicPhase)phase)))));
    }

    private void ApplyPresentation()
    {
        var selection = selectedBoss;
        int phase = Math.Max(0, TrackPhasePicker.SelectedIndex);
        foreach (string key in UiText.Keys)
            Resources[key] = T(key);
        if (!Resources.Contains("Canvas")) InitializePalette();
        ToolsButton.Content = "Tools";
        PlayerCaption.Text = L("Плеер","Player");
        SearchHint.Text = L("Поиск босса","Search bosses");
        AddBossButton.Content = L("+  Свой босс","+  Custom boss");
        LoadHint.Text = L("Выбери конфиг, чтобы восстановить профили и кадры. Перед загрузкой плеер сохранит копию текущих настроек.", "Choose a config to restore profiles and samples. The player backs up your current settings before importing.");
        CancelConfig.Content = L("Отмена", "Cancel");
        Title = T("WindowTitle") + " v" + App.VersionText;

        RefreshBossPicker(selection);
        applyingUi = true;
        RefreshScanMode();
        applyingUi = false;
        RefreshPhasePicker(phase);
        RefreshHotkeyPresentation();
        ClearMetrics();
        RenderState();
        RenderMessage();
        RefreshCues();
        RefreshControls();
    }

    private void InitializePalette()
    {
        SetBrush("Canvas", "#202123");
        SetBrush("Sidebar", "#1C1D1F");
        SetBrush("Chrome", "#191A1C");
        SetBrush("Panel", "#28292C");
        SetBrush("Field", "#212225");
        SetBrush("Line", "#505054");
        SetBrush("Divider", "#39393D");
        SetBrush("Ink", "#F5F3FB");
        SetBrush("Muted", "#B6B5B9");
        SetBrush("Accent", "#FFD48D");
        SetBrush("WaveMuted", "#72583A");
        SetBrush("AccentInk", "#211D1B");
        SetBrush("Highlight", "#40352A");
    }

    private void SetBrush(string key, string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        Resources[key] = brush;
    }

    private void RefreshPhasePicker(int index)
    {
        int count = settings.PhaseCount(EditingBoss);
        applyingUi = true;
        TrackPhasePicker.ItemsSource = Enumerable.Range(0, count)
            .Select(i => PhaseLabel(EditingBoss, (MusicPhase)i)).ToArray();
        TrackPhasePicker.SelectedIndex = Math.Min(index, count - 1);
        TrackPhasePicker.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        applyingUi = false;
    }

    private void RefreshInterruptionSetting()
    {
        var boss = EditingBoss;
        DisableTrackInterruption.Visibility = boss is BossId.Asriel or BossId.Papyrus ? Visibility.Visible : Visibility.Collapsed;
        DisableTrackInterruption.ToolTip = boss == BossId.Asriel ? T("AsrielBreakHint") : null;
        showingInterruptionSetting = true;
        DisableTrackInterruption.IsChecked = boss switch
        {
            BossId.Asriel => settings.KeepAsrielTrack,
            BossId.Papyrus => !settings.PauseAfterPapyrusBones,
            _ => false
        };
        showingInterruptionSetting = false;
    }

    private void ChangeTrackInterruption(object sender, RoutedEventArgs e)
    {
        if (!initialized || showingInterruptionSetting)
            return;
        bool keep = DisableTrackInterruption.IsChecked == true;
        switch (EditingBoss)
        {
            case BossId.Papyrus:
                settings.PauseAfterPapyrusBones = !keep;
                battle.PauseAfterPapyrusBones = !keep;
                break;
            case BossId.Asriel:
                settings.KeepAsrielTrack = keep;
                battle.KeepAsrielTrack = keep;
                RefreshPlaybackTargets(prepareAudio: false);
                break;
            default:
                return;
        }
        SaveSettings();
    }

    private void RemoveTrack(object sender, RoutedEventArgs e)
    {
        if (EditingArea != NavigationArea.None) { RemoveNavigationTrack(sender, e); return; }
        if (preview)
            StopPlayback();
        settings.SetPhaseTrack(EditingBoss, EditingPhase, null);
        RefreshPlaybackTargets();
        Notify("TrackRemoved");
        SaveSettings();
        RefreshControls();
    }

    private void ShowState(string key, BossId? boss = null, MusicPhase? phase = null)
    {
        if (stateKey == key && stateBoss == boss && statePhase == phase)
            return;
        stateKey = key;
        stateBoss = boss;
        statePhase = phase;
        RenderState();
    }

    private void RenderState()
    {
        if (stateKey is null)
            return;
        RunState.Text = stateBoss is { } boss
            ? F(stateKey, settings.BossName(boss), PhaseLabel(boss, statePhase ?? MusicPhase.One))
            : T(stateKey);
    }

    private void Notify(string key, params object[] args)
    {
        messageKey = key;
        messageArgs = args;
        RenderMessage();
    }

    private void RenderMessage() => Message.Text = F(messageKey, messageArgs.Select(arg => arg switch
    {
        BossId boss => settings.BossName(boss),
        Cue cue => CueLabel(cue),
        _ => arg
    }).ToArray());

    private async void ExportConfig(object sender, RoutedEventArgs e)
    {
        if (workingWithConfig)
            return;
        var dialog = new SaveFileDialog
        {
            Filter = T("ConfigFilter"), DefaultExt = ProfileArchive.Extension, AddExtension = true,
            FileName = "DeltaruneMusic"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        bool includesAudio = IncludeConfigAudio.IsChecked == true;
        SetConfigBusy(true);
        Notify("Exporting");
        try
        {
            byte[] snapshot = JsonSerializer.SerializeToUtf8Bytes(settings, Settings.Json);
            string destination = dialog.FileName;
            await Task.Run(() => ProfileArchive.ExportSnapshot(destination, snapshot, includesAudio, transfer));
            Notify(includesAudio ? "Exported" : "SavedWithoutAudio");
        }
        catch (OperationCanceledException) { Message.Text = L("Операция отменена", "Cancelled"); }
        catch (Exception ex) when (IsConfigError(ex))
        {
            ReportConfigError(ex);
        }
        finally { SetConfigBusy(false); }
    }

    private async void ImportConfig(object sender, RoutedEventArgs e)
    {
        if (workingWithConfig)
            return;
        var dialog = new OpenFileDialog { Filter = T("ConfigLoadFilter") };
        if (dialog.ShowDialog(this) != true)
            return;

        SetConfigBusy(true);
        Notify("Importing");
        try
        {
            string audioRoot = Path.Combine(Path.GetDirectoryName(Settings.Path)!, "Imports");
            var result = await Task.Run(() => ProfileArchive.ReadProfile(dialog.FileName, audioRoot, transfer));
            var imported = result.Settings;
            if (!result.IncludesAudio)
                imported.RestoreLocalTracks(settings);
            imported.English = settings.English;
            imported.Mode = settings.Mode;
            imported.Capture = settings.Capture;
            imported.PinDiagnostics = settings.PinDiagnostics;
            imported.TrayOnMinimize = settings.TrayOnMinimize;
            imported.CheckReleases = settings.CheckReleases;
            imported.ReleaseRepository = settings.ReleaseRepository;
            imported.AutoplayHotkey = settings.AutoplayHotkey;
            imported.AutoplayHotkeyMigrated = settings.AutoplayHotkeyMigrated;
            imported.CaptureHotkey = settings.CaptureHotkey;
            settings.Save();
            File.Copy(Settings.Path, Settings.Path + ".before-import.json", overwrite: true);
            imported.Save();
            StopPlayback();
            settings = imported;
            settingsChanged = false;
            ApplySettings();
            RefreshBossPicker(selectedBoss);
            RefreshPhasePicker(0);
            Advanced.IsExpanded = settings.CustomBosses.ContainsKey(selectedBoss);
            RefreshCues();
            RefreshControls();
            Notify(result.IncludesAudio ? "Imported" : "LoadedWithoutAudio");
        }
        catch (OperationCanceledException) { Message.Text = L("Операция отменена", "Cancelled"); }
        catch (Exception ex) when (IsConfigError(ex))
        {
            ReportConfigError(ex);
        }
        finally { SetConfigBusy(false); }
    }

    private void SetConfigBusy(bool busy)
    {
        workingWithConfig = busy;
        if (toolsWindow != null) toolsWindow.IsEnabled = !busy;
        Editor.IsEnabled = ToolsButton.IsEnabled = PlayerTab.IsEnabled = ConfigTab.IsEnabled = !busy;
        RunButton.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        CancelConfig.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy)
        {
            transfer = new Transfer(new Progress<long>(bytes =>
            {
                if (workingWithConfig) CancelConfig.Content = L("Отмена", "Cancel") + $" · {bytes / 1048576} MiB";
            }));
            CancelConfig.Content = L("Отмена", "Cancel");
        }
        else
        {
            transfer = null;
            if (closeRequested) Close();
        }
    }

    private static bool IsConfigError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException;

    private void ReportConfigError(Exception ex)
    {
        if (ex is InvalidDataException or JsonException)
            Notify("BadConfig");
        else
            Notify("ConfigError", ex.Message);
    }
}
