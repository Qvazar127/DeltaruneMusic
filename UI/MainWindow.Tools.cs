using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DeltaruneMusic;

public partial class MainWindow
{
    private Window? toolsWindow;
    private ToolsExclusion? toolsExclusion;
    private bool excludeToolsFromCapture;
    private DiagnosticCounters? counters;

    private void ShowTools(object sender, RoutedEventArgs e)
    {
        if (toolsWindow != null)
        {
            if (toolsWindow.WindowState == WindowState.Minimized) toolsWindow.WindowState = WindowState.Normal;
            toolsWindow.Activate();
            return;
        }
        var panel = new StackPanel { Margin = new Thickness(22, 12, 22, 22) };
        var dialog = new Window
        {
            Owner = this, Title = App.ProductTitle + " · " + ToolsButton.Content,
            Background = Background, Foreground = Foreground, FontSize = 16,
            Topmost = settings.PinDiagnostics, Width = 500, Height = Math.Min(680, SystemParameters.WorkArea.Height),
            MinWidth = 320, MinHeight = 190, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Background = Background, Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        toolsWindow = dialog;
        counters = new();
        StyleDialog(dialog, this);
        TextBlock Label(string text, bool heading = false)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0,heading ? 16 : 6,0,5), FontSize = 16,
                FontFamily = (System.Windows.Media.FontFamily)Resources["Pixel"] };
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
        var main = panel;
        void Option(string label, bool state, Action<bool> save)
        {
            var box = new CheckBox { Content = label, IsChecked = state, Margin = new Thickness(0,8,0,6), Foreground = Foreground };
            box.Click += (_,_) => { save(box.IsChecked == true); SaveSettings(); };
            panel.Children.Add(box);
        }
        var bar = new DockPanel { LastChildFill = true };
        var compact = new Button { Content = L("Мини", "Mini"), MinWidth = 80 };
        DockPanel.SetDock(compact, Dock.Right);
        bar.Children.Add(compact);
        var pin = new CheckBox { Content = L("Поверх окон", "Always on top"), IsChecked = dialog.Topmost,
            VerticalAlignment = VerticalAlignment.Center, Foreground = Foreground };
        pin.Click += (_,_) => { settings.PinDiagnostics = dialog.Topmost = pin.IsChecked == true; SaveSettings(); };
        bar.Children.Add(pin);
        panel.Children.Add(bar);
        var heading = Label("", true);
        heading.Foreground = (System.Windows.Media.Brush)Resources["Accent"];
        var meters = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0,4,0,4) };
        panel.Children.Add(meters);
        TextBlock Meter(string title, string hint)
        {
            var stack = new StackPanel();
            var number = new TextBlock { FontSize = 16, Foreground = (System.Windows.Media.Brush)Resources["Accent"] };
            stack.Children.Add(new TextBlock { Text = title,  FontSize = 16,
                Foreground = (System.Windows.Media.Brush)Resources["Muted"] });
            stack.Children.Add(number);
            meters.Children.Add(new Border { Background = (System.Windows.Media.Brush)Resources["Panel"],
                CornerRadius = new CornerRadius(7), Padding = new Thickness(8,5,4,5),
                Margin = new Thickness(0,0,4,0), ToolTip = hint, Child = stack });
            return number;
        }
        var polls = Meter(L("Опрос/с", "Polls/s"), L("Запросы кадров, включая пустые", "Frame requests including unchanged frames"));
        var processed = Meter(L("Кадров/с", "Checks/s"), L("Сколько кадров проанализировано", "Frames processed by recognition"));
        var latency = Meter(L("P95, мс", "P95, ms"), L("Время анализа 95% кадров без ожидания кадра", "95% of frames were checked within this time, excluding capture wait"));
        diagnosticView = Label("");
        diagnosticView.MaxHeight = 84;
        diagnosticView.TextTrimming = TextTrimming.CharacterEllipsis;
        var process = Process.GetCurrentProcess();
        var previousCpu = process.TotalProcessorTime;
        var sampleAt = Stopwatch.GetTimestamp();
        string usage = "";
        var extra = new StackPanel();
        main.Children.Add(extra);
        panel = extra;
        var detailInfo = Label("");
        var breakdown = new TextBlock {
            FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,4) };
        panel.Children.Add(new Expander
        {
            Header = L("Триггеры · проверок/с и мс за проверку", "Triggers · checks/s and ms per check"),
            Foreground = Foreground, Content = breakdown, Margin = new Thickness(0,8,0,6)
        });
        bool mini = false;
        double wide = dialog.Width, high = dialog.Height;
        compact.Click += (_,_) =>
        {
            mini = !mini;
            extra.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
            compact.Content = mini ? L("Подробнее", "Expand") : L("Мини", "Mini");
            if (mini) { wide = dialog.ActualWidth; high = dialog.ActualHeight; }
            dialog.Width = mini ? 355 : wide;
            dialog.Height = mini ? 302 : high;
            if (dialog.Left >= 0 && dialog.Left < SystemParameters.WorkArea.Right)
                dialog.Left = Math.Max(0, Math.Min(dialog.Left, SystemParameters.WorkArea.Right - dialog.Width));
            if (dialog.Top >= 0 && dialog.Top < SystemParameters.WorkArea.Bottom)
                dialog.Top = Math.Max(0, Math.Min(dialog.Top, SystemParameters.WorkArea.Bottom - dialog.Height));
        };
        string ReportBoss(BossId boss) => settings.CustomBosses.ContainsKey(boss) || Enum.IsDefined(boss)
            ? settings.BossName(boss) : boss.ToString();
        void Refresh()
        {
            if (diagnosticView == null || counters == null) return;
            toolsExclusion?.RetryIfDue();
            counters.Publish(settings.English, ReportBoss, RecognitionLabel);
            if (Stopwatch.GetElapsedTime(sampleAt).TotalSeconds >= 1)
            {
                process.Refresh();
                var cpu = process.TotalProcessorTime;
                double percent = 100 * (cpu - previousCpu).TotalSeconds / Stopwatch.GetElapsedTime(sampleAt).TotalSeconds / Environment.ProcessorCount;
                previousCpu = cpu;
                sampleAt = Stopwatch.GetTimestamp();
                usage = $"CPU {percent:F1}%    ·    RAM {process.WorkingSet64 / 1048576d:F0} " + L("МиБ", "MiB");
            }
            heading.Text = battle.State is (BattleState.Playing or BattleState.Finale or BattleState.Intermediate or BattleState.LastPhase) && battle.Boss is { } boss
                ? ReportBoss(boss) + " · " + PhaseLabel(boss, battle.Phase) : RunState.Text;
            string cue = analyzer.LastMatch is { } m ? RecognitionLabel(m.Boss,m.Cue) +
                (m.Cue is Cue.ArenaProof or Cue.CombatId ? " (" + ReportBoss(m.Boss) + ")" : "") + " · " +
                (clock.Elapsed - m.At).TotalSeconds.ToString("F1") + L(" с назад", " s ago") : "—";
            bool active = running && Performance.Text.Length > 0;
            polls.Text = active ? $"{metrics.PollRate:F0}" : "—";
            processed.Text = active ? $"{metrics.Rate:F0}" : "—";
            latency.Text = active && metrics.Rate > 0 ? $"{metrics.P95:F1}" : "—";
            var audio = !CurrentTrack.Available ? "—" : !CurrentTrack.Ready ? L("Загрузка", "Loading")
                : CurrentTrack.Playing ? "▶" : CurrentTrack.Paused ? "Ⅱ" : L("Готов", "Ready");
            string mode = ModeName + " · " + battle.MaxRate + L(" макс./с"," max/s");
            if (battle.RushName is { } rush)
                mode += $" · {rush} {battle.RushStep}/{battle.RushLength}";
            diagnosticView.Text = string.Join("\n", mode,
                L("Совпадение", "Match") + " · " + cue,
                audio + (CurrentTrack.Available ? "  " + Path.GetFileName(playback.LoadedTrack) : ""));
            detailInfo.Text = string.Join("\n", new[] { usage, active ? $"{bounds.Width} × {bounds.Height} · " + Performance.Text.Split('·')[0] : "—",
                CaptureDetails(),
                L("Состояние", "State") + " · " + battle.State + " / " + battle.Area +
                (battle.NextRushBoss is { } next ? "\n" + L("Следующий", "Next") + " · " + ReportBoss(next) : ""),
                "OGG · " + (OggPrefixCache.Preparing ? L("подготовка", "preparing") : L("ожидание", "idle")),
                active ? counters.Summary : "" }.Where(line => !string.IsNullOrEmpty(line) && line != "—"));
            breakdown.Text = active && counters.Details.Length != 0 ? counters.Details : "—";
        }
        Refresh();
        var pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        pulse.Tick += (_,_) => Refresh();
        pulse.Start();
        dialog.Closed += (_,_) =>
        {
            pulse.Stop();
            process.Dispose();
            excludeToolsFromCapture = false;
            toolsExclusion = null;
            toolsWindow = null;
            counters = null;
            diagnosticView = null;
            analyzer.ClearMatch();
        };
        ActionButton(L("Скопировать отчёт", "Copy report"), (s,_) =>
        {
            try
            {
                Clipboard.SetText(string.Join("\n", App.ProductTitle, heading.Text, $"Polls/s {polls.Text} · Checks/s {processed.Text} · P95 {latency.Text} ms", diagnosticView?.Text,
                    detailInfo.Text, breakdown.Text));
                ((Button)s).Content = L("Скопировано", "Copied");
            }
            catch (System.Runtime.InteropServices.ExternalException) { ((Button)s).Content = L("Повторить", "Retry"); }
        });
        var languages = new ComboBox { Width = 150, ItemsSource = new[] { "Русский", "English" },
            SelectedIndex = settings.English ? 1 : 0 };
        var row = new DockPanel { Margin = new Thickness(0,12,0,6) };
        DockPanel.SetDock(languages, Dock.Right);
        row.Children.Add(languages);
        row.Children.Add(new TextBlock { Text = "Язык / Language", VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(row);
        languages.SelectionChanged += (_, _) =>
        {
            if (languages.SelectedIndex < 0 || workingWithConfig) return;
            settings.English = languages.SelectedIndex == 1;
            dialog.Close();
            ApplyPresentation();
            SaveSettings();
            Dispatcher.BeginInvoke(new Action(() => ShowTools(this, new RoutedEventArgs())));
        };
        Option(L("Сворачивать в трей", "Minimize to tray"),settings.TrayOnMinimize,v => settings.TrayOnMinimize = v);
        // Display affinity affects every recorder, not just our DXGI session.
        // Opt in for this window only. Reopening Tools always starts recordable.
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            var exclude = new CheckBox
            {
                Content = L("Скрыть диагностику из захвата (DXGI)", "Exclude Tools from capture (DXGI)"),
                Foreground = Foreground, Margin = new Thickness(0, 8, 0, 0), IsChecked = false
            };
            panel.Children.Add(exclude);
            var warning = Label(L(
                "Может помешать записи рабочего стола. При закрытии диагностики сбрасывается.",
                "May block desktop recording. Resets when you close Tools."));

            exclude.Click += (_, _) =>
            {
                toolsExclusion ??= new ToolsExclusion(new System.Windows.Interop.WindowInteropHelper(dialog).Handle);
                excludeToolsFromCapture = exclude.IsChecked == true;
                UpdateToolsExclusion();
                Refresh();
            };
        }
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
        dialog.Closing += (_,_) => { if (!workingWithConfig && IsVisible && (repo.Text.Trim().Length == 0 || ValidRepo(repo.Text.Trim()))) SaveRepo(); };
        dialog.Show();
    }
}
