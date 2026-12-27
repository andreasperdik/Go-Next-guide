using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

/// <summary>
/// Needs an installed game: set GONEXT_FOLDER to its folder. The game's files are not in this
/// repository, so without it there is nothing to check and the test passes.
/// </summary>
public class GameFilesTests
{
    [Fact]
    public void Installed_game_has_everything_the_reader_needs()
    {
        var folder = Environment.GetEnvironmentVariable("GONEXT_FOLDER");
        if (folder is null) return;
        var layout = LayoutExtractor.Extract(folder);
        Assert.Empty(layout.Missing);
        Assert.Equal(0xB8, layout.StaticFieldsOffset);
        Assert.Equal("Shotgun", layout.WeaponTypes[21]);
        Assert.Equal(49, layout.WeaponTypes.Count);
        // The phone booth's costs are numbers in this list.
        Assert.Equal(["Iron", "Diamond", "Tesserite", "Stardust"], new[] { 4, 21, 82, 29 }.Select(n => layout.Names["ResourceType"][n]));
        // Every passive that a completed item can carry has a worth.
        var passives = layout.Names["ArmorPassiveId"].Values.ToList();
        Assert.True(passives.Count > 45);
        Assert.DoesNotContain(passives, p => Passives.Of(p, new DamageModel(null)) is null);
        Assert.True(layout.Classes["PlayerStats"].Fields["Instance"].IsStatic);
        Assert.Equal(104, layout.Classes["PlayerStats"].Fields["damageMult"].Offset);
    }

    [Fact]
    public void Damaged_files_are_refused() =>
        Assert.Throws<InvalidDataException>(() => LayoutExtractor.Extract(new byte[4096], new byte[4096]));
}
