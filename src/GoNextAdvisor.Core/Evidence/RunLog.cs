using System.Globalization;

namespace GoNextAdvisor.Core.Evidence;

/// <summary>An item gained or lost during the run.</summary>
/// <param name="Source">The game's letter for how it happened. Only "r" is a loss: with that, the events add up to the items held at the end in all 28 logs checked.</param>
public sealed record ItemEvent(double Seconds, string Item, char Source)
{
    public bool IsLoss => Source == 'r';
}

/// <summary>One sample of the run, usually a minute long.</summary>
public sealed record RunMinute(double Start, double End, double Kills, double MaxHpGained, double HitsTaken)
{
    public double Length => End - Start;
}

/// <summary>A finished run, read from the log that the game saves (RunStatsLog v1).</summary>
public sealed class RunLog
{
    public required string Name { get; init; }
    public required string Character { get; init; }
    public required double Seconds { get; init; }
    public required int Kills { get; init; }
    /// <summary>By the game's type name, such as "GravityOrb" for the Black Hole.</summary>
    public required IReadOnlyDictionary<string, int> Weapons { get; init; }
    public required IReadOnlyDictionary<string, int> Items { get; init; }
    public required IReadOnlyDictionary<string, double> WeaponDamage { get; init; }
    public required IReadOnlyDictionary<string, double> ItemDamage { get; init; }
    public required IReadOnlyDictionary<string, string> Stats { get; init; }
    public required IReadOnlyList<RunMinute> Minutes { get; init; }
    public required IReadOnlyList<ItemEvent> ItemEvents { get; init; }

    /// <summary>The first characters of the game code's hash. Two values mean two versions of the game.</summary>
    public string GameVersion => Stats.GetValueOrDefault("env.hCode", "unknown");
    /// <summary>Sandbox and invulnerable runs say nothing about real ones.</summary>
    public bool IsNormal => Stat("sandbox") is null or 0 && Stat("god") is null or 0;

    public double? Stat(string name) => Stats.TryGetValue(name, out var text)
        && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>When the item was first gained, or null if the log doesn't say.</summary>
    public double? PickedUpAt(string item) => ItemEvents.FirstOrDefault(e => e.Item == item && !e.IsLoss)?.Seconds;

    public static RunLog Parse(string name, string text)
    {
        var header = new Dictionary<string, string>();
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.StartsWith("==", StringComparison.Ordinal)) break;
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0 && line[0] != '#') header[line[..colon]] = line[(colon + 2)..];
        }
        if (!header.ContainsKey("stats") || !header.ContainsKey("kills")) throw new FormatException("This is not a Go Next run log.");

        var stats = new Dictionary<string, string>();
        foreach (var pair in header["stats"].Split(','))
            if (pair.IndexOf('=') is > 0 and var at) stats[pair[..at]] = pair[(at + 1)..];

        // The item line replaces ":" in names, so the statistics are the better source.
        var items = stats.Where(s => s.Key.StartsWith("it.", StringComparison.Ordinal)).ToDictionary(s => s.Key[3..], s => (int)Number(s.Value));
        if (items.Count == 0) items = Counts(header.GetValueOrDefault("items", ""));
        var damage = Pairs(header.GetValueOrDefault("damage", "")).ToList();
        return new RunLog
        {
            Name = name,
            Character = header.GetValueOrDefault("character", ""),
            Seconds = Number(header.GetValueOrDefault("timeSec", "0")),
            Kills = (int)Number(header["kills"]),
            Weapons = Counts(header.GetValueOrDefault("weapons", "")),
            Items = items,
            WeaponDamage = Damage(damage, '0'),
            ItemDamage = Damage(damage, '1'),
            Stats = stats,
            Minutes = ParseTimeline(header.GetValueOrDefault("timeline", "")),
            ItemEvents = ParseItemEvents(stats),
        };
    }

    private static IEnumerable<(string Name, double Value)> Pairs(string list)
    {
        foreach (var part in list.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (part.LastIndexOf(':') is > 0 and var at) yield return (part[..at].Trim(), Number(part[(at + 1)..]));
    }

    private static Dictionary<string, int> Counts(string list) => Pairs(list).GroupBy(p => p.Name).ToDictionary(g => g.Key, g => (int)g.Sum(p => p.Value));

    private static Dictionary<string, double> Damage(IEnumerable<(string Name, double Value)> all, char kind) =>
        all.Where(d => d.Name[0] == kind).GroupBy(d => d.Name[1..]).ToDictionary(g => g.Key, g => g.Sum(d => d.Value));

    // 1|60|0|t,w,fr,k,...|60,61,18258,21,...;60,60,...    An empty field is 0, and fields at the end can be missing.
    private static List<RunMinute> ParseTimeline(string line)
    {
        var parts = line.Split('|');
        if (parts.Length < 5) return [];
        var names = parts[3].Split(',');
        int Column(string name) => Array.IndexOf(names, name) is >= 0 and var at ? at : throw new FormatException($"The timeline has no \"{name}\".");
        var (time, kills, hp, hits) = (Column("t"), Column("k"), Column("h"), Column("b"));
        var minutes = new List<RunMinute>();
        var start = 0.0;
        foreach (var row in parts[4].Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var cells = row.Split(',');
            double Cell(int i) => i < cells.Length && cells[i] != "" ? Number(cells[i]) : 0;
            var end = start + Cell(time);
            minutes.Add(new RunMinute(start, end, Cell(kills), Cell(hp), Cell(hits)));
            start = end;
        }
        return minutes;
    }

    // ilog.names lists the items. ilog has one "<seconds since the last one>.<item number><source>" for each event.
    private static List<ItemEvent> ParseItemEvents(Dictionary<string, string> stats)
    {
        var events = new List<ItemEvent>();
        if (!stats.TryGetValue("ilog", out var list) || !stats.TryGetValue("ilog.names", out var nameList)) return events;
        var names = nameList.Split('/');
        var seconds = 0.0;
        foreach (var entry in list.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var dot = entry.IndexOf('.');
            if (dot < 1 || !int.TryParse(entry[(dot + 1)..^1], out var item) || item >= names.Length) throw new FormatException($"Unknown item event \"{entry}\".");
            seconds += Number(entry[..dot]);
            events.Add(new ItemEvent(seconds, names[item], entry[^1]));
        }
        return events;
    }

    private static double Number(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
}
