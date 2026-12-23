using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Manuals;
using Windows.Data.Pdf;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;
using BitmapEncoder = Windows.Graphics.Imaging.BitmapEncoder;
using BitmapDecoder = Windows.Graphics.Imaging.BitmapDecoder;

namespace ESeriesWiring.Services;

/// <summary>
/// Reads the scanned manuals with what Windows has for it: its own PDF drawing and text recognition. The text layer that
/// some of the files have is of no use, half of it is damaged.
/// </summary>
public sealed class ManualReader : IManualReader
{
    readonly Language language;

    ManualReader(Language language) => this.language = language;

    /// <summary>Null when Windows can recognise no Latin script at all.</summary>
    public static ManualReader? TryCreate()
    {
        var all = OcrEngine.AvailableRecognizerLanguages;
        // The manuals are in English, but the letters are what matters
        var best = all.FirstOrDefault(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(l => l.Script == "Latn");
        return best == null ? null : new ManualReader(best);
    }

    public IManual Open(string path) => Guarded(() =>
    {
        // Neither relative paths nor slashes are allowed here
        var file = StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)).AsTask().GetAwaiter().GetResult();
        return new Manual(PdfDocument.LoadFromFileAsync(file).AsTask().GetAwaiter().GetResult(), OcrEngine.TryCreateFromLanguage(language));
    });

    /// <summary>Windows reports damaged files with all kinds of exceptions.</summary>
    static T Guarded<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    sealed class Manual(PdfDocument document, OcrEngine engine) : IManual
    {
        /// <summary>The recognition does not accept larger pictures.</summary>
        static readonly double MostPixels = OcrEngine.MaxImageDimension - 100;

        /// <summary>As wide as the pages are drawn for the recognition: with 1600 it missed two of three connector codes, with more than this it gets no better.</summary>
        const double Drawn = 2600;

        /// <summary>Less than this part of a page black: there is nothing on it.</summary>
        const double Blank = 0.0003;

        public int PageCount => (int)document.PageCount;

        public ManualPage Read(int number) => Guarded(() => ReadAsync((uint)number).GetAwaiter().GetResult());

        async Task<ManualPage> ReadAsync(uint number)
        {
            using var page = document.GetPage(number);
            double width = Math.Min(Drawn, MostPixels * page.Size.Width / Math.Max(page.Size.Height, page.Size.Width));
            using var stream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = (uint)width, BitmapEncoderId = BitmapEncoder.BmpEncoderId }).AsTask().ConfigureAwait(false);
            var decoder = await BitmapDecoder.CreateAsync(stream).AsTask().ConfigureAwait(false);
            using var coloured = await decoder.GetSoftwareBitmapAsync().AsTask().ConfigureAwait(false);
            using var bitmap = SoftwareBitmap.Convert(coloured, BitmapPixelFormat.Gray8);
            var (w, h) = (bitmap.PixelWidth, bitmap.PixelHeight);
            double scale = (double)ManualPage.Width / w;
            int height = (int)Math.Round(h * scale);
            var grey = new byte[w * h];
            bitmap.CopyToBuffer(grey.AsBuffer());
            if (grey.Count(b => b < 128) < grey.Length * Blank)
                return new ManualPage(height, [], []);

            var lines = (await engine.RecognizeAsync(bitmap).AsTask().ConfigureAwait(false)).Lines.Select(l => LineOf(l, scale)).ToList();
            if (w <= h)
                return new ManualPage(height, lines, []);
            // The page number that is printed sideways: the right edge is turned a quarter to the right side up
            int edge = w / 12;
            var turned = new byte[edge * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < edge; x++)
                    turned[(edge - 1 - x) * h + y] = grey[y * w + w - edge + x];
            }
            using var strip = new SoftwareBitmap(BitmapPixelFormat.Gray8, h, edge);
            strip.CopyFromBuffer(turned.AsBuffer());
            return new ManualPage(height, lines, (await engine.RecognizeAsync(strip).AsTask().ConfigureAwait(false)).Lines.Select(l => l.Text).ToList());
        }

        static ManualLine LineOf(OcrLine line, double scale)
        {
            double left = line.Words.Min(w => w.BoundingRect.Left), top = line.Words.Min(w => w.BoundingRect.Top);
            double right = line.Words.Max(w => w.BoundingRect.Right), bottom = line.Words.Max(w => w.BoundingRect.Bottom);
            return new ManualLine(line.Text, Scaled(left), Scaled(top), Scaled(right - left), Scaled(bottom - top));

            int Scaled(double value) => (int)Math.Round(value * scale);
        }

        // The document has nothing to close
        public void Dispose()
        {
        }
    }
}

/// <summary>Draws the pages of the manuals in the library.</summary>
static class ManualRenderer
{
    /// <summary>Pixels per unit of a page (96 of them are an inch): about what the scans have.</summary>
    const double Sharpness = 2.8;
    const double MostPixels = 6000;

    static readonly SemaphoreSlim gate = new(1);
    /// <summary>The PDF files that were used last. Going through the pages of one must not read it again and again.</summary>
    static readonly List<(WiringLibrary Library, string Name, PdfDocument Document)> open = [];

    /// <exception cref="InvalidDataException">The page is missing or damaged.</exception>
    public static async Task<ImageSource> RenderAsync(WiringLibrary library, string manual, int number)
    {
        const int Most = 3;
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            int index = open.FindIndex(o => o.Library == library && o.Name == manual);
            PdfDocument document;
            if (index >= 0)
                document = open[index].Document;
            else
            {
                byte[] data = library.ReadManual(manual) ?? throw new InvalidDataException(manual);
                document = await PdfDocument.LoadFromStreamAsync(new MemoryStream(data).AsRandomAccessStream()).AsTask().ConfigureAwait(false);
                open.RemoveAll(o => o.Library != library);
                open.Insert(0, (library, manual, document));
                if (open.Count > Most)
                    open.RemoveAt(Most);
            }
            using var page = document.GetPage((uint)number);
            double scale = Math.Min(Sharpness, MostPixels / Math.Max(page.Size.Width, page.Size.Height));
            using var stream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = (uint)(page.Size.Width * scale), BitmapEncoderId = BitmapEncoder.BmpEncoderId }).AsTask().ConfigureAwait(false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream.AsStreamForRead();
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
        finally
        {
            gate.Release();
        }
    }
}
