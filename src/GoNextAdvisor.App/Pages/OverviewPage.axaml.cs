using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace GoNextAdvisor.App;

/// <summary>Everything about the current build on one page. The columns go below each other when the window is narrow.</summary>
public sealed partial class OverviewPage : UserControl
{
    private const double ThreeColumns = 900, TwoColumns = 620;
    private int _columns;

    public OverviewPage()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width >= ThreeColumns ? 3 : e.NewSize.Width >= TwoColumns ? 2 : 1);
    }

    private void OnShowBuilds(object? sender, RoutedEventArgs e) => ((MainViewModel)DataContext!).Tab = 1;

    private void Arrange(int columns)
    {
        if (_columns == columns) return;
        _columns = columns;
        if (Tiles.ItemsPanelRoot is UniformGrid tiles) tiles.Columns = columns == 3 ? 4 : 2;
        Columns.ColumnDefinitions = new ColumnDefinitions(columns switch { 3 => "6*,5*,210", 2 => "*,*", _ => "*" });
        Place(Improve, 0, 0);
        Place(Held, columns > 1 ? 1 : 0, columns > 1 ? 0 : 1);
        Place(StatList, columns - 1, columns switch { 3 => 0, 2 => 1, _ => 2 });
        // In two columns the short list of what is held leaves room for the stats below it.
        Grid.SetRowSpan(Improve, columns == 2 ? 2 : 1);

        static void Place(Control part, int column, int row)
        {
            Grid.SetColumn(part, column);
            Grid.SetRow(part, row);
        }
    }
}
