using System.Windows.Media;
using System.Windows.Media.Imaging;
using ESeriesWiring.Core.Ista;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Wds;
using ESeriesWiring.Localization;

namespace ESeriesWiring.ViewModels;

/// <summary>Names, icons and pictures that several pages show in the same way.</summary>
static class Labels
{
    public static string Kind(DocKind kind) => kind switch
    {
        DocKind.Diagram => Loc.T("Kind.Diagram"),
        DocKind.Location => Loc.T("Kind.Location"),
        DocKind.Connector => Loc.T("Kind.Connector"),
        DocKind.Pinout => Loc.T("Kind.Pinout"),
        DocKind.Values => Loc.T("Kind.Values"),
        DocKind.Help => Loc.T("Kind.Help"),
        DocKind.Check => Loc.T("Kind.Check"),
        DocKind.Description => Loc.T("Kind.Description"),
        DocKind.Measuring => Loc.T("Kind.Measuring"),
        _ => Loc.T("Kind.Other"),
    };

    public const string FolderGlyph = "";
    public const string ComponentGlyph = "";

    public static string Glyph(DocKind kind) => kind switch
    {
        DocKind.Diagram => "",
        DocKind.Location => "",
        DocKind.Connector => "",
        DocKind.Pinout => "",
        DocKind.Values => "",
        DocKind.Help => "",
        DocKind.Check => "",
        DocKind.Description => "",
        DocKind.Measuring => "",
        _ => "",
    };

    public static string Glyph(WdsNode node) => node.IsDocument ? Glyph(node.Kind) : node.Code != null ? ComponentGlyph : FolderGlyph;

    /// <summary>"3 Series", "X5"</summary>
    public static string Series(string series) => series switch
    {
        "1" => Loc.T("Series.1"),
        "3" => Loc.T("Series.3"),
        "5" => Loc.T("Series.5"),
        "6" => Loc.T("Series.6"),
        "7" => Loc.T("Series.7"),
        _ => series,
    };

    public static string Chassis(LibraryModel model) => string.Join(" · ", model.Chassis);

    /// <summary>"03/1994 – 09/1998", "from 09/1998" or empty.</summary>
    public static string Period(LibraryModel model) => (model.From, model.To) switch
    {
        ({ } from, { } to) => $"{Month(from)} – {Month(to)}",
        ({ } from, null) => Loc.T("Car.From", Month(from)),
        _ => "",
    };

    /// <summary>"2006-03" → "03/2006"</summary>
    public static string Month(string iso) => $"{iso[5..]}/{iso[..4]}";

    public static string Edition(int edition) => edition == IstaSource.Edition ? "ISTA" : $"v{edition}";

    /// <summary>What an entry of the tree is called: entries that only repeat the code of their folder get their type as name.</summary>
    public static (string Name, string Detail) Entry(WdsNode node, WdsNode? parent)
    {
        if (!node.IsDocument)
            return (node.Name, "");
        var split = LeafName.Split(node.Name);
        string name = split.Name;
        if (parent?.Code != null && (name.Equals(parent.Code, StringComparison.OrdinalIgnoreCase) || name.Equals(parent.Name, StringComparison.OrdinalIgnoreCase)
            || name.Replace('_', '*').Equals(parent.Code, StringComparison.OrdinalIgnoreCase)))
            name = Kind(node.Kind);
        return (name, split.Condition);
    }

    /// <summary>Null when the data is no picture.</summary>
    public static ImageSource? Picture(byte[]? data, int decodeWidth = 0)
    {
        if (data == null)
            return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0)
                image.DecodePixelWidth = decodeWidth;
            image.StreamSource = new MemoryStream(data);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException)
        {
            return null;
        }
    }
}
