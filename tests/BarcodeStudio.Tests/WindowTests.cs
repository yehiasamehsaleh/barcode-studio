using System.IO;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BarcodeStudio.App;
using BarcodeStudio.Core;

namespace BarcodeStudio.Tests;

/// <summary>Runs the real window on its own user interface thread.</summary>
public sealed class WindowThread : IDisposable
{
    private readonly Dispatcher dispatcher;
    private readonly Thread thread;

    public WindowThread()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        thread = new Thread(() =>
        {
            new BarcodeStudio.App.App().InitializeComponent();
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        dispatcher = ready.Task.GetAwaiter().GetResult();
    }

    public Task Run(Func<Task> action) => dispatcher.InvokeAsync(action).Task.Unwrap();

    public void Dispose()
    {
        dispatcher.InvokeShutdown();
        thread.Join();
    }
}

public sealed class WindowTests(WindowThread ui) : IClassFixture<WindowThread>, IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("barcode-studio").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string File(string name) => Path.Combine(folder, name);

    [Fact]
    public Task Reading_shows_every_code() => ui.Run(async () =>
    {
        var window = new MainWindow();
        window.Show();
        ImageFiles.SavePng(Scene.Draw(1000, 700,
            new Scene.Label(CodeKind.Qr, "https://example.com/a", 250, 330, 0, 8),
            new Scene.Label(CodeKind.Ean13, "400638133393", 700, 350, 0, 3)), File("scene.png"));
        await window.OpenFileAsync(File("scene.png"));

        Assert.Equal("2 codes read.", window.ReadStatus.Text);
        List<ResultItem> items = [.. window.Results.Items.Cast<ResultItem>()];
        Assert.Equal(["4006381333931", "https://example.com/a"], items.Select(i => i.Text).Order(StringComparer.Ordinal));
        Assert.Equal(2, window.Marks.Children.Count);
        window.Results.SelectedIndex = 1;
        Assert.Equal((0.3, 1.0), (window.Marks.Children[0].Opacity, window.Marks.Children[1].Opacity));

        ImageFiles.SavePng(Scene.Draw(300, 200), File("empty.png"));
        await window.OpenFileAsync(File("empty.png"));
        Assert.Equal("No codes found in this image.", window.ReadStatus.Text);
        Assert.Empty(window.Marks.Children);
        window.Close();
    });

    [Fact]
    public Task Files_that_are_not_images_are_explained() => ui.Run(async () =>
    {
        var window = new MainWindow();
        await System.IO.File.WriteAllTextAsync(File("text.png"), "this is not an image");
        await System.IO.File.WriteAllBytesAsync(File("zero.png"), []);
        ImageFiles.SavePng(Scene.Draw(300, 200), File("cut.png"));
        byte[] cut = await System.IO.File.ReadAllBytesAsync(File("cut.png"));
        await System.IO.File.WriteAllBytesAsync(File("cut.png"), cut[..40]);
        foreach (string name in new[] { "text.png", "zero.png", "cut.png", "missing.png" })
        {
            await window.OpenFileAsync(File(name));
            Assert.StartsWith("Could not open this image.", window.ReadStatus.Text, StringComparison.Ordinal);
        }
        window.Close();
    });

    [Fact]
    public Task Every_kind_can_be_created_and_saved() => ui.Run(() =>
    {
        var window = new MainWindow();
        window.Tabs.SelectedIndex = 1;
        window.Show();
        Assert.False(window.SavePngButton.IsEnabled);
        Assert.Equal("", window.CreateStatus.Text);
        string[] texts = ["caf\u00e9 https://example.com", "400638133393", "03600029145", "Order-42"];
        Assert.Equal(texts.Length, window.KindBox.Items.Count);
        for (int i = 0; i < texts.Length; i++)
        {
            window.KindBox.SelectedIndex = i;
            window.CodeText.Text = texts[i];
            foreach (int size in new[] { 1, 6, 20 })
            {
                window.SizeSlider.Value = size;
                Assert.True(window.SavePngButton.IsEnabled && window.SaveSvgButton.IsEnabled && window.CopyImageButton.IsEnabled, window.CreateStatus.Text);
                Assert.StartsWith($"{((BitmapSource)window.Preview.Source).PixelWidth} x ", window.SizeText.Text, StringComparison.Ordinal);
            }
            window.SizeSlider.Value = 3;
            window.SavePngTo(File("code.png"));
            using (FileStream stream = System.IO.File.OpenRead(File("code.png")))
            {
                FoundCode found = Assert.Single(new CodeReader(null).Read(ImageFiles.ToPixels(ImageFiles.Load(stream))));
                Assert.StartsWith(texts[i], found.Text, StringComparison.Ordinal);
            }
            window.SaveSvgTo(File("code.svg"));
            Assert.StartsWith("<svg", System.IO.File.ReadAllText(File("code.svg")), StringComparison.Ordinal);
        }

        window.KindBox.SelectedIndex = 1;
        window.CodeText.Text = "123";
        Assert.Contains("needs 12 digits", window.CreateStatus.Text, StringComparison.Ordinal);
        Assert.False(window.SavePngButton.IsEnabled || window.SaveSvgButton.IsEnabled || window.CopyImageButton.IsEnabled);
        Assert.Null(window.Preview.Source);
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public void Transparent_images_get_a_white_background()
    {
        // One transparent pixel and one solid blue pixel.
        PixelImage mixed = ImageFiles.ToPixels(BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 0, 0, 255, 0, 0, 255 }, 8));
        Assert.Equal([255, 255, 255, 0, 0, 255], mixed.ToRgbBytes());
        // Every pixel is marked transparent, as some programs do on the clipboard: the colours are used.
        PixelImage unmarked = ImageFiles.ToPixels(BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 10, 20, 30, 0 }, 4));
        Assert.Equal([30, 20, 10], unmarked.ToRgbBytes());
    }

    [Fact]
    public void Enormous_images_are_refused_before_they_are_unpacked()
    {
        int side = (int)Math.Sqrt(ImageFiles.LargestPixelCount) + 100;
        var bitmap = BitmapSource.Create(side, side, 96, 96, PixelFormats.BlackWhite, null, new byte[(side + 7) / 8 * side], (side + 7) / 8);
        ImageFiles.SavePng(bitmap, File("large.png"));
        using FileStream stream = System.IO.File.OpenRead(File("large.png"));
        Assert.Contains("too large", Assert.Throws<NotSupportedException>(() => ImageFiles.Load(stream)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Hidden_characters_are_made_visible() =>
        Assert.Equal("a[U+202E]b[U+200B]c[U+0000]\nd", ResultItem.ShowHidden("a\u202Eb\u200Bc\0\nd"));
}
