using System.Buffers.Binary;
using System.Text;
using KillerPdf.Engine.Authoring;
using KillerPdf.Engine.Documents;
using KillerPdf.Engine.Filters;
using KillerPdf.Engine.Fonts;
using KillerPdf.Engine.Objects;
using KillerPdf.Engine.Signing;
using KillerPdf.Engine.Tests.Fonts;
using Xunit;

namespace KillerPdf.Engine.Tests.Fork;

// Fork: a visible signature's text can be drawn with an embedded font, so Chinese is not lost.
public sealed class SignatureAppearanceFontTests
{
    [Fact]
    public void Sign_EmbedsTheSuppliedFontForChineseAppearanceText()
    {
        // Helvetica has no Chinese, so this text used to be written as "?\n?".
        TrueTypeFont font = TrueTypeFont.Load(TrueTypeFontTests.BuildTestFont(
            format12: false, cmap: SingleCharacterCmap('數')));
        byte[] source = new PdfDocumentBuilder().AddBlankPage(400, 500).Build();
        PdfDocument signed = PdfDocument.Open(PdfDetachedSignatureWriter.Sign(
            PdfDocument.Open(source), _ => [1], new PdfSignatureOptions
            {
                ReservedSignatureSize = 16,
                VisibleAppearance = new PdfSignatureAppearance { Text = "數\n\t數", Font = font }
            }));

        PdfDictionary catalog = ResolveDictionary(signed, signed.Trailer[Name("Root")]);
        PdfDictionary form = Assert.IsType<PdfDictionary>(catalog[Name("AcroForm")]);
        PdfDictionary field = ResolveDictionary(signed,
            Assert.IsType<PdfArray>(form[Name("Fields")])[0]);
        PdfDictionary appearances = Assert.IsType<PdfDictionary>(field[Name("AP")]);
        PdfStream normal = Assert.IsType<PdfStream>(signed.Resolve(
            Assert.IsType<PdfIndirectReference>(appearances[Name("N")])));
        string commands = Encoding.Latin1.GetString(normal.EncodedData.Span);
        Assert.Equal(2, commands.Split("<0001> Tj").Length - 1);
        Assert.DoesNotContain("(?)", commands, StringComparison.Ordinal);

        PdfDictionary resources = Assert.IsType<PdfDictionary>(normal.Dictionary[Name("Resources")]);
        PdfDictionary fonts = Assert.IsType<PdfDictionary>(resources[Name("Font")]);
        PdfDictionary type0 = ResolveDictionary(signed, fonts[Name("F1")]);
        Assert.Equal("Type0", Assert.IsType<PdfName>(type0[Name("Subtype")]).ValueAsLatin1());
        PdfStream toUnicode = Assert.IsType<PdfStream>(signed.Resolve(
            Assert.IsType<PdfIndirectReference>(type0[Name("ToUnicode")])));
        Assert.Contains("<0001> <6578>", Encoding.ASCII.GetString(PdfStreamDecoder.Decode(toUnicode)),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Sign_RejectsAppearanceTextTheSuppliedFontCannotDraw()
    {
        TrueTypeFont latinOnly = TrueTypeFont.Load(TrueTypeFontTests.BuildTestFont(format12: false));
        byte[] source = new PdfDocumentBuilder().AddBlankPage(400, 500).Build();

        ArgumentException error = Assert.Throws<ArgumentException>(() =>
            PdfDetachedSignatureWriter.Sign(PdfDocument.Open(source), _ => [1], new PdfSignatureOptions
            {
                ReservedSignatureSize = 16,
                VisibleAppearance = new PdfSignatureAppearance { Text = "A 數", Font = latinOnly }
            }));

        Assert.Contains("no glyph for '數'", error.Message, StringComparison.Ordinal);
    }

    // A format 4 cmap (Windows, Unicode BMP) mapping one character to glyph 1.
    private static byte[] SingleCharacterCmap(char character)
    {
        byte[] result = new byte[44];
        U16(2, 1); U16(4, 3); U16(6, 1);
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(8), 12);
        const int table = 12;
        U16(table, 4); U16(table + 2, 32); U16(table + 6, 4); U16(table + 8, 4); U16(table + 10, 1);
        U16(table + 14, character); U16(table + 16, 0xFFFF);
        U16(table + 20, character); U16(table + 22, 0xFFFF);
        U16(table + 24, (1 - character) & 0xFFFF); U16(table + 26, 1);
        return result;

        void U16(int offset, int value) =>
            BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(offset), (ushort)value);
    }

    private static PdfDictionary ResolveDictionary(PdfDocument document, PdfObject value) =>
        Assert.IsType<PdfDictionary>(value is PdfIndirectReference reference ? document.Resolve(reference) : value);

    private static PdfName Name(string value) => new(Encoding.ASCII.GetBytes(value));
}
