using System.Windows;
using System.Windows.Controls;

namespace ESeriesWiring.Views;

public partial class CarsView : UserControl
{
    public CarsView() => InitializeComponent();

    /// <summary>The cards choose their size so that all cars fit below the recently used ones.</summary>
    void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double recent = RecentBox.IsVisible ? RecentBox.ActualHeight + RecentBox.Margin.Bottom : 0;
        CarList.Tag = Math.Max(0, Math.Floor(Scroll.ActualHeight - recent - 24));
    }
}
