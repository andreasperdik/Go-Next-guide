using System.Text;
using System.Text.Json;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

public sealed class ChallengeTests
{
    private static readonly Knowledge Known = Knowledge.Load();

    // An invented player. A real progress or Steam file must never be put in this repository.
    private static Collection Mine(params (string Key, string Value)[] changes)
    {
        var entries = new Dictionary<string, string>
        {
            ["unlocks.weapons"] = "Black Hole|Aura", ["unlocks.items"] = "Lucky Penny|Discovery", ["maps.visited"] = "Medieval Fortress|Coliseum Ruins", ["filter.itemsOff"] = "Discovery",
            ["tree.layout.v1"] = "#2\nMedieval Fortress\tw|Chainsaw\ti|Snowball\nSynthcity\tw|Water Drop\ti|Smite",
        };
        foreach (var (key, value) in changes) entries[key] = value;
        return new Collection(Known, SaveData.Parse(JsonSerializer.Serialize(new { version = 1, entries = entries.Select(e => new { k = e.Key, v = e.Value }) }))!);
    }

    private static ChallengePlan Plan(Collection mine, IReadOnlyList<Achievement>? achievements = null) => new ChallengeAdvisor(Known).Advise(mine, new Dictionary<string, WrittenBuild>(), achievements, new UnlockAdvisor(Known).Rank(mine));

    [Fact]
    public void Every_gated_character_has_a_way_and_every_name_in_it_is_real()
    {
        Assert.Equal(Known.Unlocks.Characters.Select(c => c.Name).Order(), Known.Challenges.Characters.Select(c => c.Name).Order());
        string[] runs = ["Any run", "Chapter 1", "Chapter 2", "Chapter 3", "Score Attack", "Ranked", "Co-op", "Versus", "Menu", "Its own run"];
        bool Real(string name) => Known.Items.ContainsKey(name) || Known.Weapons.Values.Any(w => w.Name == name);
        Assert.All(Known.Challenges.Characters.Concat(Known.Challenges.Achievements), g =>
        {
            Assert.Contains(g.Run, runs);
            Assert.True(g.Steps.Count > 0 || g.Follows is not null, g.Name);
            Assert.True(g.Minutes > 0, g.Name);
            Assert.All(g.Parts ?? [], p => Assert.True(Real(p.Name), p.Name));
            Assert.All(g.Needs ?? [], n => Assert.True(Real(n) || Known.Characters.ContainsKey(n), n));
            Assert.All(g.Play ?? [], p => Assert.Contains(Known.CharacterBuilds, b => b.Character == p.Character && b.Name == p.Build));
            Assert.True(g.Follows is null || Known.Challenges.Characters.Any(c => c.Name == g.Follows), g.Name);
        });
        Assert.Distinct(Known.Challenges.Achievements.Select(a => a.Id));
        Assert.Equal(81, Known.Challenges.Achievements.Count);
        Assert.All(Known.Challenges.Achievements.SelectMany(a => a.Against ?? []), id => Assert.Contains(Known.Challenges.Achievements, a => a.Id == id));
    }

    [Fact]
    public void Names_one_challenge_that_can_be_started_now()
    {
        var plan = Plan(Mine());
        Assert.NotNull(plan.Next);
        Assert.Equal("", plan.Next.Before);
        Assert.NotEqual("", plan.Reason);
        Assert.DoesNotContain(plan.Next, plan.Together);
        Assert.All(plan.Together, t => Assert.True(t.Alongside && !t.Luck));
        Assert.Equal(4, plan.Characters);
        // It always names someone to play, and never leaves the choice open.
        Assert.All(plan.Open.Where(t => t.Kind == ChallengeKind.Character && t.Run != "Menu"), t => Assert.StartsWith("Play ", t.With));
        Assert.Contains(Known.CharacterBuilds, b => b is { Character: "Agent Bald", Name: "Cold Contract", Starter: true });
    }

    [Fact]
    public void Says_what_must_come_first()
    {
        var plan = Plan(Mine());
        ChallengeTip Of(string name) => plan.Open.Single(t => t.Name == name && t.Kind == ChallengeKind.Character);
        Assert.Equal("", Of("Cluckson").Before);
        Assert.Contains("chapter 1", Of("Cynja").Before);
        Assert.Contains("chapter 2", Of("TV Head").Before);
        Assert.Contains("RANKED", Of("Nekage").Before);
        Assert.Contains("Heads or Tails", Of("Mister Jackpot").Before);
        Assert.Contains("Water Drop", Of("Os").Before);

        plan = Plan(Mine(("unlocks.superbosses", "Pyramid Necropolis|Synthcity"), ("unlocks.weapons", "Water Drop"), ("unlocks.allchests", "1")));
        Assert.All(new[] { "Cynja" }, n => Assert.DoesNotContain(plan.Open, t => t.Name == n));
        Assert.All(new[] { "TV Head", "Nekage", "Mister Jackpot", "Os" }, n => Assert.Equal("", Of(n).Before));
        Assert.StartsWith("Play Al Pachinko", Of("Mister Jackpot").With);
    }

    [Fact]
    public void Progress_moves_a_challenge_up()
    {
        int Place(ChallengePlan plan) => plan.Open.ToList().FindIndex(t => t.Name == "Professor Mole");
        var almost = Plan(Mine(("unlocks.stat.props", "490")));
        Assert.True(Place(almost) < Place(Plan(Mine())));
        // It happens on the side, so it goes with the run for something else.
        Assert.False(almost.Next!.Alongside);
        Assert.Equal(("Professor Mole", "490 of 500"), (almost.Together[0].Name, almost.Together[0].Count));
    }

    [Fact]
    public void Marks_parts_that_cannot_turn_up()
    {
        var parts = Plan(Mine()).Open.Single(t => t.Name == "Zeus").Parts;
        Assert.Contains(parts, p => p.Thing.Name == "Discovery" && !p.Usable && p.Note.StartsWith("switched off"));
        Assert.Contains(parts, p => p.Thing.Name == "Phoenix" && p.Note == "still locked");
    }

    [Fact]
    public void A_locked_weapon_says_where_its_materials_come_from()
    {
        var weapons = Plan(Mine()).Open.Where(t => t.Kind == ChallengeKind.Weapon).ToList();
        Assert.Contains(weapons, w => w.Before == "" && w.Steps.Any(s => s.Contains("Chapter 1 up to Medieval Fortress")));
        Assert.DoesNotContain(weapons, w => w.Name is "Dragon Egg" or "Heads or Tails");
    }

    [Fact]
    public void Only_open_achievements_are_listed_and_unknown_ones_admit_it()
    {
        var plan = Plan(Mine(), [new("A", "Done One", "x", true), new("B", "Nobody Wrote This", "Do a thing.", false, 30, 100)]);
        Assert.Equal((1, 2), (plan.Achievements, plan.AllAchievements));
        var tip = Assert.Single(plan.Open, t => t.Kind == ChallengeKind.Achievement);
        Assert.False(tip.Known);
        Assert.Equal("30 of 100", tip.Count);
        Assert.NotEqual(tip, plan.Next);
    }

    private static List<Achievement> AllOpen(params string[] only) => Known.Challenges.Achievements.Where(a => only.Length == 0 || only.Contains(a.Id)).Select(a => new Achievement(a.Id!, a.Name, a.Text!, false)).ToList();
    private static readonly (string, string) Everyone = ("unlocks.superbosses", "Pyramid Necropolis|Synthcity|Coliseum Ruins|Nuclear Test Site|Tesseract");

    [Fact]
    public void Every_achievement_gets_its_steps()
    {
        var tips = Plan(Mine(Everyone), AllOpen()).Open.Where(t => t.Kind == ChallengeKind.Achievement).ToList();
        Assert.Equal(81, tips.Count);
        Assert.All(tips, t => Assert.True(t.Known && t.Steps.Count > 0, t.Name));
        // The steps of the character's challenge stand in for its own.
        Assert.Contains(tips.Single(t => t.Name == "Chariot Race").Steps, s => s.Contains("Olympus"));
        // Endless goals and luck come last.
        Assert.True(tips.FindIndex(t => t.Name == "Speedkill") < tips.FindIndex(t => t.Name == "Apocalypse"));
        Assert.True(tips.FindIndex(t => t.Name == "Maxed Out") < tips.FindIndex(t => t.Name == "Galaxy Brain"));
    }

    [Fact]
    public void Counts_what_steam_does_not_count()
    {
        var plan = Plan(Mine(("maps.visited", "Medieval Fortress|Coliseum Ruins|Pyramid Necropolis|Pirate Archipelago|Mystic Hollow|Synthcity|Nuclear Test Site|Hanging Gardens")), AllOpen("ACH_DANGEROUS_TOURIST", "ACH_FULL_ROSTER"));
        Assert.Equal("8 of 10. Still missing: Extraterrestrial Base, Tesseract", plan.Open.Single(t => t.Name == "Dangerous Tourist").Count);
        Assert.Equal("4 of 26", plan.Open.Single(t => t.Name == "Full Roster").Count);
    }

    [Fact]
    public void Counts_kills_and_meals_from_the_profile_that_played_last()
    {
        var plan = Plan(Mine(("GameAchievements.LastProfile.v1", "5064170.2"), ("GameAchievements.v1.5064170.1", """{"lifetimeKills":5}"""),
            ("GameAchievements.v1.5064170.2", """{"earnedMask":5000000000000000001,"lifetimeKills":400000,"mimicMeals":250,"bossMaps":7}""")), AllOpen("ACH_APOCALYPSE", "ACH_FEEDING_TIME", "ACH_BOSS_RUSH"));
        string Count(string name) => plan.Open.Single(t => t.Name == name).Count;
        Assert.Equal(["400,000 of 1,000,000", "250 of 1,000", "3 of 9"], new[] { "Apocalypse", "Feeding Time", "Boss Rush" }.Select(Count));
        // A form we don't know leaves the unlocks readable.
        Assert.Equal(0, Mine(("GameAchievements.LastProfile.v1", "x"), ("GameAchievements.v1.x", "broken")).Save.Counters.Kills);
    }

    [Fact]
    public void A_goal_for_one_run_is_not_half_done()
    {
        var tip = Plan(Mine(("unlocks.stat.forgelevelsrun", "21"))).Open.Single(t => t.Name == "Giggles");
        Assert.Equal((0, "best run 21 of 40"), (tip.Progress, tip.Count));
    }

    [Fact]
    public void Takes_the_character_that_helps_with_the_rest_of_the_run()
    {
        // Vivitch's broom can be found with anyone. Lillia needs poison, and Frogita is free from the start.
        var others = Known.Unlocks.Characters.Where(c => c.Stat is not null and not "witchbroom" and not "fossilegg" and not "poisonkills").Select(c => ("unlocks.stat." + c.Stat, "99999"));
        var plan = Plan(Mine([.. others, Everyone, ("unlocks.allchests", "1"), ("unlocks.alientech", "1"), ("unlocks.stat.poisonkills", "3000")]), AllOpen("ACH_VETERAN"));
        Assert.Equal("Vivitch", plan.Next!.Name);
        Assert.Contains(plan.Together, t => t.Name == "Lillia");
        // The egg lies on the last map of the same run.
        Assert.Contains(plan.Together, t => t.Name == "Auresaurus Jr.");
        Assert.StartsWith("Play Frogita", plan.Next.With);
        Assert.DoesNotContain(plan.Together, t => t.Name == "Veteran");
    }

    [Fact]
    public void Names_the_one_character_an_achievement_is_about()
    {
        var tip = Plan(Mine(Everyone), AllOpen("ACH_ULTIMATE_GAMBA")).Open.Single(t => t.Name == "Ultimate Gamba");
        Assert.StartsWith("Play Mister Jackpot", tip.With);
        Assert.Contains("You need Mister Jackpot first", tip.Before);
    }

    [Fact]
    public void A_run_without_chests_never_asks_for_chests()
    {
        // Every character is there, so only these are left.
        var done = Known.Unlocks.Characters.Where(c => c.Stat is not null).Select(c => ("unlocks.stat." + c.Stat, "99999")).Concat([("unlocks.allchests", "1"), ("unlocks.alientech", "1"), Everyone]).ToArray();
        var plan = Plan(Mine([.. done, ("unlocks.superbosses", string.Join("|", Known.Unlocks.Characters.Select(c => c.Superboss).OfType<string>().Append("Pyramid Necropolis")))]), AllOpen("ACH_MINIMALIST", "ACH_CURSED_LUCK", "ACH_CLEAN_SWEEP"));
        Assert.Equal("Minimalist", plan.Next!.Name);
        Assert.Equal(["Clean Sweep"], plan.Together.Select(t => t.Name));
    }

    // ---- Steam's files

    private static byte[] Node(string name, params byte[][] children) => [0, .. Encoding.UTF8.GetBytes(name), 0, .. children.SelectMany(c => c), 8];
    private static byte[] Text(string name, string value) => [1, .. Encoding.UTF8.GetBytes(name), 0, .. Encoding.UTF8.GetBytes(value), 0];
    private static byte[] Int(string name, int value) => [2, .. Encoding.UTF8.GetBytes(name), 0, .. BitConverter.GetBytes(value)];
    private static byte[] Bit(string place, string id, string title, params byte[][] more) =>
        Node(place, [Text("name", id), Node("display", Node("name", Text("english", title), Text("german", "x")), Node("desc", Text("english", $"Do {title}."))), .. more]);

    private static byte[] Schema() => [.. Node("5064170", Node("stats",
        Node("1", Text("type", "4"), Node("bits", Bit("0", "ACH_A", "First"), Bit("31", "ACH_B", "Last"), Bit("2", "ACH_C", "Café", Node("progress", Int("min_val", 0), Int("max_val", 100), Node("value", Text("operation", "statvalue"), Text("operand1", "KILLS")))))),
        Node("2", Text("type", "1"), Text("name", "KILLS")))), 8];
    private static byte[] User() => [.. Node("cache", Int("crc", 5), Node("1", Int("data", unchecked((int)0x80000001)), Node("AchievementTimes", Int("0", 1_700_000_000))), Node("2", Int("data", 40))), 8];

    [Fact]
    public void Reads_steams_files()
    {
        var all = SteamAchievements.Parse(Schema(), User());
        Assert.Equal(["First", "Last", "Café"], all.Select(a => a.Name));
        Assert.Equal([true, true, false], all.Select(a => a.Done));
        Assert.Equal("Do First.", all[0].Text);
        Assert.Equal((40, 100, 0.4), (all[2].Now, all[2].Goal, all[2].Progress));
        Assert.Equal(2023, all[0].Earned!.Value.Year);
    }

    [Fact]
    public void Reads_the_account_that_played_last_and_survives_broken_files()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var steam = new SteamAchievements(folder);
            Assert.Null(steam.ReadIfChanged());
            Assert.NotEqual("", steam.Problem);
            string Path(string name) => System.IO.Path.Combine(folder, name);
            File.WriteAllBytes(Path("UserGameStatsSchema_5064170.bin"), Schema());
            File.WriteAllBytes(Path("UserGameStats_11_5064170.bin"), [.. Node("cache", Int("crc", 1)), 8]);
            File.SetLastWriteTimeUtc(Path("UserGameStats_11_5064170.bin"), DateTime.UtcNow.AddDays(-1));
            File.WriteAllBytes(Path("UserGameStats_22_5064170.bin"), User());
            var list = steam.ReadIfChanged()!;
            Assert.True(list.SeveralAccounts);
            Assert.Equal(2, list.All.Count(a => a.Done));
            Assert.Equal("", steam.Problem);
            Assert.Null(steam.ReadIfChanged());
            File.WriteAllBytes(Path("UserGameStats_22_5064170.bin"), User()[..20]);
            File.SetLastWriteTimeUtc(Path("UserGameStats_22_5064170.bin"), DateTime.UtcNow.AddMinutes(1));
            Assert.Null(steam.ReadIfChanged());
            Assert.NotEqual("", steam.Problem);
            Assert.DoesNotContain("22", steam.Problem);
        }
        finally { Directory.Delete(folder, true); }
    }
}
