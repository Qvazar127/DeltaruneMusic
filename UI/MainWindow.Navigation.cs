using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace DeltaruneMusic;

public partial class MainWindow
{
    private NavigationArea EditingArea;

    private void ChooseNavigationTrack(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = T("AudioFilter") };
        if (dialog.ShowDialog(this) != true)
            return;
        if (preview)
            StopPlayback();
        settings.SetNavigationTrack(EditingArea, dialog.FileName);
        RefreshPlaybackTargets();
        SaveSettings();
        RefreshControls();
        Notify("TrackPicked", Path.GetFileName(dialog.FileName));
    }

    private void RemoveNavigationTrack(object sender, RoutedEventArgs e)
    {
        if (preview)
            StopPlayback();
        settings.SetNavigationTrack(EditingArea, null);
        RefreshPlaybackTargets();
        SaveSettings();
        RefreshControls();
        Notify("TrackRemoved");
    }
}
