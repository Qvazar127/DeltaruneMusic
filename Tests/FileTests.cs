using System.IO;
using System.Text.Json;
using DeltaruneMusic;

internal static partial class Program
{
    static void TestFiles()
    {
        var root = Directory.CreateTempSubdirectory("DeltaruneTests-").FullName;
        try
        {
            var track = Path.Combine(root, "tone.wav");
            using (var writer = new NAudio.Wave.WaveFileWriter(track, new NAudio.Wave.WaveFormat(44100, 16, 1)))
                writer.Write(new byte[88200], 0, 88200);
            var settings = new Settings { Track = track };
            settings.SetNavigationTrack(NavigationArea.Menu, track);
            var archive = Path.Combine(root, "test.deltacfg");
            var imports = Path.Combine(root, "Imports");
            void Export(bool audio, Transfer? transfer = null) =>
                ProfileArchive.ExportSnapshot(archive, JsonSerializer.SerializeToUtf8Bytes(settings, Settings.Json), audio, transfer);
            Export(false);
            var stripped = ProfileArchive.ReadProfile(archive, imports, null);
            Check(!stripped.IncludesAudio && stripped.Settings.Track == null && stripped.Settings.NavigationTracks.Count == 0, "no audio paths");
            var cancel = new Transfer(new Progress<long>());
            cancel.Cancel();
            try { Export(true, cancel); throw new Exception("ignored cancellation"); }
            catch (OperationCanceledException) { }
            Check(!ProfileArchive.ReadProfile(archive, imports, null).IncludesAudio, "cancel preserves previous archive");
            if (Environment.GetEnvironmentVariable("DM_LARGE_TEST") == "1")
            {
                using var stream = File.OpenWrite(track);
                stream.SetLength((1L << 31) + 44);
                stream.Position = stream.Length - 1;
                stream.WriteByte(27);
            }
            Export(true);
            var result = ProfileArchive.ReadProfile(archive, imports, null);
            var imported = result.Settings.Track!;
            Check(result.IncludesAudio && imported == result.Settings.GetNavigationTrack(NavigationArea.Menu), "shared import");
            using (var original = File.OpenRead(track))
            using (var copy = File.OpenRead(imported))
            {
                Check(original.Length == copy.Length, "import size");
                original.Seek(-1, SeekOrigin.End);
                copy.Seek(-1, SeekOrigin.End);
                Check(original.ReadByte() == copy.ReadByte(), "end of audio");
                Console.WriteLine($"Archive {new FileInfo(archive).Length} bytes, track {copy.Length} bytes");
            }

            var ogg = Path.Combine(root, "tone.ogg");
            using (var resource = typeof(Program).Assembly.GetManifestResourceStream("PlayerTests.tone.ogg")!)
            using (var output = File.Create(ogg)) resource.CopyTo(output);
            var cache = Path.Combine(root, "cache");
            OggPrefixCache.Prepare([ogg], cache).GetAwaiter().GetResult();
            var prefix = OggPrefixCache.Load(ogg, cache);
            Check(prefix is { Channels: 1, SampleRate: 44100 } && prefix.Samples.Any(s => s != 0), "OGG decoded");
            File.WriteAllBytes(Directory.GetFiles(cache, "*.pcm").Single(), [1, 2]);
            Check(OggPrefixCache.Load(ogg, cache) == null, "truncated cache");
            OggPrefixCache.Prepare([ogg], cache).GetAwaiter().GetResult();
            Check(OggPrefixCache.Load(ogg, cache) != null, "rebuild cache");
            File.SetLastWriteTimeUtc(ogg, DateTime.UtcNow.AddMinutes(-1));
            Check(OggPrefixCache.Load(ogg, cache) == null, "cache invalidation");
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
