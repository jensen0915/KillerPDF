using System.Text;
using KillerPdf.Engine.Authoring;
using KillerPdf.Engine.Filters;
using KillerPdf.Engine.Fonts;
using KillerPdf.Engine.Objects;
using KillerPdf.Engine.Tests.Fonts;
using Xunit;

namespace KillerPdf.Engine.Tests.Fork;

// Fork: Adobe Reader keeps embedded CMaps by name, so fonts with different maps under one name were all
// read through whichever came first, and the other fonts' text showed as empty boxes.
public sealed class EncodingMapNameTests
{
    [Fact]
    public void FontsWithDifferentMapsNeverShareAMapName()
    {
        EmbeddedTrueTypeFontObjects first = Create(new() { [1] = new(1, "A"), [2] = new(1, "B") });
        EmbeddedTrueTypeFontObjects second = Create(new() { [1] = new(1, "A"), [3] = new(1, "C") });
        EmbeddedTrueTypeFontObjects sameAsFirst = Create(new() { [1] = new(1, "A"), [2] = new(1, "B") });

        Assert.IsType<PdfIndirectReference>(first.Type0[Name("Encoding")]);
        Assert.NotEqual(MapName(first), MapName(second));
        Assert.Equal(MapName(first), MapName(sameAsFirst));
        foreach (EmbeddedTrueTypeFontObjects font in new[] { first, second })
        {
            // The engine finds its own fonts by this prefix, and the body must agree with the dictionary.
            Assert.StartsWith("KillerPDF-Identity-", MapName(font));
            Assert.Contains($"/CMapName /{MapName(font)} def",
                Encoding.ASCII.GetString(PdfStreamDecoder.Decode(font.Encoding)));
        }
    }

    [Fact]
    public void AFontThatNeedsNoMapUsesTheStandardOne()
    {
        EmbeddedTrueTypeFontObjects font = Create(new() { [1] = new(1, "A") });

        Assert.Equal("Identity-H", Assert.IsType<PdfName>(font.Type0[Name("Encoding")]).ValueAsLatin1());
    }

    private static string MapName(EmbeddedTrueTypeFontObjects font) =>
        Assert.IsType<PdfName>(font.Encoding.Dictionary[Name("CMapName")]).ValueAsLatin1();

    private static EmbeddedTrueTypeFontObjects Create(Dictionary<ushort, EmbeddedCharacterMapping> mappings) =>
        PdfEmbeddedTrueTypeFontFactory.Create(
            TrueTypeFont.Load(TrueTypeFontTests.BuildTestFont(format12: false)), mappings,
            new PdfIndirectReference(1, 0), new PdfIndirectReference(2, 0), new PdfIndirectReference(3, 0),
            new PdfIndirectReference(4, 0), new PdfIndirectReference(5, 0), new PdfIndirectReference(6, 0));

    private static PdfName Name(string value) => new(Encoding.ASCII.GetBytes(value));
}
