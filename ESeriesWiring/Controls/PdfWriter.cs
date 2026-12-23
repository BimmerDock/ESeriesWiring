using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace ESeriesWiring.Controls;

/// <summary>
/// Writes what WPF has drawn into a PDF, as lines and text and not as a picture: it stays sharp at any size, and its text can
/// be searched and copied.
/// </summary>
static class PdfWriter
{
    /// <summary>A unit of WPF in the points of a PDF.</summary>
    const double Point = 72.0 / 96;

    /// <summary>This far a letter may be from its place, in heights of the text, before it is placed on its own.</summary>
    const double LetterTolerance = 0.02;

    static readonly XPdfFontOptions Unicode = new(PdfFontEncoding.Unicode);

    static PdfWriter() => GlobalFontSettings.FontResolver ??= new Fonts();

    /// <param name="size">Of the page, in the units of WPF.</param>
    public static void AddPage(PdfDocument document, Visual content, Size size)
    {
        var page = document.AddPage();
        page.Width = XUnit.FromPoint(size.Width * Point);
        page.Height = XUnit.FromPoint(size.Height * Point);
        using var graphics = XGraphics.FromPdfPage(page);
        graphics.ScaleTransform(Point);
        Draw(graphics, content, 1);
    }

    static void Draw(XGraphics graphics, Visual visual, double opacity)
    {
        if (visual is UIElement { Visibility: not Visibility.Visible })
            return;
        opacity *= VisualTreeHelper.GetOpacity(visual);
        var state = graphics.Save();
        var offset = VisualTreeHelper.GetOffset(visual);
        if (offset.X != 0 || offset.Y != 0)
            graphics.TranslateTransform(offset.X, offset.Y);
        if (VisualTreeHelper.GetTransform(visual) is { Value.IsIdentity: false } transform)
            graphics.MultiplyTransform(MatrixOf(transform.Value));
        if (VisualTreeHelper.GetClip(visual) is { } clip)
            Clip(graphics, clip);
        if (VisualTreeHelper.GetDrawing(visual) is { } drawing)
            Draw(graphics, drawing, opacity);
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
        {
            if (VisualTreeHelper.GetChild(visual, i) is Visual child)
                Draw(graphics, child, opacity);
        }
        graphics.Restore(state);
    }

    static void Draw(XGraphics graphics, Drawing drawing, double opacity)
    {
        switch (drawing)
        {
            case DrawingGroup group:
                opacity *= group.Opacity;
                var state = graphics.Save();
                // The clip is in the units of what is inside
                if (group.Transform is { Value.IsIdentity: false } transform)
                    graphics.MultiplyTransform(MatrixOf(transform.Value));
                if (group.ClipGeometry is { } clip)
                    Clip(graphics, clip);
                foreach (var child in group.Children)
                    Draw(graphics, child, opacity);
                graphics.Restore(state);
                break;
            case GeometryDrawing shape:
                var (pen, brush) = (PenOf(shape.Pen, opacity), BrushOf(shape.Brush, opacity));
                if (shape.Geometry != null && (pen != null || brush != null) && PathOf(shape.Geometry) is { } path)
                    Draw(graphics, pen, brush, path);
                break;
            case GlyphRunDrawing { GlyphRun: { } run } text:
                if (BrushOf(text.ForegroundBrush, opacity) is { } ink)
                    DrawText(graphics, run, ink);
                break;
            case ImageDrawing { ImageSource: DrawingImage { Drawing: { Bounds.IsEmpty: false } inside }, Rect: var place }:
                var before = graphics.Save();
                var bounds = inside.Bounds;
                graphics.TranslateTransform(place.X, place.Y);
                graphics.ScaleTransform(place.Width / bounds.Width, place.Height / bounds.Height);
                graphics.TranslateTransform(-bounds.X, -bounds.Y);
                Draw(graphics, inside, opacity);
                graphics.Restore(before);
                break;
            case ImageDrawing { ImageSource: BitmapSource picture, Rect: var area }:
                using (var image = XImage.FromStream(Encode(picture)))
                    graphics.DrawImage(image, area.X, area.Y, area.Width, area.Height);
                break;
        }
    }

    static void Draw(XGraphics graphics, XPen? pen, XBrush? brush, XGraphicsPath path)
    {
        if (pen != null && brush != null)
            graphics.DrawPath(pen, brush, path);
        else if (pen != null)
            graphics.DrawPath(pen, path);
        else if (brush != null)
            graphics.DrawPath(brush, path);
    }

    static void Clip(XGraphics graphics, Geometry clip)
    {
        // Nothing is left of an empty one, and PDFsharp does not know that
        if (PathOf(clip) is { } path)
            graphics.IntersectClip(path);
        else
            graphics.IntersectClip(new XRect(0, 0, 0.001, 0.001));
    }

    // ---- Text ----------------------------------------------------------------------------------------------------

    static void DrawText(XGraphics graphics, GlyphRun run, XBrush ink)
    {
        var characters = run.Characters;
        bool isSimple = characters != null && characters.Count == run.GlyphIndices.Count && !run.IsSideways && run.BidiLevel % 2 == 0 && (run.GlyphOffsets == null || run.GlyphOffsets.All(o => o == default))
            && Fonts.Register(run.GlyphTypeface) != null && Enumerable.Range(0, characters.Count).All(i => !char.IsSurrogate(characters[i]) && IsUsual(i));
        if (!isSimple)
        {
            // Rare letters: their outlines look the same, but cannot be searched
            if (PathOf(run.BuildGeometry()) is { } outline)
                graphics.DrawPath(ink, outline);
            return;
        }
        double size = run.FontRenderingEmSize, x = run.BaselineOrigin.X, natural = x, start = x;
        var font = new XFont(Fonts.Register(run.GlyphTypeface)!, size, XFontStyleEx.Regular, Unicode);
        var part = new System.Text.StringBuilder();
        for (int i = 0; i < characters!.Count; i++)
        {
            // Pairs like "AV" are closer to each other, or a line is stretched
            if (Math.Abs(natural - x) > size * LetterTolerance)
            {
                Flush();
                natural = start = x;
            }
            part.Append(characters[i]);
            natural += run.GlyphTypeface.AdvanceWidths[run.GlyphIndices[i]] * size;
            x += run.AdvanceWidths[i];
        }
        Flush();

        // A ligature or another form of a letter would come out as the usual one
        bool IsUsual(int i) => run.GlyphTypeface.CharacterToGlyphMap.TryGetValue(characters[i], out ushort glyph) && glyph == run.GlyphIndices[i];

        void Flush()
        {
            string text = part.ToString();
            part.Clear();
            if (text.Trim().Length > 0)
                graphics.DrawString(text, font, ink, start, run.BaselineOrigin.Y, XStringFormats.BaseLineLeft);
        }
    }

    /// <summary>Gives PDFsharp the files of the fonts that WPF has chosen. Their paths are their names here.</summary>
    sealed class Fonts : IFontResolver
    {
        static readonly Dictionary<Uri, string?> names = [];
        static readonly Lock gate = new();

        /// <summary>The name for PDFsharp; null when it cannot use the font.</summary>
        public static string? Register(GlyphTypeface typeface)
        {
            lock (gate)
            {
                var uri = typeface.FontUri;
                if (!names.TryGetValue(uri, out string? name))
                {
                    // Not from a collection of several (.ttc), and only outlines like those of TrueType
                    bool isUsable = uri.IsFile && uri.Fragment.Length == 0 && Path.GetExtension(uri.LocalPath).Equals(".ttf", StringComparison.OrdinalIgnoreCase)
                        && typeface.StyleSimulations == StyleSimulations.None && typeface.EmbeddingRights != FontEmbeddingRight.RestrictedLicense;
                    names[uri] = name = isUsable ? uri.LocalPath : null;
                }
                return typeface.StyleSimulations == StyleSimulations.None ? name : null;
            }
        }

        public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic) => new(familyName);

        public byte[]? GetFont(string faceName) => File.ReadAllBytes(faceName);
    }

    // ---- The rest ------------------------------------------------------------------------------------------------

    static XMatrix MatrixOf(Matrix m) => new(m.M11, m.M12, m.M21, m.M22, m.OffsetX, m.OffsetY);

    /// <summary>Null when there is nothing to draw.</summary>
    static XGraphicsPath? PathOf(Geometry geometry)
    {
        var outline = PathGeometry.CreateFromGeometry(geometry);
        // An arc has no counterpart here
        if (outline.Figures.Any(f => f.Segments.Any(s => s is ArcSegment)))
            outline = geometry.GetFlattenedPathGeometry(0.01, ToleranceType.Relative);
        var path = new XGraphicsPath { FillMode = outline.FillRule == FillRule.EvenOdd ? XFillMode.Alternate : XFillMode.Winding };
        var move = outline.Transform?.Value ?? Matrix.Identity;
        bool isEmpty = true;
        foreach (var figure in outline.Figures)
        {
            path.StartFigure();
            var at = figure.StartPoint;
            foreach (var segment in figure.Segments)
            {
                switch (segment)
                {
                    case LineSegment line:
                        Line(line.Point);
                        break;
                    case PolyLineSegment lines:
                        foreach (var point in lines.Points)
                            Line(point);
                        break;
                    case BezierSegment curve:
                        Curve(curve.Point1, curve.Point2, curve.Point3);
                        break;
                    case PolyBezierSegment curves:
                        for (int i = 0; i + 2 < curves.Points.Count; i += 3)
                            Curve(curves.Points[i], curves.Points[i + 1], curves.Points[i + 2]);
                        break;
                    case QuadraticBezierSegment curve:
                        Quadratic(curve.Point1, curve.Point2);
                        break;
                    case PolyQuadraticBezierSegment curves:
                        for (int i = 0; i + 1 < curves.Points.Count; i += 2)
                            Quadratic(curves.Points[i], curves.Points[i + 1]);
                        break;
                }
            }
            if (figure.IsClosed && figure.Segments.Count > 0)
                path.CloseFigure();

            void Line(Point to)
            {
                path.AddLine(Moved(at), Moved(to));
                at = to;
                isEmpty = false;
            }

            void Curve(Point first, Point second, Point to)
            {
                path.AddBezier(Moved(at), Moved(first), Moved(second), Moved(to));
                at = to;
                isEmpty = false;
            }

            void Quadratic(Point middle, Point to) => Curve(at + (middle - at) * 2 / 3, to + (middle - to) * 2 / 3, to);
        }
        return isEmpty ? null : path;

        XPoint Moved(Point point)
        {
            point = move.Transform(point);
            return new XPoint(point.X, point.Y);
        }
    }

    static XBrush? BrushOf(Brush? brush, double opacity) => ColourOf(brush, opacity) is { } colour ? new XSolidBrush(colour) : null;

    static XPen? PenOf(Pen? pen, double opacity)
    {
        if (pen == null || pen.Thickness <= 0 || ColourOf(pen.Brush, opacity) is not { } colour)
            return null;
        var result = new XPen(colour, pen.Thickness)
        {
            LineCap = pen.StartLineCap switch { PenLineCap.Round => XLineCap.Round, PenLineCap.Square => XLineCap.Square, _ => XLineCap.Flat },
            LineJoin = pen.LineJoin switch { PenLineJoin.Round => XLineJoin.Round, PenLineJoin.Bevel => XLineJoin.Bevel, _ => XLineJoin.Miter },
            MiterLimit = Math.Max(1, pen.MiterLimit),
        };
        if (pen.DashStyle is { Dashes.Count: > 0 } dash)
        {
            // In widths of the line, like in WPF. An odd number of them is meant twice
            var lengths = dash.Dashes.Select(d => Math.Max(d, 0.001)).ToArray();
            result.DashPattern = lengths.Length % 2 == 0 ? lengths : [.. lengths, .. lengths];
            result.DashOffset = dash.Offset;
        }
        return result;
    }

    static XColor? ColourOf(Brush? brush, double opacity)
    {
        var colour = brush switch
        {
            SolidColorBrush solid => solid.Color,
            GradientBrush { GradientStops.Count: > 0 } gradient => gradient.GradientStops[0].Color,
            _ => Colors.Transparent,
        };
        double alpha = colour.A / 255.0 * opacity * (brush?.Opacity ?? 0);
        return alpha <= 0.004 ? null : XColor.FromArgb((int)Math.Round(alpha * 255), colour.R, colour.G, colour.B);
    }

    /// <summary>Drawings and scans as PNG; photos, which would become very large that way, as JPEG.</summary>
    static MemoryStream Encode(BitmapSource picture)
    {
        // What is transparent is white on paper
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var area = new Rect(0, 0, picture.PixelWidth, picture.PixelHeight);
            dc.DrawRectangle(Brushes.White, null, area);
            dc.DrawImage(picture, area);
        }
        var drawn = new RenderTargetBitmap(picture.PixelWidth, picture.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        drawn.Render(visual);
        var frame = new FormatConvertedBitmap(drawn, PixelFormats.Bgr24, null, 0);
        var png = Save(new PngBitmapEncoder());
        var jpeg = Save(new JpegBitmapEncoder { QualityLevel = 92 });
        return jpeg.Length * 3 < png.Length ? jpeg : png;

        MemoryStream Save(BitmapEncoder encoder)
        {
            encoder.Frames.Add(BitmapFrame.Create(frame));
            var stream = new MemoryStream();
            encoder.Save(stream);
            stream.Position = 0;
            return stream;
        }
    }
}
