using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeltaruneMusic;

internal enum CaptureMode { Auto, Dxgi, Wgc }

internal sealed partial class Settings
{
    // Keep the original Sans keys so older saves carry over without a conversion step.
    public string? Track { get; set; }
    public double Volume { get; set; } = 0.65;
    public CaptureMode Capture { get; set; } = CaptureMode.Auto;
    public ScanMode Mode { get; set; } = ScanMode.Balanced;
    public bool PauseAfterPapyrusBones { get; set; } = true;
    public bool KeepAsrielTrack { get; set; }
    public HotkeyGesture AutoplayHotkey { get; set; } = HotkeyGesture.DefaultAutoplay;
    public HotkeyGesture CaptureHotkey { get; set; } = HotkeyGesture.DefaultCapture;
    public bool AutoplayHotkeyMigrated { get; set; }
    public bool PinDiagnostics { get; set; } = true;
    public bool TrayOnMinimize { get; set; }
    public bool CheckReleases { get; set; } = true;
    public string? ReleaseRepository { get; set; } = "Qvazar127/DeltaruneMusic";
    public bool English { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "ru";
    public Dictionary<Cue, List<Pattern>> Patterns { get; set; } = [];
    public Dictionary<BossId, string> Tracks { get; set; } = [];
    public Dictionary<BossId, string> FinaleTracks { get; set; } = [];
    public Dictionary<BossId, string> InterludeTracks { get; set; } = [];
    public Dictionary<BossId, string> LastPhaseTracks { get; set; } = [];
    public Dictionary<BossId, Dictionary<Cue, List<Pattern>>> BossPatterns { get; set; } = [];
    public Dictionary<BossId, CustomBossProfile> CustomBosses { get; set; } = [];
    public Dictionary<NavigationArea, string> NavigationTracks { get; set; } = [];

    public static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeltaruneMusic", "sans.json");

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly Dictionary<BossId, Dictionary<Cue, List<Pattern>>> BuiltIn = ReadBuiltIn();

    public static Settings Load()
    {
        if (!File.Exists(Path))
            return new Settings();

        var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path), Json) ?? new Settings();
        return Normalize(settings);
    }

    internal static Settings Normalize(Settings settings)
    {
        settings.Volume = double.IsFinite(settings.Volume) ? Math.Clamp(settings.Volume, 0, 1) : 0.65;
        if (!Enum.IsDefined(settings.Capture)) settings.Capture = CaptureMode.Auto;
        if (!Enum.IsDefined(settings.Mode)) settings.Mode = ScanMode.Balanced;
        settings.Patterns ??= [];
        settings.Tracks ??= [];
        settings.FinaleTracks ??= [];
        settings.InterludeTracks ??= [];
        settings.LastPhaseTracks ??= [];
        settings.BossPatterns ??= [];
        settings.CustomBosses ??= [];
        settings.NavigationTracks ??= [];
        foreach (var area in settings.NavigationTracks.Keys.ToArray())
            if (area is not (NavigationArea.Menu or NavigationArea.Party or NavigationArea.Shop))
                settings.NavigationTracks.Remove(area);
        if (!settings.AutoplayHotkey.Valid ||
            (!settings.AutoplayHotkeyMigrated && settings.AutoplayHotkey == HotkeyGesture.PreviousDefaultAutoplay))
            settings.AutoplayHotkey = HotkeyGesture.DefaultAutoplay;
        settings.AutoplayHotkeyMigrated = true;
        if (!settings.CaptureHotkey.Valid)
            settings.CaptureHotkey = HotkeyGesture.DefaultCapture;

        foreach (var (boss, profile) in settings.CustomBosses.ToArray())
        {
            if ((int)boss < CustomBossProfile.FirstCustomBossId || string.IsNullOrWhiteSpace(profile?.Name))
            {
                settings.CustomBosses.Remove(boss);
                continue;
            }
            profile.Name = profile.Name.Trim();
            profile.Phases = (profile.Phases ?? []).Where(phase => phase is not null && CustomCue.ValidPhase(phase.Key))
                .DistinctBy(phase => phase.Key).ToList();
            if (profile.Phases.Count == 0)
                profile.Phases.Add(new CustomPhase { Key = 1 });
            profile.NextPhaseKey = Math.Max(profile.NextPhaseKey, profile.Phases.Max(phase => phase.Key) + 1);
            if (profile.Identity == Guid.Empty)
                profile.Identity = Guid.NewGuid();
        }

        foreach (var boss in settings.AllBosses())
        {
            if (settings.Custom(boss) is not { } custom)
                continue;

            foreach (var cue in custom.Keys.ToArray())
            {
                if (custom[cue] is { } patterns)
                    patterns.RemoveAll(pattern => pattern is null || !pattern.Valid || IsBuiltIn(boss, cue, pattern));
                else
                    custom.Remove(cue);
            }
        }

        return settings;
    }

    public void Save()
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        string temporary = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, Json));
            File.Move(temporary, Path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
