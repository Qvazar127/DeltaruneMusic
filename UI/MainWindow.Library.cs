using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Runtime.InteropServices;

namespace DeltaruneMusic;

public partial class MainWindow
{
    private readonly HashSet<int> openGroups = [2];
    private Button? activeRow;
    private double audibleVolume = 70;

    private void MinimizePlayer(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void ClosePlayer(object sender, RoutedEventArgs e) => Close();
    private void OpenPlayer(object sender, RoutedEventArgs e) => ShowPage(false);
    private void OpenConfigs(object sender, RoutedEventArgs e) => ShowPage(true);
    private void CreateBoss(object sender, RoutedEventArgs e) => EditCustomBoss(null);
    private void ResetSearch(object sender, RoutedEventArgs e) { Search.Clear(); Search.Focus(); }
    private void FilterLibrary(object sender, TextChangedEventArgs e)
    {
        if (!initialized) return;
        RenderLibrary();
        LibraryScroll.ScrollToTop();
    }

    private void ShowPage(bool configs)
    {
        PlayerTab.Tag = configs ? null : "active";
        ConfigTab.Tag = configs ? "active" : null;
        ConfigPage.Visibility = configs ? Visibility.Visible : Visibility.Collapsed;
        PlaybackPage.Visibility = configs ? Visibility.Collapsed : Visibility.Visible;
        if (configs && preview) StopPlayback();
    }

    private void FramesExpanded(object sender, RoutedEventArgs e)
    {
        if (!initialized || e.OriginalSource != Advanced) return;
        SettingsCard.Visibility = Advanced.IsExpanded ? Visibility.Collapsed : Visibility.Visible;
        OptionsScroll.ScrollToTop();
    }

    private void MuteClick(object sender, RoutedEventArgs e)
    {
        if (VolumeSlider.Value == 0) VolumeSlider.Value = audibleVolume;
        else { audibleVolume = VolumeSlider.Value; VolumeSlider.Value = 0; }
    }

    private void RenderLibrary()
    {
        string query = Search.Text.Trim();
        bool filtering = query.Length > 0;
        SearchHint.Visibility = filtering ? Visibility.Collapsed : Visibility.Visible;
        ClearSearch.Visibility = filtering ? Visibility.Visible : Visibility.Collapsed;
        Library.Children.Clear();
        activeRow = null;
        BossId[] undertale = [BossId.Toriel, BossId.Papyrus, BossId.UndyneClassic, BossId.Sans,
            BossId.Asgore, BossId.Asriel, BossId.Muffet, BossId.Mettaton, BossId.Undyne];
        AddSection(0, "DELTARUNE", Bosses.DisplayOrder.Except(undertale));
        AddSection(1, L("Другое", "Other"), settings.CustomBosses.Keys);
        AddSection(2, "UNDERTALE", undertale);
        if (Library.Children.Count == 0)
            Library.Children.Add(new TextBlock { Text = L("Ничего не найдено", "No matches"), Margin = new Thickness(9) });

        void AddSection(int index, string title, IEnumerable<BossId> bosses)
        {
            var rows = new StackPanel();
            bool matchGroup = title.Contains(query, StringComparison.OrdinalIgnoreCase);
            if (index == 1)
            {
                AddRow(T("NavMenu"), EditingBoss, NavigationArea.Menu, "меню menu");
                AddRow(T("NavParty"), EditingBoss, NavigationArea.Party, "парти party");
                AddRow(T("NavShop"), EditingBoss, NavigationArea.Shop, "магазин shop");
            }
            foreach (var boss in bosses)
                AddRow(settings.BossName(boss), boss, NavigationArea.None, index == 1 ? "" : Bosses.Name(boss, !settings.English));
            if (rows.Children.Count == 0) return;
            var header = new DockPanel();
            header.Children.Add(new TextBlock { Text = title, FontFamily = (FontFamily)Resources["Pixel"], FontSize = 16 });
            header.Children.Add(new Border { Height = 1, Background = (Brush)Resources["Divider"], Margin = new Thickness(12,0,6,0) });
            var group = new Expander { Header = header, Content = rows, Margin = new Thickness(0,2,0,0),
                IsExpanded = filtering || openGroups.Contains(index) || activeRow?.Parent == rows };
            if (!filtering)
            {
                group.Expanded += (_,_) => openGroups.Add(index);
                group.Collapsed += (_,_) => openGroups.Remove(index);
            }
            Library.Children.Add(group);

            void AddRow(string name, BossId boss, NavigationArea area, string alias)
            {
                if (!matchGroup && !name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !alias.Contains(query, StringComparison.OrdinalIgnoreCase)) return;
                var row = new Button { Style = (Style)Resources["LibraryRow"], ToolTip = name,
                    Content = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis } };
                if (EditingArea == area && (area != NavigationArea.None || selectedBoss == boss))
                {
                    activeRow = row;
                    row.Tag = "active";
                }
                row.Click += (_,_) =>
                {
                    ShowPage(false);
                    if (activeRow == row) return;
                    if (preview) StopPlayback();
                    if (activeRow != null) activeRow.Tag = null;
                    activeRow = row;
                    row.Tag = "active";
                    EditingArea = area;
                    if (area == NavigationArea.None) selectedBoss = boss;
                    Advanced.IsExpanded = area == NavigationArea.None && settings.CustomBosses.ContainsKey(boss);
                    Markers.SelectedIndex = 0;
                    RefreshPhasePicker(0);
                    RefreshCues();
                    RefreshControls();
                    OptionsScroll.ScrollToTop();
                };
                rows.Children.Add(row);
            }
        }
    }

    // Fractional DPI scales break the pixel grid. Use antialiasing there to keep thin strokes intact.
    private static void AlignPixels(Window window)
    {
        void Apply(double scale) => TextOptions.SetTextRenderingMode(window,
            Math.Abs(scale - Math.Round(scale)) < .001 ? TextRenderingMode.Aliased : TextRenderingMode.Grayscale);
        window.SourceInitialized += (_, _) => Apply(VisualTreeHelper.GetDpi(window).DpiScaleY);
        window.DpiChanged += (_, e) => Apply(e.NewDpi.DpiScaleY);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    internal static void StyleDialog(Window dialog, Window owner)
    {
        foreach (object key in owner.Resources.Keys.Cast<object>().ToArray()) dialog.Resources[key] = owner.Resources[key];
        dialog.Background = owner.Background;
        dialog.Foreground = owner.Foreground;
        dialog.FontFamily = owner.FontFamily;
        dialog.FontSize = 16;
        AlignPixels(dialog);
        dialog.UseLayoutRounding = true;
        dialog.SourceInitialized += (_,_) =>
        {
            int dark = 1;
            var hwnd = new WindowInteropHelper(dialog).Handle;
            if (DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));
        };
    }
}
