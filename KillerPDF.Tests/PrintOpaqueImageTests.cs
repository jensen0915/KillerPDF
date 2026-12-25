using System.IO;
using System.IO.Compression;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Xps.Packaging;
using KillerPDF.Services;
using Xunit;

namespace KillerPDF.Tests;

// Print pages go to the spooler as opaque bitmaps on white paper. A Bgra32 page was written into the
// XPS job as a transparent PNG, which a printer's print support app has to flatten, and Canon's crashed
// on it with the job reported as printed (#557).
public sealed class PrintOpaqueImageTests
{
    [Fact]
    public void APrintPageIsOpaqueAndSeeThroughPaperPrintsWhite()
    {
        // Blue ink, bare paper as the fallback renderer leaves it, and half-covered black.
        byte[] pixels = [255, 0, 0, 255, 0, 0, 0, 0, 0, 0, 0, 128];

        BitmapSource page = PrintColorConverter.CreatePageBitmap(pixels, 3, 1);

        Assert.Equal(PixelFormats.Bgr32, page.Format);
        Assert.True(page.IsFrozen);
        byte[] printed = new byte[12];
        page.CopyPixels(printed, 12, 0);
        Assert.Equal(new byte[] { 255, 0, 0 }, printed[..3]);
        Assert.Equal(new byte[] { 255, 255, 255 }, printed[4..7]);
        Assert.Equal(new byte[] { 127, 127, 127 }, printed[8..11]);
    }

    [Fact]
    public void AGrayscalePrintOfAnOpaquePageStaysOpaque()
    {
        BitmapSource page = PrintColorConverter.CreatePageBitmap([0, 0, 255, 255, 255, 128, 0, 255], 2, 1);

        BitmapSource gray = PrintColorConverter.CreateGrayscaleBitmap(page);

        Assert.Equal(PixelFormats.Bgr32, gray.Format);
    }

    [Fact]
    public void BothPrintPathsBuildTheirPagesOpaque()
    {
        string window = ShellSource.Read("Controls", "PrintPreviewWindow.cs");
        Assert.Contains("PrintColorConverter.CreatePageBitmap(pixels, w, h)", window);
        Assert.DoesNotContain("PixelFormats.Bgra32, null, pixels, w * 4", window);

        string cli = ShellSource.Read("Features", "Cli", "CliRunner.cs");
        Assert.Contains("PrintColorConverter.CreatePageBitmap(raw, w, h)", cli);
        Assert.DoesNotContain("PixelFormats.Bgra32, null, raw, w * 4", cli);
    }

    [Fact]
    public void APrintPageGoesIntoTheXpsJobWithoutAnAlphaChannel()
    {
        string path = Path.Combine(Path.GetTempPath(), $"killerpdf-print-{Guid.NewGuid():N}.xps");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var pixels = new byte[64 * 64 * 4];
                Array.Fill(pixels, (byte)200);
                BitmapSource page = PrintColorConverter.CreatePageBitmap(pixels, 64, 64);
                var fixedPage = new FixedPage { Width = 96, Height = 96 };
                fixedPage.Children.Add(new Image { Source = page, Width = 96, Height = 96 });
                var content = new PageContent();
                ((IAddChild)content).AddChild(fixedPage);
                var document = new FixedDocument();
                document.Pages.Add(content);
                using var xps = new XpsDocument(path, FileAccess.ReadWrite);
                XpsDocument.CreateXpsDocumentWriter(xps).Write(document);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        try
        {
            Assert.Null(failure);
            using ZipArchive archive = ZipFile.OpenRead(path);
            ZipArchiveEntry png = Assert.Single(archive.Entries,
                entry => entry.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
            using Stream stream = png.Open();
            var header = new byte[26];
            stream.ReadExactly(header);
            Assert.Equal(2, header[25]);   // PNG color type 2 is RGB; 6 would carry alpha
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
