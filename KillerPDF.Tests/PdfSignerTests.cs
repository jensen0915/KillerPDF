using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using KillerPdf.Engine.Authoring;
using KillerPdf.Engine.Documents;
using KillerPdf.Engine.Filters;
using KillerPdf.Engine.Objects;
using KillerPdf.Engine.Signing;
using KillerPDF.Services;
using KillerPDF.Services.Signing;
using Xunit;

namespace KillerPDF.Tests;

public sealed class PdfSignerTests
{
    [Fact]
    public void Sign_WritesVerifiableEngineSignatureAndMetadata()
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=KillerPDF Application Signing Test",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        using X509Certificate2 certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddDays(1));

        string directory = Path.Combine(Path.GetTempPath(), $"killerpdf-sign-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string input = Path.Combine(directory, "input.pdf");
        string output = Path.Combine(directory, "signed.pdf");

        try
        {
            File.WriteAllBytes(input, new PdfDocumentBuilder().AddBlankPage(200, 300).Build());
            new PdfSigner().Sign(
                input,
                output,
                certificate,
                new PdfSigner.SignInfo("Approved", "Seattle", "steve@example.test"));

            PdfDocument signed = PdfDocument.Open(File.ReadAllBytes(output));
            PdfSignatureInfo signature = Assert.Single(PdfSignatureReader.Read(signed));
            Assert.True(signature.IsSigned);
            Assert.Equal("ETSI.CAdES.detached", signature.SubFilter);
            Assert.NotEmpty(signature.Cms.ToArray());
            Assert.True(PdfSignatureVerifier.VerifyIntegrity(signed, signature).IsCryptographicallyValid);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("Digitally signed by Steve", false)]
    [InlineData("Signé à Zürich", false)]
    [InlineData("數位簽署者：王小明", true)]
    [InlineData("Steve’s approval", true)]
    public void OnlyTextBeyondLatin1NeedsAnEmbeddedFont(string text, bool expected) =>
        Assert.Equal(expected, PdfSigner.NeedsEmbeddedFont(text));

    [Fact]
    public void Sign_DrawsChineseAppearanceTextWithAnInstalledFont()
    {
        const string text = "數位簽署者：測試\n日期：115/12/08 10:00";
        // Needs a Traditional Chinese face; a machine without one has nothing to check here.
        if (InstalledFontCatalog.RegularFaceBytes(PdfSigner.AppearanceFamily(text, "PMingLiU")) is null)
            return;
        using RSA key = RSA.Create(2048);
        using X509Certificate2 certificate = new CertificateRequest(
                "CN=KillerPDF Appearance Test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        string directory = Path.Combine(Path.GetTempPath(), $"killerpdf-sign-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string input = Path.Combine(directory, "input.pdf");
        string output = Path.Combine(directory, "signed.pdf");

        try
        {
            File.WriteAllBytes(input, new PdfDocumentBuilder().AddBlankPage(400, 500).Build());
            new PdfSigner().Sign(input, output, certificate, new PdfSigner.SignInfo("", "", "",
                new PdfSigner.VisibleSignatureInfo(0, 36, 36, 240, 84, 10, text, "PMingLiU")));

            PdfDocument signed = PdfDocument.Open(File.ReadAllBytes(output));
            PdfSignatureInfo signature = Assert.Single(PdfSignatureReader.Read(signed));
            Assert.True(PdfSignatureVerifier.VerifyIntegrity(signed, signature).IsCryptographicallyValid);
            PdfDictionary catalog = Resolve(signed, signed.Trailer[Name("Root")]);
            PdfDictionary field = Resolve(signed, Assert.IsType<PdfArray>(
                Assert.IsType<PdfDictionary>(catalog[Name("AcroForm")])[Name("Fields")])[0]);
            PdfStream normal = Assert.IsType<PdfStream>(signed.Resolve(Assert.IsType<PdfIndirectReference>(
                Assert.IsType<PdfDictionary>(field[Name("AP")])[Name("N")])));
            PdfDictionary type0 = Resolve(signed, Assert.IsType<PdfDictionary>(Assert.IsType<PdfDictionary>(
                normal.Dictionary[Name("Resources")])[Name("Font")])[Name("F1")]);
            string toUnicode = System.Text.Encoding.ASCII.GetString(PdfStreamDecoder.Decode(
                Assert.IsType<PdfStream>(signed.Resolve(
                    Assert.IsType<PdfIndirectReference>(type0[Name("ToUnicode")])))));
            Assert.Contains("<6578>", toUnicode, StringComparison.Ordinal);   // 數
            Assert.Contains("<6E2C>", toUnicode, StringComparison.Ordinal);   // 測
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        static PdfDictionary Resolve(PdfDocument document, PdfObject value) =>
            Assert.IsType<PdfDictionary>(document.Resolve(Assert.IsType<PdfIndirectReference>(value)));
        static PdfName Name(string value) => new(System.Text.Encoding.ASCII.GetBytes(value));
    }
}
