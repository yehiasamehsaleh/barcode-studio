using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BarcodeStudio.Core;

namespace BarcodeStudio.App;

/// <summary>Converts between Windows images and the plain pixels the core library uses.</summary>
internal static class ImageFiles
{
    /// <summary>Protects against small files that unpack to an enormous picture.</summary>
    internal const long LargestPixelCount = 80_000_000;

    public static BitmapSource Load(Stream stream)
    {
        // The size is known before the pixels are unpacked.
        BitmapFrame frame = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        if ((long)frame.PixelWidth * frame.PixelHeight > LargestPixelCount)
        {
            throw new NotSupportedException($"The image is too large. The limit is {LargestPixelCount / 1_000_000} megapixels.");
        }
        return ToBitmap(ToPixels(frame));
    }

    /// <summary>Transparent parts become white, because black codes are often drawn on a transparent background.</summary>
    public static PixelImage ToPixels(BitmapSource source)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int width = converted.PixelWidth, height = converted.PixelHeight;
        byte[] bgra = new byte[4 * width * height];
        converted.CopyPixels(bgra, 4 * width, 0);

        // Some programs put images on the clipboard with every pixel marked as fully transparent.
        bool ignoreAlpha = true;
        for (int i = 3; i < bgra.Length && ignoreAlpha; i += 4)
        {
            ignoreAlpha = bgra[i] == 0;
        }

        byte[] rgb = new byte[3 * width * height];
        for (int i = 0, o = 0; i < bgra.Length; i += 4, o += 3)
        {
            int alpha = ignoreAlpha ? 255 : bgra[i + 3];
            for (int channel = 0; channel < 3; channel++)
            {
                rgb[o + channel] = (byte)(((bgra[i + 2 - channel] * alpha) + (255 * (255 - alpha)) + 127) / 255);
            }
        }
        return new PixelImage(width, height, rgb);
    }

    public static BitmapSource ToBitmap(PixelImage image)
    {
        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Rgb24, null, image.ToRgbBytes(), 3 * image.Width);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Draws a code with its text line. Bars stay exact, because every module is a whole number of pixels.</summary>
    public static BitmapSource Draw(GeneratedCode code, int scale)
    {
        BitmapSource plain = ToBitmap(code.ToImage(scale));
        if (!code.IsBarcode)
        {
            return plain;
        }
        var visual = new DrawingVisual();
        using (DrawingContext context = visual.RenderOpen())
        {
            context.DrawImage(plain, new System.Windows.Rect(0, 0, plain.PixelWidth, plain.PixelHeight));
            var text = new FormattedText(code.Text, System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                new Typeface("Consolas"), 10 * scale, Brushes.Black, 1.0);
            double fit = Math.Min(1, (plain.PixelWidth - (4.0 * scale)) / text.WidthIncludingTrailingWhitespace);
            text.SetFontSize(10 * scale * fit);
            context.DrawText(text, new System.Windows.Point((plain.PixelWidth - text.WidthIncludingTrailingWhitespace) / 2, (GeneratedCode.BarHeight + 3) * scale));
        }
        var target = new RenderTargetBitmap(plain.PixelWidth, plain.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    public static void SavePng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var memory = new MemoryStream();
        encoder.Save(memory);
        File.WriteAllBytes(path, memory.ToArray());
    }
}
