using ZXingCpp;

namespace BarcodeStudio.Core;

/// <summary>One code in an image. <see cref="Text"/> is null when the code was found but could not be read.</summary>
public sealed record FoundCode(string? Kind, string? Text, Box Box, bool UsedModel);

/// <summary>
/// Reads codes in two steps. The whole image is searched first. Then every place the model points
/// to that is still unread is cut out and tried again: in several sizes and angles, with evened light,
/// stretched, and with a second reader.
/// </summary>
public sealed class CodeReader(CodeDetector? detector)
{
    /// <summary>
    /// Weak guesses of the model are tried too, but only reported when they can be read. A wrong guess
    /// does no harm, because every supported code contains an error check.
    /// </summary>
    private const double MinimumScoreToTry = 0.1;

    /// <summary>
    /// A barcode counts as read only when this many scan lines give the same text. The check digit alone
    /// misses about one wrong number in ten. In a test with tilted barcodes, 10 of 22 results with fewer
    /// than 4 agreeing lines were wrong, and none of 462 results with 4 or more.
    /// </summary>
    private const int MinimumAgreeingLines = 5;

    private const int LargestSearchSize = 2400;
    private const int SmallImageSize = 1000;
    private const int SmallestCropSize = 400;
    private const int LargestCropSize = 1600;

    // Reading a tilted barcode needs a line that crosses all bars, so several angles are tried.
    // The reader itself also looks at the image turned by 90 degrees.
    private static readonly double[] BarcodeAngles = [0, 30, 60];
    private static readonly double[] QrAngles = [0, 45];
    private static readonly double[] CropScales = [1, 2, 0.67];
    private static readonly (double X, double Y)[] Stretches = [(4, 2), (2, 4), (5, 2), (2, 5)];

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
        [.. Decode(scale == 1 ? image : Scale(image, scale), CodeKinds.Readable, Binarizer.LocalAverage)
            .Select(code => code with { Box = code.Box.Divide(scale) })];

    private static FoundCode? ReadPlace(PixelImage image, Detection place, CancellationToken cancellation)
    {
        double longest = Math.Max(place.Box.Width, place.Box.Height);
        PixelImage crop = image.Crop(place.Box.Grow((longest * 0.12) + 4));
        // From cheap to expensive. The search stops at the first version that can be read.
        foreach ((PixelImage version, BarcodeFormat[] kinds) in Versions(crop, place.IsQr ? QrAngles : BarcodeAngles))
        {
            cancellation.ThrowIfCancellationRequested();
            // The usual method adapts to shadows. The global one is better for small, evenly lit codes.
            foreach (Binarizer method in (Binarizer[])[Binarizer.LocalAverage, Binarizer.GlobalHistogram])
            {
                if (Decode(version, kinds, method).FirstOrDefault() is { } code)
                {
                    return code with { Box = place.Box, UsedModel = true };
                }
            }
        }

        PixelImage usual = Scale(crop, Math.Clamp(longest, SmallestCropSize, LargestCropSize) / longest);
        foreach (PixelImage version in (PixelImage[])[usual, usual.EvenLight()])
        {
            cancellation.ThrowIfCancellationRequested();
            if (SecondReader.Read(version, place.IsQr) is { } second)
            {
                return new FoundCode(second.Kind, second.Text, place.Box, true);
            }
        }
        return null;
    }

    private static IEnumerable<(PixelImage Version, BarcodeFormat[] Kinds)> Versions(PixelImage crop, double[] angles)
    {
        double size = Math.Max(crop.Width, crop.Height);
        double usual = Math.Clamp(size, SmallestCropSize, LargestCropSize) / size;
        double largest = LargestCropSize / size;
        foreach (double factor in CropScales)
        {
            PixelImage sized = Scale(crop, Math.Min(usual * factor, largest));
            foreach (double angle in angles)
            {
                yield return (angle == 0 ? sized : sized.Rotate(angle), CodeKinds.Readable);
            }
        }

        // Dark, shaded or faint codes.
        foreach (double factor in CropScales[..2])
        {
            PixelImage even = Scale(crop, Math.Min(usual * factor, largest)).EvenLight();
            foreach (double angle in BarcodeAngles)
            {
                yield return (angle == 0 ? even : even.Rotate(angle), CodeKinds.StrongCheck);
            }
        }

        // Blurred codes, as from an out-of-focus photo: an unsharp mask restores the softened edges.
        // Trusts the same strong-check kinds as the even-light and stretch passes, because the image
        // was changed to make it readable.
        foreach (double factor in CropScales[..2])
        {
            PixelImage sharp = Scale(crop, Math.Min(usual * factor, largest)).Sharpen();
            foreach (double angle in angles)
            {
                yield return (angle == 0 ? sharp : sharp.Rotate(angle), CodeKinds.StrongCheck);
            }
        }

        // Codes seen from the side look narrow, so they are stretched in one direction.
        foreach ((double x, double y) in Stretches)
        {
            double limit = Math.Min(1, largest / Math.Max(x, y));
            PixelImage stretched = crop.Resize(Math.Max(1, (int)(crop.Width * x * limit)), Math.Max(1, (int)(crop.Height * y * limit)));
            foreach (double angle in QrAngles)
            {
                yield return (angle == 0 ? stretched : stretched.Rotate(angle), CodeKinds.StrongCheck);
            }
        }
    }

    private static List<FoundCode> Decode(PixelImage image, BarcodeFormat[] formats, Binarizer method)
    {
        using var reader = new BarcodeReader { Formats = new BarcodeFormats(formats), Binarizer = method, MinLineCount = MinimumAgreeingLines };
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
                    string kind = code.Format.ToString();
                    string text = code.Text;
                    // A UPC-A code is the same as an EAN-13 code that starts with 0. People know it by its 12 digits.
                    if (code.Format == BarcodeFormat.EAN13 || code.Format == BarcodeFormat.UPCA)
                    {
                        bool isUpc = text.Length == 13 && text[0] == '0';
                        kind = (isUpc ? CodeKind.UpcA : CodeKind.Ean13).Name();
                        text = isUpc ? text[1..] : text;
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
