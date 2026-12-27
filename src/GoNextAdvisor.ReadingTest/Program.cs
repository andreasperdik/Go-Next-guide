using System.Globalization;
using System.Text;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

// Step 1 of the plan: prove that the build can be read without running anything inside the game.
// Usage: GoNextReadingTest              read the running game
//        GoNextReadingTest --files DIR  only check the game files in DIR
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;

var log = Path.Combine(AppContext.BaseDirectory, "reading-test.txt");
string? last = null, lastMap = null;
var knowledge = Knowledge.Load();
var advisor = new Advisor(knowledge, new SynergyEngine(knowledge)) { RunMinutes = new RunLogs().ReadIfChanged() ?? [] };

if (args is ["--files", var folder])
{
    Describe(folder);
    return 0;
}

Console.WriteLine("Go Next! reading test. It opens the game for reading only and changes nothing.");
Console.WriteLine("Compare the numbers with the game's stats panel. Press Ctrl+C to stop.\n");
while (true)
{
    using var game = GameProcess.Find(out var status);
    if (game is null) { Show(status); Thread.Sleep(1000); continue; }

    GameLayout layout;
    try { layout = Describe(game.Folder); }
    catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
    {
        Show($"This game version can't be read: {e.Message}");
        Console.WriteLine("Press Enter to close.");
        Console.ReadLine();
        return 1;
    }

    var reader = new GameReader(game, game.GameAssembly, layout);
    while (game.IsAlive)
    {
        var result = reader.Read();
        Show(result.Snapshot is { } run ? Text(run with { Character = knowledge.CharacterName(run.Character) }) + (reader.ChoiceProblem is { } problem ? $"\n  A choice could not be read. {problem}" : "") : result.Message);
        if (result.Snapshot is { } now && MapText(now) is var map && map != lastMap)
        {
            lastMap = map;
            Write($"  MAP {now.MapNumber} at {now.MapSeconds:0.0} s: {map}");
        }
        Thread.Sleep(1000);
    }
    Show("The game has closed");
}

GameLayout Describe(string gameFolder)
{
    var id = GameFiles.Identify(gameFolder);
    var build = GameFiles.KnownBuild(id);
    Show(build is null ? $"Game files: UNKNOWN build {id.Short}" : $"Game files: known build {build}");
    var layout = LayoutExtractor.Extract(gameFolder);
    Show($"Found all {layout.Classes.Count} classes and {layout.Classes.Values.Sum(c => c.Fields.Count)} fields by name");
    if (layout.Missing.Count > 0) Show("Not found, so some choices can't be read: " + string.Join("; ", layout.Missing));
    return layout;
}

// Shows whether our rules for boss health and difficulty are right. While a boss lives, this changes with every hit.
string MapText(Snapshot run)
{
    string Count((int Used, int Total)? goal) => goal is { } g ? $"{g.Used}/{g.Total}" : "unknown";
    var bosses = run.Bosses is null ? "unknown" : run.Bosses.Count == 0 ? "none"
        : string.Join(", ", run.Bosses.Select(b => $"{b.Name}{(b.Super ? " (superboss)" : "")} {b.Health:0}/{b.MaxHealth:0}")) + $", total damage {run.TotalDamage:0}";
    return $"difficulty {run.Difficulty?.ToString("0.0000") ?? "unknown"}, skulls {Count(run.BossSkulls)}, extra bosses per wave {run.BonusBosses?.ToString() ?? "unknown"}, lamps {Count(run.StreetLamps)}, bosses: {bosses}";
}

string Text(Snapshot run)
{
    var text = new StringBuilder();
    text.AppendLine($"RUN {run.RunId}, map {run.MapNumber}: {run.Character ?? "unknown character"}, level {run.Level}, {run.Health}/{run.MaxHealth} HP, {run.Gold} gold");
    text.AppendLine("  Solo run: " + (run.NotSoloReason is null ? "yes" : $"no, {run.NotSoloReason}") + (run.Ranked ? ", RANKED" : "") + (run.Boosts.Count > 0 ? $", powerups on: {string.Join(", ", run.Boosts)}" : ""));
    text.AppendLine("  Stats:   " + string.Join(", ", Stats.All.Select(s => $"{s.Name} {s.Format(run.Shown.GetValueOrDefault(s.Key, run.Stats[s.Key]))}")));
    text.AppendLine("  Weapons: " + string.Join(", ", run.Weapons.Select(w => $"[{w.Slot}] {w.Name} {w.Level}/{w.MaxLevel}")));
    text.AppendLine("  Items:   " + string.Join(", ", run.Items.Select(i => i.Count == 1 ? i.Name : $"{i.Name} x{i.Count}")));
    if (run.Offer is { } offer)
    {
        text.AppendLine($"  CHOICE: {offer.Kind} ({offer.Rerolls} rerolls, {offer.Skips} skips, {offer.Banishes?.ToString() ?? "unknown"} banishes)");
        foreach (var card in offer.Cards)
            text.AppendLine($"    {card.Position}: {card.Name} [{Tiers.Items[card.Tier]} {card.Kind}] {card.Description.ReplaceLineEndings(" / ")} " +
                            string.Join(" ", card.Amounts.Select(a => $"{a.Key}={a.Value}")) +
                            (card.Price is { } price ? $" price={price}" : "") + (card.AtLimit ? " (at the game's limit)" : ""));
        if (offer.Kind == ChoiceKind.Mixer)
            text.AppendLine($"    {offer.Uses} uses left. Can come out: " + string.Join(", ", offer.Results.GroupBy(r => r.Tier).OrderBy(t => t.Key).Select(t => $"{t.Count()} {Tiers.Items[t.Key]}")));
        if (offer.Booth is { } booth)
        {
            text.AppendLine($"    You hold {string.Join(", ", booth.Resources.Select(r => $"{r.Value} {r.Key}"))}" + (booth.LeftBehind ? ", and this map is behind you" : ""));
            if (booth.SecondWorld is { } unlock) text.AppendLine($"    A second world costs {unlock} gold");
            foreach (var item in booth.Items)
                text.AppendLine($"    {item.Name}: rank {item.Rank}, owned {item.Owned}, first copy {item.Gold} gold, {string.Join(", ", item.Costs.Select(c => $"{c.Value} {c.Key}"))}; gives {string.Join(", ", item.Stats.Select(s => $"{s.Key} {s.Value:0.###}").Concat(item.Extras))}"
                    + (item.Passive is { } passive ? $"; passive {passive}" : ""));
        }
        // The app also leans towards the build you are closest to, so its pick can differ.
        var advice = advisor.Advise(offer, run);
        text.AppendLine($"    Advice without a build to aim for: {advice.Headline}. {advice.Confidence}");
        foreach (var pick in advice.Picks) text.AppendLine($"      {pick.Position}: {pick.Score:0.000} {string.Join(" ", pick.Reasons)}");
    }
    return text.ToString().TrimEnd();
}

void Show(string text)
{
    if (text == last) return;
    last = text;
    Write(text);
}

void Write(string text)
{
    var line = $"{DateTime.Now:HH:mm:ss} {text}";
    Console.WriteLine(line);
    try { File.AppendAllText(log, line + Environment.NewLine); }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* The window still shows it. */ }
}
