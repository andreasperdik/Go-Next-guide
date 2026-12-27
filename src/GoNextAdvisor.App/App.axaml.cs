using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.App;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var knowledge = Knowledge.Load();
            var userData = new UserData();
            var monitor = new GameMonitor(knowledge, userData);
            var model = new MainViewModel(knowledge, userData, monitor.TryUnknownBuild);
            monitor.Updated += state => Dispatcher.UIThread.Post(() => model.Show(state));
            desktop.MainWindow = new MainWindow { DataContext = model };
            // What the player has unlocked. The game saves it now and then, also while no run is loaded.
            var progress = new SaveFile();
            var logs = new RunLogs();
            var achievements = new SteamAchievements();
            void ReadProgress()
            {
                if (progress.ReadIfChanged() is { } save) model.Show(save);
                if (logs.ReadIfChanged() is { } minutes) model.RunMinutes = minutes;
                model.Show(achievements.ReadIfChanged(), achievements.Problem);
            }
            var timer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) => ReadProgress());
            ReadProgress();
            timer.Start();
            desktop.Exit += (_, _) => monitor.Dispose();
            monitor.Start();
            _ = GameIcons.Load();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
