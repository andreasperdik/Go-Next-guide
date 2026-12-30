using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.App.Tests;

public sealed class WindowTests : IDisposable
{
    private static readonly Knowledge Known = Knowledge.Load();
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(TestApp));

    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    private DateTime _now = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose() => Directory.Delete(_folder, true);

    public static class TestApp
    {
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    private MainViewModel Model() => new(Known, new UserData(_folder), () => { }, new Random(4), () => _now);

    // Numbers in the range of a real run on the second map.
    private static Snapshot Run(Offer? offer = null, params string[] extraItems)
    {
        var stats = Stats.All.ToDictionary(s => s.Key, s => s.Field.EndsWith("Mult") ? 1.0 : 0.0);
        foreach (var (key, value) in new (string, double)[] { ("damage", 1.62), ("attackspeed", 1.31), ("critchance", 0.35), ("critdamage", 1.45), ("projectiles", 1.2), ("armor", 0.22),
                     ("evasion", 0.13), ("maxhp", 60), ("regen", 1.7), ("thorns", 24), ("movespeed", 1.24), ("luck", 0.6), ("xp", 1.42) }) stats[key] = value;
        string[] items = ["Goblin Glue", "Resting Bitch Face", "Resting Bitch Face", "Cargo Shorts", "Energy Drink", "Energy Drink", "Energy Drink", "Granny's Glasses", "Holy Nova",
            "Pre-Workout (Expired)", "Brand New White Sneakers", "Lucky Penny", "Stinky Sock", "Personal Space", "Plot Armor", "Porcupine Panic", "Double It and Give It to the Next", .. extraItems];
        return new Snapshot(7, 2, 3120, "VERDICTA", 31, 742, 148, 190, stats,
            [new(1, "JudgmentArrow", "Judgment Arrow", 12, 50, 20, 0.2, 0.4, 1, 0) { Damage = 61000 }, new(2, "Shotgun", "Shotgun", 7, 50, 12, 0.1, 0.1, 1.2, 1) { Damage = 22000 }, new(3, "BloodCrescent", "Blood Crescent", 4, 50, 9, 0.1, 0, 1, 0) { Damage = 9000 }],
            items.GroupBy(i => i).Select(g => new HeldItem(g.Key, Known.Items[g.Key].Tier, g.Count())).ToList(), offer, null);
    }

    private static Offer Cards()
    {
        static OfferedCard Card(int position, string name, string text, int tier, string stat, double amount) =>
            new(name, text, tier, CardKind.Stat, new Dictionary<string, double> { [stat] = amount }) { Position = position };
        return new Offer([Card(1, "Thorns", "+12 Thorns", 1, "thorns", 12), Card(2, "Crit Damage", "+25% Crit Damage", 2, "critdamage", 0.25),
            new OfferedCard("Judgment Arrow", "Proj. Count: 1.0 → 2.3\nProj. Size: 100% → 120%", 2, CardKind.Weapon, new Dictionary<string, double>()) { Position = 3 }], 2, 1) { Banishes = 1 };
    }

    [Fact]
    public void A_run_fills_the_pages_and_its_end_empties_them()
    {
        var model = Model();
        model.Show(new MonitorState("Live", Run(Cards())));
        Assert.Equal("Verdicta", model.RunTitle);
        Assert.Contains(model.ItemRows, i => i is { Name: "Energy Drink", Count: "x3" });
        Assert.True(model.HasPick);
        Assert.Equal(["1", "2", "3"], model.Picks.Select(p => p.Place));
        Assert.Equal("Take 3: Judgment Arrow", model.PickHeadline);
        Assert.Equal("Take this", model.Picks.Single(p => p.Best).Badge);
        Assert.Contains(model.Overview.Problems, p => p.Title.Contains("Brand New White Sneakers"));
        Assert.Contains(model.Overview.Problems, p => p.Title.StartsWith("Double It"));

        model.Show(new MonitorState("No run loaded"));
        Assert.Empty(model.ItemRows);
        Assert.Empty(model.StatRows);
        Assert.False(model.HasPick);
        Assert.Empty(model.Active);
    }

    [Fact]
    public void A_variant_is_neither_held_nor_missing_while_its_original_is_held()
    {
        var model = Model();
        Choose(model, "Verdicta");
        model.Show(new MonitorState("Live", Run()));
        Assert.Contains("For a next run, equip Sword of Damocles in place of Judgment Arrow.", model.Overview.TargetProgress);
        Assert.StartsWith("You have 1 of 9 parts. Missing: Whip,", model.Overview.TargetProgress);
        Assert.DoesNotContain(model.Overview.Parts, p => p.Name == "Sword of Damocles");
    }

    [Fact]
    public void A_weapon_with_no_slot_left_is_not_missing()
    {
        var model = Model();
        Choose(model, "Verdicta");
        var held = Run().Weapons.Count;
        model.Show(SaveData.Parse($$"""{"version":1,"entries":[{"k":"unlocks.weapons","v":"Whip|Aura"},{"k":"unlocks.items","v":"Snowball"},{"k":"run.weaponSlots","v":"{{held}}"}]}""")!);
        model.Show(new MonitorState("Live", Run()));
        Assert.Contains($"Your {held} weapon slots are full, so Whip", model.Overview.TargetProgress);
        Assert.DoesNotContain("Missing: Whip", model.Overview.TargetProgress);
        Assert.DoesNotContain(model.Overview.Parts, p => p.Name == "Whip");
        Assert.False(model.HasWeaponAway);
    }

    [Fact]
    public void Only_changes_are_highlighted_and_only_for_a_while()
    {
        var model = Model();
        model.Show(new MonitorState("Live", Run()));
        Assert.DoesNotContain(model.ItemRows, i => i.Changed);
        model.Show(new MonitorState("Live", Run(null, "Brittle")));
        Assert.Equal(["Brittle"], model.ItemRows.Where(i => i.Changed).Select(i => i.Name));
        _now = _now.AddSeconds(10);
        model.Show(new MonitorState("Live", Run(null, "Brittle")));
        Assert.DoesNotContain(model.ItemRows, i => i.Changed);
    }

    [Fact]
    public void Ideas_stay_put_while_the_build_stays_the_same()
    {
        var model = Model();
        model.Show(new MonitorState("Live", Run()));
        var ideas = model.Ideas;
        model.Show(new MonitorState("Live", Run() with { Gold = 900 }));
        Assert.Same(ideas, model.Ideas);
    }

    [Fact]
    public void Planning_works_without_the_game()
    {
        var model = Model();
        Assert.NotEmpty(model.Ideas);
        model.Choose(model.Ideas[0]);
        Assert.NotEmpty(model.Active);
        // A chosen build is not something the player holds.
        Assert.Equal("", model.Ideas[0].Progress);
        Assert.StartsWith("You start with", model.Overview.TargetProgress);
        Assert.DoesNotContain("You have", model.Overview.TargetProgress);
        Assert.DoesNotContain(model.Overview.LookFor, i => i.Held.StartsWith("You hold"));
        Assert.True(model.HasBuild);
        Assert.Equal(5, model.Overview.Raise.Count);
        Assert.All(model.Overview.Raise, r => Assert.Equal("", r.Now));
        var line = model.BuildLine;
        // Trying a part out leaves the choice alone.
        model.TogglePlanned(Known.Items["Goblin Glue"]);
        Assert.True(model.HasPlan);
        Assert.Contains(model.OneAway, o => o.Title == "Brittle");
        model.Rarity = "Weapons";
        Assert.Equal(70, model.Library.Count);
        model.Rarity = "All rarities";
        model.Search = "slowed enemies take";
        Assert.Equal("Brittle", model.Library.Single().Name);
        model.ClearPlan();
        Assert.Equal(line, model.BuildLine);
    }

    private static void Choose(MainViewModel model, string character)
    {
        model.CharacterIndex = model.CharacterNames.ToList().IndexOf(character);
        model.Choose(model.Shown!.Written[0]);
    }

    [Fact]
    public void The_chosen_build_is_kept_and_every_pick_follows_it()
    {
        var model = Model();
        Assert.True(model.NoPlan);
        model.Show(new MonitorState("Live", Run(Cards())));
        Assert.True(model.NeedsChoice);
        model.Show(new MonitorState("No run loaded"));
        Choose(model, "Verdicta");
        var name = model.Shown!.Written[0].Name;
        Assert.True(model.Shown.Written[0].Chosen);

        // After a restart, and also with an invented build for somebody else.
        var next = Model();
        Assert.Contains(name, next.BuildLine);
        Assert.Equal("Verdicta", next.Shown!.Name);
        next.Show(new MonitorState("Live", Run(Cards())));
        Assert.False(next.NeedsChoice);
        Assert.Equal(name, next.BuildLine);
        next.Show(new MonitorState("No run loaded"));
        next.CharacterIndex = 0;
        var invented = next.Ideas[0];
        next.Choose(invented);
        Assert.Contains(invented.Name, Model().BuildLine);
        next.Show(new MonitorState("Live", Run()));
        Assert.Equal(name, next.BuildLine);
    }

    [Fact]
    public void The_setup_lists_what_to_change_before_a_run()
    {
        var model = Model();
        Choose(model, "Verdicta");
        Assert.Contains("wasn't found", model.Setup.Text);
        model.Show(SaveData.Parse(Save)!);
        Assert.NotEmpty(model.Setup.Groups);
        Assert.DoesNotContain("Damocles", string.Join(" ", model.Setup.Groups.SelectMany(g => g.Rows).Select(r => r.Name + r.Why)));
        model.Show(new MonitorState("Live", Run()));
        Assert.False(model.Setup.Any);
    }

    [Fact]
    public void A_ranked_run_gets_picks_and_a_warning()
    {
        var model = Model();
        Choose(model, "Verdicta");
        model.Show(new MonitorState("Live", Run(Cards()) with { Ranked = true }));
        Assert.True(model.HasPick);
        Assert.True(model.ShowsRankedWarning);
        model.HideRankedWarning();
        Assert.False(model.ShowsRankedWarning);
        // It stays hidden for the rest of the run, also after a moment without data.
        model.Show(new MonitorState("No run loaded"));
        model.Show(new MonitorState("Live", Run() with { Ranked = true, Level = 32 }));
        Assert.False(model.ShowsRankedWarning);
        model.Show(new MonitorState("Live", Run() with { Ranked = true, RunId = 8, Level = 1 }));
        Assert.True(model.ShowsRankedWarning);
        model.HideRankedWarning();
        // The game was started again and counts its runs from the beginning.
        model.Show(new MonitorState("Live", Run() with { Ranked = true, RunId = 8, Level = 0 }));
        Assert.True(model.ShowsRankedWarning);
        model.Show(new MonitorState("Live", Run(Cards())));
        Assert.False(model.ShowsRankedWarning);
    }

    [Fact]
    public void Every_character_keeps_their_build_in_a_run_that_spells_them_in_capitals()
    {
        foreach (var name in Known.Characters.Keys)
        {
            var model = Model();
            Choose(model, name);
            var build = model.Shown!.Written[0].Name;
            model.Show(new MonitorState("Live", Run(Cards()) with { Character = name.ToUpperInvariant() }));
            Assert.Equal(name, model.RunTitle);
            Assert.Equal(build, model.BuildLine);
            Assert.False(model.NeedsChoice);
            Assert.Equal(name, model.Shown!.Name);
        }
    }

    private static Snapshot AtSkulls(double clock, double perSecond) => Run() with
    {
        MapNumber = 1, Health = 190, MapSeconds = clock, TotalDamage = clock * perSecond, Difficulty = 0.1, BonusBosses = 0, BossSkulls = (0, 4), StreetLamps = (1, 8),
    };

    [Fact]
    public void Boss_skulls_and_difficulty_get_an_answer_that_makes_way_for_a_choice()
    {
        var model = Model();
        Choose(model, "Verdicta");
        for (var t = 370; t <= 400; t += 5) model.Show(new MonitorState("Live", AtSkulls(t, 20_000)));
        Assert.True(model.ShowsRisks);
        Assert.Equal(2, model.Risks.Count);
        Assert.All(model.Risks, r => Assert.Contains("yes", r.Headline));
        model.Show(new MonitorState("Live", AtSkulls(401, 20_000) with { Offer = Cards() }));
        Assert.True(model.HasPick);
        Assert.False(model.ShowsRisks);
        // Low health changes the answer at once.
        model.Show(new MonitorState("Live", AtSkulls(402, 20_000) with { Health = 20 }));
        Assert.All(model.Risks, r => Assert.Contains("not now", r.Headline));
        model.Show(new MonitorState("No run loaded"));
        Assert.False(model.ShowsRisks);
    }

    [Fact]
    public void Settings_and_verdicts_survive_a_restart()
    {
        var model = Model();
        model.GoalIndex = 2;
        model.Creative = false;
        model.Judge(model.Featured[0].Key, true);
        var next = Model();
        Assert.Equal(2, next.GoalIndex);
        Assert.False(next.Creative);
        Assert.Equal("Tested", next.Featured[0].Label);
    }

    [Fact]
    public void Characters_show_what_top_players_hold()
    {
        var model = Model();
        model.CharacterIndex = model.CharacterNames.ToList().IndexOf("Professor Mole");
        Assert.StartsWith("Drill", model.Shown!.Top!.Weapons[0].Name);
        // A character with no strong run has no summary, but still has its best runs.
        model.CharacterIndex = model.CharacterNames.ToList().IndexOf("Pink Zeppelin");
        Assert.Equal(3, model.Shown!.TopRuns.Count);
    }

    [Fact]
    public void Builds_show_the_three_best_runs_of_every_character()
    {
        var model = Model();
        foreach (var name in model.CharacterNames)
        {
            model.CharacterIndex = model.CharacterNames.ToList().IndexOf(name);
            var runs = model.Shown!.TopRuns;
            Assert.True(runs.Count == 3, $"{name}: {runs.Count} runs");
            Assert.All(runs, r => Assert.True(r.Weapons.Count > 0 && r.Items.Count > 0, name));
            Assert.StartsWith("1. ", runs[0].Title);
        }
    }

    [Fact]
    public void A_top_run_can_be_copied_and_is_followed_map_by_map()
    {
        var model = Model();
        model.CharacterIndex = model.CharacterNames.ToList().IndexOf("Gumi");
        var run = model.Shown!.TopRuns[0];
        Assert.True(run.HasStages);
        model.Choose(run);
        Assert.True(model.Shown!.TopRuns[0].Chosen);
        Assert.False(model.Shown.TopRuns[1].Chosen);
        Assert.Contains(run.Build.Name, model.BuildLine);
        Assert.True(model.Overview.HasStages);
        // It is kept after a restart.
        Assert.True(Model().Overview.HasStages);
    }

    // An invented player who has little.
    private const string Save = """{"version":1,"entries":[{"k":"unlocks.weapons","v":"Black Hole|Aura"},{"k":"unlocks.items","v":"Lucky Penny|Brittle|Gluttony"},{"k":"unlocks.stat.souls","v":"12000"},{"k":"filter.weaponsOff","v":"Whip"}]}""";

    [Fact]
    public void Unlocks_shape_the_builds()
    {
        var model = Model();
        Assert.False(model.HasCollection);
        Assert.Empty(model.UnlockGroups);
        model.CharacterIndex = model.CharacterNames.ToList().IndexOf("Verdicta");
        Assert.Contains(model.Shown!.Builds[0].Weapons, w => w.Name == "Sword of Damocles");
        model.Show(SaveData.Parse(Save)!);
        Assert.Equal("Unlock these next", model.UnlockGroups[0].Title);
        // This player has no dark matter yet.
        Assert.StartsWith("Save up for ", Assert.Single(model.DarkCards).Headline);
        // It is about a weapon that is still locked, so it comes after the ones that can be played.
        var court = model.Shown!.Written.Single(b => b.Name == "Supreme Court");
        Assert.StartsWith("The build is about Sword of Damocles", court.Needs);
        Assert.False(model.Shown.Written[0].HasNeeds);
        Assert.DoesNotContain(court.Weapons, w => w.Name == "Sword of Damocles");
        Assert.Contains(court.Swaps, s => s.Contains("Judgment Arrow instead of Sword of Damocles"));
        model.Choose(court);
        Assert.True(model.HasKeyMissing);
        model.Choose(model.Shown.Written[0]);
        Assert.False(model.HasKeyMissing);
        Assert.False(model.Shown.IsLocked);
        model.CharacterIndex = model.CharacterNames.ToList().IndexOf("Os");
        Assert.True(model.Shown.IsLocked);
        model.OnlyUnlocked = false;
        model.CharacterIndex = model.CharacterNames.ToList().IndexOf("Verdicta");
        Assert.Contains(model.Shown.Builds[0].Weapons, w => w.Name == "Sword of Damocles");
    }

    // An invented player on the way, with invented numbers.
    private static MainViewModel WithChallenges(MainViewModel model)
    {
        static string Entry(string key, string value) => $$"""{"k":"{{key}}","v":"{{value}}"}""";
        model.Show(SaveData.Parse($$"""{"version":1,"entries":[{{string.Join(",", Entry("unlocks.weapons", "Black Hole|Aura|Drill|Meteor"), Entry("unlocks.items", "Lucky Penny|Discovery|Boss Music|Refund Receipt"),
            Entry("maps.visited", "Medieval Fortress|Coliseum Ruins|Pyramid Necropolis"), Entry("unlocks.superbosses", "Coliseum Ruins"), Entry("filter.itemsOff", "Discovery"), Entry("unlocks.stat.props", "210"),
            Entry("unlocks.stat.souls", "6400"), Entry("tree.layout.v1", @"#2\nMedieval Fortress\tw|Chainsaw\ti|Snowball\nSynthcity\tw|Water Drop\ti|Smite"))}}]}""")!);
        model.Show(new AchievementList([new("A", "Example Done", "Do one thing.", true), new("B", "Example Counted", "Do a thing 100 times.", false, 30, 100)], true, new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc)), "");
        return model;
    }

    [Fact]
    public void Challenges_name_one_to_do_next_and_leave_out_what_is_done()
    {
        Assert.False(Model().Challenges.HasNext);
        var page = WithChallenges(Model()).Challenges;
        Assert.Single(page.Next);
        Assert.Contains("5 of 26 characters and 1 of 2 achievements", page.Source);
        Assert.Contains("the account that played last", page.Source);
        Assert.DoesNotContain(page.Groups.SelectMany(g => g.Rows), r => r.Name is "Example Done" or "Cluckson");
        Assert.Contains(page.Groups.Single(g => g.Title == "Achievements").Rows, r => r.Name == "Example Counted" && r.Percent == 30);
        Assert.True(page.Next[0].Open && !page.Next[0].CanClose);
    }

    [Fact]
    public void An_opened_challenge_stays_open_when_the_game_saves()
    {
        var model = WithChallenges(Model());
        var row = model.Challenges.Groups[0].Rows[1];
        Assert.False(row.Open);
        row.Open = true;
        WithChallenges(model);
        Assert.Equal([row.Name], model.Challenges.Groups.SelectMany(g => g.Rows).Where(r => r.Open).Select(r => r.Name));
    }

    [Fact]
    public void Challenges_without_steam_still_show_the_characters()
    {
        var model = Model();
        model.Show(null, "No file.");
        model.Show(SaveData.Parse("""{"version":1,"entries":[{"k":"unlocks.weapons","v":""},{"k":"unlocks.items","v":""}]}""")!);
        Assert.Equal("No file.", model.Challenges.Problem);
        Assert.True(model.Challenges.HasNext);
        Assert.DoesNotContain(model.Challenges.Groups, g => g.Title == "Achievements");
    }

    [Fact]
    public Task Challenges_draw() => Session.Dispatch(() =>
    {
        var model = WithChallenges(Model());
        var window = new MainWindow { DataContext = model, Width = 1080, Height = 780 };
        window.Show();
        model.Tab = 5;
        Draw(window, "9-challenges");
        model.Show(new AchievementList(Known.Challenges.Achievements.Select(a => new Achievement(a.Id!, a.Name, a.Text!, a.Name.Length % 3 == 0)).ToList(), false, DateTime.UtcNow), "");
        model.Challenges.Groups[0].Rows[1].Open = true;
        window.Height = 7000;
        Draw(window, "9-challenges-all");
        window.Close();
        return true;
    }, CancellationToken.None);

    /// <summary>Draws every page. Set SCREENSHOTS to a folder to keep the pictures.</summary>
    [Fact]
    public async Task Every_page_draws()
    {
        // With GONEXT_FOLDER set, the pictures show the game's icons.
        if (Environment.GetEnvironmentVariable("GONEXT_FOLDER") is { Length: > 0 } game)
            await Session.Dispatch(async () => { await GameIcons.Load(game); return true; }, CancellationToken.None);
        await Session.Dispatch(DrawEveryPage, CancellationToken.None);
    }

    private bool DrawEveryPage()
    {
        var model = Model();
        var window = new MainWindow { DataContext = model, Width = 1080, Height = 780 };
        window.Show();
        Draw(window, "0-no-run");
        Choose(model, "Verdicta");
        model.Tab = 1;
        Draw(window, "2-choose");
        model.Show(new MonitorState("Live", Run()));
        foreach (var (tab, name) in new[] { "1-build", "3-builds", "4-library", "8-characters" }.Select((n, i) => (i, n)))
        {
            model.Tab = tab;
            Draw(window, name);
        }
        // PROGRESS can name a real progress file, to look at the pages with it. The pictures then belong to that player.
        model.Show(SaveData.Parse(Environment.GetEnvironmentVariable("PROGRESS") is { } file ? File.ReadAllText(file) : Save)!);
        foreach (var (tab, name) in new[] { (1, "9-builds-unlocked"), (3, "9-character-unlocked"), (4, "9-unlocks") })
        {
            model.Tab = tab;
            Draw(window, name);
        }
        model.Tab = 0;
        (window.Width, window.Height) = (1080, 1900);
        model.Show(new MonitorState("No run loaded"));
        Draw(window, "2-setup");
        model.Show(new MonitorState("Live", Run()));
        Draw(window, "1-build-whole");
        for (var t = 370; t <= 400; t += 5) model.Show(new MonitorState("Live", AtSkulls(t, 600)));
        (window.Width, window.Height) = (1080, 780);
        Draw(window, "1-build-risks");
        (window.Width, window.Height) = (560, 780);
        Draw(window, "1-build-risks-narrow");
        model.Show(new MonitorState("Live", Run()));
        (window.Width, window.Height) = (700, 1900);
        Draw(window, "1-build-two-columns");
        (window.Width, window.Height) = (1080, 780);
        model.Show(new MonitorState("Live", Run(Cards(), "Brittle")));
        Draw(window, "5-pick");
        model.Show(new MonitorState("Live", Run(Cards(), "Brittle") with { Ranked = true }));
        Draw(window, "5-pick-ranked");
        model.Show(new MonitorState("Live", Run(Cards(), "Brittle")));
        static OfferedCard Item(int position, string name, int price) => new(name, Known.Items[name].Description, Known.Items[name].Tier, CardKind.Item, new Dictionary<string, double>()) { Position = position, Price = price };
        model.Show(new MonitorState("Live", Run(new Offer([Item(1, "Rusty Spoon", 300), Item(2, "Brittle", 450), Item(3, "Gluttony", 3000)], 0, 0) { Kind = ChoiceKind.Merchant }, "Brittle")));
        Assert.StartsWith("Buy ", model.PickHeadline);
        Draw(window, "5-shop");
        model.Show(new MonitorState("Live", Run(Cards(), "Brittle")));
        static OfferedCard Named(string name, CardKind kind, int position) => new(name, "", 0, kind, new Dictionary<string, double>()) { Position = position };
        model.Show(new MonitorState("Live", Run(new Offer([Named("Waist Rope", CardKind.Armor, 1), Named("HP Regen", CardKind.Stat, 2), Named("Crushing Blow", CardKind.Passive, 3)], 1, 1))));
        Draw(window, "5-pick-armor");
        model.Show(new MonitorState("Live", Run(new Offer([Named("+12% Damage, +9% Attack Speed", CardKind.Stat, 1), Named("+9% Range, +10% Dash Distance", CardKind.Stat, 2), Named("+10% Gold Gain", CardKind.Stat, 3)], 0, 0) { Kind = ChoiceKind.Altar })));
        Draw(window, "5-pick-altar");
        static OfferedCard Pair(string name) => new(name, "", Known.Items[name].Tier, CardKind.Pair, new Dictionary<string, double>()) { Price = 120 };
        model.Show(new MonitorState("Live", Run(new Offer([Pair("Resting Bitch Face"), Pair("Energy Drink")], 0, 0)
            { Kind = ChoiceKind.Mixer, Uses = 2, Results = [.. Known.Items.Values.Select(i => new MixResult(i.Name, i.Tier, 1))] })));
        Assert.NotEmpty(model.PickHeadline);
        Draw(window, "5-pick-mixer");
        static BoothItem Made(string id, string name, int rank, int gold, string[] parts, string stat, double amount) =>
            new(id, name, rank, gold, new Dictionary<string, int> { ["Iron"] = 10 }, parts, new Dictionary<string, double> { [stat] = amount });
        BoothItem[] forge = [Made("a", "Iron Plate", 0, 60, [], "damage", 0.1), Made("b", "Iron Core", 1, 120, ["a"], "attackspeed", 0.2), Made("c", "Iron Heart", 2, 300, ["b"], "damage", 0.6)];
        model.Show(new MonitorState("Live", Run(new Offer([.. forge.Select(f => new OfferedCard(f.Name, "", 0, CardKind.Crafted, f.Stats))], 0, 0)
            { Kind = ChoiceKind.PhoneBooth, Booth = new Booth(forge, new Dictionary<string, int> { ["Iron"] = 40 }, false) })));
        Assert.NotEmpty(model.PickHeadline);
        Draw(window, "5-pick-phone-booth");
        (window.Width, window.Height) = (560, 780);
        Draw(window, "6-narrow");
        model.Show(new MonitorState("Unknown game version, so no live data. The library may be out of date.", null, null, true));
        Draw(window, "7-unknown");
        window.Close();
        return true;
    }

    private static void Draw(MainWindow window, string name)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("SCREENSHOTS") is { } folder) frame.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
