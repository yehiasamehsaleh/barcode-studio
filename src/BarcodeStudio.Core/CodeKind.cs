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
    internal static readonly BarcodeFormat[] QrFormats = [BarcodeFormat.QRCode];
    internal static readonly BarcodeFormat[] BarcodeFormats = [BarcodeFormat.EAN13, BarcodeFormat.UPCA, BarcodeFormat.Code128];
    internal static readonly BarcodeFormat[] AllFormats = [.. QrFormats, .. BarcodeFormats];

    public static string Name(this CodeKind kind) => kind switch
    {
        CodeKind.Qr => "QR code",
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

    internal static CodeKind FromFormat(BarcodeFormat format) =>
        format == BarcodeFormat.EAN13 ? CodeKind.Ean13
        : format == BarcodeFormat.UPCA ? CodeKind.UpcA
        : format.Symbology() == BarcodeFormat.QRCode ? CodeKind.Qr
        : format.Symbology() == BarcodeFormat.Code128 ? CodeKind.Code128
        : throw new ArgumentOutOfRangeException(nameof(format), format, null);
}
