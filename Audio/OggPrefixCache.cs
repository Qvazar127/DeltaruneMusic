using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NVorbis;

namespace DeltaruneMusic;

internal sealed record OggPrefix(int SampleRate, int Channels, long TotalFrames, short[] Samples);

internal static class OggPrefixCache
{
    internal const int Seconds = 8;
    private const uint Format = 0x31474F44;
    private const int MaximumRate = 384000;
    private const long MaximumBytes = 256L * 1024 * 1024;
    private static readonly SemaphoreSlim Writer = new(1, 1);
    private static readonly object AssignmentsLock = new();
    private static HashSet<string>? assignedNames;
    private static Task assignedPreparation = Task.CompletedTask;
    private static string[]? pendingTracks;
    private static readonly string CacheDirectory =
        Path.Combine(Path.GetDirectoryName(Settings.Path)!, "OggStarts");

    public static Task PrepareAssigned(IEnumerable<string?> files)
    {
        string[] tracks = OggTracks(files);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string track in tracks)
        {
            try { names.Add(CacheName(new FileInfo(track))); }
            catch (Exception error) when (CacheError(error)) { }
        }

        lock (AssignmentsLock)
        {
            if (!assignedPreparation.IsCompleted && assignedNames is not null && assignedNames.SetEquals(names))
                return assignedPreparation;

            assignedNames = names;
            pendingTracks = tracks;
            if (assignedPreparation.IsCompleted)
                assignedPreparation = Task.Run(PrepareLatestAssignments);
            return assignedPreparation;
        }
    }

    private static async Task PrepareLatestAssignments()
    {
        while (true)
        {
            string[] tracks;
            lock (AssignmentsLock)
            {
                if (pendingTracks is null)
                {
                    assignedPreparation = Task.CompletedTask;
                    return;
                }
                tracks = pendingTracks;
                pendingTracks = null;
            }
            await QueuePreparation(tracks, CacheDirectory, trim: true).ConfigureAwait(false);
        }
    }

    public static Task Prepare(IEnumerable<string?> files, string? directory = null)
    {
        string[] tracks = OggTracks(files);
        return tracks.Length == 0 ? Task.CompletedTask
            : QueuePreparation(tracks, directory ?? CacheDirectory, trim: directory is null);
    }

    private static string[] OggTracks(IEnumerable<string?> files) => files.OfType<string>()
        .Where(path => string.Equals(Path.GetExtension(path), ".ogg", StringComparison.OrdinalIgnoreCase))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private static Task QueuePreparation(string[] tracks, string directory, bool trim) => Task.Run(async () =>
    {
        await Writer.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (string track in tracks)
            {
                try { PrepareOne(track, directory); }
                catch (Exception error) when (CacheError(error)) { }
            }
            if (trim)
                Trim(directory);
        }
        finally { Writer.Release(); }
    });

    public static bool Preparing { get { lock (AssignmentsLock) return !assignedPreparation.IsCompleted; } }
    public static void CleanUnused() => Trim(CacheDirectory, true);

    private static void Trim(string directory, bool allUnused = false)
    {
        try
        {
            var root = new DirectoryInfo(directory);
            if (!root.Exists || (root.Attributes & FileAttributes.ReparsePoint) != 0)
                return;

            var entries = root.EnumerateFiles("*.pcm")
                .Where(file => (file.Attributes & FileAttributes.ReparsePoint) == 0 && IsCacheName(file.Name))
                .ToArray();
            long bytes = entries.Sum(file => file.Length);
            if (!allUnused && bytes <= MaximumBytes)
                return;

            foreach (var file in entries.OrderBy(file => file.LastWriteTimeUtc)
                         .ThenBy(file => file.Name, StringComparer.OrdinalIgnoreCase))
            {
                long length = file.Length;
                if (RemoveIfUnassigned(file))
                    bytes -= length;
                if (!allUnused && bytes <= MaximumBytes)
                    break;
            }
        }
        catch (Exception error) when (CacheError(error)) { }
    }

    private static bool RemoveIfUnassigned(FileInfo file)
    {
        lock (AssignmentsLock)
        {
            if (assignedNames is null || assignedNames.Contains(file.Name))
                return false;

            try
            {
                file.Delete();
                return true;
            }
            catch (Exception error) when (CacheError(error)) { return false; }
        }
    }

    private static bool IsCacheName(string name) =>
        name.Length == 68 && name.EndsWith(".pcm", StringComparison.OrdinalIgnoreCase) &&
        name.AsSpan(0, 64).IndexOfAnyExcept("0123456789ABCDEFabcdef") < 0;

    public static OggPrefix? Load(string path, string? directory = null)
    {
        try
        {
            var source = new FileInfo(path);
            using var input = File.Open(CachePath(source, directory ?? CacheDirectory), FileMode.Open,
                FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var header = new BinaryReader(input);
            if (!TryReadHeader(header, source, out int rate, out int channels, out long total, out int count))
                return null;

            var samples = new short[count];
            input.ReadExactly(MemoryMarshal.AsBytes(samples.AsSpan()));
            return new OggPrefix(rate, channels, total, samples);
        }
        catch (Exception error) when (CacheError(error)) { return null; }
    }

    private static void PrepareOne(string path, string directory)
    {
        var source = new FileInfo(path);
        if (!source.Exists)
            return;
        string target = CachePath(source, directory);
        if (File.Exists(target))
        {
            using var header = new BinaryReader(File.OpenRead(target));
            try
            {
                if (TryReadHeader(header, source, out _, out _, out _, out _))
                    return;
            }
            catch (EndOfStreamException) { }
        }

        using var decoder = new VorbisReader(source.FullName);
        int rate = decoder.SampleRate;
        int channels = decoder.Channels;
        if (rate is < 1 or > MaximumRate || channels is < 1 or > 2)
            return;
        long total = decoder.TotalSamples;
        int count = (int)Math.Min(total, rate * Seconds) * channels;
        if (count <= 0)
            return;

        // Keep all floating-point work off the playback thread for the cached prefix.
        var floats = new float[Math.Min(count, 8192)];
        var pcm = new short[count];
        int written = 0;
        while (written < count)
        {
            int read = OggAudio.ReadFrames(decoder, total, floats, Math.Min(floats.Length, count - written));
            if (read == 0)
                return;
            for (int i = 0; i < read; ++i)
                pcm[written + i] = ToPcm16(floats[i]);
            written += read;
        }

        var current = new FileInfo(path);
        if (!current.Exists || current.Length != source.Length || current.LastWriteTimeUtc != source.LastWriteTimeUtc)
            return;
        Directory.CreateDirectory(directory);
        string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew))
            using (var header = new BinaryWriter(output))
            {
                header.Write(Format);
                header.Write(source.Length);
                header.Write(source.LastWriteTimeUtc.Ticks);
                header.Write(rate);
                header.Write(channels);
                header.Write(total);
                header.Write(count);
                output.Write(MemoryMarshal.AsBytes(pcm.AsSpan()));
            }
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    internal static short ToPcm16(float sample) => (short)(Math.Clamp(sample, -1f, 1f) * short.MaxValue);

    private static string CachePath(FileInfo source, string directory) =>
        Path.Combine(directory, CacheName(source));

    private static string CacheName(FileInfo source)
    {
        var key = SHA256.HashData(Encoding.UTF8.GetBytes(source.FullName.ToUpperInvariant()));
        return Convert.ToHexString(key) + ".pcm";
    }

    private static bool TryReadHeader(BinaryReader header, FileInfo source, out int rate, out int channels,
        out long total, out int count)
    {
        rate = channels = count = 0;
        total = 0;
        if (!source.Exists || header.ReadUInt32() != Format || header.ReadInt64() != source.Length ||
            header.ReadInt64() != source.LastWriteTimeUtc.Ticks)
            return false;
        rate = header.ReadInt32();
        channels = header.ReadInt32();
        total = header.ReadInt64();
        count = header.ReadInt32();
        return rate is >= 1 and <= MaximumRate && channels is 1 or 2 && total > 0 &&
               count == (int)Math.Min(total, rate * Seconds) * channels &&
               header.BaseStream.Length - header.BaseStream.Position == count * sizeof(short);
    }

    private static bool CacheError(Exception error) =>
        error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or
            InvalidOperationException or NotSupportedException or OverflowException or IndexOutOfRangeException;
}
