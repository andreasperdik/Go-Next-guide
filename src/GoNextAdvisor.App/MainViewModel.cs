using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.App;

public sealed record StatRow(string Name, string Value, bool Changed)
{
    /// <summary>One of the stats the build page says to raise.</summary>
    public bool Raise { get; init; }
}
public sealed record WeaponRow(int Slot, string Name, string Level, bool Changed)
{
    /// <summary>For example "66% of your weapon damage", or empty.</summary>
    public string Share { get; init; } = "";
    public bool HasShare => Share != "";
}
public sealed record ItemRow(string Name, string Count, string Rarity, IBrush Colour, string Description, bool Changed)
{
    /// <summary>The whole name too, because the page shows only the icon.</summary>
    public string Tip => $"{Name}\n\n{Description}";
    public bool Several => Count != "x1";
}
/// <summary>An item or weapon to show as an icon next to a text that names it.</summary>
public sealed record IconRow(string Name, bool IsWeapon)
{
    /// <summary>Skips characters and the player, who have no icon.</summary>
    public static IReadOnlyList<IconRow> Of(IEnumerable<Thing> things) =>
        things.Where(t => t.Kind is ThingKind.Item or ThingKind.Weapon).Distinct().Select(t => new IconRow(t.Name, t.Kind == ThingKind.Weapon)).ToList();
}
public sealed record SynergyRow(string Effect, string Text, string Label)
{
    public IReadOnlyList<IconRow> Icons { get; init; } = [];
}
public sealed record NoteRow(string Title, string Text, IBrush Colour)
{
    public IReadOnlyList<IconRow> Icons { get; init; } = [];
}
/// <summary>An icon on a choice, framed in the rarity of the card.</summary>
public sealed record PickIcon(string Name, bool IsWeapon, IBrush Frame);
/// <param name="Place">The number of the choice on the game's screen.</param>
public sealed record PickRow(string Place, string Name, string Rarity, IBrush Colour, IReadOnlyList<string> Reasons, string Basis, bool Best)
{
    /// <summary>For example "250 gold", or empty.</summary>
    public string Price { get; init; } = "";
    public bool HasPrice => Price != "";
    /// <summary>What the best one is to the player, such as "Take this". Empty for the others.</summary>
    public string Badge { get; init; } = "";
    public bool IsWeapon { get; init; }
    public IReadOnlyList<PickIcon> Icons => (IsWeapon ? [Name] : GameIcons.NamesOn(Name)).Select(n => new PickIcon(n, IsWeapon, Colour)).ToList();
}
public sealed record LibraryRow(string Name, string Rarity, IBrush Colour, string Description, string Fit, bool Planned, bool CanPlan, Thing Thing)
{
    public bool IsWeapon => Thing.Kind == ThingKind.Weapon;
    public bool HasFit => Fit != "";
}

public sealed record PartRow(string Name, IBrush Colour, string Description, bool Held)
{
    /// <summary>What the icon shows, where the name has more in it, such as "Drill 5/7".</summary>
    public string Icon { get; init; } = Name;
    public bool IsWeapon { get; init; }
}
public sealed record UnlockRow(string Name, IBrush Colour, string Kind, string Text, IReadOnlyList<string> Why, string How)
{
    public bool HasText => Text != "";
    public bool IsWeapon => Kind is nameof(UnlockKind.Weapon) or nameof(UnlockKind.Variant);
    public bool HasIcon => IsWeapon || Kind is nameof(UnlockKind.Item) or nameof(UnlockKind.Astronomy);
}
public sealed record UnlockGroup(string Title, IReadOnlyList<UnlockRow> Rows);

/// <summary>A whole build, written by hand or invented.</summary>
public sealed record BuildRow(string Key, string Title, string Label, string LabelHelp, string Idea, string Progress, IReadOnlyList<PartRow> Weapons, IReadOnlyList<PartRow> Items,
    IReadOnlyList<PartRow> Rare, string Stats, IReadOnlyList<string> Steps, string Loop, string Play, string Weak, string Avoid, string Check, IReadOnlyList<Thing> Parts)
{
    /// <summary>What was swapped or can't come up, because of what the player has unlocked.</summary>
    public IReadOnlyList<string> Swaps { get; init; } = [];
    public bool HasSwaps => Swaps.Count > 0;
    /// <summary>What the leaderboard says about a written build.</summary>
    public string Source { get; init; } = "";
    public bool HasSource => Source != "";
    public bool HasIdea => Idea != "";
    public bool HasProgress => Progress != "";
    public bool HasRare => Rare.Count > 0;
    public bool HasLoop => Loop != "";
    public bool HasPlay => Play != "";
    public bool HasAvoid => Avoid != "";
    public bool HasCheck => Check != "";
}

/// <summary>What the top players of one week held with a character.</summary>
public sealed record TopRow(string Source, IReadOnlyList<PartRow> Weapons, IReadOnlyList<PartRow> Items, string Damage, string Best, string Compared)
{
    public bool HasCompared => Compared != "";
}

/// <summary>One character: what they bring, and builds around it.</summary>
public sealed record CharacterCard(string Name, string Idea, string Perks, string Weapon, string PassiveName, string PassiveText, string ActiveName, string ActiveText,
    IReadOnlyList<SynergyRow> Own, TopRow? Top, IReadOnlyList<BuildRow> Builds)
{
    /// <summary>How to unlock the character, or empty.</summary>
    public string Locked { get; init; } = "";
    public bool IsLocked => Locked != "";
    public bool HasTop => Top is not null;
    public bool HasOwn => Own.Count > 0;
}

public sealed record IdeaRow(string Key, string Name, string Label, string LabelHelp, string Parts, string Missing, IReadOnlyList<string> Chain, string Loop, string Check, bool Judged)
{
    public IReadOnlyList<string> Icons { get; init; } = [];
    public bool HasMissing => Missing != "";
    public bool HasLoop => Loop != "";
    public bool HasCheck => Check != "";
}

/// <summary>Everything the window shows. All members are used from the UI thread only.</summary>
public sealed class MainViewModel : INotifyPropertyChanged
{
    private const string AllRarities = "All rarities";
    private static readonly TimeSpan HighlightTime = TimeSpan.FromSeconds(6);

    private readonly Knowledge _knowledge;
    private readonly SynergyEngine _engine;
    private readonly Advisor _advisor;
    private readonly BuildPlanner _planner;
    private readonly BuildReviewer _reviewer;
    private readonly UnlockAdvisor _unlocks;
    private readonly UserData _userData;
    private readonly Action _tryUnknownBuild;
    private readonly Random _random;
    private readonly Func<DateTime> _now;

    private readonly List<Character> _characters;
    private readonly HashSet<Thing> _planned = [];
    private readonly Dictionary<string, (string Value, DateTime Since)> _seen = [];
    private Collection? _collection;
    private MonitorState _state = new("Starting");
    private int? _seenRun;
    private string _buildKey = "", _offerKey = "", _overviewKey = "";
    private string? _firstStat;
    private IReadOnlyList<Thing> _build = [];
    private IReadOnlyList<InventedBuild> _ideas = [], _characterIdeas = [];
    private string _search = "", _rarity = AllRarities;
    private LibraryRow? _libraryChoice;
    private bool _choseInLibrary;
    private int _tab;
    private int _character;

    public event PropertyChangedEventHandler? PropertyChanged;

    public MainViewModel(Knowledge knowledge, UserData userData, Action tryUnknownBuild, Random? random = null, Func<DateTime>? now = null)
    {
        (_knowledge, _userData, _tryUnknownBuild) = (knowledge, userData, tryUnknownBuild);
        (_random, _now) = (random ?? new Random(), now ?? (() => DateTime.UtcNow));
        _engine = new SynergyEngine(knowledge);
        _planner = new BuildPlanner(knowledge, _engine);
        _unlocks = new UnlockAdvisor(knowledge);
        _advisor = new Advisor(knowledge, _engine) { Goal = userData.Settings.Goal, Creative = userData.Settings.Creative };
        _reviewer = new BuildReviewer(knowledge, _engine, _planner, _advisor);
        Featured = knowledge.Builds.Select(FeaturedRow).ToList();
        _characters = [.. knowledge.Characters.Values];
        CharacterNames = _characters.Select(c => c.Name).ToList();
        RebuildAdvice();
    }

    // Status
    public string Status => _state.Status;
    public string? Warning => _state.Warning;
    public bool HasWarning => _state.Warning is not null;
    public bool CanTryUnknownBuild => _state.CanTryUnknownBuild;
    public bool HasRun => _state.Run is not null;
    public bool NoRun => !HasRun;
    public string RunTitle => _state.Run is { } r ? r.Character ?? "Unknown character" : "No live build";
    public string RunFacts => _state.Run is { } r ? $"Level {r.Level}   Map {r.MapNumber}   {r.Health}/{r.MaxHealth} HP   {r.Gold:N0} gold   {r.Kills:N0} kills" : Status;

    // Build page
    public IReadOnlyList<StatRow> StatRows { get; private set; } = [];
    public IReadOnlyList<WeaponRow> WeaponRows { get; private set; } = [];
    public IReadOnlyList<ItemRow> ItemRows { get; private set; } = [];
    public string ItemsTitle => _state.Run is { } r ? $"Items ({r.Items.Sum(i => i.Count)})" : "Items";

    /// <summary>What is missing and what to raise, for the live build or the plan.</summary>
    public OverviewModel Overview { get; private set; } = OverviewModel.Empty;
    public bool HasBuild => HasRun || _planned.Count > 0;
    public string SynergySource => HasRun ? "For your live build" : _planned.Count > 0 ? "For the build you planned" : "Start a run, or plan a build in the library.";
    public IReadOnlyList<SynergyRow> Active { get; private set; } = [];
    public IReadOnlyList<NoteRow> OneAway { get; private set; } = [];
    public IReadOnlyList<NoteRow> WeaponAway { get; private set; } = [];
    public bool HasWeaponAway => WeaponAway.Count > 0;
    public bool HasActive => Active.Count > 0;
    public bool HasOneAway => OneAway.Count > 0;

    // Ideas page
    public IReadOnlyList<BuildRow> Closest { get; private set; } = [];
    public bool HasClosest => Closest.Count > 0;
    public IReadOnlyList<BuildRow> Ideas { get; private set; } = [];
    public IReadOnlyList<IdeaRow> Featured { get; private set; }
    public string IdeasSource => _build.Count > 0 ? (HasRun ? "Built around what you hold now." : "Built around the build you planned.") : "Built from nothing, because no build is loaded.";

    // Characters page
    public IReadOnlyList<string> CharacterNames { get; }
    public CharacterCard? Shown { get; private set; }
    public int CharacterIndex { get => _character; set { if (value >= 0 && _character != value) { _character = value; ShowCharacter(); Changed(); } } }

    // Unlocks page
    public string UnlocksSource { get; private set; } = "The game's progress file wasn't found on this PC, so builds use everything in the game.";
    public IReadOnlyList<UnlockGroup> UnlockGroups { get; private set; } = [];
    public bool HasCollection => _collection is not null;
    /// <summary>Builds only use what the player has unlocked.</summary>
    public bool OnlyUnlocked { get => _userData.Settings.OnlyUnlocked; set => Set(_userData.Settings with { OnlyUnlocked = value }); }
    private Collection? Limit => OnlyUnlocked ? _collection : null;

    // Pick panel
    public bool HasPick { get; private set; }
    /// <summary>Where the game asks, such as "Level up" or "Vault".</summary>
    public string PickPlace { get; private set; } = "";
    public string PickHeadline { get; private set; } = "";
    /// <summary>How sure the pick is, in one line.</summary>
    /// <summary>How long the player's finished runs took.</summary>
    public IReadOnlyList<double> RunMinutes { set => _advisor.RunMinutes = value; }
    public string PickConfidence { get; private set; } = "";
    public bool PickIsGuess { get; private set; }
    public string PickExtras { get; private set; } = "";
    public IReadOnlyList<PickRow> Picks { get; private set; } = [];

    // Library
    public IReadOnlyList<string> Rarities { get; } = [AllRarities, .. Tiers.Items, "Weapons"];
    public IReadOnlyList<LibraryRow> Library { get; private set; } = [];
    /// <summary>The list clears its choice whenever its rows are new, so null keeps the old one.</summary>
    public LibraryRow? LibraryChoice { get => _libraryChoice; set { if (value is not null && _libraryChoice != value) { (_libraryChoice, _choseInLibrary) = (value, true); Changed(); } } }
    public bool HasNoMatches => Library.Count == 0;
    public bool HasPlan => _planned.Count > 0 && !HasRun;
    public string PlanText => $"Planned: {string.Join(", ", _planned.Select(t => t.Name))}";

    public string Search { get => _search; set { if (_search != (value ?? "")) { _search = value ?? ""; ShowLibrary(); } } }
    public string Rarity { get => _rarity; set { if (value is not null && _rarity != value) { _rarity = value; ShowLibrary(); } } }
    public int Tab { get => _tab; set { if (_tab != value) { _tab = value; Changed(); } } }

    // Settings
    public IReadOnlyList<string> Goals { get; } = ["Damage", "Balanced", "Survive"];
    public int GoalIndex { get => (int)_advisor.Goal; set { if (value >= 0) Set(_userData.Settings with { Goal = (Goal)value }); } }
    public bool Creative { get => _advisor.Creative; set => Set(_userData.Settings with { Creative = value }); }
    public bool KeepOnTop { get => _userData.Settings.KeepOnTop; set => Set(_userData.Settings with { KeepOnTop = value }); }

    public void Show(MonitorState state)
    {
        var hadRun = HasRun;
        _state = state;
        if (state.Run is { } run) ShowBuild(run);
        else if (hadRun) (StatRows, WeaponRows, ItemRows) = ([], [], []);

        var key = BuildKey();
        if (key != _buildKey) RebuildAdvice();
        else ShowOverview();
        ShowPick(state.Run);
        foreach (var name in new[] { nameof(Status), nameof(Warning), nameof(HasWarning), nameof(CanTryUnknownBuild), nameof(HasRun), nameof(NoRun), nameof(RunTitle),
                     nameof(RunFacts), nameof(StatRows), nameof(WeaponRows), nameof(ItemRows), nameof(ItemsTitle), nameof(HasPlan), nameof(HasBuild) }) Changed(name);
    }

    /// <summary>Takes in what the player has unlocked, each time the game saved it.</summary>
    public void Show(SaveData save)
    {
        _collection = new Collection(_knowledge, save);
        _planner.Collection = Limit;
        ShowUnlocks(_collection);
        _characterIdeas = [];
        RebuildAdvice();
        Changed(nameof(HasCollection));
    }

    private void ShowUnlocks(Collection mine)
    {
        var tips = _unlocks.Rank(mine);
        var unused = _unlocks.Unused(mine);
        int Count(UnlockKind kind, int all) => all - tips.Count(t => t.Kind == kind);
        string Part(UnlockKind kind, int all, string name) => $"{Count(kind, all)} of {all} {name}";
        var variants = _knowledge.Weapons.Values.Count(w => w.VariantOf is not null);
        UnlocksSource = $"You have {Part(UnlockKind.Weapon, _knowledge.Weapons.Count - variants, "weapons")}, {Part(UnlockKind.Variant, variants, "variants")}, {Part(UnlockKind.Item, _knowledge.Items.Count, "items")}, "
            + $"{Part(UnlockKind.Character, _knowledge.Characters.Count, "characters")} and {Part(UnlockKind.Astronomy, _knowledge.Unlocks.Astronomy.Count, "Astronomy modifiers")}. "
            + "The order leans on what strong leaderboard runs held and on the characters you play most. It is our estimate: good players hold these, which doesn't prove that they make a run good.";
        UnlockRow Row(UnlockTip t) => new(t.Name, t.Thing is { Kind: ThingKind.Item } item ? Colour(item.Tier) : Brushes.White, t.Kind.ToString(), t.Text, t.Why.Where(w => w != "").Take(3).ToList(), t.How);
        IReadOnlyList<UnlockRow> Best(UnlockKind kind, int count) => tips.Where(t => t.Kind == kind && t.Why.Count > 0).Take(count).Select(Row).ToList();
        // At most two of a kind, so that one kind doesn't fill the top.
        var next = tips.Where(t => t.Why.Count > 0).GroupBy(t => t.Kind).SelectMany(g => g.Take(2)).OrderByDescending(t => t.Score).Take(5).Select(Row).ToList();
        UnlockGroups = new UnlockGroup[]
        {
            new("Unlock these next", next), new("You already have these, but don't use them", unused.Take(6).Select(Row).ToList()),
            new("Weapons", Best(UnlockKind.Weapon, 6)), new("Weapon variants", Best(UnlockKind.Variant, 6)), new("Items", Best(UnlockKind.Item, 12)),
            new("Characters", Best(UnlockKind.Character, 12)), new("Astronomy", Best(UnlockKind.Astronomy, 9)),
        }.Where(g => g.Rows.Count > 0).ToList();
        Changed(nameof(UnlocksSource));
        Changed(nameof(UnlockGroups));
    }

    public void TryUnknownBuild() => _tryUnknownBuild();

    public void SurpriseMe()
    {
        _ideas = _planner.Invent(_build, 3, Creative, _random, _userData.VerdictOn);
        ShowIdeas();
    }

    /// <summary>Plans a whole build, so the other pages show how its parts work together.</summary>
    public void PlanBuild(BuildRow build)
    {
        _planned.Clear();
        _planned.UnionWith(build.Parts);
        RebuildAdvice();
        Tab = 0;
    }

    public void Judge(string key, bool worked)
    {
        _userData.Judge(key, worked);
        // The label changes in place, so the idea doesn't jump away under the mouse.
        _ideas = _ideas.Select(i => i.Key == key ? i with { Certainty = worked ? Certainty.Tested : Certainty.Failed } : i).ToList();
        _characterIdeas = _characterIdeas.Select(i => i.Key == key ? i with { Certainty = worked ? Certainty.Tested : Certainty.Failed } : i).ToList();
        Featured = _knowledge.Builds.Select(FeaturedRow).ToList();
        ShowIdeas();
        ShowCharacter();
        Changed(nameof(Featured));
    }

    public void TogglePlanned(Thing thing)
    {
        if (!_planned.Remove(thing)) _planned.Add(thing);
        RebuildAdvice();
    }

    /// <summary>Plans what the shown character starts a run with.</summary>
    public void PlanCharacter()
    {
        _planned.Clear();
        _planned.UnionWith(_knowledge.StartOf(_characters[_character]));
        RebuildAdvice();
        Tab = 0;
    }

    public void ClearPlan()
    {
        _planned.Clear();
        RebuildAdvice();
    }

    private void Set(Settings settings)
    {
        if (settings == _userData.Settings) return;
        _userData.Change(settings);
        (_advisor.Goal, _advisor.Creative) = (settings.Goal, settings.Creative);
        _planner.Collection = Limit;
        _offerKey = "";
        ShowPick(_state.Run);
        _characterIdeas = [];
        RebuildAdvice();
        foreach (var name in new[] { nameof(GoalIndex), nameof(Creative), nameof(KeepOnTop), nameof(OnlyUnlocked) }) Changed(name);
    }

    private void ShowBuild(Snapshot run)
    {
        // Nothing counts as changed when a run has just been loaded.
        var first = _seenRun != run.RunId;
        if (first) _seen.Clear();
        _seenRun = run.RunId;
        if (first && _characters.FindIndex(c => c.Name == run.Character) is >= 0 and var live) CharacterIndex = live;
        var now = _now();
        bool Fresh(string key, string value)
        {
            if (!_seen.TryGetValue(key, out var old) || old.Value != value) _seen[key] = old = (value, first ? DateTime.MinValue : now);
            return now - old.Since < HighlightTime;
        }

        StatRows = Stats.All.Select(s => (s.Name, Value: s.Format(run.Shown.GetValueOrDefault(s.Key, run.Stats[s.Key])))).Select(s => new StatRow(s.Name, s.Value, Fresh("s:" + s.Name, s.Value))).ToList();
        var weaponDamage = run.Weapons.Sum(w => w.Damage);
        WeaponRows = run.Weapons.Select(w => new WeaponRow(w.Slot, w.Name, $"Level {w.Level} of {w.MaxLevel}", Fresh("w:" + w.Slot, w.Name + w.Level))
        {
            Share = weaponDamage > 0 ? $"{100 * w.Damage / weaponDamage:0}% of your weapon damage" : "",
        }).ToList();
        ItemRows = run.Items.OrderByDescending(i => i.Tier).ThenBy(i => i.Name).Select(i => new ItemRow(i.Name, $"x{i.Count}", Tiers.Items[i.Tier], Colour(i.Tier),
            _knowledge.Items.GetValueOrDefault(i.Name)?.Description ?? "This item is not in the library yet.", Fresh("i:" + i.Name, i.Count.ToString()))).ToList();
    }

    private string BuildKey() => _state.Run is { } r
        ? $"{r.RunId}|{string.Join(",", r.Items.Select(i => i.Name + i.Count))}|{string.Join(",", r.Weapons.Select(w => w.Type))}|{string.Join(",", _advisor.BuildOf(r).Where(t => t.Kind == ThingKind.Player).SelectMany(t => t.Gives.Keys))}"
        : "plan|" + string.Join(",", _planned.Select(t => t.Key));

    private void RebuildAdvice()
    {
        _buildKey = BuildKey();
        _build = _state.Run is { } run ? _advisor.BuildOf(run) : _planned.ToList();

        // Only a run has a target: a plan is one already. Without a held part of it, any build would do.
        _advisor.Target = _state.Run?.Character is { } playing
            ? _knowledge.CharacterBuilds.Where(b => b.Character == playing).MaxBy(b => _planner.ProgressOf(Adapted(b), _build).Share)
            : null;

        Active = EffectLine.Group(_engine.LinksWithin(_build)).OrderBy(l => l.From.Any(f => f.Kind == ThingKind.Player)).ThenByDescending(l => l.To.Count)
            .Select(l => new SynergyRow(Capital(l.Tag.Name), l.Text, l.EvidenceLabel != "" ? l.EvidenceLabel : l.Sure ? "Likely" : "Wild idea") { Icons = IconRow.Of(l.From.Concat(l.To)) }).ToList();
        OneAway = _engine.OneAway(_build, 8).Select(FitRow).ToList();
        WeaponAway = _build.Count(t => t.Kind == ThingKind.Weapon) < SynergyEngine.WeaponSlots ? _engine.OneAway(_build, 5, weapons: true).Select(FitRow).ToList() : [];
        foreach (var name in new[] { nameof(SynergySource), nameof(Active), nameof(OneAway), nameof(HasActive), nameof(HasOneAway), nameof(WeaponAway), nameof(HasWeaponAway),
                     nameof(HasPlan), nameof(PlanText) }) Changed(name);
        _overviewKey = "";
        ShowOverview();
        SurpriseMe();
        ShowLibrary();
        ShowCharacter();
    }

    /// <summary>Reviews the build again when something changed that the advice depends on. Stats move all the time, so small steps don't count.</summary>
    private void ShowOverview()
    {
        if (_state.Run is not { } live)
        {
            _firstStat = null;
            Overview = _planned.Count == 0 ? OverviewModel.Empty : Look(BuildReviewer.AsRun(_planned));
        }
        else
        {
            var all = live.Weapons.Sum(w => w.Damage);
            var key = $"{live.MaxHealth / 10}|{Math.Round(4.0 * live.Health / Math.Max(1, live.MaxHealth))}|{live.Level}|{string.Join(",", live.Stats.Values.Select(v => Math.Round(v, 1)))}|{string.Join(",", live.Weapons.Select(w => $"{w.Level}:{(all > 0 ? Math.Round(10 * w.Damage / all) : 0)}"))}";
            if (key != _overviewKey)
            {
                _overviewKey = key;
                Overview = Look(live);
            }
            var raise = Overview.Raise.Select(r => r.Name).ToHashSet();
            StatRows = StatRows.Select(r => r with { Raise = raise.Contains(r.Name) }).ToList();
        }
        Changed(nameof(Overview));
        Changed(nameof(HasBuild));
    }

    private OverviewModel Look(Snapshot run)
    {
        var review = _reviewer.Review(run, _firstStat);
        if (HasRun) _firstStat = review.Raise.FirstOrDefault()?.Stat.Key;
        // Not proven, and the page says so: this is what good players hold, or our own idea.
        var source = review.Target is { } target ? _planner.Adapt(_knowledge.Characters[target.Character], PartsOf(target)).Swaps.Count > 0
            ? "Changed to fit what you have unlocked. Nobody has tested this version." : SourceOf(target) : "";
        return OverviewModel.Of(review, run, HasRun, source, t => t.Kind == ThingKind.Weapon ? Brushes.White : Colour(t.Tier), BadBrush);
    }

    private static NoteRow FitRow(Fit fit) => new(fit.Thing.Name,
        string.Join(" ", fit.Links.DistinctBy(l => (l.Tag, l.From == fit.Thing)).Take(2).Select(l => l.Explanation)),
        fit.Thing.Kind == ThingKind.Weapon ? Brushes.White : Colour(fit.Thing.Tier)) { Icons = IconRow.Of([fit.Thing]) };

    private void ShowCharacter()
    {
        var character = _characters[_character];
        if (_characterIdeas.FirstOrDefault()?.Character != character)
            // The same character always shows the same idea, so it can be found again. "Surprise me" makes new ones.
            _characterIdeas = _planner.Invent(_knowledge.StartOf(character), 1, Creative, new Random(_character), _userData.VerdictOn);
        var perks = character.Perks.Select(p => (p.Key, p.Value)).Select(p => p.Key switch
        {
            "hp" => Percent("max HP", p.Value - 1), "attackSpeed" => Percent("attack speed", p.Value - 1), "damage" => Percent("damage", p.Value - 1),
            "moveSpeed" => Percent("move speed", p.Value - 1), "luck" => Percent("luck", p.Value), "dashDistanceBonus" => Percent("dash distance", p.Value),
            "extraWeaponLevels" => p.Value > 0 ? $"weapons go {p.Value:0} levels higher" : null, _ => null,
        }).OfType<string>().ToList();
        Shown = new CharacterCard(character.Name, _knowledge.Plans.GetValueOrDefault(character.Name)?.Idea ?? "", perks.Count > 0 ? Capital(string.Join(", ", perks)) : "No stat bonuses",
            _knowledge.StartWeapon(character.Name).Name, Knowledge.TitleCase(character.Passive.Name), character.Passive.Text, Knowledge.TitleCase(character.Active.Name), character.Active.Text,
            EffectLine.Group(_engine.LinksWithin(_knowledge.StartOf(character))).Select(l => new SynergyRow(Capital(l.Tag.Name), l.Text, l.EvidenceLabel != "" ? l.EvidenceLabel : l.Sure ? "Likely" : "Wild idea") { Icons = IconRow.Of(l.From.Concat(l.To)) }).ToList(),
            TopOf(character),
            [.. _knowledge.CharacterBuilds.Where(b => b.Character == character.Name).Select(WrittenRow), .. _characterIdeas.Select(InventedRow)])
        {
            Locked = _collection is { } mine && !mine.CanPlay(character.Name) && mine.GateOf(character.Name) is { } gate ? $"Locked. {mine.HowTo(gate)}" : "",
        };
        Changed(nameof(Shown));

        static string? Percent(string name, double value) => Math.Abs(value) < 0.001 ? null : $"{(value > 0 ? "+" : "\u2212")}{Math.Abs(value) * 100:0}% {name}";
    }

    private TopRow? TopOf(Character character)
    {
        if (_knowledge.Top is not { } board || board.Characters.GetValueOrDefault(character.Name) is not { Runs: > 0 } top) return null;
        PartRow Part(string name, string text, string help, bool weapon = false) => (!weapon ? _knowledge.Items.GetValueOrDefault(name) : null) is { } item
            ? new(text, Colour(item.Tier), $"{help}\n\n{item.Description}", _build.Contains(item)) { Icon = name }
            : new(text, Brushes.White, _knowledge.HeldWeapon(name, name)?.Description ?? "", _build.Any(b => b.Name == name)) { Icon = name, IsWeapon = true };
        var best = top.BestRuns?.FirstOrDefault();
        var written = _knowledge.CharacterBuilds.FirstOrDefault(b => b.Character == character.Name);
        var unused = written is null || !top.EnoughRuns ? [] : written.Weapons.Skip(1).Where(w => !top.Weapons.Any(t => t.Name == w)).ToList();
        return new TopRow(
            $"{top.Runs} strong {(top.Runs == 1 ? "run" : "runs")} ({board.StrongRun}), {board.Board}, read {board.Read}." + (top.EnoughRuns ? "" : " Too few to say much, so take these as examples."),
            top.Weapons.Select(w => Part(w.Name, $"{w.Name} {w.Runs}/{w.Of}", "", weapon: true)).ToList(),
            top.MostCopied.Select(i => Part(i.Name, i.Name, $"Held in {i.Runs} of {top.Runs} runs.")).ToList(),
            string.Join(", ", top.DamageShare.Select(d => $"{d.Name} {d.Share * 100:0}%")),
            best is null ? "" : $"{best.Kills:N0} kills in {best.Minutes} minutes with {string.Join(", ", best.Weapons.Select(w => $"{w.Key} (level {w.Value})"))}",
            unused.Count == 0 ? "" : $"These runs rarely hold {string.Join(", ", unused)}, which the written build below uses.");
    }

    private void ShowIdeas()
    {
        Ideas = _ideas.Select(InventedRow).ToList();
        // A build for another character can't be reached in this run.
        var character = _build.FirstOrDefault(t => t.Character is not null)?.Character;
        Closest = _build.Any(t => t.Kind != ThingKind.Player && t.Kind != ThingKind.Character)
            ? _knowledge.CharacterBuilds.Where(b => character is null || b.Character == character).Select(b => (Build: b, _planner.ProgressOf(Adapted(b), _build).Share))
                .OrderByDescending(b => b.Share).Take(3).Where(b => b.Share > 0).Select(b => WrittenRow(b.Build)).ToList()
            : [];
        Changed(nameof(Closest));
        Changed(nameof(HasClosest));
        Changed(nameof(Ideas));
        Changed(nameof(IdeasSource));
    }

    private List<Thing> PartsOf(WrittenBuild build) =>
        [.. build.Weapons.Select(n => _knowledge.Weapons.Values.First(w => w.Name == n)), .. build.Items.Select(n => _knowledge.Items[n])];

    private IReadOnlyList<Thing> Adapted(WrittenBuild build) => _planner.Adapt(_knowledge.Characters[build.Character], PartsOf(build)).Parts;

    private static string SourceOf(WrittenBuild build) => (build.Source, build.Board) switch
    {
        ("Top players", { } b) => $"Made from what top players hold. {b.AllWeapons} of {b.StrongRuns} strong runs held all of these weapons.",
        ("Few runs", { } b) => $"Only {b.StrongRuns} strong {(b.StrongRuns == 1 ? "run" : "runs")} to learn from, so this is partly our own idea.",
        ("Own idea", _) => "Our own idea. The leaderboard doesn't back it.",
        _ => "",
    };

    private BuildRow WrittenRow(WrittenBuild build)
    {
        var character = _knowledge.Characters[build.Character];
        var key = InventedBuild.KeyOf([build.Character, .. PartsOf(build).Select(p => p.Key)]);
        var (parts, swaps) = _planner.Adapt(character, PartsOf(build));
        var notes = swaps.Select(s => s.Instead is null ? $"{s.Locked.Name} is still locked for you, and nothing you have takes its place." : $"{s.Instead.Name} instead of {s.Locked.Name}, which is still locked for you. {s.Why}".Trim()).ToList();
        if (Limit is { } mine && parts.Where(p => !mine.CanAppear(p, character)).Select(p => p.Name).ToList() is { Count: > 0 } off)
            notes.Add($"Switched off in your runs: {string.Join(", ", off)}. Turn {(off.Count == 1 ? "it" : "them")} on under Unlocks in the game.");
        // A step about a part that was swapped out would explain something that isn't there.
        var steps = build.Steps.Where(step => !swaps.Any(s => step.Contains(s.Locked.Name, StringComparison.OrdinalIgnoreCase))).ToList();
        return RowOf(key, $"{build.Character}: {build.Name}", _userData.VerdictOn(key) ?? (build.Label == "Likely" ? Certainty.Likely : Certainty.WildIdea), character,
            parts, build.Rare.Select(n => _knowledge.Items[n]).Where(i => Limit?.CanAppear(i, character) != false), build.Stats, build.Why) with
        {
            Source = swaps.Count == 0 ? SourceOf(build) : build.Source == "Own idea" ? "Our own idea, changed to fit what you have unlocked." : "Based on what top players hold, changed to fit what you have unlocked. Nobody has tested this version.", Swaps = notes, Idea = build.Idea, Steps = steps, Play = build.Play, Weak = build.Weak, Avoid = string.Join(" ", build.Avoid.Select(a => build.Why?.GetValueOrDefault(a) is { } reason ? $"{a}: {reason}" : $"{a}.")), Check = build.Check,
        };
    }

    private BuildRow InventedRow(InventedBuild plan) =>
        RowOf(plan.Key, $"{plan.Character.Name}: {plan.Name}", plan.Certainty, plan.Character, [.. plan.Weapons, .. plan.Items], plan.Rare, plan.Stats) with
        {
            Steps = plan.Steps.Select(s => s.EvidenceLabel == "" ? s.Text : $"{s.Text} ({s.EvidenceLabel})").ToList(),
            Loop = plan.Loop.Count > 0 ? $"It feeds itself: {string.Join(" → ", plan.Loop.Append(plan.Loop[0]).Select(t => t.Name))}" : "",
            Weak = plan.Weak,
            Avoid = string.Join(", ", plan.Avoid.Select(c => c.A.Kind == ThingKind.Item ? c.A.Name : c.B.Name).Distinct()),
        };

    /// <summary>A variant is chosen before a run, so one that is missing now can't come up while its original is held, or the other way round.</summary>
    private string InPlace(IEnumerable<Thing> needed) => string.Concat(needed.Select(n => (Needed: n, Held: _build.FirstOrDefault(n.SameSlotAs))).Where(p => p.Held is not null)
        .Select(p => $". This run has {p.Held!.Name} in place of {p.Needed.Name}. You choose between them before a run."));

    private BuildRow RowOf(string key, string title, Certainty certainty, Character character, IReadOnlyList<Thing> parts, IEnumerable<Thing> rare, IReadOnlyList<string> stats,
        IReadOnlyDictionary<string, string>? why = null)
    {
        var (label, help) = LabelOf(certainty);
        var progress = _planner.ProgressOf(parts, _build);
        PartRow Part(Thing t) => new(t.Name, t.Kind == ThingKind.Weapon ? Brushes.White : Colour(t.Tier), why?.GetValueOrDefault(t.Name) is { } reason ? $"{reason}\n\n{t.Description}" : t.Description, _build.Contains(t)) { IsWeapon = t.Kind == ThingKind.Weapon };
        return new BuildRow(key, title, label, help, "", progress.Have.Count == 0 ? "" : $"{(HasRun ? "You have" : "Your plan has")} {progress.Have.Count} of {parts.Count}. Missing: {(progress.Need.Count == 0 ? "nothing" : string.Join(", ", progress.Need.Select(t => t.Name)))}{InPlace(progress.Need)}",
            parts.Where(p => p.Kind == ThingKind.Weapon).Select(Part).ToList(), parts.Where(p => p.Kind == ThingKind.Item).Select(Part).ToList(), rare.Select(Part).ToList(),
            string.Join(", then ", stats.Select(s => Stats.ByKey[s].Name.ToLowerInvariant())), [], "", "", "", "", "", [.. _knowledge.StartOf(character).Where(t => t.Kind == ThingKind.Character), .. parts]);
    }

    private IdeaRow FeaturedRow(FeaturedBuild build)
    {
        var key = InventedBuild.KeyOf(build.Items);
        return Row(key, build.Name, _userData.VerdictOn(key) ?? Certainty.WildIdea, build.Items.Select(i => _knowledge.Items[i]).ToList(), [build.Idea], "", $"Check in the game: {build.Check}");
    }

    private IdeaRow Row(string key, string name, Certainty certainty, IReadOnlyList<Thing> things, IReadOnlyList<string> chain, string loop, string check)
    {
        var missing = _build.Count == 0 ? [] : things.Where(t => !_build.Contains(t)).Select(t => t.Name).ToList();
        var (label, help) = LabelOf(certainty);
        return new IdeaRow(key, name, label, help, string.Join(" + ", things.Select(t => t.Name)),
            missing.Count > 0 ? $"You still need: {string.Join(", ", missing)}" : "", chain, loop, check, certainty is Certainty.Tested or Certainty.Failed) { Icons = things.Select(t => t.Name).ToList() };
    }

    private static (string Label, string Help) LabelOf(Certainty certainty) => certainty switch
        {
        Certainty.Tested => ("Tested", "You marked it as working"),
        Certainty.Failed => ("Didn't work", "You marked it as not working"),
        Certainty.Confirmed => ("Confirmed", "Every link in it was found in the game's code"),
        Certainty.Likely => ("Likely", "The texts say so directly, but nobody has tried it"),
        _ => ("Wild idea", "It depends on something the texts don't say"),
    };

    private void ShowPick(Snapshot? run)
    {
        // Gold and weapon damage change all the time in a fight, but the game stands still during a choice.
        var key = run?.Offer is { } o ? $"{_buildKey}|{o.Kind}|{o.TakeAll}|{o.Rerolls}|{run.Gold}|{run.Health}/{run.MaxHealth}|{string.Join("|", o.Cards.Select(c => $"{c.Position}{c.Name}{c.Tier}{c.Price}{c.Description}"))}" : "";
        if (key == _offerKey && HasPick == (key != "")) return;
        _offerKey = key;
        HasPick = key != "";
        if (run?.Offer is { } offer)
        {
            var advice = _advisor.Advise(offer, run);
            PickPlace = offer.Kind switch { ChoiceKind.LevelUp => "Level up", ChoiceKind.Altar => "Altar blessing", _ => offer.Kind.ToString() };
            PickHeadline = advice.Headline;
            PickConfidence = advice.Confidence;
            PickIsGuess = advice.IsGuess;
            PickExtras = string.Join("   ", new[] { (offer.Kind is ChoiceKind.LevelUp or ChoiceKind.Vault, $"Rerolls left: {offer.Rerolls}"), (offer.Kind == ChoiceKind.LevelUp, $"Skips left: {offer.Skips}"),
                (offer.Banishes is not null, $"Banishes left: {offer.Banishes}"), (offer.HasMysteryCard, "There is also a face-down card") }.Where(e => e.Item1).Select(e => e.Item2));
            // Shown in the game's order, so each number is the one to press.
            var best = advice.SuggestReroll || !advice.TakeOne ? null : advice.Picks[0];
            Picks = advice.Picks.OrderBy(p => p.Position).Select(p => new PickRow($"{p.Position}", p.Name, p.Kind is CardKind.HeldWeapon or CardKind.Pact ? "" : Tiers.Items[p.Tier],
                p.Kind is CardKind.HeldWeapon or CardKind.Pact ? Brushes.White : Colour(p.Tier), p.Reasons, p.Basis, advice.TakeAll || p == best)
            {
                IsWeapon = p.Kind is CardKind.Weapon or CardKind.HeldWeapon,
                Price = p.Price switch { null => "", 0 => "Free", { } gold => $"{gold:N0} gold{(p.TooExpensive ? ", too expensive now" : "")}" },
                Badge = advice.TakeAll ? "Take this" : p == best ? advice.IsGuess ? "Take this (a guess)" : "Take this" : "",
            }).ToList();
        }
        else (PickPlace, PickHeadline, PickConfidence, PickIsGuess, PickExtras, Picks) = ("", "", "", false, "", []);
        foreach (var name in new[] { nameof(HasPick), nameof(PickPlace), nameof(PickHeadline), nameof(PickConfidence), nameof(PickIsGuess), nameof(PickExtras), nameof(Picks) }) Changed(name);
    }

    private void ShowLibrary()
    {
        var things = _rarity == "Weapons" ? _knowledge.Weapons.Values
            : _knowledge.Items.Values.Where(i => _rarity == AllRarities || Tiers.Items[i.Tier] == _rarity);
        var rows = things.Where(t => _search.Trim() == "" || t.Name.Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase) || t.Description.Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(t => (Thing: t, Fit: _build.Count == 0 ? null : _engine.FitFor(t, _build)));
        if (_build.Count > 0) rows = rows.OrderByDescending(r => r.Fit!.Value);
        Library = rows.Select(r => new LibraryRow(r.Thing.Name, r.Thing.Kind == ThingKind.Weapon ? "Weapon" : Tiers.Items[r.Thing.Tier],
            r.Thing.Kind == ThingKind.Weapon ? Brushes.LightGray : Colour(r.Thing.Tier),
            r.Thing.Description != "" ? r.Thing.Description : "The game writes this text while it runs, so it isn't stored here.",
            FitText(r.Fit), _planned.Contains(r.Thing), !HasRun, r.Thing)).ToList();
        _libraryChoice = (_choseInLibrary ? Library.FirstOrDefault(r => r.Thing == _libraryChoice?.Thing) : null) ?? Library.FirstOrDefault();
        foreach (var name in new[] { nameof(Library), nameof(HasNoMatches), nameof(LibraryChoice) }) Changed(name);
    }

    private static string FitText(Fit? fit) => fit switch
    {
        null => "",
        { DoesNothing: true } => $"Does nothing in your build: it needs {string.Join(" and ", fit.MissingNeeds)}.",
        { Conflicts.Count: > 0 } => fit.Conflicts[0].Explanation,
        { Links.Count: > 0 } => fit.Links[0].Explanation,
        _ => "",
    };

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];
    private static readonly IBrush[] TierBrushes = Tiers.Colours.Select(RarityColour.Readable).ToArray();
    private static readonly IBrush BadBrush = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse("#FF9B8F"));
    private static IBrush Colour(int tier) => TierBrushes[Math.Clamp(tier, 0, TierBrushes.Length - 1)];
    private void Changed([CallerMemberName] string name = "") => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
