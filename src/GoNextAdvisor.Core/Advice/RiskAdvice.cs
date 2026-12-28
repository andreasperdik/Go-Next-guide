using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <param name="Yes">Add it now. False means not now: both can wait, and neither can be undone.</param>
/// <param name="Headline">The answer in one line.</param>
/// <param name="Risk">What the player accepts by following the answer.</param>
/// <param name="Guess">The estimate is close to the limit, or rests on little.</param>
public sealed record RiskAnswer(bool Yes, string Headline, string Reason, string Risk, bool Guess);

/// <param name="Skull">Null if this map has no boss skull left to use, or too little is known.</param>
/// <param name="Difficulty">On street lamps, Pharaoh tombs and other ways to raise the difficulty. Null if the map has none, or too little is known.</param>
public sealed record RiskAdvice(RiskAnswer? Skull, RiskAnswer? Difficulty);

/// <summary>
/// Says whether to add a boss skull or more difficulty right now. It compares the health of the next boss wave,
/// from the game's code, with the damage the player does at the moment. Give it every read of a run, in order.
/// </summary>
public sealed class RiskAdvisor(Advisor advisor)
{
    /// <summary>A boss that dies within this many seconds leaves a gold chest.</summary>
    internal const double GoldChest = 30;
    // Our choices. Neither can be undone, and taking difficulty later makes the same bosses tougher, so a yes needs
    // time to spare. More difficulty lasts for the whole run, so it needs more of it than a skull.
    private const double SkullLimit = 20, SkullLimitForBossBuild = 25, HarderLimit = 15, HarderLimitForCrowdBuild = 25;
    // The most that one street lamp adds.
    private const double OneStep = 0.07;
    // An answer changes only once the estimate is clearly past the limit, so it doesn't flicker.
    private const double Hold = 1.35;
    // The estimate is careful, so a no says "up to". In a live run on 2026-12-27 two whole waves took 0.5 and 0.6 of the time it gave.
    // Growing the last fight's damage by the player's own stats, or by the damage to all monsters, came no closer to those waves.
    // Damage can still jump before the wave comes, so a no needs a larger distance to be sure.
    private const double SureYes = 1.6, SureNo = 3;
    private const double LowHealth = 1.5;
    private const double Loading = 5;
    private const string Measuring = "Your damage on this map isn't measured yet. That takes about 20 seconds of play without Rage.";

    private readonly DamageRate _rate = new();
    private readonly BossFights _fights = new();
    private (int Run, int Map, double Wave) _last;
    private bool? _skull, _harder;

    public RiskAdvice Look(Snapshot run)
    {
        var damage = _rate.Add(run);
        _fights.Add(run);
        // In its first moments a new map still has the wrong difficulty.
        if (run.MapSeconds is not { } clock || clock < Loading) return new(null, null);

        var wave = BossWaves.Next(clock);
        // Right after the start of a map, or of this app, nothing is measured yet. The next bosses are minutes away then,
        // and the average of the run says little: it has the damage to whole crowds of much tougher monsters in it.
        var measuring = damage is null;
        var expected = (damage ?? 0) * Math.Pow(BossWaves.DamageGrowth(run.MapNumber, clock), (wave - clock) / 60);
        // The total has the damage to every monster in it, and bosses get only a part. So a fight on this map counts alone.
        // After a fight on an earlier map the higher number counts, because weak monsters hide how strong the player is.
        var unsure = false;
        if (_fights.Expected(run.MapNumber, wave, out var here) is { } fight && (here || fight > expected)) (expected, unsure) = (fight, !here || expected > fight * SureNo);
        if (expected <= 0 && !measuring) return new(null, null);
        // A new wave is a new question.
        if (_last != (run.RunId, run.MapNumber, wave)) (_last, _skull, _harder) = ((run.RunId, run.MapNumber, wave), null, null);

        var skulls = run.BossSkulls is not { } s || s.Used < s.Total;
        // The maps without skulls and lamps have other bosses at other times.
        var ownRules = run is { BossSkulls.Total: 0, StreetLamps.Total: 0 };
        if (ownRules) return new(null, null);

        var hurt = new DamageModel(run).Urgency >= LowHealth;
        double SecondsFor(int bosses, double difficulty) => BossWaves.WaveHealth(run.MapNumber, wave, difficulty, bosses) / expected;
        var now = run.Difficulty ?? 0;
        var bosses = 1 + (run.BonusBosses ?? run.BossSkulls?.Used ?? 0);
        var thin = unsure || run.Difficulty is null;
        var at = $"{(int)wave / 60}:{(int)wave % 60:00}";

        return new(skulls ? Skull() : null, Harder());

        RiskAnswer Skull()
        {
            if (measuring && !hurt)
            {
                _skull = false;
                return new(false, "Boss skull: not yet", Measuring, "Waiting costs you nothing until the next bosses come.", true);
            }
            var time = SecondsFor(bosses + 1, now);
            var fan = Fan("bosses", 1) ?? Fan("chests", 1);
            // A yes stands as long as the chests would still be gold.
            var limit = _skull == true ? GoldChest : fan is null ? SkullLimit : SkullLimitForBossBuild;
            var fits = time <= limit;
            _skull = fits && !hurt;
            var guess = thin || Near(time, limit);
            var many = $"the {bosses + 1} bosses at {at}";
            if (hurt) return new(false, "Boss skull: not now", "Your health is low, so heal first.", $"Until you use it, each boss wave has one chest less. You have until {at} for the next one.", false);
            if (!fits)
                return new(false, "Boss skull: not yet", $"With one more, {many} could take you {UpTo(time)}. {(time > GoldChest ? $"A boss leaves a gold chest only if it dies within {GoldChest:0} seconds." : $"That is too close to the {GoldChest:0} seconds in which a boss leaves a gold chest.")}",
                    "Waiting costs you one chest per boss wave. You can still use the skull later on this map.", guess);
            var why = fan is null ? "" : $" {fan.Name} also gets more out of {(fan.Wants("bosses") ? "bosses" : "chests")}.";
            return new(true, "Boss skull: yes, use one now", $"With one more, {many} should take you about {Rounded(time)}, and each one drops a chest.{why}",
                "You can't undo it. Every boss wave on this map gets one more boss. Difficulty you take later makes them tougher, and so does staying past 10:00.", guess);
        }

        RiskAnswer Harder()
        {
            if (measuring && !hurt)
            {
                _harder = false;
                return new(false, "More difficulty: not yet", Measuring, "Waiting costs you almost nothing. A lamp stays where it is until you leave the map.", true);
            }
            var time = SecondsFor(bosses, now + OneStep);
            var fan = Fan("crowd", 1) ?? Fan("kills", 2);
            var limit = (fan is null ? HarderLimit : HarderLimitForCrowdBuild) * (_harder == true ? Hold : 1);
            var fits = time <= limit;
            _harder = fits && !hurt;
            var guess = thin || Near(time, limit);
            var wait = "Waiting costs you some kills and XP. A lamp stays where it is until you leave the map.";
            var them = bosses == 1 ? $"the boss at {at}" : $"the {bosses} bosses at {at}";
            if (hurt) return new(false, "More difficulty: not now", "Your health is low, so heal first.", wait, false);
            if (!fits)
                return new(false, "More difficulty: not yet", $"With {OneStep * 100:0}% more, the most one lamp adds, {them} could take you {UpTo(time)}. That is too long for something that lasts the whole run.", wait, guess);
            var why = fan is null ? "" : $" {fan.Name} also gets more out of {(fan.Wants("crowd") ? "extra monsters" : "extra kills")}.";
            return new(true, "More difficulty: yes, add one step", $"Even with {OneStep * 100:0}% more, the most one lamp adds, {them} should take you about {Rounded(time)}. More monsters come, so you get more kills, XP and gold.{why}",
                $"You can't undo it, and it lasts for the whole run. {OneStep * 100:0}% more difficulty gives bosses {100 * 6 * OneStep / (1 + 6 * now):0}% more health and other monsters {100 * 2 * OneStep / (1 + 2 * now):0}%.", guess);
        }

        // The chosen build decides what a risk is worth, by the parts that are there to profit from it.
        // Without a chosen build, everything the player has counts.
        Thing? Fan(string tag, int atLeast) => advisor.BuildOf(run)
            .Where(t => t.Wants(tag) && !t.OnlyMaybeUses(tag) && (advisor.Target is null || advisor.ChosenParts().Any(t.SameSlotAs)))
            .ToList() is var fans && fans.Count >= atLeast ? fans[0] : null;
    }

    private static bool Near(double time, double limit) => time > limit / SureYes && time < limit * SureNo;

    private static string UpTo(double seconds) => seconds < 600 ? $"up to {Rounded(seconds)}" : Rounded(seconds);

    private static string Rounded(double seconds) => seconds switch
    {
        < 3 => "3 seconds or less",
        < 20 => $"{Math.Round(seconds):0} seconds",
        < 100 => $"{Math.Round(seconds / 5) * 5:0} seconds",
        < 600 => $"{Math.Max(2, Math.Round(seconds / 60)):0} minutes",
        _ => "10 minutes or more",
    };
}
