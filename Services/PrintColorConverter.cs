using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KillerPDF.Services;

internal static class PrintColorConverter
{
    /// <summary>
    /// Builds the opaque page bitmap a print job carries from rendered 32-bit pixels, which it may
    /// change. A Bgra32 page became a transparent PNG in the job, which a print support app crashed
    /// on while Windows showed the job as printed (#557). The fallback renderer leaves bare paper
    /// transparent, so anything see-through is blended onto white rather than printed black.
    /// </summary>
    internal static BitmapSource CreatePageBitmap(byte[] pixels, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        for (int index = 0; index + 3 < pixels.Length; index += 4)
        {
            int alpha = pixels[index + 3];
            if (alpha == 255) continue;
            int paper = 255 * (255 - alpha);
            pixels[index] = (byte)((pixels[index] * alpha + paper + 127) / 255);
            pixels[index + 1] = (byte)((pixels[index + 1] * alpha + paper + 127) / 255);
            pixels[index + 2] = (byte)((pixels[index + 2] * alpha + paper + 127) / 255);
            pixels[index + 3] = 255;
        }
        BitmapSource page = BitmapSource.Create(
            width, height, 96, 96, PixelFormats.Bgr32, null, pixels, checked(width * 4));
        page.Freeze();
        return page;
    }

    internal static BitmapSource CreateGrayscaleBitmap(BitmapSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int stride = checked(bgra.PixelWidth * 4);
        byte[] pixels = new byte[checked(stride * bgra.PixelHeight)];
        bgra.CopyPixels(pixels, stride, 0);
        for (int index = 0; index < pixels.Length; index += 4)
        {
            byte gray = (byte)((pixels[index + 2] * 77
                + pixels[index + 1] * 150 + pixels[index] * 29 + 128) >> 8);
            pixels[index] = gray;
            pixels[index + 1] = gray;
            pixels[index + 2] = gray;
        }

        // An opaque print page stays opaque, so the job carries no alpha channel (#557).
        BitmapSource result = BitmapSource.Create(
            bgra.PixelWidth, bgra.PixelHeight, bgra.DpiX, bgra.DpiY,
            source.Format == PixelFormats.Bgr32 ? PixelFormats.Bgr32 : PixelFormats.Bgra32, null, pixels, stride);
        result.Freeze();
        return result;
    }
}
