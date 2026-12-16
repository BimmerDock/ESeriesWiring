using System.Windows.Controls;
using ESeriesWiring.ViewModels;

namespace ESeriesWiring.Views;

public partial class LegendView : UserControl
{
    public LegendView()
    {
        InitializeComponent();
        // The symbols are only read when somebody wants to see them
        IsVisibleChanged += (_, _) => Load();
        DataContextChanged += (_, _) => Load();
    }

    void Load()
    {
        if (IsVisible)
            (DataContext as LegendViewModel)?.Load();
    }
}
