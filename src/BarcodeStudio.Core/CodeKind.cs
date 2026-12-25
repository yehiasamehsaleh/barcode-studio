using ZXing;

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
    internal static readonly IList<BarcodeFormat> BarcodeFormats = [BarcodeFormat.EAN_13, BarcodeFormat.UPC_A, BarcodeFormat.CODE_128];
    internal static readonly IList<BarcodeFormat> AllFormats = [BarcodeFormat.QR_CODE, .. BarcodeFormats];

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
        CodeKind.Qr => BarcodeFormat.QR_CODE,
        CodeKind.Ean13 => BarcodeFormat.EAN_13,
        CodeKind.UpcA => BarcodeFormat.UPC_A,
        CodeKind.Code128 => BarcodeFormat.CODE_128,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    internal static CodeKind FromFormat(BarcodeFormat format) => format switch
    {
        BarcodeFormat.QR_CODE => CodeKind.Qr,
        BarcodeFormat.EAN_13 => CodeKind.Ean13,
        BarcodeFormat.UPC_A => CodeKind.UpcA,
        BarcodeFormat.CODE_128 => CodeKind.Code128,
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };
}
