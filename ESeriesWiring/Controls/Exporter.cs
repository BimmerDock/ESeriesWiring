using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ESeriesWiring.Services;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace ESeriesWiring.Controls;

/// <summary>Saves what is open as a picture or as a PDF.</summary>
static class Exporter
{
    /// <summary>The longer side of a picture made from a diagram, in pixels: the smallest text can be read.</summary>
    const double PictureSize = 4000;

    /// <summary>Pixels per unit (96 of them are an inch) of a picture made from a text.</summary>
    const double TextSharpness = 2;

    const double MostPixels = 80e6;

    /// <summary>Many programs cannot open a picture with more than 65535 rows.</summary>
    const double HighestText = 60_000;

    const int StripRows = 2000;

    /// <summary>A4 in the units of WPF.</summary>
    static readonly Size A4 = new(210 / 25.4 * 96, 297 / 25.4 * 96);

    /// <summary>A name for the file, without what Windows does not allow in one.</summary>
    public static string FileName(string title)
    {
        var bad = Path.GetInvalidFileNameChars();
        string name = string.Join(" ", new string(title.Select(c => bad.Contains(c) ? ' ' : c).ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return (name.Length > 120 ? name[..120] : name).TrimEnd('.', ' ');
    }

    // ---- Picture -------------------------------------------------------------------------------------------------

    public static void SavePng(ExportContent content, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(DrawPicture(content.AsDrawing())));
        using var file = new MemoryStream();
        encoder.Save(file);
        File.WriteAllBytes(path, file.ToArray());
    }

    internal static BitmapSource DrawPicture(ExportContent content)
    {
        if (content.Page != null)
            return DrawText(content);
        var area = content.Area;
        double longer = Math.Max(area.Width, area.Height);
        double scale = Limit(content.Sharpness ?? PictureSize / longer, area.Size);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, area.Width * scale, area.Height * scale));
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, -area.X * scale, -area.Y * scale));
            dc.DrawDrawing(content.Drawing);
            DiagramRenderer.DrawWires(dc, content.Wires, scale);
        }
        return Draw(visual, new Size(area.Width * scale, area.Height * scale), 1);
    }

    /// <summary>All of a text on one long page.</summary>
    static BitmapSource DrawText(ExportContent content)
    {
        const double longest = 200_000;
        using var page = content.Paginate(new Size(A4.Width, longest)).GetPage(0);
        double height = Math.Max(100, BottomOf(page.Visual, page.Visual, longest / 2) + PrintLayout.Margin);
        double scale = Math.Min(Limit(TextSharpness, new Size(A4.Width, height)), HighestText / height);
        int width = (int)Math.Round(A4.Width * scale), rows = (int)Math.Round(height * scale);
        var picture = new WriteableBitmap(width, rows, 96 * scale, 96 * scale, PixelFormats.Bgr24, null);

        // Strip by strip: WPF needs minutes to draw something this high in one go
        var moved = new ContainerVisual();
        moved.Children.Add(page.Visual);
        for (int top = 0; top < rows; top += StripRows)
        {
            int strip = Math.Min(StripRows, rows - top);
            moved.Transform = new TranslateTransform(0, -top / scale);
            var paper = new DrawingVisual();
            using (var dc = paper.RenderOpen())
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, A4.Width, strip / scale));
            var bitmap = new RenderTargetBitmap(width, strip, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(paper);
            bitmap.Render(moved);
            var pixels = new byte[width * 3 * strip];
            new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0).CopyPixels(pixels, width * 3, 0);
            picture.WritePixels(new Int32Rect(0, top, width, strip), pixels, width * 3, 0);
        }
        moved.Children.Clear();
        return picture;
    }

    /// <summary>Where the lowest thing ends. The empty paper is drawn too; that is what is higher than <paramref name="paper"/>.</summary>
    static double BottomOf(Visual visual, Visual root, double paper)
    {
        double bottom = 0;
        var own = VisualTreeHelper.GetContentBounds(visual);
        if (!own.IsEmpty && own.Height < paper)
            bottom = visual == root ? own.Bottom : visual.TransformToAncestor(root).TransformBounds(own).Bottom;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
        {
            if (VisualTreeHelper.GetChild(visual, i) is Visual child)
                bottom = Math.Max(bottom, BottomOf(child, root, paper));
        }
        return bottom;
    }

    static double Limit(double scale, Size size) => Math.Min(scale, Math.Sqrt(MostPixels / (size.Width * size.Height)));

    static BitmapSource Draw(Visual visual, Size size, double scale)
    {
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Round(size.Width * scale)), Math.Max(1, (int)Math.Round(size.Height * scale)), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        // Nothing of it is transparent
        return new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0);
    }

    // ---- PDF -----------------------------------------------------------------------------------------------------

    public static void SavePdf(ExportContent content, string path)
    {
        using var file = new MemoryStream();
        using (var document = content.Sheets == null ? Convert(content) : CopyPages(content) ?? Convert(content))
        {
            document.Info.Title = content.Title;
            document.Info.Creator = "ESeries Wiring";
            document.Save(file, closeStream: false);
        }
        File.WriteAllBytes(path, file.ToArray());
    }

    static PdfDocument Convert(ExportContent content)
    {
        var paper = content.IsLandscape ? new Size(A4.Height, A4.Width) : A4;
        var pages = content.Paginate(paper);
        var document = new PdfDocument();
        for (int i = 0; i < pages.PageCount; i++)
        {
            using var page = pages.GetPage(i);
            PdfWriter.AddPage(document, page.Visual, paper);
        }
        return document;
    }

    /// <summary>The pages as they are in the manual, without any loss; null when its file does not allow that.</summary>
    static PdfDocument? CopyPages(ExportContent content)
    {
        try
        {
            using var source = PdfReader.Open(new MemoryStream(content.Sheets!.ReadManual()), PdfDocumentOpenMode.Import);
            var document = new PdfDocument();
            foreach (int number in content.SheetNumbers)
                document.AddPage(source.Pages[content.Sheets.Sheets.Pages[number].Page]);
            return document;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException))
        {
            // PDFsharp throws nearly anything when it does not understand a file. The scans can still be drawn
            Log.Error($"The pages of {content.Sheets!.Sheets.Manual} cannot be copied", ex);
            return null;
        }
    }
}
