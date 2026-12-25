using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

public class AdviceTests
{
    private static readonly Knowledge Known = Knowledge.Load();
    private static readonly SynergyEngine Engine = new(Known);
    private readonly Advisor _advisor = new(Known, Engine);

    private static Thing Thing(string name) => Known.Items.GetValueOrDefault(name) ?? Known.Weapons[name];
    private static List<Thing> Things(params string[] names) => names.Select(Thing).ToList();

    internal static Snapshot Run(string[] items, Dictionary<string, double>? stats = null, params HeldWeapon[] weapons)
    {
        var all = Stats.All.ToDictionary(s => s.Key, s => s.Field.EndsWith("Mult") ? 1.0 : 0.0);
        foreach (var (key, value) in stats ?? []) all[key] = value;
        return new Snapshot(1, 1, 0, "Verdicta", 5, 0, 100, 100, all, weapons,
            items.GroupBy(i => i).Select(g => new HeldItem(g.Key, Thing(g.Key).Tier, g.Count())).ToList(), null, null);
    }

    [Fact]
    public void Every_item_and_weapon_is_in_the_map()
    {
        Assert.Equal(138, Known.Items.Count);
        Assert.Equal([17, 22, 43, 22, 13, 7, 4, 4, 4, 2], Known.Items.Values.GroupBy(i => i.Tier).OrderBy(g => g.Key).Select(g => g.Count()));
        // Only items with no effect on others may be blank.
        var blank = Known.All.Where(t => t.Kind != ThingKind.Character && t.Gives.Keys.Count(g => !g.StartsWith(Knowledge.WeaponTag)) + t.MaybeGives.Count + t.Needs.Count + t.Uses.Count + t.Spreads.Count + t.Stats.Count + t.Conditional.Count == 0);
        Assert.Equal(["Mood Ring", "Over-Tailored"], blank.Select(t => t.Name).Order());
    }

    // The handoff's starter rules. The engine has to find them from the effects alone.
    [Theory]
    [InlineData(1, "Goblin Glue,Banana Peel Halo,Refrigerator,Ice Cube Tray,Lava Lamp", "Brittle")]
    [InlineData(2, "Goblin Glue", "Ice Cube Tray")]
    [InlineData(3, "Ignition,Overclocked GPU,Spicy Sneakers", "Hot Take")]
    [InlineData(4, "Granny's Glasses", "Hot Take")]
    [InlineData(5, "Spike Protein,Hex Shades,Ignition", "Double It and Give It to the Next")]
    [InlineData(6, "Spike Protein,Ignition,Curse,Goblin Glue,Sticky Note", "Group Chat")]
    [InlineData(7, "Spike Protein,Ignition,Curse", "Wizard's Discount Wand")]
    [InlineData(8, "Pre-Workout (Expired),Participation Trophy,Snowball", "Resting Bitch Face")]
    [InlineData(9, "Resting Bitch Face", "Personal Space,Porcupine Panic")]
    [InlineData(11, "Cargo Shorts,Ghost Pepper", "Speeding Ticket,Hyperdrive")]
    [InlineData(12, "Day-One DLC: The Dash", "Edge of the Mirror,Spicy Sneakers")]
    [InlineData(13, "Shockwave", "Bowling Ball,Pigeon Trauma")]
    [InlineData(15, "DragonEgg,GoblinCatapult,PhantomBlades", "Scepter of Annihilation,Walking Bait")]
    [InlineData(16, "Lucky Penny", "Guardian Angel,Skeleton Key")]
    public void Finds_the_starter_rules(int rule, string givers, string users)
    {
        foreach (var from in givers.Split(','))
            foreach (var to in users.Split(','))
                Assert.True(Engine.Links(Thing(from), Thing(to)).Any(l => l.Sure), $"rule {rule}: {from} -> {to}");
    }

    [Fact]
    public void Rule_10_armor_from_cards_feeds_Plot_Armor()
    {
        var build = _advisor.BuildOf(Run([], new() { ["armor"] = 0.4 }));
        Assert.Empty(Engine.MissingNeeds(Thing("Plot Armor"), build));
        Assert.NotEmpty(Engine.MissingNeeds(Thing("Plot Armor"), _advisor.BuildOf(Run([]))));
    }

    [Fact]
    public void Rule_15_one_summon_weapon_is_not_enough_for_the_Scepter()
    {
        Assert.NotEmpty(Engine.MissingNeeds(Thing("Scepter of Annihilation"), Things("DragonEgg")));
        Assert.Empty(Engine.MissingNeeds(Thing("Scepter of Annihilation"), Things("DragonEgg", "PhantomBlades")));
    }

    [Theory]
    [InlineData("Terms and Conditions", "Resting Bitch Face")]
    [InlineData("Terms and Conditions", "Pre-Workout (Expired)")]
    [InlineData("Brand New White Sneakers", "Porcupine Panic")]
    [InlineData("Brand New White Sneakers", "Self-Reflection")]
    [InlineData("Main Character Syndrome", "Participation Trophy")]
    public void Rules_17_and_18_are_conflicts(string a, string b) => Assert.NotNull(Engine.FindConflict(Thing(b), Thing(a)));

    [Fact]
    public void Things_that_only_pass_effects_on_cannot_start_a_chain()
    {
        var pair = Things("Group Chat", "Double It and Give It to the Next");
        Assert.All(pair, t => Assert.NotEmpty(Engine.MissingNeeds(t, pair)));
        Assert.Empty(Engine.LinksWithin(pair));
    }

    [Fact]
    public void A_circle_of_needs_does_not_start_itself()
    {
        // The Tray only slows once something else has slowed an enemy.
        Assert.NotEmpty(Engine.MissingNeeds(Thing("Brittle"), Things("Ice Cube Tray", "Brittle")));
        Assert.Empty(Engine.MissingNeeds(Thing("Brittle"), Things("Ice Cube Tray", "Brittle", "Goblin Glue")));
    }

    [Fact]
    public void Brittle_first_and_Personal_Space_last_with_Goblin_Glue()
    {
        var run = Run(["Goblin Glue"]);
        var advice = _advisor.AdviseItems(Things("Rusty Spoon", "Personal Space", "Brittle"), _advisor.BuildOf(run), run);
        Assert.Equal(["Brittle", "Rusty Spoon", "Personal Space"], advice.Picks.Select(p => p.Name));
        Assert.Contains(advice.Picks[0].Reasons, r => r.Contains("Goblin Glue"));
        Assert.Contains("Thorns", advice.Picks[2].Reasons[0]);
    }

    [Fact]
    public void Rule_14_with_Gluttony_a_new_item_beats_a_second_copy()
    {
        var run = Run(["Gluttony", "Rusty Spoon"]);
        var picks = _advisor.AdviseItems(Things("Rusty Spoon", "Energy Drink"), _advisor.BuildOf(run), run).Picks;
        Assert.Equal("Energy Drink", picks[0].Name);
        Assert.Contains("Gluttony", picks[0].Reasons[0]);
    }

    [Fact]
    public void Brittle_ranks_low_without_a_slow()
    {
        var run = Run([]);
        Assert.Equal("Rusty Spoon", _advisor.AdviseItems(Things("Brittle", "Rusty Spoon"), _advisor.BuildOf(run), run).Picks[0].Name);
    }

    [Fact]
    public void Extra_copies_past_the_limit_are_worthless()
    {
        var run = Run(["Day-One DLC: The Dash", "Day-One DLC: The Dash"]);
        Assert.Contains("do nothing", _advisor.AdviseItems(Things("Day-One DLC: The Dash"), _advisor.BuildOf(run), run).Picks[0].Reasons[0]);
    }

    [Fact]
    public void Crit_examples_from_the_handoff()
    {
        Assert.Equal(1.30, DamageModel.CritFactor(0.30, 2), 6);
        Assert.Equal(1.40 / 1.30, DamageModel.CritFactor(0.40, 2) / DamageModel.CritFactor(0.30, 2), 6);
        Assert.Equal(1.345 / 1.30, DamageModel.CritFactor(0.30, 2.15) / DamageModel.CritFactor(0.30, 2), 6);
    }

    [Fact]
    public void Damage_is_worth_less_when_there_is_already_a_lot()
    {
        double Worth(double have) => new DamageModel(Run([], new() { ["damage"] = have })).Of("damage", 0.1).Attack;
        Assert.Equal(Math.Log(1.1), Worth(1), 6);
        Assert.Equal(Math.Log(1.04), Worth(2.5), 6);
    }

    [Fact]
    public void Armor_model_matches_the_games_run_logs()
    {
        // Armor and share of damage taken, from three run logs written by the game.
        foreach (var (armor, taken) in new[] { (0.07, 0.9199), (0.79, 0.5056), (1.297, 0.3846) })
        {
            var gain = new DamageModel(null).Of("armor", armor).Defence;
            Assert.InRange(Math.Exp(-gain) / taken, 0.99, 1.01);
        }
    }

    [Theory]
    [InlineData("damage", 0.12, "+12% Damage", 0.12)]
    [InlineData("damage", 12, "+12% Damage", 0.12)]
    [InlineData("maxhp", 30, "+30 Max HP", 30.0)]
    [InlineData("critchance", 0.075, "+7.5% Crit Chance", 0.075)]
    [InlineData("damage", 0.5, "+12% Damage", null)]
    public void Card_amounts_count_only_if_the_text_shows_them(string stat, double amount, string text, double? expected) =>
        Assert.Equal(expected, Advisor.Confirm(stat, amount, text) is { } v ? Math.Round(v, 6) : null);

    private static OfferedCard StatCard(string name, string text, string stat, double amount) =>
        new(name, text, 0, CardKind.Stat, new Dictionary<string, double> { [stat] = amount });

    [Fact]
    public void The_best_card_depends_on_the_build()
    {
        var offer = new Offer([StatCard("Power", "+10% Damage", "damage", 0.10), StatCard("Focus", "+10% Crit Chance", "critchance", 0.10)], 0, 0);
        Snapshot Build(double damage, double critDamage) => Run([], new() { ["damage"] = damage, ["critchance"] = 0.3, ["critdamage"] = critDamage });
        Assert.Equal("Power", _advisor.AdviseCards(offer, Build(1, 1)).Picks[0].Name);
        Assert.Equal("Focus", _advisor.AdviseCards(offer, Build(4, 3)).Picks[0].Name);
    }

    [Fact]
    public void Weak_cards_with_rerolls_left_mean_reroll()
    {
        var cards = new[] { StatCard("Push", "+5% Knockback", "knockback", 0.05), StatCard("Zip", "+5% Projectile Speed", "projspeed", 0.05) };
        Assert.True(_advisor.AdviseCards(new Offer(cards, 1, 0), Run([])).SuggestReroll);
        Assert.False(_advisor.AdviseCards(new Offer(cards, 0, 0), Run([])).SuggestReroll);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ideas_hold_up(bool creative)
    {
        for (var seed = 0; seed < 15; seed++)
        {
            foreach (var held in new[] { new List<Thing>(), Things("Goblin Glue", "Resting Bitch Face", "Holy Nova"), Things("Fireball", "Shockwave", "Cargo Shorts") })
            {
                var ideas = Engine.Invent(held, 5, creative, new Random(seed));
                Assert.NotEmpty(ideas);
                foreach (var idea in ideas)
                {
                    Assert.InRange(idea.Things.Count, 3, 6);
                    Assert.All(idea.Things, t => Assert.Empty(Engine.MissingNeeds(t, idea.Things)));
                    Assert.Empty(Engine.ConflictsWithin(idea.Things));
                    Assert.All(idea.Things, t => Assert.Contains(idea.Links, l => l.From == t || l.To == t));
                    if (held.Count > 0) Assert.Contains(idea.Things, held.Contains);
                    if (!creative) Assert.Equal(Certainty.Likely, idea.Certainty);
                    Assert.Equal(idea.Links.All(l => l.Sure) ? Certainty.Likely : Certainty.WildIdea, idea.Certainty);
                }
            }
        }
    }

    [Fact]
    public void Stats_can_meet_a_need_but_are_not_part_of_an_idea()
    {
        var build = _advisor.BuildOf(Run(["Plot Armor", "Speeding Ticket"], new() { ["armor"] = 0.5, ["movespeed"] = 1.4 }));
        var ideas = Enumerable.Range(0, 10).SelectMany(s => Engine.Invent(build, 5, true, new Random(s))).ToList();
        Assert.DoesNotContain(ideas, i => i.Things.Any(t => t.Kind == ThingKind.Player));
        Assert.Contains(ideas, i => i.Links.Any(l => l.From.Kind == ThingKind.Player));
    }

    [Fact]
    public void Ideas_go_beyond_the_builds_in_the_handoff()
    {
        var listed = Known.Builds.Select(b => b.Items.ToHashSet()).ToList();
        Assert.Contains(Engine.Invent([], 5, true, new Random(1)), i => listed.All(b => !b.IsSupersetOf(i.Things.Select(t => t.Name))));
    }

    [Fact]
    public void A_verdict_changes_the_label()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var idea = Engine.Invent([], 1, true, new Random(3))[0];
        new UserData(folder).Judge(idea.Key, true);
        var again = Engine.Invent([], 1, true, new Random(3), new UserData(folder).VerdictOn)[0];
        Assert.Equal(Certainty.Tested, again.Certainty);
        Directory.Delete(folder, true);
    }

    [Fact]
    public void A_new_game_version_shows_which_texts_changed()
    {
        var items = Known.Items.Values.Where(i => i.Name != "Brittle").Select(i => new CatalogItem(i.Name, i.Tier, i.Name == "Goblin Glue" ? "Now does nothing." : i.Description, 0))
            .Append(new CatalogItem("New Thing", 0, "Shiny.", 0)).ToList();
        var changes = TextChanges.Compare(Known, new Catalog(items, []));
        Assert.Equal(["New Thing"], changes.New);
        Assert.Equal(["Brittle"], changes.Removed);
        Assert.Equal(["Goblin Glue"], changes.Changed);
    }

    [Fact]
    public void A_wrong_mark_names_its_line()
    {
        var e = Assert.Throws<FormatException>(() => Knowledge.Parse("[tags]\nslow | slow | A | B\n[items]\nSpoon: +slwo", [new("Spoon", 0, "")], [], []));
        Assert.Contains("line 4", e.Message);
    }

    private const string TestEffects = """
        [tags]
        slow | slow | Molasses | Trap
        burn | burn | Scorched | Bonfire
        [items]
        Glue: +slow
        Torch: +burn
        Hammer: ~slow
        Bellows: ~burn
        [weapons]
        Lava: +burn ~?slow
        Sword: ~slow
        """;

    private static (Knowledge, SynergyEngine) Small(string abilities, params Evidence[] evidence)
    {
        var hero = new Character("Hero", "Sword", new Dictionary<string, double>(), new Ability("CUT", "Cuts."), new Ability("BIG CUT", "Cuts more."));
        var other = hero with { Name = "Other", StartWeaponType = "Lava" };
        var known = Knowledge.Parse(TestEffects, new[] { "Glue", "Torch", "Hammer", "Bellows" }.Select(n => new ItemText(n, 0, "")),
            [new("Lava", "Lava", ""), new("Sword", "Long Sword", "")], [], [hero, other], abilities, evidence);
        return (known, new SynergyEngine(known));
    }

    [Fact]
    public void An_ability_that_names_a_weapon_links_to_that_weapon_only()
    {
        var (known, engine) = Small("[passives]\nHero: <w.Sword +slow");
        var passive = known.Abilities["Hero passive"];
        Assert.Equal("Hero's passive (Cut)", passive.Name);
        Assert.Equal("w.Sword", Assert.Single(engine.Links(known.Weapons["Sword"], passive)).Tag.Id);
        Assert.Empty(engine.Links(known.Weapons["Lava"], passive));
        Assert.Empty(engine.MissingNeeds(passive, known.StartOf(known.Characters["Hero"])));
    }

    [Fact]
    public void A_guessed_use_makes_a_guessed_link()
    {
        var (known, engine) = Small("");
        var link = Assert.Single(engine.Links(known.Items["Glue"], known.Weapons["Lava"]));
        Assert.False(link.Sure);
        Assert.Contains("probably uses", link.Explanation);
        Assert.True(Assert.Single(engine.Links(known.Items["Glue"], known.Weapons["Sword"])).Sure);
    }

    [Fact]
    public void Evidence_removes_wrong_links_and_confirms_right_ones()
    {
        var (known, engine) = Small("", new("Hammer", "Glue", "code-refuted"), new("Glue", "Lava", "code-confirmed"), new("Glue", "Long Sword", "log-against"));
        Assert.Empty(engine.Links(known.Items["Glue"], known.Items["Hammer"]));
        Assert.True(Assert.Single(engine.Links(known.Items["Glue"], known.Weapons["Lava"])).Sure);
        Assert.False(Assert.Single(engine.Links(known.Items["Glue"], known.Weapons["Sword"])).Sure);
        Assert.Equal("Confirmed in the game's code", EffectLine.Group(engine.LinksWithin([known.Items["Glue"], known.Weapons["Lava"]]))[0].EvidenceLabel);
    }

    [Fact]
    public void An_idea_never_mixes_two_characters()
    {
        var (_, engine) = Small("[passives]\nHero: +slow ~burn\nOther: +burn ~slow\n[actives]\nHero: ~slow\nOther: ~burn");
        var ideas = engine.Invent([], 5, true, new Random(3));
        Assert.Contains(ideas, i => i.Things.Any(t => t.Character is not null));
        Assert.All(ideas, i => Assert.True(i.Things.Select(t => t.Character).OfType<string>().Distinct().Count() <= 1));
    }

    [Fact]
    public void All_26_characters_have_a_start_weapon_and_a_plan()
    {
        Assert.Equal(26, Known.Characters.Count);
        foreach (var character in Known.Characters.Values)
        {
            var plan = Engine.PlanFor(character);
            Assert.DoesNotContain(plan.Weapons, w => w.Thing == Known.StartWeapon(character.Name));
            Assert.True(plan.Items.Count > 0 && plan.Weapons.Count == 3, character.Name);
            Assert.All(plan.Stats, s => Assert.Contains(s, Stats.ByKey.Keys));
            var start = Known.StartOf(character);
            Assert.All(start, t => Assert.True(Engine.MissingNeeds(t, start).Count == 0, $"{t}: {string.Join(", ", Engine.MissingNeeds(t, start))}"));
        }
    }

    [Fact]
    public void The_live_character_is_part_of_the_build() =>
        Assert.Equal(["Verdicta active", "Verdicta passive"], _advisor.BuildOf(Run([])).Where(t => t.Kind == ThingKind.Character).Select(t => t.Key).Order());

    [Fact]
    public void Written_pairs_beat_computed_links()
    {
        var names = Known.All.Select(t => t.EvidenceName).ToHashSet();
        Assert.All(Known.Pairs, p => { Assert.Contains(p.A, names); Assert.Contains(p.B, names); });
        var bald = Known.Abilities["Agent Bald passive"];
        Assert.Contains("within 1 m", Engine.FindConflict(bald, Thing("Hand Warmer"))!.Explanation);
        Assert.Empty(Engine.LinksWithin([bald, Thing("Hand Warmer")]));
        Assert.Contains("farther away", Assert.Single(Engine.LinksWithin([bald, Thing("Clanker Detector")])).Explanation);
    }

    [Fact]
    public void Evidence_names_exist()
    {
        var names = Known.All.Select(t => t.EvidenceName).ToHashSet();
        Assert.All(Known.Evidence, e => { Assert.Contains(e.A, names); Assert.Contains(e.B, names); });
        Assert.All(Known.Evidence, e => Assert.Contains(e.Status, new[] { "code-confirmed", "code-refuted", "log-supported", "log-against", "untested" }));
    }
}
