using System.Security.Cryptography;

namespace GoNextAdvisor.Core.Game;

/// <summary>The two files that identify a build of the game.</summary>
public sealed record BuildId(string AssemblyHash, string MetadataHash)
{
    /// <summary>Short name used in file names, for example "AD8EDD48-1DA7A866".</summary>
    public string Short => $"{AssemblyHash[..8]}-{MetadataHash[..8]}";
}

public static class GameFiles
{
    // Add a build here once the test checklist has passed on it.
    private static readonly Dictionary<BuildId, string> Known = new()
    {
        [new("AD8EDD48A5171D9A803A567A21049E3349972D8A1864D9763286D8EFB4D9968E",
             "1DA7A866D2D8FECD2D6A67D04C723D0FFDACFD0CCB919B02F64DDD1C589CFE50")] = "27672196",
        // Compared with a live run on 2026-12-27. Steam's number for it isn't known, so it goes by its date.
        [new("9E60576EBEE20D70098567DBE2E4CF3E086916238B1875EE795C4A44E4A0B613",
             "2625F87E9F979E456D2283110F4C5E9FD90BF6666BBA4C92F2EA95B642BF959B")] = "2026-12-27",
    };

    public static string Assembly(string gameFolder) => Path.Combine(gameFolder, "GameAssembly.dll");
    public static string Metadata(string gameFolder) => Path.Combine(gameFolder, "Go Next_Data", "il2cpp_data", "Metadata", "global-metadata.dat");

    public static BuildId Identify(string gameFolder) => new(Hash(Assembly(gameFolder)), Hash(Metadata(gameFolder)));

    /// <summary>Steam's number or the date of the build, or null if this app has not seen it.</summary>
    public static string? KnownBuild(BuildId id) => Known.GetValueOrDefault(id);

    private static string Hash(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(file));
    }
}
