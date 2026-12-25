using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BarcodeStudio.App;
using BarcodeStudio.Core;

namespace BarcodeStudio.Tests;

/// <summary>Draws codes onto a coloured picture, like labels on a table.</summary>
internal static class Scene
{
    internal readonly record struct Label(CodeKind Kind, string Text, double CenterX, double CenterY, double Angle, int Scale);

    public static BitmapSource Draw(int width, int height, params Label[] labels)
    {
        var visual = new DrawingVisual();
        using (DrawingContext context = visual.RenderOpen())
        {
            context.DrawRectangle(new LinearGradientBrush(Color.FromRgb(120, 95, 70), Color.FromRgb(170, 150, 120), 30), null, new Rect(0, 0, width, height));
            foreach (Label label in labels)
            {
                BitmapSource code = ImageFiles.Draw(CodeGenerator.Create(label.Kind, label.Text), label.Scale);
                context.PushTransform(new RotateTransform(label.Angle, label.CenterX, label.CenterY));
                context.DrawImage(code, new Rect(label.CenterX - (code.PixelWidth / 2.0), label.CenterY - (code.PixelHeight / 2.0), code.PixelWidth, code.PixelHeight));
                context.Pop();
            }
        }
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }
}
