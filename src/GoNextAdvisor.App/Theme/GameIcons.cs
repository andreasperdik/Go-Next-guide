using System.Runtime.InteropServices;
using System.Security;
using System.Text.RegularExpressions;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetsTools.NET.Texture;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Win32;

namespace GoNextAdvisor.App;

/// <summary>Stat is also for Astronomy modifiers. Their names don't clash. Item is also for armor, and Passive for a weapon's passive cards.</summary>
public enum IconKind { Item, Weapon, Stat, Passive }

/// <param name="Rgba">4 bytes per pixel, straight alpha, top row first.</param>
internal sealed record IconPixels(int Width, int Height, byte[] Rgba);

/// <summary>
/// The game's own icons, read from the installed game each time the advisor starts. They are the
/// game maker's art, so they are never part of this program or its repository, and no copy is kept.
/// </summary>
public static class GameIcons
{
    private const string AppId = "5064170", GameFolder = "Go Next!";
    // Ingredients of the crafting tree. Some have the name of a weapon, such as Mushroom.
    private const string Ingredients = "/ressources/";
    // The icons are 32 to 64 pixels wide, and the ones for stats 500.
    private const int LargestIcon = 512, StatSize = 64;

    // The game's file names for stats and Astronomy modifiers that it shows under another name.
    private static readonly Dictionary<string, string> StatFiles = new()
    {
        ["projectilecount"] = "projectiles", ["elitedamage"] = "vselites", ["damagevselites"] = "vselites", ["extramaxhp"] = "maxhp",
        ["extrajumps"] = "jump", ["jumps"] = "jump", ["extrajump"] = "jump", ["movementspeed"] = "movespeed", ["xp"] = "xpgain", ["gold"] = "goldgain",
        ["hubbleexpansion"] = "hubble", ["lagrangepoint"] = "lagrange", ["planetaryalignment"] = "alignment", ["cosmicrays"] = "cosmicray",
    };

    private static Dictionary<(IconKind, string), Bitmap> _icons = [];

    /// <summary>Raised on the UI thread once the icons are there.</summary>
    public static event Action? Loaded;

    /// <summary>Why there are no icons, or empty.</summary>
    public static string Problem { get; private set; } = "";

    public static Bitmap? Find(IconKind kind, string name)
    {
        var key = Normalize(name);
        return _icons.GetValueOrDefault((kind, kind == IconKind.Stat ? FileOf(name) : key));
    }

    /// <summary>The picture for a card that is no item or weapon of the library: a stat, armor or a passive.</summary>
    public static Bitmap? FindCard(string name) => Find(IconKind.Stat, name) ?? PixelIcons.For(name) ?? Find(IconKind.Item, name) ?? Find(IconKind.Passive, name);

    /// <summary>What to show for a card. A blessing or pact has no name, only bonuses such as "+12% Damage, +9% Range", and gives one per bonus.</summary>
    public static IReadOnlyList<string> NamesOn(string card)
    {
        var bonuses = Regex.Matches(card, @"[+\-\u2212\u00d7]\s*\d[\d.,]*\s*%?\s*(?<stat>\p{L}[\p{L} ]*)");
        return card.Length > 0 && !char.IsLetterOrDigit(card[0]) && bonuses.Count > 0 ? bonuses.Select(m => m.Groups["stat"].Value.Trim()).Distinct().ToList() : [card];
    }

    internal static string FileOf(string stat) => StatFiles.GetValueOrDefault(Normalize(stat), Normalize(stat));

    /// <summary>Reads the icons in the background. Without them, the window shows names.</summary>
    public static Task Load(string? gameFolder = null) => Task.Run(() =>
    {
        var icons = new Dictionary<(IconKind, string), Bitmap>();
        var problem = "";
        try
        {
            if ((gameFolder ?? FindGame()) is not { } folder) problem = "The game wasn't found on this PC, so names stand in for its icons.";
            else foreach (var (key, pixels) in Read(folder)) if (ToBitmap(pixels) is { } icon) icons.TryAdd(key, icon);
        }
        // A later version of the game can hold anything, and the reading library decides what it throws.
        catch (Exception e) { problem = $"The game's icons can't be read ({e.Message}), so names stand in for them."; }
        Dispatcher.UIThread.Post(() =>
        {
            (_icons, Problem) = (icons, problem);
            Loaded?.Invoke();
        });
    });

    /// <summary>The game's folder in any Steam library, or null.</summary>
    internal static string? FindGame()
    {
        if (Environment.GetEnvironmentVariable("GONEXT_FOLDER") is { Length: > 0 } set) return set;
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("SteamPath") is string steam ? FindGameIn(steam) : null;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    internal static string? FindGameIn(string steamFolder)
    {
        // Lines such as: "path"  "D:\\SteamLibrary"
        var list = File.ReadAllText(Path.Combine(steamFolder, "steamapps", "libraryfolders.vdf"));
        return Regex.Matches(list, "\"path\"\\s+\"([^\"]+)\"").Select(m => Path.Combine(m.Groups[1].Value.Replace(@"\\", @"\"), "steamapps"))
            .Where(apps => File.Exists(Path.Combine(apps, $"appmanifest_{AppId}.acf"))).Select(apps => Path.Combine(apps, "common", GameFolder)).FirstOrDefault(Directory.Exists);
    }

    internal static IEnumerable<((IconKind, string) Key, IconPixels Pixels)> Read(string gameFolder)
    {
        var bundles = Path.Combine(gameFolder, "Go Next_Data", "StreamingAssets", "aa", "StandaloneWindows64");
        return ReadBundle(bundles, "items_assets_all_*.bundle", _ => IconKind.Item)
            .Concat(ReadBundle(bundles, "passives_assets_all_*.bundle", _ => IconKind.Passive))
            .Concat(ReadBundle(bundles, "astronomy_assets_all_*.bundle", _ => IconKind.Stat))
            .Concat(ReadBundle(bundles, "recapicons_assets_all_*.bundle", _ => IconKind.Stat))
            .Concat(ReadBundle(bundles, "defaultlocalgroup_assets_all_*.bundle", path => path.Contains("/reward/") ? IconKind.Stat : path == "" ? IconKind.Weapon : null));
    }

    /// <param name="kindOf">Takes the path that the game loads a picture by, or empty if a prefab holds it, as with weapons.</param>
    private static IEnumerable<((IconKind, string), IconPixels)> ReadBundle(string folder, string pattern, Func<string, IconKind?> kindOf)
    {
        if (Directory.EnumerateFiles(folder, pattern).FirstOrDefault() is not { } path) yield break;
        var manager = new AssetsManager();
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var assets = manager.LoadAssetsFileFromBundle(manager.LoadBundleFile(file, path), 0);
            var paths = new Dictionary<long, string>();
            foreach (var info in assets.file.GetAssetsOfType(AssetClassID.AssetBundle))
                foreach (var entry in manager.GetBaseField(assets, info)["m_Container.Array"].Children)
                    paths.TryAdd(entry["second"]["asset"]["m_PathID"].AsLong, entry["first"].AsString);
            foreach (var info in assets.file.GetAssetsOfType(AssetClassID.Texture2D))
            {
                var location = paths.GetValueOrDefault(info.PathId, "");
                if (location.Contains(Ingredients) || kindOf(location) is not { } kind) continue;
                var texture = TextureFile.ReadTextureFile(manager.GetBaseField(assets, info));
                if (texture.m_Width != texture.m_Height || texture.m_Width is < 16 or > LargestIcon) continue;
                // Icons without a path are uncompressed. The rest there are surfaces of 3D models.
                if (kind == IconKind.Weapon && ((TextureFormat)texture.m_TextureFormat != TextureFormat.RGBA32 || texture.m_Width > 64)) continue;
                if (Decode(texture, assets) is { } pixels) yield return ((kind, Normalize(texture.m_Name)), pixels);
            }
        }
        finally { manager.UnloadAll(); }
    }

    private static IconPixels? Decode(TextureFile texture, AssetsFileInstance assets)
    {
        var (width, height) = (texture.m_Width, texture.m_Height);
        var data = texture.FillPictureData(assets);
        if (data is null) return null;
        if ((TextureFormat)texture.m_TextureFormat != TextureFormat.RGBA32)
        {
            // Comes back as blue, green, red, alpha.
            if (texture.DecodeTextureRaw(data) is not { } decoded || decoded.Length < width * height * 4) return null;
            data = decoded;
            for (var i = 0; i < width * height * 4; i += 4) (data[i], data[i + 2]) = (data[i + 2], data[i]);
        }
        var stride = width * 4;
        if (data.Length < stride * height) return null;
        // Unity stores the bottom row first.
        var rgba = new byte[stride * height];
        for (var y = 0; y < height; y++) Array.Copy(data, (height - 1 - y) * stride, rgba, y * stride, stride);
        return new IconPixels(width, height, rgba);
    }

    internal static Bitmap? ToBitmap(IconPixels icon)
    {
        var pixels = GCHandle.Alloc(icon.Rgba, GCHandleType.Pinned);
        try
        {
            var bitmap = new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Unpremul, pixels.AddrOfPinnedObject(), new PixelSize(icon.Width, icon.Height), new Vector(96, 96), icon.Width * 4);
            if (icon.Width <= StatSize) return bitmap;
            using (bitmap) return bitmap.CreateScaledBitmap(new PixelSize(StatSize, StatSize), BitmapInterpolationMode.HighQuality);
        }
        finally { pixels.Free(); }
    }

    internal static string Normalize(string name) => string.Concat(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant));
}
