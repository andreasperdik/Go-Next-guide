using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GoNextAdvisor.Core.Evidence;

/// <summary>What is known about one pair. The names are those in items.json and weapons.json.</summary>
/// <param name="Status">code-confirmed, code-refuted, log-supported, log-against or untested.</param>
/// <param name="Source">code, logs (of our own runs) or leaderboard (top players' runs).</param>
public sealed record Evidence(string A, string B, string Status, string Source, string Note)
{
    [JsonIgnore] public bool Refuted => Status == "code-refuted";
    [JsonIgnore] public bool Against => Status == "log-against";
    [JsonIgnore] public bool Confirmed => Status == "code-confirmed";
    [JsonIgnore] public bool Supported => Status is "code-confirmed" or "log-supported";
    /// <summary>For the player, or empty if the pair is untested.</summary>
    [JsonIgnore] public string Label => Confirmed ? "Confirmed in the game's code" : Status == "log-supported" ? Source == "leaderboard" ? "Seen in top players' runs" : "Seen in your runs" : Against ? Source == "leaderboard" ? "Top players' runs speak against it" : "Your runs speak against it" : "";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(List<Evidence>))]
[JsonSerializable(typeof(CharacterSynergies))]
[JsonSerializable(typeof(List<BuildPlan>))]
[JsonSerializable(typeof(List<LeaderboardRun>))]
internal sealed partial class EvidenceJson : JsonSerializerContext;

/// <summary>A guess about a character's passive or active and one item or weapon.</summary>
/// <param name="Works">False if the two work against each other.</param>
public sealed record CharacterPair(string A, string B, bool Works = true);
internal sealed record CharacterSynergies(List<CharacterPair> Pairs);

public static class EvidenceFile
{
    /// <summary>The guessed pairs of characters with items and weapons, or none if this version has no such file.</summary>
    public static IReadOnlyList<CharacterPair> CharacterPairs()
    {
        using var stream = typeof(EvidenceFile).Assembly.GetManifestResourceStream("character-synergies.json");
        return stream is null ? [] : ParseCharacterPairs(new StreamReader(stream).ReadToEnd());
    }

    internal static IReadOnlyList<CharacterPair> ParseCharacterPairs(string json) =>
        JsonSerializer.Deserialize(json, EvidenceJson.Default.CharacterSynergies)?.Pairs ?? [];

    private static readonly EvidenceJson Readable = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    /// <summary>The results and the builds that come with this version.</summary>
    public static List<Evidence> Load() => Read(Resource("evidence.json"));
    public static IReadOnlyList<BuildPlan> LoadBuilds() => [.. BuildTest.ReadPlans(Resource("builds.json")), .. BuildTest.ReadPlans(Resource("character-builds.json"))];

    private static string Resource(string name)
    {
        using var stream = typeof(EvidenceFile).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        return new StreamReader(stream).ReadToEnd();
    }

    public static List<Evidence> Read(string json) => JsonSerializer.Deserialize(json, EvidenceJson.Default.ListEvidence) ?? [];

    public static string Write(IEnumerable<Evidence> evidence) => JsonSerializer.Serialize(evidence.ToList(), Readable.ListEvidence).ReplaceLineEndings("\n") + "\n";

    /// <summary>
    /// The pairs that the runs say something about. What is known from other sources is kept: the game's code says
    /// what causes what. Of several findings on a pair, the strongest wins.
    /// </summary>
    public static List<Evidence> Merge(IEnumerable<Evidence> known, IEnumerable<Finding> findings, string source = "logs")
    {
        var kept = known.Where(e => e.Source != source).ToList();
        var logs = findings.Where(f => f is { A: not null, B: not null } && f.Outcome != Outcome.Untested)
            .GroupBy(f => (f.A, f.B)).Select(g => g.MaxBy(f => f.Strength)!)
            .Where(f => !kept.Any(e => e.A == f.A && e.B == f.B))
            .Select(f => new Evidence(f.A!, f.B!, f.Outcome == Outcome.Supported ? "log-supported" : "log-against", source, $"{f.Strength} evidence. {f.Note}"));
        return [.. kept, .. logs];
    }
}
