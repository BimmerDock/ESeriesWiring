using System.Windows.Media;
using System.Windows.Media.Imaging;
using BimmerDock.Ista;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Wds;
using ESeriesWiring.Localization;
using ESeriesWiring.Services;

namespace ESeriesWiring.ViewModels;

/// <summary>What the car must have for a document.</summary>
/// <param name="IsForOther">The car of the user does not have it, as far as they have told the app. The document can be opened all the same.</param>
public sealed record NeedNote(string Text, string Tip, bool IsForOther)
{
    /// <summary>For the lists, where a long text is cut.</summary>
    public string FullTip => Text + "\n\n" + Tip;

    public override string ToString() => Text;
}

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
        "8" => Loc.T("Series.8"),
        _ => series,
    };

    /// <summary>The name of a component without its code: "X114 Heated rear window" is a "Heated rear window". Empty when it is not known.</summary>
    public static string ComponentName(CarCatalog car, string code)
    {
        string name = car.FindComponent(code).FirstOrDefault()?.Name ?? "";
        return name.StartsWith(code, StringComparison.OrdinalIgnoreCase) ? name[code.Length..].Trim() : name;
    }

    /// <summary>What a document is called where its folder is not to be seen.</summary>
    public static (string Title, string Detail) Title(CarCatalog? car, WdsNode node)
    {
        if (PinListPage.CodeOf(node.DocKey) is { } module)
            return ($"{module} – {Loc.T("Pins.Title")}", car == null ? "" : ComponentName(car, module));
        var parent = car?.ParentOf(node);
        var (title, detail) = Entry(node, parent);
        // Inside a component folder the entry says "Pin assignment": as a title it needs the component too
        return (parent?.Code != null && title == Kind(node.Kind) ? $"{parent.Code} – {title}" : title, detail);
    }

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

    public static string Edition(int edition) => edition switch
    {
        LibraryEdition.Ista => "ISTA",
        LibraryEdition.Manuals => "PDF",
        _ => $"v{edition}",
    };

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

    /// <summary>What a car must have for a document, as a note; null when every car will do.</summary>
    public static NeedNote? NoteOf(CarCatalog? car, WdsNode node, VehicleFilter filter)
    {
        if (car?.NeedOf(node, filter) is not { } need)
            return null;
        bool? met = CarCatalog.IsMet(need, filter);
        return met == true ? null : new NeedNote(Loc.T(met == false ? "Doc.Need.Other" : "Doc.Need", TextOf(need)), Loc.T(met == false ? "Doc.Need.Other.Tip" : "Doc.Need.Tip"), met == false);
    }

    /// <summary>"Xenon light (522) + without Voice control (SES)"</summary>
    static string TextOf(Need need)
    {
        // "(A + B) / (A + C)" is shorter as "A + (B / C)"
        if (need is Need.Any either && either.Parts.All(p => p is Need.All) && either.Parts.Cast<Need.All>().Select(p => p.Parts.Select(q => q.ToString())).Aggregate((a, b) => a.Intersect(b)).ToHashSet() is { Count: > 0 } common)
        {
            var same = ((Need.All)either.Parts[0]).Parts.Where(p => common.Contains(p.ToString()!));
            var rest = Need.AnyOf(either.Parts.Cast<Need.All>().Select(p => Need.AllOf(p.Parts.Where(q => !common.Contains(q.ToString()!)))));
            return TextOf(Need.AllOf(same.Append(rest)));
        }
        var parts = need switch { Need.All all => all.Parts, Need.Any any => any.Parts, _ => [need] };
        // "Instrument panel (IKE, IKI)": several control units for the same purpose
        var texts = parts.OfType<Need.One>().GroupBy(o => (o.Kind, o.Without, Name: NameOf(o))).Select(g =>
        {
            string codes = string.Join(", ", g.Select(o => o.Code.ToUpperInvariant()));
            string text = g.Key.Kind == NeedKind.Other ? g.Key.Name : g.Key.Name.Equals(codes, StringComparison.OrdinalIgnoreCase) ? codes : $"{g.Key.Name} ({codes})";
            return g.Key.Without ? Loc.T("Doc.Need.Without", text) : text;
        }).ToList();
        texts.AddRange(parts.Where(p => p is not Need.One).Select(p => TextOf(p) is var inner && inner.Contains(p is Need.All ? " + " : " / ") ? $"({inner})" : inner));
        return string.Join(need is Need.All ? " + " : " / ", texts);
    }

    /// <summary>ISTA puts some things as a question for the mechanic: "Telephone connection for Siemens S10 available?"</summary>
    static string NameOf(Need.One one)
    {
        string name = LibraryService.Library?.NameOf(one.Kind, one.Code) ?? one.Code;
        // "Stability controlDSC5": the code is added anyway
        if (one.Kind == NeedKind.ControlUnit && name.Length > one.Code.Length && name.EndsWith(one.Code, StringComparison.OrdinalIgnoreCase))
            return name[..^one.Code.Length].TrimEnd(' ', '-', ',');
        return one.Kind != NeedKind.Other ? name : name.TrimEnd('?', ' ') is var text && text.EndsWith(" available", StringComparison.Ordinal) ? text[..^10] : text.Replace("Does the vehicle have a ", "");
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
