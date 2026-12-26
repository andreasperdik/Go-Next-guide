using Avalonia.Media;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.App;

public sealed record SetupRow(string Name, bool IsWeapon, IBrush Colour, string Why)
{
    /// <summary>The name as the player knows it. An equipped variant shares the switch of its original.</summary>
    public string Label { get; init; } = Name;
}

/// <param name="Explained">Each row has a reason of its own. The rest share one, so they are shown as tiles.</param>
public sealed record SetupGroup(string Title, string Help, IReadOnlyList<SetupRow> Rows, bool Explained)
{
    public bool Tiles => !Explained;
    public bool HasHelp => Help != "";
}

/// <summary>What to change in the game's menus before a run with the chosen build. The player does it, the advisor only reads.</summary>
public sealed record SetupModel(string Title, string Text, IReadOnlyList<SetupGroup> Groups)
{
    public static SetupModel Empty { get; } = new("", "", []);
    public bool Any => Title != "";

    public static SetupModel Of(string build, RunSetup? setup, Func<Thing, IBrush> colour)
    {
        if (setup is null) return new($"Before you start {build}", "The game's progress file wasn't found on this PC, so the advisor can't compare your settings with this build.", []);
        if (setup.Done) return new("You're ready to start", $"Your items, weapons and Astronomy modifiers are all set right for {build}.", []);

        SetupRow Row(Switch s) => new(s.Name, s.Thing?.Kind == ThingKind.Weapon, s.Thing is { Kind: ThingKind.Item } item ? colour(item) : Brushes.White, s.Why) { Label = s.Worn is { } variant ? $"{s.Name}, which is also the switch for {variant}" : s.Name };
        var groups = new List<SetupGroup>();
        void Add(string title, string help, IEnumerable<Switch> rows, bool explained)
        {
            var list = rows.Select(Row).ToList();
            if (list.Count > 0) groups.Add(new(title.Replace("#", list.Count.ToString()), help, list, explained));
        }
        Add("Equip", "UNLOCKS, WEAPONS. A variant replaces its original for the whole run.", setup.Equip.Where(s => s.On), true);
        Add("Take off", "UNLOCKS, WEAPONS. Then you get the original again.", setup.Equip.Where(s => !s.On), true);
        if (setup.WeaponSlots is { } slots)
            groups.Add(new($"Set Weapons per run to {slots}", $"When you choose your character. The build has {slots} {(slots == 1 ? "weapon" : "weapons")}, so {(slots == 1 ? "no other one" : "none from outside it")} can take a slot once you hold {(slots == 1 ? "it" : "them")}.", [], true));
        Add("Astronomy: switch on", "UNLOCKS, ASTRONOMY.", setup.Astronomy.Where(s => s.On), true);
        Add("Astronomy: switch off", "UNLOCKS, ASTRONOMY.", setup.Astronomy.Where(s => !s.On), true);
        Add("Weapons: switch on", "UNLOCKS, WEAPONS.", setup.Weapons.Where(s => s.On), true);
        Add("Weapons: switch off #", "UNLOCKS, WEAPONS. They aren't in the build, and level-ups then offer the ones that are.", setup.Weapons.Where(s => !s.On), false);
        Add("Items: switch on", "UNLOCKS, ITEMS.", setup.Items.Where(s => s.On), true);
        Add("Items: switch off first", "UNLOCKS, ITEMS. These work against the build or do nothing in it.", setup.Items.Where(s => s.Harms), true);
        foreach (var tier in setup.Items.Where(s => s is { On: false, Harms: false }).GroupBy(s => s.Thing!.Tier).OrderBy(g => g.Key))
            Add($"{Tiers.Items[tier.Key]} items: switch off #", "Point at one to see why.", tier, false);
        return new($"Before you start {build}", "Make these changes in the game. Something that is off never comes up in level-ups, chests, vaults or shops, and another of the same rarity takes its place, so the parts of your build come up more often. "
            + "It's free, and you can save it in the game as a loadout, so you only do this once for each build. "
            + $"{setup.Ready} other settings are right already. The rules come from the game's code. What is worth keeping is our estimate, and healing and protection stay on unless they work against the build.", groups);
    }
}
