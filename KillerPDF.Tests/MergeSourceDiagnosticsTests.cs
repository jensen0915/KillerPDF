using System.IO;
using KillerPdf.Engine.Authoring;
using KillerPdf.Engine.Documents;
using KillerPdf.Engine.Editing;
using KillerPdf.Engine.Objects;
using KillerPDF.Services;
using Xunit;

namespace KillerPDF.Tests;

public sealed class MergeSourceDiagnosticsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "killerpdf-merge-diagnostics-" + Guid.NewGuid().ToString("N"));

    // #495: merging an untagged PDF into an open tagged one stopped with "Untagged content cannot be
    // imported". The tagged pages keep their structure and the merged pages come in untagged.
    [Fact]
    public void InsertDocuments_MergesUntaggedPagesIntoATaggedDocument()
    {
        static PdfContentStreamBuilder TaggedPage() => new PdfContentStreamBuilder()
            .BeginMarkedContent(PdfStructureType.Figure, 0)
            .Rectangle(10, 10, 20, 20).Fill()
            .EndMarkedContent();
        string target = Write("tagged.pdf", new PdfDocumentBuilder()
            .SetMetadata(new PdfDocumentMetadata { Title = "Tagged merge target", Language = "en-US" })
            .EnablePdfUa2Conformance()
            .AddPage(100, 100, TaggedPage())
            .AddStructureContainer(PdfStructureType.Document)
            .AddStructureElement(PdfStructureType.Figure, 0, 0, 1, alternateDescription: "Square")
            .Build());
        string untagged = Write("untagged.pdf", new PdfDocumentBuilder().AddBlankPage().AddBlankPage().Build());

        // The command-line merge opens the first file as the target the same way.
        PdfDocument cliMerged = PdfDocument.Open(PdfEngineIntegration.MergeFiles([target, untagged]));
        Assert.Equal(3, new PdfIncrementalPageEditor(cliMerged).PageCount);

        PdfEngineIntegration.InsertDocuments(target,
            [new PdfEngineIntegration.ImportedDocument(untagged, [0, 0])], int.MaxValue);

        PdfDocument merged = PdfDocument.Open(File.ReadAllBytes(target));
        Assert.Equal(3, new PdfIncrementalPageEditor(merged).PageCount);
        PdfDictionary catalog = Assert.IsType<PdfDictionary>(
            merged.Resolve(Assert.IsType<PdfIndirectReference>(merged.Trailer[new PdfName("Root"u8)])));
        Assert.True(catalog.ContainsKey(new PdfName("StructTreeRoot"u8)));
    }

    private string Write(string name, byte[] bytes)
    {
        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
