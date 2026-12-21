namespace DeltaruneMusic;

internal sealed class CustomBossProfile
{
    public const int FirstCustomBossId = 1000;
    public Guid Identity { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public List<CustomPhase> Phases { get; set; } = [new() { Key = 1 }];
    public int NextPhaseKey { get; set; } = 2;

    public CustomBossProfile Copy() => new()
    {
        Identity = Identity,
        Name = Name,
        Phases = Phases.Select(phase => new CustomPhase { Key = phase.Key, Name = phase.Name, Track = phase.Track }).ToList(),
        NextPhaseKey = NextPhaseKey
    };
}

internal sealed class CustomPhase
{
    public int Key { get; set; }
    public string? Name { get; set; }
    public string? Track { get; set; }
}

internal static class CustomCue
{
    private const int First = 1000;

    public static bool ValidPhase(int phase) => phase is > 0 and < (int.MaxValue - First) / 2;
    public static Cue Start(int phase) => (Cue)(First + 2 * phase);
    public static Cue Fade(int phase) => (Cue)(First + 2 * phase + 1);
    public static bool IsPhase(Cue cue) => (int)cue >= First;
}
