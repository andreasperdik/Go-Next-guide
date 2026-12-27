using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;
using Xunit.Abstractions;

namespace GoNextAdvisor.Tests;

/// <summary>What to mix, and what to make at the phone booth.</summary>
public class MachineTests(ITestOutputHelper output)
{
    private static readonly Knowledge Known = Knowledge.Load();
    private readonly Advisor _advisor = new(Known, new SynergyEngine(Known));
    private static readonly HeldWeapon Shotgun = new(1, "Shotgun", "Shotgun", 5, 50, 0, 0.05, 0, 1, 0);

    private static readonly List<MixResult> Everything = [.. Known.Items.Values.Select(i => new MixResult(i.Name, i.Tier, 1))];
    private static Snapshot Run(int gold, params string[] items) => AdviceTests.Run(items, null, Shotgun) with { Gold = gold };
    private static string[] Two(params string[] names) => [.. names, .. names];

    private static Offer Mixer(Snapshot run, List<MixResult>? results = null, int uses = 3) => new(run.Items.Where(i => i.Count >= 2)
        .Select(i => new OfferedCard(i.Name, "", Known.Items[i.Name].Tier, CardKind.Pair, new Dictionary<string, double>()) { Price = 120 }).ToList(), 0, 0) { Kind = ChoiceKind.Mixer, Uses = uses, Results = results ?? Everything };

    private PickAdvice Mix(Snapshot run, List<MixResult>? results = null) => _advisor.Advise(Mixer(run, results), run);

    [Fact]
    public void Mixes_the_pair_that_does_least_and_keeps_the_good_one()
    {
        var advice = Mix(Run(1000, Two("Energy Drink", "Fight or Flight", "Extra Hand")));
        Assert.Equal("Mix 2 × Fight or Flight", advice.Headline);
        Assert.True(advice.TakeOne);
        Assert.All(advice.Picks.Skip(1), p => Assert.True(p.Score < 0));
        Assert.Contains("random", advice.Confidence);
    }

    [Fact]
    public void Says_not_to_mix_when_the_pair_is_worth_more()
    {
        var advice = Mix(Run(1000, Two("Extra Hand")));
        Assert.Equal("Don't mix", advice.Headline);
        Assert.False(advice.TakeOne);
        Assert.False(advice.IsGuess);
    }

    [Fact]
    public void Never_uses_up_the_last_copies_of_a_part_of_the_chosen_build()
    {
        var build = Known.CharacterBuilds[0];
        _advisor.Target = build with { Items = ["Fight or Flight"], Rare = [] };
        var advice = Mix(Run(1000, Two("Fight or Flight")));
        Assert.Equal("Don't mix", advice.Headline);
        Assert.Contains(build.Name, advice.Picks[0].Reasons[0]);
        // The items that the build still misses make a mix worth more.
        _advisor.Target = build with { Items = ["Banana Peel Halo", "Curse"], Rare = [] };
        var toBuild = Mix(Run(1000, Two("Fight or Flight"))).Picks[0];
        _advisor.Target = build with { Items = ["Snowball"], Rare = [] };
        Assert.True(toBuild.Score > Mix(Run(1000, Two("Fight or Flight"))).Picks[0].Score);
        Assert.Contains(toBuild.Reasons, r => r.Contains("still misses: Banana Peel Halo and Curse"));
    }

    [Fact]
    public void Does_not_mix_when_no_better_rarity_can_come_out()
    {
        var run = Run(1000, Two("Cargo Shorts"));
        var advice = Mix(run, [.. Everything.Where(r => r.Tier == 0)]);
        Assert.Equal("Don't mix", advice.Headline);
        Assert.Contains("No Uncommon item can drop", advice.Picks[0].Reasons[0]);
        // Rare results first roll whether they come at all.
        var rarely = Mix(run, [.. Everything.Where(r => r.Tier == 0), new("Extra Hand", 1, 0.1)]).Picks[0];
        Assert.StartsWith("Only 10% of the time it becomes an Uncommon item", rarely.Reasons[0]);
    }

    [Fact]
    public void Says_how_much_gold_is_missing_for_a_mix()
    {
        var advice = Mix(Run(70, Two("Fight or Flight")));
        Assert.Equal("Save up to mix 2 × Fight or Flight", advice.Headline);
        Assert.Equal("You need 50 more gold.", advice.Confidence);
    }

    [Fact]
    public void Grown_items_are_mixed_when_the_player_keeps_what_they_built_up()
    {
        var run = Run(1000, Two("Stockholm Syndrome"));
        double Score(Snapshot r) => Mix(r).Picks[0].Score;
        Snapshot Grown(Snapshot r, string item, double full) => r with { Grown = new Dictionary<string, double> { [item] = full } };
        var done = Mix(Grown(run, "Stockholm Syndrome", 2));
        Assert.Equal("Mix 2 × Stockholm Syndrome", done.Headline);
        Assert.Contains("It can't grow any more, and you keep what it built up.", done.Picks[0].Reasons);
        Assert.True(done.Picks[0].Score > Score(run));
        // With a third copy left, the game cuts the bonus down to that copy's limit.
        var three = Run(1000, "Stockholm Syndrome", "Stockholm Syndrome", "Stockholm Syndrome");
        Assert.True(Score(Grown(three, "Stockholm Syndrome", 3)) < done.Picks[0].Score);
        Assert.Contains(Mix(Grown(three, "Stockholm Syndrome", 3)).Picks[0].Reasons, r => r.Contains("falls back to +100% damage"));
        // The boots lose their metres. Two full pairs give 400% of this run's 500% damage.
        var boots = AdviceTests.Run(Two("Wanderer's Boots"), new() { ["damage"] = 5 }, Shotgun) with { Gold = 1000 };
        Assert.True(Score(Grown(boots, "Wanderer's Boots", 2)) < Score(boots));
    }

    // The game's own tree, build 27672196. Every map has these costs, and its own names and bonuses.
    private static readonly (int Rank, int Gold, int[] Costs, int[] Parts)[] Tree =
    [
        (0, 45, [8, 0, 0, 0, 0, 0, 0], []), (0, 50, [0, 0, 10, 0, 0, 0, 0], []), (0, 55, [0, 0, 10, 0, 0, 0, 0], []), (0, 50, [0, 5, 0, 0, 0, 0, 0], []), (0, 48, [9, 0, 0, 0, 0, 0, 0], []),
        (1, 120, [0, 0, 12, 0, 0, 3, 0], [0, 1]), (1, 130, [0, 0, 0, 2, 0, 4, 0], [2, 3]), (1, 110, [0, 0, 12, 4, 0, 0, 0], [1]), (1, 125, [12, 0, 6, 0, 0, 0, 0], [4, 0]),
        (2, 380, [22, 0, 0, 0, 12, 0, 1], [5, 6]), (2, 340, [0, 0, 20, 0, 10, 0, 1], [7, 5]), (2, 330, [20, 0, 0, 0, 9, 0, 1], [8, 7]),
    ];
    private static readonly string[] Resources = ["Iron", "Cloth", "Wood", "Fang", "Diamond", "Bone", "Crown"];
    private static readonly (string Name, string Stats)[] Fortress =
    [
        ("Iron Shard", "damage 0.03"), ("Woven Fibre", "armor 0.03"), ("Banked Ember", "critdamage 0.04"), ("Carved Bone", "elitedamage 0.03 maxhp 8"), ("Dented Plate", "armor 0.05"),
        ("Reinforced Guard", "damage 0.06 armor 0.04 maxhp 12"), ("Ember Core", "critdamage 0.09 critchance 0.03"), ("Waxed Canvas", "maxhp 20 regen 0.4"), ("Reinforced Visor", "armor 0.08 maxhp 15"),
        ("Oathsworn Blade", "damage 0.16 critdamage 0.12 armor 0.06 projectiles 1"), ("Siege Bulwark", "armor 0.18 maxhp 40 regen 1"), ("Rampart Helm", "armor 0.14 maxhp% 0.15 regen 0.8"),
    ];

    private static Offer Booth(int each, bool leftBehind = false, params int[] owned) => Booth(Enumerable.Repeat(each, 7).ToArray(), leftBehind, owned);
    private static Offer Booth(int[] held, bool leftBehind = false, params int[] owned)
    {
        var items = Tree.Select((t, i) => new BoothItem($"{i}", Fortress[i].Name, t.Rank, t.Gold, t.Costs.Select((n, r) => (n, r)).Where(c => c.n > 0).ToDictionary(c => Resources[c.r], c => c.n), [.. t.Parts.Select(p => $"{p}")],
            Fortress[i].Stats.Split(' ').Chunk(2).ToDictionary(s => s[0], s => double.Parse(s[1], System.Globalization.CultureInfo.InvariantCulture))) { Owned = owned.Count(o => o == i) }).ToList();
        return new(items.Select(i => new OfferedCard(i.Name, "", 0, CardKind.Crafted, i.Stats)).ToList(), 0, 0) { Kind = ChoiceKind.PhoneBooth, Booth = new(items, Resources.Select((r, i) => (r, i)).ToDictionary(r => r.r, r => held[r.i]), leftBehind) };
    }

    private PickAdvice Call(Offer offer, Snapshot run)
    {
        var advice = _advisor.Advise(offer, run);
        output.WriteLine($"{advice.Headline} | {advice.Confidence}");
        foreach (var p in advice.Picks) output.WriteLine($"   {(p.Take ? "*" : " ")} {p.Name} [{p.Description}] {p.Price} gold {p.Score:0.000} {string.Join(" ", p.Reasons)}");
        return advice;
    }

    [Fact]
    public void Takes_all_completed_items_when_gold_and_resources_are_enough()
    {
        var advice = Call(Booth(500), Run(5000));
        Assert.StartsWith("Forge all 3 completed items, Oathsworn Blade first", advice.Headline);
        Assert.True(advice.TakeAll);
        Assert.Equal(3, advice.Picks.Count);
        // 380 for the blade itself, 120 and 130 for its parts, and 200 for theirs.
        Assert.Equal(830, advice.Picks[0].Price);
    }

    [Fact]
    public void The_chosen_build_decides_which_item_comes_first()
    {
        _advisor.Target = Known.CharacterBuilds[0] with { Stats = ["maxhp", "armor", "regen"] };
        // With four projectiles already, one more is no longer half of all damage.
        var run = AdviceTests.Run([], new() { ["projectiles"] = 3 }, Shotgun) with { Gold = 900 };
        var advice = Call(Booth(500), run);
        Assert.DoesNotContain("Oathsworn", advice.Headline);
        Assert.Contains("the build you chose, wants", advice.Picks[0].Reasons[0]);
        _advisor.Target = Known.CharacterBuilds[0] with { Stats = ["damage", "projectiles"] };
        Assert.StartsWith("Forge Oathsworn Blade", Call(Booth(500), run).Headline);
    }

    [Fact]
    public void Works_towards_the_best_item_until_the_boss_drop_is_there()
    {
        var advice = Call(Booth([500, 500, 500, 500, 500, 500, 0]), Run(900));
        Assert.Equal("Forge Reinforced Guard, a part of Oathsworn Blade", advice.Headline);
        Assert.Contains("1 Crown", advice.Confidence);
        Assert.True(advice.Picks[0].Take);
        var poor = Call(Booth(0), Run(20));
        Assert.Equal("Save up for Oathsworn Blade", poor.Headline);
        Assert.False(poor.TakeOne);
    }

    [Fact]
    public void Spends_what_is_left_on_copies_once_the_completed_items_are_done()
    {
        var advice = Call(Booth(60, false, 9, 10, 11), Run(3000));
        Assert.StartsWith("Forge ", advice.Headline);
        Assert.DoesNotContain(advice.Picks, p => p.Description == "Completed item");
        // A map left behind gives no more boss drops, so waiting for one is pointless.
        var behind = Call(Booth([60, 60, 60, 60, 60, 60, 0], true), Run(3000));
        Assert.DoesNotContain("Save up", behind.Headline);
        Assert.Contains("out of reach", behind.Confidence);
    }

    [Fact]
    public void Counts_what_the_used_parts_gave()
    {
        double Blade(params int[] owned) => Call(Booth(500, false, owned), Run(5000)).Picks.Single(p => p.Name == "Oathsworn Blade").Score;
        Assert.True(Blade(5, 6) < Blade());
    }

    [Fact]
    public void Offers_the_second_world_only_when_an_item_from_it_can_be_paid()
    {
        Offer With(Offer o) => o with { Booth = o.Booth! with { SecondWorld = 500, Items = [.. o.Booth.Items.Select(i => i.Rank == BoothItem.Completed ? i with { BossDrop = "Crown" } : i)] } };
        var all = Call(With(Booth(500)), Run(5000));
        Assert.StartsWith("Forge all 3", all.Headline);
        Assert.Contains("Then unlock a second world for 500 gold", all.Confidence);
        Assert.DoesNotContain("second world", Call(With(Booth(500)), Run(2300)).Confidence);
        var done = Call(With(Booth(500, false, 9, 10, 11)), Run(5000));
        Assert.Equal("Unlock a second world for 500 gold", done.Headline);
        Assert.True(done.IsGuess);
        Assert.DoesNotContain("second world", Call(With(Booth(20, false, 9, 10, 11)), Run(5000)).Headline);
        Assert.DoesNotContain("second world", Call(Booth(500, false, 9, 10, 11), Run(5000)).Headline);
    }

    [Fact]
    public void A_passive_counts_by_what_it_does_for_this_run()
    {
        double Score(string? passive, Snapshot run) => Call(Booth(500) is var o ? o with { Booth = o.Booth! with { Items = [.. o.Booth.Items.Select(i => i.Name == "Siege Bulwark" ? i with { Passive = passive } : i)] } } : o, run).Picks.Single(p => p.Name == "Siege Bulwark").Score;
        var run = Run(5000);
        Assert.True(Score("Crushing Blow", run) > Score("Payback", run));
        Assert.Equal(Score(null, run), Score("Size Overflow", run), 6);
        var big = AdviceTests.Run([], new() { ["projsize"] = 2.5 }, Shotgun) with { Gold = 5000 };
        Assert.True(Score("Size Overflow", big) > Score("Crushing Blow", big));
    }

    [Fact]
    public void Every_copy_makes_the_next_one_more_expensive()
    {
        // Only Dented Plate can be paid with iron alone, besides the shard: 9 iron and 48 gold, times 1.5 for each copy held.
        int Price(params int[] plates) => Call(Booth([30, 0, 0, 0, 0, 0, 0], false, [9, 10, 11, .. plates]), Run(5000)).Picks.Single(p => p.Name == "Dented Plate").Price ?? 0;
        Assert.Equal(48, Price());
        Assert.Equal(72, Price(4));
        Assert.Equal(108, Price(4, 4));
    }

    [Fact]
    public void Prices_of_further_copies_match_a_live_run()
    {
        // Read on 2026-12-27: three of each, bought one after the other.
        Assert.Equal([45, 68, 102], Copies(45));
        Assert.Equal([130, 195, 293], Copies(130));
        Assert.Equal([2, 3, 5], Copies(2));

        static List<int> Copies(int price)
        {
            var item = new BoothItem("a", "A", 0, price, new Dictionary<string, int> { ["Iron"] = price }, [], new Dictionary<string, double>());
            var purse = new Advisor.Purse(new Booth([item], new Dictionary<string, int> { ["Iron"] = 1000 }, false), 1000);
            var paid = new List<int>();
            for (var i = 0; i < 3; i++)
            {
                var before = purse.Gold;
                purse.Make(item);
                paid.Add(before - purse.Gold);
                Assert.Equal(1000 - purse.Gold, 1000 - purse.Resources["Iron"]);
            }
            return paid;
        }
    }
}
