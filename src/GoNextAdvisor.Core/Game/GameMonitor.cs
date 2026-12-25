using GoNextAdvisor.Core.Advice;

namespace GoNextAdvisor.Core.Game;

/// <param name="Status">What is going on, in one line for the player.</param>
/// <param name="Warning">Something the player should know about the data, or null.</param>
/// <param name="CanTryUnknownBuild">True while an unknown game version waits for the player's decision.</param>
public sealed record MonitorState(string Status, Snapshot? Run = null, string? Warning = null, bool CanTryUnknownBuild = false);

/// <summary>Follows the game in the background: finds it, reads it a few times a second, and reconnects.</summary>
public sealed class GameMonitor(Knowledge knowledge, UserData userData) : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(300);
    // A single read can fall into the moment the game changes a list, so a few failures in a row are normal.
    private const int FailuresAllowed = 5;

    private readonly CancellationTokenSource _stop = new();
    private volatile bool _tryUnknownBuild;

    /// <summary>Raised on a background thread after every read.</summary>
    public event Action<MonitorState>? Updated;

    public void Start() => Task.Run(Loop);
    public void TryUnknownBuild() => _tryUnknownBuild = true;
    public void Dispose() => _stop.Cancel();

    private async Task Loop()
    {
        while (!_stop.IsCancellationRequested)
        {
            GameProcess? game = null;
            try
            {
                var status = "The live build needs Windows";
                if (OperatingSystem.IsWindows()) game = GameProcess.Find(out status);
                if (game is null) Report(new MonitorState(status));
                else await Follow(game);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                // Whatever goes wrong here must show up in the window, or it would look frozen.
                Report(new MonitorState($"Can't read this version of the game: {e.Message}"));
                await Pause(TimeSpan.FromSeconds(10));
            }
            finally { game?.Dispose(); }
            await Pause(TimeSpan.FromSeconds(1));
        }
    }

    private async Task Follow(GameProcess game)
    {
        Report(new MonitorState("Checking the game version"));
        var id = GameFiles.Identify(game.Folder);
        string? warning = null;
        if (GameFiles.KnownBuild(id) is null)
        {
            while (!_tryUnknownBuild)
            {
                if (!game.IsAlive) return;
                Report(new MonitorState("Unknown game version, so no live data. The library may be out of date.", CanTryUnknownBuild: true));
                await Pause(TimeSpan.FromSeconds(1));
            }
            warning = "New game version, not tested. Check the numbers against the game.";
        }

        var reader = new GameReader(game, game.GameAssembly, LayoutExtractor.Extract(game.Folder));
        var catalogRead = false;
        var failures = 0;
        Snapshot? last = null;
        while (game.IsAlive)
        {
            if (!catalogRead && reader.ReadCatalog() is { } catalog)
            {
                catalogRead = true;
                userData.SaveCatalog(id, catalog);
                if (TextChanges.Compare(knowledge, catalog) is { Any: true } changes)
                    warning = $"{warning} The game's texts have changed, so advice about these may be wrong: {Describe(changes)}".Trim();
            }

            var result = reader.Read();
            failures = result.State == ReadState.NotReady ? failures + 1 : 0;
            if (result.State == ReadState.NotReady && failures <= FailuresAllowed && last is not null)
                Report(new MonitorState("Live", last, warning));
            else
            {
                last = result.Snapshot is { NotSoloReason: null } ? result.Snapshot : null;
                Report(result.Snapshot is { NotSoloReason: { } reason }
                    ? new MonitorState($"Paused, because {reason}. Live advice is for solo runs.", null, warning)
                    : new MonitorState(last is null ? result.Message : "Live", last, warning));
            }
            await Pause(Interval);
        }
    }

    private static string Describe(TextChanges changes)
    {
        var names = changes.Changed.Concat(changes.New.Select(n => n + " (new)")).Concat(changes.Removed.Select(n => n + " (gone)")).ToList();
        return string.Join(", ", names.Take(8)) + (names.Count > 8 ? $" and {names.Count - 8} more" : "") + ".";
    }

    private void Report(MonitorState state) => Updated?.Invoke(state);
    private Task Pause(TimeSpan time) => Task.Delay(time, _stop.Token);
}
