using System.Windows;
using System.Windows.Controls;

namespace ESeriesWiring.Views;

public partial class HelpView : UserControl
{
    public HelpView() => InitializeComponent();

    void OnShowKeys(object sender, RoutedEventArgs e) => ScrollTo(KeysPart);

    void OnShowLegend(object sender, RoutedEventArgs e) => ScrollTo(LegendPart);

    /// <summary>With as much below it as fits, not only so far that it begins to be seen.</summary>
    void ScrollTo(FrameworkElement part) => part.BringIntoView(new Rect(0, 0, 1, Math.Max(ActualHeight - 40, 100)));
}
