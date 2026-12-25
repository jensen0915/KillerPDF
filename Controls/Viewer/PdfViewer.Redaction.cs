using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using KillerPdf.Engine.Documents;
using KillerPDF.Services;

namespace KillerPDF.Controls
{
    // Fork (jensen0915/KillerPDF): the marks of the Permanently redact tool on the page. A drag marks an
    // area and a click on a mark takes it off. The marks only say what to remove; the redacted copy is
    // made by the window (Shell/Redaction.cs).
    public partial class PdfViewer
    {
        private static readonly Color RedactionOutline = Color.FromRgb(0xE0, 0x20, 0x20);

        // The option bar shown while the tool is active. Per pane, like the other tools' bars.
        internal Border? RedactionBar { get; set; }
        internal TextBlock? RedactionCount { get; set; }
        internal Button? RedactionApply { get; set; }
        internal Button? RedactionClear { get; set; }

        /// <summary>The document's marks, in page order.</summary>
        internal List<RedactionMark> RedactionMarks =>
            [.. _annotations.OrderBy(page => page.Key).SelectMany(page => page.Value.OfType<RedactionMark>())];

        /// <summary>Follows the marks. Runs on every repaint of a page's marks, so undo and page edits count too.</summary>
        internal void UpdateRedactionBar()
        {
            if (RedactionCount is null) return;
            List<RedactionMark> marks = RedactionMarks;
            RedactionCount.Text = marks.Count == 0 ? Loc("Str_Redact_Hint")
                : string.Format(Loc("Str_Redact_Count"), marks.Count, marks.Select(mark => mark.PageIndex).Distinct().Count());
            if (RedactionApply is not null) RedactionApply.IsEnabled = marks.Count > 0;
            if (RedactionClear is not null) RedactionClear.IsEnabled = marks.Count > 0;
        }

        private void BeginRedactionDrag(Point position)
        {
            ClearSelection();
            _isDrawing = true;
            _drawStart = position;
            var box = new Rectangle
            {
                Stroke = new SolidColorBrush(RedactionOutline), StrokeThickness = 1.5, StrokeDashArray = [4, 2],
                Fill = new SolidColorBrush(Color.FromArgb(80, 0, 0, 0)), Width = 0, Height = 0, IsHitTestVisible = false
            };
            Canvas.SetLeft(box, position.X);
            Canvas.SetTop(box, position.Y);
            _activeCanvas.Children.Add(box);
            _activePreview = box;
            _activeCanvas.CaptureMouse();
        }

        private void CommitRedactionDrag(int pageIndex, Rectangle box)
        {
            var drawn = new Rect(Canvas.GetLeft(box), Canvas.GetTop(box), box.Width, box.Height);
            (box.Parent as Panel)?.Children.Remove(box);
            if (RedactionPage(pageIndex) is not { } page) return;

            if (drawn.Width < 4 || drawn.Height < 4)
            {
                if (_annotations.TryGetValue(pageIndex, out var list)
                    && list.OfType<RedactionMark>().LastOrDefault(mark => MarkRect(mark, page).Contains(_drawStart)) is { } hit)
                {
                    PushPageSnapshotUndo(pageIndex);
                    // The snapshot holds copies, so the list keeps the original to remove.
                    list.Remove(hit);
                }
            }
            else
            {
                var (left, bottom, right, top) = PageCanvasGeometry.CanvasToPage(drawn,
                    page.Info.Width, page.Info.Height, page.Width, page.Height, page.Rotation);
                var area = new PdfContentBounds(left, bottom, right, top);
                // Shown as fitted, so the box on screen is exactly what will be removed.
                try { area = RedactionJob.Snap(area, new PdfPageContentReader(EnsureEngineDocumentSession().Document).Read(pageIndex)); }
                catch (Exception ex) when (ex is FormatException or InvalidOperationException or NotSupportedException) { }
                RedactionMark mark = RedactionJob.MarkAt(pageIndex, page.Info, area);
                if (!_annotations.TryGetValue(pageIndex, out var list)) _annotations[pageIndex] = list = [];
                list.Add(mark);
                // Not MarkDirty: a mark is never saved into the document, so it leaves nothing to save.
                PushUndo(new UndoEntry(UndoKind.Annotation, pageIndex, WasDirty: _isDirty, Annot: mark));
            }
            RenderAllAnnotations(pageIndex);
        }

        /// <summary>Adds marks found by the same-text search, as one undo step.</summary>
        internal void AddRedactionMarks(IReadOnlyCollection<RedactionMark> marks)
        {
            if (marks.Count == 0) return;
            foreach (int page in marks.Select(mark => mark.PageIndex).Distinct())
                if (!_annotations.ContainsKey(page)) _annotations[page] = [];
            PushPagesSnapshotUndo(marks.Select(mark => mark.PageIndex));
            foreach (RedactionMark mark in marks) _annotations[mark.PageIndex].Add(mark);
            RenderAnnotationsOnAllVisiblePages();
        }

        /// <summary>Takes every mark off, as one undo step.</summary>
        internal void ClearRedactionMarks()
        {
            List<RedactionMark> marks = RedactionMarks;
            if (marks.Count == 0) return;
            PushPagesSnapshotUndo(marks.Select(mark => mark.PageIndex));
            foreach (List<PageAnnotation> list in _annotations.Values) list.RemoveAll(item => item is RedactionMark);
            RenderAnnotationsOnAllVisiblePages();
        }

        private void RenderRedactionMark(RedactionMark mark)
        {
            if (RedactionPage(mark.PageIndex) is not { } page) return;
            Rect area = MarkRect(mark, page);
            if (area.IsEmpty) return;
            var box = new Rectangle
            {
                // See-through with a red edge: marked, not yet removed.
                Fill = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)),
                Stroke = new SolidColorBrush(RedactionOutline), StrokeThickness = 1.5,
                Width = area.Width, Height = area.Height, IsHitTestVisible = false
            };
            Canvas.SetLeft(box, area.X);
            Canvas.SetTop(box, area.Y);
            Panel.SetZIndex(box, 5);
            _activeCanvas.Children.Add(box);
        }

        private readonly record struct RedactionPageView(PdfPageInformation Info, double Width, double Height, int Rotation);

        private RedactionPageView? RedactionPage(int pageIndex)
        {
            if (_doc is null || !_renderDims.TryGetValue(pageIndex, out var dims) || dims.w <= 0 || dims.h <= 0) return null;
            PdfEngineDocumentSession session = EnsureEngineDocumentSession();
            return pageIndex >= 0 && pageIndex < session.PageCount
                ? new RedactionPageView(session.Pages[pageIndex], dims.w, dims.h, EffectiveRotation(pageIndex)) : null;
        }

        private static Rect MarkRect(RedactionMark mark, RedactionPageView page)
        {
            PdfContentBounds area = RedactionJob.RelativeTo(page.Info, mark);
            return area.Width <= 0 || area.Height <= 0 ? Rect.Empty   // cropped away
                : PageCanvasGeometry.PageToCanvas(area.Left, area.Bottom, area.Right, area.Top,
                    page.Info.Width, page.Info.Height, page.Width, page.Height, page.Rotation);
        }
    }
}
