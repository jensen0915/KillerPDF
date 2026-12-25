using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using KillerPdf.Engine.Authoring;
using KillerPdf.Engine.Documents;
using KillerPdf.Engine.Writing;

namespace KillerPDF.Services;

// Fork (jensen0915/KillerPDF): permanent redaction of one finished copy of the open document. The
// engine removes what lies under the marks and verifies its own output; this class adds what someone
// hiding an ID number needs around it: where else the same text appears, which pages have to become
// images, and whether a copy survives where no page shows it (a bookmark, an attachment, a script).
// It works on bytes and never touches the open document or the window.
internal sealed partial class RedactionJob
{
    /// <summary>Text under a mark that also appears elsewhere, with a mark ready for each place.</summary>
    internal sealed record SameText(string Text, IReadOnlyList<RedactionMark> Places);

    /// <summary>A redacted, verified document.</summary>
    internal sealed record Result(byte[] Document, IReadOnlyList<int> PagesWithUnreadImages);

    // A mark over more letters than this is a passage, not a name or a number, so only its numbers and
    // addresses are looked for elsewhere: its ordinary words would match all over the document.
    private const int PassageLetters = 60;
    private const int MaximumTerms = 100;
    // How far a box keeps from a ruled line, in points: the engine allows for the line's width twice over.
    private const double LineRoom = 1.25;

    private readonly PdfDocument _document;
    private readonly IReadOnlyList<PdfPageInformation> _pages;
    private readonly PdfPageContent?[] _content;

    /// <summary>Opens the copy and reads its text. Runs long on a big file, so call it off the UI thread.</summary>
    internal RedactionJob(byte[] source, CancellationToken cancellationToken = default)
    {
        // The private copy of placed text that lets KillerPDF edit it again repeats what the page shows.
        _document = PdfDocument.Open(EditableTextStore.RemovePrivateCopies(source));
        _pages = PdfPageInformation.Read(_document);
        _content = new PdfPageContent?[_pages.Count];
        var reader = new PdfPageContentReader(_document);
        for (int page = 0; page < _pages.Count; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { _content[page] = reader.Read(page, cancellationToken); }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or NotSupportedException)
            { _content[page] = null; }   // listed in UnsearchedPages
        }
    }

    /// <summary>Pages with nothing to search, such as a scan without OCR: the same text there goes unnoticed.</summary>
    internal IReadOnlyList<int> UnsearchedPages => [.. Enumerable.Range(0, _content.Length).Where(page =>
        _content[page] is not { } content || content.Letters.Count == 0 && content.Images.Count > 0)];

    /// <summary>The marks as the engine takes them, relative to each page's visible corner.</summary>
    internal IReadOnlyList<PdfRedactionRegion> Regions(IEnumerable<RedactionMark> marks) => [.. marks
        .Where(mark => mark.PageIndex >= 0 && mark.PageIndex < _pages.Count)
        .Select(mark => new PdfRedactionRegion(mark.PageIndex, RelativeTo(_pages[mark.PageIndex], mark)))
        .Where(region => region.Bounds.Width > 0 && region.Bounds.Height > 0)];

    /// <summary>The names, numbers and addresses under the regions that are worth looking for elsewhere.</summary>
    internal IReadOnlyList<string> Terms(IEnumerable<PdfRedactionRegion> regions)
    {
        var terms = new List<string>();
        foreach (PdfRedactionRegion region in regions)
        {
            if (_content[region.PageIndex] is not { } content) continue;
            List<string> lines = CoveredLines(content, region.Bounds);
            bool passage = lines.Sum(line => line.Count(c => !char.IsWhiteSpace(c))) > PassageLetters;
            terms.AddRange(lines.SelectMany(line => TermsIn(line, passage)));
        }
        return [.. terms.Distinct(StringComparer.OrdinalIgnoreCase).Take(MaximumTerms)];
    }

    /// <summary>Where the terms also appear outside the regions, in page text, form fields and comments.</summary>
    internal IReadOnlyList<SameText> FindElsewhere(IReadOnlyList<PdfRedactionRegion> regions,
        IEnumerable<string> terms, CancellationToken cancellationToken = default)
    {
        var result = new List<SameText>();
        foreach (string term in terms)
        {
            var options = new PdfRedactionSearchOptions { Kind = PdfRedactionSearchKind.ExactText, Query = term };
            var places = new List<RedactionMark>();
            foreach (PdfRedactionMatch match in PdfRedactionSearch.Find(_content, options, cancellationToken).Matches)
                foreach (PdfContentBounds area in match.Areas.Count > 0 ? match.Areas : [match.Bounds])
                    Add(match.PageIndex, Snap(area, _content[match.PageIndex]!));
            foreach (PdfRedactionMatch match in PdfRedactionSearch.FindInAnnotations(_document, options, cancellationToken).Matches)
                Add(match.PageIndex, match.Bounds);
            if (places.Count > 0) result.Add(new SameText(term, places));

            void Add(int page, PdfContentBounds area)
            {
                if (regions.Any(region => region.PageIndex == page && HoldsCenter(region.Bounds, area))) return;
                places.Add(MarkAt(page, _pages[page], area));
            }
        }
        return result;
    }

    /// <summary>Pages whose marked content cannot be taken out by itself: each becomes one image.</summary>
    internal IReadOnlyList<int> RasterPages(IReadOnlyList<PdfRedactionRegion> regions, CancellationToken cancellationToken = default) =>
        PdfContentRedaction.Analyze(_document, regions, cancellationToken).RasterPages;

    /// <summary>Removes everything under the regions. The engine reads its output back and throws
    /// <see cref="PdfRedactionVerificationException"/> rather than return a file that still shows any of it.</summary>
    internal Result Apply(IReadOnlyList<PdfRedactionRegion> regions, IReadOnlyCollection<int> rasterPages,
        CancellationToken cancellationToken = default)
    {
        PdfContentRedactionResult result = PdfContentRedaction.Apply(_document, regions, new PdfContentRedactionOptions
        {
            ApprovedRasterPages = rasterPages,
            AllowSignatureInvalidation = true,
            RemoveEncryption = true,
            FontResolver = InstalledPdfFontResolver.Instance
        }, cancellationToken);
        return new Result(result.Document.ToArray(), result.PagesWithUnreadImages);
    }

    /// <summary>Files embedded in the document. Their contents (a Word file, a scan) cannot be searched.</summary>
    internal static int AttachmentCount(byte[] document) => PdfAttachmentReader.Read(PdfDocument.Open(document)).Count;

    /// <summary>The terms a finished file still holds anywhere, on a page or out of sight.</summary>
    internal static IReadOnlyList<string> Surviving(byte[] document, IReadOnlyCollection<string> terms,
        CancellationToken cancellationToken = default)
    {
        if (terms.Count == 0) return [];
        PdfRedactionVerificationReport report = PdfContentRedaction.FindSurvivingText(document, terms, matchCase: false, cancellationToken);
        return [.. terms.Where(term => report.Findings.Any(finding =>
            finding.Message.Contains("'" + term + "'", StringComparison.OrdinalIgnoreCase)))];
    }

    /// <summary>Takes out what no page shows: bookmarks, attachments, comments, scripts and hidden layers.
    /// Form fields stay. The marked areas are verified again afterwards.</summary>
    internal static byte[] RemoveHiddenData(byte[] redacted, IReadOnlyList<PdfRedactionRegion> regions,
        IReadOnlyCollection<int> rasterPages, CancellationToken cancellationToken = default)
    {
        // Named destinations are often called after a heading; numbers replace the names and links follow.
        PdfDocument document = PdfNamedDestinationAnonymizer.Apply(PdfDocument.Open(redacted));
        byte[] cleaned = PdfOptimizer.CreatePlan(document, PdfOptimizationOptions.ForDocument(document) with
        {
            RepairHarmlessArtifacts = true,
            ReplaceDanglingReferences = true,
            RemoveMetadata = true,
            RemovePageThumbnails = true,
            RemoveBookmarks = true,
            RemoveAttachments = true,
            RemoveComments = true,
            RemoveXfaData = true,
            RemoveDocumentJavaScript = true,
            RemoveOpenAction = true,
            FlattenOptionalContent = true,
            PruneUnreachableObjects = true,
            AllowSignatureInvalidation = true
        }).Apply().Data.ToArray();
        PdfRedactionVerificationReport report = PdfContentRedaction.Verify(cleaned, regions, rasterPages,
            cancellationToken: cancellationToken);
        return report.Succeeded ? cleaned : throw new PdfRedactionVerificationException(report);
    }

    // ── Marks and letters ────────────────────────────────────────────────────────────────────

    /// <summary>A mark for an area given relative to the page's visible corner.</summary>
    internal static RedactionMark MarkAt(int pageIndex, PdfPageInformation page, PdfContentBounds area) => new()
    {
        PageIndex = pageIndex,
        Left = page.Left + area.Left, Bottom = page.Bottom + area.Bottom,
        Right = page.Left + area.Right, Top = page.Bottom + area.Top
    };

    /// <summary>The mark's area relative to the page's visible corner, cut to the part the page shows.</summary>
    internal static PdfContentBounds RelativeTo(PdfPageInformation page, RedactionMark mark) => new(
        Math.Clamp(mark.Left - page.Left, 0, page.Width), Math.Clamp(mark.Bottom - page.Bottom, 0, page.Height),
        Math.Clamp(mark.Right - page.Left, 0, page.Width), Math.Clamp(mark.Top - page.Bottom, 0, page.Height));

    /// <summary>
    /// Fits a drawn box to the letters it was meant for. The engine takes out every letter a box so much as
    /// touches, so a box drawn a little too tall would also take letters from the line above and leave a gap
    /// there; and a line it cuts, such as the edge of a table cell, turns the whole page into an image. Letters
    /// whose center is inside are kept whole and the edges pull back from the others and from ruled lines.
    /// </summary>
    /// <remarks>Over a picture the box never shrinks: a scan's text layer only roughly follows its pixels.</remarks>
    internal static PdfContentBounds Snap(PdfContentBounds box, PdfPageContent content) =>
        Snap(box, [.. content.Letters.Where(letter => !string.IsNullOrWhiteSpace(letter.Value)).Select(letter => letter.BoundingBox)],
            [.. content.Paths.SelectMany(RuledLines)], mayShrink: !content.Images.Any(image => Touches(image.BoundingBox, box)));

    internal static PdfContentBounds Snap(PdfContentBounds box, IReadOnlyList<PdfContentBounds> letters,
        IReadOnlyList<PdfContentBounds> lines, bool mayShrink)
    {
        PdfContentBounds[] inside = [.. letters.Where(letter => HoldsCenter(box, letter))];
        if (inside.Length == 0) return box;
        double left = Math.Min(box.Left, inside.Min(letter => letter.Left)), right = Math.Max(box.Right, inside.Max(letter => letter.Right));
        double bottom = Math.Min(box.Bottom, inside.Min(letter => letter.Bottom)), top = Math.Max(box.Top, inside.Max(letter => letter.Top));
        if (!mayShrink) return new PdfContentBounds(left, bottom, right, top);

        // An edge may move in as far as the letters' centers: the engine still takes each of them out whole.
        double firstX = inside.Min(CenterX), lastX = inside.Max(CenterX), firstY = inside.Min(CenterY), lastY = inside.Max(CenterY);
        foreach (PdfContentBounds other in letters.Where(letter => !HoldsCenter(box, letter)).Concat(lines))
        {
            if (!Touches(other, new PdfContentBounds(left, bottom, right, top))) continue;
            double fromLeft = other.Right < firstX ? other.Right - left : double.PositiveInfinity;
            double fromRight = other.Left > lastX ? right - other.Left : double.PositiveInfinity;
            double fromBottom = other.Top < firstY ? other.Top - bottom : double.PositiveInfinity;
            double fromTop = other.Bottom > lastY ? top - other.Bottom : double.PositiveInfinity;
            double least = Math.Min(Math.Min(fromLeft, fromRight), Math.Min(fromBottom, fromTop));
            if (double.IsPositiveInfinity(least)) continue;   // set on top of the marked letters: goes with them
            if (least == fromTop) top = other.Bottom;
            else if (least == fromBottom) bottom = other.Top;
            else if (least == fromRight) right = other.Left;
            else left = other.Right;
        }
        return new PdfContentBounds(left, bottom, right, top);
    }

    // The straight level and upright lines a path draws, with room for the width of a table rule.
    private static IEnumerable<PdfContentBounds> RuledLines(PdfExtractedPath path)
    {
        if (path.PaintOperator == "n") yield break;
        PdfPoint? start = null, last = null;
        foreach (PdfExtractedPathSegment segment in path.Segments)
        {
            IReadOnlyList<PdfPoint> points = segment.Points;
            if (segment.Operator == "re" && points.Count == 4)
                for (int corner = 0; corner < 4; corner++)
                { if (Line(points[corner], points[(corner + 1) % 4]) is { } side) yield return side; }
            else if (segment.Operator == "m" && points.Count == 1) start = points[0];
            else if (segment.Operator == "l" && points.Count == 1 && last is { } from) { if (Line(from, points[0]) is { } line) yield return line; }
            else if (segment.Operator == "h" && last is { } end && start is { } first && Line(end, first) is { } closing) yield return closing;
            last = segment.Operator == "h" ? start : points.Count > 0 ? points[^1] : last;
        }

        static PdfContentBounds? Line(PdfPoint from, PdfPoint to) =>
            Math.Abs(from.X - to.X) > 0.01 && Math.Abs(from.Y - to.Y) > 0.01 ? null
                : new PdfContentBounds(Math.Min(from.X, to.X) - LineRoom, Math.Min(from.Y, to.Y) - LineRoom,
                    Math.Max(from.X, to.X) + LineRoom, Math.Max(from.Y, to.Y) + LineRoom);
    }

    private static double CenterX(PdfContentBounds letter) => (letter.Left + letter.Right) / 2;
    private static double CenterY(PdfContentBounds letter) => (letter.Bottom + letter.Top) / 2;

    private static bool HoldsCenter(PdfContentBounds area, PdfContentBounds letter) =>
        CenterX(letter) >= area.Left && CenterX(letter) <= area.Right && CenterY(letter) >= area.Bottom && CenterY(letter) <= area.Top;

    private static bool Touches(PdfContentBounds a, PdfContentBounds b) =>
        a.Right > b.Left && a.Left < b.Right && a.Top > b.Bottom && a.Bottom < b.Top;

    // ── Text worth looking for ───────────────────────────────────────────────────────────────

    // The covered letters, one string per line of the page, words separated by a space.
    private static List<string> CoveredLines(PdfPageContent content, PdfContentBounds area)
    {
        var lines = new List<string>();
        PdfContentBounds last = default;
        foreach (PdfExtractedWord word in content.Words)
        {
            PdfExtractedLetter[] covered = [.. word.Letters.Where(letter => HoldsCenter(area, letter.BoundingBox))];
            if (covered.Length == 0) continue;
            string text = string.Concat(covered.Select(letter => letter.Value));
            PdfContentBounds bounds = covered[0].BoundingBox;
            if (lines.Count > 0 && CenterY(bounds) >= last.Bottom && CenterY(bounds) <= last.Top) lines[^1] += " " + text;
            else lines.Add(text);
            last = bounds;
        }
        return lines;
    }

    /// <summary>
    /// Splits a covered line into the parts that identify someone. A part that ends in a colon is the
    /// form's own label. When no part stands on its own, as in a spaced phone number, the line does.
    /// </summary>
    internal static IReadOnlyList<string> TermsIn(string line, bool passage)
    {
        string[] parts = [.. LinePart().Matches(line).Where(match => !match.Groups["label"].Success)
            .Select(match => match.Groups["text"].Value.Trim('.', '。', '-', '_', '/', '*'))
            .Where(part => Identifies(part, passage))];
        if (parts.Length > 0) return parts;
        string whole = line.Trim();
        return LinePart().Matches(whole).All(match => !match.Groups["label"].Success) && Identifies(whole, passage) ? [whole] : [];
    }

    [GeneratedRegex(@"(?<text>[^\s:：,，、;；()（）\[\]【】「」]+)(?<label>\s*[:：])?")]
    private static partial Regex LinePart();

    private static bool Identifies(string text, bool passage)
    {
        if (text.Count(char.IsDigit) >= 5 || text.Contains('@')) return true;
        return !passage && (text.Count(c => c >= 0x2E80) >= 2 || text.Count(char.IsAsciiLetter) >= 4);
    }

    /// <summary>Page numbers as people write them, "1-3, 5".</summary>
    internal static string PageList(IEnumerable<int> pageIndexes)
    {
        int[] pages = [.. pageIndexes.Distinct().Order().Select(page => page + 1)];
        var parts = new List<string>();
        for (int i = 0; i < pages.Length;)
        {
            int end = i;
            while (end + 1 < pages.Length && pages[end + 1] == pages[end] + 1) end++;
            parts.Add(end == i ? $"{pages[i]}" : end == i + 1 ? $"{pages[i]}, {pages[end]}" : $"{pages[i]}-{pages[end]}");
            i = end + 1;
        }
        return string.Join(", ", parts);
    }
}
