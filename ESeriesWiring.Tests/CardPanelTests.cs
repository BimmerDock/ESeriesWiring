using ESeriesWiring.Controls;

namespace ESeriesWiring.Tests;

public sealed class CardPanelTests
{
    static int Columns(int count, double width, double height) =>
        CardPanel.ChooseColumns(count, width, height, least: 210, most: 380, gap: 14, heightOf: w => w * 0.533 + 62);

    [Theory]
    // A large screen: three full rows of large cards instead of two short ones of small cards
    [InlineData(18, 2250, 1080, 6)]
    [InlineData(18, 1610, 760, 6)]
    // Not everything fits: the smallest cards, so that there is the least to scroll
    [InlineData(18, 970, 480, 4)]
    [InlineData(18, 200, 400, 1)]
    // Cards do not grow beyond their largest size only to fill a row
    [InlineData(2, 2250, 1080, 6)]
    public void Columns_fill_the_window(int count, double width, double height, int columns) => Assert.Equal(columns, Columns(count, width, height));
}
