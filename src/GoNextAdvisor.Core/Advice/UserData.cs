using System.Text.Json;
using System.Text.Json.Serialization;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <param name="Character">Whom the player chose a build for last.</param>
public sealed record Settings(Goal Goal = Goal.Balanced, bool Creative = true, bool KeepOnTop = false, bool OnlyUnlocked = true, string? Character = null);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(Dictionary<string, bool>))]
[JsonSerializable(typeof(Catalog))]
[JsonSerializable(typeof(Dictionary<string, WrittenBuild>))]
internal sealed partial class UserJson : JsonSerializerContext;

/// <summary>The advisor's own files: settings, which ideas worked, and the texts of each game build. Nothing leaves the PC.</summary>
public sealed class UserData
{
    private readonly string _folder;
    private readonly Dictionary<string, bool> _worked;
    private readonly Dictionary<string, WrittenBuild> _chosen;

    public Settings Settings { get; private set; }

    public UserData(string? folder = null)
    {
        _folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GoNextAdvisor");
        Settings = Load("settings.json", UserJson.Default.Settings) ?? new Settings();
        _worked = Load("ideas.json", UserJson.Default.DictionaryStringBoolean) ?? [];
        _chosen = Load("chosen-builds.json", UserJson.Default.DictionaryStringWrittenBuild) ?? [];
    }

    public Certainty? VerdictOn(string ideaKey) => _worked.TryGetValue(ideaKey, out var worked) ? worked ? Certainty.Tested : Certainty.Failed : null;

    public void Judge(string ideaKey, bool worked)
    {
        _worked[ideaKey] = worked;
        Save("ideas.json", _worked, UserJson.Default.DictionaryStringBoolean);
    }

    /// <summary>The build that the player chose for each character, as it was written, so an invented one is kept too.</summary>
    public IReadOnlyDictionary<string, WrittenBuild> Chosen => _chosen;

    public void Choose(WrittenBuild build)
    {
        _chosen[build.Character] = build;
        Save("chosen-builds.json", _chosen, UserJson.Default.DictionaryStringWrittenBuild);
        Change(Settings with { Character = build.Character });
    }

    public void Change(Settings settings)
    {
        Settings = settings;
        Save("settings.json", settings, UserJson.Default.Settings);
    }

    /// <summary>Keeps the texts of a build, so that a later build can be compared with it.</summary>
    public void SaveCatalog(BuildId build, Catalog catalog) => Save($"texts-{build.Short}.json", catalog, UserJson.Default.Catalog);

    private T? Load<T>(string file, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : class
    {
        try { return JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(_folder, file)), type); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private void Save<T>(string file, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            var path = Path.Combine(_folder, file);
            // Written next to the old file first, so a crash can't leave half a file.
            File.WriteAllText(path + ".new", JsonSerializer.Serialize(value, type));
            File.Move(path + ".new", path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* The app works without saving. */ }
    }
}

/// <summary>What changed in the game's texts compared with the texts this app's effects map was written from.</summary>
public sealed record TextChanges(IReadOnlyList<string> New, IReadOnlyList<string> Removed, IReadOnlyList<string> Changed)
{
    public bool Any => New.Count + Removed.Count + Changed.Count > 0;

    public static TextChanges Compare(Knowledge known, Catalog now)
    {
        var items = now.Items.DistinctBy(i => i.Name).ToDictionary(i => i.Name);
        return new(
            items.Keys.Except(known.Items.Keys).ToList(),
            known.Items.Keys.Except(items.Keys).ToList(),
            // A few items have no stored text, or one we translated because the game's files only had other languages.
            known.Items.Values.Where(k => k.Description != "" && !k.Description.EndsWith("(translated)") && items.TryGetValue(k.Name, out var i) && Simple(i.Description) != Simple(k.Description)).Select(k => k.Name).ToList());
    }

    private static string Simple(string text) => new([.. GameText.Plain(text).Where(char.IsLetterOrDigit)]);
}
