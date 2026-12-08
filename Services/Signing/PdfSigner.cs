using System;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using System.Linq;
using KillerPdf.Engine.Documents;
using KillerPdf.Engine.Fonts;
using KillerPdf.Engine.Signing;

namespace KillerPDF.Services.Signing
{
    /// <summary>Creates detached-CMS approval signatures through The KillerPDF.Engine.</summary>
    internal sealed class PdfSigner
    {
        public sealed record SignInfo(string Reason, string Location, string Contact,
            VisibleSignatureInfo? VisibleAppearance = null);

        /// <summary>A visible signature. <paramref name="PreferredFontFamily"/> is the face the
        /// text is drawn in when it needs more than Latin-1 - normally the default text font.</summary>
        public sealed record VisibleSignatureInfo(
            int PageIndex, double Left, double Bottom, double Width, double Height,
            double FontSize, string Text, string? PreferredFontFamily = null);

        /// <summary>True when the text has a character outside Latin-1, the only characters the
        /// engine's standard Helvetica can draw; Chinese used to come out as question marks.</summary>
        internal static bool NeedsEmbeddedFont(string text) =>
            text.Any(character => character > byte.MaxValue);

        /// <summary>The installed family the text is embedded in: the preferred family when it covers
        /// the text, otherwise the script's own chain (新細明體 or 微軟正黑體 for Chinese).</summary>
        internal static string AppearanceFamily(string text, string? preferredFamily) =>
            FontCoverage.PickFamily(
                string.IsNullOrWhiteSpace(preferredFamily) ? "Segoe UI" : preferredFamily, text);

        private static TrueTypeFont? AppearanceFont(string text, string? preferredFamily)
        {
            if (!NeedsEmbeddedFont(text)) return null;
            string family = AppearanceFamily(text, preferredFamily);
            byte[] bytes = InstalledFontCatalog.RegularFaceBytes(family)
                ?? throw new InvalidOperationException(
                    $"The font {family} is not installed, so the signature text cannot be drawn.");
            return TrueTypeFont.Load(bytes);
        }

        // Keep signing behind the injected service instance used by the application and tests.
#pragma warning disable CA1822
        public void Sign(string inputPath, string outputPath, X509Certificate2 cert, SignInfo info)
#pragma warning restore CA1822
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
            ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
            ArgumentNullException.ThrowIfNull(cert);
            ArgumentNullException.ThrowIfNull(info);

            if (!cert.HasPrivateKey)
                throw new InvalidOperationException(
                    "The selected certificate has no private key, so it cannot sign.");

            PdfDocument document = PdfDocument.Open(File.ReadAllBytes(inputPath));
            var cmsSigner = new KillerCmsSigner(cert);
            var options = new PdfSignatureOptions
            {
                SignerName = cmsSigner.CertificateName,
                Reason = NullIfWhiteSpace(info.Reason),
                Location = NullIfWhiteSpace(info.Location),
                ContactInformation = NullIfWhiteSpace(info.Contact),
                SignerCertificate = cert.RawDataMemory,
                PageIndex = info.VisibleAppearance?.PageIndex ?? 0,
                VisibleAppearance = info.VisibleAppearance is { } appearance
                    ? new PdfSignatureAppearance
                    {
                        Left = appearance.Left,
                        Bottom = appearance.Bottom,
                        Width = appearance.Width,
                        Height = appearance.Height,
                        FontSize = appearance.FontSize,
                        Text = appearance.Text,
                        Font = AppearanceFont(appearance.Text, appearance.PreferredFontFamily)
                    }
                    : null,
            };

            byte[] signed = PdfDetachedSignatureWriter.Sign(
                document,
                cmsSigner.CreateDetachedCms,
                options);
            File.WriteAllBytes(outputPath, signed);
        }

        private static string? NullIfWhiteSpace(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
