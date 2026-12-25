using System.Globalization;
using System.Security;
using System.Text;
using ZXingCpp;

namespace BarcodeStudio.Core;

/// <summary>The text cannot be stored in the chosen kind of code. The message is meant for the user.</summary>
public sealed class InvalidCodeTextException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// A finished code as black and white modules, with the empty margin the standards ask for.
/// A barcode has one row that is meant to be drawn <see cref="BarHeight"/> modules tall.
/// </summary>
public sealed class GeneratedCode
{
    private readonly bool[][] rows;
    private readonly int margin;

    internal GeneratedCode(CodeKind kind, string text, bool[][] rows, int margin)
    {
        Kind = kind;
        Text = text;
        this.rows = rows;
        this.margin = margin;
    }

    public CodeKind Kind { get; }

    /// <summary>The stored text, including a check digit that was added.</summary>
    public string Text { get; }

    public bool IsBarcode => Kind != CodeKind.Qr;

    /// <summary>Width in modules, including the margin on both sides.</summary>
    public int Width => rows[0].Length + (2 * margin);

    /// <summary>Height in modules, including margins and, for barcodes, the line of text.</summary>
    public int Height => IsBarcode ? BarHeight + TextHeight + 4 : Width;

    public static int BarHeight => 60;

    public static int TextHeight => 12;

    /// <summary>The black rectangles, in modules. Neighbouring black modules in a row are joined.</summary>
    public IEnumerable<(int X, int Y, int Width, int Height)> BlackRectangles()
    {
        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < rows[y].Length; x++)
            {
                int start = x;
                while (x < rows[y].Length && rows[y][x])
                {
                    x++;
                }
                if (x > start)
                {
                    yield return (start + margin, IsBarcode ? 2 : y + margin, x - start, IsBarcode ? BarHeight : 1);
                }
            }
        }
    }

    /// <summary>Draws the code without the text line, each module <paramref name="scale"/> pixels wide.</summary>
    public PixelImage ToImage(int scale)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(scale, 1);
        int width = Width * scale, height = Height * scale;
        byte[] rgb = new byte[3 * width * height];
        Array.Fill(rgb, (byte)255);
        foreach ((int x, int y, int w, int h) in BlackRectangles())
        {
            for (int row = y * scale; row < (y + h) * scale; row++)
            {
                Array.Clear(rgb, ((row * width) + (x * scale)) * 3, w * scale * 3);
            }
        }
        return new PixelImage(width, height, rgb);
    }

    public string ToSvg(int scale)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(scale, 1);
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{Width * scale}\" height=\"{Height * scale}\" viewBox=\"0 0 {Width} {Height}\" shape-rendering=\"crispEdges\">\n");
        svg.Append(CultureInfo.InvariantCulture, $"<rect width=\"{Width}\" height=\"{Height}\" fill=\"#fff\"/>\n<path d=\"");
        foreach ((int x, int y, int w, int h) in BlackRectangles())
        {
            svg.Append(CultureInfo.InvariantCulture, $"M{x} {y}h{w}v{h}h-{w}z");
        }
        svg.Append("\"/>\n");
        if (IsBarcode)
        {
            svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{Width / 2.0}\" y=\"{BarHeight + TextHeight}\" text-anchor=\"middle\" font-family=\"monospace\" font-size=\"10\" xml:space=\"preserve\">{SecurityElement.Escape(Text)}</text>\n");
        }
        return svg.Append("</svg>\n").ToString();
    }
}

public static class CodeGenerator
{
    private const int LongestCode128 = 80;

    /// <summary>Creates a code and reads it back, so a code that would not scan is never returned.</summary>
    /// <exception cref="InvalidCodeTextException">The text does not fit the kind of code.</exception>
    public static GeneratedCode Create(CodeKind kind, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            throw new InvalidCodeTextException("Enter the text to store.");
        }
        string content = kind switch
        {
            CodeKind.Ean13 => WithCheckDigit(text, 13, kind),
            CodeKind.UpcA => WithCheckDigit(text, 12, kind),
            CodeKind.Code128 => CheckCode128(text),
            _ => text,
        };

        GeneratedCode code;
        try
        {
            code = new GeneratedCode(kind, content, Encode(kind, content), kind == CodeKind.Qr ? 4 : 11);
        }
        catch (Exception error) when (error.Message.Contains("too long", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidCodeTextException($"This text is too long for a {kind.Name()}.", error);
        }

        FoundCode? read = new CodeReader(null).Read(code.ToImage(kind == CodeKind.Qr ? 4 : 2)).SingleOrDefault();
        if (read?.Text != content)
        {
            throw new InvalidCodeTextException("The finished code could not be read back, so it was not kept. Try a shorter text.");
        }
        return code;
    }

    /// <summary>Returns the black modules of each row. A barcode needs only one row.</summary>
    private static bool[][] Encode(CodeKind kind, string content)
    {
        // Only plain English text can be passed as a string. Other text goes in as UTF-8, with a note in the code that says so.
        bool plain = Ascii.IsValid(content);
        string options = kind != CodeKind.Qr ? "" : plain ? "ecLevel=M" : "ecLevel=M,eci=UTF-8";
        using var creator = new CreatorOptions(kind.ToFormat(), options);
        using Barcode code = plain ? new Barcode(content, creator) : new Barcode(Encoding.UTF8.GetBytes(content), creator);
        using var writer = new WriterOptions { Scale = 1, AddQuietZones = false, AddHRT = false };
        using Image image = code.ToImage(writer);
        byte[] pixels = image.ToArray();
        return [.. Enumerable.Range(0, kind == CodeKind.Qr ? image.Height : 1)
            .Select(y => pixels.Skip(y * image.Width).Take(image.Width).Select(value => value == 0).ToArray())];
    }

    private static string WithCheckDigit(string text, int length, CodeKind kind)
    {
        if (!text.All(char.IsAsciiDigit) || (text.Length != length && text.Length != length - 1))
        {
            throw new InvalidCodeTextException($"{kind.Name()} needs {length - 1} digits, or {length} with the check digit.");
        }
        int sum = 0;
        for (int i = 0; i < length - 1; i++)
        {
            // Counted from the right, every other digit has weight 3.
            sum += (text[i] - '0') * ((length - 1 - i) % 2 == 1 ? 3 : 1);
        }
        char check = (char)('0' + ((10 - (sum % 10)) % 10));
        if (text.Length == length && text[^1] != check)
        {
            throw new InvalidCodeTextException($"The last digit should be {check}. Please check the number for a typing mistake.");
        }
        return text[..(length - 1)] + check;
    }

    private static string CheckCode128(string text)
    {
        if (text.Any(c => c is < ' ' or > '~'))
        {
            throw new InvalidCodeTextException("Code 128 can store English letters, digits and common symbols. Use a QR code for other text.");
        }
        if (text.Length > LongestCode128)
        {
            throw new InvalidCodeTextException($"Code 128 can store at most {LongestCode128} characters here. Use a QR code for longer text.");
        }
        return text;
    }
}
