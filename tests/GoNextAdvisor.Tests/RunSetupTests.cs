using System.Text.Json;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

public sealed class RunSetupTests
{
    private static readonly Knowledge Known = Knowledge.Load();
    private static readonly SynergyEngine Engine = new(Known);

    // An invented player who has everything and changed nothing.
    private static Collection Mine(params (string Key, string Value)[] changes)
    {
        var entries = new Dictionary<string, string>
        {
            ["unlocks.weapons"] = string.Join("|", Known.Weapons.Values.Where(w => w.VariantOf is null).Select(w => w.Name)), ["unlocks.items"] = string.Join("|", Known.Items.Keys),
            ["weapon.variants.owned"] = string.Join("|", Known.Weapons.Values.Where(w => w.VariantOf is not null).Select(w => w.Key.ToLowerInvariant())),
            ["astronomy.owned"] = "511", ["astronomy.active"] = "0", ["run.weaponSlots"] = "4",
        };
        foreach (var (key, value) in changes) entries[key] = value;
        return new(Known, SaveData.Parse(JsonSerializer.Serialize(new { version = 1, entries = entries.Select(e => new { k = e.Key, v = e.Value }) }))!);
    }

    private static RunSetup Setup(WrittenBuild build, Collection mine) => new RunSetupAdvisor(Known, Engine).Of(new BuildPlanner(Known, Engine) { Collection = mine }.ForPlayer(build), mine, Goal.Balanced);

    public static IEnumerable<object[]> Builds => Known.CharacterBuilds.Select(b => new object[] { b.Character, b.Name });

    [Theory, MemberData(nameof(Builds))]
    public void The_game_accepts_every_setup_and_it_keeps_what_the_build_needs(string character, string name)
    {
        var build = Known.CharacterBuilds.Single(b => b.Character == character && b.Name == name);
        var setup = Setup(build, Mine());
        var off = setup.Items.Where(s => !s.On).Select(s => s.Thing!).ToHashSet();
        Assert.All(Known.Items.Values.GroupBy(i => i.Tier), tier => Assert.True(tier.Count(i => !off.Contains(i)) >= Math.Min(tier.Count(), RunSetupAdvisor.ItemsOn(tier.Key)), $"tier {tier.Key}"));
        Assert.DoesNotContain(off, i => build.Items.Contains(i.Name) || build.Rare.Contains(i.Name));
        var healing = Known.Items.Values.Where(i => !off.Contains(i) && i.Gives.ContainsKey("heal")).ToList();
        // Only healing that works against the build may go, such as next to Rage.
        Assert.True(healing.Count >= 3 || setup.Items.Where(s => !s.On && s.Thing!.Gives.ContainsKey("heal")).All(s => !s.Why.StartsWith("Others of its rarity")), $"{healing.Count}: {string.Join("; ", setup.Items.Where(s => !s.On && s.Thing!.Gives.ContainsKey("heal")).Select(s => $"{s.Name}: {s.Why}"))}");
        var weaponsOff = setup.Weapons.Where(s => !s.On).Select(s => s.Thing!).ToList();
        Assert.True(Known.Weapons.Values.Count(w => w.VariantOf is null) - weaponsOff.Count >= RunSetupAdvisor.WeaponsOn);
        Assert.DoesNotContain(weaponsOff, w => build.Weapons.Any(n => Known.Weapons.Values.Single(x => x.Name == n).SameSlotAs(w)));
        Assert.All(setup.Items.Concat(setup.Weapons).Concat(setup.Astronomy).Concat(setup.Equip), s => Assert.NotEqual("", s.Why));
    }

    [Fact]
    public void Doing_what_it_says_leaves_nothing_to_do()
    {
        var build = Known.CharacterBuilds.First(b => b.Character == "Verdicta");
        var setup = Setup(build, Mine());
        var bits = setup.Astronomy.Where(s => s.On).Sum(s => 1 << Known.Unlocks.Astronomy.ToList().FindIndex(a => a.Name == s.Name));
        var after = Setup(build, Mine(("filter.itemsOff", string.Join("|", setup.Items.Where(s => !s.On).Select(s => s.Name))), ("filter.weaponsOff", string.Join("|", setup.Weapons.Where(s => !s.On).Select(s => s.Name))),
            ("weapon.variants.active", string.Join("|", setup.Equip.Where(s => s.On).Select(s => s.Thing!.Key.ToLowerInvariant()))), ("astronomy.active", $"{bits}"), ("run.weaponSlots", $"{setup.WeaponSlots ?? 4}")));
        Assert.True(after.Done, string.Join(", ", after.Items.Concat(after.Weapons).Concat(after.Equip).Concat(after.Astronomy).Select(s => s.Name)));
    }

    [Fact]
    public void Variants_and_parts_that_are_off_are_set_right()
    {
        var build = Known.CharacterBuilds.First(b => b.Character == "Verdicta") with { Weapons = ["Judgment Arrow", "Pulse Aura"] };
        var setup = Setup(build, Mine(("weapon.variants.active", "swordofdamocles"), ("filter.itemsOff", build.Items[0]), ("filter.weaponsOff", "Aura")));
        Assert.Contains(setup.Equip, s => s is { Name: "Pulse Aura", On: true });
        Assert.Contains(setup.Equip, s => s is { Name: "Sword of Damocles", On: false });
        Assert.Contains(setup.Items, s => s.Name == build.Items[0] && s.On);
        Assert.Contains(setup.Weapons, s => s is { Name: "Aura", On: true });
        Assert.Equal(2, setup.WeaponSlots);
    }

    [Fact]
    public void A_weapon_that_only_comes_with_the_character_is_not_one_of_the_eight()
    {
        var all = Known.Weapons.Values.Where(w => w.VariantOf is null).Select(w => w.Name).ToList();
        foreach (var build in Known.CharacterBuilds)
        {
            var signature = Known.Weapons[Known.Characters[build.Character].StartWeaponType];
            var original = signature.VariantOf is { } key ? Known.Weapons[key].Name : signature.Name;
            foreach (var mine in new[] { Mine(("unlocks.weapons", string.Join("|", all.Where(n => n != original)))), Mine(("filter.weaponsOff", original)) })
            {
                // A weapon that everybody starts with is always on the list.
                if (Known.Unlocks.StarterWeapons.Contains(original) && !mine.Save.WeaponsOff.Contains(original)) continue;
                var changes = Setup(build, mine).Weapons;
                var on = all.Where(n => n != original).Count(n => !changes.Any(s => !s.On && s.Name == n));
                Assert.True(on >= RunSetupAdvisor.WeaponsOn, $"{build.Name}: {on}");
            }
        }
    }

    [Fact]
    public void Weapons_outside_the_build_are_never_switched_on_while_enough_are_on()
    {
        var build = Known.CharacterBuilds.First(b => b.Name == "Supreme Court");
        var parts = build.Weapons.Select(n => Known.Weapons.Values.Single(w => w.Name == n)).ToList();
        var others = Known.Weapons.Values.Where(w => w.VariantOf is null && !parts.Any(w.SameSlotAs)).Select(w => w.Name).ToList();
        foreach (var skip in new[] { 0, 5, 10 })
        {
            var on = others.Skip(skip).Take(9).ToList();
            var changes = Setup(build, Mine(("filter.weaponsOff", string.Join("|", others.Except(on))))).Weapons;
            Assert.DoesNotContain(changes, s => s.On);
            Assert.All(changes, s => Assert.Contains(s.Name, on));
        }
    }

    [Fact]
    public void A_switch_names_the_variant_that_the_player_has_equipped()
    {
        var build = Known.CharacterBuilds.First(b => b.Name == "Supreme Court");
        var others = Known.Weapons.Values.Where(w => w.VariantOf is not null && !build.Weapons.Any(n => Known.Weapons.Values.Single(x => x.Name == n).SameSlotAs(w))).ToList();
        var changes = Setup(build, Mine(("weapon.variants.active", string.Join("|", others.Select(w => w.Key.ToLowerInvariant()))))).Weapons.Where(s => !s.On).ToList();
        Assert.Contains(changes, s => s.Worn is not null);
        Assert.All(changes, s => Assert.Equal(others.FirstOrDefault(w => w.VariantOf == s.Thing!.Key)?.Name, s.Worn));
    }

    [Fact]
    public void Words_for_a_locked_part_go_with_it_and_a_locked_key_part_is_told()
    {
        var build = Known.CharacterBuilds.First(b => b.Name == "Supreme Court") with
        {
            Idea = "Mark monsters until giant swords fall. Any small hit executes what is left.", Key = ["Sword of Damocles"],
            Words = new Dictionary<string, IReadOnlyList<string>> { ["Sword of Damocles"] = ["sword", "mark"] },
        };
        var locked = new BuildPlanner(Known, Engine) { Collection = Mine(("weapon.variants.owned", "")) };
        Assert.Equal("Any small hit executes what is left.", locked.ForPlayer(build).Idea);
        Assert.Equal("Sword of Damocles", Assert.Single(locked.LockedKeys(build)).Name);
        Assert.Equal("Verdicta", locked.Meanwhile(build)!.Character);
        Assert.NotEqual(build.Name, locked.Meanwhile(build)!.Name);
        var open = new BuildPlanner(Known, Engine) { Collection = Mine() };
        Assert.Empty(open.LockedKeys(build));
        Assert.Equal(build.Idea, open.ForPlayer(build).Idea);
    }

    [Theory, MemberData(nameof(Builds))]
    public void Every_locked_part_leaves_a_build_that_makes_sense(string character, string name)
    {
        var build = Known.CharacterBuilds.Single(b => b.Character == character && b.Name == name);
        Assert.All((build.Key ?? []).Concat(build.Words?.Keys ?? []), p => Assert.Contains(p, build.Weapons.Concat(build.Items).Concat(build.Rare)));
        var start = Known.Characters[character].StartWeaponType;
        foreach (var part in build.Weapons.Concat(build.Items).Concat(build.Rare).Except(build.Key ?? []).Except(Known.Unlocks.StarterItems).Except(Known.Unlocks.StarterWeapons))
        {
            var weapon = Known.Weapons.Values.FirstOrDefault(w => w.Name == part);
            if (weapon?.Key == start) continue;
            var mine = weapon is null ? Mine(("unlocks.items", string.Join("|", Known.Items.Keys.Where(n => n != part))))
                : weapon.VariantOf is null ? Mine(("unlocks.weapons", string.Join("|", Known.Weapons.Values.Where(w => w.VariantOf is null && w != weapon).Select(w => w.Name))))
                : Mine(("weapon.variants.owned", string.Join("|", Known.Weapons.Values.Where(w => w.VariantOf is not null && w != weapon).Select(w => w.Key.ToLowerInvariant()))));
            var own = new BuildPlanner(Known, Engine) { Collection = mine }.ForPlayer(build);
            Assert.True(own.Idea != "" && own.Steps.Count >= 2 && own.Play != "" && own.Weak != "", $"Without {part}");
        }
    }

    [Fact]
    public void A_build_without_its_key_part_still_says_how_to_play_it()
    {
        // Nothing unlocked but what everybody starts with.
        var planner = new BuildPlanner(Known, Engine) { Collection = Mine(("unlocks.weapons", ""), ("unlocks.items", ""), ("weapon.variants.owned", "")) };
        Assert.All(Known.CharacterBuilds.Where(b => planner.LockedKeys(b).Count > 0).Select(planner.ForPlayer), b => Assert.True(b.Idea != "" && b.Play != "" && b.Weak != "", b.Name));
    }

    [Fact]
    public void A_locked_Curse_leaves_cursed_alone()
    {
        var build = Known.CharacterBuilds.First(b => b.Items.Contains("Curse")) with { Idea = "Open cursed chests. Curse them all." };
        var mine = Mine(("unlocks.items", string.Join("|", Known.Items.Keys.Where(n => n != "Curse"))));
        Assert.Equal("Open cursed chests.", new BuildPlanner(Known, Engine) { Collection = mine }.ForPlayer(build).Idea);
    }

    [Fact]
    public void A_locked_part_is_gone_from_every_text()
    {
        var build = Known.CharacterBuilds.First(b => b.Character == "Verdicta") with { Weapons = ["Sword of Damocles", "Whip"], Play = "Before the run, equip Sword of Damocles in place of Judgment Arrow. Keep your distance." };
        var mine = new BuildPlanner(Known, Engine) { Collection = Mine(("weapon.variants.owned", "")) }.ForPlayer(build);
        Assert.Equal("Judgment Arrow", mine.Weapons[0]);
        Assert.Equal("Keep your distance.", mine.Play);
        Assert.DoesNotContain("Damocles", string.Join(" ", [mine.Idea, mine.Play, mine.Weak, mine.Check, .. mine.Steps, .. mine.Why!.Values]));
    }
}
