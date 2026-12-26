namespace GoNextAdvisor.Core.Game;

/// <param name="Type">Readable type, for example "float" or "List`1&lt;ItemDef&gt;".</param>
public sealed record FieldLayout(string Name, string Type, int Offset, bool IsStatic);

/// <param name="Slot">
/// Distance from the start of GameAssembly.dll to the place that points to the class once the game
/// has used it.
/// </param>
public sealed record ClassLayout(string Name, string Namespace, ulong Slot, IReadOnlyDictionary<string, FieldLayout> Fields);

/// <summary>Where one build of the game keeps what the advisor reads.</summary>
public sealed record GameLayout(
    int StaticFieldsOffset,
    IReadOnlyDictionary<string, ClassLayout> Classes,
    IReadOnlyDictionary<int, string> WeaponTypes)
{
    /// <summary>Optional parts that this build of the game doesn't have, in words. Without them, some choices can't be read.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];
    /// <summary>The game's own lists of names by number, such as the resources.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> Names { get; init; } = new Dictionary<string, IReadOnlyDictionary<int, string>>();
}
