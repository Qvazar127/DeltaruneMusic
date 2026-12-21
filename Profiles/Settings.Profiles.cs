using System.Text.Json;

namespace DeltaruneMusic;

internal sealed partial class Settings
{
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
}
