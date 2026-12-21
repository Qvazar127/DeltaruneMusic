using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace DeltaruneMusic;

internal sealed class RobloxSessionLog(string directory) : IDisposable
{
    private const string TimestampFormat = "yyyyMMdd'T'HHmmss'Z'";
    private const int TimestampLength = 16;
    private const int MaxReadPerPoll = 64 * 1024;

    private readonly byte[] buffer = new byte[8192];
    private FileStream? log;
    private DateTime? processStarted;
    private long nextLookup;
    private int pending;
    private bool discardingLine;

    public bool OutsideExperience { get; private set; }

    public void Follow(uint processId)
    {
        Dispose();
        try
        {
            using var process = Process.GetProcessById((int)processId);
            processStarted = process.StartTime.ToUniversalTime();
        }
        catch (ArgumentException) { }
        catch (Win32Exception) { }
        catch (InvalidOperationException) { }
    }

    public bool Poll()
    {
        if (processStarted is not { } started)
            return false;

        if (log is null)
        {
            long now = Environment.TickCount64;
            if (now < nextLookup)
                return false;
            nextLookup = now + 2000;
            TryOpen(started);
            return false;
        }

        bool left = false;
        try
        {
            long length = log.Length;
            if (length == log.Position)
                return false;

            if (length < log.Position)
            {
                log.Position = 0;
                pending = 0;
                discardingLine = false;
            }

            int budget = MaxReadPerPoll;
            while (budget > 0)
            {
                int read = log.Read(buffer.AsSpan(pending, Math.Min(buffer.Length - pending, budget)));
                if (read == 0)
                    break;
                budget -= read;
                left |= ReadLines(buffer.AsSpan(0, pending + read));
            }
        }
        catch (IOException)
        {
            CloseLog();
        }

        return left;
    }

    private bool ReadLines(ReadOnlySpan<byte> bytes)
    {
        bool left = false;
        int end;
        while ((end = bytes.IndexOf((byte)'\n')) >= 0)
        {
            var line = bytes[..end];
            int channel = line.IndexOf((byte)'[');
            if (!discardingLine && channel >= 0)
            {
                var message = line[channel..];
                if (message.StartsWith("[FLog::SingleSurfaceApp] leaveUGCGameInternal"u8))
                    left = OutsideExperience = true;
                else if (message.StartsWith("[FLog::UgcExperienceController] UgcExperienceController: join: initialized dm "u8) ||
                         message.StartsWith("[FLog::GameJoinLoadTime] Report game_join_loadtime:"u8))
                    OutsideExperience = false;
            }

            discardingLine = false;
            bytes = bytes[(end + 1)..];
        }

        if (bytes.Length == buffer.Length)
        {
            // The lifecycle records are short. Skip oversized lines until their newline.
            discardingLine = true;
            pending = 0;
        }
        else
        {
            pending = bytes.Length;
            bytes.CopyTo(buffer);
        }

        return left;
    }

    private void TryOpen(DateTime started)
    {
        try
        {
            string? candidate = null;
            double bestOffset = 90;
            foreach (string path in Directory.EnumerateFiles(directory, "*_Player_*_last.log"))
            {
                var name = Path.GetFileName(path).AsSpan();
                int separator = name.IndexOf("_Player_", StringComparison.OrdinalIgnoreCase);
                if (separator < TimestampLength || name.Contains("_CrashHandler_", StringComparison.OrdinalIgnoreCase) ||
                    !DateTime.TryParseExact(name.Slice(separator - TimestampLength, TimestampLength),
                        TimestampFormat, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var created))
                    continue;

                double offset = (created - started).TotalSeconds;
                if (offset < -2 || Math.Abs(offset) >= bestOffset)
                    continue;
                bestOffset = Math.Abs(offset);
                candidate = path;
            }

            if (candidate is null)
                return;

            var stream = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            log = stream;
            stream.Seek(0, SeekOrigin.End);
        }
        catch (IOException) { CloseLog(); }
        catch (UnauthorizedAccessException) { CloseLog(); }
    }

    private void CloseLog()
    {
        log?.Dispose();
        log = null;
        pending = 0;
        discardingLine = false;
    }

    public void Dispose()
    {
        CloseLog();
        processStarted = null;
        nextLookup = 0;
        OutsideExperience = false;
    }
}
