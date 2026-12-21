using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DeltaruneMusic;

internal sealed record Waveform(float[] Peaks, double Seconds);

// Disk format: version, then up to 256 fixed-size records. No paths or audio are stored.
internal sealed class WaveCache(string file)
{
    internal const int Bins = 192;
    private const int Limit = 256;
    private const int KeyBytes = 32;
    private const int RecordBytes = KeyBytes + sizeof(double) + Bins;
    private const int Version = 1;
    private readonly List<(string Key, Waveform Value)> entries = new(Limit);
    private readonly object writer = new();

    internal static string? FileKey(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            string id = $"{info.FullName}\0{info.Length}\0{info.LastWriteTimeUtc.Ticks}";
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public static WaveCache Load(string file)
    {
        var cache = new WaveCache(file);
        try
        {
            if (!File.Exists(file)) return cache;
            using var input = File.OpenRead(file);
            long bytes = input.Length - sizeof(int);
            if (bytes < 0 || bytes > Limit * RecordBytes || bytes % RecordBytes != 0) return cache;
            using var reader = new BinaryReader(input);
            if (reader.ReadInt32() != Version) return cache;
            for (int i = 0; i < bytes / RecordBytes; i++)
            {
                string id = Convert.ToHexString(reader.ReadBytes(KeyBytes));
                double time = reader.ReadDouble();
                var peaks = new float[Bins];
                for (int j = 0; j < Bins; j++) peaks[j] = reader.ReadByte() / 255f;
                if (time > 0 && time < TimeSpan.MaxValue.TotalSeconds) cache.entries.Add((id, new(peaks, time)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { cache.entries.Clear(); }
        return cache;
    }

    public Waveform? Find(string key)
    {
        lock (entries)
        {
            int index = entries.FindIndex(item => item.Key == key);
            if (index < 0) return null;
            var hit = entries[index];
            if (index != entries.Count - 1)
            {
                entries.RemoveAt(index);
                entries.Add(hit);
            }
            return hit.Value;
        }
    }

    // Called on the decoding worker. A slow disk never blocks a lookup in the UI.
    public void Store(string key, Waveform wave)
    {
        if (wave.Peaks.Length != Bins || !double.IsFinite(wave.Seconds) || wave.Seconds <= 0) return;
        lock (writer)
        {
            (string Key, Waveform Value)[] snapshot;
            lock (entries)
            {
                entries.RemoveAll(item => item.Key == key);
                if (entries.Count >= Limit) entries.RemoveAt(0);
                entries.Add((key, wave));
                snapshot = entries.ToArray();
            }
            string temp = file + "." + Environment.ProcessId + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using (var output = new BinaryWriter(File.Create(temp)))
                {
                    output.Write(Version);
                    foreach (var (id, data) in snapshot)
                    {
                        output.Write(Convert.FromHexString(id));
                        output.Write(data.Seconds);
                        foreach (float peak in data.Peaks) output.Write((byte)MathF.Round(255 * peak));
                    }
                }
                File.Move(temp, file, overwrite:true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try { File.Delete(temp); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
