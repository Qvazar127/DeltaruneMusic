using DeltaruneMusic;
using System.Globalization;
using System.Windows.Media;
using System.IO;
using System.Windows.Threading;

internal static partial class Program
{
    private static int checks;

    private static void Check(bool passed, string scenario)
    {
        if (!passed) throw new InvalidOperationException(scenario);
        checks++;
    }

    [STAThread]
    static void Main()
    {
        _ = new System.Windows.Application();
        Replay.Run();
        using var resourceStream = typeof(MainWindow).Assembly.GetManifestResourceStream("DeltaruneMusic.g.resources")!;
        using var resources = new System.Resources.ResourceReader(resourceStream);
        var sprites = resources.Cast<System.Collections.DictionaryEntry>()
            .Select(item => (string)item.Key).Where(key => key.StartsWith("textures/")).ToArray();
        Check(sprites.Length == 39 && sprites.Contains("textures/play.png") && sprites.Contains("textures/stop.png"), "embedded texture set");
        foreach (string name in sprites)
        {
            var uri = new Uri("/DeltaruneMusic;component/" + name, UriKind.Relative);
            using var embedded = System.Windows.Application.GetResourceStream(uri).Stream;
            var image = new System.Windows.Media.Imaging.PngBitmapDecoder(embedded,
                System.Windows.Media.Imaging.BitmapCreateOptions.None,
                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
            Check(image.PixelWidth > 0 && image.PixelHeight > 0, name);
            if (name == "textures/heart.png")
                Check(image.PixelWidth == 21 && image.PixelHeight == 22, "new heart");
        }
        TestStyles();
        TestFrames();
        TestRush();
        TestBossRush();
        TestPink();
        TestTransitions();
        TestRapidSelection();
        TestClock();
        TestBattle();
        TestTracks();
        TestFiles();
        if (Environment.GetEnvironmentVariable("DM_NO_AUDIO") != "1") TestPlayer();
        Console.WriteLine($"Passed {checks} checks");
    }

    static void TestStyles()
    {
        var styles = new System.Windows.ResourceDictionary
        {
            Source = new Uri("/DeltaruneMusic;component/UI/PlayerStyles.xaml", UriKind.Relative)
        };
        var font = (FontFamily)styles["Pixel"];
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            var label = new FormattedText("MusicМузыка", CultureInfo.InvariantCulture,
                System.Windows.FlowDirection.LeftToRight, new Typeface(font, System.Windows.FontStyles.Normal,
                    System.Windows.FontWeights.Normal, System.Windows.FontStretches.Normal), 16, Brushes.White, 1);
            context.DrawText(label, new System.Windows.Point());
        }
        static IEnumerable<GlyphRunDrawing> Glyphs(Drawing node) => node switch
        {
            GlyphRunDrawing run => [run],
            DrawingGroup group => group.Children.SelectMany(Glyphs),
            _ => []
        };
        var runs = Glyphs(drawing).ToArray();
        Check(runs.Length > 0 && runs.All(run =>
            run.GlyphRun.GlyphTypeface.FamilyNames.Values.Contains("Undertale Battle Font") &&
            run.GlyphRun.GlyphTypeface.FontUri.AbsoluteUri.EndsWith(
                "/DeltaruneMusic;component/Undertale-Battle-Font.ttf", StringComparison.OrdinalIgnoreCase)),
            "Player must render text with embedded Undertale Battle Font");
        Check(styles["LibraryRow"] is System.Windows.Style, "library style");
    }

    static void TestClock()
    {
        using var idle = new FrameClock(Dispatcher.CurrentDispatcher, () => { }, new CaptureSource());
        int ticks = 0;
        using var active = new FrameClock(Dispatcher.CurrentDispatcher, () => ticks++, new CaptureSource());
        for (int i = 0; i < 25; i++)
        {
            int before = ticks;
            active.Start();
            long deadline = Environment.TickCount64 + 2000;
            while (ticks == before && Environment.TickCount64 < deadline)
            {
                Thread.Sleep(2);
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            }
            active.Stop();
            Check(ticks > before, $"clock restart {i}");
        }
        int beforeClose = ticks;
        active.Start();
        Thread.Sleep(25);
        active.Dispose();
        active.Dispose();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
        Check(ticks == beforeClose, "discard ticks after shutdown");
    }

    static void TestRapidSelection()
    {
        var session = new BossSession { Mode = ScanMode.Fast };
        for (int i = 0; i < 30; i++)
        {
            var boss = i % 2 == 0 ? BossId.KaizoSideB : BossId.KaizoKnight;
            session.Observe(TimeSpan.FromMilliseconds(i * 40), (id, cue) =>
                id == BossId.Sans && cue == Cue.FightList || id == boss && cue == Cue.SelectedTitle);
            Check(session.Boss == boss && session.State == BattleState.Selected, $"card {i}");
        }
        session.Observe(TimeSpan.FromMilliseconds(1200), (id, cue) =>
            id == BossId.Sans && cue == Cue.FightMusicPanel ||
            id == BossId.KaizoSideB && cue == Cue.CardTitle);
        Check(session.Boss == BossId.KaizoSideB, "latest setup takes priority");
        session.Reset();
        session.SetPlaybackTargets([], []);
        session.Observe(TimeSpan.FromSeconds(2), (_, _) => throw new Exception("unnecessary scan"));
        Check(session.Boss == null, "disabled profiles");
    }

    static void TestTransitions()
    {
        var controller = new AutoplayController();
        PlaybackTransition Step(BattleState state, bool rush = false) =>
            controller.Advance(BossId.Asriel, state, rush, NavigationArea.Menu);
        Check(!Step(BattleState.Selected).LeaveNavigation, "keep menu on card");
        var start = Step(BattleState.Playing);
        Check(start.LeaveNavigation && start.PreparedPhase == MusicPhase.One, "enter battle");
        Check(Step(BattleState.Playing).PreparedPhase == null, "do not restart on every frame");
        Check(Step(BattleState.Playing, true).Restart, "rush handoff");
        Check(Step(BattleState.FadingBattle).Fade != null, "fade begins");
        Check(Step(BattleState.FadingBattle).Fade == null, "fade not repeated");
        Check(Step(BattleState.LastPhase).PreparedPhase == MusicPhase.Three, "His Theme");
    }

    static void TestRush()
    {
        var session = new BossSession();
        void Frame(int ms, BossId boss, params Cue[] cues) =>
            session.Observe(TimeSpan.FromMilliseconds(ms), (id, cue) =>
                id == BossId.Knight && cue == Cue.ArenaHud ||
                id == BossId.Sans && cue == Cue.KnightRushCard && ms == 0 ||
                id == boss && cues.Contains(cue));
        Frame(0, BossId.Knight, Cue.CombatId, Cue.ArenaProof);
        Check(session.RushStep == 1, "Knight Rush starts");
        Frame(100, BossId.WeirdKnight, Cue.ArenaProof, Cue.Start);
        Frame(160, BossId.WeirdKnight, Cue.ArenaProof, Cue.Start);
        Check(session.Boss == BossId.WeirdKnight, "Weird Route");
        Frame(200, BossId.KaizoKnight, Cue.CombatId, Cue.ArenaProof);
        Frame(260, BossId.KaizoKnight, Cue.CombatId, Cue.ArenaProof);
        Check(session.Boss == BossId.KaizoKnight, "Side A");
        Frame(310, BossId.KaizoKnight, Cue.FinalImpact);
        Check(session.State == BattleState.Playing, "non-final hit");
        Frame(400, BossId.KaizoKnight, Cue.FinalHit, Cue.FinalImpact);
        Frame(500, BossId.KaizoKnight);
        Frame(560, BossId.KaizoKnight);
        Frame(650, BossId.KaizoSideB, Cue.CombatId, Cue.ArenaProof);
        Frame(710, BossId.KaizoSideB, Cue.CombatId, Cue.ArenaProof);
        Check(session.Boss == BossId.KaizoSideB, "Side B after a confirmed gap");
    }

    static void TestBossRush()
    {
        var session = new BossSession();
        BossId[] order = [BossId.Jevil, BossId.King, BossId.Spamton, BossId.Queen, BossId.Tenna,
            BossId.Knight, BossId.Gerson, BossId.Titan, BossId.Pink, BossId.Flowery];
        for (int index = 0; index < order.Length; index++)
        {
            var current = order[index];
            bool Sees(BossId id, Cue cue) =>
                id == BossId.Sans && cue == Cue.BossRushCard && index == 0 ||
                id == BossId.Knight && cue == Cue.ArenaHud && current != BossId.Flowery ||
                id == current && cue is (Cue.CombatId or Cue.ArenaProof or Cue.RushArrival);
            session.Observe(TimeSpan.FromMilliseconds(index * 150), Sees);
            session.Observe(TimeSpan.FromMilliseconds(index * 150 + 80), Sees);
            Check(session.Boss == current && session.RushStep == index + 1, $"Boss Rush {current}");
        }
        session.Observe(TimeSpan.FromSeconds(2), (_, cue) => cue == Cue.BossRushResult);
        Check(session.Boss == null && session.RushStep == 0, "exit Boss Rush");
    }

    static void TestPink()
    {
        var session = new BossSession();
        int time = 0;
        void Frame(Cue signal)
        {
            session.Observe(TimeSpan.FromMilliseconds(time), (id, cue) =>
                id == BossId.Knight && cue == Cue.ArenaHud || id == BossId.Pink && cue == signal);
            time += 150;
        }
        Frame(Cue.CombatId);
        Check(session.Boss == BossId.Pink, "Pink arena");
        Frame(Cue.PinkCurtain);
        Frame(Cue.PinkFirstScene);
        Frame(Cue.PinkResetAttack);
        Frame(Cue.PinkCurtain);
        Frame(Cue.PinkSecondScene);
        Frame(Cue.PinkCurtain);
        Check(session.State == BattleState.Playing, "Pink reset attack");
        Frame(Cue.PinkFirstScene);
        Frame(Cue.PinkCurtain);
        Frame(Cue.PinkSecondScene);
        Check(session.State == BattleState.Playing, "two curtains");
        Frame(Cue.PinkCurtain);
        Check(session.State == BattleState.FadingBattle, "third curtain");
    }

    static void TestFrames()
    {
        var matcher = new Recognition(new());
        foreach (var frame in new[] { new PixelBox(0, 0, 1920, 1080), new PixelBox(53, 80, 1280, 720) })
        {
            byte[] Solid(PixelBox box, byte value) => Enumerable.Repeat(value, box.Width * box.Height).ToArray();
            Check(matcher.Match(Cue.AsrielFlashFull, frame, box => Solid(box, 255)), "white flash");
            Check(!matcher.Match(Cue.AsrielFlashFull, frame, box => Solid(box, 190)), "dim scene");
            Check(!matcher.Match(Cue.AsrielFlashFull, frame, box => Solid(box, box.X < 500 ? (byte)255 : (byte)0)), "one-sided flash");
            Check(matcher.Match(Cue.AsrielFlashClear, frame, box => Solid(box, 0)), "flash ended");
            Check(!matcher.Match(Cue.AsrielFlashClear, frame, _ => null), "missing frame");
            Check(!matcher.Match(Cue.PinkCurtain, frame, box => Solid(box, 0)), "empty arena");
        }
    }

    static void TestBattle()
    {
        var battle = new Battle();
        void Frame(int ms, params Cue[] cues) => battle.Observe(TimeSpan.FromMilliseconds(ms), cues.Contains, true);
        battle.AttachToFight(false);
        Frame(0, Cue.Spare);
        Check(battle.State == BattleState.Spared, "mercy");
        Frame(10, Cue.Refusal, Cue.DialogueClosed);
        Frame(20, Cue.DialogueClosed);
        Check(battle.State == BattleState.Spared, "short interruption");
        Frame(70, Cue.DialogueClosed);
        Frame(90, Cue.Spare);
        Check(battle.State == BattleState.Playing, "mercy can only pause once");
        Frame(110, Cue.FinalImpact);
        Check(battle.State == BattleState.Playing, "ordinary attack");
        Frame(130, Cue.FinalHit);
        Check(battle.State == BattleState.Playing, "warning before impact");
        Frame(160, Cue.FinalImpact);
        Check(battle.State == BattleState.Finishing, "final impact");
        Frame(190, Cue.Defeat);
        Check(battle.State == BattleState.Retry, "defeat");
    }

    static void TestTracks()
    {
        var settings = new Settings();
        settings.SetPhaseTrack(BossId.Asriel, MusicPhase.One, "first.ogg");
        Check(settings.GetPhaseTrack(BossId.Asriel, MusicPhase.Two) == "first.ogg", "first fallback");
        settings.SetPhaseTrack(BossId.Asriel, MusicPhase.TwoAndHalf, "save.ogg");
        Check(settings.GetPhaseTrack(BossId.Asriel, MusicPhase.Three) == "save.ogg", "interlude fallback");
        settings.SetPhaseTrack(BossId.Asriel, MusicPhase.Three, "his.ogg");
        Check(settings.GetPhaseTrack(BossId.Asriel, MusicPhase.Three) == "his.ogg", "last phase");
    }

    static void TestPlayer()
    {
        var file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.wav");
        try
        {
            using (var writer = new NAudio.Wave.WaveFileWriter(file, new NAudio.Wave.WaveFormat(44100, 16, 1)))
                writer.Write(new byte[88200], 0, 88200);
            using var player = new TrackPlayer { Volume = 0 };
            string? error = null;
            player.Error += message => error = message;
            void Wait(Func<bool> done, string name)
            {
                var until = Environment.TickCount64 + 4000;
                while (!done() && error == null && Environment.TickCount64 < until)
                {
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
                    Thread.Sleep(5);
                }
                Check(error == null && done(), $"{name} {error}");
            }
            player.Load(file);
            player.Play();
            Wait(() => player.Playing, "queued play");
            player.FadeToPause(TimeSpan.FromMilliseconds(40));
            Wait(() => player.Paused, "fade to pause");
            player.Play();
            Check(player.Playing, "resume");
            player.FadeOut(TimeSpan.FromMilliseconds(40));
            Wait(() => !player.Playing && !player.Paused && player.Ready, "fade to stop");
            player.Play();
            player.FadeOutAndDispose(TimeSpan.FromMilliseconds(40));
            Wait(() => !player.Available, "release decoder");

            var ogg = Path.ChangeExtension(file, ".ogg");
            try
            {
                using (var input = typeof(Program).Assembly.GetManifestResourceStream("PlayerTests.tone.ogg")!)
                using (var output = File.Create(ogg)) input.CopyTo(output);
                player.Load(ogg, forPreview: true);
                player.Play();
                Wait(() => player.Playing, "OGG preview");
                player.SeekPreview(0.5);
                player.Pause();
                Check(player.Paused, "OGG pause");
                player.Play();
                Wait(() => player.Playing, "OGG resume");
            }
            finally
            {
                player.Dispose();
                File.Delete(ogg);
            }

            var settings = new Settings { Volume = 0 };
            settings.SetNavigationTrack(NavigationArea.Menu, file);
            var session = new BossSession();
            using var engine = new PlaybackEngine(session, settings, System.Diagnostics.Stopwatch.StartNew());
            engine.Error += message => error = message;
            int ms = 0;
            void Navigate(Cue signal)
            {
                session.Observe(TimeSpan.FromMilliseconds(ms), (id, cue) =>
                    id == BossId.Sans && (cue == signal || signal == Cue.Shop && cue == Cue.ShopControls));
                engine.Update();
                ms += 100;
            }
            Navigate(Cue.Lobby);
            Wait(() => engine.Current.Playing, "menu playback");
            var menu = engine.Current;
            foreach (var cue in new[] { Cue.Party, Cue.Shop, Cue.Lobby })
            {
                Navigate(cue);
                var area = cue == Cue.Shop ? NavigationArea.Shop :
                    cue == Cue.Party ? NavigationArea.Party : NavigationArea.Menu;
                Check(session.Area == area && engine.Current == menu && menu.Playing, $"continuous {cue}");
            }
            var alternate = Path.ChangeExtension(file, ".party.wav");
            try
            {
                File.Copy(file, alternate);
                settings.SetNavigationTrack(NavigationArea.Party, alternate);
                Navigate(Cue.Party);
                Check(engine.Current != menu && menu.Playing, "previous decoder kept during transition");
                Navigate(Cue.Lobby);
                Check(engine.Current == menu && menu.Playing, "rapid return keeps menu decoder");
                Navigate(Cue.Party);
                Wait(() => engine.Current.Ready, "load party");
                Navigate(Cue.Party);
                Wait(() => !menu.Available && engine.Current.Playing, "party fade completes");
                engine.Reset();
                Check(!engine.Current.Playing, "stop all playback");
            }
            finally
            {
                engine.Dispose();
                File.Delete(alternate);
            }
        }
        finally { File.Delete(file); }
    }
}
