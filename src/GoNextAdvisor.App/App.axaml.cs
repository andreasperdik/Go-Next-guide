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
            desktop.Exit += (_, _) => monitor.Dispose();
            monitor.Start();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
