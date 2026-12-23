using System.Text.RegularExpressions;

namespace ESeriesWiring.Core.Manuals;

/// <summary>An "Electrical Troubleshooting Manual": one scanned PDF per car and model year, e.g. e30co_88.pdf.</summary>
/// <param name="Variant">"Convertible", "M3"…, or empty.</param>
public sealed record ManualBook(string Path, string Car, int Year, string Variant)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path).ToLowerInvariant();
}

/// <summary>A CD "BMW Technical Documentation": many PDFs, and one with the table of contents of them all.</summary>
/// <param name="Name">Tells the CDs apart: "tech_doc" (1996–1998) or "startcd" (from 1998).</param>
public sealed record ManualDisc(string Contents, string Name)
{
    public string Folder => Path.GetDirectoryName(Contents)!;
}

/// <summary>The old wiring manuals of BMW of North America in a folder, wherever they are below it.</summary>
public sealed partial record ManualSource(string Root, IReadOnlyList<ManualBook> Books, IReadOnlyList<ManualDisc> Discs)
{
    static readonly string[] DiscContents = ["tech_doc", "startcd"];

    public bool IsEmpty => Books.Count == 0 && Discs.Count == 0;

    public static ManualSource Find(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        var books = new List<ManualBook>();
        var discs = new List<ManualDisc>();
        foreach (string file in Directory.EnumerateFiles(folder, "*.pdf", options).Order(StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            if (DiscContents.Contains(name) && Directory.Exists(Path.Combine(Path.GetDirectoryName(file)!, "data")))
                discs.Add(new ManualDisc(file, name));
            else if (TryBook(file, name) is { } book)
                books.Add(book);
        }
        // The CD from 1998 has some of the books too, and there they belong to it
        books.RemoveAll(b => discs.Any(d => b.Path.StartsWith(d.Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));
        return new ManualSource(folder, books.DistinctBy(b => b.Name).ToList(), discs.DistinctBy(d => d.Name).ToList());
    }

    static ManualBook? TryBook(string file, string name)
    {
        if (BookName().Match(name) is not { Success: true } match)
            return null;
        string car = "e" + match.Groups["car"].Value, body = match.Groups["body"].Value;
        car += (car, body) switch { ("e36", "ti") => "_5", ("e36", "z3") => "_7", _ => "" };
        if (ManualModels.All.All(m => m.Code != car))
            return null;
        int year = int.Parse(match.Groups["year"].Value);
        return new ManualBook(file, car, year + (year < 70 ? 2000 : 1900), body switch { "co" => "Convertible", "ix" => "325iX", "m3" => "M3", "td" => "524td", _ => "" });
    }

    [GeneratedRegex(@"^e(?<car>\d\d)(?<body>co|ix|m3|td|ti|z3)?_(?<year>\d\d)$")]
    private static partial Regex BookName();
}
