using System.Globalization;
using System.Text;
using KillerPdf.Engine.Authoring;
using KillerPdf.Engine.Documents;
using KillerPdf.Engine.Signing;
using KillerPdf.Engine.Tests.Authoring;
using Xunit;

namespace KillerPdf.Engine.Tests.Fork;

// Fork: Windows lets a Taiwan region pick the Republic of China calendar, which writes 115 for 2026.
// Dates inside a PDF are Gregorian whatever the region setting.
[Collection(nameof(CurrentCultureCollection))]
public sealed class TaiwanCalendarDateTests
{
    [Fact]
    public void DatesAreGregorianUnderTheRepublicOfChinaCalendar()
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            var culture = new CultureInfo("zh-TW");
            culture.DateTimeFormat.Calendar = new TaiwanCalendar();
            CultureInfo.CurrentCulture = culture;
            var time = new DateTimeOffset(2026, 8, 21, 11, 22, 33, TimeSpan.FromHours(8));

            byte[] pdf = new PdfDocumentBuilder()
                .SetMetadata(new PdfDocumentMetadata { CreationDate = time })
                .AddBlankPage()
                .AddAttachment("a.txt", "a"u8.ToArray(), "text/plain", null,
                    PdfAssociatedFileRelationship.Data, time)
                .Build();
            byte[] signed = PdfDetachedSignatureWriter.Sign(PdfDocument.Open(pdf), _ => [0x30, 0x00],
                new PdfSignatureOptions { ReservedSignatureSize = 16, SigningTime = time });

            string text = Encoding.Latin1.GetString(signed);
            Assert.Contains("D:20260821112233+08'00'", text);
            Assert.DoesNotContain("D:0115", text);
        }
        finally { CultureInfo.CurrentCulture = original; }
    }
}
