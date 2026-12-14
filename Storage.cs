using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeltaruneMusic;

internal enum CaptureMode { Auto, Dxgi, Wgc }

internal sealed class Settings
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
    public bool LightTheme { get; set; }
    public bool English { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "ru";
    public Dictionary<Cue, List<Pattern>> Patterns { get; set; } = [];
    public Dictionary<BossId, string> Tracks { get; set; } = [];
    public Dictionary<BossId, string> FinaleTracks { get; set; } = [];
    public Dictionary<BossId, string> InterludeTracks { get; set; } = [];
    public Dictionary<BossId, string> LastPhaseTracks { get; set; } = [];
    public Dictionary<BossId, Dictionary<Cue, List<Pattern>>> BossPatterns { get; set; } = [];
    public Dictionary<BossId, CustomBossProfile> CustomBosses { get; set; } = [];
    public Dictionary<NavigationArea, string> NavigationTracks { get; set; } = [];

    public IEnumerable<BossId> AllBosses() => Bosses.DisplayOrder.Concat(CustomBosses.Keys.Order());
    public int PhaseCount(BossId boss) => CustomBosses.TryGetValue(boss, out var profile)
        ? profile.Phases.Count : Bosses.PhaseCount(boss);
    public string BossName(BossId boss) => CustomBosses.TryGetValue(boss, out var profile)
        ? profile.Name : Bosses.Name(boss, English);

    public BossId SaveCustomBoss(BossId? existing, CustomBossProfile profile)
    {
        int id = CustomBossProfile.FirstCustomBossId;
        if (existing is null)
            while (CustomBosses.ContainsKey((BossId)id))
                id++;

        var boss = existing ?? (BossId)id;
        CustomBosses[boss] = profile;
        if (BossPatterns.TryGetValue(boss, out var patterns))
        {
            var phaseCues = profile.Phases.SelectMany(phase => new[] { CustomCue.Start(phase.Key), CustomCue.Fade(phase.Key) }).ToHashSet();
            foreach (var cue in patterns.Keys.Where(cue => CustomCue.IsPhase(cue) && !phaseCues.Contains(cue)).ToArray())
                patterns.Remove(cue);
        }
        return boss;
    }

    public IEnumerable<Cue> RequiredCues(BossId boss)
    {
        if (!CustomBosses.TryGetValue(boss, out var profile))
            yield break;
        yield return Cue.Boss;
        foreach (var phase in profile.Phases)
            yield return CustomCue.Start(phase.Key);
        yield return Cue.End;
    }

    public Dictionary<BossId, int[]> ReadyCustomBosses() =>
        CustomBosses.Where(entry => RequiredCues(entry.Key).All(cue => HasCustom(entry.Key, cue)))
            .ToDictionary(entry => entry.Key, entry => entry.Value.Phases.Select(phase => phase.Key).ToArray());

    public void RemoveCustomBoss(BossId boss)
    {
        if (CustomBosses.Remove(boss))
            BossPatterns.Remove(boss);
    }

    public static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeltaruneMusic", "sans.json");

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly Dictionary<BossId, Dictionary<Cue, List<Pattern>>> BuiltIn = ReadBuiltIn();

    private static T ReadResource<T>(string file)
    {
        using var resource = typeof(Settings).Assembly.GetManifestResourceStream("DeltaruneMusic." + file)
            ?? throw new InvalidOperationException($"Встроенные кадры отсутствуют: {file}");
        return JsonSerializer.Deserialize<T>(resource, Json)
            ?? throw new InvalidOperationException($"Не удалось прочитать встроенные кадры: {file}");
    }

    private static Dictionary<BossId, Dictionary<Cue, List<Pattern>>> ReadBuiltIn()
    {
        var all = ReadResource<Dictionary<BossId, Dictionary<Cue, List<Pattern>>>>("BossDefaults.json");
        var sans = ReadResource<Dictionary<Cue, List<Pattern>>>("SansDefaults.json");
        foreach (var profile in all.Values)
            profile.TryAdd(Cue.Menu, sans[Cue.Menu]);
        all[BossId.Sans] = sans;
        return all;
    }

    public string? GetTrack(BossId boss) => GetAssignedTrack(boss, MusicPhase.One);

    public string? GetBattleTrack(BossId boss)
    {
        string? file = GetTrack(boss);
        return boss == BossId.WeirdSpamton && string.IsNullOrWhiteSpace(file) ? GetTrack(BossId.Spamton) : file;
    }

    public string? GetPlaybackTrack(BossId boss, MusicPhase phase) =>
        GetPhaseTrack(boss, boss == BossId.Asriel && KeepAsrielTrack ? MusicPhase.One : phase);

    public string? GetNavigationTrack(NavigationArea area) => NavigationTracks.GetValueOrDefault(area);

    public string? GetNavigationPlaybackTrack(NavigationArea area)
    {
        var assigned = GetNavigationTrack(area);
        return string.IsNullOrWhiteSpace(assigned) && area is (NavigationArea.Party or NavigationArea.Shop)
            ? GetNavigationTrack(NavigationArea.Menu) : assigned;
    }

    public void SetNavigationTrack(NavigationArea area, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            NavigationTracks.Remove(area);
        else
            NavigationTracks[area] = path;
    }

    public string? GetAssignedTrack(BossId boss, MusicPhase phase) =>
        CustomBosses.TryGetValue(boss, out var custom)
            ? custom.Phases.ElementAtOrDefault((int)phase)?.Track
            : phase switch
    {
        MusicPhase.One when boss == BossId.Sans => Track,
        MusicPhase.One => Tracks.GetValueOrDefault(boss),
        MusicPhase.Two => FinaleTracks.GetValueOrDefault(boss),
        MusicPhase.TwoAndHalf => InterludeTracks.GetValueOrDefault(boss),
        MusicPhase.Three => LastPhaseTracks.GetValueOrDefault(boss),
        _ => null
    };

    public string? GetPhaseTrack(BossId boss, MusicPhase phase)
    {
        if (phase == MusicPhase.One)
            return GetBattleTrack(boss);

        var assigned = GetAssignedTrack(boss, phase);
        if (!string.IsNullOrWhiteSpace(assigned))
            return assigned;

        return boss == BossId.Asriel && (phase is MusicPhase.Two or MusicPhase.Three)
            ? GetPhaseTrack(boss, MusicPhase.TwoAndHalf)
            : GetBattleTrack(boss);
    }

    public void SetPhaseTrack(BossId boss, MusicPhase phase, string? file)
    {
        if (CustomBosses.TryGetValue(boss, out var custom))
        {
            custom.Phases[(int)phase].Track = file;
            return;
        }
        if (boss == BossId.Sans && phase == MusicPhase.One)
        {
            Track = file;
            return;
        }

        var tracks = phase switch
        {
            MusicPhase.One => Tracks,
            MusicPhase.Two => FinaleTracks,
            MusicPhase.TwoAndHalf => InterludeTracks,
            MusicPhase.Three => LastPhaseTracks,
            _ => throw new ArgumentOutOfRangeException(nameof(phase))
        };
        if (string.IsNullOrWhiteSpace(file))
            tracks.Remove(boss);
        else
            tracks[boss] = file;
    }

    public void ClearTrackAssignments()
    {
        Track = null;
        Tracks.Clear();
        FinaleTracks.Clear();
        InterludeTracks.Clear();
        LastPhaseTracks.Clear();
        NavigationTracks.Clear();
        foreach (var profile in CustomBosses.Values)
            foreach (var phase in profile.Phases)
                phase.Track = null;
    }

    public void RestoreLocalTracks(Settings current)
    {
        NavigationTracks = new(current.NavigationTracks);
        foreach (var boss in Bosses.DisplayOrder)
            for (int i = 0; i < Bosses.PhaseCount(boss); i++)
                SetPhaseTrack(boss, (MusicPhase)i, current.GetAssignedTrack(boss, (MusicPhase)i));

        var oldProfiles = current.CustomBosses.Values.ToLookup(profile => profile.Identity);
        foreach (var profile in CustomBosses.Values)
        {
            var old = oldProfiles[profile.Identity].FirstOrDefault();
            if (old is null)
                continue;
            var previousTracks = old.Phases.ToDictionary(phase => phase.Key, phase => phase.Track);
            foreach (var phase in profile.Phases)
                phase.Track = previousTracks.GetValueOrDefault(phase.Key);
        }
    }

    private Dictionary<Cue, List<Pattern>>? Custom(BossId boss) =>
        boss == BossId.Sans ? Patterns : BossPatterns.GetValueOrDefault(boss);

    public void AddPattern(BossId boss, Cue cue, Pattern pattern)
    {
        var custom = Custom(boss);
        if (custom is null)
            BossPatterns[boss] = custom = [];
        if (!custom.TryGetValue(cue, out var list))
            custom[cue] = list = [];
        list.Add(pattern);
    }

    public IReadOnlyList<Pattern> CustomPatterns(BossId boss, Cue cue) =>
        Custom(boss)?.GetValueOrDefault(cue) is { } patterns ? patterns : [];

    public bool RemovePattern(BossId boss, Cue cue, Pattern pattern)
    {
        var custom = Custom(boss);
        if (custom?.GetValueOrDefault(cue) is not { } patterns || !patterns.Remove(pattern))
            return false;
        if (patterns.Count == 0)
            custom.Remove(cue);
        return true;
    }

    public bool HasCustom(BossId boss, Cue cue) => Custom(boss)?.GetValueOrDefault(cue)?.Count > 0;

    public Recognition CreateRecognition(BossId boss)
    {
        var combined = BuiltIn.TryGetValue(boss, out var defaults)
            ? defaults.ToDictionary(pair => pair.Key, pair => pair.Value.ToList())
            : new Dictionary<Cue, List<Pattern>> { [Cue.Menu] = BuiltIn[BossId.Sans][Cue.Menu].ToList() };
        if (CustomBosses.ContainsKey(boss))
            combined[Cue.Defeat] = BuiltIn[BossId.Sans][Cue.CommonDefeat].ToList();
        if (Custom(boss) is { } samples)
        {
            foreach (var (cue, custom) in samples)
            {
                var target = boss == BossId.Titan && cue == Cue.BattleFade ? Cue.CustomBattleFade : cue;
                if (!combined.TryGetValue(target, out var list))
                    combined[target] = list = [];
                list.AddRange(custom);
            }
        }
        return new Recognition(combined);
    }

    public int Count(BossId boss, Cue cue)
    {
        var builtInCue = boss == BossId.Toriel && cue == Cue.FinalImpact ? Cue.TorielFace : cue;
        int builtIn = CustomBosses.ContainsKey(boss) && cue == Cue.Defeat
            ? BuiltIn[BossId.Sans][Cue.CommonDefeat].Count
            : BuiltIn.GetValueOrDefault(boss)?.GetValueOrDefault(builtInCue)?.Count ?? 0;
        return builtIn +
            (Custom(boss)?.GetValueOrDefault(cue)?.Count ?? 0);
    }

    private static bool IsBuiltIn(BossId boss, Cue cue, Pattern pattern) =>
        MatchesBuiltIn(boss, cue, pattern) ||
        (cue == Cue.End && MatchesBuiltIn(boss, Cue.Defeat, pattern));

    private static bool MatchesBuiltIn(BossId boss, Cue cue, Pattern pattern) =>
        BuiltIn.TryGetValue(boss, out var profile) && profile.TryGetValue(cue, out var samples) && samples.Any(reference =>
            reference.Region == pattern.Region && reference.Width == pattern.Width &&
            reference.Height == pattern.Height && reference.Pixels.AsSpan().SequenceEqual(pattern.Pixels));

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
