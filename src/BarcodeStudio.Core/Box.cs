namespace BarcodeStudio.Core;

/// <summary>A rectangle in image pixels.</summary>
public readonly record struct Box(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;

    public double Height => Bottom - Top;

    public double CenterX => (Left + Right) / 2;

    public double CenterY => (Top + Bottom) / 2;

    public bool Contains(double x, double y) => x >= Left && x <= Right && y >= Top && y <= Bottom;

    public bool Overlaps(Box other) => Left <= other.Right && other.Left <= Right && Top <= other.Bottom && other.Top <= Bottom;

    public Box Grow(double amount) => new(Left - amount, Top - amount, Right + amount, Bottom + amount);

    public Box Divide(double scale) => new(Left / scale, Top / scale, Right / scale, Bottom / scale);
}
