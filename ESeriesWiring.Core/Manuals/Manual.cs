namespace ESeriesWiring.Core.Manuals;

/// <summary>Draws and reads PDF files. Windows can do both, but this project does not depend on it: the app brings the reader.</summary>
public interface IManualReader
{
    /// <exception cref="InvalidDataException">It is no PDF, or damaged.</exception>
    IManual Open(string path);
}

/// <summary>An open PDF file. Used by one thread at a time.</summary>
public interface IManual : IDisposable
{
    int PageCount { get; }

    /// <summary>Recognises the text of a page (0 is the first).</summary>
    /// <exception cref="InvalidDataException">The page is damaged.</exception>
    ManualPage Read(int page);
}

/// <summary>What was recognised on a page. A page is <see cref="Width"/> units wide, whatever its real size.</summary>
/// <param name="Height">In the same units.</param>
/// <param name="Edge">The texts at the right edge that are printed sideways, read from bottom to top: many manuals have the page number there.</param>
public sealed record ManualPage(int Height, IReadOnlyList<ManualLine> Lines, IReadOnlyList<string> Edge)
{
    public const int Width = 1600;
}

/// <summary>A line of text and where it is on the page.</summary>
public sealed record ManualLine(string Text, int X, int Y, int Width, int Height);
