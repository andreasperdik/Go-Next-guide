using System.Globalization;
using System.Text;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Evidence;

// Tests the synergies against the logs of finished runs. It only reads the logs and doesn't need the game.
// Usage: GoNextSynergyTest [folder with run logs] [evidence.json to update] [leaderboard-runs.json]
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;

var folder = args.Length > 0 ? args[0] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GoNext-SaveBackups");
if (!Directory.Exists(folder))
{
    Console.WriteLine($"There is no folder {folder}. Drag the folder with your run logs onto this program.");
    return Finish(1);
}

var logs = new List<RunLog>();
var report = new StringBuilder("Go Next! synergy test\n");
// Backups can hold the same run several times.
foreach (var file in Directory.EnumerateFiles(folder, "run_*.txt", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
    .GroupBy(Path.GetFileName).Select(g => g.First()).Order(StringComparer.Ordinal))
    try { logs.Add(RunLog.Parse(Path.GetFileNameWithoutExtension(file), File.ReadAllText(file))); }
    catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException) { report.AppendLine($"Skipped {Path.GetFileName(file)}: {e.Message}"); }
if (logs.Count == 0)
{
    Console.WriteLine($"No run logs (run_*.txt) in {folder}.");
    return Finish(1);
}

var knowledge = Knowledge.Load();
var findings = SynergyTests.Run(knowledge, logs, EvidenceFile.CharacterPairs());
report.AppendLine($"{logs.Count} runs, {logs.Select(l => l.GameVersion).Distinct().Count()} game versions, characters: {string.Join(", ", logs.CountBy(l => l.Character).Select(c => $"{c.Key} {c.Value}"))}");
foreach (var (title, outcome) in new[] { ("SUPPORTED", Outcome.Supported), ("AGAINST", Outcome.Against) })
{
    report.AppendLine($"\n{title}");
    foreach (var f in findings.Where(f => f.Outcome == outcome).OrderByDescending(f => f.Strength)) report.AppendLine($"[{f.Strength}] {f.Test}\n    {f.Note}");
}
var open = findings.Where(f => f.Outcome == Outcome.Untested).OrderByDescending(f => f.Runs).ToList();
report.AppendLine($"\nNOT SETTLED: {open.Count}. The ones with the most runs:");
foreach (var f in open.Take(25)) report.AppendLine($"- {f.Test}: {f.Note}");

// Builds are judged with everything known: what came with this version, updated with these runs.
var known = EvidenceFile.Merge(args.Length > 1 && File.Exists(args[1]) ? EvidenceFile.Read(File.ReadAllText(args[1])) : EvidenceFile.Load(), findings);
var evidence = args.Length > 2 ? EvidenceFile.Merge(known, Leaderboard(LeaderboardTests.Read(File.ReadAllText(args[2]))), "leaderboard") : known;
var judge = new BuildTest(knowledge, evidence, logs, EvidenceFile.CharacterPairs());
report.AppendLine("\nBUILDS");
foreach (var b in EvidenceFile.LoadBuilds().Select(judge.Judge).OrderByDescending(b => b.Verdict).ThenByDescending(b => (double)b.TestedParts / b.Parts))
{
    report.AppendLine($"[{b.Verdict}] {b.Plan.Name}{(b.Plan.Character is null ? "" : $" ({b.Plan.Character})")}: {b.TestedParts} of {b.Parts} parts hang on a tested link");
    foreach (var problem in b.Problems) report.AppendLine($"    Problem: {problem}");
    if (b.LooseParts.Count > 0) report.AppendLine($"    Not linked to anything: {string.Join(", ", b.LooseParts)}");
    if (b.Unknown.Count > 0) report.AppendLine($"    Unknown names, not judged: {string.Join(", ", b.Unknown)}");
    if (b.FadesBecause is not null) report.AppendLine($"    Fades: {b.FadesBecause}");
    if (b.CheckNext is not null) report.AppendLine($"    Check next: {b.CheckNext}");
    report.AppendLine($"    Runs: {b.Runs}");
}

Console.WriteLine(report);
var path = Path.Combine(AppContext.BaseDirectory, "synergy-test.txt");
File.WriteAllText(path, report.ToString());
Console.WriteLine($"Saved as {path}");
if (args.Length > 1) File.WriteAllText(args[1], EvidenceFile.Write(evidence));
return Finish(0);

int Finish(int code)
{
    // Keeps the window open after a double click.
    if (args.Length < 2 && !Console.IsInputRedirected)
    {
        Console.WriteLine("Press Enter to close.");
        Console.ReadLine();
    }
    return code;
}

// What top players' runs say. They are compared within one character and at the same length and size of build.
IReadOnlyList<Finding> Leaderboard(IReadOnlyList<LeaderboardRun> runs)
{
    var tests = new LeaderboardTests(knowledge, runs);
    var pairs = tests.Pairs();
    var found = LeaderboardTests.Findings(pairs);
    report.AppendLine($"\nTOP PLAYERS' RUNS: {runs.Count}, {runs.Count(r => r.TotalDamage > 0)} of them with damage lists");
    foreach (var linked in new[] { true, false })
    {
        var group = pairs.Where(p => p.Linked == linked).ToList();
        if (group.Count > 0) report.AppendLine($"{group.Count} pairs that the effects map {(linked ? "links" : "does not link")}: {100.0 * group.Count(p => p.Ratio > 1) / group.Count:0}% deal a bigger share together, {100.0 * group.Count(p => p.P < 0.05) / group.Count:0}% with p below 0.05");
    }
    foreach (var f in found.Concat(tests.Needs())) report.AppendLine($"[{f.Outcome}, {f.Strength}] {f.Test}\n    {f.Note}");
    report.AppendLine("Kills (more than 1x is better). Builds made from the top players of this week can only be tested on other runs:");
    foreach (var b in tests.Builds(EvidenceFile.LoadBuilds())) report.AppendLine(FormattableString.Invariant($"- {b.PerStep:0.###}x for {b.What}, {b.Runs} runs, 95% range {b.Low:0.###} to {b.High:0.###}, p = {b.P:0.###}"));
    var builds = tests.EachBuild(EvidenceFile.LoadBuilds()).Where(b => b.Plan.Source == "Own idea").ToList();
    var measured = builds.Where(b => b.Effect is not null).OrderByDescending(b => b.Effect!.PerStep).ToList();
    var clear = LeaderboardTests.Clear(measured.Select(b => new PairEffect(b.Plan.Character!, b.Plan.Name, true, b.Runs, 0, b.Effect!.PerStep, b.Effect.P)));
    report.AppendLine($"Builds written from the game's texts: {builds.Count}. {builds.Count(b => b.MostOfIt >= SynergyTests.MinimumRuns)} were held to three quarters by at least {SynergyTests.MinimumRuns} runs, {measured.Count} have enough runs to compare part by part, and {clear.Count} of those are clear of chance:");
    foreach (var b in measured) report.AppendLine(FormattableString.Invariant($"- {b.Plan.Name} ({b.Plan.Character}): {b.Effect!.PerStep:0.###}x per part, 95% range {b.Effect.Low:0.##} to {b.Effect.High:0.##}, p = {b.Effect.P:0.###}{(clear.Any(c => c.To == b.Plan.Name && c.From == b.Plan.Character) ? ", CLEAR" : "")}. Closest of {b.Runs} runs had {b.Best} parts, {b.MostOfIt} had three quarters."));
    var parts = tests.Parts();
    report.AppendLine($"Weapons and items that go with more or fewer kills: {LeaderboardTests.Clear(parts).Count} of {parts.Count} are clear of chance");
    foreach (var p in LeaderboardTests.Clear(parts).OrderByDescending(p => p.Ratio)) report.AppendLine($"- {p.From}: {p.Ratio:0.##}x ({p.With} runs with it)");
    return found;
}
