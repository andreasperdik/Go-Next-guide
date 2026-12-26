using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>One thing to change in the game's menus before a run.</summary>
/// <param name="Thing">The item or weapon, or null for an Astronomy modifier.</param>
/// <param name="On">Switch it on, or off.</param>
public sealed record Switch(string Name, Thing? Thing, bool On, string Why);

/// <summary>What to change in the game before a run with one build. Lists only what differs from the player's settings.</summary>
/// <param name="Equip">Weapon variants to equip, or to take off again.</param>
/// <param name="WeaponSlots">What to set "Weapons per run" to, or null if it is right.</param>
/// <param name="Ready">How many items, weapons and modifiers already stand right.</param>
public sealed record RunSetup(IReadOnlyList<Switch> Equip, IReadOnlyList<Switch> Weapons, IReadOnlyList<Switch> Items, IReadOnlyList<Switch> Astronomy, int? WeaponSlots, int Ready)
{
    public bool Done => Equip.Count + Weapons.Count + Items.Count + Astronomy.Count == 0 && WeaponSlots is null;
}

/// <summary>
/// Decides what to switch on and off for a build. From the game's code, build 27672196: something that is off never comes up
/// in level-ups, chests, vaults and shops. The rarity of a drop is rolled first, so another item of the same rarity takes its
/// place. Switching is free, but the game keeps a number of items on in each rarity, and 8 weapons.
/// </summary>
public sealed class RunSetupAdvisor(Knowledge knowledge, SynergyEngine engine)
{
    public const int WeaponsOn = 8;
    // A build without these dies, so the best of them stay on even if the build doesn't name them.
    private const int HealingKept = 3, ProtectionKept = 3;
    private static readonly string[] Healing = ["heal"], Protection = ["shield", "armor", "evasion", "maxhp"];
    // Weapons that hit around the player or right in front, by their texts.
    private static readonly HashSet<string> Close = ["Aura", "Pulse Aura", "Fallout", "Radioactive Dust", "Katana", "Whip", "Drill", "Chainsaw", "Circular Saw", "Claws", "Blood Crescent", "Solar System", "Asteroid Belt", "Burning Forge", "Olympus Fist", "Divine Claw"];

    /// <summary>How many items the game keeps on in a rarity, if that many are unlocked.</summary>
    public static int ItemsOn(int tier) => tier switch { 2 => 13, 3 => 11, 4 => 7, 5 => 4, >= 6 => 1, _ => 8 };

    /// <param name="build">With locked parts already swapped out.</param>
    public RunSetup Of(WrittenBuild build, Collection mine, Goal goal)
    {
        var character = knowledge.Characters[build.Character];
        var advisor = new Advisor(knowledge, engine) { Target = build, Goal = goal };
        List<Thing> weapons = [.. build.Weapons.Select(n => knowledge.Weapons.Values.First(w => w.Name == n))], items = [.. build.Items.Select(n => knowledge.Items[n])];
        var rare = build.Rare.Select(n => knowledge.Items[n]).ToList();
        var abilities = knowledge.StartOf(character).Where(t => t.Kind == ThingKind.Character).ToList();
        List<Thing> parts = [.. abilities, .. weapons, .. items];
        var run = BuildReviewer.AsRun(parts);
        var right = 0;

        // Items: the parts, what keeps the player alive, and then the best for this build until the game's minimum is reached.
        var unlocked = knowledge.Items.Values.Where(i => mine.Has(i)).ToList();
        var ranked = Rank(unlocked.Where(i => !items.Contains(i)), CardKind.Item, run);
        // What a part only might bring is no reason to switch something off.
        Conflict? Against(Thing i, IEnumerable<Thing> with) => with.Select(p => engine.FindConflict(p, i)).FirstOrDefault(c => c is not null && (c.Tag is null || c.B.Wants(c.Tag.Id) || c.B.Gives.ContainsKey(c.Tag.Id)));
        bool Harmful(Thing i) => build.Avoid.Contains(i.Name) || Against(i, parts) is not null || engine.MissingNeeds(i, parts.Concat(rare)).Count > 0;
        var safe = ranked.Where(i => !Harmful(i)).ToList();
        var alive = safe.Where(i => Healing.Any(i.Gives.ContainsKey)).Take(HealingKept).Concat(safe.Where(i => Protection.Any(i.Gives.ContainsKey)).Take(ProtectionKept)).ToHashSet();
        var keep = items.Concat(rare).Concat(alive).ToHashSet();
        foreach (var tier in unlocked.GroupBy(i => i.Tier))
        {
            var missing = Math.Min(ItemsOn(tier.Key), tier.Count()) - tier.Count(keep.Contains);
            keep.UnionWith(ranked.Where(i => i.Tier == tier.Key && !keep.Contains(i)).OrderBy(i => Harmful(i) ? 2 : Against(i, alive) is not null ? 1 : 0).Take(Math.Max(0, missing)));
        }
        var itemChanges = new List<Switch>();
        foreach (var item in unlocked)
        {
            var on = keep.Contains(item);
            if (on != mine.IsOff(item)) { right++; continue; }
            itemChanges.Add(new(item.Name, item, on, on ? WhyOn(item) : WhyOff(item)));
        }

        // Weapons: a variant shares the switch of its original, and the signature weapon is always on.
        Thing Original(Thing w) => w.VariantOf is { } key ? knowledge.Weapons[key] : w;
        var signature = knowledge.Weapons[character.StartWeaponType];
        var owned = knowledge.Weapons.Values.Where(w => w.VariantOf is null && mine.Has(w, character)).ToList();
        var wanted = weapons.Select(Original).Append(signature).ToHashSet();
        foreach (var weapon in Rank(owned.Where(w => !wanted.Contains(w)), CardKind.Weapon, run with { Weapons = [.. run.Weapons.Where(w => w.Name == (weapons.FirstOrDefault(signature.SameSlotAs) ?? signature).Name)] }).Take(Math.Max(0, WeaponsOn - owned.Count(wanted.Contains))).ToList()) wanted.Add(weapon);
        var weaponChanges = new List<Switch>();
        foreach (var weapon in owned.Where(w => w != signature))
        {
            var on = wanted.Contains(weapon);
            if (on != mine.IsOff(weapon)) { right++; continue; }
            var part = weapons.FirstOrDefault(weapon.SameSlotAs);
            weaponChanges.Add(new(weapon.Name, weapon, on, part is null ? on ? "Not a part of the build, but the game wants 8 weapons on, and this one fits better than the rest." : "Not a part of the build. Off, it can't take the place of a card you need."
                : part == weapon ? "A weapon of the build." : $"{part.Name} takes its place in level-ups, and they share this switch."));
        }

        var equip = new List<Switch>();
        foreach (var weapon in weapons)
        {
            var worn = knowledge.Weapons.Values.FirstOrDefault(w => w.VariantOf is not null && w.SameSlotAs(weapon) && mine.Save.VariantsOn.Contains(w.Key));
            if (weapon.VariantOf is not null && worn != weapon) equip.Add(new(weapon.Name, weapon, true, $"The build uses it in place of {Original(weapon).Name}."));
            else if (weapon.VariantOf is null && worn is not null) equip.Add(new(worn.Name, worn, false, $"The build uses {weapon.Name} itself, and this variant replaces it."));
            else if (weapon.VariantOf is not null) right++;
        }

        var astronomy = new List<Switch>();
        for (var bit = 0; bit < knowledge.Unlocks.Astronomy.Count; bit++)
        {
            if (!mine.HasAstronomy(bit)) continue;
            var (on, why) = Modifier(bit, build, weapons, [.. parts, .. rare]);
            if (on == ((mine.Save.AstronomyOn >> bit & 1) == 1)) right++;
            else astronomy.Add(new(knowledge.Unlocks.Astronomy[bit].Name, null, on, why));
        }

        return new RunSetup(equip, [.. weaponChanges.OrderByDescending(s => s.On).ThenBy(s => s.Name)], [.. itemChanges.OrderByDescending(s => s.On).ThenBy(s => s.Thing!.Tier).ThenBy(s => s.Name)], astronomy,
            mine.Save.WeaponSlots == weapons.Count ? null : weapons.Count, right);

        List<Thing> Rank(IEnumerable<Thing> things, CardKind kind, Snapshot with)
        {
            var all = things.ToList();
            return advisor.Advise(new Offer(all.Select((t, i) => new OfferedCard(t.Name, t.Description, t.Tier, kind, new Dictionary<string, double>()) { Position = i + 1 }).ToList(), 0, 0) { Kind = ChoiceKind.Vault }, with)
                .Picks.Select(p => all[p.Position - 1]).ToList();
        }
        string WhyOn(Thing item) => items.Contains(item) ? "A part of the build." : rare.Contains(item) ? "The build wants it if you're lucky."
            : alive.Contains(item) ? "It keeps you alive, which every build needs." : "It fits better than the others of its rarity, and the game keeps a minimum on.";
        string WhyOff(Thing item)
        {
            if (build.Avoid.Contains(item.Name)) return build.Why?.GetValueOrDefault(item.Name) ?? "The build avoids it.";
            if (Against(item, parts) is { } conflict) return conflict.Explanation;
            if (engine.MissingNeeds(item, parts.Concat(rare)) is { Count: > 0 } needs) return $"It does nothing in this build, because it needs {string.Join(" and ", needs)}.";
            return $"Others of its rarity do more for this build, and they come up more often without it.";
        }
    }

    /// <summary>Whether an Astronomy modifier suits a build. By the game's texts and our judgment, not by who plays with it.</summary>
    private (bool On, string Why) Modifier(int bit, WrittenBuild build, List<Thing> weapons, List<Thing> parts)
    {
        bool Raises(params string[] stats) => stats.Any(build.Stats.Contains);
        int Users(string tag) => parts.Count(p => p.Wants(tag) && !p.OnlyMaybeUses(tag));
        var main = weapons[0].Name;
        var close = Close.Contains(main);
        return knowledge.Unlocks.Astronomy[bit].Name switch
        {
            "Hubble Expansion" => Raises("xp", "luck", "gold") ? (true, "The build lives on XP, gold or Luck, and this gives half as much again. The game gets harder faster in return.")
                : (false, "The game gets harder faster, and the build doesn't use the extra XP, gold and Luck enough."),
            "Equinox" => Raises("attackspeed") ? (true, "The build wants attack speed, and this gives ×1.4 by day. Nights are harder.") : (false, "Its attack speed isn't what the build needs, and nights get harder."),
            "Supernova" => close ? (false, $"You fight close with {main}, and the explosions hurt you too.") : (true, $"{main} kills from a distance, so the explosions hit monsters and not you."),
            "Pulsar" => Raises("lifesteal") ? (false, "You heal by hitting, and your weapons would be silent for 2 of every 6 seconds.") : (true, "Twice the fire rate for 4 of every 6 seconds is a third more attacks. Dodge while they are silent."),
            "Spaghettification" => close && Raises("armor", "maxhp", "lifesteal", "evasion") ? (true, $"{main} hits within its 5 m, and the build is made to take hits. You take double damage there too.")
                : (false, close ? "You would take double damage close up, and the build has little to survive it." : "The build fights from further away than 5 m, so you would only take more damage."),
            "Lagrange Point" => (false, "You do ×0.7 damage while you move, and you have to move most of the time."),
            "Solar Gravity" => Raises("dashdistance") || Users("dash") > 0 ? (false, "It takes away your dash, and the build uses it.")
                : Raises("jumps") ? (true, "The build jumps, and jumps play faster. You can't dash in return.") : (false, "It takes away your dash, which is your way out."),
            "Planetary Alignment" => (true, "Five levels give 7 cards instead of 5, and 3 of them are one rarity higher. That brings the build together sooner."),
            "Cosmic Rays" => weapons.Count > 1 ? (false, "It turns your lowest weapon into another one every 4 minutes, so it would swap out parts of the build.") : (true, "Free weapon levels, and the build has no second weapon to lose."),
            _ => (false, "The advisor doesn't know this modifier."),
        };
    }
}
