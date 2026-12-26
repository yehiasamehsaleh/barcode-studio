using OpenCvSharp;

namespace BarcodeStudio.Core;

/// <summary>
/// The readers of OpenCV. They work differently from the main reader, so they can read some codes
/// it cannot. They are asked only when the main reader found nothing.
/// </summary>
internal static class SecondReader
{
    private static readonly double[] BarcodeScales = [1, 0.75, 1.5];

    public static (string Kind, string Text)? Read(PixelImage image, bool isQr)
    {
        using Mat picture = Mat.FromPixelData(image.Height, image.Width, MatType.CV_8UC3, image.Rgb);
        using var gray = new Mat();
        Cv2.CvtColor(picture, gray, ColorConversionCodes.RGB2GRAY);
        return isQr ? ReadQr(gray) : ReadBarcode(gray);
    }

    private static (string, string)? ReadQr(Mat gray)
    {
        using (var reader = new WeChatQRCode("", "", "", ""))
        {
            string? text = reader.DetectAndDecode(gray, out _).FirstOrDefault(found => !string.IsNullOrEmpty(found));
            if (text is not null)
            {
                return (CodeKind.Qr.Name(), text);
            }
        }
        using var second = new QRCodeDetector();
        string other = second.DetectAndDecode(gray, out _);
        return string.IsNullOrEmpty(other) ? null : (CodeKind.Qr.Name(), other);
    }

    /// <summary>This reader sometimes returns a wrong number, so two sizes of the image must give the same one.</summary>
    private static (string, string)? ReadBarcode(Mat gray)
    {
        using var reader = new BarcodeDetector("", "");
        var seen = new HashSet<string>();
        foreach (double scale in BarcodeScales)
        {
            using var sized = new Mat();
            Cv2.Resize(gray, sized, default, scale, scale, scale < 1 ? InterpolationFlags.Area : InterpolationFlags.Cubic);
            reader.DetectAndDecode(sized, out _, out string?[] texts, out _);
            foreach (string text in texts.OfType<string>().Where(text => text.Length is 12 or 13 && HasRightCheckDigit(text)).Distinct())
            {
                if (!seen.Add(text))
                {
                    string number = text.PadLeft(13, '0');
                    return number[0] == '0' ? (CodeKind.UpcA.Name(), number[1..]) : (CodeKind.Ean13.Name(), number);
                }
            }
        }
        return null;
    }

    internal static bool HasRightCheckDigit(string number) =>
        number.All(char.IsAsciiDigit) && number.Reverse().Select((digit, i) => (digit - '0') * (i % 2 == 1 ? 3 : 1)).Sum() % 10 == 0;
}
