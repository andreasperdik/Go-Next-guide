using System.ComponentModel;
using Avalonia.Media;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.App;

public sealed record ChallengePartRow(string Name, bool IsWeapon, IBrush Colour, string Why, double Opacity);

/// <summary>One open challenge with the way to do it.</summary>
/// <param name="Side">What stands on the right: where to do it.</param>
public sealed record ChallengeRow(string Name, string Goal, string Where, string Side, string Count, double Percent, string Before, IReadOnlyList<string> Steps, string With, IReadOnlyList<ChallengePartRow> Parts, string Luck,
    bool IsWeapon, bool CanClose) : INotifyPropertyChanged
{
    private bool _open = !CanClose;
    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>The steps show. The one to do next is always open.</summary>
    public bool Open { get => _open; set { if (_open != value) { _open = value; PropertyChanged?.Invoke(this, new(nameof(Open))); } } }

    public bool HasGoal => Goal != "";
    public bool HasWhere => Where != "";
    public bool HasCount => Count != "";
    public bool HasBefore => Before != "";
    public bool HasSteps => Steps.Count > 0;
    public bool HasWith => With != "";
    public bool HasParts => Parts.Count > 0;
    public bool HasLuck => Luck != "";

    public static ChallengeRow Of(ChallengeTip tip, Func<Thing, IBrush> colour, bool next = false) => new(tip.Name, tip.Goal, tip.Where is "" or "Any map, during a run" ? "" : $"Where: {tip.Where}", tip.Run switch { "Menu" => "Between runs", "Any run" => tip.Alongside ? "Any run, on the side" : "Any run", _ => tip.Run },
        tip.Count, tip.Progress * 100, tip.Before == "" ? "" : $"First: {tip.Before}",
        tip.Known ? tip.Steps.Select((s, i) => tip.Steps.Count == 1 ? s : $"{i + 1}. {s}").ToList() : ["We have no way written for this one yet, so only its goal is shown."],
        tip.With, tip.Parts.Select(p => new ChallengePartRow(p.Thing.Name, p.Thing.Kind == ThingKind.Weapon, p.Thing.Kind == ThingKind.Item ? colour(p.Thing) : Brushes.White, p.Note == "" ? p.Why : $"{p.Why} ({p.Note})", p.Usable ? 1 : 0.5)).ToList(),
        tip.Luck ? "This one is mostly luck." : "", tip.Kind == ChallengeKind.Weapon, !next);
}

public sealed record ChallengeGroup(string Title, string Text, IReadOnlyList<ChallengeRow> Rows)
{
    public bool HasText => Text != "";
}

/// <summary>Everything the Challenges page says. It is made new when the game or Steam has saved something.</summary>
/// <param name="Next">None or one.</param>
/// <param name="Together">What fits into the same run, each with its short goal.</param>
public sealed record ChallengesModel(string Source, string Problem, IReadOnlyList<ChallengeRow> Next, string Reason, IReadOnlyList<string> Together, IReadOnlyList<ChallengeGroup> Groups)
{
    public static ChallengesModel Empty { get; } = new("The game's progress file wasn't found on this PC, so the app can't tell which challenges are left.", "", [], "", [], []);

    public bool HasNext => Next.Count > 0;
    public bool HasTogether => Together.Count > 0;
    public bool HasProblem => Problem != "";

    public static ChallengesModel Of(ChallengePlan plan, AchievementList? list, string problem, Func<Thing, IBrush> colour, ChallengesModel? before = null)
    {
        var source = $"You have {plan.Characters} of {plan.AllCharacters} characters"
            + (list is null ? ". " : $" and {plan.Achievements} of {plan.AllAchievements} achievements. Steam last saved them {list.Saved.ToLocalTime():d MMM, HH:mm}{(list.SeveralAccounts ? ", for the account that played last on this PC" : "")}. ")
            + "The goals are the game's. How to do them, and their order, is our idea and not tested.";
        // The one to do next stands at the top already. What the player opened stays open when the game saves.
        var opened = (before?.Groups ?? []).SelectMany(g => g.Rows).Where(r => r.Open).Select(r => (r.Name, r.Goal)).ToHashSet();
        IReadOnlyList<ChallengeRow> Rows(ChallengeKind kind) => plan.Open.Where(t => t.Kind == kind && t != plan.Next).Select(t =>
        {
            var row = ChallengeRow.Of(t, colour);
            row.Open = opened.Contains((row.Name, row.Goal));
            return row;
        }).ToList();
        return new ChallengesModel(source, problem, plan.Next is { } next ? [ChallengeRow.Of(next, colour, true)] : [], plan.Reason, plan.Together.Select(t => $"{t.Name}: {t.Goal}{(t.Count == "" ? "" : $" ({t.Count})")}").ToList(),
            new ChallengeGroup[]
            {
                new("Characters", "The least work first, by our estimate.", Rows(ChallengeKind.Character)),
                new("Weapons", "Weapons are bought in the upgrade tree. Two more come with the characters Cluckson and Al Pachinko.", Rows(ChallengeKind.Weapon)),
                new("Achievements", "The ones you don't have yet, the least work first, by our estimate.", Rows(ChallengeKind.Achievement)),
            }.Where(g => g.Rows.Count > 0).ToList());
    }
}
