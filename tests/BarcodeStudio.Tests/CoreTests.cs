using System.Xml.Linq;
using BarcodeStudio.App;
using BarcodeStudio.Core;

namespace BarcodeStudio.Tests;

public sealed class CoreTests
{
    [Theory]
    [InlineData(CodeKind.Ean13, "400638133393", "4006381333931")]
    [InlineData(CodeKind.Ean13, "4006381333931", "4006381333931")]
    [InlineData(CodeKind.UpcA, "03600029145", "036000291452")]
    [InlineData(CodeKind.Code128, "Order-42 <A&B> \"x\" ~", "Order-42 <A&B> \"x\" ~")]
    [InlineData(CodeKind.Code128, "0123456789", "0123456789")]
    [InlineData(CodeKind.Qr, "https://example.com/?a=1&b=2", "https://example.com/?a=1&b=2")]
    [InlineData(CodeKind.Qr, "caf\u00e9 \u0645\u0631\u062d\u0628\u0627 \u65e5\u672c \U0001F600\nline 2", "caf\u00e9 \u0645\u0631\u062d\u0628\u0627 \u65e5\u672c \U0001F600\nline 2")]
    public void Created_codes_read_back_as_the_same_text(CodeKind kind, string text, string expected)
    {
        GeneratedCode code = CodeGenerator.Create(kind, text);
        Assert.Equal(expected, code.Text);
        FoundCode found = Assert.Single(new CodeReader(null).Read(code.ToImage(3)));
        Assert.Equal((kind.Name(), expected), (found.Kind, found.Text));
    }

    [Theory]
    [InlineData(CodeKind.Ean13, "4006381333930", "should be 1")]
    [InlineData(CodeKind.UpcA, "036000291453", "should be 2")]
    [InlineData(CodeKind.Ean13, "12345", "needs 12 digits")]
    [InlineData(CodeKind.Ean13, "40063813339a", "needs 12 digits")]
    [InlineData(CodeKind.UpcA, "\u0661\u0662\u0663\u0664\u0665\u0666\u0667\u0668\u0669\u0660\u0661", "needs 11 digits")]
    [InlineData(CodeKind.Code128, "caf\u00e9", "Use a QR code")]
    [InlineData(CodeKind.Code128, "tab\there", "Use a QR code")]
    [InlineData(CodeKind.Qr, "", "Enter the text")]
    public void Wrong_text_is_explained(CodeKind kind, string text, string message) =>
        Assert.Contains(message, Assert.Throws<InvalidCodeTextException>(() => CodeGenerator.Create(kind, text)).Message, StringComparison.Ordinal);

    [Fact]
    public void Too_long_text_is_explained()
    {
        Assert.Throws<InvalidCodeTextException>(() => CodeGenerator.Create(CodeKind.Code128, new string('a', 81)));
        Assert.Contains("too long", Assert.Throws<InvalidCodeTextException>(() => CodeGenerator.Create(CodeKind.Qr, new string('a', 5000))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Svg_is_valid_and_keeps_special_characters_as_text()
    {
        XElement svg = XElement.Parse(CodeGenerator.Create(CodeKind.Code128, "<b>&\"'").ToSvg(2));
        Assert.Equal("<b>&\"'", svg.Elements().Single(e => e.Name.LocalName == "text").Value);
        Assert.DoesNotContain(svg.Descendants(), e => e.Name.LocalName == "b");
    }

    [Fact]
    public void Margins_follow_the_standards()
    {
        Assert.Equal(21 + 8, CodeGenerator.Create(CodeKind.Qr, "A").Width);
        Assert.Equal(95 + 22, CodeGenerator.Create(CodeKind.Ean13, "400638133393").Width);
    }

    [Fact]
    public void Image_operations_keep_the_right_pixels()
    {
        // Two pixels wide, three high. The red values are numbered.
        byte[] rgb = [.. Enumerable.Range(0, 6).SelectMany(i => new byte[] { (byte)(i * 10), 0, 0 })];
        var image = new PixelImage(2, 3, rgb);
        static int[] Red(PixelImage i) => [.. i.ToRgbBytes().Where((_, n) => n % 3 == 0).Select(v => (int)v)];

        PixelImage turned = image.Rotate(90);
        Assert.Equal((3, 2), (turned.Width, turned.Height));
        Assert.Equal([40, 20, 0, 50, 30, 10], Red(turned));
        Assert.Equal([30, 50], Red(image.Crop(new Box(1, 1, 99, 99))));
        Assert.Equal([25], Red(image.Resize(1, 1)));
        Assert.Equal(Red(image), Red(image.Resize(2, 3)));
        Assert.Throws<ArgumentException>(() => new PixelImage(2, 2, rgb));
    }

    [Fact]
    public void The_model_locates_codes_and_tells_the_kinds_apart()
    {
        using CodeDetector detector = CodeDetector.LoadDefault();
        PixelImage scene = ImageFiles.ToPixels(Scene.Draw(1000, 700,
            new Scene.Label(CodeKind.Qr, "https://example.com", 250, 330, 10, 8),
            new Scene.Label(CodeKind.Ean13, "400638133393", 700, 350, -5, 3)));
        IReadOnlyList<Detection> found = detector.Detect(scene);
        Assert.Contains(found, d => d.IsQr && d.Box.Contains(250, 330));
        Assert.Contains(found, d => !d.IsQr && d.Box.Contains(700, 350));
        Assert.DoesNotContain(found, d => d.Box.Width > 600);
    }

    [Fact]
    public void Tilted_barcode_is_read_with_the_help_of_the_model()
    {
        using CodeDetector detector = CodeDetector.LoadDefault();
        PixelImage scene = ImageFiles.ToPixels(Scene.Draw(900, 700, new Scene.Label(CodeKind.Ean13, "400638133393", 450, 350, 45, 3)));
        Assert.Empty(new CodeReader(null).Read(scene));
        FoundCode found = Assert.Single(new CodeReader(detector).Read(scene));
        Assert.Equal(("4006381333931", true), (found.Text, found.UsedModel));
    }

    [Fact]
    public void Evening_the_light_keeps_a_pattern_and_removes_a_shadow()
    {
        // Stripes of 4 pixels that differ by only 12 levels, on a background that gets darker from left to right.
        const int Size = 200;
        byte[] rgb = [.. Enumerable.Range(0, Size * Size).SelectMany(i =>
        {
            int x = i % Size;
            byte value = (byte)(200 - (x * 0.8) + (x / 4 % 2 == 0 ? 0 : 12));
            return new[] { value, value, value };
        })];
        byte[] even = new PixelImage(Size, Size, rgb).EvenLight().ToRgbBytes();
        int At(int x) => even[((100 * Size) + x) * 3];
        foreach (int x in new[] { 40, 80, 120, 152 })
        {
            Assert.True(At(x + 6) - At(x + 2) > 20, $"stripe at {x}: {At(x + 2)} and {At(x + 6)}");
            Assert.InRange(At(x + 2), 90, 127);
        }
    }

    [Theory]
    [InlineData(CodeKind.Qr, "https://example.com/shadow")]
    [InlineData(CodeKind.Ean13, "400638133393")]
    public void Very_dark_codes_are_read(CodeKind kind, string text)
    {
        using CodeDetector detector = CodeDetector.LoadDefault();
        PixelImage scene = ImageFiles.ToPixels(Scene.Draw(900, 700, new Scene.Label(kind, text, 450, 350, 4, 4)));
        PixelImage dark = new(scene.Width, scene.Height, [.. scene.ToRgbBytes().Select(value => (byte)(value * 0.12))]);
        Assert.StartsWith(text, Assert.Single(new CodeReader(detector).Read(dark)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_tilted_barcode_is_never_reported_as_another_number()
    {
        using CodeDetector detector = CodeDetector.LoadDefault();
        for (int angle = 0; angle < 180; angle += 9)
        {
            PixelImage scene = ImageFiles.ToPixels(Scene.Draw(700, 600, new Scene.Label(CodeKind.Ean13, "800523521244", 350, 300, angle, 2)));
            Assert.All(new CodeReader(detector).Read(scene), code => Assert.True(code.Text is null or "8005235212442", $"at {angle} degrees: {code.Kind} {code.Text}"));
        }
    }

    [Theory]
    [InlineData(CodeKind.Ean13, "4006381333931")]
    [InlineData(CodeKind.UpcA, "036000291452")]
    [InlineData(CodeKind.Qr, "https://example.com/second")]
    [InlineData(CodeKind.Qr, "caf\u00e9 \u0645\u0631\u062d\u0628\u0627")]
    public void The_second_reader_works_on_its_own(CodeKind kind, string text)
    {
        PixelImage scene = ImageFiles.ToPixels(Scene.Draw(600, 500, new Scene.Label(kind, text, 300, 250, 3, 3)));
        Assert.Equal((kind.Name(), text), SecondReader.Read(scene, kind == CodeKind.Qr));
    }

    [Fact]
    public void The_second_reader_invents_nothing()
    {
        PixelImage empty = ImageFiles.ToPixels(Scene.Draw(600, 500));
        Assert.Null(SecondReader.Read(empty, true));
        Assert.Null(SecondReader.Read(empty, false));
        Assert.True(SecondReader.HasRightCheckDigit("4006381333931"));
        Assert.False(SecondReader.HasRightCheckDigit("4006381333930"));
        Assert.False(SecondReader.HasRightCheckDigit("40063813339a1"));
    }
}
