using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.App;

public sealed record StatRow(string Name, string Value, bool Changed);
public sealed record WeaponRow(int Slot, string Name, string Level, bool Changed);
public sealed record ItemRow(string Name, string Count, string Rarity, IBrush Colour, string Description, bool Changed);
public sealed record SynergyRow(string Effect, string Text, string Label);
public sealed record NoteRow(string Title, string Text, IBrush Colour);
public sealed record PickRow(string Place, string Name, string Rarity, IBrush Colour, IReadOnlyList<string> Reasons, string Basis, bool Best);
public sealed record LibraryRow(string Name, string Rarity, IBrush Colour, string Description, string Fit, bool Planned, bool CanPlan, Thing Thing);

public sealed record IdeaRow(string Key, string Name, string Label, string LabelHelp, string Parts, string Missing, IReadOnlyList<string> Chain, string Loop, string Check, bool Judged)
{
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
    private readonly UserData _userData;
    private readonly Action _tryUnknownBuild;
    private readonly Random _random;
    private readonly Func<DateTime> _now;

    private readonly HashSet<Thing> _planned = [];
    private readonly Dictionary<string, (string Value, DateTime Since)> _seen = [];
    private MonitorState _state = new("Starting");
    private int? _seenRun;
    private string _buildKey = "", _offerKey = "";
    private IReadOnlyList<Thing> _build = [];
    private IReadOnlyList<Idea> _ideas = [];
    private string _search = "", _rarity = AllRarities;
    private int _tab;

    public event PropertyChangedEventHandler? PropertyChanged;

    public MainViewModel(Knowledge knowledge, UserData userData, Action tryUnknownBuild, Random? random = null, Func<DateTime>? now = null)
    {
        (_knowledge, _userData, _tryUnknownBuild) = (knowledge, userData, tryUnknownBuild);
        (_random, _now) = (random ?? new Random(), now ?? (() => DateTime.UtcNow));
        _engine = new SynergyEngine(knowledge);
        _advisor = new Advisor(knowledge, _engine) { Goal = userData.Settings.Goal, Creative = userData.Settings.Creative };
        Featured = knowledge.Builds.Select(FeaturedRow).ToList();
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

    // Synergies page
    public string SynergySource => HasRun ? "For your live build" : _planned.Count > 0 ? "For the items you planned in the library" : "Start a run, or plan a build in the library, to see how its parts work together.";
    public IReadOnlyList<SynergyRow> Active { get; private set; } = [];
    public IReadOnlyList<NoteRow> OneAway { get; private set; } = [];
    public IReadOnlyList<NoteRow> Problems { get; private set; } = [];
    public bool HasProblems => Problems.Count > 0;
    public bool HasActive => Active.Count > 0;
    public bool HasOneAway => OneAway.Count > 0;

    // Ideas page
    public IReadOnlyList<IdeaRow> Ideas { get; private set; } = [];
    public IReadOnlyList<IdeaRow> Featured { get; private set; }
    public string IdeasSource => _build.Count > 0 ? (HasRun ? "Built around what you hold now." : "Built around the items you planned.") : "Built from nothing, because no build is loaded.";

    // Pick panel
    public bool HasPick { get; private set; }
    public string PickHeadline { get; private set; } = "";
    public string PickExtras { get; private set; } = "";
    public IReadOnlyList<PickRow> Picks { get; private set; } = [];

    // Library
    public IReadOnlyList<string> Rarities { get; } = [AllRarities, .. Tiers.Items, "Weapons"];
    public IReadOnlyList<LibraryRow> Library { get; private set; } = [];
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
        ShowPick(state.Run);
        foreach (var name in new[] { nameof(Status), nameof(Warning), nameof(HasWarning), nameof(CanTryUnknownBuild), nameof(HasRun), nameof(NoRun), nameof(RunTitle),
                     nameof(RunFacts), nameof(StatRows), nameof(WeaponRows), nameof(ItemRows), nameof(ItemsTitle), nameof(HasPlan) }) Changed(name);
    }

    public void TryUnknownBuild() => _tryUnknownBuild();

    public void SurpriseMe()
    {
        _ideas = _engine.Invent(_build, 4, Creative, _random, _userData.VerdictOn);
        ShowIdeas();
    }

    public void Judge(string key, bool worked)
    {
        _userData.Judge(key, worked);
        // The label changes in place, so the idea doesn't jump away under the mouse.
        _ideas = _ideas.Select(i => i.Key == key ? i with { Certainty = worked ? Certainty.Tested : Certainty.Failed } : i).ToList();
        Featured = _knowledge.Builds.Select(FeaturedRow).ToList();
        ShowIdeas();
        Changed(nameof(Featured));
    }

    public void TogglePlanned(Thing thing)
    {
        if (!_planned.Remove(thing)) _planned.Add(thing);
        RebuildAdvice();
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
        _offerKey = "";
        ShowPick(_state.Run);
        RebuildAdvice();
        foreach (var name in new[] { nameof(GoalIndex), nameof(Creative), nameof(KeepOnTop) }) Changed(name);
    }

    private void ShowBuild(Snapshot run)
    {
        // Nothing counts as changed when a run has just been loaded.
        var first = _seenRun != run.RunId;
        if (first) _seen.Clear();
        _seenRun = run.RunId;
        var now = _now();
        bool Fresh(string key, string value)
        {
            if (!_seen.TryGetValue(key, out var old) || old.Value != value) _seen[key] = old = (value, first ? DateTime.MinValue : now);
            return now - old.Since < HighlightTime;
        }

        StatRows = Stats.All.Select(s => (s.Name, Value: s.Format(run.Stats[s.Key]))).Select(s => new StatRow(s.Name, s.Value, Fresh("s:" + s.Name, s.Value))).ToList();
        WeaponRows = run.Weapons.Select(w => new WeaponRow(w.Slot, w.Name, $"Level {w.Level} of {w.MaxLevel}", Fresh("w:" + w.Slot, w.Name + w.Level))).ToList();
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

        Active = EffectLine.Group(_engine.LinksWithin(_build)).OrderBy(l => l.From.Any(f => f.Kind == ThingKind.Player)).ThenByDescending(l => l.To.Count)
            .Select(l => new SynergyRow(Capital(l.Tag.Name), l.Text, l.Sure ? "Likely" : "Wild idea")).ToList();
        OneAway = _engine.OneAway(_build, 8).Select(f => new NoteRow(f.Thing.Name,
            string.Join(" ", f.Links.DistinctBy(l => (l.Tag, l.From == f.Thing)).Take(2).Select(l => l.Explanation)), Colour(f.Thing.Tier))).ToList();
        var bad = BadBrush;
        Problems = _engine.ConflictsWithin(_build).Select(c => new NoteRow($"{c.A.Name} and {c.B.Name}", c.Explanation, bad))
            .Concat(_build.Select(t => (Thing: t, Missing: _engine.MissingNeeds(t, _build))).Where(t => t.Missing.Count > 0)
                .Select(t => new NoteRow(t.Thing.Name, $"Does nothing yet. It needs {string.Join(" and ", t.Missing)}.", bad))).ToList();
        foreach (var name in new[] { nameof(SynergySource), nameof(Active), nameof(OneAway), nameof(Problems), nameof(HasProblems), nameof(HasActive), nameof(HasOneAway),
                     nameof(HasPlan), nameof(PlanText) }) Changed(name);
        SurpriseMe();
        ShowLibrary();
    }

    private void ShowIdeas()
    {
        Ideas = _ideas.Select(i => Row(i.Key, i.Name, i.Certainty, i.Things, EffectLine.Group(i.Links).Select(l => l.Text).ToList(),
            i.Loop.Count > 0 ? $"It feeds itself: {string.Join(" → ", i.Loop.Append(i.Loop[0]).Select(t => t.Name))}" : "", "")).ToList();
        Changed(nameof(Ideas));
        Changed(nameof(IdeasSource));
    }

    private IdeaRow FeaturedRow(FeaturedBuild build)
    {
        var key = Idea.KeyOf(build.Items);
        return Row(key, build.Name, _userData.VerdictOn(key) ?? Certainty.WildIdea, build.Items.Select(i => _knowledge.Items[i]).ToList(), [build.Idea], "", $"Check in the game: {build.Check}");
    }

    private IdeaRow Row(string key, string name, Certainty certainty, IReadOnlyList<Thing> things, IReadOnlyList<string> chain, string loop, string check)
    {
        var missing = _build.Count == 0 ? [] : things.Where(t => !_build.Contains(t)).Select(t => t.Name).ToList();
        var (label, help) = certainty switch
        {
            Certainty.Tested => ("Tested", "You marked it as working"),
            Certainty.Failed => ("Didn't work", "You marked it as not working"),
            Certainty.Likely => ("Likely", "The texts say so directly, but nobody has tried it"),
            _ => ("Wild idea", "It depends on something the texts don't say"),
        };
        return new IdeaRow(key, name, label, help, string.Join(" + ", things.Select(t => t.Name)),
            missing.Count > 0 ? $"You still need: {string.Join(", ", missing)}" : "", chain, loop, check, certainty is Certainty.Tested or Certainty.Failed);
    }

    private void ShowPick(Snapshot? run)
    {
        var key = run?.Offer is { } o ? $"{_buildKey}|{o.Rerolls}|{string.Join("|", o.Cards.Select(c => c.Name + c.Tier + c.Description))}" : "";
        if (key == _offerKey && HasPick == (key != "")) return;
        _offerKey = key;
        HasPick = key != "";
        if (run?.Offer is { } offer)
        {
            var advice = _advisor.AdviseCards(offer, run);
            PickHeadline = advice.Headline;
            PickExtras = $"Rerolls left: {offer.Rerolls}   Skips left: {offer.Skips}";
            Picks = advice.Picks.Select((p, i) => new PickRow($"{i + 1}", p.Name, Tiers.Items[p.Tier], Colour(p.Tier), p.Reasons, p.Basis, i == 0 && !advice.SuggestReroll)).ToList();
        }
        else (PickHeadline, PickExtras, Picks) = ("", "", []);
        foreach (var name in new[] { nameof(HasPick), nameof(PickHeadline), nameof(PickExtras), nameof(Picks) }) Changed(name);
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
        Changed(nameof(Library));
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
    private static readonly IBrush[] TierBrushes = Tiers.Colours.Select(c => (IBrush)new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse(c))).ToArray();
    private static readonly IBrush BadBrush = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse("#FF8A7A"));
    private static IBrush Colour(int tier) => TierBrushes[Math.Clamp(tier, 0, TierBrushes.Length - 1)];
    private void Changed([CallerMemberName] string name = "") => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
