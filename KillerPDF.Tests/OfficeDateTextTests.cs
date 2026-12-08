using System.Globalization;
using KillerPDF.Services;
using Xunit;

namespace KillerPDF.Tests;

public sealed class OfficeDateTextTests
{
    [Fact]
    public void GregorianDateUsesSlashes()
    {
        Assert.True(OfficeDateText.TryFormat(new DateTime(2026, 10, 3), rocYear: false, out string text));
        Assert.Equal("2026/10/03", text);
    }

    [Theory]
    [InlineData(2026, 10, 3, "115/10/03")]
    [InlineData(2011, 1, 1, "100/01/01")]
    [InlineData(1912, 1, 1, "001/01/01")]
    public void RocYearIsGregorianMinus1911PaddedToThreeDigits(int year, int month, int day, string expected)
    {
        Assert.True(OfficeDateText.TryFormat(new DateTime(year, month, day), rocYear: true, out string text));
        Assert.Equal(expected, text);
    }

    [Fact]
    public void DatesBeforeTheRocCalendarAreRejected()
    {
        Assert.False(OfficeDateText.TryFormat(new DateTime(1911, 12, 31), rocYear: true, out string text));
        Assert.Equal("", text);
    }

    [Fact]
    public void SignatureStampHasGregorianAndRocForms()
    {
        var signedAt = new DateTime(2026, 12, 8, 10, 0, 0);
        Assert.Equal("2026-12-08 10:00", OfficeDateText.SignatureStamp(signedAt, rocYear: false));
        Assert.Equal("115/12/08 10:00", OfficeDateText.SignatureStamp(signedAt, rocYear: true));
    }

    [Fact]
    public void SignatureStampIgnoresTheTaiwanRegionCalendar()
    {
        // Windows set to the Republic of China calendar must not turn {date} into 115-12-08 or
        // make {rocdate} subtract 1911 a second time.
        var previous = CultureInfo.CurrentCulture;
        var taiwan = (CultureInfo)CultureInfo.GetCultureInfo("zh-TW").Clone();
        taiwan.DateTimeFormat.Calendar = new TaiwanCalendar();
        try
        {
            CultureInfo.CurrentCulture = taiwan;
            var signedAt = new DateTime(2026, 12, 8, 21, 5, 0);
            Assert.Equal("2026-12-08 21:05", OfficeDateText.SignatureStamp(signedAt, rocYear: false));
            Assert.Equal("115/12/08 21:05", OfficeDateText.SignatureStamp(signedAt, rocYear: true));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
