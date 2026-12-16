using System.Net;
using System.Text.RegularExpressions;

namespace ESeriesWiring.Core.Wds;

/// <summary>A model of the WDS start page, e.g. "3 E90 E91 E92 E93".</summary>
/// <param name="Code">Its folder: e90. The same in every edition.</param>
/// <param name="TreeCode">The folder whose tree it uses (the E90 uses the one of the E87).</param>
/// <param name="Series">1, 3, 5, 6, 7, X3, Z4…</param>
/// <param name="Chassis">E90, E91, E92, E93</param>
/// <param name="From">First month as yyyy-MM, when the start page gives one (E38 and E39).</param>
/// <param name="To">Last month as yyyy-MM.</param>
/// <param name="Picture">Full path of its picture.</param>
public sealed record WdsModel(string Code, string TreeCode, string Series, IReadOnlyList<string> Chassis, string? From, string? To, string? Picture);

/// <summary>Reads the model list from the start page (&lt;language&gt;_main.htm).</summary>
public static partial class WdsModelReader
{
    public static IReadOnlyList<WdsModel> Read(string languageFolder)
    {
        string language = Path.GetFileName(languageFolder);
        string html = File.ReadAllText(Path.Combine(languageFolder, language + "_main.htm"));
        var models = new List<WdsModel>();
        foreach (Match m in ModelLink().Matches(html))
        {
            string code = m.Groups["code"].Value.ToLowerInvariant();
            string index = Path.Combine(languageFolder, code, "index.htm");
            string tree = code;
            if (File.Exists(index) && TreeFrame().Match(File.ReadAllText(index)) is { Success: true } frame && frame.Groups[1].Value.Length > 0)
                tree = frame.Groups[1].Value.ToLowerInvariant();
            string picture = Path.Combine(languageFolder, m.Groups["picture"].Value.Replace('/', Path.DirectorySeparatorChar));
            models.Add(Parse(code, tree, m.Groups["label"].Value, File.Exists(picture) ? picture : null));
        }
        return models;
    }

    internal static WdsModel Parse(string code, string tree, string label, string? picture)
    {
        label = WebUtility.HtmlDecode(Tag().Replace(label, " ")).Replace('\u00A0', ' ');
        var chassis = ChassisCode().Matches(label).Select(m => m.Value).ToArray();
        string series = label.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? code.ToUpperInvariant();
        var months = Month().Matches(label).Select(m => IsoMonth(m.Groups[1].Value, m.Groups[2].Value)).ToArray();
        return new WdsModel(code, tree, series, chassis, months.ElementAtOrDefault(0), months.ElementAtOrDefault(1), picture);
    }

    /// <summary>"09", "98" → "1998-09"</summary>
    static string IsoMonth(string month, string year) => $"{(int.Parse(year) >= 70 ? "19" : "20")}{year}-{month}";

    [GeneratedRegex("""<a class="select" href="(?<code>\w+)/index\.htm"[^>]*>(?<label>.*?)<br>\s*<img[^>]*?src="(?<picture>[^"]+)""", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ModelLink();

    [GeneratedRegex("""name='navi' src='(?:\.\./(\w+)/)?navi\.htm'""", RegexOptions.IgnoreCase)]
    private static partial Regex TreeFrame();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\b[A-Z]\d\d\b(?!/)")]
    private static partial Regex ChassisCode();

    [GeneratedRegex(@"\b(\d\d)/(\d\d)\b")]
    private static partial Regex Month();
}
