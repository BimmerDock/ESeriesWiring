using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ESeriesWiring.Core.Manuals;

/// <summary>Titles that were recognised in scanned pages: which of several readings is right, and how they look in a list.</summary>
public static partial class ManualTitles
{
    static readonly HashSet<string> Small = ["and", "for", "with", "of", "to", "in", "on", "the", "by", "or", "from", "off", "not", "at"];

    /// <summary>Short words that are no abbreviations.</summary>
    static readonly HashSet<string> Short = ["air", "bag", "box", "fan", "hot", "key", "lid", "low", "oil", "top", "two", "seat", "fog", "map", "aid", "gas", "use", "how", "car", "sun", "hi", "level", "motor", "power"];

    /// <summary>The reading most pages agree on; of equally frequent ones the longest.</summary>
    public static string MostCommon(IEnumerable<string> readings) =>
        readings.Where(t => t.Length > 0).GroupBy(t => t).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key.Length).FirstOrDefault()?.Key ?? "";

    /// <summary>
    /// The same section has the same title in the books of other years: a reading that only one book has becomes that of the
    /// others when it is nearly the same, and a missing one is taken from them.
    /// </summary>
    /// <param name="votes">How many books have a title, for the number of this section.</param>
    public static string Correct(string title, IReadOnlyDictionary<string, int> votes)
    {
        if (votes.Count == 0)
            return title;
        if (title.Length == 0)
            return votes.OrderByDescending(v => v.Value).ThenByDescending(v => v.Key.Length).First().Key;
        int own = votes.GetValueOrDefault(title);
        var better = votes.Where(v => v.Value > own && IsSimilar(v.Key, title)).OrderByDescending(v => v.Value).ThenBy(v => v.Key, StringComparer.Ordinal).FirstOrDefault();
        return better.Key ?? title;
    }

    /// <summary>Apart from a few letters it is the same text.</summary>
    public static bool IsSimilar(string a, string b)
    {
        string x = Plain(a), y = Plain(b);
        // "FUSE 1" and "FUSE 2" differ on purpose
        if (!x.Where(char.IsDigit).SequenceEqual(y.Where(char.IsDigit)))
            return false;
        int longest = Math.Max(x.Length, y.Length);
        return longest > 0 && Distance(x, y) <= Math.Max(1, longest / 7);
    }

    /// <summary>"DISTR1BUTION": a digit between letters was one of them.</summary>
    public static string Letters(string text) => DigitInWord().Replace(text, m => m.Value == "0" ? "O" : "I");

    /// <summary>"KIO", "Cloo", "SI17": the codes of relays, connectors and splices, whose digits were taken for letters.</summary>
    public static string Codes(string text) => MisreadCode().Replace(text, m => m.Value[0] + string.Concat(m.Value.Skip(1).Select(c => c is 'I' or 'l' ? '1' : c is 'O' or 'o' ? '0' : c)));

    static string Plain(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToUpperInvariant();

    static int Distance(string a, string b)
    {
        int[] row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
                (diagonal, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1)));
        }
        return row[b.Length];
    }

    /// <summary>"HEATING AND A/C (DME 1.3)" → "Heating and A/C (DME 1.3)": easier to read in a long list. Mixed texts stay as they are.</summary>
    public static string Tidy(string title)
    {
        if (title.Any(char.IsLower) && title.Count(char.IsLower) > title.Count(char.IsUpper) / 3)
            return title;
        var text = new StringBuilder();
        int end = 0;
        foreach (Match word in Word().Matches(title))
        {
            text.Append(title, end, word.Index - end);
            text.Append(Tidy(word.Value.ToUpperInvariant(), isFirst: end == 0, isAlone: word.Index > 0 && title[word.Index - 1] == '(' && word.Index + word.Length < title.Length && title[word.Index + word.Length] == ')'));
            end = word.Index + word.Length;
        }
        return Spaces().Replace(text.Append(title, end, title.Length - end).ToString().Replace("( ", "(").Replace(" )", ")"), " ").Trim(' ', '-', '.', ',', ':', ';', '_', '*') is var tidy
            ? Model().Replace(Motronic().Replace(tidy, "M1."), m => m.Groups["number"].Value + m.Groups["kind"].Value switch { "CSI" => "CSi", "IL" => "iL", var kind => kind.ToLowerInvariant() }) : "";
    }

    static string Tidy(string word, bool isFirst, bool isAlone)
    {
        string lower = word.ToLowerInvariant();
        if (Small.Contains(lower))
            return isFirst ? Capital(lower) : lower;
        if (Short.Contains(lower))
            return Capital(lower);
        // Abbreviations: "(ZKE)", "ABS", "DME", "IHKR", "M20"
        return isAlone && word.Length <= 6 || word.Length <= 3 || word.Any(char.IsDigit) || !word.Any(c => "AEIOUY".Contains(c)) || KnownShort().IsMatch(word) ? word : Capital(lower);
    }

    static string Capital(string word) => char.ToUpper(word[0], CultureInfo.InvariantCulture) + word[1..];

    [GeneratedRegex(@"^(IHKR|IHKA|IHKS|AEGS|SRA|MOTR|TXD|EDC|EML|DWA|ETACS)$")]
    private static partial Regex KnownShort();

    [GeneratedRegex(@"(?<=\p{L}{2})[01](?=\p{L})|(?<=\p{L})[01](?=\p{L}{2})")]
    private static partial Regex DigitInWord();

    // One digit or O at least: "Kill" is a word
    [GeneratedRegex(@"(?<![\p{L}\d])[CDFGKMSX](?=[Il1-9]*[Oo\d])[Il1-9][IlOo\d]{1,3}(?![\p{L}\d])")]
    private static partial Regex MisreadCode();

    /// <summary>"325E", "2.5I", "635CSI": BMW writes them small.</summary>
    [GeneratedRegex(@"\b(?<number>\d{3}|\d\.\d)(?<kind>E|ES|I|IS|IL|TD|CSI)\b")]
    private static partial Regex Model();

    [GeneratedRegex(@"\bM[I1l] ?\.(?=\d)")]
    private static partial Regex Motronic();

    [GeneratedRegex(@"[\p{L}\d]+")]
    private static partial Regex Word();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();
}
