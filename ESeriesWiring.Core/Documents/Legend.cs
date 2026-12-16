using System.Net;
using System.Text.RegularExpressions;

namespace ESeriesWiring.Core.Documents;

/// <summary>A symbol of the diagrams: the picture and the words of the original.</summary>
/// <param name="Name">The name of its picture ("symbol01").</param>
public sealed record LegendSymbol(string Name, byte[] Picture, IReadOnlyList<string> Text);

/// <summary>The page "Wiring Diagram Symbols and Wire Colors" of WDS, which is the same for every car.</summary>
public sealed record Legend(IReadOnlyList<LegendSymbol> Symbols, IReadOnlyList<(string Code, string Name)> Colours);

public static partial class LegendReader
{
    /// <summary>The page in the folder of a language (each car has the same copy) with its pictures; null when it is missing.</summary>
    public static (string Html, IReadOnlyList<(string Name, byte[] Data)> Pictures)? ReadFiles(string languageFolder)
    {
        string pictures = Path.Combine(languageFolder, "images", "symbols");
        string? page = Directory.Exists(languageFolder) ? Directory.EnumerateDirectories(languageFolder).Order()
            .Select(d => Path.Combine(d, "symbols.htm")).FirstOrDefault(File.Exists) : null;
        if (page == null || !Directory.Exists(pictures))
            return null;
        string html = Library.LibraryBuilder.Decode(File.ReadAllBytes(page));
        var found = Entries(html).Select(e => e.Name).Where(n => !IsColour(n)).Distinct()
            .Select(n => (Name: n, File: Path.Combine(pictures, n + ".gif"))).Where(p => File.Exists(p.File))
            .Select(p => (p.Name, File.ReadAllBytes(p.File))).ToList();
        return found.Count == 0 ? null : (html, found);
    }

    public static Legend Read(string html, Func<string, byte[]?> picture)
    {
        var symbols = new List<LegendSymbol>();
        var colours = new List<(string, string)>();
        foreach (var (name, text) in Entries(html))
        {
            if (IsColour(name))
            {
                if (text is [var code, var colour, ..])
                    colours.Add((code, colour));
            }
            else if (picture(name) is { } data)
            {
                symbols.Add(new LegendSymbol(name, data, text));
            }
        }
        return new Legend(symbols.OrderBy(s => s.Name, StringComparer.Ordinal).ToList(), colours);
    }

    static bool IsColour(string name) => name.StartsWith("wc_", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every picture of the page and the lines that follow it, up to the next one.</summary>
    static IEnumerable<(string Name, IReadOnlyList<string> Text)> Entries(string html)
    {
        foreach (Match m in Entry().Matches(html))
        {
            string text = Tag().Replace(LineEnd().Replace(m.Groups["text"].Value.ReplaceLineEndings(" "), "\n"), "");
            yield return (m.Groups["name"].Value.ToLowerInvariant(),
                text.Split('\n').Select(l => Spaces().Replace(WebUtility.HtmlDecode(l), " ").Trim()).Where(l => l.Length > 0).ToList());
        }
    }

    [GeneratedRegex("""<img[^>]*/symbols/(?<name>\w+)\.gif[^>]*>(?<text>.*?)(?=<img|<hr|</body|$)""", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Entry();

    [GeneratedRegex("</td>|</tr>|<br>", RegexOptions.IgnoreCase)]
    private static partial Regex LineEnd();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
