using System.Globalization;

namespace GoNextAdvisor.Core.Game;

/// <summary>
/// How long the player's finished runs took, from the logs that the game itself writes, one for each of the last 40 runs.
/// It opens them for reading only and takes nothing but the time.
/// </summary>
public sealed class RunLogs(string? folder = null)
{
    private const string Time = "timeSec: ";
    // The time stands near the top. The rest of a log is long.
    private const int HeadLines = 40;

    private readonly string _folder = folder ?? Path.Combine(SaveFile.GameFolder, "RunLogs");
    private readonly Dictionary<string, double> _minutes = [];

    /// <summary>In minutes, one for each run, or null if no log was added or removed since the last call.</summary>
    public IReadOnlyList<double>? ReadIfChanged()
    {
        try
        {
            if (!Directory.Exists(_folder)) return null;
            var files = Directory.GetFiles(_folder, "run_*.txt");
            var changed = false;
            foreach (var gone in _minutes.Keys.Except(files).ToList()) changed |= _minutes.Remove(gone);
            foreach (var file in files.Where(f => !_minutes.ContainsKey(f)))
                if (MinutesOf(file) is { } minutes) { _minutes[file] = minutes; changed = true; }
            return changed ? [.. _minutes.Values] : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static double? MinutesOf(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            for (var i = 0; i < HeadLines && reader.ReadLine() is { } line; i++)
                if (line.StartsWith(Time) && double.TryParse(line[Time.Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && double.IsFinite(seconds) && seconds >= 0)
                    return seconds / 60;
        }
        // The next call tries again.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }
}
