using ZXingCpp;

namespace BarcodeStudio.Core;

public enum CodeKind
{
    Qr,
    Ean13,
    UpcA,
    Code128,
}

public static class CodeKinds
{
    /// <summary>
    /// Every kind the app reads. Kinds that are easily seen where there is no code, such as the short
    /// add-on codes on magazines, are left out. UPC-E is left out too: in a test, five of eight results were
    /// wrong numbers, seen inside blurred or tilted EAN-13 codes.
    /// </summary>
    internal static readonly BarcodeFormat[] Readable =
    [
        BarcodeFormat.QRCode, BarcodeFormat.MicroQRCode, BarcodeFormat.RMQRCode, BarcodeFormat.Aztec, BarcodeFormat.DataMatrix,
        BarcodeFormat.PDF417, BarcodeFormat.MaxiCode, BarcodeFormat.EAN13, BarcodeFormat.EAN8, BarcodeFormat.UPCA,
        BarcodeFormat.Code128, BarcodeFormat.Code39, BarcodeFormat.Code93, BarcodeFormat.Codabar, BarcodeFormat.ITF, BarcodeFormat.DataBar,
    ];

    /// <summary>Kinds with a strong error check. Only these are trusted after an image was changed to make it readable.</summary>
    internal static readonly BarcodeFormat[] StrongCheck =
    [
        BarcodeFormat.QRCode, BarcodeFormat.Aztec, BarcodeFormat.DataMatrix, BarcodeFormat.PDF417,
        BarcodeFormat.EAN13, BarcodeFormat.UPCA, BarcodeFormat.Code128,
    ];

    public static string Name(this CodeKind kind) => kind switch
    {
        CodeKind.Qr => "QR Code",
        CodeKind.Ean13 => "EAN-13",
        CodeKind.UpcA => "UPC-A",
        CodeKind.Code128 => "Code 128",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    internal static BarcodeFormat ToFormat(this CodeKind kind) => kind switch
    {
        CodeKind.Qr => BarcodeFormat.QRCode,
        CodeKind.Ean13 => BarcodeFormat.EAN13,
        CodeKind.UpcA => BarcodeFormat.UPCA,
        CodeKind.Code128 => BarcodeFormat.Code128,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
