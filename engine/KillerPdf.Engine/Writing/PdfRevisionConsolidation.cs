using KillerPdf.Engine.Documents;
using KillerPdf.Engine.Objects;

namespace KillerPdf.Engine.Writing;

/// <summary>
/// Folds an edited document's revisions into one, so content a destructive edit removed (a deleted
/// page, a removed link or comment) is not left behind in an earlier revision of the file.
/// </summary>
/// <remarks>
/// An incremental update keeps every earlier revision, and anyone can recover one by cutting the file at
/// an earlier %%EOF. A full rewrite drops objects nothing references any more. A signed document, or one
/// with Reader usage rights, keeps its incremental form, because the rewrite would invalidate them.
/// </remarks>
public static class PdfRevisionConsolidation
{
    private static readonly PdfName RootName = new("Root"u8);
    private static readonly PdfName PermsName = new("Perms"u8);

    /// <summary>
    /// Returns a single-revision rewrite of <paramref name="data"/> without unreachable objects, or
    /// <paramref name="data"/> itself when the document is signed or cannot be rewritten.
    /// </summary>
    public static byte[] Consolidate(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            PdfDocument document = PdfDocument.Open(data);
            // The writer refuses signed files on its own, but not a catalog /Perms entry such as
            // Reader usage rights, which a rewrite would end the same way.
            if (HasPermissions(document)) return data;
            return PdfDocumentWriter.Write(document,
                new PdfDocumentWriteOptions { PruneUnreachableObjects = true });
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException
            or NotSupportedException)
        {
            // Signed files and graphs the writer cannot rewrite (some damaged or encrypted files) keep the
            // incremental save, which still makes the edit itself.
            return data;
        }
    }

    private static bool HasPermissions(PdfDocument document)
    {
        if (!document.CrossReferences.TryGetTrailerValue(RootName, out PdfObject root)
            || root is not PdfIndirectReference rootReference
            || document.Resolve(rootReference) is not PdfDictionary catalog
            || !catalog.TryGetValue(PermsName, out PdfObject? permissions))
            return false;
        if (permissions is PdfIndirectReference reference) permissions = document.Resolve(reference);
        return permissions is PdfDictionary { Count: > 0 };
    }
}
