using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using KillerPDF.Services;
using KillerPdf.Engine.Documents;

namespace KillerPDF
{
    // Fork (jensen0915/KillerPDF): permanent redaction. Marks go on the page with the Permanently redact
    // tool (Controls/Viewer/PdfViewer.Redaction.cs); applying them writes a new file with the marked text
    // and pictures taken out and leaves the open document and its file alone. Nothing is written until the
    // engine has read the result back and found nothing left under the marks.
    public partial class MainWindow
    {
        private bool _redacting;

        // ── The tool's option bar ────────────────────────────────────────────────────────────

        private void ShowRedactionBar()
        {
            if (_doc is null || PagePreviewPanel.Parent is not Grid area) return;
            HideRedactionBar();
            var viewer = ActiveViewer;

            _annotBarDragInners.Clear();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 2, 8, 2), Background = Brushes.Transparent };
            var grip = MakeBarGrip();
            row.Children.Add(grip);
            var count = new TextBlock
            {
                FontFamily = UiKit.UiFont, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0)
            };
            count.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            row.Children.Add(count);
            Button Command(string key, bool accent, Action action)
            {
                var button = UiKit.Make(Loc(key), accent);
                button.Padding = new Thickness(10, 4, 10, 4);
                button.Margin = new Thickness(0, 0, 5, 0);
                button.Click += (_, _) => action();
                AutomationProperties.SetName(button, Loc(key));
                row.Children.Add(button);
                return button;
            }
            viewer.RedactionClear = Command("Str_Redact_Clear", accent: false, viewer.ClearRedactionMarks);
            viewer.RedactionApply = Command("Str_Redact_Apply", accent: true, ApplyRedaction);
            viewer.RedactionCount = count;

            var bar = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Effect = AnnotBarShadow(), Child = BuildBarHost(row)
            };
            bar.SetResourceReference(Border.BackgroundProperty, "AnnotationBarBrush");
            bar.SetResourceReference(Border.CornerRadiusProperty, "AnnotationBarCornerRadius");
            bar.SetResourceReference(Border.BorderBrushProperty, "AnnotationBarBorderBrush");
            bar.SetResourceReference(Border.BorderThicknessProperty, "BarEdgeThickness");
            bar.SetResourceReference(Border.PaddingProperty, "BarPadding");
            viewer.RedactionBar = bar;
            Panel.SetZIndex(bar, 100);
            area.Children.Add(bar);
            PlaceAnnotationBar(bar, grip);
            _annotBarTool = EditTool.Redact;
            _annotBarMinimized = false;
            viewer.UpdateRedactionBar();
        }

        private void HideRedactionBar()
        {
            var viewer = ActiveViewer;
            if (viewer.RedactionBar is not { } bar) return;
            (bar.Parent as Panel)?.Children.Remove(bar);
            viewer.RedactionBar = null;
            viewer.RedactionCount = null;
            viewer.RedactionApply = viewer.RedactionClear = null;
            if (_annotBarTool == EditTool.Redact) _annotBarTool = null;
        }

        // ── Making the redacted copy ─────────────────────────────────────────────────────────

        private async void ApplyRedaction()
        {
            // The busy cover stops the mouse but not the keyboard, so a second start is turned away here.
            if (_redacting || _doc is null || _currentFile is null) return;
            _redacting = true;
            Border? busy = null;
            CancellationToken cancel = BeginCancellableOp(Loc("Str_Lbl_Redact"));
            void EndBusy() { if (busy is not null) { HideBusyOverlay(busy); busy = null; } }
            try
            {
                CommitActiveTextBox();
                var viewer = ActiveViewer;
                List<RedactionMark> marks = viewer.RedactionMarks;
                if (marks.Count == 0) { SetStatus(Loc("Str_Redact_Hint")); return; }
                string? original = _originalFile;
                bool wasProtected = _openedFromProtected;

                busy = ShowBusyOverlay(Loc("Str_Redact_Checking"));
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                bool signed = PdfEngineIntegration.HasSignedSignatures(_currentFile);
                byte[] source = RedactionSource();
                var (job, regions, terms, elsewhere) = await Task.Run(() =>
                {
                    var opened = new RedactionJob(source, cancel);
                    var areas = opened.Regions(marks);
                    var covered = opened.Terms(areas);
                    return (opened, areas, covered, opened.FindElsewhere(areas, covered, cancel));
                }, cancel);
                EndBusy();

                if (elsewhere.Count > 0)
                {
                    var dialog = new SameTextDialog(this, elsewhere);
                    dialog.ShowDialog();
                    if (!dialog.Confirmed) return;
                    var chosen = dialog.Chosen;
                    viewer.AddRedactionMarks([.. chosen.SelectMany(item => item.Places)]);
                    marks = viewer.RedactionMarks;
                    regions = job.Regions(marks);
                    // What the user leaves showing elsewhere on purpose is not a leftover.
                    terms = [.. terms.Except(elsewhere.Except(chosen).Select(item => item.Text))];
                }

                busy = ShowBusyOverlay(Loc("Str_Redact_Checking"));
                IReadOnlyList<int> rasterPages = await Task.Run(() => job.RasterPages(regions, cancel), cancel);
                EndBusy();

                var notes = new List<string>
                {
                    string.Format(Loc("Str_Redact_Confirm"), regions.Count, RedactionJob.PageList(regions.Select(region => region.PageIndex))),
                    Loc("Str_Redact_ConfirmCopy")
                };
                if (rasterPages.Count > 0) notes.Add(string.Format(Loc("Str_Redact_ConfirmRaster"), RedactionJob.PageList(rasterPages)));
                if (job.UnsearchedPages.Count > 0) notes.Add(string.Format(Loc("Str_Redact_ConfirmUnsearched"), RedactionJob.PageList(job.UnsearchedPages)));
                if (signed) notes.Add(Loc("Str_Redact_ConfirmSigned"));
                if (wasProtected) notes.Add(Loc("Str_Redact_ConfirmPassword"));
                if (KillerDialog.ShowChoices(this, string.Join("\n\n", notes),
                        [Loc("Str_Redact_ChoosePath"), Loc("Str_Btn_Cancel")], 0, Loc("Str_Lbl_Redact")) != 0) return;
                if (AskRedactedPath(original) is not { } destination) return;

                busy = ShowBusyOverlay(Loc("Str_Redact_Working"));
                RedactionJob.Result result = await Task.Run(() => job.Apply(regions, rasterPages, cancel), cancel);
                byte[] redacted = result.Document;
                var (surviving, attachments) = await Task.Run(() =>
                    (RedactionJob.Surviving(redacted, terms, cancel), RedactionJob.AttachmentCount(redacted)), cancel);
                EndBusy();

                if (result.PagesWithUnreadImages.Count > 0 && KillerDialog.ShowChoices(this,
                        string.Format(Loc("Str_Redact_Unread"), RedactionJob.PageList(result.PagesWithUnreadImages)),
                        [Loc("Str_Redact_SaveAnyway"), Loc("Str_Btn_Cancel")], 1, Loc("Str_Lbl_Redact")) != 0) return;
                if (surviving.Count > 0 || attachments > 0)
                {
                    var hidden = new List<string>();
                    if (surviving.Count > 0) hidden.Add(string.Format(Loc("Str_Redact_Hidden"), string.Join(", ", surviving)));
                    if (attachments > 0) hidden.Add(string.Format(Loc("Str_Redact_HiddenFiles"), attachments));
                    hidden.Add(Loc("Str_Redact_HiddenAsk"));
                    int choice = KillerDialog.ShowChoices(this, string.Join("\n\n", hidden),
                        [Loc("Str_Redact_RemoveHidden"), Loc("Str_Redact_SaveAnyway"), Loc("Str_Btn_Cancel")], 0, Loc("Str_Lbl_Redact"));
                    if (choice is not (0 or 1)) return;
                    if (choice == 0)
                    {
                        busy = ShowBusyOverlay(Loc("Str_Redact_Working"));
                        redacted = await Task.Run(() => RedactionJob.RemoveHiddenData(redacted, regions, rasterPages, cancel), cancel);
                        surviving = await Task.Run(() => RedactionJob.Surviving(redacted, terms, cancel), cancel);
                        EndBusy();
                        if (surviving.Count > 0 && KillerDialog.ShowChoices(this,
                                string.Format(Loc("Str_Redact_Hidden"), string.Join(", ", surviving)),
                                [Loc("Str_Redact_SaveAnyway"), Loc("Str_Btn_Cancel")], 1, Loc("Str_Lbl_Redact")) != 0) return;
                    }
                }

                string finished = App.MakeTempFile("redacted");
                File.WriteAllBytes(finished, redacted);
                PdfEngineIntegration.ReplaceFileAtomically(finished, destination);
                viewer.ClearRedactionMarks();
                SetTool(EditTool.Select);
                string name = Path.GetFileName(destination);
                SetStatus(string.Format(Loc("Str_Redact_Saved"), name));
                if (KillerDialog.ShowChoices(this,
                        string.Format(Loc("Str_Redact_Done"), regions.Count, name) + "\n\n" + Loc("Str_Redact_DoneNote"),
                        [Loc("Str_Redact_Open"), Loc("Str_Redact_Close")], 0, Loc("Str_Lbl_Redact")) == 0)
                    OpenFromExternal(destination);
            }
            catch (OperationCanceledException) { SetStatus(Loc("Str_St_Canceled")); }
            catch (Exception ex)
            {
                EndBusy();
                KillerDialog.Show(this, Loc("Str_Redact_Failed") + "\n\n"
                    + (ex is PdfRedactionVerificationException ? Loc("Str_Redact_VerifyFailed") : ex.Message),
                    Loc("Str_Lbl_Redact"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                EndBusy();
                EndCancellableOp();
                _redacting = false;
            }
        }

        // The document as a save would write it, unsaved edits and form values included, as bytes. Edits go
        // in as plain page content: no copy for editing them again and no text description beside them.
        private byte[] RedactionSource()
        {
            string path = App.MakeTempFile("redactsource");
            try
            {
                _doc!.Save(path);
                PdfEngineIntegration.RepairHarmlessSaveArtifacts(path);
                PdfEngineIntegration.ClearInvalidatedSignatures(path);
                if (_annotations.Values.Any(list => list.Any(item => item is not RedactionMark)) || HasActiveStamps)
                    PdfEngineBurn.Burn(path, _annotations, _renderDims, _docStampSpec, null, _pageRotations, forRasterization: true);
                PdfEngineIntegration.StripLinkAppearances(path);
                WriteFormValuesToDocument(path);
                PdfEngineIntegration.ApplyPageRotations(path, SnapshotPageRotations());
                return File.ReadAllBytes(path);
            }
            finally
            {
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private string? AskRedactedPath(string? original)
        {
            var dialog = new Controls.FileDialog(Controls.FileDialogMode.Save)
            {
                Filter = Loc("Str_Filter_Pdf") + "|*.pdf", Title = Loc("Str_Redact_SaveTitle"),
                CheckFileExists = false, CheckPathExists = true, RequireFilterExtension = true
            };
            if (!string.IsNullOrWhiteSpace(original))
            {
                dialog.FileName = Path.GetFileNameWithoutExtension(original) + Loc("Str_Redact_Suffix") + ".pdf";
                if (Path.GetDirectoryName(original) is { Length: > 0 } folder && Directory.Exists(folder)) dialog.InitialDirectory = folder;
            }
            if (dialog.ShowDialog(this) != true) return null;
            if (string.IsNullOrWhiteSpace(original) || !string.Equals(Path.GetFullPath(dialog.FileName),
                    Path.GetFullPath(original), StringComparison.OrdinalIgnoreCase)) return dialog.FileName;
            KillerDialog.Show(this, Loc("Str_ExportNeedsNewPath"), Loc("Str_Lbl_Redact"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        /// <summary>
        /// Asks before a save, print or export that would send the document on with its marked content still in
        /// it: someone who drew the boxes may take them for the redaction itself. True to go on as asked.
        /// </summary>
        private bool ConfirmPendingRedaction()
        {
            int marks = ActiveViewer.RedactionMarks.Count;
            if (marks == 0) return true;
            int choice = KillerDialog.ShowChoices(this, string.Format(Loc("Str_Redact_Pending"), marks),
                [Loc("Str_Redact_Apply"), Loc("Str_Redact_PendingGoOn"), Loc("Str_Btn_Cancel")], 0, Loc("Str_Lbl_Redact"));
            if (choice == 0) ApplyRedaction();
            return choice == 1;
        }
    }
}
