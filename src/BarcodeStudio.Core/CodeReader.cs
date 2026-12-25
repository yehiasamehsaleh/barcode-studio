using ZXing;
using ZXing.Common;

namespace BarcodeStudio.Core;

/// <summary>One code in an image. <see cref="Text"/> is null when the code was found but could not be read.</summary>
public sealed record FoundCode(CodeKind? Kind, string? Text, Box Box, bool UsedModel);

/// <summary>
/// Reads codes in two steps. The whole image is searched first. Then every place the model points
/// to that is still unread is cut out, enlarged and turned, and tried again.
/// </summary>
public sealed class CodeReader(CodeDetector? detector)
{
    private const int LargestSearchSize = 2400;
    private const int SmallImageSize = 1000;
    private const int SmallestCropSize = 400;
    private const int LargestCropSize = 1000;

    // Reading a tilted barcode needs a line that crosses all bars, so several angles are tried.
    private static readonly double[] BarcodeAngles = [0, 90, 45, 135, 22.5, 67.5, 112.5, 157.5];
    private static readonly double[] QrAngles = [0, 45];

    public IReadOnlyList<FoundCode> Read(PixelImage image, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        List<FoundCode> found = SearchWholeImage(image);
        if (detector is null)
        {
            return found;
        }

        foreach (Detection place in detector.Detect(image))
        {
            cancellation.ThrowIfCancellationRequested();
            int known = found.FindIndex(code => place.Box.Contains((code.Box.Left + code.Box.Right) / 2, (code.Box.Top + code.Box.Bottom) / 2));
            if (known >= 0)
            {
                // The model outlines the whole code, while the first search only knows a few points of it.
                if (!found[known].UsedModel)
                {
                    found[known] = found[known] with { Box = place.Box };
                }
                continue;
            }
            Result? result = ReadPlace(image, place, cancellation);
            found.Add(new FoundCode(result is null ? null : CodeKinds.FromFormat(result.BarcodeFormat), result?.Text, place.Box, true));
        }
        return found;
    }

    private static List<FoundCode> SearchWholeImage(PixelImage image)
    {
        int longest = Math.Max(image.Width, image.Height);
        List<FoundCode> found = SearchAtScale(image, Math.Min(1, (double)LargestSearchSize / longest));
        if (longest < SmallImageSize)
        {
            // Small codes are often readable only after enlarging. Codes that are already known are not added again.
            foreach (FoundCode code in SearchAtScale(image, 2))
            {
                if (!found.Any(known => known.Text == code.Text && known.Kind == code.Kind && Overlap(known.Box, code.Box)))
                {
                    found.Add(code);
                }
            }
        }
        return found;
    }

    private static bool Overlap(Box a, Box b) => a.Left <= b.Right && b.Left <= a.Right && a.Top <= b.Bottom && b.Top <= a.Bottom;

    private static List<FoundCode> SearchAtScale(PixelImage image, double scale)
    {
        PixelImage searched = scale == 1 ? image : Scale(image, scale);
        Result[] results = Reader(CodeKinds.AllFormats, global: false).DecodeMultiple(Source(searched)) ?? [];
        return [.. results.Select(result => new FoundCode(CodeKinds.FromFormat(result.BarcodeFormat), result.Text, Around(result.ResultPoints, scale, image), false))];
    }

    private static Box Around(ResultPoint[] points, double scale, PixelImage image)
    {
        ResultPoint[] known = [.. points.Where(point => point is not null)];
        if (known.Length == 0)
        {
            return new Box(0, 0, image.Width, image.Height);
        }
        var box = new Box(known.Min(p => p.X) / scale, known.Min(p => p.Y) / scale, known.Max(p => p.X) / scale, known.Max(p => p.Y) / scale);
        return box.Grow(Math.Max(box.Width, box.Height) * 0.1);
    }

    private static Result? ReadPlace(PixelImage image, Detection place, CancellationToken cancellation)
    {
        double longest = Math.Max(place.Box.Width, place.Box.Height);
        PixelImage crop = image.Crop(place.Box.Grow((longest * 0.12) + 4));
        double size = Math.Max(crop.Width, crop.Height);
        double scale = Math.Clamp(size, SmallestCropSize, LargestCropSize) / size;
        if (Math.Abs(scale - 1) > 0.01)
        {
            crop = Scale(crop, scale);
        }
        IList<BarcodeFormat> formats = place.IsQr ? [BarcodeFormat.QR_CODE] : CodeKinds.BarcodeFormats;
        foreach (double angle in place.IsQr ? QrAngles : BarcodeAngles)
        {
            cancellation.ThrowIfCancellationRequested();
            LuminanceSource source = Source(angle == 0 ? crop : crop.Rotate(angle));
            Result? result = Reader(formats, global: false).Decode(source) ?? Reader(formats, global: true).Decode(source);
            if (result is not null)
            {
                return result;
            }
        }
        return null;
    }

    private static PixelImage Scale(PixelImage image, double scale) =>
        image.Resize(Math.Max(1, (int)Math.Round(image.Width * scale)), Math.Max(1, (int)Math.Round(image.Height * scale)));

    private static RGBLuminanceSource Source(PixelImage image) =>
        new(image.Rgb, image.Width, image.Height, RGBLuminanceSource.BitmapFormat.RGB24);

    /// <summary>The usual method adapts to shadows. The global one is better for small, evenly lit codes.</summary>
    private static BarcodeReaderGeneric Reader(IList<BarcodeFormat> formats, bool global) =>
        new(null, source => global ? new GlobalHistogramBinarizer(source) : new HybridBinarizer(source), null)
        {
            AutoRotate = true,
            Options = new DecodingOptions { TryHarder = true, TryInverted = true, PossibleFormats = formats },
        };
}
