namespace DeltaruneMusic;

internal enum BossId { Sans, Undyne, Knight, KaizoKnight, KaizoSideB, WeirdKnight, Jevil, Spamton, WeirdSpamton, Queen, Eram, King, Tenna, Gerson, Titan, Pink, Flowery, Toriel, Papyrus, UndyneClassic, Muffet, Mettaton, Asgore, Asriel }

internal enum MusicPhase { One, Two, TwoAndHalf, Three }

internal static class Bosses
{
    public static IReadOnlyList<BossId> DisplayOrder { get; } =
        Array.AsReadOnly(Enum.GetValues<BossId>()
            .OrderBy(boss => boss is BossId.Sans or BossId.Undyne || IsUndertaleBoss(boss)).ToArray());

    public static bool HasFinaleTrack(BossId boss) => boss is BossId.Spamton or BossId.WeirdSpamton or BossId.Titan or BossId.Asriel;

    public static int PhaseCount(BossId boss) => boss == BossId.Asriel ? 4 : HasFinaleTrack(boss) ? 2 : 1;

    public static bool IsUndertaleBoss(BossId boss) => boss is
        BossId.Toriel or BossId.Papyrus or BossId.UndyneClassic or BossId.Muffet or
        BossId.Mettaton or BossId.Asgore or BossId.Asriel;

    public static bool FadesBattleTrack(BossId boss) =>
        boss is BossId.WeirdSpamton or BossId.Titan or BossId.Pink or BossId.Flowery or BossId.Papyrus or BossId.Asriel;

    public static bool FadesFinaleTrack(BossId boss) => boss is BossId.WeirdSpamton or BossId.Titan;

    public static TimeSpan FadeDuration(BossId boss, BattleState state) => (boss, state) switch
    {
        (BossId.Titan, BattleState.FadingFinale) => TimeSpan.FromMilliseconds(300),
        (BossId.Flowery, BattleState.FadingBattle) => TimeSpan.FromMilliseconds(200),
        _ => TimeSpan.FromMilliseconds(500)
    };

    public static bool UsesFinalImpact(BossId boss) =>
        boss is BossId.Knight or BossId.KaizoKnight or BossId.KaizoSideB or BossId.WeirdKnight or BossId.Toriel;

    public static string Name(BossId boss, bool english = false) => english ? boss switch
    {
        BossId.Undyne => "Undyne the Undying",
        BossId.UndyneClassic => "Undyne",
        BossId.Knight => "The Roaring Knight",
        BossId.KaizoKnight => "Kaizo Knight · Side A",
        BossId.KaizoSideB => "Kaizo Knight · Side B",
        BossId.WeirdKnight => "Knight · Weird Route",
        BossId.Spamton => "Spamton NEO",
        BossId.WeirdSpamton => "Spamton NEO · Weird Route",
        BossId.Mettaton => "Mettaton EX",
        BossId.Asgore => "Asgore",
        BossId.Asriel => "Asriel Dreemurr",
        _ => boss.ToString()
    } : boss switch
    {
        BossId.Sans => "Санс",
        BossId.Undyne => "Бессмертная Андайн",
        BossId.Knight => "Рокочущий Рыцарь",
        BossId.KaizoKnight => "Кайзо Рыцарь · Side A",
        BossId.KaizoSideB => "Кайзо Рыцарь · Side B",
        BossId.WeirdKnight => "Рыцарь · Weird Route",
        BossId.Jevil => "Джевил",
        BossId.Spamton => "Спамтон NEO",
        BossId.WeirdSpamton => "Спамтон NEO · Weird Route",
        BossId.Queen => "Королева",
        BossId.Eram => "Ерам",
        BossId.King => "Король Хаоса",
        BossId.Tenna => "Ант Тенна",
        BossId.Gerson => "Герсон",
        BossId.Titan => "Титан",
        BossId.Pink => "Розовая",
        BossId.Flowery => "Флауэри",
        BossId.Toriel => "Ториэль",
        BossId.Papyrus => "Папирус",
        BossId.UndyneClassic => "Андайн",
        BossId.Muffet => "Маффет",
        BossId.Mettaton => "Меттатон EX",
        BossId.Asgore => "Азгор",
        BossId.Asriel => "Азриэль Дримурр",
        _ => throw new ArgumentOutOfRangeException(nameof(boss))
    };
}

internal enum ScanMode { Economy, Balanced, Fast }
