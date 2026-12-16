using System.Text.RegularExpressions;

namespace ESeriesWiring.Core.Wds;

/// <summary>A WDS on disk: the folder that holds "release", its version and the language that will be read.</summary>
public sealed partial record WdsSource(string Root, string Version, string Disc, string Date, IReadOnlyList<string> Languages, string Language)
{
    /// <summary>
    /// The text languages of this version, best first. American English is the one every known copy has; the British one
    /// only stands in for it.
    /// </summary>
    static readonly string[] Wanted = ["us", "en"];

    /// <summary>12 for "12.0": identifies the edition in the library.</summary>
    public int Edition => int.TryParse(Version.Split('.')[0], out int n) ? n : 0;

    public string Release => Path.Combine(Root, "release");

    public string LanguageFolder => Path.Combine(Release, Language);

    public string ImageFolder => Path.Combine(Release, "zi_images");

    public bool HasEnglish => Wanted.Contains(Language);

    /// <summary>A leftover of a deleted or interrupted copy lacks the folders that come late.</summary>
    public bool IsComplete => Directory.Exists(ImageFolder) && Directory.Exists(Path.Combine(LanguageFolder, "zinfo"))
        && Directory.Exists(Path.Combine(LanguageFolder, "svg", "sp"));

    /// <summary>Newest first; of several copies of a version the best one.</summary>
    public static IReadOnlyList<WdsSource> Best(IEnumerable<WdsSource> sources) =>
        sources.OrderByDescending(s => s.Edition).ThenByDescending(s => s.IsComplete).ThenByDescending(s => s.HasEnglish).DistinctBy(s => s.Edition).ToList();

    /// <summary>
    /// Every WDS in or below a folder (a drive, the folder itself, or one or two levels down), newest first, one
    /// per version. Hidden and system folders below it are left out: the recycle bin can hold half a WDS.
    /// </summary>
    public static IReadOnlyList<WdsSource> Find(string folder, int depth = 2)
    {
        var found = new List<WdsSource>();
        Search(folder, depth, found);
        return Best(found);
    }

    static readonly EnumerationOptions Visible = new() { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, IgnoreInaccessible = true };

    static void Search(string folder, int depth, List<WdsSource> found)
    {
        if (TryOpen(folder) is { } source)
        {
            found.Add(source);
            return;
        }
        if (depth == 0)
            return;
        try
        {
            foreach (string sub in Directory.EnumerateDirectories(folder, "*", Visible))
                Search(sub, depth - 1, found);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // System folders of a drive
        }
    }

    public static WdsSource? TryOpen(string folder)
    {
        // The "release" folder itself was chosen
        if (!Directory.Exists(Path.Combine(folder, "release")) && File.Exists(Path.Combine(folder, "version.js")))
            folder = Path.GetDirectoryName(folder.TrimEnd(Path.DirectorySeparatorChar)) ?? folder;
        string file = Path.Combine(folder, "release", "version.js");
        if (!File.Exists(file))
            return null;
        var values = Value().Matches(File.ReadAllText(file)).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        var languages = Directory.EnumerateDirectories(Path.Combine(folder, "release"))
            .Select(d => Path.GetFileName(d)!)
            .Where(l => File.Exists(Path.Combine(folder, "release", l, l + "_main.htm")))
            .Order().ToList();
        string? language = Wanted.FirstOrDefault(languages.Contains) ?? languages.FirstOrDefault();
        if (language == null || !values.TryGetValue("appver", out string? version))
            return null;
        return new WdsSource(folder, version, values.GetValueOrDefault("cdver", ""), values.GetValueOrDefault("datever", ""), languages, language);
    }

    [GeneratedRegex("""var\s+(appver|cdver|datever)\s*=\s*"([^"]*)"\s*;""")]
    private static partial Regex Value();
}
