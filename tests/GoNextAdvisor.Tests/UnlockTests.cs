using System.Text.Json;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

public sealed class UnlockTests
{
    private static readonly Knowledge Known = Knowledge.Load();

    // An invented player. A real progress file must never be put in this repository.
    private static string Json(params (string Key, string Value)[] changes)
    {
        var entries = new Dictionary<string, string>
        {
            ["unlocks.weapons"] = "Black Hole|Aura|Drill", ["unlocks.items"] = "Lucky Penny|Brittle|Rage", ["weapon.variants.owned"] = "pulseaura|circularsaw", ["maps.visited"] = "Medieval Fortress",
            ["unlocks.superbosses"] = "Synthcity", ["unlocks.stat.props"] = "250", ["unlocks.stat.souls"] = "12000", ["filter.weaponsOff"] = "Whip", ["filter.itemsOff"] = "Rage",
            ["astronomy.owned"] = "4", ["run.weaponSlots"] = "4",
            ["tree.layout.v1"] = "#2\nMedieval Fortress\ti|Lucky Penny\ti|Snowball\nTesseract\tw|Chainsaw\ti|Smite",
        };
        foreach (var (key, value) in changes) entries[key] = value;
        return JsonSerializer.Serialize(new { version = 1, seal = "x", entries = entries.Select(e => new { k = e.Key, v = e.Value }) });
    }

    private static Collection Mine(params (string Key, string Value)[] changes) => new(Known, SaveData.Parse(Json(changes))!);
    private static Thing Weapon(string name) => Known.Weapons.Values.Single(w => w.Name == name);

    [Fact]
    public void The_best_run_is_no_head_start_for_a_goal_within_one_run()
    {
        var tip = new UnlockAdvisor(Known).Rank(Mine(("unlocks.stat.forgelevelsrun", "30")), null).Single(t => t.Name == "Giggles");
        Assert.Contains("Your best run has 30 of 40", tip.How);
        Assert.DoesNotContain(tip.Why, w => w.Contains("of the way there"));
    }

    [Fact]
    public void Knows_what_is_unlocked()
    {
        var mine = Mine();
        Assert.All(new[] { "Lucky Penny", "Energy Drink" }, i => Assert.True(mine.Has(Known.Items[i])));
        Assert.False(mine.Has(Known.Items["Smite"]));
        Assert.All(new[] { "Drill", "Whip", "Pulse Aura" }, w => Assert.True(mine.Has(Weapon(w))));
        // The original is locked, and so is the weapon that comes with a locked character.
        Assert.All(new[] { "Circular Saw", "Chainsaw", "Dragon Egg", "Judgment Arrow" }, w => Assert.False(mine.Has(Weapon(w))));
        Assert.True(mine.Has(Weapon("Judgment Arrow"), Known.Characters["Verdicta"]));
        Assert.False(mine.Has(Weapon("Judgment Arrow"), Known.Characters["Zeus"]));
        Assert.All(new[] { "Agent Bald", "Cynja", "Verdicta" }, c => Assert.True(mine.CanPlay(c)));
        Assert.Equal(0.5, mine.Progress("Professor Mole"));
        Assert.True(mine.HasAstronomy(2));
        Assert.False(mine.HasAstronomy(7));
        Assert.True(mine.IsOff(Weapon("Lasso")));
        Assert.True(mine.CanAppear(Weapon("Whip"), Known.Characters["Freaky Panda"]));
        Assert.False(mine.CanAppear(Weapon("Whip"), Known.Characters["Zeus"]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"version\":1,\"entries\":[{\"k\":\"unlo")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[]}")]
    public void Refuses_a_broken_or_unknown_file(string json) => Assert.Null(SaveData.Parse(json));

    [Fact]
    public void Reads_the_file_only_when_it_changed_and_never_writes()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, Json());
            File.SetAttributes(path, FileAttributes.ReadOnly);
            var file = new SaveFile(path);
            Assert.NotNull(file.ReadIfChanged());
            Assert.Null(file.ReadIfChanged());
            File.SetAttributes(path, FileAttributes.Normal);
            File.WriteAllText(path, "{");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            Assert.Null(file.ReadIfChanged());
            File.WriteAllText(path, Json());
            Assert.NotNull(file.ReadIfChanged());
            Assert.Null(new SaveFile(path + ".missing").ReadIfChanged());
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); }
    }

    [Fact]
    public void Builds_use_only_what_can_come_up()
    {
        var mine = Mine(("unlocks.items", string.Join("|", Known.Items.Values.Where(i => i.Tier < 3).Select(i => i.Name))));
        var planner = new BuildPlanner(Known, new SynergyEngine(Known)) { Collection = mine };
        var plans = Enumerable.Range(0, 4).SelectMany(seed => planner.Invent([], 3, true, new Random(seed))).ToList();
        Assert.NotEmpty(plans);
        Assert.All(plans, p => Assert.True(mine.CanPlay(p.Character.Name)));
        Assert.All(plans, p => Assert.All(p.Weapons.Concat(p.Items).Concat(p.Rare), t => Assert.True(mine.CanAppear(t, p.Character), $"{p.Character.Name}: {t.Name}")));
    }

    [Fact]
    public void Written_builds_are_adapted()
    {
        var planner = new BuildPlanner(Known, new SynergyEngine(Known));
        foreach (var build in Known.CharacterBuilds)
        {
            var character = Known.Characters[build.Character];
            var parts = build.Weapons.Select(Weapon).Concat(build.Items.Select(i => Known.Items[i])).ToList();
            planner.Collection = null;
            Assert.Same(parts, planner.Adapt(character, parts).Parts);
            planner.Collection = Mine();
            var (mine, swaps) = planner.Adapt(character, parts);
            Assert.All(mine, p => Assert.True(planner.Collection.Has(p, character)));
            Assert.All(mine, p => Assert.Single(mine, p.SameSlotAs));
            Assert.Equal(parts.Count, mine.Count + swaps.Count(s => s.Instead is null));
        }
        var verdicta = planner.Adapt(Known.Characters["Verdicta"], [Weapon("Sword of Damocles")]);
        Assert.Equal("Judgment Arrow", verdicta.Parts.Single().Name);
    }

    [Fact]
    public void Ranks_what_to_unlock()
    {
        var advisor = new UnlockAdvisor(Known);
        var mine = Mine();
        var tips = advisor.Rank(mine);
        Assert.DoesNotContain(tips, t => t.Thing is { } thing && mine.Has(thing));
        Assert.Equal("Planetary Alignment", tips.First(t => t.Kind == UnlockKind.Astronomy).Name);
        // A part of the build that the player chose comes before everything else.
        var verdicta = Known.CharacterBuilds.First(b => b.Character == "Verdicta") with { Items = ["Smite"], Weapons = ["Sword of Damocles"], Rare = [] };
        var chosen = advisor.Rank(mine, new Dictionary<string, WrittenBuild> { ["Verdicta"] = verdicta });
        Assert.Equal(["Smite", "Sword of Damocles"], chosen.Take(2).Select(t => t.Name).Order());
        Assert.StartsWith("It is part of", chosen[0].Why[0]);
        Assert.DoesNotContain(tips.Concat(chosen).SelectMany(t => t.Why), w => w.Contains("strong run"));
        Assert.Contains("Circular Saw", tips.Single(t => t.Name == "Chainsaw").Why[0]);
        var smite = tips.Single(t => t.Name == "Smite");
        Assert.Equal("UPGRADE TREE > Tesseract branch", smite.Where);
        Assert.Contains("Reach that map first", smite.How);
        Assert.Contains("Buy Chainsaw before it. Together they cost", smite.How);
        // Snowball comes right after something the player has, on a map that was visited.
        var snowball = tips.Single(t => t is { Name: "Snowball", Kind: UnlockKind.Item });
        Assert.Equal("UPGRADE TREE > Medieval Fortress branch", snowball.Where);
        Assert.StartsWith("You can buy it next on that branch. It costs 11,000 dark matter", snowball.How);
        // An entry that no branch lists gets no invented place.
        Assert.Contains("doesn't say which branch", tips.First(t => t.Kind == UnlockKind.Item && t.Name is not ("Smite" or "Snowball")).Where);
        Assert.StartsWith("UNLOCKS > WEAPONS > ", tips.First(t => t.Kind == UnlockKind.Variant).Where);
        Assert.Equal("Coliseum Ruins, the superboss", tips.Single(t => t.Name == "Cluckson").Where);
        Assert.Equal("UNLOCKS > ASTRONOMY", tips.First(t => t.Kind == UnlockKind.Astronomy).Where);
        Assert.All(tips, t => Assert.NotEmpty(t.Where));
        Assert.Contains("250 of 500", tips.Single(t => t.Name == "Professor Mole").How);
    }

    [Fact]
    public void Rules_name_things_that_exist()
    {
        var rules = Known.Unlocks;
        var weapons = Known.Weapons.Values.Select(w => w.Name).ToHashSet();
        Assert.All(rules.StarterWeapons.Concat(rules.WeaponsWithCharacter.Keys), w => Assert.Contains(w, weapons));
        Assert.All(rules.StarterItems, i => Assert.Contains(i, Known.Items.Keys));
        Assert.Equal(22, rules.Characters.Count);
        Assert.All(rules.Characters, c => Assert.Contains(c.Name, Known.Characters.Keys));
        Assert.All(rules.Characters, c => Assert.Single(new object?[] { c.Superboss, c.Stat, c.Key }, v => v is not null));
        Assert.All(Known.Top!.Overall.Astronomy!, a => Assert.Contains(a.Name, rules.Astronomy.Select(r => r.Name)));
    }
}
