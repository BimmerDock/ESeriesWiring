using System.Text.RegularExpressions;

namespace ESeriesWiring.Core.Manuals;

/// <summary>A part of a book: pages that follow each other under the same heading.</summary>
/// <param name="Number">"0670.2", or empty: the oldest books only count their pages.</param>
/// <param name="Title">As it is printed, in capitals; empty when it could not be read.</param>
/// <param name="First">The first page of the PDF, from 0.</param>
/// <param name="PageTitles">What is printed below the heading of each page, or empty.</param>
public sealed record ManualSection(string Number, string Title, int First, IReadOnlyList<string> PageTitles)
{
    public int Count => PageTitles.Count;
}

/// <summary>
/// Finds the sections of a scanned book by the headings of its pages. Over the years they were printed in three ways:
/// "118 SPEEDOMETER" with the number of the page, "0670-8 POWER DISTRIBUTION" with section and page, and at last the title
/// on the left with "0670.2-02" sideways at the right edge (only "0670-02" in the books of the E32).
/// </summary>
public static partial class ManualSections
{
    /// <summary>The headings are in this part of a page, and at least this high (small print of a drawing can be right below).</summary>
    const double HeadingArea = 0.115, EdgeHeadingArea = 0.145;
    const int LeastHeight = 16;

    enum Style { PageNumber, SectionAbove, SectionAtEdge }

    sealed record Heading(string Number, string Title, string Below);

    public static IReadOnlyList<ManualSection> Find(IReadOnlyList<ManualPage> pages)
    {
        // Either all page numbers of a book have the part of the section or none: a mixture is misread
        var edge = new[] { EdgeNumber(), ShortEdgeNumber() }.Select(form => pages.Select(p => AtEdge(p, form)).ToList()).MaxBy(e => e.Count(h => h != null))!;
        var above = pages.Select(Above).ToList();
        var numbered = pages.Select(Numbered).ToList();
        int edges = edge.Count(h => h != null), aboves = above.Count(h => h != null), numbers = numbered.Count(h => h != null);
        var (style, headings) = edges >= Math.Max(aboves, numbers) ? (Style.SectionAtEdge, edge) : aboves >= numbers ? (Style.SectionAbove, above) : (Style.PageNumber, numbered);
        return style == Style.PageNumber ? ByTitle(headings) : ByNumber(headings);
    }

    static List<ManualSection> ByNumber(List<Heading?> headings)
    {
        var numbers = headings.Select(h => h?.Number).ToList();
        // A number that only one page has, in the middle of another section, was misread – unless its title is another one too
        for (int i = 1; i + 1 < numbers.Count; i++)
        {
            if (numbers[i] != numbers[i - 1] && numbers[i - 1] is { } before && before == numbers[i + 1] && !HasOwnTitle(i))
                numbers[i] = before;
        }
        // Pages without one belong to those before them
        for (int i = 1; i < numbers.Count; i++)
            numbers[i] ??= numbers[i - 1];
        return Divide(headings, (a, b) => numbers[a] == numbers[b], i => numbers[i] ?? "");

        bool HasOwnTitle(int i) => headings[i]?.Title is { Length: > 0 } title
            && new[] { headings[i - 1]?.Title, headings[i + 1]?.Title }.Where(t => !string.IsNullOrEmpty(t)).ToList() is { Count: > 0 } around && around.All(t => !ManualTitles.IsSimilar(t!, title));
    }

    static List<ManualSection> ByTitle(List<Heading?> headings)
    {
        var titles = headings.Select(h => h?.Title is { Length: > 0 } title ? title : null).ToList();
        for (int i = 1; i < titles.Count; i++)
            titles[i] ??= titles[i - 1];
        return Divide(headings, (a, b) => titles[a] == titles[b] || titles[a] != null && titles[b] != null && ManualTitles.IsSimilar(titles[a]!, titles[b]!), _ => "");
    }

    static List<ManualSection> Divide(List<Heading?> headings, Func<int, int, bool> isSame, Func<int, string> numberOf)
    {
        var sections = new List<ManualSection>();
        for (int first = 0; first < headings.Count;)
        {
            int end = first + 1;
            while (end < headings.Count && isSame(end - 1, end))
                end++;
            var own = headings.GetRange(first, end - first);
            sections.Add(new ManualSection(numberOf(first), ManualTitles.MostCommon(own.Select(h => h?.Title ?? "")), first, own.Select(h => h?.Below ?? "").ToList()));
            first = end;
        }
        return sections;
    }

    static Heading? AtEdge(ManualPage page, Regex form)
    {
        var number = page.Edge.Select(t => form.Match(Digits(t))).FirstOrDefault(m => m.Success);
        if (number == null)
            return null;
        var lines = HeadingLines(page, EdgeHeadingArea).Where(l => l.X < ManualPage.Width * 0.6).ToList();
        // The logo is read as a word in front of the title
        string title = lines.Select(l => Logo().Replace(l.Text, "").Trim()).FirstOrDefault(t => IsTitle(t)) ?? "";
        return new Heading(number.Groups["section"].Value + (number.Groups["part"].Success ? $".{number.Groups["part"].Value}" : ""), ManualTitles.Letters(title), "");
    }

    static Heading? Above(ManualPage page)
    {
        var lines = HeadingLines(page, HeadingArea);
        foreach (var line in lines)
        {
            if (SectionNumber().Match(line.Text) is not { Success: true } match)
                continue;
            var (title, below) = Beside(lines, line, match.Groups["before"].Value + match.Groups["after"].Value);
            return new Heading(match.Groups["section"].Value, title, below);
        }
        return null;
    }

    static Heading? Numbered(ManualPage page)
    {
        var lines = HeadingLines(page, HeadingArea);
        foreach (var line in lines)
        {
            if (PageNumber().Match(line.Text) is not { Success: true } match)
                continue;
            var (title, below) = Beside(lines, line, match.Groups["before"].Value + match.Groups["after"].Value);
            if (title.Length > 0)
                return new Heading("", title, below);
        }
        return null;
    }

    /// <summary>The title in the line of a number, whether it was recognised together with it or apart, and the line below it.</summary>
    static (string Title, string Below) Beside(List<ManualLine> lines, ManualLine number, string rest)
    {
        var parts = lines.Where(l => l != number && Math.Abs(l.Y - number.Y) <= 12 && IsTitle(l.Text)).OrderBy(l => l.X).ToList();
        string title = IsTitle(rest) ? rest.Trim() : string.Join(' ', parts.Select(l => l.Text.Trim()));
        var below = lines.FirstOrDefault(l => l.Y - number.Y is > 25 and < 75 && !l.Text.StartsWith('(') && IsTitle(l.Text) && l.Text.Length > 4);
        return (ManualTitles.Letters(title), ManualTitles.Letters(below?.Text.Trim() ?? ""));
    }

    static List<ManualLine> HeadingLines(ManualPage page, double part) =>
        page.Lines.Where(l => l.Y < page.Height * part && l.Height >= LeastHeight).OrderBy(l => l.Y).ThenBy(l => l.X).ToList();

    /// <summary>Titles are printed in capitals.</summary>
    static bool IsTitle(string text)
    {
        int capitals = text.Count(char.IsUpper), small = text.Count(char.IsLower);
        return capitals >= 3 && small <= capitals / 4;
    }

    static string Digits(string text) => text.Replace('O', '0').Replace('o', '0').Replace('l', '1').Replace('I', '1');

    [GeneratedRegex(@"(?<!\d)(?<section>\d{4})\s*[.,-]\s*(?<part>\d{1,2})\s*[-–—.]\s*\d{1,3}(?!\d)|(?<!\d)(?<section>\d{4})\s(?<part>\d)\s?-\s?\d{2}(?!\d)")]
    private static partial Regex EdgeNumber();

    [GeneratedRegex(@"^\W*(?<section>\d{4}[a-z]?)\s*[-–—]\s*(?:\d{1,3}|[a-z])\W*$")]
    private static partial Regex ShortEdgeNumber();

    [GeneratedRegex(@"^(?<before>[^\d]*)(?<!\d)(?<section>\d{4}[A-Z]?)\s*[-–—]\s*\d{1,3}\b(?<after>.*)$")]
    private static partial Regex SectionNumber();

    [GeneratedRegex(@"^(?:(?<number>\d{1,3})\b(?!\s*[-./]\s*\d)(?<after>.*)|(?<before>.*?)(?<=\s)(?<number>\d{1,3}))$")]
    private static partial Regex PageNumber();

    [GeneratedRegex(@"^\W*BMW\b\W*")]
    private static partial Regex Logo();
}
