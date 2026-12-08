using System.Globalization;
using System.Text;
using KillerPdf.Engine.Authoring;
using Xunit;

namespace KillerPdf.Engine.Tests.Authoring;

[Collection(nameof(CurrentCultureCollection))]
public sealed class PdfDateCultureTests
{
    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void Build_WritesGregorianDatesUnderNonGregorianRegionSettings(string cultureName)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(cultureName);
            var offset = TimeSpan.FromHours(-7);
            var metadata = new PdfAnnotationMetadata
            {
                CreationDate = new DateTimeOffset(2026, 8, 22, 12, 34, 56, offset),
                ModificationDate = new DateTimeOffset(2026, 8, 23, 13, 45, 0, offset)
            };

            byte[] pdf = new PdfDocumentBuilder()
                .SetMetadata(new PdfDocumentMetadata
                {
                    CreationDate = new DateTimeOffset(2026, 8, 21, 11, 22, 33, offset)
                })
                .AddBlankPage()
                .AddUriLink(0, 10, 10, 50, 20, "https://example.com/", annotationMetadata: metadata)
                // The 1.8.91 engine's AddAttachment takes a modification date only, no creation date.
                .AddAttachment("evidence.txt", "evidence"u8.ToArray(), "text/plain", null,
                    PdfAssociatedFileRelationship.Data,
                    new DateTimeOffset(2026, 8, 25, 15, 16, 17, offset))
                .Build();
            string text = Encoding.Latin1.GetString(pdf);

            Assert.Contains("D:20260821112233-07'00'", text);
            Assert.Contains("D:20260822123456-07'00'", text);
            Assert.Contains("D:20260823134500-07'00'", text);
            Assert.Contains("D:20260825151617-07'00'", text);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    // Fork: zh-TW users can switch Windows to the Republic of China calendar, where 2026 is year
    // 115, and dates written in the current culture then came out as D:1151208....
    [Fact]
    public void Build_WritesGregorianDatesUnderTheTaiwanCalendar()
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            var taiwan = new CultureInfo("zh-TW");
            taiwan.DateTimeFormat.Calendar = new TaiwanCalendar();
            CultureInfo.CurrentCulture = taiwan;
            var offset = TimeSpan.FromHours(8);

            byte[] pdf = new PdfDocumentBuilder()
                .SetMetadata(new PdfDocumentMetadata
                {
                    CreationDate = new DateTimeOffset(2026, 12, 8, 9, 30, 0, offset)
                })
                .AddBlankPage()
                .AddUriLink(0, 10, 10, 50, 20, "https://example.com/",
                    annotationMetadata: new PdfAnnotationMetadata
                    {
                        ModificationDate = new DateTimeOffset(2026, 12, 8, 10, 0, 0, offset)
                    })
                .Build();
            string text = Encoding.Latin1.GetString(pdf);

            Assert.Contains("D:20261208093000+08'00'", text);
            Assert.Contains("D:20261208100000+08'00'", text);
            Assert.DoesNotContain("D:115", text);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}

[CollectionDefinition(nameof(CurrentCultureCollection), DisableParallelization = true)]
public sealed class CurrentCultureCollection;
