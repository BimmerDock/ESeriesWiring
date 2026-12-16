using System.Globalization;
using System.Windows.Data;

namespace ESeriesWiring.Ui;

/// <summary>
/// Number of card columns for an available width: one column below <see cref="TwoColumnsFrom"/>, two below
/// <see cref="ThreeColumnsFrom"/>, three above it.
/// </summary>
public sealed class WidthToColumnsConverter : IValueConverter
{
    public double TwoColumnsFrom { get; set; } = 760;

    public double ThreeColumnsFrom { get; set; } = double.PositiveInfinity;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        double width = value is double d ? d : 0;
        return width >= ThreeColumnsFrom ? 3 : width >= TwoColumnsFrom ? 2 : 1;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Two columns when the navigation labels are shown, one (stacked) when the pane is compact.</summary>
public sealed class BoolToColumnsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? 2 : 1;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
