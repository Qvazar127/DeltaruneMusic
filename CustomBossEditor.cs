using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace DeltaruneMusic;

internal sealed class CustomBossEditor : Window
{
    private readonly CustomBossProfile draft;
    private readonly Func<string, string> text;
    private readonly TextBox bossName;
    private readonly TextBox phaseName;
    private readonly ListBox phases;
    private readonly TextBlock trackLabel;
    private readonly TextBlock warning;
    private readonly Button removePhase;
    private readonly Button clearTrack;
    private bool loadingPhase;

    public CustomBossProfile Result => draft;

    public CustomBossEditor(Window owner, CustomBossProfile? profile, Func<string, string> text)
    {
        Owner = owner;
        this.text = text;
        draft = profile?.Copy() ?? new CustomBossProfile();
        Title = text(profile is null ? "AddBoss" : "EditBossTitle");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.Height;
        Width = 625;
        MaxHeight = SystemParameters.WorkArea.Height - 40;
        MinWidth = 480;
        ResizeMode = ResizeMode.CanResize;
        Background = (Brush)owner.FindResource("Canvas");
        Foreground = (Brush)owner.FindResource("Ink");
        FontFamily = owner.FontFamily;
        FontSize = owner.FontSize;

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Label(Title, 20));
        root.Children.Add(Label(text("CustomName"), 13, 11));
        bossName = Field(draft.Name, 90);
        root.Children.Add(bossName);
        root.Children.Add(Label(text("PhaseEditor"), 16, 13));

        var grid = new Grid { Margin = new Thickness(0, 5, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(246) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var listPane = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        phases = new ListBox
        {
            Height = 137, Foreground = Foreground, Background = (Brush)owner.FindResource("Field"),
            BorderBrush = (Brush)owner.FindResource("Line")
        };
        phases.SelectionChanged += (_, _) => ShowPhase();
        listPane.Children.Add(phases);

        var phaseActions = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
        var add = Action("AddPhase");
        add.Click += (_, _) =>
        {
            if (!CustomCue.ValidPhase(draft.NextPhaseKey))
                return;
            draft.Phases.Add(new CustomPhase { Key = draft.NextPhaseKey++ });
            FillPhases(draft.Phases.Count - 1);
        };
        removePhase = Action("RemovePhase");
        removePhase.Click += (_, _) =>
        {
            if (phases.SelectedIndex < 0 || draft.Phases.Count == 1)
                return;
            int index = phases.SelectedIndex;
            draft.Phases.RemoveAt(index);
            FillPhases(Math.Min(index, draft.Phases.Count - 1));
        };
        phaseActions.Children.Add(add);
        phaseActions.Children.Add(removePhase);
        listPane.Children.Add(phaseActions);
        grid.Children.Add(listPane);

        var editPane = new StackPanel();
        Grid.SetColumn(editPane, 1);
        editPane.Children.Add(Label(text("PhaseName"), 13));
        phaseName = Field("", 70);
        phaseName.TextChanged += (_, _) =>
        {
            if (loadingPhase || phases.SelectedIndex < 0)
                return;
            int index = phases.SelectedIndex;
            draft.Phases[index].Name = phaseName.Text.Trim();
            ((ListBoxItem)phases.Items[index]).Content = PhaseLabel(index);
        };
        editPane.Children.Add(phaseName);
        trackLabel = new TextBlock
        {
            Margin = new Thickness(0, 9, 0, 7), Foreground = (Brush)owner.FindResource("Muted"),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        editPane.Children.Add(trackLabel);
        var trackActions = new WrapPanel();
        var choose = Action("PickTrack");
        choose.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Filter = text("AudioFilter") };
            if (dialog.ShowDialog(this) == true && phases.SelectedIndex >= 0)
            {
                draft.Phases[phases.SelectedIndex].Track = dialog.FileName;
                RefreshTrack();
            }
        };
        clearTrack = Action("RemoveTrack");
        clearTrack.Click += (_, _) =>
        {
            if (phases.SelectedIndex < 0)
                return;
            draft.Phases[phases.SelectedIndex].Track = null;
            RefreshTrack();
        };
        trackActions.Children.Add(choose);
        trackActions.Children.Add(clearTrack);
        editPane.Children.Add(trackActions);
        grid.Children.Add(editPane);
        root.Children.Add(grid);

        warning = Label("", 13, 6);
        warning.Foreground = (Brush)owner.FindResource("Accent");
        warning.Visibility = Visibility.Collapsed;
        root.Children.Add(warning);
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 11, 0, 0) };
        var cancel = Action("Cancel");
        cancel.IsCancel = true;
        var save = Action("SaveBoss");
        save.IsDefault = true;
        save.Background = (Brush)owner.FindResource("Accent");
        save.Foreground = (Brush)owner.FindResource("AccentInk");
        save.Click += (_, _) =>
        {
            draft.Name = bossName.Text.Trim();
            if (draft.Name.Length == 0)
            {
                warning.Text = text("NameRequired");
                warning.Visibility = Visibility.Visible;
                bossName.Focus();
                return;
            }
            DialogResult = true;
        };
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        root.Children.Add(actions);
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        FillPhases(0);
        Loaded += (_, _) => bossName.Focus();
    }

    private Button Action(string key) => new()
    {
        Content = text(key), Style = (Style)Owner.FindResource(typeof(Button)),
        Background = (Brush)Owner.FindResource("Field"), Foreground = Foreground,
        BorderBrush = (Brush)Owner.FindResource("Line"),
        Margin = new Thickness(0, 0, 6, 4)
    };

    private TextBox Field(string value, int length) => new()
    {
        Text = value, Foreground = Foreground, Background = (Brush)Owner.FindResource("Field"),
        BorderBrush = (Brush)Owner.FindResource("Line"), CaretBrush = Foreground,
        Padding = new Thickness(8, 4, 8, 4), MaxLength = length
    };

    private static TextBlock Label(string value, double size, int top = 0) => new()
    {
        Text = value, FontSize = size, Margin = new Thickness(0, top, 0, 4), FontWeight = FontWeights.SemiBold,
        TextWrapping = TextWrapping.Wrap
    };

    private string PhaseLabel(int index) => string.IsNullOrWhiteSpace(draft.Phases[index].Name)
        ? string.Format(text("CustomPhase"), index + 1) : draft.Phases[index].Name!;

    private void FillPhases(int selected)
    {
        loadingPhase = true;
        phases.Items.Clear();
        for (int i = 0; i < draft.Phases.Count; i++)
            phases.Items.Add(new ListBoxItem { Content = PhaseLabel(i), Padding = new Thickness(7, 5, 7, 5) });
        phases.SelectedIndex = selected;
        loadingPhase = false;
        ShowPhase();
    }

    private void ShowPhase()
    {
        if (loadingPhase || phases.SelectedIndex < 0)
            return;
        loadingPhase = true;
        phaseName.Text = draft.Phases[phases.SelectedIndex].Name ?? "";
        phaseName.ToolTip = string.Format(text("CustomPhase"), phases.SelectedIndex + 1);
        removePhase.IsEnabled = draft.Phases.Count > 1;
        RefreshTrack();
        loadingPhase = false;
    }

    private void RefreshTrack()
    {
        string? path = draft.Phases[phases.SelectedIndex].Track;
        trackLabel.Text = string.IsNullOrWhiteSpace(path) ? text("NoTrack") : Path.GetFileName(path);
        trackLabel.ToolTip = path;
        clearTrack.IsEnabled = !string.IsNullOrWhiteSpace(path);
    }
}

