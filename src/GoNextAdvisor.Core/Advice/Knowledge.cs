using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GoNextAdvisor.Core.Advice;

public enum ThingKind { Item, Weapon, Card, Player }

/// <summary>A tag names an effect that one thing can give and another can use, such as "slow".</summary>
public sealed record Tag(string Id, string Name, string FirstWord, string LastWord);

public sealed record ConditionalBonus(string Stat, string Tag, double Amount);

/// <summary>An item, weapon or card, described by its effects. The marks are explained in effects.txt.</summary>
public sealed class Thing
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required ThingKind Kind { get; init; }
    public int Tier { get; init; }
    public string Description { get; init; } = "";

    /// <summary>Tag to where it comes from: the tag itself, or the one that implies it.</summary>
    public Dictionary<string, string> Gives { get; } = [];
    public Dictionary<string, string> MaybeGives { get; } = [];
    public Dictionary<string, int> Needs { get; } = [];
    public HashSet<string> Uses { get; } = [];
    public HashSet<string> Spreads { get; } = [];
    public HashSet<string> WorksAgainst { get; } = [];
    public Dictionary<string, double> Stats { get; } = [];
    public List<ConditionalBonus> Conditional { get; } = [];
    public int? MaxUseful { get; internal set; }

    public bool Wants(string tag) => Needs.ContainsKey(tag) || Uses.Contains(tag) || Spreads.Contains(tag);
    public override string ToString() => Name;
}

public sealed record FeaturedBuild(string Name, IReadOnlyList<string> Items, string Idea, string Check);

internal sealed record ItemText(string Name, int Tier, string Description);
internal sealed record WeaponText(string Type, string Name, string Description);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(List<ItemText>))]
[JsonSerializable(typeof(List<WeaponText>))]
[JsonSerializable(typeof(List<FeaturedBuild>))]
internal sealed partial class DataJson : JsonSerializerContext;

/// <summary>The effects map: every item and weapon, what it gives, needs and works against.</summary>
public sealed class Knowledge
{
    private readonly Dictionary<string, List<string>> _implies = [];

    public Dictionary<string, Tag> Tags { get; } = [];
    public Dictionary<string, double> AlwaysAvailable { get; } = [];
    public Dictionary<string, Thing> Items { get; } = [];
    /// <summary>By the game's type name, such as "GravityOrb" for the Black Hole.</summary>
    public Dictionary<string, Thing> Weapons { get; } = [];
    public IReadOnlyList<FeaturedBuild> Builds { get; private init; } = [];
    public IReadOnlyList<Thing> All { get; private init; } = [];

    public static Knowledge Load()
    {
        var items = JsonSerializer.Deserialize(Resource("items.json"), DataJson.Default.ListItemText)!;
        var weapons = JsonSerializer.Deserialize(Resource("weapons.json"), DataJson.Default.ListWeaponText)!;
        return Parse(Resource("effects.txt"), items, weapons, JsonSerializer.Deserialize(Resource("builds.json"), DataJson.Default.ListFeaturedBuild)!);
    }

    internal static Knowledge Parse(string effects, IEnumerable<ItemText> items, IEnumerable<WeaponText> weapons, IReadOnlyList<FeaturedBuild> builds)
    {
        var things = items.Select(i => new Thing { Key = i.Name, Name = i.Name, Kind = ThingKind.Item, Tier = i.Tier, Description = i.Description })
            .Concat(weapons.Select(w => new Thing { Key = w.Type, Name = w.Name, Kind = ThingKind.Weapon, Description = w.Description })).ToList();
        var knowledge = new Knowledge { Builds = builds, All = things };
        foreach (var thing in things) (thing.Kind == ThingKind.Item ? knowledge.Items : knowledge.Weapons).Add(thing.Key, thing);

        var section = "";
        var number = 0;
        foreach (var raw in effects.ReplaceLineEndings("\n").Split('\n'))
        {
            number++;
            var line = raw.Trim();
            if (line == "" || line[0] == '#') continue;
            try
            {
                if (line[0] == '[') section = line;
                else knowledge.ParseLine(section, line);
            }
            catch (Exception e) when (e is FormatException or KeyNotFoundException or IndexOutOfRangeException)
            {
                throw new FormatException($"effects.txt, line {number}: \"{line}\" ({e.Message})");
            }
        }
        return knowledge;
    }

    private void ParseLine(string section, string line)
    {
        switch (section)
        {
            case "[tags]":
                var parts = line.Split('|', StringSplitOptions.TrimEntries);
                Tags[parts[0]] = new Tag(parts[0], parts[1], parts[2], parts[3]);
                break;
            case "[implies]":
                var sides = line.Split("->", StringSplitOptions.TrimEntries);
                _implies[Known(sides[0])] = sides[1].Split(' ').Select(Known).ToList();
                break;
            case "[always]":
                foreach (var pair in line.Split(' ').Select(p => p.Split('='))) AlwaysAvailable[Known(pair[0])] = Number(pair[1]);
                break;
            case "[items]" or "[weapons]":
                // Item names can contain ": ", so the longest known name wins.
                var from = section == "[items]" ? Items : Weapons;
                var end = Enumerable.Range(0, line.Length).Where(i => line[i] == ':' && from.ContainsKey(line[..i])).Max(i => (int?)i)
                    ?? throw new KeyNotFoundException("unknown name");
                foreach (var mark in line[(end + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries)) AddMark(from[line[..end]], mark);
                break;
            default: throw new FormatException("line outside a section");
        }
    }

    private void AddMark(Thing thing, string mark)
    {
        var rest = mark[1..];
        switch (mark[0])
        {
            case '+': AddGives(thing.Gives, Known(rest)); break;
            case '?': AddGives(thing.MaybeGives, Known(rest)); break;
            case '<':
                var need = rest.Split(':');
                thing.Needs[Known(need[0])] = need.Length > 1 ? int.Parse(need[1], CultureInfo.InvariantCulture) : 1;
                break;
            case '~': thing.Uses.Add(Known(rest)); break;
            case '*': thing.Spreads.Add(Known(rest)); break;
            case '!': thing.WorksAgainst.Add(Known(rest)); break;
            default:
                var (name, value) = (mark.Split('=')[0], Number(mark.Split('=')[1]));
                if (name == "max") { thing.MaxUseful = (int)value; break; }
                var at = name.Split('@');
                if (!Game.Stats.ByKey.ContainsKey(at[0])) throw new KeyNotFoundException($"unknown stat {at[0]}");
                if (at.Length == 2) thing.Conditional.Add(new ConditionalBonus(at[0], Known(at[1]), value));
                else thing.Stats[at[0]] = value;
                break;
        }
    }

    /// <summary>Adds a tag and everything it implies. A tag that was given directly keeps its own name as the source.</summary>
    public void AddGives(Dictionary<string, string> gives, string tag)
    {
        gives[tag] = tag;
        foreach (var implied in _implies.GetValueOrDefault(tag, [])) gives.TryAdd(implied, tag);
    }

    private string Known(string tag) => Tags.ContainsKey(tag) ? tag : throw new KeyNotFoundException($"unknown tag {tag}");
    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static string Resource(string name)
    {
        using var stream = typeof(Knowledge).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
