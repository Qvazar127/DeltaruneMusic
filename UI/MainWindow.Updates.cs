using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeltaruneMusic;

public partial class MainWindow
{
    private Window? updateWindow;

    private void ShowUpdate(string repo, ReleaseInfo release, bool manual)
    {
        if (updateWindow != null)
        {
            if (manual) updateWindow.Activate();
            return;
        }
        var owner = manual && toolsWindow is { IsVisible: true } ? toolsWindow : this;
        var dialog = new Window
        {
            Owner = owner, Title = L("Обновление", "Update") + " · DeltaruneMusic",
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 474, MaxWidth = SystemParameters.WorkArea.Width,
            MaxHeight = SystemParameters.WorkArea.Height, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = manual,
            Background = Background, Foreground = Foreground, FontSize = 16, UseLayoutRounding = true
        };
        StyleDialog(dialog, this);
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 22) };
        dialog.Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Brush ColorOf(string key) => (Brush)Resources[key];
        TextBlock Text(string text, string color = "Ink") => new()
        {
            Text = text, Foreground = ColorOf(color), TextWrapping = TextWrapping.Wrap
        };

        root.Children.Add(Text("DELTARUNE Fight", "Accent"));
        var title = Text(L("Доступна версия ", "Update available · ") + release.Tag.TrimStart('v', 'V'));
        title.Margin = new Thickness(0, 5, 0, 4);
        root.Children.Add(title);
        root.Children.Add(Text(L("Установлена версия ", "Installed version ") + App.VersionText, "Muted"));

        var notes = release.Highlights(settings.English);
        if (notes.Length > 0)
        {
            var list = new StackPanel();
            list.Children.Add(Text(L("Что нового", "What’s new"), "Accent"));
            foreach (string note in notes)
            {
                var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                row.Children.Add(Text("•   ", "Accent"));
                row.Children.Add(Text(note));
                list.Children.Add(row);
            }
            root.Children.Add(new Border { Style = (Style)Resources["Card"], Child = list,
                Margin = new Thickness(0, 16, 0, 0) });
        }

        var sourceText = Text(repo + " · GitHub Releases", "Muted");
        sourceText.Margin = new Thickness(0, 15, 0, 0);
        root.Children.Add(sourceText);
        var actions = new System.Windows.Controls.WrapPanel { HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0) };
        root.Children.Add(actions);
        var later = new Button { Content = L("Позже", "Later"), MinWidth = 90 };
        var open = new Button { Content = L("Открыть на GitHub", "View on GitHub"),
            Margin = new Thickness(8, 0, 0, 0), Background = ColorOf("Accent"),
            Template = (ControlTemplate)FindResource("GoldButtonSkin"), Foreground = ColorOf("AccentInk"), Padding = new Thickness(16, 8, 16, 8) };
        actions.Children.Add(later);
        actions.Children.Add(open);
        later.Click += (_, _) => dialog.Close();
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); };
        open.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo($"https://github.com/{repo}/releases/tag/{release.Tag}")
                    { UseShellExecute = true });
                dialog.Close();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                MessageBox.Show(dialog, L("Не удалось открыть GitHub.", "Could not open GitHub."));
            }
        };
        updateWindow = dialog;
        dialog.Closed += (_, _) => updateWindow = null;
        dialog.Show();
    }
}
