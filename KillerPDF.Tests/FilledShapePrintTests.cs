using System.IO;
using System.Text;
using System.Windows;
using KillerPDF.Services;
using KillerPdf.Engine.Authoring;
using Xunit;

namespace KillerPDF.Tests;

public sealed class FilledShapePrintTests
{
    // #474: a filled Shapes rectangle burned with Multiply blending, so an opaque fill let the dark
    // content under it show through in print previews, printed output and flattened copies. The fork's
    // engine has no renderer, so the check reads the burned file: no Multiply blend state is added.
    [Theory]
    [InlineData(255, false)]
    [InlineData(255, true)]
    [InlineData(128, false)]
    [InlineData(128, true)]
    public void FilledRectangleBurnsWithNormalBlending(byte alpha, bool forRasterization)
    {
        string path = Path.Combine(Path.GetTempPath(), $"killerpdf-shape-print-{Guid.NewGuid():N}.pdf");
        try
        {
            byte[] source = new PdfDocumentBuilder().AddPage(10, 10,
                new PdfContentStreamBuilder().SetFillGray(0).Rectangle(0, 0, 5, 10).Fill()).Build();
            File.WriteAllBytes(path, source);
            var rectangle = new HighlightAnnotation
            {
                PageIndex = 0, Bounds = new Rect(0, 0, 10, 10), Style = HighlightStyle.Fill,
                ColorR = 255, ColorG = 0, ColorB = 0, ColorA = alpha
            };
            PdfEngineBurn.Burn(path, new Dictionary<int, List<PageAnnotation>> { [0] = [rectangle] },
                new Dictionary<int, (int w, int h)> { [0] = (10, 10) }, forRasterization: forRasterization);

            byte[] burned = File.ReadAllBytes(path);
            Assert.True(burned.Length > source.Length, "The rectangle must be burned into the file.");
            Assert.DoesNotContain("/Multiply", Encoding.Latin1.GetString(burned));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
