using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

/// <summary>What to take from altars, vaults, shops and chests.</summary>
public class ChoiceTests
{
    private static readonly Knowledge Known = Knowledge.Load();
    private readonly Advisor _advisor = new(Known, new SynergyEngine(Known));

    private static readonly HeldWeapon Shotgun = new(1, "Shotgun", "Shotgun", 5, 50, 0, 0.05, 0, 1, 0);

    private static Snapshot Run(int gold = 1000, params string[] items) => AdviceTests.Run(items, null, Shotgun) with { Gold = gold };

    // The game writes a blessing's bonuses where other cards have their name.
    private static Offer Altar(params string[] blessings) => new(blessings.Select((b, i) =>
        new OfferedCard(b.Replace("\n", ", "), b, 0, CardKind.Stat, new Dictionary<string, double>()) { Position = i + 1 }).ToList(), 0, 0) { Kind = ChoiceKind.Altar };

    private static OfferedCard Item(string name, int position, int? price = null, bool atLimit = false) =>
        new(name, Known.Items[name].Description, Known.Items[name].Tier, CardKind.Item, new Dictionary<string, double>()) { Position = position, Price = price, AtLimit = atLimit };

    private static Offer Shop(ChoiceKind kind, params OfferedCard[] items) => new(items, 0, 0) { Kind = kind };

    [Fact]
    public void An_altar_pick_comes_from_the_bonuses_and_not_from_rarity()
    {
        var advice = _advisor.Advise(Altar("+9% Range\n+8% Projectile Speed", "+12% Damage\n+9% Attack Speed", "+10% Gold Gain\n+10% Pickup Range"), Run());
        Assert.Equal("Take 2: +12% Damage, +9% Attack Speed", advice.Headline);
        Assert.False(advice.IsGuess);
        Assert.Contains("damage", advice.Picks[0].Reasons[0]);
    }

    [Fact]
    public void A_passive_counts_by_how_often_it_works_and_not_by_the_number_on_its_card()
    {
        OfferedCard Passive(string name, string text, int position) => new(name, text, 0, CardKind.Passive, new Dictionary<string, double>()) { Position = position };
        var advice = _advisor.Advise(new Offer([Passive("Payback", "Getting hit makes your next attack deal +100% damage.", 1), Passive("Pressure", "+3% damage per second without being hit, up to +60%.", 2)], 0, 0), Run());
        Assert.Equal("Take 2: Pressure", advice.Headline);
        Assert.Contains("On average", advice.Picks[0].Reasons[0]);
        // Half of the 100% on the card would be a lot more than this.
        Assert.True(advice.Picks[1].Score < 0.05);
        // Without a passive's effect in the list, its number still counts for half.
        Assert.Contains("counts for half", _advisor.Advise(new Offer([Passive("New One", "+20% damage", 1)], 0, 0), Run()).Picks[0].Basis);
    }

    [Fact]
    public void Every_bonus_that_a_blessing_can_have_is_known()
    {
        // The template list in the game's code, build 27672196.
        string[] percent = ["Damage", "Attack Speed", "Crit Chance", "Crit Damage", "Lifesteal", "Damage vs Elites", "Projectile Size", "Projectile Speed", "Knockback", "Range", "Armor", "Evasion",
            "Move Speed", "Dash Distance", "Pickup Range", "XP Gain", "Gold Gain", "Chest Drop", "Luck", "Powerup Chance", "Powerup Power", "Powerup Multiplier", "Difficulty"];
        string[] flat = ["Projectiles", "Max HP", "HP Regen", "Thorns", "Jump"];
        foreach (var text in percent.Select(n => $"+10% {n}").Concat(flat.Select(n => $"+1.5 {n}")))
        {
            Assert.Single(Advisor.BonusesIn(text, out var unknown));
            Assert.Empty(unknown);
        }
        Assert.Equal(0.1, Advisor.BonusesIn("+10% Damage vs Elites", out _)["elitedamage"], 6);
    }

    [Fact]
    public void A_bonus_without_a_value_is_named_and_makes_the_pick_a_guess()
    {
        var advice = _advisor.Advise(Altar("+12% Elite Spawn\n+12% Damage", "+9% Range\n+8% Knockback"), Run());
        Assert.StartsWith("Take 1", advice.Headline);
        Assert.True(advice.IsGuess);
        Assert.Contains(advice.Picks[0].Reasons, r => r.Contains("elite spawn"));
    }

    [Fact]
    public void Crit_blessings_gain_worth_with_the_crit_you_have()
    {
        var offer = Altar("+10% Crit Damage\n+9% Range", "+9% Attack Speed\n+9% Range");
        var low = AdviceTests.Run([], new() { ["critchance"] = 0 }, Shotgun);
        var high = AdviceTests.Run([], new() { ["critchance"] = 1 }, Shotgun);
        double Crit(Snapshot run) => _advisor.Advise(offer, run).Picks.Single(p => p.Position == 1).Score;
        Assert.True(Crit(high) > Crit(low));
    }

    [Fact]
    public void A_vault_and_a_shop_agree_on_the_same_items()
    {
        var run = Run(1000, "Goblin Glue");
        OfferedCard[] Stock(int? price) => [Item("Personal Space", 1, price), Item("Brittle", 2, price), Item("BIC Pen Springs", 3, price)];
        Assert.Equal("Take 2: Brittle", _advisor.Advise(Shop(ChoiceKind.Vault, Stock(0)), run).Headline);
        Assert.Equal("Buy 2: Brittle", _advisor.Advise(Shop(ChoiceKind.Merchant, Stock(100)), run).Headline);
    }

    [Fact]
    public void A_vault_with_nothing_useful_is_rerolled_but_still_names_one()
    {
        var offer = Shop(ChoiceKind.Vault, Item("Personal Space", 1, 0), Item("Plot Armor", 2, 0)) with { Rerolls = 2 };
        var advice = _advisor.Advise(offer, Run());
        Assert.True(advice.SuggestReroll);
        Assert.Contains("take", advice.Confidence);
        Assert.StartsWith("Take", _advisor.Advise(offer with { Rerolls = 0 }, Run()).Headline);
    }

    [Fact]
    public void A_shop_pick_is_one_you_can_pay()
    {
        var shop = Shop(ChoiceKind.Merchant, Item("Brittle", 1, 5000), Item("Rusty Spoon", 2, 300));
        var advice = _advisor.Advise(shop, Run(1000, "Goblin Glue"));
        Assert.Equal("Buy 2: Rusty Spoon", advice.Headline);
        Assert.True(advice.Picks.Single(p => p.Position == 1).TooExpensive);
    }

    [Fact]
    public void Without_enough_gold_the_shop_advice_names_what_to_save_for()
    {
        var advice = _advisor.Advise(Shop(ChoiceKind.Merchant, Item("Rusty Spoon", 1, 300), Item("Personal Space", 2, 200)), Run(100));
        Assert.Equal("Save up for 1: Rusty Spoon", advice.Headline);
        Assert.False(advice.TakeOne);
        Assert.Contains("200 more gold", advice.Confidence);
    }

    [Fact]
    public void Gold_is_kept_when_nothing_in_the_shop_helps()
    {
        var advice = _advisor.Advise(Shop(ChoiceKind.Merchant, Item("Personal Space", 1, 100), Item("Plot Armor", 2, 100)), Run());
        Assert.Equal("Buy nothing", advice.Headline);
        Assert.False(advice.TakeOne);
    }

    [Fact]
    public void An_item_at_the_games_limit_is_never_the_pick()
    {
        var advice = _advisor.Advise(Shop(ChoiceKind.Vault, Item("Rusty Spoon", 1, 0, atLimit: true), Item("Personal Space", 2, 0)), Run());
        Assert.Equal("Take 2: Personal Space", advice.Headline);
        Assert.Equal("Leave", _advisor.Advise(Shop(ChoiceKind.Vault, Item("Rusty Spoon", 1, 0, atLimit: true)), Run()).Headline);
    }

    [Fact]
    public void Effects_without_a_number_still_count_and_revives_are_not_judged_by_what_runs_held()
    {
        var advice = _advisor.Advise(Shop(ChoiceKind.Vault, Item("BIC Pen Springs", 1, 0), Item("Phoenix", 2, 0)), Run());
        Assert.Equal("Take 2: Phoenix", advice.Headline);
        Assert.True(advice.IsGuess);
        Assert.DoesNotContain(advice.Picks[0].Reasons, r => r.Contains("strong runs"));
    }

    [Fact]
    public void Halved_health_counts_against_doubled_damage()
    {
        var offer = Shop(ChoiceKind.Vault, Item("Terms and Conditions", 1, 0));
        double Score(Goal goal) { _advisor.Goal = goal; return _advisor.Advise(offer, Run()).Picks[0].Score; }
        Assert.True(Score(Goal.Survive) < Score(Goal.Balanced));
        Assert.True(Score(Goal.Balanced) < Score(Goal.Damage));
        Assert.Contains("halves", _advisor.Advise(offer, Run()).Picks[0].Reasons[0]);
    }

    [Fact]
    public void Terms_and_Conditions_stops_halving_health_after_six_copies()
    {
        var offer = Shop(ChoiceKind.Vault, Item("Terms and Conditions", 1, 0));
        var first = _advisor.Advise(offer, Run()).Picks[0];
        var seventh = _advisor.Advise(offer, Run() with { Items = [new HeldItem("Terms and Conditions", 7, 6)] }).Picks[0];
        Assert.DoesNotContain(seventh.Reasons, r => r.Contains("halves"));
        Assert.True(seventh.Score < first.Score);
    }

    [Fact]
    public void A_second_Refrigerator_does_not_add_its_damage_bonus_again()
    {
        double Score(int held) => _advisor.Advise(Shop(ChoiceKind.Vault, Item("Refrigerator", 1, 0)), Run() with { Items = held == 0 ? [] : [new HeldItem("Refrigerator", 3, held)] }).Picks[0].Score;
        Assert.True(Score(1) < Score(0));
    }

    [Fact]
    public void A_chest_gives_both_of_its_items()
    {
        var both = Shop(ChoiceKind.Chest, Item("Personal Space", 1), Item("Rusty Spoon", 2)) with { Banishes = 2 };
        Assert.Equal("Take both", _advisor.Advise(both, Run()).Headline);
        var one = Shop(ChoiceKind.Chest, Item("Personal Space", 1)) with { Banishes = 2 };
        Assert.Equal("Banish Personal Space", _advisor.Advise(one, Run()).Headline);
        Assert.Equal("Take Personal Space", _advisor.Advise(one with { Banishes = 0 }, Run()).Headline);
    }

    [Theory]
    [InlineData(ChoiceKind.Altar)]
    [InlineData(ChoiceKind.Vault)]
    [InlineData(ChoiceKind.Merchant)]
    public void One_choice_is_named_even_between_equals(ChoiceKind kind)
    {
        var offer = kind == ChoiceKind.Altar ? Altar("+12% Damage\n+9% Range", "+12% Damage\n+9% Range") : Shop(kind, Item("Rusty Spoon", 1, 10), Item("Rusty Spoon", 2, 10));
        var advice = _advisor.Advise(offer, Run());
        Assert.Contains(" 1: ", advice.Headline);
        Assert.True(advice.IsGuess);
    }

    private static Snapshot Verdicta(int level, int kills, int gold, int map = 1, double? minutes = null) => AdviceTests.Run([], null, Shotgun) with
        { Character = "Verdicta", Level = level, Kills = kills, Gold = gold, MapNumber = map, MapSeconds = minutes * 60, Health = 100, MaxHealth = 100 };

    [Fact]
    public void The_first_live_shop_is_judged_by_the_numbers_in_the_texts()
    {
        var shop = Shop(ChoiceKind.Merchant, Item("Last-Minute Essay", 1, 155), Item("Stockholm Syndrome", 2, 140), Item("Tax Return", 3, 175));
        var advice = _advisor.Advise(shop, Verdicta(1, 0, 18));
        Assert.Equal("Save up for 2: Stockholm Syndrome", advice.Headline);
        Assert.Contains("122 more gold", advice.Confidence);
        Assert.DoesNotContain(advice.Picks, p => p.Reasons.Any(r => r.Contains("no number")));
        Assert.Equal(3, advice.Picks.Select(p => Math.Round(p.Score, 3)).Distinct().Count());
    }

    [Fact]
    public void Items_that_grow_are_worth_less_when_little_is_left()
    {
        double Score(string item, Snapshot run) => _advisor.Advise(Shop(ChoiceKind.Vault, Item(item, 1, 0)), run).Picks[0].Score;
        foreach (var item in new[] { "Snowball", "Corsair", "Bootleg Excalibur", "Full Metal Jacket", "Wanderer's Boots", "Participation Trophy", "Glitched Cartridge", "Overforge", "Pocket Lint" })
            Assert.True(Score(item, Verdicta(1, 0, 0)) > Score(item, Verdicta(90, 11900, 0, 3)), item);
        // The essay counts the minutes that are already on the map's clock.
        Assert.True(Score("Last-Minute Essay", Verdicta(33, 2300, 0, 1, 12)) > Score("Last-Minute Essay", Verdicta(3, 40, 0, 1, 1)));
    }

    [Fact]
    public void Equals_are_decided_by_price()
    {
        var same = _advisor.Advise(Shop(ChoiceKind.Merchant, Item("Rusty Spoon", 1, 300), Item("Rusty Spoon", 2, 200)), Run(100_000));
        Assert.Equal("Buy 2: Rusty Spoon", same.Headline);
        Assert.True(same.IsGuess);
    }

    [Fact]
    public void An_unknown_effect_does_not_beat_healing_when_health_is_low()
    {
        var vault = Shop(ChoiceKind.Vault, Item("Participation Trophy", 1, 0), Item("Loaf of Bread", 2, 0), Item("BIC Pen Springs", 3, 0)) with { Rerolls = 3 };
        var advice = _advisor.Advise(vault, Verdicta(3, 40, 0) with { Health = 8, MaxHealth = 90 });
        Assert.Equal("Take 2: Loaf of Bread", advice.Headline);
    }

    [Fact]
    public void A_part_of_a_jump_waits_for_the_next_whole_one()
    {
        var altar = Altar("+8% Range\n+0.9 Jump", "+9% Crit Damage\n+9% Pickup Range", "+11% Damage vs Elites\n+9% Gold Gain");
        var advice = _advisor.Advise(altar, Verdicta(2, 30, 0));
        Assert.Equal("Take 3: +11% Damage vs Elites, +9% Gold Gain", advice.Headline);
        Assert.Contains("damage", advice.Picks[0].Reasons[0].Split(": ")[1]);
        Assert.Contains("growth", advice.Picks[0].Reasons[0].Split(": ")[1]);
        Assert.Contains(advice.Picks.Single(p => p.Position == 1).Reasons, r => r.Contains("next whole number"));
        // With 0.2 of a jump already held, the same blessing completes one.
        var close = AdviceTests.Run([], new() { ["jumps"] = 0.2 }, Shotgun);
        Assert.DoesNotContain(_advisor.Advise(altar, close).Picks.Single(p => p.Position == 1).Reasons, r => r.Contains("next whole number"));
    }

    [Fact]
    public void The_only_weapon_is_not_forged()
    {
        var card = new OfferedCard("Shotgun", "Level 5", 0, CardKind.HeldWeapon, new Dictionary<string, double>()) { Position = 1 };
        var anvil = new Offer([card], 0, 0) { Kind = ChoiceKind.Anvil };
        var alone = _advisor.Advise(anvil, Run());
        Assert.Equal("Don't forge yet", alone.Headline);
        Assert.False(alone.TakeOne);
        var two = AdviceTests.Run([], null, Shotgun, Shotgun with { Slot = 2, Type = "Whip", Name = "Whip" });
        Assert.StartsWith("Forge 1", _advisor.Advise(anvil, two).Headline);
    }

    [Fact]
    public void Every_item_with_its_own_value_exists_and_gives_a_finite_number()
    {
        var run = Verdicta(20, 1000, 0);
        var measured = Known.Items.Values.Where(i => Growth.Of(i.Name, run, new DamageModel(run)) is not null).ToList();
        Assert.Equal(37, measured.Count);
        foreach (var kills in new[] { 0, 500, 5000, 60_000, 500_000 })
            foreach (var item in measured)
            {
                var later = run with { Kills = kills, MapNumber = 2 };
                Assert.True(double.IsFinite(Growth.Of(item.Name, later, new DamageModel(later))!.Average.Total(Goal.Balanced)), item.Name);
            }
    }

    [Fact]
    public void The_length_of_your_own_runs_decides_how_much_is_still_to_come()
    {
        var start = Verdicta(1, 0, 0);
        Assert.Equal(30, new RunPace(start).End);
        Assert.Equal(30, new RunPace(start, [12, 45, 44, 41]).End);
        // Runs of a few seconds were started again on purpose.
        Assert.Equal(41, new RunPace(start, [0.1, 0.1, 1, 12, 25, 41, 44, 45]).End);
        // At 20 minutes, a run that ended after 12 says nothing any more.
        Assert.Equal(44, new RunPace(Verdicta(50, 5200, 0, 1, 20), [5, 6, 12, 25, 41, 44, 45, 50]).End);
        var corsair = Shop(ChoiceKind.Vault, Item("Corsair", 1, 0));
        double Score(params double[] minutes) { _advisor.RunMinutes = minutes; return _advisor.Advise(corsair, start).Picks[0].Score; }
        Assert.True(Score(45, 45, 45, 45, 45) > Score(12, 12, 12, 12, 12));
    }

    [Fact]
    public void Run_lengths_come_from_the_games_logs_without_changing_them()
    {
        var folder = Directory.CreateTempSubdirectory("runlogs").FullName;
        try
        {
            string Log(string written, string seconds)
            {
                var file = Path.Combine(folder, $"run_{written.Replace(':', '-').Replace(' ', '_')}Z_9kills.txt");
                File.WriteAllText(file, $"# Go Next run log\nwritten: {written} UTC\nkills: 9\ntimeSec: {seconds}\nlevel: 4\n");
                return file;
            }
            var first = Log("2026-12-26 19:00:00", "745.5");
            // These started before the runs that count, the second one 1 second before.
            Log("2026-12-24 19:03:51", "2504.23926");
            Log("2026-12-26 18:46:43", "600");
            File.WriteAllText(Path.Combine(folder, "run_broken.txt"), "timeSec: soon\n");
            File.WriteAllText(Path.Combine(folder, "run_undated.txt"), "timeSec: 600\n");
            var before = File.GetLastWriteTimeUtc(first);
            var logs = new RunLogs(folder);
            Assert.Equal([745.5 / 60], logs.ReadIfChanged()!);
            Assert.Null(logs.ReadIfChanged());
            // This one started in the very second.
            Log("2026-12-26 18:46:44", "600");
            Assert.Equal([10, 745.5 / 60], logs.ReadIfChanged()!.Order());
            Assert.Equal(before, File.GetLastWriteTimeUtc(first));
            Assert.Null(new RunLogs(folder + ".missing").ReadIfChanged());
        }
        finally { Directory.Delete(folder, true); }
    }

    private Advisor Following(string build) => new(Known, new SynergyEngine(Known)) { Target = Known.CharacterBuilds.First(b => b.Name == build) };

    [Fact]
    public void How_many_strong_runs_held_something_is_never_a_reason()
    {
        foreach (var advisor in Known.CharacterBuilds.Select(b => Following(b.Name)).Prepend(_advisor))
            foreach (var item in Known.Items.Keys)
                Assert.DoesNotContain(advisor.Advise(Shop(ChoiceKind.Vault, Item(item, 1, 0)), Run()).Picks[0].Reasons, r => r.Contains("strong run") || r.Contains("op players"));
    }

    [Fact]
    public void A_missing_part_of_the_chosen_build_comes_first()
    {
        var vault = Shop(ChoiceKind.Vault, Item("Stockholm Syndrome", 1, 0), Item("Hot Skull", 2, 0), Item("Wanderer's Boots", 3, 0));
        Assert.StartsWith("Take 3", _advisor.Advise(vault, Verdicta(5, 100, 0)).Headline);
        var advice = Following("Supreme Court").Advise(vault, Verdicta(5, 100, 0));
        Assert.Equal("Take 2: Hot Skull", advice.Headline);
        Assert.Equal(BuildRole.Part, advice.Picks[0].InBuild);
        Assert.Contains("Supreme Court, the build you chose", advice.Picks[0].Reasons[0]);
        Assert.False(advice.IsGuess);
    }

    [Fact]
    public void The_same_choices_give_another_pick_with_another_build()
    {
        var builds = Known.CharacterBuilds.Where(b => b.Items.Count > 1).Take(26).ToList();
        var compared = 0;
        foreach (var (one, two) in builds.Zip(builds.Skip(1)))
        {
            if (one.Items.Except(two.Items.Concat(two.Rare)).FirstOrDefault() is not { } first || two.Items.Except(one.Items.Concat(one.Rare)).FirstOrDefault() is not { } second) continue;
            // A part that needs another part first does nothing yet, so it doesn't have to win.
            if (new[] { first, second }.Any(n => Known.Items[n].Needs.Count > 0)) continue;
            var vault = Shop(ChoiceKind.Vault, Item(first, 1, 0), Item(second, 2, 0));
            Assert.Contains(first, Following(one.Name).Advise(vault, Run()).Headline);
            Assert.Contains(second, Following(two.Name).Advise(vault, Run()).Headline);
            compared++;
        }
        Assert.True(compared >= 10);
    }

    [Fact]
    public void A_pick_outside_the_chosen_build_says_so()
    {
        var advisor = Following("Supreme Court");
        var shop = Shop(ChoiceKind.Merchant, Item("Loaf of Bread", 1, 100), Item("Personal Space", 2, 100));
        var advice = advisor.Advise(shop, Run());
        Assert.StartsWith("Buy 1", advice.Headline);
        Assert.Contains("Supreme Court", advice.Confidence);
        Assert.Equal(BuildRole.Outside, advice.Picks[0].InBuild);
        Assert.DoesNotContain("Supreme Court", _advisor.Advise(shop, Run()).Confidence);
        Assert.Equal("Buy nothing", advisor.Advise(Shop(ChoiceKind.Merchant, Item("Personal Space", 1, 100)), Run()).Headline);
        // Skill Issue would take the kills that this build lives from.
        Assert.Contains("avoids it", advisor.Advise(Shop(ChoiceKind.Vault, Item("Skill Issue", 1, 0)), Run()).Picks[0].Reasons[0]);
    }

    [Fact]
    public void Low_health_still_comes_before_the_build()
    {
        var vault = Shop(ChoiceKind.Vault, Item("Energy Drink", 1, 0), Item("Loaf of Bread", 2, 0));
        var advisor = Following("Supreme Court");
        Assert.StartsWith("Take 1", advisor.Advise(vault, Verdicta(3, 40, 0)).Headline);
        Assert.StartsWith("Take 2", advisor.Advise(vault, Verdicta(3, 40, 0) with { Health = 8, MaxHealth = 90 }).Headline);
    }

    [Fact]
    public void A_nearly_affordable_part_is_worth_saving_for()
    {
        var shop = Shop(ChoiceKind.Merchant, Item("Rusty Spoon", 1, 100), Item("Corsair", 2, 280));
        var advisor = Following("Supreme Court");
        advisor.Target = advisor.Target! with { Items = ["Corsair"] };
        Assert.Equal("Save up for 2: Corsair", advisor.Advise(shop, Run(200)).Headline);
        Assert.StartsWith("Buy 1", advisor.Advise(shop, Run(120)).Headline);
        Assert.StartsWith("Buy 2", advisor.Advise(shop, Run(300)).Headline);
    }

    [Fact]
    public void Blessings_and_the_anvil_serve_the_chosen_build()
    {
        var altar = Altar("+12% Damage\n+9% Range", "+9% Armor\n+11% Evasion");
        var advice = Following("Supreme Court").Advise(altar, Verdicta(5, 100, 0));
        Assert.StartsWith("Take 1", advice.Headline);
        Assert.Contains(advice.Picks[0].Reasons, r => r.Contains("wants damage"));

        OfferedCard Held(string name, int position) => new(name, "Level 5", 0, CardKind.HeldWeapon, new Dictionary<string, double>()) { Position = position };
        var run = AdviceTests.Run([], null, Shotgun with { Damage = 120 }, new HeldWeapon(2, "JudgmentArrow", "Judgment Arrow", 5, 50, 0, 0.05, 0, 1, 0) { Damage = 100 });
        var anvil = new Offer([Held("Shotgun", 1), Held("Judgment Arrow", 2)], 0, 0) { Kind = ChoiceKind.Anvil };
        Assert.StartsWith("Forge 1", _advisor.Advise(anvil, run).Headline);
        // The build has Sword of Damocles, which is the other version of the same weapon.
        Assert.StartsWith("Forge 2", Following("Supreme Court").Advise(anvil, run).Headline);
    }
}
