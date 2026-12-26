using System.Globalization;
using System.Text.Json;

namespace GoNextAdvisor.Core.Game;

/// <summary>What the game's progress file says about the player. Only unlocks and run settings are kept, nothing about the account.</summary>
/// <param name="Tree">Map by entry of the upgrade tree. Entries start with "i|", "w|" or "p|".</param>
/// <param name="RunsWith">Finished runs by character.</param>
public sealed record SaveData(IReadOnlySet<string> Weapons, IReadOnlySet<string> Items, IReadOnlySet<string> Variants, IReadOnlySet<string> Maps, IReadOnlySet<string> Superbosses,
    IReadOnlySet<string> WeaponsOff, IReadOnlySet<string> ItemsOff, int Astronomy, int WeaponSlots, IReadOnlyDictionary<string, string> Tree, IReadOnlyDictionary<string, int> RunsWith,
    IReadOnlyDictionary<string, string> Flags)
{
    /// <summary>Keys of the weapon variants that are equipped, so they replace their originals.</summary>
    public IReadOnlySet<string> VariantsOn { get; init; } = new HashSet<string>();
    /// <summary>The Astronomy modifiers that are switched on, in the same bits as <see cref="Astronomy"/>.</summary>
    public int AstronomyOn { get; init; }

    /// <summary>A counter such as "props", from "unlocks.stat.props".</summary>
    public double Stat(string name) => Number(Flags.GetValueOrDefault("unlocks.stat." + name));
    public bool IsSet(string key) => Flags.GetValueOrDefault(key) is { } value && value is not ("" or "0");

    /// <summary>Null if the text is not a progress file of the version we know.</summary>
    public static SaveData? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.GetProperty("version").GetInt32() != 1) return null;
            var entries = new Dictionary<string, string>();
            foreach (var entry in document.RootElement.GetProperty("entries").EnumerateArray()) entries[entry.GetProperty("k").GetString()!] = entry.GetProperty("v").GetString() ?? "";
            // Without these two, everything would look locked.
            if (!entries.ContainsKey("unlocks.weapons") || !entries.ContainsKey("unlocks.items")) return null;

            IReadOnlySet<string> Names(string key) => (entries.GetValueOrDefault(key) ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return new SaveData(Names("unlocks.weapons"), Names("unlocks.items"), Names("weapon.variants.owned"), Names("maps.visited"), Names("unlocks.superbosses"),
                Names("filter.weaponsOff"), Names("filter.itemsOff"), (int)Number(entries.GetValueOrDefault("astronomy.owned")), (int)Number(entries.GetValueOrDefault("run.weaponSlots") ?? "4"),
                TreeOf(entries.GetValueOrDefault("tree.layout.v1") ?? ""), RunsOf(entries.GetValueOrDefault("history.totals.v1")),
                entries.Where(e => e.Key.StartsWith("unlocks.", StringComparison.Ordinal)).ToDictionary(e => e.Key, e => e.Value))
            {
                VariantsOn = Names("weapon.variants.active"), AstronomyOn = (int)Number(entries.GetValueOrDefault("astronomy.active")),
            };
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return null; }
    }

    private static double Number(string? text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static Dictionary<string, string> TreeOf(string text)
    {
        var tree = new Dictionary<string, string>();
        foreach (var line in text.Split('\n').Select(l => l.Trim('\r').Split('\t')).Where(l => l.Length > 1))
            foreach (var entry in line.Skip(1)) tree[entry] = line[0];
        return tree;
    }

    private static Dictionary<string, int> RunsOf(string? json)
    {
        var runs = new Dictionary<string, int>();
        if (string.IsNullOrEmpty(json)) return runs;
        using var totals = JsonDocument.Parse(json);
        if (!totals.RootElement.TryGetProperty("chrN", out var names) || !totals.RootElement.TryGetProperty("chrC", out var counts)) return runs;
        foreach (var (name, count) in names.EnumerateArray().Zip(counts.EnumerateArray())) runs[name.GetString()!] = count.GetInt32();
        return runs;
    }
}

/// <summary>Reads the progress file again when the game has saved it. It opens the file for reading only and never blocks the game from writing.</summary>
public sealed class SaveFile(string? path = null)
{
    /// <summary>Where the game keeps the player's own files.</summary>
    internal static string GameFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Go Next", "Go Next");

    private readonly string _path = path ?? Path.Combine(GameFolder, "progress.json");
    private DateTime _read;

    /// <summary>The new content, or null if nothing changed or the file can't be read now.</summary>
    public SaveData? ReadIfChanged()
    {
        try
        {
            var written = File.GetLastWriteTimeUtc(_path);
            if (!File.Exists(_path) || written == _read) return null;
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            // A half written file doesn't parse, so the next call tries again.
            if (SaveData.Parse(reader.ReadToEnd()) is not { } data) return null;
            _read = written;
            return data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
