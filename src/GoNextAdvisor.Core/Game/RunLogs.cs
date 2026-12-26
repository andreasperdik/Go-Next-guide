using System.Globalization;

namespace GoNextAdvisor.Core.Game;

/// <summary>
/// How long the player's finished runs took, from the logs that the game itself writes, one for each of the last 40 runs.
/// It opens them for reading only and takes nothing but when the run was and how long it took.
/// </summary>
public sealed class RunLogs(string? folder = null)
{
    /// <summary>Runs that started earlier were only tests of the advisor, so they say nothing about how the player plays.</summary>
    internal static readonly DateTime CountFrom = new(2026, 12, 26, 18, 36, 44, DateTimeKind.Utc);
    private const string Written = "written: ", WrittenFormat = "yyyy-MM-dd HH:mm:ss 'UTC'", Time = "timeSec: ";
    // The time stands near the top. The rest of a log is long.
    private const int HeadLines = 40;

    private readonly string _folder = folder ?? Path.Combine(SaveFile.GameFolder, "RunLogs");
    // Null for a run that doesn't count.
    private readonly Dictionary<string, double?> _minutes = [];

    /// <summary>In minutes, one for each run that counts, or null if none was added or removed since the last call.</summary>
    public IReadOnlyList<double>? ReadIfChanged()
    {
        try
        {
            if (!Directory.Exists(_folder)) return null;
            var files = Directory.GetFiles(_folder, "run_*.txt");
            var changed = false;
            foreach (var gone in _minutes.Keys.Except(files).ToList()) changed |= _minutes.Remove(gone, out var was) && was is not null;
            foreach (var file in files.Where(f => !_minutes.ContainsKey(f)))
                if (Read(file) is { } run)
                {
                    _minutes[file] = run.Start >= CountFrom ? run.Minutes : null;
                    changed |= _minutes[file] is not null;
                }
            return changed ? [.. _minutes.Values.OfType<double>()] : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Null without a time or a date. A pause makes a run look as if it started later than it did, by the length of the pause.</summary>
    private static (DateTime Start, double Minutes)? Read(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            DateTime? written = null;
            double? time = null;
            for (var i = 0; i < HeadLines && reader.ReadLine() is { } line; i++)
            {
                if (line.StartsWith(Written, StringComparison.Ordinal) && DateTime.TryParseExact(line[Written.Length..].Trim(), WrittenFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var end)) written = end;
                if (line.StartsWith(Time, StringComparison.Ordinal) && double.TryParse(line[Time.Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && double.IsFinite(seconds) && seconds is >= 0 and < 1e6) time = seconds;
                if (written is { } at && time is { } took) return (at.AddSeconds(-took), took / 60);
            }
        }
        // The next call tries again.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }
}
