using System.ComponentModel;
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
        UpdateMeter();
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
        // A disconnected music drive must not delay the release check.
        var updates = settings.CheckReleases && ValidRepo(settings.ReleaseRepository)
            ? CheckLatest(settings.ReleaseRepository!, false) : Task.CompletedTask;
        var missing = await FindMissing();
        if (missing.Length > 0 && !running && !workingWithConfig)
            Message.Text = L("Нет файлов", "Missing files") + $" · {missing.Length}  · " + ToolsButton.Content;
        await updates;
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
            Text = App.ProductTitle,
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

    private async Task CheckLatest(string repo, bool manual)
    {
        if (!ValidRepo(repo)) return;
        string status;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://api.github.com/repos/{repo}/releases/latest");
            request.Headers.UserAgent.ParseAdd("DeltaruneMusic/" + App.VersionText);
            using var response = await Client.SendAsync(request);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                if (manual && IsLoaded) MessageBox.Show(L("Публичных релизов пока нет или репозиторий закрыт.", "No public releases yet or the repository is private."), "DeltaruneMusic");
                return;
            }
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
            if (!IsLoaded || repo != settings.ReleaseRepository || (!manual && !settings.CheckReleases)) return;
            var release = ReleaseInfo.Parse(json.RootElement);
            if (release.Version > App.CurrentVersion)
            {
                ShowUpdate(repo, release, manual);
                return;
            }
            status = L("Новых версий нет.", "No updates available.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or
            KeyNotFoundException or InvalidOperationException or Win32Exception or IOException)
        {
            status = L("Проверь адрес, подключение и наличие публичного релиза.", "Check the repository, connection and public release.");
        }
        if (manual && IsLoaded) MessageBox.Show(status, "DeltaruneMusic");
    }
}
