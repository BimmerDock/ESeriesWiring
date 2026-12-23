using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ESeriesWiring.Core.Documents;
using ESeriesWiring.Localization;

namespace ESeriesWiring.Controls;

/// <summary>
/// Builds the WPF document of a text page (pin assignment, description, test). The component codes in it become links:
/// the original pages have none.
/// </summary>
public sealed partial class PageBuilder(Func<string, ImageSource?> image, Func<string, bool> isComponent, Action<string, bool> open, Action<ImageSource>? enlarge = null, Action<string>? play = null)
{
    public FlowDocument Build(WdsDocument page)
    {
        var document = new FlowDocument
        {
            FontFamily = SystemFonts.MessageFontFamily,
            FontSize = 14,
            PagePadding = new Thickness(28, 20, 28, 28),
            MinPageWidth = page.MinWidth,
            TextAlignment = TextAlignment.Left,
            IsOptimalParagraphEnabled = false,
            IsHyphenationEnabled = false,
        };
        document.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
        document.Blocks.AddRange(Blocks(page.Blocks).ToList());
        return document;
    }

    /// <summary>Whatever the theme of the app is: paper is white.</summary>
    public static void UsePaperColours(FlowDocument page)
    {
        foreach (var (key, colour) in new[]
        {
            ("TextFillColorPrimaryBrush", "#000000"), ("TextFillColorTertiaryBrush", "#606060"), ("AccentTextFillColorPrimaryBrush", "#003E92"), ("AccentTextFillColorSecondaryBrush", "#003E92"),
            ("AccentFillColorDefaultBrush", "#005FB8"), ("SubtleFillColorSecondaryBrush", "#F3F3F3"), ("DividerStrokeColorDefaultBrush", "#C8C8C8"),
        })
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));
            brush.Freeze();
            page.Resources[key] = brush;
        }
        page.Background = Brushes.White;
        // The font of the app is a variable one, which a PDF cannot have
        page.FontFamily = new FontFamily("Segoe UI");
    }

    IEnumerable<Block> Blocks(IEnumerable<DocBlock> blocks) => blocks.Select(block => block switch
    {
        DocHeading h => Heading(h),
        DocParagraph p => Paragraph(p),
        DocList l => List(l),
        DocTable t => Table(t),
        DocImage i => Picture(i),
        DocVideo v => Film(v),
        _ => (Block)new Paragraph(),
    });

    Paragraph Heading(DocHeading heading)
    {
        var paragraph = new Paragraph
        {
            FontSize = heading.Level switch { 1 => 22, 2 => 18, _ => 15 },
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, heading.Level == 1 ? 0 : 16, 0, 8),
        };
        paragraph.Inlines.AddRange(Linked(heading.Text));
        return paragraph;
    }

    Block Paragraph(DocParagraph source)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var inline in source.Inlines)
        {
            string[] lines = inline.Text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                    paragraph.Inlines.Add(new LineBreak());
                foreach (var run in Linked(lines[i]))
                {
                    switch (inline.Style)
                    {
                        case DocStyle.Emphasis:
                            run.FontWeight = FontWeights.SemiBold;
                            break;
                        case DocStyle.Superscript:
                            run.BaselineAlignment = BaselineAlignment.Superscript;
                            run.FontSize = 10;
                            break;
                        case DocStyle.Subscript:
                            run.BaselineAlignment = BaselineAlignment.Subscript;
                            run.FontSize = 10;
                            break;
                    }
                    paragraph.Inlines.Add(run);
                }
            }
        }
        if (source.IsHint)
        {
            paragraph.Padding = new Thickness(12, 8, 12, 8);
            paragraph.BorderThickness = new Thickness(3, 0, 0, 0);
            paragraph.SetResourceReference(System.Windows.Documents.Block.BorderBrushProperty, "AccentFillColorDefaultBrush");
            paragraph.SetResourceReference(TextElement.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        }
        return paragraph;
    }

    List List(DocList source)
    {
        var list = new List
        {
            MarkerStyle = source.Ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(24, 0, 0, 0),
        };
        foreach (var item in source.Items)
        {
            var entry = new ListItem();
            entry.Blocks.AddRange(Blocks(item).ToList());
            list.ListItems.Add(entry);
        }
        return list;
    }

    Table Table(DocTable source)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 4, 0, 14) };
        int columns = Math.Max(source.ColumnWidths.Count, source.Rows.Count == 0 ? 0 : source.Rows.Max(r => r.Cells.Sum(c => c.ColumnSpan)));
        double total = source.ColumnWidths.Sum();
        for (int i = 0; i < columns; i++)
        {
            // Widths are shares of the line: the table fills the window whatever its size
            double share = total > 0 && i < source.ColumnWidths.Count && source.ColumnWidths[i] > 0 ? source.ColumnWidths[i] / total * columns : 1;
            table.Columns.Add(new TableColumn { Width = new GridLength(Math.Max(share, 0.25), GridUnitType.Star) });
        }
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        bool shaded = false;
        foreach (var row in source.Rows)
        {
            var target = new TableRow();
            bool header = row.Cells.All(c => c.IsHeader);
            if (!header && (shaded = !shaded))
                target.SetResourceReference(TextElement.BackgroundProperty, "SubtleFillColorSecondaryBrush");
            foreach (var cell in row.Cells)
            {
                var element = new TableCell
                {
                    ColumnSpan = cell.ColumnSpan,
                    RowSpan = cell.RowSpan,
                    Padding = new Thickness(8, 5, 8, 5),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    FontWeight = cell.IsHeader ? FontWeights.SemiBold : FontWeights.Normal,
                };
                element.SetResourceReference(TableCell.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
                element.Blocks.AddRange(Blocks(cell.Blocks).ToList());
                if (element.Blocks.LastBlock is { } last)
                    last.Margin = new Thickness(0);
                target.Cells.Add(element);
            }
            group.Rows.Add(target);
        }
        return table;
    }

    /// <summary>The signs beside notes and warnings, which ISTA refers to but does not have.</summary>
    static string? Symbol(string name) =>
        name.Contains("ACHT") || name.Contains("WARN") ? "\uE7BA"
        : name.Contains("HINW") || name.Contains("INFO") ? "\uE946"
        : name.Contains("BUCH") ? "\uE736"
        : null;

    Block Picture(DocImage source)
    {
        if (image(source.Name) is not { } picture)
        {
            if (Symbol(source.Name) is { } symbol)
            {
                var sign = new Paragraph(new Run(symbol)) { FontSize = 20, Margin = new Thickness(0, 0, 0, 8) };
                sign.SetResourceReference(TextElement.FontFamilyProperty, "IconFont");
                sign.SetResourceReference(TextElement.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
                return sign;
            }
            var missing = new Paragraph(new Run($"[{source.Name}]")) { Margin = new Thickness(0, 0, 0, 8) };
            missing.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorTertiaryBrush");
            return missing;
        }
        var element = new Image { Source = picture, StretchDirection = StretchDirection.DownOnly, MaxHeight = 620 };
        RenderOptions.SetBitmapScalingMode(element, BitmapScalingMode.HighQuality);
        var frame = new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = element,
        };
        if (enlarge != null)
        {
            frame.Cursor = System.Windows.Input.Cursors.Hand;
            // Otherwise the page would begin to select text
            frame.MouseLeftButtonDown += (_, e) => e.Handled = true;
            frame.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                enlarge(picture);
            };
        }
        return new BlockUIContainer(frame) { Margin = new Thickness(0, 4, 0, 12) };
    }

    /// <summary>A button: the film itself plays over the page.</summary>
    Block Film(DocVideo source)
    {
        var glyph = new TextBlock { Text = "\uE768", FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(FrameworkElement.StyleProperty, "GlyphStyle");
        var content = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 2, 4, 2) };
        content.Children.Add(glyph);
        content.Children.Add(new TextBlock { Text = Loc.T("Video.Play"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = play != null };
        System.Windows.Automation.AutomationProperties.SetName(button, Loc.T("Video.Play"));
        button.Click += (_, _) => play?.Invoke(source.Name);
        return new BlockUIContainer(button) { Margin = new Thickness(0, 4, 0, 12) };
    }

    IEnumerable<Inline> Linked(string text)
    {
        int from = 0;
        foreach (Match m in CodePattern().Matches(text))
        {
            if (!isComponent(m.Value))
                continue;
            if (m.Index > from)
                yield return new Run(text[from..m.Index]);
            string code = m.Value;
            var link = new Hyperlink(new Run(code)) { Focusable = false };
            link.Click += (_, _) => open(code, System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control);
            yield return link;
            from = m.Index + m.Length;
        }
        if (from < text.Length)
            yield return new Run(text[from..]);
    }

    [GeneratedRegex(@"(?<![\w*/.-])[A-Z]{1,2}\d{1,6}[a-z]?(?:\*\w+)?(?![\w*])")]
    private static partial Regex CodePattern();
}
