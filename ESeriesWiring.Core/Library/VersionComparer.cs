using System.Text.RegularExpressions;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Documents;

namespace ESeriesWiring.Core.Library;

/// <summary>What is different in a newer version of a diagram: labels that are gone and labels that are new.</summary>
public sealed record VersionChanges(IReadOnlyList<string> Removed, IReadOnlyList<string> Added)
{
    public bool IsNone => Removed.Count == 0 && Added.Count == 0;
}

/// <summary>
/// Compares two versions of a document by what they say. The editions draw and translate differently all the time; what
/// counts are the technical labels: codes, pins, wire colours and sections, fuses.
/// </summary>
public static partial class VersionComparer
{
    public static VersionChanges Compare(Diagram older, Diagram newer)
    {
        var before = Labels(older);
        var after = Labels(newer);
        return new VersionChanges(Surplus(before, after), Surplus(after, before));

        static List<string> Surplus(Dictionary<string, int> of, Dictionary<string, int> over) =>
            of.Where(l => l.Value > over.GetValueOrDefault(l.Key)).Select(l => l.Key).OrderBy(Rank).ThenBy(l => l, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>What matters most at the car comes first: wire colours, then fuses and cross sections; names of terminals (31L) last.</summary>
    static int Rank(string label) => Colours().IsMatch(label) && label.Split('/').All(c => WireColours.All.Any(w => w.Code == c)) ? 0 : Values().IsMatch(label) ? 1 : Terminals().IsMatch(label) ? 3 : 2;

    /// <summary>The same words, whatever their layout.</summary>
    public static bool SameText(WdsDocument a, WdsDocument b) => Plain(a) == Plain(b);

    static string Plain(WdsDocument page) =>
        string.Concat(page.Title, HtmlDocumentReader.PlainText(page)).Where(char.IsLetterOrDigit).Aggregate(new System.Text.StringBuilder(), (text, c) => text.Append(char.ToLowerInvariant(c))).ToString();

    static Dictionary<string, int> Labels(Diagram diagram)
    {
        var labels = new Dictionary<string, int>();
        foreach (var run in diagram.Texts.SelectMany(t => t.Runs))
        {
            string text = Spaces().Replace(run.Text, "").TrimEnd('.').Replace(',', '.');
            if (text.Length > 0 && !Words().IsMatch(text) && !NotTechnical().IsMatch(text))
                labels[text] = labels.GetValueOrDefault(text) + 1;
        }
        return labels;
    }

    [GeneratedRegex(@"^[A-Z]{2}(?:/[A-Z]{2})*$")]
    private static partial Regex Colours();

    [GeneratedRegex(@"^(?:\d+(?:\.\d+)?A|\d*\.\d+)$")]
    private static partial Regex Values();

    [GeneratedRegex(@"^\d{2}[A-Z]{0,3}$")]
    private static partial Regex Terminals();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>Designations are translated anew in each edition.</summary>
    [GeneratedRegex(@"\p{Ll}{2}")]
    private static partial Regex Words();

    /// <summary>The number of the drawing, the sign for "see legend" and countries.</summary>
    [GeneratedRegex(@"^(?:0140|SP0000\d+|LHD|RHD|USA|US|ECE)$")]
    private static partial Regex NotTechnical();
}
