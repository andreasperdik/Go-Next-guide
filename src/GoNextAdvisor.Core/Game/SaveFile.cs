using System.Globalization;
using System.Text.Json;

namespace GoNextAdvisor.Core.Game;

/// <summary>One map's branch of the upgrade tree. The place of an entry in the list decides its price and what must be bought before it.</summary>
/// <param name="Entries">They start with "i|", "w|" or "p|".</param>
public sealed record TreeBranch(string Map, IReadOnlyList<string> Entries);

/// <summary>What the player has bought in the Singularity, by the game's own order.</summary>
public sealed record SingularityLevels(IReadOnlyList<int> Stars, IReadOnlyList<int> Arms, IReadOnlyList<int> Modules, IReadOnlyList<int> Once, IReadOnlyList<int> Items,
    IReadOnlyList<string> ItemNames, int Chest, int Gold, IReadOnlyList<int> Buildings, int Spent)
{
    /// <summary>Reads "v=1;star=0,0;…". Null for another version, because its prices could differ. Without text nothing has been bought yet.</summary>
    public static SingularityLevels? Parse(string text)
    {
        var parts = text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
        if (text != "" && parts.GetValueOrDefault("v") != "1") return null;
        List<int> Levels(string key, int count)
        {
            var list = (parts.GetValueOrDefault(key) ?? "").Split(',').Select(n => int.TryParse(n, CultureInfo.InvariantCulture, out var level) ? Math.Max(0, level) : 0).Take(count).ToList();
            return [.. list, .. Enumerable.Repeat(0, count - list.Count)];
        }
        var names = (parts.GetValueOrDefault("inm") ?? "").Split(',').Select(Uri.UnescapeDataString).Take(10).ToList();
        return new(Levels("star", 8), Levels("arm", 3), Levels("mod", 10), Levels("one", 7), Levels("ist", 10), [.. names, .. Enumerable.Repeat("", 10 - names.Count)],
            Levels("chest", 1)[0], Levels("gold", 1)[0], Levels("bld", 8), Levels("dm", 1)[0]);
    }
}

/// <param name="Kills">Monsters over all runs.</param>
/// <param name="Meals">Monsters that a Hungry Mimic has swallowed.</param>
/// <param name="BossMaps">Of the first nine maps, those with a boss killed.</param>
public sealed record AchievementCounters(long Kills, long Meals, int BossMaps);

/// <summary>What the game's progress file says about the player. Only unlocks and run settings are kept, nothing about the account.</summary>
/// <param name="Tree">Map by entry of the upgrade tree. Entries start with "i|", "w|" or "p|".</param>
public sealed record SaveData(IReadOnlySet<string> Weapons, IReadOnlySet<string> Items, IReadOnlySet<string> Variants, IReadOnlySet<string> Maps, IReadOnlySet<string> Superbosses,
    IReadOnlySet<string> WeaponsOff, IReadOnlySet<string> ItemsOff, int Astronomy, int WeaponSlots, IReadOnlyDictionary<string, string> Tree,
    IReadOnlyDictionary<string, string> Flags)
{
    /// <summary>Keys of the weapon variants that are equipped, so they replace their originals.</summary>
    public IReadOnlySet<string> VariantsOn { get; init; } = new HashSet<string>();
    /// <summary>The Astronomy modifiers that are switched on, in the same bits as <see cref="Astronomy"/>.</summary>
    public int AstronomyOn { get; init; }

    /// <summary>The branches of the upgrade tree, in order.</summary>
    public IReadOnlyList<TreeBranch> Branches { get; init; } = [];
    /// <summary>Level-up passives that the player has bought in the upgrade tree.</summary>
    public IReadOnlySet<string> Passives { get; init; } = new HashSet<string>();
    /// <summary>How much the player has of each resource, by the game's number for it.</summary>
    public IReadOnlyList<int> Bank { get; init; } = [];
    /// <summary>Null if the game keeps it in a form we don't know.</summary>
    public SingularityLevels? Singularity { get; init; }

    /// <summary>What the game counts for its achievements. Steam's file has no counter for most of them.</summary>
    public AchievementCounters Counters { get; init; } = new(0, 0, 0);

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
                TreeOf(entries.GetValueOrDefault("tree.layout.v1") ?? ""),
                entries.Where(e => e.Key.StartsWith("unlocks.", StringComparison.Ordinal)).ToDictionary(e => e.Key, e => e.Value))
            {
                VariantsOn = Names("weapon.variants.active"), AstronomyOn = (int)Number(entries.GetValueOrDefault("astronomy.active")),
                Branches = BranchesOf(entries.GetValueOrDefault("tree.layout.v1") ?? ""), Passives = Names("passives.unlocked"),
                Bank = (entries.GetValueOrDefault("bank.resources") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(n => (int)Number(n)).ToList(),
                Singularity = SingularityLevels.Parse(entries.GetValueOrDefault("singularity.v1") ?? ""),
                Counters = CountersOf(entries),
            };
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException) { return null; }
    }

    // The key ends with the account that played last. That number only serves to find the entry here and is not kept.
    private static AchievementCounters CountersOf(Dictionary<string, string> entries)
    {
        if (!entries.TryGetValue("GameAchievements.LastProfile.v1", out var profile) || !entries.TryGetValue("GameAchievements.v1." + profile, out var text)) return new(0, 0, 0);
        try
        {
            using var document = JsonDocument.Parse(text);
            long Of(string name) => document.RootElement.TryGetProperty(name, out var value) && value.TryGetInt64(out var number) ? number : 0;
            return new(Of("lifetimeKills"), Of("mimicMeals"), System.Numerics.BitOperations.PopCount((ulong)Of("bossMaps")));
        }
        // The unlocks are still worth reading.
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return new(0, 0, 0); }
    }

    private static double Number(string? text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static List<TreeBranch> BranchesOf(string text) =>
        text.Split('\n').Select(l => l.Trim('\r').Split('\t')).Where(l => l.Length > 1).Select(l => new TreeBranch(l[0], l[1..].Where(e => e.Length > 2).ToList())).ToList();

    private static Dictionary<string, string> TreeOf(string text)
    {
        var tree = new Dictionary<string, string>();
        foreach (var branch in BranchesOf(text))
            foreach (var entry in branch.Entries) tree[entry] = branch.Map;
        return tree;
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
