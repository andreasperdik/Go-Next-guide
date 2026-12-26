using GoNextAdvisor.Core.Advice;

namespace GoNextAdvisor.App.Tests;

public sealed class IconTests
{
    /// <summary>Runs only with GONEXT_FOLDER set to an installed game, because its files must never be in the repository.</summary>
    [Fact]
    public void Every_item_and_weapon_has_its_own_icon_in_the_installed_game()
    {
        if (Environment.GetEnvironmentVariable("GONEXT_FOLDER") is not { Length: > 0 } folder) return;
        var known = Knowledge.Load();
        var icons = GameIcons.Read(folder).ToList();
        var keys = icons.Select(i => i.Key).ToHashSet();
        Assert.All(known.Items.Values, t => Assert.Contains((IconKind.Item, GameIcons.Normalize(t.Name)), keys));
        Assert.All(known.Weapons.Values, t => Assert.Contains((IconKind.Weapon, GameIcons.Normalize(t.Name)), keys));
        // A weapon and its variant must never share a picture.
        var pictures = icons.Where(i => i.Key.Item1 == IconKind.Weapon).ToLookup(i => i.Key.Item2, i => Convert.ToHexString(i.Pixels.Rgba));
        foreach (var variant in known.Weapons.Values.Where(w => w.VariantOf is not null))
            Assert.NotEqual(pictures[GameIcons.Normalize(known.Weapons[variant.VariantOf!].Name)].First(), pictures[GameIcons.Normalize(variant.Name)].First());
        // The crafting ingredient called Mushroom is not the weapon.
        Assert.Single(pictures["mushroom"]);
        Assert.Contains((IconKind.Stat, "critdamage"), keys);
        Assert.Equal(9, icons.Count(i => i.Key.Item1 == IconKind.Stat && known.Unlocks.Astronomy.Any(a => GameIcons.FileOf(a.Name) == i.Key.Item2)));
    }

    [Fact]
    public void The_game_is_found_in_any_steam_library()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var other = Path.Combine(folder, "Other drive");
            Directory.CreateDirectory(Path.Combine(folder, "steamapps"));
            File.WriteAllText(Path.Combine(folder, "steamapps", "libraryfolders.vdf"), $"\"path\"\t\t\"{folder.Replace(@"\", @"\\")}\"\n\"path\"\t\t\"{other.Replace(@"\", @"\\")}\"");
            Assert.Null(GameIcons.FindGameIn(folder));
            var game = Directory.CreateDirectory(Path.Combine(other, "steamapps", "common", "Go Next!")).FullName;
            File.WriteAllText(Path.Combine(other, "steamapps", "appmanifest_5064170.acf"), "");
            Assert.Equal(game, GameIcons.FindGameIn(folder));
        }
        finally { Directory.Delete(folder, true); }
    }
}
