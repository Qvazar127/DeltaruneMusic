namespace DeltaruneMusic;

internal enum Cue { Boss, Intro, IntroText, Start, FirstTurn, Spare, Refusal, DialogueClosed, Resume, FinalHit, End, Defeat, Menu, ArenaHud, CombatId, FinalImpact, MusicStop, FinaleStart, FinaleStop, FinaleFade, CardArt, EramBlackout, SpamtonBlackout, BattleFade, BattleBright, BattleDim, WeirdAura, ArenaProof, WeirdBlackout, PinkCurtain, CardScreen, TitanImpactWing, CustomBattleFade, UndertaleHud, PapyrusBones, BattleResume, IntermediateStart, LastPhaseStart, PlayerControls, TorielFace, Lobby, Party, Shop, ShopControls, FightOptions, FightList, CardTitle, SelectedTitle, LeavePrompt, ExitMosaic, ExitBlackout, PinkFirstScene, PinkSecondScene, PinkResetAttack, FightSetup, WeirdKnightMosaic, FightEntryMosaic, FightMusicPanel, BossRushCard, KnightRushCard, BossRushResult, KnightRushResult, RushArrival, CommonDefeat, AsrielFlashIntro, AsrielFlashReturn, AsrielFlashFull, AsrielFlashClear, ModifierEditor, SpamtonPortrait, OpeningHud, KingSpade }
internal enum BattleState { Waiting, Selected, Intro, Playing, Spared, Finishing, FadingBattle, Finale, FadingFinale, FinaleDone, Retry, Intermediate, LastPhase }
internal enum NavigationArea { None, Menu, Party, Shop }

internal readonly record struct HotkeyGesture(uint Key, uint Modifiers)
{
    public const uint Alt = 1;
    public const uint Control = 2;
    public const uint Shift = 4;
    public static HotkeyGesture DefaultCapture => new(0x76, Control);
    public static HotkeyGesture DefaultAutoplay => new(0x75, 0);
    public static HotkeyGesture PreviousDefaultAutoplay => new(0x78, Control | Alt);

    public bool Valid => (Modifiers & ~(Alt | Control | Shift)) == 0 &&
        (Key is >= 0x70 and <= 0x7A or >= 0x7C and <= 0x87 ||
         (Modifiers & (Alt | Control)) != 0 && Key is (>= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A));
}
