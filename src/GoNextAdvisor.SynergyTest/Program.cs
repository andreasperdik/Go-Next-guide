using System.Globalization;
using System.Text;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Evidence;

// Tests the synergies against the logs of finished runs. It only reads the logs and doesn't need the game.
// Usage: GoNextSynergyTest [folder with run logs] [evidence.json to update]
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

var findings = SynergyTests.Run(Knowledge.Load(), logs, EvidenceFile.CharacterPairs());
report.AppendLine($"{logs.Count} runs, {logs.Select(l => l.GameVersion).Distinct().Count()} game versions, characters: {string.Join(", ", logs.CountBy(l => l.Character).Select(c => $"{c.Key} {c.Value}"))}");
foreach (var (title, outcome) in new[] { ("SUPPORTED", Outcome.Supported), ("AGAINST", Outcome.Against) })
{
    report.AppendLine($"\n{title}");
    foreach (var f in findings.Where(f => f.Outcome == outcome).OrderByDescending(f => f.Strength)) report.AppendLine($"[{f.Strength}] {f.Test}\n    {f.Note}");
}
var open = findings.Where(f => f.Outcome == Outcome.Untested).OrderByDescending(f => f.Runs).ToList();
report.AppendLine($"\nNOT SETTLED: {open.Count}. The ones with the most runs:");
foreach (var f in open.Take(25)) report.AppendLine($"- {f.Test}: {f.Note}");

Console.WriteLine(report);
var path = Path.Combine(AppContext.BaseDirectory, "synergy-test.txt");
File.WriteAllText(path, report.ToString());
Console.WriteLine($"Saved as {path}");
if (args.Length > 1)
{
    var known = File.Exists(args[1]) ? EvidenceFile.Read(File.ReadAllText(args[1])) : [];
    File.WriteAllText(args[1], EvidenceFile.Write(EvidenceFile.Merge(known, findings)));
}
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
