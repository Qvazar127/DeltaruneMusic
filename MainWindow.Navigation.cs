using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace DeltaruneMusic;

public partial class MainWindow
{
    private NavigationArea EditingArea => (NavigationArea)(Math.Max(0, NavigationPicker.SelectedIndex) + 1);

    private void SelectNavigation(object sender, RoutedEventArgs e)
    {
        if (!initialized || applyingUi)
            return;
        if (preview && previewNavigation)
            StopRun();
        RefreshNavigationControls();
    }

    private void ChooseNavigationTrack(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = T("AudioFilter") };
        if (dialog.ShowDialog(this) != true)
            return;
        if (preview)
            StopRun();
        settings.SetNavigationTrack(EditingArea, dialog.FileName);
        RefreshPlaybackTargets();
        SaveSettings();
        RefreshNavigationControls();
        Notify("TrackPicked", Path.GetFileName(dialog.FileName));
    }

    private void RemoveNavigationTrack(object sender, RoutedEventArgs e)
    {
        if (preview)
            StopRun();
        settings.SetNavigationTrack(EditingArea, null);
        RefreshPlaybackTargets();
        SaveSettings();
        RefreshNavigationControls();
        Notify("TrackRemoved");
    }

    private void PreviewNavigationTrack(object sender, RoutedEventArgs e) =>
        PreviewAudio(settings.GetNavigationPlaybackTrack(EditingArea), navigation: true);

    private void RefreshNavigationControls()
    {
        var area = EditingArea;
        bool assigned = !string.IsNullOrWhiteSpace(settings.GetNavigationTrack(area));
        string? path = settings.GetNavigationPlaybackTrack(area);
        bool exists = File.Exists(path);
        NavigationTrackLabel.Text = string.IsNullOrWhiteSpace(path) ? T("NoTrack")
            : !exists ? F("MissingTrack", Path.GetFileName(path))
            : assigned ? Path.GetFileName(path) : F("FromMenu", Path.GetFileName(path));
        NavigationTrackLabel.ToolTip = path;
        NavigationRemoveButton.IsEnabled = assigned;
        NavigationPreviewButton.IsEnabled = exists && !running;
        NavigationPreviewButton.Content = T(preview && previewNavigation ? "StopPreview" : "Preview");
    }

    private static readonly TimeSpan NavigationFadeDuration = TimeSpan.FromMilliseconds(250);
    private NavigationArea navigationPlayback;
    private TrackPlayer? fadingMenuTrack;
    private bool navigationFadePending;
    private string? fadingMenuPath;

    private bool PlayNavigationAudio()
    {
        var area = battle.Area;
        if (area == NavigationArea.None)
        {
            if (navigationPlayback != NavigationArea.None)
            {
                ReleaseMenuFade();
                track.Pause();
            }
            else
                track.Stop();
            return false;
        }

        var path = settings.GetNavigationPlaybackTrack(area);
        if (navigationPlayback == NavigationArea.None)
            ReleaseMenuFade();
        else if (navigationFadePending && fadingMenuTrack is { Available: true } previous &&
                 string.Equals(path, fadingMenuPath, StringComparison.OrdinalIgnoreCase))
        {
            // The user returned before the next decoder opened. Keep the current position.
            AdoptTrack(previous, fadingMenuPath);
            fadingMenuTrack = null;
            fadingMenuPath = null;
            navigationFadePending = false;
        }
        else if (!navigationFadePending && area != navigationPlayback && track.Available &&
                 !string.Equals(path, loadedTrack, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
        {
            MoveTrackToFade();
            navigationFadePending = true;
        }

        if (string.IsNullOrEmpty(path) || !LoadTrack(path))
        {
            ReleaseMenuFade();
            track.Stop();
            navigationPlayback = NavigationArea.None;
            return false;
        }

        if (navigationFadePending)
        {
            // Keep the old section audible while the next decoder opens.
            if (track.Ready)
            {
                fadingMenuTrack?.FadeOutAndDispose(NavigationFadeDuration);
                track.FadeIn(NavigationFadeDuration);
                navigationFadePending = false;
            }
        }
        else
        {
            if (navigationPlayback == NavigationArea.None)
                track.Stop();
            track.Play();
        }

        navigationPlayback = area;
        ShowState(area switch
        {
            NavigationArea.Party => "NavParty",
            NavigationArea.Shop => "NavShop",
            _ => "NavMenu"
        });
        return true;
    }

    private void FadeMenuForFight()
    {
        if (navigationFadePending)
        {
            // The old section is still audible. The new decoder never began playing.
            track.Dispose();
            loadedTrack = null;
            navigationFadePending = false;
        }
        else
            MoveTrackToFade();

        fadingMenuTrack?.FadeOutAndDispose(TimeSpan.FromMilliseconds(500));
        navigationPlayback = NavigationArea.None;
    }

    private void MoveTrackToFade()
    {
        ReleaseMenuFade();
        fadingMenuTrack = track;
        fadingMenuPath = loadedTrack;
        fadingMenuTrack.Error -= OnTrackError;

        track = new TrackPlayer { Volume = settings.Volume };
        track.Error += OnTrackError;
        loadedTrack = null;
    }

    private void ReleaseMenuFade()
    {
        fadingMenuPath = null;
        fadingMenuTrack?.Dispose();
        fadingMenuTrack = null;
        navigationFadePending = false;
    }
}
