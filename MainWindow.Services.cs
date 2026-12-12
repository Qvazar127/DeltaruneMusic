using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace DeltaruneMusic;

public partial class MainWindow
{
    private Transfer? transfer;
    private bool closeRequested;
    private Forms.NotifyIcon? tray;
    private TextBlock? diagnosticView;
    private (BossId Boss, Cue Cue, TimeSpan At)? lastMatch;
    private string L(string ru, string en) => settings.English ? en : ru;
    private void CancelTransfer(object sender, RoutedEventArgs e) => transfer?.Cancel();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (workingWithConfig)
        {
            e.Cancel = true;
            closeRequested = true;
            transfer?.Cancel();
            return;
        }
        base.OnClosing(e);
    }

    internal void RestoreWindow()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        foreach (Window owned in OwnedWindows)
            if (owned.IsVisible) owned.Activate();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (tray == null) return;
        tray.Visible = settings.TrayOnMinimize && WindowState == WindowState.Minimized && !workingWithConfig;
        if (tray.Visible) Hide();
    }

    private async void StartServices(object sender, RoutedEventArgs e)
    {
        Loaded -= StartServices;
        try { CreateTray(); }
        catch (Exception ex) when (ex is Win32Exception or IOException or ArgumentException)
        {
            App.Log(ex);
        }
        var missing = await FindMissing();
        if (missing.Length > 0 && !running && !workingWithConfig)
            Message.Text = L("Нет файлов", "Missing files") + $" · {missing.Length}  · " + ToolsButton.Content;
        if (settings.CheckReleases && ValidRepo(settings.ReleaseRepository))
            await CheckLatest(settings.ReleaseRepository!, false);
    }

    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("", null, (_, _) => RestoreWindow());
        menu.Items.Add("", null, (_, _) => ToggleAutoplay());
        menu.Items.Add("", null, (_, _) => Close());
        menu.Opening += (_, _) =>
        {
            menu.Items[0].Text = L("Открыть", "Open");
            menu.Items[1].Text = running ? L("Остановить", "Stop") : L("Включить", "Start");
            menu.Items[2].Text = L("Выход", "Exit");
        };
        tray = new Forms.NotifyIcon
        {
            Text = "DeltaruneMusic 1.0",
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
            ContextMenuStrip = menu
        };
        tray.DoubleClick += (_, _) => RestoreWindow();
        tray.Disposed += (_, _) => menu.Dispose();
    }

    private Task<string[]> FindMissing()
    {
        var paths = new List<(string Label,string Path)>();
        foreach (var boss in settings.AllBosses())
            for (int i = 0; i < settings.PhaseCount(boss); i++)
                if (settings.GetAssignedTrack(boss, (MusicPhase)i) is { Length: > 0 } path)
                    paths.Add(($"{settings.BossName(boss)} · {i+1}",path));
        foreach (var item in settings.NavigationTracks)
            paths.Add((item.Key.ToString(),item.Value));
        return Task.Run(() => paths.Where(p => !File.Exists(p.Path))
            .Select(p => p.Label + " — " + Path.GetFileName(p.Path)).ToArray());
    }

    internal static bool ValidRepo(string? text) => text != null &&
        Regex.IsMatch(text, @"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9_-][a-zA-Z0-9_.-]{0,99}\z");

    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 512 * 1024 };

    internal static bool Newer(string tag)
    {
        if (!Version.TryParse(tag.TrimStart('v','V'), out var value)) return false;
        return value > typeof(App).Assembly.GetName().Version!;
    }

    private async Task CheckLatest(string repo, bool manual)
    {
        if (!ValidRepo(repo)) return;
        string status;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://api.github.com/repos/{repo}/releases/latest");
            request.Headers.UserAgent.ParseAdd("DeltaruneMusic/1.0");
            using var response = await Client.SendAsync(request);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                if (manual) MessageBox.Show(L("Публичных релизов пока нет или репозиторий закрыт.", "No public releases yet or the repository is private."), "DeltaruneMusic");
                return;
            }
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
            string tag = json.RootElement.GetProperty("tag_name").GetString() ?? "";
            if (!manual && (!settings.CheckReleases || repo != settings.ReleaseRepository)) return;
            if (Newer(tag))
            {
                if (MessageBox.Show(L("Доступна версия ", "New version ") + tag +
                    L(". Открыть GitHub?", ". Open GitHub?"), "DeltaruneMusic", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    Process.Start(new ProcessStartInfo($"https://github.com/{repo}/releases/latest") { UseShellExecute = true });
                return;
            }
            status = L("Новых версий нет.", "No updates available.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or
            KeyNotFoundException or InvalidOperationException or Win32Exception or IOException)
        {
            status = L("Проверь адрес, подключение и наличие публичного релиза.", "Check the repository, connection and public release.");
        }
        if (manual) MessageBox.Show(status, "DeltaruneMusic");
    }
}
