using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Security.Cryptography;

namespace DeltaruneMusic;

internal sealed class Transfer(IProgress<long> progress)
{
    private volatile bool cancelled;
    private long bytes, next;
    public void Cancel() => cancelled = true;
    public void Check(int count = 0)
    {
        if (cancelled) throw new OperationCanceledException();
        bytes += count;
        if (Environment.TickCount64 < next) return;
        next = Environment.TickCount64 + 150;
        progress.Report(bytes);
    }
}

internal static class ProfileArchive
{
    public const string Extension = ".deltacfg";
    private const string ManifestName = "profiles.json";
    private const int Version = 2;
    private const long MaxAudioBytes = 4L * 1024 * 1024 * 1024;
    private const int MaxManifestBytes = 32 * 1024 * 1024;
    private const int MaxTracks = 10000;

    private sealed record Manifest(int Version, Settings Settings, bool? IncludesAudio = null);
    public sealed record ImportedProfile(Settings Settings, bool IncludesAudio);

    public static void Export(string destination, Settings settings, bool includesAudio) =>
        ExportSnapshot(destination, JsonSerializer.SerializeToUtf8Bytes(settings, Settings.Json), includesAudio);

    public static void ExportSnapshot(string destination, byte[] data, bool includesAudio, Transfer? operation = null)
    {
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                var snapshot = JsonSerializer.Deserialize<Settings>(data, Settings.Json)
                    ?? throw new InvalidDataException();
                if (includesAudio)
                    EmbedTracks(output, snapshot, destination, operation);
                else
                    snapshot.ClearTrackAssignments();

                byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new Manifest(Version, snapshot, includesAudio), Settings.Json);
                if (manifest.Length > MaxManifestBytes)
                    throw new InvalidDataException();
                using var stream = output.CreateEntry(ManifestName).Open();
                stream.Write(manifest);
            }
            operation?.Check();
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public static ImportedProfile Import(string source, string audioRoot) => ReadProfile(source, audioRoot, null);

    public static ImportedProfile ReadProfile(string source, string audioRoot, Transfer? operation)
    {
        using var input = ZipFile.OpenRead(source);
        var entry = input.GetEntry(ManifestName) ?? throw new InvalidDataException();
        if (input.Entries.Count > MaxTracks + 1 || entry.Length > MaxManifestBytes)
            throw new InvalidDataException();
        var data = new byte[(int)entry.Length];
        using (var stream = entry.Open())
        {
            stream.ReadExactly(data);
            if (stream.ReadByte() != -1)
                throw new InvalidDataException();
        }
        var manifest = JsonSerializer.Deserialize<Manifest>(data, Settings.Json) ?? throw new InvalidDataException();

        if (manifest.Version is < 1 or > Version || manifest.Settings is null)
            throw new InvalidDataException();

        var settings = Settings.Normalize(manifest.Settings);
        if (manifest.IncludesAudio == false)
        {
            settings.ClearTrackAssignments();
            return new ImportedProfile(settings, false);
        }
        string folder = Path.Combine(audioRoot, Guid.NewGuid().ToString("N"));
        long remaining = MaxAudioBytes;
        var staged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var buffer = new byte[128 * 1024];
        var extracted = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            RewriteTracks(settings, name =>
            {
                if (extracted.TryGetValue(name, out string? existing))
                    return existing;
                operation?.Check();
                var parts = name.Split('/');
                if (parts.Length != 3 || parts[0] != "audio" ||
                    !int.TryParse(parts[1], out int index) || index is < 1 or > MaxTracks ||
                    parts[2].Length == 0 || parts[2].TrimEnd('.', ' ') != parts[2] ||
                    parts[2].IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException();

                var item = input.GetEntry(name) ?? throw new InvalidDataException();
                if (item.Length > remaining)
                    throw new InvalidDataException();
                remaining -= item.Length;
                Directory.CreateDirectory(folder);
                string temporary = Path.Combine(folder, Guid.NewGuid().ToString("N"));
                using var sourceStream = item.Open();
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                    CopyAudio(sourceStream, output, parts[2], item.Length, buffer, operation, hash);
                string digest = Convert.ToHexString(hash.GetHashAndReset());
                string target = Path.Combine(audioRoot, digest, parts[2]);
                staged.TryAdd(target, temporary);
                return extracted[name] = target;
            });
            // Publish only complete tracks after every referenced entry passed validation.
            var pending = new List<KeyValuePair<string, string>>();
            foreach (var entryPair in staged)
            {
                string target = entryPair.Key;
                if (!File.Exists(target))
                {
                    pending.Add(entryPair);
                    continue;
                }
                using var existing = File.OpenRead(target);
                using var check = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                int count;
                while ((count = existing.Read(buffer)) > 0)
                {
                    operation?.Check();
                    check.AppendData(buffer, 0, count);
                }
                if (Convert.ToHexString(check.GetHashAndReset()) != Path.GetFileName(Path.GetDirectoryName(target)))
                    throw new InvalidDataException();
            }
            operation?.Check();
            foreach (var (target, temporary) in pending)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(temporary, target);
            }
            return new ImportedProfile(settings, true);
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    private static void EmbedTracks(ZipArchive output, Settings settings, string destination, Transfer? operation)
    {
        long remaining = MaxAudioBytes;
        var buffer = new byte[128 * 1024];
        var copied = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        RewriteTracks(settings, path =>
        {
            string fullPath = Path.GetFullPath(path);
            if (string.Equals(fullPath, destination, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Path.GetFileName(path));
            if (copied.TryGetValue(fullPath, out var existing))
                return existing;
            string name = $"audio/{copied.Count + 1}/{Path.GetFileName(fullPath)}";
            using var input = File.OpenRead(fullPath);
            if (copied.Count >= MaxTracks || input.Length > remaining)
                throw new InvalidDataException();
            remaining -= input.Length;
            using var destinationStream = output.CreateEntry(name, CompressionLevel.NoCompression).Open();
            CopyAudio(input, destinationStream, fullPath, input.Length, buffer, operation);
            return copied[fullPath] = name;
        });
    }

    private static void CopyAudio(Stream input, Stream output, string name, long length, byte[] buffer,
        Transfer? operation, IncrementalHash? hash = null)
    {
        int first = (int)Math.Min(length, buffer.Length);
        input.ReadExactly(buffer.AsSpan(0, first));
        if (!HasAudioHeader(Path.GetExtension(name).ToLowerInvariant(), buffer.AsSpan(0, first)))
            throw new InvalidDataException();
        int count = first;
        while (length > 0)
        {
            operation?.Check(count);
            output.Write(buffer, 0, count);
            hash?.AppendData(buffer, 0, count);
            length -= count;
            count = (int)Math.Min(length, buffer.Length);
            input.ReadExactly(buffer.AsSpan(0, count));
        }
        if (input.ReadByte() != -1)
            throw new InvalidDataException();
    }

    private static bool HasAudioHeader(string extension, ReadOnlySpan<byte> data)
    {
        if (data.Length < 16)
            return false;
        return extension switch
        {
            ".wav" => (data.StartsWith("RIFF"u8) || data.StartsWith("RF64"u8)) && data[8..].StartsWith("WAVE"u8),
            ".ogg" => data.StartsWith("OggS"u8) && data[4] == 0 &&
                (data.IndexOf("vorbis"u8) >= 0 || data.IndexOf("OpusHead"u8) >= 0),
            ".mp3" => data.StartsWith("ID3"u8) && data[3] is >= 2 and <= 4 ||
                data[0] == 0xff && (data[1] & 0xe6) == 0xe2 && (data[2] & 0x0c) != 0x0c,
            ".m4a" => data[4..].StartsWith("ftyp"u8),
            ".wma" => data.StartsWith((ReadOnlySpan<byte>)[0x30, 0x26, 0xb2, 0x75, 0x8e, 0x66, 0xcf, 0x11,
                0xa6, 0xd9, 0x00, 0xaa, 0x00, 0x62, 0xce, 0x6c]),
            _ => false
        };
    }

    private static void RewriteTracks(Settings settings, Func<string, string> transform)
    {
        foreach (var (area, path) in settings.NavigationTracks.ToArray())
            if (!string.IsNullOrWhiteSpace(path))
                settings.SetNavigationTrack(area, transform(path));

        foreach (var boss in settings.AllBosses())
        {
            for (int slot = 0; slot < settings.PhaseCount(boss); slot++)
            {
                var phase = (MusicPhase)slot;
                if (settings.GetAssignedTrack(boss, phase) is { Length: > 0 } path)
                    settings.SetPhaseTrack(boss, phase, transform(path));
            }
        }
    }
}

