using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>
/// How far a run is and what is likely still to come. The curves come from 397 runs on the public
/// leaderboard (tools/run_pace.py, step by step), and the end comes from the player's own runs. Without enough of those it is 30 minutes, the middle of that board.
/// </summary>
public sealed class RunPace
{
    private const double UsualEnd = 30, AtLeastLeft = 10, MapMinutes = 15;
    // A run this short was most likely started again on purpose.
    private const double TooShort = 3;
    private const int EnoughRuns = 5;
    private static readonly double[] Minutes = [0, 1, 4, 7, 10, 13, 16, 19, 22, 25, 28, 31, 34, 37, 40, 50, 60];
    private static readonly double[] KillsBy = [0, 60, 450, 1150, 2250, 3450, 4150, 5050, 6350, 7950, 9300, 10800, 12600, 14800, 17400, 31000, 45000];
    private static readonly double[] LevelBy = [1, 5, 14, 23, 33, 43, 49, 55, 63, 73, 80, 88, 98, 110, 125, 199, 265];

    private readonly double _mapMinutes;

    public RunPace(Snapshot run, IReadOnlyList<double>? runMinutes = null)
    {
        // The clock starts again on each map, so later maps go by the kills.
        Now = run is { MapNumber: 1, MapSeconds: { } first } ? first / 60 : Between(KillsBy, Minutes, run.Kills);
        // Only runs that got further than this one say how much is still to come.
        var longer = (runMinutes ?? []).Where(m => m >= TooShort && m > Now).Order().ToList();
        End = longer.Count >= EnoughRuns ? longer[longer.Count / 2] : Math.Max(UsualEnd, Now + AtLeastLeft);
        _mapMinutes = run.MapSeconds / 60 ?? Now % MapMinutes;
    }

    /// <summary>In minutes from the start of the run.</summary>
    public double Now { get; }
    public double End { get; }

    /// <summary>Kills from now until that minute.</summary>
    public double KillsUntil(double minute) => Between(Minutes, KillsBy, minute) - Between(Minutes, KillsBy, Now);

    /// <summary>Level-ups from now until that minute.</summary>
    public double LevelsUntil(double minute) => Between(Minutes, LevelBy, minute) - Between(Minutes, LevelBy, Now);

    /// <summary>What the map's clock shows at that minute, if each map takes a quarter of an hour.</summary>
    public double MapClockAt(double minute)
    {
        var passed = minute - Now;
        var left = Math.Max(1, MapMinutes - _mapMinutes);
        return passed < left ? _mapMinutes + passed : (passed - left) % MapMinutes;
    }

    /// <summary>The average of a bonus from now until the end of the run.</summary>
    public double Average(Func<double, double> bonusAt)
    {
        const int steps = 60;
        return Enumerable.Range(0, steps).Average(i => bonusAt(Now + (End - Now) * (i + 0.5) / steps));
    }

    private static double Between(double[] from, double[] to, double at)
    {
        var i = Math.Clamp(Array.FindIndex(from, f => f > at), 1, from.Length - 1);
        if (at >= from[^1]) i = from.Length - 1;
        return to[i - 1] + (to[i] - to[i - 1]) * (at - from[i - 1]) / (from[i] - from[i - 1]);
    }
}

/// <param name="Now">What the item gives at once.</param>
/// <param name="Average">What it gives on average over the rest of the run.</param>
/// <param name="Rough">The amount depends on something that we had to assume.</param>
/// <param name="Partly">The item does more than this number says.</param>
public sealed record ItemWorth(Gain Now, Gain Average, string Reason, bool Rough, bool Partly)
{
    /// <summary>The stats that it raises, for a build that is made for one of them.</summary>
    public IReadOnlyList<string> Stats { get; init; } = [];
}

/// <summary>
/// Items whose text has numbers, but no fixed bonus to a stat: they grow with time or kills, or work on a share of the hits.
/// The rules come from the item texts and the game's code, build 27672196.
/// </summary>
public static class Growth
{
    // Per minute. Runs on the public leaderboard take 4 hits and open half a chest. That some hits fall into the trophy's
    // 5 second pause, and how often the jacket works, are our assumptions.
    private const double HitsTaken = 3, Chests = 0.5, JacketProcs = 4;
    // Walking and dashing. The boots stand still when the player does.
    private const double MetresPerMinute = 300;
    // Our estimate of what one level-up card is worth, averaged over a run.
    private const double Card = 0.02;
    // Max HP in the middle of a normal run on the public leaderboard. Health that builds up later adds to that, and not to what the player starts with.
    private const double LaterHealth = 200;
    private const string LittleDamage = "One copy does less than 1% of all damage in runs on the public leaderboard.";
    private static readonly string[] MoodStats = Stats.All.Where(s => s.Unit == StatUnit.Percent).Select(s => s.Key).ToArray();

    /// <summary>Null for an item without a number that can be compared.</summary>
    public static ItemWorth? Of(string item, Snapshot run, DamageModel model, IReadOnlyList<double>? runMinutes = null)
    {
        var pace = new RunPace(run, runMinutes);
        ItemWorth Grows(string rule, Func<double, double> bonusAt, bool rough, params (string Stat, double PerPoint)[] stats)
        {
            Gain At(double size) => stats.Aggregate(new Gain(), (g, s) => g + model.Of(s.Stat, size * s.PerPoint * (s.Stat == "maxhp" ? Math.Min(1, model.MaxHealth / LaterHealth) : 1)));
            var average = pace.Average(bonusAt);
            var plain = string.Join(" and ", stats.Select(s => Amount(s.Stat, average * s.PerPoint)));
            return new(At(bonusAt(pace.Now)), At(average), $"{rule}: about {plain} on average over the rest of a normal run.", rough, false) { Stats = [.. stats.Select(s => s.Stat)] };
        }
        ItemWorth Fixed(string reason, Gain gain, bool rough = false, bool partly = false) => new(gain, gain, reason, rough, partly);
        ItemWorth ShareOfDamage(string reason, double share) => Fixed(reason, new Gain(Math.Log(1 + share), 0, 0), rough: true);
        ItemWorth Measured(string name, double share) => ShareOfDamage($"One copy of {name} does {(share < 0.01 ? "less than 1%" : $"about {100 * share:0}%")} of all damage in public leaderboard runs.", share);
        Gain OnAverage(double amount) => MoodStats.Aggregate(new Gain(), (g, s) => g + model.Of(s, amount)) * (1.0 / MoodStats.Length);
        double Since(double minute) => minute - pace.Now;

        switch (item)
        {
            // The code: minutes on the map's clock count once up to 10 and twice after that, also the ones before you got it.
            case "Last-Minute Essay":
                double Essay(double minute) => pace.MapClockAt(minute) is var m ? 0.03 * (Math.Min(m, 10) + 2 * Math.Max(0, m - 10)) : 0;
                return Grows("+3% damage per minute on the map, and it starts again on the next map", Essay, false, ("damage", 1));
            // The code: each copy gives 100 max HP, and then 20% damage for every full 100 max HP, times the copies.
            case "Exo Mech":
                var held = run.Items.FirstOrDefault(i => i.Name == item)?.Count ?? 0;
                var bonus = 0.2 * ((held + 1) * Math.Floor((model.MaxHealth + 100) / 100) - held * Math.Floor(model.MaxHealth / 100));
                return Fixed($"+100 max HP, and +{100 * bonus:0}% damage from your max HP.", model.Of("maxhp", 100) + model.Of("damage", bonus)) with { Stats = ["maxhp", "damage"] };
            // The code: each copy makes 10% of crits hit twice as hard, up to all of them.
            case "Crit Inception":
                var chance = Math.Clamp(model.CritChance, 0, 1);
                var multiplier = StatSheet.BaseCrit + Math.Max(0, model.Now("critdamage") - 1);
                return ShareOfDamage("10% of your crits hit twice as hard.", 0.1 * chance * multiplier / (1 + chance * (multiplier - 1)));
            case "Stockholm Syndrome":
                return Grows("+0.1% damage per kill, up to +100%", t => Math.Min(1, 0.001 * pace.KillsUntil(t)), false, ("damage", 1));
            case "Snowball":
                return Grows("+3 max HP and +0.5% damage per 100 kills", t => Math.Min(100, pace.KillsUntil(t) / 100), false, ("damage", 0.005), ("maxhp", 3));
            case "Bootleg Excalibur":
                return Grows("+4% crit damage per 400 kills", t => pace.KillsUntil(t) / 400, false, ("critdamage", 0.04));
            case "Corsair":
                return Grows("+4% damage per chest", t => Chests * Since(t), true, ("damage", 0.04));
            // The code: 0.1% per metre, and each copy stops at 2,000 metres.
            case "Wanderer's Boots":
                return Grows("+0.1% damage per metre you travel, up to +200%", t => Math.Min(2, 0.001 * MetresPerMinute * Since(t)), true, ("damage", 1));
            case "Participation Trophy":
                return Grows("+0.5% max HP per hit you take", t => Math.Min(5, 0.005 * HitsTaken * Since(t)), true, ("maxhp", Math.Max(LaterHealth, model.MaxHealth)));
            case "Full Metal Jacket":
                return Grows("+1% attack speed for hits on groups, once per 10 s", t => 0.01 * JacketProcs * Since(t), true, ("attackspeed", 1));

            case "Pocket Lint":
                var levels = pace.Average(pace.LevelsUntil);
                return Fixed("+1% to a random stat on every level-up.", OnAverage(0.01 * levels), rough: true) with { Now = default };
            // One of about three cards is doubled in 15% of the level-ups, and the player takes it two times in three.
            case "Glitched Cartridge":
                return Fixed("15% of level-ups double one of the cards, and there are many level-ups to come.", new Gain(Card * 0.1 * pace.Average(pace.LevelsUntil), 0, 0), rough: true) with { Now = default };
            // About half of the cards are weapon upgrades, and a third line makes one half as good again.
            case "Overforge":
                return Fixed("Every weapon upgrade gets one more stat line.", new Gain(Card * 0.25 * pace.Average(pace.LevelsUntil), 0, 0), rough: true) with { Now = default };
            // Heals only while the player stands still, which we count as a tenth of the time.
            case "Mental Health Day":
                return Fixed("Heals 5 HP a second while you stand still.", model.Of("regen", 0.5), rough: true);
            case "Bubble Wrap":
                return Fixed("Takes 10 damage off a hit every 8 seconds.", model.Of("regen", 0.5), rough: true);

            case "Tax Return":
                return Fixed("Each level needs 5% less XP, which is like +5.3% XP gain.", model.Of("xp", 1 / 0.95 - 1)) with { Stats = ["xp"] };
            case "BOGO Soul":
                return Fixed("6% of kills drop a second crystal, which is like +6% XP gain.", model.Of("xp", 0.06)) with { Stats = ["xp"] };
            case "Refund Receipt":
                return Fixed("7% of purchases are free, which is like +7.5% gold.", model.Of("gold", 1 / 0.93 - 1)) with { Stats = ["gold"] };
            case "Mood Ring":
                var mood = OnAverage(0.5);
                return Fixed($"+50% to a random stat, a new one every 10 s: on average {Advisor.EffectOf(mood)}.", mood, rough: true);
            case "Plot Armor":
                var armor = Math.Max(0, model.Now("armor"));
                var blocked = 2 * armor / (2 * armor + DamageModel.ArmorHalf);
                return Fixed($"Doubles your armor and gives +{200 * blocked:0}% damage with the armor you have.", model.Of("armor", armor) + model.Of("damage", 2 * blocked)) with { Stats = ["armor", "damage"] };
            case "Guardian Angel":
                return Fixed("Your luck counts 1.5 times, also what you gain later.", model.Of("luck", 0.5 * Math.Max(0.5, model.Now("luck"))), rough: true) with { Stats = ["luck"] };
            case "Resting Bitch Face":
                return Fixed($"+{0.15 * model.MaxHealth:0} thorns, from your max HP.", model.Of("thorns", 0.15 * model.MaxHealth)) with { Stats = ["thorns"] };
            case "Reaper's Punch Card":
                return Fixed("Every 10th hit is a crit.", model.Of("critchance", 0.1 * Math.Max(0, 1 - model.CritChance))) with { Stats = ["critchance"] };
            case "Skill Issue":
                return Fixed("Enemies die at 30% HP, so they need 30% less damage.", new Gain(-Math.Log(1 - 0.3), 0, 0));
            case "Hyperdrive":
                var speed = 0.5 * Math.Max(0, model.Now("movespeed") - 1);
                return Fixed($"{(speed > 0 ? $"+{100 * speed:0}% damage from your move speed, and its" : "Its")} warp lane erases enemies.", new Gain(Math.Log(1 + speed), 0, 0), partly: true);
            // A hit of 100 times the damage mostly lands on something that one hit would have killed, so it counts for a quarter.
            case "Manifesting Damage":
                return Fixed("0.4% of hits do 100 times the damage. Most of that is wasted, except on bosses.", new Gain(Math.Log(1 + 0.25 * 0.004 * 99), 0, 0), rough: true);
            // The first crit lights an enemy, and from then on every hit on it crits. Many enemies die before that pays.
            case "Hot Take":
                return Fixed("A burning enemy takes a crit from every hit, and your crits light it.", model.Of("critchance", 0.5 * Math.Max(0, 1 - model.CritChance)), rough: true, partly: true) with { Stats = ["critdamage"] };
            case "Blessed RNG":
                var once = Math.Clamp(model.CritChance, 0, 1);
                return Fixed($"Rolls every crit twice, like +{100 * once * (1 - once):0}% crit chance, and chests and item effects too.", model.Of("critchance", once * (1 - once)), partly: true) with { Stats = ["critchance"] };
            // The guide's base speed is 10 m/s. Hops and dashes add to that, which we count as 1.5 m/s on average.
            case "Speeding Ticket":
                var above = Math.Clamp(10 * (model.Now("movespeed") - 1) + 1.5, 0, 15);
                return Fixed($"+4% damage per m/s above your base speed, about +{4 * above:0}% with your move speed.", model.Of("damage", 0.04 * above), rough: true) with { Stats = ["damage"] };
            // Shares of all damage per copy: the middle of the damage lists on the public leaderboard (tools/run_pace.py).
            case "Wombo Combo": return ShareOfDamage("One copy does about 1% of all damage in runs on the public leaderboard.", 0.008);
            // The same, but for runs with one or two copies: runs with more of them show less for each.
            case "Curse": return Measured("Curse", 0.035);
            case "Pocket Black Hole": return Measured("Pocket Black Hole", 0.022);
            case "Ten Thousand Bees": return Measured("Ten Thousand Bees", 0.02);
            case "Ice Cube Tray": return Measured("Ice Cube Tray", 0.017);
            case "Smite": return Measured("Smite", 0.016);
            case "Necromancer's Punchcard": return Measured("Necromancer's Punchcard", 0.01);
            case "Spike Protein": return Measured("Spike Protein", 0.006);
            case "Ratio'd": return Measured("Ratio'd", 0.005);
            case "Hex Shades": return Measured("Hex Shades", 0.003);
            case "Holy Nova": return Measured("Holy Nova", 0.003);
            case "Lava Lamp": return Measured("Lava Lamp", 0.001);
            case "Hot Skull": return ShareOfDamage(LittleDamage, 0.002);
            case "Bowling Ball": return ShareOfDamage(LittleDamage, 0.0006);
            case "Porcupine Panic": return ShareOfDamage(LittleDamage, 0.0013);
            case "Banana Phone": return ShareOfDamage(LittleDamage, 0.0005);
            // The chance times the size of the effect, on a group of three.
            case "Ignition": return ShareOfDamage("3% of hits burn for a small part of the hit, about 1% more damage.", 0.013);
            case "Shockwave": return ShareOfDamage("3% of hits send a wave for 15% of the hit, about 1% more damage.", 0.0135);
            case "Zombie Missile": return ShareOfDamage("15% of kills send a missile for 15% of a hit, about 2% more damage.", 0.02);
            default: return null;
        }
    }

    private static string Amount(string stat, double value) => $"+{Stats.ByKey[stat].Format(stat == "maxhp" ? Math.Round(value) : Math.Round(value, 2))} {(stat == "maxhp" ? "max HP" : Stats.ByKey[stat].Name.ToLowerInvariant())}";
}
