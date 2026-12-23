using System.Globalization;
using System.Text;

namespace ESeriesWiring.Core.Manuals;

/// <summary>A page of a document: which one it is in the PDF, what is written above it, and its text.</summary>
/// <param name="Height">For a width of <see cref="ManualPage.Width"/>.</param>
public sealed record ManualSheet(int Page, string Title, int Height, IReadOnlyList<ManualLine> Lines);

/// <summary>A document made of pages of a manual, as the library stores it. The pages themselves are drawn from the PDF.</summary>
/// <param name="Manual">The PDF in the library.</param>
public sealed record ManualSheets(string Manual, IReadOnlyList<ManualSheet> Pages)
{
    /// <summary>The keys of all documents from manuals begin with this.</summary>
    public const string KeyPrefix = "manual:";

    /// <summary>
    /// The places that have a text, with the lines each consists of. In the drawings "FUEL PUMP RELAY" is often written in
    /// three lines, one below the other. When the words are nowhere together, each of them counts.
    /// </summary>
    public IReadOnlyList<(int Page, IReadOnlyList<ManualLine> Lines)> Find(string text)
    {
        string[] words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return [];
        var hits = Each(l => Has(l, text.Trim()) ? [l] : null);
        if (words.Length == 1)
        {
            // "X18" means the connector, not X18165, as long as the document has it
            var whole = words[0].Any(char.IsDigit) ? hits.Where(h => IsWhole(h.Item2[0].Text, words[0])).ToList() : [];
            return whole.Count > 0 ? whole : hits;
        }
        // Whole and in parts, in the order of the pages
        var spread = Pages.SelectMany((page, i) => page.Lines.Where(l => Has(l, words[0]) && !Has(l, text.Trim())).Select(l => (i, Lines: Together(page, l, words)))
            .Where(h => h.Lines != null).Select(h => (h.i, h.Lines!))).ToList();
        var all = hits.Concat(spread).OrderBy(h => h.Item1).ToList();
        return all.Count > 0 ? all : Each(l => words.Any(w => w.Length > 1 && Has(l, w)) ? [l] : null);

        List<(int, IReadOnlyList<ManualLine>)> Each(Func<ManualLine, IReadOnlyList<ManualLine>?> hit) =>
            Pages.SelectMany((page, i) => page.Lines.Select(l => (i, Lines: hit(l))).Where(h => h.Lines != null).Select(h => (h.i, h.Lines!))).ToList();
    }

    static bool IsWhole(string line, string text)
    {
        for (int at = line.IndexOf(text, StringComparison.OrdinalIgnoreCase); at >= 0; at = line.IndexOf(text, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            if ((at == 0 || !char.IsLetterOrDigit(line[at - 1])) && (at + text.Length == line.Length || !char.IsLetterOrDigit(line[at + text.Length])))
                return true;
        }
        return false;
    }

    static bool Has(ManualLine line, string text) => line.Text.Contains(text, StringComparison.OrdinalIgnoreCase);

    /// <summary>The line with the first word and those below it, down to the last word; null when one is missing.</summary>
    static IReadOnlyList<ManualLine>? Together(ManualSheet page, ManualLine first, string[] words)
    {
        var lines = new List<ManualLine> { first };
        foreach (string word in words.Skip(1))
        {
            if (lines.Any(l => Has(l, word)))
                continue;
            var last = lines[^1];
            var next = page.Lines.Where(l => Has(l, word) && l.Y > last.Y && l.Y - last.Y < 2.6 * Math.Max(last.Height, l.Height) && l.X < last.X + last.Width && last.X < l.X + l.Width).MinBy(l => l.Y);
            if (next == null)
                return null;
            lines.Add(next);
        }
        return lines;
    }

    /// <summary>A line for the manual, one for each page, and below it one for each line of the page.</summary>
    internal string Write()
    {
        var text = new StringBuilder();
        text.Append(Manual).Append('\n');
        foreach (var page in Pages)
        {
            text.Append(CultureInfo.InvariantCulture, $"#{page.Page}\t{page.Height}\t{page.Title}\n");
            foreach (var line in page.Lines)
                text.Append(CultureInfo.InvariantCulture, $"{line.X} {line.Y} {line.Width} {line.Height}\t{line.Text}\n");
        }
        return text.ToString();
    }

    /// <exception cref="InvalidDataException"/>
    internal static ManualSheets Read(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var pages = new List<ManualSheet>();
        List<ManualLine> current = [];
        try
        {
            foreach (string line in lines.Skip(1))
            {
                if (line[0] == '#')
                {
                    string[] parts = line[1..].Split('\t', 3);
                    pages.Add(new ManualSheet(int.Parse(parts[0], CultureInfo.InvariantCulture), parts[2], int.Parse(parts[1], CultureInfo.InvariantCulture), current = []));
                    continue;
                }
                int tab = line.IndexOf('\t');
                int[] place = line[..tab].Split(' ').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray();
                current.Add(new ManualLine(line[(tab + 1)..], place[0], place[1], place[2], place[3]));
            }
            return new ManualSheets(lines[0], pages);
        }
        catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or ArgumentException)
        {
            throw new InvalidDataException("not the pages of a manual", ex);
        }
    }
}
