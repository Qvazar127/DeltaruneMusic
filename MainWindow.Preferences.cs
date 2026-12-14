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
        recognition.Clear();
        RefreshPlaybackTargets();

        applyingUi = true;
        VolumeSlider.Value = Math.Round(settings.Volume * 100);
        VolumeValue.Text = $"{VolumeSlider.Value:F0}%";
        battle.Mode = settings.Mode;
        RefreshMode();
        applyingUi = false;
        track.Volume = settings.Volume;
        battle.PauseAfterPapyrusBones = settings.PauseAfterPapyrusBones;
        battle.KeepAsrielTrack = settings.KeepAsrielTrack;
    }

    private void RefreshPlaybackTargets(bool prepareAudio = true)
    {
        retryTrackAt = TimeSpan.Zero;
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
        int area = Math.Max(0, NavigationPicker.SelectedIndex);
        foreach (string key in UiText.Keys)
            Resources[key] = T(key);
        ApplyTheme();
        ToolsButton.Content = L("Диагностика", "Tools");
        CancelConfig.Content = L("Отмена", "Cancel");
        Title = T("WindowTitle") + " v" + App.VersionText;

        RefreshBossPicker(selection);
        applyingUi = true;
        RefreshMode();
        LanguagePicker.ItemsSource = new[] { "Русский", "English" };
        LanguagePicker.SelectedIndex = settings.English ? 1 : 0;
        ThemePicker.ItemsSource = new[] { T("Dark"), T("Light") };
        ThemePicker.SelectedIndex = settings.LightTheme ? 1 : 0;
        NavigationPicker.ItemsSource = new[] { T("NavMenu"), T("NavParty"), T("NavShop") };
        NavigationPicker.SelectedIndex = area;
        applyingUi = false;
        RefreshPhasePicker(phase);
        RefreshHotkeyPresentation();
        ClearMetrics();
        RenderState();
        RenderMessage();
        RefreshCues();
        RefreshControls();
    }

    private void ApplyTheme()
    {
        SetBrush("Canvas", "#111019", "#F3F1F8");
        SetBrush("Panel", "#1A1825", "#FFFFFF");
        SetBrush("Field", "#231F33", "#F6F3FB");
        SetBrush("Line", "#3C3550", "#DFD8EB");
        SetBrush("Ink", "#F8F2FF", "#241C35");
        SetBrush("Muted", "#BDB2CF", "#615672");
        SetBrush("Accent", "#F095CD", "#8A306F");
        SetBrush("AccentInk", "#27102A", "#FFFFFF");
        SetBrush("Highlight", "#40304B", "#EFE0EF");
    }

    private void SetBrush(string key, string dark, string light)
    {
        var color = (Color)ColorConverter.ConvertFromString(settings.LightTheme ? light : dark);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Resources[key] = brush;
    }

    private void SelectLanguage(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized || applyingUi || LanguagePicker.SelectedIndex < 0)
            return;
        settings.English = LanguagePicker.SelectedIndex == 1;
        bool reopen = toolsWindow != null;
        toolsWindow?.Close();
        ApplyPresentation();
        SaveSettings();
        if (reopen) ShowTools(this, new RoutedEventArgs());
    }

    private void SelectTheme(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized || applyingUi || ThemePicker.SelectedIndex < 0)
            return;
        settings.LightTheme = ThemePicker.SelectedIndex == 1;
        bool reopen = toolsWindow != null;
        toolsWindow?.Close();
        ApplyTheme();
        if (reopen) ShowTools(this, new RoutedEventArgs());
        SaveSettings();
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
        if (preview)
            StopRun();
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
            imported.LightTheme = settings.LightTheme;
            imported.TrayOnMinimize = settings.TrayOnMinimize;
            imported.CheckReleases = settings.CheckReleases;
            imported.ReleaseRepository = settings.ReleaseRepository;
            imported.AutoplayHotkey = settings.AutoplayHotkey;
            imported.AutoplayHotkeyMigrated = settings.AutoplayHotkeyMigrated;
            imported.CaptureHotkey = settings.CaptureHotkey;
            settings.Save();
            File.Copy(Settings.Path, Settings.Path + ".before-import.json", overwrite: true);
            imported.Save();
            StopRun();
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
        Editor.IsEnabled = ToolsButton.IsEnabled = ThemePicker.IsEnabled = LanguagePicker.IsEnabled = !busy;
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
