using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace ESeriesWiring.Core.Manuals;

/// <summary>An entry of the table of contents (the bookmarks) of a PDF file.</summary>
/// <param name="Page">In this file; null when it leads to another one or nowhere.</param>
/// <param name="File">The other file, relative to this one.</param>
public sealed record PdfOutline(string Title, int? Page, string? File, IReadOnlyList<PdfOutline> Children)
{
    /// <summary>More than any of the manuals has; a damaged file could go in circles.</summary>
    const int MostEntries = 20000;

    /// <exception cref="InvalidDataException">The file cannot be read.</exception>
    public static IReadOnlyList<PdfOutline> Read(string path)
    {
        try
        {
            using var document = PdfReader.Open(path, PdfDocumentOpenMode.Import);
            var pages = new Dictionary<PdfObjectID, int>();
            for (int i = 0; i < document.PageCount; i++)
            {
                if (document.Pages[i].Reference is { } reference)
                    pages.TryAdd(reference.ObjectID, i);
            }
            int left = MostEntries;
            return ReadLevel(document.Internals.Catalog.Elements.GetDictionary("/Outlines")?.Elements.GetDictionary("/First"), pages, ref left);
        }
        catch (Exception ex) when (IsDamage(ex))
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    /// <summary>0 when the file cannot be read.</summary>
    public static int CountPages(string path)
    {
        try
        {
            using var document = PdfReader.Open(path, PdfDocumentOpenMode.Import);
            return document.PageCount;
        }
        catch (Exception ex) when (IsDamage(ex) || ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>What the library throws for a damaged file is not always one of its own exceptions.</summary>
    static bool IsDamage(Exception ex) => ex is PdfSharp.PdfSharpException or InvalidOperationException or ArgumentException or InvalidCastException or NullReferenceException or IndexOutOfRangeException or FormatException;

    static List<PdfOutline> ReadLevel(PdfDictionary? entry, Dictionary<PdfObjectID, int> pages, ref int left)
    {
        var level = new List<PdfOutline>();
        for (; entry != null && left-- > 0; entry = entry.Elements.GetDictionary("/Next"))
        {
            var action = entry.Elements.GetDictionary("/A");
            string? file = action?.Elements.GetValue("/F") is PdfDictionary specification ? specification.Elements.GetString("/F") : action?.Elements.GetString("/F");
            var target = entry.Elements.GetObject("/Dest") as PdfArray ?? action?.Elements.GetObject("/D") as PdfArray;
            int? page = target?.Elements.Count > 0 && target.Elements[0] is PdfReference reference && pages.TryGetValue(reference.ObjectID, out int found) ? found : null;
            level.Add(new PdfOutline(string.Join(' ', entry.Elements.GetString("/Title").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), page,
                string.IsNullOrEmpty(file) ? null : file, ReadLevel(entry.Elements.GetDictionary("/First"), pages, ref left)));
        }
        return level;
    }

    public IEnumerable<PdfOutline> Descendants() => Children.SelectMany(c => c.Descendants().Prepend(c));
}
