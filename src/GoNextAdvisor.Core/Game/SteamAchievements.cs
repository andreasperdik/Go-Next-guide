using System.Globalization;
using System.Text;
using Microsoft.Win32;

namespace GoNextAdvisor.Core.Game;

/// <summary>One Steam achievement of the game.</summary>
/// <param name="Id">The game's own name for it, which stays the same when the title changes.</param>
/// <param name="Text">What to do, or empty if Steam hides it.</param>
/// <param name="Now">How far the player is, if the achievement counts something.</param>
public sealed record Achievement(string Id, string Name, string Text, bool Done, double Now = 0, double Goal = 0, DateTime? Earned = null)
{
    public double Progress => Done ? 1 : Goal > 0 ? Math.Clamp(Now / Goal, 0, 1) : 0;
}

/// <param name="SeveralAccounts">More than one Steam account has played the game here, and the list belongs to the one that played last.</param>
/// <param name="Saved">When Steam last wrote the file. Anything earned later is not in it yet.</param>
public sealed record AchievementList(IReadOnlyList<Achievement> All, bool SeveralAccounts, DateTime Saved);

/// <summary>
/// Reads the achievements from the files that Steam keeps for this game only. It opens them for reading and never writes.
/// The file names hold account numbers. They are not shown, logged or stored.
/// </summary>
public sealed class SteamAchievements(string? statsFolder = null)
{
    private const string App = "5064170";
    private const int LargestFile = 32 * 1024 * 1024;

    private readonly string? _folder = statsFolder ?? FindFolder();
    private (string Path, DateTime Written, DateTime Schema)? _read;

    /// <summary>Why there is no list, or empty.</summary>
    public string Problem { get; private set; } = "";

    /// <summary>The new list, or null if nothing changed or it can't be read. <see cref="Problem"/> says which.</summary>
    public AchievementList? ReadIfChanged()
    {
        try
        {
            if (_folder is null || !Directory.Exists(_folder)) return Fail("Steam wasn't found on this PC, so your achievements can't be read.");
            var schema = Path.Combine(_folder, $"UserGameStatsSchema_{App}.bin");
            var files = Directory.GetFiles(_folder, $"UserGameStats_*_{App}.bin").OrderByDescending(File.GetLastWriteTimeUtc).ToList();
            if (!File.Exists(schema) || files.Count == 0) return Fail("Steam has no achievement file for Go Next! on this PC yet. Start the game once through Steam.");
            var now = (files[0], File.GetLastWriteTimeUtc(files[0]), File.GetLastWriteTimeUtc(schema));
            if (_read == now)
            {
                Problem = "";
                return null;
            }
            var all = Parse(Bytes(schema), Bytes(files[0]));
            if (all.Count == 0) return Fail("Steam's achievement file is in a form this app doesn't know.");
            (_read, Problem) = (now, "");
            return new AchievementList(all, files.Count > 1, now.Item2);
        }
        // Steam may be writing the file right now. The next look tries again.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Fail("Steam's achievement file can't be opened right now."); }
        catch (Exception e) when (e is InvalidDataException or ArgumentException) { return Fail("Steam's achievement file is in a form this app doesn't know."); }
    }

    private AchievementList? Fail(string problem)
    {
        Problem = problem;
        return null;
    }

    private static byte[] Bytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > LargestFile) throw new InvalidDataException();
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    internal static IReadOnlyList<Achievement> Parse(byte[] schema, byte[] user)
    {
        // Steam wraps each file in one node with a name of its own: the app's number, and "cache".
        var stats = Unwrap(KeyValues.Read(schema), "stats")["stats"];
        var mine = Unwrap(KeyValues.Read(user), "crc");
        var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, stat) in stats.Children)
            if (stat["name"].Text is { Length: > 0 } name) values[name] = mine[id]["data"].Number;

        var list = new List<Achievement>();
        foreach (var (id, stat) in stats.Children)
        {
            // Up to 32 achievements share one number, one bit each.
            var done = unchecked((uint)(long)mine[id]["data"].Number);
            foreach (var (key, bit) in stat["bits"].Children)
            {
                if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var place) || place > 31 || bit["name"].Text is not { Length: > 0 } name) continue;
                var shown = bit["display"];
                var counted = bit["progress"]["value"]["operand1"].Text is { } counter ? values.GetValueOrDefault(counter) : 0;
                var earned = mine[id]["AchievementTimes"][key].Number;
                list.Add(new Achievement(name, English(shown["name"]) is { Length: > 0 } title ? title : name, English(shown["desc"]), (done >> place & 1) == 1, counted, bit["progress"]["max_val"].Number,
                    earned > 0 ? DateTime.UnixEpoch.AddSeconds(earned) : null));
            }
        }
        return list;
    }

    private static KeyValues Unwrap(KeyValues root, string known) => root[known].Exists || root.Children.Count == 0 ? root : root.Children[0].Value;

    // Games with one language hold the text itself, the others one text for each language.
    private static string English(KeyValues text) => (text["english"].Text ?? text.Text ?? "").Trim();

    private static string? FindFolder()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("SteamPath") is string { Length: > 0 } steam ? Path.Combine(steam.Replace('/', '\\'), "appcache", "stats") : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }
}

/// <summary>Steam's binary tree of names and values.</summary>
internal sealed class KeyValues
{
    private const int DeepestLevel = 32;
    private static readonly KeyValues None = new();
    private readonly List<KeyValuePair<string, KeyValues>> _children = [];

    public bool Exists => this != None;
    public string? Text { get; private init; }
    public IReadOnlyList<KeyValuePair<string, KeyValues>> Children => _children;
    public KeyValues this[string name] => _children.FirstOrDefault(c => c.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value ?? None;
    public double Number => double.TryParse(Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;

    /// <exception cref="InvalidDataException">The bytes are cut off or not of this form.</exception>
    public static KeyValues Read(byte[] bytes)
    {
        var at = 0;
        return Node(bytes, ref at, 0);
    }

    private static KeyValues Node(byte[] bytes, ref int at, int level)
    {
        if (level > DeepestLevel) throw new InvalidDataException();
        var node = new KeyValues();
        // The outermost node may end with the file.
        while (at < bytes.Length || level > 0)
        {
            var type = Take(bytes, ref at, 1)[0];
            if (type is 8 or 11) break;
            var name = String(bytes, ref at);
            node._children.Add(new(name, type switch
            {
                0 => Node(bytes, ref at, level + 1),
                1 => Leaf(String(bytes, ref at)),
                2 or 4 or 6 => Leaf(BitConverter.ToInt32(Take(bytes, ref at, 4))),
                3 => Leaf(BitConverter.ToSingle(Take(bytes, ref at, 4))),
                7 => Leaf(BitConverter.ToUInt64(Take(bytes, ref at, 8))),
                10 => Leaf(BitConverter.ToInt64(Take(bytes, ref at, 8))),
                _ => throw new InvalidDataException(),
            }));
        }
        return node;
    }

    private static KeyValues Leaf(IFormattable value) => Leaf(value.ToString(null, CultureInfo.InvariantCulture));
    private static KeyValues Leaf(string text) => new() { Text = text };

    private static ReadOnlySpan<byte> Take(byte[] bytes, ref int at, int count)
    {
        if (at + count > bytes.Length) throw new InvalidDataException();
        at += count;
        return bytes.AsSpan(at - count, count);
    }

    private static string String(byte[] bytes, ref int at)
    {
        var end = Array.IndexOf(bytes, (byte)0, at);
        if (end < 0) throw new InvalidDataException();
        var text = Encoding.UTF8.GetString(bytes, at, end - at);
        at = end + 1;
        return text;
    }
}
