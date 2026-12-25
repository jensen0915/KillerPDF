using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KillerPDF.Services;
using KillerPdf.Engine.Authoring;
using KillerPdf.Engine.Documents;
using KillerPdf.Engine.Editing;
using KillerPdf.Engine.Filters;
using KillerPdf.Engine.Objects;
using Xunit;

namespace KillerPDF.Tests;

// The stamp layer runs top-down while PDF pictures are drawn bottom-up, so an image watermark drawn
// with a positive height was saved, exported and printed upside down although the preview was upright.
// The engine has no renderer here, so the check follows the matrices the saved page draws it with.
public sealed class StampWatermarkTests
{
    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(90, -1, 0)]
    [InlineData(180, 0, -1)]
    [InlineData(270, 1, 0)]
    public void AnImageWatermarkStaysUprightOnThePageAsItIsShown(int pageRotation, double upX, double upY)
    {
        string path = Path.Combine(Path.GetTempPath(), $"killerpdf-watermark-{Guid.NewGuid():N}.pdf");
        string picture = Path.ChangeExtension(path, ".png");
        try
        {
            SavePng(picture);
            byte[] source = new PdfDocumentBuilder().AddBlankPage(300, 400).Build();
            if (pageRotation != 0)
                source = new PdfIncrementalPageEditor(PdfDocument.Open(source)).SetRotation(0, pageRotation).Build();
            File.WriteAllBytes(path, source);

            PdfEngineBurn.Burn(path, new Dictionary<int, List<PageAnnotation>>(),
                new Dictionary<int, (int w, int h)> { [0] = pageRotation % 180 == 0 ? (300, 400) : (400, 300) },
                new StampSpec { WmEnabled = true, WmIsImage = true, WmImagePath = picture, WmAngle = 0 });

            Matrix drawn = ImageMatrix(path);
            Vector up = drawn.Transform(new Vector(0, 1)), right = drawn.Transform(new Vector(1, 0));
            up.Normalize();
            right.Normalize();
            Assert.Equal(upX, up.X, 3);
            Assert.Equal(upY, up.Y, 3);
            Assert.Equal(upY, right.X, 3);    // not mirrored either
            Assert.Equal(-upX, right.Y, 3);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(picture)) File.Delete(picture);
        }
    }

    // The matrix in force where the page paints its one picture.
    private static Matrix ImageMatrix(string path)
    {
        PdfDocument document = PdfDocument.Open(File.ReadAllBytes(path));
        var found = new List<Matrix>();
        foreach (int number in document.CrossReferences.Keys)
        {
            if (document.Resolve(number) is not PdfStream stream) continue;
            string content;
            try { content = Encoding.Latin1.GetString(PdfStreamDecoder.Decode(stream, document.Resolve)); }
            catch { continue; }
            if (!content.Contains("/Im", StringComparison.Ordinal)) continue;
            Matrix current = Matrix.Identity;
            var saved = new Stack<Matrix>();
            string[] tokens = content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            for (int index = 0; index < tokens.Length; index++)
            {
                if (tokens[index] == "q") saved.Push(current);
                else if (tokens[index] == "Q") current = saved.Pop();
                else if (tokens[index] == "cm")
                {
                    double[] value = [.. tokens[(index - 6)..index].Select(token => double.Parse(token, CultureInfo.InvariantCulture))];
                    current = new Matrix(value[0], value[1], value[2], value[3], value[4], value[5]) * current;
                }
                else if (tokens[index] == "Do" && tokens[index - 1].StartsWith("/Im", StringComparison.Ordinal))
                    found.Add(current);
            }
        }
        return Assert.Single(found);
    }

    private static void SavePng(string path)
    {
        byte[] pixels = new byte[8 * 8 * 4];
        Array.Fill(pixels, (byte)255);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(
            BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgra32, null, pixels, 8 * 4)));
        using FileStream stream = File.Create(path);
        encoder.Save(stream);
    }
}
