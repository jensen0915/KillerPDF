using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Windows;
using KillerPDF.Services;
using KillerPDF.Services.Signing;
using KillerPdf.Engine.Authoring;
using KillerPdf.Engine.Documents;
using KillerPdf.Engine.Editing;
using KillerPdf.Engine.Fonts;
using KillerPdf.Engine.Signing;
using Xunit;
using PigDocument = UglyToad.PdfPig.PdfDocument;

namespace KillerPDF.Tests;

// Fork: permanent redaction. What matters is that the marked text is gone from the finished file, not
// only from the page, so the output is also read back with PdfPig, which shares no code with the engine.
public sealed class RedactionJobTests
{
    private const string Id = "A123456789";

    private static PdfContentStreamBuilder Text(params (double X, double Y, string Text)[] lines)
    {
        var content = new PdfContentStreamBuilder();
        foreach (var (x, y, text) in lines)
            content.BeginText().SetFont(PdfStandardFont.Helvetica, 12).MoveText(x, y).ShowLatin1Text(text).EndText();
        return content;
    }

    private static RedactionMark Mark(int page, double left, double bottom, double right, double top) =>
        new() { PageIndex = page, Left = left, Bottom = bottom, Right = right, Top = top };

    // Marks the text where it stands on the page, the way a drag over it would.
    private static RedactionMark MarkOver(byte[] pdf, int page, string text)
    {
        PdfDocument document = PdfDocument.Open(pdf);
        PdfPageContent content = new PdfPageContentReader(document).Read(page);
        PdfRedactionMatch match = PdfRedactionSearch.Find([content], new PdfRedactionSearchOptions { Query = text }).Matches[0];
        return RedactionJob.MarkAt(page, PdfPageInformation.Read(document)[page], RedactionJob.Snap(match.Areas[0], content));
    }

    private static byte[] Redact(byte[] pdf, params RedactionMark[] marks)
    {
        var job = new RedactionJob(pdf);
        var regions = job.Regions(marks);
        return job.Apply(regions, job.RasterPages(regions)).Document;
    }

    private static string[] PageTexts(byte[] pdf)
    {
        using PigDocument document = PigDocument.Open(pdf);
        return [.. document.GetPages().Select(page => string.Concat(page.Letters.Select(letter => letter.Value)))];
    }

    [Fact]
    public void MarkedTextIsGoneAndTheTextAroundItStays()
    {
        byte[] pdf = new PdfDocumentBuilder().AddPage(400, 400,
            Text((40, 320, "Name Wang"), (40, 300, "No. " + Id + " Taipei"), (40, 280, "Phone 02-23456789"))).Build();

        byte[] redacted = Redact(pdf, MarkOver(pdf, 0, Id));

        Assert.Equal("Name WangNo.  TaipeiPhone 02-23456789", PageTexts(redacted)[0]);
        Assert.Empty(RedactionJob.Surviving(redacted, [Id]));
        Assert.DoesNotContain(Id, Encoding.Latin1.GetString(redacted));
    }

    [Fact]
    public void ChineseTextIsRemovedAndItsNeighborsStaySelectable()
    {
        string? family = new[] { "Microsoft JhengHei", "PMingLiU", "Microsoft YaHei", "SimSun" }
            .FirstOrDefault(name => InstalledFontCatalog.RegularFaceBytes(name) is not null);
        if (family is null) return;   // no Chinese font on this machine
        TrueTypeFont font = TrueTypeFont.Load(InstalledFontCatalog.RegularFaceBytes(family)!);
        PdfContentStreamBuilder Line(PdfContentStreamBuilder content, double y, string text) =>
            content.BeginText().SetFont(font, 12).MoveText(40, y).ShowUnicodeText(text).EndText();
        // Lines set as tight as a form's: each letter's box reaches into the lines above and below.
        var page = Line(Line(Line(new PdfContentStreamBuilder(), 300, "戶籍地址臺北市信義區"), 290, "申請人王小明先生"), 280, "聯絡電話如附件所示");
        byte[] pdf = new PdfDocumentBuilder().AddPage(400, 400, page).Build();

        byte[] redacted = Redact(pdf, MarkOver(pdf, 0, "王小明"));

        Assert.Equal("戶籍地址臺北市信義區申請人先生聯絡電話如附件所示", PageTexts(redacted)[0]);
        Assert.Empty(RedactionJob.Surviving(redacted, ["王小明"]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void ATurnedAndCroppedPageLosesTheTextUnderTheBoxOnScreen(int rotation)
    {
        byte[] pdf = new PdfDocumentBuilder().AddPage(400, 300, Text((120, 200, Id), (120, 100, "KEEP")))
            .SetPageBox(0, PdfPageBox.Crop, 60, 50, 300, 200).SetPageRotation(0, rotation).Build();
        PdfPageInformation page = PdfPageInformation.Read(PdfDocument.Open(pdf))[0];
        bool sideways = rotation is 90 or 270;
        double canvasWidth = 2 * (sideways ? page.Height : page.Width), canvasHeight = 2 * (sideways ? page.Width : page.Height);

        // Where the text shows on screen, and back again, as a drag over it goes.
        PdfContentBounds shown = RedactionJob.RelativeTo(page, MarkOver(pdf, 0, Id));
        Rect box = PageCanvasGeometry.PageToCanvas(shown.Left, shown.Bottom, shown.Right, shown.Top,
            page.Width, page.Height, canvasWidth, canvasHeight, rotation);
        Assert.True(new Rect(0, 0, canvasWidth, canvasHeight).Contains(box));
        var (left, bottom, right, top) = PageCanvasGeometry.CanvasToPage(box, page.Width, page.Height, canvasWidth, canvasHeight, rotation);
        RedactionMark mark = RedactionJob.MarkAt(0, page, new PdfContentBounds(left, bottom, right, top));

        byte[] redacted = Redact(pdf, mark);

        Assert.Equal("KEEP", PageTexts(redacted)[0]);
        Assert.Equal(rotation, PdfPageInformation.Read(PdfDocument.Open(redacted))[0].Rotation);
    }

    [Fact]
    public void TheSameTextIsFoundOnOtherPagesInFieldsAndInNotes()
    {
        byte[] pdf = new PdfDocumentBuilder()
            .AddPage(400, 400, Text((40, 300, "ID: " + Id)))
            .AddPage(400, 400, Text((40, 300, "Copy of " + Id)))
            .AddPage(400, 400, Text((40, 300, "Form")))
            .AddTextField(2, "id", 40, 200, 150, 20, Id)
            .AddTextNote(2, 300, 300, "Checked " + Id)
            .Build();
        var job = new RedactionJob(pdf);
        RedactionMark first = MarkOver(pdf, 0, Id);
        var regions = job.Regions([first]);

        IReadOnlyList<string> terms = job.Terms(regions);
        RedactionJob.SameText found = Assert.Single(job.FindElsewhere(regions, terms));

        Assert.Equal([Id], terms);
        Assert.Equal([1, 2, 2], found.Places.Select(place => place.PageIndex));

        // Left alone they are reported; marked as well they are gone, the field's value included.
        Assert.Equal([Id], RedactionJob.Surviving(Redact(pdf, first), terms));
        byte[] all = Redact(pdf, [first, .. found.Places]);
        Assert.Empty(RedactionJob.Surviving(all, terms));
        Assert.Equal(["ID: ", "Copy of ", "Form"], PageTexts(all));
    }

    [Fact]
    public void TextOutOfSightIsReportedAndCanBeRemoved()
    {
        byte[] pdf = new PdfDocumentBuilder()
            .SetMetadata(new PdfDocumentMetadata { Title = "Case " + Id, Author = "Wang" })
            .AddPage(400, 400, Text((40, 300, Id), (40, 200, "KEEP")))
            .AddTextField(0, "reason", 40, 100, 150, 20, "Renewal")
            .AddBookmark("Applicant " + Id, 0)
            .AddAttachment("list.txt", Encoding.ASCII.GetBytes(Id))
            .Build();
        var job = new RedactionJob(pdf);
        var regions = job.Regions([MarkOver(pdf, 0, Id)]);
        byte[] redacted = job.Apply(regions, []).Document;

        // The title goes with the document properties; the bookmark and the attached file are still there.
        using (PigDocument read = PigDocument.Open(redacted)) Assert.True(string.IsNullOrEmpty(read.Information.Title));
        Assert.Equal([Id], RedactionJob.Surviving(redacted, [Id]));
        Assert.Equal(1, RedactionJob.AttachmentCount(redacted));

        byte[] cleaned = RedactionJob.RemoveHiddenData(redacted, regions, []);

        Assert.Empty(RedactionJob.Surviving(cleaned, [Id]));
        Assert.Equal(0, RedactionJob.AttachmentCount(cleaned));
        Assert.Contains("KEEP", PageTexts(cleaned)[0]);
        Assert.Equal("Renewal", new PdfFormWidgetReader(PdfDocument.Open(cleaned)).Read(0).Single().Value);   // fields stay
    }

    [Fact]
    public void TheRecordThatKeepsPlacedTextEditableDoesNotCarryItOut()
    {
        string path = Path.Combine(Path.GetTempPath(), $"killerpdf-redact-{Guid.NewGuid():N}.pdf");
        try
        {
            File.WriteAllBytes(path, new PdfDocumentBuilder().AddBlankPage(400, 400).AddBlankPage(400, 400).Build());
            // The second page is not redacted, so nothing rewrites its record unless it is removed on purpose. Once
            // another program has changed the page, such a record can hold text the page no longer shows.
            TextAnnotation Placed(string text, int page, double y) => new() { PageIndex = page, Position = new Point(40, y), Content = text, FontName = "Segoe UI", FontSize = 14, Width = 160, Height = 22 };
            PdfEngineBurn.Burn(path, new Dictionary<int, List<PageAnnotation>> { [0] = [Placed(Id, 0, 60), Placed("KEEP", 0, 160)], [1] = [Placed("NEXT", 1, 60)] },
                new Dictionary<int, (int w, int h)> { [0] = (400, 400), [1] = (400, 400) });
            byte[] saved = File.ReadAllBytes(path);
            Assert.True(EditableTextStore.MayContain(saved));

            byte[] redacted = Redact(saved, MarkOver(saved, 0, Id));

            Assert.False(EditableTextStore.MayContain(redacted));
            Assert.Null(EditableTextStore.Extract(redacted));
            Assert.Empty(RedactionJob.Surviving(redacted, [Id]));
            Assert.Equal(["KEEP", "NEXT"], PageTexts(redacted));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ASignedFileCanBeRedactedAndNoLongerClaimsToBeSigned()
    {
        using RSA key = RSA.Create(2048);
        using X509Certificate2 certificate = new CertificateRequest("CN=Test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        string input = Path.GetTempFileName(), output = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(input, new PdfDocumentBuilder().AddPage(400, 400, Text((40, 300, Id), (40, 200, "KEEP"))).Build());
            new PdfSigner().Sign(input, output, certificate, new PdfSigner.SignInfo("Approved", "", ""));
            PdfEngineIntegration.ClearInvalidatedSignatures(output);   // as the window prepares the copy
            byte[] signed = File.ReadAllBytes(output);

            byte[] redacted = Redact(signed, MarkOver(signed, 0, Id));

            Assert.Equal("KEEP", PageTexts(redacted)[0]);
            Assert.DoesNotContain(PdfSignatureReader.Read(PdfDocument.Open(redacted)), signature => signature.IsSigned);
        }
        finally { File.Delete(input); File.Delete(output); }
    }

    [Fact]
    public void AScannedPageLosesThePixelsUnderTheMarkAndIsNamedAsUnsearched()
    {
        byte[] white = [.. Enumerable.Repeat((byte)200, 40 * 40 * 3)];
        byte[] pdf = new PdfDocumentBuilder()
            .AddPage(400, 400, new PdfContentStreamBuilder().DrawImage(PdfImage.FromRgb(40, 40, white), 0, 0, 400, 400))
            .AddPage(400, 400, Text((40, 300, "Text"))).Build();
        var job = new RedactionJob(pdf);
        var regions = job.Regions([Mark(0, 100, 200, 200, 250)]);

        byte[] redacted = job.Apply(regions, job.RasterPages(regions)).Document;

        Assert.Equal([0], job.UnsearchedPages);
        using PigDocument read = PigDocument.Open(redacted);
        var image = read.GetPage(1).GetImages().Single();
        Assert.True(image.TryGetPng(out byte[]? png));
        using var stream = new MemoryStream(png!);
        var frame = new System.Windows.Media.Imaging.FormatConvertedBitmap(System.Windows.Media.Imaging.BitmapFrame.Create(stream),
            System.Windows.Media.PixelFormats.Bgr24, null, 0);
        byte[] Pixel(double x, double y)
        {
            byte[] one = new byte[3];
            frame.CopyPixels(new Int32Rect((int)(x / 400 * frame.PixelWidth), (int)((400 - y) / 400 * frame.PixelHeight), 1, 1), one, 3, 0);
            return one;
        }
        Assert.Equal([0, 0, 0], Pixel(150, 225));
        Assert.Equal([200, 200, 200], Pixel(150, 100));
    }

    [Fact]
    public void AMarkIsNeverDrawnIntoASavedFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"killerpdf-mark-{Guid.NewGuid():N}.pdf");
        byte[] source = new PdfDocumentBuilder().AddPage(400, 400, Text((40, 300, Id))).Build();
        try
        {
            File.WriteAllBytes(path, source);
            PdfEngineBurn.Burn(path, new Dictionary<int, List<PageAnnotation>> { [0] = [Mark(0, 40, 290, 200, 320)] },
                new Dictionary<int, (int w, int h)> { [0] = (400, 400) });
            Assert.Equal(source, File.ReadAllBytes(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ABoxPullsBackFromTheLinesItOnlyBrushes()
    {
        PdfContentBounds above = new(10, 40, 20, 50), line = new(10, 25, 20, 35), below = new(10, 10, 20, 20), next = new(24, 25, 34, 35);

        Assert.Equal(new PdfContentBounds(5, 20, 24, 40),
            RedactionJob.Snap(new PdfContentBounds(5, 18, 26, 43), [above, line, below, next], [], mayShrink: true));
        // Letters cut by the box are covered whole.
        Assert.Equal(new PdfContentBounds(10, 25, 20, 35),
            RedactionJob.Snap(new PdfContentBounds(12, 27, 18, 33), [above, line, below, next], [], mayShrink: true));
        // Over a picture nothing the user covered is uncovered again.
        Assert.Equal(new PdfContentBounds(5, 18, 26, 43),
            RedactionJob.Snap(new PdfContentBounds(5, 18, 26, 43), [above, line, below, next], [], mayShrink: false));
        // No text: exactly as drawn.
        Assert.Equal(new PdfContentBounds(50, 50, 60, 60),
            RedactionJob.Snap(new PdfContentBounds(50, 50, 60, 60), [above, line, below, next], [], mayShrink: true));
    }

    [Theory]
    [InlineData("frame")]
    [InlineData("grid")]
    [InlineData("filled rules")]
    public void TextInATableCellIsRemovedWithoutTurningThePageIntoAnImage(string table)
    {
        var content = new PdfContentStreamBuilder().SetLineWidth(1);
        if (table == "frame") content.Rectangle(30, 280, 200, 40).Stroke();
        else if (table == "grid") content.Rectangle(30, 280, 200, 40).MoveTo(30, 300).LineTo(230, 300).MoveTo(100, 280).LineTo(100, 320).Stroke();
        else content.Rectangle(30, 299.5, 200, 1).Rectangle(30, 279.5, 200, 1).Fill();
        content.BeginText().SetFont(PdfStandardFont.Helvetica, 12).MoveText(104, 285).ShowLatin1Text(Id).EndText();
        byte[] pdf = new PdfDocumentBuilder().AddPage(400, 400, content).Build();
        PdfDocument document = PdfDocument.Open(pdf);
        PdfPageContent page = new PdfPageContentReader(document).Read(0);

        // Drawn by hand, over the lines of the cell.
        PdfContentBounds area = RedactionJob.Snap(new PdfContentBounds(97, 276, 190, 303), page);
        var job = new RedactionJob(pdf);
        var regions = job.Regions([RedactionJob.MarkAt(0, PdfPageInformation.Read(document)[0], area)]);

        Assert.Empty(job.RasterPages(regions));
        byte[] redacted = job.Apply(regions, []).Document;
        Assert.Equal("", PageTexts(redacted)[0]);
        Assert.Equal(page.Paths.Select(path => path.BoundingBox),   // the table is still drawn, and the box is new
            new PdfPageContentReader(PdfDocument.Open(redacted)).Read(0).Paths.Select(path => path.BoundingBox).Take(page.Paths.Count));
    }

    [Theory]
    [InlineData("身分證字號：A123456789", false, "A123456789")]
    [InlineData("姓名: 王小明 電話: 0912-345-678", false, "王小明|0912-345-678")]
    [InlineData("02 2345 6789", false, "02 2345 6789")]
    [InlineData("wang@example.com.", false, "wang@example.com")]
    [InlineData("姓名：", false, "")]
    [InlineData("1 / 5", false, "")]
    [InlineData("依據本辦法第三條規定 案號1130012345 辦理", true, "案號1130012345")]
    public void OnlyWhatIdentifiesSomeoneIsLookedForElsewhere(string line, bool passage, string expected) =>
        Assert.Equal(expected.Split('|', System.StringSplitOptions.RemoveEmptyEntries), RedactionJob.TermsIn(line, passage));

    [Fact]
    public void PagesAreListedAsRanges() => Assert.Equal("1-3, 5, 7, 8", RedactionJob.PageList([7, 0, 1, 2, 4, 6, 1]));
}
