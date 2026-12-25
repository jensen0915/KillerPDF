using KillerPdf.Engine.Authoring;
using KillerPdf.Engine.Documents;
using Xunit;

namespace KillerPdf.Engine.Tests.Fork;

// Fork: a frame or table grid that no region reaches stays, and the page keeps its text. Everything that
// does paint under a region still counts, so nothing covered is left behind.
public sealed class RedactionOutlineTests
{
    private static readonly PdfRedactionRegion Region = new(0, new PdfContentBounds(100, 100, 150, 120));

    private static PdfRedactionPageMethod Method(Action<PdfContentStreamBuilder> draw)
    {
        var content = new PdfContentStreamBuilder().SetLineWidth(1);
        draw(content);
        content.BeginText().SetFont(PdfStandardFont.Helvetica, 10).MoveText(102, 106).ShowLatin1Text("Secret").EndText();
        PdfDocument document = PdfDocument.Open(new PdfDocumentBuilder().AddPage(300, 300, content).Build());
        PdfRedactionPageMethod method = PdfContentRedaction.Analyze(document, [Region]).Pages.Single().Method;
        if (method == PdfRedactionPageMethod.Content)
            Assert.True(PdfContentRedaction.Apply(document, [Region]).Verification.Succeeded);
        return method;
    }

    [Fact]
    public void AFrameAroundTheRegionStays()
    {
        Assert.Equal(PdfRedactionPageMethod.Content, Method(page => page.Rectangle(50, 50, 200, 200).Stroke()));
        Assert.Equal(PdfRedactionPageMethod.Content, Method(page => page.Rectangle(97, 97, 56, 26).Stroke()));
        Assert.Equal(PdfRedactionPageMethod.Content, Method(page => page.MoveTo(50, 50).LineTo(250, 50).LineTo(250, 250).LineTo(50, 250).ClosePath().Stroke()));
        Assert.Equal(PdfRedactionPageMethod.Content, Method(page => page.SetLineWidth(0).Rectangle(50, 50, 200, 200).Stroke()));
        // Upstream's DetailInTheFillOrAtAnEdgeStillAsks expects these to become images: a frame at the page's edge.
        Assert.Equal(PdfRedactionPageMethod.Content, Method(page => page.SetLineWidth(2).Rectangle(0, 0, 300, 300).Stroke()));
        Assert.Equal(PdfRedactionPageMethod.Content, Method(page => page.SetLineWidth(2).Rectangle(0, 0, 300, 300).CloseAndStroke()));
    }

    [Fact]
    public void ALineThatReachesTheRegionStillCounts()
    {
        Assert.Equal(PdfRedactionPageMethod.Raster, Method(page => page.Rectangle(50, 110, 200, 100).Stroke()));
        Assert.Equal(PdfRedactionPageMethod.Raster, Method(page => page.SetLineWidth(20).Rectangle(93, 93, 64, 34).Stroke()));
        Assert.Equal(PdfRedactionPageMethod.Raster, Method(page => page.MoveTo(50, 50).LineTo(250, 250).Stroke()));
        // The closing edge no segment wrote.
        Assert.Equal(PdfRedactionPageMethod.Raster, Method(page => page.MoveTo(50, 110).LineTo(50, 250).LineTo(250, 250).LineTo(250, 110).ClosePath().Stroke()));
    }

    [Fact]
    public void AFillOrACurveKeepsTheStricterCheck()
    {
        Assert.Equal(PdfRedactionPageMethod.Raster, Method(page => page.MoveTo(50, 50).LineTo(250, 50).LineTo(150, 250).ClosePath().Fill()));
        Assert.Equal(PdfRedactionPageMethod.Raster, Method(page => page.Rectangle(50, 50, 200, 200).FillAndStroke()));
        Assert.Equal(PdfRedactionPageMethod.Raster, Method(page => page.MoveTo(50, 50).CurveTo(50, 250, 250, 250, 250, 50).Stroke()));
    }
}
