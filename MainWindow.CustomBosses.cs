using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeltaruneMusic;

public partial class MainWindow
{
    private sealed record BossChoice(BossId? Boss, string Label)
    {
        public override string ToString() => Label;
    }

    private BossId selectedBoss = Bosses.DisplayOrder[0];

    private void RefreshBossPicker(BossId selection)
    {
        var choices = settings.AllBosses().Select(boss => new BossChoice(boss, settings.BossName(boss)))
            .Append(new BossChoice(null, T("AddBoss"))).ToArray();
        int index = Math.Max(0, Array.FindIndex(choices, choice => choice.Boss == selection));
        selectedBoss = choices[index].Boss ?? BossId.Sans;
        applyingUi = true;
        BossPicker.ItemsSource = choices;
        BossPicker.SelectedIndex = index;
        applyingUi = false;
    }

    private void EditSelectedBoss(object sender, RoutedEventArgs e)
    {
        if (settings.CustomBosses.ContainsKey(EditingBoss))
            EditCustomBoss(EditingBoss);
    }

    private void DeleteSelectedBoss(object sender, RoutedEventArgs e)
    {
        var boss = EditingBoss;
        if (!settings.CustomBosses.ContainsKey(boss) ||
            MessageBox.Show(this, F("AskDeleteBoss", settings.BossName(boss)), Title,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        StopRun();
        settings.RemoveCustomBoss(boss);
        recognition.Remove(boss);
        RefreshPlaybackTargets();
        RefreshBossPicker(Bosses.DisplayOrder[0]);
        RefreshPhasePicker(0);
        Advanced.IsExpanded = false;
        Markers.SelectedIndex = 0;
        RefreshCues();
        RefreshControls();
        Notify("BossDeleted");
        SaveSettings();
    }

    private void EditCustomBoss(BossId? boss)
    {
        var current = boss is { } id ? settings.CustomBosses.GetValueOrDefault(id) : null;
        var dialog = new CustomBossEditor(this, current, T);
        if (dialog.ShowDialog() != true)
            return;

        StopRun();
        var saved = settings.SaveCustomBoss(boss, dialog.Result);
        RefreshRecognition(saved, prepareAudio: true);
        RefreshBossPicker(saved);
        RefreshPhasePicker(0);
        Advanced.IsExpanded = true;
        Markers.SelectedIndex = 0;
        RefreshCues();
        RefreshControls();
        Notify(boss is null ? "Created" : "Updated");
        SaveSettings();
    }

    private void RefreshRecognition(BossId boss, bool prepareAudio = false)
    {
        recognition.Remove(boss);
        RefreshPlaybackTargets(prepareAudio);
    }

    private string PhaseLabel(BossId boss, MusicPhase phase)
    {
        if (!settings.CustomBosses.TryGetValue(boss, out var profile))
            return T(UiText.Phase(phase));

        string? name = profile.Phases.ElementAtOrDefault((int)phase)?.Name;
        return string.IsNullOrWhiteSpace(name) ? F("CustomPhase", (int)phase + 1) : name;
    }

    private IEnumerable<Cue> CustomCues(BossId boss, CustomBossProfile profile)
    {
        yield return Cue.Boss;
        foreach (var phase in profile.Phases)
            yield return CustomCue.Start(phase.Key);
        yield return Cue.End;
        yield return Cue.Menu;
        foreach (var phase in profile.Phases)
            if (settings.HasCustom(boss, CustomCue.Fade(phase.Key)))
                yield return CustomCue.Fade(phase.Key);
        yield return Cue.Defeat;
    }

    private void ManageFrames(object sender, RoutedEventArgs e)
    {
        if (Markers.SelectedIndex < 0)
            return;

        var boss = EditingBoss;
        var cue = visibleCues[Markers.SelectedIndex];
        var frames = new ListBox { MinHeight = 195, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (pattern, index) in settings.CustomPatterns(boss, cue).Select((value, i) => (value, i)))
        {
            var crop = BitmapSource.Create(pattern.Width, pattern.Height, 96, 96, PixelFormats.Gray8, null,
                pattern.Pixels, pattern.Width);
            var image = new Image { Source = crop, Width = 174, Height = 54, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = F("SampleNumber", index + 1), Margin = new Thickness(4, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(image);
            frames.Items.Add(new ListBoxItem { Content = row, Tag = pattern });
        }

        var delete = new Button { Content = T("RemoveFrame"), Padding = new Thickness(10, 5, 10, 5), IsEnabled = false };
        var close = new Button { Content = T("Cancel"), Padding = delete.Padding, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(delete);
        actions.Children.Add(close);
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);
        root.Children.Add(frames);
        var dialog = new Window
        {
            Owner = this, Title = CueLabel(cue), Content = root, Width = 430, Height = 335,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = (Brush)Resources["Panel"], Foreground = (Brush)Resources["Ink"]
        };
        frames.Background = (Brush)Resources["Field"];
        frames.Foreground = dialog.Foreground;
        frames.SelectionChanged += (_, _) => delete.IsEnabled = frames.SelectedItem is ListBoxItem;
        delete.Click += (_, _) =>
        {
            if (frames.SelectedItem is not ListBoxItem { Tag: Pattern pattern } selected)
                return;
            if (MessageBox.Show(dialog, T("AskRemoveFrame"), Title, MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            StopRun();
            if (!settings.RemovePattern(boss, cue, pattern))
                return;
            frames.Items.Remove(selected);
            RefreshRecognition(boss);
            SaveSettings();
            RefreshCues();
            Notify("FrameRemoved");
        };
        frames.SelectedIndex = 0;
        dialog.ShowDialog();
    }

    private bool TryPhaseCue(BossId boss, Cue cue, out int phase, out bool fade)
    {
        if (CustomCue.IsPhase(cue) && settings.CustomBosses.TryGetValue(boss, out var profile))
        {
            for (int i = 0; i < profile.Phases.Count; i++)
            {
                int key = profile.Phases[i].Key;
                bool isFade = cue == CustomCue.Fade(key);
                if (isFade || cue == CustomCue.Start(key))
                {
                    phase = i;
                    fade = isFade;
                    return true;
                }
            }
        }
        phase = 0;
        fade = false;
        return false;
    }
}
