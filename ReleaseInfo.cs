using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeltaruneMusic;

internal sealed record ReleaseInfo(string Tag, Version Version, string Body)
{
    public static ReleaseInfo Parse(JsonElement json)
    {
        string tag = json.GetProperty("tag_name").GetString() ?? "";
        if (!Regex.IsMatch(tag, @"\A[vV]?[0-9]{1,5}(\.[0-9]{1,5}){1,3}\z") ||
            !Version.TryParse(tag.TrimStart('v','V'), out var version))
            throw new JsonException("Expected a numeric release tag.");

        string body = json.TryGetProperty("body", out var notes) && notes.ValueKind == JsonValueKind.String
            ? notes.GetString() ?? "" : "";
        return new ReleaseInfo(tag, version, body);
    }

    // Release descriptions are untrusted text. Never render HTML or follow embedded links.
    public string[] Highlights(bool english)
    {
        var all = new List<string>(4);
        var ru = new List<string>(4);
        var en = new List<string>(4);
        var section = all;
        using var reader = new System.IO.StringReader(Body);
        bool code = false;
        while (reader.ReadLine() is { } raw)
        {
            string line = raw.Trim();
            if (line.StartsWith("```", StringComparison.Ordinal)) { code = !code; continue; }
            if (code || line.Length == 0) continue;
            if (line.StartsWith('#'))
            {
                string heading = line.TrimStart('#').Trim().ToUpperInvariant();
                if (heading is "RU" or "РУССКИЙ") section = ru;
                else if (heading is "EN" or "ENGLISH") section = en;
                else if (line.StartsWith("## ", StringComparison.Ordinal) && section.Count > 0) section = all;
                continue;
            }
            if (section.Count >= 4 || line.StartsWith('<') || line.StartsWith("![", StringComparison.Ordinal))
                continue;
            if (line.Length > 1024) line = line[..1024];
            line = Regex.Replace(line, @"^(?:[-*+•]|\d+[.)])\s+", "");
            line = Regex.Replace(line, @"\[([^\]\[]+)\]\([^)]*\)", "$1", RegexOptions.NonBacktracking);
            line = line.Replace("**", "").Replace("`", "").Trim();
            if (line.Length == 0 || line.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.Length > 112)
            {
                var text = new StringInfo(line);
                if (text.LengthInTextElements > 112)
                    line = text.SubstringByTextElements(0, 111).TrimEnd() + "…";
            }
            section.Add(line);
        }
        var chosen = english ? en : ru;
        if (chosen.Count == 0) chosen = all.Count > 0 ? all : english ? ru : en;
        return chosen.ToArray();
    }
}
