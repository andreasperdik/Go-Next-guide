using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GoNextAdvisor.Core.Advice;

using Evidence = GoNextAdvisor.Core.Evidence.Evidence;

public enum ThingKind { Item, Weapon, Character, Card, Player }

/// <summary>A tag names an effect that one thing can give and another can use, such as "slow".</summary>
public sealed record Tag(string Id, string Name, string FirstWord, string LastWord);

public sealed record ConditionalBonus(string Stat, string Tag, double Amount);

/// <summary>An item, weapon or card, described by its effects. The marks are explained in effects.txt.</summary>
public sealed class Thing
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required ThingKind Kind { get; init; }
    /// <summary>The key of the original, if this weapon is a variant that replaces it.</summary>
    public string? VariantOf { get; init; }
    /// <summary>Whose passive or active this is.</summary>
    public string? Character { get; init; }
    public int Tier { get; init; }
    public string Description { get; init; } = "";

    /// <summary>Tag to where it comes from: the tag itself, or the one that implies it.</summary>
    public Dictionary<string, string> Gives { get; } = [];
    public Dictionary<string, string> MaybeGives { get; } = [];
    public Dictionary<string, int> Needs { get; } = [];
    public HashSet<string> Uses { get; } = [];
    public HashSet<string> MaybeUses { get; } = [];
    public HashSet<string> Spreads { get; } = [];
    public HashSet<string> WorksAgainst { get; } = [];
    public Dictionary<string, double> Stats { get; } = [];
    public List<ConditionalBonus> Conditional { get; } = [];
    public int? MaxUseful { get; internal set; }
    /// <summary>Further copies don't add its stats again.</summary>
    public bool StatsOnce { get; internal set; }

    public bool Wants(string tag) => Needs.ContainsKey(tag) || Uses.Contains(tag) || Spreads.Contains(tag) || MaybeUses.Contains(tag);
    /// <summary>The same thing, or a weapon and its variant. A player can only have one of the two.</summary>
    public bool SameSlotAs(Thing other) => this == other || (Kind == ThingKind.Weapon && other.Kind == ThingKind.Weapon && (VariantOf ?? Key) == (other.VariantOf ?? other.Key));
    /// <summary>True if only our reading of the text says that it uses this effect.</summary>
    public bool OnlyMaybeUses(string tag) => MaybeUses.Contains(tag) && !Uses.Contains(tag) && !Needs.ContainsKey(tag) && !Spreads.Contains(tag);
    /// <summary>The name in evidence.json: abilities go by their key, such as "Verdicta passive".</summary>
    public string EvidenceName => Kind == ThingKind.Character ? Key : Name;
    public override string ToString() => Name;
}

public sealed record FeaturedBuild(string Name, IReadOnlyList<string> Items, string Idea, string Check);

internal sealed record ItemText(string Name, int Tier, string Description);
internal sealed record WeaponText(string Type, string Name, string Description, string? VariantOf = null);

public sealed record Ability(string Name, string Text);

/// <summary>What a character starts with. The numbers in Perks are multipliers, except luck and the bonuses.</summary>
public sealed record Character(string Name, string StartWeaponType, IReadOnlyDictionary<string, double> Perks, Ability Passive, Ability Active)
{
    public string PassiveKey => $"{Name} passive";
    public string ActiveKey => $"{Name} active";
}

/// <summary>A pair somebody thought through by hand. A is an ability's key, B an item's or weapon's name.</summary>
/// <param name="Check">What to look at in the game to find out if it's true.</param>
public sealed record WrittenPair(string A, string B, bool Works, string Label, string Why, string? Check = null)
{
    public bool Sure => Label == "Likely";
    public string Text => Check is null ? Why : $"{Why} To test: {Check}";
}

public sealed record WrittenPlan(string Character, string Idea, IReadOnlyList<string> Stats);
/// <summary>A complete build written by hand for one character. Names are display names, the start weapon comes first.</summary>
/// <param name="Why">The reason for each weapon, item, rare item and thing to avoid.</param>
/// <param name="Style">What it feels like to play, in a few words.</param>
/// <param name="Starter">Its weapons and items need no unlock.</param>
/// <param name="Key">The parts without which it is another build. The rest can be swapped.</param>
/// <param name="Words">How the texts speak of a part without its name, such as "lure" for Bait. Each is the start of a word.</param>
public sealed record WrittenBuild(string Character, string Name, IReadOnlyList<string> Weapons, IReadOnlyList<string> Items, IReadOnlyList<string> Rare, string Idea,
    IReadOnlyList<string> Stats, IReadOnlyList<string> Steps, string Play, string Weak, IReadOnlyList<string> Avoid, string Label, string Check = "", IReadOnlyDictionary<string, string>? Why = null,
    string Source = "", BuildOnBoard? Board = null, string Style = "", bool Starter = false,
    IReadOnlyList<string>? Key = null, IReadOnlyDictionary<string, IReadOnlyList<string>>? Words = null)
{
    /// <summary>For a copy of a run: how many copies of each item it held. Null for any other build.</summary>
    public IReadOnlyDictionary<string, int>? Copies { get; init; }
    /// <summary>For a copy of a run: the items it held besides the core. They count as parts, but come after the core.</summary>
    public IReadOnlyList<string>? Also { get; init; }
    /// <summary>For a copy of a run: the Astronomy modifiers it had on.</summary>
    public IReadOnlyList<string>? Astronomy { get; init; }
    /// <summary>For a copy of a run: what it held at the end of map 1, map 2 and so on. Null or empty if that isn't known.</summary>
    public IReadOnlyList<RunMap>? Maps { get; init; }
    /// <summary>Items that are worth many copies in this build, without being parts of it.</summary>
    public IReadOnlyList<string>? Stack { get; init; }
    /// <summary>What to do in each part of the run.</summary>
    public PlayPlan? Plan { get; init; }
    /// <summary>The pace to aim for by the end of each map: the middle of the top runs' levels and copies, not something this build has reached.</summary>
    public IReadOnlyList<RunMap>? Goals { get; init; }
}

public sealed record PlayPlan(string Early, string Map1, string Map2, string Map3);

/// <param name="StrongRuns">The character's strong runs on the leaderboard.</param>
/// <param name="AllWeapons">How many of them held every weapon of the build, variants counted.</param>
public sealed record BuildOnBoard(int StrongRuns, int AllWeapons, IReadOnlyDictionary<string, int> Held);

internal sealed record CharacterNotes(IReadOnlyList<WrittenPlan> Plans, IReadOnlyList<WrittenPair> Pairs);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(List<ItemText>))]
[JsonSerializable(typeof(List<WeaponText>))]
[JsonSerializable(typeof(List<FeaturedBuild>))]
[JsonSerializable(typeof(List<Character>))]
[JsonSerializable(typeof(List<Evidence>))]
[JsonSerializable(typeof(CharacterNotes))]
[JsonSerializable(typeof(List<WrittenBuild>))]
[JsonSerializable(typeof(Leaderboard))]
[JsonSerializable(typeof(HeldInRuns))]
[JsonSerializable(typeof(UnlockRules))]
[JsonSerializable(typeof(ChallengeGuides))]
internal sealed partial class DataJson : JsonSerializerContext;

/// <summary>The effects map: every item and weapon, what it gives, needs and works against.</summary>
public sealed class Knowledge
{
    /// <summary>Every weapon gives a tag of its own, for things that name that weapon.</summary>
    public const string WeaponTag = "w.";
    /// <summary>For written pairs that share no effect in the map.</summary>
    internal const string PairTag = "pair";

    private readonly Dictionary<string, List<string>> _implies = [];

    public Dictionary<string, Tag> Tags { get; } = [];
    public Dictionary<string, double> AlwaysAvailable { get; } = [];
    public Dictionary<string, Thing> Items { get; } = [];
    /// <summary>By the game's type name, such as "GravityOrb" for the Black Hole.</summary>
    public Dictionary<string, Thing> Weapons { get; } = [];
    /// <summary>Passives and actives by key, such as "Verdicta passive".</summary>
    public Dictionary<string, Thing> Abilities { get; } = [];
    public IReadOnlyDictionary<string, Character> Characters { get; private init; } = new Dictionary<string, Character>();
    public IReadOnlyList<Evidence> Evidence { get; private init; } = [];
    /// <summary>What the top players of one week held, or null.</summary>
    public Leaderboard? Top { get; private init; }
    /// <summary>How many strong and other runs held each part, or null.</summary>
    public HeldInRuns? Held { get; private init; }
    /// <summary>How the game unlocks things.</summary>
    public UnlockRules Unlocks { get; private init; } = null!;
    /// <summary>How to do the challenges and achievements.</summary>
    public ChallengeGuides Challenges { get; private init; } = new([], []);
    public IReadOnlyList<WrittenBuild> CharacterBuilds { get; private init; } = [];
    public IReadOnlyList<WrittenPair> Pairs { get; private init; } = [];
    public IReadOnlyDictionary<string, WrittenPlan> Plans { get; private init; } = new Dictionary<string, WrittenPlan>();
    public IReadOnlyList<FeaturedBuild> Builds { get; private init; } = [];
    public IReadOnlyList<Thing> All { get; private init; } = [];

    public static Knowledge Load()
    {
        var items = JsonSerializer.Deserialize(Resource("items.json"), DataJson.Default.ListItemText)!;
        var weapons = JsonSerializer.Deserialize(Resource("weapons.json"), DataJson.Default.ListWeaponText)!;
        return Parse(Resource("effects.txt"), items, weapons, JsonSerializer.Deserialize(Resource("builds.json"), DataJson.Default.ListFeaturedBuild)!,
            JsonSerializer.Deserialize(Resource("characters.json"), DataJson.Default.ListCharacter)!, Resource("characters.txt"),
            JsonSerializer.Deserialize(Resource("evidence.json"), DataJson.Default.ListEvidence)!,
            JsonSerializer.Deserialize(Resource("character-synergies.json"), DataJson.Default.CharacterNotes)!,
            JsonSerializer.Deserialize(Resource("character-builds.json"), DataJson.Default.ListWrittenBuild)!,
            JsonSerializer.Deserialize(Resource("leaderboard-builds.json"), DataJson.Default.Leaderboard)!,
            JsonSerializer.Deserialize(Resource("unlocks.json"), DataJson.Default.UnlockRules)!,
            JsonSerializer.Deserialize(Resource("held-in-runs.json"), DataJson.Default.HeldInRuns)!,
            JsonSerializer.Deserialize(Resource("challenges.json"), DataJson.Default.ChallengeGuides)!);
    }

    internal static Knowledge Parse(string effects, IEnumerable<ItemText> items, IEnumerable<WeaponText> weapons, IReadOnlyList<FeaturedBuild> builds,
        IReadOnlyList<Character>? characters = null, string characterEffects = "", IReadOnlyList<Evidence>? evidence = null, CharacterNotes? notes = null, IReadOnlyList<WrittenBuild>? characterBuilds = null, Leaderboard? top = null, UnlockRules? unlocks = null, HeldInRuns? held = null, ChallengeGuides? challenges = null)
    {
        var things = items.Select(i => new Thing { Key = i.Name, Name = i.Name, Kind = ThingKind.Item, Tier = i.Tier, Description = i.Description })
            .Concat(weapons.Select(w => new Thing { Key = w.Type, Name = w.Name, Kind = ThingKind.Weapon, Description = w.Description, VariantOf = w.VariantOf }))
            .Concat((characters ?? []).SelectMany(c => new[] { AbilityOf(c, c.PassiveKey, "passive", c.Passive), AbilityOf(c, c.ActiveKey, "active", c.Active) })).ToList();
        var knowledge = new Knowledge
        {
            Builds = builds,
            All = things,
            Evidence = evidence ?? [],
            CharacterBuilds = characterBuilds ?? [],
            Top = top,
            Held = held,
            Challenges = challenges ?? new ChallengeGuides([], []),
            Unlocks = unlocks ?? new UnlockRules([], [], new Dictionary<string, string>(), [], []),
            Pairs = notes?.Pairs ?? [],
            Plans = (notes?.Plans ?? []).ToDictionary(p => p.Character),
            Characters = (characters ?? []).ToDictionary(c => c.Name),
        };
        foreach (var thing in things) (thing.Kind switch { ThingKind.Item => knowledge.Items, ThingKind.Weapon => knowledge.Weapons, _ => knowledge.Abilities }).Add(thing.Key, thing);
        knowledge.Tags[PairTag] = new Tag(PairTag, "good match", "Matching", "Pact");
        foreach (var weapon in knowledge.Weapons.Values)
        {
            var tag = WeaponTag + weapon.Key;
            knowledge.Tags[tag] = new Tag(tag, $"{weapon.Name} hits", weapon.Name, weapon.Name);
            weapon.Gives[tag] = tag;
        }
        foreach (var variant in knowledge.Weapons.Values.Where(w => w.VariantOf is not null)) variant.Gives[WeaponTag + variant.VariantOf] = WeaponTag + variant.VariantOf;

        knowledge.ParseFile("effects.txt", effects);
        knowledge.ParseFile("characters.txt", characterEffects);
        return knowledge;
    }

    /// <summary>A held weapon by the name the game shows, because a variant has the type of its original.</summary>
    public Thing? HeldWeapon(string name, string type) => Weapons.Values.FirstOrDefault(w => w.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Weapons.GetValueOrDefault(type);

    /// <summary>A character's name as this app writes it. A run gives it in capitals, such as "DR. SINGULARITY". An unknown name stays as it is.</summary>
    public string? CharacterName(string? inGame) => inGame is null || Characters.ContainsKey(inGame) ? inGame : Characters.Keys.FirstOrDefault(n => Letters(n) == Letters(inGame)) ?? inGame;

    private static string Letters(string name) => new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    public Thing StartWeapon(string character) => Weapons[Characters[character].StartWeaponType];

    /// <summary>What a character has when a run starts.</summary>
    public IReadOnlyList<Thing> StartOf(Character character) => [Abilities[character.PassiveKey], Abilities[character.ActiveKey], StartWeapon(character.Name)];

    private static Thing AbilityOf(Character character, string key, string kind, Ability ability) => new()
    {
        Key = key, Name = $"{character.Name}'s {kind} ({TitleCase(ability.Name)})", Kind = ThingKind.Character, Character = character.Name, Description = ability.Text,
    };

    private void ParseFile(string file, string text)
    {
        var section = "";
        var number = 0;
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            number++;
            var line = raw.Trim();
            if (line == "" || line[0] == '#') continue;
            try
            {
                if (line[0] == '[') section = line;
                else ParseLine(section, line);
            }
            catch (Exception e) when (e is FormatException or KeyNotFoundException or IndexOutOfRangeException)
            {
                throw new FormatException($"{file}, line {number}: \"{line}\" ({e.Message})");
            }
        }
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
            case "[passives]" or "[actives]":
                var colon = line.IndexOf(':');
                var ability = Abilities[$"{line[..colon]} {(section == "[passives]" ? "passive" : "active")}"];
                foreach (var mark in line[(colon + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries)) AddMark(ability, mark);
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
            case '~' when rest.StartsWith('?'): thing.MaybeUses.Add(Known(rest[1..])); break;
            case '~': thing.Uses.Add(Known(rest)); break;
            case '*': thing.Spreads.Add(Known(rest)); break;
            case '!': thing.WorksAgainst.Add(Known(rest)); break;
            case 'o' when mark == "once": thing.StatsOnce = true; break;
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

    /// <summary>The game writes ability names in capitals.</summary>
    public static string TitleCase(string text) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant());
    private string Known(string tag) => Tags.ContainsKey(tag) ? tag : throw new KeyNotFoundException($"unknown tag {tag}");
    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static string Resource(string name)
    {
        using var stream = typeof(Knowledge).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
