using Avalonia.Controls;
using Avalonia.Interactivity;

namespace GoNextAdvisor.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ShowNote();
        GameIcons.Loaded += ShowNote;
        Closed += (_, _) => GameIcons.Loaded -= ShowNote;
    }

    private void ShowNote() => Note.Text = GameIcons.Problem != "" ? GameIcons.Problem : "For solo runs, ranked ones too. The advisor only reads the game and never changes it.";

    private MainViewModel Model => (MainViewModel)DataContext!;

    private void OnTryUnknownBuild(object? sender, RoutedEventArgs e) => Model.TryUnknownBuild();
    private void OnSurprise(object? sender, RoutedEventArgs e) => Model.SurpriseMe();
    private void OnClearPlan(object? sender, RoutedEventArgs e) => Model.ClearPlan();
    private void OnPlanCharacter(object? sender, RoutedEventArgs e) => Model.PlanCharacter();
    private void OnChooseBuild(object? sender, RoutedEventArgs e) => Model.Choose(Row<BuildRow>(sender));
    private void OnCopyRun(object? sender, RoutedEventArgs e) => Model.Choose(Row<TopRunRow>(sender));
    private void OnHideRankedWarning(object? sender, RoutedEventArgs e) => Model.HideRankedWarning();
    private void OnShowBuilds(object? sender, RoutedEventArgs e) => Model.Tab = 1;
    private void OnBuildWorked(object? sender, RoutedEventArgs e) => Model.Judge(Row<BuildRow>(sender).Key, true);
    private void OnBuildFailed(object? sender, RoutedEventArgs e) => Model.Judge(Row<BuildRow>(sender).Key, false);
    private void OnWorked(object? sender, RoutedEventArgs e) => Model.Judge(Row<IdeaRow>(sender).Key, true);
    private void OnFailed(object? sender, RoutedEventArgs e) => Model.Judge(Row<IdeaRow>(sender).Key, false);
    private void OnPlan(object? sender, RoutedEventArgs e) => Model.TogglePlanned(Row<LibraryRow>(sender).Thing);

    private static T Row<T>(object? sender) => (T)((Control)sender!).DataContext!;
}
