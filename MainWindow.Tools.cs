using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DeltaruneMusic;

public partial class MainWindow
{
    private void ShowTools(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Margin = new Thickness(22, 12, 22, 22) };
        var dialog = new Window
        {
            Owner = this, Title = "DeltaruneMusic 1.0 · " + ToolsButton.Content,
            Background = Background, Foreground = Foreground, FontSize = 14,
            Width = 510, Height = Math.Min(680, SystemParameters.WorkArea.Height),
            MinWidth = 400, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        foreach (object key in Resources.Keys.Cast<object>().ToArray()) dialog.Resources[key] = Resources[key];
        TextBlock Label(string text, bool heading = false)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0,heading ? 16 : 6,0,5), FontSize = heading ? 18 : 14,
                FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal };
            panel.Children.Add(t);
            return t;
        }
        Button ActionButton(string label, RoutedEventHandler click)
        {
            var b = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,5,0,2) };
            b.Click += click;
            panel.Children.Add(b);
            return b;
        }
        void Option(string label, bool state, Action<bool> save)
        {
            var box = new CheckBox { Content = label, IsChecked = state, Margin = new Thickness(0,8,0,6), Foreground = Foreground };
            box.Click += (_,_) => { save(box.IsChecked == true); SaveSettings(); };
            panel.Children.Add(box);
        }
        Option(L("Сворачивать в трей", "Minimize to tray"),settings.TrayOnMinimize,v => settings.TrayOnMinimize = v);
        Label(L("Распознавание", "Recognition"), true);
        diagnosticView = Label("");
        void Refresh()
        {
            if (diagnosticView == null) return;
            string cue = lastMatch is { } m ? $"{settings.BossName(m.Boss)} · {RecognitionLabel(m.Boss, m.Cue)} · {m.At:hh\\:mm\\:ss}" : "—";
            string resolution = running && Performance.Text.Length > 0 ? $"{bounds.Width} × {bounds.Height}  ·  {Performance.Text}" : "—";
            diagnosticView.Text = string.Join("\n", RunState.Text, resolution,
                (battle.Boss is { } boss ? settings.BossName(boss) + " · " + PhaseLabel(boss, statePhase ?? MusicPhase.One) : "—"),
                L("Состояние", "State") + " · " + battle.State + " / " + battle.Area,
                L("Совпадение", "Match") + " · " + cue,
                L("Загружено", "Loaded") + " · " + (track.Available ? Path.GetFileName(loadedTrack) : "—"),
                "OGG · " + (OggPrefixCache.Preparing ? L("подготовка", "preparing") : L("ожидание", "idle")));
        }
        Refresh();
        var pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        pulse.Tick += (_,_) => Refresh();
        pulse.Start();
        dialog.Closed += (_,_) => { pulse.Stop(); diagnosticView = null; lastMatch = null; };
        ActionButton(L("Скопировать отчёт", "Copy report"), (s,_) =>
        {
            try
            {
                Clipboard.SetText("DeltaruneMusic 1.0\n" + diagnosticView?.Text);
                ((Button)s).Content = L("Скопировано", "Copied");
            }
            catch (System.Runtime.InteropServices.ExternalException) { ((Button)s).Content = L("Повторить", "Retry"); }
        });
        Label(L("Хранилище", "Storage"), true);
        var storage = Label("…");
        async Task Scan()
        {
            try
            {
                var sizes = await Task.Run(() =>
                {
                    long Size(string dir)
                    {
                        string path = Path.Combine(App.Folder,dir);
                        if (!Directory.Exists(path)) return 0;
                        return new DirectoryInfo(path).EnumerateFiles("*",new EnumerationOptions
                            { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Sum(f=>f.Length);
                    }
                    return (Cache:Size("OggStarts"),Imports:Size("Imports"));
                });
                var missing = await FindMissing();
                storage.Text = $"OGG · {sizes.Cache/1048576d:F1} MiB    " + L("Импорт","Imports") + $" · {sizes.Imports/1048576d:F1} MiB\n" +
                    (missing.Length == 0 ? L("Все назначенные файлы доступны", "All assigned files found") :
                    L("Нет файлов", "Missing files") + " · " + missing.Length + "\n" + string.Join("\n",missing));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { App.Log(ex); storage.Text = L("Ошибка чтения", "Read error"); }
        }
        dialog.Loaded += async (_,_) => await Scan();
        ActionButton(L("Очистить неиспользуемый OGG-кэш", "Clear unused OGG cache"), async (s,_) =>
        {
            var b = (Button)s;
            b.IsEnabled = false;
            await Task.Run(OggPrefixCache.CleanUnused);
            await Scan();
            b.IsEnabled = true;
        });
        Label(L("Обновления", "Updates"), true);
        Label(L("Публичный репозиторий GitHub в формате владелец/проект. Пустое поле отключает запросы.", "Public GitHub repository as owner/project. Leave blank to disable requests."));
        var repo = new TextBox { Text = settings.ReleaseRepository ?? "", Padding = new Thickness(7), MaxLength = 140,
            Background = (System.Windows.Media.Brush)Resources["Field"], Foreground = Foreground };
        panel.Children.Add(repo);
        Option(L("Проверять при запуске", "Check at startup"),settings.CheckReleases,v=>settings.CheckReleases=v);
        bool SaveRepo()
        {
            var name = repo.Text.Trim();
            if (name.Length > 0 && !ValidRepo(name))
            {
                MessageBox.Show(dialog,L("Введи владелец/проект", "Enter owner/project"));
                return false;
            }
            if (name != settings.ReleaseRepository) { settings.ReleaseRepository = name; SaveSettings(); }
            return true;
        }
        ActionButton(L("Проверить сейчас", "Check now"), async (s,_) =>
        {
            if (!SaveRepo()) return;
            if (!ValidRepo(settings.ReleaseRepository)) { repo.Focus(); return; }
            var b = (Button)s;
            b.IsEnabled = false;
            await CheckLatest(settings.ReleaseRepository!,true);
            b.IsEnabled = true;
        });
        dialog.Closing += (_,args) => { if (!SaveRepo()) args.Cancel = true; };
        dialog.ShowDialog();
    }
}
