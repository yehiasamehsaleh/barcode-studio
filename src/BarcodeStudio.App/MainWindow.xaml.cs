using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using BarcodeStudio.Core;
using Microsoft.Win32;

namespace BarcodeStudio.App;

public partial class MainWindow : Window
{
    private static readonly Brush ReadColor = new SolidColorBrush(Color.FromRgb(0x0B, 0x7A, 0x4B));
    private static readonly Brush UnreadColor = new SolidColorBrush(Color.FromRgb(0xC2, 0x41, 0x0C));

    private readonly Lazy<CodeDetector> detector = new(CodeDetector.LoadDefault);
    private CancellationTokenSource? running;
    private GeneratedCode? created;

    public MainWindow()
    {
        InitializeComponent();
        KindBox.ItemsSource = Enum.GetValues<CodeKind>().Select(kind => new KindChoice(kind)).ToList();
        KindBox.SelectedIndex = 0;
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, PasteImage));
    }

    private sealed record KindChoice(CodeKind Kind)
    {
        public override string ToString() => Kind.Name();
    }

    // ---- Read ----

    private async void OpenImage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*" };
        if (dialog.ShowDialog(this) == true)
        {
            await OpenFileAsync(dialog.FileName);
        }
    }

    private async void PasteImage(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList() is { Count: > 0 } files)
            {
                await OpenFileAsync(files[0]!);
            }
            else if (Clipboard.GetImage() is { } image)
            {
                await ShowAndReadAsync(ImageFiles.ToBitmap(ImageFiles.ToPixels(image)));
            }
            else
            {
                ReadStatus.Text = "The clipboard does not contain an image.";
            }
        }
        catch (COMException)
        {
            ReadStatus.Text = "Another program is using the clipboard. Try again.";
        }
    }

    private void ShowDropEffect(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void DropImage(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            await OpenFileAsync(files[0]);
        }
    }

    internal async Task OpenFileAsync(string path)
    {
        BitmapSource image;
        try
        {
            ReadStatus.Text = "Opening the image";
            image = await Task.Run(() =>
            {
                using FileStream file = File.OpenRead(path);
                return ImageFiles.Load(file);
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException
            or COMException or ArgumentException or OverflowException or InvalidOperationException)
        {
            ReadStatus.Text = $"Could not open this image. {error.Message}";
            return;
        }
        await ShowAndReadAsync(image);
    }

    private async Task ShowAndReadAsync(BitmapSource image)
    {
        running?.Cancel();
        using var current = new CancellationTokenSource();
        running = current;
        Photo.Source = image;
        Marks.Width = image.PixelWidth;
        Marks.Height = image.PixelHeight;
        Marks.Children.Clear();
        Results.ItemsSource = null;
        DropHint.Visibility = Visibility.Collapsed;
        ReadStatus.Text = "Looking for codes";
        try
        {
            IReadOnlyList<FoundCode> found = await Task.Run(() => new CodeReader(detector.Value).Read(ImageFiles.ToPixels(image), current.Token), current.Token);
            if (running == current)
            {
                ShowResults(found, image);
            }
        }
        catch (OperationCanceledException)
        {
            // A newer image replaced this one and shows its own status.
        }
        finally
        {
            if (running == current)
            {
                running = null;
            }
        }
    }

    private void ShowResults(IReadOnlyList<FoundCode> found, BitmapSource image)
    {
        double line = Math.Max(2, Math.Max(image.PixelWidth, image.PixelHeight) / 250.0);
        foreach (FoundCode code in found)
        {
            var mark = new Rectangle
            {
                Width = Math.Max(1, code.Box.Width),
                Height = Math.Max(1, code.Box.Height),
                Stroke = code.Text is null ? UnreadColor : ReadColor,
                StrokeThickness = line,
                StrokeDashArray = code.Text is null ? [3, 2] : null,
            };
            Canvas.SetLeft(mark, code.Box.Left);
            Canvas.SetTop(mark, code.Box.Top);
            Marks.Children.Add(mark);
        }
        Results.ItemsSource = found.Select((code, i) => new ResultItem(code, i + 1)).ToList();
        int read = found.Count(code => code.Text is not null);
        ReadStatus.Text = found.Count == 0 ? "No codes found in this image."
            : read == found.Count ? $"{read} {(read == 1 ? "code" : "codes")} read."
            : $"{read} of {found.Count} codes read.";
    }

    private void HighlightSelected(object sender, SelectionChangedEventArgs e)
    {
        for (int i = 0; i < Marks.Children.Count; i++)
        {
            Marks.Children[i].Opacity = Results.SelectedIndex < 0 || Results.SelectedIndex == i ? 1 : 0.3;
        }
    }

    private void CopyText(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ResultItem { Code.Text: { } text })
        {
            ReadStatus.Text = TryCopy(() => Clipboard.SetText(text)) ?? "Text copied.";
        }
    }

    private static string? TryCopy(Action copy)
    {
        try
        {
            copy();
            return null;
        }
        catch (COMException)
        {
            return "Another program is using the clipboard. Try again.";
        }
    }

    // ---- Create ----

    private void UpdatePreview(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || KindBox.SelectedItem is not KindChoice choice)
        {
            return;
        }
        KindHint.Text = choice.Kind switch
        {
            CodeKind.Qr => "Any text or web address.",
            CodeKind.Ean13 => "12 digits. The check digit is added for you.",
            CodeKind.UpcA => "11 digits. The check digit is added for you.",
            _ => "English letters, digits and common symbols.",
        };
        created = null;
        CreateStatus.Text = "";
        // An empty box is a starting point, not a mistake.
        if (CodeText.Text.Length > 0)
        {
            try
            {
                created = CodeGenerator.Create(choice.Kind, CodeText.Text);
            }
            catch (InvalidCodeTextException error)
            {
                CreateStatus.Text = error.Message;
            }
        }
        int scale = (int)SizeSlider.Value;
        Preview.Source = created is null ? null : ImageFiles.Draw(created, scale);
        SizeText.Text = created is null ? "" : $"{created.Width * scale} x {created.Height * scale} pixels";
        SavePngButton.IsEnabled = SaveSvgButton.IsEnabled = CopyImageButton.IsEnabled = created is not null;
    }

    private void SavePng(object sender, RoutedEventArgs e) => Save("PNG image|*.png", SavePngTo);

    private void SaveSvg(object sender, RoutedEventArgs e) => Save("SVG image|*.svg", SaveSvgTo);

    internal void SavePngTo(string path) => ImageFiles.SavePng((BitmapSource)Preview.Source, path);

    internal void SaveSvgTo(string path) => File.WriteAllText(path, created!.ToSvg((int)SizeSlider.Value));

    private void Save(string filter, Action<string> write)
    {
        var dialog = new SaveFileDialog { Filter = filter, FileName = "code" };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }
        try
        {
            write(dialog.FileName);
            CreateStatus.Text = $"Saved {dialog.FileName}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            CreateStatus.Text = $"Could not save the file. {error.Message}";
        }
    }

    private void CopyImage(object sender, RoutedEventArgs e) =>
        CreateStatus.Text = TryCopy(() => Clipboard.SetImage((BitmapSource)Preview.Source)) ?? "Image copied.";

    protected override void OnClosed(EventArgs e)
    {
        running?.Cancel();
        base.OnClosed(e);
    }
}
