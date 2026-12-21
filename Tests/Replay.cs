using System.Diagnostics;
using System.IO;
using DeltaruneMusic;

internal static class Replay
{
    public static void Run()
    {
        var ff = Environment.GetEnvironmentVariable("DM_FFMPEG");
        var videos = Environment.GetEnvironmentVariable("DM_VIDEOS");
        if (videos == null) return;
        ff ??= "ffmpeg";
        var manifest = Environment.GetEnvironmentVariable("DM_REPLAY_MAP");
        var paths = manifest == null ? null :
            System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(manifest));
        int processed = 0;
        foreach (var (name, start, length) in new (string, int, int)[] {
            ("pink",0,34), ("asgore",0,13),
            ("menu-return",0,20), ("weird-knight",134,15),
            ("knight-rush",0,18), ("asriel",0,24) })
        {
            var filename = paths?.GetValueOrDefault(name);
            var path = Path.Combine(videos, filename ?? $"{name}.mp4");
            if (!File.Exists(path))
            {
                if (filename != null) throw new FileNotFoundException(name, path);
                continue;
            }
            processed++;
            var info = new ProcessStartInfo(ff) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[]{"-nostdin","-loglevel","error","-threads","3","-ss",start.ToString(),"-i",path,
                    "-t", length.ToString(), "-an","-vf","fps=10,scale=1920:1080","-pix_fmt","gray","-f","rawvideo","pipe:1"})
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info)!;
            var source = process.StandardOutput.BaseStream;
            var pixels = new byte[1920*1080];
            var buffer = new byte[pixels.Length];
            byte[] Read(PixelBox box)
            {
                for(int row=0;row<box.Height;row++)
                    Buffer.BlockCopy(pixels,(box.Y+row)*1920+box.X,buffer,row*box.Width,box.Width);
                return buffer;
            }
            var battle = new BossSession();
            var settings = new Settings();
            var analyzer = new FrameAnalyzer(Read);
            var bounds = new PixelBox(0,0,1920,1080);
            string? previous = null;
            var events = new List<string>();
            var times = new List<double>();
            long allocations = 0;
            Console.Write(name+" ");
            while (source.ReadAtLeast(pixels,pixels.Length,false)==pixels.Length)
            {
                var now = TimeSpan.FromMilliseconds(times.Count*100);
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long begin = Stopwatch.GetTimestamp();
                analyzer.Process(battle, settings, bounds, now, null);
                double elapsed = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                allocations += GC.GetAllocatedBytesForCurrentThread()-bytes;
                times.Add(elapsed);
                var state = $"{battle.Boss}/{battle.State}/{battle.Area}/{battle.RushStep}";
                if (state != previous)
                {
                    events.Add(state);
                    Console.Write($"{times.Count - 1}:{state} ");
                }
                previous=state;
            }
            process.WaitForExit();
            if (process.ExitCode!=0 || times.Count==0) throw new InvalidDataException(name);
            bool valid = name switch
            {
                "pink" => events.Count(e => e == "Pink/Playing/None/0") == 2 &&
                    events.All(e => !e.StartsWith("King/")),
                "asgore" => events.Contains("Asgore/Playing/None/0"),
                "menu-return" => events.Count(e => e == "Knight/Playing/None/0") == 2 &&
                    events.Last() == "/Waiting/Menu/0",
                "weird-knight" => events.SkipWhile(e => e.StartsWith("/Waiting/")).SequenceEqual(["WeirdKnight/Playing/None/0"]),
                "knight-rush" => events.Contains("WeirdKnight/Playing/None/2"),
                "asriel" => events.SequenceEqual(["Asriel/Intermediate/None/0", "Asriel/LastPhase/None/0"]),
                _ => throw new InvalidDataException(name)
            };
            if (!valid) throw new InvalidDataException($"Unexpected recognition sequence for {name}");
            times.Sort();
            Console.WriteLine($"frames={times.Count} mean={times.Average():F4} p95={times[(int)(times.Count*.95)]:F4} alloc={allocations}");
        }
        if (processed == 0) throw new InvalidDataException("No matching replay clips in DM_VIDEOS.");
    }
}
