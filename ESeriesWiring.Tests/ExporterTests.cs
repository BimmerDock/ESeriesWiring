using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using ESeriesWiring.Controls;
using PdfSharp.Pdf.IO;

namespace ESeriesWiring.Tests;

public sealed class ExporterTests
{
    [Theory]
    [InlineData("E90 – A4010 (LHD/RHD): fuse?", "E90 – A4010 (LHD RHD) fuse")]
    [InlineData("  a \t b.. ", "a b")]
    public void The_name_of_the_file_is_one_windows_allows(string title, string expected) => Assert.Equal(expected, Exporter.FileName(title));

    [Fact]
    public void A_short_text_becomes_a_picture_without_the_empty_rest_of_the_paper() => OnUiThread(() =>
    {
        var picture = Exporter.DrawPicture(Text(3));
        Assert.InRange(picture.PixelHeight, 100, 600);
    });

    [Fact]
    public void A_long_text_becomes_one_picture_down_to_its_last_line() => OnUiThread(() =>
    {
        var picture = Exporter.DrawPicture(Text(1500));
        Assert.InRange(picture.PixelHeight, 20_000, 60_000);
        // Something is written near the end, and in the middle
        Assert.True(HasInk(picture, picture.PixelHeight - 300, 300));
        Assert.True(HasInk(picture, picture.PixelHeight / 2, 300));
    });

    [Fact]
    public void A_text_becomes_a_pdf_with_several_pages() => OnUiThread(() =>
    {
        string path = Path.Combine(Path.GetTempPath(), $"eseries-wiring-{Guid.NewGuid():N}.pdf");
        try
        {
            Exporter.SavePdf(Text(150), path);
            using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
            Assert.InRange(pdf.PageCount, 3, 10);
            Assert.Equal("Test", pdf.Info.Title);
        }
        finally
        {
            File.Delete(path);
        }
    });

    static ExportContent Text(int lines)
    {
        var page = new FlowDocument { FontFamily = new FontFamily("Segoe UI"), FontSize = 14, Background = Brushes.White };
        for (int i = 0; i < lines; i++)
            page.Blocks.Add(new Paragraph(new Run($"Line {i}")) { Margin = new Thickness(0) });
        return ExportContent.Of(page, "Test");
    }

    static bool HasInk(System.Windows.Media.Imaging.BitmapSource picture, int top, int rows)
    {
        int stride = picture.PixelWidth * 3;
        var pixels = new byte[stride * rows];
        picture.CopyPixels(new Int32Rect(0, top, picture.PixelWidth, rows), pixels, stride, 0);
        return pixels.Any(b => b < 100);
    }

    /// <summary>WPF only draws on a thread of its own kind.</summary>
    static void OnUiThread(Action test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null)
            ExceptionDispatchInfo.Throw(error);
    }
}
