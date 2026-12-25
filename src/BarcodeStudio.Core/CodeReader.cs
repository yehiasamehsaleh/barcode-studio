using ZXingCpp;

namespace BarcodeStudio.Core;

/// <summary>One code in an image. <see cref="Text"/> is null when the code was found but could not be read.</summary>
public sealed record FoundCode(CodeKind? Kind, string? Text, Box Box, bool UsedModel);

/// <summary>
/// Reads codes in two steps. The whole image is searched first. Then every place the model points
/// to that is still unread is cut out and tried again in several sizes and angles.
/// </summary>
public sealed class CodeReader(CodeDetector? detector)
{
    /// <summary>
    /// Weak guesses of the model are tried too, but only reported when they can be read. A wrong guess
    /// does no harm, because every supported code contains an error check.
    /// </summary>
    private const double MinimumScoreToTry = 0.1;

    private const int LargestSearchSize = 2400;
    private const int SmallImageSize = 1000;
    private const int SmallestCropSize = 400;
    private const int LargestCropSize = 1600;

    // Reading a tilted barcode needs a line that crosses all bars, so several angles are tried.
    private static readonly double[] BarcodeAngles = [0, 90, 30, 60, 120, 150];
    private static readonly double[] QrAngles = [0, 45];
    private static readonly double[] CropScales = [1, 2, 0.67];

    public IReadOnlyList<FoundCode> Read(PixelImage image, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        List<FoundCode> found = SearchWholeImage(image);
        if (detector is null)
        {
            return found;
        }

        foreach (Detection place in detector.Detect(image, MinimumScoreToTry).OrderByDescending(place => place.Score))
        {
            cancellation.ThrowIfCancellationRequested();
            int known = found.FindIndex(code => place.Box.Contains(code.Box.CenterX, code.Box.CenterY) || code.Box.Contains(place.Box.CenterX, place.Box.CenterY));
            if (known >= 0)
            {
                continue;
            }
            FoundCode? read = ReadPlace(image, place, cancellation);
            if (read is not null || place.Score >= CodeDetector.DefaultMinimumScore)
            {
                found.Add(read ?? new FoundCode(null, null, place.Box, true));
            }
        }
        return found;
    }

    private static List<FoundCode> SearchWholeImage(PixelImage image)
    {
        int longest = Math.Max(image.Width, image.Height);
        double scale = Math.Min(1, (double)LargestSearchSize / longest);
        List<FoundCode> found = SearchAtScale(image, scale);
        // Small photos are often readable only after enlarging, large and noisy ones after shrinking.
        foreach (FoundCode code in SearchAtScale(image, longest < SmallImageSize ? 2 : scale / 2))
        {
            if (!found.Any(known => known.Text == code.Text && known.Kind == code.Kind && known.Box.Overlaps(code.Box)))
            {
                found.Add(code);
            }
        }
        return found;
    }

    private static List<FoundCode> SearchAtScale(PixelImage image, double scale) =>
        [.. Decode(scale == 1 ? image : Scale(image, scale), CodeKinds.AllFormats, Binarizer.LocalAverage)
            .Select(code => code with { Box = code.Box.Divide(scale) })];

    private static FoundCode? ReadPlace(PixelImage image, Detection place, CancellationToken cancellation)
    {
        double longest = Math.Max(place.Box.Width, place.Box.Height);
        PixelImage crop = image.Crop(place.Box.Grow((longest * 0.12) + 4));
        double size = Math.Max(crop.Width, crop.Height);
        double firstSize = Math.Clamp(size, SmallestCropSize, LargestCropSize);
        foreach (double factor in CropScales)
        {
            double scale = Math.Min(firstSize * factor, LargestCropSize) / size;
            PixelImage sized = Math.Abs(scale - 1) < 0.01 ? crop : Scale(crop, scale);
            foreach (double angle in place.IsQr ? QrAngles : BarcodeAngles)
            {
                cancellation.ThrowIfCancellationRequested();
                PixelImage turned = angle == 0 ? sized : sized.Rotate(angle);
                // The usual method adapts to shadows. The global one is better for small, evenly lit codes.
                foreach (Binarizer method in (Binarizer[])[Binarizer.LocalAverage, Binarizer.GlobalHistogram])
                {
                    if (Decode(turned, place.IsQr ? CodeKinds.QrFormats : CodeKinds.BarcodeFormats, method).FirstOrDefault() is { } code)
                    {
                        return code with { Box = place.Box, UsedModel = true };
                    }
                }
            }
        }
        return null;
    }

    private static List<FoundCode> Decode(PixelImage image, BarcodeFormat[] formats, Binarizer method)
    {
        using var reader = new BarcodeReader { Formats = new BarcodeFormats(formats), Binarizer = method };
        var found = new List<FoundCode>();
        foreach (Barcode code in reader.Read(image.Rgb, image.Width, image.Height, ImageFormat.RGB, 3 * image.Width, 3))
        {
            using (code)
            {
                if (code.IsValid && code.Text.Length > 0)
                {
                    Position p = code.Position;
                    int[] x = [p.TopLeft.X, p.TopRight.X, p.BottomRight.X, p.BottomLeft.X];
                    int[] y = [p.TopLeft.Y, p.TopRight.Y, p.BottomRight.Y, p.BottomLeft.Y];
                    CodeKind kind = CodeKinds.FromFormat(code.Format);
                    string text = code.Text;
                    // A UPC-A code is the same as an EAN-13 code that starts with 0. People know it by its 12 digits.
                    if (kind is CodeKind.Ean13 or CodeKind.UpcA && text.Length == 13 && text[0] == '0')
                    {
                        kind = CodeKind.UpcA;
                        text = text[1..];
                    }
                    found.Add(new FoundCode(kind, text, new Box(x.Min(), y.Min(), x.Max(), y.Max()), false));
                }
            }
        }
        return found;
    }

    private static PixelImage Scale(PixelImage image, double scale) =>
        image.Resize(Math.Max(1, (int)Math.Round(image.Width * scale)), Math.Max(1, (int)Math.Round(image.Height * scale)));
}
