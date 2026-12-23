namespace ESeriesWiring.Core.Documents;

/// <summary>A text page of WDS (pin assignment, description, test…), independent of how it is shown.</summary>
public sealed class WdsDocument
{
    public string Title { get; init; } = "";

    public IReadOnlyList<DocBlock> Blocks { get; init; } = [];

    /// <summary>In a window narrower than this it is scrolled sideways, and not squeezed further.</summary>
    public double MinWidth { get; init; } = 560;

    /// <summary>The file ended in the middle (a few pages of the original are damaged).</summary>
    public bool IsTruncated { get; init; }

    /// <summary>Every picture of the page, in order.</summary>
    public IEnumerable<string> Images => AllBlocks(Blocks).OfType<DocImage>().Select(i => i.Name);

    public IEnumerable<string> Videos => AllBlocks(Blocks).OfType<DocVideo>().Select(v => v.Name);

    /// <summary>The page is nothing but a title and one picture: most component locations are.</summary>
    public bool IsPicture => Blocks.Count(b => b is DocImage) == 1 && Blocks.All(b => b is DocImage or DocHeading);

    static IEnumerable<DocBlock> AllBlocks(IEnumerable<DocBlock> blocks) => blocks.SelectMany(b => b switch
    {
        DocList list => AllBlocks(list.Items.SelectMany(i => i)),
        DocTable table => AllBlocks(table.Rows.SelectMany(r => r.Cells).SelectMany(c => c.Blocks)),
        _ => [b],
    });
}

public abstract record DocBlock;

public sealed record DocHeading(int Level, string Text) : DocBlock;

public sealed record DocParagraph(IReadOnlyList<DocInline> Inlines, bool IsHint = false) : DocBlock;

public sealed record DocList(bool Ordered, IReadOnlyList<IReadOnlyList<DocBlock>> Items) : DocBlock;

public sealed record DocTable(IReadOnlyList<double> ColumnWidths, IReadOnlyList<DocRow> Rows) : DocBlock;

public sealed record DocImage(string Name) : DocBlock;

/// <summary>A film; only ISTA has them.</summary>
public sealed record DocVideo(string Name) : DocBlock
{
    public static bool IsVideo(string name) => name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".wmv", StringComparison.OrdinalIgnoreCase);
}

public sealed record DocRow(IReadOnlyList<DocCell> Cells);

public sealed record DocCell(IReadOnlyList<DocBlock> Blocks, bool IsHeader, int ColumnSpan, int RowSpan);

public enum DocStyle
{
    Normal,
    Emphasis,
    Superscript,
    Subscript,
}

/// <summary>A piece of text; "\n" is a line break.</summary>
public sealed record DocInline(string Text, DocStyle Style = DocStyle.Normal);
