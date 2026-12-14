using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeltaruneMusic;

public partial class MainWindow
{
    private const int AutoplayId = 2;
    private const uint NoRepeat = 0x4000;
    private static readonly HotkeyGesture[] OtherAutoplayKeys = [new(0x74, 0), new(0x76, 0)];
    private static readonly HotkeyGesture[] OtherCaptureKeys =
        [new(0x79, HotkeyGesture.Control), new(0x74, HotkeyGesture.Control), new(0x77, HotkeyGesture.Control)];
    private HotkeyGesture activeAutoplayShortcut;
    private HotkeyGesture activeCaptureShortcut;
    private bool autoplayHotkeyRegistered;
    private bool choosingHotkey;

    private void RegisterHotkeys()
    {
        if (source is null)
            return;
        activeAutoplayShortcut = RegisterShortcut(AutoplayId, settings.AutoplayHotkey,
            HotkeyGesture.DefaultAutoplay, OtherAutoplayKeys);
        activeCaptureShortcut = RegisterShortcut(CaptureId, settings.CaptureHotkey,
            HotkeyGesture.DefaultCapture, OtherCaptureKeys);
        autoplayHotkeyRegistered = activeAutoplayShortcut.Valid;
        hotKey = activeCaptureShortcut.Valid;
        RefreshHotkeyPresentation();
    }

    private HotkeyGesture RegisterShortcut(int id, HotkeyGesture configured, HotkeyGesture defaultKey,
        HotkeyGesture[] alternatives)
    {
        if (TryRegister(id, configured))
            return configured;
        if (configured == defaultKey)
            foreach (var alternative in alternatives)
                if (TryRegister(id, alternative))
                    return alternative;
        return default;
    }

    private bool TryRegister(int id, HotkeyGesture gesture) =>
        gesture.Valid && source is not null &&
        Native.RegisterHotKey(source.Handle, id, gesture.Modifiers | NoRepeat, gesture.Key);

    private void RefreshHotkeyPresentation()
    {
        string capture = FormatHotkey(hotKey ? activeCaptureShortcut : settings.CaptureHotkey);
        CaptureHint.Text = hotKey ? F("Hotkey", capture) : T("NoHotkey");
        CaptureShortcut.Content = capture;
        CaptureShortcut.ToolTip = T(hotKey || source is null ? "ChangeShortcut" : "ShortcutBusy");
        AutoplayShortcut.Content = FormatHotkey(autoplayHotkeyRegistered ? activeAutoplayShortcut : settings.AutoplayHotkey);
        bool unavailable = source is not null && !autoplayHotkeyRegistered;
        AutoplayShortcut.ToolTip = T(unavailable ? "ShortcutBusy" : "ChangeShortcut");
        ShortcutStatus.Text = unavailable ? T("ShortcutBusy") : "";
    }

    private static string FormatHotkey(HotkeyGesture gesture)
    {
        string key = gesture.Key is >= 0x70 and <= 0x87 ? $"F{gesture.Key - 0x6F}" : ((char)gesture.Key).ToString();
        return ((gesture.Modifiers & HotkeyGesture.Control) != 0 ? "Ctrl+" : "") +
               ((gesture.Modifiers & HotkeyGesture.Alt) != 0 ? "Alt+" : "") +
               ((gesture.Modifiers & HotkeyGesture.Shift) != 0 ? "Shift+" : "") + key;
    }

    private void ChangeAutoplayShortcut(object sender, RoutedEventArgs e) => ChangeShortcut(capture: false);

    private void ChangeCaptureShortcut(object sender, RoutedEventArgs e) => ChangeShortcut(capture: true);

    private void ChangeShortcut(bool capture)
    {
        if (source is null)
            return;
        var instruction = new TextBlock
        {
            Text = T("PressShortcut"), TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        var dialog = new Window
        {
            Owner = this, Title = T(capture ? "CaptureShortcutLabel" : "AutoplayShortcutLabel"), Content = new Border
            {
                Padding = new Thickness(18), Child = instruction
            },
            Width = 420, Height = 151, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Background = (Brush)Resources["Panel"], Foreground = (Brush)Resources["Ink"]
        };
        dialog.PreviewKeyDown += (_, key) =>
        {
            key.Handled = true;
            var pressed = key.Key == Key.System ? key.SystemKey : key.Key;
            if (pressed == Key.Escape)
            {
                dialog.Close();
                return;
            }
            if (pressed is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift)
                return;
            var gesture = new HotkeyGesture((uint)KeyInterop.VirtualKeyFromKey(pressed),
                (uint)Keyboard.Modifiers);
            if (!gesture.Valid)
            {
                instruction.Text = T("ShortcutInvalid");
                return;
            }
            int id = capture ? CaptureId : AutoplayId;
            var previous = capture ? activeCaptureShortcut : activeAutoplayShortcut;
            var other = capture ? activeAutoplayShortcut : activeCaptureShortcut;
            if (gesture == other)
            {
                instruction.Text = T("ShortcutBusy");
                return;
            }

            if (gesture != previous)
            {
                if (previous.Valid)
                    Native.UnregisterHotKey(source.Handle, id);
                if (!TryRegister(id, gesture))
                {
                    SetActiveShortcut(capture, TryRegister(id, previous) ? previous : default);
                    RefreshHotkeyPresentation();
                    instruction.Text = T("ShortcutBusy");
                    return;
                }
            }
            SetActiveShortcut(capture, gesture);
            if (capture)
                settings.CaptureHotkey = gesture;
            else
            {
                settings.AutoplayHotkey = gesture;
                settings.AutoplayHotkeyMigrated = true;
            }
            RefreshHotkeyPresentation();
            SaveSettings();
            dialog.Close();
        };
        choosingHotkey = true;
        try { dialog.ShowDialog(); }
        finally { choosingHotkey = false; }
    }

    private void SetActiveShortcut(bool capture, HotkeyGesture gesture)
    {
        if (capture)
        {
            activeCaptureShortcut = gesture;
            hotKey = gesture.Valid;
        }
        else
        {
            activeAutoplayShortcut = gesture;
            autoplayHotkeyRegistered = gesture.Valid;
        }
    }
}
